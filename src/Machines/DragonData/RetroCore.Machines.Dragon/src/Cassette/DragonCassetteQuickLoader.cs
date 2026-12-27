//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base.Cassette;

namespace RetroCore.Machines.Dragon.Cassette
{
    /// <summary>
    /// Quick load for <c>.cas</c> tapes: carries out the BASIC ROM's tape bit read routine, CasBitIn, against the same
    /// tape signal, without spending the CPU cycles of its timing loops.
    /// </summary>
    /// <remarks>
    /// Source: the Dragon ROM disassembly, https://github.com/prime6809/DragonRom (DragonROM.asm and defs/romdefs.asm).
    /// The jump table at the start of the BASIC ROM holds "JMP CasBitIn" at offset $27 ($8027 on the Dragon 32,
    /// $C027 in the Dragon 64's 64K ROM), so the routine is found from the ROM itself.
    ///
    /// The routine, with E the address of CasBitIn ($BDA5 on the Dragon 32):
    /// <code>
    /// E-$1B ReadCasInBit  INC &lt;CasTemp ; LDB $FF20 ; RORB ; RTS      (carry = cassette input, PIA1 PA0)
    /// E-$14 timer         CLR &lt;CasTemp ; TST &lt;CasPhaseFlag ; BNE E-7
    /// E-$0E               BSR E-5                                  (wait for low)
    /// E-$0C               BSR ReadCasInBit ; BCC E-$0C ; RTS        (wait for high)
    /// E-7                 BSR E-$0C                                (wait for high)
    /// E-5                 BSR ReadCasInBit ; BCS E-5 ; RTS          (wait for low)
    /// E     CasBitIn      BSR timer ; LDB &lt;CasTemp ; DECB ; CMPB &lt;CasPartrt ; RTS
    /// </code>
    /// What this class does in its place, step by step: CasTemp ($82 in the direct page) cleared; with CasPhaseFlag
    /// ($84) zero, PIA1 port A ($FF20) is read until bit 0 is low and then until it is high, otherwise until high and
    /// then until low, each read counting one in CasTemp, exactly the reads the ROM makes and in the same order, so
    /// the PIA sees the same reads and the tape moves on exactly as it does under the ROM; CasTemp stored; B =
    /// CasTemp - 1; N, Z, V and C from comparing B with CasPartrt ($92); the return addresses the routine's BSRs leave
    /// below the stack pointer written as the ROM leaves them; then the RTS. A, X, Y, U and the other flags stay as
    /// they were, as in the ROM.
    ///
    /// The cycles of the skipped instructions are not spent, which is the point. The tape moves with machine time, so
    /// this class moves the tape on itself by the cycles each skipped instruction takes
    /// (<see cref="CasTape.SkipAhead"/>): the same reads then fall on the same places of the tape as under the ROM.
    /// The routine is only done here when the tape plays (a tape that stands still would never give the level it waits
    /// for) and when IRQ and FIRQ are masked, as every ROM caller has them; otherwise the ROM runs it, since an interrupt
    /// could land between its reads.
    /// </remarks>
    public sealed class DragonCassetteQuickLoader
    {
        // RAM used by CasBitIn (defs/romdefs.asm), as direct page offsets.
        private const byte CasTemp = 0x82;
        private const byte CasPhaseFlag = 0x84;
        private const byte CasPartrt = 0x92;

        // PIA1 data register A; bit 0 is the cassette input.
        private const ushort Pia1DataA = 0xFF20;

        // Offset in a BASIC ROM of the jump table entry "JMP CasBitIn".
        private const int BitInJumpOffset = 0x27;

        // The routine's bytes from E-$1B to E+8, as in the Dragon 32 and both Dragon 64 ROMs. The address is only used
        // when the ROM holds exactly this routine there.
        private static readonly byte[] RoutineBytes =
        {
            0x0C, 0x82, 0xF6, 0xFF, 0x20, 0x56, 0x39,
            0x0F, 0x82, 0x0D, 0x84, 0x26, 0x07, 0x8D, 0x07, 0x8D, 0xEF, 0x24, 0xFC, 0x39,
            0x8D, 0xF9, 0x8D, 0xE8, 0x25, 0xFC, 0x39,
            0x8D, 0xEA, 0xD6, 0x82, 0x5A, 0xD1, 0x92, 0x39,
        };

        private const int RoutineStartBeforeEntry = 0x1B;

        // CPU cycles of the routine's instructions, from the MC6809 data sheet: BSR 7, RTS 5, a short branch 3 taken or
        // not; CLR, TST and INC direct 6, LDB and CMPB direct 4, LDB extended 5, RORB and DECB 2.
        // BSR timer ; CLR <CasTemp ; TST <CasPhaseFlag ; BNE ; BSR to the first wait.
        private const int CyclesBeforeFirstWait = 7 + 6 + 6 + 3 + 7;
        // BSR ReadCasInBit ; INC <CasTemp, up to the LDB $FF20 that reads the input.
        private const int CyclesBeforeRead = 7 + 6;
        // LDB $FF20 ; RORB ; RTS ; BCS or BCC.
        private const int CyclesFromRead = 5 + 2 + 5 + 3;
        // The RTS at the end of a wait, which leads into the next wait or back to CasBitIn.
        private const int CyclesReturn = 5;
        // LDB <CasTemp ; DECB ; CMPB <CasPartrt ; RTS.
        private const int CyclesAfterWaits = 4 + 2 + 4 + 5;

        // MC6809 condition code bits.
        private const byte CcCarry = 0x01;
        private const byte CcOverflow = 0x02;
        private const byte CcZero = 0x04;
        private const byte CcNegative = 0x08;
        private const byte CcIrqMask = 0x10;
        private const byte CcFirqMask = 0x40;

        private readonly CasTape _cassette;
        private readonly MC6809Registers _regs;
        private readonly System.Func<uint, byte> _read;
        private readonly System.Action<uint, byte> _write;

        /// <summary>
        /// Creates the quick loader for one machine.
        /// </summary>
        /// <param name="cassette">
        /// The machine's tape reader.
        /// </param>
        /// <param name="regs">
        /// The MC6809 registers.
        /// </param>
        /// <param name="read">
        /// Reads a byte through the machine's bus, with the side effects a CPU read has.
        /// </param>
        /// <param name="write">
        /// Writes a byte through the machine's bus.
        /// </param>
        public DragonCassetteQuickLoader(CasTape cassette, MC6809Registers regs, System.Func<uint, byte> read, System.Action<uint, byte> write)
        {
            _cassette = cassette;
            _regs = regs;
            _read = read;
            _write = write;
        }

        /// <summary>
        /// Reads the <c>--quick-load=true|false</c> switch, shared by the Dragon 32 and Dragon 64.
        /// </summary>
        /// <param name="args">
        /// The option switches; may be null.
        /// </param>
        /// <param name="current">
        /// The value to keep when the switch is not given.
        /// </param>
        /// <returns>
        /// The quick load setting.
        /// </returns>
        /// <exception cref="System.ArgumentException">
        /// The value is neither true nor false.
        /// </exception>
        public static bool ParseQuickLoad(string[]? args, bool current)
        {
            if (args == null)
            {
                return current;
            }

            const string Prefix = "--quick-load=";
            bool result = current;
            for (int i = 0; i < args.Length; i++)
            {
                string? arg = args[i];
                if (arg == null || !arg.StartsWith(Prefix, System.StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string value = arg.Substring(Prefix.Length).Trim();
                if (string.Equals(value, "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    result = true;
                }
                else if (string.Equals(value, "false", System.StringComparison.OrdinalIgnoreCase))
                {
                    result = false;
                }
                else
                {
                    throw new System.ArgumentException("quick-load must be true or false, not '" + value + "'.", nameof(args));
                }
            }

            return result;
        }

        /// <summary>
        /// Finds CasBitIn in a BASIC ROM through its jump table.
        /// </summary>
        /// <param name="basicRom">
        /// A 16 KB Dragon BASIC ROM image.
        /// </param>
        /// <param name="romBase">
        /// The CPU address the ROM is mapped at ($8000, or $C000 for the Dragon 64's 64K ROM).
        /// </param>
        /// <returns>
        /// The CPU address of CasBitIn, or -1 when the jump table entry or the routine is not the one described above.
        /// </returns>
        public static int BitInAddress(byte[] basicRom, int romBase)
        {
            if (basicRom == null || basicRom.Length < BitInJumpOffset + 3 || basicRom[BitInJumpOffset] != 0x7E)
            {
                return -1;
            }

            int entry = (basicRom[BitInJumpOffset + 1] << 8) | basicRom[BitInJumpOffset + 2];
            int start = entry - RoutineStartBeforeEntry - romBase;
            if (start < 0 || start + RoutineBytes.Length > basicRom.Length)
            {
                return -1;
            }

            for (int i = 0; i < RoutineBytes.Length; i++)
            {
                if (basicRom[start + i] != RoutineBytes[i])
                {
                    return -1;
                }
            }

            return entry;
        }

        /// <summary>
        /// Carries out CasBitIn when the CPU is at its first instruction, and returns to the caller.
        /// </summary>
        /// <returns>
        /// True when done and the CPU now stands after the call; false when nothing was changed and the ROM routine must
        /// run (no tape playing, or interrupts not masked).
        /// </returns>
        public bool TryBitIn()
        {
            if (!_cassette.IsPlaying)
            {
                return false;
            }

            byte cc = _regs.CalculateFlagsToByte();
            if ((cc & (CcIrqMask | CcFirqMask)) != (CcIrqMask | CcFirqMask))
            {
                return false;
            }

            ushort entry = (ushort)_regs.PC;
            ushort s0 = _regs.S;
            uint page = (uint)_regs.DP << 8;

            // BSR timer.
            WriteWord((ushort)(s0 - 2), (ushort)(entry + 2));

            // CLR <CasTemp ; TST <CasPhaseFlag ; BNE.
            _cassette.SkipAhead(CyclesBeforeFirstWait);
            int count = 0;
            bool phase = _read(page | CasPhaseFlag) != 0;
            if (!phase)
            {
                // BSR E-5 (wait for low), then on into E-$0C (wait for high).
                WriteWord((ushort)(s0 - 4), (ushort)(entry - 0x0C));
                WriteWord((ushort)(s0 - 6), (ushort)(entry - 3));
                while (ReadInput(ref count))
                {
                }

                _cassette.SkipAhead(CyclesReturn);
                WriteWord((ushort)(s0 - 4), (ushort)(entry - 0x0A));
                while (!ReadInput(ref count))
                {
                }
            }
            else
            {
                // BSR E-$0C (wait for high), then on into E-5 (wait for low).
                WriteWord((ushort)(s0 - 4), (ushort)(entry - 5));
                WriteWord((ushort)(s0 - 6), (ushort)(entry - 0x0A));
                while (!ReadInput(ref count))
                {
                }

                _cassette.SkipAhead(CyclesReturn);
                WriteWord((ushort)(s0 - 4), (ushort)(entry - 3));
                while (ReadInput(ref count))
                {
                }
            }

            _cassette.SkipAhead(CyclesReturn + CyclesAfterWaits);
            _write(page | CasTemp, (byte)count);

            // LDB <CasTemp ; DECB ; CMPB <CasPartrt.
            byte b = (byte)(count - 1);
            byte limit = _read(page | CasPartrt);
            byte diff = (byte)(b - limit);
            cc = (byte)(cc & ~(CcCarry | CcOverflow | CcZero | CcNegative));
            if ((diff & 0x80) != 0)
            {
                cc |= CcNegative;
            }

            if (diff == 0)
            {
                cc |= CcZero;
            }

            if (((b ^ limit) & (b ^ diff) & 0x80) != 0)
            {
                cc |= CcOverflow;
            }

            if (b < limit)
            {
                cc |= CcCarry;
            }

            _regs.SetFlagsFromByte(cc);
            _regs.B = b;

            // RTS.
            _regs.PC = (ushort)((_read(s0) << 8) | _read((ushort)(s0 + 1)));
            _regs.S = (ushort)(s0 + 2);
            return true;
        }

        /// <summary>
        /// One ReadCasInBit: CasTemp counts one, PIA1 port A is read, and bit 0 is the cassette input.
        /// </summary>
        private bool ReadInput(ref int count)
        {
            count = (count + 1) & 0xFF;
            _cassette.SkipAhead(CyclesBeforeRead);
            bool high = (_read(Pia1DataA) & 1) != 0;
            _cassette.SkipAhead(CyclesFromRead);
            return high;
        }

        /// <summary>
        /// Writes a return address as a BSR pushes it: high byte at the lower address.
        /// </summary>
        private void WriteWord(ushort address, ushort value)
        {
            _write(address, (byte)(value >> 8));
            _write((ushort)(address + 1), (byte)value);
        }
    }
}
