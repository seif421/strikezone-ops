using System;
using Strikezone.Player;
using UnityEngine;

namespace Strikezone.Weapons
{
    public class GrenadeThrower : MonoBehaviour
    {
        [Header("M67 Frag Settings")]
        [SerializeField] private WeaponData fragWeaponData;
        [SerializeField] private int startingGrenades = 2;
        [SerializeField] private int maxGrenades = 4;
        [SerializeField] private float throwVelocity = 19.5f;
        [SerializeField] private float upwardArcBoost = 2.6f;
        [SerializeField] private float throwCooldown = 0.85f;
        [SerializeField] private AudioClip throwPinClip;
        [SerializeField] private AudioClip explosionClip;

        private int _currentGrenades;
        private float _lastThrowTime = -10f;
        private PlayerHealth _playerHealth;
        private CameraSwitcher _cameraSwitcher;

        public int CurrentGrenades => _currentGrenades;
        public int MaxGrenades => maxGrenades;
        public WeaponData FragWeaponData => fragWeaponData;

        public event Action<int, int> OnGrenadeCountChanged;

        private void Awake()
        {
            _playerHealth = GetComponent<PlayerHealth>();
            _cameraSwitcher = GetComponent<CameraSwitcher>();
            _currentGrenades = startingGrenades;

            if (_playerHealth != null)
            {
                _playerHealth.OnRespawned += RefillStartingGrenades;
            }
        }

        private void Start()
        {
            OnGrenadeCountChanged?.Invoke(_currentGrenades, maxGrenades);
        }

        private void OnDestroy()
        {
            if (_playerHealth != null)
            {
                _playerHealth.OnRespawned -= RefillStartingGrenades;
            }
        }

        public void RefillStartingGrenades()
        {
            _currentGrenades = Mathf.Max(_currentGrenades, startingGrenades);
            OnGrenadeCountChanged?.Invoke(_currentGrenades, maxGrenades);
        }

        public void RefillMaxGrenades()
        {
            _currentGrenades = maxGrenades;
            OnGrenadeCountChanged?.Invoke(_currentGrenades, maxGrenades);
        }

        public bool TryThrowGrenade()
        {
            if (_currentGrenades <= 0) return false;
            if (Time.time - _lastThrowTime < throwCooldown) return false;
            if (_playerHealth != null && !_playerHealth.IsAlive) return false;

            _lastThrowTime = Time.time;
            _currentGrenades--;
            OnGrenadeCountChanged?.Invoke(_currentGrenades, maxGrenades);

            Transform origin = _cameraSwitcher != null ? _cameraSwitcher.AimOriginTransform : transform;
            Vector3 spawnPos = origin.position + origin.forward * 0.65f - origin.up * 0.08f;

            GameObject grenadeObj;
            if (fragWeaponData != null && fragWeaponData.modelPrefab != null)
            {
                grenadeObj = Instantiate(fragWeaponData.modelPrefab, spawnPos, Quaternion.identity);
                grenadeObj.name = "M67_FragGrenade_Live";
            }
            else
            {
                grenadeObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                grenadeObj.name = "M67_FragGrenade_Live";
                grenadeObj.transform.position = spawnPos;
                grenadeObj.transform.localScale = new Vector3(0.14f, 0.16f, 0.14f);
                var renderer = grenadeObj.GetComponent<Renderer>();
                if (renderer != null)
                {
                    Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                    if (lit != null)
                    {
                        Material mat = new Material(lit);
                        mat.color = new Color(0.22f, 0.28f, 0.18f);
                        renderer.material = mat;
                    }
                }
            }

            if (grenadeObj.GetComponent<Collider>() == null)
            {
                var sc = grenadeObj.AddComponent<SphereCollider>();
                sc.radius = 0.08f;
            }

            Collider grenadeCol = grenadeObj.GetComponent<Collider>();
            PhysicsMaterial bounceMat = new PhysicsMaterial("GrenadeBounce")
            {
                bounciness = 0.42f,
                dynamicFriction = 0.45f,
                staticFriction = 0.5f,
                bounceCombine = PhysicsMaterialCombine.Maximum
            };
            grenadeCol.material = bounceMat;

            Collider playerCol = GetComponent<Collider>();
            if (playerCol != null && grenadeCol != null)
            {
                Physics.IgnoreCollision(playerCol, grenadeCol, true);
            }

            Rigidbody rb = grenadeObj.GetComponent<Rigidbody>();
            if (rb == null) rb = grenadeObj.AddComponent<Rigidbody>();
            rb.mass = 0.42f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.linearVelocity = origin.forward * throwVelocity + Vector3.up * upwardArcBoost;
            rb.angularVelocity = new Vector3(8f, 3f, 5f);

            FragGrenadeProjectile proj = grenadeObj.GetComponent<FragGrenadeProjectile>();
            if (proj == null) proj = grenadeObj.AddComponent<FragGrenadeProjectile>();

            string attackerName = _playerHealth != null ? _playerHealth.DisplayName : "VANGUARD-1";
            var team = _playerHealth != null ? _playerHealth.Team : Core.TeamId.Alpha;
            proj.Initialize(gameObject, attackerName, team, explosionClip);

            if (throwPinClip != null)
            {
                AudioSource.PlayClipAtPoint(throwPinClip, spawnPos, 0.75f);
            }

            return true;
        }
    }
}
