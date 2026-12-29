using System;
using System.Collections;
using Strikezone.Core;
using Strikezone.Modes;
using Strikezone.Weapons;
using UnityEngine;
using UnityEngine.AI;

namespace Strikezone.AI
{
    [RequireComponent(typeof(NavMeshAgent))]
    public class TacticalBotAI : MonoBehaviour, IDamageable
    {
        [Header("Bot Identity")]
        [SerializeField] private string botId = "bot_1";
        [SerializeField] private string callsign = "GHOST-2";
        [SerializeField] private TeamId team = TeamId.Bravo;

        [Header("Combat Tuning")]
        [SerializeField] private float maxHealth = 100f;
        [SerializeField] private float moveSpeed = 4.9f;
        [SerializeField] private float sightRange = 46f;
        [SerializeField] private float preferredCombatRange = 17f;
        [SerializeField] private float bulletDamage = 13f;
        [SerializeField] private float fireInterval = 0.16f;
        [SerializeField] private float aimSpreadDegrees = 3.8f;
        [SerializeField] private int burstLength = 5;
        [SerializeField] private float burstPauseSeconds = 0.75f;

        private NavMeshAgent _agent;
        private AudioSource _audioSource;
        private GameObject _visualRoot;
        private WeaponData _botWeapon;

        private float _currentHealth;
        private bool _isDead;
        private float _spawnTime;
        private float _nextRepathTime;
        private float _nextFireTime;
        private int _shotsInBurst;
        private IDamageable _currentTarget;
        private Vector3 _patrolDestination;
        private Transform _objectiveOverride;

        public string BotId => botId;
        public string DisplayName => callsign;
        public TeamId Team => team;
        public bool IsAlive => !_isDead && _currentHealth > 0f;
        public Transform Transform => transform;

        public event Action<TacticalBotAI, DamageInfo> OnBotKilled;

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.speed = moveSpeed;
            _agent.angularSpeed = 420f;
            _agent.acceleration = 16f;
            _agent.stoppingDistance = 1.2f;
            _agent.radius = 0.38f;
            _agent.height = 1.8f;

            _audioSource = GetComponent<AudioSource>();
            if (_audioSource == null)
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
                _audioSource.spatialBlend = 1f;
                _audioSource.minDistance = 3f;
                _audioSource.maxDistance = 42f;
                _audioSource.playOnAwake = false;
            }

            _currentHealth = maxHealth;
            _spawnTime = Time.time;
        }

        public void ConfigureBot(string id, string botCallsign, TeamId botTeam, WeaponData weapon, GameObject customModelPrefab = null)
        {
            botId = id;
            callsign = botCallsign;
            team = botTeam;
            _botWeapon = weapon;

            if (_botWeapon != null)
            {
                bulletDamage = Mathf.Clamp(_botWeapon.damage * 0.42f, 9f, 28f);
                fireInterval = Mathf.Clamp(60f / Mathf.Max(60f, _botWeapon.fireRateRpm), 0.09f, 0.75f);
            }

            RebuildVisuals(customModelPrefab);
            ResetState();
        }

        public void SetObjectiveTarget(Transform objective)
        {
            _objectiveOverride = objective;
        }

        private void ResetState()
        {
            _isDead = false;
            _currentHealth = maxHealth;
            _spawnTime = Time.time;
            _shotsInBurst = 0;

            Collider[] cols = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++) cols[i].enabled = true;
            if (_visualRoot != null) _visualRoot.SetActive(true);

            if (_agent != null)
            {
                _agent.enabled = true;
                if (NavMesh.SamplePosition(transform.position, out NavMeshHit navHit, 6f, NavMesh.AllAreas))
                {
                    _agent.Warp(navHit.position);
                }
                _agent.isStopped = false;
            }

            PickNewPatrolPoint();
        }

        private void Update()
        {
            if (_isDead || _agent == null || !_agent.enabled || !_agent.isOnNavMesh) return;

            if (Time.time >= _nextRepathTime)
            {
                _nextRepathTime = Time.time + UnityEngine.Random.Range(0.35f, 0.65f);
                AcquireTarget();
                UpdateNavigation();
            }

            if (_currentTarget != null && _currentTarget.IsAlive)
            {
                EngageTarget(_currentTarget);
            }
        }

        private void AcquireTarget()
        {
            _currentTarget = null;
            if (GameModeManager.Instance == null) return;

            var candidates = GameModeManager.Instance.ActiveDamageables;
            float bestScore = float.MaxValue;
            Vector3 myEye = transform.position + Vector3.up * 1.55f;

            for (int i = 0; i < candidates.Count; i++)
            {
                IDamageable candidate = candidates[i];
                if (candidate == null || ReferenceEquals(candidate, this) || !candidate.IsAlive) continue;
                if (candidate.Transform == null) continue;

                // Team check (TeamId.None means Free-For-All!)
                if (team != TeamId.None && candidate.Team == team) continue;

                Vector3 targetChest = candidate.Transform.position + Vector3.up * 1.2f;
                float dist = Vector3.Distance(myEye, targetChest);
                if (dist > sightRange) continue;

                bool hasLos = HasLineOfSight(myEye, targetChest, candidate);
                float score = dist + (hasLos ? 0f : 22f);

                if (score < bestScore)
                {
                    bestScore = score;
                    _currentTarget = candidate;
                }
            }
        }

        private void UpdateNavigation()
        {
            if (_objectiveOverride != null)
            {
                if (NavMesh.SamplePosition(_objectiveOverride.position, out NavMeshHit objHit, 4f, NavMesh.AllAreas))
                {
                    _agent.SetDestination(objHit.position);
                    return;
                }
            }

            if (_currentTarget != null && _currentTarget.IsAlive)
            {
                Vector3 targetPos = _currentTarget.Transform.position;
                float dist = Vector3.Distance(transform.position, targetPos);
                Vector3 myEye = transform.position + Vector3.up * 1.55f;
                Vector3 targetChest = targetPos + Vector3.up * 1.2f;
                bool hasLos = HasLineOfSight(myEye, targetChest, _currentTarget);

                if (!hasLos || dist > preferredCombatRange)
                {
                    _agent.isStopped = false;
                    _agent.SetDestination(targetPos);
                }
                else
                {
                    // Tactical strafe around cover
                    Vector3 strafeDir = Vector3.Cross(Vector3.up, (targetPos - transform.position).normalized);
                    if (UnityEngine.Random.value > 0.5f) strafeDir = -strafeDir;
                    Vector3 strafeGoal = transform.position + strafeDir * UnityEngine.Random.Range(2.5f, 4.5f);
                    if (NavMesh.SamplePosition(strafeGoal, out NavMeshHit hit, 3.5f, NavMesh.AllAreas))
                    {
                        _agent.isStopped = false;
                        _agent.SetDestination(hit.position);
                    }
                }
                return;
            }

            if (!_agent.pathPending && _agent.remainingDistance <= 1.8f)
            {
                PickNewPatrolPoint();
            }
        }

        private void PickNewPatrolPoint()
        {
            if (GameModeManager.Instance != null)
            {
                Vector3 wp = GameModeManager.Instance.GetRandomMapWaypoint(transform.position);
                if (NavMesh.SamplePosition(wp, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                {
                    _patrolDestination = hit.position;
                    if (_agent != null && _agent.isOnNavMesh) _agent.SetDestination(_patrolDestination);
                    return;
                }
            }

            Vector3 randomOffset = UnityEngine.Random.insideUnitSphere * 24f;
            randomOffset.y = 0f;
            if (NavMesh.SamplePosition(transform.position + randomOffset, out NavMeshHit fallback, 10f, NavMesh.AllAreas))
            {
                _patrolDestination = fallback.position;
                if (_agent != null && _agent.isOnNavMesh) _agent.SetDestination(_patrolDestination);
            }
        }

        private void EngageTarget(IDamageable target)
        {
            Vector3 myEye = transform.position + Vector3.up * 1.5f;
            Vector3 targetPoint = target.Transform.position + Vector3.up * 1.2f;
            Vector3 toTarget = targetPoint - myEye;
            float dist = toTarget.magnitude;
            if (dist > sightRange || dist < 0.2f) return;

            if (!HasLineOfSight(myEye, targetPoint, target)) return;

            // Smooth aim rotation toward target
            Vector3 flatDir = new Vector3(toTarget.x, 0f, toTarget.z);
            if (flatDir.sqrMagnitude > 0.001f)
            {
                Quaternion desiredRot = Quaternion.LookRotation(flatDir.normalized);
                transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, 1f - Mathf.Exp(-10f * Time.deltaTime));
            }

            if (Time.time < _nextFireTime) return;

            _shotsInBurst++;
            if (_shotsInBurst >= burstLength)
            {
                _shotsInBurst = 0;
                _nextFireTime = Time.time + burstPauseSeconds + UnityEngine.Random.Range(0f, 0.35f);
            }
            else
            {
                _nextFireTime = Time.time + fireInterval;
            }

            // Fire bullet with spread
            Vector2 spread = UnityEngine.Random.insideUnitCircle * aimSpreadDegrees;
            Vector3 aimDir = (Quaternion.LookRotation(toTarget.normalized) * Quaternion.Euler(spread.y, spread.x, 0f)) * Vector3.forward;
            Vector3 muzzle = transform.position + Vector3.up * 1.38f + transform.forward * 0.55f + transform.right * 0.18f;
            Vector3 endPt = muzzle + aimDir * sightRange;

            if (Physics.Raycast(myEye, aimDir, out RaycastHit hit, sightRange, ~0, QueryTriggerInteraction.Ignore))
            {
                if (!hit.collider.transform.IsChildOf(transform))
                {
                    endPt = hit.point;
                    IDamageable hitDmg = hit.collider.GetComponentInParent<IDamageable>();
                    if (hitDmg != null && hitDmg.IsAlive && (team == TeamId.None || hitDmg.Team != team))
                    {
                        bool head = hit.collider.name.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0;
                        hitDmg.ApplyDamage(new DamageInfo
                        {
                            Amount = bulletDamage,
                            HitPoint = hit.point,
                            HitNormal = hit.normal,
                            SourcePosition = muzzle,
                            Attacker = gameObject,
                            AttackerName = callsign,
                            AttackerTeam = team,
                            WeaponName = _botWeapon != null ? _botWeapon.weaponName : "M4A1 Tactical",
                            IsHeadshot = head,
                            IsExplosion = false
                        });
                    }
                }
            }

            WeaponController.SpawnBulletTracer(muzzle, endPt, false);

            if (_audioSource != null && _botWeapon != null)
            {
                AudioClip clip = _botWeapon.fireClip != null ? _botWeapon.fireClip : WeaponController.GetOrCreateSynthGunshot(_botWeapon);
                if (clip != null) _audioSource.PlayOneShot(clip, 0.45f);
            }
        }

        private bool HasLineOfSight(Vector3 from, Vector3 to, IDamageable expectedTarget)
        {
            Vector3 dir = to - from;
            float dist = dir.magnitude;
            if (dist <= 0.15f) return true;

            RaycastHit[] hits = Physics.RaycastAll(from, dir / dist, dist, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider == null) continue;
                if (hits[i].collider.transform.IsChildOf(transform)) continue;

                IDamageable dmg = hits[i].collider.GetComponentInParent<IDamageable>();
                return ReferenceEquals(dmg, expectedTarget);
            }
            return true;
        }

        public void ApplyDamage(DamageInfo info)
        {
            if (_isDead) return;
            if (Time.time - _spawnTime < 1.0f) return;
            if (info.Attacker != null && info.Attacker != gameObject && team != TeamId.None && info.AttackerTeam == team) return;

            float dmg = Mathf.Max(1f, info.Amount);
            if (info.IsHeadshot) dmg *= 1.55f;

            _currentHealth -= dmg;

            // React immediately to attacker
            if (info.Attacker != null)
            {
                IDamageable attackerDmg = info.Attacker.GetComponent<IDamageable>();
                if (attackerDmg != null && attackerDmg.IsAlive)
                {
                    _currentTarget = attackerDmg;
                }
            }

            if (_currentHealth <= 0f)
            {
                _currentHealth = 0f;
                _isDead = true;
                if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
                {
                    _agent.isStopped = true;
                }
                if (_agent != null) _agent.enabled = false;

                Collider[] cols = GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++) cols[i].enabled = false;
                if (_visualRoot != null) _visualRoot.SetActive(false);

                OnBotKilled?.Invoke(this, info);
            }
        }

        public void RespawnAfterDelay(Vector3 pos, Quaternion rot, float delay)
        {
            StartCoroutine(RespawnRoutine(pos, rot, delay));
        }

        private IEnumerator RespawnRoutine(Vector3 pos, Quaternion rot, float delay)
        {
            yield return new WaitForSeconds(delay);
            transform.SetPositionAndRotation(pos, rot);
            ResetState();
        }

        private void RebuildVisuals(GameObject customPrefab)
        {
            if (_visualRoot != null) Destroy(_visualRoot);

            // Ensure body + head colliders exist on root
            CapsuleCollider bodyCol = GetComponent<CapsuleCollider>();
            if (bodyCol == null) bodyCol = gameObject.AddComponent<CapsuleCollider>();
            bodyCol.center = new Vector3(0f, 0.85f, 0f);
            bodyCol.radius = 0.34f;
            bodyCol.height = 1.5f;

            Transform existingHead = transform.Find("HeadHitbox");
            if (existingHead == null)
            {
                GameObject headObj = new GameObject("HeadHitbox");
                headObj.transform.SetParent(transform, false);
                headObj.transform.localPosition = new Vector3(0f, 1.62f, 0f);
                SphereCollider sc = headObj.AddComponent<SphereCollider>();
                sc.radius = 0.21f;
            }

            _visualRoot = new GameObject("OperatorVisuals");
            _visualRoot.transform.SetParent(transform, false);

            if (customPrefab != null)
            {
                GameObject inst = Instantiate(customPrefab, _visualRoot.transform);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                Collider[] extra = inst.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < extra.Length; i++) Destroy(extra[i]);
                return;
            }

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");

            Color uniformColor = team == TeamId.Alpha
                ? new Color(0.18f, 0.26f, 0.34f)
                : (team == TeamId.Bravo ? new Color(0.32f, 0.22f, 0.18f) : new Color(0.25f, 0.25f, 0.22f));

            Color accentColor = team == TeamId.Alpha
                ? new Color(0.15f, 0.75f, 1f)
                : (team == TeamId.Bravo ? new Color(1f, 0.28f, 0.2f) : new Color(1f, 0.72f, 0.15f));

            Material armorMat = new Material(lit) { color = uniformColor };
            Material vestMat = new Material(lit) { color = new Color(0.13f, 0.14f, 0.15f) };
            Material bandMat = new Material(lit) { color = accentColor };
            bandMat.EnableKeyword("_EMISSION");
            bandMat.SetColor("_EmissionColor", accentColor * 1.1f);

            AddPrimitive(_visualRoot.transform, "Torso", PrimitiveType.Capsule, new Vector3(0f, 1.05f, 0f), new Vector3(0.52f, 0.56f, 0.34f), armorMat);
            AddPrimitive(_visualRoot.transform, "PlateCarrier", PrimitiveType.Cube, new Vector3(0f, 1.14f, 0.02f), new Vector3(0.46f, 0.44f, 0.36f), vestMat);
            AddPrimitive(_visualRoot.transform, "Helmet", PrimitiveType.Sphere, new Vector3(0f, 1.63f, 0f), new Vector3(0.34f, 0.34f, 0.36f), vestMat);
            AddPrimitive(_visualRoot.transform, "Visor", PrimitiveType.Cube, new Vector3(0f, 1.63f, 0.14f), new Vector3(0.26f, 0.09f, 0.12f), bandMat);
            AddPrimitive(_visualRoot.transform, "LeftLeg", PrimitiveType.Capsule, new Vector3(-0.14f, 0.42f, 0f), new Vector3(0.18f, 0.42f, 0.18f), armorMat);
            AddPrimitive(_visualRoot.transform, "RightLeg", PrimitiveType.Capsule, new Vector3(0.14f, 0.42f, 0f), new Vector3(0.18f, 0.42f, 0.18f), armorMat);
            AddPrimitive(_visualRoot.transform, "ShoulderPatch", PrimitiveType.Cube, new Vector3(0.28f, 1.32f, 0f), new Vector3(0.08f, 0.12f, 0.12f), bandMat);

            if (_botWeapon != null)
            {
                GameObject gun = WeaponController.BuildWeaponVisual(_botWeapon, false, false);
                gun.transform.SetParent(_visualRoot.transform, false);
                gun.transform.localPosition = new Vector3(0.24f, 1.18f, 0.34f);
            }
        }

        private static void AddPrimitive(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            Renderer r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }
    }
}
