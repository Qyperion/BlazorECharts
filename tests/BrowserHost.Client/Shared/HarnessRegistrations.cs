using System.Text.Json;
using BlazorECharts.Options;
using BlazorECharts.Runtime;

namespace BrowserHost.Client.Shared;

/// <summary>What both hosts of the harness declare in AddECharts.</summary>
public static class HarnessRegistrations
{
    public static EChartsBuilder AddHarnessRegistrations(this EChartsBuilder builder)
    {
        using var theme = JsonDocument.Parse("""{"backgroundColor":"#102030","color":["#f59f00"]}""");
        return builder
            .AddTheme("declared-dusk", theme.RootElement)
            .AddTheme("declared-typed", new ChartOptions { BackgroundColor = "#302010" })
            .AddLocale("DECLARED", new ChartLocaleOption { Toolbox = new() { SaveAsImage = new() { Title = "Declared save" } } })
            .AddMap("declared-district", "harness/maps/district.json")
            .AddSvgMap("declared-plan", "harness/maps/plan.svg")
            .AddMap("declared-missing", "harness/maps/missing.json");
    }
}
