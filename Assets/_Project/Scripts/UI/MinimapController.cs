using System.Collections.Generic;
using Strikezone.Core;
using Strikezone.Modes;
using Strikezone.Player;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Strikezone.UI
{
    public class MinimapController : MonoBehaviour
    {
        [SerializeField] private float radarRangeMeters = 38f;
        [SerializeField] private float minimapPixelRadius = 86f;

        private RectTransform _radarContainer;
        private TextMeshProUGUI _coordsHeader;
        private readonly List<Image> _blipPool = new List<Image>();

        private void Start()
        {
            BuildMinimapUI();
        }

        private void LateUpdate()
        {
            if (_radarContainer == null) return;
            GameModeManager mgr = GameModeManager.Instance;
            if (mgr == null || mgr.LocalPlayer == null) return;

            PlayerController player = mgr.LocalPlayer;
            Vector3 playerPos = player.transform.position;
            float playerYaw = player.transform.eulerAngles.y;

            if (_coordsHeader != null)
            {
                _coordsHeader.text = $"RADAR // {Mathf.RoundToInt(playerYaw):000}°";
            }

            int usedBlips = 0;
            TeamId myTeam = player.Health.Team;

            // Combatant & Zombie blips
            var targets = mgr.ActiveDamageables;
            for (int i = 0; i < targets.Count; i++)
            {
                IDamageable t = targets[i];
                if (t == null || !t.IsAlive || t.Transform == null) continue;
                if (t.Transform == player.transform) continue;

                Color blipColor;
                float blipSize = 7f;
                if (t.Team == TeamId.Zombies)
                {
                    blipColor = new Color(1f, 0.2f, 0.15f, 0.95f);
                }
                else if (myTeam != TeamId.None && t.Team == myTeam)
                {
                    blipColor = new Color(0.2f, 0.85f, 1f, 0.95f);
                }
                else
                {
                    blipColor = new Color(1f, 0.28f, 0.2f, 0.95f);
                }

                PlaceBlip(ref usedBlips, playerPos, playerYaw, t.Transform.position, blipColor, blipSize);
            }

            // CTF Flag objective blips
            if (mgr.ActiveMode == GameModeType.CaptureTheFlag && mgr.CtfMode != null)
            {
                if (mgr.CtfMode.AlphaFlag != null)
                {
                    PlaceBlip(ref usedBlips, playerPos, playerYaw, mgr.CtfMode.AlphaFlag.transform.position, new Color(0.15f, 0.9f, 1f), 11f);
                }
                if (mgr.CtfMode.BravoFlag != null)
                {
                    PlaceBlip(ref usedBlips, playerPos, playerYaw, mgr.CtfMode.BravoFlag.transform.position, new Color(1f, 0.78f, 0.15f), 11f);
                }
            }

            // Zombies Mystery Box & Pack-a-Punch objective blips
            if (mgr.ActiveMode == GameModeType.ZombieSurvival)
            {
                PlaceBlip(ref usedBlips, playerPos, playerYaw, new Vector3(0f, 0f, 6.5f), new Color(1f, 0.82f, 0.18f), 10f);
                PlaceBlip(ref usedBlips, playerPos, playerYaw, new Vector3(0f, 0f, -22.5f), new Color(0.88f, 0.25f, 1f), 10f);
            }

            for (int i = usedBlips; i < _blipPool.Count; i++)
            {
                _blipPool[i].gameObject.SetActive(false);
            }
        }

        private void PlaceBlip(ref int index, Vector3 playerPos, float playerYaw, Vector3 worldTarget, Color color, float size)
        {
            Vector3 offset = worldTarget - playerPos;
            Vector2 planar = new Vector2(offset.x, offset.z);
            float dist = planar.magnitude;
            if (dist > radarRangeMeters * 1.25f) return;

            // Rotate relative to player's heading so "up" on radar is always forward
            float rad = playerYaw * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            Vector2 localRadar = new Vector2(
                planar.x * cos - planar.y * sin,
                planar.x * sin + planar.y * cos);

            Vector2 normalized = localRadar / radarRangeMeters;
            if (normalized.magnitude > 1f) normalized.Normalize();

            Image blip = GetOrCreateBlip(index++);
            blip.gameObject.SetActive(true);
            blip.color = color;
            blip.rectTransform.sizeDelta = new Vector2(size, size);
            blip.rectTransform.anchoredPosition = normalized * minimapPixelRadius;
        }

        private Image GetOrCreateBlip(int idx)
        {
            while (_blipPool.Count <= idx)
            {
                GameObject b = HUDController.CreatePanel(_radarContainer, "Blip_" + _blipPool.Count,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(7f, 7f), Color.red);
                Image img = b.GetComponent<Image>();
                img.raycastTarget = false;
                _blipPool.Add(img);
            }
            return _blipPool[idx];
        }

        private void BuildMinimapUI()
        {
            Canvas hudCanvas = FindFirstObjectByType<Canvas>();
            if (hudCanvas == null) return;

            GameObject frame = HUDController.CreatePanel(hudCanvas.transform, "TacticalMinimap",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(124f, -128f), new Vector2(204f, 214f),
                new Color(0.04f, 0.06f, 0.08f, 0.86f));
            frame.GetComponent<Image>().raycastTarget = false;

            _coordsHeader = HUDController.CreateText(frame.transform, "RadarHeader", "RADAR // 000°", 13,
                FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0f, 92f), new Vector2(190f, 20f),
                new Color(0.65f, 0.85f, 0.95f));

            GameObject screen = HUDController.CreatePanel(frame.transform, "RadarScreen",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -8f), new Vector2(182f, 182f),
                new Color(0.07f, 0.11f, 0.13f, 0.94f));
            screen.GetComponent<Image>().raycastTarget = false;
            _radarContainer = screen.GetComponent<RectTransform>();

            // Crosshair grid lines
            HUDController.CreatePanel(_radarContainer, "GridH", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(176f, 1f), new Color(0.2f, 0.4f, 0.45f, 0.35f)).GetComponent<Image>().raycastTarget = false;
            HUDController.CreatePanel(_radarContainer, "GridV", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1f, 176f), new Color(0.2f, 0.4f, 0.45f, 0.35f)).GetComponent<Image>().raycastTarget = false;

            // Player center marker
            GameObject selfDot = HUDController.CreatePanel(_radarContainer, "SelfOperatorBlip",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(9f, 9f),
                new Color(0.25f, 1f, 0.55f, 1f));
            selfDot.GetComponent<Image>().raycastTarget = false;
        }
    }
}
