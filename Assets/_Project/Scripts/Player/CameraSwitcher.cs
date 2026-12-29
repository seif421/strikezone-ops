using System;
using Unity.Cinemachine;
using UnityEngine;

namespace Strikezone.Player
{
    /// <summary>
    /// Dual Cinemachine 3.1.8 camera controller:
    /// - Smooth First-Person (POV) with ADS zoom + M24 sniper scope FOV
    /// - Instant V-key toggle to Third-Person Over-the-Shoulder with wall-collision avoidance
    /// </summary>
    public class CameraSwitcher : MonoBehaviour
    {
        [Header("Cinemachine 3 Cameras")]
        [SerializeField] private CinemachineCamera firstPersonCamera;
        [SerializeField] private CinemachineCamera thirdPersonCamera;
        [SerializeField] private Transform cameraLookPivot;

        [Header("FOV Settings")]
        [SerializeField] private float defaultFov = 72f;
        [SerializeField] private float sprintFov = 79f;
        [SerializeField] private float thirdPersonAdsFov = 54f;
        [SerializeField] private float fovLerpSpeed = 16f;

        [Header("View Representation")]
        [SerializeField] private GameObject[] firstPersonOnlyObjects;
        [SerializeField] private GameObject[] thirdPersonBodyObjects;

        private bool _isThirdPerson;
        private bool _isAds;
        private bool _isSprinting;
        private bool _isSniperScopeActive;
        private float _targetAdsFov = 48f;
        private float _currentFov = 72f;

        private CinemachineThirdPersonFollow _tpFollow;
        private CinemachineDeoccluder _tpDeoccluder;
        private CinemachineBrain _brain;

        public bool IsThirdPerson => _isThirdPerson;
        public bool IsSniperScopeVisible => _isAds && _isSniperScopeActive;
        public Camera MainUnityCamera => _brain != null ? _brain.OutputCamera : Camera.main;
        public Transform AimOriginTransform => MainUnityCamera != null ? MainUnityCamera.transform : (cameraLookPivot != null ? cameraLookPivot : transform);

        public event Action<bool> OnPerspectiveChanged;

        private void Awake()
        {
            _currentFov = defaultFov;
            EnsureCamerasInitialized();
            ApplyPerspective(false);
        }

        public void ConfigureReferences(
            CinemachineCamera fpCam,
            CinemachineCamera tpCam,
            Transform lookPivot,
            GameObject[] fpObjects,
            GameObject[] tpObjects)
        {
            firstPersonCamera = fpCam;
            thirdPersonCamera = tpCam;
            cameraLookPivot = lookPivot;
            firstPersonOnlyObjects = fpObjects;
            thirdPersonBodyObjects = tpObjects;
            EnsureCamerasInitialized();
            ApplyPerspective(_isThirdPerson);
        }

        private void EnsureCamerasInitialized()
        {
            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                _brain = mainCam.GetComponent<CinemachineBrain>();
                if (_brain == null)
                {
                    _brain = mainCam.gameObject.AddComponent<CinemachineBrain>();
                }
                // Instant cut on V-key camera toggle
                _brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);
            }

            if (cameraLookPivot == null)
            {
                Transform found = transform.Find("CameraLookPivot");
                if (found != null) cameraLookPivot = found;
            }

            if (firstPersonCamera != null && cameraLookPivot != null)
            {
                firstPersonCamera.Follow = cameraLookPivot;
                firstPersonCamera.LookAt = cameraLookPivot;
            }

            if (thirdPersonCamera != null)
            {
                if (cameraLookPivot != null)
                {
                    thirdPersonCamera.Follow = cameraLookPivot;
                    thirdPersonCamera.LookAt = cameraLookPivot;
                }

                _tpFollow = thirdPersonCamera.GetComponent<CinemachineThirdPersonFollow>();
                if (_tpFollow == null)
                {
                    _tpFollow = thirdPersonCamera.gameObject.AddComponent<CinemachineThirdPersonFollow>();
                }

                _tpFollow.Damping = new Vector3(0.05f, 0.08f, 0.06f);
                _tpFollow.ShoulderOffset = new Vector3(0.55f, 0.18f, 0f);
                _tpFollow.VerticalArmLength = 0.22f;
                _tpFollow.CameraSide = 1f;
                _tpFollow.CameraDistance = 2.45f;
                _tpFollow.AvoidObstacles.Enabled = true;
                _tpFollow.AvoidObstacles.CollisionFilter = ~0;
                _tpFollow.AvoidObstacles.IgnoreTag = "Player";
                _tpFollow.AvoidObstacles.CameraRadius = 0.22f;
                _tpFollow.AvoidObstacles.DampingIntoCollision = 0.02f;
                _tpFollow.AvoidObstacles.DampingFromCollision = 0.18f;

                _tpDeoccluder = thirdPersonCamera.GetComponent<CinemachineDeoccluder>();
                if (_tpDeoccluder == null)
                {
                    _tpDeoccluder = thirdPersonCamera.gameObject.AddComponent<CinemachineDeoccluder>();
                }
                _tpDeoccluder.IgnoreTag = "Player";
                _tpDeoccluder.MinimumDistanceFromTarget = 0.35f;
                _tpDeoccluder.AvoidObstacles.Enabled = true;
                _tpDeoccluder.AvoidObstacles.CameraRadius = 0.24f;
                _tpDeoccluder.AvoidObstacles.DampingWhenOccluded = 0.04f;
                _tpDeoccluder.AvoidObstacles.Damping = 0.2f;
            }
        }

        private void LateUpdate()
        {
            // Keep first-person virtual camera locked strictly to the look pivot with zero lag
            if (firstPersonCamera != null && cameraLookPivot != null)
            {
                firstPersonCamera.transform.SetPositionAndRotation(cameraLookPivot.position, cameraLookPivot.rotation);
            }

            float desiredFov = defaultFov;
            if (_isAds)
            {
                if (_isSniperScopeActive)
                {
                    desiredFov = _targetAdsFov;
                }
                else
                {
                    desiredFov = _isThirdPerson ? Mathf.Min(thirdPersonAdsFov, _targetAdsFov + 6f) : _targetAdsFov;
                }
            }
            else if (_isSprinting)
            {
                desiredFov = sprintFov;
            }

            _currentFov = Mathf.Lerp(_currentFov, desiredFov, 1f - Mathf.Exp(-fovLerpSpeed * Time.deltaTime));

            if (firstPersonCamera != null)
            {
                var lens = firstPersonCamera.Lens;
                lens.FieldOfView = _currentFov;
                lens.NearClipPlane = 0.04f;
                firstPersonCamera.Lens = lens;
            }

            if (thirdPersonCamera != null)
            {
                var lens = thirdPersonCamera.Lens;
                lens.FieldOfView = _isAds && !_isSniperScopeActive ? Mathf.Max(44f, _currentFov) : _currentFov;
                lens.NearClipPlane = 0.08f;
                thirdPersonCamera.Lens = lens;

                if (_tpFollow != null)
                {
                    float targetDist = _isAds ? 1.55f : 2.45f;
                    _tpFollow.CameraDistance = Mathf.Lerp(_tpFollow.CameraDistance, targetDist, 1f - Mathf.Exp(-14f * Time.deltaTime));
                }
            }
        }

        public void TogglePerspective()
        {
            ApplyPerspective(!_isThirdPerson);
        }

        public void ApplyPerspective(bool thirdPerson)
        {
            _isThirdPerson = thirdPerson;

            if (firstPersonCamera != null)
            {
                firstPersonCamera.Priority = _isThirdPerson ? 10 : 25;
            }

            if (thirdPersonCamera != null)
            {
                thirdPersonCamera.Priority = _isThirdPerson ? 25 : 10;
            }

            UpdateVisualVisibility();
            OnPerspectiveChanged?.Invoke(_isThirdPerson);
        }

        public void SetAdsState(bool isAds, float weaponAdsFov, bool useSniperScope)
        {
            _isAds = isAds;
            _targetAdsFov = Mathf.Clamp(weaponAdsFov, 14f, defaultFov);
            _isSniperScopeActive = useSniperScope;
            UpdateVisualVisibility();
        }

        public void SetSprinting(bool sprinting)
        {
            _isSprinting = sprinting;
        }

        private void UpdateVisualVisibility()
        {
            bool hideFpWeapon = _isThirdPerson || (_isAds && _isSniperScopeActive);
            if (firstPersonOnlyObjects != null)
            {
                for (int i = 0; i < firstPersonOnlyObjects.Length; i++)
                {
                    if (firstPersonOnlyObjects[i] != null)
                    {
                        firstPersonOnlyObjects[i].SetActive(!hideFpWeapon);
                    }
                }
            }

            bool showTpBody = _isThirdPerson && !(_isAds && _isSniperScopeActive);
            if (thirdPersonBodyObjects != null)
            {
                for (int i = 0; i < thirdPersonBodyObjects.Length; i++)
                {
                    if (thirdPersonBodyObjects[i] != null)
                    {
                        thirdPersonBodyObjects[i].SetActive(showTpBody);
                    }
                }
            }
        }
    }
}
