using System;
using System.Collections.Generic;
using Godot;

namespace OpenTee.Game;

/// <summary>Course-play parts of the HUD: hole card, putting readout and the scorecard.</summary>
public partial class Hud
{
    private Control _root = null!;
    private Label _modeLabel = null!, _hints = null!;
    private PanelContainer _shotPanel = null!;
    private PanelContainer? _holeCard, _scorecard;
    private Label _hcHole = null!, _hcPar = null!, _hcLen = null!, _hcLenCap = null!, _hcPin = null!, _hcPinUnit = null!, _hcLie = null!, _hcStroke = null!, _hcRound = null!, _hcAim = null!;
    private Control _hcAimRow = null!;
    private GridContainer _scoreGrid = null!;
    private Label _scoreTitle = null!;

    public bool ScorecardOpen => _scorecard?.Visible == true;

    /// <summary>Top-down map of the current hole, bottom left. Null until course play starts.</summary>
    public HoleMap? HoleMap { get; private set; }

    /// <summary>Switches the HUD to course play: hole card instead of the range session list.</summary>
    public void EnterCourseMode(string courseName)
    {
        _modeLabel.Text = courseName.ToUpperInvariant();
        _shotPanel.Visible = false;
        _sim.Visible = false;  // a launch monitor drives course play; Tab opens the simulator
        _club.Visible = false; // the player picks the real club; the game only tracks one internally (putting view, connectors)
        _hints.Text = "←/→ aim · ↑/↓ putt length · Tab simulator · S scorecard · M map · N next hole · R replay · C camera · G settings";
        _hintTime = 12;
        BuildPinMarker();
        BuildHoleCard();
        BuildScorecard();
        HoleMap = new HoleMap { Name = "HoleMap" };
        // Under the launch numbers, the same width, bottom in line with the result strip.
        Pin(HoleMap, 0, 1, new Vector2(28, -28), Control.GrowDirection.End, Control.GrowDirection.Begin);
        _root.AddChild(HoleMap);
    }

    /// <summary>Top-left hole tab: gold hole number, then par, length and distance to the pin; a strip below for shot, lie and round.</summary>
    private void BuildHoleCard()
    {
        var card = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        card.AddThemeConstantOverride("separation", 0);
        _holeCard = Panel(new StyleBoxEmpty());
        _holeCard.AddChild(card);
        _topLeft.AddChild(_holeCard);

        var top = Panel(Box(Ink, 0, 0));
        card.AddChild(top);
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 0);
        top.AddChild(h);
        var numBox = Panel(Box(Accent, 0, 0));
        numBox.CustomMinimumSize = new Vector2(68, 68);
        _hcHole = Num("1", 48, InkText);
        _hcHole.HorizontalAlignment = HorizontalAlignment.Center;
        _hcHole.VerticalAlignment = VerticalAlignment.Center;
        numBox.AddChild(_hcHole);
        h.AddChild(numBox);

        Label Column(string caption, out Label capLabel, int width)
        {
            var pad = Panel(Box(new Color(0, 0, 0, 0), 14, 5));
            pad.CustomMinimumSize = new Vector2(width, 0);
            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 0);
            capLabel = Cap(caption, 11);
            v.AddChild(capLabel);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);
            var val = Num("", 34);
            row.AddChild(val);
            v.AddChild(row);
            pad.AddChild(v);
            h.AddChild(pad);
            return val;
        }
        _hcPar = Column("Par", out _, 70);
        h.AddChild(new ColorRect { Color = Rule, CustomMinimumSize = new Vector2(1, 0) });
        _hcLen = Column("Yds", out _hcLenCap, 120);
        h.AddChild(new ColorRect { Color = Rule, CustomMinimumSize = new Vector2(1, 0) });
        _hcPin = Column("To pin", out _, 118);
        _hcPinUnit = L("", 14, Muted);
        _hcPinUnit.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        _hcPin.GetParent().AddChild(_hcPinUnit);

        var strip = Panel(Box(Ink2, 14, 6));
        card.AddChild(strip);
        var sh = new HBoxContainer();
        sh.AddThemeConstantOverride("separation", 12);
        strip.AddChild(sh);
        _hcStroke = Cap("Shot 1", 12, Colors.White);
        sh.AddChild(_hcStroke);
        _hcLie = Cap("", 12);
        _hcLie.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        sh.AddChild(_hcLie);
        _hcRound = Cap("", 12, Accent);
        sh.AddChild(_hcRound);

        var aim = Panel(Box(new Color(Ink, 0.78f), 14, 5));
        _hcAim = L("", 14, Colors.White);
        aim.AddChild(_hcAim);
        _hcAimRow = aim;
        card.AddChild(aim);
    }

    public void SetHoleCard(int hole, int par, int yards, int? handicap, double toPinM, string lie, string lieNote, int stroke, string round, string aim)
    {
        if (_holeCard == null) return;
        _hcHole.Text = $"{hole}";
        _hcPar.Text = $"{par}";
        _hcLen.Text = $"{(Units.Imperial ? yards : (int)Math.Round(yards * 0.9144))}";
        _hcLenCap.Text = (Units.Imperial ? "YDS" : "M") + (handicap.HasValue ? $"  ·  HCP {handicap}" : "");
        bool feet = toPinM < 30;
        if (feet)
        {
            _hcPin.Text = Units.Imperial ? $"{toPinM / 0.3048:0}" : $"{toPinM:0.0}";
            _hcPinUnit.Text = Units.Imperial ? "ft" : "m";
        }
        else
        {
            _hcPin.Text = Units.Imperial ? $"{toPinM / 0.9144:0}" : $"{toPinM:0}";
            _hcPinUnit.Text = Units.DistUnit;
        }
        _hcStroke.Text = $"SHOT {stroke}";
        _hcLie.Text = (string.IsNullOrEmpty(lieNote) ? lie : $"{lie} ({lieNote})").ToUpperInvariant();
        _hcRound.Text = round.Replace("Round: ", "").ToUpperInvariant();
        _hcAim.Text = aim;
        _hcAimRow.Visible = aim.Length > 0;
    }

    // ---------------------------------------------------------------- pin marker

    private Control? _pinMarker;
    private Label _pmDist = null!, _pmUnit = null!, _pmElev = null!;
    private ShaderMaterial _pmCut = null!;
    private Control _pmBox = null!;
    private readonly Vector4[] _pmSegs = new Vector4[48];
    private const float StemLength = 44;

    /// <summary>
    /// Floating tag over the flag: distance to the hole and how far it sits above or below the ball, on a thin
    /// stem down to the pin. The ball tracer is redrawn on top of it so the flight never disappears behind it.
    /// </summary>
    private void BuildPinMarker()
    {
        _pinMarker = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _root.AddChild(_pinMarker);
        _root.MoveChild(_pinMarker, 0); // under every panel
        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 0);
        _pinMarker.AddChild(box);

        box.AddChild(new ColorRect { Color = Accent, CustomMinimumSize = new Vector2(0, 3), MouseFilter = Control.MouseFilterEnum.Ignore });
        var top = Panel(Box(Ink, 12, 0));
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 4);
        _pmDist = Num("0", 40);
        _pmUnit = L("yd", 15, Muted);
        _pmUnit.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        _pmUnit.AddThemeConstantOverride("line_spacing", 0);
        row.AddChild(_pmDist);
        row.AddChild(_pmUnit);
        top.AddChild(row);
        box.AddChild(top);
        var bottom = Panel(Box(Ink2, 10, 3));
        _pmElev = Cap("", 12, Colors.White);
        _pmElev.HorizontalAlignment = HorizontalAlignment.Center;
        bottom.AddChild(_pmElev);
        box.AddChild(bottom);

        var stem = new ColorRect { Color = new Color(1, 1, 1, 0.85f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _pinMarker.AddChild(stem);
        var dot = new ColorRect { Color = Colors.White, Size = new Vector2(6, 6), Position = new Vector2(-3, -3), MouseFilter = Control.MouseFilterEnum.Ignore };
        _pinMarker.AddChild(dot);
        _pmBox = box;
        _pmCut = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/hud_cut.gdshader") };
        _pinMarker.Material = _pmCut;
        UseParentMaterialBelow(_pinMarker);
        box.Resized += () =>
        {
            float w = box.Size.X, h = box.Size.Y;
            box.Position = new Vector2(-w * 0.5f, -h - StemLength);
            stem.Position = new Vector2(-1, -StemLength);
            stem.Size = new Vector2(2, StemLength - 2);
        };
    }

    private static void UseParentMaterialBelow(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is CanvasItem ci) ci.UseParentMaterial = true;
            UseParentMaterialBelow(c);
        }
    }

    /// <summary>Places the marker; <paramref name="screen"/> is the anchor over the flag on screen, or null to hide it.</summary>
    public void SetPinMarker(Vector2? screen, double distM, double riseM)
    {
        if (_pinMarker == null) return;
        _pinMarker.Visible = screen.HasValue && Visible;
        if (!screen.HasValue) return;
        _pinMarker.Position = screen.Value;
        bool feet = distM < 30;
        if (Units.Imperial)
        {
            _pmDist.Text = feet ? $"{distM / 0.3048:0}" : $"{distM / 0.9144:0}";
            _pmUnit.Text = feet ? "ft" : "yds";
        }
        else
        {
            _pmDist.Text = feet ? $"{distM:0.0}" : $"{distM:0}";
            _pmUnit.Text = "m";
        }
        double r = Units.Imperial ? riseM / 0.3048 : riseM;
        string unit = Units.Imperial ? "FT" : "M";
        _pmElev.Text = Math.Abs(r) < 0.5 ? "LEVEL" : $"{(r > 0 ? "UP" : "DOWN")} {Math.Abs(r):0} {unit}";
    }

    /// <summary>
    /// The ball tracer on screen (canvas pixels) and its width: the segments that cross the marker are cut
    /// out of it, so the real 3D tracer stays visible over the marker.
    /// </summary>
    public void SetPinTracer(IReadOnlyList<Vector2> screen, float widthPx)
    {
        if (_pinMarker == null || !_pinMarker.Visible) return;
        float hw = Math.Max(widthPx * 0.5f, 1.5f);
        var area = new Rect2(_pinMarker.Position + _pmBox.Position, new Vector2(_pmBox.Size.X, _pmBox.Size.Y + StemLength)).Grow(hw + 3);
        int n = 0;
        for (int i = 0; i + 1 < screen.Count && n < _pmSegs.Length; i++)
        {
            Vector2 a = screen[i], b = screen[i + 1];
            var bb = new Rect2(a, Vector2.Zero).Expand(b);
            if (!bb.Grow(1).Intersects(area)) continue;
            _pmSegs[n++] = new Vector4(a.X, a.Y, b.X, b.Y);
        }
        _pmCut.SetShaderParameter("segs", _pmSegs);
        _pmCut.SetShaderParameter("count", n);
        _pmCut.SetShaderParameter("half_w", hw);
        _pmCut.SetShaderParameter("canvas_size", _root.GetViewportRect().Size);
    }

    // ---------------------------------------------------------------- scorecard

    private void BuildScorecard()
    {
        _scorecard = Panel();
        Pin(_scorecard, 0.5f, 0.42f, Vector2.Zero, Control.GrowDirection.Both, Control.GrowDirection.Both);
        _scorecard.Visible = false;
        _root.AddChild(_scorecard);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 10);
        _scorecard.AddChild(v);
        _scoreTitle = L("Scorecard", 22, Colors.White, true);
        v.AddChild(_scoreTitle);
        _scoreGrid = new GridContainer { Columns = 22 };
        _scoreGrid.AddThemeConstantOverride("h_separation", 4);
        _scoreGrid.AddThemeConstantOverride("v_separation", 6);
        v.AddChild(_scoreGrid);
        v.AddChild(L("S to close", 13, Muted));
    }

    public void ToggleScorecard() { if (_scorecard != null) _scorecard.Visible = !_scorecard.Visible; }
    public void ShowScorecard(bool on) { if (_scorecard != null) _scorecard.Visible = on; }

    /// <summary>Front nine, Out, back nine, In, Total; rows for hole, yards, par and score.</summary>
    public void SetScorecard(string title, IReadOnlyList<int> pars, IReadOnlyList<int> yards, IReadOnlyList<int> scores, int currentHole)
    {
        if (_scorecard == null) return;
        _scoreTitle.Text = title;
        foreach (var c in _scoreGrid.GetChildren()) c.QueueFree();
        int n = pars.Count;
        var cols = new List<int?>();
        for (int i = 0; i < Math.Min(9, n); i++) cols.Add(i);
        cols.Add(-1); // Out
        for (int i = 9; i < n; i++) cols.Add(i);
        if (n > 9) cols.Add(-2); // In
        cols.Add(-3); // Total
        _scoreGrid.Columns = cols.Count + 1;

        int Sum(IReadOnlyList<int> a, int from, int to) { int s = 0; for (int i = from; i < Math.Min(to, a.Count); i++) s += a[i]; return s; }
        bool Done(int from, int to) { for (int i = from; i < Math.Min(to, n); i++) if (scores[i] == 0) return false; return true; }

        void Row(string head, Func<int, string> hole, Func<int, string> agg, Func<int, Color>? color = null, bool bold = false)
        {
            _scoreGrid.AddChild(Cell(head, Muted, true, 70));
            foreach (var c in cols)
            {
                int k = c!.Value;
                string text = k >= 0 ? hole(k) : agg(k);
                Color col = k >= 0 && color != null ? color(k) : (k < 0 ? Colors.White : Colors.White);
                _scoreGrid.AddChild(Cell(text, col, bold || k < 0, k < 0 ? 52 : 40, k == currentHole));
            }
        }
        Row("Hole", k => $"{k + 1}", k => k switch { -1 => "Out", -2 => "In", _ => "Tot" });
        Row(Units.Imperial ? "Yards" : "Metres", k => Units.Imperial ? $"{yards[k]}" : $"{(int)Math.Round(yards[k] * 0.9144)}",
            k => { int s = k switch { -1 => Sum(yards, 0, 9), -2 => Sum(yards, 9, 18), _ => Sum(yards, 0, n) }; return Units.Imperial ? $"{s}" : $"{(int)Math.Round(s * 0.9144)}"; });
        Row("Par", k => $"{pars[k]}", k => $"{k switch { -1 => Sum(pars, 0, 9), -2 => Sum(pars, 9, 18), _ => Sum(pars, 0, n) }}");
        Row("Score", k => scores[k] > 0 ? $"{scores[k]}" : "",
            k =>
            {
                var (from, to) = k switch { -1 => (0, 9), -2 => (9, 18), _ => (0, n) };
                int s = Sum(scores, from, to);
                return s == 0 ? "" : (Done(from, to) ? $"{s}" : $"{s}*");
            },
            k => scores[k] == 0 ? Colors.White : (scores[k] - pars[k]) switch
            {
                <= -2 => new Color(1f, 0.82f, 0.2f),
                -1 => new Color(0.95f, 0.35f, 0.3f),
                0 => Colors.White,
                1 => new Color(0.55f, 0.75f, 1f),
                _ => new Color(0.4f, 0.55f, 0.95f),
            }, bold: true);
    }

    private Control Cell(string text, Color color, bool bold, int width, bool highlight = false)
    {
        var l = L(text, 16, color, bold);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        l.CustomMinimumSize = new Vector2(width, 26);
        if (!highlight) return l;
        var p = new PanelContainer();
        p.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.36f, 0.85f, 0.52f, 0.22f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
        p.AddChild(l);
        return p;
    }
}
