using System;
using System.Diagnostics;
using System.Linq;
using OpenTee.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenTee.Physics.Tests;

public class TourValidationTests
{
    private readonly ITestOutputHelper _out;
    public TourValidationTests(ITestOutputHelper output) => _out = output;

    private static readonly ShotSimulator CarrySim = new(options: new SimulationOptions { StopAtLanding = true });
    private static readonly FlatGround Flat = new();

    private static (double carryYd, double apexYd, double landDeg) Fly(TourShot s)
    {
        var r = CarrySim.Simulate(LaunchData.FromImperial(s.BallSpeedMph, s.LaunchDeg, 0, s.SpinRpm, 0), Flat);
        return (r.Carry / LaunchData.YardsToMetres, r.Apex / LaunchData.YardsToMetres, r.LandingAngleDeg);
    }

    public static TheoryData<string, string> Verified() => new TheoryDataBuilder(TourData.All.Where(s => s.Verified));
    public static TheoryData<string, string> Unverified() => new TheoryDataBuilder(TourData.All.Where(s => !s.Verified));

    private sealed class TheoryDataBuilder : TheoryData<string, string>
    {
        public TheoryDataBuilder(System.Collections.Generic.IEnumerable<TourShot> rows) { foreach (var r in rows) Add(r.Tour, r.Club); }
    }

    private static TourShot Row(string tour, string club) => TourData.All.Single(s => s.Tour == tour && s.Club == club);

    [Theory]
    [MemberData(nameof(Verified))]
    public void VerifiedRows_CarryWithin3Percent_ApexWithin10Percent(string tour, string club)
    {
        var s = Row(tour, club);
        var (carry, apex, land) = Fly(s);
        _out.WriteLine($"{tour} {club}: carry {carry:0.0} vs {s.CarryYd}, apex {apex:0.0} vs {s.HeightYd}, land {land:0.0} vs {s.LandAngleDeg}");
        Assert.InRange(carry, s.CarryYd * 0.97, s.CarryYd * 1.03);
        Assert.InRange(apex, s.HeightYd * 0.90, s.HeightYd * 1.10);
    }

    [Theory]
    [MemberData(nameof(Unverified))]
    public void UnverifiedRows_CarryWithin8Percent(string tour, string club)
    {
        var s = Row(tour, club);
        var (carry, apex, land) = Fly(s);
        _out.WriteLine($"{tour} {club}: carry {carry:0.0} vs {s.CarryYd}, apex {apex:0.0} vs {s.HeightYd}, land {land:0.0} vs {s.LandAngleDeg}");
        Assert.InRange(carry, s.CarryYd * 0.92, s.CarryYd * 1.08);
    }
}

public class BehaviourTests
{
    private static readonly FlatGround Fairway = new(0, Surface.Fairway);
    private static readonly LaunchData PgaDriver = LaunchData.FromImperial(167, 10.9, 0, 2686, 0);
    private static readonly LaunchData PgaPw = LaunchData.FromImperial(102, 24.2, 0, 9304, 0);
    private static double Yd(double m) => m / LaunchData.YardsToMetres;

    [Fact]
    public void Driver_RollsOutLikeATourDrive()
    {
        var r = new ShotSimulator().Simulate(PgaDriver, Fairway);
        double roll = Yd(r.Total - r.Carry);
        Assert.InRange(roll, 12, 32);
    }

    [Fact]
    public void Wedge_StopsQuicklyOnAGreen()
    {
        var r = new ShotSimulator().Simulate(PgaPw, new FlatGround(0, Surface.Green));
        double roll = Yd(r.Total - r.Carry);
        Assert.InRange(roll, -4, 4);
    }

    [Fact]
    public void SevenIron_ReleasesAFewYardsOnAGreen()
    {
        var r = new ShotSimulator().Simulate(LaunchData.FromImperial(120, 16.3, 0, 7097, 0), new FlatGround(0, Surface.Green));
        Assert.InRange(Yd(r.Total - r.Carry), 1, 10);
    }

    [Fact]
    public void FirmConditions_RollFurther_SoftRollLess()
    {
        double Roll(double firm) { var r = new ShotSimulator(conditions: GroundConditions.Normal with { Firmness = firm }).Simulate(PgaDriver, Fairway); return r.Total - r.Carry; }
        Assert.True(Roll(1.4) > Roll(1.0) + 2);
        Assert.True(Roll(0.6) < Roll(1.0) - 2);
    }

    [Fact]
    public void PositiveSpinAxis_CurvesRight_NegativeCurvesLeft()
    {
        var sim = new ShotSimulator(options: new SimulationOptions { StopAtLanding = true });
        var fade = sim.Simulate(PgaDriver with { SpinAxisDeg = 15 }, Fairway);
        var draw = sim.Simulate(PgaDriver with { SpinAxisDeg = -15 }, Fairway);
        Assert.True(fade.CarrySide > 10, $"fade side {fade.CarrySide}");
        Assert.True(draw.CarrySide < -10, $"draw side {draw.CarrySide}");
        Assert.Equal(fade.CarrySide, -draw.CarrySide, 6);
    }

    [Fact]
    public void PositiveHla_StartsRight()
    {
        var sim = new ShotSimulator(options: new SimulationOptions { StopAtLanding = true });
        var r = sim.Simulate(PgaDriver with { HorizontalLaunchDeg = 3 }, Fairway);
        Assert.True(r.CarrySide > 5);
    }

    [Fact]
    public void Headwind_ShortensCarry_TailwindLengthens()
    {
        var o = new SimulationOptions { StopAtLanding = true };
        double calm = new ShotSimulator(options: o).Simulate(PgaDriver, Fairway).Carry;
        double head = new ShotSimulator(air: Atmosphere.Standard with { WindSpeed = 5, WindDirectionDeg = 180 }, options: o).Simulate(PgaDriver, Fairway).Carry;
        double tail = new ShotSimulator(air: Atmosphere.Standard with { WindSpeed = 5, WindDirectionDeg = 0 }, options: o).Simulate(PgaDriver, Fairway).Carry;
        Assert.True(head < calm - 5, $"head {head} calm {calm}");
        Assert.True(tail > calm + 3, $"tail {tail} calm {calm}");
    }

    [Fact]
    public void Altitude_AddsAboutSixPercentInDenver()
    {
        var o = new SimulationOptions { StopAtLanding = true };
        double sea = new ShotSimulator(options: o).Simulate(PgaDriver, Fairway).Carry;
        double denver = new ShotSimulator(air: Atmosphere.Standard with { AltitudeM = 1609 }, options: o).Simulate(PgaDriver, Fairway).Carry;
        double gain = denver / sea - 1;
        Assert.InRange(gain, 0.04, 0.11);
    }

    [Fact]
    public void AirDensity_IsStandardAtSeaLevel()
    {
        Assert.InRange(Atmosphere.Standard.AirDensity, 1.16, 1.19);
        Assert.InRange((Atmosphere.Standard with { AltitudeM = 1609 }).AirDensity, 0.95, 1.01);
    }

    [Theory]
    [InlineData(9.0)]
    [InlineData(11.0)]
    [InlineData(13.0)]
    public void StimpReleaseSpeed_RollsAboutTheStimpDistance(double stimpFeet)
    {
        var sim = new ShotSimulator(conditions: GroundConditions.Normal with { StimpFeet = stimpFeet });
        // A putt with forward roll already established, released at the Stimpmeter's 1.83 m/s.
        var putt = new LaunchData { BallSpeedMps = 1.83, VerticalLaunchDeg = 0.5, TotalSpinRpm = 1.83 / Ball.Radius * 60 / (2 * Math.PI), SpinAxisDeg = 180 };
        var r = sim.Simulate(putt, new FlatGround(0, Surface.Green));
        double feet = r.Total / 0.3048;
        Assert.InRange(feet, stimpFeet * 0.85, stimpFeet * 1.15);
    }

    [Fact]
    public void Putt_BreaksDownhill()
    {
        // Green slopes down to the right (+Z side is lower).
        var green = new PlaneGround(0, -0.02, Surface.Green);
        var putt = new LaunchData { BallSpeedMps = 2.2, VerticalLaunchDeg = 0.5 };
        var r = new ShotSimulator().Simulate(putt, green);
        Assert.True(r.TotalSide > 0.05, $"side {r.TotalSide}");
    }

    [Fact]
    public void BunkerLanding_BarelyRolls()
    {
        var r = new ShotSimulator().Simulate(LaunchData.FromImperial(120, 16.3, 0, 7097, 0), new FlatGround(0, Surface.Bunker));
        Assert.InRange(Yd(r.Total - r.Carry), -1, 3);
    }

    [Fact]
    public void WaterLanding_EndsInHazard()
    {
        var r = new ShotSimulator().Simulate(PgaDriver, new FlatGround(0, Surface.Water));
        Assert.True(r.EndedInHazard);
        Assert.Equal(r.Carry, r.Total, 3);
    }

    [Fact]
    public void BackAndSideSpin_RoundTrip()
    {
        var l = LaunchData.FromBackAndSideSpin(70, 12, 0, 2500, -800);
        Assert.Equal(2500, l.BackSpinRpm, 6);
        Assert.Equal(-800, l.SideSpinRpm, 6);
        Assert.True(l.SpinAxisDeg < 0);
    }

    [Fact]
    public void Simulation_IsDeterministic()
    {
        var a = new ShotSimulator().Simulate(PgaDriver with { SpinAxisDeg = 7 }, Fairway);
        var b = new ShotSimulator().Simulate(PgaDriver with { SpinAxisDeg = 7 }, Fairway);
        Assert.Equal(a.RestPoint, b.RestPoint);
        Assert.Equal(a.Trajectory.Count, b.Trajectory.Count);
    }
}

/// <summary>Timing runs alone: in parallel with the other test classes it measures CPU contention, not the simulator.</summary>
[CollectionDefinition("Timing", DisableParallelization = true)]
public class TimingCollection { }

[Collection("Timing")]
public class TimingTests
{
    [Fact]
    public void FullDriverShot_ComputesInUnder20ms()
    {
        var ground = new FlatGround(0, Surface.Fairway);
        var driver = LaunchData.FromImperial(167, 10.9, 0, 2686, 0);
        var sim = new ShotSimulator();
        sim.Simulate(driver, ground); // warm up the JIT
        double ms = double.MaxValue;
        for (int i = 0; i < 20; i++)
        {
            var sw = Stopwatch.StartNew();
            sim.Simulate(driver with { SpinAxisDeg = i }, ground);
            ms = Math.Min(ms, sw.Elapsed.TotalMilliseconds);
        }
        Assert.True(ms < 20, $"{ms:0.00} ms per shot");
    }
}

public class AimedGroundTests
{
    private static readonly LaunchData Iron7 = LaunchData.FromImperial(120, 16.3, 0, 7097, 0);

    [Fact]
    public void RoundTrip_IsIdentity()
    {
        var g = new AimedGround(new FlatGround(), 12, -7, 37);
        var p = new Vec3(30, 2, -4);
        var back = g.ToLocal(g.ToWorld(p));
        Assert.Equal(p.X, back.X, 9);
        Assert.Equal(p.Z, back.Z, 9);
    }

    [Fact]
    public void ShotAimedAlongZ_LandsAlongZ()
    {
        var aimed = new AimedGround(new FlatGround(), 5, 5, 90);
        var sim = new ShotSimulator();
        var local = sim.Simulate(Iron7, aimed);
        var world = aimed.ToWorld(local);
        Assert.Equal(5, world.RestPoint.X, 1);
        Assert.Equal(5 + local.RestPoint.X, world.RestPoint.Z, 6);
        Assert.Equal(local.Total, world.Total);
    }

    [Fact]
    public void Uphill_InAimDirection_IsShorter()
    {
        var sim = new ShotSimulator();
        var flat = sim.Simulate(Iron7, new FlatGround());
        // World rises toward +Z; aim the shot along +Z, so it plays uphill.
        var up = sim.Simulate(Iron7, new AimedGround(new PlaneGround(0, 0.08, Surface.Fairway), 0, 0, 90));
        var across = sim.Simulate(Iron7, new AimedGround(new PlaneGround(0.08, 0, Surface.Fairway), 0, 0, 90));
        Assert.True(up.Carry < flat.Carry - 3, $"uphill {up.Carry:0.0} vs flat {flat.Carry:0.0}");
        Assert.True(Math.Abs(across.Carry - flat.Carry) < 1.5, $"cross-slope {across.Carry:0.0} vs flat {flat.Carry:0.0}");
    }
}
