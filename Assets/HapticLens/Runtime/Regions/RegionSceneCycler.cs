using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
using UnityEngine.InputSystem;
#endif

namespace HapticLens
{
    /// <summary>
    /// Steps through the region-comparison scenes: left controller X button / N key loads the next one (the scenes
    /// must be in the build settings; the scene builder adds them). Each scene starts its own log.
    /// </summary>
    public class RegionSceneCycler : MonoBehaviour
    {
        public string[] scenes = { "RailwaySite", "ShootingRange", "Workshop" };
        [Tooltip("Left controller X button loads the next scene.")]
        public bool useXButton = true;
        public KeyCode nextKey = KeyCode.N;
        [Tooltip("Presses are ignored this long after a scene starts (seconds).")]
        public float settleSeconds = 0.5f;

        bool _wasDown = true, _loading;
        float _readyAt;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
        InputAction _xAction;
#endif

        void OnEnable()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _xAction = new InputAction("Next region scene", InputActionType.Button, "<XRController>{LeftHand}/primaryButton");
            _xAction.Enable();
#endif
            _readyAt = Time.unscaledTime + settleSeconds;
            _wasDown = true;
            _loading = false;
        }

        void OnDisable()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _xAction?.Disable();
            _xAction?.Dispose();
            _xAction = null;
#endif
        }

        void Update()
        {
            bool press = false;
            if (useXButton)
            {
                bool down = XDown();
                press = down && !_wasDown;
                _wasDown = down;
            }
            if (DesktopInput.KeyDown(nextKey)) press = true;
            if (press && !_loading && Time.unscaledTime >= _readyAt) Next();
        }

        bool XDown()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_xAction != null && _xAction.controls.Count > 0) return _xAction.IsPressed();
#endif
            var dev = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            return dev.isValid && dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool b) && b;
        }

        public void Next()
        {
            if (scenes == null || scenes.Length == 0) return;
            int i = Array.IndexOf(scenes, SceneManager.GetActiveScene().name);
            string next = scenes[(i + 1 + scenes.Length) % scenes.Length];
            if (!Application.CanStreamedLevelBeLoaded(next))
            {
                Debug.LogWarning($"[HapticLens] Scene '{next}' is not in the build settings (HapticLens/Region Scenarios/Build All adds it).");
                return;
            }
            _loading = true;
            Debug.Log($"[HapticLens] Next region scene: {next}");
            SceneManager.LoadScene(next);
        }
    }
}
