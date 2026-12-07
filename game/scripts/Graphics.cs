using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace OpenTee.Game;

/// <summary>What one quality preset turns on.</summary>
public sealed record PresetSpec(
    QualityPreset Preset,
    string Renderer,              // "gl_compatibility" or "forward_plus"
    float RenderScale,
    Viewport.Scaling3DModeEnum Scaling,
    Viewport.Msaa Msaa,
    Viewport.ScreenSpaceAAEnum ScreenAa,
    bool Taa,
    int ShadowAtlas,
    float ShadowDistance,
    DirectionalLight3D.ShadowMode ShadowSplits,
    bool Ssao, bool Ssil, bool Sdfgi, bool VolumetricFog, bool Glow,
    int GrassInstances, float TreeFraction, bool TreeShadows,
    Sky.RadianceSizeEnum Radiance);

/// <summary>
/// Applies the four quality presets. Low runs on the OpenGL compatibility renderer, the rest on Forward+;
/// switching between them needs a restart, which happens automatically.
/// </summary>
public static class Graphics
{
    public const string Compat = "gl_compatibility", ForwardPlus = "forward_plus";
    private const string OverridePath = "user://graphics_override.cfg";

    public static readonly IReadOnlyDictionary<QualityPreset, PresetSpec> Specs = new Dictionary<QualityPreset, PresetSpec>
    {
        [QualityPreset.Low] = new(QualityPreset.Low, Compat, 1.0f, Viewport.Scaling3DModeEnum.Bilinear, Viewport.Msaa.Disabled, Viewport.ScreenSpaceAAEnum.Fxaa, false,
            2048, 160, DirectionalLight3D.ShadowMode.Parallel2Splits, false, false, false, false, true, 0, 0.6f, false, Sky.RadianceSizeEnum.Size64),
        [QualityPreset.Medium] = new(QualityPreset.Medium, ForwardPlus, 0.77f, Viewport.Scaling3DModeEnum.Fsr, Viewport.Msaa.Disabled, Viewport.ScreenSpaceAAEnum.Fxaa, false,
            2048, 260, DirectionalLight3D.ShadowMode.Parallel4Splits, true, false, false, false, true, 0, 1f, true, Sky.RadianceSizeEnum.Size128),
        [QualityPreset.High] = new(QualityPreset.High, ForwardPlus, 0.67f, Viewport.Scaling3DModeEnum.Fsr2, Viewport.Msaa.Disabled, Viewport.ScreenSpaceAAEnum.Disabled, false,
            4096, 400, DirectionalLight3D.ShadowMode.Parallel4Splits, true, true, false, true, true, 30000, 1f, true, Sky.RadianceSizeEnum.Size256),
        [QualityPreset.Ultra] = new(QualityPreset.Ultra, ForwardPlus, 1.0f, Viewport.Scaling3DModeEnum.Bilinear, Viewport.Msaa.Msaa2X, Viewport.ScreenSpaceAAEnum.Disabled, true,
            4096, 600, DirectionalLight3D.ShadowMode.Parallel4Splits, true, true, false, true, true, 70000, 1f, true, Sky.RadianceSizeEnum.Size512),
    };

    /// <summary>True while a course is loaded: Low then renders at 85%, which keeps a Vega 8 above 60 fps there.</summary>
    public static bool OnCourse { get; set; }

    /// <summary>The preset's render scale before any user override.</summary>
    public static float DefaultScale(QualityPreset p) => p == QualityPreset.Low && OnCourse ? 0.85f : Specs[p].RenderScale;

    public static string CurrentRenderer
    {
        get
        {
            string m = RenderingServer.GetCurrentRenderingMethod();
            return string.IsNullOrEmpty(m) ? ForwardPlus : m;
        }
    }

    /// <summary>True when the preset needs a different renderer than the one running now.</summary>
    public static bool NeedsRestart(QualityPreset p) => Specs[p].Renderer != CurrentRenderer;

    /// <summary>Writes the renderer choice for the next launch and restarts the game with the same arguments.</summary>
    public static void RestartInto(SceneTree tree, QualityPreset p)
    {
        var cfg = new ConfigFile();
        cfg.SetValue("rendering", "renderer/rendering_method", Specs[p].Renderer);
        cfg.Save(OverridePath);
        var args = OS.GetCmdlineArgs().ToList();
        int i = args.IndexOf("--rendering-method");
        if (i >= 0) args.RemoveRange(i, Math.Min(2, args.Count - i));
        args.Insert(0, Specs[p].Renderer);
        args.Insert(0, "--rendering-method");
        var user = OS.GetCmdlineUserArgs();
        if (user.Length > 0) { args.Add("--"); args.AddRange(user); }
        OS.SetRestartOnExit(true, args.ToArray());
        tree.Quit();
    }

    /// <summary>Applies everything that can change without a restart.</summary>
    public static void Apply(QualityPreset p, Viewport vp, GolfWorld world, float renderScaleOverride = 0)
    {
        var s = Specs[p];
        bool compat = CurrentRenderer == Compat;
        vp.Scaling3DMode = compat ? Viewport.Scaling3DModeEnum.Bilinear : s.Scaling;
        vp.Scaling3DScale = renderScaleOverride > 0 ? renderScaleOverride : DefaultScale(p);
        vp.Msaa3D = s.Msaa;
        vp.ScreenSpaceAA = compat ? Viewport.ScreenSpaceAAEnum.Disabled : s.ScreenAa; // FXAA is Forward+ only
        vp.UseTaa = s.Taa && !compat;
        // Turf is seen at grazing angles; without strong anisotropic filtering it blurs into flat colour a few metres out.
        vp.AnisotropicFilteringLevel = p >= QualityPreset.Medium ? Viewport.AnisotropicFiltering.Anisotropy16X : Viewport.AnisotropicFiltering.Anisotropy4X;
        RenderingServer.DirectionalShadowAtlasSetSize(s.ShadowAtlas, true);

        world.Sun.DirectionalShadowMaxDistance = s.ShadowDistance;
        world.Sun.DirectionalShadowMode = s.ShadowSplits;
        world.Sun.ShadowBlur = p >= QualityPreset.High ? 1.5f : 1.0f;

        var env = world.WorldEnv.Environment;
        env.SsaoEnabled = s.Ssao && !compat;
        env.SsaoRadius = 1.2f;
        env.SsaoIntensity = 1.6f;
        env.SsilEnabled = s.Ssil && !compat;
        env.SdfgiEnabled = s.Sdfgi && !compat;
        env.SdfgiUseOcclusion = true;
        env.SdfgiCascades = 4;
        env.SdfgiMinCellSize = 0.4f;
        env.VolumetricFogEnabled = s.VolumetricFog && !compat;
        env.VolumetricFogDensity = 0.0003f;
        env.VolumetricFogLength = 500;
        env.VolumetricFogAlbedo = new Color(0.85f, 0.9f, 1f);
        env.GlowEnabled = s.Glow;
        env.Sky.RadianceSize = s.Radiance;

        world.ApplyDetail(s);
    }

    public static string AdapterSummary()
    {
        string name = RenderingServer.GetVideoAdapterName();
        string type = RenderingServer.GetVideoAdapterType().ToString();
        return $"{name} ({type}), {CurrentRenderer}";
    }
}
