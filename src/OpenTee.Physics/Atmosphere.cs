using System;

namespace OpenTee.Physics;

/// <summary>
/// Weather and air at the course. Wind is measured at 10 m and scaled down near the ground.
/// </summary>
public sealed record Atmosphere
{
    /// <summary>Air temperature in degrees Celsius. TrackMan normalises to about 25 °C at sea level.</summary>
    public double TemperatureC { get; init; } = 25.0;

    /// <summary>Course elevation above sea level, metres.</summary>
    public double AltitudeM { get; init; } = 0.0;

    /// <summary>Relative humidity, 0–100.</summary>
    public double HumidityPercent { get; init; } = 50.0;

    /// <summary>Wind speed at 10 m height, m/s.</summary>
    public double WindSpeed { get; init; } = 0.0;

    /// <summary>
    /// Direction the wind blows TOWARD, degrees, measured like HLA: 0 = straight down the target line (helping),
    /// 90 = toward the golfer's right, 180 = into the golfer's face.
    /// </summary>
    public double WindDirectionDeg { get; init; } = 0.0;

    /// <summary>Aerodynamic roughness length of the course for the wind profile, metres.</summary>
    public double WindRoughnessM { get; init; } = 0.03;

    public static Atmosphere Standard => new();

    public double TemperatureK => TemperatureC + 273.15;

    /// <summary>Station pressure from altitude using the standard atmosphere, Pa.</summary>
    public double PressurePa => 101325.0 * Math.Pow(1.0 - 2.25577e-5 * AltitudeM, 5.25588);

    /// <summary>Moist air density, kg/m³.</summary>
    public double AirDensity
    {
        get
        {
            double tk = TemperatureK;
            double saturation = 610.78 * Math.Exp(17.27 * TemperatureC / (TemperatureC + 237.3));
            double vapour = Math.Clamp(HumidityPercent, 0, 100) / 100.0 * saturation;
            double dry = PressurePa - vapour;
            return dry / (287.058 * tk) + vapour / (461.495 * tk);
        }
    }

    /// <summary>Dynamic viscosity of air (Sutherland's law), Pa·s.</summary>
    public double DynamicViscosity
    {
        get
        {
            double tk = TemperatureK;
            return 1.458e-6 * Math.Pow(tk, 1.5) / (tk + 110.4);
        }
    }

    /// <summary>Wind velocity at a height above the ground (log wind profile), m/s, in the physics frame.</summary>
    public Vec3 WindAt(double heightAboveGround)
    {
        if (WindSpeed <= 0) return Vec3.Zero;
        double z0 = Math.Max(WindRoughnessM, 1e-4);
        double h = Math.Max(heightAboveGround, z0 * 1.01);
        double scale = Math.Log(h / z0) / Math.Log(10.0 / z0);
        scale = Math.Clamp(scale, 0.0, 1.6);
        double dir = WindDirectionDeg * Math.PI / 180.0;
        return new Vec3(Math.Cos(dir), 0, Math.Sin(dir)) * (WindSpeed * scale);
    }
}
