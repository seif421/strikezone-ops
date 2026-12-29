using Strikezone.Core;
using Strikezone.Weapons;
using UnityEngine;

namespace Strikezone.Modes
{
    public class WallBuyStation : MonoBehaviour, IInteractable
    {
        [SerializeField] private WeaponData weaponToSell;
        [SerializeField] private int customCostOverride;

        private ZombieSurvivalMode _survivalMode;

        public WeaponData WeaponToSell => weaponToSell;
        public int BuyCost => customCostOverride > 0 ? customCostOverride : (weaponToSell != null ? weaponToSell.wallBuyCost : 1000);
        public int AmmoCost => weaponToSell != null && weaponToSell.ammoRefillCost > 0 ? weaponToSell.ammoRefillCost : (BuyCost / 2);

        public void Configure(WeaponData weapon, ZombieSurvivalMode mode)
        {
            weaponToSell = weapon;
            _survivalMode = mode;
            BuildWallDisplay();
        }

        private void Start()
        {
            if (_survivalMode == null && GameModeManager.Instance != null)
            {
                _survivalMode = GameModeManager.Instance.GetComponent<ZombieSurvivalMode>();
            }
        }

        public string GetPromptText(GameObject interactor)
        {
            if (weaponToSell == null) return string.Empty;
            WeaponController wc = interactor != null ? interactor.GetComponent<WeaponController>() : null;
            bool owns = wc != null && wc.HasWeapon(weaponToSell.weaponId);

            return owns
                ? $"[F] Refill {weaponToSell.weaponName} Ammo ({AmmoCost} PTS)"
                : $"[F] Buy {weaponToSell.weaponName} ({BuyCost} PTS)";
        }

        public bool CanInteract(GameObject interactor)
        {
            return weaponToSell != null && interactor != null;
        }

        public void Interact(GameObject interactor)
        {
            if (weaponToSell == null || interactor == null) return;
            if (_survivalMode == null && GameModeManager.Instance != null)
            {
                _survivalMode = GameModeManager.Instance.GetComponent<ZombieSurvivalMode>();
            }
            if (_survivalMode == null) return;

            WeaponController wc = interactor.GetComponent<WeaponController>();
            if (wc == null) return;

            bool owns = wc.HasWeapon(weaponToSell.weaponId);
            int cost = owns ? AmmoCost : BuyCost;

            if (_survivalMode.TrySpendPoints(cost))
            {
                wc.GrantOrRefillWeapon(weaponToSell);
            }
        }

        private void BuildWallDisplay()
        {
            if (weaponToSell == null) return;

            BoxCollider col = GetComponent<BoxCollider>();
            if (col == null) col = gameObject.AddComponent<BoxCollider>();
            col.size = new Vector3(1.3f, 0.85f, 0.4f);

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");

            Material chalkMat = new Material(lit) { color = new Color(0.15f, 0.85f, 1f) };
            chalkMat.EnableKeyword("_EMISSION");
            chalkMat.SetColor("_EmissionColor", new Color(0.12f, 0.78f, 1f) * 2.2f);

            GameObject frame = GameObject.CreatePrimitive(PrimitiveType.Quad);
            frame.name = "ChalkBacking";
            frame.transform.SetParent(transform, false);
            frame.transform.localScale = new Vector3(1.15f, 0.65f, 1f);
            Collider fc = frame.GetComponent<Collider>();
            if (fc != null) Destroy(fc);
            Renderer fr = frame.GetComponent<Renderer>();
            if (fr != null) fr.sharedMaterial = chalkMat;

            GameObject model = WeaponController.BuildWeaponVisual(weaponToSell, false, false);
            model.transform.SetParent(transform, false);
            model.transform.localPosition = new Vector3(0f, 0f, -0.12f);
            model.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            Light glow = gameObject.GetComponent<Light>();
            if (glow == null) glow = gameObject.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(0.18f, 0.82f, 1f);
            glow.range = 4.5f;
            glow.intensity = 2.4f;
        }
    }
}
