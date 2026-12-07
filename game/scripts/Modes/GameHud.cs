using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Physics;
using OpenTee.Rules;

namespace OpenTee.Game;

/// <summary>Turns a <see cref="GameSession"/> into what the HUD shows: card rows, the leaderboard and the turn banner.</summary>
public static class GameHud
{
    private static readonly Color Accent = new(1.0f, 0.77f, 0.18f);
    private static readonly Color Muted = new(0.62f, 0.64f, 0.66f);

    private static Color ScoreColor(int strokes, int par) => (strokes - par) switch
    {
        <= -2 => new Color(1f, 0.82f, 0.2f),
        -1 => new Color(0.95f, 0.35f, 0.3f),
        0 => Colors.White,
        1 => new Color(0.55f, 0.75f, 1f),
        _ => new Color(0.4f, 0.55f, 0.95f),
    };

    private static string Dist(double m, bool imperial)
    {
        if (imperial) return m < 27.4 ? $"{m / 0.3048:0} ft" : $"{m / 0.9144:0} yd";
        return m < 30 ? $"{m:0.0} m" : $"{m:0} m";
    }

    public static void UpdateCard(Hud hud, GameSession g, bool summary)
    {
        var res = g.Card.Evaluate();
        int n = g.Info.Holes.Count;
        var order = g.HoleOrder;
        bool front = order.Any(i => i < 9), back = order.Any(i => i >= 9), both = front && back;
        var rows = new List<CardRow>();

        string[] Cells(Func<int, string> f) { var a = new string[n]; for (int i = 0; i < n; i++) a[i] = ""; for (int h = 0; h < order.Count; h++) a[order[h]] = f(h); return a; }
        string Sum(string[] cells, Func<int, bool> which)
        {
            int s = 0; bool any = false;
            for (int i = 0; i < n; i++) if (which(i) && int.TryParse(cells[i], out int v)) { s += v; any = true; }
            return any ? $"{s}" : "";
        }

        var hole = Cells(h => $"{g.Card.Holes[h].Number}");
        rows.Add(new CardRow("Hole", Muted, hole, "Out", "In", "Tot"));
        var par = Cells(h => $"{g.Card.Holes[h].Par}");
        rows.Add(new CardRow("Par", Muted, par, Sum(par, i => i < 9), Sum(par, i => i >= 9), Sum(par, _ => true)));
        if (Formats.UsesHandicap(g.Setup.Format) && g.Players.Any(p => p.Handicap != 0))
            rows.Add(new CardRow("Stroke index", Muted, Cells(h => $"{g.Card.Holes[h].StrokeIndex}"), "", "", ""));

        int grossRow = 0, pointsRow = 0;
        foreach (var row in res.Rows)
        {
            var cells = Cells(h => row.Cells[h]);
            switch (row.Kind)
            {
                case RowKind.Gross:
                {
                    var p = g.Players[grossRow++];
                    var colors = new Color[n];
                    for (int h = 0; h < order.Count; h++)
                        colors[order[h]] = g.Card.Gross(p.Index, h) is int s ? ScoreColor(s, g.Card.Holes[h].Par) : Colors.White;
                    string head = Formats.UsesHandicap(g.Setup.Format) && p.Handicap != 0 ? $"{p.Name} ({p.Handicap})" : p.Name;
                    rows.Add(new CardRow(head, p.Color, cells, Sum(cells, i => i < 9), Sum(cells, i => i >= 9), Sum(cells, _ => true), colors, Bold: true));
                    break;
                }
                case RowKind.Points:
                {
                    var p = g.Players[pointsRow++];
                    rows.Add(new CardRow($"{p.Name} pts", new Color(p.Color, 0.8f), cells, Sum(cells, i => i < 9), Sum(cells, i => i >= 9), Sum(cells, _ => true)));
                    break;
                }
                case RowKind.Team:
                {
                    var first = g.Players.First(p => p.Team == row.Side);
                    var colors = new Color[n];
                    for (int h = 0; h < order.Count; h++)
                        colors[order[h]] = int.TryParse(row.Cells[h], out int s) ? ScoreColor(s, g.Card.Holes[h].Par) : Colors.White;
                    rows.Add(new CardRow(row.Label, g.IsScramble ? Accent : first.Color, cells, Sum(cells, i => i < 9), Sum(cells, i => i >= 9), Sum(cells, _ => true), colors, Bold: true));
                    break;
                }
                default: // skins, match: the hole's winner
                    rows.Add(new CardRow(row.Label, Accent, cells, "", "", row.Total));
                    break;
            }
        }
        if (!both) rows = rows.Select(r => r with { Out = "", In = "" }).ToList();
        hud.SetScorecardRows(g.Title, res.Status, order, rows, g.HoleIndex);

        if (!summary) { hud.SetSummary(null, "", Array.Empty<(string, string, int, Color)>()); return; }
        string headline = res.Final ? (res.Headline.Length > 0 ? res.Headline : res.Status) : $"After {res.HolesComplete} hole{(res.HolesComplete == 1 ? "" : "s")}: {res.Status}";
        string detail = res.Final && res.Winner == null && res.Standings.Count > 1 ? "No outright winner." : "";
        // Team formats rank sides (team index); the others rank players (player index).
        bool bySide = g.Setup.Format is GameFormat.Match or GameFormat.BestBall or GameFormat.Scramble;
        var standings = res.Standings.Select(s =>
        {
            var member = g.Players.FirstOrDefault(p => bySide ? p.Team == s.Side : p.Index == s.Side);
            return (s.Name, s.Value, s.Place, member?.Color ?? Accent);
        }).ToList();
        string caption = !res.Final ? "Standings so far" : g.Setup.Format == GameFormat.Match ? "Match over" : "Round complete";
        hud.SetSummary(headline, detail, standings, caption);
    }

    public static void UpdateBoard(Hud hud, GameSession g, bool imperial)
    {
        var res = g.Card.Evaluate();
        var rows = new List<BoardRow>();
        foreach (var p in g.Players)
        {
            string now;
            if (g.IsScramble)
                now = g.Tries.Any(t => t.Player == p.Index) ? "Hit" : g.Picking ? "" : p.Index == g.Active ? "To hit" : "Waiting";
            else
            {
                var r = p.Round;
                now = r.HoleDone ? $"In with {r.Scores[r.HoleIndex]}"
                    : r.OnTee && r.Strokes == 0 ? "On the tee"
                    : $"{r.Strokes} played · {Dist(r.DistanceToPin, imperial)} out";
            }
            if (g.Setup.Mulligans != 0) now += p.MulligansLeft < 0 ? " · mulligans ∞" : $" · {p.MulligansLeft} mull.";
            string value = res.SideValue.TryGetValue(p.Index, out var v) ? v : "";
            rows.Add(new BoardRow(p.Color, p.Name, now, value, p.Index == g.Active && !g.Picking && !g.HoleOver));
        }
        string head = $"{Formats.Name(g.Setup.Format)} · {Formats.HolesName(g.Setup.Holes)}";
        string status = g.IsScramble ? $"Team: {res.SideValue.GetValueOrDefault(0, "E")} · shot {g.TeamRound!.Strokes + 1}" : res.Status;
        hud.SetBoard(head, status, rows);
    }

    /// <summary>Caption and detail line for the whose-turn banner.</summary>
    public static (string caption, string detail) TurnText(GameSession g, bool imperial, string club)
    {
        var r = g.ActiveRound;
        var p = g.ActivePlayer;
        string caption;
        if (g.IsScramble) caption = $"Team shot {r.Strokes + 1} · player {g.Tries.Count + 1} of {g.Players.Count}";
        else if (r.OnTee && r.Strokes == 0) caption = g.Card.HolesComplete > 0 && p.Index == g.TeeOrder[0] ? "On the tee · honour" : "On the tee";
        else caption = r.OnGreen ? "To putt" : "To play";
        string lie = r.OnTee ? "tee" : Look.Name(r.Lie).ToLowerInvariant();
        string detail = $"Hole {r.Hole.Number} · shot {r.Strokes + 1} · {Dist(r.DistanceToPin, imperial)} to the pin · {lie} · {Clubs.Get(club).Name}";
        if (g.Setup.Mulligans != 0)
            detail += p.MulligansLeft < 0 ? " · U mulligan" : p.MulligansLeft == 0 ? " · no mulligans" : $" · {p.MulligansLeft} mulligan{(p.MulligansLeft == 1 ? "" : "s")} (U)";
        return (caption, detail);
    }
}
