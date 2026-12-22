using BlazorECharts.Options;
using BlazorECharts.Serialization;
using BlazorECharts.Values;
using BlazorECharts.WordCloud;
using Xunit;

namespace BlazorECharts.Tests.Serialization;

/// <summary>A union with one array alternative takes a collection expression for it.</summary>
public sealed class UnionCollectionExpressionTests
{
    private static string Json(OptionObject options)
    {
        var context = OptionMetadata.CreateContext();
        WordCloudTypeRegistration.Register(context);
        return OptionSerializer.Serialize(options, context).Json.GetRawText();
    }

    [Fact]
    public void CollectionExpression_WritesTheArrayAlternative()
    {
        // Act & Assert
        Assert.Equal("""{"type":"line","symbolSize":[12,30]}""", Json(new LineSeriesOption { SymbolSize = [12, 30] }));
        Assert.Equal("""{"type":"line","symbolSize":12}""", Json(new LineSeriesOption { SymbolSize = 12 }));
        Assert.Equal("""{"type":"line","symbolOffset":[0,"-50%"]}""", Json(new LineSeriesOption { SymbolOffset = [0, "-50%"] }));
        Assert.Equal("""{"position":["50%",10]}""", Json(new SeriesLabelOption { Position = ["50%", 10] }));
        Assert.Equal("""{"type":[5,10]}""", Json(new LineStyleOption { Type = [5, 10] }));
        Assert.Equal("""{"position":[10,"20%"]}""", Json(new TooltipOption { Position = [10, "20%"] }));
        Assert.Equal("""{"borderType":[4]}""", Json(new WordCloudItemTextStyle { BorderType = [4] }));
    }

    [Fact]
    public void DashArray_TakesFlatAndNestedExpressions()
    {
        // Act & Assert
        Assert.Equal("""{"dashArrayX":[1,0]}""", Json(new DecalObject { DashArrayX = [1, 0] }));
        Assert.Equal("""{"dashArrayX":[[1,0],[2,3,1]]}""", Json(new DecalObject { DashArrayX = [[1, 0], [2, 3, 1]] }));
    }

    [Fact]
    public void UnionWithSeveralArrays_BuildsItsMainArray()
    {
        // Act & Assert
        Assert.Equal("""{"source":[["product",2025],["Tea",43.3]]}""", Json(new DatasetOption { Source = [["product", 2025], ["Tea", 43.3]] }));
        Assert.Equal("""{"type":"heatmap","coord":["A",2]}""", Json(new HeatmapSeriesOption { Coord = ["A", 2] }));
        Assert.Equal("""{"type":"heatmap","coord":[["A","B"],2]}""", Json(new HeatmapSeriesOption { Coord = [["A", "B"], 2] }));
        Assert.Equal("""{"symbolOffset":[0,"50%"]}""", Json(new MarkLineOption { SymbolOffset = [0, "50%"] }));
    }

    [Fact]
    public void DataRows_AreNestedExpressions()
    {
        // Act
        var json = Json(new LineSeriesOption { Data = [[1, 5], ["2026-10-19", 8.5], [new DateOnly(2026, 10, 20), null], 7, null, new LineDataItemOption { Value = 3 }] });

        // Assert
        Assert.Equal("""{"type":"line","data":[[1,5],["2026-10-19",8.5],["2026-10-20",null],7,null,{"value":3}]}""", json);
        Assert.Equal("""{"type":"scatter","data":[[1,2],[3,4]]}""", Json(new ScatterSeriesOption { Data = [[1, 2], [3, 4]] }));
        Assert.Equal("""{"type":"candlestick","data":[[20,34,10,38]]}""", Json(new CandlestickSeriesOption { Data = [[20, 34, 10, 38]] }));
    }

    [Fact]
    public void Spread_BuildsRowsOfAQuery()
    {
        // Arrange
        (double X, double Y)[] points = [(1, 2), (3, 4)];

        // Act
        var series = new LineSeriesOption { Data = [.. points.Select<(double X, double Y), LineSeriesOptionDataItem?>(point => [point.X, point.Y])] };

        // Assert
        Assert.Equal("""{"type":"line","data":[[1,2],[3,4]]}""", Json(series));
    }

    [Fact]
    public void Enumeration_ReadsTheArray_AndRejectsAnotherAlternative()
    {
        // Arrange
        SymbolSize size = [12, 30];
        var values = new List<double?>();

        // Act
        foreach (var value in size)
            values.Add(value);

        // Assert
        Assert.Equal([12, 30], values);
        Assert.Throws<InvalidOperationException>(() => ((SymbolSize)12).GetEnumerator());
        Assert.Throws<InvalidOperationException>(() => default(SymbolSize).GetEnumerator());
    }

    [Fact]
    public void EmptyExpression_WritesAnEmptyArray()
    {
        // Act & Assert
        Assert.Equal("""{"type":"line","symbolSize":[]}""", Json(new LineSeriesOption { SymbolSize = [] }));
    }
}
