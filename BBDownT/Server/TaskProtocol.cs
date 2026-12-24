using System.Text.Json;
using System.Text.Json.Serialization;
using BBDownT.Core;

namespace BBDownT.Server;

internal sealed record TaskEnvelope(
    string Id,
    bool ParseOnly,
    bool English,
    bool Debug,
    bool AllowInsecureTls,
    string[] CookieAllowedDomains,
    int MaxGrpcMessageBytes,
    ServeRequestOptions Request,
    HiddenOptions Hidden)
{
    internal static string Write(string id, bool debug, ServeRequestOptions request, bool parseOnly = false)
        => JsonSerializer.Serialize(new TaskEnvelope(id, parseOnly, UiText.English, debug, Config.ALLOW_INSECURE_TLS,
                Config.COOKIE_ALLOWED_DOMAINS, Config.MAX_GRPC_MESSAGE_BYTES, request,
                new HiddenOptions(request.EncodingPriorityFirst, request.SelectPageSpecified, request.RestrictedOutputRoot,
                    request.SponsorServer, request.SponsorAction, request.SponsorCategories, request.UsePublishTime)),
            TaskProtocolJsonContext.Default.TaskEnvelope);

    internal static TaskEnvelope Read(string line)
    {
        var envelope = JsonSerializer.Deserialize(line, TaskProtocolJsonContext.Default.TaskEnvelope)!;
        var (request, hidden) = (envelope.Request, envelope.Hidden);
        request.EncodingPriorityFirst = hidden.EncodingPriorityFirst;
        request.SelectPageSpecified = hidden.SelectPageSpecified;
        request.RestrictedOutputRoot = hidden.RestrictedOutputRoot;
        request.SponsorServer = hidden.SponsorServer;
        request.SponsorAction = hidden.SponsorAction;
        request.SponsorCategories = hidden.SponsorCategories;
        request.UsePublishTime = hidden.UsePublishTime;
        return envelope;
    }
}

internal sealed record HiddenOptions(
    bool EncodingPriorityFirst,
    bool SelectPageSpecified,
    string? RestrictedOutputRoot,
    string? SponsorServer,
    string? SponsorAction,
    string? SponsorCategories,
    bool UsePublishTime);

internal sealed record TaskMessage(
    string? Claim = null,
    string? Release = null,
    TaskProgress? Progress = null,
    string? File = null,
    TaskResult? Result = null)
{
    internal const char Mark = '\u001e';
    internal const string Granted = "granted ";

    internal string Write() => Mark + JsonSerializer.Serialize(this, TaskProtocolJsonContext.Default.TaskMessage) + "\n";

    internal static TaskMessage? Read(string line)
        => line.StartsWith(Mark) ? JsonSerializer.Deserialize(line[1..], TaskProtocolJsonContext.Default.TaskMessage) : null;
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(TaskEnvelope))]
[JsonSerializable(typeof(TaskMessage))]
internal partial class TaskProtocolJsonContext : JsonSerializerContext;
