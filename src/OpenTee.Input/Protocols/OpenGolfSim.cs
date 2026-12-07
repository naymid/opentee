using System;
using System.Text.Json;

namespace OpenTee.Input.Protocols;

/// <summary>
/// OpenGolfSim developer API shape: newline-delimited JSON on TCP 3111.
/// {"type":"device","status":"ready|busy"} and
/// {"type":"shot","unit":"imperial|metric","shot":{"ballSpeed","verticalLaunchAngle","horizontalLaunchAngle","spinSpeed","spinAxis"}}.
/// Metric ball speed is taken as m/s (unconfirmed; imperial is mph).
/// </summary>
public static class OpenGolfSim
{
    public const int DefaultPort = 3111;

    public abstract record Message;
    public sealed record Shot(ShotData Data) : Message;
    public sealed record Status(bool Ready) : Message;
    public sealed record Ignored : Message;

    public static Message Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return new Ignored(); }
        using (doc)
        {
            var root = doc.RootElement;
            switch (root.Str("type"))
            {
                case "device":
                    return new Status(string.Equals(root.Str("status"), "ready", StringComparison.OrdinalIgnoreCase));
                case "shot":
                    var s = root.Obj("shot");
                    if (s is null) return new Ignored();
                    bool metric = string.Equals(root.Str("unit"), "metric", StringComparison.OrdinalIgnoreCase);
                    double speed = s.Value.Num("ballSpeed") ?? 0;
                    return new Shot(new ShotData
                    {
                        Source = InputSource.OpenGolfSim,
                        DeviceId = "OpenGolfSim client",
                        BallSpeedMps = metric ? speed : speed * Units.MphToMps,
                        VerticalLaunchDeg = s.Value.Num("verticalLaunchAngle") ?? 0,
                        HorizontalLaunchDeg = s.Value.Num("horizontalLaunchAngle") ?? 0,
                        TotalSpinRpm = s.Value.Num("spinSpeed") ?? 0,
                        SpinAxisDeg = s.Value.Num("spinAxis") ?? 0,
                    });
                default:
                    return new Ignored();
            }
        }
    }
}
