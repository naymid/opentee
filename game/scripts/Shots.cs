using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Godot;
using OpenTee.Input;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>One shot; <paramref name="Player"/> is who hit it in a multi-player round (empty when playing alone).</summary>
public sealed record ShotRecord(int Number, string Club, ShotData Data, ShotResult Result, DateTime Time, string Player = "");

public sealed record Club(string Code, string Name, double SpeedMph, double Vla, double Spin);

public static class Clubs
{
    /// <summary>GSPro club codes with PGA Tour average launch (TrackMan) for the shot simulator.</summary>
    public static readonly IReadOnlyList<Club> All = new[]
    {
        new Club("DR", "Driver", 167, 10.9, 2686),
        new Club("W3", "3 Wood", 158, 9.2, 3655),
        new Club("W5", "5 Wood", 152, 9.4, 4350),
        new Club("H4", "Hybrid", 146, 10.2, 4437),
        new Club("I4", "4 Iron", 137, 11.0, 4836),
        new Club("I5", "5 Iron", 132, 12.1, 5361),
        new Club("I6", "6 Iron", 127, 14.1, 6231),
        new Club("I7", "7 Iron", 120, 16.3, 7097),
        new Club("I8", "8 Iron", 115, 18.1, 7998),
        new Club("I9", "9 Iron", 109, 20.4, 8647),
        new Club("PW", "Pitching Wedge", 102, 24.2, 9304),
        new Club("GW", "Gap Wedge", 94, 27.5, 9700),
        new Club("SW", "Sand Wedge", 86, 30.5, 10000),
        new Club("LW", "Lob Wedge", 76, 33.0, 10200),
        new Club("PT", "Putter", 6, 2.0, 0),
    };

    public static Club Get(string code)
    {
        foreach (var c in All) if (c.Code == code) return c;
        return All[0];
    }
}

/// <summary>Appends every shot to shots.csv in the user data folder (the shot history and its export).</summary>
public static class ShotLog
{
    public static string FilePath => ProjectSettings.GlobalizePath("user://shots.csv");

    private const string Header = "time,source,device,club,ball_speed_mph,vla_deg,hla_deg,total_spin_rpm,spin_axis_deg,back_spin_rpm,side_spin_rpm,spin_measured,"
        + "club_speed_mph,club_path_deg,face_deg,attack_deg,dynamic_loft_deg,carry_yd,carry_side_yd,total_yd,total_side_yd,apex_ft,flight_time_s,descent_deg,rest_surface,device_carry_yd";

    public static void Append(ShotRecord r)
    {
        try
        {
            bool fresh = !File.Exists(FilePath);
            using var w = new StreamWriter(FilePath, append: true);
            if (fresh) w.WriteLine(Header);
            var d = r.Data; var s = r.Result;
            string N(double? v, string f = "0.0") => v.HasValue ? v.Value.ToString(f, CultureInfo.InvariantCulture) : "";
            const double mph = 0.44704, yd = 0.9144, ft = 0.3048;
            w.WriteLine(string.Join(",",
                r.Time.ToString("o", CultureInfo.InvariantCulture), d.Source, Csv(d.DeviceId), r.Club,
                N(d.BallSpeedMps / mph), N(d.VerticalLaunchDeg), N(d.HorizontalLaunchDeg), N(d.TotalSpinRpm, "0"), N(d.SpinAxisDeg),
                N(d.BackSpinRpm, "0"), N(d.SideSpinRpm, "0"), d.SpinMeasured?.ToString() ?? "",
                N(d.ClubSpeedMps / mph), N(d.ClubPathDeg), N(d.FaceToTargetDeg), N(d.AttackAngleDeg), N(d.DynamicLoftDeg),
                N(s.Carry / yd), N(s.CarrySide / yd), N(s.Total / yd), N(s.TotalSide / yd), N(s.Apex / ft, "0"), N(s.FlightTime, "0.00"),
                N(s.LandingAngleDeg), s.RestSurface, N(d.DeviceCarryM / yd)));
        }
        catch (Exception e)
        {
            GD.PushWarning($"Could not write shot history: {e.Message}");
        }
    }

    private static string Csv(string v) => v.Contains(',') || v.Contains('"') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
}
