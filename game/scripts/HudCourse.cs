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
    private Label _hcHole = null!, _hcInfo = null!, _hcPin = null!, _hcPinUnit = null!, _hcLie = null!, _hcStroke = null!, _hcRound = null!, _hcAim = null!;
    private GridContainer _scoreGrid = null!;
    private Label _scoreTitle = null!;

    public bool ScorecardOpen => _scorecard?.Visible == true;

    /// <summary>Switches the HUD to course play: hole card instead of the range session list.</summary>
    public void EnterCourseMode(string courseName)
    {
        _modeLabel.Text = courseName;
        _shotPanel.Visible = false;
        _sim.Visible = false;  // a launch monitor drives course play; Tab opens the simulator
        _club.Visible = false; // the player picks the real club; the game only tracks one internally (putting view, connectors)
        _hints.Text = "←/→ aim · ↑/↓ putt length · Tab simulator · S scorecard · N next hole · R replay · C camera · G settings";
        BuildPinMarker();
        BuildHoleCard();
        BuildScorecard();
    }

    private void BuildHoleCard()
    {
        _holeCard = Panel();
        Pin(_holeCard, 1, 0, new Vector2(-24, 124), Control.GrowDirection.Begin, Control.GrowDirection.End);
        _holeCard.CustomMinimumSize = new Vector2(250, 0);
        _root.AddChild(_holeCard);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 2);
        _holeCard.AddChild(v);
        _hcHole = L("Hole 1", 30, Colors.White, true);
        v.AddChild(_hcHole);
        _hcInfo = L("", 16, Muted);
        v.AddChild(_hcInfo);
        v.AddChild(new HSeparator());
        v.AddChild(L("To pin", 14, Muted));
        var pin = new HBoxContainer();
        pin.AddThemeConstantOverride("separation", 6);
        _hcPin = L("0", 40, Accent, true);
        _hcPinUnit = L("yd", 18, Muted);
        _hcPinUnit.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        pin.AddChild(_hcPin);
        pin.AddChild(_hcPinUnit);
        v.AddChild(pin);
        _hcLie = L("", 17, Colors.White);
        v.AddChild(_hcLie);
        _hcStroke = L("", 17, Colors.White);
        v.AddChild(_hcStroke);
        _hcAim = L("", 15, Muted);
        v.AddChild(_hcAim);
        v.AddChild(new HSeparator());
        _hcRound = L("", 16, Colors.White, true);
        v.AddChild(_hcRound);
    }

    public void SetHoleCard(int hole, int par, int yards, int? handicap, double toPinM, string lie, string lieNote, int stroke, string round, string aim)
    {
        if (_holeCard == null) return;
        _hcHole.Text = $"Hole {hole}";
        _hcInfo.Text = $"Par {par} · {(Units.Imperial ? yards : (int)Math.Round(yards * 0.9144))} {Units.DistUnit}{(handicap.HasValue ? $" · HCP {handicap}" : "")}";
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
        _hcLie.Text = string.IsNullOrEmpty(lieNote) ? $"Lie: {lie}" : $"Lie: {lie} ({lieNote})";
        _hcStroke.Text = $"Shot {stroke}";
        _hcAim.Text = aim;
        _hcRound.Text = round;
    }

    // ---------------------------------------------------------------- pin marker

    private Control? _pinMarker;
    private Label _pmDist = null!, _pmUnit = null!, _pmElev = null!;

    /// <summary>Floating marker over the flag: distance to the hole and how far it sits above or below the ball.</summary>
    private void BuildPinMarker()
    {
        _pinMarker = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _root.AddChild(_pinMarker);
        _root.MoveChild(_pinMarker, 0); // under every panel
        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 0);
        _pinMarker.AddChild(box);

        var top = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        top.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.08f, 0.07f, 0.88f), BorderColor = Accent,
            BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6,
            ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 2, ContentMarginBottom = 0,
        });
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 4);
        _pmDist = L("0", 40, Colors.White, true);
        _pmUnit = L("yd", 16, Muted);
        _pmUnit.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        row.AddChild(_pmDist);
        row.AddChild(_pmUnit);
        top.AddChild(row);
        box.AddChild(top);

        var bottom = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        bottom.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.12f, 0.42f, 0.25f, 0.92f), BorderColor = Accent,
            BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthBottom = 3,
            CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 1, ContentMarginBottom = 3,
        });
        _pmElev = L("", 17, Colors.White, true);
        _pmElev.HorizontalAlignment = HorizontalAlignment.Center;
        bottom.AddChild(_pmElev);
        box.AddChild(bottom);

        var tip = new Polygon2D { Color = new Color(1, 1, 1, 0.92f) };
        _pinMarker.AddChild(tip);
        box.Resized += () =>
        {
            float w = box.Size.X, h = box.Size.Y;
            box.Position = new Vector2(-w * 0.5f, -h - 58);
            tip.Polygon = new[] { new Vector2(-9, -58), new Vector2(9, -58), new Vector2(0, 0) };
        };
    }

    /// <summary>Places the marker; <paramref name="screen"/> is the flag top on screen, or null to hide it.</summary>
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
            _pmUnit.Text = feet ? "ft" : "yd";
        }
        else
        {
            _pmDist.Text = feet ? $"{distM:0.0}" : $"{distM:0}";
            _pmUnit.Text = "m";
        }
        double r = Units.Imperial ? riseM / (feet ? 0.3048 : 0.9144) : riseM;
        string unit = Units.Imperial ? (feet ? "ft" : "y") : "m";
        _pmElev.Text = Math.Abs(r) < 0.5 ? "level" : $"{(r > 0 ? "▲" : "▼")} {Math.Abs(r):0} {unit}";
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
