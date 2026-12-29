using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#else
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
#endif

namespace Strikezone.Network
{
    /// <summary>
    /// WebGL- and Desktop-compatible Supabase Multiplayer & Global Leaderboard Manager for STRIKEZONE: OPS.
    /// - REST (PostgREST + RPC) via UnityWebRequest for Global Leaderboards, Live Balance Config, and 6-char Room Registry.
    /// - Realtime Broadcast via Phoenix WebSockets (.jslib WebSocket in WebGL, ClientWebSocket in Editor/Desktop)
    ///   for low-latency 6-character room transform, shooting, grenade, damage, mode-event, and score synchronization.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class SupabaseMultiplayerManager : MonoBehaviour
    {
        public const string DefaultSupabaseUrl = "https://gwrnflleassmpcigtlyo.supabase.co";
        public const string DefaultSupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6Imd3cm5mbGxlYXNzbXBjaWd0bHlvIiwicm9sZSI6ImFub24iLCJpYXQiOjE3OTg1NjI5OTQsImV4cCI6MjExNDEzODk5NH0.Gd6MYxqXnUg2ujdI70zUHUbqT1bCeT3ioCuVusk08-I";

        private static SupabaseMultiplayerManager _instance;
        public static SupabaseMultiplayerManager Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<SupabaseMultiplayerManager>();
                    if (_instance == null)
                    {
                        var go = new GameObject("[SupabaseMultiplayerManager]");
                        _instance = go.AddComponent<SupabaseMultiplayerManager>();
                        DontDestroyOnLoad(go);
                    }
                }
                return _instance;
            }
        }

        [Header("Supabase Connection")]
        [SerializeField] private string supabaseUrl = DefaultSupabaseUrl;
        [SerializeField] private string supabaseAnonKey = DefaultSupabaseAnonKey;

        [Header("Realtime Sync Tuning")]
        [SerializeField] private float transformSendRateHz = 15f;
        [SerializeField] private float heartbeatIntervalSec = 20f;
        [SerializeField] private float remotePlayerTimeoutSec = 12f;

        // Player Identity
        public string LocalPlayerId { get; private set; }
        public string Callsign { get; private set; } = "GHOST-01";
        public string ClanTag { get; private set; } = "OPS";

        // Web Portal Boot Parameters (if launched from web-portal with ?room=XXXXXX&mode=zombies)
        public string BootRoomCode { get; private set; } = string.Empty;
        public string BootGameMode { get; private set; } = string.Empty;

        // Active Room State
        public string CurrentRoomCode { get; private set; } = string.Empty;
        public string CurrentGameMode { get; private set; } = "tdm";
        public bool IsConnectedToRoom => _channelJoined && IsSocketOpen();
        public bool IsRoomHost { get; private set; }

        private readonly Dictionary<string, RemotePlayerState> _remotePlayers = new Dictionary<string, RemotePlayerState>();
        public IReadOnlyDictionary<string, RemotePlayerState> RemotePlayers => _remotePlayers;

        private readonly Dictionary<string, string> _liveConfigJsonByKey = new Dictionary<string, string>();
        public IReadOnlyDictionary<string, string> LiveConfig => _liveConfigJsonByKey;

        // Events for Gameplay, HUD, Modes & Scoreboard
        public event Action<string> OnRoomJoined;
        public event Action OnRoomLeft;
        public event Action<string> OnNetworkError;
        public event Action<RemotePlayerState> OnRemotePlayerJoined;
        public event Action<string> OnRemotePlayerLeft;
        public event Action<RemotePlayerState> OnRemotePlayerStateUpdated;
        public event Action<NetworkShootEvent> OnRemoteWeaponFired;
        public event Action<NetworkDamageEvent> OnRemoteDamageReceived;
        public event Action<NetworkGrenadeEvent> OnRemoteGrenadeThrown;
        public event Action<NetworkScoreEvent> OnRemoteScoreUpdated;
        public event Action<string, string> OnRemoteModeEvent;

        // Internal Phoenix Realtime state
        private string _currentTopic = string.Empty;
        private int _phxRefCounter = 1;
        private string _joinRef = string.Empty;
        private bool _joinSent;
        private bool _channelJoined;
        private float _nextHeartbeatTime;
        private float _nextTransformSendTime;
        private float _nextPruneCheckTime;
        private Action<bool, string> _pendingRoomCallback;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void SzWsConnect(string url);
        [DllImport("__Internal")] private static extern int SzWsSend(string json);
        [DllImport("__Internal")] private static extern int SzWsGetState();
        [DllImport("__Internal")] private static extern string SzWsPollMessage();
        [DllImport("__Internal")] private static extern void SzWsClose();
        [DllImport("__Internal")] private static extern string SzGetBootParam(string key);
#else
        private ClientWebSocket _clientWs;
        private CancellationTokenSource _wsCts;
        private readonly ConcurrentQueue<string> _incomingQueue = new ConcurrentQueue<string>();
        private volatile int _desktopWsState = 3; // 0=connecting, 1=open, 2=closing, 3=closed
#endif

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(gameObject);

            InitializePlayerIdentity();
        }

        private void Start()
        {
            FetchGameConfig(null);

            if (!string.IsNullOrEmpty(BootRoomCode) && BootRoomCode.Length == 6)
            {
                string mode = string.IsNullOrEmpty(BootGameMode) ? "tdm" : BootGameMode;
                JoinRoom(BootRoomCode, mode);
            }
        }

        private void InitializePlayerIdentity()
        {
            LocalPlayerId = PlayerPrefs.GetString("sz_device_id", string.Empty);
            if (string.IsNullOrEmpty(LocalPlayerId))
            {
                LocalPlayerId = "op-" + Guid.NewGuid().ToString("N").Substring(0, 16);
                PlayerPrefs.SetString("sz_device_id", LocalPlayerId);
            }

            string savedCallsign = PlayerPrefs.GetString("sz_callsign", string.Empty);
            if (string.IsNullOrEmpty(savedCallsign))
            {
                savedCallsign = "OPERATOR-" + UnityEngine.Random.Range(10, 99);
            }
            Callsign = SanitizeCallsign(savedCallsign);
            ClanTag = SanitizeClanTag(PlayerPrefs.GetString("sz_clantag", "OPS"));

#if UNITY_WEBGL && !UNITY_EDITOR
            string webCallsign = SzGetBootParam("callsign");
            if (!string.IsNullOrEmpty(webCallsign))
            {
                Callsign = SanitizeCallsign(webCallsign);
            }

            string webClan = SzGetBootParam("clan");
            if (!string.IsNullOrEmpty(webClan))
            {
                ClanTag = SanitizeClanTag(webClan);
            }

            string webRoom = SzGetBootParam("room");
            if (!string.IsNullOrEmpty(webRoom))
            {
                BootRoomCode = NormalizeRoomCode(webRoom);
            }

            string webMode = SzGetBootParam("mode");
            if (!string.IsNullOrEmpty(webMode))
            {
                BootGameMode = NormalizeGameMode(webMode);
            }
#endif
            PlayerPrefs.SetString("sz_callsign", Callsign);
            PlayerPrefs.SetString("sz_clantag", ClanTag);
        }

        public void SetCallsign(string newCallsign, string newClanTag = "OPS")
        {
            Callsign = SanitizeCallsign(newCallsign);
            ClanTag = SanitizeClanTag(newClanTag);
            PlayerPrefs.SetString("sz_callsign", Callsign);
            PlayerPrefs.SetString("sz_clantag", ClanTag);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Calculates how many AI bots should drop-in alongside real networked human players in the room.
        /// </summary>
        public int GetRecommendedBotCount(int targetTotalCombatants)
        {
            int humanCount = 1 + _remotePlayers.Count;
            return Mathf.Max(0, targetTotalCombatants - humanCount);
        }

        private void Update()
        {
            PumpWebSocket();
            InterpolateAndPruneRemotePlayers();
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                CloseSocketImmediate();
                _instance = null;
            }
        }

        // =====================================================================
        // 6-CHARACTER MULTIPLAYER ROOMS (CREATE / JOIN / LEAVE / BROWSE)
        // =====================================================================

        public string CreateRoom(string gameMode = "tdm", int maxPlayers = 8, bool botFill = true, Action<bool, string> onComplete = null)
        {
            string code = GenerateRoomCode();
            string normalizedMode = NormalizeGameMode(gameMode);
            IsRoomHost = true;

            StartCoroutine(RegisterRoomInDatabaseCoroutine(code, normalizedMode, maxPlayers, botFill));
            ConnectToRealtimeRoom(code, normalizedMode, onComplete);
            return code;
        }

        public void JoinRoom(string roomCode, string gameMode = "tdm", Action<bool, string> onComplete = null)
        {
            string cleanCode = NormalizeRoomCode(roomCode);
            if (cleanCode.Length != 6)
            {
                onComplete?.Invoke(false, "Room code must be 6 alphanumeric characters.");
                OnNetworkError?.Invoke("Invalid 6-character room code.");
                return;
            }

            IsRoomHost = false;
            ConnectToRealtimeRoom(cleanCode, NormalizeGameMode(gameMode), onComplete);
        }

        public void LeaveRoom()
        {
            if (_channelJoined && IsSocketOpen())
            {
                var leaveEvt = new NetworkPresenceEvent
                {
                    playerId = LocalPlayerId,
                    callsign = Callsign,
                    clanTag = ClanTag
                };
                SendBroadcast("player_leave", JsonUtility.ToJson(leaveEvt));
            }

            CloseSocketImmediate();
            _remotePlayers.Clear();
            CurrentRoomCode = string.Empty;
            _currentTopic = string.Empty;
            _channelJoined = false;
            _joinSent = false;
            IsRoomHost = false;
            OnRoomLeft?.Invoke();
        }

        public void FetchOpenRooms(string gameModeFilter, Action<List<MultiplayerRoomInfo>> onComplete)
        {
            StartCoroutine(FetchOpenRoomsCoroutine(gameModeFilter, onComplete));
        }

        private void ConnectToRealtimeRoom(string roomCode, string gameMode, Action<bool, string> onComplete)
        {
            CloseSocketImmediate();
            _remotePlayers.Clear();

            CurrentRoomCode = roomCode;
            CurrentGameMode = gameMode;
            _currentTopic = "realtime:room:" + roomCode;
            _joinSent = false;
            _channelJoined = false;
            _pendingRoomCallback = onComplete;

            string wsBase = supabaseUrl.TrimEnd('/').Replace("https://", "wss://").Replace("http://", "ws://");
            string wsUrl = $"{wsBase}/realtime/v1/websocket?apikey={UnityWebRequest.EscapeURL(supabaseAnonKey)}&vsn=1.0.0";

            OpenSocket(wsUrl);
        }

        // =====================================================================
        // REALTIME GAMEPLAY BROADCASTS (TRANSFORMS, SHOOTING, DAMAGE, SCORES)
        // =====================================================================

        public void SendLocalTransform(
            Vector3 position,
            float yawDegrees,
            float pitchDegrees,
            string weaponId = "M4A1",
            bool isCrouching = false,
            bool isAiming = false,
            int health = 100,
            int team = 0)
        {
            if (!IsConnectedToRoom || Time.unscaledTime < _nextTransformSendTime)
            {
                return;
            }

            _nextTransformSendTime = Time.unscaledTime + (1f / Mathf.Max(1f, transformSendRateHz));

            var state = new NetworkTransformPayload
            {
                playerId = LocalPlayerId,
                callsign = Callsign,
                clanTag = ClanTag,
                px = Mathf.Round(position.x * 100f) / 100f,
                py = Mathf.Round(position.y * 100f) / 100f,
                pz = Mathf.Round(position.z * 100f) / 100f,
                yaw = Mathf.Round(yawDegrees * 10f) / 10f,
                pitch = Mathf.Round(pitchDegrees * 10f) / 10f,
                weaponId = weaponId ?? "M4A1",
                crouching = isCrouching,
                aiming = isAiming,
                health = health,
                team = team
            };

            SendBroadcast("player_state", JsonUtility.ToJson(state));
        }

        public void SendWeaponFire(Vector3 origin, Vector3 direction, string weaponId, bool didHit = false, Vector3 hitPoint = default)
        {
            if (!IsConnectedToRoom) return;

            var evt = new NetworkShootEvent
            {
                playerId = LocalPlayerId,
                callsign = Callsign,
                weaponId = weaponId ?? "M4A1",
                ox = origin.x,
                oy = origin.y,
                oz = origin.z,
                dx = direction.x,
                dy = direction.y,
                dz = direction.z,
                didHit = didHit,
                hx = hitPoint.x,
                hy = hitPoint.y,
                hz = hitPoint.z
            };

            SendBroadcast("player_shoot", JsonUtility.ToJson(evt));
        }

        public void SendPlayerDamage(string targetPlayerId, int damage, string weaponId, Vector3 hitPoint, bool isKill = false)
        {
            if (!IsConnectedToRoom) return;

            var evt = new NetworkDamageEvent
            {
                attackerId = LocalPlayerId,
                attackerCallsign = Callsign,
                targetPlayerId = targetPlayerId,
                damage = damage,
                weaponId = weaponId ?? "M4A1",
                hx = hitPoint.x,
                hy = hitPoint.y,
                hz = hitPoint.z,
                isKill = isKill
            };

            SendBroadcast("player_hit", JsonUtility.ToJson(evt));
        }

        public void SendGrenadeThrow(Vector3 origin, Vector3 velocity)
        {
            if (!IsConnectedToRoom) return;

            var evt = new NetworkGrenadeEvent
            {
                playerId = LocalPlayerId,
                ox = origin.x,
                oy = origin.y,
                oz = origin.z,
                vx = velocity.x,
                vy = velocity.y,
                vz = velocity.z
            };

            SendBroadcast("grenade_throw", JsonUtility.ToJson(evt));
        }

        public void SendScoreSync(int kills, int deaths, int score, int captures = 0, int wave = 0, int team = 0)
        {
            if (!IsConnectedToRoom) return;

            var evt = new NetworkScoreEvent
            {
                playerId = LocalPlayerId,
                callsign = Callsign,
                clanTag = ClanTag,
                kills = kills,
                deaths = deaths,
                score = score,
                captures = captures,
                wave = wave,
                team = team
            };

            SendBroadcast("score_sync", JsonUtility.ToJson(evt));
        }

        public void SendModeEvent(string eventType, string eventData)
        {
            if (!IsConnectedToRoom) return;

            var evt = new NetworkModeEvent
            {
                senderId = LocalPlayerId,
                eventType = eventType ?? string.Empty,
                data = eventData ?? string.Empty
            };

            SendBroadcast("mode_event", JsonUtility.ToJson(evt));
        }

        // =====================================================================
        // GLOBAL LEADERBOARDS & LIVE CONFIG (SUPABASE POSTGREST + RPC)
        // =====================================================================

        public void SubmitLeaderboardScore(
            string gameMode,
            int score,
            int kills,
            int deaths,
            int maxWave = 0,
            int captures = 0,
            bool won = false,
            string weaponUsed = "M4A1 Tactical",
            int durationSeconds = 0,
            Action<bool> onComplete = null)
        {
            var payload = new SubmitScoreRpcPayload
            {
                p_device_id = LocalPlayerId,
                p_callsign = Callsign,
                p_clan_tag = ClanTag,
                p_game_mode = NormalizeGameMode(gameMode),
                p_score = Mathf.Max(0, score),
                p_max_wave = Mathf.Max(0, maxWave),
                p_kills = Mathf.Max(0, kills),
                p_deaths = Mathf.Max(0, deaths),
                p_captures = Mathf.Max(0, captures),
                p_won = won,
                p_weapon_used = string.IsNullOrEmpty(weaponUsed) ? "M4A1 Tactical" : weaponUsed,
                p_room_code = CurrentRoomCode.Length == 6 ? CurrentRoomCode : null,
                p_duration_seconds = Mathf.Max(0, durationSeconds)
            };

            StartCoroutine(SubmitLeaderboardScoreCoroutine(payload, onComplete));
        }

        public void FetchLeaderboard(string gameMode, int limit = 20, Action<List<LeaderboardEntry>> onComplete = null)
        {
            StartCoroutine(FetchLeaderboardCoroutine(NormalizeGameMode(gameMode), Mathf.Clamp(limit, 1, 100), onComplete));
        }

        public void FetchGameConfig(Action<IReadOnlyDictionary<string, string>> onComplete)
        {
            StartCoroutine(FetchGameConfigCoroutine(onComplete));
        }

        private IEnumerator SubmitLeaderboardScoreCoroutine(SubmitScoreRpcPayload payload, Action<bool> onComplete)
        {
            string url = $"{supabaseUrl.TrimEnd('/')}/rest/v1/rpc/submit_leaderboard_score";
            string json = JsonUtility.ToJson(payload);

            using (var req = BuildJsonRequest(url, "POST", json))
            {
                yield return req.SendWebRequest();
                bool ok = req.result == UnityWebRequest.Result.Success;
                if (!ok)
                {
                    Debug.LogWarning($"[SupabaseMultiplayer] Score submit failed: {req.error} ({req.downloadHandler?.text})");
                }
                onComplete?.Invoke(ok);
            }
        }

        private IEnumerator FetchLeaderboardCoroutine(string mode, int limit, Action<List<LeaderboardEntry>> onComplete)
        {
            string orderClause = "kills.desc,score.desc";
            if (mode == "zombies")
            {
                orderClause = "max_wave.desc,kills.desc,score.desc";
            }
            else if (mode == "ctf")
            {
                orderClause = "captures.desc,kills.desc,score.desc";
            }

            string url = $"{supabaseUrl.TrimEnd('/')}/rest/v1/leaderboard_entries?game_mode=eq.{mode}&select=id,callsign,clan_tag,game_mode,score,max_wave,kills,deaths,captures,won,weapon_used,created_at&order={orderClause}&limit={limit}";

            using (var req = BuildJsonRequest(url, "GET", null))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[SupabaseMultiplayer] Leaderboard fetch failed: {req.error}");
                    onComplete?.Invoke(new List<LeaderboardEntry>());
                    yield break;
                }

                string wrapped = "{\"items\":" + req.downloadHandler.text + "}";
                var parsed = JsonUtility.FromJson<LeaderboardListWrapper>(wrapped);
                onComplete?.Invoke(parsed?.items != null ? new List<LeaderboardEntry>(parsed.items) : new List<LeaderboardEntry>());
            }
        }

        private IEnumerator FetchGameConfigCoroutine(Action<IReadOnlyDictionary<string, string>> onComplete)
        {
            string url = $"{supabaseUrl.TrimEnd('/')}/rest/v1/game_config?select=key,category,display_name";
            using (var req = BuildJsonRequest(url, "GET", null))
            {
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    string wrapped = "{\"items\":" + req.downloadHandler.text + "}";
                    var parsed = JsonUtility.FromJson<GameConfigMetaWrapper>(wrapped);
                    if (parsed?.items != null)
                    {
                        foreach (var item in parsed.items)
                        {
                            if (!string.IsNullOrEmpty(item.key))
                            {
                                _liveConfigJsonByKey[item.key] = item.display_name;
                            }
                        }
                    }
                }
                onComplete?.Invoke(_liveConfigJsonByKey);
            }
        }

        private IEnumerator RegisterRoomInDatabaseCoroutine(string code, string mode, int maxPlayers, bool botFill)
        {
            string url = $"{supabaseUrl.TrimEnd('/')}/rest/v1/multiplayer_rooms";
            var row = new MultiplayerRoomUpsertPayload
            {
                room_code = code,
                host_callsign = Callsign,
                game_mode = mode,
                map_name = "Outpost Vanguard",
                player_count = 1,
                max_players = Mathf.Clamp(maxPlayers, 2, 16),
                bot_fill = botFill,
                status = "open"
            };

            using (var req = BuildJsonRequest(url, "POST", JsonUtility.ToJson(row)))
            {
                req.SetRequestHeader("Prefer", "resolution=merge-duplicates,return=minimal");
                yield return req.SendWebRequest();
            }
        }

        private IEnumerator FetchOpenRoomsCoroutine(string gameModeFilter, Action<List<MultiplayerRoomInfo>> onComplete)
        {
            string filter = string.IsNullOrEmpty(gameModeFilter) ? string.Empty : $"&game_mode=eq.{NormalizeGameMode(gameModeFilter)}";
            string url = $"{supabaseUrl.TrimEnd('/')}/rest/v1/multiplayer_rooms?status=eq.open{filter}&select=room_code,host_callsign,game_mode,map_name,player_count,max_players,bot_fill&order=updated_at.desc&limit=12";

            using (var req = BuildJsonRequest(url, "GET", null))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    onComplete?.Invoke(new List<MultiplayerRoomInfo>());
                    yield break;
                }

                string wrapped = "{\"items\":" + req.downloadHandler.text + "}";
                var parsed = JsonUtility.FromJson<RoomListWrapper>(wrapped);
                onComplete?.Invoke(parsed?.items != null ? new List<MultiplayerRoomInfo>(parsed.items) : new List<MultiplayerRoomInfo>());
            }
        }

        private UnityWebRequest BuildJsonRequest(string url, string method, string jsonBody)
        {
            var req = new UnityWebRequest(url, method);
            req.downloadHandler = new DownloadHandlerBuffer();
            if (!string.IsNullOrEmpty(jsonBody))
            {
                byte[] bodyBytes = Encoding.UTF8.GetBytes(jsonBody);
                req.uploadHandler = new UploadHandlerRaw(bodyBytes);
                req.SetRequestHeader("Content-Type", "application/json");
            }
            req.SetRequestHeader("apikey", supabaseAnonKey);
            req.SetRequestHeader("Authorization", "Bearer " + supabaseAnonKey);
            req.timeout = 10;
            return req;
        }

        // =====================================================================
        // PHOENIX WEBSOCKET TRANSPORT (WEBGL .JSLIB + DESKTOP CLIENTWEBSOCKET)
        // =====================================================================

        private void OpenSocket(string wsUrl)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            SzWsConnect(wsUrl);
#else
            _desktopWsState = 0;
            _wsCts = new CancellationTokenSource();
            _clientWs = new ClientWebSocket();
            _ = ConnectDesktopWebSocketAsync(wsUrl, _wsCts.Token);
#endif
        }

        private bool IsSocketOpen()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return SzWsGetState() == 1;
#else
            return _desktopWsState == 1 && _clientWs != null && _clientWs.State == WebSocketState.Open;
#endif
        }

        private void SendRawSocketText(string json)
        {
            if (!IsSocketOpen()) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            SzWsSend(json);
#else
            if (_clientWs != null && _clientWs.State == WebSocketState.Open)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                _ = _clientWs.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, _wsCts != null ? _wsCts.Token : CancellationToken.None);
            }
#endif
        }

        private string PollSocketMessage()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return SzWsPollMessage();
#else
            return _incomingQueue.TryDequeue(out string msg) ? msg : null;
#endif
        }

        private void CloseSocketImmediate()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            SzWsClose();
#else
            _desktopWsState = 3;
            try
            {
                _wsCts?.Cancel();
                if (_clientWs != null && (_clientWs.State == WebSocketState.Open || _clientWs.State == WebSocketState.Connecting))
                {
                    _ = _clientWs.CloseAsync(WebSocketCloseStatus.NormalClosure, "close", CancellationToken.None);
                }
            }
            catch (Exception) { }
            finally
            {
                _clientWs = null;
                _wsCts = null;
                while (_incomingQueue.TryDequeue(out _)) { }
            }
#endif
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        private async Task ConnectDesktopWebSocketAsync(string wsUrl, CancellationToken token)
        {
            try
            {
                await _clientWs.ConnectAsync(new Uri(wsUrl), token);
                _desktopWsState = 1;
                var buffer = new byte[16384];
                var sb = new StringBuilder();

                while (!token.IsCancellationRequested && _clientWs != null && _clientWs.State == WebSocketState.Open)
                {
                    var result = await _clientWs.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        _desktopWsState = 3;
                        break;
                    }

                    sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    if (result.EndOfMessage)
                    {
                        _incomingQueue.Enqueue(sb.ToString());
                        sb.Clear();
                    }
                }
            }
            catch (Exception)
            {
                _desktopWsState = 3;
            }
        }
#endif

        private void PumpWebSocket()
        {
            if (string.IsNullOrEmpty(_currentTopic))
            {
                return;
            }

            if (IsSocketOpen() && !_joinSent)
            {
                _joinSent = true;
                _joinRef = NextRef();
                _nextHeartbeatTime = Time.unscaledTime + heartbeatIntervalSec;

                string joinFrame =
                    "{\"topic\":\"" + EscapeJson(_currentTopic) + "\"," +
                    "\"event\":\"phx_join\"," +
                    "\"payload\":{\"config\":{\"broadcast\":{\"ack\":false,\"self\":false},\"presence\":{\"key\":\"\"},\"private\":false}}," +
                    "\"ref\":\"" + _joinRef + "\"," +
                    "\"join_ref\":\"" + _joinRef + "\"}";

                SendRawSocketText(joinFrame);
            }

            if (IsSocketOpen() && Time.unscaledTime >= _nextHeartbeatTime)
            {
                _nextHeartbeatTime = Time.unscaledTime + heartbeatIntervalSec;
                string hbRef = NextRef();
                SendRawSocketText("{\"topic\":\"phoenix\",\"event\":\"heartbeat\",\"payload\":{},\"ref\":\"" + hbRef + "\"}");
            }

            int processed = 0;
            while (processed < 64)
            {
                string raw = PollSocketMessage();
                if (string.IsNullOrEmpty(raw))
                {
                    break;
                }
                processed++;
                HandleIncomingPhoenixMessage(raw);
            }
        }

        private void SendBroadcast(string subEvent, string innerJson)
        {
            if (!_channelJoined || !IsSocketOpen()) return;

            string msgRef = NextRef();
            string frame =
                "{\"topic\":\"" + EscapeJson(_currentTopic) + "\"," +
                "\"event\":\"broadcast\"," +
                "\"payload\":{\"type\":\"broadcast\",\"event\":\"" + EscapeJson(subEvent) + "\",\"payload\":{\"data\":\"" + EscapeJson(innerJson) + "\"}}," +
                "\"ref\":\"" + msgRef + "\"}";

            SendRawSocketText(frame);
        }

        private void HandleIncomingPhoenixMessage(string rawJson)
        {
            var env = JsonUtility.FromJson<PhoenixInboundEnvelope>(rawJson);
            if (env == null || string.IsNullOrEmpty(env.@event))
            {
                return;
            }

            if (env.@event == "phx_reply" && env.@ref == _joinRef)
            {
                bool ok = env.payload != null && env.payload.status == "ok";
                _channelJoined = ok;

                var cb = _pendingRoomCallback;
                _pendingRoomCallback = null;

                if (ok)
                {
                    var joinAnnounce = new NetworkPresenceEvent
                    {
                        playerId = LocalPlayerId,
                        callsign = Callsign,
                        clanTag = ClanTag
                    };
                    SendBroadcast("player_join", JsonUtility.ToJson(joinAnnounce));
                    cb?.Invoke(true, CurrentRoomCode);
                    OnRoomJoined?.Invoke(CurrentRoomCode);
                }
                else
                {
                    cb?.Invoke(false, "Failed to join Supabase Realtime room.");
                    OnNetworkError?.Invoke("Realtime room handshake failed.");
                }
                return;
            }

            if (env.@event != "broadcast" || env.payload == null || env.payload.payload == null)
            {
                return;
            }

            string subEvent = env.payload.@event;
            string innerJson = env.payload.payload.data;
            if (string.IsNullOrEmpty(subEvent) || string.IsNullOrEmpty(innerJson))
            {
                return;
            }

            switch (subEvent)
            {
                case "player_join":
                {
                    var join = JsonUtility.FromJson<NetworkPresenceEvent>(innerJson);
                    if (join != null && !string.IsNullOrEmpty(join.playerId) && join.playerId != LocalPlayerId)
                    {
                        var remote = GetOrCreateRemotePlayer(join.playerId, join.callsign, join.clanTag);
                        OnRemotePlayerJoined?.Invoke(remote);
                    }
                    break;
                }
                case "player_leave":
                {
                    var leave = JsonUtility.FromJson<NetworkPresenceEvent>(innerJson);
                    if (leave != null && !string.IsNullOrEmpty(leave.playerId) && _remotePlayers.Remove(leave.playerId))
                    {
                        OnRemotePlayerLeft?.Invoke(leave.playerId);
                    }
                    break;
                }
                case "player_state":
                {
                    var st = JsonUtility.FromJson<NetworkTransformPayload>(innerJson);
                    if (st != null && !string.IsNullOrEmpty(st.playerId) && st.playerId != LocalPlayerId)
                    {
                        bool isNew = !_remotePlayers.ContainsKey(st.playerId);
                        var remote = GetOrCreateRemotePlayer(st.playerId, st.callsign, st.clanTag);
                        Vector3 targetPos = new Vector3(st.px, st.py, st.pz);
                        if (isNew)
                        {
                            remote.Position = targetPos;
                        }
                        remote.TargetPosition = targetPos;
                        remote.TargetYaw = st.yaw;
                        remote.Pitch = st.pitch;
                        remote.WeaponId = st.weaponId;
                        remote.IsCrouching = st.crouching;
                        remote.IsAiming = st.aiming;
                        remote.Health = st.health;
                        remote.Team = st.team;
                        remote.LastSeenTime = Time.unscaledTime;

                        if (isNew)
                        {
                            OnRemotePlayerJoined?.Invoke(remote);
                        }
                        OnRemotePlayerStateUpdated?.Invoke(remote);
                    }
                    break;
                }
                case "player_shoot":
                {
                    var shoot = JsonUtility.FromJson<NetworkShootEvent>(innerJson);
                    if (shoot != null && shoot.playerId != LocalPlayerId)
                    {
                        OnRemoteWeaponFired?.Invoke(shoot);
                    }
                    break;
                }
                case "player_hit":
                {
                    var dmg = JsonUtility.FromJson<NetworkDamageEvent>(innerJson);
                    if (dmg != null)
                    {
                        OnRemoteDamageReceived?.Invoke(dmg);
                    }
                    break;
                }
                case "grenade_throw":
                {
                    var gren = JsonUtility.FromJson<NetworkGrenadeEvent>(innerJson);
                    if (gren != null && gren.playerId != LocalPlayerId)
                    {
                        OnRemoteGrenadeThrown?.Invoke(gren);
                    }
                    break;
                }
                case "score_sync":
                {
                    var sc = JsonUtility.FromJson<NetworkScoreEvent>(innerJson);
                    if (sc != null && sc.playerId != LocalPlayerId)
                    {
                        var remote = GetOrCreateRemotePlayer(sc.playerId, sc.callsign, sc.clanTag);
                        remote.Kills = sc.kills;
                        remote.Deaths = sc.deaths;
                        remote.Score = sc.score;
                        remote.Captures = sc.captures;
                        remote.Team = sc.team;
                        remote.LastSeenTime = Time.unscaledTime;
                        OnRemoteScoreUpdated?.Invoke(sc);
                    }
                    break;
                }
                case "mode_event":
                {
                    var me = JsonUtility.FromJson<NetworkModeEvent>(innerJson);
                    if (me != null && me.senderId != LocalPlayerId)
                    {
                        OnRemoteModeEvent?.Invoke(me.eventType, me.data);
                    }
                    break;
                }
            }
        }

        private RemotePlayerState GetOrCreateRemotePlayer(string id, string callsign, string clanTag)
        {
            if (!_remotePlayers.TryGetValue(id, out var state))
            {
                state = new RemotePlayerState
                {
                    PlayerId = id,
                    Callsign = string.IsNullOrEmpty(callsign) ? "OPERATOR" : callsign,
                    ClanTag = string.IsNullOrEmpty(clanTag) ? "OPS" : clanTag,
                    Health = 100,
                    LastSeenTime = Time.unscaledTime
                };
                _remotePlayers[id] = state;
            }
            else
            {
                if (!string.IsNullOrEmpty(callsign)) state.Callsign = callsign;
                if (!string.IsNullOrEmpty(clanTag)) state.ClanTag = clanTag;
            }
            return state;
        }

        private void InterpolateAndPruneRemotePlayers()
        {
            if (_remotePlayers.Count == 0) return;

            float dt = Time.unscaledDeltaTime;
            foreach (var kv in _remotePlayers)
            {
                var rp = kv.Value;
                rp.Position = Vector3.Lerp(rp.Position, rp.TargetPosition, Mathf.Clamp01(dt * 14f));
                rp.Yaw = Mathf.LerpAngle(rp.Yaw, rp.TargetYaw, Mathf.Clamp01(dt * 16f));
            }

            if (Time.unscaledTime >= _nextPruneCheckTime)
            {
                _nextPruneCheckTime = Time.unscaledTime + 2f;
                List<string> stale = null;
                foreach (var kv in _remotePlayers)
                {
                    if (Time.unscaledTime - kv.Value.LastSeenTime > remotePlayerTimeoutSec)
                    {
                        if (stale == null) stale = new List<string>();
                        stale.Add(kv.Key);
                    }
                }

                if (stale != null)
                {
                    foreach (string id in stale)
                    {
                        _remotePlayers.Remove(id);
                        OnRemotePlayerLeft?.Invoke(id);
                    }
                }
            }
        }

        // =====================================================================
        // UTILITIES & DATA MODELS
        // =====================================================================

        private string NextRef() => (_phxRefCounter++).ToString();

        public static string GenerateRoomCode()
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            char[] chars = new char[6];
            for (int i = 0; i < 6; i++)
            {
                chars[i] = alphabet[UnityEngine.Random.Range(0, alphabet.Length)];
            }
            return new string(chars);
        }

        public static string NormalizeRoomCode(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            var sb = new StringBuilder(6);
            foreach (char c in raw.ToUpperInvariant())
            {
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    if (sb.Length == 6) break;
                }
            }
            return sb.ToString();
        }

        public static string NormalizeGameMode(string mode)
        {
            if (string.IsNullOrEmpty(mode)) return "tdm";
            string m = mode.Trim().ToLowerInvariant();
            if (m.Contains("zombie") || m == "wave") return "zombies";
            if (m == "ffa" || m.Contains("free")) return "ffa";
            if (m == "ctf" || m.Contains("flag")) return "ctf";
            return "tdm";
        }

        private static string SanitizeCallsign(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "OPERATOR";
            string trimmed = input.Trim().ToUpperInvariant();
            return trimmed.Length > 24 ? trimmed.Substring(0, 24) : (trimmed.Length < 2 ? trimmed + "1" : trimmed);
        }

        private static string SanitizeClanTag(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "OPS";
            string trimmed = input.Trim().ToUpperInvariant();
            return trimmed.Length > 6 ? trimmed.Substring(0, 6) : trimmed;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r");
        }
    }

    [Serializable]
    public class RemotePlayerState
    {
        public string PlayerId;
        public string Callsign;
        public string ClanTag;
        public Vector3 Position;
        public Vector3 TargetPosition;
        public float Yaw;
        public float TargetYaw;
        public float Pitch;
        public string WeaponId;
        public bool IsCrouching;
        public bool IsAiming;
        public int Health;
        public int Team;
        public int Kills;
        public int Deaths;
        public int Score;
        public int Captures;
        public float LastSeenTime;
    }

    [Serializable]
    public class LeaderboardEntry
    {
        public string id;
        public string callsign;
        public string clan_tag;
        public string game_mode;
        public int score;
        public int max_wave;
        public int kills;
        public int deaths;
        public int captures;
        public bool won;
        public string weapon_used;
        public string created_at;
    }

    [Serializable]
    public class MultiplayerRoomInfo
    {
        public string room_code;
        public string host_callsign;
        public string game_mode;
        public string map_name;
        public int player_count;
        public int max_players;
        public bool bot_fill;
    }

    [Serializable]
    public class NetworkPresenceEvent
    {
        public string playerId;
        public string callsign;
        public string clanTag;
    }

    [Serializable]
    public class NetworkTransformPayload
    {
        public string playerId;
        public string callsign;
        public string clanTag;
        public float px;
        public float py;
        public float pz;
        public float yaw;
        public float pitch;
        public string weaponId;
        public bool crouching;
        public bool aiming;
        public int health;
        public int team;
    }

    [Serializable]
    public class NetworkShootEvent
    {
        public string playerId;
        public string callsign;
        public string weaponId;
        public float ox;
        public float oy;
        public float oz;
        public float dx;
        public float dy;
        public float dz;
        public bool didHit;
        public float hx;
        public float hy;
        public float hz;
    }

    [Serializable]
    public class NetworkDamageEvent
    {
        public string attackerId;
        public string attackerCallsign;
        public string targetPlayerId;
        public int damage;
        public string weaponId;
        public float hx;
        public float hy;
        public float hz;
        public bool isKill;
    }

    [Serializable]
    public class NetworkGrenadeEvent
    {
        public string playerId;
        public float ox;
        public float oy;
        public float oz;
        public float vx;
        public float vy;
        public float vz;
    }

    [Serializable]
    public class NetworkScoreEvent
    {
        public string playerId;
        public string callsign;
        public string clanTag;
        public int kills;
        public int deaths;
        public int score;
        public int captures;
        public int wave;
        public int team;
    }

    [Serializable]
    public class NetworkModeEvent
    {
        public string senderId;
        public string eventType;
        public string data;
    }

    [Serializable]
    internal class SubmitScoreRpcPayload
    {
        public string p_device_id;
        public string p_callsign;
        public string p_clan_tag;
        public string p_game_mode;
        public int p_score;
        public int p_max_wave;
        public int p_kills;
        public int p_deaths;
        public int p_captures;
        public bool p_won;
        public string p_weapon_used;
        public string p_room_code;
        public int p_duration_seconds;
    }

    [Serializable]
    internal class MultiplayerRoomUpsertPayload
    {
        public string room_code;
        public string host_callsign;
        public string game_mode;
        public string map_name;
        public int player_count;
        public int max_players;
        public bool bot_fill;
        public string status;
    }

    [Serializable]
    internal class LeaderboardListWrapper
    {
        public LeaderboardEntry[] items;
    }

    [Serializable]
    internal class RoomListWrapper
    {
        public MultiplayerRoomInfo[] items;
    }

    [Serializable]
    internal class GameConfigMetaItem
    {
        public string key;
        public string category;
        public string display_name;
    }

    [Serializable]
    internal class GameConfigMetaWrapper
    {
        public GameConfigMetaItem[] items;
    }

    [Serializable]
    internal class PhoenixInnerData
    {
        public string data;
    }

    [Serializable]
    internal class PhoenixPayloadEnvelope
    {
        public string status;
        public string type;
        public string @event;
        public PhoenixInnerData payload;
    }

    [Serializable]
    internal class PhoenixInboundEnvelope
    {
        public string topic;
        public string @event;
        public string @ref;
        public PhoenixPayloadEnvelope payload;
    }
}
