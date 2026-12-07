using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace OpenTee.Game;

/// <summary>One row of the multi-player scorecard: a cell per course hole (by hole index) and the Out/In/Total figures.</summary>
public sealed record CardRow(string Head, Color HeadColor, IReadOnlyList<string> Cells, string Out, string In, string Tot,
    IReadOnlyList<Color>? CellColors = null, bool Bold = false);

/// <summary>One line of the side leaderboard.</summary>
public sealed record BoardRow(Color Color, string Name, string Now, string Value, bool Active);

/// <summary>Multi-player parts of the HUD: whose-turn banner, side leaderboard, the format's scorecard and the round summary.</summary>
public partial class Hud
{
    private PanelContainer? _turn;
    private ColorRect _turnBar = null!;
    private Label _turnCap = null!, _turnName = null!, _turnDetail = null!;
    private PanelContainer? _board;
    private Label _boardHead = null!, _boardStatus = null!;
    private VBoxContainer _boardRows = null!;
    private Label? _scoreStatus;
    private VBoxContainer? _summary;
    private bool _overlays = true;

    /// <summary>Adds the multi-player pieces once course play has started with more than one player (or a format).</summary>
    public void EnterGameMode(GameSession g)
    {
        BuildTurnBanner();
        BuildBoard();
        _hints.Text = "←/→ aim · ↑/↓ putt length · U mulligan · S scorecard · Enter skip wait · M map · N pick up · Tab simulator · R replay · C camera"
            + (g.IsScramble ? " · P choose the team's ball" : "");
        _hintTime = 14;
    }

    // ---------------------------------------------------------------- turn banner

    private void BuildTurnBanner()
    {
        _turn = Panel(new StyleBoxEmpty());
        Pin(_turn, 0.5f, 0, new Vector2(0, 24), Control.GrowDirection.Both, Control.GrowDirection.End);
        _turn.Visible = false;
        _root.AddChild(_turn);
        var h = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        h.AddThemeConstantOverride("separation", 0);
        _turn.AddChild(h);
        _turnBar = new ColorRect { Color = Accent, CustomMinimumSize = new Vector2(10, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        h.AddChild(_turnBar);
        var body = Panel(Box(Ink, 22, 8));
        body.CustomMinimumSize = new Vector2(460, 0);
        h.AddChild(body);
        var v = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        v.AddThemeConstantOverride("separation", 0);
        body.AddChild(v);
        _turnCap = Cap("To play", 13, Accent);
        v.AddChild(_turnCap);
        _turnName = L("", 40, Colors.White, true);
        v.AddChild(_turnName);
        _turnDetail = L("", 16, Muted);
        v.AddChild(_turnDetail);
    }

    /// <summary>Shows whose shot it is (name in the player's colour), or hides the banner when <paramref name="name"/> is null.</summary>
    public void SetTurn(string? name, Color color, string caption, string detail)
    {
        if (_turn == null) return;
        _turn.Visible = name != null && _overlays;
        _turnShown = name != null;
        if (name != null)
        {
            _turnBar.Color = color;
            _turnCap.Text = caption.ToUpperInvariant();
            _turnName.Text = name;
            _turnName.AddThemeColorOverride("font_color", color);
            _turnDetail.Text = detail;
        }
        PlaceToast();
    }

    private bool _turnShown;

    /// <summary>The toast sits under the banner while the banner is up.</summary>
    private void PlaceToast()
    {
        float y = _turn != null && _turn.Visible ? 24 + Math.Max(110, _turn.Size.Y) + 10 : 24;
        _toastPanel.OffsetTop = _toastPanel.OffsetBottom = y;
    }

    /// <summary>Hides the banner and leaderboard behind the menu and the scorecard.</summary>
    public void SetGameOverlaysVisible(bool on)
    {
        if (_overlays == on) return;
        _overlays = on;
        if (_turn != null) _turn.Visible = on && _turnShown;
        if (_board != null) _board.Visible = on;
        PlaceToast();
    }

    // ---------------------------------------------------------------- leaderboard

    private void BuildBoard()
    {
        _board = Panel(Box(Ink, 0, 0));
        Pin(_board, 1, 0.5f, new Vector2(-28, -20), Control.GrowDirection.Begin, Control.GrowDirection.Both);
        _board.CustomMinimumSize = new Vector2(330, 0);
        _root.AddChild(_board);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 0);
        _board.AddChild(v);
        var head = Panel(Box(Ink2, 14, 6));
        var hv = new VBoxContainer();
        hv.AddThemeConstantOverride("separation", 2);
        var hh = new HBoxContainer();
        hh.AddThemeConstantOverride("separation", 8);
        hh.AddChild(new ColorRect { Color = Accent, CustomMinimumSize = new Vector2(3, 0) });
        _boardHead = Cap("", 12, Colors.White);
        hh.AddChild(_boardHead);
        hv.AddChild(hh);
        _boardStatus = L("", 14, Accent);
        _boardStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _boardStatus.CustomMinimumSize = new Vector2(300, 0);
        hv.AddChild(_boardStatus);
        head.AddChild(hv);
        v.AddChild(head);
        _boardRows = new VBoxContainer();
        _boardRows.AddThemeConstantOverride("separation", 0);
        v.AddChild(_boardRows);
    }

    public void SetBoard(string head, string status, IReadOnlyList<BoardRow> rows)
    {
        if (_board == null) return;
        _boardHead.Text = head.ToUpperInvariant();
        _boardStatus.Text = status;
        foreach (var c in _boardRows.GetChildren()) c.QueueFree();
        foreach (var r in rows)
        {
            var pad = Panel(Box(r.Active ? new Color(r.Color, 0.16f) : new Color(0, 0, 0, 0), 14, 6));
            var h = new HBoxContainer();
            h.AddThemeConstantOverride("separation", 10);
            h.AddChild(new ColorRect { Color = r.Color, CustomMinimumSize = new Vector2(r.Active ? 6 : 4, 0) });
            var nv = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            nv.AddThemeConstantOverride("separation", 0);
            nv.AddChild(L(r.Name, 19, r.Active ? r.Color : Colors.White, true));
            nv.AddChild(Cap(r.Now, 11));
            h.AddChild(nv);
            var val = Num(r.Value, 26);
            val.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            h.AddChild(val);
            pad.AddChild(h);
            _boardRows.AddChild(pad);
            _boardRows.AddChild(HRule());
        }
    }

    // ---------------------------------------------------------------- scorecard

    private void EnsureScoreExtras()
    {
        if (_scoreStatus != null || _scorecard == null) return;
        var v = (VBoxContainer)_scoreTitle.GetParent();
        _summary = new VBoxContainer { Visible = false };
        _summary.AddThemeConstantOverride("separation", 4);
        v.AddChild(_summary);
        v.MoveChild(_summary, 0);
        _scoreStatus = L("", 17, Accent, true);
        v.AddChild(_scoreStatus);
        v.MoveChild(_scoreStatus, _scoreTitle.GetIndex() + 1);
    }

    /// <summary>
    /// Card for several players: one column per hole in play (course order), Out and In when both nines are
    /// played, then the total; any rows the format needs (scores, points, skins, match).
    /// </summary>
    public void SetScorecardRows(string title, string status, IReadOnlyList<int> holes, IReadOnlyList<CardRow> rows, int currentHole)
    {
        if (_scorecard == null) return;
        EnsureScoreExtras();
        _scoreTitle.Text = title;
        _scoreStatus!.Text = status;
        foreach (var c in _scoreGrid.GetChildren()) c.QueueFree();
        var sorted = holes.OrderBy(i => i).ToList();
        bool both = sorted.Any(i => i < 9) && sorted.Any(i => i >= 9);
        var cols = new List<int>();
        foreach (int i in sorted.Where(i => i < 9)) cols.Add(i);
        if (both) cols.Add(-1);
        foreach (int i in sorted.Where(i => i >= 9)) cols.Add(i);
        if (both) cols.Add(-2);
        cols.Add(-3);
        _scoreGrid.Columns = cols.Count + 1;
        foreach (var row in rows)
        {
            var head = L(row.Head, 16, row.HeadColor, true);
            head.CustomMinimumSize = new Vector2(150, 26);
            head.ClipText = true;
            _scoreGrid.AddChild(head);
            foreach (int k in cols)
            {
                string text = k switch { -1 => row.Out, -2 => row.In, -3 => row.Tot, _ => k < row.Cells.Count ? row.Cells[k] : "" };
                Color col = k >= 0 && row.CellColors != null && k < row.CellColors.Count ? row.CellColors[k] : Colors.White;
                _scoreGrid.AddChild(Cell(text, col, row.Bold || k < 0, k < 0 ? 58 : 44, k == currentHole));
            }
        }
    }

    /// <summary>The result block over the card at the end of a round; null hides it.</summary>
    public void SetSummary(string? headline, string detail, IReadOnlyList<(string Name, string Value, int Place, Color Color)> standings, string caption = "Round complete")
    {
        EnsureScoreExtras();
        if (_summary == null) return;
        foreach (var c in _summary.GetChildren()) c.QueueFree();
        _summary.Visible = headline != null;
        if (headline == null) return;
        _summary.AddChild(Cap(caption, 13, Accent));
        _summary.AddChild(L(headline, 40, Colors.White, true));
        if (detail.Length > 0) _summary.AddChild(L(detail, 16, Muted));
        var list = new HBoxContainer();
        list.AddThemeConstantOverride("separation", 26);
        foreach (var (name, value, place, color) in standings)
        {
            var b = new HBoxContainer();
            b.AddThemeConstantOverride("separation", 8);
            b.AddChild(Num($"{place}", 26, place == 1 ? Accent : Muted));
            b.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(4, 0) });
            var nv = new VBoxContainer();
            nv.AddThemeConstantOverride("separation", 0);
            nv.AddChild(L(name, 18, Colors.White, true));
            nv.AddChild(L(value, 15, Muted));
            b.AddChild(nv);
            list.AddChild(b);
        }
        _summary.AddChild(list);
        _summary.AddChild(HRule());
    }

    /// <summary>Puts the player's name in front of the shot source under the launch numbers.</summary>
    public void TagShot(string player)
    {
        if (player.Length > 0) _source.Text = $"{player} · {_source.Text}";
    }
}
