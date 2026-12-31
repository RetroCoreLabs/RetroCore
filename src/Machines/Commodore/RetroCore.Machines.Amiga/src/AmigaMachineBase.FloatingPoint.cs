//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Amiga.Board;

namespace RetroCore.Machines.Amiga
{
    // The 68882 beside a 68030: soldered on the board of the Amiga 3000, in a socket on the processor card of the Amiga 4000/030
    // and on the Blizzard 1230 IV. These two were sold with the socket empty.
    public abstract partial class AmigaMachineBase
    {
        private const string FloatingPointOption = "--fpu=";
        private const string NoFloatingPoint = "none";
        private const string FloatingPointChip = "68882";

        private readonly MC68881 _floatingPoint = new MC68881(FpuType.MC68882);
        private bool _hasFloatingPoint;

        // True when the option was this one.
        private static bool ReadFloatingPointOption(string option, ref bool isFitted)
        {
            if (!option.StartsWith(FloatingPointOption, StringComparison.Ordinal)) return false;
            string value = option.Substring(FloatingPointOption.Length).Trim();
            isFitted = string.Equals(value, FloatingPointChip, StringComparison.OrdinalIgnoreCase);
            if (!isFitted && !string.Equals(value, NoFloatingPoint, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("--fpu must be none or 68882, not " + value, nameof(option));
            return true;
        }

        // The RESET line clears the registers of the chip. With the Blizzard switched off its socket is off as well.
        private void ResetFloatingPoint()
        {
            if (_hasFloatingPoint && (_model.BoardChip == AmigaBoardChip.FatGary || Blizzard != null)) _floatingPoint.AttachTo(_cpu);
            else _floatingPoint.DetachFrom(_cpu);
        }
    }
}
