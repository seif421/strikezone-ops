using Strikezone.Core;
using Strikezone.Weapons;
using UnityEngine;

namespace Strikezone.Modes
{
    public class PackAPunchStation : MonoBehaviour, IInteractable
    {
        [SerializeField] private int upgradeCost = 5000;
        [SerializeField] private GameObject customMachinePrefab;
        [SerializeField] private AudioClip upgradeSfxClip;

        private ZombieSurvivalMode _survivalMode;
        private Transform _rotor;

        public int UpgradeCost => upgradeCost;

        public void Configure(ZombieSurvivalMode mode, int cost = 5000, GameObject machinePrefab = null, AudioClip sfx = null)
        {
            _survivalMode = mode;
            upgradeCost = cost;
            if (machinePrefab != null) customMachinePrefab = machinePrefab;
            if (sfx != null) upgradeSfxClip = sfx;
            BuildStationGeometry();
        }

        private void Start()
        {
            if (_survivalMode == null && GameModeManager.Instance != null)
            {
                _survivalMode = GameModeManager.Instance.GetComponent<ZombieSurvivalMode>();
            }
        }

        private void Update()
        {
            if (_rotor != null)
            {
                _rotor.Rotate(Vector3.forward, 85f * Time.deltaTime, Space.Self);
            }
        }

        public string GetPromptText(GameObject interactor)
        {
            WeaponController wc = interactor != null ? interactor.GetComponent<WeaponController>() : null;
            if (wc == null || wc.CurrentSlot == null || wc.CurrentWeapon == null) return string.Empty;

            if (wc.CurrentSlot.IsPackAPunched)
            {
                return $"{wc.CurrentSlot.DisplayName} Already Upgraded [F] Max Ammo (2500 PTS)";
            }

            return $"[F] Pack-a-Punch {wc.CurrentWeapon.weaponName} -> {wc.CurrentWeapon.packAPunchedName} ({upgradeCost} PTS)";
        }

        public bool CanInteract(GameObject interactor)
        {
            WeaponController wc = interactor != null ? interactor.GetComponent<WeaponController>() : null;
            return wc != null && wc.CurrentSlot != null;
        }

        public void Interact(GameObject interactor)
        {
            if (interactor == null) return;
            if (_survivalMode == null && GameModeManager.Instance != null)
            {
                _survivalMode = GameModeManager.Instance.GetComponent<ZombieSurvivalMode>();
            }
            if (_survivalMode == null) return;

            WeaponController wc = interactor.GetComponent<WeaponController>();
            if (wc == null || wc.CurrentSlot == null) return;

            if (!wc.CurrentSlot.IsPackAPunched)
            {
                if (_survivalMode.TrySpendPoints(upgradeCost))
                {
                    wc.UpgradeCurrentWeaponPackAPunch();
                    if (upgradeSfxClip != null) AudioSource.PlayClipAtPoint(upgradeSfxClip, transform.position, 0.9f);
                    _survivalMode.AnnounceCallout("WEAPON PACK-A-PUNCHED: " + wc.CurrentSlot.DisplayName, "pack_a_punch");
                }
            }
            else
            {
                if (_survivalMode.TrySpendPoints(2500))
                {
                    wc.RefillAllAmmo();
                }
            }
        }

        private void BuildStationGeometry()
        {
            BoxCollider col = GetComponent<BoxCollider>();
            if (col == null) col = gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 1.05f, 0f);
            col.size = new Vector3(1.8f, 2.1f, 1.2f);

            if (customMachinePrefab != null)
            {
                GameObject inst = Instantiate(customMachinePrefab, transform);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;

                Light customGlow = gameObject.GetComponent<Light>();
                if (customGlow == null) customGlow = gameObject.AddComponent<Light>();
                customGlow.type = LightType.Point;
                customGlow.color = new Color(0.85f, 0.2f, 1f);
                customGlow.range = 8.5f;
                customGlow.intensity = 4.6f;
                return;
            }

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");

            Material steelMat = new Material(lit) { color = new Color(0.16f, 0.18f, 0.22f) };
            Material plasmaMat = new Material(lit) { color = new Color(0.85f, 0.18f, 1f) };
            plasmaMat.EnableKeyword("_EMISSION");
            plasmaMat.SetColor("_EmissionColor", new Color(0.82f, 0.15f, 1f) * 3.4f);

            GameObject cabinet = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cabinet.name = "PackAPunchCabinet";
            cabinet.transform.SetParent(transform, false);
            cabinet.transform.localPosition = new Vector3(0f, 1.0f, 0f);
            cabinet.transform.localScale = new Vector3(1.6f, 2.0f, 0.95f);
            Destroy(cabinet.GetComponent<Collider>());
            cabinet.GetComponent<Renderer>().sharedMaterial = steelMat;

            GameObject core = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            core.name = "PlasmaForgeGear";
            core.transform.SetParent(transform, false);
            core.transform.localPosition = new Vector3(0f, 1.25f, 0.5f);
            core.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            core.transform.localScale = new Vector3(0.75f, 0.08f, 0.75f);
            Destroy(core.GetComponent<Collider>());
            core.GetComponent<Renderer>().sharedMaterial = plasmaMat;
            _rotor = core.transform;

            Light glow = gameObject.GetComponent<Light>();
            if (glow == null) glow = gameObject.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(0.85f, 0.2f, 1f);
            glow.range = 8.5f;
            glow.intensity = 4.6f;
        }
    }
}
