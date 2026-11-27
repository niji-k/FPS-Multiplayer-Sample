using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Local player settings (C7, A43): mouse sensitivity and master volume, saved in PlayerPrefs and
/// applied at startup; fullscreen and resolution go straight to <see cref="Screen"/>, which
/// remembers them itself in builds.
/// </summary>
public static class GameSettings
{
    public const float MinSensitivity = 0.1f;
    public const float MaxSensitivity = 3f;
    public const float DefaultSensitivity = 1f;
    public const float DefaultVolume = 1f;

    private const string SensitivityKey = "settings.mouseSensitivity";
    private const string VolumeKey = "settings.masterVolume";

    /// <summary>Multiplier on <see cref="Fps.Game.GameConstants.MouseSensitivity"/>.</summary>
    public static float Sensitivity { get; private set; } = DefaultSensitivity;

    /// <summary>0..1, applied to <see cref="AudioListener.volume"/>.</summary>
    public static float MasterVolume { get; private set; } = DefaultVolume;

    /// <summary>Mouse look in degrees per pixel of mouse movement.</summary>
    public static float LookDegreesPerPixel => Fps.Game.GameConstants.MouseSensitivity * Sensitivity;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Load()
    {
        Sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityKey, DefaultSensitivity), MinSensitivity, MaxSensitivity);
        MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, DefaultVolume));
        AudioListener.volume = MasterVolume;
    }

    public static void SetSensitivity(float value)
    {
        Sensitivity = Mathf.Clamp(value, MinSensitivity, MaxSensitivity);
        PlayerPrefs.SetFloat(SensitivityKey, Sensitivity);
    }

    public static void SetMasterVolume(float value)
    {
        MasterVolume = Mathf.Clamp01(value);
        AudioListener.volume = MasterVolume;
        PlayerPrefs.SetFloat(VolumeKey, MasterVolume);
    }

    public static void Save() => PlayerPrefs.Save();

    public static bool Fullscreen => Screen.fullScreenMode != FullScreenMode.Windowed;

    public static void SetFullscreen(bool on)
    {
        Screen.fullScreenMode = on ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
    }

    public static void SetResolution(Vector2Int size)
    {
        Screen.SetResolution(size.x, size.y, Screen.fullScreenMode);
    }

    /// <summary>The monitor's supported sizes, smallest first, without duplicate refresh rates.</summary>
    public static List<Vector2Int> Resolutions()
    {
        var sizes = new List<Vector2Int>();
        foreach (Resolution r in Screen.resolutions)
        {
            var size = new Vector2Int(r.width, r.height);
            if (!sizes.Contains(size)) sizes.Add(size);
        }
        sizes.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        return sizes;
    }
}
