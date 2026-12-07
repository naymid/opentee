using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Physics;
using OpenTee.Rules;

namespace OpenTee.Game;

/// <summary>One golfer in the round: their tees, handicap, colour, ball and mulligans.</summary>
public sealed class SessionPlayer
{
    public int Index { get; init; }
    public string Name { get; init; } = "";
    public TeeSet Tees { get; init; }
    public int Handicap { get; init; }
    public int Team { get; init; }
    public Color Color { get; init; }
    /// <summary>This player's own ball and card (in a scramble every player shares the team round instead).</summary>
    public CourseRound Round { get; init; } = null!;
    public int MulligansLeft { get; set; }
    public int MulligansUsed { get; set; }
    public bool HasMulligan => MulligansLeft != 0;
}

/// <summary>A scramble shot: one player's try from the team's spot, kept until the team picks a ball.</summary>
public sealed record ScrambleTry(int Player, StrokeOutcome Outcome, CourseRound.Snapshot After, double Cost);

/// <summary>
/// A round for 1-4 players on one launch monitor: who is up, everyone's ball, honours and the order of play,
/// the scramble's shared ball, mulligans and the format's scorecard (<see cref="Scorecard"/>).
/// </summary>
public sealed class GameSession
{
    public static readonly Color[] PlayerColors =
    {
        new(1.0f, 0.77f, 0.18f),   // gold
        new(0.36f, 0.68f, 1.0f),   // blue
        new(0.98f, 0.4f, 0.36f),   // red
        new(0.42f, 0.86f, 0.5f),   // green
    };

    public RoundSetup Setup { get; }
    public CourseInfo Info { get; }
    public IReadOnlyList<SessionPlayer> Players { get; }
    public IReadOnlyList<int> HoleOrder { get; }
    public Scorecard Card { get; }
    public bool IsScramble => Setup.Format == GameFormat.Scramble;
    /// <summary>One player, stroke play: the HUD stays exactly as it was before multiplayer.</summary>
    public bool Classic => Setup.IsClassicSolo;
    public CourseRound? TeamRound { get; }

    public int Active { get; set; }
    public List<int> TeeOrder { get; private set; }
    public SessionPlayer ActivePlayer => Players[Active];
    public CourseRound ActiveRound => TeamRound ?? Players[Active].Round;
    public int HoleIndex => ActiveRound.HoleIndex;

    // Scramble: everyone's try at the current team stroke.
    public List<ScrambleTry> Tries { get; } = new();
    public CourseRound.Snapshot TryStart { get; private set; }
    public bool Picking { get; set; }
    public int PickIndex { get; set; }

    public GameSession(CourseInfo info, CourseGround ground, RoundSetup setup, int startHole)
    {
        Setup = setup;
        Info = info;
        if (setup.Players.Count == 0) setup.Players.Add(new PlayerSetup { Name = "Player" });
        HoleOrder = RoundSetup.HoleOrder(setup.Holes, info.Holes.Count, startHole);
        int seed = DateTime.Now.DayOfYear; // one pin sheet for everyone
        var teams = setup.TeamOf();
        var players = new List<SessionPlayer>();
        for (int i = 0; i < setup.Players.Count; i++)
        {
            var ps = setup.Players[i];
            var tees = Enum.TryParse<TeeSet>(ps.Tees, true, out var t) ? t : TeeSet.Back;
            var round = new CourseRound(info, ground, tees, HoleOrder[0] + 1, seed, HoleOrder) { GimmeM = setup.GimmeMetres };
            players.Add(new SessionPlayer
            {
                Index = i, Name = ps.Name, Tees = tees, Handicap = ps.Handicap, Team = teams[i],
                Color = PlayerColors[i % PlayerColors.Length], Round = round, MulligansLeft = setup.Mulligans,
            });
        }
        Players = players;
        if (IsScramble)
            TeamRound = new CourseRound(info, ground, players[0].Tees, HoleOrder[0] + 1, seed, HoleOrder) { GimmeM = setup.GimmeMetres };

        var si = Handicaps.StrokeIndexes(info.Holes.Select(h => h.Handicap).ToList());
        var defs = HoleOrder.Select(i => new HoleDef(info.Holes[i].Number, info.Holes[i].Par, si[i])).ToList();
        Card = new Scorecard(setup.Format, defs, players.Select(p => new Competitor(p.Name, p.Handicap, p.Team)).ToList());
        TeeOrder = Enumerable.Range(0, players.Count).ToList();
        StartHoleState();
    }

    /// <summary>Position of the current hole in <see cref="HoleOrder"/> (the scorecard's column).</summary>
    public int CardIndex(int holeIndex) { for (int i = 0; i < HoleOrder.Count; i++) if (HoleOrder[i] == holeIndex) return i; return -1; }

    public int CardHole => CardIndex(HoleIndex);

    /// <summary>Moves everyone to a new hole and sets the order on the tee from the hole just played.</summary>
    public void BeginHole(int holeIndex)
    {
        int last = CardHole;
        if (last >= 0 && Card.Complete(last))
            TeeOrder = TurnOrder.Honours(TeeOrder, Players.Select(p => Card.Gross(p.Index, last)).ToList());
        foreach (var p in Players) p.Round.StartHole(holeIndex);
        TeamRound?.StartHole(holeIndex);
        StartHoleState();
    }

    private void StartHoleState()
    {
        Tries.Clear();
        Picking = false;
        Active = TeeOrder[0];
        if (TeamRound != null) TryStart = TeamRound.Save();
    }

    public bool HoleOver => TeamRound?.HoleDone ?? Players.All(p => p.Round.HoleDone);

    /// <summary>Whoever plays next on this hole (honours on the tee, then farthest out), or −1.</summary>
    public int NextToPlay()
    {
        var balls = Players.Select(p => new BallState(p.Round.HoleDone, p.Round.OnTee, p.Round.DistanceToPin)).ToList();
        return TurnOrder.Next(balls, TeeOrder);
    }

    /// <summary>Copies the finished hole onto the scorecard (in a scramble, the team score for everyone).</summary>
    public void RecordHole()
    {
        int h = CardHole;
        if (h < 0) return;
        foreach (var p in Players)
            Card.Set(p.Index, h, TeamRound != null ? TeamRound.Scores[HoleIndex] : p.Round.Scores[HoleIndex]);
    }

    public void ClearHoleScore(int player)
    {
        int h = CardHole;
        if (h >= 0) Card.Set(player, h, null);
    }

    public int NextHole() => ActiveRound.NextHole();

    // ---------------------------------------------------------------- scramble

    /// <summary>Records a scramble try (the team round has just resolved it) and puts the team ball back.</summary>
    public void AddTry(int player, StrokeOutcome outcome)
    {
        var team = TeamRound!;
        var after = team.Save();
        Tries.Add(new ScrambleTry(player, outcome, after, Cost(team, after)));
        team.Restore(TryStart);
    }

    /// <summary>
    /// How good a try is for the team, in strokes: the team's strokes after it, plus (if not holed) one more
    /// for the next shot, a little for distance and a little for a bad lie.
    /// </summary>
    private static double Cost(CourseRound team, CourseRound.Snapshot s)
    {
        if (s.HoleDone) return s.Strokes;
        double dx = s.Ball.X - team.Pin.X, dz = s.Ball.Z - team.Pin.Z;
        double dist = Math.Sqrt(dx * dx + dz * dz);
        var lie = s.OnTee ? Surface.Tee : team.Ground.SurfaceAt(s.Ball.X, s.Ball.Z);
        double liePenalty = lie switch
        {
            Surface.Green or Surface.Tee or Surface.Fairway => 0,
            Surface.Fringe or Surface.FirstCut => 0.02,
            Surface.Rough => 0.1,
            Surface.DeepRough => 0.25,
            Surface.Bunker or Surface.Trees => 0.3,
            _ => 0.1,
        };
        return s.Strokes + 1 + dist / 300 + liePenalty;
    }

    /// <summary>The next player to try this team stroke, or −1 when everyone has (or a try was holed).</summary>
    public int NextTry()
    {
        if (Tries.Any(t => t.Outcome.Kind == OutcomeKind.Holed)) return -1;
        foreach (int p in TeeOrder)
            if (Tries.All(t => t.Player != p)) return p;
        return -1;
    }

    public int BestTry()
    {
        int best = 0;
        for (int i = 1; i < Tries.Count; i++) if (Tries[i].Cost < Tries[best].Cost) best = i;
        return best;
    }

    /// <summary>Plays the team on from the chosen try.</summary>
    public ScrambleTry ApplyPick()
    {
        var t = Tries[PickIndex];
        TeamRound!.Restore(t.After);
        Tries.Clear();
        Picking = false;
        TryStart = TeamRound.Save();
        Active = TeeOrder[0];
        return t;
    }

    // ---------------------------------------------------------------- text

    public string Title => $"{Info.Name} · {Formats.Name(Setup.Format)} · {Formats.HolesName(Setup.Holes)}";

    public string ScoreText() => Card.ToText(Title + $" · players: {string.Join(", ", Players.Select(p => $"{p.Name} ({p.Tees}{(p.Handicap != 0 ? $", hcp {p.Handicap}" : "")})"))}");
}
