using System.Collections.Generic;
using Strikezone.Core;
using Strikezone.Network;
using Strikezone.Weapons;
using UnityEngine;

namespace Strikezone.Modes
{
    /// <summary>
    /// Direct gameplay integration bridge for Strikezone.Network.SupabaseMultiplayerManager.
    /// Handles 6-character rooms, Web Portal URL boot parameters, live remote operator avatars,
    /// weapon tracer replication, and global Supabase leaderboard submission.
    /// </summary>
    public class NetworkBridge : MonoBehaviour
    {
        [SerializeField] private GameObject remoteOperatorModelPrefab;

        private readonly Dictionary<string, GameObject> _remoteAvatars = new Dictionary<string, GameObject>();

        public string ActiveRoomCode => SupabaseMultiplayerManager.Instance != null
            ? SupabaseMultiplayerManager.Instance.CurrentRoomCode
            : string.Empty;

        public bool IsConnected => SupabaseMultiplayerManager.Instance != null && SupabaseMultiplayerManager.Instance.IsConnectedToRoom;

        private void OnEnable()
        {
            var net = SupabaseMultiplayerManager.Instance;
            if (net != null)
            {
                net.OnRemotePlayerStateUpdated += HandleRemoteState;
                net.OnRemotePlayerLeft += HandleRemoteLeft;
                net.OnRemoteWeaponFired += HandleRemoteShot;
            }
        }

        private void OnDisable()
        {
            var net = SupabaseMultiplayerManager.Instance;
            if (net != null)
            {
                net.OnRemotePlayerStateUpdated -= HandleRemoteState;
                net.OnRemotePlayerLeft -= HandleRemoteLeft;
                net.OnRemoteWeaponFired -= HandleRemoteShot;
            }
        }

        public void SetRemoteOperatorPrefab(GameObject prefab)
        {
            remoteOperatorModelPrefab = prefab;
        }

        public bool TryGetWebBootMode(out GameModeType bootMode)
        {
            bootMode = GameModeType.ZombieSurvival;
            var net = SupabaseMultiplayerManager.Instance;
            if (net == null || string.IsNullOrEmpty(net.BootGameMode)) return false;

            switch (net.BootGameMode.ToLowerInvariant())
            {
                case "zombies":
                case "zombie":
                    bootMode = GameModeType.ZombieSurvival;
                    return true;
                case "tdm":
                    bootMode = GameModeType.TeamDeathmatch;
                    return true;
                case "ffa":
                    bootMode = GameModeType.FreeForAll;
                    return true;
                case "ctf":
                    bootMode = GameModeType.CaptureTheFlag;
                    return true;
                default:
                    return false;
            }
        }

        public string CreateRoom(string callsign, GameModeType mode)
        {
            var net = SupabaseMultiplayerManager.Instance;
            if (!string.IsNullOrWhiteSpace(callsign))
            {
                net.SetCallsign(callsign);
            }
            string code = net.CreateRoom(ToModeKey(mode), 8, true);
            PlayerPrefs.SetString("STRIKEZONE_ROOM_CODE", code);
            return code;
        }

        public bool JoinRoom(string roomCode, string callsign, GameModeType mode = GameModeType.TeamDeathmatch)
        {
            if (string.IsNullOrWhiteSpace(roomCode)) return false;
            var net = SupabaseMultiplayerManager.Instance;
            if (!string.IsNullOrWhiteSpace(callsign))
            {
                net.SetCallsign(callsign);
            }

            string clean = roomCode.Trim().ToUpperInvariant();
            if (clean.Length != 6) return false;

            PlayerPrefs.SetString("STRIKEZONE_ROOM_CODE", clean);
            if (net.CurrentRoomCode != clean || !net.IsConnectedToRoom)
            {
                net.JoinRoom(clean, ToModeKey(mode));
            }
            return true;
        }

        public int GetRecommendedBotCount(int targetTotalCombatants)
        {
            var net = SupabaseMultiplayerManager.Instance;
            return net != null ? net.GetRecommendedBotCount(targetTotalCombatants) : Mathf.Max(0, targetTotalCombatants - 1);
        }

        public void SyncLocalPlayerTransform(Vector3 position, Quaternion rotation, float health, string weaponId = "M4A1", bool crouching = false, bool aiming = false, TeamId team = TeamId.Alpha)
        {
            var net = SupabaseMultiplayerManager.Instance;
            if (net == null || !net.IsConnectedToRoom) return;

            net.SendLocalTransform(
                position,
                rotation.eulerAngles.y,
                0f,
                weaponId,
                crouching,
                aiming,
                Mathf.RoundToInt(health),
                (int)team);
        }

        public void BroadcastLocalShot(Vector3 origin, Vector3 hitPoint, string weaponId)
        {
            var net = SupabaseMultiplayerManager.Instance;
            if (net == null || !net.IsConnectedToRoom) return;

            Vector3 dir = (hitPoint - origin).normalized;
            net.SendWeaponFire(origin, dir, weaponId, true, hitPoint);
        }

        public void SubmitLeaderboardScore(
            string callsign,
            GameModeType mode,
            int score,
            int kills,
            int deaths,
            int waveOrCaptures,
            bool won,
            string weaponUsed = "M4A1 Tactical",
            int durationSeconds = 0)
        {
            var net = SupabaseMultiplayerManager.Instance;
            if (net == null) return;

            if (!string.IsNullOrWhiteSpace(callsign))
            {
                net.SetCallsign(callsign);
            }

            int maxWave = mode == GameModeType.ZombieSurvival ? waveOrCaptures : 0;
            int captures = mode == GameModeType.CaptureTheFlag ? waveOrCaptures : 0;

            net.SubmitLeaderboardScore(
                ToModeKey(mode),
                score,
                kills,
                deaths,
                maxWave,
                captures,
                won,
                weaponUsed,
                durationSeconds);
        }

        private void HandleRemoteState(RemotePlayerState state)
        {
            if (state == null || string.IsNullOrEmpty(state.PlayerId)) return;

            if (!_remoteAvatars.TryGetValue(state.PlayerId, out GameObject avatar) || avatar == null)
            {
                avatar = BuildRemoteAvatar(state.Callsign);
                _remoteAvatars[state.PlayerId] = avatar;
            }

            avatar.transform.SetPositionAndRotation(state.Position, Quaternion.Euler(0f, state.Yaw, 0f));
        }

        private void HandleRemoteLeft(string playerId)
        {
            if (_remoteAvatars.TryGetValue(playerId, out GameObject avatar))
            {
                if (avatar != null) Destroy(avatar);
                _remoteAvatars.Remove(playerId);
            }
        }

        private static void HandleRemoteShot(NetworkShootEvent evt)
        {
            Vector3 origin = new Vector3(evt.ox, evt.oy, evt.oz);
            Vector3 end = evt.didHit
                ? new Vector3(evt.hx, evt.hy, evt.hz)
                : origin + new Vector3(evt.dx, evt.dy, evt.dz) * 60f;
            WeaponController.SpawnBulletTracer(origin, end, false);
        }

        private GameObject BuildRemoteAvatar(string callsign)
        {
            GameObject root = new GameObject("RemoteOperator_" + callsign);
            if (remoteOperatorModelPrefab != null)
            {
                GameObject model = Instantiate(remoteOperatorModelPrefab, root.transform);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
            }
            else
            {
                GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                body.transform.SetParent(root.transform, false);
                body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            }
            return root;
        }

        private static string ToModeKey(GameModeType mode)
        {
            return mode switch
            {
                GameModeType.ZombieSurvival => "zombies",
                GameModeType.TeamDeathmatch => "tdm",
                GameModeType.FreeForAll => "ffa",
                GameModeType.CaptureTheFlag => "ctf",
                _ => "tdm"
            };
        }
    }
}
