namespace BlazorECharts.Events;

internal enum EventRateKind
{
    Leading,
    Trailing,
    Debounce,
}

/// <summary>How the browser thins out the events of a subscription; zero milliseconds deliver every event.</summary>
internal readonly record struct EventRate(EventRateKind Kind, int Milliseconds)
{
    /// <summary>The name that the browser runtime knows.</summary>
    internal string Edge => Kind switch
    {
        EventRateKind.Trailing => "trailing",
        EventRateKind.Debounce => "debounce",
        _ => "leading",
    };
}
