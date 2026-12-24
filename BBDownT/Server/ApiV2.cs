using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT.Server;

internal sealed class ApiV2(TaskQueue queue, ITaskRunner runner, BBDownTServerOptions serverOptions, ServeRequestOptions taskDefaults,
    Func<ServeRequestOptions, string?> validateRequest, CancellationToken stopping)
{
    internal const string Root = "/v2";
    internal const string ConcurrencyOption = "--server-concurrency";

    internal const int MaxConcurrentParses = 4;

    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(15);

    private static readonly string Version = BBDownTSelfUpdater.CurrentVersion()?.ToString()
        ?? typeof(ApiV2).Assembly.GetName().Version!.ToString(3);

    private static readonly ServerTaskStatus[] FinishedStatuses =
        [ServerTaskStatus.Succeeded, ServerTaskStatus.Failed, ServerTaskStatus.Canceled];

    private readonly SemaphoreSlim parses = new(MaxConcurrentParses);
    private readonly object changes = new();

    internal void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup(Root);
        api.MapPost("/parse", ParseVideoAsync);
        api.MapPost("/parse/{index:int}", ParsePartAsync);
        api.MapPost("/tasks", SubmitAsync);
        api.MapGet("/tasks", List);
        api.MapDelete("/tasks", RemoveFinished);
        api.MapGet("/tasks/{id}", Find);
        api.MapDelete("/tasks/{id}", Remove);
        api.MapPost("/tasks/{id}/cancel", Cancel);
        api.MapPost("/tasks/{id}/retry", Retry);
        api.MapGet("/events", StreamEventsAsync);
        api.MapGet("/server", GetState);
        api.MapPatch("/server", ChangeStateAsync);
    }

    internal static async Task InvokeAsync(HttpContext context, Func<Task> next)
    {
        try
        {
            await next();
            var response = context.Response;
            if (response is { StatusCode: >= StatusCodes.Status400BadRequest, HasStarted: false, ContentType: null })
                await Problem(response.StatusCode).ExecuteAsync(context);
        }
        catch (ApiProblem problem)
        {
            await Problem(problem.Status, problem.Message).ExecuteAsync(context);
        }
        catch (BadHttpRequestException e) when (!context.Response.HasStarted)
        {
            await Problem(e.StatusCode).ExecuteAsync(context);
        }
    }

    internal static IResult Problem(int status, string? detail = null)
    {
        var title = ReasonPhrases.GetReasonPhrase(status);
        return Results.Problem(detail ?? title, statusCode: status, title: title);
    }

    private Task<IResult> ParseVideoAsync(HttpRequest request) => ParseAsync(request, null);

    private Task<IResult> ParsePartAsync(HttpRequest request, int index) => ParseAsync(request, index);

    private async Task<IResult> ParseAsync(HttpRequest request, int? index)
    {
        var body = await ReadBodyAsync(request);
        const string selection = "selectPage";
        if (body.Keys.Contains(selection, StringComparer.OrdinalIgnoreCase)) throw ApiProblem.UnknownParameter(selection);
        var options = ApiTaskRequest.Create(body, taskDefaults, validateRequest);
        options.SelectPage = index?.ToString(CultureInfo.InvariantCulture) ?? "";
        options.SelectPageSpecified = index is not null;
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(request.HttpContext.RequestAborted, stopping);
        try
        {
            await parses.WaitAsync(ended.Token);
            try
            {
                var result = await runner.ParseAsync(options, ended.Token);
                return result.Video is { } video ? Results.Json(video, ApiV2JsonContext.Default.ParsedVideo)
                    : result.Part is { } part ? Results.Json(part, ApiV2JsonContext.Default.ParsedPart)
                    : Problem(StatusCodes.Status422UnprocessableEntity, result.Error);
            }
            finally
            {
                parses.Release();
            }
        }
        catch (OperationCanceledException) when (ended.IsCancellationRequested)
        {
            return Problem(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private async Task<IResult> SubmitAsync(HttpRequest request, HttpResponse response)
    {
        var options = ApiTaskRequest.Create(await ReadBodyAsync(request), taskDefaults, validateRequest);
        if (queue.Submit(options) is not { } task) return QueueFull();
        response.Headers.Location = $"{Root}/tasks/{task.Id}";
        return Json(task, StatusCodes.Status201Created);
    }

    private IResult List(HttpRequest request)
    {
        RejectUnknown(request.Query, "status", "limit", "offset");
        var statuses = ReadStatuses(request.Query, Enum.GetValues<ServerTaskStatus>());
        var limit = ReadNumber(request.Query, "limit", int.MaxValue);
        var offset = ReadNumber(request.Query, "offset", 0);
        var tasks = queue.List().Where(task => statuses.Contains(task.Status)).ToArray();
        return Results.Json(new TaskPage(tasks.Skip(offset).Take(limit).ToArray(), tasks.Length), ApiV2JsonContext.Default.TaskPage);
    }

    private IResult RemoveFinished(HttpRequest request)
    {
        RejectUnknown(request.Query, "status");
        var statuses = ReadStatuses(request.Query, FinishedStatuses);
        return Results.Json(new RemovedCount(queue.RemoveFinished(task => statuses.Contains(task.Status))),
            ApiV2JsonContext.Default.RemovedCount);
    }

    private IResult Find(string id) => queue.Find(id) is { } task ? Json(task) : NotFound();

    private IResult Remove(string id) => queue.Remove(id) switch
    {
        TaskAction.Done => Results.NoContent(),
        TaskAction.WrongState => NotFinished(),
        _ => NotFound()
    };

    private IResult Cancel(string id) => queue.Cancel(id, out var task) switch
    {
        TaskAction.Done => Json(task!, StatusCodes.Status202Accepted),
        TaskAction.WrongState => Problem(StatusCodes.Status409Conflict, T("任务已结束", "Task has already finished")),
        _ => NotFound()
    };

    private IResult Retry(string id) => queue.Retry(id, out var task) switch
    {
        TaskAction.Done => Json(task!, StatusCodes.Status202Accepted),
        TaskAction.WrongState when task!.Status == ServerTaskStatus.Succeeded
            => Problem(StatusCodes.Status409Conflict, T("任务已成功", "Task already succeeded")),
        TaskAction.WrongState => NotFinished(),
        TaskAction.QueueFull => QueueFull(),
        _ => NotFound()
    };

    private IResult GetState()
    {
        var counts = queue.Counts;
        return Results.Json(new ServerState(Version, queue.Concurrency, counts.Running, counts.Queued, serverOptions.MaxQueueLength),
            ApiV2JsonContext.Default.ServerState);
    }

    private async Task<IResult> ChangeStateAsync(HttpRequest request)
    {
        const string field = "concurrency";
        JsonElement value = default;
        foreach (var (name, given) in await ReadBodyAsync(request))
        {
            if (!name.Equals(field, StringComparison.OrdinalIgnoreCase)) throw ApiProblem.UnknownParameter(name);
            value = given;
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var concurrency) || concurrency < 1)
            throw ApiProblem.InvalidValue(field);
        lock (changes)
        {
            SaveConcurrency(concurrency);
            queue.Concurrency = concurrency;
        }
        return GetState();
    }

    private void SaveConcurrency(int concurrency)
    {
        if (serverOptions.ConfigFile is null) return;
        try
        {
            var editor = ConfigFileEditor.Load(serverOptions.ConfigFile);
            editor.Set([ConcurrencyOption], concurrency.ToString(CultureInfo.InvariantCulture));
            editor.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ApiProblem(StatusCodes.Status500InternalServerError, ErrorText.Describe(e));
        }
    }

    private async Task StreamEventsAsync(HttpContext context)
    {
        var response = context.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
        using var subscription = queue.Subscribe();
        try
        {
            await response.Body.FlushAsync(context.RequestAborted);
            await RelayEventsAsync(subscription, response, context.RequestAborted);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
        }
    }

    private static async Task RelayEventsAsync(TaskSubscription subscription, HttpResponse response, CancellationToken aborted)
    {
        var available = subscription.Events.WaitToReadAsync(aborted).AsTask();
        while (true)
        {
            try
            {
                if (!await available.WaitAsync(KeepAliveInterval, aborted)) return;
            }
            catch (TimeoutException)
            {
                await response.WriteAsync(":\n\n", aborted);
                continue;
            }

            while (subscription.Events.TryRead(out var change))
            {
                await response.WriteAsync(change.Task is { } task
                    ? Event("task", task, ApiV2JsonContext.Default.ServerTask)
                    : Event("removed", new RemovedTask(change.Id), ApiV2JsonContext.Default.RemovedTask), aborted);
            }
            available = subscription.Events.WaitToReadAsync(aborted).AsTask();
        }
    }

    private static string Event<TData>(string name, TData data, JsonTypeInfo<TData> typeInfo)
        => $"event: {name}\ndata: {JsonSerializer.Serialize(data, typeInfo)}\n\n";

    private static async Task<Dictionary<string, JsonElement>> ReadBodyAsync(HttpRequest request)
    {
        try
        {
            return await JsonSerializer.DeserializeAsync(request.Body, ApiV2JsonContext.Default.DictionaryStringJsonElement,
                request.HttpContext.RequestAborted) ?? throw ApiProblem.InvalidInput();
        }
        catch (JsonException)
        {
            throw ApiProblem.InvalidInput();
        }
    }

    private static void RejectUnknown(IQueryCollection query, params string[] known)
    {
        if (query.Keys.FirstOrDefault(name => !known.Contains(name, StringComparer.OrdinalIgnoreCase)) is { } unknown)
            throw ApiProblem.UnknownParameter(unknown);
    }

    private static ServerTaskStatus[] ReadStatuses(IQueryCollection query, ServerTaskStatus[] allowed)
    {
        if (!query.TryGetValue("status", out var value)) return allowed;
        var names = value.ToString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0) throw ApiProblem.InvalidValue("status");
        return names.Select(name =>
        {
            var index = Array.FindIndex(allowed, status => status.ToString().Equals(name, StringComparison.OrdinalIgnoreCase));
            return index >= 0 ? allowed[index] : throw ApiProblem.InvalidValue("status");
        }).ToArray();
    }

    private static int ReadNumber(IQueryCollection query, string name, int missing)
    {
        if (!query.TryGetValue(name, out var value)) return missing;
        return int.TryParse(value.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number : throw ApiProblem.InvalidValue(name);
    }

    private static IResult Json(ServerTask task, int status = StatusCodes.Status200OK)
        => Results.Json(task, ApiV2JsonContext.Default.ServerTask, statusCode: status);

    private static IResult NotFound() => Problem(StatusCodes.Status404NotFound, T("任务不存在", "Task not found"));

    private static IResult NotFinished() => Problem(StatusCodes.Status409Conflict, T("任务未结束", "Task hasn't finished yet"));

    private static IResult QueueFull() => Problem(StatusCodes.Status429TooManyRequests, T("任务队列已满", "The task queue is full"));
}
