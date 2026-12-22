using System.Globalization;
using System.Text.Json;
using BlazorECharts.Options;
using BlazorECharts.Runtime;
using BlazorECharts.Serialization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

namespace BlazorECharts;

/// <summary>An interactive ECharts container. The host selects the Blazor render mode.</summary>
public sealed class EChart : ComponentBase, IAsyncDisposable
{
    private ElementReference _element;
    private readonly ChartLifecycle _lifecycle;

    private sealed class Resources(int generation)
    {
        internal readonly int Generation = generation;
        internal EChartInstance? Allocated;
        internal EChartInstance? Published;

        // The first options are on their way to the browser. UpdateAsync calls made meanwhile follow them, before newer parameters.
        internal bool OptionsSent;
        internal Action<EChartInstance>? AfterOptions;
        internal string? Observation;
        internal DotNetObjectReference<ChartLifecycle>? Callback;
        internal Task? Cleanup;
        internal bool Retiring;

        // Parameters wait for a free queue slot or for a hidden container to be shown.
        internal bool Deferred;
        internal bool AwaitingContainer;

        internal ChartOptions? AcceptedTyped;
        internal ChartOptions? AcceptedDefaults;
        internal JsonElement? AcceptedRaw;
        internal string? AcceptedTheme;
        internal string? AcceptedInit;
        internal bool AcceptedAutoResize;
        internal string? AcceptedGroup;

        // The JSON of the shown overlay; null while none is shown.
        internal string? AcceptedLoading;

        // The failures that OnError was handling when it rendered the input of this generation.
        internal EChartsError[] Handling = [];
    }

    // The input that a generation failed with; other input starts the next generation.
    private sealed record FailedInput(ChartOptions? Typed, JsonElement? Raw, ChartOptions? Defaults, string? Init, string? Theme);

    private Resources? _resources;
    private Task? _retirement;
    private EChartsError? _failure;
    private FailedInput? _failedInput;
    private bool _recovers;

    // OnError calls in progress. Input that a handler renders fails without a second report of the same failure:
    // the handler renders the page again, and options built in markup are a new object in every render.
    private readonly List<EChartsError> _handling = [];
    private EChartsError[] _recoveryHandling = [];
    private Task? _initialization;
    private Task? _disposal;
    private Task? _allocation;
    private bool _rendered;
    private string? _style;
    private TaskCompletionSource? _parametersSet;

    [Inject] private EChartsRuntime Runtime { get; set; } = default!;
    [Inject] private IServiceProvider ServiceProvider { get; set; } = default!;

    private ILogger? _logger;

    private ILogger Logger => _logger ??= ServiceProvider.GetService<ILogger<EChart>>() ?? NullLogger<EChart>.Instance;

    /// <summary>Typed options. A new reference applies automatically; mutations require UpdateAsync. Mutually exclusive
    /// with RawOptions.</summary>
    [Parameter] public ChartOptions? Options { get; set; }

    /// <summary>A JSON object applied when its identity changes. Mutually exclusive with Options.</summary>
    [Parameter] public JsonElement? RawOptions { get; set; }

    /// <summary>Native initialization options.</summary>
    [Parameter] public ChartInitOptions InitOptions { get; set; } = new();

    /// <summary>Native setOption settings captured with each accepted parameter update.</summary>
    [Parameter] public SetOptionOptions UpdateOptions { get; set; } = new();

    /// <summary>The registered theme name used during initialization.</summary>
    [Parameter] public string? Theme { get; set; }

    /// <summary>Whether a ResizeObserver resizes the initialized chart; a change applies to the current chart. Initial
    /// sizing is always observed.</summary>
    [Parameter] public bool AutoResize { get; set; } = true;

    /// <summary>CSS classes applied to the chart container.</summary>
    [Parameter] public string? Class { get; set; }

    /// <summary>CSS style applied to the chart container. Give the container a nonzero height here, with
    /// <see cref="Height"/> or with <see cref="Class"/>.</summary>
    [Parameter] public string? Style { get; set; }

    /// <summary>The CSS height of the chart container, such as <c>360px</c>, <c>50vh</c> or <c>calc(100vh - 4rem)</c>;
    /// a number without a unit is pixels.</summary>
    /// <remarks>It follows <see cref="Style"/> in the <c>style</c> attribute, so it wins over a height there.</remarks>
    [Parameter] public string? Height { get; set; }

    /// <summary>The CSS width of the chart container, such as <c>600px</c> or <c>50%</c>; a number without a unit is
    /// pixels.</summary>
    /// <remarks>It follows <see cref="Style"/> in the <c>style</c> attribute, so it wins over a width there.</remarks>
    [Parameter] public string? Width { get; set; }

    /// <summary>Other HTML attributes of the chart container, such as <c>id</c>, <c>data-*</c> or
    /// <c>aria-describedby</c>.</summary>
    /// <remarks><c>class</c> and <c>style</c> bind to <see cref="Class"/> and <see cref="Style"/>;
    /// <c>data-chart-state</c> is reserved.
    /// When <c>ChartOptions.Aria</c> enables labels, ECharts sets <c>role</c> and <c>aria-label</c> on the container
    /// and overwrites attributes of those names.</remarks>
    [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    /// <summary>Options that this chart puts under <see cref="Options"/> or <see cref="RawOptions"/>, such as a toolbox
    /// shared by the charts of an application. Null uses <see cref="EChartsRuntimeOptions.DefaultOptions"/>; an empty
    /// object uses none.</summary>
    /// <remarks>Objects merge by key; every other value of the chart, also an array or <c>null</c>, replaces the
    /// default. Options with a <c>baseOption</c>, such as a timeline, take the defaults there. A new reference applies
    /// automatically; mutations require UpdateAsync.</remarks>
    [Parameter] public ChartOptions? DefaultOptions { get; set; }

    /// <summary>Whether the ECharts loading animation covers the chart, for example while its data loads.</summary>
    /// <remarks>It also shows before the first <see cref="Options"/>: the chart is created for it, and
    /// <see cref="OnReady"/> still follows the first options.</remarks>
    [Parameter] public bool Loading { get; set; }

    /// <summary>The text and look of the <see cref="Loading"/> animation; null uses the ECharts defaults.</summary>
    [Parameter] public ChartLoadingOptions? LoadingOptions { get; set; }

    /// <summary>The group that the chart joins. Charts of a page with the same group share tooltips, highlights, legend
    /// selection and data zoom.</summary>
    /// <remarks>The component connects the group, as <see cref="EChartsRuntime.ConnectAsync(string, CancellationToken)"/>
    /// does. Null or an empty name leaves the group.</remarks>
    [Parameter] public string? Group { get; set; }

    /// <summary>Components that belong to the chart, such as <see cref="EChartEvent{TEvent}"/>, rendered after its
    /// container.</summary>
    /// <remarks>They receive this component and, while the chart is ready, its <see cref="EChartInstance"/> as cascading
    /// parameters.</remarks>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    /// <summary>Content shown inside the container while <see cref="State"/> is <see cref="ChartState.Failed"/>, in
    /// place of the chart that could not be drawn. It receives the failure.</summary>
    [Parameter] public RenderFragment<EChartsError>? FailedContent { get; set; }

    /// <summary>Invoked once for a successfully initialized generation, after initial setOption. Does not imply stable
    /// layout.</summary>
    [Parameter] public EventCallback<EChartInstance> OnReady { get; set; }

    /// <summary>Receives initialization and browser operation failures. Explicit awaited calls also reject.</summary>
    [Parameter] public EventCallback<EChartsError> OnError { get; set; }

    /// <summary>Gets the component's current lifecycle state.</summary>
    public ChartState State => _lifecycle.State;

    internal int Generation => _lifecycle.Generation;

    /// <summary>Gets the current native handle, or null before allocation or after cleanup.</summary>
    /// <remarks>The component owns this handle and disposes it with itself. Disposing it elsewhere, directly or through
    /// <see cref="EChartsRuntime.DisposeChartAsync(EChartInstance, CancellationToken)"/>, moves the component to
    /// <see cref="ChartState.Failed"/> with a <c>ChartDisposed</c> error; <see cref="InitializeAsync"/> creates a new
    /// handle.</remarks>
    public EChartInstance? Instance => _resources?.Published;

    // Disposal and State must work even when the renderer rejected the parameters before OnInitialized.
    /// <summary>Creates the component; the renderer supplies its parameters.</summary>
    public EChart() => _lifecycle = new((error, level) => NotifyErrorAsync(error, level, []), () => DisposeAsync().AsTask());

    // Written in C# rather than Razor: Razor-generated code names the absolute source path, which the PDB embeds.
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.AddMultipleAttributes(1, AdditionalAttributes);
        builder.AddAttribute(2, "class", Class);
        builder.AddAttribute(3, "style", _style);
        builder.AddAttribute(4, "data-chart-state", State);
        builder.AddElementReferenceCapture(5, element => _element = element);

        // The failed chart is disposed by now and a retry renders first: ECharts never shares the container with this content.
        if (State == ChartState.Failed && FailedContent is not null && _failure is not null)
            builder.AddContent(6, FailedContent, _failure);

        builder.CloseElement();
        if (ChildContent is null)
            return;

        builder.OpenComponent<CascadingValue<EChart>>(7);
        builder.AddComponentParameter(8, nameof(CascadingValue<EChart>.Value), this);
        builder.AddComponentParameter(9, nameof(CascadingValue<EChart>.IsFixed), true);
        builder.AddComponentParameter(10, nameof(CascadingValue<EChart>.ChildContent), (RenderFragment)BuildChildContent);
        builder.CloseComponent();
    }

    private void BuildChildContent(RenderTreeBuilder builder)
    {
        builder.OpenComponent<CascadingValue<EChartInstance?>>(0);
        builder.AddComponentParameter(1, nameof(CascadingValue<EChartInstance?>.Value), State == ChartState.Ready ? Instance : null);
        builder.AddComponentParameter(2, nameof(CascadingValue<EChartInstance?>.ChildContent), ChildContent);
        builder.CloseComponent();
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (Options is not null && RawOptions is not null)
            throw new InvalidOperationException("EChart.Options and EChart.RawOptions are mutually exclusive. Supply only one input.");

        if (RawOptions is { ValueKind: not JsonValueKind.Object })
            throw new InvalidOperationException("EChart.RawOptions must be a JSON object.");

        ArgumentNullException.ThrowIfNull(InitOptions);
        ArgumentNullException.ThrowIfNull(UpdateOptions);
        _style = ContainerStyle(Style, CssLength(nameof(Width), Width), CssLength(nameof(Height), Height));
        _parametersSet?.TrySetResult();
        _parametersSet = null;
        if (Instance is not null && State is ChartState.Initializing or ChartState.Ready)
            AcceptParameters();

        if (State == ChartState.Failed && HasInput && _failedInput is { } failed && !IsCurrentInput(failed))
        {
            _recovers = true;
            _recoveryHandling = [.. _handling];
        }
    }

    private bool IsCurrentInput(FailedInput input) =>
        ReferenceEquals(input.Typed, Options)
        && Nullable.Equals(input.Raw, RawOptions)
        && ReferenceEquals(input.Defaults, Defaults)
        && input.Theme == Theme
        && input.Init == InitText();

    // Null for init options that cannot be serialized.
    private string? InitText()
    {
        try
        {
            return PrepareInit().GetRawText();
        }
        catch (Exception exception) when (exception is OptionSerializationException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? CssLength(string parameter, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        value = value.Trim();
        if (value.Contains(';'))
            throw new InvalidOperationException($"EChart.{parameter} is one CSS length, such as 360px, 50vh or 100%; received \"{value}\".");

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pixels) && double.IsFinite(pixels)
            ? value + "px"
            : value;
    }

    private static string? ContainerStyle(string? style, string? width, string? height)
    {
        if (width is null && height is null)
            return style;

        var declarations = new List<string>(3);
        if (style?.Trim().TrimEnd(';') is { Length: > 0 } own)
            declarations.Add(own);

        if (width is not null)
            declarations.Add("width:" + width);

        if (height is not null)
            declarations.Add("height:" + height);

        return string.Join(';', declarations);
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        _rendered = RendererInfo.IsInteractive;
        var recovers = _recovers && State == ChartState.Failed;
        _recovers = false;
        if (_rendered && CanCreate && (State == ChartState.NotInitialized || recovers))
        {
            var attemptGeneration = Generation + 1;
            try
            {
                await InitializeAsync();
            }
            catch when (_lifecycle.FailedGeneration >= attemptGeneration || _disposal is not null)
            {
                // Reported by that attempt, even if OnError retried it.
            }
        }
    }

    private bool HasInput => Options is not null || RawOptions is not null;

    // The loading animation needs a chart, not options.
    private bool CanCreate => HasInput || Loading;

    private ChartOptions? Defaults => DefaultOptions ?? Runtime.DefaultOptions;

    /// <summary>Waits for initialization, or explicitly retries a failed generation. Cancellation stops this waiter
    /// only.</summary>
    /// <remarks>May be called from any thread, for example a retry timer: the work runs on the component's dispatcher.</remarks>
    public ValueTask InitializeAsync(CancellationToken cancellationToken = default) =>
        new(InvokeAsync(() => InitializeOnRendererAsync(cancellationToken).AsTask()));

    private ValueTask InitializeOnRendererAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposal is not null, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_retirement is { IsCompleted: false })
            return new(RetryAfterCleanupAsync(_retirement, cancellationToken));

        if (State == ChartState.Ready)
            return ValueTask.CompletedTask;

        if (_rendered && CanCreate && State is ChartState.NotInitialized or ChartState.Failed)
        {
            var generation = _lifecycle.Begin();
            var allocation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _allocation = allocation.Task;
            _resources = new(generation) { Handling = _recoveryHandling };
            _recoveryHandling = [];
            _failedInput = null;
            _initialization = InitializeCoreAsync(_resources, _lifecycle.Token, allocation);
        }

        return new((_initialization ?? _lifecycle.Ready).WaitAsync(cancellationToken));
    }

    private async Task RetryAfterCleanupAsync(Task retirement, CancellationToken cancellationToken)
    {
        await retirement.WaitAsync(cancellationToken);
        await InitializeAsync(cancellationToken);
    }

    private async Task InitializeCoreAsync(Resources owner, CancellationToken cancellationToken, TaskCompletionSource allocation)
    {
        var generation = owner.Generation;
        var usesInput = false;
        try
        {
            await InvokeAsync(StateHasChanged);
            Runtime.UseAssets(Assets);
            await Runtime.InitializeAsync(cancellationToken);
            await WaitForParametersAsync(() => CanCreate, cancellationToken);

            owner.Observation = Guid.NewGuid().ToString("N");
            owner.Callback = DotNetObjectReference.Create(_lifecycle);
            owner.AcceptedAutoResize = AutoResize;
            usesInput = true;
            AcceptCreation(owner);
            var option = HasInput ? PrepareInput() : null;
            owner.OptionsSent = option is not null;
            var (instance, applied) = await Runtime.MountInstanceAsync(
                new(owner.Observation, AutoResize, generation),
                _element,
                owner.Callback,
                InitOptions,
                Theme,
                option,
                UpdateOptions,
                cancellationToken);
            owner.OptionsSent = applied;
            while (instance is null)
            {
                await _lifecycle.Size.WaitAsync(cancellationToken);
                await WaitForParametersAsync(() => CanCreate, cancellationToken);
                AcceptCreation(owner);
                instance = await Runtime.TryCreateObservedInstanceAsync(_element, InitOptions, Theme, owner.Observation, cancellationToken);
                if (instance is not null)
                    break;

                // Size may disappear during a Server round trip. Re-arm and recheck atomically in JS.
                _lifecycle.ResetSize();
                if (await Runtime.CheckChartSizeAsync(owner.Observation))
                    await _lifecycle.ContainerReady(generation);
            }

            owner.Allocated = instance;
            instance.Disposing = () => _ = ObserveExternalDisposalAsync(owner);
            instance.WaitForReadiness(_lifecycle.Ready, generation);
            while (!HasInput)
            {
                AcceptLoading(owner, instance, initial: true);
                await ParametersSetAsync(cancellationToken);
            }

            // Initial application bypasses the public readiness wait and uses the same command transport.
            ValueTask initial;
            if (applied)
                initial = instance.AcceptInitialOptionAsync();
            else
            {
                AcceptInput(owner);
                initial = instance.SetInitialOptionAsync(PrepareInput(), UpdateOptions, cancellationToken);
            }

            // Publish only after reserving the first queue slot. Public commands must never block the initial apply on Ready.
            if (applied)
                owner.AfterOptions?.Invoke(instance);

            owner.Published = instance;
            await initial;
            cancellationToken.ThrowIfCancellationRequested();
            if (!_lifecycle.IsCurrent(generation))
                throw new OperationCanceledException(cancellationToken);

            _lifecycle.Complete(generation, instance);
            AcceptParameters();
        }
        catch (Exception exception)
        {
            var affectedChart = owner.Allocated?.Id;
            owner.Allocated?.FailPendingCommands(exception);
            try
            {
                await CleanupAsync(owner);
            }
            catch (Exception cleanup)
            {
                exception = new AggregateException(exception, cleanup);
            }

            allocation.TrySetResult();
            if (!_lifecycle.IsCurrent(generation))
                throw;

            var error = new EChartsError(
                exception is JSDisconnectedException ? "CircuitDisconnected" : "ChartInitializationFailed",
                exception.Message,
                exception)
            {
                Operation = "initialize",
                ChartId = affectedChart,
            };
            Fail(owner, exception, error, usesInput);
            await InvokeAsync(StateHasChanged);
            await NotifyErrorAsync(error, LogLevel.Error, owner.Handling);
            throw;
        }
        finally
        {
            allocation.TrySetResult();
        }

        if (_lifecycle.IsCurrent(generation))
        {
            await InvokeAsync(StateHasChanged);
            await OnReady.InvokeAsync(owner.Published);
        }
    }

    private void AcceptCreation(Resources owner)
    {
        AcceptInput(owner);
        owner.AcceptedTheme = Theme;
        owner.AcceptedInit = PrepareInit().GetRawText();
    }

    private void AcceptInput(Resources owner)
    {
        owner.AcceptedTyped = Options;
        owner.AcceptedRaw = RawOptions;
        owner.AcceptedDefaults = Defaults;
    }

    // New input recovers only a chart that its input could have broken: not a page without scripts or a lost circuit.
    private void Fail(Resources owner, Exception exception, EChartsError error, bool usesInput)
    {
        _failedInput = usesInput && exception is not (JSDisconnectedException or TimeoutException or OperationCanceledException)
            ? new(owner.AcceptedTyped, owner.AcceptedRaw, owner.AcceptedDefaults, owner.AcceptedInit, owner.AcceptedTheme)
            : null;
        _failure = Describe(error);
        _lifecycle.Fail(owner.Generation, exception);
    }

    private async Task WaitForParametersAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        while (!condition())
            await ParametersSetAsync(cancellationToken);
    }

    private Task ParametersSetAsync(CancellationToken cancellationToken) =>
        (_parametersSet ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(cancellationToken);

    private EChartsError Describe(EChartsError error) =>
        error with { ChartId = error.ChartId ?? Instance?.Id, DetailCode = error.DetailCode ?? EChartsError.CodeOf(error.Exception) };

    private Task NotifyErrorAsync(EChartsError error) => NotifyErrorAsync(error, LogLevel.Error, []);

    // Browser-reported failures without a .NET caller log at Warning; the rest at Error.
    private Task NotifyErrorAsync(EChartsError error, LogLevel level, EChartsError[] handling) => InvokeAsync(async () =>
    {
        error = Describe(error);
        if (State == ChartState.Failed && _failure != error)
        {
            _failure = error;
            if (FailedContent is not null)
                StateHasChanged();
        }

        if (handling.Any(handled => handled.Code == error.Code && handled.Operation == error.Operation && handled.Message == error.Message))
        {
            Logger.LogDebug(
                "EChart {Code} during {Operation} (chart {ChartId}) repeats the failure that OnError is handling: {Message}",
                error.Code,
                error.Operation,
                error.ChartId,
                error.Message);
            return;
        }

        if (!OnError.HasDelegate)
        {
            Logger.Log(
                level,
                error.Exception,
                "EChart {Code} during {Operation} (chart {ChartId}): {Message} Handle EChart.OnError to report it in the application.",
                error.Code,
                error.Operation,
                error.ChartId,
                error.Message);
            await Runtime.WriteBrowserConsoleAsync(error, level);
            return;
        }

        Logger.LogDebug(
            error.Exception,
            "EChart {Code} during {Operation} (chart {ChartId}): {Message}",
            error.Code,
            error.Operation,
            error.ChartId,
            error.Message);

        // A failing OnError handler is an application bug: report it to the renderer instead of swallowing it.
        _handling.Add(error);
        try
        {
            await OnError.InvokeAsync(error);
        }
        catch (Exception handler)
        {
            await DispatchExceptionAsync(handler);
        }
        finally
        {
            _ = HandledAsync(error);
        }
    });

    // A handler that ran during a render only queued the render of its page: that one follows before this continuation.
    private async Task HandledAsync(EChartsError error)
    {
        await Task.Yield();
        _handling.Remove(error);
    }

    private JsonElement PrepareInit()
    {
        var prepared = OptionSerializer.Serialize(InitOptions, Runtime.Serialization);
        if (prepared.Bindings.Count != 0)
            throw new NotSupportedException("Init options cannot contain bindings in the primitive runtime.");

        return prepared.Json;
    }

    private void AcceptParameters()
    {
        var owner = _resources;
        var instance = owner?.Published;
        if (owner is null || instance is null || owner.Retiring)
            return;

        var typed = Options;
        var raw = RawOptions;
        var defaults = Defaults;
        var settings = UpdateOptions;
        var theme = Theme;
        if (AutoResize != owner.AcceptedAutoResize && owner.Observation is { } observation)
        {
            owner.AcceptedAutoResize = AutoResize;
            _ = SetAutoResizeAsync(owner, observation, AutoResize);
        }

        if (owner.Deferred)
            return;

        // A hidden container postpones only the recreation: new options still apply to the current chart.
        if (!(owner.AwaitingContainer && theme == owner.AcceptedTheme && owner.AcceptedInit is null))
        {
            // Init DTOs are small and may be mutated. Chart option graphs are compared only by identity.
            var init = PrepareInit();
            var initText = init.GetRawText();
            if (initText != owner.AcceptedInit || theme != owner.AcceptedTheme)
            {
                var recreate = initText != owner.AcceptedInit;
                if (!TryAcceptUpdate(
                    owner,
                    instance,
                    () => instance.ConfigureAsync(init, theme, recreate),
                    recreate ? "recreate" : "setTheme",
                    () => (owner.AcceptedInit, owner.AcceptedTheme) = (initText, theme)))
                    return;
            }
        }

        if ((typed is not null || raw is not null)
            && (!ReferenceEquals(typed, owner.AcceptedTyped) || !Nullable.Equals(raw, owner.AcceptedRaw) || !ReferenceEquals(defaults, owner.AcceptedDefaults))
            && !TryAcceptUpdate(
                owner,
                instance,
                () => instance.SetDeclarativeOptionAsync(typed, raw, defaults, settings),
                "setOption",
                () => (owner.AcceptedTyped, owner.AcceptedRaw, owner.AcceptedDefaults) = (typed, raw, defaults)))
            return;

        // After the options, so that the animation leaves together with the data that it waited for.
        if (!AcceptLoading(owner, instance, initial: false))
            return;

        var group = Group;
        if ((group ?? "") != (owner.AcceptedGroup ?? ""))
            TryAcceptUpdate(owner, instance, () => instance.JoinGroupAsync(group), "setGroup", () => owner.AcceptedGroup = group);
    }

    // False only for a full queue, as TryAcceptUpdate.
    private bool AcceptLoading(Resources owner, EChartInstance instance, bool initial)
    {
        // Loading options are small and are often written in markup, as a new object in every render: compare their content.
        JsonElement? options = Loading ? LoadingJson(LoadingOptions ?? new()) : null;
        var text = options?.GetRawText();
        return text == owner.AcceptedLoading
            || TryAcceptUpdate(
                owner,
                instance,
                () => instance.SetLoadingAsync(options, options is not null, initial),
                options is null ? "hideLoading" : "showLoading",
                () => owner.AcceptedLoading = text);
    }

    private JsonElement LoadingJson(IOptionValue options) => MethodJson.Create(writer => options.Write(writer, Runtime.Serialization, "$"));

    internal Task ReportSubscriptionAsync(EChartInstance instance, Exception exception) => InvokeAsync(() =>
        _disposal is null && ReferenceEquals(Instance, instance)
            ? NotifyErrorAsync(new("ChartUpdateFailed", exception.Message, exception) { Operation = "subscribe", ChartId = instance.Id })
            : Task.CompletedTask);

    // False only for a full queue. A failed update is accepted too: the same input fails the same way in every render.
    private bool TryAcceptUpdate(Resources owner, EChartInstance instance, Func<ValueTask> accept, string name, Action accepted)
    {
        EChartsError[] handling = [.. _handling];
        ValueTask update;
        try
        {
            update = accept();
        }
        catch (ChartQueueFullException)
        {
            _ = AcceptWhenQueuedAsync(owner, instance);
            return false;
        }
        catch (Exception exception)
        {
            update = ValueTask.FromException(exception);
        }

        // The failure may render this component again before the observer returns.
        accepted();
        _ = ObserveUpdateAsync(owner, update, name, handling);
        return true;
    }

    private async Task SetAutoResizeAsync(Resources owner, string observation, bool autoResize)
    {
        try
        {
            await Runtime.SetAutoResizeAsync(observation, autoResize);
        }
        catch (JSDisconnectedException)
        {
            // The browser keeps its observers; the circuit is gone.
        }
        catch (Exception exception) when (ReferenceEquals(_resources, owner) && _disposal is null)
        {
            await NotifyErrorAsync(new("ChartUpdateFailed", exception.Message, exception) { Operation = "resize", ChartId = owner.Allocated?.Id });
        }
    }

    // Backpressure: the latest parameters wait for a free queue slot instead of failing; intermediate renders are skipped.
    private async Task AcceptWhenQueuedAsync(Resources owner, EChartInstance instance)
    {
        if (owner.Deferred)
            return;

        owner.Deferred = true;
        var resumed = false;
        try
        {
            await instance.WaitForCommandSlotAsync().ConfigureAwait(false);
            await InvokeAsync(async () =>
            {
                resumed = true;
                owner.Deferred = false;
                await AcceptLaterAsync(owner);
            });
        }
        catch (ObjectDisposedException)
        {
            // The renderer went away together with the component.
        }
        catch (Exception exception)
        {
            await ReportLaterAsync(owner, exception);
        }
        finally
        {
            if (!resumed)
                owner.Deferred = false;
        }
    }

    // A hidden container rejects recreation before any change: keep the chart and recreate once it has a size again.
    private async Task RecreateWhenVisibleAsync(Resources owner)
    {
        if (owner.AwaitingContainer || owner.Observation is null)
            return;

        owner.AwaitingContainer = true;
        var resumed = false;
        try
        {
            _lifecycle.ResetSize();
            if (await Runtime.CheckChartSizeAsync(owner.Observation))
                await _lifecycle.ContainerReady(owner.Generation);

            await _lifecycle.Size.WaitAsync(_lifecycle.Token);
            await InvokeAsync(async () =>
            {
                resumed = true;
                owner.AwaitingContainer = false;
                await AcceptLaterAsync(owner);
            });
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or JSDisconnectedException)
        {
        }
        catch (Exception exception)
        {
            await ReportLaterAsync(owner, exception);
        }
        finally
        {
            if (!resumed)
                owner.AwaitingContainer = false;
        }
    }

    // Parameters accepted after a wait have no render to throw from: their failures go to OnError.
    private async Task AcceptLaterAsync(Resources owner)
    {
        if (_disposal is not null || !ReferenceEquals(_resources, owner) || !_lifecycle.IsCurrent(owner.Generation))
            return;

        // Only the init options can fail here; queued updates report their own failures.
        try
        {
            AcceptParameters();
        }
        catch (Exception exception)
        {
            await ReportLaterAsync(owner, exception);
        }
    }

    private async Task ReportLaterAsync(Resources owner, Exception exception)
    {
        try
        {
            await InvokeAsync(async () =>
            {
                if (_disposal is not null || !ReferenceEquals(_resources, owner) || !_lifecycle.IsCurrent(owner.Generation))
                    return;

                await NotifyErrorAsync(
                    new("ChartUpdateFailed", exception.Message, exception) { Operation = "recreate", ChartId = owner.Allocated?.Id });
            });
        }
        catch (ObjectDisposedException)
        {
            // The renderer went away together with the component.
        }
    }

    private async Task ObserveUpdateAsync(Resources owner, ValueTask operation, string name, EChartsError[] handling)
    {
        try
        {
            await operation;
        }
        catch (OperationCanceledException)
        {
            // Superseded declarative work or disposal has an observable cancelled task.
        }
        catch (Exception exception)
        {
            await InvokeAsync(async () =>
            {
                if (_disposal is not null || !ReferenceEquals(_resources, owner) || !_lifecycle.IsCurrent(owner.Generation) || owner.Retiring)
                    return;

                var chartId = owner.Allocated?.Id;
                if (name == "recreate" && EChartsError.CodeOf(exception) == "ChartContainerNotReady")
                {
                    Logger.LogDebug(exception, "EChart recreation waits for its hidden container (chart {ChartId}).", chartId);
                    owner.AcceptedInit = null;
                    _ = RecreateWhenVisibleAsync(owner);
                    return;
                }

                EChartsError Error() => new("ChartUpdateFailed", exception.Message, exception) { Operation = name, ChartId = chartId };
                if (name == "recreate")
                {
                    owner.Retiring = true;
                    var retirement = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _retirement = retirement.Task;
                    try
                    {
                        try
                        {
                            await CleanupAsync(owner);
                        }
                        catch (Exception cleanup)
                        {
                            exception = new AggregateException(exception, cleanup);
                        }

                        if (_disposal is not null || !_lifecycle.IsCurrent(owner.Generation))
                            return;

                        // Failed becomes retryable only after this owner's cleanup has settled.
                        Fail(owner, exception, Error(), usesInput: true);
                    }
                    finally
                    {
                        retirement.TrySetResult();
                    }

                    if (_disposal is not null)
                        return;

                    StateHasChanged();
                }

                await NotifyErrorAsync(Error(), LogLevel.Error, handling);
            });
        }
    }

    private async Task ObserveExternalDisposalAsync(Resources owner)
    {
        try
        {
            await InvokeAsync(async () =>
            {
                // The component's own cleanup starts before it disposes the handle.
                if (owner.Cleanup is not null
                    || owner.Retiring
                    || _disposal is not null
                    || !ReferenceEquals(_resources, owner)
                    || State != ChartState.Ready)
                    return;

                owner.Retiring = true;
                var chartId = owner.Allocated?.Id;
                const string message = "The chart handle was disposed outside its EChart component.";
                Exception exception = new ObjectDisposedException(nameof(EChartInstance), message);
                EChartsError Error() => new("ChartDisposed", message, exception) { Operation = "dispose", ChartId = chartId };

                var retirement = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _retirement = retirement.Task;
                try
                {
                    try
                    {
                        await CleanupAsync(owner);
                    }
                    catch (Exception cleanup)
                    {
                        exception = new AggregateException(exception, cleanup);
                    }

                    if (_disposal is not null || !_lifecycle.IsCurrent(owner.Generation))
                        return;

                    Fail(owner, exception, Error(), usesInput: false);
                }
                finally
                {
                    retirement.TrySetResult();
                }

                if (_disposal is not null)
                    return;

                StateHasChanged();
                await NotifyErrorAsync(Error());
            });
        }
        catch (ObjectDisposedException)
        {
            // The renderer went away together with the component.
        }
    }

    /// <summary>Explicitly applies the current typed/raw input, including mutations of the same object. Completion is
    /// not layout stability.</summary>
    /// <remarks>May be called from any thread: the work runs on the component's dispatcher.</remarks>
    public ValueTask UpdateAsync(CancellationToken cancellationToken = default) =>
        new(InvokeAsync(() => UpdateOnRendererAsync(cancellationToken).AsTask()));

    private async ValueTask UpdateOnRendererAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposal is not null, this);
        if (!HasInput)
            throw new InvalidOperationException("UpdateAsync requires Options or RawOptions.");

        // Before allocation the initial apply consumes the latest configuration once, unless it has already left.
        // Capture before the first asynchronous queue wait. All mutating paths use the same instance queue.
        Task? update = null;
        try
        {
            if (Instance is not null)
                update = Instance.SetInputOptionAsync(PrepareInput(), UpdateOptions, cancellationToken).AsTask();
            else if (_resources is { OptionsSent: true } owner)
            {
                var (option, settings) = (PrepareInput(), UpdateOptions);
                owner.AfterOptions += instance => update = instance.SetInputOptionAsync(option, settings, cancellationToken).AsTask();
            }
        }
        catch (Exception exception)
        {
            await ReportUpdateAsync(exception);
            throw;
        }

        if (Instance is null)
            await InitializeAsync(cancellationToken);

        if (update is null)
            return;

        try
        {
            await update;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await ReportUpdateAsync(exception);
            throw;
        }
    }

    private Task ReportUpdateAsync(Exception exception) =>
        NotifyErrorAsync(new("ChartUpdateFailed", exception.Message, exception) { Operation = "setOption" });

    private PreparedOption PrepareInput() => EChartInstance.PrepareInput(Options, RawOptions, Defaults, Runtime.Serialization);

    /// <summary>Cancels pending work and releases only this component's handles. Repeated calls share one completion.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposal is not null)
            return new(_disposal);

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposal = completion.Task;
        _lifecycle.Disposing();
        _ = DisposeCoreAsync(completion);
        return new(completion.Task);
    }

    private async Task DisposeCoreAsync(TaskCompletionSource completion)
    {
        try
        {
            // Initialization observes cancellation without waiting for a shared runtime import to finish.
            if (_allocation is not null)
                await _allocation;

            if (_resources is { } owner)
                await CleanupAsync(owner);

            _lifecycle.Disposed();
            _lifecycle.Dispose();
            completion.SetResult();
        }
        catch (Exception error)
        {
            _lifecycle.Disposed();
            completion.SetException(error);
        }
    }

    private Task CleanupAsync(Resources owner)
    {
        if (owner.Cleanup is not null)
            return owner.Cleanup;

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.Cleanup = completion.Task;
        _ = CleanupCoreAsync(owner, completion);
        return completion.Task;
    }

    private async Task CleanupCoreAsync(Resources owner, TaskCompletionSource completion)
    {
        try
        {
            // The browser releases the observation of a chart together with it.
            var observed = owner.Observation is not null;
            try
            {
                if (owner.Allocated is not null)
                {
                    await owner.Allocated.DisposeAsync();
                    observed = false;
                }
            }
            finally
            {
                try
                {
                    if (observed)
                        await Runtime.ReleaseObservationAsync(owner.Observation!);
                }
                finally
                {
                    owner.Callback?.Dispose();
                }
            }

            completion.TrySetResult();
        }
        catch (Exception error)
        {
            completion.TrySetException(error);
        }
        finally
        {
            if (ReferenceEquals(_resources, owner))
                _resources = null;
        }
    }
}
