using UnityEngine;
using UnityEngine.InputSystem;

namespace AnimalGame.MainUI
{
    internal struct GameMenuNavigation
    {
        private const float StickThreshold = .55f;
        private const float RepeatDelay = .35f;
        private const float RepeatInterval = .13f;
        private int previousDirection;
        private float nextRepeat;

        internal static bool BackPressed => Input.GetKeyDown(KeyCode.Escape)
            || Gamepad.current?.buttonEast.wasPressedThisFrame == true;
        internal static bool GamepadConfirmPressed => Gamepad.current?.buttonSouth.wasPressedThisFrame == true;
        internal static bool KeyboardConfirmPressed => Input.GetKeyDown(KeyCode.Return)
            || Input.GetKeyDown(KeyCode.KeypadEnter);

        internal int Move(int selection, int count)
        {
            Gamepad pad = Gamepad.current;
            Vector2 stick = pad?.leftStick.ReadValue() ?? Vector2.zero;
            float vertical = pad?.dpad.ReadValue().y ?? 0f;
            if (vertical == 0f && Mathf.Abs(stick.y) > Mathf.Abs(stick.x)) vertical = stick.y;
            int keyboardVertical = (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0);
            if (keyboardVertical != 0) vertical = keyboardVertical;
            int direction = vertical > StickThreshold ? -1 : vertical < -StickThreshold ? 1 : 0;
            float now = Time.unscaledTime;
            if (direction != 0 && (direction != previousDirection || now >= nextRepeat))
            {
                selection = (selection + direction + count) % count;
                nextRepeat = now + (direction != previousDirection ? RepeatDelay : RepeatInterval);
            }
            previousDirection = direction;
            return selection;
        }
    }
}
