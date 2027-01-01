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
    /// Byte-oriented file-register instruction handlers.
    /// </summary>
    /// <remarks>
    /// These are the PIC16C5x byte-oriented file-register operations. Per the datasheet
    /// their 12-bit encoding is <c>opcode(6) d(1) fffff(5)</c>:
    ///
    /// - <c>f</c> is the 5-bit file-register address (0x00-0x1F) — the operand register in
    ///   the data memory / SFR map.
    /// - <c>d</c> is the destination select: <c>d = 0</c> stores the result in W, <c>d = 1</c>
    ///   stores it back into file register <c>f</c> (this is also why these ops are
    ///   read-modify-write on an I/O port — the whole port is read, altered, and written).
    ///
    /// All of these execute in one instruction cycle (the two skip variants take a second
    /// cycle when the skip is taken, because the skipped instruction is fetched as a NOP).
    ///
    /// Datasheet caution honoured here: when the STATUS register is itself the destination,
    /// the instruction's own affected bits (C/DC/Z) are overwritten by the device's
    /// arithmetic result. This core therefore always stores the result <b>before</b>
    /// computing the status bits, so STATUS-as-destination matches silicon.
    /// </remarks>
    public partial class Pic16C5xInstructionset
    {
        /// <summary>
        /// ADDWF f,d — add W and the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (W) + (f) → destination.
        /// Status affected: C (carry out of bit 7), DC (carry out of bit 3), Z.
        /// Cycles: 1.  Encoding: <c>0001 11df ffff</c>.
        /// </remarks>
        private void OpADDWF()
        {
            byte augend = _cpu.GetRegfile(Addr);
            _regs.State.ALU = (byte)(augend + _regs.State.W);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcAddFlags(augend);
        }

        /// <summary>
        /// ANDWF f,d — bitwise AND of W with the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (W) .AND. (f) → destination.
        /// Status affected: Z.  Cycles: 1.  Encoding: <c>0001 01df ffff</c>.
        /// </remarks>
        private void OpANDWF()
        {
            _regs.State.ALU = (byte)(_cpu.GetRegfile(Addr) & _regs.State.W);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcZeroFlag();
        }

        /// <summary>
        /// CLRW — clear the W register.
        /// </summary>
        /// <remarks>
        /// Operation: 0x00 → W.
        /// Status affected: Z (always set, since the result is zero).
        /// Cycles: 1.  Encoding: <c>0000 0100 0000</c>.
        /// </remarks>
        private void OpCLRW()
        {
            _regs.State.W = 0;
            _regs.State.STATUS |= StatusBits.Z;
        }

        /// <summary>
        /// CLRF f — clear the file register.
        /// </summary>
        /// <remarks>
        /// Operation: 0x00 → (f).
        /// Status affected: Z (always set).  Cycles: 1.  Encoding: <c>0000 011f ffff</c>.
        /// </remarks>
        private void OpCLRF()
        {
            _cpu.StoreRegfile(Addr, 0);
            _regs.State.STATUS |= StatusBits.Z;
        }

        /// <summary>
        /// COMF f,d — complement (ones-complement) the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (f̄) → destination.
        /// Status affected: Z.  Cycles: 1.  Encoding: <c>0010 01df ffff</c>.
        /// </remarks>
        private void OpCOMF()
        {
            _regs.State.ALU = (byte)~_cpu.GetRegfile(Addr);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcZeroFlag();
        }

        /// <summary>
        /// DECF f,d — decrement the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (f) − 1 → destination.
        /// Status affected: Z (set when the result wraps from 0x01 to 0x00).
        /// Cycles: 1.  Encoding: <c>0000 11df ffff</c>.
        /// </remarks>
        private void OpDECF()
        {
            _regs.State.ALU = (byte)(_cpu.GetRegfile(Addr) - 1);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcZeroFlag();
        }

        /// <summary>
        /// DECFSZ f,d — decrement the file register, then skip the next instruction if the result is zero.
        /// </summary>
        /// <remarks>
        /// Operation: (f) − 1 → destination; if the result is 0x00 the next instruction is
        /// discarded (fetched as a NOP) and execution continues at PC+2.
        /// Status affected: none.
        /// Cycles: 1 (2 when the skip is taken).  Encoding: <c>0010 11df ffff</c>.
        /// </remarks>
        private void OpDECFSZ()
        {
            _regs.State.ALU = (byte)(_cpu.GetRegfile(Addr) - 1);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            if (_regs.State.ALU == 0)
            {
                _cpu.SetPc((ushort)(_regs.State.PC + 1)); // skip
                _regs.State.InstCycles++;                 // skipped fetch costs a NOP cycle
            }
        }

        /// <summary>
        /// INCF f,d — increment the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (f) + 1 → destination.
        /// Status affected: Z (set when the result wraps from 0xFF to 0x00).
        /// Cycles: 1.  Encoding: <c>0010 10df ffff</c>.
        /// </remarks>
        private void OpINCF()
        {
            _regs.State.ALU = (byte)(_cpu.GetRegfile(Addr) + 1);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcZeroFlag();
        }

        /// <summary>
        /// INCFSZ f,d — increment the file register, then skip the next instruction if the result is zero.
        /// </summary>
        /// <remarks>
        /// Operation: (f) + 1 → destination; if the result is 0x00 (wrap from 0xFF) the next
        /// instruction is fetched as a NOP and execution continues at PC+2.
        /// Status affected: none.
        /// Cycles: 1 (2 when the skip is taken).  Encoding: <c>0011 11df ffff</c>.
        /// </remarks>
        private void OpINCFSZ()
        {
            _regs.State.ALU = (byte)(_cpu.GetRegfile(Addr) + 1);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            if (_regs.State.ALU == 0)
            {
                _cpu.SetPc((ushort)(_regs.State.PC + 1)); // skip
                _regs.State.InstCycles++;
            }
        }

        /// <summary>
        /// IORWF f,d — bitwise inclusive-OR of W with the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (W) .OR. (f) → destination.
        /// Status affected: Z.  Cycles: 1.  Encoding: <c>0001 00df ffff</c>.
        /// </remarks>
        private void OpIORWF()
        {
            _regs.State.ALU = (byte)(_cpu.GetRegfile(Addr) | _regs.State.W);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcZeroFlag();
        }

        /// <summary>
        /// MOVF f,d — move the file register (to W, or back to itself to test it for zero).
        /// </summary>
        /// <remarks>
        /// Operation: (f) → destination. With <c>d = 1</c> the value is written back to the
        /// same register, which leaves it unchanged but updates Z — the datasheet's idiom for
        /// testing a file register for zero.
        /// Status affected: Z.  Cycles: 1.  Encoding: <c>0010 00df ffff</c>.
        /// </remarks>
        private void OpMOVF()
        {
            _regs.State.ALU = _cpu.GetRegfile(Addr);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcZeroFlag();
        }

        /// <summary>
        /// MOVWF f — move W into the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (W) → (f).
        /// Status affected: none.  Cycles: 1.  Encoding: <c>0000 001f ffff</c>.
        /// </remarks>
        private void OpMOVWF()
        {
            _cpu.StoreRegfile(Addr, _regs.State.W);
        }

        /// <summary>
        /// NOP — no operation.
        /// </summary>
        /// <remarks>
        /// Operation: none.
        /// Status affected: none.  Cycles: 1.  Encoding: <c>0000 0000 0000</c>.
        /// </remarks>
        private void OpNOP()
        {
            // intentionally empty
        }

        /// <summary>
        /// RLF f,d — rotate the file register left one bit through the carry flag.
        /// </summary>
        /// <remarks>
        /// Operation: a 9-bit left rotate through C — old C → bit 0, old bit 7 → new C, the
        /// rest shift left by one. The carry is updated in the last step (after the store) so
        /// that STATUS-as-destination keeps the device-set carry.
        /// Status affected: C.  Cycles: 1.  Encoding: <c>0011 01df ffff</c>.
        /// </remarks>
        private void OpRLF()
        {
            _regs.State.ALU = _cpu.GetRegfile(Addr);
            int carry = (_regs.State.ALU >> 7) & 1; // old bit 7 → new carry
            _regs.State.ALU <<= 1;
            if ((_regs.State.STATUS & StatusBits.C) != 0)
                _regs.State.ALU |= 1; // old carry → new bit 0
            _cpu.StoreResult(Addr, _regs.State.ALU);

            if (carry != 0)
                _regs.State.STATUS |= StatusBits.C;
            else
                _regs.State.STATUS &= ~StatusBits.C;
        }

        /// <summary>
        /// RRF f,d — rotate the file register right one bit through the carry flag.
        /// </summary>
        /// <remarks>
        /// Operation: a 9-bit right rotate through C — old C → bit 7, old bit 0 → new C, the
        /// rest shift right by one. Carry is updated last (see <see cref="OpRLF"/>).
        /// Status affected: C.  Cycles: 1.  Encoding: <c>0011 00df ffff</c>.
        /// </remarks>
        private void OpRRF()
        {
            _regs.State.ALU = _cpu.GetRegfile(Addr);
            int carry = _regs.State.ALU & 1; // old bit 0 → new carry
            _regs.State.ALU >>= 1;
            if ((_regs.State.STATUS & StatusBits.C) != 0)
                _regs.State.ALU |= 0x80; // old carry → new bit 7
            _cpu.StoreResult(Addr, _regs.State.ALU);

            if (carry != 0)
                _regs.State.STATUS |= StatusBits.C;
            else
                _regs.State.STATUS &= ~StatusBits.C;
        }

        /// <summary>
        /// SUBWF f,d — subtract W from the file register (two's-complement).
        /// </summary>
        /// <remarks>
        /// Operation: (f) − (W) → destination, performed as (f) + (W̄) + 1.
        /// Status affected: C, DC, Z. Following the datasheet's borrow convention, C is the
        /// inverted borrow: C = 1 means no borrow (f ≥ W), C = 0 means a borrow occurred;
        /// DC is the same for the low nibble.
        /// Cycles: 1.  Encoding: <c>0000 10df ffff</c>.
        /// </remarks>
        private void OpSUBWF()
        {
            byte minuend = _cpu.GetRegfile(Addr);
            _regs.State.ALU = (byte)(minuend - _regs.State.W);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcSubFlags(minuend);
        }

        /// <summary>
        /// SWAPF f,d — exchange the upper and lower nibbles of the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (f)&lt;3:0&gt; ↔ (f)&lt;7:4&gt; → destination.
        /// Status affected: none.  Cycles: 1.  Encoding: <c>0011 10df ffff</c>.
        /// </remarks>
        private void OpSWAPF()
        {
            byte reg = _cpu.GetRegfile(Addr);
            _regs.State.ALU = (byte)((reg << 4) | (reg >> 4));
            _cpu.StoreResult(Addr, _regs.State.ALU);
        }

        /// <summary>
        /// XORWF f,d — bitwise exclusive-OR of W with the file register.
        /// </summary>
        /// <remarks>
        /// Operation: (W) .XOR. (f) → destination.
        /// Status affected: Z.  Cycles: 1.  Encoding: <c>0001 10df ffff</c>.
        /// </remarks>
        private void OpXORWF()
        {
            _regs.State.ALU = (byte)(_cpu.GetRegfile(Addr) ^ _regs.State.W);
            _cpu.StoreResult(Addr, _regs.State.ALU);
            CalcZeroFlag();
        }
    }
}
