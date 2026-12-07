using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Rules;

namespace OpenTee.Game;

/// <summary>
/// Round setup, reached from the course list: players (name, tees, handicap), format, holes, mulligans and gimmes.
/// Solo stroke play doesn't need it: "Tee off" in the course list still starts a round straight away.
/// </summary>
public partial class Hud
{
    public event Action<string, RoundSetup>? SetupStart;

    private Control? _setup;
    private string _setupCourseId = "";
    private RoundSetup _setupModel = new();
    private VBoxContainer _setupPlayers = null!;
    private OptionButton _setupFormat = null!, _setupHoles = null!, _setupMull = null!, _setupGimme = null!, _setupTeams = null!;
    private Label _setupDesc = null!, _setupError = null!, _setupCourse = null!, _setupTeamsNote = null!;
    private Control _setupTeamsRow = null!;
    private Button _setupStart = null!, _setupAdd = null!;

    private static readonly int[] MullValues = { 0, 1, 2, -1 };
    private static readonly int[] GimmeValues = { 0, 2, 3, 4 };

    public bool SetupOpen => _setup?.Visible == true;

    /// <summary>Opens the setup screen for a course, starting from the last round's players and options.</summary>
    public void OpenSetup(string courseId, RoundSetup? last, TeeSet defaultTees)
    {
        _setup ??= BuildSetup();
        _setupCourseId = courseId;
        var c = _menuList.FirstOrDefault(x => x.Id == courseId) ?? CourseLibrary.List().FirstOrDefault(x => x.Id == courseId);
        _setupCourse.Text = c?.Name ?? courseId;
        _setupModel = Clone(last) ?? new RoundSetup
        {
            Players =
            {
                new PlayerSetup { Name = "Player 1", Tees = defaultTees.ToString() },
                new PlayerSetup { Name = "Player 2", Tees = defaultTees.ToString() },
            },
            GimmeFt = 3,
        };
        if (_setupModel.Players.Count == 0) _setupModel.Players.Add(new PlayerSetup { Name = "Player 1", Tees = defaultTees.ToString() });
        if (_setupModel.GimmeFt < 0) _setupModel.GimmeFt = 3;
        _setupFormat.Select(Array.IndexOf(Formats.All, _setupModel.Format));
        _setupHoles.Select((int)_setupModel.Holes);
        _setupMull.Select(Math.Max(0, Array.IndexOf(MullValues, _setupModel.Mulligans)));
        _setupGimme.Select(Math.Max(0, Array.IndexOf(GimmeValues, _setupModel.GimmeFt)));
        _setupTeams.Select(_setupModel.Teams == TeamMode.One ? 1 : 0);
        FillSetupPlayers();
        if (_menu != null) _menu.Visible = false;
        _setup.Visible = true;
        _setup.MoveToFront();
    }

    /// <summary>Back to the course list.</summary>
    public void CloseSetup()
    {
        if (_setup != null) _setup.Visible = false;
        ShowMenu(canResume: _menuResume.Visible);
    }

    private static RoundSetup? Clone(RoundSetup? s) => s == null ? null : new RoundSetup
    {
        Players = s.Players.Select(p => new PlayerSetup { Name = p.Name, Tees = p.Tees, Handicap = p.Handicap }).ToList(),
        Format = s.Format, Holes = s.Holes, Mulligans = s.Mulligans, GimmeFt = s.GimmeFt, Teams = s.Teams,
    };

    private StyleBoxFlat FieldBox(bool focus) => new()
    {
        BgColor = new Color(1, 1, 1, focus ? 0.12f : 0.07f),
        BorderColor = focus ? Accent : new Color(0, 0, 0, 0),
        BorderWidthBottom = 2,
        CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2,
        ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 6, ContentMarginBottom = 6,
    };

    private void StyleField(LineEdit e)
    {
        e.AddThemeStyleboxOverride("normal", FieldBox(false));
        e.AddThemeStyleboxOverride("focus", FieldBox(true));
        e.AddThemeFontSizeOverride("font_size", 19);
        e.AddThemeColorOverride("caret_color", Accent);
    }

    private OptionButton Choice(IEnumerable<string> items, int width)
    {
        var o = new OptionButton { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(width, 42) };
        o.AddThemeFontSizeOverride("font_size", 17);
        foreach (var i in items) o.AddItem(i);
        return o;
    }

    private Control BuildSetup()
    {
        var dim = new ColorRect { Color = new Color(0.02f, 0.05f, 0.04f, 0.62f), MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(dim);

        var panel = Panel();
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(Ink, 1f), BorderColor = Accent, BorderWidthTop = 4,
            ContentMarginLeft = 30, ContentMarginRight = 30, ContentMarginTop = 22, ContentMarginBottom = 24,
        });
        Pin(panel, 0.5f, 0.5f, Vector2.Zero, Control.GrowDirection.Both, Control.GrowDirection.Both);
        panel.CustomMinimumSize = new Vector2(1240, 640);
        dim.AddChild(panel);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 16);
        panel.AddChild(v);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 16);
        head.AddChild(L("Round setup", 30, Colors.White, true));
        _setupCourse = L("", 22, Accent, true);
        _setupCourse.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        head.AddChild(_setupCourse);
        v.AddChild(head);
        v.AddChild(HRule());

        var cols = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        cols.AddThemeConstantOverride("separation", 34);
        v.AddChild(cols);

        // Left: players.
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(640, 0) };
        left.AddThemeConstantOverride("separation", 10);
        cols.AddChild(left);
        var lh = new HBoxContainer();
        lh.AddThemeConstantOverride("separation", 10);
        var pc = Cap("Players", 13, Colors.White);
        pc.CustomMinimumSize = new Vector2(310, 0);
        lh.AddChild(pc);
        var tc = Cap("Tees", 12);
        tc.CustomMinimumSize = new Vector2(150, 0);
        lh.AddChild(tc);
        lh.AddChild(Cap("Handicap", 12));
        left.AddChild(lh);
        _setupPlayers = new VBoxContainer();
        _setupPlayers.AddThemeConstantOverride("separation", 8);
        left.AddChild(_setupPlayers);
        _setupAdd = SmallButton("+  Add player", () =>
        {
            if (_setupModel.Players.Count >= 4) return;
            var last = _setupModel.Players.LastOrDefault();
            _setupModel.Players.Add(new PlayerSetup { Name = $"Player {_setupModel.Players.Count + 1}", Tees = last?.Tees ?? "Back" });
            FillSetupPlayers();
        });
        _setupAdd.CustomMinimumSize = new Vector2(180, 40);
        _setupAdd.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        left.AddChild(_setupAdd);
        var note = L("Players take turns on one launch monitor: honours on the tee, then whoever is farthest from the hole. "
            + "Handicaps count in Stableford and match play.", 14, Muted);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        note.CustomMinimumSize = new Vector2(620, 0);
        left.AddChild(note);

        cols.AddChild(new VSeparator());

        // Right: format and options.
        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 12);
        cols.AddChild(right);
        right.AddChild(Cap("Format", 13, Colors.White));
        _setupFormat = Choice(Formats.All.Select(Formats.Name), 300);
        _setupFormat.ItemSelected += i => { _setupModel.Format = Formats.All[(int)i]; SetupChanged(); };
        right.AddChild(_setupFormat);
        _setupDesc = L("", 15, Muted);
        _setupDesc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _setupDesc.CustomMinimumSize = new Vector2(440, 64);
        right.AddChild(_setupDesc);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 10);
        right.AddChild(grid);
        void Row(string label, Control c) { var l = L(label, 17, Muted); l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter; grid.AddChild(l); grid.AddChild(c); }
        _setupHoles = Choice(new[] { "18 holes", "Front 9", "Back 9" }, 220);
        _setupHoles.ItemSelected += i => { _setupModel.Holes = (HoleRange)(int)i; SetupChanged(); };
        Row("Holes", _setupHoles);
        _setupMull = Choice(new[] { "None", "1 each", "2 each", "Unlimited" }, 220);
        _setupMull.ItemSelected += i => { _setupModel.Mulligans = MullValues[(int)i]; SetupChanged(); };
        Row("Mulligans", _setupMull);
        _setupGimme = Choice(new[] { "Off", "2 ft", "3 ft", "4 ft" }, 220);
        _setupGimme.ItemSelected += i => { _setupModel.GimmeFt = GimmeValues[(int)i]; SetupChanged(); };
        Row("Gimmes", _setupGimme);
        _setupTeams = Choice(new[] { "1+2 v 3+4", "All one team" }, 220);
        _setupTeams.ItemSelected += i => { _setupModel.Teams = i == 0 ? TeamMode.Split : TeamMode.One; SetupChanged(); };
        var teamsLabel = L("Teams", 17, Muted);
        teamsLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        grid.AddChild(teamsLabel);
        grid.AddChild(_setupTeams);
        _setupTeamsRow = _setupTeams;
        _setupTeamsNote = teamsLabel;
        var gimmeNote = L("A ball that stops inside the gimme is conceded: one more stroke and the hole is done. U takes a mulligan.", 14, Muted);
        gimmeNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        gimmeNote.CustomMinimumSize = new Vector2(440, 0);
        right.AddChild(gimmeNote);

        // Bottom: problems, back, start.
        var bottom = new HBoxContainer();
        bottom.AddThemeConstantOverride("separation", 14);
        v.AddChild(bottom);
        _setupError = L("", 16, new Color(1f, 0.55f, 0.45f));
        _setupError.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _setupError.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        bottom.AddChild(_setupError);
        var back = MenuButton("Back", CloseSetup);
        back.CustomMinimumSize = new Vector2(150, 52);
        back.Alignment = HorizontalAlignment.Center;
        bottom.AddChild(back);
        _setupStart = MenuButton("Tee off", () =>
        {
            if (_setupModel.Validate() != null) return;
            foreach (var p in _setupModel.Players) p.Name = p.Name.Trim().Length > 0 ? p.Name.Trim() : "Player";
            SetupStart?.Invoke(_setupCourseId, Clone(_setupModel)!);
        });
        _setupStart.CustomMinimumSize = new Vector2(200, 52);
        _setupStart.Alignment = HorizontalAlignment.Center;
        _setupStart.AddThemeColorOverride("font_color", Accent);
        bottom.AddChild(_setupStart);
        return dim;
    }

    private void FillSetupPlayers()
    {
        foreach (var c in _setupPlayers.GetChildren()) { _setupPlayers.RemoveChild(c); c.QueueFree(); }
        var tees = Enum.GetValues<TeeSet>();
        for (int i = 0; i < _setupModel.Players.Count; i++)
        {
            int idx = i;
            var p = _setupModel.Players[i];
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            row.AddChild(new ColorRect { Color = GameSession.PlayerColors[i % GameSession.PlayerColors.Length], CustomMinimumSize = new Vector2(6, 44) });
            var name = new LineEdit { Text = p.Name, MaxLength = 16, CustomMinimumSize = new Vector2(294, 44), PlaceholderText = $"Player {i + 1}", SelectAllOnFocus = true };
            StyleField(name);
            name.TextChanged += t => _setupModel.Players[idx].Name = t;
            row.AddChild(name);
            var tee = Choice(tees.Select(t => t.ToString()), 150);
            tee.Select(Math.Max(0, Array.IndexOf(tees.Select(t => t.ToString()).ToArray(), p.Tees)));
            tee.ItemSelected += s => _setupModel.Players[idx].Tees = tees[(int)s].ToString();
            row.AddChild(tee);
            var hcp = new SpinBox { MinValue = -10, MaxValue = 54, Step = 1, Value = p.Handicap, CustomMinimumSize = new Vector2(100, 44), SelectAllOnFocus = true };
            StyleField(hcp.GetLineEdit());
            hcp.ValueChanged += val => _setupModel.Players[idx].Handicap = (int)val;
            row.AddChild(hcp);
            var remove = SmallButton("Remove", () =>
            {
                if (_setupModel.Players.Count <= 1) return;
                _setupModel.Players.RemoveAt(idx);
                FillSetupPlayers();
            });
            remove.Disabled = _setupModel.Players.Count <= 1;
            remove.CustomMinimumSize = new Vector2(90, 40);
            row.AddChild(remove);
            _setupPlayers.AddChild(row);
        }
        _setupAdd.Disabled = _setupModel.Players.Count >= 4;
        SetupChanged();
    }

    private void SetupChanged()
    {
        var m = _setupModel;
        _setupDesc.Text = Formats.Describe(m.Format);
        bool teamsChoice = m.Format == GameFormat.BestBall && m.Players.Count == 4;
        _setupTeamsRow.Visible = teamsChoice;
        _setupTeamsNote.Visible = teamsChoice;
        if (teamsChoice && m.Teams == TeamMode.Auto) m.Teams = TeamMode.Split;
        string? err = m.Validate();
        _setupError.Text = err ?? "";
        _setupStart.Disabled = err != null;
    }
}
