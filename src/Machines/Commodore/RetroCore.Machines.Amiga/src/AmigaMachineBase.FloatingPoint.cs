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
            // A 68040 and a 68060 have the floating point unit inside; the socket for the 68882 is on the card of the 68030.
            if (_cpu.State.Is040Plus != 0) return;
            if (_hasFloatingPoint && (_model.BoardChip == AmigaBoardChip.FatGary || Blizzard != null)) _floatingPoint.AttachTo(_cpu);
            else _floatingPoint.DetachFrom(_cpu);
        }

        // The 68060 leaves a reset with its floating point unit on (M68060 User's Manual, section 3.2.2.5), and
        // Kickstart 3.1 cannot run like that: its task switch saves the unit with FSAVE, builds a save frame of 4
        // bytes for a new task, and the 68060 always reads 12 bytes back (FRESTORE, same manual, appendix D). A
        // new task then starts at a wrong address. Seen here with Kickstart 3.1: the first task started at
        // address 0 and the machine reset itself without end.
        //
        // Not in the Commodore documents: a card with a 68060 sets bit DFP in its own start code before
        // Kickstart runs, and the system's library for the 68060 clears it later. The machine has no ROM of such
        // a card, so it sets the bit itself after each reset: the reset line, and the RESET instruction, which a
        // system runs before it starts Kickstart again (Unix does, with the unit on).
        private void SwitchFloatingPointOfThe68060Off()
        {
            if (_cpu.State.Is060 != 0) _cpu.SwitchFloatingPointUnit(false);
        }
    }
}
