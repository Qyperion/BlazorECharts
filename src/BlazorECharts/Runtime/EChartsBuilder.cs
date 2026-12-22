using System.Text.Json;
using BlazorECharts.Options;
using BlazorECharts.Serialization;
using BlazorECharts.Values;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace BlazorECharts.Runtime;

/// <summary>Holds service registrations for ECharts and consumer extension integrations.</summary>
public sealed class EChartsBuilder
{
    internal EChartsBuilder(IServiceCollection services, EChartsRuntimeOptions options)
    {
        Services = services;
        Options = options;
    }

    /// <summary>Gets the configured services.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Gets runtime configuration, writable until first use.</summary>
    public EChartsRuntimeOptions Options { get; }

    /// <summary>Adds a page-owned JS module and its matching managed serialization registrations before first use.</summary>
    public EChartsBuilder AddExtension(IChartExtension extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        Options.Extensions = [.. Options.Extensions, extension];
        return this;
    }

    /// <summary>Registers a theme on every page before its first chart; <see cref="EChart.Theme"/> selects it by
    /// name.</summary>
    /// <remarks>Do not mutate the object afterwards. A second theme of the same name replaces the first.</remarks>
    public EChartsBuilder AddTheme(string name, ChartOptions theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return Add("theme", name, context => EChartsRuntime.PrepareGlobalOption(theme, context));
    }

    /// <summary>Registers a theme in JSON, such as one of the ECharts theme builder.</summary>
    public EChartsBuilder AddTheme(string name, JsonElement theme) => Add("theme", name, Object(theme, nameof(theme)));

    /// <summary>Registers a locale on every page before its first chart; <see cref="ChartInitOptions.Locale"/> selects
    /// it by name.</summary>
    /// <remarks>Do not mutate the object afterwards. A second locale of the same name replaces the first.</remarks>
    public EChartsBuilder AddLocale(string name, ChartLocaleOption locale)
    {
        ArgumentNullException.ThrowIfNull(locale);
        return Add("locale", name, context => EChartsRuntime.PrepareGlobalOption(locale, context));
    }

    /// <summary>Registers a locale in JSON, such as a translation that ECharts ships.</summary>
    public EChartsBuilder AddLocale(string name, JsonElement locale) => Add("locale", name, Object(locale, nameof(locale)));

    /// <summary>Declares a GeoJSON map by its URL. The browser loads it once, when the options of a chart first name
    /// it in <c>geo.map</c> or in the <c>map</c> of a series.</summary>
    /// <remarks>A relative URL uses the application base URI. The map does not pass through .NET, so its size does not
    /// load an Interactive Server circuit. A map that cannot be loaded fails the options that use it with
    /// <c>MapLoadFailed</c>, and the next options try again. A map of this name that the application registered itself
    /// is used instead.</remarks>
    /// <param name="name">The name that the options use.</param>
    /// <param name="url">The URL of the GeoJSON file.</param>
    /// <param name="specialAreas">Regions to move into the given rectangles of map coordinates.</param>
    public EChartsBuilder AddMap(string name, string url, IReadOnlyDictionary<string, GeoSpecialArea>? specialAreas = null) =>
        DeclareMap("map", name, url, specialAreas is null ? null : GeoSpecialArea.ToJson(specialAreas));

    /// <summary>Declares an SVG map by its URL; it loads as a map of <see cref="AddMap"/> does.</summary>
    public EChartsBuilder AddSvgMap(string name, string url) => DeclareMap("svg", name, url, null);

    private EChartsBuilder DeclareMap(string kind, string name, string url, JsonElement? specialAreas)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        return Add(kind, name, _ => MethodJson.Create(writer => writer.WriteStringValue(url)), specialAreas);
    }

    private static Func<EChartsSerializationContext, JsonElement> Object(JsonElement value, string parameter)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Expected a JSON object.", parameter);

        var owned = value.Clone();
        return _ => owned;
    }

    private EChartsBuilder Add(string kind, string name, Func<EChartsSerializationContext, JsonElement> value, JsonElement? specialAreas = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Options.Declare(new(kind, name, value, specialAreas));
        return this;
    }
}

/// <summary>Registers a scoped facade over the shared browser page runtime.</summary>
public static class EChartsServiceCollectionExtensions
{
    /// <summary>Adds ECharts with pinned local assets by default.</summary>
    public static EChartsBuilder AddECharts(this IServiceCollection services, Action<EChartsRuntimeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The application resolves the last unkeyed registration; only an instance can be configured here.
        var descriptor = services.LastOrDefault(item => item.ServiceType == typeof(EChartsRuntimeOptions) && !item.IsKeyedService);
        var options = descriptor is null
            ? new EChartsRuntimeOptions()
            : descriptor.ImplementationInstance as EChartsRuntimeOptions
                ?? throw new InvalidOperationException(
                    "EChartsRuntimeOptions is registered with a factory or an implementation type, so AddECharts cannot "
                    + "configure the options that the application resolves. Register an EChartsRuntimeOptions instance, or let AddECharts register it.");
        configure?.Invoke(options);

        services.TryAddSingleton(options);
        services.TryAddScoped(provider => new EChartsRuntime(
            provider.GetRequiredService<IJSRuntime>(),
            provider.GetRequiredService<NavigationManager>(),
            provider.GetRequiredService<EChartsRuntimeOptions>())
        {
            Loggers = provider.GetService<ILoggerFactory>(),
        });
        return new(services, options);
    }
}
