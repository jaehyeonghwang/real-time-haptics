using UnityEngine;
using UnityEngine.XR;

namespace HapticLens
{
    /// <summary>
    /// Lets you test without a headset: the mouse acts as the right hand.
    ///  Left click        grab / release the object under the cursor
    ///  Space (hold)      trigger (activates drills, toothbrushes, sprays ...)
    ///  X (hold)          shake the hand (rattles, bottles)
    ///  C                 strike downwards (hammer)
    ///  Mouse wheel       hand distance       Q / E  roll    R / F  pitch
    ///  W A S D           walk                Right mouse drag  look around
    /// Disabled automatically when an XR headset is active.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class DesktopHoldSimulator : MonoBehaviour
    {
        public Camera viewCamera;
        public bool onlyWithoutHeadset = true;
        public HapticHand simulatedHand = HapticHand.Right;
        public float reach = 3f;
        [Range(0.2f, 1.2f)] public float holdDistance = 0.45f;
        public float moveSpeed = 1.5f;
        public float lookSpeed = 3f;
        [Range(1f, 12f)] public float shakeFrequency = 6f;
        public float shakeAmplitude = 0.04f;

        HapticLensTarget _held;
        Rigidbody _body;
        bool _wasKinematic;
        Quaternion _relRot;
        Vector3 _relPos;
        Vector3 _euler;
        Vector3 _lastPos;
        Vector3 _velocity;
        float _shakePhase;
        float _strikeT = -1f;
        float _yaw, _pitch;

        bool Active => !onlyWithoutHeadset || !XRSettings.isDeviceActive;

        void Start()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            if (viewCamera != null)
            {
                var e = viewCamera.transform.eulerAngles;
                _yaw = e.y;
                _pitch = e.x > 180f ? e.x - 360f : e.x;
            }
        }

        void Update()
        {
            if (!Active || viewCamera == null)
            {
                if (_held != null) Release();
                return;
            }

            Look();

            if (DesktopInput.MouseButtonDown(0))
            {
                if (_held != null) Release();
                else TryGrab();
            }

            if (_held == null) return;

            if (DesktopInput.Scroll != 0f) holdDistance = Mathf.Clamp(holdDistance + DesktopInput.Scroll * 0.05f, 0.2f, 1.2f);
            float rotSpeed = 90f * Time.deltaTime;
            if (DesktopInput.GetKey(KeyCode.Q)) _euler.z += rotSpeed;
            if (DesktopInput.GetKey(KeyCode.E)) _euler.z -= rotSpeed;
            if (DesktopInput.GetKey(KeyCode.R)) _euler.x -= rotSpeed;
            if (DesktopInput.GetKey(KeyCode.F)) _euler.x += rotSpeed;
            if (DesktopInput.KeyDown(KeyCode.C)) _strikeT = 0f;

            _held.SetActivation(DesktopInput.GetKey(KeyCode.Space) ? 1f : 0f);
            FollowHand();
        }

        void Look()
        {
            var t = viewCamera.transform;
            if (DesktopInput.MouseButton(1))
            {
                Vector2 d = DesktopInput.MouseDelta;
                _yaw += d.x * lookSpeed;
                _pitch = Mathf.Clamp(_pitch - d.y * lookSpeed, -80f, 80f);
                t.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            }

            Vector3 move = Vector3.zero;
            if (DesktopInput.GetKey(KeyCode.W)) move += Vector3.forward;
            if (DesktopInput.GetKey(KeyCode.S)) move += Vector3.back;
            if (DesktopInput.GetKey(KeyCode.A)) move += Vector3.left;
            if (DesktopInput.GetKey(KeyCode.D)) move += Vector3.right;
            if (move != Vector3.zero)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                Vector3 delta = (fwd * move.z + right * move.x) * moveSpeed * Time.deltaTime;
                Transform root = t.root != null ? t.root : t; // move the XR Origin if there is one
                root.position += delta;
            }
        }

        void TryGrab()
        {
            Ray ray = viewCamera.ScreenPointToRay(DesktopInput.MousePosition);
            if (!Physics.Raycast(ray, out var hit, reach, ~0, QueryTriggerInteraction.Ignore)) return;
            var target = hit.collider.GetComponentInParent<HapticLensTarget>();
            if (target == null) return;

            _held = target;
            _body = target.GetComponent<Rigidbody>();
            if (_body != null)
            {
                _wasKinematic = _body.isKinematic;
                _body.isKinematic = true;
            }
            Transform grip = target.gripPoint != null ? target.gripPoint : target.transform;
            _relRot = Quaternion.Inverse(target.transform.rotation) * grip.rotation;
            _relPos = Quaternion.Inverse(target.transform.rotation) * (grip.position - target.transform.position);
            _euler = new Vector3(-20f, 0f, 0f);
            _lastPos = target.transform.position;
            target.NotifyGrabbed(simulatedHand);
        }

        void FollowHand()
        {
            Ray ray = viewCamera.ScreenPointToRay(DesktopInput.MousePosition);
            Vector3 handPos = ray.GetPoint(holdDistance);
            Quaternion handRot = Quaternion.LookRotation(ray.direction, viewCamera.transform.up) * Quaternion.Euler(_euler);

            if (DesktopInput.GetKey(KeyCode.X))
            {
                _shakePhase += Time.deltaTime * shakeFrequency * 2f * Mathf.PI;
                handPos += viewCamera.transform.up * (Mathf.Sin(_shakePhase) * shakeAmplitude);
            }
            if (_strikeT >= 0f)
            {
                // 0.35 s swing: wind up, fast down stroke, recover
                _strikeT += Time.deltaTime;
                float p = _strikeT / 0.35f;
                float angle = p < 0.4f ? Mathf.Lerp(0f, -45f, p / 0.4f) : p < 0.6f ? Mathf.Lerp(-45f, 50f, (p - 0.4f) / 0.2f) : Mathf.Lerp(50f, 0f, (p - 0.6f) / 0.4f);
                handRot = handRot * Quaternion.Euler(angle, 0f, 0f);
                if (p >= 1f) _strikeT = -1f;
            }

            Quaternion objRot = handRot * Quaternion.Inverse(_relRot);
            Vector3 objPos = handPos - objRot * _relPos;
            var tr = _held.transform;
            if (_body != null)
            {
                _body.MoveRotation(objRot);
                _body.MovePosition(objPos);
            }
            tr.SetPositionAndRotation(objPos, objRot);
            _velocity = (objPos - _lastPos) / Mathf.Max(Time.deltaTime, 1e-4f);
            _lastPos = objPos;
        }

        void Release()
        {
            var target = _held;
            _held = null;
            if (_body != null)
            {
                _body.isKinematic = _wasKinematic;
                if (!_body.isKinematic) _body.linearVelocity = Vector3.ClampMagnitude(_velocity, 3f);
            }
            _body = null;
            if (target != null) target.NotifyReleased(simulatedHand);
        }

        void OnDisable()
        {
            if (_held != null) Release();
        }
    }
}
