using System;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenTee.Input.Protocols;

/// <summary>
/// GSPro Open Connect API v1 (https://gsprogolf.com/GSProConnectV1.html). The launch monitor connects to the sim
/// on TCP 921 and sends JSON; the sim answers 200 per shot and pushes 201 with the player's handedness and club.
/// Every known connector sends speeds in mph, angles in degrees and spin in rpm, whatever "Units" says
/// ("Units" only names the distance unit for CarryDistance).
/// </summary>
public static class OpenConnect
{
    public const int DefaultPort = 921;

    public abstract record Message;
    public sealed record Shot(ShotData Data) : Message;
    public sealed record Status(string DeviceId, bool? Ready, bool? BallDetected, bool IsHeartbeat) : Message;
    public sealed record Invalid(string Reason) : Message;

    /// <param name="putterSelected">True when the sim's current club is the putter (we told the device with a 201).</param>
    public static Message Parse(string json, bool putterSelected = false)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { return new Invalid("not JSON: " + ex.Message); }

        using (doc)
        {
            var root = doc.RootElement;
            string device = root.Str("DeviceID") ?? "unknown";
            var options = root.Obj("ShotDataOptions");
            bool containsBall = options?.Bool("ContainsBallData") ?? root.TryGet("BallData", out _);
            bool heartbeat = options?.Bool("IsHeartBeat") ?? false;
            bool? ready = options?.Bool("LaunchMonitorIsReady");
            bool? detected = options?.Bool("LaunchMonitorBallDetected");

            if (heartbeat || !containsBall)
                return new Status(device, ready, detected, heartbeat);

            var ball = root.Obj("BallData");
            if (ball is null) return new Invalid("ContainsBallData is true but BallData is missing");
            var b = ball.Value;

            double? speed = b.Num("Speed");
            if (speed is null) return new Invalid("BallData.Speed is missing");
            double vla = b.Num("VLA") ?? 0;
            double hla = b.Num("HLA") ?? 0;

            double? total = b.Num("TotalSpin");
            double? axis = b.Num("SpinAxis");
            double? back = b.Num("BackSpin");
            double? side = b.Num("SideSpin");
            if ((total is null || total == 0) && (back is not null || side is not null))
            {
                double bs = back ?? 0, ss = side ?? 0;
                total = Math.Sqrt(bs * bs + ss * ss);
                axis = Math.Atan2(ss, bs) * 180 / Math.PI;
            }

            string units = root.Str("Units") ?? "Yards";
            double distFactor = units.StartsWith("Met", StringComparison.OrdinalIgnoreCase) ? 1.0 : Units.YardsToM;

            ShotData shot = new()
            {
                Source = InputSource.OpenConnect,
                DeviceId = device,
                ShotNumber = (int)(root.Num("ShotNumber") ?? 0),
                BallSpeedMps = speed.Value * Units.MphToMps,
                VerticalLaunchDeg = vla,
                HorizontalLaunchDeg = hla,
                TotalSpinRpm = Math.Max(total ?? 0, 0),
                SpinAxisDeg = axis ?? 0,
                DeviceCarryM = b.Num("CarryDistance") is double c && c > 0 ? c * distFactor : null,
                IsPutt = putterSelected,
            };

            var club = (options?.Bool("ContainsClubData") ?? false) ? root.Obj("ClubData") : null;
            if (club is { } cd)
            {
                double? clubSpeed = cd.Num("Speed") ?? cd.Num("SpeedAtImpact");
                shot = shot with
                {
                    ClubSpeedMps = clubSpeed is > 0 ? clubSpeed * Units.MphToMps : null,
                    ClubPathDeg = cd.Num("Path"),
                    FaceToTargetDeg = cd.Num("FaceToTarget"),
                    AttackAngleDeg = cd.Num("AngleOfAttack"),
                    DynamicLoftDeg = cd.Num("Loft"),
                };
            }
            return new Shot(shot);
        }
    }

    public static string ShotReceivedResponse() =>
        new JsonObject { ["Code"] = 200, ["Message"] = "Shot received successfully" }.ToJsonString();

    public static string ErrorResponse(string reason) =>
        new JsonObject { ["Code"] = 501, ["Message"] = "Failure Occured: " + reason }.ToJsonString();

    /// <param name="rightHanded">Player handedness.</param>
    /// <param name="club">Open Connect club code, e.g. "DR", "7I", "PW", "PT".</param>
    public static string PlayerInfo(bool rightHanded, string club) => new JsonObject
    {
        ["Code"] = 201,
        ["Message"] = "GSPro Player Information",
        ["Player"] = new JsonObject { ["Handed"] = rightHanded ? "RH" : "LH", ["Club"] = club },
    }.ToJsonString();
}
