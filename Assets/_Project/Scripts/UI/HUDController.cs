using System.Collections.Generic;
using Strikezone.Core;
using Strikezone.Modes;
using Strikezone.Player;
using Strikezone.Weapons;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Strikezone.UI
{
    public class HUDController : MonoBehaviour
    {
        [Header("Optional Pre-Assigned Art")]
        [SerializeField] private Sprite sniperScopeSprite;
        [SerializeField] private Canvas rootCanvas;

        private PlayerController _player;
        private GameModeManager _modeManager;

        // HUD Widgets
        private RectTransform _crosshairRoot;
        private RectTransform[] _crosshairPips;
        private GameObject _sniperScopeOverlay;
        private CanvasGroup _hitmarkerGroup;
        private Image[] _hitmarkerTicks;
        private Image _damageFlashOverlay;

        private Image _healthFillBar;
        private TextMeshProUGUI _healthValueText;
        private TextMeshProUGUI _callsignAndCamText;

        private TextMeshProUGUI _weaponNameText;
        private TextMeshProUGUI _ammoCountText;
        private TextMeshProUGUI _grenadeAndSlotsText;
        private Image _weaponSilhouetteImage;

        private TextMeshProUGUI _modeHeaderText;
        private TextMeshProUGUI _modeSubHeaderText;
        private TextMeshProUGUI _announcementBannerText;
        private CanvasGroup _announcementGroup;
        private TextMeshProUGUI _interactPromptText;
        private GameObject _interactPromptPanel;
        private TextMeshProUGUI _killFeedText;

        private GameObject _pausePanel;
        private TextMeshProUGUI _pauseTitleText;
        private Slider _sensSlider;
        private Slider _volSlider;

        private float _hitmarkerTimer;
        private float _damageFlashAlpha;
        private float _announcementTimer;

        private struct KillFeedLine
        {
            public string Text;
            public float ExpireTime;
        }

        private readonly List<KillFeedLine> _killFeedLines = new List<KillFeedLine>();

        private void Start()
        {
            EnsureEventSystem();
            BuildHudIfNeeded();
            BindGameplayEvents();
        }

        private void OnDestroy()
        {
            UnbindGameplayEvents();
        }

        public void SetSniperScopeSprite(Sprite scopeSprite)
        {
            sniperScopeSprite = scopeSprite;
        }

        private void EnsureEventSystem()
        {
            if (FindFirstObjectByType<EventSystem>() == null)
            {
                GameObject es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<InputSystemUIInputModule>();
            }
        }

        private void BindGameplayEvents()
        {
            _modeManager = GameModeManager.Instance != null ? GameModeManager.Instance : FindFirstObjectByType<GameModeManager>();
            _player = _modeManager != null && _modeManager.LocalPlayer != null
                ? _modeManager.LocalPlayer
                : FindFirstObjectByType<PlayerController>();

            if (_player != null)
            {
                _player.OnPauseToggled += HandlePauseToggled;
                if (_player.Health != null)
                {
                    _player.Health.OnHealthChanged += HandleHealthChanged;
                    _player.Health.OnDamaged += HandlePlayerDamaged;
                    HandleHealthChanged(_player.Health.CurrentHealth, _player.Health.MaxHealth);
                }

                if (_player.WeaponController != null)
                {
                    _player.WeaponController.OnWeaponChanged += HandleWeaponChanged;
                    _player.WeaponController.OnAmmoChanged += HandleAmmoChanged;
                    _player.WeaponController.OnHitConfirmed += HandleHitConfirmed;

                    if (_player.WeaponController.CurrentSlot != null)
                    {
                        HandleWeaponChanged(_player.WeaponController.CurrentSlot, _player.WeaponController.ActiveSlotIndex);
                        HandleAmmoChanged(_player.WeaponController.CurrentSlot.CurrentMag, _player.WeaponController.CurrentSlot.ReserveAmmo);
                    }
                }

                if (_player.GrenadeThrower != null)
                {
                    _player.GrenadeThrower.OnGrenadeCountChanged += HandleGrenadesChanged;
                }
            }

            if (_modeManager != null)
            {
                _modeManager.OnKillFeedEntry += HandleKillFeed;
                _modeManager.OnRadioAnnouncement += ShowAnnouncement;
                _modeManager.OnMatchEnded += HandleMatchEnded;
            }
        }

        private void UnbindGameplayEvents()
        {
            if (_player != null)
            {
                _player.OnPauseToggled -= HandlePauseToggled;
                if (_player.Health != null)
                {
                    _player.Health.OnHealthChanged -= HandleHealthChanged;
                    _player.Health.OnDamaged -= HandlePlayerDamaged;
                }
                if (_player.WeaponController != null)
                {
                    _player.WeaponController.OnWeaponChanged -= HandleWeaponChanged;
                    _player.WeaponController.OnAmmoChanged -= HandleAmmoChanged;
                    _player.WeaponController.OnHitConfirmed -= HandleHitConfirmed;
                }
                if (_player.GrenadeThrower != null)
                {
                    _player.GrenadeThrower.OnGrenadeCountChanged -= HandleGrenadesChanged;
                }
            }

            if (_modeManager != null)
            {
                _modeManager.OnKillFeedEntry -= HandleKillFeed;
                _modeManager.OnRadioAnnouncement -= ShowAnnouncement;
                _modeManager.OnMatchEnded -= HandleMatchEnded;
            }
        }

        private void Update()
        {
            if (_player == null && GameModeManager.Instance != null)
            {
                BindGameplayEvents();
            }

            UpdateCrosshairAndScope();
            UpdateHitmarkerAndDamageFlash();
            UpdateModeBanner();
            UpdateInteractionPrompt();
            UpdateKillFeed();
            UpdatePlayerStatusFooter();
        }

        private void UpdateCrosshairAndScope()
        {
            if (_player == null) return;

            bool scopeActive = _player.CameraSwitcher != null && _player.CameraSwitcher.IsSniperScopeVisible;
            if (_sniperScopeOverlay != null && _sniperScopeOverlay.activeSelf != scopeActive)
            {
                _sniperScopeOverlay.SetActive(scopeActive);
            }

            if (_crosshairRoot != null)
            {
                bool showCrosshair = !_player.IsPaused && _player.Health.IsAlive && !scopeActive && !(_player.IsAds && !_player.CameraSwitcher.IsThirdPerson);
                _crosshairRoot.gameObject.SetActive(showCrosshair);

                if (showCrosshair && _crosshairPips != null && _crosshairPips.Length == 4)
                {
                    float spread = _player.WeaponController != null ? _player.WeaponController.CurrentSpreadDegrees : 1.5f;
                    float offset = Mathf.Clamp(10f + spread * 5.5f, 9f, 52f);
                    _crosshairPips[0].anchoredPosition = new Vector2(0f, offset);
                    _crosshairPips[1].anchoredPosition = new Vector2(0f, -offset);
                    _crosshairPips[2].anchoredPosition = new Vector2(-offset, 0f);
                    _crosshairPips[3].anchoredPosition = new Vector2(offset, 0f);
                }
            }
        }

        private void UpdateHitmarkerAndDamageFlash()
        {
            if (_hitmarkerGroup != null)
            {
                if (_hitmarkerTimer > 0f)
                {
                    _hitmarkerTimer -= Time.deltaTime;
                    _hitmarkerGroup.alpha = Mathf.Clamp01(_hitmarkerTimer / 0.12f);
                }
                else
                {
                    _hitmarkerGroup.alpha = 0f;
                }
            }

            if (_damageFlashOverlay != null)
            {
                float lowHpPulse = 0f;
                if (_player != null && _player.Health != null && _player.Health.IsAlive && _player.Health.NormalizedHealth < 0.35f)
                {
                    lowHpPulse = (0.35f - _player.Health.NormalizedHealth) * (0.55f + 0.35f * Mathf.Sin(Time.time * 7f));
                }

                _damageFlashAlpha = Mathf.MoveTowards(_damageFlashAlpha, 0f, Time.deltaTime * 1.4f);
                float alpha = Mathf.Clamp01(Mathf.Max(_damageFlashAlpha, lowHpPulse));
                _damageFlashOverlay.color = new Color(0.75f, 0.04f, 0.04f, alpha * 0.48f);
            }

            if (_announcementGroup != null)
            {
                if (_announcementTimer > 0f)
                {
                    _announcementTimer -= Time.deltaTime;
                    _announcementGroup.alpha = Mathf.Clamp01(_announcementTimer);
                }
                else
                {
                    _announcementGroup.alpha = 0f;
                }
            }
        }

        private void UpdateModeBanner()
        {
            if (_modeManager == null || _modeHeaderText == null) return;

            switch (_modeManager.ActiveMode)
            {
                case GameModeType.ZombieSurvival:
                    ZombieSurvivalMode zm = _modeManager.ZombieMode;
                    if (zm != null)
                    {
                        _modeHeaderText.text = $"ZOMBIES // WAVE {zm.CurrentWave:00}   |   {zm.Points:N0} PTS";
                        string buffs = "";
                        if (zm.IsDoublePointsActive) buffs += $" [2X POINTS {zm.DoublePointsRemaining:0}s]";
                        if (zm.IsInstaKillActive) buffs += $" [INSTA-KILL {zm.InstaKillRemaining:0}s]";
                        _modeSubHeaderText.text = $"HOSTILES REMAINING: {zm.ActiveZombieCount}{buffs}";
                    }
                    break;

                case GameModeType.TeamDeathmatch:
                    TeamDeathmatchMode tdm = _modeManager.TdmMode;
                    if (tdm != null)
                    {
                        _modeHeaderText.text = $"ALPHA  {tdm.AlphaKills:00}   —   TDM ({tdm.TargetKillsToWin})   —   {tdm.BravoKills:00}  BRAVO";
                        _modeSubHeaderText.text = "OUTPOST VANGUARD // 5v5 TACTICAL";
                    }
                    break;

                case GameModeType.FreeForAll:
                    FreeForAllMode ffa = _modeManager.FfaMode;
                    int myKills = _modeManager.LocalRecord != null ? _modeManager.LocalRecord.Kills : 0;
                    if (ffa != null)
                    {
                        _modeHeaderText.text = $"YOU: {myKills:00}   —   FFA (FIRST TO {ffa.TargetKillsToWin})   —   LEADER: {ffa.LeaderCallsign} ({ffa.LeaderKills:00})";
                        _modeSubHeaderText.text = "8 COMBATANTS // NO ALLIES";
                    }
                    break;

                case GameModeType.CaptureTheFlag:
                    CaptureTheFlagMode ctf = _modeManager.CtfMode;
                    if (ctf != null)
                    {
                        _modeHeaderText.text = $"ALPHA  {ctf.AlphaCaptures}   —   CTF (FIRST TO {ctf.CapturesToWin})   —   {ctf.BravoCaptures}  BRAVO";
                        _modeSubHeaderText.text = ctf.GetCarrierSummaryText();
                    }
                    break;
            }
        }

        private void UpdateInteractionPrompt()
        {
            if (_player == null || _interactPromptPanel == null || _interactPromptText == null) return;
            string prompt = _player.CurrentInteractPrompt;
            bool hasPrompt = !string.IsNullOrEmpty(prompt);
            if (_interactPromptPanel.activeSelf != hasPrompt)
            {
                _interactPromptPanel.SetActive(hasPrompt);
            }
            if (hasPrompt)
            {
                _interactPromptText.text = prompt;
            }
        }

        private void UpdateKillFeed()
        {
            if (_killFeedText == null || _killFeedLines.Count == 0) return;

            bool changed = false;
            for (int i = _killFeedLines.Count - 1; i >= 0; i--)
            {
                if (Time.time >= _killFeedLines[i].ExpireTime)
                {
                    _killFeedLines.RemoveAt(i);
                    changed = true;
                }
            }

            if (changed)
            {
                RebuildKillFeedString();
            }
        }

        private void UpdatePlayerStatusFooter()
        {
            if (_player == null) return;

            if (_callsignAndCamText != null)
            {
                string camMode = (_player.CameraSwitcher != null && _player.CameraSwitcher.IsThirdPerson) ? "3RD PERSON [V]" : "1ST PERSON [V]";
                string stance = _player.IsCrouching ? "CROUCH" : (_player.IsSprinting ? "SPRINT" : "STAND");
                _callsignAndCamText.text = $"{_player.Health.DisplayName}  //  {camMode}  //  {stance}";
            }

            if (_grenadeAndSlotsText != null && _player.WeaponController != null)
            {
                int grens = _player.GrenadeThrower != null ? _player.GrenadeThrower.CurrentGrenades : 0;
                var slots = _player.WeaponController.Slots;
                int active = _player.WeaponController.ActiveSlotIndex;

                string slotBar = $"[G] M67 FRAG x{grens}   |   ";
                for (int i = 0; i < slots.Count; i++)
                {
                    string tag = i == active ? $"<color=#F5B041>[{i + 1}:{slots[i].Data.weaponName.Split(' ')[0]}]</color> " : $"[{i + 1}] ";
                    slotBar += tag;
                }
                _grenadeAndSlotsText.text = slotBar;
            }
        }

        private void HandleHealthChanged(float current, float max)
        {
            if (_healthFillBar != null)
            {
                float ratio = max > 0f ? Mathf.Clamp01(current / max) : 0f;
                _healthFillBar.fillAmount = ratio;
                _healthFillBar.color = Color.Lerp(new Color(0.9f, 0.18f, 0.15f), new Color(0.22f, 0.88f, 0.52f), ratio);
            }
            if (_healthValueText != null)
            {
                _healthValueText.text = $"{Mathf.CeilToInt(current):000} HP";
            }
        }

        private void HandlePlayerDamaged(DamageInfo info)
        {
            _damageFlashAlpha = 0.85f;
        }

        private void HandleWeaponChanged(WeaponSlotState slot, int index)
        {
            if (slot == null || slot.Data == null) return;
            if (_weaponNameText != null)
            {
                string papBadge = slot.IsPackAPunched ? " <color=#E056FD>[PACK-A-PUNCH]</color>" : "";
                _weaponNameText.text = slot.DisplayName.ToUpperInvariant() + papBadge;
            }
            if (_weaponSilhouetteImage != null)
            {
                _weaponSilhouetteImage.enabled = slot.Data.hudSilhouette != null;
                _weaponSilhouetteImage.sprite = slot.Data.hudSilhouette;
            }
        }

        private void HandleAmmoChanged(int mag, int reserve)
        {
            if (_ammoCountText != null)
            {
                string reloadTag = (_player != null && _player.WeaponController != null && _player.WeaponController.IsReloading)
                    ? "<size=18><color=#F5B041>RELOADING</color></size> "
                    : "";
                _ammoCountText.text = $"{reloadTag}{mag:00} <size=22><color=#95A5A6>/ {reserve:000}</color></size>";
            }
        }

        private void HandleGrenadesChanged(int current, int max)
        {
            UpdatePlayerStatusFooter();
        }

        private void HandleHitConfirmed(bool headshot, bool kill)
        {
            _hitmarkerTimer = 0.16f;
            if (_hitmarkerTicks != null)
            {
                Color c = kill ? new Color(1f, 0.22f, 0.2f) : (headshot ? new Color(1f, 0.78f, 0.2f) : Color.white);
                for (int i = 0; i < _hitmarkerTicks.Length; i++)
                {
                    if (_hitmarkerTicks[i] != null) _hitmarkerTicks[i].color = c;
                }
            }
        }

        private void HandleKillFeed(string killer, string weapon, string victim, bool headshot)
        {
            string hs = headshot ? " <color=#F39C12>[HEADSHOT]</color>" : "";
            _killFeedLines.Add(new KillFeedLine
            {
                Text = $"<b>{killer}</b> <color=#95A5A6>[{weapon}]</color>{hs} <b>{victim}</b>",
                ExpireTime = Time.time + 5.5f
            });
            while (_killFeedLines.Count > 5) _killFeedLines.RemoveAt(0);
            RebuildKillFeedString();
        }

        private void RebuildKillFeedString()
        {
            if (_killFeedText == null) return;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < _killFeedLines.Count; i++)
            {
                sb.AppendLine(_killFeedLines[i].Text);
            }
            _killFeedText.text = sb.ToString();
        }

        public void ShowAnnouncement(string text)
        {
            if (_announcementBannerText == null || _announcementGroup == null) return;
            _announcementBannerText.text = text;
            _announcementTimer = 3.2f;
            _announcementGroup.alpha = 1f;
        }

        private void HandlePauseToggled(bool paused)
        {
            if (_pausePanel != null)
            {
                _pausePanel.SetActive(paused);
                if (paused && _pauseTitleText != null && (_modeManager == null || !_modeManager.IsMatchOver))
                {
                    _pauseTitleText.text = "TACTICAL PAUSE // STRIKEZONE: OPS";
                }
            }
        }

        private void HandleMatchEnded(bool localVictory, string summary)
        {
            if (_pausePanel != null)
            {
                _pausePanel.SetActive(true);
                if (_pauseTitleText != null)
                {
                    _pauseTitleText.text = (localVictory ? "<color=#2ECC71>MISSION VICTORY</color>\n" : "<color=#E74C3C>MISSION FAILED</color>\n")
                                           + $"<size=22>{summary}</size>";
                }
            }
        }

        private void BuildHudIfNeeded()
        {
            if (rootCanvas == null)
            {
                GameObject canvasObj = new GameObject("StrikezoneHUDCanvas");
                rootCanvas = canvasObj.AddComponent<Canvas>();
                rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                rootCanvas.sortingOrder = 10;

                CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                canvasObj.AddComponent<GraphicRaycaster>();
            }

            Transform root = rootCanvas.transform;

            // 1. Damage Vignette Overlay
            GameObject dmgObj = CreatePanel(root, "DamageVignette", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.8f, 0f, 0f, 0f));
            _damageFlashOverlay = dmgObj.GetComponent<Image>();
            _damageFlashOverlay.raycastTarget = false;

            // 2. Sniper Scope Overlay (M24 Marksman)
            _sniperScopeOverlay = CreatePanel(root, "M24SniperScopeOverlay", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0f, 0f, 0f, 0f));
            _sniperScopeOverlay.GetComponent<Image>().raycastTarget = false;
            RawImage scopeRaw = new GameObject("ScopeReticle").AddComponent<RawImage>();
            scopeRaw.transform.SetParent(_sniperScopeOverlay.transform, false);
            RectTransform scopeRt = scopeRaw.rectTransform;
            scopeRt.anchorMin = Vector2.zero;
            scopeRt.anchorMax = Vector2.one;
            scopeRt.offsetMin = Vector2.zero;
            scopeRt.offsetMax = Vector2.zero;
            scopeRaw.raycastTarget = false;
            scopeRaw.texture = sniperScopeSprite != null ? sniperScopeSprite.texture : BuildProceduralSniperScopeTexture();
            _sniperScopeOverlay.SetActive(false);

            // 3. Dynamic Crosshair
            GameObject chObj = new GameObject("DynamicCrosshair", typeof(RectTransform));
            chObj.transform.SetParent(root, false);
            _crosshairRoot = chObj.GetComponent<RectTransform>();
            _crosshairRoot.anchorMin = new Vector2(0.5f, 0.5f);
            _crosshairRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _crosshairRoot.sizeDelta = Vector2.zero;

            _crosshairPips = new RectTransform[4];
            Vector2[] sizes = { new Vector2(2f, 10f), new Vector2(2f, 10f), new Vector2(10f, 2f), new Vector2(10f, 2f) };
            for (int i = 0; i < 4; i++)
            {
                GameObject pip = CreatePanel(_crosshairRoot, "Pip_" + i, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, sizes[i], new Color(1f, 1f, 1f, 0.88f));
                pip.GetComponent<Image>().raycastTarget = false;
                _crosshairPips[i] = pip.GetComponent<RectTransform>();
            }

            // 4. Hitmarker
            GameObject hmObj = new GameObject("Hitmarker", typeof(RectTransform), typeof(CanvasGroup));
            hmObj.transform.SetParent(root, false);
            RectTransform hmRt = hmObj.GetComponent<RectTransform>();
            hmRt.anchorMin = new Vector2(0.5f, 0.5f);
            hmRt.anchorMax = new Vector2(0.5f, 0.5f);
            _hitmarkerGroup = hmObj.GetComponent<CanvasGroup>();
            _hitmarkerGroup.alpha = 0f;

            _hitmarkerTicks = new Image[4];
            Vector2[] hmDirs = { new Vector2(-11f, 11f), new Vector2(11f, 11f), new Vector2(-11f, -11f), new Vector2(11f, -11f) };
            float[] hmAngles = { -45f, 45f, 45f, -45f };
            for (int i = 0; i < 4; i++)
            {
                GameObject tick = CreatePanel(hmRt, "Tick_" + i, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), hmDirs[i], new Vector2(3f, 12f), Color.white);
                tick.transform.localRotation = Quaternion.Euler(0f, 0f, hmAngles[i]);
                _hitmarkerTicks[i] = tick.GetComponent<Image>();
                _hitmarkerTicks[i].raycastTarget = false;
            }

            // 5. Top-Center Mode Score Banner
            GameObject topBanner = CreatePanel(root, "TopModeBanner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -44f), new Vector2(760f, 68f), new Color(0.05f, 0.07f, 0.09f, 0.82f));
            _modeHeaderText = CreateText(topBanner.transform, "ModeHeader", "ZOMBIES // WAVE 01", 23, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0f, 12f), new Vector2(740f, 32f), new Color(0.95f, 0.76f, 0.25f));
            _modeSubHeaderText = CreateText(topBanner.transform, "ModeSubHeader", "OUTPOST VANGUARD", 15, FontStyles.Normal, TextAlignmentOptions.Center, new Vector2(0f, -14f), new Vector2(740f, 24f), new Color(0.78f, 0.82f, 0.86f));

            // 6. Radio Callout Announcement Banner
            GameObject annPanel = CreatePanel(root, "AnnouncementBanner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -112f), new Vector2(680f, 44f), new Color(0.12f, 0.09f, 0.03f, 0.86f));
            _announcementGroup = annPanel.AddComponent<CanvasGroup>();
            _announcementGroup.alpha = 0f;
            _announcementBannerText = CreateText(annPanel.transform, "AnnounceText", "", 20, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, new Vector2(660f, 38f), new Color(1f, 0.82f, 0.28f));

            // 7. Top-Right Killfeed
            GameObject kfPanel = CreatePanel(root, "KillFeedPanel", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-230f, -95f), new Vector2(420f, 150f), new Color(0f, 0f, 0f, 0f));
            kfPanel.GetComponent<Image>().raycastTarget = false;
            _killFeedText = CreateText(kfPanel.transform, "KillFeedText", "", 16, FontStyles.Normal, TextAlignmentOptions.TopRight, Vector2.zero, new Vector2(410f, 140f), Color.white);

            // 8. Center Interaction Prompt ([F] Buy / Mystery Box / Pack-a-Punch)
            _interactPromptPanel = CreatePanel(root, "InteractPromptPanel", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -115f), new Vector2(560f, 46f), new Color(0.04f, 0.08f, 0.12f, 0.88f));
            _interactPromptText = CreateText(_interactPromptPanel.transform, "PromptText", "[F] INTERACT", 20, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, new Vector2(540f, 38f), new Color(0.35f, 0.92f, 1f));
            _interactPromptPanel.SetActive(false);

            // 9. Bottom-Left Operator Vitals
            GameObject vitalsPanel = CreatePanel(root, "VitalsPanel", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(215f, 68f), new Vector2(380f, 96f), new Color(0.05f, 0.07f, 0.09f, 0.82f));
            _callsignAndCamText = CreateText(vitalsPanel.transform, "CallsignCamText", "VANGUARD-1 // 1ST PERSON [V]", 15, FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(8f, 24f), new Vector2(350f, 24f), new Color(0.75f, 0.82f, 0.88f));

            GameObject barBg = CreatePanel(vitalsPanel.transform, "HealthBarBG", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-38f, -14f), new Vector2(265f, 22f), new Color(0.14f, 0.16f, 0.18f, 0.95f));
            GameObject barFill = CreatePanel(barBg.transform, "HealthBarFill", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.22f, 0.88f, 0.52f, 1f));
            _healthFillBar = barFill.GetComponent<Image>();
            _healthFillBar.type = Image.Type.Filled;
            _healthFillBar.fillMethod = Image.FillMethod.Horizontal;
            _healthFillBar.fillAmount = 1f;

            _healthValueText = CreateText(vitalsPanel.transform, "HealthNumText", "100 HP", 20, FontStyles.Bold, TextAlignmentOptions.Right, new Vector2(132f, -14f), new Vector2(95f, 28f), Color.white);

            // 10. Bottom-Right Weapon & Ammo Panel
            GameObject weaponPanel = CreatePanel(root, "WeaponHUDPanel", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-245f, 74f), new Vector2(440f, 108f), new Color(0.05f, 0.07f, 0.09f, 0.82f));
            _weaponNameText = CreateText(weaponPanel.transform, "WeaponName", "M4A1 TACTICAL", 20, FontStyles.Bold, TextAlignmentOptions.Right, new Vector2(-10f, 30f), new Vector2(400f, 28f), new Color(0.95f, 0.78f, 0.28f));
            _ammoCountText = CreateText(weaponPanel.transform, "AmmoCounter", "30 / 180", 34, FontStyles.Bold, TextAlignmentOptions.Right, new Vector2(-10f, -2f), new Vector2(400f, 42f), Color.white);
            _grenadeAndSlotsText = CreateText(weaponPanel.transform, "GrenadeSlots", "[G] M67 FRAG x2", 14, FontStyles.Normal, TextAlignmentOptions.Right, new Vector2(-10f, -36f), new Vector2(415f, 24f), new Color(0.78f, 0.82f, 0.86f));

            GameObject silObj = CreatePanel(weaponPanel.transform, "WeaponSilhouette", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(68f, 6f), new Vector2(110f, 46f), Color.white);
            _weaponSilhouetteImage = silObj.GetComponent<Image>();
            _weaponSilhouetteImage.preserveAspect = true;
            _weaponSilhouetteImage.enabled = false;

            // 11. Esc Pause / Settings / Match Summary Modal
            BuildPauseOverlay(root);
        }

        private void BuildPauseOverlay(Transform root)
        {
            _pausePanel = CreatePanel(root, "PauseAndEndOverlay", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.02f, 0.03f, 0.05f, 0.88f));

            GameObject card = CreatePanel(_pausePanel.transform, "ModalCard", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, 560f), new Color(0.07f, 0.09f, 0.12f, 0.96f));
            _pauseTitleText = CreateText(card.transform, "PauseTitle", "TACTICAL PAUSE // STRIKEZONE: OPS", 26, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0f, 225f), new Vector2(580f, 70f), new Color(0.95f, 0.76f, 0.25f));

            // Sensitivity Slider
            CreateText(card.transform, "SensLabel", "MOUSE SENSITIVITY", 16, FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(-140f, 150f), new Vector2(260f, 26f), Color.white);
            _sensSlider = CreateSlider(card.transform, new Vector2(110f, 150f), 0.04f, 0.6f, _player != null ? _player.MouseSensitivity : 0.16f, val =>
            {
                if (_player != null) _player.MouseSensitivity = val;
            });

            // Audio Volume Slider
            CreateText(card.transform, "VolLabel", "MASTER AUDIO VOLUME", 16, FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(-140f, 105f), new Vector2(260f, 26f), Color.white);
            _volSlider = CreateSlider(card.transform, new Vector2(110f, 105f), 0f, 1f, AudioListener.volume, val =>
            {
                AudioListener.volume = val;
            });

            // Instant Mode Switch Buttons
            CreateText(card.transform, "ModeSwitchLabel", "HOT-SWAP DEPLOYMENT MODE", 15, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0f, 52f), new Vector2(500f, 24f), new Color(0.65f, 0.72f, 0.78f));
            CreateButton(card.transform, "ZOMBIES", new Vector2(-210f, 12f), new Vector2(130f, 40f), () => SwitchModeFromPause(GameModeType.ZombieSurvival));
            CreateButton(card.transform, "TDM 5v5", new Vector2(-70f, 12f), new Vector2(130f, 40f), () => SwitchModeFromPause(GameModeType.TeamDeathmatch));
            CreateButton(card.transform, "FFA 8P", new Vector2(70f, 12f), new Vector2(130f, 40f), () => SwitchModeFromPause(GameModeType.FreeForAll));
            CreateButton(card.transform, "CTF", new Vector2(210f, 12f), new Vector2(130f, 40f), () => SwitchModeFromPause(GameModeType.CaptureTheFlag));

            // Action Buttons
            CreateButton(card.transform, "RESUME COMBAT [ESC]", new Vector2(0f, -68f), new Vector2(360f, 48f), () =>
            {
                if (_player != null) _player.SetPaused(false);
                else _pausePanel.SetActive(false);
            });

            CreateButton(card.transform, "REDEPLOY / RESTART MATCH", new Vector2(0f, -128f), new Vector2(360f, 48f), () =>
            {
                if (_player != null) _player.SetPaused(false);
                _pausePanel.SetActive(false);
                if (_modeManager != null) _modeManager.RestartCurrentMatch();
            });

            CreateButton(card.transform, "RETURN TO COMMAND MENU", new Vector2(0f, -188f), new Vector2(360f, 48f), () =>
            {
                if (_modeManager != null) _modeManager.ReturnToMainMenu();
            });

            CreateText(card.transform, "ControlsHint",
                "WASD Move | Shift Sprint | C Crouch | LMB Fire | RMB ADS/Scope | R Reload | 1-5 Weapons | G Frag | V 1st/3rd Cam | F Interact | Tab Scoreboard",
                12, FontStyles.Normal, TextAlignmentOptions.Center, new Vector2(0f, -248f), new Vector2(600f, 36f), new Color(0.62f, 0.68f, 0.74f));

            _pausePanel.SetActive(false);
        }

        private void SwitchModeFromPause(GameModeType mode)
        {
            if (_player != null) _player.SetPaused(false);
            _pausePanel.SetActive(false);
            if (_modeManager != null) _modeManager.StartMode(mode);
        }

        private static Texture2D BuildProceduralSniperScopeTexture()
        {
            int size = 512;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[size * size];
            Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
            float radius = size * 0.44f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dist = Vector2.Distance(new Vector2(x, y), center);
                    Color c = new Color(0f, 0f, 0f, 0f);

                    if (dist > radius)
                    {
                        c = new Color(0.02f, 0.03f, 0.04f, 0.98f);
                    }
                    else if (dist > radius - 4f)
                    {
                        c = new Color(0.15f, 0.2f, 0.22f, 1f);
                    }
                    else
                    {
                        bool onCrossX = Mathf.Abs(y - center.y) <= 1f;
                        bool onCrossY = Mathf.Abs(x - center.x) <= 1f;
                        if (onCrossX || onCrossY)
                        {
                            c = new Color(0.05f, 0.05f, 0.05f, 0.92f);
                        }
                        // Mil-dots every 28 px
                        if ((Mathf.Abs(y - center.y) <= 4f && Mathf.Abs(x - center.x) % 28f < 2f) ||
                            (Mathf.Abs(x - center.x) <= 4f && Mathf.Abs(y - center.y) % 28f < 2f))
                        {
                            c = new Color(0.95f, 0.2f, 0.15f, 0.95f);
                        }
                    }

                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        internal static GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 sizeDelta, Color bgColor)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
            go.GetComponent<Image>().color = bgColor;
            return go;
        }

        internal static TextMeshProUGUI CreateText(Transform parent, string name, string content, float fontSize, FontStyles style, TextAlignmentOptions align, Vector2 anchoredPos, Vector2 sizeDelta, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;

            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = content;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.alignment = align;
            tmp.color = color;
            tmp.raycastTarget = false;
            return tmp;
        }

        internal static Button CreateButton(Transform parent, string label, Vector2 anchoredPos, Vector2 sizeDelta, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go = CreatePanel(parent, "Btn_" + label, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), anchoredPos, sizeDelta, new Color(0.16f, 0.21f, 0.26f, 0.96f));
            Button btn = go.AddComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.highlightedColor = new Color(0.92f, 0.68f, 0.18f, 1f);
            cb.pressedColor = new Color(0.75f, 0.52f, 0.12f, 1f);
            btn.colors = cb;
            btn.onClick.AddListener(onClick);

            CreateText(go.transform, "Label", label, 16, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, sizeDelta, Color.white);
            return btn;
        }

        private static Slider CreateSlider(Transform parent, Vector2 anchoredPos, float min, float max, float initial, UnityEngine.Events.UnityAction<float> onChanged)
        {
            GameObject root = CreatePanel(parent, "Slider", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), anchoredPos, new Vector2(240f, 20f), new Color(0.14f, 0.17f, 0.2f, 1f));
            GameObject fillArea = CreatePanel(root.transform, "FillArea", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0f, 0f, 0f, 0f));
            GameObject fill = CreatePanel(fillArea.transform, "Fill", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.95f, 0.72f, 0.2f, 1f));

            Slider slider = root.AddComponent<Slider>();
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = initial;
            slider.onValueChanged.AddListener(onChanged);
            return slider;
        }
    }
}
