using System.Collections.Generic;
using System.Text;
using Fps.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Room chat panel (task C5): scrolling message list, single-line input and Send button.
/// Enter sends. Input is limited to <see cref="ChatSession.MaxTextBytes"/> UTF-8 bytes.
/// The list follows new lines unless the user has scrolled up. Errors show as a short notice.
/// State lives in <see cref="ChatSession"/>; this only draws it.
/// </summary>
public class ChatView : MonoBehaviour
{
    [SerializeField] private ScrollRect scrollRect;
    [SerializeField] private RectTransform content;
    [SerializeField] private TMP_Text linePrefab;
    [SerializeField] private TMP_InputField input;
    [SerializeField] private Button sendButton;
    [SerializeField] private TMP_Text noticeText;
    [SerializeField] private TMP_Text counterText;
    [SerializeField] private float noticeSeconds = 4f;
    [SerializeField] private Color messageColor = Color.black;
    [SerializeField] private Color systemColor = new Color32(0x55, 0x55, 0x55, 0xFF);

    private readonly List<TMP_Text> lines = new List<TMP_Text>();
    private ChatSession chat;
    private float noticeUntil;
    private bool scrollToBottom;
    private bool refocus;

    private void Awake()
    {
        sendButton.onClick.AddListener(Send);
        input.onSubmit.AddListener(_ => Send());
        input.onValueChanged.AddListener(OnInputChanged);
        input.lineType = TMP_InputField.LineType.SingleLine;
        PlayerText.Plain(input); // A68
        // Chars are at most 4 UTF-8 bytes; the byte limit itself is enforced in OnInputChanged.
        input.characterLimit = ChatSession.MaxTextBytes;
        input.onFocusSelectAll = false;
        // Typed and pasted characters pass through here before they are drawn. Control characters
        // have no glyph (TMP warns) and the server turns them into spaces anyway (A4).
        input.onValidateInput = (_, __, c) => c < 0x20 || c == 0x7F ? ' ' : c;
    }

    private void OnEnable()
    {
        chat = ChatSession.Instance;
        input.text = string.Empty;
        ShowNotice(null);
        if (chat == null)
        {
            ShowNotice("No chat in the scene.");
            return;
        }
        chat.EntryAdded += OnEntryAdded;
        chat.Cleared += Rebuild;
        Rebuild();
    }

    private void OnDisable()
    {
        if (chat == null) return;
        chat.EntryAdded -= OnEntryAdded;
        chat.Cleared -= Rebuild;
    }

    private void Update()
    {
        if (noticeUntil > 0 && Time.unscaledTime >= noticeUntil) ShowNotice(null);
        sendButton.interactable = chat != null && !chat.Sending;
    }

    private void LateUpdate()
    {
        if (refocus)
        {
            refocus = false;
            input.ActivateInputField();
            input.MoveTextEnd(false);
        }
        if (!scrollToBottom) return;
        scrollToBottom = false;
        Canvas.ForceUpdateCanvases();
        scrollRect.verticalNormalizedPosition = 0f;
    }

    // ---------- Input ----------

    private void OnInputChanged(string text)
    {
        // Pasted control characters have no glyph; the server would turn them into spaces anyway.
        string clamped = ChatSession.ClampUtf8(ChatSession.ReplaceControlChars(text), ChatSession.MaxTextBytes);
        if (clamped != text)
        {
            input.SetTextWithoutNotify(clamped);
            input.caretPosition = clamped.Length;
            text = clamped;
        }
        UpdateCounter(text);
    }

    private void UpdateCounter(string text)
    {
        if (counterText == null) return;
        int bytes = Encoding.UTF8.GetByteCount(text ?? string.Empty);
        counterText.text = bytes == 0 ? string.Empty : $"{bytes}/{ChatSession.MaxTextBytes}";
    }

    private void Send()
    {
        if (chat == null) return;
        string text = input.text;
        if (text.Trim().Length == 0) { Refocus(); return; }

        chat.Send(text, error =>
        {
            if (!isActiveAndEnabled) return;
            if (error != null) ShowNotice(error);
            else
            {
                // Keep anything typed after the send started; clear only what was sent.
                if (input.text == text) input.text = string.Empty;
                ShowNotice(null);
            }
            Refocus();
        });
        Refocus();
    }

    private void Refocus()
    {
        // Enter ends editing on a single-line field after onSubmit returns, so refocus a frame
        // later to let the user type on.
        refocus = true;
    }

    private void ShowNotice(string text)
    {
        noticeText.text = text ?? string.Empty;
        noticeUntil = string.IsNullOrEmpty(text) ? 0 : Time.unscaledTime + noticeSeconds;
    }

    // ---------- List ----------

    private void Rebuild()
    {
        foreach (TMP_Text line in lines) Destroy(line.gameObject);
        lines.Clear();
        if (chat != null)
            foreach (ChatEntry e in chat.Entries) AddLine(e);
        scrollToBottom = true;
    }

    private void OnEntryAdded(ChatEntry entry)
    {
        // Follow new lines unless the user scrolled up; always show the user's own message.
        RoomSession room = RoomSession.Instance;
        bool mine = !entry.IsSystem && room != null && entry.PlayerId == room.MyPlayerId;
        bool follow = mine || IsAtBottom();
        AddLine(entry);
        while (lines.Count > ChatSession.MaxEntries)
        {
            Destroy(lines[0].gameObject);
            lines.RemoveAt(0);
        }
        if (follow) scrollToBottom = true;
    }

    private bool IsAtBottom()
    {
        RectTransform viewport = scrollRect.viewport;
        // Content shorter than the viewport, or scrolled to within a few pixels of the end.
        float hidden = content.rect.height - viewport.rect.height;
        return hidden <= 1f || scrollRect.verticalNormalizedPosition * hidden <= 8f;
    }

    private void AddLine(ChatEntry entry)
    {
        TMP_Text line = Instantiate(linePrefab, content);
        // Rich text is off on the prefab, so names and messages cannot inject tags.
        PlayerText.Set(line, entry.IsSystem ? entry.Text : $"{entry.Name}: {entry.Text}"); // A68
        line.color = entry.IsSystem ? systemColor : messageColor;
        line.fontStyle = entry.IsSystem ? FontStyles.Italic : FontStyles.Normal;
        lines.Add(line);
    }
}
