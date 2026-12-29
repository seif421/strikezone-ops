using Strikezone.Core;
using Strikezone.Modes;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Strikezone.UI
{
    public class MainMenuUI : MonoBehaviour
    {
        [Header("Optional UI Art Assets")]
        [SerializeField] private Sprite logoSprite;
        [SerializeField] private Sprite loadingBannerSprite;
        [SerializeField] private string combatSceneName = "OutpostVanguard";

        private GameModeType _selectedMode = GameModeType.ZombieSurvival;
        private TMP_InputField _callsignInput;
        private TMP_InputField _roomCodeInput;
        private TextMeshProUGUI _selectedModeSummaryText;
        private TextMeshProUGUI _roomStatusText;
        private GameObject _loadingOverlay;
        private NetworkBridge _networkBridge;

        private readonly Image[] _modeCardBgs = new Image[4];

        private void Start()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (FindFirstObjectByType<EventSystem>() == null)
            {
                GameObject es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<InputSystemUIInputModule>();
            }

            _networkBridge = FindFirstObjectByType<NetworkBridge>();
            if (_networkBridge == null)
            {
                _networkBridge = gameObject.AddComponent<NetworkBridge>();
            }

            // If launched directly from Web Portal with ?mode=... query param, auto-deploy straight into combat!
            if (_networkBridge.TryGetWebBootMode(out GameModeType bootMode))
            {
                PlayerPrefs.SetInt("STRIKEZONE_SELECTED_MODE", (int)bootMode);
                PlayerPrefs.Save();
                SceneManager.LoadScene(combatSceneName);
                return;
            }

            int savedMode = PlayerPrefs.GetInt("STRIKEZONE_SELECTED_MODE", 0);
            if (System.Enum.IsDefined(typeof(GameModeType), savedMode))
            {
                _selectedMode = (GameModeType)savedMode;
            }

            BuildMainMenuCanvas();
            SelectMode(_selectedMode);
        }

        public void AssignArtAssets(Sprite logo, Sprite loadingBanner)
        {
            logoSprite = logo;
            loadingBannerSprite = loadingBanner;
        }

        private void BuildMainMenuCanvas()
        {
            GameObject canvasObj = new GameObject("MainMenuCanvas");
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasObj.AddComponent<GraphicRaycaster>();
            Transform root = canvasObj.transform;

            // Subtle dark vignette backdrop leaving 3D tactical diorama visible behind
            HUDController.CreatePanel(root, "LeftCommandBackdrop", new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(390f, 0f), new Vector2(780f, 0f), new Color(0.03f, 0.05f, 0.07f, 0.88f));

            // Title / Logo Header
            if (logoSprite != null)
            {
                GameObject logoObj = HUDController.CreatePanel(root, "TitleLogoArt", new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(380f, -95f), new Vector2(540f, 120f), Color.white);
                Image logoImg = logoObj.GetComponent<Image>();
                logoImg.sprite = logoSprite;
                logoImg.preserveAspect = true;
            }
            else
            {
                GameObject titleBox = HUDController.CreatePanel(root, "TitleBlock", new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(390f, -88f), new Vector2(680f, 100f), new Color(0f, 0f, 0f, 0f));
                HUDController.CreateText(titleBox.transform, "TitleMain", "STRIKEZONE <color=#F5B041>: OPS</color>", 48,
                    FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(0f, 14f), new Vector2(660f, 58f), Color.white);
                HUDController.CreateText(titleBox.transform, "TitleSub", "TACTICAL COMBAT & WAVE SURVIVAL // OUTPOST VANGUARD", 15,
                    FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(0f, -26f), new Vector2(660f, 24f), new Color(0.6f, 0.76f, 0.88f));
            }

            // Operator Callsign Row
            GameObject profileCard = HUDController.CreatePanel(root, "OperatorCallsignCard", new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(390f, -185f), new Vector2(680f, 64f), new Color(0.08f, 0.11f, 0.15f, 0.95f));
            HUDController.CreateText(profileCard.transform, "CallsignLabel", "OPERATOR CALLSIGN:", 16,
                FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(-175f, 0f), new Vector2(280f, 36f), new Color(0.85f, 0.88f, 0.92f));
            _callsignInput = CreateInputField(profileCard.transform, "CallsignInput",
                PlayerPrefs.GetString("STRIKEZONE_CALLSIGN", "VANGUARD-1"), "ENTER CALLSIGN...", new Vector2(145f, 0f), new Vector2(330f, 42f));

            // 4 Game Mode Selection Cards
            string[] titles =
            {
                "01 // ZOMBIES: WAVE SURVIVAL",
                "02 // TEAM DEATHMATCH (5v5)",
                "03 // FREE-FOR-ALL (8 COMBATANTS)",
                "04 // CAPTURE THE FLAG (5v5)"
            };
            string[] subtitles =
            {
                "Escalating infected hordes, 950-pt Mystery Box, Wall-Buys, Pack-a-Punch & Power-Ups",
                "Alpha vs Bravo tactical squad warfare across Outpost Vanguard. First to 50 kills.",
                "Every operator for themselves. Drop-in tactical bots & players. First to 25 kills.",
                "Infiltrate enemy HQ, secure the flag & escort carrier home. First to 3 captures."
            };

            for (int i = 0; i < 4; i++)
            {
                int capturedIndex = i;
                float yPos = -275f - i * 94f;
                GameObject card = HUDController.CreatePanel(root, "ModeCard_" + i, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(390f, yPos), new Vector2(680f, 82f), new Color(0.09f, 0.12f, 0.16f, 0.95f));
                _modeCardBgs[i] = card.GetComponent<Image>();

                Button btn = card.AddComponent<Button>();
                btn.onClick.AddListener(() => SelectMode((GameModeType)capturedIndex));

                HUDController.CreateText(card.transform, "ModeTitle", titles[i], 20, FontStyles.Bold,
                    TextAlignmentOptions.Left, new Vector2(10f, 15f), new Vector2(630f, 28f), Color.white);
                HUDController.CreateText(card.transform, "ModeDesc", subtitles[i], 14, FontStyles.Normal,
                    TextAlignmentOptions.Left, new Vector2(10f, -15f), new Vector2(630f, 24f), new Color(0.7f, 0.76f, 0.82f));
            }

            // Multiplayer 6-Char Room Code Bar (Supabase Realtime + Drop-In Bots)
            GameObject mpCard = HUDController.CreatePanel(root, "MultiplayerLobbyCard", new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(390f, -685f), new Vector2(680f, 118f), new Color(0.07f, 0.1f, 0.14f, 0.96f));
            HUDController.CreateText(mpCard.transform, "MpHeader", "ONLINE SQUAD ROOM (6-CHAR CODE + DROP-IN AI BOTS)", 15,
                FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(-10f, 36f), new Vector2(640f, 24f), new Color(0.35f, 0.85f, 1f));

            HUDController.CreateButton(mpCard.transform, "CREATE ROOM", new Vector2(-225f, -6f), new Vector2(190f, 42f), HandleCreateRoom);
            _roomCodeInput = CreateInputField(mpCard.transform, "RoomCodeInput", "", "6-CHAR CODE", new Vector2(10f, -6f), new Vector2(220f, 42f));
            HUDController.CreateButton(mpCard.transform, "JOIN ROOM", new Vector2(230f, -6f), new Vector2(180f, 42f), HandleJoinRoom);

            _roomStatusText = HUDController.CreateText(mpCard.transform, "RoomStatus", "STATUS: READY FOR SOLO OR SQUAD DEPLOYMENT", 13,
                FontStyles.Normal, TextAlignmentOptions.Left, new Vector2(-10f, -44f), new Vector2(640f, 20f), new Color(0.62f, 0.74f, 0.8f));

            // Selected Mode Summary + Primary DEPLOY CTA
            _selectedModeSummaryText = HUDController.CreateText(root, "SelectedModeSummary",
                "SELECTED: ZOMBIES WAVE SURVIVAL // OUTPOST VANGUARD", 17, FontStyles.Bold, TextAlignmentOptions.Left,
                Vector2.zero, new Vector2(680f, 28f), new Color(0.95f, 0.78f, 0.25f));
            RectTransform sumRt = _selectedModeSummaryText.rectTransform;
            sumRt.anchorMin = new Vector2(0f, 1f);
            sumRt.anchorMax = new Vector2(0f, 1f);
            sumRt.anchoredPosition = new Vector2(390f, -778f);

            Button deployBtn = HUDController.CreateButton(root, "DEPLOY TO OUTPOST VANGUARD  ►", Vector2.zero, new Vector2(680f, 68f), HandleDeployClicked);
            RectTransform deployRt = deployBtn.GetComponent<RectTransform>();
            deployRt.anchorMin = new Vector2(0f, 1f);
            deployRt.anchorMax = new Vector2(0f, 1f);
            deployRt.anchoredPosition = new Vector2(390f, -842f);
            deployBtn.GetComponent<Image>().color = new Color(0.86f, 0.54f, 0.12f, 1f);

            // Right-Side Arsenal & Controls Reference Card
            GameObject intelCard = HUDController.CreatePanel(root, "TacticalIntelCard", new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-310f, 210f), new Vector2(540f, 350f), new Color(0.04f, 0.06f, 0.09f, 0.84f));
            HUDController.CreateText(intelCard.transform, "IntelHeader", "ARSENAL & CONTROLS BRIEFING", 20,
                FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(0f, 138f), new Vector2(490f, 30f), new Color(0.95f, 0.78f, 0.25f));
            HUDController.CreateText(intelCard.transform, "IntelBody",
                "<b>LOADOUT:</b> M4A1 Tactical • MP5-SD • M870 Breacher (8-Pellet)\n" +
                "M24 Marksman (Mil-Dot Scope) • M1911 Tactical • M67 Frag\n\n" +
                "<b>DUAL CAMERA:</b> Smooth First-Person POV + Instant <b>[V]</b> 3rd-Person OTS\n\n" +
                "<b>CONTROLS:</b>\n" +
                "• <b>WASD</b> Move  |  <b>Shift</b> Sprint  |  <b>C / Ctrl</b> Crouch  |  <b>Space</b> Jump\n" +
                "• <b>LMB</b> Fire  |  <b>RMB</b> ADS / Sniper Scope  |  <b>R</b> Reload  |  <b>1-5</b> Weapons\n" +
                "• <b>G</b> Throw M67 Frag  |  <b>F</b> Interact (Wall-Buy / Box / Pack-a-Punch)\n" +
                "• <b>Tab</b> Live Scoreboard  |  <b>Esc</b> Tactical Pause & Sensitivity",
                15, FontStyles.Normal, TextAlignmentOptions.TopLeft, new Vector2(0f, -18f), new Vector2(490f, 270f), new Color(0.85f, 0.89f, 0.93f));

            // Loading Banner Overlay
            _loadingOverlay = HUDController.CreatePanel(root, "DeploymentLoadingOverlay", Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero, new Color(0.03f, 0.04f, 0.06f, 0.98f));
            if (loadingBannerSprite != null)
            {
                Image bg = _loadingOverlay.GetComponent<Image>();
                bg.sprite = loadingBannerSprite;
                bg.color = new Color(0.65f, 0.65f, 0.65f, 1f);
            }
            HUDController.CreateText(_loadingOverlay.transform, "LoadingTitle", "DEPLOYING TO OUTPOST VANGUARD...", 36,
                FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, new Vector2(900f, 60f), new Color(0.95f, 0.78f, 0.25f));
            _loadingOverlay.SetActive(false);
        }

        private void SelectMode(GameModeType mode)
        {
            _selectedMode = mode;
            PlayerPrefs.SetInt("STRIKEZONE_SELECTED_MODE", (int)mode);

            for (int i = 0; i < _modeCardBgs.Length; i++)
            {
                if (_modeCardBgs[i] == null) continue;
                bool active = i == (int)mode;
                _modeCardBgs[i].color = active
                    ? new Color(0.24f, 0.19f, 0.08f, 0.98f)
                    : new Color(0.09f, 0.12f, 0.16f, 0.92f);
            }

            if (_selectedModeSummaryText != null)
            {
                _selectedModeSummaryText.text = $"ACTIVE BRIEFING: {mode.ToString().ToUpperInvariant()} // MAP: OUTPOST VANGUARD";
            }
        }

        private void HandleCreateRoom()
        {
            SaveCallsign();
            string code = _networkBridge.CreateRoom(_callsignInput.text, _selectedMode);
            if (_roomCodeInput != null) _roomCodeInput.text = code;
            if (_roomStatusText != null) _roomStatusText.text = $"ROOM CREATED: <color=#4ADE80><b>{code}</b></color> — SHARE CODE OR DEPLOY WITH BOTS";
        }

        private void HandleJoinRoom()
        {
            SaveCallsign();
            string code = _roomCodeInput != null ? _roomCodeInput.text.Trim().ToUpperInvariant() : "";
            if (code.Length != 6)
            {
                if (_roomStatusText != null) _roomStatusText.text = "<color=#F87171>ENTER A VALID 6-CHARACTER ROOM CODE</color>";
                return;
            }

            _networkBridge.JoinRoom(code, _callsignInput.text);
            if (_roomStatusText != null) _roomStatusText.text = $"CONNECTED TO ROOM <color=#4ADE80><b>{code}</b></color> — CLICK DEPLOY!";
        }

        private void HandleDeployClicked()
        {
            SaveCallsign();
            PlayerPrefs.SetInt("STRIKEZONE_SELECTED_MODE", (int)_selectedMode);
            PlayerPrefs.Save();

            if (_loadingOverlay != null) _loadingOverlay.SetActive(true);
            SceneManager.LoadScene(combatSceneName);
        }

        private void SaveCallsign()
        {
            string cs = _callsignInput != null && !string.IsNullOrWhiteSpace(_callsignInput.text)
                ? _callsignInput.text.Trim().ToUpperInvariant()
                : "VANGUARD-1";
            PlayerPrefs.SetString("STRIKEZONE_CALLSIGN", cs);
        }

        private static TMP_InputField CreateInputField(Transform parent, string name, string initialValue, string placeholder, Vector2 pos, Vector2 size)
        {
            GameObject box = HUDController.CreatePanel(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size, new Color(0.04f, 0.06f, 0.08f, 1f));

            GameObject textArea = new GameObject("TextArea", typeof(RectTransform));
            textArea.transform.SetParent(box.transform, false);
            RectTransform taRt = textArea.GetComponent<RectTransform>();
            taRt.anchorMin = Vector2.zero;
            taRt.anchorMax = Vector2.one;
            taRt.offsetMin = new Vector2(12f, 4f);
            taRt.offsetMax = new Vector2(-12f, -4f);

            TextMeshProUGUI phTmp = HUDController.CreateText(textArea.transform, "Placeholder", placeholder, 16, FontStyles.Italic, TextAlignmentOptions.Left, Vector2.zero, size - new Vector2(24f, 8f), new Color(0.45f, 0.5f, 0.55f));
            TextMeshProUGUI valTmp = HUDController.CreateText(textArea.transform, "Text", initialValue, 17, FontStyles.Bold, TextAlignmentOptions.Left, Vector2.zero, size - new Vector2(24f, 8f), Color.white);

            TMP_InputField input = box.AddComponent<TMP_InputField>();
            input.textViewport = taRt;
            input.textComponent = valTmp;
            input.placeholder = phTmp;
            input.text = initialValue;
            input.characterLimit = 16;
            return input;
        }
    }
}
