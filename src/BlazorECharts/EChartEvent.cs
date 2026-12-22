using BlazorECharts.Events;
using BlazorECharts.Runtime;
using Microsoft.AspNetCore.Components;

namespace BlazorECharts;

/// <summary>Subscribes to an event of the <see cref="EChart"/> that contains it, and unsubscribes with it.</summary>
/// <remarks>It renders nothing. The subscription starts when the chart is ready and moves to the new chart when the
/// component creates one, for example after a failure. A failed subscription reaches <see cref="EChart.OnError"/>.
/// <example>
/// <code>
/// &lt;EChart Options="_options" Height="360"&gt;
///     &lt;EChartEvent TEvent="ClickEvent" Event="ChartEvents.Click" Handler="OnClick" /&gt;
/// &lt;/EChart&gt;
/// </code>
/// </example></remarks>
/// <typeparam name="TEvent">The payload type of <see cref="Event"/>. Name it in markup: Razor does not infer it for a
/// handler.</typeparam>
public sealed class EChartEvent<TEvent> : ComponentBase, IAsyncDisposable
{
    private EChartInstance? _instance;
    private string? _name;
    private EventQuery? _query;
    private Task<ChartSubscription<TEvent>>? _subscription;

    [CascadingParameter] private EChart? Owner { get; set; }
    [CascadingParameter] private EChartInstance? Instance { get; set; }

    /// <summary>The event, such as <c>ChartEvents.Click</c> or <c>ZrEvents.MouseMove</c>.</summary>
    [Parameter, EditorRequired] public ChartEvent<TEvent> Event { get; set; } = default!;

    /// <summary>Receives each event; the component of the handler renders after it.</summary>
    [Parameter, EditorRequired] public EventCallback<TEvent> Handler { get; set; }

    /// <summary>Filters the event and limits its rate. A new query of the same content keeps the subscription.</summary>
    [Parameter] public EventQuery? Query { get; set; }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (Owner is null)
            throw new InvalidOperationException("EChartEvent must be placed inside an EChart.");

        if (Event is null)
            throw new InvalidOperationException("EChartEvent.Event is required.");

        if (ReferenceEquals(Instance, _instance) && Event.Name == _name && EventQuery.Same(Query, _query))
            return;

        (_instance, _name, _query) = (Instance, Event.Name, Query);
        _ = SubscribeAsync(Owner, Instance);
    }

    private async Task SubscribeAsync(EChart owner, EChartInstance? instance)
    {
        _ = ReleaseAsync();
        if (instance is null)
            return;

        try
        {
            // The current parameters read and handle each event: neither needs another subscription.
            _subscription = instance
                .SubscribeAsync(new ChartEvent<TEvent>(Event.Name, json => Event.Read(json)), e => InvokeAsync(() => Handler.InvokeAsync(e)), Query)
                .AsTask();
            await _subscription;
        }
        catch (Exception) when (instance.IsDisposed)
        {
            // The chart went away first; the next one gets its own subscription.
        }
        catch (Exception exception)
        {
            await owner.ReportSubscriptionAsync(instance, exception);
        }
    }

    private async Task ReleaseAsync()
    {
        if (_subscription is not { } subscription)
            return;

        _subscription = null;
        try
        {
            await (await subscription).DisposeAsync();
        }
        catch (Exception)
        {
            // A failed subscription is already reported, and a chart or a circuit that ended took its listeners along.
        }
    }

    /// <summary>Removes the subscription.</summary>
    public ValueTask DisposeAsync() => new(ReleaseAsync());
}
