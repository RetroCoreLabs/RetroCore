//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// MOS 6502 / WDC 65C02 <b>instruction pipeline</b> — ported verbatim (shape-wise)
    /// from the legacy <c>Emulated.HW\MOS\CPU\MOS6502\Instructions.cs</c>
    /// <c>CalculateAbsoluteAddress / fetch / store</c> routines plus the
    /// <c>Push / Pop</c> stack helpers. Keeping the legacy shape means every ported
    /// instruction handler reads from and writes to the same <c>regs.AddressAbsolute</c>
    /// / <c>regs.FetchedValue</c> / <c>regs.StoredValue</c> scratch surface it used in
    /// the legacy code, so handler bodies can be moved across with zero algorithmic
    /// change.
    /// </summary>
    public partial class MOS6502Instructionset
    {
        // ── Addressing-mode resolution ────────────────────────────────────────

        /// <summary>
        ///  Calculate the absolute address in memory where we are reading/writing
        ///  depending on addressing mode. Reference: http://www.obelisk.me.uk/6502/addressing.html
        ///  Store the calculated value into the Regs object.
        ///
        ///  Ported from legacy <c>Emulated.HW\MOS\CPU\MOS6502\Instructions.cs
        ///  CalculateAbsoluteAddress</c> — logic preserved verbatim (including the
        ///  JMP-indirect page-boundary hardware bug on NMOS, the zero-page wraparound
        ///  on ZeroPageX / ZeroPageY, and the IndirectY pointer-read zero-page wrap).
        ///  Page-crossing on AbsoluteX / AbsoluteY / IndirectY bumps <c>regs.Cycles</c>
        ///  by 1 inline, matching silicon. CMOS adds the ZeroPageIndirect and
        ///  AbsoluteIndirectX modes.
        /// </summary>
        /// <param name="addressingMode">Addressing mode selected from the fetched instruction.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void CalculateAbsoluteAddress(AddressingMode addressingMode)
        {
            _regs.AddressAbsolute = 0;
            ushort memoryPointer;
            ushort startpage;

            switch (addressingMode)
            {
                case AddressingMode.Implicit:
                    _regs.FetchedValue = 0;
                    return; // OpCode doesn't need memory access.

                case AddressingMode.Immediate:
                    _regs.AddressAbsolute = (ushort)_regs.State.PC;
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);
                    return;

                case AddressingMode.Accumulator:
                    _regs.FetchedValue = _regs.State.A;   // Value comes from register A.
                    return;

                case AddressingMode.ZeroPage:
                    _regs.AddressAbsolute = _bus.ReadMemory(_regs.State.PC);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);
                    return;

                case AddressingMode.ZeroPageX:
                    _regs.AddressAbsolute = (ushort)(_bus.ReadMemory(_regs.State.PC) + _regs.State.X);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);
                    _regs.AddressAbsolute &= 0x00FF;   // zero-page wraparound
                    return;

                case AddressingMode.ZeroPageY:
                    _regs.AddressAbsolute = (ushort)(_bus.ReadMemory(_regs.State.PC) + _regs.State.Y);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);
                    _regs.AddressAbsolute &= 0x00FF;   // zero-page wraparound
                    return;

                case AddressingMode.Absolute:
                    _regs.AddressAbsolute = _bus.ReadMemory16(_regs.State.PC);
                    _regs.State.PC = (ushort)((_regs.State.PC + 2) & 0xFFFF);
                    break;

                case AddressingMode.AbsoluteX:
                    _regs.AddressAbsolute = _bus.ReadMemory16(_regs.State.PC);
                    startpage = (ushort)(_regs.AddressAbsolute & 0xFF00);
                    _regs.AddressAbsolute = (ushort)(_regs.AddressAbsolute + _regs.State.X);

                    // The +1 page-cross penalty applies to pure READS only. Stores and
                    // RMW always spend the fixup cycle, so their tabled cycle count is
                    // already the fixed value — adding the penalty would over-count.
                    // The 65C02 has two exceptions (TakesAbsoluteXPageCrossCycle).
                    if (startpage != (_regs.AddressAbsolute & 0xFF00) && TakesAbsoluteXPageCrossCycle())
                    {
                        _regs.State.Cycles++;   // Page-crossing read penalty.
                    }

                    _regs.State.PC = (ushort)((_regs.State.PC + 2) & 0xFFFF);
                    break;

                case AddressingMode.AbsoluteY:
                    _regs.AddressAbsolute = _bus.ReadMemory16(_regs.State.PC);
                    startpage = (ushort)(_regs.AddressAbsolute & 0xFF00);
                    _regs.AddressAbsolute = (ushort)(_regs.AddressAbsolute + _regs.State.Y);
                    if (startpage != (_regs.AddressAbsolute & 0xFF00) && !WritesCurrentOperand())
                    {
                        _regs.State.Cycles++;   // Page-crossing read penalty (reads only).
                    }

                    _regs.State.PC = (ushort)((_regs.State.PC + 2) & 0xFFFF);
                    break;

                case AddressingMode.Indirect:
                    byte ptr_lo = _bus.ReadMemory(_regs.State.PC);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);
                    byte ptr_hi = _bus.ReadMemory(_regs.State.PC);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);

                    memoryPointer = (ushort)((ptr_hi << 8) | ptr_lo);

                    if (_cpuLevel == CpuLevel6502.NMOS && ptr_lo == 0xFF)
                    {
                        // NMOS page-boundary hardware bug — high byte of the target is
                        // fetched from the same page as the low byte (wraps to $xx00).
                        // CMOS 65C02 fixes this at the cost of one extra cycle.
                        ptr_lo = _data.ReadMemory(memoryPointer);
                        ptr_hi = _data.ReadMemory((ushort)(memoryPointer & 0xFF00));
                        _regs.AddressAbsolute = (ushort)((ptr_hi << 8) | ptr_lo);
                    }
                    else
                    {
                        _regs.AddressAbsolute = _data.ReadMemory16(memoryPointer);
                    }
                    break;

                case AddressingMode.IndirectX:
                    byte ZeroPageLoAddress = (byte)((_bus.ReadMemory(_regs.State.PC) + _regs.State.X) & 0xFF);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);
                    byte ZeroPageHiAddress = (byte)((ZeroPageLoAddress + 1) & 0xFF);
                    _regs.AddressAbsolute = (ushort)(_data.ReadMemory(ZeroPageLoAddress) | (_data.ReadMemory(ZeroPageHiAddress) << 8));
                    break;

                case AddressingMode.IndirectY:
                    byte ZeroPageAddress = _bus.ReadMemory(_regs.State.PC);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);

                    // Zero-page wrap when reading the 16-bit pointer. Reading from $FF
                    // should fetch low byte from $FF and high byte from $00 (matches
                    // NMOS silicon; CMOS behaves the same for IndirectY).
                    byte zpHiAddr = (byte)((ZeroPageAddress + 1) & 0xFF);
                    ushort tmpAddress = (ushort)(_data.ReadMemory(ZeroPageAddress) | (_data.ReadMemory(zpHiAddr) << 8));
                    _regs.AddressAbsolute = (ushort)(tmpAddress + _regs.State.Y);

                    // Reads only — STA / SHA ($nn),Y are fixed-length (no penalty).
                    if ((_regs.AddressAbsolute & 0xFF00) != (tmpAddress & 0xFF00) && !WritesCurrentOperand())
                    {
                        _regs.State.Cycles++;   // Page-crossing read penalty.
                    }
                    break;

                case AddressingMode.Relative:
                    _regs.AddressRelative = _bus.ReadMemory(_regs.State.PC);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);

                    // Relative addressing uses a signed 8-bit offset (-128..+127) — sign
                    // extend into the high byte so the branch target arithmetic in the
                    // Bxx handlers can treat it as a 16-bit offset.
                    if ((_regs.AddressRelative & 0x80) != 0)
                    {
                        _regs.AddressRelative = (ushort)(_regs.AddressRelative | 0xFF00);
                    }
                    break;

                case AddressingMode.ZeroPageIndirect:
                    // CMOS 65C02 only — ($nn). Zero-page pointer holds a 16-bit address,
                    // no index register added. Uses zero-page wrap for the pointer read.
                    byte zpi = _bus.ReadMemory(_regs.State.PC);
                    _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);
                    byte zpiHi = (byte)((zpi + 1) & 0xFF);
                    _regs.AddressAbsolute = (ushort)(_data.ReadMemory(zpi) | (_data.ReadMemory(zpiHi) << 8));
                    break;

                case AddressingMode.AbsoluteIndirectX:
                    // CMOS 65C02 only — ($nnnn,X). Target read from 16-bit pointer at
                    // operand + X. Used by JMP ($nnnn,X).
                    ushort baseAddr = _bus.ReadMemory16(_regs.State.PC);
                    _regs.State.PC = (ushort)((_regs.State.PC + 2) & 0xFFFF);
                    ushort indirectPtr = (ushort)(baseAddr + _regs.State.X);
                    _regs.AddressAbsolute = _data.ReadMemory16(indirectPtr);
                    break;
            }

            // Default StoredValue to FetchedValue so the debugger's "stored" column shows
            // something consistent when an instruction does not call store().
            _regs.StoredValue = _regs.FetchedValue;
        }

        // True when the instruction currently executing writes its memory operand
        // (store or RMW) — such opcodes do not pay the indexed page-cross penalty.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool WritesCurrentOperand()
        {
            MOS6502Instruction? cur = (MOS6502Instruction?)_regs.CurrentInstruction;
            return cur != null && cur.WritesMemoryOperand;
        }

        // Whether an AbsoluteX instruction spends one more cycle when its address crosses a page.
        // On the NMOS 6502 every read does and nothing that writes does. The 65C02 differs in two
        // places, measured against every SingleStepTests/65x02 wdc65c02 vector (2026-11-01):
        //  - ASL / ROL / LSR / ROR abs,X take 6 cycles, 7 on a page cross (INC / DEC abs,X stay 7);
        //  - the abs,X NOPs $5C / $DC / $FC take 4 cycles whether they cross or not.
        private bool TakesAbsoluteXPageCrossCycle()
        {
            MOS6502Instruction? cur = (MOS6502Instruction?)_regs.CurrentInstruction;
            if (cur == null)
            {
                // No instruction decoded (an addressing mode run on its own): treat it as a read.
                return true;
            }
            if (_cpuLevel == CpuLevel6502.CMOS_65C02)
            {
                switch (cur.OpCode)
                {
                    case 0x1E:
                    case 0x3E:
                    case 0x5E:
                    case 0x7E:
                        return true;
                    case 0x5C:
                    case 0xDC:
                    case 0xFC:
                        return false;
                }
            }
            return !cur.WritesMemoryOperand;
        }

        // ── Operand fetch ─────────────────────────────────────────────────────

        /// <summary>
        /// Fetch data from memory at <c>regs.AddressAbsolute</c> into
        /// <c>regs.FetchedValue</c>. Used by every opcode that operates on a memory
        /// byte. Ported from legacy <c>Instructions.cs fetch()</c>, including the
        /// deliberate AbsoluteX / AbsoluteY double-read that triggers the C64's VIC-II
        /// <c>$D019</c> ACK side-effect when the pre-index address lands on an IO
        /// register.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte fetch()
        {
            MOS6502Instruction? current = (MOS6502Instruction?)_regs.CurrentInstruction;
            if (current == null) return 0;

            switch (current.AddressingMode)
            {
                case AddressingMode.Implicit:
                    break;

                case AddressingMode.Accumulator:
                    _regs.FetchedValue = _regs.State.A;
                    break;

                case AddressingMode.Relative:
                    break;   // Branch instructions don't fetch an operand.

                case AddressingMode.Immediate:
                    _regs.FetchedValue = _bus.ReadMemory(_regs.AddressAbsolute);   // a byte of the instruction, not data
                    break;

                case AddressingMode.AbsoluteX:
                {
                    // 6502 indexed-read bus timing. The silicon forms the effective
                    // address by adding the index to the LOW byte first; only when
                    // that addition carries into the high byte (a page cross) does it
                    // perform ONE extra "dummy" read — from the NOT-yet-fixed-up
                    // address (base high byte : indexed low byte) — before re-reading
                    // the corrected address. With NO page cross there is exactly one
                    // read, at the effective address.
                    //
                    // This dummy read is observable only on I/O pages where a read has
                    // side effects: e.g. the C64 VIC-II $D019 interrupt-ACK path
                    // ($D080,X with X=$99 → dummy read of $D019), or the Apple II
                    // Language-Card soft switches at $C08x. The OLD code read the BASE
                    // address (effective − index) UNCONDITIONALLY, which spuriously
                    // hit $C08C during the Disk II boot ROM's `LDA $C08C,X` (X=slot*16)
                    // and banked the Monitor ROM out from under DOS — fixed here by
                    // honouring the real page-cross rule and dummy address.
                    ushort effX = _regs.AddressAbsolute;
                    ushort baseX = (ushort)(effX - _regs.State.X);
                    // A read-modify-write (INC/ASL/… $nnnn,X) and a store ALWAYS perform the
                    // un-fixed-up dummy read (they are fixed-length instructions); a pure
                    // read only does so on a page cross. A store reads nothing else
                    // (MCS6500 Hardware Manual, appendix A).
                    if (current.WritesMemoryOperand || (baseX & 0xFF00) != (effX & 0xFF00))
                    {
                        uint unfixedX = (ushort)((baseX & 0xFF00) | (effX & 0x00FF));
                        _cpu.ReportAccess(OperandClocksLeft(current) + 1, unfixedX, isWrite: false);
                        _bus.ReadMemory(unfixedX);
                    }
                    if (current.ReadsMemoryOperand) _regs.FetchedValue = ReadOperand(current, effX);
                    break;
                }

                case AddressingMode.AbsoluteY:
                {
                    // Same page-cross dummy-read rule as AbsoluteX (see the detailed
                    // note above) — only the index register differs.
                    ushort effY = _regs.AddressAbsolute;
                    ushort baseY = (ushort)(effY - _regs.State.Y);
                    // Same rule for RMW and stores as AbsoluteX (the illegal RMW
                    // family SLO/RLA/SRE/RRA/DCP/ISC has $nnnn,Y forms).
                    if (current.WritesMemoryOperand || (baseY & 0xFF00) != (effY & 0xFF00))
                    {
                        uint unfixedY = (ushort)((baseY & 0xFF00) | (effY & 0x00FF));
                        _cpu.ReportAccess(OperandClocksLeft(current) + 1, unfixedY, isWrite: false);
                        _bus.ReadMemory(unfixedY);
                    }
                    if (current.ReadsMemoryOperand) _regs.FetchedValue = ReadOperand(current, effY);
                    break;
                }

                default:
                    // A PURE STORE (STA/STX/STY + the store-only undocumented ops) in a NON-INDEXED
                    // addressing mode does NOT read its target on real 6502 silicon — only loads and
                    // read-modify-write ops do. The phantom read is invisible on RAM but has side effects
                    // on read-sensitive I/O: reading the C128 VDC data register ($D601) auto-increments
                    // the VDC update address, so a phantom read on `STA $D601` made the KERNAL font copy
                    // land each glyph byte one address high (write→auto-inc after read→auto-inc), giving
                    // the 00 XX 00 XX corrupted 80-column character set that rendered as noise. Indexed
                    // stores keep their genuine dummy read in the AbsoluteX / AbsoluteY branches above.
                    // JMP and JSR do not read the place they go to either: its bytes are fetched as code.
                    if (current.ReadsMemoryOperand)
                    {
                        _regs.FetchedValue = ReadOperand(current, _regs.AddressAbsolute);
                    }
                    break;
            }

            return _regs.FetchedValue;
        }

        // The operand is read or written in the last clock of an instruction. One that changes it reads it
        // two clocks earlier, then writes the old byte back, then the new one (MCS6500 Hardware Manual,
        // appendix A).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int OperandClocksLeft(MOS6502Instruction current) => current.IsReadModifyWrite ? 3 : 1;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ReadOperand(MOS6502Instruction current, uint address)
        {
            _cpu.ReportAccess(OperandClocksLeft(current), address, isWrite: false);
            return _data.ReadMemory(address);
        }

        // ── Operand store ─────────────────────────────────────────────────────

        // An instruction that changes a byte of memory first writes the byte it read back, then the new one.
        // Only a chip register can tell. A shift of the accumulator writes nothing.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void WriteBack()
        {
            if (((MOS6502Instruction)_regs.CurrentInstruction!).AddressingMode == AddressingMode.Accumulator) return;
            _cpu.ReportAccess(2, _regs.AddressAbsolute, isWrite: true);
            _cpu.WriteBackOldValue(_regs.AddressAbsolute, _regs.FetchedValue);
        }

        /// <summary>
        /// Store <paramref name="value"/> to the effective-address target picked by the
        /// current instruction's addressing mode. Ported from legacy <c>Instructions.cs
        /// store()</c>.
        /// </summary>
        /// <param name="value">Byte to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void store(byte value)
        {
            _regs.StoredValue = 0x00;

            MOS6502Instruction? current = (MOS6502Instruction?)_regs.CurrentInstruction;
            if (current == null) return;

            switch (current.AddressingMode)
            {
                case AddressingMode.Implicit:
                case AddressingMode.Relative:
                    break;   // No target — Implicit has nowhere to write, branches mutate PC directly.

                case AddressingMode.Immediate:
                case AddressingMode.Accumulator:
                    // Immediate store only happens for the undocumented NMOS opcodes
                    // (ANC, ALR, ARR, ANE, LXA, SBX). Accumulator mode writes back to A.
                    _regs.State.A = value;
                    break;

                default:
                    _cpu.ReportAccess(1, _regs.AddressAbsolute, isWrite: true);
                    _cpu.WriteBus(_regs.AddressAbsolute, value);
                    _regs.StoredValue = value;
                    break;
            }
        }

        // ── Stack helpers ─────────────────────────────────────────────────────

        /// <summary>
        /// Push <paramref name="value"/> onto the 6502 stack. Stack lives at
        /// <c>$0100 | SP</c>; SP decrements after the write.
        /// </summary>
        /// <param name="value">Byte to push.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Push(byte value)
        {
            _cpu.WriteBus((ushort)(0x0100 | _regs.State.SP), value);
            _regs.State.SP = (byte)((_regs.State.SP - 1) & 0xFF);
        }

        /// <summary>
        /// Pop one byte off the 6502 stack. SP increments before the read so the
        /// effective address is <c>$0100 | (SP + 1)</c>.
        /// </summary>
        /// <returns>Popped byte.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte Pop()
        {
            _regs.State.SP = (byte)((_regs.State.SP + 1) & 0xFF);
            return _cpu.ReadData((ushort)(0x0100 | _regs.State.SP));
        }

        /// <summary>Push a 16-bit word — high byte first so a following <see cref="Pop16"/> returns the original value.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Push16(ushort value)
        {
            Push((byte)((value >> 8) & 0xFF));
            Push((byte)(value & 0xFF));
        }

        /// <summary>Pop a 16-bit word — low byte first (matches the order pushed by <see cref="Push16"/>).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ushort Pop16()
        {
            byte lo = Pop();
            byte hi = Pop();
            return (ushort)((hi << 8) | lo);
        }
    }
}
