# Changelog

Changes of the `Qyperion.BlazorECharts` and `Qyperion.BlazorECharts.WordCloud` packages. Both
are released together with the same version; the release notes of each package link to this
file at the release tag.

## Unreleased

- The lowest version of `Microsoft.AspNetCore.Components.Web` is 10.0.16 for `net10.0` and 11.0.1 for
  `net11.0`. The earlier patches bring `Microsoft.Extensions.Validation` with a known vulnerability,
  [GHSA-rqwp-67g9-2w53](https://github.com/advisories/GHSA-rqwp-67g9-2w53). An application that pins
  an older patch raises its own reference.
- A union with an array alternative takes a collection expression: `SymbolSize = [12, 24]`,
  `Position = ["50%", -8]`, `DashArrayX = [1, 0]`, and a data item is a row, `Data = [[1, 320], [2, 410]]`.
  Until now it needed an explicit array such as `new double?[] { 12, 24 }`. `dataset.source` builds
  rows of values. Such a value is enumerable; one that holds another alternative throws.
- The XML documentation says what an option is: `YAxisValueOption.Max` reads "The maximum value of
  axis." instead of only "Gets or sets `max`." The text is the first sentence of the ECharts
  documentation, for 6,700 members. Every browser callback signature describes its purpose, parameters
  and result, for example that the `extent` of a `Max` callback is `{ min, max }` of all the data on
  the axis and that the callback returns the bound. The members of the WordCloud models are described too.
- `EChartEvent` subscribes to an event in markup, inside an `EChart`:
  `<EChartEvent TEvent="ClickEvent" Event="ChartEvents.Click" Handler="OnClick" />`. It unsubscribes with
  itself, follows the chart that replaces a failed one, and its handler renders the component. `EChart`
  takes child content, which receives the `EChartInstance` of a ready chart as a cascading parameter.
- `EChart.Loading` and `LoadingOptions` show the ECharts loading animation, also before the first options.
  A recreated chart shows the animation again.
- `EChart.Group` connects the charts of a page that have the same group.
- `AddECharts()` declares what an application uses on every page: `AddTheme` and `AddLocale` register before the
  first chart, and `AddMap` and `AddSvgMap` name a file that the browser loads when options first use the map,
  without sending it through .NET.
- Events can keep the last one of a burst: `EventQuery.WithThrottle(interval, trailing: true)` delivers
  the latest event that an interval held back, and `EventQuery.WithDebounce(delay)` only the last event
  after a pause. `EventQuery.Throttled(interval, trailing)` and `EventQuery.Debounced(delay)` do so without
  a filter. `WithThrottle(interval)` keeps dropping what follows the first event.
- `EChartInstance.SubscribeAsync` takes an `EventCallback<T>`: the component of the callback renders after
  each event, without `InvokeAsync` and `StateHasChanged`.
- The interop protocol of the browser scripts is 6: a page that kept the scripts of an earlier
  version reports `RuntimeVersionMismatch` and asks for a reload.
- A chart starts with one call to the browser instead of three, and ends with one instead of two and one more
  per subscription, so on Interactive Server a dashboard waits for fewer round trips. Options over 64 KiB or with
  callbacks still follow the chart in a call of their own. When the first options fail, `EChartsError.ChartId` is
  null: the browser has already removed that chart.
- A component or a subscription that is disposed while the circuit loses a reply no longer throws
  `TaskCanceledException`.
- Trees may be deep: options are written up to 512 JSON levels, 250 levels of `children`, instead of
  30 levels of `children`, and `GetOptionAsync` reads as many; it failed beyond about 13.
- Large charts take less work: `DefaultOptions` merge three times faster into 100,000 data items, a data
  item object takes 40% less memory, options with callbacks are no longer copied in the browser, and
  the modules of several callbacks load together. `EventActionValue.From(OptionObject)` no longer builds a
  serializer registry on each call.
- `EChart` reports a failed update once. Until now options that could not be serialized, such as a
  `NaN` in the data, were tried again on every render: with an `OnError` handler of the page, which
  renders the page, the error repeated without end and blocked the circuit or the browser.
- A chart that failed because of its own input starts again with new `Options`, `RawOptions`,
  `DefaultOptions`, `InitOptions` or `Theme`; until now only `InitializeAsync` did that. Failures of
  another kind, such as scripts that did not load, still wait for `InitializeAsync`.
- `FailedContent` no longer renders once with the previous failure when a retry fails.
- With `AutoResize`, the first animation of a chart plays to its end. The first report of the
  container size resized the chart to the size it already had, which ended the animation at once.

## 3.0.0

- Breaking change: the axes of `parallelAxis` are `ParallelAxisValueOption`,
  `ParallelAxisCategoryOption`, `ParallelAxisTimeOption` and `ParallelAxisLogOption`, without
  `Default` in the name (`ParallelAxisDefaultValueOption` and the others). The types serve both an
  axis of `ChartOptions.ParallelAxis` and the template `ParallelCoordinateSystemOption.ParallelAxisDefault`,
  and the old name read as the template only. Rename the type in your code; members and JSON are
  unchanged.
- Breaking change: the text style of a tooltip is `TooltipTextStyleOption` (was
  `AxisTooltipOptionTextStyle`) for `tooltip` and the tooltip of a series, axis, mark and timeline,
  and `ComponentTooltipTextStyleOption` (was `GeoTooltipOptionTextStyle`) for the item tooltip of
  geo, legend, matrix, a toolbox feature and a graphic element. The old names came from the first
  component that used the type. `TextStyle = new() { ... }` compiles as before; code that names the
  type renames it.
- Breaking change: the pair of points of a `markArea` band and of a two-point `markLine` is
  `MarkArea2DDataItemOption` and `MarkLine2DDataItemOption`, as ECharts names them, instead of
  `MarkAreaOptionDataItemAlternative` and `MarkLineOptionDataItemAlternative`. `Create` takes
  `start` and `end`, and the documentation of the types says what the two points are.
- The packages target `net11.0` next to `net10.0`. Each has an assembly and a dependency group per
  framework: an application on .NET 11 gets `Microsoft.AspNetCore.Components.Web` 11.0.0 as the
  lowest version, one on .NET 10 keeps 10.0.0. Both frameworks are verified with Interactive Server
  and WebAssembly applications built from the packages.
- The implicit conversions of union values, of `OneOrMany<T>` and of component variants accept
  `null` for a reference type, so a conditional expression with a null branch, such as
  `Legend = show ? new ScrollableLegendOption() : null` or `BorderColor = dense ? null : "#fff"`,
  compiles without a nullable warning. The null is written as a JSON `null`, like an assigned
  `null`.
- `BarDataItemOption`, `HeatmapDataItemOption`, `GaugeDataItemOption`, `ParallelSeriesDataItemOption`
  and `ChordEdgeItemOption` have a `Tooltip`: the tooltip of one data item or one chord edge, which
  replaces the tooltip of the series for it. ECharts reads it for every series, although its
  documentation lists it only for some.
- With Interactive Server, an `EChart` without `OnError` also writes a failure to the browser
  console, as `[BlazorECharts] <code> during <operation> ...`: until now only `ILogger<EChart>` on the
  server recorded it, and the page showed an empty chart with a clean console. The message of a
  .NET exception is not sent to the browser.
- `DecalObject.DashArrayX` takes a flat `double?[]`, as `DashArrayY` does:
  `DashArrayX = new double?[] { 1, 0 }` instead of `new OneOrMany<double?>?[] { 1, 0 }`.
- The mouse events (`ClickEvent`, `DoubleClickEvent`, `MouseMoveEvent` and the others) have `DataId`:
  the `id` of the data item under the pointer, a number as its text. It identifies the item where
  `DataIndex` and `Name` do not, for example in a treemap, whose indices count the root.
- `EChartsRuntimeOptions.DefaultOptions` and the `DefaultOptions` parameter of `EChart` put options
  under the options of every chart or of one chart, such as a shared toolbox. Objects merge by key,
  every other value of the chart replaces the default, and options with a `BaseOption`, such as a
  timeline, take the defaults there. An application no longer writes shared options into the
  `ChartOptions` of each chart.
- `EChart.FailedContent` shows content inside the container while the chart is `Failed`.
- `EChartInstance.SubscribeAsync` takes a browser function,
  `JsFunction.Module<ChartEventHandlerSignature>(url, export)`: it handles the event in the browser
  with the native event and the native chart, and no call reaches .NET. A handler that has to react
  at once, such as restarting a timeline that ended, no longer waits for a round trip.
- The interop protocol of the browser scripts is 5: a page that kept the scripts of an earlier
  version reports `RuntimeVersionMismatch` and asks for a reload.

## 2.0.0

- Breaking change: `ChartBrushCursorOption.BrushType` and `BrushMode`, the brush option of
  `TakeGlobalCursorAction` and `GlobalCursorTakenEvent`, have the types of `BrushOption.BrushType`
  and `BrushOption.BrushMode`: `BrushTypeUncertain?` and `BrushMode?` instead of
  `EventActionValue?` and `string?`. The values of a `BrushOption` pass to the cursor as they are,
  and a misspelled mode, such as `"singel"`, throws `ArgumentException` at the assignment.
  Assigning a string or `false` compiles as before; code that read the value with
  `TryGetString` uses `TryGet`.
- `EChart.Height` and `EChart.Width` size the chart container with a CSS length, such as `360px`,
  `50vh` or `100%`; a number without a unit is pixels. They follow `Style` in the `style`
  attribute and win over a height or width there. A value with `;` throws
  `InvalidOperationException`.
- The `ArgumentException` of an event or action payload field names the model and property, such
  as `ChartBrushSelectArea.BrushMode: expected single|multiple; received "singel".`
  `ChartFinder.Select`, `ChartFinder.And`, `ChartResizeOptions` and `ChartLoadingOptions` name their
  parameter or property the same way.
- `GraphEdgeLineStyleOption.Color` explains that `"source"` and `"target"` take the node color from
  the series or the node's category, not from the node's own `itemStyle.color`, and that a
  category per node colors the edges per node.

## 1.2.0

- The `ArgumentException` of a literal union names the union, the rejected value, the accepted
  literals and the other alternatives, such as `ZRFontWeight: "600" is not one of "lighter",
  "bolder", "normal" or "bold". The union also accepts a number. Pass 600 as a number, not a
  string.` The literal properties of `Qyperion.BlazorECharts.WordCloud` name their model and
  member the same way.
- Serializing a built-in model with a context that has none, such as
  `new EChartsSerializationContext()`, names `OptionMetadata.CreateContext()` in the error; a
  model of another assembly names the registration of its extension. The new
  [Test options without a browser](docs/options.md#test-options-without-a-browser) section shows
  how a unit test serializes options with the built-in, WordCloud and custom data metadata.
- `ChartBrushCursorOption.BrushType`, the brush option of `TakeGlobalCursorAction`, accepts only
  the brush types of ECharts: `"rect"`, `"polygon"`, `"lineX"`, `"lineY"`, `"auto"` and `false`.
  A misspelled type used to pass and failed in the browser when the user started a brush; it now
  throws `ArgumentException` at the assignment. The error of an event or action payload field
  shows the rejected value, such as `received "linex"`, instead of its JSON kind.
- `ZrEvents` subscribes to the pointer events of the chart's ZRender surface: `Click`,
  `DoubleClick`, `MouseDown`, `MouseUp`, `MouseMove`, `MouseWheel` and `ContextMenu`, with the
  `ZrEvent` payload (position, button, modifier keys, wheel delta). They arrive also where ECharts
  raises no component event, such as on a brush selection, and move to the new chart when
  `InitOptions` recreate it, like other subscriptions. See
  [ZRender events](docs/events.md#zrender-events). The brush period picker example selects a month
  with a click.
- The interop protocol of `runtime-loader.js` is 4: a page that kept the scripts of an earlier
  version reports `RuntimeVersionMismatch` and asks for a reload.

## 1.1.0

- `Qyperion.BlazorECharts.WordCloud` uses [`@qyperion/echarts-wordcloud`](https://github.com/Qyperion/echarts-wordcloud)
  3.0.0, a fork of echarts-wordcloud for ECharts 6 that carries the lifecycle fixes of the 1.0.0
  build. The package no longer ships a locally patched echarts-wordcloud 2.1.0, and
  `WordCloudExtension.Version` is `3.0.0`.
- `WordCloudSeriesOption.RandomSeed` repeats the layout for the same seed and container size.
- `WordCloudSeriesOption.Z` and `Zlevel` apply to the words; 1.0.0 left them out because
  echarts-wordcloud 2.1.0 ignored them. A `visualMap` with an `opacity` channel sets the opacity
  of the words.

## 1.0.0

First release.

- Typed C# models for the documented Apache ECharts 6.1.0 options, events, actions and chart
  methods, with unions and arrays that keep the JSON shape ECharts expects.
- The `EChart` component for Interactive Server, Interactive WebAssembly, Interactive Auto and
  standalone WebAssembly, including trimmed and AOT-compiled WebAssembly.
- The pinned ECharts 6.1.0 module as a static web asset: no npm, CDN or `<script>` tag.
- JavaScript callbacks from your own ES modules or, as an opt-in, inline functions.
- PNG, JPEG and SVG exports that wait until the chart is stable.
- `Qyperion.BlazorECharts.WordCloud`: the echarts-wordcloud 2.1.0 series adapted to ECharts 6.1.0
  with a local lifecycle patch.
