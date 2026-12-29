using System;
using System.Collections;
using Strikezone.Core;
using UnityEngine;

namespace Strikezone.Player
{
    public class PlayerHealth : MonoBehaviour, IDamageable
    {
        [Header("Vitals")]
        [SerializeField] private string callsign = "VANGUARD-1";
        [SerializeField] private TeamId team = TeamId.Alpha;
        [SerializeField] private float maxHealth = 100f;
        [SerializeField] private float regenDelay = 4.5f;
        [SerializeField] private float regenRate = 28f;
        [SerializeField] private float spawnProtectionSeconds = 1.5f;

        private float _currentHealth;
        private float _lastDamageTime;
        private float _spawnTime;
        private bool _isDead;

        public string DisplayName
        {
            get => callsign;
            set => callsign = string.IsNullOrWhiteSpace(value) ? "VANGUARD-1" : value;
        }

        public TeamId Team
        {
            get => team;
            set => team = value;
        }

        public float CurrentHealth => _currentHealth;
        public float MaxHealth => maxHealth;
        public float NormalizedHealth => maxHealth > 0f ? Mathf.Clamp01(_currentHealth / maxHealth) : 0f;
        public bool IsAlive => !_isDead && _currentHealth > 0f;
        public Transform Transform => transform;

        public event Action<float, float> OnHealthChanged;
        public event Action<DamageInfo> OnDamaged;
        public event Action<DamageInfo> OnDeath;
        public event Action OnRespawned;

        private void Awake()
        {
            string savedCallsign = PlayerPrefs.GetString("STRIKEZONE_CALLSIGN", "");
            if (!string.IsNullOrWhiteSpace(savedCallsign))
            {
                callsign = savedCallsign;
            }
            ResetFullHealth();
        }

        private void Update()
        {
            if (_isDead) return;

            if (_currentHealth < maxHealth && Time.time - _lastDamageTime >= regenDelay)
            {
                _currentHealth = Mathf.Min(maxHealth, _currentHealth + regenRate * Time.deltaTime);
                OnHealthChanged?.Invoke(_currentHealth, maxHealth);
            }
        }

        public void ResetFullHealth()
        {
            _isDead = false;
            _currentHealth = maxHealth;
            _spawnTime = Time.time;
            _lastDamageTime = -99f;
            OnHealthChanged?.Invoke(_currentHealth, maxHealth);
        }

        public void ApplyDamage(DamageInfo info)
        {
            if (_isDead) return;
            if (Time.time - _spawnTime < spawnProtectionSeconds) return;

            // Friendly fire off in team modes unless self-explosion
            if (info.Attacker != null && info.Attacker != gameObject &&
                team != TeamId.None && info.AttackerTeam == team)
            {
                return;
            }

            float finalDamage = Mathf.Max(1f, info.Amount);
            if (info.IsHeadshot)
            {
                finalDamage *= 1.5f;
            }

            _currentHealth = Mathf.Max(0f, _currentHealth - finalDamage);
            _lastDamageTime = Time.time;

            info.Amount = finalDamage;
            OnHealthChanged?.Invoke(_currentHealth, maxHealth);
            OnDamaged?.Invoke(info);

            if (_currentHealth <= 0f)
            {
                _isDead = true;
                OnDeath?.Invoke(info);
            }
        }

        public void Heal(float amount)
        {
            if (_isDead || amount <= 0f) return;
            _currentHealth = Mathf.Min(maxHealth, _currentHealth + amount);
            OnHealthChanged?.Invoke(_currentHealth, maxHealth);
        }

        public void RespawnAt(Vector3 position, Quaternion rotation, float delaySeconds = 0f)
        {
            if (delaySeconds <= 0.01f)
            {
                ExecuteRespawn(position, rotation);
            }
            else
            {
                StartCoroutine(RespawnRoutine(position, rotation, delaySeconds));
            }
        }

        private IEnumerator RespawnRoutine(Vector3 position, Quaternion rotation, float delay)
        {
            yield return new WaitForSeconds(delay);
            ExecuteRespawn(position, rotation);
        }

        private void ExecuteRespawn(Vector3 position, Quaternion rotation)
        {
            var cc = GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;

            transform.SetPositionAndRotation(position, rotation);

            if (cc != null) cc.enabled = true;

            ResetFullHealth();
            OnRespawned?.Invoke();
        }
    }
}
