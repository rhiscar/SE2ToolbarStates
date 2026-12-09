namespace SE2ToolbarStates;

/// <summary>
/// Turns what one toolbar slot controls (a block or a whole group) into the short label drawn on
/// the slot: the current value of the property its action changes (ON/OFF, a mode, a number),
/// "MIX" when a group disagrees, plus the average fill when the blocks store something.
/// Values arrive as plain bool / string (enum name) / double.
/// </summary>
internal static class SlotState
{
    public static string? Format(List<object> values, List<double> fills)
    {
        var parts = new List<string>(2);
        if (FormatValue(values) is string v)
            parts.Add(v);
        if (fills.Count > 0)
            parts.Add($"{(int)Math.Round(100 * fills.Average())}%");
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    private static string? FormatValue(List<object> values)
    {
        if (values.Count == 0)
            return null;
        switch (values[0])
        {
            case bool:
                int on = values.Count(x => x is true);
                if (on == values.Count) return "ON";
                if (on == 0) return "OFF";
                return $"MIX {on}/{values.Count}";
            case double:
                double avg = values.OfType<double>().Average();
                return avg.ToString(Math.Abs(avg) >= 100 ? "0" : "0.##");
            case string first:
                return values.All(x => x is string s && s == first) ? Short(first) : "MIX";
            default:
                return null;
        }
    }

    // Short enough to fit across one toolbar button.
    private static string Short(string name) => name switch
    {
        "Auto" => "AUTO",
        "Charge" => "CHG",
        "Discharge" => "DIS",
        _ => name.Length <= 6 ? name.ToUpperInvariant() : name[..5].ToUpperInvariant() + ".",
    };
}
