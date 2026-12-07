using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenTee.Input.Protocols;

/// <summary>
/// Flight Relay Protocol 0.3.0 (CC0, https://github.com/flightrelay/spec): one JSON object per WebSocket text frame,
/// default URL ws://localhost:5880/frp. Shots arrive as shot.trigger → shot.launch / shot.club / ... → shot.finished,
/// correlated by key.shot_id. Units are tagged strings ("67.2mps"); signs are already target-line based.
/// </summary>
public sealed class FrpAccumulator
{
    public const string DefaultUrl = "ws://localhost:5880/frp";
    public const string ProtocolVersion = "0.3.0";

    private sealed class Pending
    {
        public int Number;
        public string From = "";
        public JsonElement? Launch;
        public JsonElement? Club;
        public DateTimeOffset FirstSeen = DateTimeOffset.UtcNow;
        public bool Emitted;
    }

    private readonly Dictionary<string, Pending> _shots = new();
    private readonly Dictionary<string, string> _actorNames = new();

    /// <summary>How long to wait for shot.finished after shot.launch before using what has arrived.</summary>
    public TimeSpan LaunchGrace { get; init; } = TimeSpan.FromSeconds(1.5);

    public sealed record Result(ShotData? Shot, DeviceStatus? Status);

    public Result Handle(string json, DateTimeOffset? now = null)
    {
        var time = now ?? DateTimeOffset.UtcNow;
        using var doc = TryParse(json);
        if (doc is null) return new Result(null, null);
        var root = doc.RootElement;
        string kind = root.Str("kind") ?? "";
        string from = root.Str("from") ?? "";

        if (kind == "bus.actor")
        {
            string name = root.Str("name") ?? from;
            _actorNames[from] = name;
            bool removed = root.Bool("removed") ?? false;
            bool isLm = false;
            if (root.TryGet("roles", out var roles) && roles.ValueKind == JsonValueKind.Array)
                foreach (var r in roles.EnumerateArray()) isLm |= r.GetString() == "launch_monitor";
            if (!isLm) return new Result(null, null);
            bool? ready = null;
            if (root.TryGet("blockers", out var blockers) && blockers.ValueKind == JsonValueKind.Array)
                ready = blockers.GetArrayLength() == 0;
            return new Result(null, new DeviceStatus(InputSource.FlightRelay, name, !removed, removed ? false : ready, null));
        }

        if (!kind.StartsWith("shot.", StringComparison.Ordinal)) return new Result(null, null);
        var key = root.Obj("key");
        string? id = key?.Str("shot_id");
        if (id is null) return new Result(null, null);
        if (!_shots.TryGetValue(id, out var p))
        {
            p = new Pending { Number = (int)(key!.Value.Num("shot_number") ?? 0), From = from, FirstSeen = time };
            _shots[id] = p;
        }

        switch (kind)
        {
            case "shot.launch":
                p.Launch = root.Obj("launch")?.Clone();
                break;
            case "shot.club":
                p.Club = root.Obj("club")?.Clone();
                break;
            case "shot.finished":
                var shot = Emit(id, p);
                return new Result(shot, null);
        }
        return new Result(null, null);
    }

    /// <summary>Call regularly: emits shots whose shot.finished never came.</summary>
    public ShotData? Poll(DateTimeOffset? now = null)
    {
        var time = now ?? DateTimeOffset.UtcNow;
        foreach (var (id, p) in _shots)
        {
            if (!p.Emitted && p.Launch is not null && time - p.FirstSeen > LaunchGrace)
                return Emit(id, p);
        }
        // Forget old shots.
        var stale = new List<string>();
        foreach (var (id, p) in _shots) if (time - p.FirstSeen > TimeSpan.FromMinutes(2)) stale.Add(id);
        foreach (var id in stale) _shots.Remove(id);
        return null;
    }

    private ShotData? Emit(string id, Pending p)
    {
        if (p.Emitted || p.Launch is null) return null;
        p.Emitted = true;
        var l = p.Launch.Value;
        double? speed = Json.TaggedSpeed(l.Str("launch_speed"));
        if (speed is null) return null;

        double? total = l.Num("total_spin_rpm");
        double? axis = l.Num("spin_axis");
        double? back = l.Num("backspin_rpm");
        double? side = l.Num("sidespin_rpm");
        if (back is not null && (total is null || axis is null))
        {
            double ss = side ?? 0;
            total = Math.Sqrt(back.Value * back.Value + ss * ss);
            axis = Math.Atan2(ss, back.Value) * 180 / Math.PI;
        }

        var shot = new ShotData
        {
            Source = InputSource.FlightRelay,
            DeviceId = _actorNames.TryGetValue(p.From, out var n) ? n : p.From,
            ShotNumber = p.Number,
            BallSpeedMps = speed.Value,
            VerticalLaunchDeg = l.Num("launch_elevation") ?? 0,
            HorizontalLaunchDeg = l.Num("launch_azimuth") ?? 0,
            TotalSpinRpm = Math.Max(total ?? 0, 0),
            SpinAxisDeg = axis ?? 0,
        };
        if (p.Club is { } c)
        {
            shot = shot with
            {
                ClubSpeedMps = Json.TaggedSpeed(c.Str("club_speed")),
                ClubPathDeg = c.Num("path"),
                FaceToTargetDeg = c.Num("face_angle"),
                AttackAngleDeg = c.Num("attack_angle"),
                DynamicLoftDeg = c.Num("dynamic_loft"),
            };
        }
        return shot;
    }

    /// <summary>Our own bus.actor announcement (also the heartbeat).</summary>
    public static string ActorMessage(string actorId, double heartbeatSeconds = 5) => new JsonObject
    {
        ["kind"] = "bus.actor",
        ["from"] = actorId,
        ["name"] = "OpenTee",
        ["frp"] = ProtocolVersion,
        ["heartbeat"] = heartbeatSeconds,
        ["roles"] = new JsonArray("collector", "flight_model"),
        ["blockers"] = new JsonArray(),
    }.ToJsonString();

    public static string SyncMessage(string actorId) =>
        new JsonObject { ["kind"] = "bus.sync", ["from"] = actorId }.ToJsonString();

    private static JsonDocument? TryParse(string json)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
    }
}
