using TMPro;

/// <summary>
/// Labels and fields that show text a player typed (nicknames, room names, chat) must show it literally
/// (D25 H2, A68): no TextMeshPro rich-text tags such as &lt;color&gt;, &lt;size&gt; or &lt;link&gt;, and no
/// backslash sequences such as \n turned into control characters. Applied where the text is set, so a
/// scene or prefab setting cannot turn it back on. Labels that mix in our own markup escape the player
/// text instead (<see cref="Escape"/>, A69).
/// </summary>
public static class PlayerText
{
    /// <summary>Makes a label show its text literally.</summary>
    public static void Plain(TMP_Text label)
    {
        if (label == null) return;
        if (label.richText) label.richText = false;
        if (label.parseCtrlCharacters) label.parseCtrlCharacters = false;
    }

    /// <summary>Makes an input field (its text component; not the placeholder) show its text literally.</summary>
    public static void Plain(TMP_InputField input)
    {
        if (input == null) return;
        input.richText = false;
        Plain(input.textComponent);
    }

    /// <summary>Sets player-supplied text on a label, literally.</summary>
    public static void Set(TMP_Text label, string text)
    {
        if (label == null) return;
        Plain(label);
        label.text = text ?? string.Empty;
    }

    /// <summary>
    /// For labels with our own rich text: breaks every '&lt;' in player text with a zero-width space, so no
    /// tag (including &lt;/noparse&gt;) can form. The label must also have parseCtrlCharacters off.
    /// </summary>
    public static string Escape(string text) => (text ?? string.Empty).Replace("<", "<​");
}
