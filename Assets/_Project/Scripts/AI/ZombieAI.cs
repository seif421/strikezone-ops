using Strikezone.Core;
using Strikezone.Modes;
using UnityEngine;
using UnityEngine.AI;

namespace Strikezone.AI
{
    [RequireComponent(typeof(NavMeshAgent))]
    public class ZombieAI : MonoBehaviour, IDamageable
    {
        [Header("Zombie Stats")]
        [SerializeField] private float baseHealth = 110f;
        [SerializeField] private float baseSpeed = 2.65f;
        [SerializeField] private float meleeDamage = 32f;
        [SerializeField] private float attackRange = 1.85f;
        [SerializeField] private float attackCooldown = 1.15f;
        [SerializeField] private AudioClip groanClip;
        [SerializeField] private AudioClip attackClip;

        private NavMeshAgent _agent;
        private AudioSource _audioSource;
        private ZombieSurvivalMode _survivalMode;
        private GameObject _visualRoot;

        private float _currentHealth;
        private float _maxHealth;
        private bool _isDead;
        private float _nextRepathTime;
        private float _nextAttackTime;
        private float _nextGroanTime;
        private float _lungeAnimTimer;

        public string DisplayName => "INFECTED";
        public TeamId Team => TeamId.Zombies;
        public bool IsAlive => !_isDead && _currentHealth > 0f;
        public Transform Transform => transform;

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.angularSpeed = 340f;
            _agent.acceleration = 14f;
            _agent.stoppingDistance = 1.25f;
            _agent.radius = 0.36f;
            _agent.height = 1.8f;

            _audioSource = GetComponent<AudioSource>();
            if (_audioSource == null)
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
                _audioSource.spatialBlend = 1f;
                _audioSource.minDistance = 2.5f;
                _audioSource.maxDistance = 30f;
                _audioSource.playOnAwake = false;
            }
        }

        public void InitializeForWave(int wave, ZombieSurvivalMode ownerMode, GameObject customZombiePrefab = null, AudioClip customGroan = null)
        {
            _survivalMode = ownerMode;
            if (customGroan != null) groanClip = customGroan;

            _maxHealth = baseHealth + Mathf.Max(0, wave - 1) * 48f;
            _currentHealth = _maxHealth;
            _isDead = false;

            float waveSpeed = Mathf.Min(5.9f, baseSpeed + (wave - 1) * 0.36f + UnityEngine.Random.Range(-0.2f, 0.35f));
            meleeDamage = Mathf.Min(55f, 28f + (wave - 1) * 2.5f);

            if (_agent != null)
            {
                _agent.enabled = true;
                _agent.speed = waveSpeed;
                if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                {
                    _agent.Warp(hit.position);
                }
            }

            _nextGroanTime = Time.time + UnityEngine.Random.Range(1.5f, 6f);
            BuildZombieVisuals(customZombiePrefab);
        }

        private void Update()
        {
            if (_isDead || _agent == null || !_agent.enabled || !_agent.isOnNavMesh) return;

            IDamageable target = FindClosestSurvivor();
            if (target == null) return;

            if (Time.time >= _nextRepathTime)
            {
                _nextRepathTime = Time.time + 0.25f;
                _agent.SetDestination(target.Transform.position);
            }

            if (Time.time >= _nextGroanTime)
            {
                _nextGroanTime = Time.time + UnityEngine.Random.Range(4.5f, 9.5f);
                PlayGroan();
            }

            float dist = Vector3.Distance(transform.position, target.Transform.position);
            if (dist <= attackRange && Time.time >= _nextAttackTime)
            {
                _nextAttackTime = Time.time + attackCooldown;
                _lungeAnimTimer = 0.25f;

                Vector3 hitPt = target.Transform.position + Vector3.up * 1.1f;
                target.ApplyDamage(new DamageInfo
                {
                    Amount = meleeDamage,
                    HitPoint = hitPt,
                    HitNormal = (transform.position - target.Transform.position).normalized,
                    SourcePosition = transform.position + Vector3.up * 1.2f,
                    Attacker = gameObject,
                    AttackerName = "ZOMBIE HORDE",
                    AttackerTeam = TeamId.Zombies,
                    WeaponName = "Infected Claws",
                    IsHeadshot = false,
                    IsExplosion = false
                });

                if (attackClip != null && _audioSource != null)
                {
                    _audioSource.PlayOneShot(attackClip, 0.75f);
                }
            }

            if (_lungeAnimTimer > 0f && _visualRoot != null)
            {
                _lungeAnimTimer -= Time.deltaTime;
                float tilt = Mathf.Sin((_lungeAnimTimer / 0.25f) * Mathf.PI) * 26f;
                _visualRoot.transform.localRotation = Quaternion.Euler(tilt, 0f, 0f);
            }
        }

        private IDamageable FindClosestSurvivor()
        {
            if (GameModeManager.Instance == null) return null;
            var list = GameModeManager.Instance.ActiveDamageables;
            IDamageable closest = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < list.Count; i++)
            {
                IDamageable c = list[i];
                if (c == null || !c.IsAlive || c.Team == TeamId.Zombies || c.Transform == null) continue;
                float d = (c.Transform.position - transform.position).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    closest = c;
                }
            }
            return closest;
        }

        public void ApplyDamage(DamageInfo info)
        {
            if (_isDead) return;
            if (info.AttackerTeam == TeamId.Zombies) return;

            float dmg = Mathf.Max(1f, info.Amount);
            if (info.IsHeadshot) dmg *= 1.8f;

            if (_survivalMode != null && _survivalMode.IsInstaKillActive)
            {
                dmg = _currentHealth + 100f;
            }

            _currentHealth -= dmg;

            if (_survivalMode != null)
            {
                _survivalMode.NotifyZombieHit(this, info, _currentHealth <= 0f);
            }

            if (_currentHealth <= 0f)
            {
                _currentHealth = 0f;
                _isDead = true;
                if (_agent != null) _agent.enabled = false;
                Destroy(gameObject, 0.08f);
            }
        }

        private void BuildZombieVisuals(GameObject customPrefab)
        {
            if (_visualRoot != null) Destroy(_visualRoot);

            CapsuleCollider bodyCol = GetComponent<CapsuleCollider>();
            if (bodyCol == null) bodyCol = gameObject.AddComponent<CapsuleCollider>();
            bodyCol.center = new Vector3(0f, 0.84f, 0f);
            bodyCol.radius = 0.34f;
            bodyCol.height = 1.48f;

            if (transform.Find("HeadHitbox") == null)
            {
                GameObject head = new GameObject("HeadHitbox");
                head.transform.SetParent(transform, false);
                head.transform.localPosition = new Vector3(0f, 1.58f, 0.05f);
                SphereCollider sc = head.AddComponent<SphereCollider>();
                sc.radius = 0.22f;
            }

            _visualRoot = new GameObject("ZombieVisuals");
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

            Material fleshMat = new Material(lit) { color = new Color(0.28f, 0.35f, 0.24f) };
            Material ragMat = new Material(lit) { color = new Color(0.16f, 0.14f, 0.13f) };
            Material eyeMat = new Material(lit) { color = new Color(1f, 0.45f, 0.05f) };
            eyeMat.EnableKeyword("_EMISSION");
            eyeMat.SetColor("_EmissionColor", new Color(1f, 0.42f, 0.05f) * 3.2f);

            CreateLimb(_visualRoot.transform, "Torso", PrimitiveType.Capsule, new Vector3(0f, 1.02f, 0.03f), new Vector3(0.48f, 0.54f, 0.3f), ragMat, Quaternion.Euler(10f, 0f, 0f));
            CreateLimb(_visualRoot.transform, "Head", PrimitiveType.Sphere, new Vector3(0f, 1.58f, 0.06f), new Vector3(0.31f, 0.33f, 0.31f), fleshMat, Quaternion.identity);
            CreateLimb(_visualRoot.transform, "LeftEye", PrimitiveType.Sphere, new Vector3(-0.07f, 1.6f, 0.2f), new Vector3(0.055f, 0.045f, 0.045f), eyeMat, Quaternion.identity);
            CreateLimb(_visualRoot.transform, "RightEye", PrimitiveType.Sphere, new Vector3(0.07f, 1.6f, 0.2f), new Vector3(0.055f, 0.045f, 0.045f), eyeMat, Quaternion.identity);
            CreateLimb(_visualRoot.transform, "LeftArm", PrimitiveType.Capsule, new Vector3(-0.28f, 1.24f, 0.28f), new Vector3(0.13f, 0.34f, 0.13f), fleshMat, Quaternion.Euler(78f, 0f, 6f));
            CreateLimb(_visualRoot.transform, "RightArm", PrimitiveType.Capsule, new Vector3(0.28f, 1.22f, 0.28f), new Vector3(0.13f, 0.34f, 0.13f), fleshMat, Quaternion.Euler(74f, 0f, -6f));
            CreateLimb(_visualRoot.transform, "LeftLeg", PrimitiveType.Capsule, new Vector3(-0.13f, 0.42f, 0f), new Vector3(0.16f, 0.42f, 0.16f), ragMat, Quaternion.identity);
            CreateLimb(_visualRoot.transform, "RightLeg", PrimitiveType.Capsule, new Vector3(0.13f, 0.42f, 0f), new Vector3(0.16f, 0.42f, 0.16f), ragMat, Quaternion.identity);
        }

        private static void CreateLimb(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat, Quaternion rot)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            Renderer r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }

        private static AudioClip _synthGroan;

        private void PlayGroan()
        {
            if (_audioSource == null) return;
            AudioClip clip = groanClip != null ? groanClip : GetSynthGroan();
            if (clip != null)
            {
                _audioSource.pitch = UnityEngine.Random.Range(0.78f, 1.12f);
                _audioSource.PlayOneShot(clip, 0.4f);
            }
        }

        private static AudioClip GetSynthGroan()
        {
            if (_synthGroan != null) return _synthGroan;
            int sr = 16000;
            int len = Mathf.RoundToInt(sr * 0.7f);
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                float norm = (float)i / len;
                float env = Mathf.Sin(norm * Mathf.PI);
                float f = Mathf.Lerp(105f, 78f, norm) + Mathf.Sin(t * 19f) * 6f;
                float saw = (t * f - Mathf.Floor(t * f)) * 2f - 1f;
                data[i] = Mathf.Clamp(saw * 0.28f * env, -1f, 1f);
            }
            _synthGroan = AudioClip.Create("SynthZombieGroan", len, 1, sr, false);
            _synthGroan.SetData(data, 0);
            return _synthGroan;
        }
    }
}
