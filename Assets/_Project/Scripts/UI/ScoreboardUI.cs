using System.Collections.Generic;
using System.Text;
using Strikezone.Core;
using Strikezone.Modes;
using Strikezone.Player;
using TMPro;
using UnityEngine;

namespace Strikezone.UI
{
    public class ScoreboardUI : MonoBehaviour
    {
        private GameObject _scoreboardPanel;
        private TextMeshProUGUI _headerText;
        private TextMeshProUGUI _rowsText;
        private PlayerController _player;
        private GameModeManager _manager;

        private void Start()
        {
            BuildScoreboardPanel();
            BindEvents();
        }

        private void OnDestroy()
        {
            if (_player != null) _player.OnScoreboardToggled -= SetVisible;
            if (_manager != null) _manager.OnScoreboardUpdated -= RefreshTable;
        }

        private void BindEvents()
        {
            _manager = GameModeManager.Instance != null ? GameModeManager.Instance : FindFirstObjectByType<GameModeManager>();
            _player = _manager != null && _manager.LocalPlayer != null ? _manager.LocalPlayer : FindFirstObjectByType<PlayerController>();

            if (_player != null) _player.OnScoreboardToggled += SetVisible;
            if (_manager != null) _manager.OnScoreboardUpdated += RefreshTable;
        }

        public void SetVisible(bool visible)
        {
            if (_scoreboardPanel == null) return;
            _scoreboardPanel.SetActive(visible);
            if (visible) RefreshTable();
        }

        private void RefreshTable()
        {
            if (_manager == null || _rowsText == null) return;

            string roomTag = (_manager.Network != null && !string.IsNullOrEmpty(_manager.Network.ActiveRoomCode))
                ? $"ROOM: {_manager.Network.ActiveRoomCode}"
                : "SOLO / BOT MATCH";
            _headerText.text = $"STRIKEZONE: OPS // {_manager.ActiveMode.ToString().ToUpperInvariant()}   [{roomTag}]";

            List<CombatantRecord> sorted = new List<CombatantRecord>(_manager.Scoreboard);
            sorted.Sort((a, b) =>
            {
                int cmp = b.Score.CompareTo(a.Score);
                return cmp != 0 ? cmp : b.Kills.CompareTo(a.Kills);
            });

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<color=#F5B041><b>CALLSIGN             TEAM      SCORE    KILLS   DEATHS   CAPS   PING</b></color>");
            sb.AppendLine("<color=#4A5568>──────────────────────────────────────────────────────────────────────</color>");

            for (int i = 0; i < sorted.Count; i++)
            {
                CombatantRecord r = sorted[i];
                string teamLabel = r.Team == TeamId.Alpha ? "<color=#38BDF8>ALPHA</color>   "
                                 : (r.Team == TeamId.Bravo ? "<color=#F87171>BRAVO</color>   " : "<color=#FBBF24>LONE</color>    ");
                string prefix = r.IsLocalPlayer ? "<color=#4ADE80>► " : "  ";
                string suffix = r.IsLocalPlayer ? "</color>" : "";
                string paddedName = r.Callsign.PadRight(18);
                sb.AppendLine($"{prefix}{paddedName} {teamLabel} {r.Score,6}   {r.Kills,5}    {r.Deaths,5}   {r.Captures,4}   {r.PingMs,3}ms{suffix}");
            }

            _rowsText.text = sb.ToString();
        }

        private void BuildScoreboardPanel()
        {
            Canvas canvas = FindFirstObjectByType<Canvas>();
            if (canvas == null) return;

            _scoreboardPanel = HUDController.CreatePanel(canvas.transform, "TabScoreboardOverlay",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(880f, 520f),
                new Color(0.04f, 0.06f, 0.09f, 0.93f));

            _headerText = HUDController.CreateText(_scoreboardPanel.transform, "ScoreboardHeader",
                "STRIKEZONE: OPS // SCOREBOARD", 22, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 222f), new Vector2(820f, 36f), new Color(0.95f, 0.78f, 0.25f));

            _rowsText = HUDController.CreateText(_scoreboardPanel.transform, "ScoreboardRows",
                "", 18, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(0f, -20f), new Vector2(820f, 420f), Color.white);

            _scoreboardPanel.SetActive(false);
        }
    }
}
