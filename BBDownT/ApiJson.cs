using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BBDownT;

record struct ServeRequestBinding(ServeRequestOptions? Request)
{
    private static readonly JsonSerializerOptions RequestOptions = new()
    {
        TypeInfoResolver = SourceGenerationContext.Default.WithAddedModifier(KeepDefaultForNull)
    };

    public static async ValueTask<ServeRequestBinding> BindAsync(HttpContext httpContext)
    {
        try
        {
            var typeInfo = RequestOptions.GetTypeInfo(typeof(ServeRequestOptions));
            return new((ServeRequestOptions?)await httpContext.Request.ReadFromJsonAsync(typeInfo));
        }
        catch (Exception)
        {
            return new(null);
        }
    }

    private static void KeepDefaultForNull(JsonTypeInfo typeInfo)
    {
        foreach (var property in typeInfo.Properties)
        {
            if (property.PropertyType.IsValueType || property.Set is not { } set) continue;
            property.Set = (target, value) =>
            {
                if (value is not null) set(target, value);
            };
        }
    }
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(DownloadTask))]
[JsonSerializable(typeof(List<DownloadTask>))]
[JsonSerializable(typeof(DownloadTaskCollection))]
[JsonSerializable(typeof(TaskSubmissionResult))]
public partial class AppJsonSerializerContext : JsonSerializerContext
{

}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(MyOption))]
[JsonSerializable(typeof(ServeRequestOptions))]
internal partial class SourceGenerationContext : JsonSerializerContext
{

}
