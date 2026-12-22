using System.Text;
using System.Text.Json;
using BlazorECharts.Options;
using BlazorECharts.Runtime;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorECharts.ComponentTests;

/// <summary>The calls that an EChart component makes to the browser when it starts and ends.</summary>
public sealed class EChartMountTests : BunitContext
{
    private readonly Browser _browser = new();
    private readonly List<EChartsError> _errors = [];

    public EChartMountTests()
    {
        Services.AddSingleton<IJSRuntime>(_browser);
        Services.AddECharts();
        SetRendererInfo(new RendererInfo("Server", true));
    }

    [Fact]
    public async Task SmallOptions_StartAndEndTheChartInOneCallEach()
    {
        // Act
        var component = RenderChart(new ChartOptions { Animation = false });
        await Until(() => component.Instance.State == ChartState.Ready);
        await component.Instance.Instance!.SubscribeAsync(Events.ChartEvents.Click, _ => Task.CompletedTask);
        await component.InvokeAsync(() => component.Instance.DisposeAsync().AsTask());

        // Assert
        Assert.Equal(["import", "openFacade", "mountChart", "subscribe", "disposeChart"], _browser.Calls);
        Assert.Equal("""{"animation":false}""", _browser.MountedOption);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task CommandsAfterAMount_ContinueItsSequence()
    {
        // Arrange
        var component = RenderChart(new ChartOptions());
        await Until(() => component.Instance.State == ChartState.Ready);

        // Act
        await component.Instance.Instance!.SetOptionAsync(new ChartOptions());

        // Assert
        Assert.Equal((1, 2L), (_browser.LastSetOption[5], _browser.LastSetOption[7]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LargeOrBoundOptions_FollowAsACommand(bool bound)
    {
        // Arrange
        var options = bound
            ? BoundOptions.Create()
            : new ChartOptions { Title = new TitleOption { Text = new string('x', 70_000) } };

        // Act
        var component = RenderChart(options);
        await Until(() => component.Instance.State == ChartState.Ready);

        // Assert
        Assert.Equal(["import", "openFacade", "mountChart", "setOption"], _browser.Calls);
        Assert.Null(_browser.MountedOption);
        Assert.Equal(1L, _browser.LastSetOption[7]);
    }

    [Fact]
    public async Task HiddenContainer_StartsWhenShown_WithTheLatestOptions()
    {
        // Arrange
        _browser.Hidden = true;
        var component = RenderChart(new ChartOptions { Animation = false });
        await Until(() => _browser.Calls.Contains("mountChart"));
        component.Render(p => p.Add(x => x.Options, new ChartOptions { Animation = true }));

        // Assert
        Assert.Equal(ChartState.Initializing, component.Instance.State);

        // Act
        await component.InvokeAsync(() => _browser.Lifecycle!.Value.ContainerReady(1));
        await Until(() => component.Instance.State == ChartState.Ready);

        // Assert
        Assert.Equal(["import", "openFacade", "mountChart", "createChart", "setOption"], _browser.Calls);
        Assert.Equal("""{"animation":true}""", Encoding.UTF8.GetString((byte[])_browser.LastSetOption[2]!));
    }

    [Fact]
    public async Task FakeJSRuntimeWithoutAnAnswer_LeavesTheComponentWaiting()
    {
        // Arrange
        _browser.Silent = true;

        // Act
        var component = RenderChart(new ChartOptions());
        await Until(() => _browser.Calls.Contains("mountChart"));
        await component.InvokeAsync(() => component.Instance.DisposeAsync().AsTask());

        // Assert
        Assert.Equal(ChartState.Disposed, component.Instance.State);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task LostReplyOfAMount_FailsTheChart_AndReleasesWhatTheBrowserMayHold()
    {
        // Arrange
        _browser.MountFailure = new TaskCanceledException();

        // Act
        var component = RenderChart(new ChartOptions());
        await Until(() => component.Instance.State == ChartState.Failed);

        // Assert
        Assert.StartsWith("[ResultTimeout] mountChart", Assert.Single(_errors).Message);
        Assert.Equal(["import", "openFacade", "mountChart", "releaseObservation"], _browser.Calls);
    }

    [Fact]
    public async Task LostReplyOfADisposal_DoesNotFailTheComponent()
    {
        // Arrange
        var component = RenderChart(new ChartOptions());
        await Until(() => component.Instance.State == ChartState.Ready);
        _browser.LoseDisposal = true;

        // Act
        await component.InvokeAsync(() => component.Instance.DisposeAsync().AsTask());

        // Assert
        Assert.Equal(ChartState.Disposed, component.Instance.State);
    }

    private IRenderedComponent<EChart> RenderChart(ChartOptions options) =>
        Render<EChart>(p => p.Add(x => x.Options, options).Add(x => x.OnError, _errors.Add));

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(25);
    }

    private sealed class Browser : IJSRuntime, IJSObjectReference
    {
        public List<string> Calls { get; } = [];
        public string? MountedOption;
        public object?[] LastSetOption = [];
        public bool Hidden;
        public bool Silent;
        public bool LoseDisposal;
        public Exception? MountFailure;
        public DotNetObjectReference<ChartLifecycle>? Lifecycle;

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, default, args);

        public async ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Calls.Add(identifier);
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
                case "createChart":
                    result = "chart:1";
                    break;
                case "setOption":
                    LastSetOption = args!;
                    break;
                case "disposeChart" when LoseDisposal:
                    throw new TaskCanceledException();
                case "mountChart":
                    if (MountFailure is not null)
                        throw MountFailure;

                    if (Silent)
                        break;

                    Lifecycle = (DotNetObjectReference<ChartLifecycle>)args![3]!;
                    MountedOption = args[7] is byte[] option ? Encoding.UTF8.GetString(option) : null;
                    var reply = Hidden
                        ? """{"chart":null,"applied":false}"""
                        : $$"""{"chart":"chart:1","applied":{{(MountedOption is null ? "false" : "true")}}}""";
                    result = JsonDocument.Parse(reply).RootElement.Clone();
                    break;
            }

            return (T)result!;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
