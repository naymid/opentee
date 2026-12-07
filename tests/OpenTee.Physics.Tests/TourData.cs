namespace OpenTee.Physics.Tests;

/// <summary>
/// TrackMan tour averages (ball speed mph, launch °, spin rpm, max height yd, land angle °, carry yd).
/// Rows marked Verified were confirmed against a TrackMan sheet (hankhaney.com/app/uploads/2019/01/ball_data.pdf)
/// or a TrackMan support PDF; the rest are the widely circulated version of the same table.
/// </summary>
public sealed record TourShot(string Tour, string Club, double BallSpeedMph, double LaunchDeg, double SpinRpm,
    double HeightYd, double LandAngleDeg, double CarryYd, bool Verified);

public static class TourData
{
    public static readonly TourShot[] All =
    {
        new("PGA", "Driver", 167, 10.9, 2686, 32, 38, 275, true),
        new("PGA", "3W",     158,  9.2, 3655, 30, 43, 243, false),
        new("PGA", "5W",     152,  9.4, 4350, 31, 47, 230, false),
        new("PGA", "Hybrid", 146, 10.2, 4437, 29, 47, 225, false),
        new("PGA", "3i",     142, 10.4, 4630, 27, 46, 212, false),
        new("PGA", "4i",     137, 11.0, 4836, 28, 48, 203, false),
        new("PGA", "5i",     132, 12.1, 5361, 31, 49, 194, false),
        new("PGA", "6i",     127, 14.1, 6231, 30, 50, 183, true),
        new("PGA", "7i",     120, 16.3, 7097, 32, 50, 172, true),
        new("PGA", "8i",     115, 18.1, 7998, 31, 50, 160, false),
        new("PGA", "9i",     109, 20.4, 8647, 30, 51, 148, false),
        new("PGA", "PW",     102, 24.2, 9304, 29, 52, 136, false),

        new("LPGA", "Driver", 140, 13.2, 2611, 25, 37, 218, true),
        new("LPGA", "3W",     132, 11.2, 2704, 23, 39, 195, false),
        new("LPGA", "5W",     128, 12.1, 4501, 26, 43, 185, false),
        new("LPGA", "7W",     123, 12.7, 4693, 25, 46, 174, false),
        new("LPGA", "4i",     116, 14.3, 4801, 24, 43, 169, false),
        new("LPGA", "5i",     112, 14.8, 5081, 23, 45, 161, false),
        new("LPGA", "6i",     109, 17.1, 5943, 25, 46, 152, false),
        new("LPGA", "7i",     104, 19.0, 6699, 26, 47, 141, false),
        new("LPGA", "8i",     100, 20.8, 7494, 25, 47, 130, false),
        new("LPGA", "9i",      93, 23.9, 7589, 25, 47, 119, false),
        new("LPGA", "PW",      86, 25.6, 8403, 23, 48, 107, false),
    };
}
