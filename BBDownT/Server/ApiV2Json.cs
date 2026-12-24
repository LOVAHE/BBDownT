using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BBDownT.Server;

internal sealed record TaskPage(IReadOnlyList<ServerTask> Items, int Total);

internal sealed record RemovedCount(int Removed);

internal sealed record RemovedTask(string Id);

internal sealed record ServerState(string Version, int Concurrency, int Running, int Queued, int MaxQueue);

internal sealed class TaskStatusConverter() : JsonStringEnumConverter<ServerTaskStatus>(JsonNamingPolicy.CamelCase);

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    Converters = [typeof(TaskStatusConverter)])]
[JsonSerializable(typeof(ServerTask))]
[JsonSerializable(typeof(TaskPage))]
[JsonSerializable(typeof(RemovedCount))]
[JsonSerializable(typeof(RemovedTask))]
[JsonSerializable(typeof(ServerState))]
[JsonSerializable(typeof(ParsedVideo))]
[JsonSerializable(typeof(ParsedPart))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal partial class ApiV2JsonContext : JsonSerializerContext;
