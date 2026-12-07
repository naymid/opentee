// Sends Open Connect v1 shots to a running sim, like a launch monitor connector would.
// Usage: dotnet run --project tools/shotsender -- [preset|speedMph vla hla spin axis] [--port 921] [--count N] [--interval secs]
// Presets: driver, 3w, 6i, 7i, pw, slice, hook, putt, random
using System;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
int port = 921, count = 1;
double interval = 6;
var rest = new System.Collections.Generic.List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--port") port = int.Parse(args[++i]);
    else if (args[i] == "--count") count = int.Parse(args[++i]);
    else if (args[i] == "--interval") interval = double.Parse(args[++i], CultureInfo.InvariantCulture);
    else rest.Add(args[i]);
}

var rng = new Random();
(double s, double v, double h, double spin, double axis) Preset(string p) => p switch
{
    "driver" => (167, 10.9, 0, 2686, 0),
    "3w" => (158, 9.2, 0, 3655, 0),
    "6i" => (127, 14.1, 0, 6231, 0),
    "7i" => (120, 16.3, 0, 7097, 0),
    "pw" => (102, 24.2, 0, 9304, 0),
    "slice" => (150, 13, 2, 3400, 18),
    "hook" => (150, 11, -2, 2900, -18),
    "putt" => (6, 1, 0, 0, 0),
    "random" => (90 + rng.NextDouble() * 80, 8 + rng.NextDouble() * 20, rng.NextDouble() * 6 - 3, 2200 + rng.NextDouble() * 7000, rng.NextDouble() * 20 - 10),
    _ => throw new ArgumentException("unknown preset " + p),
};

using var tcp = new TcpClient();
await tcp.ConnectAsync("127.0.0.1", port);
var stream = tcp.GetStream();
_ = Task.Run(async () =>
{
    var buf = new byte[4096];
    while (true)
    {
        int n;
        try { n = await stream.ReadAsync(buf); } catch { break; }
        if (n == 0) break;
        Console.WriteLine("sim → " + Encoding.UTF8.GetString(buf, 0, n));
    }
});

for (int i = 1; i <= count; i++)
{
    var shot = rest.Count >= 5
        ? (double.Parse(rest[0]), double.Parse(rest[1]), double.Parse(rest[2]), double.Parse(rest[3]), double.Parse(rest[4]))
        : Preset(rest.Count > 0 ? rest[0] : "7i");
    var json = JsonSerializer.Serialize(new
    {
        DeviceID = "OpenTee ShotSender",
        Units = "Yards",
        ShotNumber = i,
        APIversion = "1",
        BallData = new { Speed = shot.Item1, SpinAxis = shot.Item5, TotalSpin = shot.Item4, HLA = shot.Item3, VLA = shot.Item2 },
        ShotDataOptions = new { ContainsBallData = true, ContainsClubData = false, LaunchMonitorIsReady = true, IsHeartBeat = false },
    });
    await stream.WriteAsync(Encoding.UTF8.GetBytes(json));
    Console.WriteLine($"sent shot {i}: {shot.Item1:0.0} mph, VLA {shot.Item2:0.0}, HLA {shot.Item3:0.0}, spin {shot.Item4:0}, axis {shot.Item5:0.0}");
    if (i < count) await Task.Delay(TimeSpan.FromSeconds(interval));
}
await Task.Delay(1000);
