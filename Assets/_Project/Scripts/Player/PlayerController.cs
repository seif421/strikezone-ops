using System;
using Strikezone.Core;
using Strikezone.Weapons;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Strikezone.Player
{
    [RequireComponent(typeof(CharacterController))]
    [RequireComponent(typeof(PlayerHealth))]
    public class PlayerController : MonoBehaviour
    {
        [Header("Locomotion")]
        [SerializeField] private float walkSpeed = 5.4f;
        [SerializeField] private float sprintSpeed = 8.3f;
        [SerializeField] private float crouchSpeed = 3.1f;
        [SerializeField] private float adsSpeedMultiplier = 0.68f;
        [SerializeField] private float acceleration = 18f;
        [SerializeField] private float jumpHeight = 1.35f;
        [SerializeField] private float gravity = -22f;

        [Header("Stance & Camera Pivot")]
        [SerializeField] private Transform cameraLookPivot;
        [SerializeField] private float standingHeight = 1.8f;
        [SerializeField] private float crouchingHeight = 1.15f;
        [SerializeField] private float standingEyeHeight = 1.62f;
        [SerializeField] private float crouchingEyeHeight = 0.98f;

        [Header("Mouse Look")]
        [SerializeField] private float mouseSensitivity = 0.16f;
        [SerializeField] private float adsSensitivityMultiplier = 0.55f;
        [SerializeField] private float sniperSensitivityMultiplier = 0.25f;
        [SerializeField] private float maxLookPitch = 85f;

        [Header("Interaction")]
        [SerializeField] private float interactDistance = 3.2f;
        [SerializeField] private LayerMask interactMask = ~0;

        private CharacterController _controller;
        private PlayerHealth _health;
        private CameraSwitcher _cameraSwitcher;
        private WeaponController _weaponController;
        private GrenadeThrower _grenadeThrower;

        private Vector3 _horizontalVelocity;
        private float _verticalVelocity;
        private float _yaw;
        private float _pitch;
        private Vector2 _recoilOffset;
        private Vector2 _recoilTarget;

        private bool _isCrouching;
        private bool _isSprinting;
        private bool _isAds;
        private bool _isPaused;
        private bool _isScoreboardHeld;
        private IInteractable _currentInteractable;
        private string _currentInteractPrompt = string.Empty;

        public bool IsCrouching => _isCrouching;
        public bool IsSprinting => _isSprinting;
        public bool IsAds => _isAds;
        public bool IsPaused => _isPaused;
        public bool IsScoreboardHeld => _isScoreboardHeld;
        public bool IsGrounded => _controller != null && _controller.isGrounded;
        public float CurrentPlanarSpeed => new Vector2(_horizontalVelocity.x, _horizontalVelocity.z).magnitude;
        public string CurrentInteractPrompt => _currentInteractPrompt;
        public Transform CameraLookPivot => cameraLookPivot;
        public PlayerHealth Health => _health;
        public CameraSwitcher CameraSwitcher => _cameraSwitcher;
        public WeaponController WeaponController => _weaponController;
        public GrenadeThrower GrenadeThrower => _grenadeThrower;

        public float MouseSensitivity
        {
            get => mouseSensitivity;
            set
            {
                mouseSensitivity = Mathf.Clamp(value, 0.03f, 0.8f);
                PlayerPrefs.SetFloat("STRIKEZONE_SENSITIVITY", mouseSensitivity);
            }
        }

        public event Action<bool> OnPauseToggled;
        public event Action<bool> OnScoreboardToggled;

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            _health = GetComponent<PlayerHealth>();
            _cameraSwitcher = GetComponent<CameraSwitcher>();
            _weaponController = GetComponent<WeaponController>();
            _grenadeThrower = GetComponent<GrenadeThrower>();

            if (cameraLookPivot == null)
            {
                Transform pivot = transform.Find("CameraLookPivot");
                if (pivot == null)
                {
                    var go = new GameObject("CameraLookPivot");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, standingEyeHeight, 0f);
                    cameraLookPivot = go.transform;
                }
                else
                {
                    cameraLookPivot = pivot;
                }
            }

            if (PlayerPrefs.HasKey("STRIKEZONE_SENSITIVITY"))
            {
                mouseSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("STRIKEZONE_SENSITIVITY", 0.16f), 0.03f, 0.8f);
            }

            _yaw = transform.eulerAngles.y;
            _health.OnDeath += HandlePlayerDeath;
            _health.OnRespawned += HandlePlayerRespawn;
        }

        private void Start()
        {
            LockCursor(true);
        }

        private void OnDestroy()
        {
            if (_health != null)
            {
                _health.OnDeath -= HandlePlayerDeath;
                _health.OnRespawned -= HandlePlayerRespawn;
            }
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            Mouse mouse = Mouse.current;

            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    SetPaused(!_isPaused);
                }

                bool tabHeld = kb.tabKey.isPressed;
                if (tabHeld != _isScoreboardHeld)
                {
                    _isScoreboardHeld = tabHeld;
                    OnScoreboardToggled?.Invoke(_isScoreboardHeld);
                }
            }

            // Re-lock cursor on left click when unpaused (important for WebGL pointer lock!)
            if (!_isPaused && mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
            {
                LockCursor(true);
            }

            if (_isPaused || !_health.IsAlive)
            {
                if (_weaponController != null) _weaponController.SetTriggerHeld(false);
                UpdateGravityOnly();
                return;
            }

            HandleCameraToggleInput(kb);
            HandleLookInput(mouse);
            HandleStanceAndMovement(kb);
            HandleCombatInput(kb, mouse);
            UpdateInteractionProbe(kb);
        }

        public void SetPaused(bool paused)
        {
            _isPaused = paused;
            LockCursor(!_isPaused);
            OnPauseToggled?.Invoke(_isPaused);
        }

        public static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        public void AddRecoilImpulse(float verticalKickDegrees, float horizontalKickDegrees)
        {
            _recoilTarget.y += verticalKickDegrees;
            _recoilTarget.x += horizontalKickDegrees;
        }

        private void HandleCameraToggleInput(Keyboard kb)
        {
            if (kb != null && kb.vKey.wasPressedThisFrame && _cameraSwitcher != null)
            {
                _cameraSwitcher.TogglePerspective();
            }
        }

        private void HandleLookInput(Mouse mouse)
        {
            Vector2 delta = mouse != null ? mouse.delta.ReadValue() : Vector2.zero;

            float sens = mouseSensitivity;
            if (_isAds)
            {
                bool sniper = _weaponController != null && _weaponController.CurrentWeapon != null && _weaponController.CurrentWeapon.hasSniperScope;
                sens *= sniper ? sniperSensitivityMultiplier : adsSensitivityMultiplier;
            }

            _yaw += delta.x * sens;
            _pitch = Mathf.Clamp(_pitch - delta.y * sens, -maxLookPitch, maxLookPitch);

            // Smooth recoil spring recovery
            _recoilOffset = Vector2.Lerp(_recoilOffset, _recoilTarget, 1f - Mathf.Exp(-26f * Time.deltaTime));
            _recoilTarget = Vector2.Lerp(_recoilTarget, Vector2.zero, 1f - Mathf.Exp(-10f * Time.deltaTime));

            float finalYaw = _yaw + _recoilOffset.x;
            float finalPitch = Mathf.Clamp(_pitch - _recoilOffset.y, -maxLookPitch, maxLookPitch);

            transform.rotation = Quaternion.Euler(0f, finalYaw, 0f);
            if (cameraLookPivot != null)
            {
                cameraLookPivot.localRotation = Quaternion.Euler(finalPitch, 0f, 0f);
            }
        }

        private void HandleStanceAndMovement(Keyboard kb)
        {
            Vector2 moveInput = Vector2.zero;
            bool sprintHeld = false;
            bool jumpPressed = false;

            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) moveInput.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) moveInput.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) moveInput.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) moveInput.x -= 1f;
                if (moveInput.sqrMagnitude > 1f) moveInput.Normalize();

                if (kb.cKey.wasPressedThisFrame)
                {
                    _isCrouching = !_isCrouching;
                }
                else if (kb.leftCtrlKey.isPressed)
                {
                    _isCrouching = true;
                }
                else if (kb.leftCtrlKey.wasReleasedThisFrame)
                {
                    _isCrouching = false;
                }

                sprintHeld = kb.leftShiftKey.isPressed;
                jumpPressed = kb.spaceKey.wasPressedThisFrame;
            }

            if (sprintHeld && moveInput.y > 0.25f && !_isAds)
            {
                _isCrouching = false;
                _isSprinting = true;
            }
            else
            {
                _isSprinting = false;
            }

            // Smooth crouch collider & camera eye height
            float targetHeight = _isCrouching ? crouchingHeight : standingHeight;
            _controller.height = Mathf.Lerp(_controller.height, targetHeight, 1f - Mathf.Exp(-14f * Time.deltaTime));
            _controller.center = new Vector3(0f, _controller.height * 0.5f, 0f);

            if (cameraLookPivot != null)
            {
                float targetEyeY = _isCrouching ? crouchingEyeHeight : standingEyeHeight;
                Vector3 localPos = cameraLookPivot.localPosition;
                localPos.y = Mathf.Lerp(localPos.y, targetEyeY, 1f - Mathf.Exp(-14f * Time.deltaTime));
                cameraLookPivot.localPosition = localPos;
            }

            float targetSpeed = _isCrouching ? crouchSpeed : (_isSprinting ? sprintSpeed : walkSpeed);
            if (_isAds) targetSpeed *= adsSpeedMultiplier;

            Vector3 desiredMove = (transform.right * moveInput.x + transform.forward * moveInput.y) * targetSpeed;
            float accel = _controller.isGrounded ? acceleration : acceleration * 0.45f;
            _horizontalVelocity = Vector3.Lerp(_horizontalVelocity, desiredMove, 1f - Mathf.Exp(-accel * Time.deltaTime));

            if (_controller.isGrounded)
            {
                if (_verticalVelocity < 0f) _verticalVelocity = -2.5f;
                if (jumpPressed)
                {
                    _isCrouching = false;
                    _verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                }
            }
            else
            {
                _verticalVelocity += gravity * Time.deltaTime;
            }

            Vector3 totalVelocity = _horizontalVelocity + Vector3.up * _verticalVelocity;
            _controller.Move(totalVelocity * Time.deltaTime);

            if (_cameraSwitcher != null)
            {
                _cameraSwitcher.SetSprinting(_isSprinting);
            }
        }

        private void HandleCombatInput(Keyboard kb, Mouse mouse)
        {
            bool adsHeld = mouse != null && mouse.rightButton.isPressed;
            if (adsHeld != _isAds || adsHeld)
            {
                _isAds = adsHeld && (_weaponController == null || !_weaponController.IsReloading);
                if (_isAds) _isSprinting = false;

                if (_cameraSwitcher != null)
                {
                    float adsFov = 50f;
                    bool sniper = false;
                    if (_weaponController != null && _weaponController.CurrentWeapon != null)
                    {
                        adsFov = _weaponController.CurrentWeapon.adsFov;
                        sniper = _weaponController.CurrentWeapon.hasSniperScope;
                    }
                    _cameraSwitcher.SetAdsState(_isAds, adsFov, sniper);
                }
            }

            if (_weaponController != null)
            {
                bool firePressed = mouse != null && mouse.leftButton.wasPressedThisFrame;
                bool fireHeld = mouse != null && mouse.leftButton.isPressed;

                if (firePressed || fireHeld)
                {
                    _isSprinting = false;
                }

                _weaponController.SetAds(_isAds);
                _weaponController.SetMovementState(CurrentPlanarSpeed, _isCrouching, !IsGrounded);

                if (firePressed)
                {
                    _weaponController.OnFirePressed();
                }
                _weaponController.SetTriggerHeld(fireHeld);

                if (kb != null)
                {
                    if (kb.rKey.wasPressedThisFrame) _weaponController.TryReload();
                    if (kb.digit1Key.wasPressedThisFrame) _weaponController.EquipSlot(0);
                    if (kb.digit2Key.wasPressedThisFrame) _weaponController.EquipSlot(1);
                    if (kb.digit3Key.wasPressedThisFrame) _weaponController.EquipSlot(2);
                    if (kb.digit4Key.wasPressedThisFrame) _weaponController.EquipSlot(3);
                    if (kb.digit5Key.wasPressedThisFrame) _weaponController.EquipSlot(4);
                }

                if (mouse != null)
                {
                    float scroll = mouse.scroll.ReadValue().y;
                    if (scroll > 0.1f) _weaponController.CycleWeapon(1);
                    else if (scroll < -0.1f) _weaponController.CycleWeapon(-1);
                }
            }

            if (kb != null && kb.gKey.wasPressedThisFrame && _grenadeThrower != null)
            {
                _grenadeThrower.TryThrowGrenade();
            }
        }

        private void UpdateInteractionProbe(Keyboard kb)
        {
            _currentInteractable = null;
            _currentInteractPrompt = string.Empty;

            Transform aimOrigin = _cameraSwitcher != null ? _cameraSwitcher.AimOriginTransform : cameraLookPivot;
            if (aimOrigin == null) return;

            Ray ray = new Ray(aimOrigin.position, aimOrigin.forward);
            if (Physics.SphereCast(ray, 0.28f, out RaycastHit hit, interactDistance, interactMask, QueryTriggerInteraction.Collide))
            {
                IInteractable interactable = hit.collider.GetComponentInParent<IInteractable>();
                if (interactable != null)
                {
                    _currentInteractable = interactable;
                    _currentInteractPrompt = interactable.GetPromptText(gameObject);

                    if (kb != null && kb.fKey.wasPressedThisFrame && interactable.CanInteract(gameObject))
                    {
                        interactable.Interact(gameObject);
                    }
                }
            }
        }

        private void UpdateGravityOnly()
        {
            if (_controller == null || !_controller.enabled) return;
            if (_controller.isGrounded && _verticalVelocity < 0f) _verticalVelocity = -2f;
            else _verticalVelocity += gravity * Time.deltaTime;
            _controller.Move(Vector3.up * (_verticalVelocity * Time.deltaTime));
        }

        private void HandlePlayerDeath(DamageInfo info)
        {
            _isAds = false;
            _isSprinting = false;
            _horizontalVelocity = Vector3.zero;
            if (_cameraSwitcher != null)
            {
                _cameraSwitcher.SetAdsState(false, 72f, false);
            }
        }

        private void HandlePlayerRespawn()
        {
            _yaw = transform.eulerAngles.y;
            _pitch = 0f;
            _horizontalVelocity = Vector3.zero;
            _verticalVelocity = 0f;
        }
    }
}
