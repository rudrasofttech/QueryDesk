using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace QueryDesk.Core.Storage;

/// <summary>
/// Source-generated System.Text.Json metadata: no runtime reflection, faster first
/// serialization (startup budget) and trim-safe. Comments and trailing commas are
/// accepted because settings.json is edited by hand.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(ConnectionsDocument))]
[JsonSerializable(typeof(WorkspaceState))]
internal sealed partial class QueryDeskJsonContext : JsonSerializerContext
{
}

public static class QueryDeskJson
{
    public static JsonTypeInfo<AppSettings> Settings => QueryDeskJsonContext.Default.AppSettings;

    public static JsonTypeInfo<ConnectionsDocument> Connections => QueryDeskJsonContext.Default.ConnectionsDocument;

    public static JsonTypeInfo<WorkspaceState> Workspace => QueryDeskJsonContext.Default.WorkspaceState;
}
