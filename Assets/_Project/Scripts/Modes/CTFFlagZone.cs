using Strikezone.Core;
using UnityEngine;

namespace Strikezone.Modes
{
    public class CTFFlagZone : MonoBehaviour
    {
        [SerializeField] private TeamId ownerTeam = TeamId.Alpha;
        [SerializeField] private GameObject customFlagPrefab;

        private CaptureTheFlagMode _ctfMode;
        private Vector3 _homePosition;
        private IDamageable _carrier;
        private bool _isAtHome = true;
        private float _droppedReturnTimer;
        private GameObject _flagVisual;

        public TeamId OwnerTeam => ownerTeam;
        public IDamageable Carrier => _carrier;
        public bool IsAtHome => _isAtHome && _carrier == null;
        public bool IsCarried => _carrier != null && _carrier.IsAlive;
        public Vector3 HomePosition => _homePosition;

        public void Initialize(TeamId team, CaptureTheFlagMode mode, GameObject flagPrefab = null)
        {
            ownerTeam = team;
            _ctfMode = mode;
            if (flagPrefab != null) customFlagPrefab = flagPrefab;
            _homePosition = transform.position;
            _isAtHome = true;
            _carrier = null;

            SphereCollider trigger = GetComponent<SphereCollider>();
            if (trigger == null) trigger = gameObject.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            trigger.radius = 1.6f;

            BuildFlagGeometry(team);
        }

        private void Update()
        {
            if (_carrier != null)
            {
                if (!_carrier.IsAlive || _carrier.Transform == null)
                {
                    DropFlagAt(transform.position);
                }
                else
                {
                    transform.position = _carrier.Transform.position + Vector3.up * 0.6f - _carrier.Transform.forward * 0.35f;
                }
            }
            else if (!_isAtHome)
            {
                _droppedReturnTimer -= Time.deltaTime;
                if (_droppedReturnTimer <= 0f)
                {
                    ReturnToHome(true);
                }
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (_ctfMode == null || !_ctfMode.enabled) return;

            IDamageable combatant = other.GetComponentInParent<IDamageable>();
            if (combatant == null || !combatant.IsAlive) return;
            if (combatant.Team != TeamId.Alpha && combatant.Team != TeamId.Bravo) return;

            _ctfMode.NotifyCombatantTouchedFlag(this, combatant);
        }

        public void AttachToCarrier(IDamageable carrier)
        {
            _carrier = carrier;
            _isAtHome = false;
        }

        public void DropFlagAt(Vector3 worldPos)
        {
            _carrier = null;
            _isAtHome = false;
            _droppedReturnTimer = 18f;
            transform.position = new Vector3(worldPos.x, _homePosition.y, worldPos.z);
        }

        public void ReturnToHome(bool announce)
        {
            _carrier = null;
            _isAtHome = true;
            transform.position = _homePosition;
            if (announce && _ctfMode != null)
            {
                _ctfMode.NotifyFlagAutoReturned(this);
            }
        }

        private void BuildFlagGeometry(TeamId team)
        {
            if (_flagVisual != null) Destroy(_flagVisual);
            _flagVisual = new GameObject("FlagVisualRoot");
            _flagVisual.transform.SetParent(transform, false);

            Color flagColor = team == TeamId.Alpha
                ? new Color(0.12f, 0.72f, 1f)
                : new Color(1f, 0.22f, 0.18f);

            if (customFlagPrefab != null)
            {
                GameObject inst = Instantiate(customFlagPrefab, _flagVisual.transform);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                Renderer[] renderers = inst.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] != null && renderers[i].name.IndexOf("Banner", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Material m = new Material(renderers[i].sharedMaterial);
                        m.color = flagColor;
                        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", flagColor);
                        renderers[i].material = m;
                    }
                }
                Light customBeacon = gameObject.GetComponent<Light>();
                if (customBeacon == null) customBeacon = gameObject.AddComponent<Light>();
                customBeacon.type = LightType.Point;
                customBeacon.color = flagColor;
                customBeacon.range = 7f;
                customBeacon.intensity = 3.2f;
                return;
            }

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");

            Material poleMat = new Material(lit) { color = new Color(0.7f, 0.72f, 0.75f) };
            Material clothMat = new Material(lit) { color = flagColor };
            clothMat.EnableKeyword("_EMISSION");
            clothMat.SetColor("_EmissionColor", flagColor * 2.2f);

            GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "FlagPole";
            pole.transform.SetParent(_flagVisual.transform, false);
            pole.transform.localPosition = new Vector3(0f, 1.35f, 0f);
            pole.transform.localScale = new Vector3(0.06f, 1.35f, 0.06f);
            Destroy(pole.GetComponent<Collider>());
            pole.GetComponent<Renderer>().sharedMaterial = poleMat;

            GameObject banner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            banner.name = "FlagBanner";
            banner.transform.SetParent(_flagVisual.transform, false);
            banner.transform.localPosition = new Vector3(0.45f, 2.25f, 0f);
            banner.transform.localScale = new Vector3(0.9f, 0.55f, 0.04f);
            Destroy(banner.GetComponent<Collider>());
            banner.GetComponent<Renderer>().sharedMaterial = clothMat;

            Light beacon = gameObject.GetComponent<Light>();
            if (beacon == null) beacon = gameObject.AddComponent<Light>();
            beacon.type = LightType.Point;
            beacon.color = flagColor;
            beacon.range = 7f;
            beacon.intensity = 3.2f;
        }
    }
}
