using System;
using Strikezone.AI;
using Strikezone.Core;
using UnityEngine;

namespace Strikezone.Modes
{
    /// <summary>
    /// Capture The Flag: Alpha vs Bravo, enemy flag pickup, carrier marker, flag return, first to 3 captures.
    /// </summary>
    public class CaptureTheFlagMode : MonoBehaviour
    {
        [SerializeField] private int capturesToWin = 3;
        [SerializeField] private Vector3 alphaBasePosition = new Vector3(0f, 0f, -26f);
        [SerializeField] private Vector3 bravoBasePosition = new Vector3(0f, 0f, 26f);
        [SerializeField] private GameObject flagPropPrefab;

        private GameModeManager _manager;
        private CTFFlagZone _alphaFlag;
        private CTFFlagZone _bravoFlag;
        private int _alphaCaptures;
        private int _bravoCaptures;

        public int CapturesToWin => capturesToWin;
        public int AlphaCaptures => _alphaCaptures;
        public int BravoCaptures => _bravoCaptures;
        public CTFFlagZone AlphaFlag => _alphaFlag;
        public CTFFlagZone BravoFlag => _bravoFlag;

        public event Action<int, int> OnCapturesChanged;

        public void BeginMode(GameModeManager manager)
        {
            _manager = manager;
            enabled = true;
            _alphaCaptures = 0;
            _bravoCaptures = 0;

            DestroyFlags();

            if (_manager.LocalPlayer != null)
            {
                _manager.LocalPlayer.Health.Team = TeamId.Alpha;
                _manager.LocalPlayer.WeaponController?.InitializeLoadout(false);
            }

            GameObject alphaObj = new GameObject("CTF_AlphaFlag");
            alphaObj.transform.position = alphaBasePosition;
            _alphaFlag = alphaObj.AddComponent<CTFFlagZone>();
            _alphaFlag.Initialize(TeamId.Alpha, this, flagPropPrefab);

            GameObject bravoObj = new GameObject("CTF_BravoFlag");
            bravoObj.transform.position = bravoBasePosition;
            _bravoFlag = bravoObj.AddComponent<CTFFlagZone>();
            _bravoFlag.Initialize(TeamId.Bravo, this, flagPropPrefab);

            _manager.SpawnBalancedTeamBots(4, 5);
            OnCapturesChanged?.Invoke(_alphaCaptures, _bravoCaptures);
            _manager.BroadcastAnnouncement("CAPTURE THE FLAG — FIRST TO 3 CAPTURES");
        }

        public void StopMode()
        {
            DestroyFlags();
            enabled = false;
        }

        private void Update()
        {
            if (!enabled || _manager == null || _manager.IsMatchOver) return;

            // Direct bots dynamically toward enemy flag or friendly home base if carrying
            var bots = _manager.ActiveBots;
            for (int i = 0; i < bots.Count; i++)
            {
                TacticalBotAI bot = bots[i];
                if (bot == null || !bot.IsAlive) continue;

                CTFFlagZone ownFlag = bot.Team == TeamId.Alpha ? _alphaFlag : _bravoFlag;
                CTFFlagZone enemyFlag = bot.Team == TeamId.Alpha ? _bravoFlag : _alphaFlag;
                if (ownFlag == null || enemyFlag == null) continue;

                if (ReferenceEquals(enemyFlag.Carrier, bot))
                {
                    // Carrying enemy flag -> rush back to own flag home!
                    bot.SetObjectiveTarget(ownFlag.transform);
                }
                else if (!ownFlag.IsAtHome && !ownFlag.IsCarried)
                {
                    // Return dropped friendly flag
                    bot.SetObjectiveTarget(ownFlag.transform);
                }
                else if (i % 2 == 0)
                {
                    // Attackers push enemy flag
                    bot.SetObjectiveTarget(enemyFlag.transform);
                }
                else
                {
                    bot.SetObjectiveTarget(null);
                }
            }
        }

        public void NotifyCombatantTouchedFlag(CTFFlagZone flag, IDamageable combatant)
        {
            if (!enabled || _manager == null || _manager.IsMatchOver || flag == null || combatant == null) return;

            if (flag.OwnerTeam != combatant.Team)
            {
                // Enemy flag touched -> pick up if not already carried!
                if (!flag.IsCarried)
                {
                    flag.AttachToCarrier(combatant);
                    string audioKey = combatant.Team == TeamId.Alpha ? "enemy_flag_taken" : "enemy_flag_taken";
                    _manager.BroadcastAnnouncement($"{combatant.DisplayName} TOOK {flag.OwnerTeam.ToString().ToUpper()} FLAG!", audioKey);
                }
            }
            else
            {
                // Own flag touched!
                if (!flag.IsAtHome && !flag.IsCarried)
                {
                    // Return dropped friendly flag
                    flag.ReturnToHome(false);
                    _manager.BroadcastAnnouncement($"{combatant.DisplayName} RETURNED {flag.OwnerTeam.ToString().ToUpper()} FLAG!");
                    return;
                }

                // Check if this combatant is carrying the enemy flag while own flag is at home -> CAPTURE!
                CTFFlagZone enemyFlag = combatant.Team == TeamId.Alpha ? _bravoFlag : _alphaFlag;
                if (flag.IsAtHome && enemyFlag != null && ReferenceEquals(enemyFlag.Carrier, combatant))
                {
                    enemyFlag.ReturnToHome(false);

                    if (combatant.Team == TeamId.Alpha) _alphaCaptures++;
                    else _bravoCaptures++;

                    _manager.RecordCapture(combatant.DisplayName);
                    OnCapturesChanged?.Invoke(_alphaCaptures, _bravoCaptures);
                    _manager.BroadcastAnnouncement($"{combatant.DisplayName} CAPTURED THE FLAG!", "flag_captured");

                    if (_alphaCaptures >= capturesToWin)
                    {
                        _manager.EndMatch(true, $"ALPHA VICTORY — {_alphaCaptures} FLAGS CAPTURED!");
                    }
                    else if (_bravoCaptures >= capturesToWin)
                    {
                        _manager.EndMatch(false, $"BRAVO VICTORY — {_bravoCaptures} FLAGS CAPTURED!");
                    }
                }
            }
        }

        public void NotifyFlagAutoReturned(CTFFlagZone flag)
        {
            if (_manager != null && flag != null)
            {
                _manager.BroadcastAnnouncement($"{flag.OwnerTeam.ToString().ToUpper()} FLAG AUTO-RETURNED");
            }
        }

        public string GetCarrierSummaryText()
        {
            string alphaStatus = _alphaFlag == null ? "HOME"
                : (_alphaFlag.IsCarried ? $"CARRIED ({_alphaFlag.Carrier.DisplayName})" : (_alphaFlag.IsAtHome ? "HOME" : "DROPPED"));
            string bravoStatus = _bravoFlag == null ? "HOME"
                : (_bravoFlag.IsCarried ? $"CARRIED ({_bravoFlag.Carrier.DisplayName})" : (_bravoFlag.IsAtHome ? "HOME" : "DROPPED"));
            return $"ALPHA FLAG: {alphaStatus}   |   BRAVO FLAG: {bravoStatus}";
        }

        private void DestroyFlags()
        {
            if (_alphaFlag != null) Destroy(_alphaFlag.gameObject);
            if (_bravoFlag != null) Destroy(_bravoFlag.gameObject);
            _alphaFlag = null;
            _bravoFlag = null;
        }
    }
}
