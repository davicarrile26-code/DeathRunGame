using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[DefaultExecutionOrder(-10000)]
public sealed class DeathRunMobileBootstrap : MonoBehaviour
{
    public static string CurrentNickname { get; private set; }

    private LanNetworkManager _network;
    private Canvas _canvas;
    private GameObject _loginBackdrop;
    private GameObject _lobbyBackdrop;
    private RectTransform _loginPanel;
    private RectTransform _lobbyPanel;
    private InputField _nicknameInput;
    private InputField _passwordInput;
    private InputField _roomNameInput;
    private InputField _ipInput;
    private Text _loginMessage;
    private Text _statusLabel;
    private GameObject _lanButton;
    private GameObject _nicknameLabel;
    private readonly List<GameObject> _roomButtons = new List<GameObject>();
    private string _lastRoomSignature;
    private float _nextRoomRefresh;
    private Font _font;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateServices()
    {
        if (FindObjectOfType<DeathRunMobileBootstrap>() != null)
            return;

        GameObject root = new GameObject("DeathRunMobileServices");
        DontDestroyOnLoad(root);
        root.AddComponent<DeathRunMobileBootstrap>();
    }

    private void Awake()
    {
        Application.targetFrameRate = 60;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        _network = gameObject.AddComponent<LanNetworkManager>();
        _font = Resources.GetBuiltinResource<Font>("Arial.ttf");

        EnsureEventSystem();
        BuildCanvas();
        BuildLoginPanel();
        BuildLobbyPanel();
        BuildFloatingControls();

        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void Update()
    {
        EnsureEventSystem();

        if (_statusLabel != null && _network != null)
            _statusLabel.text = _network.Status;

        if (_lobbyPanel != null && _lobbyPanel.gameObject.activeSelf &&
            Time.unscaledTime >= _nextRoomRefresh)
        {
            _nextRoomRefresh = Time.unscaledTime + 0.75f;
            RefreshRoomButtons();
        }
    }

    private void EnsureEventSystem()
    {
        if (EventSystem.current != null)
            return;

        GameObject eventSystem = new GameObject(
            "DeathRunEventSystem",
            typeof(EventSystem),
            typeof(StandaloneInputModule));
        DontDestroyOnLoad(eventSystem);
    }

    private void BuildCanvas()
    {
        GameObject canvasObject = new GameObject(
            "DeathRunMobileUI",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);

        _canvas = canvasObject.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 32000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        _loginBackdrop = CreateBackdrop("LoginBackdrop", new Color(0.015f, 0.02f, 0.03f, 0.82f));
    }

    private void BuildLoginPanel()
    {
        _loginPanel = CreatePanel("LocalLoginPanel", new Vector2(820f, 740f), true);

        CreateText(_loginPanel, "DEATHRUN", new Vector2(760f, 75f),
            new Vector2(0f, 255f), 56, Color.white, TextAnchor.MiddleCenter);
        CreateText(_loginPanel,
            LocalIdentityStore.HasAccount
                ? "Entre com seu perfil salvo neste aparelho"
                : "Crie seu perfil local para jogar",
            new Vector2(760f, 60f), new Vector2(0f, 180f),
            24, new Color(0.82f, 0.84f, 0.88f), TextAnchor.MiddleCenter);

        _nicknameInput = CreateInputField(
            _loginPanel, "Nickname", new Vector2(620f, 78f),
            new Vector2(0f, 75f), InputField.ContentType.Standard, 16);
        _passwordInput = CreateInputField(
            _loginPanel, "Senha", new Vector2(620f, 78f),
            new Vector2(0f, -25f), InputField.ContentType.Password, 64);

        if (LocalIdentityStore.HasAccount)
        {
            _nicknameInput.text = LocalIdentityStore.SavedNickname;
            CreateButton(_loginPanel, "ENTRAR", new Vector2(620f, 82f),
                new Vector2(0f, -145f), Login, true);
        }
        else
        {
            CreateButton(_loginPanel, "CRIAR PERFIL LOCAL", new Vector2(620f, 82f),
                new Vector2(0f, -145f), Register, true);
        }

        _loginMessage = CreateText(_loginPanel,
            "Seu cadastro fica salvo somente neste aparelho.",
            new Vector2(760f, 75f), new Vector2(0f, -260f),
            21, new Color(0.75f, 0.77f, 0.82f), TextAnchor.MiddleCenter);
    }

    private void BuildLobbyPanel()
    {
        _lobbyBackdrop = CreateBackdrop("LobbyBackdrop", new Color(0.015f, 0.02f, 0.03f, 0.78f));
        _lobbyBackdrop.SetActive(false);
        _lobbyPanel = CreatePanel("LanLobbyPanel", new Vector2(1580f, 940f), true);
        _lobbyPanel.gameObject.SetActive(false);

        CreateText(_lobbyPanel, "MULTIPLAYER LOCAL", new Vector2(1450f, 75f),
            new Vector2(0f, 400f), 46, Color.white, TextAnchor.MiddleCenter);
        CreateText(_lobbyPanel,
            "Crie uma sala ou entre com alguem conectado a mesma rede Wi-Fi.",
            new Vector2(1400f, 60f), new Vector2(0f, 335f),
            22, new Color(0.82f, 0.84f, 0.88f), TextAnchor.MiddleCenter);

        _roomNameInput = CreateInputField(
            _lobbyPanel, "Nome da sala", new Vector2(630f, 76f),
            new Vector2(-360f, 220f), InputField.ContentType.Standard, 24);
        _roomNameInput.text = "Sala de " + (CurrentNickname ?? "Jogador");

        CreateButton(_lobbyPanel, "CRIAR SALA (HOST)", new Vector2(630f, 76f),
            new Vector2(-360f, 125f), CreateHost, true);
        CreateButton(_lobbyPanel, "PROCURAR SALAS NA REDE", new Vector2(630f, 76f),
            new Vector2(-360f, 30f), SearchRooms, false);
        CreateText(_lobbyPanel,
            "O host vera o IP local ao criar a sala. Se a busca falhar, use o IP manual.",
            new Vector2(650f, 100f), new Vector2(-360f, -100f),
            22, new Color(0.72f, 0.75f, 0.8f), TextAnchor.MiddleCenter);

        CreateText(_lobbyPanel, "SALAS ENCONTRADAS", new Vector2(680f, 55f),
            new Vector2(390f, 275f), 25, Color.white, TextAnchor.MiddleLeft);

        _ipInput = CreateInputField(
            _lobbyPanel, "IP local do host (ex.: 192.168.0.10)",
            new Vector2(670f, 76f), new Vector2(390f, -170f),
            InputField.ContentType.Standard, 48);

        CreateButton(_lobbyPanel, "CONECTAR PELO IP", new Vector2(670f, 76f),
            new Vector2(390f, -260f), JoinByIp, true);

        _statusLabel = CreateText(_lobbyPanel, "Desconectado",
            new Vector2(1360f, 70f), new Vector2(0f, -355f),
            22, new Color(1f, 0.76f, 0.35f), TextAnchor.MiddleCenter);

        CreateButton(_lobbyPanel, "DESCONECTAR", new Vector2(350f, 68f),
            new Vector2(-350f, -420f), Disconnect, false);
        CreateButton(_lobbyPanel, "FECHAR", new Vector2(350f, 68f),
            new Vector2(350f, -420f), CloseLobby, false);
    }

    private void BuildFloatingControls()
    {
        _lanButton = CreateButton(_canvas.transform, "LAN", new Vector2(190f, 78f),
            new Vector2(-125f, 120f), OpenLobby, true);
        RectTransform lanRect = _lanButton.GetComponent<RectTransform>();
        lanRect.anchorMin = new Vector2(1f, 0f);
        lanRect.anchorMax = new Vector2(1f, 0f);
        lanRect.pivot = new Vector2(1f, 0f);
        lanRect.anchoredPosition = new Vector2(-28f, 28f);
        _lanButton.SetActive(false);

        _nicknameLabel = CreateText(_canvas.transform,
            string.Empty, new Vector2(420f, 55f),
            new Vector2(20f, -24f), 24, Color.white,
            TextAnchor.MiddleLeft).gameObject;
        RectTransform nameRect = _nicknameLabel.GetComponent<RectTransform>();
        nameRect.anchorMin = new Vector2(0f, 1f);
        nameRect.anchorMax = new Vector2(0f, 1f);
        nameRect.pivot = new Vector2(0f, 1f);
        nameRect.anchoredPosition = new Vector2(28f, -20f);
        _nicknameLabel.SetActive(false);
    }

    private GameObject CreateBackdrop(string name, Color color)
    {
        GameObject backdrop = new GameObject(name, typeof(RectTransform), typeof(Image));
        backdrop.transform.SetParent(_canvas.transform, false);

        RectTransform rect = backdrop.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        Image image = backdrop.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = true;
        return backdrop;
    }

    private RectTransform CreatePanel(string name, Vector2 size, bool active)
    {
        GameObject panel = new GameObject(name, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(_canvas.transform, false);

        RectTransform rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = Vector2.zero;

        Image image = panel.GetComponent<Image>();
        image.color = new Color(0.055f, 0.065f, 0.085f, 0.97f);
        panel.SetActive(active);
        return rect;
    }

    private Text CreateText(
        Transform parent, string value, Vector2 size, Vector2 position,
        int fontSize, Color color, TextAnchor alignment)
    {
        GameObject label = new GameObject("Text", typeof(RectTransform), typeof(Text));
        label.transform.SetParent(parent, false);

        RectTransform rect = label.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;

        Text text = label.GetComponent<Text>();
        text.font = _font;
        text.text = value;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private InputField CreateInputField(
        Transform parent, string placeholderText, Vector2 size, Vector2 position,
        InputField.ContentType contentType, int characterLimit)
    {
        GameObject fieldObject = new GameObject(
            "Input_" + placeholderText,
            typeof(RectTransform), typeof(Image), typeof(InputField));
        fieldObject.transform.SetParent(parent, false);

        RectTransform rect = fieldObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;

        Image background = fieldObject.GetComponent<Image>();
        background.color = new Color(0.13f, 0.15f, 0.19f, 1f);

        InputField input = fieldObject.GetComponent<InputField>();
        input.targetGraphic = background;
        input.contentType = contentType;
        input.characterLimit = characterLimit;
        input.lineType = InputField.LineType.SingleLine;

        Text valueText = CreateText(
            fieldObject.transform, string.Empty,
            new Vector2(size.x - 32f, size.y - 12f),
            Vector2.zero, 29, Color.white, TextAnchor.MiddleLeft);
        valueText.alignment = TextAnchor.MiddleLeft;

        Text placeholder = CreateText(
            fieldObject.transform, placeholderText,
            new Vector2(size.x - 32f, size.y - 12f),
            Vector2.zero, 27, new Color(0.62f, 0.65f, 0.7f),
            TextAnchor.MiddleLeft);
        placeholder.alignment = TextAnchor.MiddleLeft;

        input.textComponent = valueText;
        input.placeholder = placeholder;
        input.ForceLabelUpdate();
        return input;
    }

    private GameObject CreateButton(
        Transform parent, string caption, Vector2 size, Vector2 position,
        UnityEngine.Events.UnityAction action, bool accent)
    {
        GameObject buttonObject = new GameObject(
            "Button_" + caption, typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(parent, false);

        RectTransform rect = buttonObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;

        Image image = buttonObject.GetComponent<Image>();
        image.color = accent
            ? new Color(0.88f, 0.27f, 0.08f, 1f)
            : new Color(0.20f, 0.23f, 0.29f, 1f);

        Button button = buttonObject.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);

        Text label = CreateText(buttonObject.transform, caption,
            new Vector2(size.x - 24f, size.y - 8f), Vector2.zero,
            28, Color.white, TextAnchor.MiddleCenter);
        label.fontStyle = FontStyle.Bold;

        return buttonObject;
    }

    private void Login()
    {
        string error;
        if (!LocalIdentityStore.Login(
            _nicknameInput.text, _passwordInput.text, out error))
        {
            _loginMessage.text = error;
            _loginMessage.color = new Color(1f, 0.55f, 0.4f);
            return;
        }

        CurrentNickname = LocalIdentityStore.SavedNickname;
        EnterMainMenu();
    }

    private void Register()
    {
        string error;
        if (!LocalIdentityStore.Register(
            _nicknameInput.text, _passwordInput.text, out error))
        {
            _loginMessage.text = error;
            _loginMessage.color = new Color(1f, 0.55f, 0.4f);
            return;
        }

        CurrentNickname = LocalIdentityStore.SavedNickname;
        EnterMainMenu();
    }

    private void EnterMainMenu()
    {
        _loginPanel.gameObject.SetActive(false);
        _loginBackdrop.SetActive(false);
        _lanButton.SetActive(true);
        _nicknameLabel.SetActive(true);
        _nicknameLabel.GetComponent<Text>().text = "JOGADOR: " + CurrentNickname;
    }

    private void OpenLobby()
    {
        _lobbyBackdrop.SetActive(true);
        _lobbyPanel.gameObject.SetActive(true);
        _lanButton.SetActive(false);
        _lastRoomSignature = null;
        RefreshRoomButtons();
    }

    private void CloseLobby()
    {
        _lobbyPanel.gameObject.SetActive(false);
        _lobbyBackdrop.SetActive(false);
        _lanButton.SetActive(true);
    }

    private void CreateHost()
    {
        _network.StartHost(_roomNameInput.text, CurrentNickname);
    }

    private void SearchRooms()
    {
        _network.StartDiscovery();
        _lastRoomSignature = string.Empty;
        RefreshRoomButtons();
    }

    private void JoinByIp()
    {
        _network.Join(_ipInput.text, CurrentNickname);
    }

    private void Disconnect()
    {
        _network.Disconnect();
    }

    private void RefreshRoomButtons()
    {
        List<LanRoomInfo> rooms = _network.GetDiscoveredRooms();
        string signature = string.Join("|",
            rooms.Select(room => room.DisplayName).ToArray());

        if (signature == _lastRoomSignature)
            return;

        _lastRoomSignature = signature;

        foreach (GameObject oldButton in _roomButtons)
        {
            if (oldButton != null)
                Destroy(oldButton);
        }
        _roomButtons.Clear();

        int count = Mathf.Min(rooms.Count, 4);
        for (int i = 0; i < count; i++)
        {
            LanRoomInfo room = rooms[i];
            GameObject roomButton = CreateButton(
                _lobbyPanel, room.DisplayName,
                new Vector2(670f, 68f),
                new Vector2(390f, 190f - i * 78f),
                () => _network.Join(room.ipAddress, CurrentNickname),
                false);
            _roomButtons.Add(roomButton);
        }

        if (count == 0)
        {
            CreateRoomHint();
        }
    }

    private void CreateRoomHint()
    {
        GameObject hintObject = new GameObject(
            "NoRoomsHint", typeof(RectTransform), typeof(Text));
        hintObject.transform.SetParent(_lobbyPanel, false);

        RectTransform rect = hintObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(670f, 65f);
        rect.anchoredPosition = new Vector2(390f, 190f);

        Text text = hintObject.GetComponent<Text>();
        text.font = _font;
        text.fontSize = 22;
        text.color = new Color(0.72f, 0.75f, 0.8f);
        text.alignment = TextAnchor.MiddleCenter;
        text.text = "Nenhuma sala encontrada. Tente procurar novamente ou use o IP.";
        _roomButtons.Add(hintObject);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (_loginPanel != null && LocalIdentityStore.HasAccount &&
            !string.IsNullOrEmpty(CurrentNickname))
            _loginPanel.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (_network != null)
            _network.Disconnect();
    }
}
