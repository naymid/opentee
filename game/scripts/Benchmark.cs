using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using OpenTee.Input;

namespace OpenTee.Game;

/// <summary>
/// Scripted performance run: a flyover of the range, then a series of shots watched with the auto camera.
/// Records every frame time after a warm-up and writes user://benchmark/&lt;preset&gt;.txt, then quits.
/// Runs fullscreen at the desktop resolution with vsync off so the numbers show the real headroom.
/// </summary>
public sealed class Benchmark
{
    public QualityPreset Preset { get; }
    private readonly Main _main;
    private readonly double _duration;
    private double _t;
    private readonly List<double> _frames = new();
    private readonly List<double> _times = new();
    private readonly List<double> _gpu = new(), _cpu = new();
    private Rid _vp;
    private int _skip;       // frames ignored after a screenshot save (it stalls the GPU on purpose)
    private int _skipped;
    private int _shotsFired;
    private double _nextShotAt;
    private readonly List<string> _screens = new();
    private readonly HashSet<int> _screenMarks = new();
    private const double WarmUp = 4, Flyover = 12;

    private static readonly (double mph, double vla, double hla, double spin, double axis)[] Script =
    {
        (167, 10.9, 0.5, 2686, -2), (120, 16.3, -1.5, 7097, 3), (158, 9.2, 2.0, 3655, 10), (102, 24.2, 0, 9304, -1),
        (165, 12.5, -3, 2500, -12), (132, 12.1, 1, 5361, 4), (150, 14, 4, 3000, 18), (109, 20.4, -0.5, 8647, 0),
    };

    public Benchmark(Main main, QualityPreset preset, double seconds)
    {
        _main = main;
        Preset = preset;
        _duration = Math.Max(12, seconds);
    }

    public void Start()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
        Engine.MaxFps = 0;
        _vp = _main.GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(_vp, true);
    }

    public void Tick(double delta)
    {
        _t += delta;
        if (_skip > 0) { _skip--; _skipped++; }
        else if (_t > WarmUp)
        {
            _frames.Add(delta);
            _times.Add(_t);
            _gpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(_vp));
            _cpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(_vp) + RenderingServer.GetFrameSetupTimeCpu());
        }

        if (_t < WarmUp + Flyover)
        {
            if (_main.Cam.Mode != CameraMode.Free) _main.Cam.Mode = CameraMode.Free;
            _main.Cam.FlyoverPose((float)_t);
            Snap(1, WarmUp + Flyover * 0.5);
        }
        else
        {
            if (_main.Cam.Mode == CameraMode.Free) { _main.Cam.Mode = CameraMode.Auto; _main.Cam.ResetToTee(); _nextShotAt = _t + 0.5; }
            if (_t >= _nextShotAt && !_main.BallBusy)
            {
                var s = Script[_shotsFired % Script.Length];
                _main.QueueShot(new ShotData
                {
                    Source = InputSource.Simulator,
                    BallSpeedMps = s.mph * OpenTee.Input.Units.MphToMps,
                    VerticalLaunchDeg = s.vla, HorizontalLaunchDeg = s.hla, TotalSpinRpm = s.spin, SpinAxisDeg = s.axis,
                });
                _shotsFired++;
                _nextShotAt = _t + 1.5;
            }
            Snap(2, WarmUp + Flyover + 3.0);   // tee view, ball in flight
            Snap(3, WarmUp + Flyover + 7.2);   // landing view
            Snap(4, WarmUp + Flyover + 9.5);   // result shown
        }

        if (_t >= _duration) Finish();
    }

    private void Snap(int id, double at)
    {
        if (_t < at || !_screenMarks.Add(id)) return;
        _screens.Add(_main.SaveScreenshot($"user://benchmark/{Preset.ToString().ToLowerInvariant()}_{id}.png"));
        _skip = 3;
    }

    private void Finish()
    {
        var ft = _frames.Select(f => f * 1000.0).OrderBy(x => x).ToArray();
        if (ft.Length == 0) { _main.GetTree().Quit(); return; }
        double avg = ft.Average();
        double P(double q) => ft[Math.Clamp((int)Math.Round(q * (ft.Length - 1)), 0, ft.Length - 1)];
        int worstCount = Math.Max(1, ft.Length / 100);
        double low1 = 1000.0 / ft.Skip(ft.Length - worstCount).Average();
        var size = DisplayServer.WindowGetSize();
        var vp = _main.GetViewport();
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.AppendLine($"OpenTee benchmark · {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Preset:      {Preset}");
        sb.AppendLine($"GPU:         {Graphics.AdapterSummary()}");
        sb.AppendLine($"CPU:         {OS.GetProcessorName()} ({OS.GetProcessorCount()} threads)");
        sb.AppendLine($"Resolution:  {size.X}x{size.Y}, 3D render scale {vp.Scaling3DScale * 100:0}% ({vp.Scaling3DMode})");
        sb.AppendLine(string.Format(ci, "Frames:      {0} over {1:0.0} s (after {2:0} s warm-up), {3} shots, {4} screenshot frames excluded", ft.Length, ft.Sum() / 1000.0, WarmUp, _shotsFired, _skipped));
        sb.AppendLine(string.Format(ci, "Average:     {0:0.0} fps ({1:0.00} ms)", 1000.0 / avg, avg));
        sb.AppendLine(string.Format(ci, "1% low:      {0:0.0} fps", low1));
        sb.AppendLine(string.Format(ci, "Frame time:  median {0:0.00} ms · p95 {1:0.00} ms · p99 {2:0.00} ms · worst {3:0.00} ms", P(0.5), P(0.95), P(0.99), ft[^1]));
        sb.AppendLine(string.Format(ci, "GPU render:  {0:0.00} ms avg · CPU render {1:0.00} ms avg", _gpu.Count > 0 ? _gpu.Average() : 0, _cpu.Count > 0 ? _cpu.Average() : 0));
        if (Main.Disabled.Count > 0) sb.AppendLine($"Disabled:    {string.Join(", ", Main.Disabled)}");
        sb.AppendLine($"Holds 60:    {(P(0.95) <= 1000.0 / 60 ? "yes (95% of frames under 16.7 ms)" : "no")}");
        sb.AppendLine("Screenshots:");
        foreach (var s in _screens) sb.AppendLine("  " + s);
        string dir = ProjectSettings.GlobalizePath("user://benchmark");
        Directory.CreateDirectory(dir);
        string tag = (Main.CourseId != null ? "_" + Main.CourseId : "") + (Main.Disabled.Count > 0 ? "_no-" + string.Join("-", Main.Disabled) : "");
        string path = Path.Combine(dir, $"{Preset.ToString().ToLowerInvariant()}{tag}.txt");
        File.WriteAllText(path, sb.ToString());
        File.WriteAllLines(Path.ChangeExtension(path, ".frames.csv"), _times.Select((t, i) => $"{t:0.000},{_frames[i] * 1000:0.00},{_gpu[i]:0.00}"));
        GD.Print(sb.ToString());
        GD.Print($"Report: {path}");
        _main.GetTree().Quit();
    }
}
