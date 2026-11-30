using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Builds menu widgets at runtime in the scene's menu style (A44): #C0C0C0 buttons with black bold
/// text, placed by centre point in 1920x1080 mockup pixels from the panel's top-left corner.
/// TMP's default font (Asta Sans) applies.
/// </summary>
public static class MenuUi
{
    public static readonly Color ButtonColor = new Color32(0xC0, 0xC0, 0xC0, 0xFF);
    public static readonly Color AccentColor = new Color32(0x9C, 0xC3, 0xF0, 0xFF);
    public static readonly Color BackdropColor = new Color(0.93f, 0.93f, 0.93f, 0.86f);

    public static void PlaceTopLeft(RectTransform rt, float cx, float cy, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(cx, -cy);
    }

    public static void Stretch(RectTransform rt, float margin = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(-margin, -margin);
        rt.offsetMax = new Vector2(margin, margin);
    }

    public static RectTransform Rect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    /// <summary>A 1920x1080 panel centred on the canvas, like the scene's menu panels.</summary>
    public static RectTransform Panel(string name, Transform canvas)
    {
        RectTransform rt = Rect(name, canvas);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(1920f, 1080f);
        return rt;
    }

    /// <summary>A light full-screen backdrop (covers the screen at any aspect ratio).</summary>
    public static Image Backdrop(Transform panel)
    {
        RectTransform rt = Rect("Backdrop", panel);
        rt.SetAsFirstSibling();
        Stretch(rt, 4000f);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = BackdropColor;
        return image; // Raycast target on purpose: blocks clicks to whatever is behind.
    }

    public static TextMeshProUGUI Text(string name, Transform parent, string value, float size, bool bold,
        TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        RectTransform rt = Rect(name, parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.text = value;
        t.fontSize = size;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.color = Color.black;
        t.alignment = align;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        return t;
    }

    public static Button MakeButton(string name, Transform parent, string label, float cx, float cy, float w, float h,
        float fontSize = 52f)
    {
        RectTransform rt = Rect(name, parent);
        PlaceTopLeft(rt, cx, cy, w, h);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        TextMeshProUGUI text = Text("Label", rt, label, fontSize, true);
        Stretch(text.rectTransform);
        return button;
    }

    public static void SetLabel(Button button, string label)
    {
        var text = button.GetComponentInChildren<TMP_Text>();
        if (text != null) text.text = label;
    }

    /// <summary>
    /// A single-line text field: white box, black text, grey placeholder. Build it under an inactive
    /// parent (like the other runtime panels) so TMP_InputField enables with its parts in place.
    /// </summary>
    public static TMP_InputField MakeInput(string name, Transform parent, string placeholder, float cx, float cy,
        float w, float h, float fontSize = 40f)
    {
        RectTransform rt = Rect(name, parent);
        PlaceTopLeft(rt, cx, cy, w, h);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = Color.white;

        RectTransform area = Rect("TextArea", rt);
        Stretch(area);
        area.offsetMin = new Vector2(16f, 6f);
        area.offsetMax = new Vector2(-16f, -6f);
        area.gameObject.AddComponent<RectMask2D>();

        TextMeshProUGUI hint = Text("Placeholder", area, placeholder, fontSize, false, TextAlignmentOptions.MidlineLeft);
        hint.color = new Color(0f, 0f, 0f, 0.4f);
        hint.fontStyle = FontStyles.Italic;
        Stretch(hint.rectTransform);
        TextMeshProUGUI text = Text("Text", area, string.Empty, fontSize, false, TextAlignmentOptions.MidlineLeft);
        Stretch(text.rectTransform);

        var input = rt.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = image;
        input.textViewport = area;
        input.textComponent = text;
        input.placeholder = hint;
        input.lineType = TMP_InputField.LineType.SingleLine;
        PlayerText.Plain(input); // Every runtime field takes typed text (A68).
        input.pointSize = fontSize;
        return input;
    }

    /// <summary>A plain horizontal slider: grey track, blue fill, dark handle. No sprites needed.</summary>
    public static Slider MakeSlider(string name, Transform parent, float cx, float cy, float w, float h,
        float min, float max)
    {
        RectTransform rt = Rect(name, parent);
        PlaceTopLeft(rt, cx, cy, w, h);

        RectTransform track = Rect("Track", rt);
        track.anchorMin = new Vector2(0f, 0.35f);
        track.anchorMax = new Vector2(1f, 0.65f);
        track.offsetMin = track.offsetMax = Vector2.zero;
        track.gameObject.AddComponent<Image>().color = ButtonColor;

        RectTransform fillArea = Rect("FillArea", rt);
        fillArea.anchorMin = new Vector2(0f, 0.35f);
        fillArea.anchorMax = new Vector2(1f, 0.65f);
        fillArea.offsetMin = fillArea.offsetMax = Vector2.zero;
        RectTransform fill = Rect("Fill", fillArea);
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        var fillImage = fill.gameObject.AddComponent<Image>();
        fillImage.color = AccentColor;
        fillImage.raycastTarget = false;

        RectTransform handleArea = Rect("HandleArea", rt);
        handleArea.anchorMin = Vector2.zero;
        handleArea.anchorMax = Vector2.one;
        handleArea.offsetMin = new Vector2(h * 0.2f, 0f);
        handleArea.offsetMax = new Vector2(-h * 0.2f, 0f);
        RectTransform handle = Rect("Handle", handleArea);
        handle.sizeDelta = new Vector2(h * 0.4f, 0f);
        var handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = new Color(0.2f, 0.2f, 0.2f, 1f);

        var slider = rt.gameObject.AddComponent<Slider>();
        slider.fillRect = fill;
        slider.handleRect = handle;
        slider.targetGraphic = handleImage;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        return slider;
    }
}
