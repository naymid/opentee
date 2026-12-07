using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenTee.Rules;

// Pure C#: no Godot here, so tests/OpenTee.Modes.Tests compiles this folder directly.

public enum GameFormat { Stroke, Match, Stableford, Skins, Scramble, BestBall }

public enum HoleRange { Eighteen, Front, Back }

/// <summary>How players are split into sides where a format allows a choice (best ball with four players).</summary>
public enum TeamMode { Auto, Split, One }

public static class Formats
{
    public static readonly GameFormat[] All = { GameFormat.Stroke, GameFormat.Match, GameFormat.Stableford, GameFormat.Skins, GameFormat.Scramble, GameFormat.BestBall };

    public static string Name(GameFormat f) => f switch
    {
        GameFormat.Stroke => "Stroke play",
        GameFormat.Match => "Match play",
        GameFormat.Stableford => "Stableford",
        GameFormat.Skins => "Skins",
        GameFormat.Scramble => "Scramble",
        GameFormat.BestBall => "Best ball",
        _ => f.ToString(),
    };

    public static string Describe(GameFormat f) => f switch
    {
        GameFormat.Stroke => "Every stroke counts. Lowest total wins.",
        GameFormat.Match => "Win holes, not strokes. 2 players, or 4 as 1+2 v 3+4 (best ball of each pair). Handicap strokes off the lowest.",
        GameFormat.Stableford => "Points per hole on your net score: bogey 1, par 2, birdie 3, eagle 4. Most points wins.",
        GameFormat.Skins => "Lowest score alone wins the hole's skin. Ties carry the skin to the next hole.",
        GameFormat.Scramble => "One team. Everyone hits, the team plays the best ball, everyone hits again from there.",
        GameFormat.BestBall => "Everyone plays their own ball; the team's lowest score on each hole counts. 4 players play 1+2 v 3+4.",
        _ => "",
    };

    public static string HolesName(HoleRange r) => r switch { HoleRange.Front => "Front 9", HoleRange.Back => "Back 9", _ => "18 holes" };

    public static bool TryParse(string s, out GameFormat f)
    {
        switch (s.Trim().ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(" ", ""))
        {
            case "stroke": case "strokeplay": case "gross": f = GameFormat.Stroke; return true;
            case "match": case "matchplay": f = GameFormat.Match; return true;
            case "stableford": f = GameFormat.Stableford; return true;
            case "skins": case "skin": f = GameFormat.Skins; return true;
            case "scramble": f = GameFormat.Scramble; return true;
            case "bestball": case "fourball": f = GameFormat.BestBall; return true;
            default: f = GameFormat.Stroke; return false;
        }
    }

    public static bool TryParseHoles(string s, out HoleRange r)
    {
        switch (s.Trim().ToLowerInvariant())
        {
            case "18": case "all": case "full": r = HoleRange.Eighteen; return true;
            case "front": case "front9": case "out": r = HoleRange.Front; return true;
            case "back": case "back9": case "in": r = HoleRange.Back; return true;
            default: r = HoleRange.Eighteen; return false;
        }
    }

    /// <summary>Why this many players can't play the format, or null when they can.</summary>
    public static string? Validate(GameFormat f, int players)
    {
        if (players < 1) return "Add a player.";
        if (players > 4) return "Up to 4 players.";
        return f switch
        {
            GameFormat.Match when players != 2 && players != 4 => "Match play needs 2 players, or 4 for 2 v 2.",
            GameFormat.Skins when players < 2 => "Skins needs at least 2 players.",
            GameFormat.Scramble when players < 2 => "A scramble needs 2 to 4 players.",
            GameFormat.BestBall when players < 2 => "Best ball needs at least 2 players.",
            _ => null,
        };
    }

    /// <summary>Side (team) of each player. Individual formats give everyone their own side.</summary>
    public static int[] Teams(GameFormat f, int players, TeamMode mode = TeamMode.Auto)
    {
        var t = new int[players];
        switch (f)
        {
            case GameFormat.Match:
                for (int i = 0; i < players; i++) t[i] = players == 4 ? i / 2 : i;
                break;
            case GameFormat.BestBall:
                bool split = mode == TeamMode.Split || (mode == TeamMode.Auto && players == 4);
                for (int i = 0; i < players; i++) t[i] = split ? (players == 4 ? i / 2 : i % 2) : 0;
                break;
            case GameFormat.Scramble:
                break; // one team
            default:
                for (int i = 0; i < players; i++) t[i] = i;
                break;
        }
        return t;
    }

    /// <summary>Do handicap strokes count in this format? (Stableford and match play; the others are gross.)</summary>
    public static bool UsesHandicap(GameFormat f) => f is GameFormat.Stableford or GameFormat.Match;
}

/// <summary>One player as entered on the setup screen or the command line.</summary>
public sealed class PlayerSetup
{
    public string Name { get; set; } = "Player";
    /// <summary>Tee set name: Back, Middle or Forward.</summary>
    public string Tees { get; set; } = "Back";
    /// <summary>Course (playing) handicap for 18 holes; negative for a plus handicap.</summary>
    public int Handicap { get; set; }
}

/// <summary>Everything chosen before a round: players, format, holes, mulligans and gimmes.</summary>
public sealed class RoundSetup
{
    public List<PlayerSetup> Players { get; set; } = new();
    public GameFormat Format { get; set; } = GameFormat.Stroke;
    public HoleRange Holes { get; set; } = HoleRange.Eighteen;
    /// <summary>Mulligans per player per round; −1 is unlimited.</summary>
    public int Mulligans { get; set; }
    /// <summary>Gimme range in feet: 0 off, 2, 3 or 4. −1 keeps the game's standard 0.9 m gimme.</summary>
    public int GimmeFt { get; set; } = -1;
    public TeamMode Teams { get; set; } = TeamMode.Auto;

    public const double StandardGimmeM = 0.9;

    public double GimmeMetres => GimmeFt < 0 ? StandardGimmeM : GimmeFt * 0.3048;

    public int[] TeamOf() => Formats.Teams(Format, Players.Count, Teams);

    public string? Validate() => Formats.Validate(Format, Players.Count);

    /// <summary>A plain solo stroke-play round: the game shows today's single-player HUD for it.</summary>
    public bool IsClassicSolo => Players.Count <= 1 && Format == GameFormat.Stroke;

    public static RoundSetup Solo(string tees, string name = "Player") => new() { Players = { new PlayerSetup { Name = name, Tees = tees } } };

    public static string MulligansName(int m) => m < 0 ? "Unlimited" : m == 0 ? "None" : $"{m}";

    public static string GimmeName(int ft) => ft < 0 ? "0.9 m" : ft == 0 ? "Off" : $"{ft} ft";

    /// <summary>
    /// Holes to play, in playing order (indices into the course's hole list). 18 holes start at
    /// <paramref name="startHole"/> (1-based) and wrap round; the nines always run in order.
    /// </summary>
    public static IReadOnlyList<int> HoleOrder(HoleRange range, int courseHoles, int startHole = 1)
    {
        if (courseHoles <= 0) return Array.Empty<int>();
        if (range == HoleRange.Front || (range == HoleRange.Back && courseHoles <= 9))
            return Enumerable.Range(0, Math.Min(9, courseHoles)).ToArray();
        if (range == HoleRange.Back)
            return Enumerable.Range(9, Math.Min(9, courseHoles - 9)).ToArray();
        int s = Math.Clamp(startHole - 1, 0, courseHoles - 1);
        return Enumerable.Range(0, courseHoles).Select(i => (s + i) % courseHoles).ToArray();
    }

    /// <summary>
    /// Reads the round flags from the command line: --players "Ann,Bob:forward:12,Cy::8" (name[:tees[:handicap]]),
    /// --format, --holes front|back|18, --mulligans N|unlimited, --gimme FT (0 = off), --handicaps "12,8,0",
    /// --teams 2v2|one. Returns null when none of them is given (a normal solo round).
    /// </summary>
    public static RoundSetup? FromArgs(IReadOnlyList<string> args, string defaultTees, out string? error)
    {
        error = null;
        string? Arg(string flag)
        {
            for (int i = 0; i + 1 < args.Count; i++) if (args[i] == flag) return args[i + 1];
            return null;
        }
        string? players = Arg("--players"), format = Arg("--format"), holes = Arg("--holes"),
            mull = Arg("--mulligans"), gimme = Arg("--gimme"), hcps = Arg("--handicaps"), teams = Arg("--teams");
        if (players == null && format == null && holes == null && mull == null && gimme == null && hcps == null && teams == null) return null;

        var s = new RoundSetup();
        foreach (var raw in (players ?? "Player").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split(':');
            var p = new PlayerSetup { Name = parts[0].Trim().Length > 0 ? parts[0].Trim() : $"Player {s.Players.Count + 1}", Tees = defaultTees };
            if (parts.Length > 1 && parts[1].Trim().Length > 0)
            {
                var t = NormalizeTees(parts[1]);
                if (t == null) error = $"Unknown tees '{parts[1]}' for {p.Name} (back, middle or forward)";
                else p.Tees = t;
            }
            if (parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h)) p.Handicap = h;
            s.Players.Add(p);
        }
        if (s.Players.Count > 4) { error = "Up to 4 players; extra players dropped"; s.Players.RemoveRange(4, s.Players.Count - 4); }
        if (hcps != null)
        {
            var hs = hcps.Split(',');
            for (int i = 0; i < hs.Length && i < s.Players.Count; i++)
                if (int.TryParse(hs[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h)) s.Players[i].Handicap = h;
        }
        if (format != null)
        {
            if (Formats.TryParse(format, out var f)) s.Format = f;
            else error = $"Unknown format '{format}' (stroke, match, stableford, skins, scramble, bestball)";
        }
        if (holes != null)
        {
            if (TryParseHoles(holes, out var r)) s.Holes = r;
            else error = $"Unknown --holes '{holes}' (front, back or 18)";
        }
        if (mull != null)
        {
            string m = mull.Trim().ToLowerInvariant();
            if (m is "unlimited" or "u" or "inf" or "-1") s.Mulligans = -1;
            else if (int.TryParse(m, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0) s.Mulligans = n;
            else error = $"Bad --mulligans '{mull}'";
        }
        if (gimme != null)
        {
            string g = gimme.Trim().ToLowerInvariant().Replace("ft", "");
            if (g is "off" or "none") s.GimmeFt = 0;
            else if (int.TryParse(g, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ft) && ft >= 0 && ft <= 10) s.GimmeFt = ft;
            else error = $"Bad --gimme '{gimme}' (0-4 feet)";
        }
        if (teams != null)
        {
            switch (teams.Trim().ToLowerInvariant())
            {
                case "2v2": case "split": s.Teams = TeamMode.Split; break;
                case "one": case "1": case "team": s.Teams = TeamMode.One; break;
                default: error = $"Bad --teams '{teams}' (2v2 or one)"; break;
            }
        }
        return s;
    }

    private static bool TryParseHoles(string s, out HoleRange r) => Formats.TryParseHoles(s, out r);

    public static string? NormalizeTees(string s) => s.Trim().ToLowerInvariant() switch
    {
        "back" or "b" or "black" => "Back",
        "middle" or "m" or "white" => "Middle",
        "forward" or "f" or "front" or "red" => "Forward",
        _ => null,
    };
}
