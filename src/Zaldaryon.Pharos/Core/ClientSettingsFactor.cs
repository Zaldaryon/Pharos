namespace Zaldaryon.Pharos.Core;

/// <summary>
/// A finite set of values for one <c>clientsettings.json</c> key in a pairwise settings space.
/// </summary>
public sealed class ClientSettingsFactor
{
    /// <summary>
    /// Creates a factor whose values are tried against every value in the other factors.
    /// </summary>
    /// <param name="key">A setting key, such as <c>guiScale</c>.</param>
    /// <param name="values">Distinct values supported by <see cref="ClientSettingsDriver"/>.</param>
    /// <exception cref="ArgumentException">The key or values are invalid.</exception>
    public ClientSettingsFactor(string key, params object[] values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(values);
        key = key.Trim();
        if (values.Length == 0) throw new ArgumentException("A settings factor needs at least one value.", nameof(values));

        HashSet<object> distinctValues = [];
        foreach (object? value in values)
        {
            if (value == null)
            {
                throw new ArgumentException("Settings factors support only non-null bool, int, float, and string values.", nameof(values));
            }
            Type type = value.GetType();
            if (type != typeof(bool) && type != typeof(int) && type != typeof(float) && type != typeof(string))
            {
                throw new ArgumentException("Settings factors support only non-null bool, int, float, and string values.", nameof(values));
            }
            if (type == typeof(float) && !float.IsFinite((float)value))
            {
                throw new ArgumentException("Settings factor values must be finite.", nameof(values));
            }
            if (!distinctValues.Add(value)) throw new ArgumentException($"The setting factor '{key}' repeats the value '{value}'.", nameof(values));
        }

        Key = key;
        Values = Array.AsReadOnly((object[])values.Clone());
    }

    /// <summary>The setting key in <c>clientsettings.json</c>.</summary>
    public string Key { get; }

    /// <summary>The distinct values to include for this setting.</summary>
    public IReadOnlyList<object> Values { get; }
}
