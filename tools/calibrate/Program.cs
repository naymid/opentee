// Fits the aerodynamic constants in AeroModel to TrackMan tour averages and prints a per-club report.
// Usage: dotnet run --project tools/calibrate [-- --report-only]
using System;
using System.Globalization;
using System.Linq;
using OpenTee.Physics;
using OpenTee.Physics.Tests;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
bool reportOnly = args.Contains("--report-only");

var ground = new FlatGround();
var opts = new SimulationOptions { StopAtLanding = true, SampleInterval = 10 };

static AeroModel FromVector(double[] x) => AeroModel.Default with
{
    CdSupercritical = x[0],
    CdSpin = x[1],
    ClA = x[2],
    ClB = x[3],
    SpinDecay = x[4] * 1e-5,
    CdSubcritical = x[5],
    ReCritical = x[6] * 1e4,
    CdReSlope = x[7],
    ClReSlope = x[8],
    CdSpin2 = x[9],
};

static double[] ToVector(AeroModel m) => new[]
{
    m.CdSupercritical, m.CdSpin, m.ClA, m.ClB, m.SpinDecay * 1e5, m.CdSubcritical, m.ReCritical / 1e4, m.CdReSlope, m.ClReSlope, m.CdSpin2,
};

double Error(AeroModel model, bool print = false)
{
    var sim = new ShotSimulator(model, Atmosphere.Standard, GroundConditions.Normal, opts);
    double err = 0;
    if (print) Console.WriteLine("Tour  Club    Carry  sim    err%   | Apex yd  sim   err%  | Land  sim");
    foreach (var s in TourData.All)
    {
        var r = sim.Simulate(LaunchData.FromImperial(s.BallSpeedMph, s.LaunchDeg, 0, s.SpinRpm, 0), ground);
        double carry = r.Carry / LaunchData.YardsToMetres;
        double apex = r.Apex / LaunchData.YardsToMetres;
        double ec = (carry - s.CarryYd) / s.CarryYd;
        double ea = (apex - s.HeightYd) / s.HeightYd;
        double el = (r.LandingAngleDeg - s.LandAngleDeg) / s.LandAngleDeg;
        double w = s.Verified ? 6 : (s.Tour == "LPGA" && s.Club == "3W" ? 0.2 : 1);
        err += w * (ec * ec + 0.30 * ea * ea + 0.10 * el * el);
        if (print)
            Console.WriteLine($"{s.Tour,-5} {s.Club,-7} {s.CarryYd,5:0} {carry,6:0.0} {ec * 100,6:+0.0;-0.0}  | {s.HeightYd,5:0} {apex,6:0.0} {ea * 100,6:+0.0;-0.0} | {s.LandAngleDeg,4:0} {r.LandingAngleDeg,5:0.0}{(s.Verified ? "  *verified" : "")}");
    }
    // Altitude: a tour driver gains about 6% carry in Denver (1,609 m) versus sea level.
    var drv = LaunchData.FromImperial(167, 10.9, 0, 2686, 0);
    double sea = sim.Simulate(drv, ground).Carry;
    double den = new ShotSimulator(model, Atmosphere.Standard with { AltitudeM = 1609 }, GroundConditions.Normal, opts).Simulate(drv, ground).Carry;
    double gain = den / sea - 1;
    err += 4 * Math.Pow((gain - 0.06) / 0.06, 2) * 0.05;
    if (print) Console.WriteLine($"Denver driver carry gain: {gain * 100:0.0}% (target about 6%)");
    return err;
}

var start = AeroModel.Default;
if (args.Contains("--ground"))
{
    foreach (var (name, l, surf) in new[] {
        ("PGA driver / fairway", LaunchData.FromImperial(167, 10.9, 0, 2686, 0), Surface.Fairway),
        ("PGA 7i / green", LaunchData.FromImperial(120, 16.3, 0, 7097, 0), Surface.Green),
        ("PGA PW / green", LaunchData.FromImperial(102, 24.2, 0, 9304, 0), Surface.Green),
        ("PGA PW / fairway", LaunchData.FromImperial(102, 24.2, 0, 9304, 0), Surface.Fairway) })
    {
        var r = new ShotSimulator().Simulate(l, new FlatGround(0, surf));
        Console.WriteLine($"{name}: carry {r.Carry / 0.9144:0.0} yd, total {r.Total / 0.9144:0.0} yd, roll {(r.Total - r.Carry) / 0.9144:+0.0;-0.0} yd, land {r.LandingAngleDeg:0.0} deg at {r.LandingSpeed:0.0} m/s");
        BallPhase last = BallPhase.Flight; double lastX = 0;
        for (int i = 1; i < r.Trajectory.Count; i++)
        {
            var p = r.Trajectory[i];
            if (p.Phase != last) { Console.WriteLine($"   t={p.Time:0.000} {p.Phase} at x={p.Position.X / 0.9144:0.0} yd y={p.Position.Y:0.000}"); last = p.Phase; }
            if (p.Phase == BallPhase.Roll && i % 30 == 0) { double v = (p.Position.X - r.Trajectory[i - 1].Position.X) / (p.Time - r.Trajectory[i - 1].Time); Console.WriteLine($"      roll t={p.Time:0.00} x={p.Position.X / 0.9144:0.0} yd vx={v:0.00} m/s"); }
        }
    }
    foreach (var firm in new[] { 0.6, 0.8, 1.0, 1.2, 1.4 })
    {
        var r = new ShotSimulator(conditions: GroundConditions.Normal with { Firmness = firm }).Simulate(LaunchData.FromImperial(167, 10.9, 0, 2686, 0), new FlatGround());
        Console.WriteLine($"firmness {firm}: driver roll {(r.Total - r.Carry) / 0.9144:0.0} yd");
    }
    return;
}
if (args.Contains("--bench"))
{
    var full = new ShotSimulator();
    var drv = LaunchData.FromImperial(167, 10.9, 0, 2686, 0);
    for (int i = 0; i < 5; i++) full.Simulate(drv, ground);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    ShotResult? last = null;
    for (int i = 0; i < 50; i++) last = full.Simulate(drv with { SpinAxisDeg = i % 10 }, ground);
    Console.WriteLine($"full driver shot: {sw.Elapsed.TotalMilliseconds / 50:0.00} ms, flight {last!.FlightTime:0.00} s, total time {last.TotalTime:0.00} s, samples {last.Trajectory.Count}, carry {last.Carry / 0.9144:0.0} yd, total {last.Total / 0.9144:0.0} yd");
    return;
}
if (reportOnly)
{
    Console.WriteLine($"error = {Error(start, true):0.0000}");
    return;
}

double[] lo = { 0.12, 0.00, 0.5, 0.0, 0.8, 0.25, 3.0, -0.10, -0.5, -1.0 };
double[] hi = { 0.35, 0.80, 4.0, 12.0, 4.0, 0.60, 12.0, 0.05, 0.8, 1.0 };
double Obj(double[] x)
{
    for (int i = 0; i < x.Length; i++) if (x[i] < lo[i] || x[i] > hi[i]) return 1e9;
    return Error(FromVector(x));
}

// Nelder–Mead.
int n = 10;
var x0 = ToVector(start);
var simplex = new double[n + 1][];
var f = new double[n + 1];
simplex[0] = x0;
for (int i = 0; i < n; i++)
{
    var p = (double[])x0.Clone();
    p[i] += (hi[i] - lo[i]) * 0.05;
    simplex[i + 1] = p;
}
for (int i = 0; i <= n; i++) f[i] = Obj(simplex[i]);

for (int iter = 0; iter < 2500; iter++)
{
    var order = Enumerable.Range(0, n + 1).OrderBy(i => f[i]).ToArray();
    simplex = order.Select(i => simplex[i]).ToArray();
    f = order.Select(i => f[i]).ToArray();
    if (iter % 50 == 0) Console.Error.WriteLine($"iter {iter} best {f[0]:0.000000}");
    if (f[n] - f[0] < 1e-9) break;

    var centroid = new double[n];
    for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) centroid[j] += simplex[i][j] / n;
    double[] Lerp(double t) => centroid.Select((c, j) => c + t * (simplex[n][j] - c)).ToArray();

    var xr = Lerp(-1); double fr = Obj(xr);
    if (fr < f[0])
    {
        var xe = Lerp(-2); double fe = Obj(xe);
        if (fe < fr) { simplex[n] = xe; f[n] = fe; } else { simplex[n] = xr; f[n] = fr; }
    }
    else if (fr < f[n - 1]) { simplex[n] = xr; f[n] = fr; }
    else
    {
        var xc = Lerp(fr < f[n] ? -0.5 : 0.5); double fc = Obj(xc);
        if (fc < Math.Min(fr, f[n])) { simplex[n] = xc; f[n] = fc; }
        else
        {
            for (int i = 1; i <= n; i++)
            {
                simplex[i] = simplex[i].Select((v, j) => simplex[0][j] + 0.5 * (v - simplex[0][j])).ToArray();
                f[i] = Obj(simplex[i]);
            }
        }
    }
}

var best = FromVector(simplex[0]);
Console.WriteLine($"error = {Error(best, true):0.000000}");
Console.WriteLine();
Console.WriteLine("Paste into AeroModel defaults:");
Console.WriteLine($"  CdSupercritical = {best.CdSupercritical:0.0000}");
Console.WriteLine($"  CdSubcritical   = {best.CdSubcritical:0.0000}");
Console.WriteLine($"  ReCritical      = {best.ReCritical:0}");
Console.WriteLine($"  CdSpin          = {best.CdSpin:0.0000}");
Console.WriteLine($"  ClA             = {best.ClA:0.0000}");
Console.WriteLine($"  ClB             = {best.ClB:0.0000}");
Console.WriteLine($"  CdReSlope       = {best.CdReSlope:0.0000}");
Console.WriteLine($"  ClReSlope       = {best.ClReSlope:0.0000}");
Console.WriteLine($"  CdSpin2         = {best.CdSpin2:0.0000}");
Console.WriteLine($"  SpinDecay       = {best.SpinDecay:0.000e+0}");
