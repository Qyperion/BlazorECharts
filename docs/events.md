# Events and actions

ECharts reports user interaction and chart changes as events and accepts actions that change the
chart state. `ChartEvents` lists the documented ECharts 6.1.0 events with typed payloads; every
documented action has a typed model deriving from `ChartAction`.

## Subscribe

Put an `EChartEvent` inside the chart. It subscribes when the chart is ready and unsubscribes when it
is removed:

<!-- snippet: Guides.Events.Subscribe -->
```razor
<EChart Options="_options" Height="360">
    <EChartEvent TEvent="ClickEvent" Event="ChartEvents.Click" Handler="e => _selected = e.Name" />
</EChart>
<p>@_selected</p>

@code {
    private readonly ChartOptions _options = new()
    {
        XAxis = new XAxisCategoryOption { Data = ["A", "B", "C"] },
        YAxis = new YAxisValueOption(),
        Series = new BarSeriesOption { Name = "Votes", Data = [5, 8, 3] },
    };

    private string? _selected;
}
```

- `TEvent` is the payload type of the event: `ClickEvent` for `ChartEvents.Click`, `ZrEvent` for
  `ZrEvents`. Razor does not infer it for a handler.
- The handler may be synchronous or return `Task`, and its component renders after each event, as
  after `@onclick`.
- `Query` [filters and limits](#filter-and-throttle) the events. A query written in markup with the
  same content keeps the subscription.
- A subscription that fails reaches [`OnError`](errors.md#onerror) with the operation `subscribe`.

Other components inside an `EChart` receive its `EChartInstance` as a cascading parameter once the
chart is ready, so a component of your own can work with the chart around it.

### Subscribe in code

`SubscribeAsync` attaches a native listener and returns a `ChartSubscription<TEvent>`. Use it for a
chart from `CreateInstanceAsync`, or when code decides what to listen to. No listener exists until
you subscribe; dispose the subscription when you no longer need it.

<!-- snippet: Guides.Events.SubscribeAsync -->
```razor
@implements IAsyncDisposable

<EChart Options="_options" Style="height:360px" OnReady="SubscribeAsync" />
<p>@_selected</p>

@code {
    private readonly ChartOptions _options = new()
    {
        XAxis = new XAxisCategoryOption { Data = ["A", "B", "C"] },
        YAxis = new YAxisValueOption(),
        Series = new BarSeriesOption { Name = "Votes", Data = [5, 8, 3] },
    };

    private ChartSubscription? _click;
    private string? _selected;

    private async Task SubscribeAsync(EChartInstance chart)
    {
        _click = await chart.SubscribeAsync(ChartEvents.Click, e => InvokeAsync(() =>
        {
            _selected = $"{e.SeriesName}: {e.Name}";
            StateHasChanged();
        }));
    }

    public async ValueTask DisposeAsync()
    {
        if (_click is not null)
            await _click.DisposeAsync();
    }
}
```

- The handler returns `Task` and runs outside the chart's command queue, so it can await other
  chart calls. Wrap UI changes in `InvokeAsync` and call `StateHasChanged`.
- An `EventCallback<T>` is a handler too, for example
  `EventCallback.Factory.Create<ClickEvent>(this, OnClick)` or a parameter of your component. Its
  component renders after each event, without `InvokeAsync` and `StateHasChanged`.
- Each subscription is independent. `ReplaceHandler` swaps the handler, of the same payload type,
  without a new native listener.
- When the chart is [recreated](updates.md#themes-and-init-options), live subscriptions attach
  to the new chart. Disposing the chart or the component releases its subscriptions.
- A handler that throws is reported on the container's `blazorecharts:error` DOM event with the
  code `EventHandlerFailed` and logged at `Error`, with a rate limit (see
  [errors](errors.md#onerror)).

## Filter and throttle

`EventQuery` is the ECharts event query, evaluated by ECharts itself. `Component("series.bar")`
filters by component type; `Select` builds an object query from component and data selectors;
`FromJson` passes any query object.

A query also limits the rate of its events. The browser applies the limit, so a dropped event costs
no call to .NET:

| Query | Delivers |
|---|---|
| `WithThrottle(interval)` | the first event, then at most one per interval; the last one may be dropped |
| `WithThrottle(interval, trailing: true)` | the same, and at the end of an interval the latest event it held back |
| `WithDebounce(delay)` | only the last event of a burst, once none followed for the delay |

`EventQuery.Throttled` and `EventQuery.Debounced` do the same without a filter. Use a trailing
throttle or a debounce for `datazoom` and `brushselected`, where the final event carries the
result. Do not read that result from `GetOptionAsync`: it returns the whole option with all data,
which on Interactive Server soon exceeds the
[message size](render-modes.md#message-size-on-interactive-server) and throws `ResultTooLarge`.
An event that still waits is dropped when the subscription is disposed or the chart is recreated.

<!-- snippet: Guides.Events.Query -->
```csharp
// Only clicks on the series named "Votes".
await using var votes = await chart.SubscribeAsync(ChartEvents.Click, e => Task.CompletedTask,
    EventQuery.Select(component: "series", name: "Votes"));

// At most one delivery per 200 ms; intermediate events are dropped.
await using var moves = await chart.SubscribeAsync(ChartEvents.MouseMove, e => Task.CompletedTask,
    EventQuery.Component("series").WithThrottle(TimeSpan.FromMilliseconds(200)));

// Follows a drag at the same rate and always delivers the final range.
await using var zoom = await chart.SubscribeAsync(ChartEvents.DataZoom, e => Task.CompletedTask,
    EventQuery.Throttled(TimeSpan.FromMilliseconds(200), trailing: true));

// Only the final range, once the drag has rested for 300 ms.
await using var zoomed = await chart.SubscribeAsync(ChartEvents.DataZoom, e => Task.CompletedTask,
    EventQuery.Debounced(TimeSpan.FromMilliseconds(300)));
```

### Event rate on Interactive Server

On Interactive Server every delivered event is a separate message from the browser to the
server, with no batching. Pointer events fire at the frame rate, and a brush with the ECharts
defaults (`throttleType: 'fixRate'`, `throttleDelay: 0`) sends `brushselected` with every
selected index on each pointer move. Deliveries of one subscription are not queued: when a
handler awaits, the next event can start the handler again.

- Subscribe only to the events you handle, and limit pointer events with `WithThrottle` or
  `WithDebounce`.
- Debounce the brush in its options: ECharts then computes one selection when the pointer rests,
  instead of one per pointer move.
- Serialize slow handlers yourself:

<!-- snippet: Guides.Events.ServerRate -->
```csharp
// One brushselected event after the pointer rests for 300 ms, instead of one per pointer move.
options.Brush = new BrushOption { ThrottleType = "debounce", ThrottleDelay = 300 };

// Deliveries of one subscription can overlap at every await: handle them one at a time.
var gate = new SemaphoreSlim(1, 1);
var selection = await chart.SubscribeAsync(ChartEvents.BrushSelected, async e =>
{
    await gate.WaitAsync();
    try
    {
        await saveAsync(e);
    }
    finally
    {
        gate.Release();
    }
});
```

A payload over the [message size limit](render-modes.md#message-size-on-interactive-server) is not
delivered: the container raises `EventTooLarge` instead.

## Handle an event in the browser

A .NET handler costs one call from the browser per event, and with Interactive Server that call
crosses the network. A browser function handles the event where it happens: it receives the native
ECharts event and the native chart, and no call reaches .NET. Use it where the round trip is too
slow or the handler needs the chart at once.

<!-- snippet: Guides.Events.BrowserHandler -->
```csharp
await using var restart = await chart.SubscribeAsync(
    ChartEvents.TimelinePlayChanged,
    JsFunction.Module<ChartEventHandlerSignature>("js/chart-handlers.js", "restartAtEnd"));
```

```js
// wwwroot/js/chart-handlers.js
// Play on the last step of a timeline without a loop starts again from the first step.
export function restartAtEnd(event, chart) {
  const timeline = chart.getOption().timeline[0];
  if (event.playState && timeline.currentIndex >= timeline.data.length - 1) {
    chart.dispatchAction({ type: 'timelineChange', currentIndex: 0 });
    chart.dispatchAction({ type: 'timelinePlayChange', playState: true });
  }
}
```

The function is a [module export](functions.md) under the same rules as an option callback; an
inline function needs `AllowInlineJavaScript`. It runs inside the native event dispatch, like a
listener of `chart.on`, and outside the command queue of the chart: what it changes on the native
chart is not ordered with your .NET calls. A query and a throttle apply as for a .NET handler.
Its exception, or the rejection of a promise it returns, raises `EventHandlerFailed` on the
[browser error event](errors.md#browser-error-event). Dispose the subscription to remove the
listener; it follows the chart through a recreation.

## ZRender events

`ZrEvents` subscribes to the pointer events of the chart's ZRender surface, `chart.getZr()`:
`Click`, `DoubleClick`, `MouseDown`, `MouseUp`, `MouseMove`, `MouseWheel` and `ContextMenu`.
ZRender raises them anywhere on the chart, also where ECharts raises no component event: on the
cover of a brush selection, above a bar or on the empty plot. The `ZrEvent` payload has the
position relative to the chart container (`OffsetX`, `OffsetY`), the mouse `Button`, the modifier
keys, `WheelDelta`, `ByTouch` and `HasTarget`, which tells whether the pointer is over a chart
element. Map the position to data with `ContainPixelAsync` and `ConvertFromPixelAsync`:

<!-- snippet: Guides.Events.Zr -->
```csharp
// A click anywhere on the chart: also on a brush selection or above a bar, where ECharts raises no series click.
await using var clicks = await chart.SubscribeAsync(ZrEvents.Click, async e =>
{
    if (!await chart.ContainPixelAsync(ChartFinder.Select("grid", index: 0), [e.OffsetX, e.OffsetY]))
        return;

    ChartPixelValue category = await chart.ConvertFromPixelAsync(ChartFinder.Select("xAxis", index: 0), e.OffsetX);
    Console.WriteLine($"Category {category.Scalar}");
});

// Pointer moves arrive often: throttle them.
await using var moves = await chart.SubscribeAsync(ZrEvents.MouseMove, e => Task.CompletedTask,
    EventQuery.Throttled(TimeSpan.FromMilliseconds(100)));
```

- ZRender drops a `Click` that ends a drag of more than 4 pixels, such as a brush selection.
- A ZRender event takes no query: `SubscribeAsync` throws `ArgumentException` for one.
  `EventQuery.Throttled` and `EventQuery.Debounced` set only the rate.
- Like other subscriptions, ZRender subscriptions move to the new chart when it is
  [recreated](updates.md#themes-and-init-options).
- Event names that start with `zr:` are ZRender events, also in a `ChartEvent<T>` of your own.

The [brush period picker](https://qyperion.github.io/BlazorECharts/examples/brush-period-picker)
example selects a month with a click while the brush is active.

## Payloads

Payload properties are the documented fields of the event. A field that the event did not include
is `null`; an index of `null` does not mean zero. Indices such as `SeriesIndex` and `DataIndex` are
`int?`; other numbers are `double?`. Fields with several possible shapes are
`EventActionValue`, read with `TryGetNumber`, `TryGetString`, `TryGetNumbers`, `TryGetStrings` and
similar methods. Actions take such a field as a number, a string, a boolean, a `double[]` or a
`string[]`: `SeriesId = new[] { "a", "b" }` selects two series.
`Raw` holds the complete payload as JSON, including fields without a typed member.

<!-- snippet: Guides.Events.Raw -->
```csharp
await using var brush = await chart.SubscribeAsync(ChartEvents.BrushSelected, e =>
{
    JsonElement payload = e.Raw;   // the complete serializable payload, unknown fields included
    Console.WriteLine(payload.GetRawText());
    return Task.CompletedTask;
});

// An event without a typed descriptor, for example one emitted by an extension.
var custom = new ChartEvent<JsonElement>("productselected", json => json);
await using var selected = await chart.SubscribeAsync(custom, json => Task.CompletedTask);
```

`ChartEvent<T>` with your own reader subscribes to any event name, for example events of an
extension. ECharts emits lowercase event names.

To identify the item of a mouse event, read `DataId`, the `id` that you gave the data item. `Data`
holds the item as it was written, with the
[fields you added](options.md#unset-null-and-unknown-fields). `DataIndex` of a tree, treemap or
sunburst series is the position of the node in the whole tree, where treemap and sunburst count
their root first; it is not an index into `Data`.

<!-- snippet: Guides.Events.DataItem -->
```csharp
await using var click = await chart.SubscribeAsync(ChartEvents.Click, e =>
{
    // The id of the data item; its other fields are in Data.
    if (e.DataId is { } id && e.Data is { Json: var item } && item.TryGetProperty("note", out var note))
        Console.WriteLine($"Clicked {id}: {note}");

    return Task.CompletedTask;
});
```

### Browser objects in payloads

Some events carry browser objects, such as tree nodes or DOM events. They are not JSON: the payload
lists them in `NativeReferences` as `{ path, reference }` entries, valid until the handler
completes. Retain one with `EChartsRuntime.RetainReferenceAsync` to keep it, and dispose the
returned reference when done:

<!-- snippet: Guides.Events.Retain -->
```csharp
await using var roots = await chart.SubscribeAsync(ChartEvents.TreemapRootToNode, async e =>
{
    foreach (var entry in e.NativeReferences.EnumerateArray())
    {
        // Native values are valid only during the handler unless they are retained.
        kept.Add(await runtime.RetainReferenceAsync(entry.GetProperty("reference")));
    }
});
```

## Dispatch actions

<!-- snippet: Guides.Events.Actions -->
```csharp
await chart.DispatchActionAsync(new HighlightAction { SeriesIndex = 0, DataIndex = 2 });
await chart.DispatchActionAsync(new ShowTipAction { SeriesIndex = 0, DataIndex = 2 });
await chart.DispatchActionAsync(new LegendToggleSelectAction { Name = "Votes" });

// The native settings object: silent dispatch, flushed immediately.
await chart.DispatchActionAsync(new DispatchActionOptions(new DownplayAction { SeriesIndex = 0 }) { Silent = true, Flush = true });
```

Actions enter the same ordered queue as updates. `DispatchActionAsync(action, silent)` is the
legacy boolean overload. An action's typed properties are its documented payload; other fields go
into `AdditionalProperties`. To dispatch an action of an extension, derive from `ChartAction` and
register its writer as for [custom series types](extensions.md#custom-series-types).

Notes on specific actions in ECharts 6.1.0:

- `DragNodeAction` moves a **Sankey** node; it is not a graph-node drag.
- `FocusNodeAdjacencyAction` and `UnfocusNodeAdjacencyAction` emit their events but no longer
  change graph emphasis. Use `Emphasis.Focus = "adjacency"` on the graph series instead.
- `ShowTipAction` and `HideTipAction` deliver `ChartEvents.ShowTip` and `ChartEvents.HideTip`.
  Subscribe before dispatching.

`MakeActionFromEventAsync` turns an event payload into the matching action payload.
`TriggerAsync` and `TriggerWithContextAsync` raise an event on the chart, as the native `trigger`
and `triggerWithContext`.

## Connected charts

Connected charts share tooltips, highlights, legend selection and data zoom, and can be
[exported together](export.md#connected-charts). Give the components the same `Group`:

<!-- snippet: Guides.Events.Group -->
```razor
<EChart Options="Temperature" Height="240" Group="weather" />
<EChart Options="Rain" Height="240" Group="weather" />
```

A new `Group` moves the chart to that group, and `null` takes it out. In code, connect the charts
themselves:

<!-- snippet: Guides.Events.Connect -->
```csharp
string group = await runtime.ConnectAsync([first, second]);

// Tooltips, highlights and data zoom now follow each other.
await runtime.DisconnectAsync(group);
```

`ConnectAsync(string group)` connects the charts whose `SetGroupAsync` set that group. Charts of
different components and runtime instances on one page can be connected. Disconnecting stops the
sharing and keeps the group membership; disposing a chart removes it from its group.
