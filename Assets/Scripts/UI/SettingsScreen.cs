using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Settings panel (C7, A43): mouse sensitivity, master volume, fullscreen, resolution.
/// Every change applies at once; values are saved when the panel closes. Built at runtime by
/// <see cref="Create"/> (A44); opened from the main menu and from the in-game room overlay.
/// Back or Esc returns to the panel it was opened from.
/// </summary>
public class SettingsScreen : MonoBehaviour
{
    private MenuController menu;
    private Slider sensitivitySlider;
    private TMP_Text sensitivityValue;
    private Slider volumeSlider;
    private TMP_Text volumeValue;
    private Button fullscreenButton;
    private TMP_Text resolutionValue;
    private TMP_Text hintText;
    private List<Vector2Int> resolutions = new List<Vector2Int>();
    private int resolutionIndex = -1; // -1: the current size is not in the list.
    private bool refreshing;

    public static SettingsScreen Create(Transform canvas, MenuController menu)
    {
        RectTransform panel = MenuUi.Panel("SettingsMenu", canvas);
        panel.gameObject.SetActive(false);
        var screen = panel.gameObject.AddComponent<SettingsScreen>();
        screen.menu = menu;
        screen.Build(panel);
        return screen;
    }

    private const float LabelX = 560f, LabelW = 560f;
    private const float ControlX = 1140f, ControlW = 560f;
    private const float ValueX = 1560f, ValueW = 220f;

    private void Build(RectTransform panel)
    {
        MenuUi.Backdrop(panel);
        TextMeshProUGUI title = MenuUi.Text("Title", panel, "Settings", 80f, true);
        MenuUi.PlaceTopLeft(title.rectTransform, 960f, 170f, 900f, 120f);

        Label(panel, "SensitivityLabel", "Mouse sensitivity", 340f);
        sensitivitySlider = MenuUi.MakeSlider("SensitivitySlider", panel, ControlX, 340f, ControlW, 70f,
            GameSettings.MinSensitivity, GameSettings.MaxSensitivity);
        sensitivitySlider.onValueChanged.AddListener(v =>
        {
            if (refreshing) return;
            GameSettings.SetSensitivity(Mathf.Round(v * 20f) / 20f); // Steps of 0.05.
            Refresh();
        });
        sensitivityValue = Value(panel, "SensitivityValue", 340f);

        Label(panel, "VolumeLabel", "Master volume", 460f);
        volumeSlider = MenuUi.MakeSlider("VolumeSlider", panel, ControlX, 460f, ControlW, 70f, 0f, 100f);
        volumeSlider.wholeNumbers = true;
        volumeSlider.onValueChanged.AddListener(v =>
        {
            if (refreshing) return;
            GameSettings.SetMasterVolume(v / 100f);
            Refresh();
        });
        volumeValue = Value(panel, "VolumeValue", 460f);

        Label(panel, "FullscreenLabel", "Fullscreen", 580f);
        fullscreenButton = MenuUi.MakeButton("FullscreenButton", panel, "", ControlX, 580f, ControlW, 90f, 44f);
        fullscreenButton.onClick.AddListener(() =>
        {
            GameSettings.SetFullscreen(!GameSettings.Fullscreen);
            Refresh();
        });

        Label(panel, "ResolutionLabel", "Resolution", 700f);
        Button previous = MenuUi.MakeButton("ResolutionPrevious", panel, "<", ControlX - ControlW / 2f + 50f, 700f, 100f, 90f, 44f);
        Button next = MenuUi.MakeButton("ResolutionNext", panel, ">", ControlX + ControlW / 2f - 50f, 700f, 100f, 90f, 44f);
        previous.onClick.AddListener(() => StepResolution(-1));
        next.onClick.AddListener(() => StepResolution(1));
        resolutionValue = MenuUi.Text("ResolutionValue", panel, "", 44f, true);
        MenuUi.PlaceTopLeft(resolutionValue.rectTransform, ControlX, 700f, ControlW - 220f, 90f);

        hintText = MenuUi.Text("Hint", panel, "", 32f, false);
        MenuUi.PlaceTopLeft(hintText.rectTransform, 960f, 790f, 1400f, 60f);

        Button defaults = MenuUi.MakeButton("DefaultsButton", panel, "Defaults", 740f, 920f, 380f, 100f);
        defaults.onClick.AddListener(ResetDefaults);
        Button back = MenuUi.MakeButton("BackButton", panel, "Back", 1180f, 920f, 380f, 100f);
        back.onClick.AddListener(Close);
    }

    private static void Label(Transform panel, string name, string text, float cy)
    {
        TextMeshProUGUI label = MenuUi.Text(name, panel, text, 44f, true, TextAlignmentOptions.MidlineLeft);
        MenuUi.PlaceTopLeft(label.rectTransform, LabelX, cy, LabelW, 90f);
    }

    private static TMP_Text Value(Transform panel, string name, float cy)
    {
        TextMeshProUGUI value = MenuUi.Text(name, panel, "", 44f, false, TextAlignmentOptions.MidlineRight);
        MenuUi.PlaceTopLeft(value.rectTransform, ValueX, cy, ValueW, 90f);
        return value;
    }

    private void OnEnable()
    {
        resolutions = GameSettings.Resolutions();
        resolutionIndex = resolutions.IndexOf(new Vector2Int(Screen.width, Screen.height));
        Refresh();
    }

    private void OnDisable() => GameSettings.Save();

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && menu.EscHandledFrame != Time.frameCount)
        {
            menu.EscHandledFrame = Time.frameCount;
            Close();
        }
    }

    public void Close() => menu.CloseSettings();

    private void StepResolution(int step)
    {
        if (resolutions.Count == 0) return;
        if (resolutionIndex < 0) resolutionIndex = step > 0 ? 0 : resolutions.Count - 1;
        else resolutionIndex = Mathf.Clamp(resolutionIndex + step, 0, resolutions.Count - 1);
        GameSettings.SetResolution(resolutions[resolutionIndex]);
        Refresh();
    }

    private void ResetDefaults()
    {
        GameSettings.SetSensitivity(GameSettings.DefaultSensitivity);
        GameSettings.SetMasterVolume(GameSettings.DefaultVolume);
        Refresh(); // Display mode stays: it is the window, not a preference value.
    }

    private void Refresh()
    {
        refreshing = true;
        sensitivitySlider.value = GameSettings.Sensitivity;
        volumeSlider.value = Mathf.Round(GameSettings.MasterVolume * 100f);
        refreshing = false;

        sensitivityValue.text = $"{GameSettings.Sensitivity:0.00}x";
        volumeValue.text = $"{Mathf.RoundToInt(GameSettings.MasterVolume * 100f)}%";
        MenuUi.SetLabel(fullscreenButton, GameSettings.Fullscreen ? "On" : "Off");
        Vector2Int size = resolutionIndex >= 0 ? resolutions[resolutionIndex] : new Vector2Int(Screen.width, Screen.height);
        resolutionValue.text = $"{size.x} x {size.y}";
        hintText.text = Application.isEditor ? "Fullscreen and resolution apply in builds only." : string.Empty;
    }

    /// <summary>Agent test hook: current values as one line.</summary>
    public string Describe() =>
        $"sens={GameSettings.Sensitivity:0.00} look={GameSettings.LookDegreesPerPixel:0.000} vol={GameSettings.MasterVolume:0.00} " +
        $"listener={AudioListener.volume:0.00} fullscreen={GameSettings.Fullscreen} res={resolutionValue.text} options={resolutions.Count}";
}
