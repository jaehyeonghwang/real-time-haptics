using System.Collections.Generic;
using HapticLens;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;

namespace ZombieGame
{
    /// <summary>
    /// The player: head, gun hand, lamp hand, buttons. With a headset the XR rig moves them; without one the mouse looks
    /// around and the gun follows the view, so the game can be tried at the desk.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    public class ZRig : MonoBehaviour
    {
        public static ZRig I { get; private set; }

        [Header("Rig")]
        public Transform origin;
        public Camera head;
        public Transform leftHand, rightHand;
        [Tooltip("Holds the guns.")] public Transform gunAnchor;
        [Tooltip("Holds the lamp.")] public Transform lampAnchor;

        [Header("Height")]
        [Tooltip("The rig is moved so that the eyes are this high when a game starts, sitting or standing, m.")]
        [Range(0.9f, 2f)] public float eyeHeight = 1.42f;

        [Header("Grip in the controller's pointing pose")]
        public Vector3 gripOffset = new Vector3(0f, -0.028f, -0.045f);
        public Vector3 lampOffset = new Vector3(0f, -0.02f, -0.05f);
        [Range(15f, 90f)] public float snapTurn = 45f;

        /// <summary>A headset is running.</summary>
        public bool XR { get; private set; }
        public HapticHand GunHand { get; private set; } = HapticHand.Right;
        public bool FireHeld { get; private set; }
        public bool FireDown { get; private set; }
        public bool SwitchDown { get; private set; }
        public int SelectGun { get; private set; } = -1;
        public bool ReloadDown { get; private set; }
        public bool FeelDown { get; private set; }
        public bool LensViewDown { get; private set; }
        /// <summary>The hand whose trigger was pulled this frame.</summary>
        public HapticHand FireHand { get; private set; } = HapticHand.Right;

        // the automatic player (checks and pictures) looks at a point and holds the trigger by itself
        [System.NonSerialized] public bool scripted;
        [System.NonSerialized] public Vector3 scriptedLook = new Vector3(0f, 1f, 6f);
        [System.NonSerialized] public Vector3? scriptedAim;
        [System.NonSerialized] public bool scriptedFire, scriptedSwitch, scriptedReload;

        sealed class HandButtons
        {
            public InputAction trigger, grip, primary, secondary, stick;
            public bool held, wasHeld, gripWas, primaryWas, secondaryWas;
            public bool down, gripDown, primaryDown, secondaryDown;
            public Vector2 axis;

            public HandButtons(string side)
            {
                string p = "<XRController>{" + side + "}/";
                trigger = new InputAction(side + " trigger", InputActionType.Value, p + "{Trigger}", expectedControlType: "Axis");
                grip = new InputAction(side + " grip", InputActionType.Value, p + "{Grip}", expectedControlType: "Axis");
                primary = new InputAction(side + " primary", InputActionType.Button, p + "{PrimaryButton}");
                secondary = new InputAction(side + " secondary", InputActionType.Button, p + "{SecondaryButton}");
                stick = new InputAction(side + " stick", InputActionType.Value, p + "{Primary2DAxis}", expectedControlType: "Vector2");
            }

            public void Enable(bool on)
            {
                foreach (var a in new[] { trigger, grip, primary, secondary, stick })
                    if (on) a.Enable(); else a.Disable();
            }

            public void Read()
            {
                float t = trigger.ReadValue<float>();
                held = held ? t > 0.35f : t > 0.55f;
                down = held && !wasHeld;
                wasHeld = held;
                bool g = grip.ReadValue<float>() > 0.6f, a = primary.IsPressed(), b = secondary.IsPressed();
                gripDown = g && !gripWas; primaryDown = a && !primaryWas; secondaryDown = b && !secondaryWas;
                gripWas = g; primaryWas = a; secondaryWas = b;
                axis = stick.ReadValue<Vector2>();
            }
        }

        HandButtons _left, _right;
        readonly List<XRDisplaySubsystem> _displays = new List<XRDisplaySubsystem>();
        float _yaw, _pitch, _xrTime;
        bool _turnReady = true, _heightReady = true, _centred, _scriptedWas;
        TrackedPoseDriver _headPose;

        void Awake()
        {
            I = this;
            _headPose = head.GetComponent<TrackedPoseDriver>();
            _left = new HandButtons("LeftHand");
            _right = new HandButtons("RightHand");
        }

        void OnEnable() { _left.Enable(true); _right.Enable(true); XR = Running(); Attach(); }
        void OnDisable() { _left.Enable(false); _right.Enable(false); }
        void OnDestroy() { if (I == this) I = null; }

        bool Running()
        {
            SubsystemManager.GetSubsystems(_displays);
            foreach (var d in _displays) if (d.running) return true;
            return false;
        }

        /// <summary>Puts the guns and the lamp in the hands (or in front of the view without a headset).</summary>
        void Attach()
        {
            bool xr = XR && !scripted;
            if (_headPose != null) _headPose.enabled = xr;
            if (xr)
            {
                bool right = GunHand != HapticHand.Left;
                Hang(gunAnchor, right ? rightHand : leftHand, gripOffset);
                Hang(lampAnchor, right ? leftHand : rightHand, lampOffset);
            }
            else
            {
                Hang(gunAnchor, head.transform, new Vector3(0.17f, -0.20f, 0.44f));
                Hang(lampAnchor, head.transform, new Vector3(-0.30f, -0.18f, 0.50f));
            }
        }

        static void Hang(Transform t, Transform parent, Vector3 local)
        {
            if (t == null) return;
            t.SetParent(parent, false);
            t.localPosition = local;
            t.localRotation = Quaternion.identity;
        }

        public void SetGunHand(HapticHand hand)
        {
            if (hand == HapticHand.None || hand == GunHand) return;
            GunHand = hand;
            Attach();
        }

        /// <summary>Puts the head over the middle of the ring at <see cref="eyeHeight"/>; optionally the way the player
        /// looks becomes the front of the graveyard.</summary>
        public void Recentre(bool turnToo)
        {
            if (!XR || scripted) return;
            if (turnToo) origin.RotateAround(head.transform.position, Vector3.up, -head.transform.eulerAngles.y);
            Vector3 p = head.transform.position;
            origin.position += new Vector3(-p.x, eyeHeight - p.y, -p.z);
        }

        void Update()
        {
            bool xr = Running();
            if (xr != XR || scripted != _scriptedWas) { XR = xr; _scriptedWas = scripted; _centred = false; _xrTime = 0f; Attach(); }

            FireDown = SwitchDown = ReloadDown = FeelDown = LensViewDown = false;
            SelectGun = -1;
            bool wasFire = FireHeld;
            if (scripted) Scripted();
            else if (XR) Headset();
            else Desk();
            if (!XR || scripted) FireDown = FireHeld && !wasFire;

            // keys that always work (the experimenter at the desk)
            if (scripted) return;
            if (DesktopInput.KeyDown(KeyCode.B)) FeelDown = true;
            if (DesktopInput.KeyDown(KeyCode.V)) LensViewDown = true;
            if (DesktopInput.KeyDown(KeyCode.Q)) SwitchDown = true;
            if (DesktopInput.KeyDown(KeyCode.Alpha1)) SelectGun = 0;
            if (DesktopInput.KeyDown(KeyCode.Alpha2)) SelectGun = 1;
            if (DesktopInput.KeyDown(KeyCode.R)) ReloadDown = true;
            if (DesktopInput.KeyDown(KeyCode.H)) Recentre(true);
            if (DesktopInput.KeyDown(KeyCode.UpArrow)) ChangeHeight(0.05f);
            if (DesktopInput.KeyDown(KeyCode.DownArrow)) ChangeHeight(-0.05f);
        }

        void Headset()
        {
            _left.Read();
            _right.Read();
            // the front is where the player looks once the headset is tracked
            if (!_centred && head.transform.localPosition.sqrMagnitude > 1e-4f)
            {
                _xrTime += Time.unscaledDeltaTime;
                if (_xrTime > 0.6f) { _centred = true; Recentre(true); }
            }
            var gun = GunHand == HapticHand.Left ? _left : _right;
            var other = GunHand == HapticHand.Left ? _right : _left;
            FireHeld = gun.held;
            FireDown = gun.down || other.down;
            FireHand = other.down && !gun.down ? (GunHand == HapticHand.Left ? HapticHand.Right : HapticHand.Left) : GunHand;
            SwitchDown = gun.primaryDown || other.primaryDown;
            ReloadDown = gun.gripDown;
            FeelDown = gun.secondaryDown || other.secondaryDown;

            Vector2 s = Mathf.Abs(_left.axis.x) + Mathf.Abs(_left.axis.y) > Mathf.Abs(_right.axis.x) + Mathf.Abs(_right.axis.y) ? _left.axis : _right.axis;
            if (Mathf.Abs(s.x) > 0.7f && Mathf.Abs(s.x) > Mathf.Abs(s.y))
            {
                if (_turnReady) origin.RotateAround(head.transform.position, Vector3.up, Mathf.Sign(s.x) * snapTurn);
                _turnReady = false;
            }
            else if (Mathf.Abs(s.x) < 0.4f) _turnReady = true;
            if (Mathf.Abs(s.y) > 0.8f && Mathf.Abs(s.y) > Mathf.Abs(s.x) * 1.5f)
            {
                if (_heightReady) ChangeHeight(Mathf.Sign(s.y) * 0.05f);
                _heightReady = false;
            }
            else if (Mathf.Abs(s.y) < 0.4f) _heightReady = true;
        }

        void ChangeHeight(float d)
        {
            eyeHeight = Mathf.Clamp(eyeHeight + d, 0.9f, 2f);
            if (XR) origin.position += Vector3.up * d;
        }

        void Desk()
        {
            if (Application.isFocused && Cursor.lockState != CursorLockMode.Locked && DesktopInput.MouseButtonDown(0))
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            if (DesktopInput.KeyDown(KeyCode.Escape)) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            if (Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 d = DesktopInput.MouseDelta;
                _yaw += d.x * 2.2f;
                _pitch = Mathf.Clamp(_pitch - d.y * 2.2f, -80f, 80f);
            }
            FireHand = GunHand;
            FireHeld = DesktopInput.MouseButton(0) || DesktopInput.GetKey(KeyCode.Space);
            Pose(Quaternion.Euler(_pitch, _yaw, 0f));
            AimGun(head.transform.position + head.transform.forward * 8f);
        }

        void Scripted()
        {
            FireHeld = scriptedFire;
            SwitchDown = scriptedSwitch; scriptedSwitch = false;
            ReloadDown = scriptedReload; scriptedReload = false;
            Vector3 eye = new Vector3(0f, eyeHeight, 0f);
            Pose(Quaternion.LookRotation(scriptedLook - eye));
            AimGun(scriptedAim ?? scriptedLook);
        }

        void Pose(Quaternion look)
        {
            head.transform.SetPositionAndRotation(new Vector3(0f, eyeHeight, 0f), look);
        }

        void AimGun(Vector3 point) => gunAnchor.rotation = Quaternion.LookRotation(point - gunAnchor.position, head.transform.up);
    }
}
