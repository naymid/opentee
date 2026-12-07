using System.Linq;
using OpenTee.Rules;
using Xunit;

namespace OpenTee.Modes.Tests;

public class HandicapTests
{
    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(10, 10, 1)]
    [InlineData(10, 11, 0)]
    [InlineData(18, 18, 1)]
    [InlineData(20, 2, 2)]
    [InlineData(20, 3, 1)]
    [InlineData(36, 18, 2)]
    [InlineData(-2, 17, -1)]
    [InlineData(-2, 18, -1)]
    [InlineData(-2, 16, 0)]
    public void Strokes_received_follow_the_stroke_index(int handicap, int strokeIndex, int expected) =>
        Assert.Equal(expected, Handicaps.StrokesOn(handicap, strokeIndex));

    [Fact]
    public void Handicap_strokes_over_18_holes_add_up_to_the_handicap()
    {
        foreach (int h in new[] { 0, 1, 9, 17, 18, 19, 27, 36, 40, -3 })
            Assert.Equal(h, Enumerable.Range(1, 18).Sum(si => Handicaps.StrokesOn(h, si)));
    }

    [Fact]
    public void Missing_or_duplicate_stroke_indexes_are_filled_with_unused_ones()
    {
        var si = Handicaps.StrokeIndexes(new int?[] { 5, null, 5, 1 });
        Assert.Equal(new[] { 5, 2, 3, 1 }, si);
    }

    [Theory]
    [InlineData(4, 4, 0, 2)]
    [InlineData(3, 4, 0, 3)]
    [InlineData(2, 4, 0, 4)]
    [InlineData(5, 4, 0, 1)]
    [InlineData(6, 4, 0, 0)]
    [InlineData(9, 4, 0, 0)]
    [InlineData(5, 4, 1, 2)]
    [InlineData(4, 3, 2, 3)]
    public void Stableford_points(int gross, int par, int received, int expected) =>
        Assert.Equal(expected, Handicaps.StablefordPoints(gross, par, received));
}

public class FormatTests
{
    // Par 4 (SI 1), par 3 (SI 18), par 5 (SI 9).
    private static readonly HoleDef[] Three = { new(1, 4, 1), new(2, 3, 18), new(3, 5, 9) };

    private static HoleDef[] Nine() => Enumerable.Range(1, 9).Select(i => new HoleDef(i, 4, i)).ToArray();

    private static Scorecard Card(GameFormat f, HoleDef[] holes, Competitor[] players, int[][] gross)
    {
        var c = new Scorecard(f, holes, players);
        for (int p = 0; p < gross.Length; p++)
            for (int h = 0; h < gross[p].Length; h++)
                c.Set(p, h, gross[p][h]);
        return c;
    }

    [Fact]
    public void Stroke_play_ranks_by_gross_total()
    {
        var c = Card(GameFormat.Stroke, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 1) },
            new[] { new[] { 4, 3, 6 }, new[] { 5, 3, 4 } });
        var r = c.Evaluate();
        Assert.True(r.Final);
        Assert.Equal("Bob", r.Winner); // 12 (E) beats 13 (+1)
        Assert.Equal("Bob wins with 12 (E)", r.Headline);
        Assert.Equal("13", r.Rows.First(x => x.Label == "Ann").Total);
        Assert.Equal(new[] { 1, 2 }, r.Standings.Select(s => s.Place));
    }

    [Fact]
    public void Stroke_play_tie_has_no_winner()
    {
        var c = Card(GameFormat.Stroke, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 1) },
            new[] { new[] { 4, 3, 6 }, new[] { 5, 3, 5 } });
        var r = c.Evaluate();
        Assert.Null(r.Winner);
        Assert.StartsWith("Tie: Ann and Bob", r.Headline);
        Assert.All(r.Standings, s => Assert.Equal(1, s.Place));
    }

    [Fact]
    public void Stroke_play_mid_round_counts_only_holes_everyone_finished()
    {
        var c = new Scorecard(GameFormat.Stroke, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 1) });
        c.Set(0, 0, 4); c.Set(1, 0, 5); c.Set(0, 1, 2); // Bob still on hole 2
        var r = c.Evaluate();
        Assert.False(r.Final);
        Assert.Equal("Ann leads at 4 (E) thru 1", r.Status);
    }

    [Fact]
    public void Stableford_uses_net_scores_and_hole_stroke_index()
    {
        // Ann (0): 4,3,6 → 2+2+1 = 5. Bob (9) gets a stroke on SI 1 and 9: net 4,4,4 → 2+1+3 = 6.
        var c = Card(GameFormat.Stableford, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 9, 1) },
            new[] { new[] { 4, 3, 6 }, new[] { 5, 4, 5 } });
        var r = c.Evaluate();
        Assert.Equal(new[] { "2", "2", "1" }, r.Rows.First(x => x.Label == "Ann pts").Cells);
        Assert.Equal(new[] { "2", "1", "3" }, r.Rows.First(x => x.Label == "Bob pts").Cells);
        Assert.Equal("Bob", r.Winner);
        Assert.Equal("Bob wins with 6 pts", r.Headline);
    }

    [Fact]
    public void Stroke_play_ignores_handicaps()
    {
        var c = Card(GameFormat.Stroke, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 18, 1) },
            new[] { new[] { 4, 3, 5 }, new[] { 5, 4, 6 } });
        Assert.Equal("Ann", c.Evaluate().Winner);
    }

    [Fact]
    public void Skins_carry_over_on_ties()
    {
        var holes = Enumerable.Range(1, 5).Select(i => new HoleDef(i, 4, i)).ToArray();
        // h1 A,B tie (carry) · h2 A alone (wins 2) · h3 all tie (carry) · h4 B alone (wins 2) · h5 tie (1 left over)
        var c = Card(GameFormat.Skins, holes, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 1), new Competitor("Cy", 0, 2) },
            new[] { new[] { 4, 3, 5, 4, 4 }, new[] { 4, 4, 5, 3, 4 }, new[] { 5, 4, 5, 5, 5 } });
        var r = c.Evaluate();
        var skins = r.Rows.First(x => x.Kind == RowKind.Skins);
        Assert.Equal(new[] { "→", "ANN×2", "→", "BOB×2", "→" }, skins.Cells);
        Assert.Equal("1 left", skins.Total);
        Assert.Equal("2 skins", r.SideValue[0]);
        Assert.Equal("2 skins", r.SideValue[1]);
        Assert.Equal("0 skins", r.SideValue[2]);
        Assert.Null(r.Winner);
        Assert.Contains("1 skin unclaimed", r.Headline);
    }

    [Fact]
    public void Skins_single_winner()
    {
        var c = Card(GameFormat.Skins, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 1) },
            new[] { new[] { 4, 3, 5 }, new[] { 4, 4, 5 } });
        var r = c.Evaluate();
        // h1 tie carries; h2 Ann wins 2; h3 tie: one skin left over.
        Assert.Equal("2 skins", r.SideValue[0]);
        Assert.Equal("Ann", r.Winner);
    }

    [Fact]
    public void Match_play_closes_out_early()
    {
        var c = new Scorecard(GameFormat.Match, Nine(), new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 1) });
        for (int h = 0; h < 3; h++) { c.Set(0, h, 4); c.Set(1, h, 5); }
        var r = c.Evaluate();
        Assert.Equal("Ann 3 UP thru 3", r.Status);
        Assert.False(r.Final);
        for (int h = 3; h < 5; h++) { c.Set(0, h, 4); c.Set(1, h, 5); }
        r = c.Evaluate();
        Assert.True(r.Final);
        Assert.Equal("Ann", r.Winner);
        Assert.Equal("Ann wins 5 & 4", r.Headline);
        // Holes after the match is decided don't change it.
        c.Set(0, 5, 7); c.Set(1, 5, 3);
        Assert.Equal("Ann wins 5 & 4", c.Evaluate().Headline);
    }

    [Fact]
    public void Match_play_dormie_then_halved()
    {
        var c = new Scorecard(GameFormat.Match, Nine(), new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 1) });
        for (int h = 0; h < 4; h++) { c.Set(0, h, 4); c.Set(1, h, 5); }
        c.Set(0, 4, 4); c.Set(1, 4, 4);
        Assert.Equal("Ann 4 UP thru 5 (dormie)", c.Evaluate().Status);
        for (int h = 5; h < 9; h++) { c.Set(0, h, 5); c.Set(1, h, 4); }
        var r = c.Evaluate();
        Assert.True(r.Final);
        Assert.Null(r.Winner);
        Assert.Equal("Match halved", r.Headline);
        Assert.Equal(new[] { "ANN", "ANN", "ANN", "ANN", "½", "BOB", "BOB", "BOB", "BOB" }, r.Rows.First(x => x.Kind == RowKind.Match).Cells);
    }

    [Fact]
    public void Match_play_won_on_the_last_hole_is_one_up()
    {
        var c = Card(GameFormat.Match, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 1) },
            new[] { new[] { 4, 3, 5 }, new[] { 4, 3, 6 } });
        var r = c.Evaluate();
        Assert.Equal("Ann wins 1 UP", r.Headline);
    }

    [Fact]
    public void Match_play_strokes_come_off_the_lowest_handicap()
    {
        // Bob (4) gets one stroke on SI 1-4 against Ann (0); both play 4 on hole 1 (SI 1): Bob wins it net.
        var c = new Scorecard(GameFormat.Match, Nine(), new[] { new Competitor("Ann", 10, 0), new Competitor("Bob", 14, 1) });
        c.Set(0, 0, 4); c.Set(1, 0, 4);
        c.Set(0, 4, 4); c.Set(1, 4, 4); // hole 5 is SI 5: no stroke, halved
        var r = c.Evaluate();
        Assert.Equal("BOB", r.Rows.First(x => x.Kind == RowKind.Match).Cells[0]);
        Assert.Equal("½", r.Rows.First(x => x.Kind == RowKind.Match).Cells[4]);
    }

    [Fact]
    public void Four_ball_match_counts_the_better_ball_of_each_pair()
    {
        var players = new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 0), new Competitor("Cy", 0, 1), new Competitor("Di", 0, 1) };
        Assert.Equal(new[] { 0, 0, 1, 1 }, Formats.Teams(GameFormat.Match, 4));
        // h1: Ann&Bob best 4, Cy&Di best 3 → Cy&Di. h2: 3 v 3 halved. h3: 4 v 5 → Ann&Bob.
        var c = Card(GameFormat.Match, Three, players,
            new[] { new[] { 6, 3, 4 }, new[] { 4, 5, 7 }, new[] { 3, 4, 6 }, new[] { 5, 3, 5 } });
        var r = c.Evaluate();
        Assert.Equal(new[] { "CD", "½", "AB" }, r.Rows.First(x => x.Kind == RowKind.Match).Cells);
        Assert.Equal("Match halved", r.Headline);
    }

    [Fact]
    public void Best_ball_two_v_two_takes_each_teams_low_score()
    {
        var players = new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 0), new Competitor("Cy", 0, 1), new Competitor("Di", 0, 1) };
        var c = Card(GameFormat.BestBall, Three, players,
            new[] { new[] { 5, 3, 6 }, new[] { 4, 4, 5 }, new[] { 4, 2, 6 }, new[] { 6, 4, 6 } });
        var r = c.Evaluate();
        // Ann&Bob 4,3,5 = 12 (E); Cy&Di 4,2,6 = 12 (E): tie.
        Assert.Equal("12", r.Rows.First(x => x.Kind == RowKind.Team && x.Side == 0).Total);
        Assert.Equal("12", r.Rows.First(x => x.Kind == RowKind.Team && x.Side == 1).Total);
        Assert.Null(r.Winner);
        Assert.Equal("Tie: Ann & Bob and Cy & Di at 12 (E)", r.Headline);
        c.Set(3, 2, 4);
        r = c.Evaluate();
        Assert.Equal("Cy & Di", r.Winner); // 4,2,4 = 10
        Assert.Equal("Cy & Di win with 10 (-2)", r.Headline);
        c.Set(3, 2, null);
        c.Set(2, 2, null);
        Assert.StartsWith("Cy & Di lead at 6", c.Evaluate().Status); // thru 2: 4,2 v 4,3
    }

    [Fact]
    public void Best_ball_one_team_counts_the_low_ball()
    {
        var teams = Formats.Teams(GameFormat.BestBall, 3);
        Assert.Equal(new[] { 0, 0, 0 }, teams);
        var c = Card(GameFormat.BestBall, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 0), new Competitor("Cy", 0, 0) },
            new[] { new[] { 5, 3, 6 }, new[] { 4, 4, 5 }, new[] { 6, 2, 7 } });
        var r = c.Evaluate();
        Assert.Equal(new[] { "4", "2", "5" }, r.Rows.First(x => x.Kind == RowKind.Team).Cells);
        Assert.Equal("Team (Ann, Bob & Cy): 11 (-1)", r.Headline);
    }

    [Fact]
    public void Scramble_records_one_team_score()
    {
        var c = Card(GameFormat.Scramble, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 0, 0) },
            new[] { new[] { 3, 3, 4 }, new[] { 3, 3, 4 } });
        var r = c.Evaluate();
        Assert.Single(r.Rows);
        Assert.Equal("10", r.Rows[0].Total);
        Assert.Equal("Team (Ann & Bob): 10 (-2)", r.Headline);
    }

    [Fact]
    public void Text_card_lists_every_row_and_the_result()
    {
        var c = Card(GameFormat.Stableford, Three, new[] { new Competitor("Ann", 0, 0), new Competitor("Bob", 9, 1) },
            new[] { new[] { 4, 3, 6 }, new[] { 5, 4, 5 } });
        var text = c.ToText("Test");
        Assert.Contains("Ann pts", text);
        Assert.Contains("Result: Bob wins with 6 pts", text);
    }

    [Theory]
    [InlineData(GameFormat.Match, 3, false)]
    [InlineData(GameFormat.Match, 2, true)]
    [InlineData(GameFormat.Match, 4, true)]
    [InlineData(GameFormat.Skins, 1, false)]
    [InlineData(GameFormat.Scramble, 1, false)]
    [InlineData(GameFormat.Stroke, 1, true)]
    [InlineData(GameFormat.Stableford, 5, false)]
    public void Player_counts_are_validated(GameFormat f, int players, bool ok) =>
        Assert.Equal(ok, Formats.Validate(f, players) == null);
}

public class TurnOrderTests
{
    [Fact]
    public void Honours_go_to_the_best_score_and_ties_keep_the_previous_order()
    {
        // Previous tee order: Cy, Ann, Bob, Di. Scores: Ann 5, Bob 4, Cy 5, Di 3.
        var order = TurnOrder.Honours(new[] { 2, 0, 1, 3 }, new int?[] { 5, 4, 5, 3 });
        Assert.Equal(new[] { 3, 1, 2, 0 }, order);
    }

    [Fact]
    public void Everyone_tees_off_before_anyone_plays_a_second_shot()
    {
        var balls = new[] { new BallState(false, false, 150), new BallState(false, true, 400), new BallState(false, true, 400) };
        Assert.Equal(2, TurnOrder.Next(balls, new[] { 0, 2, 1 }));
    }

    [Fact]
    public void Farthest_from_the_hole_plays_next()
    {
        var balls = new[] { new BallState(false, false, 120), new BallState(false, false, 180), new BallState(true, false, 0), new BallState(false, false, 180) };
        Assert.Equal(3, TurnOrder.Next(balls, new[] { 3, 0, 1, 2 })); // tie at 180: earlier in tee order
        Assert.Equal(1, TurnOrder.Next(balls, new[] { 0, 1, 2, 3 }));
    }

    [Fact]
    public void No_one_left_returns_minus_one()
    {
        var balls = new[] { new BallState(true, false, 0), new BallState(true, false, 0) };
        Assert.Equal(-1, TurnOrder.Next(balls, new[] { 0, 1 }));
    }
}

public class SetupTests
{
    [Fact]
    public void No_round_flags_means_a_normal_solo_round()
    {
        Assert.Null(RoundSetup.FromArgs(new[] { "--course", "jawgrass", "--hole", "17" }, "Back", out var err));
        Assert.Null(err);
    }

    [Fact]
    public void Command_line_round()
    {
        var s = RoundSetup.FromArgs(new[] { "--players", "Ann,Bob:forward:12,Cy::8", "--format", "stableford", "--holes", "back", "--mulligans", "unlimited", "--gimme", "3" }, "Middle", out var err)!;
        Assert.Null(err);
        Assert.Equal(new[] { "Ann", "Bob", "Cy" }, s.Players.Select(p => p.Name));
        Assert.Equal(new[] { "Middle", "Forward", "Middle" }, s.Players.Select(p => p.Tees));
        Assert.Equal(new[] { 0, 12, 8 }, s.Players.Select(p => p.Handicap));
        Assert.Equal(GameFormat.Stableford, s.Format);
        Assert.Equal(HoleRange.Back, s.Holes);
        Assert.Equal(-1, s.Mulligans);
        Assert.Equal(3 * 0.3048, s.GimmeMetres, 6);
    }

    [Fact]
    public void Gimme_off_and_default()
    {
        Assert.Equal(0, RoundSetup.FromArgs(new[] { "--gimme", "0" }, "Back", out _)!.GimmeMetres);
        Assert.Equal(RoundSetup.StandardGimmeM, new RoundSetup().GimmeMetres);
    }

    [Fact]
    public void Bad_values_report_an_error()
    {
        RoundSetup.FromArgs(new[] { "--format", "bingo" }, "Back", out var err);
        Assert.NotNull(err);
    }

    [Fact]
    public void Hole_orders()
    {
        Assert.Equal(Enumerable.Range(0, 9), RoundSetup.HoleOrder(HoleRange.Front, 18));
        Assert.Equal(Enumerable.Range(9, 9), RoundSetup.HoleOrder(HoleRange.Back, 18));
        Assert.Equal(new[] { 16, 17, 0, 1 }, RoundSetup.HoleOrder(HoleRange.Eighteen, 18, 17).Take(4));
        Assert.Equal(18, RoundSetup.HoleOrder(HoleRange.Eighteen, 18, 17).Count);
    }

    [Fact]
    public void Best_ball_teams()
    {
        Assert.Equal(new[] { 0, 0, 1, 1 }, Formats.Teams(GameFormat.BestBall, 4));
        Assert.Equal(new[] { 0, 0, 0, 0 }, Formats.Teams(GameFormat.BestBall, 4, TeamMode.One));
        Assert.Equal(new[] { 0, 1 }, Formats.Teams(GameFormat.BestBall, 2, TeamMode.Split));
    }
}
