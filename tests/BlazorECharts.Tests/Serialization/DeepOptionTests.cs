using BlazorECharts.Options;
using BlazorECharts.Serialization;
using BlazorECharts.Values;
using Xunit;

namespace BlazorECharts.Tests.Serialization;

/// <summary>A tree takes two JSON levels per node, so the default depth of System.Text.Json is not enough for it.</summary>
public sealed class DeepOptionTests
{
    private static readonly EChartsSerializationContext Context = OptionMetadata.CreateContext();

    private static ChartOptions Tree(int levels)
    {
        var node = new TreeSeriesNodeItemOption { Name = "leaf" };
        for (var level = 1; level < levels; level++)
            node = new TreeSeriesNodeItemOption { Name = "node <" + level + ">", Children = [node] };

        return new ChartOptions { Series = new TreeSeriesOption { Data = [node] } };
    }

    private static int Levels(System.Text.Json.JsonElement node)
    {
        var levels = 1;
        while (node.TryGetProperty("children", out var children))
        {
            node = children[0];
            levels++;
        }

        return levels;
    }

    [Fact]
    public void DeepTree_IsSerialized_AndTakesDefaults()
    {
        // Arrange
        var options = OptionSerializer.Serialize(Tree(200), Context);

        // Act
        var merged = OptionDefaults.Apply(options, OptionSerializer.Serialize(new ChartOptions { Animation = false }, Context));

        // Assert
        Assert.Equal(200, Levels(options.Json.GetProperty("series").GetProperty("data")[0]));
        Assert.Equal(200, Levels(merged.Json.GetProperty("series").GetProperty("data")[0]));
        Assert.False(merged.Json.GetProperty("animation").GetBoolean());
    }

    [Fact]
    public void RawDeepTree_IsPrepared()
    {
        // Arrange
        var raw = OptionSerializer.Serialize(Tree(200), Context).Json;

        // Act
        var prepared = OptionSerializer.Serialize(raw, Context);

        // Assert
        Assert.Equal(OptionSerializer.Serialize(Tree(200), Context).Utf8, prepared.Utf8);
    }
}
