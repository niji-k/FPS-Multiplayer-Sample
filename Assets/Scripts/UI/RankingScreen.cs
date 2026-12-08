using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Fps.Net;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Ranking screen (task C6, A78, A95): the top list (rank, nickname, score, kills, deaths), the player's
/// own row highlighted, and pinned below the list when it is not in it; total ranked players; loading,
/// empty and "Ranking unavailable" states. Fetches on open and on Refresh only (not live). A reply that
/// arrives after the screen closed, or after a newer fetch, is ignored. Back or Esc returns to the main
/// menu. Built at runtime by <see cref="Create"/> (A44 style), like the Settings panel.
/// </summary>
public class RankingScreen : MonoBehaviour
{
    public const string LoadingText = "Loading...";
    public const string EmptyText = "No ranked players yet. Play a match to get a score.";
    public const string NoSelfText = "You have no score yet. Play a match to get ranked.";

    private const float RowHeight = 52f;
    private const float TableLeft = 300f, TableWidth = 1280f;
    private const float ListTop = 290f, ListHeight = 520f; // 10 rows visible.
    private const float SelfRowY = 872f;
    private const float FontSize = 36f;

    // Columns: x from the table's left edge, width, alignment.
    private static readonly (float x, float w, TextAlignmentOptions align)[] Columns =
    {
        (20f, 140f, TextAlignmentOptions.MidlineRight),   // Rank
        (220f, 520f, TextAlignmentOptions.MidlineLeft),   // Nickname
        (740f, 180f, TextAlignmentOptions.MidlineRight),  // Score
        (950f, 140f, TextAlignmentOptions.MidlineRight),  // Kills
        (1110f, 150f, TextAlignmentOptions.MidlineRight), // Deaths
    };

    private static readonly Color RowColorA = new Color(1f, 1f, 1f, 0.55f);
    private static readonly Color RowColorB = new Color(1f, 1f, 1f, 0.25f);

    private MenuController menu;
    private ScrollRect scroll;
    private RectTransform content;
    private TMP_Text listStatus;
    private Row selfRow;
    private TMP_Text selfLabel;
    private TMP_Text selfNote;
    private TMP_Text totalText;
    private Button refreshButton;
    private readonly List<Row> rows = new List<Row>();

    private int generation; // Bumped on every fetch and on close; a reply for an older one is ignored.
    private bool loading;
    private RankingSession.Page shown; // Last page on screen (null while none).

    /// <summary>One table line: background + five labels.</summary>
    private sealed class Row
    {
        public RectTransform Rect;
        public Image Background;
        public readonly TMP_Text[] Cells = new TMP_Text[5];
    }

    public static RankingScreen Create(Transform canvas, MenuController menu)
    {
        RectTransform panel = MenuUi.Panel("RankingMenu", canvas);
        panel.gameObject.SetActive(false);
        var screen = panel.gameObject.AddComponent<RankingScreen>();
        screen.menu = menu;
        screen.Build(panel);
        return screen;
    }

    // ---------- Build ----------

    private void Build(RectTransform panel)
    {
        MenuUi.Backdrop(panel);
        TextMeshProUGUI title = MenuUi.Text("Title", panel, "Ranking", 80f, true);
        MenuUi.PlaceTopLeft(title.rectTransform, 960f, 120f, 900f, 120f);

        Button back = MenuUi.MakeButton("BackButton", panel, "Back", 170f, 100f, 240f, 90f, 48f);
        back.onClick.AddListener(Back);

        // Header.
        Row header = MakeRow("Header", panel, null);
        MenuUi.PlaceTopLeft(header.Rect, TableLeft + TableWidth / 2f, ListTop - RowHeight / 2f - 4f, TableWidth, RowHeight);
        string[] names = { "Rank", "Nickname", "Score", "Kills", "Deaths" };
        for (int i = 0; i < names.Length; i++)
        {
            header.Cells[i].text = names[i];
            header.Cells[i].fontStyle = FontStyles.Bold;
        }

        // List: ScrollRect > Viewport (RectMask2D) > Content (rows placed by code).
        RectTransform list = MenuUi.Rect("List", panel);
        MenuUi.PlaceTopLeft(list, TableLeft + TableWidth / 2f, ListTop + ListHeight / 2f, TableWidth, ListHeight);
        list.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.2f); // Also catches wheel/drag.
        RectTransform viewport = MenuUi.Rect("Viewport", list);
        MenuUi.Stretch(viewport);
        viewport.gameObject.AddComponent<RectMask2D>();
        content = MenuUi.Rect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = content.offsetMax = Vector2.zero;

        scroll = list.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30f; // Same as the lobby list.
        scroll.verticalScrollbar = MakeScrollbar(panel);
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        listStatus = MenuUi.Text("ListStatus", list, "", 44f, false);
        MenuUi.Stretch(listStatus.rectTransform);

        // Own row, pinned below the list when it is not in it (A78).
        selfLabel = MenuUi.Text("SelfLabel", panel, "You", FontSize, true, TextAlignmentOptions.MidlineRight);
        MenuUi.PlaceTopLeft(selfLabel.rectTransform, TableLeft - 90f, SelfRowY, 160f, RowHeight);
        selfRow = MakeRow("SelfRow", panel, MenuUi.AccentColor);
        MenuUi.PlaceTopLeft(selfRow.Rect, TableLeft + TableWidth / 2f, SelfRowY, TableWidth, RowHeight);
        selfNote = MenuUi.Text("SelfNote", panel, NoSelfText, FontSize, false);
        MenuUi.PlaceTopLeft(selfNote.rectTransform, TableLeft + TableWidth / 2f, SelfRowY, TableWidth, RowHeight);

        totalText = MenuUi.Text("Total", panel, "", FontSize, false, TextAlignmentOptions.MidlineLeft);
        MenuUi.PlaceTopLeft(totalText.rectTransform, TableLeft + 300f, 990f, 600f, 90f);

        refreshButton = MenuUi.MakeButton("RefreshButton", panel, "Refresh", 1380f, 990f, 380f, 90f, 48f);
        refreshButton.onClick.AddListener(Refresh);
    }

    private static Row MakeRow(string name, Transform parent, Color? background)
    {
        var row = new Row { Rect = MenuUi.Rect(name, parent) };
        if (background.HasValue)
        {
            row.Background = row.Rect.gameObject.AddComponent<Image>();
            row.Background.color = background.Value;
            row.Background.raycastTarget = false; // Wheel and drag go to the ScrollRect behind.
        }
        for (int i = 0; i < Columns.Length; i++)
        {
            TextMeshProUGUI cell = MenuUi.Text("Cell" + i, row.Rect, "", FontSize, false, Columns[i].align);
            RectTransform rt = cell.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(Columns[i].w, 0f);
            rt.anchoredPosition = new Vector2(Columns[i].x, 0f);
            cell.overflowMode = TextOverflowModes.Ellipsis;
            row.Cells[i] = cell;
        }
        PlayerText.Plain(row.Cells[1]); // Nicknames show literally (A68).
        return row;
    }

    private static Scrollbar MakeScrollbar(Transform panel)
    {
        RectTransform rt = MenuUi.Rect("Scrollbar", panel);
        MenuUi.PlaceTopLeft(rt, TableLeft + TableWidth + 24f, ListTop + ListHeight / 2f, 24f, ListHeight);
        var track = rt.gameObject.AddComponent<Image>();
        track.color = MenuUi.ButtonColor;
        RectTransform area = MenuUi.Rect("SlidingArea", rt);
        MenuUi.Stretch(area);
        RectTransform handle = MenuUi.Rect("Handle", area);
        handle.offsetMin = handle.offsetMax = Vector2.zero;
        var handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = new Color(0.3f, 0.3f, 0.3f, 1f);
        var bar = rt.gameObject.AddComponent<Scrollbar>();
        bar.handleRect = handle;
        bar.targetGraphic = handleImage;
        bar.direction = Scrollbar.Direction.BottomToTop;
        return bar;
    }

    // ---------- Open, close, fetch ----------

    private void OnEnable()
    {
        Show(null);
        scroll.verticalNormalizedPosition = 1f;
        Fetch();
    }

    private void OnDisable()
    {
        generation++; // Any reply still on its way is for a closed screen.
        loading = false;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame || menu.EscHandledFrame == Time.frameCount) return;
        menu.EscHandledFrame = Time.frameCount;
        Back();
    }

    private void Back() => menu.ShowMainMenu();

    /// <summary>Fetches again; the current rows stay until the reply arrives.</summary>
    public void Refresh()
    {
        if (loading) return;
        Fetch();
    }

    private void Fetch()
    {
        int mine = ++generation;
        loading = true;
        UpdateLoading();
        RankingSession session = RankingSession.Instance;
        if (session == null)
        {
            OnPage(mine, new RankingSession.Page { Error = "No network client in the scene." });
            return;
        }
        session.Fetch(page => OnPage(mine, page));
    }

    private void OnPage(int fetch, RankingSession.Page page)
    {
        if (fetch != generation || !isActiveAndEnabled) return; // Closed, or a newer fetch is on its way.
        loading = false;
        Show(page);
    }

    // ---------- Display ----------

    private void Show(RankingSession.Page page)
    {
        shown = page;
        bool ok = page != null && page.Error == null;
        int count = ok ? page.Entries.Count : 0;

        while (rows.Count < count)
        {
            Row row = MakeRow("Row" + rows.Count, content, Color.white);
            rows.Add(row);
        }
        bool selfListed = false;
        for (int i = 0; i < rows.Count; i++)
        {
            bool used = i < count;
            rows[i].Rect.gameObject.SetActive(used);
            if (!used) continue;
            RankingSession.Entry e = page.Entries[i];
            bool isSelf = IsSelf(e, page.Self);
            selfListed |= isSelf;
            Fill(rows[i], e);
            rows[i].Background.color = isSelf ? MenuUi.AccentColor : (i % 2 == 0 ? RowColorA : RowColorB);
            for (int c = 0; c < rows[i].Cells.Length; c++)
                rows[i].Cells[c].fontStyle = isSelf ? FontStyles.Bold : FontStyles.Normal;
            RectTransform rt = rows[i].Rect;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, RowHeight);
            rt.anchoredPosition = new Vector2(0f, -i * RowHeight);
        }
        content.sizeDelta = new Vector2(0f, count * RowHeight);

        listStatus.text = page == null ? LoadingText
                        : page.Error != null ? page.Error
                        : count == 0 ? EmptyText
                        : string.Empty;

        // Own row: pinned only when it is not in the list; a note when the account has no score yet.
        bool pin = ok && page.Self.HasValue && !selfListed;
        bool noScore = ok && !page.Self.HasValue;
        selfRow.Rect.gameObject.SetActive(pin);
        if (pin)
        {
            Fill(selfRow, page.Self.Value);
            foreach (TMP_Text cell in selfRow.Cells) cell.fontStyle = FontStyles.Bold;
        }
        selfNote.gameObject.SetActive(noScore);
        selfLabel.gameObject.SetActive(pin || noScore);

        totalText.text = ok ? $"Ranked players: {page.TotalPlayers.ToString(CultureInfo.InvariantCulture)}" : string.Empty;
        UpdateLoading();
    }

    private void UpdateLoading()
    {
        refreshButton.interactable = !loading;
        MenuUi.SetLabel(refreshButton, loading ? LoadingText : "Refresh");
    }

    /// <summary>
    /// The own row in the list (A97): same nickname, rank and score as <c>self</c>. Entries carry no
    /// account id; nicknames are unique (A50) and come from the same read as <c>self</c>.
    /// </summary>
    private static bool IsSelf(RankingSession.Entry e, RankingSession.Entry? self)
    {
        if (!self.HasValue) return false; // No own score: the account is not in the list.
        RankingSession.Entry s = self.Value;
        return e.Rank == s.Rank && e.Score == s.Score && e.Nickname == s.Nickname;
    }

    private static void Fill(Row row, RankingSession.Entry e)
    {
        CultureInfo inv = CultureInfo.InvariantCulture;
        row.Cells[0].text = e.Rank.ToString(inv);
        PlayerText.Set(row.Cells[1], e.Nickname); // A68.
        row.Cells[2].text = e.Score.ToString(inv); // May be negative.
        row.Cells[3].text = e.Kills.ToString(inv);
        row.Cells[4].text = e.Deaths.ToString(inv);
    }

    // ---------- Agent test hooks ----------

    /// <summary>Shows a made-up page (no request), for layout checks.</summary>
    public void DebugShow(int count, int selfRank, bool error)
    {
        generation++;
        loading = false;
        var page = new RankingSession.Page();
        if (error) page.Error = RankingSession.UnavailableText;
        for (int i = 0; i < count; i++)
        {
            page.Entries.Add(new RankingSession.Entry
            {
                Rank = (uint)(i + 1), Nickname = i == 2 ? "<color=red>Tag</color>\\n" : "Player" + (i + 1),
                Score = 500 - i * 20, Kills = (uint)(60 - i), Deaths = (uint)(i * 2),
            });
        }
        page.TotalPlayers = (uint)Mathf.Max(count, selfRank);
        if (selfRank > 0)
        {
            var self = new RankingSession.Entry
            {
                Rank = (uint)selfRank, Nickname = selfRank <= count ? "Player" + selfRank : "MeTheTester",
                Score = selfRank <= count ? 500 - (selfRank - 1) * 20 : -35, Kills = 1, Deaths = 9,
            };
            if (selfRank <= count) { self.Kills = page.Entries[selfRank - 1].Kills; self.Deaths = page.Entries[selfRank - 1].Deaths; }
            page.Self = self;
        }
        Show(page);
    }

    /// <summary>Agent test hook: what the screen shows, as one line.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.Append($"loading={loading} status=\"{listStatus.text}\" total=\"{totalText.text}\" refresh={refreshButton.interactable}");
        int active = 0;
        foreach (Row r in rows) if (r.Rect.gameObject.activeSelf) active++;
        sb.Append($" rows={active}");
        for (int i = 0; i < active && i < 5; i++)
            sb.Append($" [{Cells(rows[i])}{(rows[i].Background.color == MenuUi.AccentColor ? " *" : "")}]");
        if (selfRow.Rect.gameObject.activeSelf) sb.Append($" pinned=[{Cells(selfRow)}]");
        if (selfNote.gameObject.activeSelf) sb.Append(" note=noscore");
        return sb.ToString();
    }

    private static string Cells(Row r) =>
        $"{r.Cells[0].text}|{r.Cells[1].text}|{r.Cells[2].text}|{r.Cells[3].text}|{r.Cells[4].text}";
}
