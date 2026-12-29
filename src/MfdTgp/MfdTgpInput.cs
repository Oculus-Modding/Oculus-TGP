using BepInEx.Configuration;
using Rewired;
using UnityEngine;

namespace MfdTgp
{
    internal sealed class MfdTgpInput
    {
        private readonly TgpConfig _config;
        private bool _loggedJoystick;
        private bool _joystickAvailable;
        private Joystick _joystick;

        public MfdTgpInput(TgpConfig config)
        {
            _config = config;
        }

        public bool TogglePressed => _config.ToggleKey.Value.IsDown();
        public bool FovInPressed => _config.FovIn.Value.IsDown();
        public bool FovOutPressed => _config.FovOut.Value.IsDown();
        public bool PolarityPressed => _config.PolarityKey.Value.IsDown();
        public bool AgcPressed => _config.AgcKey.Value.IsDown();
        public bool LevelDownPressed => _config.LevelDown.Value.IsDown();
        public bool LevelUpPressed => _config.LevelUp.Value.IsDown();
        public bool SpanNarrowPressed => _config.SpanNarrow.Value.IsDown();
        public bool SpanWidePressed => _config.SpanWide.Value.IsDown();
        public bool AcquirePressed => _config.AcquireKey.Value.IsDown();
        public bool BreakLockPressed => _config.BreakLockKey.Value.IsDown();
        public bool LaserPressed => _config.LaserKey.Value.IsDown();
        public bool DeclutterPressed => _config.DeclutterKey.Value.IsDown();
        public bool BoresightPressed => _config.BoresightKey.Value.IsDown();
        public bool CalibrateCyclePressed => _config.CalibrateCycleKey.Value.IsDown();
        public bool CalibrateResetPressed => _config.CalibrateResetKey.Value.IsDown();

        public Vector2 GetSlew()
        {
            float x = 0f;
            float y = 0f;
            if (IsHeld(_config.SlewLeft.Value)) x -= 1f;
            if (IsHeld(_config.SlewRight.Value)) x += 1f;
            if (IsHeld(_config.SlewDown.Value)) y -= 1f;
            if (IsHeld(_config.SlewUp.Value)) y += 1f;

            if (_config.UseHotasHat.Value)
            {
                Vector2 hat = ReadHat();
                x += hat.x;
                y += hat.y;
            }

            return Vector2.ClampMagnitude(new Vector2(x, y), 1f);
        }

        private static bool IsHeld(KeyboardShortcut shortcut)
        {
            return Input.GetKey(shortcut.MainKey);
        }

        private Vector2 ReadHat()
        {
            if (!ReInput.isReady)
            {
                return Vector2.zero;
            }

            if (_joystick == null || !_joystick.enabled)
            {
                _joystick = null;
                var joysticks = ReInput.controllers.Joysticks;
                for (int i = 0; i < joysticks.Count; i++)
                {
                    Joystick js = joysticks[i];
                    if (js != null && js.enabled && js.hatCount > 0)
                    {
                        _joystick = js;
                        break;
                    }
                }

                if (!_loggedJoystick)
                {
                    _loggedJoystick = true;
                    _joystickAvailable = _joystick != null;
                }
            }

            if (_joystick == null || _joystick.hatCount <= 0)
            {
                return Vector2.zero;
            }

            Controller.Hat hat = _joystick.Hats[0];
            if (hat == null)
            {
                return Vector2.zero;
            }

            float x = 0f;
            float y = 0f;
            if (hat.buttonLeft.value || hat.buttonUpLeft.value || hat.buttonDownLeft.value) x -= 1f;
            if (hat.buttonRight.value || hat.buttonUpRight.value || hat.buttonDownRight.value) x += 1f;
            if (hat.buttonUp.value || hat.buttonUpLeft.value || hat.buttonUpRight.value) y += 1f;
            if (hat.buttonDown.value || hat.buttonDownLeft.value || hat.buttonDownRight.value) y -= 1f;
            return new Vector2(x, y);
        }
    }
}
