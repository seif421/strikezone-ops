using Strikezone.Core;
using UnityEngine;

namespace Strikezone.Modes
{
    /// <summary>
    /// Free-For-All: 8 combatants, every operator for themselves, first to 25 kills.
    /// </summary>
    public class FreeForAllMode : MonoBehaviour
    {
        [SerializeField] private int targetKillsToWin = 25;
        [SerializeField] private int totalCombatants = 8;

        private GameModeManager _manager;
        private int _leaderKills;
        private string _leaderCallsign = "VANGUARD-1";

        public int TargetKillsToWin => targetKillsToWin;
        public int LeaderKills => _leaderKills;
        public string LeaderCallsign => _leaderCallsign;

        public void BeginMode(GameModeManager manager)
        {
            _manager = manager;
            enabled = true;
            _leaderKills = 0;
            _leaderCallsign = _manager.LocalPlayer != null ? _manager.LocalPlayer.Health.DisplayName : "VANGUARD-1";

            if (_manager.LocalPlayer != null)
            {
                _manager.LocalPlayer.Health.Team = TeamId.None;
                _manager.LocalPlayer.WeaponController?.InitializeLoadout(false);
            }

            // Spawn 7 rival lone-wolf bots (8 total combatants)
            _manager.SpawnFreeForAllBots(totalCombatants - 1);
            _manager.BroadcastAnnouncement("FREE-FOR-ALL — 8 COMBATANTS, FIRST TO 25 KILLS");
        }

        public void StopMode()
        {
            enabled = false;
        }

        public void NotifyKillRecorded(CombatantRecord killerRecord)
        {
            if (!enabled || _manager == null || _manager.IsMatchOver || killerRecord == null) return;

            if (killerRecord.Kills > _leaderKills)
            {
                _leaderKills = killerRecord.Kills;
                _leaderCallsign = killerRecord.Callsign;
            }

            if (killerRecord.Kills >= targetKillsToWin)
            {
                bool localWon = killerRecord.IsLocalPlayer;
                string headline = localWon
                    ? $"VICTORY — {killerRecord.Callsign} REACHED {targetKillsToWin} KILLS!"
                    : $"DEFEAT — {killerRecord.Callsign} WON FFA ({killerRecord.Kills} KILLS)";
                _manager.EndMatch(localWon, headline);
            }
        }
    }
}
