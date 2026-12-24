using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using static BBDownT.Core.UiText;

namespace BBDownT.Server;

internal sealed class ApiProblem(int status, string detail) : Exception(detail)
{
    internal int Status { get; } = status;

    internal static ApiProblem InvalidInput() => new(StatusCodes.Status400BadRequest, T("输入有误", "Invalid input"));

    internal static ApiProblem UnknownParameter(string name)
        => new(StatusCodes.Status400BadRequest, T($"未知参数：{name}", $"Unknown parameter: {name}"));

    internal static ApiProblem InvalidValue(string name)
        => new(StatusCodes.Status400BadRequest, T($"参数值无效：{name}", $"Invalid value: {name}"));
}

internal static class ApiTaskRequest
{
    private static readonly Dictionary<string, JsonPropertyInfo> Fields = SourceGenerationContext.Default.ServeRequestOptions
        .Properties.Where(property => property.Set is not null && property.Name != nameof(MyOption.OnlyShowInfo))
        .ToDictionary(property => property.Name, StringComparer.OrdinalIgnoreCase);

    internal static ServeRequestOptions Create(IReadOnlyDictionary<string, JsonElement> body, ServeRequestOptions defaults,
        Func<ServeRequestOptions, string?> validateRequest)
    {
        var request = new ServeRequestOptions();
        Apply(body, request);
        ThrowIfInvalid(validateRequest(request));

        var task = defaults.Copy();
        if (BBDownTApiServer.HasUnsafeOutputPattern(task.FilePattern)) task.FilePattern = "";
        if (BBDownTApiServer.HasUnsafeOutputPattern(task.MultiFilePattern)) task.MultiFilePattern = "";
        Apply(body, task);
        if (request.AccessToken.Length == 0 && !Program.AllowsSavedToken(request)) task.AccessToken = "";
        task.Url = request.Url;
        task.WorkDir = request.WorkDir;
        task.RestrictedOutputRoot = request.WorkDir;
        task.Interactive = false;
        task.OnlyShowInfo = false;
        if (request.EncodingPriority is not null || request.DfnPriority is not null) task.EncodingPriorityFirst = false;
        if (string.IsNullOrWhiteSpace(task.SelectPage)) task.SelectPageSpecified = false;
        ThrowIfInvalid(Program.ValidateWorkOptions(task) ?? BBDownTApiServer.ValidateOutputPatterns(task));
        return task;
    }

    private static void Apply(IReadOnlyDictionary<string, JsonElement> body, ServeRequestOptions target)
    {
        foreach (var (name, value) in body)
        {
            if (!Fields.TryGetValue(name, out var field)) throw ApiProblem.UnknownParameter(name);
            if (value.ValueKind == JsonValueKind.Null) continue;
            try
            {
                field.Set!(target, value.Deserialize(SourceGenerationContext.Default.GetTypeInfo(field.PropertyType)!));
            }
            catch (JsonException)
            {
                throw ApiProblem.InvalidValue(name);
            }
        }
    }

    private static void ThrowIfInvalid(string? error)
    {
        if (error is not null) throw new ApiProblem(StatusCodes.Status400BadRequest, error);
    }
}
