using System.Collections;
using Strikezone.Core;
using Strikezone.Weapons;
using UnityEngine;

namespace Strikezone.Modes
{
    public class MysteryBoxStation : MonoBehaviour, IInteractable
    {
        [SerializeField] private int boxCost = 950;
        [SerializeField] private WeaponData[] weaponPool;
        [SerializeField] private GameObject customCratePrefab;
        [SerializeField] private AudioClip boxJingleClip;

        private enum BoxState
        {
            Idle,
            Rolling,
            ReadyToClaim
        }

        private BoxState _state = BoxState.Idle;
        private ZombieSurvivalMode _survivalMode;
        private WeaponData _rolledWeapon;
        private GameObject _floatingPreview;
        private Transform _lidPivot;
        private float _claimDeadline;

        public int Cost => boxCost;

        public void Configure(WeaponData[] pool, ZombieSurvivalMode mode, int cost = 950, GameObject cratePrefab = null, AudioClip jingle = null)
        {
            weaponPool = pool;
            _survivalMode = mode;
            boxCost = cost;
            if (cratePrefab != null) customCratePrefab = cratePrefab;
            if (jingle != null) boxJingleClip = jingle;
            BuildCrateGeometry();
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
            if (_state == BoxState.ReadyToClaim)
            {
                if (_floatingPreview != null)
                {
                    _floatingPreview.transform.Rotate(Vector3.up, 70f * Time.deltaTime, Space.World);
                }

                if (Time.time >= _claimDeadline)
                {
                    ResetBox();
                }
            }
        }

        public string GetPromptText(GameObject interactor)
        {
            if (_state == BoxState.Rolling) return "Mystery Box Cycling...";
            if (_state == BoxState.ReadyToClaim && _rolledWeapon != null)
            {
                return $"[F] Take {_rolledWeapon.weaponName}";
            }
            return $"[F] Mystery Box ({boxCost} PTS)";
        }

        public bool CanInteract(GameObject interactor)
        {
            return _state != BoxState.Rolling && weaponPool != null && weaponPool.Length > 0;
        }

        public void Interact(GameObject interactor)
        {
            if (interactor == null) return;
            if (_survivalMode == null && GameModeManager.Instance != null)
            {
                _survivalMode = GameModeManager.Instance.GetComponent<ZombieSurvivalMode>();
            }

            if (_state == BoxState.Idle)
            {
                if (_survivalMode != null && _survivalMode.TrySpendPoints(boxCost))
                {
                    StartCoroutine(RollRoutine());
                }
            }
            else if (_state == BoxState.ReadyToClaim && _rolledWeapon != null)
            {
                WeaponController wc = interactor.GetComponent<WeaponController>();
                if (wc != null)
                {
                    wc.GrantOrRefillWeapon(_rolledWeapon);
                }
                ResetBox();
            }
        }

        private IEnumerator RollRoutine()
        {
            _state = BoxState.Rolling;
            if (_lidPivot != null) _lidPivot.localRotation = Quaternion.Euler(-65f, 0f, 0f);
            if (boxJingleClip != null) AudioSource.PlayClipAtPoint(boxJingleClip, transform.position, 0.85f);
            if (_survivalMode != null) _survivalMode.AnnounceCallout("MYSTERY BOX CYCLING...", "mystery_box");

            int steps = 14;
            for (int i = 0; i < steps; i++)
            {
                WeaponData preview = weaponPool[Random.Range(0, weaponPool.Length)];
                ShowPreviewWeapon(preview, Mathf.Lerp(0.35f, 1.05f, (float)i / steps));
                yield return new WaitForSeconds(Mathf.Lerp(0.08f, 0.22f, (float)i / steps));
            }

            _rolledWeapon = weaponPool[Random.Range(0, weaponPool.Length)];
            ShowPreviewWeapon(_rolledWeapon, 1.15f);
            _state = BoxState.ReadyToClaim;
            _claimDeadline = Time.time + 10f;
        }

        private void ShowPreviewWeapon(WeaponData weapon, float heightOffset)
        {
            if (_floatingPreview != null) Destroy(_floatingPreview);
            if (weapon == null) return;

            _floatingPreview = WeaponController.BuildWeaponVisual(weapon, false, false);
            _floatingPreview.transform.SetParent(transform, false);
            _floatingPreview.transform.localPosition = new Vector3(0f, heightOffset, 0f);
        }

        private void ResetBox()
        {
            if (_floatingPreview != null) Destroy(_floatingPreview);
            if (_lidPivot != null) _lidPivot.localRotation = Quaternion.identity;
            _rolledWeapon = null;
            _state = BoxState.Idle;
        }

        private void BuildCrateGeometry()
        {
            BoxCollider col = GetComponent<BoxCollider>();
            if (col == null) col = gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.45f, 0f);
            col.size = new Vector3(1.8f, 0.95f, 0.9f);

            if (customCratePrefab != null)
            {
                GameObject inst = Instantiate(customCratePrefab, transform);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                Transform customLid = inst.transform.Find("Lid") ?? inst.transform.Find("Mystery_Box/Lid");
                if (customLid != null) _lidPivot = customLid;

                Light customGlow = gameObject.GetComponent<Light>();
                if (customGlow == null) customGlow = gameObject.AddComponent<Light>();
                customGlow.type = LightType.Point;
                customGlow.color = new Color(1f, 0.78f, 0.22f);
                customGlow.range = 8f;
                customGlow.intensity = 4.2f;
                return;
            }

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Standard");

            Material crateMat = new Material(lit) { color = new Color(0.28f, 0.2f, 0.11f) };
            Material goldGlow = new Material(lit) { color = new Color(1f, 0.78f, 0.16f) };
            goldGlow.EnableKeyword("_EMISSION");
            goldGlow.SetColor("_EmissionColor", new Color(1f, 0.72f, 0.12f) * 2.8f);

            GameObject baseBox = GameObject.CreatePrimitive(PrimitiveType.Cube);
            baseBox.name = "CrateBase";
            baseBox.transform.SetParent(transform, false);
            baseBox.transform.localPosition = new Vector3(0f, 0.32f, 0f);
            baseBox.transform.localScale = new Vector3(1.65f, 0.64f, 0.75f);
            Destroy(baseBox.GetComponent<Collider>());
            baseBox.GetComponent<Renderer>().sharedMaterial = crateMat;

            GameObject runeStrip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            runeStrip.name = "MysteryGlowStrip";
            runeStrip.transform.SetParent(transform, false);
            runeStrip.transform.localPosition = new Vector3(0f, 0.45f, 0f);
            runeStrip.transform.localScale = new Vector3(1.68f, 0.1f, 0.78f);
            Destroy(runeStrip.GetComponent<Collider>());
            runeStrip.GetComponent<Renderer>().sharedMaterial = goldGlow;

            GameObject lidPivotObj = new GameObject("LidPivot");
            lidPivotObj.transform.SetParent(transform, false);
            lidPivotObj.transform.localPosition = new Vector3(0f, 0.64f, -0.36f);
            _lidPivot = lidPivotObj.transform;

            GameObject lid = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lid.name = "CrateLid";
            lid.transform.SetParent(_lidPivot, false);
            lid.transform.localPosition = new Vector3(0f, 0.05f, 0.36f);
            lid.transform.localScale = new Vector3(1.68f, 0.1f, 0.78f);
            Destroy(lid.GetComponent<Collider>());
            lid.GetComponent<Renderer>().sharedMaterial = crateMat;

            // Vertical mystery beacon beam
            GameObject beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beam.name = "SkyBeacon";
            beam.transform.SetParent(transform, false);
            beam.transform.localPosition = new Vector3(0f, 12f, 0f);
            beam.transform.localScale = new Vector3(0.25f, 12f, 0.25f);
            Destroy(beam.GetComponent<Collider>());
            Shader unlit = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (unlit != null)
            {
                Material beamMat = new Material(unlit) { color = new Color(1f, 0.8f, 0.25f, 0.18f) };
                beam.GetComponent<Renderer>().sharedMaterial = beamMat;
            }

            Light light = gameObject.GetComponent<Light>();
            if (light == null) light = gameObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.78f, 0.22f);
            light.range = 8f;
            light.intensity = 4.2f;
        }
    }
}
