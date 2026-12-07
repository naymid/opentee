using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenTee.Input.Protocols;

/// <summary>
/// The E6 Connect "TruGolf" route used by the Garmin Golf app: the app connects to the PC on TCP 2483 and sends
/// JSON messages with a "Type" field. Behaviour matches the MIT-licensed gsp-r10-adapter
/// (https://github.com/mholow/gsp-r10-adapter), which accepts any challenge. Garmin reports speeds in mph and a
/// spin axis of 0–360° whose sign is opposite to ours, so it is converted here.
/// This route is opt-in in the settings because it imitates another vendor's software.
/// </summary>
public sealed class E6Session
{
    public const int DefaultPort = 2483;

    private JsonObject? _ball;
    private JsonObject? _club;
    private int _shotNumber;

    /// <summary>True once the app has answered a ping (or finished the challenge); pings are only sent then.</summary>
    public bool PongReceived { get; private set; }

    public sealed record Result(IReadOnlyList<string> Replies, ShotData? Shot, bool Disconnect);

    public Result Handle(string json)
    {
        var replies = new List<string>();
        JsonNode? node;
        try { node = JsonNode.Parse(json); }
        catch (JsonException) { return new Result(replies, null, false); }
        if (node is not JsonObject msg) return new Result(replies, null, false);

        string type = msg["Type"]?.GetValue<string>() ?? "";
        ShotData? shot = null;
        bool disconnect = false;
        switch (type)
        {
            case "Handshake":
                replies.Add(new JsonObject
                {
                    ["Type"] = "Handshake",
                    ["Challenge"] = "",
                    ["E6Version"] = "",
                    ["ProtocolVersion"] = "",
                    ["RequiredProtocolVersion"] = "",
                }.ToJsonString());
                break;
            case "Challenge":
                replies.Add(new JsonObject { ["Type"] = "Authentication", ["Success"] = "true" }.ToJsonString());
                PongReceived = true;
                break;
            case "Pong":
                PongReceived = true;
                break;
            case "SetBallData":
                _ball = msg["BallData"]?.DeepClone() as JsonObject;
                replies.Add(Ack("SetBallData"));
                break;
            case "SetClubData":
                _club = msg["ClubData"]?.DeepClone() as JsonObject;
                replies.Add(Ack("SetClubData"));
                break;
            case "SendShot":
                shot = BuildShot();
                replies.Add(Ack("SendShot"));
                break;
            case "Disconnect":
                disconnect = true;
                break;
            default:
                if (type.Length > 0) replies.Add(Ack(type));
                break;
        }
        return new Result(replies, shot, disconnect);
    }

    private ShotData? BuildShot()
    {
        if (_ball is null) return null;
        double Get(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out double d) ? d : 0;
        double? Opt(JsonObject? o, string k) => o?[k] is JsonValue v && v.TryGetValue(out double d) ? d : null;

        double axisGarmin = Get(_ball, "SpinAxis");
        double axis = -(axisGarmin < 90 ? axisGarmin : axisGarmin - 360);
        double total = Get(_ball, "TotalSpin");
        if (total <= 0 && (Opt(_ball, "BackSpin") is double bs))
        {
            double ss = -(Opt(_ball, "SideSpin") ?? 0);
            total = Math.Sqrt(bs * bs + ss * ss);
            axis = Math.Atan2(ss, bs) * 180 / Math.PI;
        }

        var shot = new ShotData
        {
            Source = InputSource.E6,
            DeviceId = "Garmin (E6 route)",
            ShotNumber = ++_shotNumber,
            BallSpeedMps = Get(_ball, "BallSpeed") * Units.MphToMps,
            VerticalLaunchDeg = Get(_ball, "LaunchAngle"),
            HorizontalLaunchDeg = Get(_ball, "LaunchDirection"),
            TotalSpinRpm = total,
            SpinAxisDeg = axis,
            ClubSpeedMps = Opt(_club, "ClubHeadSpeed") is double cs && cs > 0 ? cs * Units.MphToMps : null,
            ClubPathDeg = Opt(_club, "ClubAnglePath"),
            FaceToTargetDeg = Opt(_club, "ClubAngleFace"),
        };
        return shot;
    }

    /// <summary>Messages the app expects after a shot, in order, with pauses between them (Disarm, ShotComplete, Arm).</summary>
    public IReadOnlyList<string> AfterShotMessages()
    {
        var details = new JsonObject
        {
            ["Apex"] = 0,
            ["BallData"] = _ball?.DeepClone() ?? new JsonObject(),
            ["BallInHole"] = false,
            ["BallLocation"] = "Fairway",
            ["CarryDeviationAngle"] = 0,
            ["TotalDeviationAngle"] = 0,
            ["CarryDeviationFeet"] = 0,
            ["TotalDeviationFeet"] = 0,
            ["CarryDistance"] = 0,
            ["TotalDistance"] = 0,
            ["ClubData"] = _club?.DeepClone() ?? new JsonObject(),
            ["DistanceToPin"] = 0,
        };
        _ball = null;
        _club = null;
        return new[]
        {
            SimCommand("Disarm"),
            new JsonObject { ["Details"] = details, ["Type"] = "SimCommand", ["SubType"] = "ShotComplete" }.ToJsonString(),
            SimCommand("Arm"),
        };
    }

    /// <summary>The keep-alive ping; send every 10 s, only after a pong.</summary>
    public string Ping()
    {
        PongReceived = false;
        return SimCommand("Ping");
    }

    private static string SimCommand(string sub) => new JsonObject { ["SubType"] = sub, ["Type"] = "SimCommand" }.ToJsonString();

    private static string Ack(string sub) => new JsonObject { ["Details"] = "Success.", ["SubType"] = sub, ["Type"] = "ACK" }.ToJsonString();
}
