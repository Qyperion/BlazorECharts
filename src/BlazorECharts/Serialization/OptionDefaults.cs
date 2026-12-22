using System.Buffers;
using System.Text.Json;

namespace BlazorECharts.Serialization;

/// <summary>Puts default options under the options of a chart, as ECharts merges an option object into a component:
/// objects merge by key, every other value of the chart replaces the default.</summary>
/// <remarks>Works on the serialized text: only the members of merged objects are read, and large data is copied as it is.</remarks>
internal static class OptionDefaults
{
    private const string BaseOption = "baseOption";

    // Offsets of `"name":value` in the JSON that contains the object.
    private readonly record struct Member(string Name, int Start, int ValueStart, int End, bool IsObject);

    /// <summary>Options with a <c>baseOption</c>, such as a timeline, take the defaults there: ECharts reads components
    /// only from it.</summary>
    internal static PreparedOption Apply(PreparedOption options, PreparedOption defaults)
    {
        ReadOnlySpan<byte> over = options.Utf8;
        ReadOnlySpan<byte> under = defaults.Utf8;
        var members = Members(over, 0);
        var based = Find(members, BaseOption) is { IsObject: true } found ? found : (Member?)null;
        using var buffer = new PooledBufferWriter();
        if (based is { } baseOption)
        {
            buffer.Write(over[..baseOption.ValueStart]);
            Merge(buffer, under, Members(under, 0), over, Members(over, baseOption.ValueStart));
            buffer.Write(over[baseOption.End..]);
        }
        else
            Merge(buffer, under, Members(under, 0), over, members);

        var bindings = new List<JsBinding>(options.Bindings);
        foreach (var binding in defaults.Bindings)
        {
            if (!Survives(binding.Path, over, based?.ValueStart ?? 0))
                continue;

            // Function tokens are unique within a payload; the path moves with the defaults.
            bindings.Add(new(binding, based is null ? binding.Path : Prefixed(binding.Path), $"default:{bindings.Count}"));
        }

        return new(buffer.WrittenSpan.ToArray(), bindings);
    }

    private static void Merge(PooledBufferWriter output, ReadOnlySpan<byte> under, List<Member> defaults, ReadOnlySpan<byte> over, List<Member> members)
    {
        var first = true;
        output.Write("{"u8);
        foreach (var member in members)
        {
            Separate(output, ref first);
            if (member.IsObject && Find(defaults, member.Name) is { IsObject: true } inherited)
            {
                output.Write(over[member.Start..member.ValueStart]);
                Merge(output, under, Members(under, inherited.ValueStart), over, Members(over, member.ValueStart));
            }
            else
                output.Write(over[member.Start..member.End]);
        }

        foreach (var member in defaults)
        {
            if (Find(members, member.Name) is not null)
                continue;

            Separate(output, ref first);
            output.Write(under[member.Start..member.End]);
        }

        output.Write("}"u8);
    }

    private static void Separate(PooledBufferWriter output, ref bool first)
    {
        if (!first)
            output.Write(","u8);

        first = false;
    }

    private static List<Member> Members(ReadOnlySpan<byte> json, int start)
    {
        var members = new List<Member>();
        var reader = new Utf8JsonReader(json[start..], new JsonReaderOptions { MaxDepth = OptionSerializer.MaxDepth });
        reader.Read();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString()!;
            var nameStart = start + (int)reader.TokenStartIndex;
            reader.Read();
            var valueStart = start + (int)reader.TokenStartIndex;
            var isObject = reader.TokenType == JsonTokenType.StartObject;
            reader.Skip();
            members.Add(new(name, nameStart, valueStart, start + (int)reader.BytesConsumed, isObject));
        }

        return members;
    }

    // Raw options may repeat a name: the last one counts, as in JSON.parse.
    private static Member? Find(List<Member> members, string name)
    {
        var index = members.FindLastIndex(member => member.Name == name);
        return index < 0 ? null : members[index];
    }

    // A default value is written where the chart's options have no value on its path; Merge descends only through objects.
    private static bool Survives(JsBindingPath path, ReadOnlySpan<byte> over, int start)
    {
        foreach (var segment in path)
        {
            if (segment is not string name)
                return false;

            if (Find(Members(over, start), name) is not { } member)
                return true;

            if (!member.IsObject)
                return false;

            start = member.ValueStart;
        }

        return false;
    }

    private static JsBindingPath Prefixed(JsBindingPath path)
    {
        var prefixed = JsBindingPath.Root.Append(BaseOption);
        foreach (var segment in path)
            prefixed = prefixed.Append(segment);

        return prefixed;
    }
}
