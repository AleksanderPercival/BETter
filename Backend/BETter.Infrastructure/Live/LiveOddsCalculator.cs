namespace BETter.Infrastructure.Live;

/// <summary>
/// Dynamiczny kalkulator kursów 1X2 (typ decimal, WNF-01) reagujący na zmiany wyniku w meczach Live.
/// </summary>
public static class LiveOddsCalculator
{
    private const decimal TargetOverround = 1.06m; // ~6% marża operatora
    private const decimal MinOdds = 1.05m;
    private const decimal MaxOdds = 25.00m;

    public static (decimal HomeOdds, decimal DrawOdds, decimal AwayOdds) RecalculateAfterGoal(
        decimal currentHomeOdds,
        decimal currentDrawOdds,
        decimal currentAwayOdds,
        int newHomeScore,
        int newAwayScore,
        bool homeScored)
    {
        decimal p1 = 1.00m / Math.Max(MinOdds, currentHomeOdds);
        decimal pX = 1.00m / Math.Max(MinOdds, currentDrawOdds);
        decimal p2 = 1.00m / Math.Max(MinOdds, currentAwayOdds);

        if (homeScored)
        {
            p1 *= 1.55m;
            p2 *= 0.58m;
            pX = newHomeScore == newAwayScore ? pX * 1.25m : pX * 0.78m;
        }
        else
        {
            p2 *= 1.55m;
            p1 *= 0.58m;
            pX = newHomeScore == newAwayScore ? pX * 1.25m : pX * 0.78m;
        }

        var sum = p1 + pX + p2;
        if (sum <= 0m)
        {
            return (currentHomeOdds, currentDrawOdds, currentAwayOdds);
        }

        var norm1 = (p1 / sum) * TargetOverround;
        var normX = (pX / sum) * TargetOverround;
        var norm2 = (p2 / sum) * TargetOverround;

        return (
            ClampOdds(1.00m / norm1),
            ClampOdds(1.00m / normX),
            ClampOdds(1.00m / norm2));
    }

    private static decimal ClampOdds(decimal rawOdds)
    {
        var clamped = Math.Clamp(rawOdds, MinOdds, MaxOdds);
        return Math.Round(clamped, 2, MidpointRounding.AwayFromZero);
    }
}
