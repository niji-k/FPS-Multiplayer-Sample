using Fps.Net;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Login and register screen (C13; D2, D19, A70–A72), shown before the main menu and whenever the
/// session ends (logout, kick, lost connection). Built at runtime by <see cref="Create"/> (A44).
/// Login mode: ID, password, Log in, Register. Register mode: ID, password, nickname, Create account,
/// Back; a successful register logs in with the same ID and password. "Already online" asks whether
/// to disconnect the other session (D19). Esc: closes the prompt (No), else leaves register mode.
/// Tab / Shift+Tab move between fields; Enter submits.
/// </summary>
public class LoginScreen : MonoBehaviour
{
    private MenuController menu;
    private AuthSession auth;
    private NetClient net;

    private TMP_Text modeTitle;
    private TMP_InputField idInput;
    private TMP_InputField passwordInput;
    private TMP_Text nicknameLabel;
    private TMP_InputField nicknameInput;
    private Button primaryButton;
    private Button secondaryButton;
    private TMP_Text messageText;
    private TMP_Text statusText;
    private GameObject kickPrompt;
    private Button kickYes;
    private Button kickNo;

    private bool registerMode;
    private bool waiting;           // A request is in flight.
    private string message;         // Error, progress or notice text; null shows the connection status.
    private string pendingId;       // ID and password kept only while the kick prompt is open.
    private string pendingPassword;
    private bool imeBlocked;        // D23: IME turned off for the password field.

    public bool KickPromptVisible => kickPrompt != null && kickPrompt.activeSelf;
    public bool RegisterMode => registerMode;

    public static LoginScreen Create(Transform canvas, MenuController menu)
    {
        RectTransform panel = MenuUi.Panel("LoginMenu", canvas);
        panel.gameObject.SetActive(false);
        var screen = panel.gameObject.AddComponent<LoginScreen>();
        screen.menu = menu;
        screen.Build(panel);
        return screen;
    }

    // Layout: the title on the left like the main menu; the form in the right column (x 1532).
    private const float FormX = 1532f, FormW = 520f;

    private void Build(RectTransform panel)
    {
        TextMeshProUGUI title = MenuUi.Text("Title", panel, "(Title)", 96f, true);
        MenuUi.PlaceTopLeft(title.rectTransform, 530f, 256f, 700f, 160f);

        modeTitle = MenuUi.Text("ModeTitle", panel, "Log in", 64f, true);
        MenuUi.PlaceTopLeft(modeTitle.rectTransform, FormX, 200f, FormW, 90f);

        Label(panel, "IdLabel", "ID", 290f);
        idInput = MenuUi.MakeInput("IdInput", panel, "4-16: a-z 0-9 _", FormX, 345f, FormW, 76f);
        idInput.characterLimit = AuthSession.MaxIdLength;
        // Only ID characters can be typed; letters become lowercase (A72).
        idInput.onValidateInput = (text, index, c) =>
        {
            c = char.ToLowerInvariant(c);
            return AuthSession.IsIdChar(c) ? c : '\0';
        };

        Label(panel, "PasswordLabel", "Password", 420f);
        passwordInput = MenuUi.MakeInput("PasswordInput", panel, "8-64 characters", FormX, 475f, FormW, 76f);
        passwordInput.contentType = TMP_InputField.ContentType.Password;
        passwordInput.characterLimit = AuthSession.MaxPasswordLength;
        // D23: only printable ASCII can be typed or pasted; a refused character explains why.
        // IME is also off while this field has focus (see Update), so no composition shows up here.
        passwordInput.onValidateInput = (text, index, c) =>
        {
            if (AuthSession.IsPasswordChar(c)) return c;
            ShowMessage(AuthSession.PasswordCharMessage);
            return '\0';
        };

        nicknameLabel = Label(panel, "NicknameLabel", "Nickname (shown in game)", 550f);
        nicknameInput = MenuUi.MakeInput("NicknameInput", panel, "Up to 16 bytes", FormX, 605f, FormW, 76f);
        nicknameInput.characterLimit = AuthSession.MaxNicknameBytes; // Bytes are checked on send.

        primaryButton = MenuUi.MakeButton("PrimaryButton", panel, "Log in", FormX, 700f, 440f, 104f);
        primaryButton.onClick.AddListener(Submit);
        secondaryButton = MenuUi.MakeButton("SecondaryButton", panel, "Register", FormX, 840f, 440f, 104f);
        secondaryButton.onClick.AddListener(() => SetMode(!registerMode));

        foreach (TMP_InputField input in new[] { idInput, passwordInput, nicknameInput })
            input.onSubmit.AddListener(_ => Submit());

        messageText = MenuUi.Text("Message", panel, string.Empty, 40f, false, TextAlignmentOptions.TopLeft);
        messageText.textWrappingMode = TextWrappingModes.Normal;
        MenuUi.PlaceTopLeft(messageText.rectTransform, 530f, 520f, 800f, 260f);

        statusText = MenuUi.Text("Status", panel, string.Empty, 30f, false, TextAlignmentOptions.TopLeft);
        statusText.color = new Color(0f, 0f, 0f, 0.6f);
        MenuUi.PlaceTopLeft(statusText.rectTransform, 530f, 700f, 800f, 50f);

        Button quit = MenuUi.MakeButton("QuitButton", panel, "Quit", 170f, 990f, 240f, 90f, 48f);
        quit.onClick.AddListener(MenuController.Quit);

        BuildKickPrompt(panel);
        SetMode(false);
    }

    private static TMP_Text Label(Transform panel, string name, string text, float cy)
    {
        TextMeshProUGUI label = MenuUi.Text(name, panel, text, 36f, false, TextAlignmentOptions.MidlineLeft);
        MenuUi.PlaceTopLeft(label.rectTransform, FormX, cy, FormW, 50f);
        return label;
    }

    private void BuildKickPrompt(RectTransform panel)
    {
        RectTransform root = MenuUi.Rect("KickPrompt", panel);
        MenuUi.Stretch(root);
        kickPrompt = root.gameObject;
        MenuUi.Backdrop(root);

        RectTransform box = MenuUi.Rect("Box", root);
        MenuUi.PlaceTopLeft(box, 960f, 540f, 1100f, 420f);
        box.gameObject.AddComponent<Image>().color = Color.white;

        TextMeshProUGUI text = MenuUi.Text("Question", box,
            "This account is already online.\nDisconnect the other session?", 48f, true);
        MenuUi.PlaceTopLeft(text.rectTransform, 550f, 130f, 1000f, 160f);

        kickYes = MenuUi.MakeButton("YesButton", box, "Yes", 350f, 320f, 300f, 100f);
        kickYes.onClick.AddListener(() => AnswerKick(true));
        kickNo = MenuUi.MakeButton("NoButton", box, "No", 750f, 320f, 300f, 100f);
        kickNo.onClick.AddListener(() => AnswerKick(false));
        kickPrompt.SetActive(false);
    }

    private void OnEnable()
    {
        Bind();
        passwordInput.text = string.Empty;
        nicknameInput.text = string.Empty;
        CloseKickPrompt();
        waiting = false;
        Refresh();
        Focus(string.IsNullOrEmpty(idInput.text) ? idInput : passwordInput);
    }

    private void OnDisable()
    {
        if (imeBlocked && Keyboard.current != null) Keyboard.current.SetIMEEnabled(true);
        imeBlocked = false;
        if (net != null) net.ConnectionChanged -= OnConnectionChanged;
        net = null;
        // Never keep the password around once the screen is gone.
        passwordInput.text = string.Empty;
        pendingPassword = null;
    }

    private void Bind()
    {
        auth = AuthSession.Instance;
        if (net == null && NetClient.Instance != null)
        {
            net = NetClient.Instance;
            net.ConnectionChanged += OnConnectionChanged;
        }
    }

    private void OnConnectionChanged(bool connected) => Refresh();

    /// <summary>Shows a notice (why the session ended) the next time the screen is visible.</summary>
    public void SetNotice(string notice)
    {
        message = notice;
        if (isActiveAndEnabled) Refresh();
    }

    // ---------- Input ----------

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;

        if (keyboard.escapeKey.wasPressedThisFrame && menu.EscHandledFrame != Time.frameCount)
        {
            if (KickPromptVisible) { menu.EscHandledFrame = Time.frameCount; AnswerKick(false); }
            else if (registerMode && !waiting) { menu.EscHandledFrame = Time.frameCount; SetMode(false); }
        }

        if (keyboard.tabKey.wasPressedThisFrame && !KickPromptVisible)
            MoveFocus(keyboard.shiftKey.isPressed ? -1 : 1);

        UpdateIme(keyboard);
    }

    /// <summary>
    /// D23: IME is off while the password field has focus, so a Korean (or other) IME cannot compose
    /// there; TMP would show the composition unmasked. TMP turns IME on again when another field activates.
    /// </summary>
    private void UpdateIme(Keyboard keyboard)
    {
        bool passwordFocused = passwordInput.isFocused;
        if (passwordFocused)
        {
            BaseInput input = EventSystem.current != null && EventSystem.current.currentInputModule != null
                ? EventSystem.current.currentInputModule.input : null;
            if (input != null && input.imeCompositionMode != IMECompositionMode.Off)
                input.imeCompositionMode = IMECompositionMode.Off;
        }
        if (passwordFocused != imeBlocked)
        {
            imeBlocked = passwordFocused;
            keyboard.SetIMEEnabled(!passwordFocused);
        }
    }

    /// <summary>Test hook: whether IME is currently blocked for the password field.</summary>
    public bool ImeBlocked => imeBlocked;

    private void MoveFocus(int step)
    {
        TMP_InputField[] fields = registerMode
            ? new[] { idInput, passwordInput, nicknameInput }
            : new[] { idInput, passwordInput };
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        int index = -1;
        for (int i = 0; i < fields.Length; i++)
            if (fields[i].gameObject == selected) index = i;
        int next = index < 0 ? 0 : (index + step + fields.Length) % fields.Length;
        Focus(fields[next]);
    }

    private static void Focus(TMP_InputField field)
    {
        if (!field.isActiveAndEnabled) return;
        field.Select();
        field.ActivateInputField();
    }

    // ---------- Modes and requests ----------

    private void SetMode(bool register)
    {
        if (waiting) return;
        registerMode = register;
        modeTitle.text = register ? "Register" : "Log in";
        MenuUi.SetLabel(primaryButton, register ? "Create account" : "Log in");
        MenuUi.SetLabel(secondaryButton, register ? "Back" : "Register");
        nicknameLabel.gameObject.SetActive(register);
        nicknameInput.gameObject.SetActive(register);
        if (!register) nicknameInput.text = string.Empty;
        // The buttons move down in register mode to make room for the nickname field.
        Move(primaryButton, register ? 760f : 640f);
        Move(secondaryButton, register ? 900f : 780f);
        message = null;
        Refresh();
        if (isActiveAndEnabled) Focus(string.IsNullOrEmpty(idInput.text) ? idInput : passwordInput);
    }

    private static void Move(Button button, float cy)
    {
        var rt = (RectTransform)button.transform;
        rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, -cy);
    }

    private void Submit()
    {
        Bind();
        if (waiting || KickPromptVisible || auth == null) return;
        string id = idInput.text;
        string password = passwordInput.text;

        if (!registerMode)
        {
            Login(id, password, false);
            return;
        }

        SetWaiting("Creating account...");
        auth.Register(id, password, nicknameInput.text, outcome =>
        {
            if (!outcome.Ok) { Done(outcome.Error); return; }
            // A70: register does not log in. Log in with the same ID and password.
            waiting = false;
            Login(id, password, false, "Account created. Logging in...");
        });
    }

    private void Login(string id, string password, bool kick, string progress = "Logging in...")
    {
        SetWaiting(progress);
        auth.Login(id, password, kick, outcome =>
        {
            if (outcome.Ok)
            {
                waiting = false;
                pendingPassword = null;
                passwordInput.text = string.Empty;
                if (registerMode) SetMode(false);
                message = null;
                menu.OnLoggedIn();
                return;
            }
            if (outcome.NeedsKickConfirm && !kick)
            {
                waiting = false;
                pendingId = id;
                pendingPassword = password;
                message = outcome.Error;
                Refresh();
                OpenKickPrompt();
                return;
            }
            Done(outcome.Error);
        });
    }

    private void AnswerKick(bool yes)
    {
        string id = pendingId, password = pendingPassword;
        CloseKickPrompt();
        if (yes && password != null) Login(id, password, true, "Disconnecting the other session...");
        else Done("Login cancelled.");
    }

    private void OpenKickPrompt()
    {
        kickPrompt.SetActive(true);
        kickPrompt.transform.SetAsLastSibling();
        EventSystem.current?.SetSelectedGameObject(kickNo.gameObject);
    }

    private void CloseKickPrompt()
    {
        if (kickPrompt != null) kickPrompt.SetActive(false);
        pendingId = null;
        pendingPassword = null;
    }

    private void SetWaiting(string text)
    {
        waiting = true;
        message = text;
        Refresh();
    }

    /// <summary>Shows a message without changing the waiting state (D23 refused character).</summary>
    private void ShowMessage(string text)
    {
        if (messageText == null) return; // Still building.
        message = text;
        Refresh();
    }

    private void Done(string text)
    {
        waiting = false;
        message = text;
        Refresh();
    }

    private void Refresh()
    {
        bool online = net != null && net.IsConnected;
        messageText.text = message ?? string.Empty;
        statusText.text = net == null ? "No network client in the scene."
            : online ? string.Empty
            : "Connecting to the server... (" + net.Endpoint + ")";
        bool idle = !waiting;
        primaryButton.interactable = idle;
        secondaryButton.interactable = idle;
        idInput.interactable = idle;
        passwordInput.interactable = idle;
        nicknameInput.interactable = idle;
    }

    // ---------- Agent test hooks ----------

    /// <summary>Test hook: fills the form and submits, as if typed (passwords never come from tracked files).</summary>
    public void DebugSubmit(bool register, string id, string password, string nickname)
    {
        SetMode(register);
        idInput.text = id;
        passwordInput.text = password;
        nicknameInput.text = nickname ?? string.Empty;
        Submit();
    }

    /// <summary>Test hook: answers the kick prompt.</summary>
    public void DebugAnswerKick(bool yes)
    {
        if (KickPromptVisible) AnswerKick(yes);
    }

    public string Describe() =>
        $"mode={(registerMode ? "register" : "login")} waiting={waiting} kickPrompt={KickPromptVisible} " +
        $"message=\"{messageText.text}\" status=\"{statusText.text}\" id=\"{idInput.text}\"";
}
