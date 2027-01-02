//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// ED-prefix extended-instruction handlers. Covers:
    /// <list type="bullet">
    ///   <item><description><b>16-bit load</b>: LD (nn),rp / LD rp,(nn) for BC / DE / SP (HL forms use the unprefixed 0x22 / 0x2A).</description></item>
    ///   <item><description><b>16-bit arithmetic</b>: SBC HL,rp / ADC HL,rp — the only two 16-bit ops that set all flags.</description></item>
    ///   <item><description><b>Accumulator operations</b>: NEG, LD A,I / LD A,R / LD I,A / LD R,A, RRD, RLD.</description></item>
    ///   <item><description><b>Interrupt-mode control</b>: IM 0 / IM 1 / IM 2, RETN, RETI.</description></item>
    ///   <item><description><b>I/O with C</b>: IN r,(C) / OUT (C),r — 8 opcodes each.</description></item>
    ///   <item><description><b>Block transfer</b>: LDI / LDD / LDIR / LDDR.</description></item>
    ///   <item><description><b>Block compare</b>: CPI / CPD / CPIR / CPDR.</description></item>
    ///   <item><description><b>Block I/O</b>: INI / IND / INIR / INDR / OUTI / OUTD / OTIR / OTDR.</description></item>
    /// </list>
    /// Every non-registered ED slot is left null — the decoder treats null as
    /// "2-byte NOP, 8 T-states" per Zilog documented behaviour.
    /// </summary>
    public partial class Z80Instructionset
    {
        /// <summary>Register every ED-prefix handler. Called from <see cref="initializeInstructions"/>.</summary>
        private void RegisterEDPrefix()
        {
            // ── IN r,(C) and OUT (C),r ──
            // Opcode table position (op & 0x38) >> 3 picks the register.
            AddED(0x40, "IN B,(C)",  () => DoIn_r_C(0), cycles: 12);
            AddED(0x48, "IN C,(C)",  () => DoIn_r_C(1), cycles: 12);
            AddED(0x50, "IN D,(C)",  () => DoIn_r_C(2), cycles: 12);
            AddED(0x58, "IN E,(C)",  () => DoIn_r_C(3), cycles: 12);
            AddED(0x60, "IN H,(C)",  () => DoIn_r_C(4), cycles: 12);
            AddED(0x68, "IN L,(C)",  () => DoIn_r_C(5), cycles: 12);
            AddED(0x70, "IN (C)",    () => DoIn_r_C(-1), cycles: 12); // undocumented — set flags only
            AddED(0x78, "IN A,(C)",  () => DoIn_r_C(7), cycles: 12);

            AddED(0x41, "OUT (C),B", () => DoOut_C_r(0), cycles: 12);
            AddED(0x49, "OUT (C),C", () => DoOut_C_r(1), cycles: 12);
            AddED(0x51, "OUT (C),D", () => DoOut_C_r(2), cycles: 12);
            AddED(0x59, "OUT (C),E", () => DoOut_C_r(3), cycles: 12);
            AddED(0x61, "OUT (C),H", () => DoOut_C_r(4), cycles: 12);
            AddED(0x69, "OUT (C),L", () => DoOut_C_r(5), cycles: 12);
            AddED(0x71, "OUT (C),0", () => DoOut_C_zero(), cycles: 12); // undocumented — write 0
            AddED(0x79, "OUT (C),A", () => DoOut_C_r(7), cycles: 12);

            // ── SBC HL,rp / ADC HL,rp ──
            AddED(0x42, "SBC HL,BC", () => DoAdcSbc_HL(BC, isSub: true),  cycles: 15);
            AddED(0x52, "SBC HL,DE", () => DoAdcSbc_HL(DE, isSub: true),  cycles: 15);
            AddED(0x62, "SBC HL,HL", () => DoAdcSbc_HL(HL, isSub: true),  cycles: 15);
            AddED(0x72, "SBC HL,SP", () => DoAdcSbc_HL(_regs.State.SP, isSub: true), cycles: 15);
            AddED(0x4A, "ADC HL,BC", () => DoAdcSbc_HL(BC, isSub: false), cycles: 15);
            AddED(0x5A, "ADC HL,DE", () => DoAdcSbc_HL(DE, isSub: false), cycles: 15);
            AddED(0x6A, "ADC HL,HL", () => DoAdcSbc_HL(HL, isSub: false), cycles: 15);
            AddED(0x7A, "ADC HL,SP", () => DoAdcSbc_HL(_regs.State.SP, isSub: false), cycles: 15);

            // ── LD (nn),rp / LD rp,(nn) — for BC/DE/SP (HL uses unprefixed 0x22/0x2A) ──
            AddED(0x43, "LD (nn),BC", () => _bus.WriteMemory16(_regs.fetched!.OperandData, BC), cycles: 20, operand: Z80OperandKind.Address16);
            AddED(0x53, "LD (nn),DE", () => _bus.WriteMemory16(_regs.fetched!.OperandData, DE), cycles: 20, operand: Z80OperandKind.Address16);
            AddED(0x63, "LD (nn),HL", () => _bus.WriteMemory16(_regs.fetched!.OperandData, HL), cycles: 20, operand: Z80OperandKind.Address16);
            AddED(0x73, "LD (nn),SP", () => _bus.WriteMemory16(_regs.fetched!.OperandData, _regs.State.SP), cycles: 20, operand: Z80OperandKind.Address16);
            AddED(0x4B, "LD BC,(nn)", () => SetBC(_bus.ReadMemory16(_regs.fetched!.OperandData)), cycles: 20, operand: Z80OperandKind.Address16);
            AddED(0x5B, "LD DE,(nn)", () => SetDE(_bus.ReadMemory16(_regs.fetched!.OperandData)), cycles: 20, operand: Z80OperandKind.Address16);
            AddED(0x6B, "LD HL,(nn)", () => SetHL(_bus.ReadMemory16(_regs.fetched!.OperandData)), cycles: 20, operand: Z80OperandKind.Address16);
            AddED(0x7B, "LD SP,(nn)", () => _regs.State.SP = _bus.ReadMemory16(_regs.fetched!.OperandData), cycles: 20, operand: Z80OperandKind.Address16);

            // ── Accumulator ops ──
            AddED(0x44, "NEG", OpNEG, cycles: 8);
            AddED(0x54, "NEG", OpNEG, cycles: 8); // undocumented aliases
            AddED(0x64, "NEG", OpNEG, cycles: 8);
            AddED(0x74, "NEG", OpNEG, cycles: 8);
            AddED(0x4C, "NEG", OpNEG, cycles: 8);
            AddED(0x5C, "NEG", OpNEG, cycles: 8);
            AddED(0x6C, "NEG", OpNEG, cycles: 8);
            AddED(0x7C, "NEG", OpNEG, cycles: 8);

            AddED(0x47, "LD I,A", () => _regs.State.I = _regs.State.A, cycles: 9);
            AddED(0x4F, "LD R,A", () => _regs.State.R = _regs.State.A, cycles: 9);
            AddED(0x57, "LD A,I", OpLD_A_I, cycles: 9);
            AddED(0x5F, "LD A,R", OpLD_A_R, cycles: 9);

            AddED(0x67, "RRD", OpRRD, cycles: 18);
            AddED(0x6F, "RLD", OpRLD, cycles: 18);

            // ── Interrupt-mode control ──
            AddED(0x46, "IM 0", () => _regs.State.InterruptMode = InterruptMode.Mode0, cycles: 8);
            AddED(0x4E, "IM 0", () => _regs.State.InterruptMode = InterruptMode.Mode0, cycles: 8); // undoc alias
            AddED(0x66, "IM 0", () => _regs.State.InterruptMode = InterruptMode.Mode0, cycles: 8); // undoc alias
            AddED(0x56, "IM 1", () => _regs.State.InterruptMode = InterruptMode.Mode1, cycles: 8);
            AddED(0x76, "IM 1", () => _regs.State.InterruptMode = InterruptMode.Mode1, cycles: 8); // undoc alias
            AddED(0x5E, "IM 2", () => _regs.State.InterruptMode = InterruptMode.Mode2, cycles: 8);
            AddED(0x7E, "IM 2", () => _regs.State.InterruptMode = InterruptMode.Mode2, cycles: 8); // undoc alias

            AddED(0x45, "RETN", OpRETN, cycles: 14);
            AddED(0x55, "RETN", OpRETN, cycles: 14); // undoc
            AddED(0x65, "RETN", OpRETN, cycles: 14);
            AddED(0x75, "RETN", OpRETN, cycles: 14);
            AddED(0x4D, "RETI", OpRETI, cycles: 14);
            AddED(0x5D, "RETI", ReturnFromInterrupt, cycles: 14); // undoc; the peripheral chips look for 4D only
            AddED(0x6D, "RETI", ReturnFromInterrupt, cycles: 14);
            AddED(0x7D, "RETI", ReturnFromInterrupt, cycles: 14);

            // ── Block ops: LDI/LDD/LDIR/LDDR, CPI/CPD/CPIR/CPDR ──
            AddED(0xA0, "LDI",  () => DoBlockLd(increment: true,  repeat: false), cycles: 16);
            AddED(0xA8, "LDD",  () => DoBlockLd(increment: false, repeat: false), cycles: 16);
            AddED(0xB0, "LDIR", () => DoBlockLd(increment: true,  repeat: true),  cycles: 16);
            AddED(0xB8, "LDDR", () => DoBlockLd(increment: false, repeat: true),  cycles: 16);
            AddED(0xA1, "CPI",  () => DoBlockCp(increment: true,  repeat: false), cycles: 16);
            AddED(0xA9, "CPD",  () => DoBlockCp(increment: false, repeat: false), cycles: 16);
            AddED(0xB1, "CPIR", () => DoBlockCp(increment: true,  repeat: true),  cycles: 16);
            AddED(0xB9, "CPDR", () => DoBlockCp(increment: false, repeat: true),  cycles: 16);

            // ── Block I/O: INI/IND/INIR/INDR, OUTI/OUTD/OTIR/OTDR ──
            AddED(0xA2, "INI",  () => DoBlockIn(increment: true,  repeat: false), cycles: 16);
            AddED(0xAA, "IND",  () => DoBlockIn(increment: false, repeat: false), cycles: 16);
            AddED(0xB2, "INIR", () => DoBlockIn(increment: true,  repeat: true),  cycles: 16);
            AddED(0xBA, "INDR", () => DoBlockIn(increment: false, repeat: true),  cycles: 16);
            AddED(0xA3, "OUTI", () => DoBlockOut(increment: true,  repeat: false), cycles: 16);
            AddED(0xAB, "OUTD", () => DoBlockOut(increment: false, repeat: false), cycles: 16);
            AddED(0xB3, "OTIR", () => DoBlockOut(increment: true,  repeat: true),  cycles: 16);
            AddED(0xBB, "OTDR", () => DoBlockOut(increment: false, repeat: true),  cycles: 16);
        }

        // ─── IN r,(C) / OUT (C),r ──────────────────────────────────────────
        // Port is always BC. Reading sets S/Z/P/N/H from the value, C preserved.
        private void DoIn_r_C(int regIdx)
        {
            byte v = _bus.ReadIO(BC);
            if (regIdx >= 0) WriteGpr(regIdx, v);

            Z80Flags f = _regs.State.F & Z80Flags.C;
            f |= (Z80Flags)(v & 0x28);
            if ((v & 0x80) != 0) f |= Z80Flags.S;
            if (v == 0)           f |= Z80Flags.Z;
            if (s_parity[v] == 1) f |= Z80Flags.P;
            _regs.State.F = f;
        }

        private void DoOut_C_r(int regIdx)
        {
            byte v = ReadGpr(regIdx);
            _bus.WriteIO(BC, v);
        }

        private void DoOut_C_zero() => _bus.WriteIO(BC, 0x00);

        // ─── SBC HL,rp / ADC HL,rp ─────────────────────────────────────────
        // 16-bit add/sub with carry. Sets all flags including S/Z/V.
        private void DoAdcSbc_HL(ushort rp, bool isSub)
        {
            ushort hl = HL;
            int carry = (_regs.State.F & Z80Flags.C) != 0 ? 1 : 0;
            int result;
            ushort resU;
            Z80Flags f = Z80Flags.None;

            if (isSub)
            {
                result = hl - rp - carry;
                resU = (ushort)result;
                f |= Z80Flags.N;
                if (((hl ^ rp ^ resU) & 0x1000) != 0) f |= Z80Flags.H;
                if (((hl ^ rp) & (hl ^ resU) & 0x8000) != 0) f |= Z80Flags.P;
                if (result < 0) f |= Z80Flags.C;
            }
            else
            {
                result = hl + rp + carry;
                resU = (ushort)result;
                if (((hl ^ rp ^ resU) & 0x1000) != 0) f |= Z80Flags.H;
                if (((hl ^ ~rp) & (hl ^ resU) & 0x8000) != 0) f |= Z80Flags.P;
                if (result > 0xFFFF) f |= Z80Flags.C;
            }

            if ((resU & 0x8000) != 0) f |= Z80Flags.S;
            if (resU == 0)             f |= Z80Flags.Z;
            f |= (Z80Flags)((resU >> 8) & 0x28);

            SetHL(resU);
            _regs.State.F = f;
        }

        // ─── NEG ───────────────────────────────────────────────────────────
        // A = 0 - A. Full flag set, N=1, C = 0 iff A was 0, V = 1 iff A was 0x80.
        private void OpNEG()
        {
            byte a = _regs.State.A;
            byte result = (byte)(0 - a);
            Z80Flags f = Z80Flags.N;
            if ((result & 0x80) != 0) f |= Z80Flags.S;
            if (result == 0)          f |= Z80Flags.Z;
            if ((a & 0x0F) != 0)      f |= Z80Flags.H;
            if (a == 0x80)            f |= Z80Flags.P;
            if (a != 0x00)            f |= Z80Flags.C;
            f |= (Z80Flags)(result & 0x28);
            _regs.State.A = result;
            _regs.State.F = f;
        }

        // ─── LD A,I / LD A,R — copy I or R into A, flags from value + IFF2 into P ─
        private void OpLD_A_I() => DoLd_A_IR(_regs.State.I);
        private void OpLD_A_R() => DoLd_A_IR(_regs.State.R);

        private void DoLd_A_IR(byte v)
        {
            _regs.State.A = v;
            Z80Flags f = _regs.State.F & Z80Flags.C;
            if ((v & 0x80) != 0)          f |= Z80Flags.S;
            if (v == 0)                    f |= Z80Flags.Z;
            if (_regs.State.IFF2)          f |= Z80Flags.P;  // P/V mirrors IFF2
            f |= (Z80Flags)(v & 0x28);
            _regs.State.F = f;
        }

        // ─── RRD / RLD — BCD rotate through A + (HL) ───────────────────────
        private void OpRRD()
        {
            byte memVal = _bus.ReadMemory(HL);
            Idle(HL, 4);   // as RLD
            byte aLow = (byte)(_regs.State.A & 0x0F);
            byte newA = (byte)((_regs.State.A & 0xF0) | (memVal & 0x0F));
            byte newMem = (byte)((aLow << 4) | (memVal >> 4));
            _bus.WriteMemory(HL, newMem);
            _regs.State.A = newA;
            SetFlags_SZ53P_PreserveC(newA);
        }

        private void OpRLD()
        {
            // 18 (4, 4, 3, 4, 3) (Zilog p. 238); Sinclair Wiki, "Contended memory": hl:3, hl:1 x 4, hl(write):3.
            byte memVal = _bus.ReadMemory(HL);
            Idle(HL, 4);
            byte aLow = (byte)(_regs.State.A & 0x0F);
            byte newA = (byte)((_regs.State.A & 0xF0) | (memVal >> 4));
            byte newMem = (byte)((memVal << 4) | aLow);
            _bus.WriteMemory(HL, newMem);
            _regs.State.A = newA;
            SetFlags_SZ53P_PreserveC(newA);
        }

        private void SetFlags_SZ53P_PreserveC(byte v)
        {
            Z80Flags f = _regs.State.F & Z80Flags.C;
            if ((v & 0x80) != 0)          f |= Z80Flags.S;
            if (v == 0)                    f |= Z80Flags.Z;
            if (s_parity[v] == 1)          f |= Z80Flags.P;
            f |= (Z80Flags)(v & 0x28);
            _regs.State.F = f;
        }

        // ─── RETN / RETI — pop PC, RETN also restores IFF1 from IFF2 ───────
        private void OpRETN()
        {
            _regs.State.PC = PopWord();
            _regs.State.IFF1 = _regs.State.IFF2;
            _cpu.CallStack?.OnReturn(_regs.State.PC);
        }

        private void OpRETI()
        {
            ReturnFromInterrupt();
            _cpu.TellReturnFromInterrupt();
        }

        private void ReturnFromInterrupt()
        {
            _regs.State.PC = PopWord();
            _cpu.CallStack?.OnReturn(_regs.State.PC);
        }

        // ─── Block transfer — LDI / LDD / LDIR / LDDR ──────────────────────
        // BC = counter, DE = dst, HL = src. Increment (LDI/LDIR) or
        // decrement (LDD/LDDR) both pointers by 1. Flags: H=N=0, P/V = BC != 0.
        private void DoBlockLd(bool increment, bool repeat)
        {
            // 16 (4, 4, 3, 5), and 5 more for a repeat (Zilog p. 130, 132). Sinclair Wiki, "Contended memory":
            // hl:3, de:3, de:1 x 2, [de:1 x 5], with the values the registers had at the start.
            ushort target = DE;
            byte v = _bus.ReadMemory(HL);
            _bus.WriteMemory(target, v);
            Idle(target, 2);

            ushort hl = HL;
            ushort de = DE;
            ushort bc = BC;
            if (increment) { hl++; de++; } else { hl--; de--; }
            bc--;
            SetHL(hl);
            SetDE(de);
            SetBC(bc);

            Z80Flags f = _regs.State.F & (Z80Flags.S | Z80Flags.Z | Z80Flags.C);
            if (bc != 0) f |= Z80Flags.P;
            // X/U bits from (A + transferred byte) per docs.
            byte n = (byte)(_regs.State.A + v);
            if ((n & 0x08) != 0) f |= Z80Flags.X;
            if ((n & 0x02) != 0) f |= Z80Flags.U;   // bit 5
            _regs.State.F = f;

            if (repeat && bc != 0)
            {
                // Re-execute: rewind PC to the 2-byte instruction and spend
                // 21 T-states instead of 16.
                Idle(target, 5);
                _regs.State.PC = (ushort)(_regs.State.PC - 2);
                _regs.State.Cycles = 21;
            }
        }

        // ─── Block compare — CPI / CPD / CPIR / CPDR ───────────────────────
        // BC = counter, HL = pointer. Compare A with (HL), adjust HL, decrement BC.
        // Z set if A==(HL). Repeat forms loop until Z or BC==0.
        private void DoBlockCp(bool increment, bool repeat)
        {
            // 16 (4, 4, 3, 5), and 5 more for a repeat (Zilog p. 138, 139). Sinclair Wiki, "Contended memory":
            // hl:3, hl:1 x 5, [hl:1 x 5], with the value HL had at the start.
            ushort source = HL;
            byte v = _bus.ReadMemory(source);
            Idle(source, 5);
            byte result = (byte)(_regs.State.A - v);
            ushort hl = HL;
            if (increment) hl++; else hl--;
            ushort bc = (ushort)(BC - 1);
            SetHL(hl);
            SetBC(bc);

            Z80Flags f = Z80Flags.N | (_regs.State.F & Z80Flags.C);
            if ((result & 0x80) != 0) f |= Z80Flags.S;
            if (result == 0)           f |= Z80Flags.Z;
            if (((_regs.State.A ^ v ^ result) & 0x10) != 0) f |= Z80Flags.H;
            if (bc != 0) f |= Z80Flags.P;
            byte n = (byte)(result - ((f & Z80Flags.H) != 0 ? 1 : 0));
            if ((n & 0x08) != 0) f |= Z80Flags.X;
            if ((n & 0x02) != 0) f |= Z80Flags.U;
            _regs.State.F = f;

            if (repeat && bc != 0 && result != 0)
            {
                Idle(source, 5);
                _regs.State.PC = (ushort)(_regs.State.PC - 2);
                _regs.State.Cycles = 21;
            }
        }

        // ─── Block I/O — INI / IND / INIR / INDR / OUTI / OUTD / OTIR / OTDR ─
        // HL = memory pointer, B = counter (NOT BC), C = port low byte.
        private void DoBlockIn(bool increment, bool repeat)
        {
            // 16 (4, 5, 3, 4), and 5 more for a repeat (Zilog p. 298, 304). Sinclair Wiki, "Contended memory":
            // ir:1, I/O, hl:3, [hl:1 x 5], with the value HL had at the start. The port is read first and its byte
            // then written (Zilog p. 298, "Description"), although the line of T-states names the cycle of 3 first.
            ushort target = HL;
            byte v = _bus.ReadIO(BC);
            _bus.WriteMemory(target, v);

            ushort hl = HL;
            if (increment) hl++; else hl--;
            _regs.State.B--;
            SetHL(hl);

            Z80Flags f = Z80Flags.N;
            if (_regs.State.B == 0) f |= Z80Flags.Z;
            if ((_regs.State.B & 0x80) != 0) f |= Z80Flags.S;
            f |= (Z80Flags)(_regs.State.B & 0x28);
            _regs.State.F = f;

            if (repeat && _regs.State.B != 0)
            {
                Idle(target, 5);
                _regs.State.PC = (ushort)(_regs.State.PC - 2);
                _regs.State.Cycles = 21;
            }
        }

        private void DoBlockOut(bool increment, bool repeat)
        {
            // 16 (4, 5, 3, 4), and 5 more for a repeat (Zilog p. 309, 311). Sinclair Wiki, "Contended memory":
            // ir:1, hl:3, I/O, [bc:1 x 5], with the value BC had at the start.
            ushort bcAtStart = BC;
            byte v = _bus.ReadMemory(HL);
            _regs.State.B--;            // Z80 quirk: B is decremented BEFORE the port address is formed.
            _bus.WriteIO(BC, v);

            ushort hl = HL;
            if (increment) hl++; else hl--;
            SetHL(hl);

            Z80Flags f = Z80Flags.N;
            if (_regs.State.B == 0) f |= Z80Flags.Z;
            if ((_regs.State.B & 0x80) != 0) f |= Z80Flags.S;
            f |= (Z80Flags)(_regs.State.B & 0x28);
            _regs.State.F = f;

            if (repeat && _regs.State.B != 0)
            {
                Idle(bcAtStart, 5);
                _regs.State.PC = (ushort)(_regs.State.PC - 2);
                _regs.State.Cycles = 21;
            }
        }
    }
}
