//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Amiga.Input;
using RetroCore.Machines.Amiga.Keyboard;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga
{
    // The on-screen keyboard. Its keys go to the machine as key codes, like the real ones.
    public abstract partial class AmigaMachineBase : IVirtualKeyboardMachine
    {
        private const string KeyboardOption = "--keyboard=";

        private KeyboardCountry _keyboardCountry = KeyboardCountry.American;

        /// <summary>
        /// Builds the picture of the keyboard of the chosen country.
        /// </summary>
        /// <returns>
        /// The keys, their print and their key codes.
        /// </returns>
        public KeyboardLayout GetKeyboardLayout() => AmigaKeyboardLayout.Build(AmigaKeyboardModel.A500, _keyboardCountry);

        /// <summary>
        /// Finds the on-screen key a PC key presses.
        /// </summary>
        /// <param name="key">
        /// The PC key.
        /// </param>
        /// <param name="matrixColumn">
        /// The column of the Amiga key in the keyboard's grid, or -1.
        /// </param>
        /// <param name="matrixRow">
        /// The row of the Amiga key in the keyboard's grid, or -1.
        /// </param>
        /// <returns>
        /// False when the key presses nothing, or a key outside the grid (Ctrl, Shift, Alt, Amiga).
        /// </returns>
        public bool TryGetKeyCell(HostKey key, out int matrixColumn, out int matrixRow)
        {
            if (AmigaKeyMap.TryGetCode(key, out byte code)) return AmigaKeyboardLayout.TryGetCell(code, out matrixColumn, out matrixRow);
            matrixColumn = -1;
            matrixRow = -1;
            return false;
        }

        /// <summary>
        /// Tells whether the light in the Caps Lock key is on.
        /// </summary>
        /// <param name="id">
        /// The id of the light.
        /// </param>
        /// <param name="on">
        /// True while it is on.
        /// </param>
        /// <returns>
        /// False for any other id.
        /// </returns>
        public bool TryGetIndicatorState(string id, out bool on)
        {
            bool known = string.Equals(id, AmigaKeyboardLayout.CapsLockLampId, StringComparison.Ordinal);
            on = known && CapsLockLight;
            return known;
        }

        // Always false: another picture of the keyboard is no reason to start the machine again.
        private bool TakeKeyboardOption(string option)
        {
            if (!option.StartsWith(KeyboardOption, StringComparison.Ordinal)) return false;
            string country = option.Substring(KeyboardOption.Length).Trim();
            if (!AmigaKeyboardLayout.TryGetCountry(country, out _keyboardCountry))
                throw new ArgumentException("--keyboard must be us, gb, no, dk or se, not " + country, nameof(option));
            return false;
        }
    }
}
