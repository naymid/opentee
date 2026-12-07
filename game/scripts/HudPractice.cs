using System;
using System.Collections.Generic;
using Godot;

namespace OpenTee.Game;

/// <summary>One ball on the practice panel.</summary>
public sealed record PracticeRow(string Name, string Detail, string Value, bool Best, bool Counts);

/// <summary>Range practice games (closest to the pin, long drive): a panel in place of the session list.</summary>
public partial class Hud
{
    private PanelContainer? _practice;
    private Label _practiceHead = null!, _practiceStatus = null!, _practiceFoot = null!, _practiceBig = null!, _practiceBigCap = null!;
    private VBoxContainer _practiceRows = null!;

    /// <summary>Shows the practice panel (and hides the shot list), or hides it again when <paramref name="on"/> is false.</summary>
    public void ShowPractice(bool on)
    {
        if (on && _practice == null) BuildPractice();
        if (_practice != null) _practice.Visible = on;
        _shotPanel.Visible = !on;
        if (on)
        {
            _hints.Text = "P next practice game · Enter new game · 1-9 club · Tab simulator · R replay · C camera · Esc menu";
            _hintTime = 14;
        }
    }

    private void BuildPractice()
    {
        _practice = Panel(Box(Ink, 0, 0));
        Pin(_practice, 1, 0.5f, new Vector2(-28, -40), Control.GrowDirection.Begin, Control.GrowDirection.Both);
        _practice.CustomMinimumSize = new Vector2(340, 0);
        _root.AddChild(_practice);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 0);
        _practice.AddChild(v);

        var head = Panel(Box(Ink2, 14, 8));
        var hv = new VBoxContainer();
        hv.AddThemeConstantOverride("separation", 2);
        var hh = new HBoxContainer();
        hh.AddThemeConstantOverride("separation", 8);
        hh.AddChild(new ColorRect { Color = Accent, CustomMinimumSize = new Vector2(3, 0) });
        _practiceHead = Cap("", 12, Colors.White);
        hh.AddChild(_practiceHead);
        hv.AddChild(hh);
        _practiceStatus = L("", 15, Accent, true);
        _practiceStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _practiceStatus.CustomMinimumSize = new Vector2(310, 0);
        hv.AddChild(_practiceStatus);
        head.AddChild(hv);
        v.AddChild(head);

        var big = Panel(Box(new Color(0, 0, 0, 0), 14, 8));
        var bv = new VBoxContainer();
        bv.AddThemeConstantOverride("separation", 0);
        _practiceBigCap = Cap("Best", 11);
        bv.AddChild(_practiceBigCap);
        _practiceBig = Num("", 40, Accent);
        bv.AddChild(_practiceBig);
        big.AddChild(bv);
        v.AddChild(big);
        v.AddChild(HRule());

        _practiceRows = new VBoxContainer();
        _practiceRows.AddThemeConstantOverride("separation", 0);
        v.AddChild(_practiceRows);

        var foot = Panel(Box(new Color(0, 0, 0, 0), 14, 8));
        _practiceFoot = L("", 13, Muted);
        _practiceFoot.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _practiceFoot.CustomMinimumSize = new Vector2(310, 0);
        foot.AddChild(_practiceFoot);
        v.AddChild(foot);
    }

    /// <summary>Fills the practice panel: game name, status line, the best figure, one row per ball and a footer.</summary>
    public void SetPractice(string head, string status, string bigCaption, string big, IReadOnlyList<PracticeRow> rows, string foot)
    {
        if (_practice == null) BuildPractice();
        _practiceHead.Text = head.ToUpperInvariant();
        _practiceStatus.Text = status;
        _practiceBigCap.Text = bigCaption.ToUpperInvariant();
        _practiceBig.Text = big;
        _practiceFoot.Text = foot;
        foreach (var c in _practiceRows.GetChildren()) c.QueueFree();
        foreach (var r in rows)
        {
            var pad = Panel(Box(r.Best ? new Color(Accent, 0.14f) : new Color(0, 0, 0, 0), 14, 4));
            var h = new HBoxContainer();
            h.AddThemeConstantOverride("separation", 10);
            h.AddChild(new ColorRect { Color = r.Best ? Accent : r.Counts ? Muted : new Color(0.95f, 0.35f, 0.3f), CustomMinimumSize = new Vector2(3, 0) });
            var nv = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            nv.AddThemeConstantOverride("separation", 0);
            nv.AddChild(L(r.Name, 15, r.Best ? Accent : Colors.White, true));
            nv.AddChild(Cap(r.Detail, 10));
            h.AddChild(nv);
            var val = Num(r.Value, 22, r.Counts ? (r.Best ? Accent : Colors.White) : Muted);
            val.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            h.AddChild(val);
            pad.AddChild(h);
            _practiceRows.AddChild(pad);
        }
    }
}
