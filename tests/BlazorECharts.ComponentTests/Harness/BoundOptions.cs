using BlazorECharts.Options;
using BlazorECharts.Values;
using BlazorECharts.Values.Signatures;

namespace BlazorECharts.ComponentTests;

/// <summary>Options with a browser function: they do not travel with <c>mountChart</c>, so the chart exists before they apply.</summary>
internal static class BoundOptions
{
    internal static ChartOptions Create() =>
        new() { Tooltip = new TooltipOption { ValueFormatter = JsFunction.Module<TooltipValueFormatterSignature>("./f.js", "format") } };
}
