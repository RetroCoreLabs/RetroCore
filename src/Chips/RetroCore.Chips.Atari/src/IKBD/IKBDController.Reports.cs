//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Atari.IKBD
{
    // The reports to the computer: mouse, joysticks, keys and the time of day.
    public sealed partial class IKBDController
    {
        private const byte BreakBit = 0x80;
        private const byte VersionCode = 0xF1;

        private const byte Fire = 0x80;
        private const byte Directions = 0x0F;

        // Bits of a joystick's state; see SetJoystick.
        private const int StickUp = 0x01;
        private const int StickDown = 0x02;
        private const int StickLeft = 0x04;
        private const int StickRight = 0x08;

        // Scan codes (Protocol pages 3, 5 and 20).
        private const byte UpKey = 0x48;
        private const byte LeftKey = 0x4B;
        private const byte RightKey = 0x4D;
        private const byte DownKey = 0x50;
        private const byte LeftButtonKey = 0x74;     // also the trigger of joystick 0
        private const byte RightButtonKey = 0x75;    // also the trigger of joystick 1

        // Bits of the button action (Protocol page 7).
        private const int ReportOnPress = 1;
        private const int ReportOnRelease = 2;
        private const int ActLikeKeys = 4;

        // Bits of the BUTTONS byte of an absolute position (Protocol page 9).
        private const byte RightWentDown = 1;
        private const byte RightWentUp = 2;
        private const byte LeftWentDown = 4;
        private const byte LeftWentUp = 8;

        // What the host holds.
        private readonly bool[] _keysDown = new bool[128];
        private readonly byte[] _sticks = new byte[2];
        private bool _leftButton;
        private bool _rightButton;

        // What the last scan saw.
        private readonly byte[] _seenSticks = new byte[2];
        private bool _seenLeft;
        private bool _seenRight;

        // Movement not reported yet, in clicks, with Y towards the user.
        private int _moveX;
        private int _moveY;

        private int _absoluteX;
        private int _absoluteY;
        private byte _buttonsSinceReport;

        // Joystick keycode mode, X and then Y: the key the stick stands for, when it closed and when it repeats.
        private readonly byte[] _stickKey = new byte[2];
        private readonly long[] _stickSince = new long[2];
        private readonly long[] _stickRepeatAt = new long[2];

        // Time of day: the six numbers yy MM DD hh mm ss as they were at _timeSetAt.
        private readonly int[] _timeOfDay = new int[6];
        private long _timeSetAt;

        // One wire for the left button and the trigger of joystick 0, one for the right button and the trigger of
        // joystick 1 (Drawing C100069).
        private bool LeftWire => _leftButton || (_sticks[0] & Fire) != 0;

        private bool RightWire => _rightButton || (_sticks[1] & Fire) != 0;

        private bool MouseIsRead => Port0IsMouse && _mouseEnabled && !Monitoring;

        // "m is presumed = 1 when in MOUSE KEYCODE mode" (Protocol page 7).
        private bool ButtonsAreKeys => _mouseMode == KeycodeMouse || (_buttonAction & ActLikeKeys) != 0;

        /// <summary>
        /// Who gets the wires now, as a number that changes when it changes.
        /// </summary>
        private int WiresInUse() => (Port0IsMouse ? 1 : 0) | (_mouseEnabled ? 2 : 0) | (Monitoring ? 4 : 0);

        /// <summary>
        /// A wire has got another meaning: what is held down now is where the new meaning starts and is no event.
        /// </summary>
        private void StartFromWiresAsTheyAre()
        {
            _moveX = 0;
            _moveY = 0;
            NoteButtons();

            // The directions of joystick 1 never change their meaning, so a change there is still an event.
            _seenSticks[0] = JoystickState(0);
            _seenSticks[1] = (byte)((_seenSticks[1] & Directions) | (JoystickState(1) & Fire));
        }

        private void StartJoystickMode()
        {
            _seenSticks[0] = JoystickState(0);
            _seenSticks[1] = JoystickState(1);
            for (int axis = 0; axis < 2; axis++) _stickKey[axis] = 0;
            StartSampling();
        }

        /// <summary>
        /// A joystick as a program sees it: trigger in bit 7, stick in bits 3-0 (Protocol page 4).
        /// </summary>
        private byte JoystickState(int stick)
        {
            if (stick == 0) return Port0IsMouse ? (byte)0 : (byte)((_sticks[0] & Directions) | (LeftWire ? Fire : 0));

            // Both buttons are the mouse's while there is one. "If a mouse disable command is received while port 0 is
            // presumed to be a mouse, the button is logically assigned to Joystick1" (Protocol page 5).
            bool fire = RightWire && (!Port0IsMouse || !_mouseEnabled);
            return (byte)((_sticks[1] & Directions) | (fire ? Fire : 0));
        }

        private void SendKey(byte code)
        {
            // The monitoring modes "do nothing but monitor" the joysticks (Protocol pages 12 and 13).
            if (!Monitoring) Send(code);
        }

        private void SendKeyPair(byte key) => Send(key, (byte)(key | BreakBit));

        private void Move(int dx, int dy)
        {
            if (!MouseIsRead) return;
            _moveX += dx;
            _moveY += dy;
            if (_mouseMode != AbsoluteMouse) return;

            // A coordinate changes by one for each so many clicks, stays between 0 and the maximum, and "excess motion
            // ... is ignored" (Protocol pages 8 and 9).
            int stepsX = _moveX / _scaleX;
            int stepsY = _moveY / _scaleY;
            _moveX -= stepsX * _scaleX;
            _moveY -= stepsY * _scaleY;
            _absoluteX = Math.Clamp(_absoluteX + stepsX, 0, _maxX);
            _absoluteY = Math.Clamp(_absoluteY + (_originAtBottom ? -stepsY : stepsY), 0, _maxY);
        }

        private void NoteButtons()
        {
            _seenLeft = LeftWire;
            _seenRight = RightWire;
        }

        /// <summary>
        /// Reports a change of the mouse buttons, in the way the mode asks for.
        /// </summary>
        private void ReportButtons()
        {
            if (!MouseIsRead) return;
            bool left = LeftWire;
            bool right = RightWire;
            bool leftChanged = left != _seenLeft;
            bool rightChanged = right != _seenRight;
            if (!leftChanged && !rightChanged) return;
            NoteButtons();

            if (ButtonsAreKeys)
            {
                if (leftChanged) Send(left ? LeftButtonKey : (byte)(LeftButtonKey | BreakBit));
                if (rightChanged) Send(right ? RightButtonKey : (byte)(RightButtonKey | BreakBit));
            }
            else if (_mouseMode == RelativeMouse)
            {
                // A button "causes any accumulated motion to be immediately queued as packets", also while the output is
                // paused (Protocol page 11).
                SendMotion();
            }
            else
            {
                if (leftChanged) _buttonsSinceReport |= left ? LeftWentDown : LeftWentUp;
                if (rightChanged) _buttonsSinceReport |= right ? RightWentDown : RightWentUp;
                bool press = (leftChanged && left) || (rightChanged && right);
                bool release = (leftChanged && !left) || (rightChanged && !right);
                if ((press && (_buttonAction & ReportOnPress) != 0) || (release && (_buttonAction & ReportOnRelease) != 0))
                    SendAbsolutePosition();
            }
        }

        /// <summary>
        /// Sends the movement as relative records, at least one. Movement beyond +127 or -128 "is broken into multiple
        /// packets" (Protocol page 3).
        /// </summary>
        private void SendMotion()
        {
            byte header = (byte)(0xF8 | (LeftWire ? 2 : 0) | (RightWire ? 1 : 0));
            int x = _moveX;
            int y = _originAtBottom ? -_moveY : _moveY;
            _moveX = 0;
            _moveY = 0;
            do
            {
                int partX = Math.Clamp(x, -128, 127);
                int partY = Math.Clamp(y, -128, 127);
                x -= partX;
                y -= partY;
                Send(header, (byte)partX, (byte)partY);
            }
            while (x != 0 || y != 0);
        }

        private void SendAbsolutePosition()
        {
            BeginReport(0xF7, _buttonsSinceReport);
            AddToReport((byte)(_absoluteX >> 8));
            AddToReport((byte)_absoluteX);
            AddToReport((byte)(_absoluteY >> 8));
            AddToReport((byte)_absoluteY);
            EndReport();
            _buttonsSinceReport = 0;
        }

        /// <summary>
        /// True when the mouse has moved far enough for a report of its own.
        /// </summary>
        private bool MotionIsDue()
        {
            // While paused the movement adds up, "to produce the minimum number of packets" (Protocol page 11).
            if (!MouseIsRead || _paused) return false;
            if (_mouseMode == RelativeMouse) return Math.Abs(_moveX) >= _thresholdX || Math.Abs(_moveY) >= _thresholdY;
            return _mouseMode == KeycodeMouse && (Math.Abs(_moveX) >= _keycodeStepX || Math.Abs(_moveY) >= _keycodeStepY);
        }

        private void ReportMotion()
        {
            // No report is made "while any event is being transmitted" (Protocol page 2); the movement adds up.
            if (!MotionIsDue() || LineIsBusy) return;
            if (_mouseMode == RelativeMouse)
            {
                SendMotion();
                return;
            }

            // A pair of key codes for each multiple of the step (Protocol page 3). The Y origin has no effect here
            // (page 8).
            for (; _moveX <= -_keycodeStepX; _moveX += _keycodeStepX) SendKeyPair(LeftKey);
            for (; _moveX >= _keycodeStepX; _moveX -= _keycodeStepX) SendKeyPair(RightKey);
            for (; _moveY <= -_keycodeStepY; _moveY += _keycodeStepY) SendKeyPair(UpKey);
            for (; _moveY >= _keycodeStepY; _moveY -= _keycodeStepY) SendKeyPair(DownKey);
        }

        private void ReportJoysticks()
        {
            if (!_joysticksEnabled) return;
            if (_joystickMode == JoystickEvents)
            {
                for (int stick = 0; stick < 2; stick++)
                {
                    byte state = JoystickState(stick);
                    if (state == _seenSticks[stick]) continue;
                    _seenSticks[stick] = state;
                    Send((byte)(0xFE | stick), state);
                }
            }
            else if (_joystickMode == JoystickKeycodes)
            {
                for (int stick = 0; stick < 2; stick++)
                {
                    byte state = JoystickState(stick);
                    if (((state ^ _seenSticks[stick]) & Fire) != 0)
                    {
                        int key = stick == 0 ? LeftButtonKey : RightButtonKey;
                        Send((byte)((state & Fire) != 0 ? key : key | BreakBit));
                    }

                    _seenSticks[stick] = state;
                }

                RepeatStickKey(0);
                RepeatStickKey(1);
            }
        }

        // The cursor key joystick 0 stands for on one axis, 0 for none.
        private byte StickKey(int axis)
        {
            byte state = JoystickState(0);
            if (axis == 0) return (state & StickLeft) != 0 ? LeftKey : (state & StickRight) != 0 ? RightKey : (byte)0;
            return (state & StickUp) != 0 ? UpKey : (state & StickDown) != 0 ? DownKey : (byte)0;
        }

        /// <summary>
        /// One axis of the joystick keycode mode: a pair on closure, then a pair every T tenths of a second until R
        /// tenths have passed, then a pair every V tenths. With R at 0 only V counts (Protocol page 13).
        /// </summary>
        private void RepeatStickKey(int axis)
        {
            byte key = StickKey(axis);
            bool closed = key != _stickKey[axis];
            if (closed)
            {
                _stickKey[axis] = key;
                _stickSince[axis] = _now;
            }

            if (key == 0 || (!closed && _now < _stickRepeatAt[axis])) return;
            SendKeyPair(key);

            long breakpoint = _stickSince[axis] + (_keycodeTimes[axis] * TenthTicks);
            long slow = _keycodeTimes[2 + axis] * TenthTicks;
            long fast = _keycodeTimes[4 + axis] * TenthTicks;

            // A time of 0 is not explained for T and V. It means no repeat here.
            if (slow != 0 && _now + slow <= breakpoint) _stickRepeatAt[axis] = _now + slow;
            else if (fast == 0) _stickRepeatAt[axis] = Never;
            else _stickRepeatAt[axis] = Math.Max(_now, breakpoint) + fast;
        }

        /// <summary>
        /// The next scan at which the joystick keycode mode has something to send without the stick being moved.
        /// </summary>
        private long NextStickRepeat()
        {
            if (!_joysticksEnabled || _joystickMode != JoystickKeycodes) return Never;
            long x = _stickKey[0] != 0 ? _stickRepeatAt[0] : Never;
            long y = _stickKey[1] != 0 ? _stickRepeatAt[1] : Never;
            return Math.Min(x, y);
        }

        private bool SomethingChanged()
        {
            if (MouseIsRead && (LeftWire != _seenLeft || RightWire != _seenRight)) return true;
            if (MotionIsDue()) return true;
            if (!_joysticksEnabled) return false;
            if (_joystickMode == JoystickEvents)
                return JoystickState(0) != _seenSticks[0] || JoystickState(1) != _seenSticks[1];
            if (_joystickMode != JoystickKeycodes) return false;
            return ((JoystickState(0) ^ _seenSticks[0]) & Fire) != 0
                || ((JoystickState(1) ^ _seenSticks[1]) & Fire) != 0
                || StickKey(0) != _stickKey[0]
                || StickKey(1) != _stickKey[1];
        }

        /// <summary>
        /// TIME-OF-DAY CLOCK SET. "Any digit that is not a valid BCD digit should be treated as a don't care and not
        /// alter that particular field" (Protocol page 15).
        /// </summary>
        private void SetTimeOfDay()
        {
            CatchUpTimeOfDay();
            for (int i = 0; i < _timeOfDay.Length; i++)
            {
                int high = _command[1 + i] >> 4;
                int low = _command[1 + i] & 0x0F;
                if (high <= 9 && low <= 9) _timeOfDay[i] = (high * 10) + low;
            }

            _timeSetAt = _now;
        }

        private void SendTimeOfDay()
        {
            CatchUpTimeOfDay();
            BeginReport(0xFC);
            for (int i = 0; i < _timeOfDay.Length; i++)
                AddToReport((byte)(((_timeOfDay[i] / 10) << 4) | (_timeOfDay[i] % 10)));
            EndReport();
        }

        /// <summary>
        /// Counts the seconds that have gone by since the clock was last looked at.
        /// </summary>
        private void CatchUpTimeOfDay()
        {
            long seconds = (_now - _timeSetAt) / TicksPerSecond;
            _timeSetAt += seconds * TicksPerSecond;
            seconds += (((_timeOfDay[3] * 60L) + _timeOfDay[4]) * 60L) + _timeOfDay[5];
            long days = seconds / 86_400;
            int rest = (int)(seconds % 86_400);
            _timeOfDay[3] = rest / 3600;
            _timeOfDay[4] = rest / 60 % 60;
            _timeOfDay[5] = rest % 60;
            for (; days > 0; days--)
            {
                if (++_timeOfDay[2] <= DaysInMonth(_timeOfDay[1], _timeOfDay[0])) continue;
                _timeOfDay[2] = 1;
                if (++_timeOfDay[1] <= 12) continue;
                _timeOfDay[1] = 1;
                _timeOfDay[0] = (_timeOfDay[0] + 1) % 100;
            }
        }

        // The protocol says nothing of leap years; every fourth year is one here.
        private static int DaysInMonth(int month, int year)
        {
            if (month == 2) return year % 4 == 0 ? 29 : 28;
            return month is 4 or 6 or 9 or 11 ? 30 : 31;
        }
    }
}
