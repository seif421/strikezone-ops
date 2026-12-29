using System;
using System.Collections.Generic;
using Strikezone.AI;
using Strikezone.Core;
using Strikezone.Player;
using Strikezone.Weapons;
using UnityEngine;
using UnityEngine.AI;

namespace Strikezone.Modes
{
    public class ZombieSurvivalMode : MonoBehaviour
    {
        [Header("Zombies Configuration")]
        [SerializeField] private int startingPoints = 500;
        [SerializeField] private int baseZombiesPerWave = 6;
        [SerializeField] private int maxConcurrentZombies = 22;
        [SerializeField] private float powerUpDropChance = 0.16f;
        [SerializeField] private GameObject zombieModelPrefab;
        [SerializeField] private GameObject mysteryBoxPropPrefab;
        [SerializeField] private GameObject packAPunchPropPrefab;
        [SerializeField] private AudioClip mysteryBoxJingleClip;
        [SerializeField] private AudioClip packAPunchSfxClip;
        [SerializeField] private AudioClip powerUpPickupClip;

        private GameModeManager _manager;
        private readonly List<ZombieAI> _activeZombies = new List<ZombieAI>();
        private readonly List<GameObject> _modeInteractables = new List<GameObject>();

        private int _currentWave;
        private int _points;
        private int _zombiesRemainingToSpawn;
        private float _nextSpawnTime;
        private float _betweenWaveCountdown;
        private bool _waitingForNextWave;

        private float _doublePointsEndTime;
        private float _instaKillEndTime;

        public int CurrentWave => _currentWave;
        public int Points => _points;
        public int ActiveZombieCount => _activeZombies.Count + _zombiesRemainingToSpawn;
        public bool IsDoublePointsActive => Time.time < _doublePointsEndTime;
        public bool IsInstaKillActive => Time.time < _instaKillEndTime;
        public float DoublePointsRemaining => Mathf.Max(0f, _doublePointsEndTime - Time.time);
        public float InstaKillRemaining => Mathf.Max(0f, _instaKillEndTime - Time.time);

        public event Action<int> OnWaveStarted;
        public event Action<int> OnPointsChanged;

        public void BeginMode(GameModeManager manager)
        {
            _manager = manager;
            enabled = true;

            _points = startingPoints;
            _currentWave = 0;
            _doublePointsEndTime = 0f;
            _instaKillEndTime = 0f;

            ClearZombiesAndStations();
            SpawnZombiesEconomyStations();

            if (_manager.LocalPlayer != null && _manager.LocalPlayer.WeaponController != null)
            {
                // Classic Zombies starts with M1911 Tactical; Wall-Buys & Mystery Box unlock all weapons
                _manager.LocalPlayer.WeaponController.InitializeLoadout(true);
            }

            // Spawn 2 allied tactical squad bots to watch your flank!
            _manager.SpawnAlliedSquadBots(2);

            OnPointsChanged?.Invoke(_points);
            StartNextWave();
        }

        public void StopMode()
        {
            ClearZombiesAndStations();
            enabled = false;
        }

        private void Update()
        {
            if (_manager == null || _manager.IsMatchOver) return;

            if (_manager.LocalPlayer != null && _manager.LocalPlayer.WeaponController != null)
            {
                _manager.LocalPlayer.WeaponController.InstaKillActive = IsInstaKillActive;
            }

            // Clean up destroyed zombies
            for (int i = _activeZombies.Count - 1; i >= 0; i--)
            {
                if (_activeZombies[i] == null || !_activeZombies[i].IsAlive)
                {
                    _activeZombies.RemoveAt(i);
                }
            }

            if (_waitingForNextWave)
            {
                _betweenWaveCountdown -= Time.deltaTime;
                if (_betweenWaveCountdown <= 0f)
                {
                    _waitingForNextWave = false;
                    StartNextWave();
                }
                return;
            }

            if (_zombiesRemainingToSpawn > 0 && _activeZombies.Count < maxConcurrentZombies && Time.time >= _nextSpawnTime)
            {
                SpawnSingleZombie();
                _zombiesRemainingToSpawn--;
                float spawnInterval = Mathf.Max(0.45f, 1.9f - (_currentWave - 1) * 0.14f);
                _nextSpawnTime = Time.time + spawnInterval;
            }

            if (_zombiesRemainingToSpawn <= 0 && _activeZombies.Count == 0)
            {
                _waitingForNextWave = true;
                _betweenWaveCountdown = 5.5f;
                AnnounceCallout($"WAVE {_currentWave} CLEARED — RESUPPLYING");
                if (_manager.LocalPlayer != null)
                {
                    _manager.LocalPlayer.Health.Heal(100f);
                }
            }
        }

        private void StartNextWave()
        {
            _currentWave++;
            _zombiesRemainingToSpawn = baseZombiesPerWave + (_currentWave - 1) * 4;
            _nextSpawnTime = Time.time + 1.2f;

            OnWaveStarted?.Invoke(_currentWave);
            AnnounceCallout($"WAVE {_currentWave} INCOMING", "wave_incoming");
        }

        private void SpawnSingleZombie()
        {
            Vector3 spawnPos = _manager.GetFurthestSpawnFromPlayer();
            if (NavMesh.SamplePosition(spawnPos, out NavMeshHit navHit, 8f, NavMesh.AllAreas))
            {
                spawnPos = navHit.position;
            }

            GameObject zObj = new GameObject($"Zombie_W{_currentWave}_{UnityEngine.Random.Range(100, 999)}");
            zObj.transform.position = spawnPos;
            zObj.AddComponent<NavMeshAgent>();
            ZombieAI zAi = zObj.AddComponent<ZombieAI>();
            zAi.InitializeForWave(_currentWave, this, zombieModelPrefab, _manager.GetAudioClip("zombie_groan"));

            _activeZombies.Add(zAi);
            _manager.RegisterDamageable(zAi);
        }

        public void NotifyZombieHit(ZombieAI zombie, DamageInfo info, bool killed)
        {
            int mult = IsDoublePointsActive ? 2 : 1;
            bool localAttacker = _manager.LocalPlayer != null && info.Attacker == _manager.LocalPlayer.gameObject;

            if (localAttacker)
            {
                int earned = 10 * mult;
                if (killed)
                {
                    earned += (info.IsHeadshot ? 140 : (info.IsExplosion ? 60 : 90)) * mult;
                }
                AddPoints(earned);
            }

            if (killed)
            {
                _manager.RecordKill(info.AttackerName, info.WeaponName, "ZOMBIE", info.IsHeadshot, localAttacker, false);

                if (zombie != null && UnityEngine.Random.value <= powerUpDropChance)
                {
                    SpawnRandomPowerUp(zombie.transform.position);
                }
            }
        }

        public void AddPoints(int delta)
        {
            if (delta <= 0) return;
            _points += delta;
            if (_manager != null)
            {
                _manager.SetLocalScore(_points);
            }
            OnPointsChanged?.Invoke(_points);
        }

        public bool TrySpendPoints(int cost)
        {
            if (_points < cost)
            {
                AnnounceCallout($"INSUFFICIENT POINTS ({_points}/{cost})");
                return false;
            }

            _points -= cost;
            if (_manager != null)
            {
                _manager.SetLocalScore(_points);
            }
            OnPointsChanged?.Invoke(_points);
            return true;
        }

        private void SpawnRandomPowerUp(Vector3 pos)
        {
            PowerUpType type = (PowerUpType)UnityEngine.Random.Range(0, 3);
            GameObject go = new GameObject("PowerUp_" + type);
            go.transform.position = pos + Vector3.up * 0.4f;
            ZombiePowerUpPickup pickup = go.AddComponent<ZombiePowerUpPickup>();
            pickup.Initialize(type, this);
            _modeInteractables.Add(go);
        }

        public void ActivatePowerUp(PowerUpType type, PlayerController collector)
        {
            if (powerUpPickupClip != null && collector != null)
            {
                AudioSource.PlayClipAtPoint(powerUpPickupClip, collector.transform.position, 0.85f);
            }

            switch (type)
            {
                case PowerUpType.MaxAmmo:
                    if (collector != null && collector.WeaponController != null)
                    {
                        collector.WeaponController.RefillAllAmmo();
                    }
                    AnnounceCallout("MAX AMMO!", "max_ammo");
                    break;

                case PowerUpType.InstaKill:
                    _instaKillEndTime = Time.time + 25f;
                    AnnounceCallout("INSTA-KILL ACTIVE (25s)!", "insta_kill");
                    break;

                case PowerUpType.DoublePoints:
                    _doublePointsEndTime = Time.time + 30f;
                    AnnounceCallout("DOUBLE POINTS (2X - 30s)!", "double_points");
                    break;
            }
        }

        private void SpawnZombiesEconomyStations()
        {
            WeaponData[] catalog = _manager.GetFirearmCatalog();
            if (catalog == null || catalog.Length == 0) return;

            // 4 Glowing Wall-Buys across ruined city facades
            Vector3[] wallPositions =
            {
                new Vector3(-11.5f, 1.35f, 8.8f),
                new Vector3(11.5f, 1.35f, -8.8f),
                new Vector3(-18.5f, 1.35f, -14.2f),
                new Vector3(18.5f, 1.35f, 14.2f)
            };
            Quaternion[] wallRots =
            {
                Quaternion.Euler(0f, 90f, 0f),
                Quaternion.Euler(0f, -90f, 0f),
                Quaternion.Euler(0f, 0f, 0f),
                Quaternion.Euler(0f, 180f, 0f)
            };

            for (int i = 0; i < wallPositions.Length && i < catalog.Length; i++)
            {
                GameObject wbObj = new GameObject("WallBuy_" + catalog[i].weaponName);
                wbObj.transform.SetPositionAndRotation(wallPositions[i], wallRots[i]);
                WallBuyStation station = wbObj.AddComponent<WallBuyStation>();
                station.Configure(catalog[i], this);
                _modeInteractables.Add(wbObj);
            }

            // 950-pt Mystery Box in central plaza courtyard
            GameObject boxObj = new GameObject("MysteryBox_950");
            boxObj.transform.SetPositionAndRotation(new Vector3(0f, 0f, 6.5f), Quaternion.Euler(0f, 180f, 0f));
            MysteryBoxStation box = boxObj.AddComponent<MysteryBoxStation>();
            box.Configure(catalog, this, 950, mysteryBoxPropPrefab, mysteryBoxJingleClip);
            _modeInteractables.Add(boxObj);

            // Pack-a-Punch Forge in northern command bunker ruin
            GameObject papObj = new GameObject("PackAPunch_Station");
            papObj.transform.SetPositionAndRotation(new Vector3(0f, 0f, -22.5f), Quaternion.identity);
            PackAPunchStation pap = papObj.AddComponent<PackAPunchStation>();
            pap.Configure(this, 5000, packAPunchPropPrefab, packAPunchSfxClip);
            _modeInteractables.Add(papObj);
        }

        public void AnnounceCallout(string bannerText, string audioKey = null)
        {
            if (_manager != null)
            {
                _manager.BroadcastAnnouncement(bannerText, audioKey);
            }
        }

        private void ClearZombiesAndStations()
        {
            for (int i = 0; i < _activeZombies.Count; i++)
            {
                if (_activeZombies[i] != null) Destroy(_activeZombies[i].gameObject);
            }
            _activeZombies.Clear();

            for (int i = 0; i < _modeInteractables.Count; i++)
            {
                if (_modeInteractables[i] != null) Destroy(_modeInteractables[i]);
            }
            _modeInteractables.Clear();
        }
    }
}
