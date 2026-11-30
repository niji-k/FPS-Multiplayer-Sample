using System.Collections.Generic;
using Fps.Net;
using Fps.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Fps.Game
{
    /// <summary>
    /// Minimal HUD (C8, U3/A17), built in code on its own overlay canvas: own HP bar, name + HP bar over
    /// other living players, ammo left, chat bar, a tiny centre dot; plus the FINISHED results panel (C10).
    /// Nothing else. Layout in 1920x1080 reference pixels (Scale With Screen Size, Expand), like the menus.
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        private const int ChatLines = 8;
        private const float ChatFadeAfter = 10f;

        private static readonly Color Panel = new Color(0f, 0f, 0f, 0.45f);
        private static readonly Color HpColor = new Color(0.30f, 0.85f, 0.35f);
        private static readonly Color HpLowColor = new Color(0.95f, 0.30f, 0.25f);

        public bool ChatFocused => chatInput != null && chatInput.isFocused;
        /// <summary>True on the frame chat closed (and the next), so the same Enter/Esc is not reused.</summary>
        public bool ChatJustClosed => Time.frameCount - chatClosedFrame <= 1;
        public bool ResultsVisible => results != null && results.gameObject.activeSelf;

        private RectTransform canvasRect;
        private RectTransform playerHud;     // HP bar, ammo, dot
        private Image hpFill;
        private TMP_Text hpText;
        private TMP_Text ammoText;
        private TMP_Text respawnText;      // "Press Space to respawn" while dead (U7)
        private RectTransform chatRoot;
        private TMP_Text chatText;
        private Image chatBackground;
        private TMP_InputField chatInput;
        private TMP_Text chatNotice;
        private RectTransform plateRoot;
        private RectTransform results;
        private TMP_Text resultsTitle;
        private TMP_Text resultsBody;

        private readonly List<(string text, float time)> chatLog = new List<(string, float)>();
        private readonly Dictionary<uint, Plate> plates = new Dictionary<uint, Plate>();
        private readonly List<uint> stalePlates = new List<uint>();
        private int chatClosedFrame = -10;
        private float noticeUntil;
        private bool chatEnabled;
        private ChatSession chat;

        private sealed class Plate
        {
            public RectTransform Root;
            public TMP_Text Name;
            public Image Fill;
            public bool Seen;
        }

        // ---------- Build ----------

        public static Hud Create()
        {
            var go = new GameObject("Hud", typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -10; // Below MenuCanvas, so the Esc overlay covers the HUD.
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            go.AddComponent<GraphicRaycaster>();
            go.SetActive(false); // Build before OnEnable reads the chat.
            var hud = go.AddComponent<Hud>();
            hud.Build();
            go.SetActive(true);
            return hud;
        }

        private void Build()
        {
            canvasRect = (RectTransform)transform;

            plateRoot = Rect("Nameplates", canvasRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            playerHud = Rect("Player", canvasRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            // HP bar, bottom left.
            RectTransform hpBack = Rect("HpBar", playerHud, Vector2.zero, Vector2.zero, new Vector2(40f, 40f), new Vector2(440f, 76f));
            Img(hpBack, Panel);
            RectTransform fill = Rect("Fill", hpBack, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));
            hpFill = Img(fill, HpColor);
            hpFill.type = Image.Type.Filled;
            hpFill.fillMethod = Image.FillMethod.Horizontal;
            hpFill.sprite = WhiteSprite();
            hpText = Text("Text", hpBack, 24, TextAlignmentOptions.Center);
            Stretch(hpText.rectTransform);
            // Ammo, bottom right.
            ammoText = Text("Ammo", playerHud, 48, TextAlignmentOptions.BottomRight);
            Place(ammoText.rectTransform, new Vector2(1f, 0f), new Vector2(-440f, 30f), new Vector2(-40f, 130f));
            // Centre dot (aiming; the user may remove it, A17).
            RectTransform dot = Rect("Dot", playerHud, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-3f, -3f), new Vector2(3f, 3f));
            Img(dot, new Color(1f, 1f, 1f, 0.9f)).gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            // Respawn prompt (U7): the only line shown while dead, below the centre.
            respawnText = Text("RespawnPrompt", canvasRect, 36, TextAlignmentOptions.Center);
            Place(respawnText.rectTransform, new Vector2(0.5f, 0.35f), new Vector2(-500f, -30f), new Vector2(500f, 30f));
            respawnText.text = "Press Space to respawn";
            respawnText.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);
            respawnText.gameObject.SetActive(false);

            BuildChat();
            BuildResults();
        }

        private void BuildChat()
        {
            // Bottom left, above the HP bar.
            chatRoot = Rect("Chat", canvasRect, Vector2.zero, Vector2.zero, new Vector2(40f, 100f), new Vector2(800f, 420f));
            chatBackground = Img(chatRoot, new Color(0f, 0f, 0f, 0.35f));
            chatText = Text("Lines", chatRoot, 24, TextAlignmentOptions.BottomLeft);
            Place(chatText.rectTransform, Vector2.zero, new Vector2(12f, 56f), new Vector2(-12f, -8f), Vector2.one);
            chatText.overflowMode = TextOverflowModes.Truncate;
            chatText.richText = true; // Our own markup only; user text is escaped in Escape().
            chatText.parseCtrlCharacters = false; // A69: a typed "\n" stays literal.

            chatNotice = Text("Notice", chatRoot, 20, TextAlignmentOptions.BottomLeft);
            Place(chatNotice.rectTransform, Vector2.zero, new Vector2(12f, 52f), new Vector2(-12f, 80f), new Vector2(1f, 0f));
            chatNotice.color = new Color(1f, 0.55f, 0.5f);

            GameObject field = TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources());
            field.name = "Input";
            var rt = (RectTransform)field.transform;
            rt.SetParent(chatRoot, false);
            Place(rt, Vector2.zero, new Vector2(8f, 8f), new Vector2(-8f, 48f), new Vector2(1f, 0f));
            field.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
            chatInput = field.GetComponent<TMP_InputField>();
            chatInput.lineType = TMP_InputField.LineType.SingleLine;
            PlayerText.Plain(chatInput); // A68
            chatInput.textComponent.color = Color.white;
            chatInput.textComponent.fontSize = 24;
            chatInput.caretColor = Color.white;
            chatInput.customCaretColor = true;
            if (chatInput.placeholder is TMP_Text placeholder)
            {
                placeholder.text = "Press Enter to chat";
                placeholder.fontSize = 24;
                placeholder.color = new Color(1f, 1f, 1f, 0.45f);
            }
            chatInput.onValueChanged.AddListener(text =>
            {
                string clean = ChatSession.ClampUtf8(ChatSession.ReplaceControlChars(text), ChatSession.MaxTextBytes);
                if (clean != text) chatInput.SetTextWithoutNotify(clean);
            });
            chatInput.onSubmit.AddListener(OnChatSubmit);
            chatInput.onEndEdit.AddListener(_ => chatClosedFrame = Time.frameCount);
        }

        private void BuildResults()
        {
            results = Rect("Results", canvasRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-500f, -360f), new Vector2(500f, 360f));
            Img(results, new Color(0.08f, 0.09f, 0.11f, 0.88f));
            resultsTitle = Text("Title", results, 44, TextAlignmentOptions.Top);
            resultsTitle.fontStyle = FontStyles.Bold;
            Place(resultsTitle.rectTransform, new Vector2(0f, 1f), new Vector2(20f, -90f), new Vector2(-20f, -20f), Vector2.one);
            resultsBody = Text("Rows", results, 28, TextAlignmentOptions.TopLeft);
            Place(resultsBody.rectTransform, Vector2.zero, new Vector2(50f, 30f), new Vector2(-50f, -110f), Vector2.one);
            resultsBody.richText = true; // Names are escaped in Escape() (A69).
            resultsBody.parseCtrlCharacters = false;
            resultsBody.overflowMode = TextOverflowModes.Truncate;
            results.gameObject.SetActive(false);
        }

        // ---------- Own stats ----------

        /// <summary>Hides the whole HUD canvas (keeps its state).</summary>
        public void SetHidden(bool hidden)
        {
            var canvas = GetComponent<Canvas>();
            if (canvas.enabled == hidden) canvas.enabled = !hidden;
        }

        public void SetRespawnPrompt(bool visible)
        {
            if (respawnText.gameObject.activeSelf != visible) respawnText.gameObject.SetActive(visible);
        }

        public bool RespawnPromptVisible => respawnText.gameObject.activeSelf;

        public void SetPlayerHudVisible(bool visible)
        {
            if (playerHud.gameObject.activeSelf != visible) playerHud.gameObject.SetActive(visible);
        }

        public void SetStats(int hp, int maxHp, int ammo, int magazine, bool reloading)
        {
            float f = maxHp > 0 ? Mathf.Clamp01((float)hp / maxHp) : 0f;
            hpFill.fillAmount = f;
            hpFill.color = f > 0.3f ? HpColor : HpLowColor;
            hpText.text = $"{Mathf.Max(0, hp)} / {maxHp}";
            ammoText.text = reloading ? $"<size=60%>Reloading</size>\n{ammo} / {magazine}" : $"{ammo} / {magazine}";
        }

        // ---------- Name plates ----------

        /// <summary>Call every frame with the living other players; plates for others are hidden.</summary>
        public void UpdatePlates(Camera cam, IEnumerable<RemotePlayer> players, System.Func<uint, string> nameOf)
        {
            foreach (Plate p in plates.Values) p.Seen = false;
            if (cam != null)
            {
                foreach (RemotePlayer player in players)
                {
                    if (!plates.TryGetValue(player.PlayerId, out Plate plate))
                    {
                        plate = NewPlate();
                        plates[player.PlayerId] = plate;
                    }
                    plate.Seen = true;
                    Vector3 screen = cam.WorldToScreenPoint(player.HeadPosition);
                    bool visible = screen.z > 0.1f && InSight(cam.transform.position, player);
                    plate.Root.gameObject.SetActive(visible);
                    if (!visible) continue;
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(plateRoot, screen, null, out Vector2 local);
                    plate.Root.anchoredPosition = local;
                    float scale = Mathf.Clamp(8f / screen.z, 0.55f, 1f); // Smaller with distance.
                    plate.Root.localScale = Vector3.one * scale;
                    string name = nameOf(player.PlayerId);
                    if (plate.Name.text != name) plate.Name.text = name;
                    float f = player.MaxHp > 0 ? Mathf.Clamp01((float)player.Hp / player.MaxHp) : 0f;
                    plate.Fill.fillAmount = f;
                    plate.Fill.color = f > 0.3f ? HpColor : HpLowColor;
                }
            }
            stalePlates.Clear();
            foreach (var pair in plates)
                if (!pair.Value.Seen) stalePlates.Add(pair.Key);
            foreach (uint id in stalePlates)
            {
                Destroy(plates[id].Root.gameObject);
                plates.Remove(id);
            }
        }

        /// <summary>
        /// U4 / A20: a plate shows only while the map does not block the line from the camera to the
        /// player's chest or head. Only the map has colliders that rays see: remote players and bullets
        /// have none, and the local player's controller is on the Ignore Raycast layer.
        /// </summary>
        private static bool InSight(Vector3 eye, RemotePlayer player)
        {
            Vector3 feet = player.transform.position;
            return Clear(eye, feet + Vector3.up * 1.1f) || Clear(eye, feet + Vector3.up * 1.6f);
        }

        private static bool Clear(Vector3 from, Vector3 to) =>
            !Physics.Linecast(from, to, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        private Plate NewPlate()
        {
            RectTransform root = Rect("Plate", plateRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-110f, 0f), new Vector2(110f, 44f));
            root.pivot = new Vector2(0.5f, 0f);
            TMP_Text name = Text("Name", root, 24, TextAlignmentOptions.Bottom);
            PlayerText.Plain(name); // Nickname (A68).
            name.overflowMode = TextOverflowModes.Truncate;
            Place(name.rectTransform, Vector2.zero, new Vector2(0f, 12f), new Vector2(0f, 0f), Vector2.one);
            name.outlineWidth = 0.2f;
            name.outlineColor = new Color32(0, 0, 0, 200);
            RectTransform back = Rect("Hp", root, Vector2.zero, new Vector2(1f, 0f), new Vector2(40f, 0f), new Vector2(-40f, 9f));
            Img(back, new Color(0f, 0f, 0f, 0.6f));
            RectTransform fill = Rect("Fill", back, Vector2.zero, Vector2.one, new Vector2(1f, 1f), new Vector2(-1f, -1f));
            Image fillImage = Img(fill, HpColor);
            fillImage.sprite = WhiteSprite();
            fillImage.type = Image.Type.Filled;
            fillImage.fillMethod = Image.FillMethod.Horizontal;
            return new Plate { Root = root, Name = name, Fill = fillImage };
        }

        // ---------- Chat bar ----------

        public void SetChatEnabled(bool enabled)
        {
            chatEnabled = enabled;
            if (!enabled && chatInput.isFocused) chatInput.DeactivateInputField();
            chatRoot.gameObject.SetActive(enabled);
        }

        private void OnEnable()
        {
            chat = ChatSession.Instance;
            if (chat == null) return;
            chat.EntryAdded += OnChatEntry;
            chat.Cleared += OnChatCleared;
            OnChatCleared();
            foreach (ChatEntry e in chat.Entries) OnChatEntry(e);
        }

        private void OnDisable()
        {
            if (chat == null) return;
            chat.EntryAdded -= OnChatEntry;
            chat.Cleared -= OnChatCleared;
        }

        private void OnChatCleared()
        {
            chatLog.Clear();
            RefreshChat();
        }

        private void OnChatEntry(ChatEntry e)
        {
            string line = e.IsSystem
                ? $"<color=#BBBBBB><i>{Escape(e.Text)}</i></color>"
                : $"<color=#9CC3F0>{Escape(e.Name)}</color>: {Escape(e.Text)}";
            chatLog.Add((line, Time.unscaledTime));
            while (chatLog.Count > ChatLines) chatLog.RemoveAt(0);
            RefreshChat();
        }

        private static string Escape(string s) => PlayerText.Escape(s); // A69

        private void RefreshChat()
        {
            if (chatText == null) return;
            bool open = chatInput.isFocused;
            var sb = new System.Text.StringBuilder();
            foreach (var (text, time) in chatLog)
            {
                if (!open && Time.unscaledTime - time > ChatFadeAfter) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(text);
            }
            chatText.text = sb.ToString();
        }

        private void OnChatSubmit(string text)
        {
            chatClosedFrame = Time.frameCount;
            string trimmed = text.Trim();
            chatInput.SetTextWithoutNotify(string.Empty);
            chatInput.DeactivateInputField();
            EventSystem.current?.SetSelectedGameObject(null);
            if (trimmed.Length == 0 || chat == null) return;
            chat.Send(trimmed, error =>
            {
                if (error == null) return;
                chatNotice.text = error;
                noticeUntil = Time.unscaledTime + 4f;
            });
        }

        private void Update()
        {
            if (chatEnabled)
            {
                var keyboard = Keyboard.current;
                bool enter = keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame);
                if (enter && !chatInput.isFocused && !ChatJustClosed)
                {
                    EventSystem.current?.SetSelectedGameObject(chatInput.gameObject);
                    chatInput.ActivateInputField();
                }
                bool open = chatInput.isFocused;
                chatBackground.enabled = open;
                chatInput.gameObject.SetActive(true);
                chatInput.GetComponent<Image>().enabled = open;
                if (chatInput.placeholder != null) chatInput.placeholder.enabled = !open;
                RefreshChat();
            }
            if (!string.IsNullOrEmpty(chatNotice.text) && Time.unscaledTime > noticeUntil) chatNotice.text = string.Empty;
        }

        // ---------- Results (C10) ----------

        public void ShowResults(MatchState state, System.Func<uint, bool> isMe)
        {
            resultsTitle.text = "Match results";
            var sb = new System.Text.StringBuilder();
            sb.Append("<color=#AAAAAA><pos=0%>#<pos=8%>Name<pos=52%>Character<pos=76%>Kills<pos=89%>Deaths</color>\n");
            int count = state != null ? state.Results.Count : 0;
            for (int i = 0; i < count; i++)
            {
                MatchResultEntry e = state.Results[i];
                string open = isMe(e.PlayerId) ? "<color=#F5E6A8>" : "<color=#FFFFFF>";
                sb.Append(open)
                  .Append("<pos=0%>").Append(i + 1)
                  .Append("<pos=8%>").Append(Escape(e.DisplayName))
                  .Append("<pos=52%>").Append(Escape(CharacterCatalog.Name(e.CharacterId)))
                  .Append("<pos=76%>").Append(e.Kills)
                  .Append("<pos=89%>").Append(e.Deaths)
                  .Append("</color>\n");
            }
            if (count == 0) sb.Append("<color=#AAAAAA>Nobody played this match.</color>");
            resultsBody.text = sb.ToString();
            float height = Mathf.Clamp(150f + 42f * (count + 1), 300f, 1000f);
            results.offsetMin = new Vector2(-500f, -height / 2f);
            results.offsetMax = new Vector2(500f, height / 2f);
            results.gameObject.SetActive(true);
        }

        public void HideResults() => results.gameObject.SetActive(false);

        /// <summary>Plain text of the results panel (agent probes).</summary>
        public string ResultsText => ResultsVisible ? resultsBody.GetParsedText() : string.Empty;
        public string AmmoText => ammoText.GetParsedText();
        public string HpText => hpText.text;

        // ---------- UI helpers ----------

        private static Sprite white;

        private static Sprite WhiteSprite()
        {
            if (white == null)
                white = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            return white;
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            return rt;
        }

        private static void Place(RectTransform rt, Vector2 anchor, Vector2 offsetMin, Vector2 offsetMax) =>
            Place(rt, anchor, offsetMin, offsetMax, anchor);

        private static void Place(RectTransform rt, Vector2 anchorMin, Vector2 offsetMin, Vector2 offsetMax, Vector2 anchorMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }

        private static void Stretch(RectTransform rt) => Place(rt, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.one);

        private static Image Img(RectTransform rt, Color color)
        {
            var image = rt.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TMP_Text Text(string name, Transform parent, float size, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.alignment = align;
            text.color = Color.white;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            return text;
        }
    }
}
