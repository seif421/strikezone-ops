using Strikezone.Core;
using Strikezone.Player;
using UnityEngine;

namespace Strikezone.Modes
{
    public class ZombiePowerUpPickup : MonoBehaviour
    {
        [SerializeField] private PowerUpType powerUpType = PowerUpType.MaxAmmo;
        [SerializeField] private float lifetimeSeconds = 24f;

        private ZombieSurvivalMode _survivalMode;
        private float _spawnTime;
        private Vector3 _basePosition;
        private Light _glowLight;

        public PowerUpType Type => powerUpType;

        public void Initialize(PowerUpType type, ZombieSurvivalMode mode)
        {
            powerUpType = type;
            _survivalMode = mode;
            _spawnTime = Time.time;
            _basePosition = transform.position;

            SphereCollider trigger = GetComponent<SphereCollider>();
            if (trigger == null) trigger = gameObject.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            trigger.radius = 1.15f;

            BuildVisual(type);
        }

        private void Awake()
        {
            _spawnTime = Time.time;
            _basePosition = transform.position;
        }

        private void Update()
        {
            float elapsed = Time.time - _spawnTime;
            if (elapsed >= lifetimeSeconds)
            {
                Destroy(gameObject);
                return;
            }

            transform.position = _basePosition + Vector3.up * (0.55f + Mathf.Sin(Time.time * 3.2f) * 0.16f);
            transform.Rotate(Vector3.up, 110f * Time.deltaTime, Space.World);

            // Blink in final 5 seconds
            if (elapsed > lifetimeSeconds - 5f && _glowLight != null)
            {
                _glowLight.enabled = Mathf.Sin(elapsed * 18f) > 0f;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            PlayerController pc = other.GetComponentInParent<PlayerController>();
            if (pc == null) return;

            if (_survivalMode != null)
            {
                _survivalMode.ActivatePowerUp(powerUpType, pc);
            }
            Destroy(gameObject);
        }

        private void BuildVisual(PowerUpType type)
        {
            Color glowColor = type == PowerUpType.MaxAmmo
                ? new Color(0.2f, 1f, 0.35f)
                : (type == PowerUpType.InstaKill ? new Color(1f, 0.22f, 0.18f) : new Color(1f, 0.85f, 0.15f));

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");

            Material mat = new Material(lit) { color = glowColor };
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", glowColor * 2.8f);

            PrimitiveType prim = type == PowerUpType.MaxAmmo
                ? PrimitiveType.Cube
                : (type == PowerUpType.InstaKill ? PrimitiveType.Sphere : PrimitiveType.Cylinder);

            GameObject icon = GameObject.CreatePrimitive(prim);
            icon.name = "PowerUpCore";
            icon.transform.SetParent(transform, false);
            icon.transform.localScale = new Vector3(0.42f, 0.42f, 0.42f);
            Collider c = icon.GetComponent<Collider>();
            if (c != null) Destroy(c);
            Renderer r = icon.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;

            _glowLight = gameObject.AddComponent<Light>();
            _glowLight.type = LightType.Point;
            _glowLight.color = glowColor;
            _glowLight.range = 6.5f;
            _glowLight.intensity = 3.6f;
        }
    }
}
