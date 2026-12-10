using System.Globalization;

namespace Zaldaryon.Pharos.MSTest.Execution;

/// <summary>Names a data row the way MSTest does: <c>Method ("text",2)</c>.</summary>
internal static class MSTestNames
{
    public static string DisplayName(string method, object?[]? arguments) =>
        arguments is not { Length: > 0 } ? method : $"{method} ({string.Join(",", arguments.Select(Format))})";

    private static string Format(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text + "\"",
        char character => "'" + character + "'",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}
