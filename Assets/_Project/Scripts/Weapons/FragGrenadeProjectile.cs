using System.Collections.Generic;
using Strikezone.Core;
using UnityEngine;

namespace Strikezone.Weapons
{
    public class FragGrenadeProjectile : MonoBehaviour
    {
        [SerializeField] private float fuseSeconds = 2.8f;
        [SerializeField] private float blastRadius = 7.5f;
        [SerializeField] private float maxDamage = 185f;
        [SerializeField] private float blastForce = 550f;
        [SerializeField] private AudioClip explosionClip;

        private GameObject _attacker;
        private string _attackerName = "OPERATOR";
        private TeamId _attackerTeam = TeamId.Alpha;
        private float _spawnTime;
        private bool _exploded;
        private Light _beaconLight;

        public void Initialize(GameObject attacker, string attackerName, TeamId attackerTeam, AudioClip customExplosionClip = null)
        {
            _attacker = attacker;
            _attackerName = attackerName;
            _attackerTeam = attackerTeam;
            if (customExplosionClip != null) explosionClip = customExplosionClip;
            _spawnTime = Time.time;

            var beaconObj = new GameObject("FuseLED");
            beaconObj.transform.SetParent(transform, false);
            beaconObj.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            _beaconLight = beaconObj.AddComponent<Light>();
            _beaconLight.type = LightType.Point;
            _beaconLight.color = new Color(1f, 0.18f, 0.08f);
            _beaconLight.range = 2.2f;
            _beaconLight.intensity = 2.5f;
        }

        private void Awake()
        {
            _spawnTime = Time.time;
        }

        private void Update()
        {
            if (_exploded) return;

            float elapsed = Time.time - _spawnTime;
            if (_beaconLight != null)
            {
                float freq = Mathf.Lerp(6f, 24f, Mathf.Clamp01(elapsed / fuseSeconds));
                _beaconLight.enabled = Mathf.Sin(elapsed * freq * Mathf.PI) > 0f;
            }

            if (elapsed >= fuseSeconds)
            {
                Detonate();
            }
        }

        private void Detonate()
        {
            if (_exploded) return;
            _exploded = true;

            Vector3 center = transform.position + Vector3.up * 0.15f;

            SpawnExplosionVfx(center);
            PlayExplosionSound(center);

            Collider[] hits = Physics.OverlapSphere(center, blastRadius, ~0, QueryTriggerInteraction.Collide);
            var damagedTargets = new HashSet<IDamageable>();

            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i];
                if (col == null) continue;

                Rigidbody rb = col.attachedRigidbody;
                if (rb != null && !rb.isKinematic)
                {
                    rb.AddExplosionForce(blastForce, center, blastRadius, 0.6f, ForceMode.Impulse);
                }

                IDamageable target = col.GetComponentInParent<IDamageable>();
                if (target == null || !target.IsAlive || damagedTargets.Contains(target)) continue;

                Vector3 targetPoint = target.Transform.position + Vector3.up * 0.9f;
                float dist = Vector3.Distance(center, targetPoint);
                if (dist > blastRadius) continue;

                // Obstruction check (ignore triggers and target's own colliders)
                Vector3 dir = (targetPoint - center);
                float len = dir.magnitude;
                bool blocked = false;
                if (len > 0.25f && Physics.Raycast(center, dir / len, out RaycastHit blockHit, len - 0.15f, ~0, QueryTriggerInteraction.Ignore))
                {
                    IDamageable hitDmg = blockHit.collider.GetComponentInParent<IDamageable>();
                    if (hitDmg != target)
                    {
                        blocked = true;
                    }
                }

                float falloff = 1f - Mathf.Clamp01(dist / blastRadius);
                float dmg = maxDamage * Mathf.Pow(falloff, 0.75f) * (blocked ? 0.35f : 1f);
                if (dmg < 5f) continue;

                damagedTargets.Add(target);
                target.ApplyDamage(new DamageInfo
                {
                    Amount = dmg,
                    HitPoint = targetPoint,
                    HitNormal = (targetPoint - center).normalized,
                    SourcePosition = center,
                    Attacker = _attacker,
                    AttackerName = _attackerName,
                    AttackerTeam = _attackerTeam,
                    WeaponName = "M67 Frag",
                    IsHeadshot = false,
                    IsExplosion = true
                });
            }

            Destroy(gameObject);
        }

        private static void SpawnExplosionVfx(Vector3 center)
        {
            GameObject fxRoot = new GameObject("FragExplosionVFX");
            fxRoot.transform.position = center;

            Light flash = fxRoot.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.color = new Color(1f, 0.58f, 0.18f);
            flash.range = 16f;
            flash.intensity = 14f;

            ParticleSystem ps = fxRoot.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.6f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 16f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 1.4f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.6f, 0.15f, 0.95f), new Color(0.22f, 0.22f, 0.22f, 0.8f));
            main.gravityModifier = 0.35f;
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 48) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.35f;

            var renderer = fxRoot.GetComponent<ParticleSystemRenderer>();
            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (particleShader == null) particleShader = Shader.Find("Sprites/Default");
            if (particleShader != null)
            {
                renderer.material = new Material(particleShader);
            }

            ps.Play();
            Destroy(flash, 0.14f);
            Destroy(fxRoot, 1.5f);
        }

        private void PlayExplosionSound(Vector3 center)
        {
            AudioClip clip = explosionClip != null ? explosionClip : SynthesizeExplosionClip();
            if (clip != null)
            {
                AudioSource.PlayClipAtPoint(clip, center, 1.0f);
            }
        }

        private static AudioClip _cachedSynthExplosion;

        private static AudioClip SynthesizeExplosionClip()
        {
            if (_cachedSynthExplosion != null) return _cachedSynthExplosion;
            int sampleRate = 22050;
            int samples = Mathf.RoundToInt(sampleRate * 0.85f);
            float[] data = new float[samples];
            System.Random rng = new System.Random(67);
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 5.2f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = Mathf.Lerp(lp, noise, 0.18f);
                float sub = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(95f, 28f, t) * t);
                data[i] = Mathf.Clamp((lp * 0.85f + sub * 0.55f) * env, -1f, 1f);
            }
            _cachedSynthExplosion = AudioClip.Create("SynthFragExplosion", samples, 1, sampleRate, false);
            _cachedSynthExplosion.SetData(data, 0);
            return _cachedSynthExplosion;
        }
    }
}
