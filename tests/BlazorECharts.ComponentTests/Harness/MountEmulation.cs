using System.Text.Json;
using BlazorECharts.Runtime;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BlazorECharts.ComponentTests;

/// <summary>What <c>mountChart</c> does in the browser, as the calls it replaces, so that a fake browser needs to answer only those.</summary>
internal static class MountEmulation
{
    internal static async Task<JsonElement> RunAsync(IJSRuntime browser, object?[] args)
    {
        var (owner, element, callback) = (args[0], (ElementReference)args[2]!, (DotNetObjectReference<ChartLifecycle>)args[3]!);
        var mount = (JsonElement)args[1]!;
        var id = mount.GetProperty("id").GetString();
        var generation = mount.GetProperty("generation").GetInt32();
        if (!await browser.InvokeAsync<bool>(
            "observeChart",
            [owner, id, element, mount.GetProperty("autoResize").GetBoolean(), generation, callback, mount.GetProperty("server").GetBoolean()]))
            return Reply(null, false);

        var chart = await browser.InvokeAsync<string?>("createChart", [owner, element, args[4], args[5], id, args[6]]);
        if (chart is null || args[7] is null)
            return Reply(chart, false);

        await browser.InvokeVoidAsync("setOption", owner, chart, args[7], null, args[8], generation, 1L, 1L);
        return Reply(chart, true);
    }

    private static JsonElement Reply(string? chart, bool applied) =>
        JsonDocument.Parse($$"""{"chart":{{(chart is null ? "null" : $"\"{chart}\"")}},"applied":{{(applied ? "true" : "false")}}}""").RootElement.Clone();
}
