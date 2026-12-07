using OpenTee.Rules;
using Xunit;

namespace OpenTee.Modes.Tests;

public class PracticeTests
{
    [Fact]
    public void ClosestToPin_ScoresDistanceFromTheFlag_AndKeepsTheClosest()
    {
        var s = new PracticeSession(PracticeKind.ClosestToPin, balls: 3, targetForward: 100, targetRight: 10, targetLabel: "100");
        var a = s.Record(0, 0, 103, 14, carry: 95)!;   // 3 long, 4 right of the flag: 5 m
        Assert.Equal(5, a.Score, 6);
        // Against the line from the tee to the flag: a bit long and right of it.
        Assert.Equal(5, System.Math.Sqrt(a.Long * a.Long + a.Side * a.Side), 6);
        Assert.True(a.Long > 0 && a.Side > 0);
        var straight = new PracticeSession(PracticeKind.ClosestToPin, 1, 100, 0).Record(0, 0, 97, -2, 90)!;
        Assert.Equal(-3, straight.Long, 6);
        Assert.Equal(-2, straight.Side, 6);
        Assert.Equal("3 short, 2 left", PracticeSession.FromFlag(straight, m => $"{m:0}"));
        s.Record(0, 0, 100, 11, carry: 98);              // 1 m
        s.Record(0, 0, 80, 10, carry: 78);               // 20 m short
        Assert.True(s.Done);
        Assert.Equal(2, s.Best!.Ball);
        Assert.Equal(1, s.Best.Score, 6);
        Assert.Equal((5 + 1 + 20) / 3.0, s.Average!.Value, 6);
        Assert.Null(s.Record(0, 0, 100, 10, 100));       // no 4th ball
        Assert.Equal(3, s.Attempts.Count);
    }

    [Fact]
    public void LongDrive_CountsOnlyBallsInTheGrid()
    {
        var s = new PracticeSession(PracticeKind.LongDrive, balls: 3);
        var a1 = s.Record(0, 0, 250, 10, carry: 230)!;   // in the grid
        var a2 = s.Record(0, 0, 300, 40, carry: 280)!;   // longest, but 40 m right: out
        var a3 = s.Record(0, 0, 260, -24, carry: 240)!;  // just inside on the left
        Assert.True(a1.Counts);
        Assert.False(a2.Counts);
        Assert.True(a3.Counts);
        Assert.Equal(System.Math.Sqrt(260 * 260 + 24 * 24), s.Best!.Score, 6);
        Assert.Equal(3, s.Best.Ball);
        Assert.Equal(2, s.Counting);
        Assert.Equal(-24, a3.Offline, 6);
    }

    [Fact]
    public void LongDrive_NoBallInTheGrid_HasNoBest()
    {
        var s = new PracticeSession(PracticeKind.LongDrive, balls: 1);
        s.Record(0, 0, 280, -60, 250);
        Assert.Null(s.Best);
        Assert.Null(s.Average);
        Assert.Contains("no ball counted", s.ToText(m => $"{m:0}"));
    }

    [Theory]
    [InlineData("ctp", PracticeKind.ClosestToPin)]
    [InlineData("closest-to-pin", PracticeKind.ClosestToPin)]
    [InlineData("longdrive", PracticeKind.LongDrive)]
    [InlineData("LD", PracticeKind.LongDrive)]
    public void Parse(string s, PracticeKind k)
    {
        Assert.True(PracticeSession.TryParse(s, out var got));
        Assert.Equal(k, got);
    }
}
