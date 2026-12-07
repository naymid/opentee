using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Input;

namespace OpenTee.Game;

/// <summary>
/// All on-screen UI, built in code. Broadcast-style layout: header and status across the top, launch numbers
/// stacked on the left, the result strip along the bottom, the session list on the right (range), plus the
/// shot simulator and the settings panel.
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
    public event Action<CameraMode>? CameraRequested;

    public UnitFormat Units { get; set; } = new();
    public bool SettingsOpen => _settings.Visible;

    // One warm accent on near-black, white numbers, grey labels: the look of a TV golf graphic.
    private static readonly Color Accent = new(1.0f, 0.77f, 0.18f);
    private static readonly Color Muted = new(0.62f, 0.64f, 0.66f);
    private static readonly Color Ink = new(0.055f, 0.06f, 0.065f, 0.93f);
    private static readonly Color Ink2 = new(0.13f, 0.14f, 0.15f, 0.93f);
    private static readonly Color Rule = new(1, 1, 1, 0.09f);
    private static readonly Color InkText = new(0.06f, 0.06f, 0.06f);
    private Theme _theme = null!;
    private Font _bold = null!, _num = null!, _caps = null!;

    private OptionButton _club = null!;
    private Label _fps = null!, _toast = null!, _source = null!, _avg = null!;
    private PanelContainer _toastPanel = null!;
    private VBoxContainer _chips = null!, _topLeft = null!;
    private readonly Dictionary<string, (Label value, Label unit)> _tiles = new();
    private Control _clubGroup = null!;
    private ItemList _list = null!;
    private PanelContainer _sim = null!, _settings = null!;
    private SpinBox _simSpeed = null!, _simVla = null!, _simHla = null!, _simSpin = null!, _simAxis = null!;
    private CheckBox _simRandom = null!;
    private readonly Dictionary<QualityPreset, Button> _presetButtons = new();
    private readonly Dictionary<CameraMode, Button> _cameraButtons = new();
    private HSlider _scale = null!;
    private Label _scaleLabel = null!, _adapter = null!;
    private CheckBox _e6 = null!, _net = null!, _showFps = null!, _imperial = null!;
    private double _toastTime, _hintTime = 12, _liveApex;
    private CameraMode? _camMode;
    private Label? _connList;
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
        BuildLaunchStack(root);
        BuildResultStrip(root);
        BuildShotList(root);
        BuildSimulator(root);
        BuildSettings(root);
        BuildToast(root);
        BuildHints(root);
        Clear();
    }

    // ---------------------------------------------------------------- theme

    private void BuildTheme()
    {
        // Bahnschrift ships with Windows 10 and 11; its condensed cut gives tight, even-width numbers.
        string[] family = { "Bahnschrift", "Segoe UI", "Arial" };
        var regular = new SystemFont { FontNames = family, Antialiasing = TextServer.FontAntialiasing.Gray };
        _bold = new SystemFont { FontNames = family, FontWeight = 600 };
        _num = new SystemFont { FontNames = family, FontWeight = 600, FontStretch = 75 };
        _caps = new FontVariation { BaseFont = new SystemFont { FontNames = family, FontWeight = 500 }, SpacingGlyph = 2 };
        _theme = new Theme { DefaultFont = regular, DefaultFontSize = 17 };
        _theme.SetStylebox("panel", "PanelContainer", Box(Ink, 14, 10));
        _theme.SetColor("font_color", "Label", new Color(0.96f, 0.96f, 0.95f));
        var btn = Box(new Color(1, 1, 1, 0.07f), 12, 6);
        var btnHover = Box(new Color(1, 1, 1, 0.14f), 12, 6);
        var btnPressed = Box(new Color(Accent, 0.9f), 12, 6);
        foreach (var type in new[] { "Button", "OptionButton", "CheckBox" })
        {
            _theme.SetStylebox("normal", type, btn);
            _theme.SetStylebox("hover", type, btnHover);
            _theme.SetStylebox("pressed", type, btnPressed);
            _theme.SetStylebox("hover_pressed", type, btnPressed);
            _theme.SetStylebox("focus", type, new StyleBoxEmpty());
            _theme.SetColor("font_pressed_color", type, InkText);
            _theme.SetColor("font_hover_pressed_color", type, InkText);
        }
        _theme.SetStylebox("panel", "ItemList", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0) });
        _theme.SetStylebox("focus", "ItemList", new StyleBoxEmpty());
        var sel = Box(new Color(Accent, 0.22f), 0, 0);
        _theme.SetStylebox("selected", "ItemList", sel);
        _theme.SetStylebox("selected_focus", "ItemList", sel);
        _theme.SetStylebox("hovered", "ItemList", Box(new Color(1, 1, 1, 0.06f), 0, 0));
        _theme.SetConstant("v_separation", "ItemList", 4);
        _theme.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = Rule, Thickness = 1 });
        _theme.SetStylebox("separator", "VSeparator", new StyleBoxLine { Color = Rule, Thickness = 1, Vertical = true });
    }

    /// <summary>Flat box with almost square corners.</summary>
    private static StyleBoxFlat Box(Color bg, int mx, int my) => new()
    {
        BgColor = bg,
        CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2,
        ContentMarginLeft = mx, ContentMarginRight = mx, ContentMarginTop = my, ContentMarginBottom = my,
    };

    private Label L(string text, int size = 17, Color? color = null, bool bold = false)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        if (color.HasValue) l.AddThemeColorOverride("font_color", color.Value);
        if (bold) l.AddThemeFontOverride("font", _bold);
        return l;
    }

    /// <summary>Small letter-spaced capitals for captions.</summary>
    private Label Cap(string text, int size = 12, Color? color = null)
    {
        var l = L(text.ToUpperInvariant(), size, color ?? Muted);
        l.AddThemeFontOverride("font", _caps);
        return l;
    }

    /// <summary>Condensed figures for numbers.</summary>
    private Label Num(string text, int size, Color? color = null)
    {
        var l = L(text, size, color ?? Colors.White);
        l.AddThemeFontOverride("font", _num);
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

    private static PanelContainer Panel(StyleBox style)
    {
        var p = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        p.AddThemeStyleboxOverride("panel", style);
        return p;
    }

    private static ColorRect HRule() => new() { Color = Rule, CustomMinimumSize = new Vector2(0, 1), MouseFilter = Control.MouseFilterEnum.Ignore };

    // ---------------------------------------------------------------- top bar

    private void BuildTopBar(Control root)
    {
        _topLeft = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _topLeft.AddThemeConstantOverride("separation", 6);
        Pin(_topLeft, 0, 0, new Vector2(28, 24), Control.GrowDirection.End, Control.GrowDirection.End);
        root.AddChild(_topLeft);

        var head = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        head.AddThemeConstantOverride("separation", 6);
        _topLeft.AddChild(head);
        var title = Panel(new StyleBoxFlat
        {
            BgColor = Ink, BorderColor = Accent, BorderWidthLeft = 4,
            ContentMarginLeft = 12, ContentMarginRight = 14, ContentMarginTop = 5, ContentMarginBottom = 5,
        });
        _modeLabel = Cap("Driving range", 13, Colors.White);
        _modeLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        title.AddChild(_modeLabel);
        head.AddChild(title);
        _club = new OptionButton { FocusMode = Control.FocusModeEnum.None };
        _club.AddThemeFontSizeOverride("font_size", 17);
        _club.AddThemeStyleboxOverride("normal", Box(Ink, 12, 5));
        foreach (var c in Clubs.All) _club.AddItem(c.Name);
        _club.ItemSelected += i => ClubChanged?.Invoke(Clubs.All[(int)i].Code);
        head.AddChild(_club);

        var right = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        right.AddThemeConstantOverride("separation", 4);
        Pin(right, 1, 0, new Vector2(-28, 24), Control.GrowDirection.Begin, Control.GrowDirection.End);
        root.AddChild(right);
        var chipPanel = Panel(Box(Ink, 12, 7));
        chipPanel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        right.AddChild(chipPanel);
        _chips = new VBoxContainer();
        _chips.AddThemeConstantOverride("separation", 3);
        chipPanel.AddChild(_chips);
        _fps = L("", 13, Muted);
        _fps.HorizontalAlignment = HorizontalAlignment.Right;
        _fps.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.6f));
        _fps.AddThemeConstantOverride("outline_size", 4);
        right.AddChild(_fps);
    }

    public void SetClub(string code)
    {
        for (int i = 0; i < Clubs.All.Count; i++)
            if (Clubs.All[i].Code == code) _club.Select(i);
        var c = Clubs.Get(code);
        if (_simSpeed != null) LoadSimPreset(c);
    }

    /// <summary>The camera name only flashes up when it changes; it doesn't need a permanent spot.</summary>
    private static string CameraName(CameraMode m) => m switch
    {
        CameraMode.Auto => "Broadcast",
        CameraMode.Follow => "Follow ball",
        CameraMode.Tee => "From the tee",
        CameraMode.Landing => "Landing",
        _ => "Free",
    };

    public void SetCameraMode(CameraMode m)
    {
        if (_camMode.HasValue && _camMode != m) Toast($"Camera: {CameraName(m)}", 1.4);
        _camMode = m;
    }

    /// <summary>
    /// Connected launch monitors, one line each with a gold square. With none connected, one quiet line says so;
    /// the listening ports are in Settings.
    /// </summary>
    public void SetConnections(IEnumerable<(string name, string detail, bool connected, bool enabled)> items)
    {
        foreach (var c in _chips.GetChildren()) c.QueueFree();
        var all = items.ToList();
        if (_connList != null) _connList.Text = string.Join('\n', all.Select(i => $"{i.name}: {i.detail}"));
        var shown = all.Where(i => i.connected && i.enabled).ToList();
        if (shown.Count == 0) shown.Add(("No launch monitor", "Tab: shot simulator", false, true));
        foreach (var (name, detail, connected, enabled) in shown)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            var sq = new ColorRect
            {
                Color = !enabled ? new Color(1, 1, 1, 0.18f) : connected ? Accent : new Color(1, 1, 1, 0.45f),
                CustomMinimumSize = new Vector2(7, 7), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            };
            row.AddChild(sq);
            row.AddChild(L(name, 14, connected ? Colors.White : new Color(1, 1, 1, 0.8f), connected));
            row.AddChild(L(detail, 13, Muted));
            _chips.AddChild(row);
        }
    }

    public void SetFps(string text) => _fps.Text = text;

    // ---------------------------------------------------------------- launch numbers (left)

    private void BuildLaunchStack(Control root)
    {
        var p = Panel(Box(Ink, 0, 0));
        p.MouseFilter = Control.MouseFilterEnum.Stop;
        _launchPanel = p;
        Pin(p, 0, 0.5f, new Vector2(28, 10), Control.GrowDirection.End, Control.GrowDirection.Both);
        p.CustomMinimumSize = new Vector2(236, 0);
        root.AddChild(p);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 0);
        p.AddChild(v);

        v.AddChild(SectionHead("Launch"));
        foreach (var (cap, key) in new[] { ("Ball speed", "speed"), ("Launch", "vla"), ("Direction", "hla"), ("Spin", "spin"), ("Spin axis", "axis") })
            v.AddChild(Row(cap, key));

        var club = new VBoxContainer();
        club.AddThemeConstantOverride("separation", 0);
        club.AddChild(SectionHead("Club"));
        foreach (var (cap, key) in new[] { ("Club speed", "cspeed"), ("Smash", "smash"), ("Path", "path"), ("Face", "face"), ("Attack", "aoa") })
            club.AddChild(Row(cap, key));
        club.Visible = false;
        _clubGroup = club;
        v.AddChild(club);

        var foot = Panel(Box(new Color(0, 0, 0, 0), 14, 8));
        _source = L("Waiting for a shot", 12, Muted);
        _source.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _source.CustomMinimumSize = new Vector2(208, 0);
        foot.AddChild(_source);
        v.AddChild(foot);
    }

    private Control SectionHead(string text)
    {
        var p = Panel(Box(Ink2, 14, 5));
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 8);
        h.AddChild(new ColorRect { Color = Accent, CustomMinimumSize = new Vector2(3, 0) });
        h.AddChild(Cap(text, 12, Colors.White));
        p.AddChild(h);
        return p;
    }

    /// <summary>Caption on the left, number and unit right-aligned, a hairline under each row.</summary>
    private Control Row(string caption, string key)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 0);
        var pad = Panel(Box(new Color(0, 0, 0, 0), 14, 3));
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 5);
        var cap = Cap(caption, 12);
        cap.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        cap.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        h.AddChild(cap);
        var val = Num("–", 27);
        val.HorizontalAlignment = HorizontalAlignment.Right;
        h.AddChild(val);
        var unit = L("", 12, Muted);
        unit.CustomMinimumSize = new Vector2(30, 0);
        unit.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        unit.AddThemeConstantOverride("line_spacing", 0);
        h.AddChild(unit);
        pad.AddChild(h);
        box.AddChild(pad);
        box.AddChild(HRule());
        _tiles[key] = (val, unit);
        return box;
    }

    private PanelContainer _launchPanel = null!;

    // ---------------------------------------------------------------- result strip (bottom)

    private void BuildResultStrip(Control root)
    {
        var bar = Panel(Box(Ink, 0, 0));
        bar.MouseFilter = Control.MouseFilterEnum.Stop;
        Pin(bar, 0.5f, 1, new Vector2(0, -28), Control.GrowDirection.Both, Control.GrowDirection.Begin);
        root.AddChild(bar);
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 0);
        bar.AddChild(h);
        bool first = true;
        foreach (var (cap, key) in new[] { ("Carry", "carry"), ("Total", "total"), ("Offline", "side"), ("Apex", "apex"), ("Descent", "descent") })
        {
            if (!first) h.AddChild(new ColorRect { Color = Rule, CustomMinimumSize = new Vector2(1, 0) });
            first = false;
            bool hero = key is "carry" or "total";
            var col = new VBoxContainer { CustomMinimumSize = new Vector2(hero ? 172 : 138, 0) };
            col.AddThemeConstantOverride("separation", 0);
            col.AddChild(new ColorRect { Color = key == "carry" ? Accent : new Color(0, 0, 0, 0), CustomMinimumSize = new Vector2(0, 3) });
            var pad = Panel(Box(new Color(0, 0, 0, 0), 18, 6));
            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 0);
            v.AddChild(Cap(cap, 12, key == "carry" ? Accent : Muted));
            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 5);
            var val = Num("–", hero ? 50 : 40);
            var unit = L("", 14, Muted);
            unit.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
            line.AddChild(val);
            line.AddChild(unit);
            v.AddChild(line);
            pad.AddChild(v);
            col.AddChild(pad);
            h.AddChild(col);
            _tiles[key] = (val, unit);
        }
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

    /// <summary>Launch numbers appear the moment a shot arrives; results count up while the ball flies and rolls.</summary>
    public void ShowLaunch(ShotData d)
    {
        Tile("speed", Units.Speed(d.BallSpeedMps), Units.SpeedUnit);
        Tile("vla", UnitFormat.Angle(d.VerticalLaunchDeg) + "°", "");
        Tile("hla", Deg(UnitFormat.Angle(d.HorizontalLaunchDeg, true)), "");
        Tile("spin", $"{d.TotalSpinRpm:0}", d.SpinMeasured == false ? "rpm*" : "rpm");
        Tile("axis", Deg(UnitFormat.Angle(d.SpinAxisDeg, true)), "");
        Tile("carry", Units.Dist(0), Units.DistUnit);
        Tile("total", Units.Dist(0), Units.DistUnit);
        Tile("apex", Units.Height(0), Units.HeightUnit);
        Tile("side", "–", "");
        Tile("descent", "–", "");
        _liveApex = 0;

        bool club = d.ClubSpeedMps.HasValue || d.ClubPathDeg.HasValue || d.FaceToTargetDeg.HasValue;
        _clubGroup.Visible = club;
        if (club)
        {
            Tile("cspeed", d.ClubSpeedMps.HasValue ? Units.Speed(d.ClubSpeedMps.Value) : "–", d.ClubSpeedMps.HasValue ? Units.SpeedUnit : "");
            Tile("smash", d.ClubSpeedMps is > 0 ? $"{d.BallSpeedMps / d.ClubSpeedMps.Value:0.00}" : "–", "");
            Tile("path", d.ClubPathDeg.HasValue ? Deg(UnitFormat.Angle(d.ClubPathDeg.Value, true)) : "–", "");
            Tile("face", d.FaceToTargetDeg.HasValue ? Deg(UnitFormat.Angle(d.FaceToTargetDeg.Value, true)) : "–", "");
            Tile("aoa", d.AttackAngleDeg.HasValue ? UnitFormat.Angle(d.AttackAngleDeg.Value) + "°" : "–", "");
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
        string spin = d.SpinMeasured switch { true => " · spin measured", false => " · *spin estimated by the device", _ => "" };
        string devCarry = d.DeviceCarryM.HasValue ? $" · device carry {Units.Dist(d.DeviceCarryM.Value)} {Units.DistUnit}" : "";
        _source.Text = $"{src}{device}{spin}{devCarry}";
    }

    /// <summary>"4.0 R" → "4.0° R".</summary>
    private static string Deg(string a) => a.Contains(' ') ? a.Replace(" ", "° ") : a + "°";

    /// <summary>
    /// Called every frame while the ball moves: <paramref name="distM"/> is how far it is from where it started.
    /// Carry and apex follow it until it lands; total keeps going through the roll.
    /// </summary>
    public void ShowLive(double distM, double heightM, bool landed)
    {
        if (!landed)
        {
            Tile("carry", Units.Dist(distM), Units.DistUnit);
            _liveApex = Math.Max(_liveApex, heightM);
            Tile("apex", Units.Height(_liveApex), Units.HeightUnit);
        }
        Tile("total", Units.Dist(distM), Units.DistUnit);
    }

    public void ShowCarry(ShotRecord r)
    {
        var s = r.Result;
        Tile("carry", Units.Dist(s.Carry), Units.DistUnit);
        Tile("apex", Units.Height(s.Apex), Units.HeightUnit);
        Tile("descent", $"{s.LandingAngleDeg:0}°", "");
        Tile("side", Units.Side(s.CarrySide), "");
    }

    public void ShowResult(ShotRecord r)
    {
        ShowCarry(r);
        var s = r.Result;
        Tile("total", Units.Dist(s.Total), Units.DistUnit);
        Tile("side", Units.Side(s.TotalSide), "");
    }

    // ---------------------------------------------------------------- shot list

    private void BuildShotList(Control root)
    {
        var p = Panel();
        _shotPanel = p;
        Pin(p, 1, 0.5f, new Vector2(-28, -40), Control.GrowDirection.Begin, Control.GrowDirection.Both);
        p.CustomMinimumSize = new Vector2(330, 0);
        root.AddChild(p);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 8);
        p.AddChild(v);
        var head = new HBoxContainer();
        head.AddChild(Cap("Session", 13, Colors.White));
        var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        head.AddChild(spacer);
        var clear = new Button { Text = "Clear", FocusMode = Control.FocusModeEnum.None };
        clear.AddThemeFontSizeOverride("font_size", 13);
        clear.Pressed += () => ClearSession?.Invoke();
        head.AddChild(clear);
        v.AddChild(head);
        v.AddChild(HRule());
        _list = new ItemList { CustomMinimumSize = new Vector2(300, 330), FocusMode = Control.FocusModeEnum.None, AutoHeight = false };
        _list.AddThemeFontSizeOverride("font_size", 15);
        _list.ItemClicked += (idx, _, _) => ReplayRequested?.Invoke((int)_list.GetItemMetadata((int)idx));
        v.AddChild(_list);
        _avg = L("", 13, Muted);
        _avg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _avg.CustomMinimumSize = new Vector2(300, 0);
        v.AddChild(_avg);
        v.AddChild(L("Click a shot to replay it", 12, Muted));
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
        Pin(_sim, 0, 0.5f, new Vector2(278, 10), Control.GrowDirection.End, Control.GrowDirection.Both);
        root.AddChild(_sim);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 8);
        _sim.AddChild(v);
        v.AddChild(Cap("Shot simulator", 13, Colors.White));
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

        v.AddChild(L("Shot camera", 17, Accent, true));
        var cams = new HBoxContainer();
        cams.AddThemeConstantOverride("separation", 8);
        v.AddChild(cams);
        foreach (var (mode, text) in new[] { (CameraMode.Auto, "Broadcast"), (CameraMode.Follow, "Follow ball"), (CameraMode.Tee, "From the tee"), (CameraMode.Landing, "Landing") })
        {
            var b = new Button { Text = text, ToggleMode = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(130, 40) };
            b.Pressed += () => CameraRequested?.Invoke(mode);
            cams.AddChild(b);
            _cameraButtons[mode] = b;
        }
        v.AddChild(L("Broadcast watches from the tee and cuts to the landing. Follow ball chases the ball until it stops. C switches during play.", 13, Muted));

        v.AddChild(L("Launch monitor connections", 17, Accent, true));
        _connList = L("", 14, Muted);
        v.AddChild(_connList);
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
        foreach (var (m, b) in _cameraButtons) b.SetPressedNoSignal(m == s.Camera);
        _e6.SetPressedNoSignal(s.E6Enabled);
        _net.SetPressedNoSignal(s.AllowNetwork);
        _adapter.Text = $"Graphics: {adapter}";
    }

    public void ToggleSettings() => _settings.Visible = !_settings.Visible;
    public void CloseSettings() => _settings.Visible = false;

    // ---------------------------------------------------------------- toast + hints

    private void BuildToast(Control root)
    {
        _toastPanel = Panel(new StyleBoxFlat
        {
            BgColor = Ink, BorderColor = Accent, BorderWidthLeft = 4,
            ContentMarginLeft = 16, ContentMarginRight = 18, ContentMarginTop = 8, ContentMarginBottom = 8,
        });
        Pin(_toastPanel, 0.5f, 0, new Vector2(0, 24), Control.GrowDirection.Both, Control.GrowDirection.End);
        _toast = L("", 18, Colors.White, true);
        _toastPanel.AddChild(_toast);
        _toastPanel.Visible = false;
        root.AddChild(_toastPanel);
    }

    public void Toast(string text, double seconds = 3.5)
    {
        _toast.Text = text;
        _toastPanel.Visible = true;
        _toastPanel.Modulate = Colors.White;
        _toastTime = seconds;
    }

    private void BuildHints(Control root)
    {
        var l = L("Space hit · R replay · C camera · F free cam · Tab simulator · 1–9 clubs · G settings · F11 fullscreen", 13, new Color(1, 1, 1, 0.7f));
        l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.6f));
        l.AddThemeConstantOverride("outline_size", 4);
        _hints = l;
        l.HorizontalAlignment = HorizontalAlignment.Right;
        Pin(l, 1, 1, new Vector2(-28, -14), Control.GrowDirection.Begin, Control.GrowDirection.Begin);
        root.AddChild(l);
    }

    public override void _Process(double delta)
    {
        if (_toastTime > 0)
        {
            _toastTime -= delta;
            _toastPanel.Modulate = new Color(1, 1, 1, (float)Math.Clamp(_toastTime / 0.4, 0, 1));
            if (_toastTime <= 0) _toastPanel.Visible = false;
        }
        // Key hints show for the first seconds, then get out of the picture.
        if (_hintTime > 0)
        {
            _hintTime -= delta;
            _hints.Modulate = new Color(1, 1, 1, (float)Math.Clamp(_hintTime / 1.5, 0, 1));
        }
    }

    public void SetVisibleAll(bool visible)
    {
        foreach (var c in GetChildren())
            if (c is CanvasItem ci) ci.Visible = visible;
    }
}
