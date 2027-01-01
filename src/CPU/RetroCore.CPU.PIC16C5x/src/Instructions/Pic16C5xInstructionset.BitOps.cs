//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/pic16c5x/pic16c5x.cpp
//   license:BSD-3-Clause, copyright-holders:Tony La Porta
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Bit-oriented file-register instruction handlers (BCF / BSF / BTFSC / BTFSS).
    /// </summary>
    /// <remarks>
    /// Per the datasheet the 12-bit encoding is <c>opcode(4) bbb(3) fffff(5)</c>:
    /// <c>f</c> is the 5-bit file-register address and <c>b</c> selects bit 0-7 of that
    /// register. None of the four affect the STATUS flags.
    ///
    /// BCF and BSF are read-modify-write: the whole register is read, one bit is changed,
    /// and the result is written back. On an I/O port that means the entire port is
    /// re-driven — a detail that matters when several pins of one port are used for
    /// different signals.
    ///
    /// The skip operations (BTFSC / BTFSS) cost a second instruction cycle when the skip is
    /// taken, because the skipped instruction is still fetched (and executed as a NOP).
    /// </remarks>
    public partial class Pic16C5xInstructionset
    {
        /// <summary>
        /// BCF f,b — clear bit b of the file register.
        /// </summary>
        /// <remarks>
        /// Operation: 0 → (f)&lt;b&gt;.
        /// Status affected: none.  Cycles: 1.  Encoding: <c>0100 bbbf ffff</c>.
        /// </remarks>
        private void OpBCF()
        {
            _regs.State.ALU = _cpu.GetRegfile(Addr);
            _regs.State.ALU &= (byte)~(1 << BitPos);
            _cpu.StoreRegfile(Addr, _regs.State.ALU);
        }

        /// <summary>
        /// BSF f,b — set bit b of the file register.
        /// </summary>
        /// <remarks>
        /// Operation: 1 → (f)&lt;b&gt;.
        /// Status affected: none.  Cycles: 1.  Encoding: <c>0101 bbbf ffff</c>.
        /// </remarks>
        private void OpBSF()
        {
            _regs.State.ALU = _cpu.GetRegfile(Addr);
            _regs.State.ALU |= (byte)(1 << BitPos);
            _cpu.StoreRegfile(Addr, _regs.State.ALU);
        }

        /// <summary>
        /// BTFSC f,b — bit test, skip the next instruction if the bit is clear.
        /// </summary>
        /// <remarks>
        /// Operation: if (f)&lt;b&gt; = 0 the next instruction is fetched as a NOP and
        /// execution continues at PC+2; otherwise it runs normally.
        /// Status affected: none.
        /// Cycles: 1 (2 when the skip is taken).  Encoding: <c>0110 bbbf ffff</c>.
        /// </remarks>
        private void OpBTFSC()
        {
            if (((_cpu.GetRegfile(Addr) >> BitPos) & 1) == 0)
            {
                _cpu.SetPc((ushort)(_regs.State.PC + 1));
                _regs.State.InstCycles++; // skipped fetch costs a NOP cycle
            }
        }

        /// <summary>
        /// BTFSS f,b — bit test, skip the next instruction if the bit is set.
        /// </summary>
        /// <remarks>
        /// Operation: if (f)&lt;b&gt; = 1 the next instruction is fetched as a NOP and
        /// execution continues at PC+2; otherwise it runs normally.
        /// Status affected: none.
        /// Cycles: 1 (2 when the skip is taken).  Encoding: <c>0111 bbbf ffff</c>.
        /// </remarks>
        private void OpBTFSS()
        {
            if (((_cpu.GetRegfile(Addr) >> BitPos) & 1) != 0)
            {
                _cpu.SetPc((ushort)(_regs.State.PC + 1));
                _regs.State.InstCycles++;
            }
        }
    }
}
