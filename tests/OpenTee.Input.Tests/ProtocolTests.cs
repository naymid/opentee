using System;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenTee.Input;
using OpenTee.Input.Protocols;
using Xunit;

namespace OpenTee.Input.Tests;

public static class Fixtures
{
    /// <summary>The example shot from the GSPro Open Connect v1 spec page, with comments removed.</summary>
    public const string SpecShot = """
    {
      "DeviceID": "GSPro LM 1.1",
      "Units": "Yards",
      "ShotNumber": 13,
      "APIversion": "1",
      "BallData": {
        "Speed": 147.5,
        "SpinAxis": -13.2,
        "TotalSpin": 3250.0,
        "BackSpin": 2500.0,
        "SideSpin": -800.0,
        "HLA": 2.3,
        "VLA": 14.3,
        "CarryDistance": 256.5
      },
      "ClubData": {
        "Speed": 0.0,
        "AngleOfAttack": 0.0,
        "FaceToTarget": 0.0,
        "Lie": 0.0,
        "Loft": 0.0,
        "Path": 0.0,
        "SpeedAtImpact": 0.0,
        "VerticalFaceImpact": 0.0,
        "HorizontalFaceImpact": 0.0,
        "ClosureRate": 0.0
      },
      "ShotDataOptions": {
        "ContainsBallData": true,
        "ContainsClubData": false,
        "LaunchMonitorIsReady": true,
        "LaunchMonitorBallDetected": true,
        "IsHeartBeat": false
      }
    }
    """;

    public const string Heartbeat = """
    {"DeviceID":"GSPro LM 1.1","Units":"Yards","ShotNumber":0,"APIversion":"1",
     "ShotDataOptions":{"ContainsBallData":false,"ContainsClubData":false,"LaunchMonitorIsReady":true,"LaunchMonitorBallDetected":false,"IsHeartBeat":true}}
    """;
}

public class SplitterTests
{
    [Fact]
    public void SplitsGluedObjects()
    {
        var s = new JsonStreamSplitter();
        var outp = s.Push("{\"a\":1}{\"b\":2}\n{\"c\":3}").ToList();
        Assert.Equal(new[] { "{\"a\":1}", "{\"b\":2}", "{\"c\":3}" }, outp);
    }

    [Fact]
    public void JoinsObjectsSplitAcrossReads()
    {
        var s = new JsonStreamSplitter();
        string msg = Fixtures.SpecShot;
        var got = s.Push(msg[..40]).Concat(s.Push(msg[40..200])).Concat(s.Push(msg[200..])).ToList();
        Assert.Single(got);
        Assert.Equal(msg.Trim(), got[0]);
    }

    [Fact]
    public void IgnoresBracesInsideStrings()
    {
        var s = new JsonStreamSplitter();
        var outp = s.Push("{\"name\":\"we{ird}\\\" }\",\"x\":{\"y\":1}}").ToList();
        Assert.Single(outp);
        using var doc = JsonDocument.Parse(outp[0]);
        Assert.Equal("we{ird}\" }", doc.RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public void SkipsGarbageBetweenObjects()
    {
        var s = new JsonStreamSplitter();
        var outp = s.Push("noise}{\"a\":1} more noise ").ToList();
        Assert.Equal(new[] { "{\"a\":1}" }, outp);
    }
}

public class OpenConnectTests
{
    [Fact]
    public void ParsesTheSpecExample()
    {
        var m = Assert.IsType<OpenConnect.Shot>(OpenConnect.Parse(Fixtures.SpecShot));
        var s = m.Data;
        Assert.Equal("GSPro LM 1.1", s.DeviceId);
        Assert.Equal(13, s.ShotNumber);
        Assert.Equal(147.5 * 0.44704, s.BallSpeedMps, 6);
        Assert.Equal(14.3, s.VerticalLaunchDeg, 6);
        Assert.Equal(2.3, s.HorizontalLaunchDeg, 6);
        Assert.Equal(3250, s.TotalSpinRpm, 6);
        Assert.Equal(-13.2, s.SpinAxisDeg, 6);
        Assert.Equal(256.5 * 0.9144, s.DeviceCarryM!.Value, 6);
        Assert.Null(s.ClubSpeedMps); // ContainsClubData is false
    }

    [Fact]
    public void HeartbeatIsAStatusNotAShot()
    {
        var st = Assert.IsType<OpenConnect.Status>(OpenConnect.Parse(Fixtures.Heartbeat));
        Assert.True(st.IsHeartbeat);
        Assert.True(st.Ready);
        Assert.False(st.BallDetected);
    }

    [Fact]
    public void DerivesTotalSpinAndAxisFromComponents()
    {
        string json = """{"DeviceID":"x","BallData":{"Speed":100,"VLA":20,"HLA":0,"BackSpin":6000,"SideSpin":1000},"ShotDataOptions":{"ContainsBallData":true}}""";
        var s = Assert.IsType<OpenConnect.Shot>(OpenConnect.Parse(json)).Data;
        Assert.Equal(Math.Sqrt(6000.0 * 6000 + 1000 * 1000), s.TotalSpinRpm, 6);
        Assert.True(s.SpinAxisDeg > 9 && s.SpinAxisDeg < 10);
        Assert.Equal(6000, s.BackSpinRpm, 3);
        Assert.Equal(1000, s.SideSpinRpm, 3);
    }

    [Fact]
    public void ReadsClubDataWhenFlagged()
    {
        string json = """{"DeviceID":"x","BallData":{"Speed":150,"VLA":12,"HLA":1,"TotalSpin":2800,"SpinAxis":3},"ClubData":{"Speed":105,"Path":2.5,"FaceToTarget":1.0,"AngleOfAttack":3.1,"Loft":14},"ShotDataOptions":{"ContainsBallData":true,"ContainsClubData":true}}""";
        var s = Assert.IsType<OpenConnect.Shot>(OpenConnect.Parse(json)).Data;
        Assert.Equal(105 * 0.44704, s.ClubSpeedMps!.Value, 6);
        Assert.Equal(2.5, s.ClubPathDeg);
        Assert.Equal(1.0, s.FaceToTargetDeg);
        Assert.Equal(3.1, s.AttackAngleDeg);
        Assert.Equal(14, s.DynamicLoftDeg);
    }

    [Fact]
    public void MarksPuttWhenPutterSelected()
    {
        string json = """{"DeviceID":"x","BallData":{"Speed":6,"VLA":1,"HLA":0,"TotalSpin":0,"SpinAxis":0},"ShotDataOptions":{"ContainsBallData":true}}""";
        Assert.True(Assert.IsType<OpenConnect.Shot>(OpenConnect.Parse(json, putterSelected: true)).Data.IsPutt);
    }

    [Fact]
    public void RejectsBrokenMessages()
    {
        Assert.IsType<OpenConnect.Invalid>(OpenConnect.Parse("{not json"));
        Assert.IsType<OpenConnect.Invalid>(OpenConnect.Parse("""{"BallData":{"VLA":10},"ShotDataOptions":{"ContainsBallData":true}}"""));
    }

    [Fact]
    public void PlayerInfoMatchesTheSpec()
    {
        using var doc = JsonDocument.Parse(OpenConnect.PlayerInfo(true, "PT"));
        Assert.Equal(201, doc.RootElement.GetProperty("Code").GetInt32());
        Assert.Equal("RH", doc.RootElement.GetProperty("Player").GetProperty("Handed").GetString());
        Assert.Equal("PT", doc.RootElement.GetProperty("Player").GetProperty("Club").GetString());
    }
}

public class E6Tests
{
    [Fact]
    public void FullHandshakeAndShot()
    {
        var s = new E6Session();
        var h = s.Handle("""{"Type":"Handshake"}""");
        Assert.Contains("\"Type\":\"Handshake\"", h.Replies.Single());
        var c = s.Handle("""{"Type":"Challenge","Challenge":"abc"}""");
        Assert.Contains("\"Type\":\"Authentication\"", c.Replies.Single());
        Assert.True(s.PongReceived);

        var b = s.Handle("""{"Type":"SetBallData","BallData":{"BallSpeed":150.0,"LaunchAngle":12.5,"LaunchDirection":-1.5,"TotalSpin":3000,"SpinAxis":350}}""");
        Assert.Contains("\"SubType\":\"SetBallData\"", b.Replies.Single());
        s.Handle("""{"Type":"SetClubData","ClubData":{"ClubHeadSpeed":102,"ClubAnglePath":1.5,"ClubAngleFace":-0.5}}""");
        var shot = s.Handle("""{"Type":"SendShot"}""");
        Assert.NotNull(shot.Shot);
        var d = shot.Shot!;
        Assert.Equal(150 * 0.44704, d.BallSpeedMps, 6);
        Assert.Equal(12.5, d.VerticalLaunchDeg);
        Assert.Equal(-1.5, d.HorizontalLaunchDeg);
        // Garmin axis 350 = 10° left-tilted in Garmin's sense = +10° (right) in ours, per gsp-r10-adapter.
        Assert.Equal(10, d.SpinAxisDeg, 6);
        Assert.Equal(102 * 0.44704, d.ClubSpeedMps!.Value, 6);

        var after = s.AfterShotMessages();
        Assert.Equal(3, after.Count);
        Assert.Contains("Disarm", after[0]);
        Assert.Contains("ShotComplete", after[1]);
        Assert.Contains("Arm", after[2]);
    }

    [Fact]
    public void SmallGarminAxisFlipsSign()
    {
        var s = new E6Session();
        s.Handle("""{"Type":"SetBallData","BallData":{"BallSpeed":120,"LaunchAngle":16,"LaunchDirection":0,"TotalSpin":7000,"SpinAxis":5}}""");
        Assert.Equal(-5, s.Handle("""{"Type":"SendShot"}""").Shot!.SpinAxisDeg, 6);
    }

    [Fact]
    public void SendShotWithoutBallDataIsIgnored()
    {
        Assert.Null(new E6Session().Handle("""{"Type":"SendShot"}""").Shot);
    }
}

public class FlightRelayTests
{
    private const string Launch = """{"kind":"shot.launch","from":"7d2f9a41c03be856","key":{"shot_id":"550e8400-e29b-41d4-a716-446655440000","shot_number":42},"launch":{"launch_speed":"67.2mps","launch_azimuth":-1.3,"launch_elevation":14.2,"backspin_rpm":3200,"sidespin_rpm":-450,"total_spin_rpm":3231,"spin_axis":-8.0}}""";
    private const string Club = """{"kind":"shot.club","from":"7d2f9a41c03be856","key":{"shot_id":"550e8400-e29b-41d4-a716-446655440000","shot_number":42},"club":{"club_speed":"94mph","path":-2.1,"attack_angle":-3.5,"face_angle":1.2,"dynamic_loft":18.4}}""";
    private const string Finished = """{"kind":"shot.finished","from":"7d2f9a41c03be856","key":{"shot_id":"550e8400-e29b-41d4-a716-446655440000","shot_number":42}}""";

    [Fact]
    public void AccumulatesUntilFinished()
    {
        var acc = new FrpAccumulator();
        acc.Handle("""{"kind":"bus.actor","from":"7d2f9a41c03be856","name":"Eagle One X4K2","frp":"0.3.0","heartbeat":5,"roles":["launch_monitor"],"blockers":[]}""");
        Assert.Null(acc.Handle(Launch).Shot);
        Assert.Null(acc.Handle(Club).Shot);
        var s = acc.Handle(Finished).Shot;
        Assert.NotNull(s);
        Assert.Equal("Eagle One X4K2", s!.DeviceId);
        Assert.Equal(42, s.ShotNumber);
        Assert.Equal(67.2, s.BallSpeedMps, 6);
        Assert.Equal(-1.3, s.HorizontalLaunchDeg);
        Assert.Equal(3231, s.TotalSpinRpm);
        Assert.Equal(-8.0, s.SpinAxisDeg);
        Assert.Equal(94 * 0.44704, s.ClubSpeedMps!.Value, 6);
        Assert.Equal(1.2, s.FaceToTargetDeg);
        // A repeated finished message must not emit twice.
        Assert.Null(acc.Handle(Finished).Shot);
    }

    [Fact]
    public void EmitsAfterGraceWhenFinishedNeverArrives()
    {
        var acc = new FrpAccumulator();
        var t0 = DateTimeOffset.UtcNow;
        acc.Handle(Launch, t0);
        Assert.Null(acc.Poll(t0.AddSeconds(0.5)));
        Assert.NotNull(acc.Poll(t0.AddSeconds(2)));
    }

    [Fact]
    public void ActorStatusReportsReadiness()
    {
        var r = new FrpAccumulator().Handle("""{"kind":"bus.actor","from":"a","name":"LM","frp":"0.3.0","heartbeat":5,"roles":["launch_monitor"],"blockers":["no_ball"]}""");
        Assert.NotNull(r.Status);
        Assert.False(r.Status!.Ready);
    }

    [Theory]
    [InlineData("67.2mps", 67.2)]
    [InlineData("150mph", 150 * 0.44704)]
    [InlineData("100kph", 100 / 3.6)]
    [InlineData("10fps", 3.048)]
    public void ParsesTaggedSpeeds(string s, double mps) => Assert.Equal(mps, Json.TaggedSpeed(s)!.Value, 6);

    [Theory]
    [InlineData("180.5m", 180.5)]
    [InlineData("100yd", 91.44)]
    [InlineData("0.5in", 0.0127)]
    [InlineData("12mm", 0.012)]
    public void ParsesTaggedDistances(string s, double m) => Assert.Equal(m, Json.TaggedDistance(s)!.Value, 6);
}

public class OpenGolfSimTests
{
    [Fact]
    public void ParsesImperialShot()
    {
        var s = Assert.IsType<OpenGolfSim.Shot>(OpenGolfSim.Parse("""{"type":"shot","unit":"imperial","shot":{"ballSpeed":150,"verticalLaunchAngle":12,"horizontalLaunchAngle":-2,"spinSpeed":2800,"spinAxis":4}}""")).Data;
        Assert.Equal(150 * 0.44704, s.BallSpeedMps, 6);
        Assert.Equal(-2, s.HorizontalLaunchDeg);
        Assert.Equal(4, s.SpinAxisDeg);
    }

    [Fact]
    public void ParsesDeviceStatus() =>
        Assert.True(Assert.IsType<OpenGolfSim.Status>(OpenGolfSim.Parse("""{"type":"device","status":"ready"}""")).Ready);
}

public class PlausibilityTests
{
    [Fact]
    public void RejectsGlitches()
    {
        var hub = new InputHub(new InputSettings { OpenConnectEnabled = false, FlightRelayEnabled = false, OpenGolfSimEnabled = false });
        Assert.False(hub.Submit(new ShotData { BallSpeedMps = 0 }, out _));
        Assert.False(hub.Submit(new ShotData { BallSpeedMps = 200 }, out _));
        Assert.False(hub.Submit(new ShotData { BallSpeedMps = 60, VerticalLaunchDeg = 90 }, out _));
        Assert.True(hub.Submit(new ShotData { BallSpeedMps = 60, VerticalLaunchDeg = 12, TotalSpinRpm = 2500 }, out _));
    }
}

/// <summary>Real sockets: a fake launch monitor talks to the hub over TCP.</summary>
public class EndToEndTests
{
    private static async Task<InputEvent> NextShotOrFail(InputHub hub, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            while (hub.TryDequeue(out var e)) if (e is ShotEvent) return e!;
            await Task.Delay(10);
        }
        throw new TimeoutException("no shot arrived");
    }

    private static async Task<string> ReadUntil(NetworkStream s, Func<string, bool> done, TimeSpan timeout)
    {
        var buf = new byte[8192];
        var sb = new StringBuilder();
        using var cts = new CancellationTokenSource(timeout);
        while (!done(sb.ToString()))
        {
            int n = await s.ReadAsync(buf, cts.Token);
            if (n == 0) break;
            sb.Append(Encoding.UTF8.GetString(buf, 0, n));
        }
        return sb.ToString();
    }

    [Fact]
    public async Task OpenConnect_ShotInTwoPieces_Gets200_And201FollowsClubChange()
    {
        using var hub = new InputHub(new InputSettings { OpenConnectPort = 0, FlightRelayEnabled = false, OpenGolfSimEnabled = false });
        hub.Start();
        int port = hub.Listeners.Single().Port;

        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port);
        var s = tcp.GetStream();
        // The sim greets a new device with its player info.
        var greet = await ReadUntil(s, t => t.Contains("\"Code\":201"), TimeSpan.FromSeconds(3));
        Assert.Contains("\"Club\":\"DR\"", greet);

        byte[] msg = Encoding.UTF8.GetBytes(Fixtures.SpecShot);
        await s.WriteAsync(msg.AsMemory(0, 100));
        await Task.Delay(50);
        await s.WriteAsync(msg.AsMemory(100));
        var reply = await ReadUntil(s, t => t.Contains("\"Code\":200"), TimeSpan.FromSeconds(3));
        Assert.Contains("\"Code\":200", reply);

        var shot = Assert.IsType<ShotEvent>(await NextShotOrFail(hub, TimeSpan.FromSeconds(3)));
        Assert.Equal(147.5 * 0.44704, shot.Shot.BallSpeedMps, 6);

        hub.SetPlayer(true, "PT");
        var info = await ReadUntil(s, t => t.Contains("\"Club\":\"PT\""), TimeSpan.FromSeconds(3));
        Assert.Contains("\"Code\":201", info);
    }

    [Fact]
    public async Task E6_GarminAppConversation()
    {
        using var hub = new InputHub(new InputSettings { OpenConnectEnabled = false, E6Enabled = true, E6Port = 0, FlightRelayEnabled = false, OpenGolfSimEnabled = false });
        hub.Start();
        int port = hub.Listeners.Single().Port;

        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port);
        var s = tcp.GetStream();
        async Task Send(string j) => await s.WriteAsync(Encoding.UTF8.GetBytes(j));

        await Send("""{"Type":"Handshake"}""");
        await ReadUntil(s, t => t.Contains("Handshake"), TimeSpan.FromSeconds(3));
        await Send("""{"Type":"Challenge","Challenge":"x"}""");
        await ReadUntil(s, t => t.Contains("Authentication"), TimeSpan.FromSeconds(3));
        await Send("""{"Type":"SetBallData","BallData":{"BallSpeed":120.0,"LaunchAngle":16.3,"LaunchDirection":0.5,"TotalSpin":7097,"SpinAxis":2}}""");
        await Send("""{"Type":"SendShot"}""");
        var all = await ReadUntil(s, t => t.Contains("\"SubType\":\"Arm\""), TimeSpan.FromSeconds(5));
        Assert.Contains("ShotComplete", all);

        var shot = Assert.IsType<ShotEvent>(await NextShotOrFail(hub, TimeSpan.FromSeconds(3)));
        Assert.Equal(-2, shot.Shot.SpinAxisDeg, 6);
        Assert.Equal(InputSource.E6, shot.Shot.Source);
    }

    [Fact]
    public async Task OpenGolfSim_NewlineDelimitedShot()
    {
        using var hub = new InputHub(new InputSettings { OpenConnectEnabled = false, FlightRelayEnabled = false, OpenGolfSimPort = 0 });
        hub.Start();
        int port = hub.Listeners.Single().Port;
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port);
        await tcp.GetStream().WriteAsync(Encoding.UTF8.GetBytes("{\"type\":\"device\",\"status\":\"ready\"}\n{\"type\":\"shot\",\"unit\":\"imperial\",\"shot\":{\"ballSpeed\":160,\"verticalLaunchAngle\":11,\"horizontalLaunchAngle\":0,\"spinSpeed\":2600,\"spinAxis\":0}}\n"));
        var shot = Assert.IsType<ShotEvent>(await NextShotOrFail(hub, TimeSpan.FromSeconds(3)));
        Assert.Equal(160 * 0.44704, shot.Shot.BallSpeedMps, 6);
    }

    [Fact]
    public void BusyPort_ReportsAClearError()
    {
        var blocker = new TcpListener(System.Net.IPAddress.Loopback, 0);
        blocker.Start();
        int port = ((System.Net.IPEndPoint)blocker.LocalEndpoint).Port;
        try
        {
            using var hub = new InputHub(new InputSettings { OpenConnectPort = port, FlightRelayEnabled = false, OpenGolfSimEnabled = false });
            hub.Start();
            var l = hub.Listeners.Single();
            Assert.False(l.IsListening);
            Assert.Contains("already in use", l.Error);
        }
        finally { blocker.Stop(); }
    }
}
