using UnityEngine;

namespace CrashSim.InputHandling
{
    /// <summary>Keys the game reacts to. Named by meaning so bindings can be changed in one place.</summary>
    public enum Key
    {
        Throttle, Brake, SteerLeft, SteerRight, IndicatorLeft, IndicatorRight, NextCamera,
        Restart, Pause, SlowMotion, ToggleBeams, NextScenario, PreviousScenario, SpeedUp, SpeedDown,
    }

    /// <summary>
    /// Keyboard access that works with either of Unity's input back-ends, whichever the project has enabled.
    /// </summary>
    public static class KeyInput
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        static UnityEngine.InputSystem.Controls.KeyControl Control(Key key)
        {
            UnityEngine.InputSystem.Keyboard k = UnityEngine.InputSystem.Keyboard.current;
            if (k == null) return null;
            switch (key)
            {
                case Key.Throttle: return k.wKey;
                case Key.Brake: return k.sKey;
                case Key.SteerLeft: return k.aKey;
                case Key.SteerRight: return k.dKey;
                case Key.IndicatorLeft: return k.zKey;
                case Key.IndicatorRight: return k.xKey;
                case Key.NextCamera: return k.cKey;
                case Key.Restart: return k.rKey;
                case Key.Pause: return k.spaceKey;
                case Key.SlowMotion: return k.tKey;
                case Key.ToggleBeams: return k.bKey;
                case Key.NextScenario: return k.rightBracketKey;
                case Key.PreviousScenario: return k.leftBracketKey;
                case Key.SpeedUp: return k.equalsKey;
                case Key.SpeedDown: return k.minusKey;
                default: return null;
            }
        }

        public static bool Held(Key key) { var c = Control(key); return c != null && c.isPressed; }
        public static bool Pressed(Key key) { var c = Control(key); return c != null && c.wasPressedThisFrame; }

        public static Vector2 MouseDelta
        {
            get { var m = UnityEngine.InputSystem.Mouse.current; return m != null ? m.delta.ReadValue() * 0.1f : Vector2.zero; }
        }
        public static float Scroll
        {
            get { var m = UnityEngine.InputSystem.Mouse.current; return m != null ? Mathf.Clamp(m.scroll.ReadValue().y, -1f, 1f) * 0.1f : 0f; }
        }
        public static bool MouseHeld(int button)
        {
            var m = UnityEngine.InputSystem.Mouse.current;
            if (m == null) return false;
            return button == 0 ? m.leftButton.isPressed : button == 1 ? m.rightButton.isPressed : m.middleButton.isPressed;
        }
#else
        static KeyCode Code(Key key)
        {
            switch (key)
            {
                case Key.Throttle: return KeyCode.W;
                case Key.Brake: return KeyCode.S;
                case Key.SteerLeft: return KeyCode.A;
                case Key.SteerRight: return KeyCode.D;
                case Key.IndicatorLeft: return KeyCode.Z;
                case Key.IndicatorRight: return KeyCode.X;
                case Key.NextCamera: return KeyCode.C;
                case Key.Restart: return KeyCode.R;
                case Key.Pause: return KeyCode.Space;
                case Key.SlowMotion: return KeyCode.T;
                case Key.ToggleBeams: return KeyCode.B;
                case Key.NextScenario: return KeyCode.RightBracket;
                case Key.PreviousScenario: return KeyCode.LeftBracket;
                case Key.SpeedUp: return KeyCode.Equals;
                case Key.SpeedDown: return KeyCode.Minus;
                default: return KeyCode.None;
            }
        }

        public static bool Held(Key key) { return Input.GetKey(Code(key)); }
        public static bool Pressed(Key key) { return Input.GetKeyDown(Code(key)); }
        public static Vector2 MouseDelta { get { return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")); } }
        public static float Scroll { get { return Input.GetAxisRaw("Mouse ScrollWheel"); } }
        public static bool MouseHeld(int button) { return Input.GetMouseButton(button); }
#endif
    }
}
