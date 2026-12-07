using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Input;

namespace OpenTee.Game;

/// <summary>
/// All on-screen UI, built in code: top bar (club, connections, fps), the shot numbers bar, the session
/// shot list, the shot simulator and the settings panel.
/// </summary>
public partial class Hud : CanvasLayer
{
    public event Action<string>? ClubChanged;
    public event Action<ShotData>? SimulatorShot;
    public event Action<int>? ReplayRequested;
    public event Action<QualityPreset>? PresetRequested;
    public event Action<float>? RenderScaleChanged;
    public event Action? UnitsToggled;
    public event Action<bool>? E6Toggled;
    public event Action<bool>? NetworkToggled;
    public event Action<bool>? FpsToggled;
    public event Action? ClearSession;

    public UnitFormat Units { get; set; } = new();
    public bool SettingsOpen => _settings.Visible;

    private static readonly Color Accent = new(0.36f, 0.85f, 0.52f);
    private static readonly Color Muted = new(0.70f, 0.76f, 0.73f);
    private Theme _theme = null!;
    private Font _bold = null!;

    private OptionButton _club = null!;
    private Label _fps = null!, _toast = null!, _source = null!, _avg = null!, _camLabel = null!;
    private HBoxContainer _chips = null!;
    private readonly Dictionary<string, (Label value, Label unit)> _tiles = new();
    private Control _clubGroup = null!;
    private ItemList _list = null!;
    private PanelContainer _sim = null!, _settings = null!;
    private SpinBox _simSpeed = null!, _simVla = null!, _simHla = null!, _simSpin = null!, _simAxis = null!;
    private CheckBox _simRandom = null!;
    private readonly Dictionary<QualityPreset, Button> _presetButtons = new();
    private HSlider _scale = null!;
    private Label _scaleLabel = null!, _adapter = null!;
    private CheckBox _e6 = null!, _net = null!, _showFps = null!, _imperial = null!;
    private double _toastTime;
    private readonly RandomNumberGenerator _rng = new();

    public override void _Ready()
    {
        Layer = 10;
        BuildTheme();
        var root = new Control { Theme = _theme, MouseFilter = Control.MouseFilterEnum.Ignore };
        _root = root;
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);

        BuildTopBar(root);
        BuildDataBar(root);
        BuildShotList(root);
        BuildSimulator(root);
        BuildSettings(root);
        BuildToast(root);
        BuildHints(root);
    }

    // ---------------------------------------------------------------- theme

    private void BuildTheme()
    {
        var regular = new SystemFont { FontNames = new[] { "Segoe UI Variable Text", "Segoe UI", "Inter", "Helvetica", "Arial" }, Antialiasing = TextServer.FontAntialiasing.Lcd };
        _bold = new SystemFont { FontNames = new[] { "Segoe UI Variable Display", "Segoe UI", "Inter", "Helvetica", "Arial" }, FontWeight = 650 };
        _theme = new Theme { DefaultFont = regular, DefaultFontSize = 18 };
        var panel = new StyleBoxFlat
        {
            BgColor = new Color(0.04f, 0.07f, 0.06f, 0.80f),
            CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12, CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12,
            ContentMarginLeft = 16, ContentMarginRight = 16, ContentMarginTop = 12, ContentMarginBottom = 12,
            BorderColor = new Color(1, 1, 1, 0.06f), BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1,
        };
        _theme.SetStylebox("panel", "PanelContainer", panel);
        _theme.SetColor("font_color", "Label", new Color(0.95f, 0.97f, 0.96f));
        var btn = new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.07f), CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8, ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 6, ContentMarginBottom = 6 };
        var btnHover = (StyleBoxFlat)btn.Duplicate(); btnHover.BgColor = new Color(1, 1, 1, 0.14f);
        var btnPressed = (StyleBoxFlat)btn.Duplicate(); btnPressed.BgColor = new Color(Accent, 0.45f);
        foreach (var type in new[] { "Button", "OptionButton", "CheckBox" })
        {
            _theme.SetStylebox("normal", type, btn);
            _theme.SetStylebox("hover", type, btnHover);
            _theme.SetStylebox("pressed", type, btnPressed);
            _theme.SetStylebox("hover_pressed", type, btnPressed);
            _theme.SetStylebox("focus", type, new StyleBoxEmpty());
        }
        var list = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0) };
        _theme.SetStylebox("panel", "ItemList", list);
        _theme.SetStylebox("focus", "ItemList", new StyleBoxEmpty());
        var sel = new StyleBoxFlat { BgColor = new Color(Accent, 0.25f), CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        _theme.SetStylebox("selected", "ItemList", sel);
        _theme.SetStylebox("selected_focus", "ItemList", sel);
        _theme.SetStylebox("hovered", "ItemList", new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.06f), CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 });
        _theme.SetConstant("v_separation", "ItemList", 6);
    }

    private Label L(string text, int size = 18, Color? color = null, bool bold = false)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        if (color.HasValue) l.AddThemeColorOverride("font_color", color.Value);
        if (bold) l.AddThemeFontOverride("font", _bold);
        return l;
    }

    /// <summary>Anchors a control to one point of the screen; it grows from there to its minimum size.</summary>
    private static void Pin(Control c, float ax, float ay, Vector2 offset, Control.GrowDirection gh, Control.GrowDirection gv)
    {
        c.AnchorLeft = c.AnchorRight = ax;
        c.AnchorTop = c.AnchorBottom = ay;
        c.OffsetLeft = c.OffsetRight = offset.X;
        c.OffsetTop = c.OffsetBottom = offset.Y;
        c.GrowHorizontal = gh;
        c.GrowVertical = gv;
    }

    private static PanelContainer Panel() => new() { MouseFilter = Control.MouseFilterEnum.Stop };

    // ---------------------------------------------------------------- top bar

    private void BuildTopBar(Control root)
    {
        var left = Panel();
        Pin(left, 0, 0, new Vector2(24, 20), Control.GrowDirection.End, Control.GrowDirection.End);
        root.AddChild(left);
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 18);
        left.AddChild(h);
        var brand = new HBoxContainer();
        brand.AddThemeConstantOverride("separation", 0);
        brand.AddChild(L("Open", 26, Colors.White, true));
        brand.AddChild(L("Tee", 26, Accent, true));
        h.AddChild(brand);
        var sep = new VSeparator(); h.AddChild(sep);
        _modeLabel = L("Driving Range", 20, Muted);
        h.AddChild(_modeLabel);
        _club = new OptionButton { FocusMode = Control.FocusModeEnum.None };
        _club.AddThemeFontSizeOverride("font_size", 20);
        foreach (var c in Clubs.All) _club.AddItem(c.Name);
        _club.ItemSelected += i => ClubChanged?.Invoke(Clubs.All[(int)i].Code);
        h.AddChild(_club);
        _camLabel = L("Camera: Auto", 16, Muted);
        h.AddChild(_camLabel);

        var right = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        Pin(right, 1, 0, new Vector2(-24, 20), Control.GrowDirection.Begin, Control.GrowDirection.End);
        right.Alignment = BoxContainer.AlignmentMode.End;
        root.AddChild(right);
        var chipPanel = Panel();
        right.AddChild(chipPanel);
        _chips = new HBoxContainer();
        _chips.AddThemeConstantOverride("separation", 16);
        chipPanel.AddChild(_chips);
        _fps = L("", 16, Muted);
        _fps.HorizontalAlignment = HorizontalAlignment.Right;
        right.AddChild(_fps);
    }

    public void SetClub(string code)
    {
        for (int i = 0; i < Clubs.All.Count; i++)
            if (Clubs.All[i].Code == code) _club.Select(i);
        var c = Clubs.Get(code);
        if (_simSpeed != null) LoadSimPreset(c);
    }

    public void SetCameraMode(CameraMode m) => _camLabel.Text = $"Camera: {m}";

    /// <summary>One chip per input: green dot when a device is connected, grey when only listening.</summary>
    public void SetConnections(IEnumerable<(string name, string detail, bool connected, bool enabled)> items)
    {
        foreach (var c in _chips.GetChildren()) c.QueueFree();
        foreach (var (name, detail, connected, enabled) in items)
        {
            var box = new HBoxContainer();
            box.AddThemeConstantOverride("separation", 6);
            var dot = L("●", 16, !enabled ? new Color(0.4f, 0.4f, 0.4f) : connected ? Accent : new Color(0.95f, 0.75f, 0.25f));
            box.AddChild(dot);
            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", -4);
            v.AddChild(L(name, 15, Colors.White, true));
            v.AddChild(L(detail, 13, Muted));
            box.AddChild(v);
            _chips.AddChild(box);
        }
    }

    public void SetFps(string text) => _fps.Text = text;

    // ---------------------------------------------------------------- data bar

    private void BuildDataBar(Control root)
    {
        var bar = Panel();
        Pin(bar, 0.5f, 1, new Vector2(0, -24), Control.GrowDirection.Both, Control.GrowDirection.Begin);
        root.AddChild(bar);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 6);
        bar.AddChild(v);
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 4);
        v.AddChild(h);

        h.AddChild(Group(new[] { ("Ball speed", "speed"), ("Launch", "vla"), ("Direction", "hla"), ("Spin", "spin"), ("Spin axis", "axis") }));
        h.AddChild(new VSeparator());
        h.AddChild(Group(new[] { ("Carry", "carry"), ("Total", "total"), ("Offline", "side"), ("Apex", "apex"), ("Descent", "descent") }, highlight: "carry"));
        _clubGroup = new HBoxContainer();
        ((HBoxContainer)_clubGroup).AddThemeConstantOverride("separation", 4);
        _clubGroup.AddChild(new VSeparator());
        _clubGroup.AddChild(Group(new[] { ("Club speed", "cspeed"), ("Smash", "smash"), ("Path", "path"), ("Face", "face"), ("Attack", "aoa") }));
        _clubGroup.Visible = false;
        h.AddChild(_clubGroup);

        _source = L("Waiting for a shot. Press Space to hit one from the shot simulator.", 15, Muted);
        _source.HorizontalAlignment = HorizontalAlignment.Center;
        v.AddChild(_source);
        Clear();
    }

    private Control Group((string caption, string key)[] tiles, string? highlight = null)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 4);
        foreach (var (caption, key) in tiles)
        {
            var t = new VBoxContainer { CustomMinimumSize = new Vector2(106, 0) };
            t.AddThemeConstantOverride("separation", -2);
            var cap = L(caption.ToUpperInvariant(), 13, Muted);
            cap.HorizontalAlignment = HorizontalAlignment.Center;
            var val = L("–", 34, key == highlight ? Accent : Colors.White, true);
            val.HorizontalAlignment = HorizontalAlignment.Center;
            var unit = L("", 13, Muted);
            unit.HorizontalAlignment = HorizontalAlignment.Center;
            t.AddChild(cap); t.AddChild(val); t.AddChild(unit);
            h.AddChild(t);
            _tiles[key] = (val, unit);
        }
        return h;
    }

    private void Tile(string key, string value, string unit)
    {
        var (v, u) = _tiles[key];
        v.Text = value;
        u.Text = unit;
    }

    public void Clear()
    {
        foreach (var (v, u) in _tiles.Values) { v.Text = "–"; u.Text = ""; }
    }

    /// <summary>Launch numbers appear the moment a shot arrives; results fill in as the ball lands and stops.</summary>
    public void ShowLaunch(ShotData d)
    {
        Tile("speed", Units.Speed(d.BallSpeedMps), Units.SpeedUnit);
        Tile("vla", UnitFormat.Angle(d.VerticalLaunchDeg), "deg up");
        Tile("hla", UnitFormat.Angle(d.HorizontalLaunchDeg, true), "deg");
        Tile("spin", $"{d.TotalSpinRpm:0}", d.SpinMeasured == false ? "rpm (est.)" : "rpm");
        Tile("axis", UnitFormat.Angle(d.SpinAxisDeg, true), d.SpinAxisDeg > 0.5 ? "deg (fade)" : d.SpinAxisDeg < -0.5 ? "deg (draw)" : "deg");
        foreach (var k in new[] { "carry", "total", "side", "apex", "descent" }) Tile(k, "…", "");

        bool club = d.ClubSpeedMps.HasValue || d.ClubPathDeg.HasValue || d.FaceToTargetDeg.HasValue;
        _clubGroup.Visible = club;
        if (club)
        {
            Tile("cspeed", d.ClubSpeedMps.HasValue ? Units.Speed(d.ClubSpeedMps.Value) : "–", d.ClubSpeedMps.HasValue ? Units.SpeedUnit : "");
            Tile("smash", d.ClubSpeedMps is > 0 ? $"{d.BallSpeedMps / d.ClubSpeedMps.Value:0.00}" : "–", "");
            Tile("path", d.ClubPathDeg.HasValue ? UnitFormat.Angle(d.ClubPathDeg.Value, true) : "–", d.ClubPathDeg.HasValue ? "deg" : "");
            Tile("face", d.FaceToTargetDeg.HasValue ? UnitFormat.Angle(d.FaceToTargetDeg.Value, true) : "–", d.FaceToTargetDeg.HasValue ? "deg" : "");
            Tile("aoa", d.AttackAngleDeg.HasValue ? UnitFormat.Angle(d.AttackAngleDeg.Value) : "–", d.AttackAngleDeg.HasValue ? "deg" : "");
        }
        string src = d.Source switch
        {
            InputSource.OpenConnect => "Open Connect",
            InputSource.E6 => "Garmin (E6 route)",
            InputSource.FlightRelay => "Flight Relay",
            InputSource.OpenGolfSim => "OpenGolfSim",
            InputSource.Simulator => "Shot simulator",
            _ => d.Source.ToString(),
        };
        string device = string.IsNullOrWhiteSpace(d.DeviceId) ? "" : $" · {d.DeviceId}";
        string spin = d.SpinMeasured switch { true => " · spin measured", false => " · spin estimated by the device", _ => "" };
        string devCarry = d.DeviceCarryM.HasValue ? $" · device carry {Units.Dist(d.DeviceCarryM.Value)} {Units.DistUnit}" : "";
        _source.Text = $"{src}{device}{spin}{devCarry}";
    }

    public void ShowCarry(ShotRecord r)
    {
        var s = r.Result;
        Tile("carry", Units.Dist(s.Carry), Units.DistUnit);
        Tile("apex", Units.Height(s.Apex), Units.HeightUnit);
        Tile("descent", $"{s.LandingAngleDeg:0}", "deg");
        Tile("side", Units.Side(s.CarrySide), Units.DistUnit + " carry");
    }

    public void ShowResult(ShotRecord r)
    {
        ShowCarry(r);
        var s = r.Result;
        Tile("total", Units.Dist(s.Total), Units.DistUnit);
        Tile("side", Units.Side(s.TotalSide), Units.DistUnit);
    }

    // ---------------------------------------------------------------- shot list

    private void BuildShotList(Control root)
    {
        var p = Panel();
        _shotPanel = p;
        Pin(p, 1, 0.5f, new Vector2(-24, -60), Control.GrowDirection.Begin, Control.GrowDirection.Both);
        p.CustomMinimumSize = new Vector2(330, 0);
        root.AddChild(p);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 8);
        p.AddChild(v);
        var head = new HBoxContainer();
        head.AddChild(L("Session", 20, Colors.White, true));
        var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        head.AddChild(spacer);
        var clear = new Button { Text = "Clear", FocusMode = Control.FocusModeEnum.None };
        clear.AddThemeFontSizeOverride("font_size", 14);
        clear.Pressed += () => ClearSession?.Invoke();
        head.AddChild(clear);
        v.AddChild(head);
        v.AddChild(L("Click a shot to replay it", 13, Muted));
        _list = new ItemList { CustomMinimumSize = new Vector2(300, 330), FocusMode = Control.FocusModeEnum.None, AutoHeight = false };
        _list.AddThemeFontSizeOverride("font_size", 16);
        _list.ItemClicked += (idx, _, _) => ReplayRequested?.Invoke((int)_list.GetItemMetadata((int)idx));
        v.AddChild(_list);
        _avg = L("", 14, Muted);
        _avg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _avg.CustomMinimumSize = new Vector2(300, 0);
        v.AddChild(_avg);
    }

    public void SetShots(IReadOnlyList<ShotRecord> shots, string currentClub)
    {
        _list.Clear();
        for (int i = shots.Count - 1; i >= 0 && _list.ItemCount < 30; i--)
        {
            var r = shots[i];
            string line = $"{r.Number,3}  {r.Club,-3} {Units.Dist(r.Result.Carry),6} / {Units.Dist(r.Result.Total),6}  {Units.Side(r.Result.TotalSide)}";
            int idx = _list.AddItem(line);
            _list.SetItemMetadata(idx, i);
        }
        var same = shots.Where(s => s.Club == currentClub).ToList();
        if (same.Count == 0) { _avg.Text = "No shots with this club yet."; return; }
        double carry = same.Average(s => s.Result.Carry), total = same.Average(s => s.Result.Total);
        double spread = same.Count > 1 ? Math.Sqrt(same.Average(s => Math.Pow(s.Result.TotalSide - same.Average(x => x.Result.TotalSide), 2))) : 0;
        _avg.Text = $"{Clubs.Get(currentClub).Name}: {same.Count} shots · avg carry {Units.Dist(carry)} {Units.DistUnit} · total {Units.Dist(total)} · side spread ±{Units.Dist(spread)}";
    }

    // ---------------------------------------------------------------- shot simulator

    private void BuildSimulator(Control root)
    {
        _sim = Panel();
        Pin(_sim, 0, 0.5f, new Vector2(24, -60), Control.GrowDirection.End, Control.GrowDirection.Both);
        root.AddChild(_sim);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 8);
        _sim.AddChild(v);
        v.AddChild(L("Shot simulator", 20, Colors.White, true));
        v.AddChild(L("Type numbers or pick a shape, then Hit (Space)", 13, Muted));

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 6);
        v.AddChild(grid);
        SpinBox Field(string label, double min, double max, double step, string suffix)
        {
            grid.AddChild(L(label, 15, Muted));
            var sb = new SpinBox { MinValue = min, MaxValue = max, Step = step, Suffix = suffix, CustomMinimumSize = new Vector2(150, 0), SelectAllOnFocus = true };
            grid.AddChild(sb);
            return sb;
        }
        _simSpeed = Field("Ball speed", 2, 220, 0.5, "mph");
        _simVla = Field("Launch", -5, 60, 0.1, "°");
        _simHla = Field("Direction", -30, 30, 0.1, "° R");
        _simSpin = Field("Spin", 0, 12000, 10, "rpm");
        _simAxis = Field("Spin axis", -45, 45, 0.5, "° R");

        var shapes = new HFlowContainer();
        shapes.AddThemeConstantOverride("h_separation", 6);
        shapes.AddThemeConstantOverride("v_separation", 6);
        v.AddChild(shapes);
        void Shape(string name, double hla, double axis)
        {
            var b = new Button { Text = name, FocusMode = Control.FocusModeEnum.None };
            b.AddThemeFontSizeOverride("font_size", 14);
            b.Pressed += () => { _simHla.Value = hla; _simAxis.Value = axis; };
            shapes.AddChild(b);
        }
        Shape("Straight", 0, 0);
        Shape("Draw", 2.0, -6);
        Shape("Fade", -1.5, 6);
        Shape("Slice", 2, 18);
        Shape("Hook", -2, -16);
        _simRandom = new CheckBox { Text = "Add realistic scatter", ButtonPressed = true, FocusMode = Control.FocusModeEnum.None };
        _simRandom.AddThemeFontSizeOverride("font_size", 14);
        v.AddChild(_simRandom);
        var hit = new Button { Text = "Hit  (Space)", FocusMode = Control.FocusModeEnum.None };
        hit.AddThemeFontSizeOverride("font_size", 20);
        hit.AddThemeFontOverride("font", _bold);
        hit.Pressed += FireSimulator;
        v.AddChild(hit);
        LoadSimPreset(Clubs.All[0]);
    }

    private void LoadSimPreset(Club c)
    {
        _simSpeed.Value = c.SpeedMph;
        _simVla.Value = c.Vla;
        _simSpin.Value = c.Spin;
    }

    public void ToggleSimulator() => _sim.Visible = !_sim.Visible;

    public void FireSimulator()
    {
        double speed = _simSpeed.Value, vla = _simVla.Value, hla = _simHla.Value, spin = _simSpin.Value, axis = _simAxis.Value;
        if (_simRandom.ButtonPressed)
        {
            speed *= 1 + _rng.Randfn(0, 0.025f);
            vla += _rng.Randfn(0, 1.0f);
            hla += _rng.Randfn(0, 1.8f);
            spin *= 1 + _rng.Randfn(0, 0.07f);
            axis += _rng.Randfn(0, 4f);
        }
        SimulatorShot?.Invoke(new ShotData
        {
            Source = InputSource.Simulator,
            DeviceId = "",
            BallSpeedMps = speed * OpenTee.Input.Units.MphToMps,
            VerticalLaunchDeg = vla,
            HorizontalLaunchDeg = hla,
            TotalSpinRpm = Math.Max(0, spin),
            SpinAxisDeg = axis,
            IsPutt = _club.Selected == Clubs.All.Count - 1,
        });
    }

    // ---------------------------------------------------------------- settings

    private void BuildSettings(Control root)
    {
        _settings = Panel();
        Pin(_settings, 0.5f, 0.5f, Vector2.Zero, Control.GrowDirection.Both, Control.GrowDirection.Both);
        _settings.CustomMinimumSize = new Vector2(620, 0);
        _settings.Visible = false;
        root.AddChild(_settings);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 12);
        _settings.AddChild(v);
        v.AddChild(L("Settings", 26, Colors.White, true));

        v.AddChild(L("Graphics quality", 17, Accent, true));
        var presets = new HBoxContainer();
        presets.AddThemeConstantOverride("separation", 8);
        v.AddChild(presets);
        foreach (QualityPreset p in Enum.GetValues<QualityPreset>())
        {
            var b = new Button { Text = p.ToString(), ToggleMode = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(130, 44) };
            b.Pressed += () => PresetRequested?.Invoke(p);
            presets.AddChild(b);
            _presetButtons[p] = b;
        }
        v.AddChild(L("Low uses the OpenGL renderer for older and integrated graphics; switching to or from it restarts the game.", 13, Muted));
        var scaleRow = new HBoxContainer();
        scaleRow.AddThemeConstantOverride("separation", 10);
        scaleRow.AddChild(L("Render scale", 15, Muted));
        _scale = new HSlider { MinValue = 0.5, MaxValue = 1.0, Step = 0.05, CustomMinimumSize = new Vector2(260, 0), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        _scaleLabel = L("", 15);
        _scale.ValueChanged += val => { _scaleLabel.Text = $"{val * 100:0}%"; RenderScaleChanged?.Invoke((float)val); };
        scaleRow.AddChild(_scale);
        scaleRow.AddChild(_scaleLabel);
        v.AddChild(scaleRow);
        _adapter = L("", 13, Muted);
        v.AddChild(_adapter);

        v.AddChild(L("Display", 17, Accent, true));
        _imperial = new CheckBox { Text = "Yards and mph (off = metres and km/h)", FocusMode = Control.FocusModeEnum.None };
        _imperial.Pressed += () => UnitsToggled?.Invoke();
        v.AddChild(_imperial);
        _showFps = new CheckBox { Text = "Show frame rate", FocusMode = Control.FocusModeEnum.None };
        _showFps.Toggled += on => FpsToggled?.Invoke(on);
        v.AddChild(_showFps);

        v.AddChild(L("Launch monitor connections", 17, Accent, true));
        _e6 = new CheckBox { Text = "Garmin R10 through the Garmin Golf app (E6 route, port 2483)", FocusMode = Control.FocusModeEnum.None };
        _e6.Toggled += on => E6Toggled?.Invoke(on);
        v.AddChild(_e6);
        _net = new CheckBox { Text = "Accept connectors on other computers (Open Connect on the network)", FocusMode = Control.FocusModeEnum.None };
        _net.Toggled += on => NetworkToggled?.Invoke(on);
        v.AddChild(_net);
        var help = L("Any connector that speaks GSPro Open Connect (R10 adapters, Square Golf, Mevo+, MLM2PRO, SkyTrak tools) can send shots to port 921 on this PC.", 13, Muted);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        help.CustomMinimumSize = new Vector2(580, 0);
        v.AddChild(help);

        var close = new Button { Text = "Close (Esc)", FocusMode = Control.FocusModeEnum.None };
        close.Pressed += () => _settings.Visible = false;
        v.AddChild(close);
    }

    public void SyncSettings(GameSettings s, string adapter)
    {
        foreach (var (p, b) in _presetButtons) b.SetPressedNoSignal(p == s.Preset);
        float scale = s.RenderScale > 0 ? s.RenderScale : Graphics.DefaultScale(s.Preset);
        _scale.SetValueNoSignal(scale);
        _scaleLabel.Text = $"{scale * 100:0}%";
        _imperial.SetPressedNoSignal(s.Imperial);
        _showFps.SetPressedNoSignal(s.ShowFps);
        _e6.SetPressedNoSignal(s.E6Enabled);
        _net.SetPressedNoSignal(s.AllowNetwork);
        _adapter.Text = $"Graphics: {adapter}";
    }

    public void ToggleSettings() => _settings.Visible = !_settings.Visible;
    public void CloseSettings() => _settings.Visible = false;

    // ---------------------------------------------------------------- toast + hints

    private void BuildToast(Control root)
    {
        _toast = L("", 20, Colors.White, true);
        Pin(_toast, 0.5f, 0, new Vector2(0, 110), Control.GrowDirection.Both, Control.GrowDirection.End);
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        _toast.AddThemeConstantOverride("outline_size", 6);
        root.AddChild(_toast);
    }

    public void Toast(string text, double seconds = 3.5)
    {
        _toast.Text = text;
        _toast.Modulate = Colors.White;
        _toastTime = seconds;
    }

    private void BuildHints(Control root)
    {
        var l = L("Space hit · R replay · C camera · F free cam · Tab simulator · 1–9 clubs · G settings · F11 fullscreen", 13, new Color(1, 1, 1, 0.55f));
        _hints = l;
        Pin(l, 0, 1, new Vector2(24, -16), Control.GrowDirection.End, Control.GrowDirection.Begin);
        root.AddChild(l);
    }

    public override void _Process(double delta)
    {
        if (_toastTime > 0)
        {
            _toastTime -= delta;
            _toast.Modulate = new Color(1, 1, 1, (float)Math.Clamp(_toastTime / 0.6, 0, 1));
        }
    }

    public void SetVisibleAll(bool visible)
    {
        foreach (var c in GetChildren())
            if (c is CanvasItem ci) ci.Visible = visible;
    }
}
