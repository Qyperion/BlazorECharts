using System.Text.Json.Serialization;

namespace BlazorECharts.Runtime;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RuntimeConfiguration))]
[JsonSerializable(typeof(ChartMount))]
internal partial class RuntimeInteropJsonContext : JsonSerializerContext;

/// <summary>How the browser observes the container of an EChart component.</summary>
internal sealed record ChartMount(string Id, bool AutoResize, int Generation, bool Server = false);
