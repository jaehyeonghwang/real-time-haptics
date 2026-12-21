using UnityEngine;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
using IS = UnityEngine.InputSystem;
#endif

namespace HapticLens
{
    /// <summary>Keyboard / mouse access that works with either input backend.</summary>
    public static class DesktopInput
    {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
        static IS.Key ToKey(KeyCode k)
        {
            if (k >= KeyCode.A && k <= KeyCode.Z) return IS.Key.A + (k - KeyCode.A);
            if (k >= KeyCode.Alpha1 && k <= KeyCode.Alpha9) return IS.Key.Digit1 + (k - KeyCode.Alpha1);
            if (k >= KeyCode.F1 && k <= KeyCode.F12) return IS.Key.F1 + (k - KeyCode.F1);
            switch (k)
            {
                case KeyCode.Alpha0: return IS.Key.Digit0;
                case KeyCode.Space: return IS.Key.Space;
                case KeyCode.LeftShift: return IS.Key.LeftShift;
                case KeyCode.RightShift: return IS.Key.RightShift;
                case KeyCode.LeftControl: return IS.Key.LeftCtrl;
                case KeyCode.Escape: return IS.Key.Escape;
                case KeyCode.Tab: return IS.Key.Tab;
                case KeyCode.Backspace: return IS.Key.Backspace;
                case KeyCode.Return: return IS.Key.Enter;
                case KeyCode.UpArrow: return IS.Key.UpArrow;
                case KeyCode.DownArrow: return IS.Key.DownArrow;
                case KeyCode.LeftArrow: return IS.Key.LeftArrow;
                case KeyCode.RightArrow: return IS.Key.RightArrow;
                default: return IS.Key.None;
            }
        }

        // a number key also answers to the same number on the keypad
        static IS.Key Numpad(KeyCode k) => k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9 ? IS.Key.Numpad0 + (k - KeyCode.Alpha0) : IS.Key.None;

        public static bool GetKey(KeyCode k)
        {
            var kb = IS.Keyboard.current; if (kb == null) return false;
            IS.Key key = ToKey(k), pad = Numpad(k);
            return (key != IS.Key.None && kb[key].isPressed) || (pad != IS.Key.None && kb[pad].isPressed);
        }

        public static bool KeyDown(KeyCode k)
        {
            var kb = IS.Keyboard.current; if (kb == null) return false;
            IS.Key key = ToKey(k), pad = Numpad(k);
            return (key != IS.Key.None && kb[key].wasPressedThisFrame) || (pad != IS.Key.None && kb[pad].wasPressedThisFrame);
        }

        public static bool MouseButtonDown(int button)
        {
            var m = IS.Mouse.current; if (m == null) return false;
            return button == 0 ? m.leftButton.wasPressedThisFrame : button == 1 ? m.rightButton.wasPressedThisFrame : m.middleButton.wasPressedThisFrame;
        }

        public static bool MouseButton(int button)
        {
            var m = IS.Mouse.current; if (m == null) return false;
            return button == 0 ? m.leftButton.isPressed : button == 1 ? m.rightButton.isPressed : m.middleButton.isPressed;
        }

        public static Vector2 MousePosition => IS.Mouse.current != null ? IS.Mouse.current.position.ReadValue() : Vector2.zero;
        public static Vector2 MouseDelta => IS.Mouse.current != null ? IS.Mouse.current.delta.ReadValue() * 0.05f : Vector2.zero;
        public static float Scroll => IS.Mouse.current != null ? Mathf.Sign(IS.Mouse.current.scroll.ReadValue().y) * (IS.Mouse.current.scroll.ReadValue().y != 0f ? 1f : 0f) : 0f;
#else
        static KeyCode Numpad(KeyCode k) => k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9 ? KeyCode.Keypad0 + (k - KeyCode.Alpha0) : KeyCode.None;
        public static bool GetKey(KeyCode k) => Input.GetKey(k) || (Numpad(k) != KeyCode.None && Input.GetKey(Numpad(k)));
        public static bool KeyDown(KeyCode k) => Input.GetKeyDown(k) || (Numpad(k) != KeyCode.None && Input.GetKeyDown(Numpad(k)));
        public static bool MouseButtonDown(int button) => Input.GetMouseButtonDown(button);
        public static bool MouseButton(int button) => Input.GetMouseButton(button);
        public static Vector2 MousePosition => Input.mousePosition;
        public static Vector2 MouseDelta => new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
        public static float Scroll => Mathf.Sign(Input.mouseScrollDelta.y) * (Input.mouseScrollDelta.y != 0f ? 1f : 0f);
#endif
    }
}
