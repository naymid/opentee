using System.Collections.Generic;
using System.Linq;

namespace OpenTee.Rules;

/// <summary>Where one player's ball is, as far as the order of play cares.</summary>
public readonly record struct BallState(bool Done, bool OnTee, double DistanceToHole);

/// <summary>Order of play: honours on the tee, then whoever is farthest from the hole.</summary>
public static class TurnOrder
{
    /// <summary>
    /// Order on the next tee: lowest score on the hole just played first. Players who tie keep the order
    /// they teed off in on that hole. Players with no score (null) go last, in their previous order.
    /// </summary>
    public static List<int> Honours(IReadOnlyList<int> previousOrder, IReadOnlyList<int?> lastHoleScores) =>
        previousOrder.OrderBy(p => lastHoleScores[p] ?? int.MaxValue).ToList(); // OrderBy is stable

    /// <summary>
    /// Who plays next: anyone still on the tee goes first, in tee order (so everyone tees off before second
    /// shots, and a ball out of bounds off the tee is replayed from it at once); after that the ball farthest
    /// from the hole, ties going to the earlier player in tee order. −1 when everyone has finished the hole.
    /// </summary>
    public static int Next(IReadOnlyList<BallState> balls, IReadOnlyList<int> teeOrder)
    {
        foreach (int p in teeOrder)
            if (!balls[p].Done && balls[p].OnTee) return p;
        int best = -1;
        foreach (int p in teeOrder)
        {
            if (balls[p].Done) continue;
            if (best < 0 || balls[p].DistanceToHole > balls[best].DistanceToHole + 1e-6) best = p;
        }
        return best;
    }
}
