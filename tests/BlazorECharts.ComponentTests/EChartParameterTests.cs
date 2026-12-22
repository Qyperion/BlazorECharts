using System.Text.Json;
using BlazorECharts.Events;
using BlazorECharts.Options;
using BlazorECharts.Runtime;
using BlazorECharts.Values;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorECharts.ComponentTests;

/// <summary>The loading animation, the group and the child content of the EChart component.</summary>
public sealed class EChartParameterTests : BunitContext
{
    private readonly BrowserInterop _browser = new();
    private readonly List<EChartsError> _errors = [];

    public EChartParameterTests()
    {
        Services.AddSingleton<IJSRuntime>(_browser);
        Services.AddECharts();
        SetRendererInfo(new RendererInfo("Server", true));
    }

    [Fact]
    public async Task Loading_ShowsBeforeTheOptions_AndHidesAfterThem()
    {
        // Arrange
        var ready = 0;

        // Act
        var component = Render<EChart>(p => p
            .Add(x => x.Loading, true)
            .Add(x => x.LoadingOptions, new ChartLoadingOptions { Text = "Wait" })
            .Add(x => x.OnReady, _ => ready++)
            .Add(x => x.OnError, _errors.Add));
        await Until(() => _browser.Commands.Count == 1);

        // Assert
        Assert.Equal(["""showLoading [{"text":"Wait"}]"""], _browser.Commands);
        Assert.Equal(ChartState.Initializing, component.Instance.State);
        Assert.Equal(0, ready);

        // Act: an equal object in another render changes nothing; other content does.
        component.Render(p => p.Add(x => x.LoadingOptions, new ChartLoadingOptions { Text = "Wait" }));
        component.Render(p => p.Add(x => x.LoadingOptions, new ChartLoadingOptions { Text = "Still" }));
        await Until(() => _browser.Commands.Count == 2);
        component.Render(p => p.Add(x => x.Options, Titled("A")).Add(x => x.Loading, false));
        await Until(() => _browser.Commands.Count == 4);

        // Assert
        Assert.Equal(
            ["""showLoading [{"text":"Wait"}]""", """showLoading [{"text":"Still"}]""", """setOption {"title":{"text":"A"}}""", "hideLoading []"],
            _browser.Commands);
        Assert.Equal(ChartState.Ready, component.Instance.State);
        Assert.Equal(1, ready);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task LoadingWithOptions_CoversTheReadyChart_AndLeavesAfterItsNewOptions()
    {
        // Arrange
        var component = Render<EChart>(p => p.Add(x => x.Options, Titled("A")).Add(x => x.OnError, _errors.Add));
        component.WaitForAssertion(() => Assert.Equal(ChartState.Ready, component.Instance.State));

        // Act
        component.Render(p => p.Add(x => x.Loading, true));
        component.Render(p => p.Add(x => x.Options, Titled("B")).Add(x => x.Loading, false));
        await Until(() => _browser.Commands.Count == 4);

        // Assert
        Assert.Equal(
            ["""setOption {"title":{"text":"A"}}""", "showLoading [{}]", """setOption {"title":{"text":"B"}}""", "hideLoading []"],
            _browser.Commands);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task LoadingComponentWithoutOptions_IsDisposed()
    {
        // Arrange
        var component = Render<EChart>(p => p.Add(x => x.Loading, true).Add(x => x.OnError, _errors.Add));
        await Until(() => _browser.Commands.Count == 1);

        // Act
        await component.InvokeAsync(() => component.Instance.DisposeAsync().AsTask());

        // Assert
        Assert.Equal(ChartState.Disposed, component.Instance.State);
        Assert.Contains("disposeChart", _browser.Calls);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task Group_JoinsAndConnectsOnce_ChangesAndLeaves()
    {
        // Arrange
        var component = Render<EChart>(p => p.Add(x => x.Options, Titled("A")).Add(x => x.Group, "sales").Add(x => x.OnError, _errors.Add));

        // Act
        await Until(() => _browser.Commands.Count == 2);
        component.Render(p => p.Add(x => x.Group, "sales"));
        component.Render(p => p.Add(x => x.Group, "costs"));
        component.Render(p => p.Add(x => x.Group, null));
        await Until(() => _browser.Commands.Count == 4);

        // Assert
        Assert.Equal(["""setGroup ["sales",true]""", """setGroup ["costs",true]""", """setGroup [""]"""], _browser.Commands[1..]);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task ChildEvent_SubscribesBeforeTheCommandsOfOnReady_AndRendersTheHandlingComponent()
    {
        // Arrange
        var page = Render<EventPage>();
        await Until(() => page.Instance.Ready);

        // Assert
        Assert.Equal(["click:null:0:leading"], _browser.Subscriptions);
        Assert.InRange(_browser.Calls.IndexOf("subscribe"), 0, _browser.Calls.IndexOf("invokeMethod"));

        // Act
        await _browser.RaiseAsync(0, """{"name":"A"}""");

        // Assert
        page.WaitForAssertion(() => Assert.Equal("A", page.Find("p").TextContent));
    }

    [Fact]
    public async Task ChildEvent_ResubscribesForAnotherQueryOnly_AndUnsubscribesWhenRemoved()
    {
        // Arrange
        var page = Render<EventPage>(p => p.Add(x => x.Delay, 50));
        await Until(() => page.Instance.Ready);

        // Act
        page.Render(p => p.Add(x => x.Delay, 50));

        // Assert
        Assert.Equal(["click:null:50:debounce"], _browser.Subscriptions);

        // Act
        page.Render(p => p.Add(x => x.Delay, 90));
        await Until(() => _browser.Calls.Contains("unsubscribe") && _browser.Subscriptions.Count == 2);

        // Assert
        Assert.Equal(["click:null:50:debounce", "click:null:90:debounce"], _browser.Subscriptions);
        Assert.Equal(1, _browser.Calls.Count(call => call == "unsubscribe"));

        // Act
        page.Render(p => p.Add(x => x.Listens, false));
        await Until(() => _browser.Calls.Count(call => call == "unsubscribe") == 2);

        // Assert
        Assert.Equal(2, _browser.Calls.Count(call => call == "unsubscribe"));
    }

    [Fact]
    public async Task FailedChildSubscription_ReachesOnErrorOnce()
    {
        // Arrange
        _browser.FailSubscription = true;

        // Act
        var page = Render<EventPage>(p => p.Add(x => x.OnError, _errors.Add));
        await Until(() => _errors.Count > 0);
        page.Render();

        // Assert
        var error = Assert.Single(_errors);
        Assert.Equal(("ChartUpdateFailed", "subscribe"), (error.Code, error.Operation));
        Assert.Single(_browser.Subscriptions);
    }

    [Fact]
    public async Task ChildEvent_FollowsTheChartThatReplacesADisposedOne()
    {
        // Arrange
        var page = Render<EventPage>(p => p.Add(x => x.OnError, _errors.Add));
        await Until(() => page.Instance.Ready);
        var chart = page.FindComponent<EChart>().Instance;

        // Act
        await page.InvokeAsync(() => chart.Instance!.DisposeAsync().AsTask());
        await Until(() => chart.State == ChartState.Failed);
        await chart.InitializeAsync();
        await Until(() => _browser.Subscriptions.Count == 2);
        await _browser.RaiseAsync(1, """{"name":"B"}""");

        // Assert
        page.WaitForAssertion(() => Assert.Equal("B", page.Find("p").TextContent));
        Assert.Equal("ChartDisposed", Assert.Single(_errors).Code);
    }

    [Fact]
    public void EventOutsideAChart_Throws()
    {
        // Act
        var error = Assert.Throws<InvalidOperationException>(() => Render<EChartEvent<ClickEvent>>(p => p.Add(x => x.Event, ChartEvents.Click)));

        // Assert
        Assert.Equal("EChartEvent must be placed inside an EChart.", error.Message);
    }

    private static ChartOptions Titled(string text) => new() { Title = new TitleOption { Text = text } };

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(25);
    }

    private sealed class EventPage : ComponentBase
    {
        private readonly ChartOptions _options = Titled("A");
        private string? _clicked;

        [Parameter] public int Delay { get; set; }
        [Parameter] public bool Listens { get; set; } = true;
        [Parameter] public Action<EChartsError>? OnError { get; set; }

        public bool Ready { get; private set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "p");
            builder.AddContent(1, _clicked);
            builder.CloseElement();
            builder.OpenComponent<EChart>(2);
            builder.AddComponentParameter(3, nameof(EChart.Options), _options);
            builder.AddComponentParameter(4, nameof(EChart.OnReady), EventCallback.Factory.Create<EChartInstance>(this, async chart =>
            {
                await chart.HideLoadingAsync();
                Ready = true;
            }));
            builder.AddComponentParameter(5, nameof(EChart.OnError), EventCallback.Factory.Create<EChartsError>(this, error => OnError?.Invoke(error)));
            builder.AddComponentParameter(6, nameof(EChart.ChildContent), (RenderFragment)(child =>
            {
                if (!Listens)
                    return;

                child.OpenComponent<EChartEvent<ClickEvent>>(0);
                child.AddComponentParameter(1, "Event", ChartEvents.Click);
                child.AddComponentParameter(2, "Handler", EventCallback.Factory.Create<ClickEvent>(this, e => _clicked = e.Name));
                child.AddComponentParameter(3, "Query", Delay == 0 ? null : EventQuery.Debounced(TimeSpan.FromMilliseconds(Delay)));
                child.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }

    private sealed class BrowserInterop : IJSRuntime, IJSObjectReference
    {
        private readonly List<(string Id, DotNetObjectReference<ChartSubscription.Delivery> Reference)> _handlers = [];
        private int _nextId;

        public List<string> Calls { get; } = [];
        public List<string> Commands { get; } = [];
        public List<string> Subscriptions { get; } = [];
        public bool FailSubscription;

        public async Task RaiseAsync(int subscription, string payload)
        {
            using var json = JsonDocument.Parse(payload);
            using var references = JsonDocument.Parse("[]");
            var (id, handler) = _handlers[subscription];
            await handler.Value.Deliver(id, 0, json.RootElement.Clone(), references.RootElement.Clone());
        }

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, default, args);

        public async ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args)
        {
            if (identifier == "mountChart")
                return (T)(object)await MountEmulation.RunAsync(this, args!);

            Calls.Add(identifier);

            // A browser never answers within the render that called it.
            await Task.Yield();
            object? result = default(T);
            switch (identifier)
            {
                case "import":
                    result = this;
                    break;
                case "openFacade":
                    result = "page:1";
                    break;
                case "observeChart" or "checkChartSize":
                    result = true;
                    break;
                case "createChart":
                    result = $"chart:{++_nextId}";
                    break;
                case "setOption":
                    Commands.Add($"setOption {System.Text.Encoding.UTF8.GetString((byte[])args![2]!)}");
                    break;
                case "invokeMethod":
                    Commands.Add($"{args![2]} {args[3]}");
                    result = JsonDocument.Parse("""{"value":null,"bindings":[],"leaseId":null}""").RootElement.Clone();
                    break;
                case "subscribe":
                    Subscriptions.Add($"{args![3]}:{((JsonElement)args[4]!).GetRawText()}:{args[6]}:{args[7]}");
                    if (FailSubscription)
                        throw new JSException("[ChartCapabilityMissing] no events");

                    _handlers.Add(((string)args[2]!, (DotNetObjectReference<ChartSubscription.Delivery>)args[5]!));
                    break;
            }

            return (T)result!;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
