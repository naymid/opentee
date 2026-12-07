using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace OpenTee.Rules;

/// <summary>A hole as the scoring sees it: number on the card, par and stroke index (1 = hardest).</summary>
public sealed record HoleDef(int Number, int Par, int StrokeIndex);

/// <summary>A player in the scoring: name, course handicap and side (team) index.</summary>
public sealed record Competitor(string Name, int Handicap = 0, int Team = 0);

public static class Handicaps
{
    /// <summary>
    /// Strokes received on a hole for an 18-hole course handicap: one on every hole whose stroke index is
    /// at most the handicap, two once it passes 18, and so on. A plus handicap gives strokes back on the
    /// easiest holes (highest stroke index) and returns a negative number.
    /// </summary>
    public static int StrokesOn(int handicap, int strokeIndex)
    {
        if (handicap >= 0) return handicap / 18 + (strokeIndex <= handicap % 18 ? 1 : 0);
        int plus = -handicap;
        return -(plus / 18 + (plus % 18 > 0 && strokeIndex > 18 - plus % 18 ? 1 : 0));
    }

    /// <summary>
    /// Stroke indexes for a course's holes: each hole's own when it has a valid unique one, otherwise the
    /// unused indexes in hole order (so a course without handicaps still allocates strokes sensibly).
    /// </summary>
    public static int[] StrokeIndexes(IReadOnlyList<int?> given)
    {
        int n = given.Count;
        var result = new int[n];
        var used = new HashSet<int>();
        for (int i = 0; i < n; i++)
            if (given[i] is int g && g >= 1 && g <= Math.Max(n, 18) && used.Add(g)) result[i] = g;
        int next = 1;
        for (int i = 0; i < n; i++)
        {
            if (result[i] != 0) continue;
            while (used.Contains(next)) next++;
            result[i] = next;
            used.Add(next);
        }
        return result;
    }

    /// <summary>Stableford points: two for a net par, one more per stroke better, one less per stroke worse, never below zero.</summary>
    public static int StablefordPoints(int gross, int par, int strokesReceived) => Math.Max(0, 2 + par - (gross - strokesReceived));
}

public enum RowKind { Gross, Points, Skins, Match, Team }

/// <summary>A scorecard row the format adds: one cell per hole (in <see cref="Scorecard.Holes"/> order) and a total.</summary>
public sealed record ResultRow(RowKind Kind, string Label, int Side, string[] Cells, string Total);

/// <summary>A place in the final standings (ties share a place).</summary>
public sealed record Standing(int Side, string Name, string Value, int Place);

public sealed class RoundResult
{
    public GameFormat Format { get; init; }
    public List<ResultRow> Rows { get; } = new();
    public List<Standing> Standings { get; } = new();
    /// <summary>One line for the HUD: "Ann 2 UP thru 7", "Bob leads with 14 pts thru 6".</summary>
    public string Status { get; set; } = "";
    /// <summary>The result in a few words once the round (or match) is over: "Ann wins 3 & 2", "Tie at 76".</summary>
    public string Headline { get; set; } = "";
    /// <summary>Winning side's name, or null for a tie or while undecided.</summary>
    public string? Winner { get; set; }
    /// <summary>True once every hole is played, or the match is decided early.</summary>
    public bool Final { get; set; }
    public int HolesComplete { get; set; }
    /// <summary>Per side, the short value for a leaderboard: "+2", "14 pts", "2 UP", "3 skins".</summary>
    public Dictionary<int, string> SideValue { get; } = new();
}

/// <summary>
/// Gross scores per player per hole and the rules of each format, with no engine dependency.
/// Holes are kept in playing order; a hole counts for a format once every player has a score on it.
/// </summary>
public sealed class Scorecard
{
    public GameFormat Format { get; }
    public IReadOnlyList<HoleDef> Holes { get; }
    public IReadOnlyList<Competitor> Players { get; }
    private readonly int?[][] _gross;

    public Scorecard(GameFormat format, IReadOnlyList<HoleDef> holes, IReadOnlyList<Competitor> players)
    {
        if (players.Count == 0) throw new ArgumentException("No players", nameof(players));
        Format = format;
        Holes = holes;
        Players = players;
        _gross = players.Select(_ => new int?[holes.Count]).ToArray();
    }

    public int? Gross(int player, int hole) => _gross[player][hole];

    public void Set(int player, int hole, int? strokes) => _gross[player][hole] = strokes;

    public bool Complete(int hole) => _gross.All(g => g[hole].HasValue);

    public int HolesComplete => Enumerable.Range(0, Holes.Count).Count(Complete);

    public bool AllComplete => HolesComplete == Holes.Count;

    /// <summary>Distinct sides in order of first appearance.</summary>
    public IReadOnlyList<int> Sides => Players.Select(p => p.Team).Distinct().ToList();

    public IEnumerable<int> Members(int side) => Enumerable.Range(0, Players.Count).Where(i => Players[i].Team == side);

    public string SideName(int side)
    {
        var names = Members(side).Select(i => Players[i].Name).ToList();
        return names.Count switch
        {
            0 => $"Side {side + 1}",
            1 => names[0],
            2 => $"{names[0]} & {names[1]}",
            _ => string.Join(", ", names.Take(names.Count - 1)) + " & " + names[^1],
        };
    }

    public static string Short(string name)
    {
        var s = name.Trim();
        return (s.Length <= 3 ? s : s[..3]).ToUpperInvariant();
    }

    public string SideShort(int side)
    {
        var m = Members(side).ToList();
        return m.Count == 1 ? Short(Players[m[0]].Name) : string.Concat(m.Select(i => Players[i].Name.Trim().Length > 0 ? char.ToUpperInvariant(Players[i].Name.Trim()[0]) : '?'));
    }

    public static string ToPar(int d) => d == 0 ? "E" : d > 0 ? $"+{d}" : $"{d}";

    /// <summary>Strokes a player receives on a hole in this format (0 where handicaps don't count).</summary>
    public int StrokesReceived(int player, int hole)
    {
        if (!Formats.UsesHandicap(Format)) return 0;
        int hcp = Players[player].Handicap;
        // Match play: everyone plays off the lowest handicap in the match.
        if (Format == GameFormat.Match) hcp -= Players.Min(p => p.Handicap);
        return Handicaps.StrokesOn(hcp, Holes[hole].StrokeIndex);
    }

    public int? Net(int player, int hole) => Gross(player, hole) is int g ? g - StrokesReceived(player, hole) : null;

    // ---------------------------------------------------------------- evaluation

    public RoundResult Evaluate()
    {
        var r = new RoundResult { Format = Format, HolesComplete = HolesComplete };
        if (Format != GameFormat.Scramble)
        {
            for (int p = 0; p < Players.Count; p++)
            {
                var cells = Enumerable.Range(0, Holes.Count).Select(h => Gross(p, h)?.ToString() ?? "").ToArray();
                int tot = Enumerable.Range(0, Holes.Count).Sum(h => Gross(p, h) ?? 0);
                r.Rows.Add(new ResultRow(RowKind.Gross, Players[p].Name, Players[p].Team, cells, tot > 0 ? $"{tot}" : ""));
            }
        }
        switch (Format)
        {
            case GameFormat.Stroke: EvaluateStroke(r); break;
            case GameFormat.Stableford: EvaluateStableford(r); break;
            case GameFormat.Skins: EvaluateSkins(r); break;
            case GameFormat.Match: EvaluateMatch(r); break;
            case GameFormat.Scramble:
            case GameFormat.BestBall: EvaluateTeams(r); break;
        }
        return r;
    }

    private string Thru => HolesComplete == Holes.Count ? "" : $" thru {HolesComplete}";

    /// <summary>Places for values where lower is better (ties share a place).</summary>
    private static List<(int key, int place)> Rank(IEnumerable<(int key, double value)> items, bool lowerIsBetter)
    {
        var sorted = (lowerIsBetter ? items.OrderBy(i => i.value) : items.OrderByDescending(i => i.value)).ToList();
        var o = new List<(int, int)>();
        for (int i = 0; i < sorted.Count; i++)
        {
            int place = i > 0 && sorted[i].value == sorted[i - 1].value ? o[i - 1].Item2 : i + 1;
            o.Add((sorted[i].key, place));
        }
        return o;
    }

    private void Conclude(RoundResult r, List<(int key, int place)> ranked, Func<int, string> name, Func<int, string> value, string leaderVerb)
    {
        foreach (var (k, place) in ranked) r.Standings.Add(new Standing(k, name(k), value(k), place));
        r.Final = AllComplete;
        var leaders = ranked.Where(x => x.place == 1).Select(x => x.key).ToList();
        if (HolesComplete == 0)
        {
            r.Status = "First hole to play";
            return;
        }
        if (ranked.Count == 1)
        {
            r.Status = $"{name(leaders[0])}: {value(leaders[0])}{Thru}";
            if (r.Final) { r.Winner = name(leaders[0]); r.Headline = $"{name(leaders[0])}: {value(leaders[0])}"; }
            return;
        }
        if (leaders.Count == 1)
        {
            // A pair takes the plural verb: "Ann & Bob lead at 8".
            string verb = name(leaders[0]).Contains(" & ") && leaderVerb.StartsWith("leads ") ? "lead" + leaderVerb[5..] : leaderVerb;
            r.Status = $"{name(leaders[0])} {verb} {value(leaders[0])}{Thru}";
            if (r.Final) { r.Winner = name(leaders[0]); r.Headline = $"{name(leaders[0])} {(verb == leaderVerb ? "wins" : "win")} with {value(leaders[0])}"; }
        }
        else
        {
            // "and" between sides, since a side's own name may already join its players with "&" (Ann & Bob and Cy & Dee).
            string who = string.Join(", ", leaders.Take(leaders.Count - 1).Select(name)) + " and " + name(leaders[^1]);
            r.Status = $"{who} tied at {value(leaders[0])}{Thru}";
            if (r.Final) r.Headline = $"Tie: {who} at {value(leaders[0])}";
        }
    }

    private void EvaluateStroke(RoundResult r)
    {
        var done = Enumerable.Range(0, Holes.Count).Where(Complete).ToList();
        int Total(int p) => done.Sum(h => Gross(p, h)!.Value);
        int ToParOf(int p) => done.Sum(h => Gross(p, h)!.Value - Holes[h].Par);
        string Value(int p) => done.Count == 0 ? "E" : $"{Total(p)} ({ToPar(ToParOf(p))})";
        var ranked = Rank(Enumerable.Range(0, Players.Count).Select(p => (p, (double)ToParOf(p))), lowerIsBetter: true);
        for (int p = 0; p < Players.Count; p++) r.SideValue[p] = done.Count == 0 ? "E" : ToPar(ToParOf(p));
        Conclude(r, ranked, p => Players[p].Name, Value, "leads at");
    }

    private void EvaluateStableford(RoundResult r)
    {
        var pts = new int[Players.Count];
        for (int p = 0; p < Players.Count; p++)
        {
            var cells = new string[Holes.Count];
            for (int h = 0; h < Holes.Count; h++)
            {
                if (Gross(p, h) is not int g) { cells[h] = ""; continue; }
                int pt = Handicaps.StablefordPoints(g, Holes[h].Par, StrokesReceived(p, h));
                cells[h] = $"{pt}";
                pts[p] += pt;
            }
            r.Rows.Add(new ResultRow(RowKind.Points, $"{Players[p].Name} pts", Players[p].Team, cells, $"{pts[p]}"));
            r.SideValue[p] = $"{pts[p]} pts";
        }
        // Standings count holes everyone has finished, so a player mid-hole isn't ranked on a partial round.
        var done = Enumerable.Range(0, Holes.Count).Where(Complete).ToList();
        int Done(int p) => done.Sum(h => Handicaps.StablefordPoints(Gross(p, h)!.Value, Holes[h].Par, StrokesReceived(p, h)));
        var ranked = Rank(Enumerable.Range(0, Players.Count).Select(p => (p, (double)Done(p))), lowerIsBetter: false);
        Conclude(r, ranked, p => Players[p].Name, p => $"{Done(p)} pts", "leads with");
    }

    private void EvaluateSkins(RoundResult r)
    {
        var won = new int[Players.Count];
        var cells = new string[Holes.Count];
        int pot = 0;
        for (int h = 0; h < Holes.Count; h++)
        {
            if (!Complete(h)) { cells[h] = ""; continue; }
            pot++;
            int best = Enumerable.Range(0, Players.Count).Min(p => Gross(p, h)!.Value);
            var at = Enumerable.Range(0, Players.Count).Where(p => Gross(p, h) == best).ToList();
            if (at.Count == 1)
            {
                won[at[0]] += pot;
                cells[h] = pot > 1 ? $"{Short(Players[at[0]].Name)}×{pot}" : Short(Players[at[0]].Name);
                pot = 0;
            }
            else cells[h] = "→";
        }
        int carried = pot;
        r.Rows.Add(new ResultRow(RowKind.Skins, "Skins", -1, cells, carried > 0 ? $"{carried} left" : ""));
        for (int p = 0; p < Players.Count; p++) r.SideValue[p] = won[p] == 1 ? "1 skin" : $"{won[p]} skins";
        var ranked = Rank(Enumerable.Range(0, Players.Count).Select(p => (p, (double)won[p])), lowerIsBetter: false);
        Conclude(r, ranked, p => Players[p].Name, p => won[p] == 1 ? "1 skin" : $"{won[p]} skins", "leads with");
        if (HolesComplete > 0)
        {
            string tally = string.Join(" · ", ranked.Select(x => $"{Players[x.key].Name} {won[x.key]}"));
            r.Status = carried > 0 ? $"{tally} · {carried} carried{Thru}" : $"{tally}{Thru}";
        }
        if (r.Final && carried > 0) r.Headline += $" ({carried} skin{(carried == 1 ? "" : "s")} unclaimed)";
    }

    private void EvaluateMatch(RoundResult r)
    {
        var sides = Sides;
        if (sides.Count != 2)
        {
            r.Status = "Match play needs two sides";
            return;
        }
        int a = sides[0], b = sides[1];
        var cells = new string[Holes.Count];
        int up = 0, played = 0, total = Holes.Count;
        string? decided = null;
        for (int h = 0; h < Holes.Count; h++)
        {
            cells[h] = "";
            if (decided != null || !Complete(h)) continue;
            int sa = Members(a).Min(p => Net(p, h)!.Value), sb = Members(b).Min(p => Net(p, h)!.Value);
            played++;
            if (sa < sb) { up++; cells[h] = SideShort(a); }
            else if (sb < sa) { up--; cells[h] = SideShort(b); }
            else cells[h] = "½";
            int remaining = total - played;
            if (Math.Abs(up) > remaining)
                decided = remaining > 0 ? $"{Math.Abs(up)} & {remaining}" : $"{Math.Abs(up)} UP";
        }
        r.Rows.Add(new ResultRow(RowKind.Match, "Match", -1, cells, ""));
        string leader = up > 0 ? SideName(a) : SideName(b);
        int left = total - played;
        if (decided != null)
        {
            r.Final = true;
            r.Winner = leader;
            r.Headline = $"{leader} wins {decided}";
            r.Status = r.Headline;
        }
        else if (played == total)
        {
            r.Final = true;
            r.Headline = "Match halved";
            r.Status = "Match halved";
        }
        else if (played == 0) r.Status = "All square";
        else if (up == 0) r.Status = $"All square thru {played}";
        else r.Status = $"{leader} {Math.Abs(up)} UP thru {played}{(Math.Abs(up) == left ? " (dormie)" : "")}";

        string ValueFor(int side)
        {
            if (decided != null) return (side == a) == (up > 0) ? $"won {decided}" : "lost";
            if (up == 0) return "AS";
            return (side == a) == (up > 0) ? $"{Math.Abs(up)} UP" : $"{Math.Abs(up)} DN";
        }
        foreach (var s in sides)
            r.Standings.Add(new Standing(s, SideName(s), ValueFor(s), up == 0 ? 1 : ((s == a) == (up > 0) ? 1 : 2)));
        r.Standings.Sort((x, y) => x.Place.CompareTo(y.Place));
        for (int p = 0; p < Players.Count; p++) r.SideValue[p] = ValueFor(Players[p].Team);
    }

    /// <summary>Scramble and best ball: each side's score on a hole is its lowest gross (a scramble records the team score for everyone).</summary>
    private void EvaluateTeams(RoundResult r)
    {
        var sides = Sides;
        var done = Enumerable.Range(0, Holes.Count).Where(Complete).ToList();
        int? Team(int side, int h) => Complete(h) ? Members(side).Min(p => Gross(p, h)!.Value) : null;
        foreach (var s in sides)
        {
            var cells = Enumerable.Range(0, Holes.Count).Select(h => Team(s, h)?.ToString() ?? "").ToArray();
            int tot = done.Sum(h => Team(s, h)!.Value);
            string label = Format == GameFormat.Scramble ? "Team" : sides.Count == 1 ? "Best ball" : $"{SideName(s)}";
            r.Rows.Add(new ResultRow(RowKind.Team, label, s, cells, tot > 0 ? $"{tot}" : ""));
        }
        int ToParOf(int s) => done.Sum(h => Team(s, h)!.Value - Holes[h].Par);
        int Total(int s) => done.Sum(h => Team(s, h)!.Value);
        string Value(int s) => done.Count == 0 ? "E" : $"{Total(s)} ({ToPar(ToParOf(s))})";
        foreach (var s in sides) foreach (var p in Members(s)) r.SideValue[p] = done.Count == 0 ? "E" : ToPar(ToParOf(s));
        var ranked = Rank(sides.Select(s => (s, (double)ToParOf(s))), lowerIsBetter: true);
        Conclude(r, ranked, s => sides.Count == 1 ? $"Team ({SideName(s)})" : SideName(s), Value, "leads at");
    }

    // ---------------------------------------------------------------- text

    /// <summary>The card as plain text, for the console at the end of an --autoplay round.</summary>
    public string ToText(string title)
    {
        var res = Evaluate();
        var sb = new StringBuilder();
        sb.AppendLine(title);
        int labelW = Math.Max(10, res.Rows.Max(x => x.Label.Length) + 1);
        string Cell(string s) => s.PadLeft(Math.Max(4, s.Length + 1));
        var colW = Enumerable.Range(0, Holes.Count).Select(h => Math.Max(4, res.Rows.Max(x => x.Cells[h].Length) + 1)).ToArray();
        void Line(string label, IEnumerable<string> cells, string total)
        {
            sb.Append(label.PadRight(labelW));
            int i = 0;
            foreach (var c in cells) sb.Append(c.PadLeft(colW[i++]));
            sb.Append(Cell(total).PadLeft(6));
            sb.AppendLine();
        }
        Line("Hole", Holes.Select(h => $"{h.Number}"), "Tot");
        Line("Par", Holes.Select(h => $"{h.Par}"), $"{Holes.Sum(h => h.Par)}");
        if (Formats.UsesHandicap(Format) && Players.Any(p => p.Handicap != 0))
            Line("Index", Holes.Select(h => $"{h.StrokeIndex}"), "");
        foreach (var row in res.Rows) Line(row.Label, row.Cells, row.Total);
        sb.AppendLine($"Status: {res.Status}");
        foreach (var s in res.Standings) sb.AppendLine($"  {s.Place}. {s.Name}: {s.Value}");
        sb.Append($"Result: {(res.Final ? (res.Headline.Length > 0 ? res.Headline : res.Status) : $"not finished ({res.Status})")}");
        return sb.ToString();
    }
}
