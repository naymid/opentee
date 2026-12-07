using System;
using System.Globalization;
using System.Text.Json;

namespace OpenTee.Input;

/// <summary>Lenient JSON reading: case-insensitive names, numbers that arrive as strings, missing fields.</summary>
internal static class Json
{
    public static bool TryGet(this JsonElement e, string name, out JsonElement value)
    {
        value = default;
        if (e.ValueKind != JsonValueKind.Object) return false;
        foreach (var p in e.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = p.Value;
                return value.ValueKind != JsonValueKind.Null && value.ValueKind != JsonValueKind.Undefined;
            }
        }
        return false;
    }

    public static double? Num(this JsonElement e, string name)
    {
        if (!e.TryGet(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)) return d;
        if (v.ValueKind == JsonValueKind.String &&
            double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
        return null;
    }

    public static string? Str(this JsonElement e, string name)
    {
        if (!e.TryGet(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    public static bool? Bool(this JsonElement e, string name)
    {
        if (!e.TryGet(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(v.GetString(), out bool b) ? b : null,
            JsonValueKind.Number => v.TryGetInt32(out int i) ? i != 0 : null,
            _ => null,
        };
    }

    public static JsonElement? Obj(this JsonElement e, string name) =>
        e.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    /// <summary>Parses a Flight Relay unit-tagged speed such as "67.2mps" or "150mph" into m/s.</summary>
    public static double? TaggedSpeed(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        (string suffix, double factor)[] units = { ("mps", 1.0), ("mph", Units.MphToMps), ("kph", Units.KphToMps), ("fps", Units.FpsToMps) };
        foreach (var (suffix, factor) in units)
        {
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                double.TryParse(s[..^suffix.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return v * factor;
        }
        return null;
    }

    /// <summary>Parses a unit-tagged distance ("180.5m", "197yd", "12ft", "0.47in", "12mm", "3cm") into metres.</summary>
    public static double? TaggedDistance(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        (string suffix, double factor)[] units = { ("mm", 0.001), ("cm", 0.01), ("yd", Units.YardsToM), ("ft", Units.FeetToM), ("in", 0.0254), ("m", 1.0) };
        foreach (var (suffix, factor) in units)
        {
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                double.TryParse(s[..^suffix.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return v * factor;
        }
        return null;
    }
}
