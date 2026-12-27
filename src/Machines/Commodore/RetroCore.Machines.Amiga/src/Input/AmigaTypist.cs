//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.Amiga.Input
{
    // The hands on the keyboard: the keys the user holds, and the text and single codes the host hands
    // over. Those are typed one key at a time, when the computer has taken the last one, so no
    // character is lost in the keyboard's buffer of ten codes.
    internal sealed class AmigaTypist : IWakeableDevice
    {
        // Our own choice: a typed key stays down one PAL picture, so that a program that looks at the
        // keys once in each picture sees it.
        public const double StepHz = 50;

        private const byte LeftShift = 0x60;
        private const byte RightShift = 0x61;

        // Both Shift and both Alt keys: each changes the character of a key.
        private static readonly byte[] s_characterKeys = { LeftShift, RightShift, 0x64, 0x65 };

        private readonly struct Typed
        {
            public readonly byte Code;
            public readonly bool IsCharacter;
            public readonly bool Shift;

            public Typed(byte code, bool isCharacter, bool shift)
            {
                Code = code;
                IsCharacter = isCharacter;
                Shift = shift;
            }
        }

        private readonly AmigaKeyboard _keyboard;
        private readonly Queue<Typed> _toType = new Queue<Typed>();
        private readonly bool[] _heldByUser = new bool[256];
        private Typed _typing;
        private bool _keyIsDown;
        private bool _ownShift;
        private DeviceWake? _wake;

        public AmigaTypist(AmigaKeyboard keyboard)
        {
            _keyboard = keyboard;
        }

        public void Press(byte code)
        {
            _heldByUser[code] = true;
            _keyboard.Press(code);
        }

        public void Release(byte code)
        {
            _heldByUser[code] = false;
            _keyboard.Release(code);
        }

        // One key by its code, together with whatever the user holds.
        public void Tap(byte code) => Add(new Typed(code, false, false));

        // A character the Amiga's keyboard does not have is left out.
        public void Type(char character)
        {
            if (AsciiHostKeyMap.TryMap(character, out HostKey key, out bool shift) && AmigaKeyMap.TryGetCode(key, out byte code))
                Add(new Typed(code, true, shift));
        }

        // Forgets what is still to be typed. A key that is down goes up at its own time.
        public void Clear() => _toType.Clear();

        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        public long ClocksUntilWork() => _keyIsDown || _toType.Count > 0 ? 0 : IWakeableDevice.NoWorkUntilWoken;

        public void Clock(in SchedulerTick tick)
        {
            if (_keyIsDown) LetGo();
            else if (_toType.Count > 0 && _keyboard.IsAtRest) PressNext();
        }

        private void Add(Typed typed)
        {
            _wake?.Invoke();
            _toType.Enqueue(typed);
        }

        private void PressNext()
        {
            _typing = _toType.Dequeue();
            _keyIsDown = true;
            if (_typing.IsCharacter) SetCharacterKeys(_typing.Shift);
            _keyboard.Press(_typing.Code);
        }

        // The host has worked out the character already. Shift or Alt that the user holds for it on the
        // PC (AltGr + 2 for @, say) would make another one here.
        private void SetCharacterKeys(bool shift)
        {
            bool userShift = _heldByUser[LeftShift] || _heldByUser[RightShift];
            for (int i = 0; i < s_characterKeys.Length; i++)
            {
                byte key = s_characterKeys[i];
                bool isShift = key == LeftShift || key == RightShift;
                if (!isShift || !shift) _keyboard.Release(key);
            }
            _ownShift = shift && !userShift;
            if (_ownShift) _keyboard.Press(LeftShift);
        }

        private void LetGo()
        {
            _keyIsDown = false;
            if (!_heldByUser[_typing.Code]) _keyboard.Release(_typing.Code);
            if (!_typing.IsCharacter) return;
            if (_ownShift && !_heldByUser[LeftShift]) _keyboard.Release(LeftShift);
            _ownShift = false;
            for (int i = 0; i < s_characterKeys.Length; i++)
            {
                if (_heldByUser[s_characterKeys[i]]) _keyboard.Press(s_characterKeys[i]);
            }
        }
    }
}
