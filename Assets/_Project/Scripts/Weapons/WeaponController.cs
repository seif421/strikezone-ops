using System;
using System.Collections;
using System.Collections.Generic;
using Strikezone.Core;
using Strikezone.Player;
using UnityEngine;

namespace Strikezone.Weapons
{
    [Serializable]
    public class WeaponSlotState
    {
        public WeaponData Data;
        public int CurrentMag;
        public int ReserveAmmo;
        public bool IsPackAPunched;

        public string DisplayName => Data == null ? "UNARMED" : (IsPackAPunched ? Data.packAPunchedName : Data.weaponName);
        public int EffectiveMagSize => Data == null ? 0 : (IsPackAPunched ? Mathf.RoundToInt(Data.magazineSize * 1.5f) : Data.magazineSize);
        public int EffectiveMaxReserve => Data == null ? 0 : (IsPackAPunched ? Data.maxReserveAmmo * 2 : Data.maxReserveAmmo);
        public float EffectiveDamage => Data == null ? 0f : (IsPackAPunched ? Data.damage * 2.2f : Data.damage);
    }

    public class WeaponController : MonoBehaviour
    {
        [Header("Loadout Catalog (5 Firearms)")]
        [SerializeField] private WeaponData[] defaultLoadout;
        [SerializeField] private Transform firstPersonWeaponMount;
        [SerializeField] private Transform thirdPersonWeaponMount;
        [SerializeField] private AudioClip hitmarkerClip;

        private readonly List<WeaponSlotState> _slots = new List<WeaponSlotState>();
        private int _activeSlotIndex;
        private bool _triggerHeld;
        private bool _isAds;
        private bool _isReloading;
        private float _nextFireTime;
        private float _planarSpeed;
        private bool _isCrouching;
        private bool _isAirborne;
        private float _currentSpreadDegrees;
        private bool _instaKillActive;

        private PlayerController _playerController;
        private PlayerHealth _playerHealth;
        private CameraSwitcher _cameraSwitcher;
        private AudioSource _audioSource;

        private GameObject _activeFpModel;
        private GameObject _activeTpModel;
        private Transform _muzzleTransform;
        private Light _muzzleLight;
        private Vector3 _viewmodelKickOffset;
        private float _reloadAnimProgress;
        private float _bobTimer;

        private static readonly Dictionary<string, AudioClip> SynthAudioCache = new Dictionary<string, AudioClip>();

        public WeaponData CurrentWeapon => CurrentSlot?.Data;
        public WeaponSlotState CurrentSlot => (_activeSlotIndex >= 0 && _activeSlotIndex < _slots.Count) ? _slots[_activeSlotIndex] : null;
        public IReadOnlyList<WeaponSlotState> Slots => _slots;
        public int ActiveSlotIndex => _activeSlotIndex;
        public bool IsReloading => _isReloading;
        public float CurrentSpreadDegrees => _currentSpreadDegrees;
        public bool InstaKillActive { get => _instaKillActive; set => _instaKillActive = value; }

        public event Action<WeaponSlotState, int> OnWeaponChanged;
        public event Action<int, int> OnAmmoChanged;
        public event Action<bool, bool> OnHitConfirmed; // (isHeadshot, isKill)
        public event Action<Vector3, Vector3> OnWeaponFired; // (origin, hitPoint)

        private void Awake()
        {
            _playerController = GetComponent<PlayerController>();
            _playerHealth = GetComponent<PlayerHealth>();
            _cameraSwitcher = GetComponent<CameraSwitcher>();

            _audioSource = GetComponent<AudioSource>();
            if (_audioSource == null)
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
                _audioSource.spatialBlend = 0f;
                _audioSource.playOnAwake = false;
            }

            EnsureMountsExist();
            InitializeLoadout(false);

            if (_playerHealth != null)
            {
                _playerHealth.OnRespawned += HandleRespawn;
            }
        }

        private void OnDestroy()
        {
            if (_playerHealth != null)
            {
                _playerHealth.OnRespawned -= HandleRespawn;
            }
        }

        private void EnsureMountsExist()
        {
            if (firstPersonWeaponMount == null)
            {
                Transform pivot = transform.Find("CameraLookPivot");
                if (pivot != null)
                {
                    Transform existing = pivot.Find("FPWeaponMount");
                    if (existing != null)
                    {
                        firstPersonWeaponMount = existing;
                    }
                    else
                    {
                        GameObject mount = new GameObject("FPWeaponMount");
                        mount.transform.SetParent(pivot, false);
                        mount.transform.localPosition = new Vector3(0.24f, -0.22f, 0.44f);
                        firstPersonWeaponMount = mount.transform;
                    }
                }
            }

            if (thirdPersonWeaponMount == null)
            {
                Transform existing = transform.Find("TPWeaponMount");
                if (existing != null)
                {
                    thirdPersonWeaponMount = existing;
                }
                else
                {
                    GameObject mount = new GameObject("TPWeaponMount");
                    mount.transform.SetParent(transform, false);
                    mount.transform.localPosition = new Vector3(0.26f, 1.25f, 0.35f);
                    thirdPersonWeaponMount = mount.transform;
                }
            }
        }

        public void SetWeaponCatalog(WeaponData[] catalog, bool zombiesStartingLoadout)
        {
            if (catalog != null && catalog.Length > 0)
            {
                defaultLoadout = catalog;
            }
            InitializeLoadout(zombiesStartingLoadout);
        }

        private static bool HasAnyValidFirearm(WeaponData[] arr)
        {
            if (arr == null || arr.Length == 0) return false;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] != null && arr[i].category != WeaponCategory.FragGrenade) return true;
            }
            return false;
        }

        public void InitializeLoadout(bool zombiesPistolStart)
        {
            _slots.Clear();

            if (!HasAnyValidFirearm(defaultLoadout))
            {
                defaultLoadout = BuildRuntimeFallbackCatalog();
            }

            if (zombiesPistolStart)
            {
                // Classic Zombies starts with M1911 Tactical (plus knife/frag); players buy/box the rest,
                // while still keeping up to 5 weapon slots unlockable via Wall-Buys & Mystery Box!
                WeaponData pistol = null;
                for (int i = 0; i < defaultLoadout.Length; i++)
                {
                    if (defaultLoadout[i] != null && defaultLoadout[i].category == WeaponCategory.Pistol)
                    {
                        pistol = defaultLoadout[i];
                        break;
                    }
                }
                if (pistol == null) pistol = defaultLoadout[0];
                AddWeaponToSlots(pistol);
            }
            else
            {
                for (int i = 0; i < defaultLoadout.Length; i++)
                {
                    if (defaultLoadout[i] != null && defaultLoadout[i].category != WeaponCategory.FragGrenade)
                    {
                        AddWeaponToSlots(defaultLoadout[i]);
                    }
                }
            }

            EquipSlot(0, true);
        }

        private void AddWeaponToSlots(WeaponData data)
        {
            if (data == null) return;
            _slots.Add(new WeaponSlotState
            {
                Data = data,
                CurrentMag = data.magazineSize,
                ReserveAmmo = data.maxReserveAmmo,
                IsPackAPunched = false
            });
        }

        private void Update()
        {
            WeaponSlotState slot = CurrentSlot;
            if (slot == null || slot.Data == null) return;

            UpdateSpread(slot.Data);
            UpdateViewmodelMotion(slot);

            if (_triggerHeld && slot.Data.fireMode == WeaponFireMode.FullAuto)
            {
                TryFireCurrentWeapon();
            }
        }

        public void OnFirePressed()
        {
            WeaponSlotState slot = CurrentSlot;
            if (slot == null || slot.Data == null) return;
            TryFireCurrentWeapon();
        }

        public void SetTriggerHeld(bool held)
        {
            _triggerHeld = held;
        }

        public void SetAds(bool ads)
        {
            _isAds = ads && !_isReloading;
        }

        public void SetMovementState(float planarSpeed, bool crouching, bool airborne)
        {
            _planarSpeed = planarSpeed;
            _isCrouching = crouching;
            _isAirborne = airborne;
        }

        public void CycleWeapon(int delta)
        {
            if (_slots.Count <= 1) return;
            int next = (_activeSlotIndex + delta) % _slots.Count;
            if (next < 0) next += _slots.Count;
            EquipSlot(next);
        }

        public void EquipSlot(int slotIndex, bool force = false)
        {
            if (_slots.Count == 0) return;
            if (slotIndex < 0 || slotIndex >= _slots.Count) return;
            if (!force && slotIndex == _activeSlotIndex && _activeFpModel != null) return;

            if (_isReloading)
            {
                StopAllCoroutines();
                _isReloading = false;
            }

            _activeSlotIndex = slotIndex;
            RebuildActiveWeaponModels();

            WeaponSlotState slot = CurrentSlot;
            OnWeaponChanged?.Invoke(slot, _activeSlotIndex);
            if (slot != null)
            {
                OnAmmoChanged?.Invoke(slot.CurrentMag, slot.ReserveAmmo);
            }
        }

        public bool GrantOrRefillWeapon(WeaponData weaponData)
        {
            if (weaponData == null) return false;

            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Data != null && _slots[i].Data.weaponId == weaponData.weaponId)
                {
                    _slots[i].CurrentMag = _slots[i].EffectiveMagSize;
                    _slots[i].ReserveAmmo = _slots[i].EffectiveMaxReserve;
                    EquipSlot(i, true);
                    return true;
                }
            }

            if (_slots.Count < 5)
            {
                AddWeaponToSlots(weaponData);
                EquipSlot(_slots.Count - 1, true);
            }
            else
            {
                _slots[_activeSlotIndex] = new WeaponSlotState
                {
                    Data = weaponData,
                    CurrentMag = weaponData.magazineSize,
                    ReserveAmmo = weaponData.maxReserveAmmo,
                    IsPackAPunched = false
                };
                EquipSlot(_activeSlotIndex, true);
            }
            return true;
        }

        public bool HasWeapon(string weaponId)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Data != null && _slots[i].Data.weaponId == weaponId) return true;
            }
            return false;
        }

        public bool CanPackAPunchCurrent()
        {
            WeaponSlotState slot = CurrentSlot;
            return slot != null && slot.Data != null && !slot.IsPackAPunched;
        }

        public bool UpgradeCurrentWeaponPackAPunch()
        {
            WeaponSlotState slot = CurrentSlot;
            if (slot == null || slot.Data == null || slot.IsPackAPunched) return false;

            slot.IsPackAPunched = true;
            slot.CurrentMag = slot.EffectiveMagSize;
            slot.ReserveAmmo = slot.EffectiveMaxReserve;

            RebuildActiveWeaponModels();
            OnWeaponChanged?.Invoke(slot, _activeSlotIndex);
            OnAmmoChanged?.Invoke(slot.CurrentMag, slot.ReserveAmmo);
            return true;
        }

        public void RefillAllAmmo()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                _slots[i].CurrentMag = _slots[i].EffectiveMagSize;
                _slots[i].ReserveAmmo = _slots[i].EffectiveMaxReserve;
            }

            WeaponSlotState cur = CurrentSlot;
            if (cur != null)
            {
                OnAmmoChanged?.Invoke(cur.CurrentMag, cur.ReserveAmmo);
            }

            GrenadeThrower gt = GetComponent<GrenadeThrower>();
            if (gt != null)
            {
                gt.RefillMaxGrenades();
            }
        }

        public void TryReload()
        {
            WeaponSlotState slot = CurrentSlot;
            if (slot == null || slot.Data == null || _isReloading) return;
            if (slot.CurrentMag >= slot.EffectiveMagSize) return;
            if (slot.ReserveAmmo <= 0) return;

            StartCoroutine(ReloadRoutine(slot));
        }

        private IEnumerator ReloadRoutine(WeaponSlotState slot)
        {
            _isReloading = true;
            _reloadAnimProgress = 0f;

            AudioClip reloadClip = slot.Data.reloadClip != null ? slot.Data.reloadClip : GetOrCreateSynthAudio("reload_" + slot.Data.weaponId, 0.42f, 340f, false);
            if (reloadClip != null && _audioSource != null)
            {
                _audioSource.PlayOneShot(reloadClip, 0.65f);
            }

            float duration = Mathf.Max(0.45f, slot.Data.reloadDuration * (slot.IsPackAPunched ? 0.75f : 1f));
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                _reloadAnimProgress = Mathf.Clamp01(elapsed / duration);
                yield return null;
            }

            int needed = slot.EffectiveMagSize - slot.CurrentMag;
            int transfer = Mathf.Min(needed, slot.ReserveAmmo);
            slot.CurrentMag += transfer;
            slot.ReserveAmmo -= transfer;

            _isReloading = false;
            _reloadAnimProgress = 0f;
            OnAmmoChanged?.Invoke(slot.CurrentMag, slot.ReserveAmmo);
        }

        private void TryFireCurrentWeapon()
        {
            WeaponSlotState slot = CurrentSlot;
            if (slot == null || slot.Data == null || _isReloading) return;
            if (Time.time < _nextFireTime) return;

            if (slot.CurrentMag <= 0)
            {
                _nextFireTime = Time.time + 0.25f;
                AudioClip dry = slot.Data.emptyClip != null ? slot.Data.emptyClip : GetOrCreateSynthAudio("dryfire", 0.08f, 920f, false);
                if (dry != null && _audioSource != null) _audioSource.PlayOneShot(dry, 0.45f);
                if (slot.ReserveAmmo > 0) TryReload();
                return;
            }

            float interval = 60f / Mathf.Max(30f, slot.Data.fireRateRpm * (slot.IsPackAPunched ? 1.15f : 1f));
            _nextFireTime = Time.time + interval;
            slot.CurrentMag--;
            OnAmmoChanged?.Invoke(slot.CurrentMag, slot.ReserveAmmo);

            // Play gunshot SFX
            AudioClip shotClip = slot.Data.fireClip != null
                ? slot.Data.fireClip
                : GetOrCreateSynthGunshot(slot.Data);
            if (shotClip != null && _audioSource != null)
            {
                _audioSource.pitch = UnityEngine.Random.Range(0.95f, 1.05f) * (slot.IsPackAPunched ? 1.18f : 1f);
                _audioSource.PlayOneShot(shotClip, 0.85f);
            }

            // Apply recoil & viewmodel kick
            float recoilMult = _isAds ? 0.68f : 1f;
            if (_isCrouching) recoilMult *= 0.8f;
            float vKick = slot.Data.verticalRecoilDegrees * recoilMult;
            float hKick = UnityEngine.Random.Range(-slot.Data.horizontalRecoilDegrees, slot.Data.horizontalRecoilDegrees) * recoilMult;

            if (_playerController != null)
            {
                _playerController.AddRecoilImpulse(vKick, hKick);
            }
            _viewmodelKickOffset += new Vector3(0f, 0.012f, -slot.Data.viewmodelKickback);

            TriggerMuzzleFlash(slot.IsPackAPunched);

            // Ballistics raycast(s)
            Transform aimOrigin = _cameraSwitcher != null ? _cameraSwitcher.AimOriginTransform : transform;
            Vector3 startOrigin = aimOrigin.position;
            Vector3 muzzlePos = _muzzleTransform != null ? _muzzleTransform.position : (startOrigin + aimOrigin.forward * 0.65f + aimOrigin.right * 0.18f - aimOrigin.up * 0.12f);

            int pellets = Mathf.Max(1, slot.Data.pelletsPerShot);
            bool anyHit = false;
            bool anyHeadshot = false;
            bool anyKill = false;
            Vector3 primaryHitPoint = startOrigin + aimOrigin.forward * slot.Data.range;

            string attackerName = _playerHealth != null ? _playerHealth.DisplayName : "VANGUARD-1";
            TeamId attackerTeam = _playerHealth != null ? _playerHealth.Team : TeamId.Alpha;

            for (int p = 0; p < pellets; p++)
            {
                Vector2 spreadSample = UnityEngine.Random.insideUnitCircle * _currentSpreadDegrees;
                Quaternion spreadRot = Quaternion.Euler(spreadSample.y, spreadSample.x, 0f);
                Vector3 shotDir = (aimOrigin.rotation * spreadRot) * Vector3.forward;

                Vector3 endPoint = startOrigin + shotDir * slot.Data.range;

                RaycastHit[] hits = Physics.RaycastAll(startOrigin, shotDir, slot.Data.range, ~0, QueryTriggerInteraction.Ignore);
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

                for (int h = 0; h < hits.Length; h++)
                {
                    RaycastHit hit = hits[h];
                    if (hit.collider == null) continue;
                    if (hit.collider.transform.IsChildOf(transform)) continue;

                    endPoint = hit.point;
                    if (p == 0) primaryHitPoint = endPoint;

                    IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();
                    if (damageable != null && damageable.IsAlive)
                    {
                        bool wasAlive = damageable.IsAlive;
                        bool isHead = hit.collider.name.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      (hit.point.y - damageable.Transform.position.y) > 1.42f;

                        float baseDmg = slot.EffectiveDamage;
                        if (_instaKillActive && damageable.Team == TeamId.Zombies)
                        {
                            baseDmg = 99999f;
                        }

                        damageable.ApplyDamage(new DamageInfo
                        {
                            Amount = baseDmg,
                            HitPoint = hit.point,
                            HitNormal = hit.normal,
                            SourcePosition = startOrigin,
                            Attacker = gameObject,
                            AttackerName = attackerName,
                            AttackerTeam = attackerTeam,
                            WeaponName = slot.DisplayName,
                            IsHeadshot = isHead,
                            IsExplosion = false
                        });

                        anyHit = true;
                        if (isHead) anyHeadshot = true;
                        if (wasAlive && !damageable.IsAlive) anyKill = true;

                        SpawnImpactSpark(hit.point, hit.normal, true, slot.IsPackAPunched);
                    }
                    else
                    {
                        SpawnImpactSpark(hit.point, hit.normal, false, slot.IsPackAPunched);
                    }

                    break;
                }

                SpawnBulletTracer(muzzlePos, endPoint, slot.IsPackAPunched);
            }

            OnWeaponFired?.Invoke(muzzlePos, primaryHitPoint);

            if (anyHit)
            {
                PlayHitmarkerSound(anyHeadshot || anyKill);
                OnHitConfirmed?.Invoke(anyHeadshot, anyKill);
            }

            if (slot.CurrentMag <= 0 && slot.ReserveAmmo > 0)
            {
                TryReload();
            }
        }

        private void UpdateSpread(WeaponData data)
        {
            float targetSpread = _isAds ? data.adsSpreadDegrees : data.hipSpreadDegrees;
            if (_planarSpeed > 0.4f)
            {
                targetSpread += data.moveSpreadPenalty * Mathf.Clamp01(_planarSpeed / 7f);
            }
            if (_isAirborne)
            {
                targetSpread += 2.6f;
            }
            if (_isCrouching)
            {
                targetSpread *= data.crouchSpreadMultiplier;
            }
            _currentSpreadDegrees = Mathf.Lerp(_currentSpreadDegrees, targetSpread, 1f - Mathf.Exp(-16f * Time.deltaTime));
        }

        private void UpdateViewmodelMotion(WeaponSlotState slot)
        {
            if (firstPersonWeaponMount == null) return;

            Vector3 hipLocalPos = new Vector3(0.24f, -0.22f, 0.44f);
            Vector3 adsLocalPos = new Vector3(0f, -0.145f, 0.36f);
            Vector3 baseTarget = _isAds ? adsLocalPos : hipLocalPos;

            if (_planarSpeed > 0.25f && !_isAirborne)
            {
                _bobTimer += Time.deltaTime * Mathf.Lerp(6f, 13f, Mathf.Clamp01(_planarSpeed / 8f));
                float bobScale = _isAds ? 0.003f : 0.014f;
                baseTarget.x += Mathf.Cos(_bobTimer) * bobScale;
                baseTarget.y += Mathf.Abs(Mathf.Sin(_bobTimer)) * bobScale;
            }

            _viewmodelKickOffset = Vector3.Lerp(_viewmodelKickOffset, Vector3.zero, 1f - Mathf.Exp(-18f * Time.deltaTime));

            Quaternion targetRot = Quaternion.identity;
            if (_isReloading)
            {
                float reloadCurve = Mathf.Sin(_reloadAnimProgress * Mathf.PI);
                baseTarget.y -= 0.16f * reloadCurve;
                targetRot = Quaternion.Euler(-28f * reloadCurve, 0f, 18f * reloadCurve);
            }

            firstPersonWeaponMount.localPosition = Vector3.Lerp(
                firstPersonWeaponMount.localPosition,
                baseTarget + _viewmodelKickOffset,
                1f - Mathf.Exp(-20f * Time.deltaTime));

            firstPersonWeaponMount.localRotation = Quaternion.Slerp(
                firstPersonWeaponMount.localRotation,
                targetRot,
                1f - Mathf.Exp(-16f * Time.deltaTime));
        }

        private void RebuildActiveWeaponModels()
        {
            if (_activeFpModel != null) Destroy(_activeFpModel);
            if (_activeTpModel != null) Destroy(_activeTpModel);

            WeaponSlotState slot = CurrentSlot;
            if (slot == null || slot.Data == null) return;

            if (firstPersonWeaponMount != null)
            {
                _activeFpModel = BuildWeaponVisual(slot.Data, slot.IsPackAPunched, true);
                _activeFpModel.transform.SetParent(firstPersonWeaponMount, false);
                _muzzleTransform = _activeFpModel.transform.Find("MuzzleTip");
                if (_muzzleTransform != null)
                {
                    _muzzleLight = _muzzleTransform.GetComponent<Light>();
                }
            }

            if (thirdPersonWeaponMount != null)
            {
                _activeTpModel = BuildWeaponVisual(slot.Data, slot.IsPackAPunched, false);
                _activeTpModel.transform.SetParent(thirdPersonWeaponMount, false);
            }
        }

        public static GameObject BuildWeaponVisual(WeaponData data, bool packAPunched, bool firstPerson)
        {
            GameObject root = new GameObject(data.weaponName + (firstPerson ? "_FP" : "_TP"));

            if (data.modelPrefab != null)
            {
                GameObject imported = Instantiate(data.modelPrefab, root.transform);
                imported.transform.localPosition = Vector3.zero;
                imported.transform.localRotation = Quaternion.identity;
                imported.transform.localScale = Vector3.one;
                StripColliders(imported);
            }
            else
            {
                BuildProceduralGunHierarchy(root.transform, data, packAPunched);
            }

            GameObject muzzle = new GameObject("MuzzleTip");
            muzzle.transform.SetParent(root.transform, false);
            muzzle.transform.localPosition = new Vector3(0f, 0.035f, data.proceduralScale.z * 0.62f + 0.14f);

            Light flashLight = muzzle.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.range = 6f;
            flashLight.intensity = 0f;
            flashLight.color = packAPunched ? new Color(0.95f, 0.2f, 1f) : new Color(1f, 0.72f, 0.28f);

            return root;
        }

        private static void BuildProceduralGunHierarchy(Transform parent, WeaponData data, bool packAPunched)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");

            Material primaryMat = new Material(lit);
            primaryMat.color = packAPunched ? new Color(0.28f, 0.08f, 0.45f) : data.bodyPrimaryColor;
            primaryMat.SetFloat("_Smoothness", packAPunched ? 0.82f : 0.48f);
            if (packAPunched)
            {
                primaryMat.EnableKeyword("_EMISSION");
                primaryMat.SetColor("_EmissionColor", new Color(0.75f, 0.12f, 0.95f) * 1.4f);
            }

            Material accentMat = new Material(lit);
            accentMat.color = packAPunched ? new Color(0.08f, 0.85f, 0.95f) : data.bodyAccentColor;
            accentMat.SetFloat("_Smoothness", 0.62f);

            // Receiver
            CreatePart(parent, "Receiver", PrimitiveType.Cube, Vector3.zero, data.proceduralScale, primaryMat);

            // Barrel
            float barrelLen = data.proceduralScale.z * 0.65f;
            GameObject barrel = CreatePart(parent, "Barrel", PrimitiveType.Cylinder,
                new Vector3(0f, 0.028f, data.proceduralScale.z * 0.5f + barrelLen * 0.35f),
                new Vector3(0.026f, barrelLen * 0.5f, 0.026f), accentMat);
            barrel.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            // Grip
            GameObject grip = CreatePart(parent, "PistolGrip", PrimitiveType.Cube,
                new Vector3(0f, -0.09f, -0.06f),
                new Vector3(0.042f, 0.12f, 0.055f), accentMat);
            grip.transform.localRotation = Quaternion.Euler(-16f, 0f, 0f);

            // Magazine (except shotgun/pistol internal)
            if (data.category == WeaponCategory.AssaultRifle || data.category == WeaponCategory.SubmachineGun || data.category == WeaponCategory.MarksmanSniper)
            {
                GameObject mag = CreatePart(parent, "Magazine", PrimitiveType.Cube,
                    new Vector3(0f, -0.11f, 0.09f),
                    new Vector3(0.036f, 0.14f, 0.065f), accentMat);
                mag.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);
            }

            // Optic / Iron Sight
            if (data.hasSniperScope)
            {
                GameObject scope = CreatePart(parent, "SniperScope", PrimitiveType.Cylinder,
                    new Vector3(0f, 0.095f, 0.04f),
                    new Vector3(0.046f, 0.15f, 0.046f), accentMat);
                scope.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
            else
            {
                CreatePart(parent, "TopRailOptic", PrimitiveType.Cube,
                    new Vector3(0f, 0.082f, 0.02f),
                    new Vector3(0.044f, 0.04f, 0.09f), accentMat);
            }
        }

        private static GameObject CreatePart(Transform parent, string partName, PrimitiveType primitive, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(primitive);
            part.name = partName;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            Collider c = part.GetComponent<Collider>();
            if (c != null) Destroy(c);
            Renderer r = part.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            return part;
        }

        private static void StripColliders(GameObject root)
        {
            Collider[] cols = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) Destroy(cols[i]);
            }
        }

        private void TriggerMuzzleFlash(bool packAPunched)
        {
            if (_muzzleLight == null) return;
            _muzzleLight.color = packAPunched ? new Color(0.9f, 0.25f, 1f) : new Color(1f, 0.74f, 0.3f);
            _muzzleLight.intensity = 6.5f;
            StartCoroutine(FadeMuzzleLight());
        }

        private IEnumerator FadeMuzzleLight()
        {
            yield return new WaitForSeconds(0.045f);
            if (_muzzleLight != null) _muzzleLight.intensity = 0f;
        }

        public static void SpawnBulletTracer(Vector3 start, Vector3 end, bool packAPunched)
        {
            GameObject tracerObj = new GameObject("BulletTracer");
            LineRenderer lr = tracerObj.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.SetPosition(0, start);
            lr.SetPosition(1, end);
            lr.startWidth = 0.025f;
            lr.endWidth = 0.008f;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            Shader unlit = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (unlit == null) unlit = Shader.Find("Sprites/Default");
            Material mat = new Material(unlit);
            Color c = packAPunched ? new Color(0.25f, 0.95f, 1f, 0.95f) : new Color(1f, 0.84f, 0.38f, 0.9f);
            mat.color = c;
            lr.material = mat;
            lr.startColor = c;
            lr.endColor = new Color(c.r, c.g, c.b, 0.1f);

            Destroy(tracerObj, 0.065f);
        }

        private static void SpawnImpactSpark(Vector3 point, Vector3 normal, bool fleshHit, bool packAPunched)
        {
            GameObject fx = new GameObject("BulletImpactFX");
            fx.transform.position = point + normal * 0.02f;
            fx.transform.rotation = normal.sqrMagnitude > 0.01f ? Quaternion.LookRotation(normal) : Quaternion.identity;

            ParticleSystem ps = fx.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.2f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 5.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            Color sparkColor = fleshHit
                ? new Color(0.85f, 0.08f, 0.08f, 0.95f)
                : (packAPunched ? new Color(0.3f, 0.95f, 1f, 0.95f) : new Color(1f, 0.78f, 0.3f, 0.95f));
            main.startColor = sparkColor;
            main.gravityModifier = 0.6f;
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 10) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = 0.02f;

            var renderer = fx.GetComponent<ParticleSystemRenderer>();
            Shader unlit = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (unlit == null) unlit = Shader.Find("Sprites/Default");
            if (unlit != null) renderer.material = new Material(unlit);

            ps.Play();
            Destroy(fx, 0.35f);
        }

        private void PlayHitmarkerSound(bool critical)
        {
            AudioClip clip = hitmarkerClip != null
                ? hitmarkerClip
                : GetOrCreateSynthAudio(critical ? "hitmarker_crit" : "hitmarker", 0.055f, critical ? 1950f : 1450f, false);

            if (clip != null && _audioSource != null)
            {
                _audioSource.PlayOneShot(clip, critical ? 0.8f : 0.6f);
            }
        }

        private void HandleRespawn()
        {
            RefillAllAmmo();
        }

        public static AudioClip GetOrCreateSynthGunshot(WeaponData data)
        {
            string key = "shot_" + data.weaponId;
            if (SynthAudioCache.TryGetValue(key, out AudioClip cached) && cached != null) return cached;

            float duration = data.category == WeaponCategory.MarksmanSniper ? 0.38f :
                             data.category == WeaponCategory.Shotgun ? 0.32f :
                             data.category == WeaponCategory.SubmachineGun ? 0.14f : 0.19f;
            float baseFreq = data.category == WeaponCategory.MarksmanSniper ? 110f :
                             data.category == WeaponCategory.Shotgun ? 95f :
                             data.category == WeaponCategory.SubmachineGun ? 240f : 165f;

            AudioClip clip = GetOrCreateSynthAudio(key, duration, baseFreq, true);
            return clip;
        }

        private static AudioClip GetOrCreateSynthAudio(string key, float duration, float freq, bool noisyTransient)
        {
            if (SynthAudioCache.TryGetValue(key, out AudioClip existing) && existing != null) return existing;

            int sampleRate = 22050;
            int count = Mathf.Max(256, Mathf.RoundToInt(sampleRate * duration));
            float[] samples = new float[count];
            System.Random rng = new System.Random(key.GetHashCode());
            float lp = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sampleRate;
                float norm = (float)i / count;
                if (noisyTransient)
                {
                    float env = Mathf.Exp(-norm * 8.5f);
                    float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp = Mathf.Lerp(lp, noise, 0.42f);
                    float punch = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(freq * 1.8f, freq * 0.45f, norm) * t);
                    samples[i] = Mathf.Clamp((lp * 0.78f + punch * 0.65f) * env, -1f, 1f);
                }
                else
                {
                    float env = Mathf.Exp(-norm * 7f);
                    float tone = Mathf.Sin(2f * Mathf.PI * freq * t) + 0.35f * Mathf.Sin(2f * Mathf.PI * freq * 1.5f * t);
                    samples[i] = Mathf.Clamp(tone * 0.45f * env, -1f, 1f);
                }
            }

            AudioClip clip = AudioClip.Create(key, count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            SynthAudioCache[key] = clip;
            return clip;
        }

        public static WeaponData[] BuildRuntimeFallbackCatalog()
        {
            WeaponData m4 = ScriptableObject.CreateInstance<WeaponData>();
            m4.weaponId = "m4a1";
            m4.weaponName = "M4A1 Tactical";
            m4.packAPunchedName = "M4A1 PHANTOM";
            m4.category = WeaponCategory.AssaultRifle;
            m4.fireMode = WeaponFireMode.FullAuto;
            m4.damage = 32f;
            m4.fireRateRpm = 750f;
            m4.magazineSize = 30;
            m4.maxReserveAmmo = 180;
            m4.reloadDuration = 2.0f;
            m4.adsFov = 50f;
            m4.wallBuyCost = 1400;
            m4.proceduralScale = new Vector3(0.075f, 0.14f, 0.64f);

            WeaponData mp5 = ScriptableObject.CreateInstance<WeaponData>();
            mp5.weaponId = "mp5sd";
            mp5.weaponName = "MP5-SD";
            mp5.packAPunchedName = "MP5-WRAITH";
            mp5.category = WeaponCategory.SubmachineGun;
            mp5.fireMode = WeaponFireMode.FullAuto;
            mp5.damage = 25f;
            mp5.fireRateRpm = 880f;
            mp5.magazineSize = 32;
            mp5.maxReserveAmmo = 192;
            mp5.reloadDuration = 1.75f;
            mp5.adsFov = 56f;
            mp5.wallBuyCost = 1000;
            mp5.proceduralScale = new Vector3(0.07f, 0.13f, 0.48f);

            WeaponData m870 = ScriptableObject.CreateInstance<WeaponData>();
            m870.weaponId = "m870";
            m870.weaponName = "M870 Breacher";
            m870.packAPunchedName = "M870 HELLBREAKER";
            m870.category = WeaponCategory.Shotgun;
            m870.fireMode = WeaponFireMode.SemiAuto;
            m870.damage = 19f;
            m870.pelletsPerShot = 8;
            m870.fireRateRpm = 85f;
            m870.magazineSize = 8;
            m870.maxReserveAmmo = 48;
            m870.reloadDuration = 2.5f;
            m870.hipSpreadDegrees = 5.4f;
            m870.adsSpreadDegrees = 3.6f;
            m870.verticalRecoilDegrees = 3.2f;
            m870.adsFov = 58f;
            m870.wallBuyCost = 1200;
            m870.proceduralScale = new Vector3(0.08f, 0.13f, 0.68f);

            WeaponData m24 = ScriptableObject.CreateInstance<WeaponData>();
            m24.weaponId = "m24";
            m24.weaponName = "M24 Marksman";
            m24.packAPunchedName = "M24 RAIL-REAPER";
            m24.category = WeaponCategory.MarksmanSniper;
            m24.fireMode = WeaponFireMode.SemiAuto;
            m24.damage = 98f;
            m24.headshotMultiplier = 2.2f;
            m24.range = 240f;
            m24.fireRateRpm = 52f;
            m24.magazineSize = 5;
            m24.maxReserveAmmo = 35;
            m24.reloadDuration = 2.6f;
            m24.hipSpreadDegrees = 4.8f;
            m24.adsSpreadDegrees = 0.03f;
            m24.verticalRecoilDegrees = 4.0f;
            m24.adsFov = 18f;
            m24.hasSniperScope = true;
            m24.wallBuyCost = 1800;
            m24.proceduralScale = new Vector3(0.075f, 0.14f, 0.82f);

            WeaponData m1911 = ScriptableObject.CreateInstance<WeaponData>();
            m1911.weaponId = "m1911";
            m1911.weaponName = "M1911 Tactical";
            m1911.packAPunchedName = "M1911 MUSTANG";
            m1911.category = WeaponCategory.Pistol;
            m1911.fireMode = WeaponFireMode.SemiAuto;
            m1911.damage = 36f;
            m1911.fireRateRpm = 380f;
            m1911.magazineSize = 8;
            m1911.maxReserveAmmo = 64;
            m1911.reloadDuration = 1.4f;
            m1911.hipSpreadDegrees = 1.8f;
            m1911.adsSpreadDegrees = 0.35f;
            m1911.adsFov = 60f;
            m1911.wallBuyCost = 500;
            m1911.proceduralScale = new Vector3(0.055f, 0.11f, 0.24f);

            return new[] { m4, mp5, m870, m24, m1911 };
        }
    }
}
