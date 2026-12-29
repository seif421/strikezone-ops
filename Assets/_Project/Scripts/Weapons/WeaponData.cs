using UnityEngine;

namespace Strikezone.Weapons
{
    public enum WeaponCategory
    {
        AssaultRifle = 0,
        SubmachineGun = 1,
        Shotgun = 2,
        MarksmanSniper = 3,
        Pistol = 4,
        FragGrenade = 5
    }

    public enum WeaponFireMode
    {
        FullAuto = 0,
        SemiAuto = 1
    }

    [CreateAssetMenu(fileName = "WeaponData", menuName = "Strikezone/Weapon Data")]
    public class WeaponData : ScriptableObject
    {
        [Header("Identity")]
        public string weaponId = "m4a1";
        public string weaponName = "M4A1 Tactical";
        public string packAPunchedName = "M4A1 PHANTOM";
        public WeaponCategory category = WeaponCategory.AssaultRifle;
        public WeaponFireMode fireMode = WeaponFireMode.FullAuto;
        public string glbModelName = "m4a1_tactical";

        [Header("Ballistics & Damage")]
        public float damage = 32f;
        public float headshotMultiplier = 1.6f;
        public float range = 140f;
        public float fireRateRpm = 750f;
        public int pelletsPerShot = 1;

        [Header("Magazine & Reload")]
        public int magazineSize = 30;
        public int maxReserveAmmo = 180;
        public float reloadDuration = 2.0f;

        [Header("Accuracy & Recoil")]
        public float hipSpreadDegrees = 2.2f;
        public float adsSpreadDegrees = 0.25f;
        public float moveSpreadPenalty = 1.6f;
        public float crouchSpreadMultiplier = 0.72f;
        public float verticalRecoilDegrees = 1.1f;
        public float horizontalRecoilDegrees = 0.45f;
        public float viewmodelKickback = 0.055f;

        [Header("Optics / ADS")]
        public float adsFov = 52f;
        public bool hasSniperScope = false;

        [Header("Zombies Economy")]
        public int wallBuyCost = 1200;
        public int ammoRefillCost = 600;

        [Header("Visual & Audio Assets")]
        public Color bodyPrimaryColor = new Color(0.18f, 0.2f, 0.22f);
        public Color bodyAccentColor = new Color(0.32f, 0.34f, 0.36f);
        public Vector3 proceduralScale = new Vector3(0.08f, 0.14f, 0.62f);
        public Sprite hudSilhouette;
        public GameObject modelPrefab;
        public AudioClip fireClip;
        public AudioClip reloadClip;
        public AudioClip emptyClip;
    }
}
