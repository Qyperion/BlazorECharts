using BlazorECharts.Options;
using BlazorECharts.Serialization;
using BlazorECharts.Values;
using Xunit;

namespace BlazorECharts.Tests.Serialization;

/// <summary>Presence of properties and the memory that an option object of a large data array takes.</summary>
public sealed class OptionObjectTests
{
    private sealed class Probe : OptionObject
    {
        public void Set(string name)
        {
            var value = 0;
            SetProperty(ref value, 1, name);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(40)]
    public void IsAssigned_KnowsEveryAssignedName(int count)
    {
        // Arrange
        var probe = new Probe();
        var names = Enumerable.Range(0, count).Select(i => "p" + i).ToArray();

        // Act
        foreach (var name in names.Concat(names))
            probe.Set(name);

        // Assert
        Assert.All(names, name => Assert.True(probe.IsAssigned(new string(name))));
        Assert.False(probe.IsAssigned("P0"));
        Assert.False(probe.IsAssigned("p" + count));
    }

    [Fact]
    public void AdditionalProperties_AreCreatedWhenUsed()
    {
        // Arrange
        var item = new LineDataItemOption { Value = 1 };

        // Act
        var before = item.Additional;
        item.AdditionalProperties["custom"] = EChartsValue.From("x");

        // Assert
        Assert.Null(before);
        Assert.Same(item.AdditionalProperties, item.Additional);
        Assert.Equal("""{"value":1,"custom":"x"}""", OptionSerializer.Serialize(item, OptionMetadata.CreateContext()).Json.GetRawText());
    }
}
