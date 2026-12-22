using System.Text.Json;

namespace BlazorECharts.Events;

/// <summary>A native ECharts string or object query, evaluated by its event processor, and the rate of its events.</summary>
/// <remarks>The browser limits the rate, so a dropped event costs no call to .NET. A query has one rate: a later
/// <c>WithThrottle</c> or <c>WithDebounce</c> replaces it.</remarks>
public sealed class EventQuery
{
    private EventQuery(JsonElement value, EventRate rate = default)
    {
        Json = value.Clone();
        Rate = rate;
    }

    internal JsonElement Json { get; }
    internal EventRate Rate { get; }

    // A query written in markup is a new object in every render.
    internal static bool Same(EventQuery? left, EventQuery? right) =>
        ReferenceEquals(left, right)
        || (left?.Rate ?? default) == (right?.Rate ?? default)
        && (left?.Json.GetRawText() ?? "null") == (right?.Json.GetRawText() ?? "null");

    /// <summary>Copies the query with an opt-in leading-edge throttle; intermediate events are dropped. Zero disables
    /// throttling.</summary>
    /// <remarks>The last event of a burst may be among the dropped ones: use
    /// <see cref="WithThrottle(TimeSpan, bool)"/> to receive it.</remarks>
    public EventQuery WithThrottle(TimeSpan interval) => WithThrottle(interval, trailing: false);

    /// <summary>Copies the query with an opt-in throttle: the first event of a burst arrives at once, then at most one per
    /// interval. Zero disables throttling.</summary>
    /// <param name="interval">The time between two events.</param>
    /// <param name="trailing">Whether the latest event that an interval held back arrives at its end, so that the last
    /// event of a burst, such as the final range of a data zoom, is never lost.</param>
    public EventQuery WithThrottle(TimeSpan interval, bool trailing) =>
        new(Json, new(trailing ? EventRateKind.Trailing : EventRateKind.Leading, Milliseconds(interval, nameof(interval))));

    /// <summary>Copies the query so that only the last event of a burst arrives, once no other event followed for the
    /// delay. Zero disables debouncing.</summary>
    public EventQuery WithDebounce(TimeSpan delay) => new(Json, new(EventRateKind.Debounce, Milliseconds(delay, nameof(delay))));

    /// <summary>Creates an unfiltered subscription with opt-in throttling.</summary>
    public static EventQuery Throttled(TimeSpan interval) => Unfiltered().WithThrottle(interval);

    /// <summary>Creates an unfiltered subscription with the throttle of <see cref="WithThrottle(TimeSpan, bool)"/>.</summary>
    public static EventQuery Throttled(TimeSpan interval, bool trailing) => Unfiltered().WithThrottle(interval, trailing);

    /// <summary>Creates an unfiltered subscription with the debounce of <see cref="WithDebounce"/>.</summary>
    public static EventQuery Debounced(TimeSpan delay) => Unfiltered().WithDebounce(delay);

    private static EventQuery Unfiltered()
    {
        using var json = JsonDocument.Parse("null");
        return new(json.RootElement);
    }

    private static int Milliseconds(TimeSpan interval, string parameter)
    {
        if (interval < TimeSpan.Zero || interval.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(parameter);

        return (int)Math.Ceiling(interval.TotalMilliseconds);
    }

    /// <summary>Queries a component type such as series.bar.</summary>
    public static EventQuery Component(string type)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            writer.WriteStringValue(type);

        using var json = JsonDocument.Parse(stream.ToArray());
        return new(json.RootElement);
    }

    /// <summary>Creates a native object query. Component selectors become <c>{component}Index/Id/Name</c>; data
    /// selectors become <c>dataIndex</c>, <c>name</c> and <c>dataType</c>; <paramref name="element"/> matches a named
    /// custom series element.</summary>
    /// <remarks>ECharts compares each condition with strict equality, so component ids and names are strings.</remarks>
    public static EventQuery Select(
        string? component = null,
        int? index = null,
        string? id = null,
        string? name = null,
        int? dataIndex = null,
        string? dataName = null,
        string? dataType = null,
        string? element = null)
    {
        var selectsComponent = index.HasValue || id is not null || name is not null;
        if (component is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(component);
            if (component == "data")
                throw new ArgumentException("ECharts reserves the data prefix for data selectors; use dataIndex.", nameof(component));

            if (!selectsComponent)
                throw new ArgumentException(
                    "A component query requires an index, id or name; use Component for a type-only query.",
                    nameof(component));
        }
        else if (selectsComponent)
            throw new ArgumentException("Component selectors require a component main type.", nameof(component));

        if (!selectsComponent && dataIndex is null && dataName is null && dataType is null && element is null)
            throw new ArgumentException("An object query requires at least one condition.");

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            if (index.HasValue)
                writer.WriteNumber(component + "Index", index.Value);

            if (id is not null)
                writer.WriteString(component + "Id", id);

            if (name is not null)
                writer.WriteString(component + "Name", name);

            if (dataIndex.HasValue)
                writer.WriteNumber("dataIndex", dataIndex.Value);

            if (dataName is not null)
                writer.WriteString("name", dataName);

            if (dataType is not null)
                writer.WriteString("dataType", dataType);

            if (element is not null)
                writer.WriteString("element", element);

            writer.WriteEndObject();
        }

        using var json = JsonDocument.Parse(stream.ToArray());
        return new(json.RootElement);
    }

    /// <summary>Clones an object query, including component selectors and custom series element selectors.</summary>
    public static EventQuery FromJson(JsonElement query) =>
        query.ValueKind == JsonValueKind.Object ? new(query) : throw new ArgumentException("Expected an object query.", nameof(query));
}
