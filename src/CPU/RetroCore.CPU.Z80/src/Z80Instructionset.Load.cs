//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Main-table Z80 handlers for the load, transfer, exchange, stack and simple control groups.
    /// </summary>
    /// <remarks>
    /// None of these computes flags. The arithmetic, logic and rotate handlers, with their N, P/V, X and U flags, are
    /// in other files of this class.
    /// </remarks>
    public partial class Z80Instructionset
    {
        /// <summary>
        /// Registers every handler that computes no flags into the <see cref="RootTable"/>. Called from
        /// <see cref="InitializeInstructions"/>.
        /// </summary>
        /// <remarks>
        /// Grouped by instruction family inside the body, so each group can be matched to the Zilog programmer's
        /// manual.
        /// </remarks>
        private void RegisterLoadAndSimpleControl()
        {
            // ── Control / system ───────────────────────────────────────────
            AddRoot(0x00, "NOP",       OpNOP,  cycles: 4);
            AddRoot(0x76, "HALT",      OpHALT, cycles: 4);
            AddRoot(0xF3, "DI",        OpDI,   cycles: 4);
            AddRoot(0xFB, "EI",        OpEI,   cycles: 4);

            // ── Z80-specific exchange ──────────────────────────────────────
            AddRoot(0x08, "EX AF,AF'", OpEX_AF_AFalt, cycles: 4);
            AddRoot(0xD9, "EXX",       OpEXX,         cycles: 4);
            AddRoot(0xEB, "EX DE,HL",  OpEX_DE_HL,    cycles: 4);
            AddRoot(0xE3, "EX (SP),HL",OpEX_SP_HL,    cycles: 19);

            // ── 16-bit immediate loads — LD rp,nn ──────────────────────────
            AddRoot(0x01, "LD BC,nn",  OpLD_BC_nn, cycles: 10, operand: Z80OperandKind.Immediate16);
            AddRoot(0x11, "LD DE,nn",  OpLD_DE_nn, cycles: 10, operand: Z80OperandKind.Immediate16);
            AddRoot(0x21, "LD HL,nn",  OpLD_HL_nn, cycles: 10, operand: Z80OperandKind.Immediate16);
            AddRoot(0x31, "LD SP,nn",  OpLD_SP_nn, cycles: 10, operand: Z80OperandKind.Immediate16);

            // ── Indirect 8-bit loads via BC / DE ───────────────────────────
            AddRoot(0x02, "LD (BC),A", OpLD_aBC_A, cycles: 7);
            AddRoot(0x12, "LD (DE),A", OpLD_aDE_A, cycles: 7);
            AddRoot(0x0A, "LD A,(BC)", OpLD_A_aBC, cycles: 7);
            AddRoot(0x1A, "LD A,(DE)", OpLD_A_aDE, cycles: 7);

            // ── Direct-address loads — LD (nn),A / LD A,(nn) / LD (nn),HL / LD HL,(nn) ──
            AddRoot(0x22, "LD (nn),HL", OpLD_ann_HL, cycles: 16, operand: Z80OperandKind.Address16);
            AddRoot(0x2A, "LD HL,(nn)", OpLD_HL_ann, cycles: 16, operand: Z80OperandKind.Address16);
            AddRoot(0x32, "LD (nn),A",  OpLD_ann_A,  cycles: 13, operand: Z80OperandKind.Address16);
            AddRoot(0x3A, "LD A,(nn)",  OpLD_A_ann,  cycles: 13, operand: Z80OperandKind.Address16);

            // ── LD SP,HL (copy HL into SP) ─────────────────────────────────
            AddRoot(0xF9, "LD SP,HL",  OpLD_SP_HL, cycles: 6);

            // ── 8-bit immediate loads — LD r,n ─────────────────────────────
            AddRoot(0x06, "LD B,n", OpLD_B_n, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0x0E, "LD C,n", OpLD_C_n, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0x16, "LD D,n", OpLD_D_n, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0x1E, "LD E,n", OpLD_E_n, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0x26, "LD H,n", OpLD_H_n, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0x2E, "LD L,n", OpLD_L_n, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0x36, "LD (HL),n", OpLD_aHL_n, cycles: 10, operand: Z80OperandKind.Immediate8);
            AddRoot(0x3E, "LD A,n", OpLD_A_n, cycles: 7, operand: Z80OperandKind.Immediate8);

            // ── 8-bit register-to-register — LD r,r' (the whole 0x40..0x7F block, 64 opcodes minus HALT at 0x76) ──
            RegisterLdRegToReg();

            // ── Stack push / pop — PUSH rp / POP rp ────────────────────────
            AddRoot(0xC5, "PUSH BC",  OpPUSH_BC,  cycles: 11);
            AddRoot(0xD5, "PUSH DE",  OpPUSH_DE,  cycles: 11);
            AddRoot(0xE5, "PUSH HL",  OpPUSH_HL,  cycles: 11);
            AddRoot(0xF5, "PUSH AF",  OpPUSH_AF,  cycles: 11);
            AddRoot(0xC1, "POP BC",   OpPOP_BC,   cycles: 10);
            AddRoot(0xD1, "POP DE",   OpPOP_DE,   cycles: 10);
            AddRoot(0xE1, "POP HL",   OpPOP_HL,   cycles: 10);
            AddRoot(0xF1, "POP AF",   OpPOP_AF,   cycles: 10);

            // ── Unconditional absolute + relative jumps (no flag side-effects) ──
            AddRoot(0xC3, "JP nn",    OpJP_nn,    cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0x18, "JR e",     OpJR_e,     cycles: 12, operand: Z80OperandKind.Relative8);
            AddRoot(0xE9, "JP (HL)",  OpJP_aHL,   cycles: 4);
        }

        // ─── Control / system ──────────────────────────────────────────────
        private void OpNOP() { }
        private void OpHALT()
        {
            // Park the CPU ON the HALT opcode. ExecuteOne already advanced PC past
            // the 1-byte HALT before dispatch, so rewind by 1: every subsequent
            // fetch then re-executes HALT (re-arming this state) until an interrupt
            // arrives. ServiceInt clears IsHalted and does PC+1 to step to the
            // instruction after HALT — its "advance past HALT" comment assumes PC
            // sits AT the HALT while halted, which is exactly what this rewind
            // guarantees. Without it the CPU runs away past HALT and the interrupt
            // return address is corrupted — the symptom is the ZX Spectrum hanging
            // right after the boot banner, where the ROM main loop EI/HALTs to wait
            // for the 50 Hz frame interrupt. PC is ushort so the subtraction wraps
            // at the 16-bit boundary on its own.
            _regs.State.PC = (ushort)(_regs.State.PC - 1);
            _regs.State.IsHalted = true;
            _regs.State.StopMode |= RetroCore.CPU.Base.StopMode.WAIT;
        }
        private void OpDI() { _regs.State.IFF1 = false; _regs.State.IFF2 = false; }

        // Zilog, Z80 CPU User Manual, UM008011-0816, p. 18: EI sets both flip-flops, but a waiting
        // request "is not accepted until after the instruction following EI is executed", so that a
        // handler ending in EI, RET is back in the program before it can be interrupted again.
        private void OpEI()
        {
            _regs.State.IFF1 = true;
            _regs.State.IFF2 = true;
            _regs.State.IntHeldForOneInstruction = true;
        }

        // ─── Exchange ──────────────────────────────────────────────────────
        private void OpEX_AF_AFalt()
        {
            // Swap A with A' and F with F' — single-instruction context save.
            byte ta = _regs.State.A; _regs.State.A = _regs.State.A1; _regs.State.A1 = ta;
            Z80Flags tf = _regs.State.F; _regs.State.F = _regs.State.F1; _regs.State.F1 = tf;
        }

        private void OpEXX()
        {
            // Swap BC/DE/HL with BC'/DE'/HL' — second set of general-purpose registers.
            byte t;
            t = _regs.State.B; _regs.State.B = _regs.State.B1; _regs.State.B1 = t;
            t = _regs.State.C; _regs.State.C = _regs.State.C1; _regs.State.C1 = t;
            t = _regs.State.D; _regs.State.D = _regs.State.D1; _regs.State.D1 = t;
            t = _regs.State.E; _regs.State.E = _regs.State.E1; _regs.State.E1 = t;
            t = _regs.State.H; _regs.State.H = _regs.State.H1; _regs.State.H1 = t;
            t = _regs.State.L; _regs.State.L = _regs.State.L1; _regs.State.L1 = t;
        }

        private void OpEX_DE_HL()
        {
            byte t;
            t = _regs.State.D; _regs.State.D = _regs.State.H; _regs.State.H = t;
            t = _regs.State.E; _regs.State.E = _regs.State.L; _regs.State.L = t;
        }

        private void OpEX_SP_HL()
        {
            // Exchange HL with the word at top of stack. Read both first, then write — no temp needed.
            // The high byte is written first, and the cycles are 19 (4, 3, 4, 3, 5) (Zilog p. 127). The addresses
            // in the T-states without a data move are from Sinclair Wiki, "Contended memory": sp:3, sp+1:3,
            // sp+1:1, sp+1(write):3, sp(write):3, sp(write):1 x 2.
            ushort sp = _regs.State.SP;
            ushort spHigh = (ushort)(sp + 1);
            byte lo = _bus.ReadMemory(sp);
            byte hi = _bus.ReadMemory(spHigh);
            Idle(spHigh, 1);
            _bus.WriteMemory(spHigh, _regs.State.H);
            _bus.WriteMemory(sp, _regs.State.L);
            Idle(sp, 2);
            _regs.State.L = lo;
            _regs.State.H = hi;
        }

        // ─── 16-bit immediate loads ────────────────────────────────────────
        private void OpLD_BC_nn() { SetBC(_regs.Fetched!.OperandData); }
        private void OpLD_DE_nn() { SetDE(_regs.Fetched!.OperandData); }
        private void OpLD_HL_nn() { SetHL(_regs.Fetched!.OperandData); }
        private void OpLD_SP_nn() { _regs.State.SP = _regs.Fetched!.OperandData; }

        // ─── Indirect 8-bit loads via BC / DE ─────────────────────────────
        private void OpLD_aBC_A() { _bus.WriteMemory(BC, _regs.State.A); }
        private void OpLD_aDE_A() { _bus.WriteMemory(DE, _regs.State.A); }
        private void OpLD_A_aBC() { _regs.State.A = _bus.ReadMemory(BC); }
        private void OpLD_A_aDE() { _regs.State.A = _bus.ReadMemory(DE); }

        // ─── Direct-address loads ──────────────────────────────────────────
        private void OpLD_ann_A() { _bus.WriteMemory(_regs.Fetched!.OperandData, _regs.State.A); }
        private void OpLD_A_ann() { _regs.State.A = _bus.ReadMemory(_regs.Fetched!.OperandData); }
        private void OpLD_ann_HL() { _bus.WriteMemory16(_regs.Fetched!.OperandData, HL); }
        private void OpLD_HL_ann() { SetHL(_bus.ReadMemory16(_regs.Fetched!.OperandData)); }

        private void OpLD_SP_HL() { _regs.State.SP = HL; }

        // ─── 8-bit immediate loads ─────────────────────────────────────────
        private void OpLD_A_n() { _regs.State.A = (byte)_regs.Fetched!.OperandData; }
        private void OpLD_B_n() { _regs.State.B = (byte)_regs.Fetched!.OperandData; }
        private void OpLD_C_n() { _regs.State.C = (byte)_regs.Fetched!.OperandData; }
        private void OpLD_D_n() { _regs.State.D = (byte)_regs.Fetched!.OperandData; }
        private void OpLD_E_n() { _regs.State.E = (byte)_regs.Fetched!.OperandData; }
        private void OpLD_H_n() { _regs.State.H = (byte)_regs.Fetched!.OperandData; }
        private void OpLD_L_n() { _regs.State.L = (byte)_regs.Fetched!.OperandData; }
        private void OpLD_aHL_n() { _bus.WriteMemory(HL, (byte)_regs.Fetched!.OperandData); }

        // ─── LD r,r' generator — 49 register-to-register variants ─────────
        // Opcode layout: 01 ddd sss where ddd/sss are register indices
        //   0=B, 1=C, 2=D, 3=E, 4=H, 5=L, 6=(HL), 7=A
        // 0x76 (01 110 110, which would be LD (HL),(HL)) is HALT instead.

        /// <summary>
        /// Registers every <c>LD r,r'</c> opcode in the 0x40..0x7F range except 0x76, which is HALT.
        /// </summary>
        /// <remarks>
        /// Covers both the register-to-register and the (HL) variants. Cycle count: 4 for register to register, 7 for
        /// any form with (HL).
        /// </remarks>
        private void RegisterLdRegToReg()
        {
            string[] names = { "B", "C", "D", "E", "H", "L", "(HL)", "A" };
            for (int dst = 0; dst < 8; dst++)
            {
                for (int src = 0; src < 8; src++)
                {
                    int opcode = 0x40 | (dst << 3) | src;
                    if (opcode == 0x76) continue; // HALT sits where LD (HL),(HL) would be.
                    int dstCopy = dst;
                    int srcCopy = src;
                    byte cycles = (dst == 6 || src == 6) ? (byte)7 : (byte)4;
                    AddRoot((byte)opcode, $"LD {names[dst]},{names[src]}", () => CopyRegister(dstCopy, srcCopy), cycles);
                }
            }
        }

        /// <summary>
        /// Runs one <c>LD r,r'</c>. (HL) on either side goes through <see cref="HL"/>.
        /// </summary>
        /// <param name="dstIdx">
        /// The destination. Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 6 is (HL), 7 is A.
        /// </param>
        /// <param name="srcIdx">
        /// The source, numbered in the same way.
        /// </param>
        private void CopyRegister(int dstIdx, int srcIdx)
        {
            byte value = srcIdx == 6 ? _bus.ReadMemory(HL) : ReadGpr(srcIdx);
            if (dstIdx == 6) _bus.WriteMemory(HL, value);
            else WriteGpr(dstIdx, value);
        }

        /// <summary>
        /// Reads a general-purpose register by its number in an opcode. 6, which is (HL), is handled by the callers.
        /// </summary>
        /// <param name="index">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 7 is A.
        /// </param>
        /// <returns>
        /// The value of the register.
        /// </returns>
        private byte ReadGpr(int index) => index switch
        {
            0 => _regs.State.B,
            1 => _regs.State.C,
            2 => _regs.State.D,
            3 => _regs.State.E,
            4 => _regs.State.H,
            5 => _regs.State.L,
            7 => _regs.State.A,
            _ => 0,
        };

        /// <summary>
        /// Writes a general-purpose register by its number in an opcode.
        /// </summary>
        /// <param name="index">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 7 is A.
        /// </param>
        /// <param name="value">
        /// The new value.
        /// </param>
        private void WriteGpr(int index, byte value)
        {
            switch (index)
            {
                case 0: _regs.State.B = value; break;
                case 1: _regs.State.C = value; break;
                case 2: _regs.State.D = value; break;
                case 3: _regs.State.E = value; break;
                case 4: _regs.State.H = value; break;
                case 5: _regs.State.L = value; break;
                case 7: _regs.State.A = value; break;
            }
        }

        // ─── Stack push / pop ──────────────────────────────────────────────
        private void OpPUSH_BC() { PushWord(BC); }
        private void OpPUSH_DE() { PushWord(DE); }
        private void OpPUSH_HL() { PushWord(HL); }
        private void OpPUSH_AF() { PushWord((ushort)((_regs.State.A << 8) | (byte)_regs.State.F)); }
        private void OpPOP_BC()  { SetBC(PopWord()); }
        private void OpPOP_DE()  { SetDE(PopWord()); }
        private void OpPOP_HL()  { SetHL(PopWord()); }
        private void OpPOP_AF()
        {
            ushort v = PopWord();
            _regs.State.A = (byte)(v >> 8);
            _regs.State.F = (Z80Flags)(v & 0xFF);
        }

        // ─── Unconditional jumps ───────────────────────────────────────────
        private void OpJP_nn() { _regs.State.PC = _regs.Fetched!.OperandData; }
        private void OpJR_e()
        {
            // Five T-states to add the displacement, with the address of the displacement byte on the bus
            // (Zilog p. 265: 12 (4, 3, 5); Sinclair Wiki, "Contended memory": pc+1:1 x 5).
            Idle(LastByteAddress, 5);
            _regs.State.PC = (ushort)_regs.Fetched!.EffectiveAddress; /* Pre-computed by the fetch pipeline. */
        }
        private void OpJP_aHL() { _regs.State.PC = HL; }
    }
}
