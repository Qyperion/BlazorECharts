using System.Text.Json;
using System.Text.Json.Serialization;
using BlazorECharts.Values;

namespace BlazorECharts.Serialization;

/// <summary>Base class for mutable options with explicit property presence.</summary>
/// <remarks>Generated setters must call SetProperty with the exact upstream JSON name, even for default values.</remarks>
public abstract class OptionObject : IJsonOnSerializing
{
    // Names of assigned properties. A data item sets two or three of them and a chart may have 100,000 items: up to Few
    // names are an array that is searched, more are a set.
    private const int Few = 8;

    private object? _assigned;
    private int _assignedCount;
    private Dictionary<string, EChartsValue>? _additional;
    private Dictionary<string, Exception>? _readErrors;

    /// <summary>Gets additional JSON fields. An assigned typed field with the same name is an error.</summary>
    public IDictionary<string, EChartsValue> AdditionalProperties => _additional ??= new(StringComparer.Ordinal);

    // Reading AdditionalProperties would allocate it.
    internal Dictionary<string, EChartsValue>? Additional => _additional;

    /// <summary>Returns whether a setter has assigned the exact, case-sensitive JSON name.</summary>
    public bool IsAssigned(string jsonName) => _assigned switch
    {
        string[] names => names.AsSpan(0, _assignedCount).Contains(jsonName),
        HashSet<string> names => names.Contains(jsonName),
        _ => false,
    };

    private void Assign(string jsonName)
    {
        if (IsAssigned(jsonName))
            return;

        switch (_assigned)
        {
            case null:
                _assigned = new[] { jsonName, null! };
                break;
            case string[] names when _assignedCount < names.Length:
                names[_assignedCount] = jsonName;
                break;
            case string[] names when names.Length < Few:
                Array.Resize(ref names, names.Length * 2);
                names[_assignedCount] = jsonName;
                _assigned = names;
                break;
            case string[] names:
                _assigned = new HashSet<string>(names, StringComparer.Ordinal) { jsonName };
                break;
            case HashSet<string> names:
                names.Add(jsonName);
                break;
        }

        _assignedCount++;
    }

    /// <summary>Stores a value and marks its JSON property as assigned, including null and default values.</summary>
    protected void SetProperty<T>(ref T field, T value, string jsonName)
    {
        ArgumentNullException.ThrowIfNull(jsonName);
        field = value;
        Assign(jsonName);
        _readErrors?.Remove(jsonName);
    }

    /// <summary>Returns a field of a nested event payload, or throws the error of reading it: one malformed field does
    /// not hide the others.</summary>
    internal T Readable<T>(T value, string jsonName) => _readErrors is { } errors && errors.TryGetValue(jsonName, out var error)
        ? throw new JsonException($"Cannot read the payload field {jsonName}: {error.Message}", error) : value;

    internal void DeferReadError(string jsonName, Exception error) => (_readErrors ??= new(StringComparer.Ordinal))[jsonName] = error;

    void IJsonOnSerializing.OnSerializing() => throw new NestedOptionValueException(GetType());
}
