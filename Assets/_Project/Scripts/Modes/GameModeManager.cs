using System;
using System.Collections.Generic;
using Strikezone.AI;
using Strikezone.Core;
using Strikezone.Player;
using Strikezone.Weapons;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Strikezone.Modes
{
    [Serializable]
    public struct NamedAudioClip
    {
        public string key;
        public AudioClip clip;
    }

    public class GameModeManager : MonoBehaviour
    {
        public static GameModeManager Instance { get; private set; }

        [Header("Mode & References")]
        [SerializeField] private GameModeType selectedMode = GameModeType.ZombieSurvival;
        [SerializeField] private PlayerController localPlayer;
        [SerializeField] private WeaponData[] weaponCatalog;
        [SerializeField] private Transform[] alphaSpawnPoints;
        [SerializeField] private Transform[] bravoSpawnPoints;
        [SerializeField] private Transform[] ffaAndZombieSpawnPoints;
        [SerializeField] private GameObject operatorModelPrefab;
        [SerializeField] private NamedAudioClip[] announcerAudioClips;

        private ZombieSurvivalMode _zombieMode;
        private TeamDeathmatchMode _tdmMode;
        private FreeForAllMode _ffaMode;
        private CaptureTheFlagMode _ctfMode;
        private NetworkBridge _networkBridge;
        private AudioSource _announcerAudioSource;

        private readonly List<IDamageable> _activeDamageables = new List<IDamageable>();
        private readonly List<TacticalBotAI> _activeBots = new List<TacticalBotAI>();
        private readonly List<CombatantRecord> _scoreboard = new List<CombatantRecord>();
        private readonly Dictionary<string, CombatantRecord> _recordsByCallsign = new Dictionary<string, CombatantRecord>(StringComparer.OrdinalIgnoreCase);

        private CombatantRecord _localRecord;
        private bool _isMatchOver;
        private bool _localWon;
        private string _matchEndSummary = string.Empty;
        private float _matchStartTime;
        private float _nextNetSyncTime;

        private static readonly string[] AlphaBotNames = { "PRICE-A2", "SOAP-A3", "GAZ-A4", "ROACH-A5" };
        private static readonly string[] BravoBotNames = { "SHADOW-B1", "VIPER-B2", "REAPER-B3", "KRAKEN-B4", "SPECTRE-B5", "APEX-B6", "ZERO-B7" };

        public GameModeType ActiveMode => selectedMode;
        public PlayerController LocalPlayer => localPlayer;
        public WeaponData[] WeaponCatalog => weaponCatalog;
        public IReadOnlyList<IDamageable> ActiveDamageables => _activeDamageables;
        public IReadOnlyList<TacticalBotAI> ActiveBots => _activeBots;
        public IReadOnlyList<CombatantRecord> Scoreboard => _scoreboard;
        public CombatantRecord LocalRecord => _localRecord;
        public ZombieSurvivalMode ZombieMode => _zombieMode;
        public TeamDeathmatchMode TdmMode => _tdmMode;
        public FreeForAllMode FfaMode => _ffaMode;
        public CaptureTheFlagMode CtfMode => _ctfMode;
        public NetworkBridge Network => _networkBridge;

        public bool IsMatchOver => _isMatchOver;
        public bool LocalPlayerWon => _localWon;
        public string MatchEndSummary => _matchEndSummary;
        public float MatchElapsedSeconds => Time.time - _matchStartTime;

        public event Action<string, string, string, bool> OnKillFeedEntry; // (killer, weapon, victim, headshot)
        public event Action<string> OnRadioAnnouncement;
        public event Action<bool, string> OnMatchEnded;
        public event Action OnScoreboardUpdated;

        private void Awake()
        {
            Instance = this;

            if (PlayerPrefs.HasKey("STRIKEZONE_SELECTED_MODE"))
            {
                int saved = PlayerPrefs.GetInt("STRIKEZONE_SELECTED_MODE", 0);
                if (Enum.IsDefined(typeof(GameModeType), saved))
                {
                    selectedMode = (GameModeType)saved;
                }
            }

            if (!HasValidWeapons(weaponCatalog))
            {
                weaponCatalog = WeaponController.BuildRuntimeFallbackCatalog();
            }

            _zombieMode = GetOrAdd<ZombieSurvivalMode>();
            _tdmMode = GetOrAdd<TeamDeathmatchMode>();
            _ffaMode = GetOrAdd<FreeForAllMode>();
            _ctfMode = GetOrAdd<CaptureTheFlagMode>();
            _networkBridge = GetOrAdd<NetworkBridge>();

            _zombieMode.enabled = false;
            _tdmMode.enabled = false;
            _ffaMode.enabled = false;
            _ctfMode.enabled = false;

            _announcerAudioSource = gameObject.AddComponent<AudioSource>();
            _announcerAudioSource.spatialBlend = 0f;
            _announcerAudioSource.playOnAwake = false;
        }

        private void Start()
        {
            if (localPlayer == null)
            {
                localPlayer = FindFirstObjectByType<PlayerController>();
            }

            if (_networkBridge != null)
            {
                _networkBridge.SetRemoteOperatorPrefab(operatorModelPrefab);
                if (_networkBridge.TryGetWebBootMode(out GameModeType webMode))
                {
                    selectedMode = webMode;
                }
            }

            if (localPlayer != null && localPlayer.WeaponController != null)
            {
                localPlayer.WeaponController.OnWeaponFired += HandleLocalWeaponFired;
            }

            string room = PlayerPrefs.GetString("STRIKEZONE_ROOM_CODE", "");
            if (!string.IsNullOrWhiteSpace(room) && localPlayer != null)
            {
                _networkBridge.JoinRoom(room, localPlayer.Health.DisplayName, selectedMode);
            }

            StartMode(selectedMode);
        }

        private void OnDestroy()
        {
            if (localPlayer != null && localPlayer.WeaponController != null)
            {
                localPlayer.WeaponController.OnWeaponFired -= HandleLocalWeaponFired;
            }
        }

        private void HandleLocalWeaponFired(Vector3 origin, Vector3 hitPoint)
        {
            if (_networkBridge == null || localPlayer == null || localPlayer.WeaponController == null) return;
            string wid = localPlayer.WeaponController.CurrentWeapon != null ? localPlayer.WeaponController.CurrentWeapon.weaponId : "m4a1";
            _networkBridge.BroadcastLocalShot(origin, hitPoint, wid);
        }

        private void Update()
        {
            // Prune destroyed damageables
            for (int i = _activeDamageables.Count - 1; i >= 0; i--)
            {
                if (_activeDamageables[i] == null || (_activeDamageables[i] is MonoBehaviour mb && mb == null))
                {
                    _activeDamageables.RemoveAt(i);
                }
            }

            if (!_isMatchOver && localPlayer != null && _networkBridge != null && Time.time >= _nextNetSyncTime)
            {
                _nextNetSyncTime = Time.time + 0.08f;
                string wid = localPlayer.WeaponController != null && localPlayer.WeaponController.CurrentWeapon != null
                    ? localPlayer.WeaponController.CurrentWeapon.weaponId
                    : "m4a1";
                _networkBridge.SyncLocalPlayerTransform(
                    localPlayer.transform.position,
                    localPlayer.transform.rotation,
                    localPlayer.Health.CurrentHealth,
                    wid,
                    localPlayer.IsCrouching,
                    localPlayer.IsAds,
                    localPlayer.Health.Team);
            }
        }

        public void StartMode(GameModeType mode)
        {
            selectedMode = mode;
            PlayerPrefs.SetInt("STRIKEZONE_SELECTED_MODE", (int)mode);

            _isMatchOver = false;
            _localWon = false;
            _matchEndSummary = string.Empty;
            _matchStartTime = Time.time;

            _zombieMode.StopMode();
            _tdmMode.StopMode();
            _ffaMode.StopMode();
            _ctfMode.StopMode();

            ClearAllBots();
            _activeDamageables.Clear();
            _scoreboard.Clear();
            _recordsByCallsign.Clear();

            if (localPlayer != null)
            {
                localPlayer.Health.OnDeath -= HandleLocalPlayerDeath;
                localPlayer.Health.OnDeath += HandleLocalPlayerDeath;

                Vector3 startPos = GetSpawnPosition(TeamId.Alpha, 0);
                localPlayer.Health.RespawnAt(startPos, Quaternion.identity);
                RegisterDamageable(localPlayer.Health);

                TeamId localTeam = mode == GameModeType.FreeForAll ? TeamId.None : TeamId.Alpha;
                localPlayer.Health.Team = localTeam;

                _localRecord = RegisterCombatant("local_player", localPlayer.Health.DisplayName, localTeam, false, true);
            }

            switch (mode)
            {
                case GameModeType.ZombieSurvival:
                    _zombieMode.BeginMode(this);
                    break;
                case GameModeType.TeamDeathmatch:
                    _tdmMode.BeginMode(this);
                    break;
                case GameModeType.FreeForAll:
                    _ffaMode.BeginMode(this);
                    break;
                case GameModeType.CaptureTheFlag:
                    _ctfMode.BeginMode(this);
                    break;
            }

            OnScoreboardUpdated?.Invoke();
        }

        public void RegisterDamageable(IDamageable dmg)
        {
            if (dmg != null && !_activeDamageables.Contains(dmg))
            {
                _activeDamageables.Add(dmg);
            }
        }

        private CombatantRecord RegisterCombatant(string id, string callsign, TeamId team, bool isBot, bool isLocal)
        {
            var rec = new CombatantRecord
            {
                Id = id,
                Callsign = callsign,
                Team = team,
                IsBot = isBot,
                IsLocalPlayer = isLocal,
                PingMs = isLocal ? 18 : UnityEngine.Random.Range(22, 58)
            };
            _scoreboard.Add(rec);
            _recordsByCallsign[callsign] = rec;
            return rec;
        }

        public void SpawnAlliedSquadBots(int count)
        {
            for (int i = 0; i < count; i++)
            {
                string name = AlphaBotNames[i % AlphaBotNames.Length];
                SpawnSingleBot("ally_" + i, name, TeamId.Alpha, i + 1);
            }
        }

        public void SpawnBalancedTeamBots(int alphaBotCount, int bravoBotCount)
        {
            for (int i = 0; i < alphaBotCount; i++)
            {
                string name = AlphaBotNames[i % AlphaBotNames.Length];
                SpawnSingleBot("alpha_" + i, name, TeamId.Alpha, i + 1);
            }

            for (int i = 0; i < bravoBotCount; i++)
            {
                string name = BravoBotNames[i % BravoBotNames.Length];
                SpawnSingleBot("bravo_" + i, name, TeamId.Bravo, i);
            }
        }

        public void SpawnFreeForAllBots(int rivalCount)
        {
            for (int i = 0; i < rivalCount; i++)
            {
                string name = BravoBotNames[i % BravoBotNames.Length];
                SpawnSingleBot("ffa_" + i, name, TeamId.None, i + 1);
            }
        }

        private void SpawnSingleBot(string id, string callsign, TeamId team, int spawnIndex)
        {
            Vector3 pos = GetSpawnPosition(team, spawnIndex);
            if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 8f, NavMesh.AllAreas))
            {
                pos = hit.position;
            }

            GameObject botObj = new GameObject("Bot_" + callsign);
            botObj.transform.position = pos;
            botObj.AddComponent<NavMeshAgent>();

            TacticalBotAI bot = botObj.AddComponent<TacticalBotAI>();
            WeaponData gun = PickBotFirearm();
            bot.ConfigureBot(id, callsign, team, gun, operatorModelPrefab);
            bot.OnBotKilled += HandleBotKilled;

            _activeBots.Add(bot);
            RegisterDamageable(bot);
            RegisterCombatant(id, callsign, team, true, false);
        }

        private void HandleBotKilled(TacticalBotAI bot, DamageInfo info)
        {
            if (bot == null) return;

            bool localKiller = localPlayer != null && info.Attacker == localPlayer.gameObject;
            RecordKill(info.AttackerName, info.WeaponName, bot.DisplayName, info.IsHeadshot, localKiller, true);

            if (_recordsByCallsign.TryGetValue(bot.DisplayName, out CombatantRecord victimRec))
            {
                victimRec.Deaths++;
            }

            if (_tdmMode.enabled)
            {
                _tdmMode.NotifyCombatantKilled(info.AttackerTeam, bot.Team);
            }

            if (!_isMatchOver)
            {
                Vector3 respawnPos = GetSpawnPosition(bot.Team, UnityEngine.Random.Range(0, 6));
                bot.RespawnAfterDelay(respawnPos, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f), 3.5f);
            }

            OnScoreboardUpdated?.Invoke();
        }

        private void HandleLocalPlayerDeath(DamageInfo info)
        {
            if (_localRecord != null)
            {
                _localRecord.Deaths++;
            }

            RecordKill(info.AttackerName, info.WeaponName, localPlayer.Health.DisplayName, info.IsHeadshot, false, false);

            if (selectedMode == GameModeType.ZombieSurvival)
            {
                EndMatch(false, $"OPERATOR KIA ON WAVE {_zombieMode.CurrentWave}");
                return;
            }

            if (_tdmMode.enabled)
            {
                _tdmMode.NotifyCombatantKilled(info.AttackerTeam, localPlayer.Health.Team);
            }

            if (!_isMatchOver)
            {
                Vector3 respawnPos = GetSpawnPosition(localPlayer.Health.Team, UnityEngine.Random.Range(0, 4));
                localPlayer.Health.RespawnAt(respawnPos, Quaternion.identity, 3.0f);
            }

            OnScoreboardUpdated?.Invoke();
        }

        public void RecordKill(string killerName, string weaponName, string victimName, bool headshot, bool isLocalKiller, bool awardStandardScore)
        {
            string cleanKiller = string.IsNullOrWhiteSpace(killerName) ? "COMBATANT" : killerName;
            string cleanWeapon = string.IsNullOrWhiteSpace(weaponName) ? "M4A1" : weaponName;

            if (_recordsByCallsign.TryGetValue(cleanKiller, out CombatantRecord killerRec))
            {
                killerRec.Kills++;
                if (awardStandardScore)
                {
                    killerRec.Score += headshot ? 150 : 100;
                }

                if (_ffaMode.enabled)
                {
                    _ffaMode.NotifyKillRecorded(killerRec);
                }
            }

            OnKillFeedEntry?.Invoke(cleanKiller, cleanWeapon, victimName, headshot);
            OnScoreboardUpdated?.Invoke();
        }

        public void RecordCapture(string carrierCallsign)
        {
            if (_recordsByCallsign.TryGetValue(carrierCallsign, out CombatantRecord rec))
            {
                rec.Captures++;
                rec.Score += 500;
            }
            OnScoreboardUpdated?.Invoke();
        }

        public void SetLocalScore(int score)
        {
            if (_localRecord != null)
            {
                _localRecord.Score = score;
                OnScoreboardUpdated?.Invoke();
            }
        }

        public void BroadcastAnnouncement(string message, string audioKey = null)
        {
            OnRadioAnnouncement?.Invoke(message);

            if (!string.IsNullOrEmpty(audioKey))
            {
                AudioClip clip = GetAudioClip(audioKey);
                if (clip != null && _announcerAudioSource != null)
                {
                    _announcerAudioSource.PlayOneShot(clip, 0.9f);
                }
            }
        }

        public AudioClip GetAudioClip(string key)
        {
            if (string.IsNullOrEmpty(key) || announcerAudioClips == null) return null;
            for (int i = 0; i < announcerAudioClips.Length; i++)
            {
                if (string.Equals(announcerAudioClips[i].key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return announcerAudioClips[i].clip;
                }
            }
            return null;
        }

        public void EndMatch(bool localVictory, string summaryText)
        {
            if (_isMatchOver) return;
            _isMatchOver = true;
            _localWon = localVictory;
            _matchEndSummary = summaryText;

            BroadcastAnnouncement(summaryText, localVictory ? "victory" : "defeat");

            if (_networkBridge != null && _localRecord != null)
            {
                int metric = selectedMode == GameModeType.ZombieSurvival
                    ? _zombieMode.CurrentWave
                    : (selectedMode == GameModeType.CaptureTheFlag ? _localRecord.Captures : _localRecord.Kills);

                string usedWeapon = (localPlayer != null && localPlayer.WeaponController != null && localPlayer.WeaponController.CurrentSlot != null)
                    ? localPlayer.WeaponController.CurrentSlot.DisplayName
                    : "M4A1 Tactical";

                _networkBridge.SubmitLeaderboardScore(
                    _localRecord.Callsign,
                    selectedMode,
                    _localRecord.Score,
                    _localRecord.Kills,
                    _localRecord.Deaths,
                    metric,
                    localVictory,
                    usedWeapon,
                    Mathf.RoundToInt(MatchElapsedSeconds));
            }

            PlayerController.LockCursor(false);
            OnMatchEnded?.Invoke(localVictory, summaryText);
        }

        public void RestartCurrentMatch()
        {
            PlayerController.LockCursor(true);
            StartMode(selectedMode);
        }

        public void ReturnToMainMenu()
        {
            PlayerController.LockCursor(false);
            SceneManager.LoadScene("MainMenu");
        }

        public Vector3 GetSpawnPosition(TeamId team, int index)
        {
            if (team == TeamId.Alpha && alphaSpawnPoints != null && alphaSpawnPoints.Length > 0)
            {
                Transform t = alphaSpawnPoints[Mathf.Abs(index) % alphaSpawnPoints.Length];
                if (t != null) return t.position;
            }
            if (team == TeamId.Bravo && bravoSpawnPoints != null && bravoSpawnPoints.Length > 0)
            {
                Transform t = bravoSpawnPoints[Mathf.Abs(index) % bravoSpawnPoints.Length];
                if (t != null) return t.position;
            }
            if (ffaAndZombieSpawnPoints != null && ffaAndZombieSpawnPoints.Length > 0)
            {
                Transform t = ffaAndZombieSpawnPoints[Mathf.Abs(index) % ffaAndZombieSpawnPoints.Length];
                if (t != null) return t.position;
            }

            // Procedural fallback perimeter coordinates in Outpost Vanguard
            Vector3[] fallbackAlpha =
            {
                new Vector3(-6f, 0.1f, -24f), new Vector3(6f, 0.1f, -24f),
                new Vector3(-14f, 0.1f, -20f), new Vector3(14f, 0.1f, -20f), new Vector3(0f, 0.1f, -22f)
            };
            Vector3[] fallbackBravo =
            {
                new Vector3(-6f, 0.1f, 24f), new Vector3(6f, 0.1f, 24f),
                new Vector3(-14f, 0.1f, 20f), new Vector3(14f, 0.1f, 20f), new Vector3(0f, 0.1f, 22f)
            };
            Vector3[] fallbackRing =
            {
                new Vector3(-22f, 0.1f, -18f), new Vector3(22f, 0.1f, -18f),
                new Vector3(-22f, 0.1f, 18f), new Vector3(22f, 0.1f, 18f),
                new Vector3(-24f, 0.1f, 0f), new Vector3(24f, 0.1f, 0f),
                new Vector3(-8f, 0.1f, 25f), new Vector3(8f, 0.1f, -25f)
            };

            if (team == TeamId.Alpha) return fallbackAlpha[Mathf.Abs(index) % fallbackAlpha.Length];
            if (team == TeamId.Bravo) return fallbackBravo[Mathf.Abs(index) % fallbackBravo.Length];
            return fallbackRing[Mathf.Abs(index) % fallbackRing.Length];
        }

        public Vector3 GetFurthestSpawnFromPlayer()
        {
            Vector3 playerPos = localPlayer != null ? localPlayer.transform.position : Vector3.zero;
            Vector3 best = new Vector3(22f, 0.1f, 22f);
            float bestDist = -1f;

            for (int i = 0; i < 8; i++)
            {
                Vector3 candidate = GetSpawnPosition(TeamId.None, i);
                float d = Vector3.Distance(playerPos, candidate) + UnityEngine.Random.Range(-6f, 6f);
                if (d > bestDist)
                {
                    bestDist = d;
                    best = candidate;
                }
            }
            return best;
        }

        public Vector3 GetRandomMapWaypoint(Vector3 currentPos)
        {
            Vector3[] tacticalWaypoints =
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(-14f, 0f, 4f),
                new Vector3(14f, 0f, -4f),
                new Vector3(-16f, 0f, 16f),
                new Vector3(16f, 0f, -16f),
                new Vector3(0f, 0f, 14f),
                new Vector3(0f, 0f, -14f),
                new Vector3(-18f, 0f, -12f),
                new Vector3(18f, 0f, 12f)
            };
            return tacticalWaypoints[UnityEngine.Random.Range(0, tacticalWaypoints.Length)];
        }

        private static bool HasValidWeapons(WeaponData[] catalog)
        {
            if (catalog == null || catalog.Length == 0) return false;
            for (int i = 0; i < catalog.Length; i++)
            {
                if (catalog[i] != null && catalog[i].category != WeaponCategory.FragGrenade) return true;
            }
            return false;
        }

        public WeaponData[] GetFirearmCatalog()
        {
            var list = new List<WeaponData>();
            if (weaponCatalog != null)
            {
                for (int i = 0; i < weaponCatalog.Length; i++)
                {
                    if (weaponCatalog[i] != null && weaponCatalog[i].category != WeaponCategory.FragGrenade)
                    {
                        list.Add(weaponCatalog[i]);
                    }
                }
            }
            if (list.Count == 0)
            {
                list.AddRange(WeaponController.BuildRuntimeFallbackCatalog());
            }
            return list.ToArray();
        }

        private WeaponData PickBotFirearm()
        {
            WeaponData[] firearms = GetFirearmCatalog();
            return firearms[UnityEngine.Random.Range(0, Mathf.Min(4, firearms.Length))];
        }

        private void ClearAllBots()
        {
            for (int i = 0; i < _activeBots.Count; i++)
            {
                if (_activeBots[i] != null)
                {
                    _activeBots[i].OnBotKilled -= HandleBotKilled;
                    Destroy(_activeBots[i].gameObject);
                }
            }
            _activeBots.Clear();
        }

        private T GetOrAdd<T>() where T : Component
        {
            T existing = GetComponent<T>();
            return existing != null ? existing : gameObject.AddComponent<T>();
        }
    }
}
