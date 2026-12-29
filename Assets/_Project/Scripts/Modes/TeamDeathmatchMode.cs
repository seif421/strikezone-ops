using System;
using Strikezone.Core;
using UnityEngine;

namespace Strikezone.Modes
{
    /// <summary>
    /// Team Deathmatch: 5v5 Alpha vs Bravo, first to 50 kills.
    /// </summary>
    public class TeamDeathmatchMode : MonoBehaviour
    {
        [SerializeField] private int targetKillsToWin = 50;
        [SerializeField] private int teamSize = 5;

        private GameModeManager _manager;
        private int _alphaKills;
        private int _bravoKills;

        public int TargetKillsToWin => targetKillsToWin;
        public int AlphaKills => _alphaKills;
        public int BravoKills => _bravoKills;

        public event Action<int, int> OnTeamScoresUpdated;

        public void BeginMode(GameModeManager manager)
        {
            _manager = manager;
            enabled = true;
            _alphaKills = 0;
            _bravoKills = 0;

            if (_manager.LocalPlayer != null)
            {
                _manager.LocalPlayer.Health.Team = TeamId.Alpha;
                _manager.LocalPlayer.WeaponController?.InitializeLoadout(false);
            }

            // 5v5: Local player + 4 Alpha bots vs 5 Bravo bots
            _manager.SpawnBalancedTeamBots(teamSize - 1, teamSize);
            OnTeamScoresUpdated?.Invoke(_alphaKills, _bravoKills);
            _manager.BroadcastAnnouncement("TEAM DEATHMATCH — FIRST TO 50 KILLS");
        }

        public void StopMode()
        {
            enabled = false;
        }

        public void NotifyCombatantKilled(TeamId killerTeam, TeamId victimTeam)
        {
            if (!enabled || _manager == null || _manager.IsMatchOver) return;
            if (killerTeam == victimTeam) return;

            if (killerTeam == TeamId.Alpha)
            {
                _alphaKills++;
            }
            else if (killerTeam == TeamId.Bravo)
            {
                _bravoKills++;
            }

            OnTeamScoresUpdated?.Invoke(_alphaKills, _bravoKills);

            if (_alphaKills >= targetKillsToWin)
            {
                _manager.EndMatch(true, $"ALPHA VICTORY ({_alphaKills} - {_bravoKills})");
            }
            else if (_bravoKills >= targetKillsToWin)
            {
                _manager.EndMatch(false, $"BRAVO VICTORY ({_bravoKills} - {_alphaKills})");
            }
        }
    }
}
