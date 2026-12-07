using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace OpenTee.Game;

/// <summary>Main menu (shown over the live range at launch, and on Esc): range, course picker, settings, quit.</summary>
public partial class Hud
{
    public event Action? MenuRange;
    public event Action<string, TeeSet, int>? MenuPlay;
    public event Action? MenuQuit;
    public event Action? MenuResume;

    private Control? _menu;
    private VBoxContainer _menuCourses = null!;
    private Button _menuResume = null!;
    private OptionButton _menuTees = null!;
    private SpinBox _menuHole = null!;
    private Label _menuTeeInfo = null!;
    private string? _menuSelected;
    private List<CourseInfo> _menuList = new();
    private readonly Dictionary<string, PanelContainer> _menuCards = new();

    public bool MenuOpen => _menu?.Visible == true;

    public void ShowMenu(bool canResume)
    {
        _menu ??= BuildMenu();
        _menuResume.Visible = canResume;
        _menu.Visible = true;
    }

    public void HideMenu() { if (_menu != null) _menu.Visible = false; }

    private Control BuildMenu()
    {
        var dim = new ColorRect { Color = new Color(0.02f, 0.05f, 0.04f, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(dim);

        var panel = Panel();
        Pin(panel, 0.5f, 0.5f, Vector2.Zero, Control.GrowDirection.Both, Control.GrowDirection.Both);
        panel.CustomMinimumSize = new Vector2(1040, 600);
        dim.AddChild(panel);
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 28);
        panel.AddChild(h);

        // Left: brand and the main choices.
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(270, 0) };
        left.AddThemeConstantOverride("separation", 12);
        h.AddChild(left);
        var brand = new HBoxContainer();
        brand.AddThemeConstantOverride("separation", 0);
        brand.AddChild(L("Open", 46, Colors.White, true));
        brand.AddChild(L("Tee", 46, Accent, true));
        left.AddChild(brand);
        left.AddChild(L("Free, open-source golf simulator", 15, Muted));
        left.AddChild(new Control { CustomMinimumSize = new Vector2(0, 18) });
        _menuResume = MenuButton("Resume", () => MenuResume?.Invoke());
        left.AddChild(_menuResume);
        left.AddChild(MenuButton("Driving range", () => MenuRange?.Invoke()));
        left.AddChild(MenuButton("Settings", () => { HideMenu(); ToggleSettings(); }));
        left.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
        left.AddChild(MenuButton("Quit", () => MenuQuit?.Invoke()));
        left.AddChild(L("Course data © OpenStreetMap contributors (ODbL) · elevation and imagery: USGS", 11, new Color(1, 1, 1, 0.45f)));

        h.AddChild(new VSeparator());

        // Right: course picker.
        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 12);
        h.AddChild(right);
        right.AddChild(L("Play a course", 24, Colors.White, true));
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        right.AddChild(scroll);
        _menuCourses = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _menuCourses.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(_menuCourses);

        // Anyone can build a course from public survey data and share it; installing one is a drag and drop.
        var add = new HBoxContainer();
        add.AddThemeConstantOverride("separation", 10);
        right.AddChild(add);
        _menuAddInfo = L("Drop a course folder or .zip into your courses folder, then refresh.", 14, Muted);
        _menuAddInfo.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _menuAddInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        add.AddChild(_menuAddInfo);
        add.AddChild(SmallButton("Open courses folder", () => OS.ShellOpen(CourseLibrary.UserFolder)));
        add.AddChild(SmallButton("Refresh", FillCourseList));
        add.AddChild(SmallButton("Build your own", () => OS.ShellOpen("https://github.com/naymid/opentee/blob/main/docs/BUILD_A_COURSE.md")));

        var opts = new HBoxContainer();
        opts.AddThemeConstantOverride("separation", 14);
        right.AddChild(opts);
        opts.AddChild(L("Tees", 16, Muted));
        _menuTees = new OptionButton { FocusMode = Control.FocusModeEnum.None };
        foreach (var t in Enum.GetValues<TeeSet>()) _menuTees.AddItem(t.ToString());
        _menuTees.ItemSelected += _ => UpdateMenuTeeInfo();
        opts.AddChild(_menuTees);
        opts.AddChild(L("Start at hole", 16, Muted));
        _menuHole = new SpinBox { MinValue = 1, MaxValue = 18, Value = 1, Step = 1 };
        opts.AddChild(_menuHole);
        _menuTeeInfo = L("", 15, Muted);
        _menuTeeInfo.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        opts.AddChild(_menuTeeInfo);
        var play = MenuButton("Tee off", () =>
        {
            if (_menuSelected != null) MenuPlay?.Invoke(_menuSelected, (TeeSet)_menuTees.Selected, (int)_menuHole.Value);
        });
        play.CustomMinimumSize = new Vector2(180, 52);
        play.AddThemeColorOverride("font_color", Accent);
        opts.AddChild(play);

        FillCourseList();
        _menu = dim;
        return dim;
    }

    private Label _menuAddInfo = null!;

    /// <summary>(Re)scans the shipped, community and installed courses and lists them in groups.</summary>
    private void FillCourseList()
    {
        foreach (var child in _menuCourses.GetChildren()) child.QueueFree();
        _menuCards.Clear();
        _menuList = CourseLibrary.List();
        CourseSource? group = null;
        foreach (var c in _menuList)
        {
            if (c.Source != group)
            {
                group = c.Source;
                _menuCourses.AddChild(Cap(c.Source switch
                {
                    CourseSource.BuiltIn => "OpenTee courses",
                    CourseSource.Community => "Community courses",
                    _ => "Your courses",
                }, 12, Muted));
            }
            _menuCourses.AddChild(CourseCard(c));
        }
        if (_menuList.Count == 0) _menuCourses.AddChild(L("No courses found.", 16, Muted));
        int installed = _menuList.Count(c => c.Source == CourseSource.Installed);
        _menuAddInfo.Text = CourseLibrary.Problems.Count > 0
            ? $"Couldn't load: {string.Join("; ", CourseLibrary.Problems.Take(2))}"
            : installed > 0
                ? $"{installed} installed from your courses folder. Drop in more as folders or .zip files."
                : "Drop a course folder or .zip into your courses folder, then refresh.";
        _menuAddInfo.AddThemeColorOverride("font_color", CourseLibrary.Problems.Count > 0 ? new Color(1f, 0.55f, 0.45f) : Muted);
        string? keep = _menuSelected != null && _menuList.Any(c => c.Id == _menuSelected) ? _menuSelected : _menuList.FirstOrDefault()?.Id;
        if (keep != null) SelectCourse(keep);
    }

    private Button SmallButton(string text, Action onPress)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 36) };
        b.AddThemeFontSizeOverride("font_size", 14);
        b.Pressed += onPress;
        return b;
    }

    private Button MenuButton(string text, Action onPress)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(0, 52) };
        b.AddThemeFontSizeOverride("font_size", 20);
        b.AddThemeFontOverride("font", _bold);
        b.Pressed += onPress;
        return b;
    }

    private Control CourseCard(CourseInfo c)
    {
        var card = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        _menuCards[c.Id] = card;
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 16);
        card.AddChild(h);
        var tex = CourseLibrary.LoadTexture(c, "preview.png", mipmaps: false);
        if (tex != null)
            h.AddChild(new TextureRect { Texture = tex, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, CustomMinimumSize = new Vector2(150, 112) });
        var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        v.AddThemeConstantOverride("separation", 2);
        h.AddChild(v);
        v.AddChild(L(c.Name, 22, Colors.White, true));
        if (!string.IsNullOrEmpty(c.Subtitle)) v.AddChild(L(c.Subtitle, 15, Muted));
        if (!string.IsNullOrEmpty(c.Author)) v.AddChild(L($"Built by {c.Author}", 14, Accent));
        int yards = c.Holes.Sum(x => x.Tee(TeeSet.Back).Yards);
        v.AddChild(L($"{c.Holes.Count} holes · Par {c.Par} · {yards:N0} yd from the back", 15, Muted));
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mb)
            {
                SelectCourse(c.Id);
                if (mb.DoubleClick) MenuPlay?.Invoke(c.Id, (TeeSet)_menuTees.Selected, (int)_menuHole.Value);
            }
        };
        return card;
    }

    private void SelectCourse(string id)
    {
        _menuSelected = id;
        foreach (var (cid, card) in _menuCards)
        {
            bool on = cid == id;
            card.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = on ? new Color(1, 1, 1, 0.09f) : new Color(1, 1, 1, 0.035f),
                BorderColor = on ? Accent : new Color(0, 0, 0, 0),
                BorderWidthLeft = 4,
                CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2,
                ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 10, ContentMarginBottom = 10,
            });
        }
        var c = _menuList.FirstOrDefault(x => x.Id == id);
        if (c != null) _menuHole.MaxValue = Math.Max(1, c.Holes.Count);
        UpdateMenuTeeInfo();
    }

    private void UpdateMenuTeeInfo()
    {
        var c = _menuList.FirstOrDefault(x => x.Id == _menuSelected);
        if (c == null) { _menuTeeInfo.Text = ""; return; }
        var set = (TeeSet)_menuTees.Selected;
        int yards = c.Holes.Sum(x => x.Tee(set).Yards);
        _menuTeeInfo.Text = Units.Imperial ? $"{yards:N0} yd" : $"{yards * 0.9144:N0} m";
    }
}
