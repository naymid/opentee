using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace OpenTee.Game;

public enum QualityPreset { Low, Medium, High, Ultra }

/// <summary>Player settings, saved as JSON in the user data folder.</summary>
public sealed class GameSettings
{
    public QualityPreset Preset { get; set; } = QualityPreset.Medium;
    /// <summary>True once the first-launch benchmark has picked a preset.</summary>
    public bool PresetChosen { get; set; }
    /// <summary>3D render scale override (0 = preset default).</summary>
    public float RenderScale { get; set; }
    public bool ShowFps { get; set; }
    public bool Imperial { get; set; } = true;
    public bool RightHanded { get; set; } = true;
    public string Club { get; set; } = "DR";
    public bool E6Enabled { get; set; }
    public bool AllowNetwork { get; set; }
    /// <summary>Shot camera: Auto (tee view, then a cut to the landing), Tee, Follow (chases the ball) or Landing.</summary>
    public CameraMode Camera { get; set; } = CameraMode.Auto;
    /// <summary>Players and options of the last round started from the setup screen (null until one is); fills the screen next time.</summary>
    public OpenTee.Rules.RoundSetup? LastRound { get; set; }

    private static string FilePath => ProjectSettings.GlobalizePath("user://settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static GameSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<GameSettings>(File.ReadAllText(FilePath)) ?? new GameSettings();
        }
        catch (Exception e)
        {
            GD.PushWarning($"Settings file unreadable, using defaults: {e.Message}");
        }
        return new GameSettings();
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json)); }
        catch (Exception e) { GD.PushWarning($"Could not save settings: {e.Message}"); }
    }
}
