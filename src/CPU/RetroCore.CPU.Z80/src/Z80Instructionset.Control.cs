//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Main-table Z80 handlers for the conditional-branch, subroutine and restart groups: JP cc,nn, JR cc,e, DJNZ,
    /// CALL, CALL cc, RET, RET cc and RST n.
    /// </summary>
    /// <remarks>
    /// Cycle counts depend on the condition on the Z80 (a taken branch costs more than one that is not taken), so each
    /// handler writes the actual cost back to <see cref="CpuStateZ80.Cycles"/>.
    /// </remarks>
    public partial class Z80Instructionset
    {
        /// <summary>
        /// Register every control-flow handler into <see cref="RootTable"/>.
        /// Called from <see cref="InitializeInstructions"/> after the
        /// arithmetic / logic group so the flag helpers are in scope.
        /// </summary>
        private void RegisterConditionalControl()
        {
            // ── JP cc,nn — conditional absolute jumps (always 10 T-states regardless of taken/not-taken) ──
            AddRoot(0xC2, "JP NZ,nn", OpJP_NZ_nn, cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xCA, "JP Z,nn",  OpJP_Z_nn,  cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xD2, "JP NC,nn", OpJP_NC_nn, cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xDA, "JP C,nn",  OpJP_C_nn,  cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xE2, "JP PO,nn", OpJP_PO_nn, cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xEA, "JP PE,nn", OpJP_PE_nn, cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xF2, "JP P,nn",  OpJP_P_nn,  cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xFA, "JP M,nn",  OpJP_M_nn,  cycles: 10, operand: Z80OperandKind.Address16);

            // ── JR cc,e — conditional relative jumps (12 T-states taken, 7 not taken) ──
            AddRoot(0x20, "JR NZ,e", OpJR_NZ_e, cycles: 7, operand: Z80OperandKind.Relative8);
            AddRoot(0x28, "JR Z,e",  OpJR_Z_e,  cycles: 7, operand: Z80OperandKind.Relative8);
            AddRoot(0x30, "JR NC,e", OpJR_NC_e, cycles: 7, operand: Z80OperandKind.Relative8);
            AddRoot(0x38, "JR C,e",  OpJR_C_e,  cycles: 7, operand: Z80OperandKind.Relative8);

            // ── DJNZ e — decrement B, jump if B != 0 (13 taken, 8 not taken) ──
            AddRoot(0x10, "DJNZ e", OpDJNZ_e, cycles: 8, operand: Z80OperandKind.Relative8);

            // ── CALL nn (17), CALL cc,nn (17 taken / 10 not taken) ──
            AddRoot(0xCD, "CALL nn",     OpCALL_nn,    cycles: 17, operand: Z80OperandKind.Address16);
            AddRoot(0xC4, "CALL NZ,nn",  OpCALL_NZ_nn, cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xCC, "CALL Z,nn",   OpCALL_Z_nn,  cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xD4, "CALL NC,nn",  OpCALL_NC_nn, cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xDC, "CALL C,nn",   OpCALL_C_nn,  cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xE4, "CALL PO,nn",  OpCALL_PO_nn, cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xEC, "CALL PE,nn",  OpCALL_PE_nn, cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xF4, "CALL P,nn",   OpCALL_P_nn,  cycles: 10, operand: Z80OperandKind.Address16);
            AddRoot(0xFC, "CALL M,nn",   OpCALL_M_nn,  cycles: 10, operand: Z80OperandKind.Address16);

            // ── RET (10), RET cc (11 taken / 5 not taken) ──
            AddRoot(0xC9, "RET",    OpRET,    cycles: 10);
            AddRoot(0xC0, "RET NZ", OpRET_NZ, cycles: 5);
            AddRoot(0xC8, "RET Z",  OpRET_Z,  cycles: 5);
            AddRoot(0xD0, "RET NC", OpRET_NC, cycles: 5);
            AddRoot(0xD8, "RET C",  OpRET_C,  cycles: 5);
            AddRoot(0xE0, "RET PO", OpRET_PO, cycles: 5);
            AddRoot(0xE8, "RET PE", OpRET_PE, cycles: 5);
            AddRoot(0xF0, "RET P",  OpRET_P,  cycles: 5);
            AddRoot(0xF8, "RET M",  OpRET_M,  cycles: 5);

            // ── RST n — one-byte call to page-zero vector ──
            AddRoot(0xC7, "RST 00H", OpRST_00, cycles: 11);
            AddRoot(0xCF, "RST 08H", OpRST_08, cycles: 11);
            AddRoot(0xD7, "RST 10H", OpRST_10, cycles: 11);
            AddRoot(0xDF, "RST 18H", OpRST_18, cycles: 11);
            AddRoot(0xE7, "RST 20H", OpRST_20, cycles: 11);
            AddRoot(0xEF, "RST 28H", OpRST_28, cycles: 11);
            AddRoot(0xF7, "RST 30H", OpRST_30, cycles: 11);
            AddRoot(0xFF, "RST 38H", OpRST_38, cycles: 11);
        }

        // ─── Condition tests ───────────────────────────────────────────────
        private bool CondNZ() => !_regs.State.F.HasFlag(Z80Flags.Z);
        private bool CondZ()  =>  _regs.State.F.HasFlag(Z80Flags.Z);
        private bool CondNC() => !_regs.State.F.HasFlag(Z80Flags.C);
        private bool CondC()  =>  _regs.State.F.HasFlag(Z80Flags.C);
        private bool CondPO() => !_regs.State.F.HasFlag(Z80Flags.P);   // parity odd  = P/V clear
        private bool CondPE() =>  _regs.State.F.HasFlag(Z80Flags.P);   // parity even = P/V set
        private bool CondP()  => !_regs.State.F.HasFlag(Z80Flags.S);   // positive    = S clear
        private bool CondM()  =>  _regs.State.F.HasFlag(Z80Flags.S);   // minus       = S set

        // ─── JP cc,nn ──────────────────────────────────────────────────────
        // Absolute conditional jumps always cost 10 T-states on Z80 — taken or
        // not. The operand has already been fetched by the pipeline.
        private void OpJP_NZ_nn() { if (CondNZ()) _regs.State.PC = _regs.Fetched!.OperandData; }
        private void OpJP_Z_nn()  { if (CondZ())  _regs.State.PC = _regs.Fetched!.OperandData; }
        private void OpJP_NC_nn() { if (CondNC()) _regs.State.PC = _regs.Fetched!.OperandData; }
        private void OpJP_C_nn()  { if (CondC())  _regs.State.PC = _regs.Fetched!.OperandData; }
        private void OpJP_PO_nn() { if (CondPO()) _regs.State.PC = _regs.Fetched!.OperandData; }
        private void OpJP_PE_nn() { if (CondPE()) _regs.State.PC = _regs.Fetched!.OperandData; }
        private void OpJP_P_nn()  { if (CondP())  _regs.State.PC = _regs.Fetched!.OperandData; }
        private void OpJP_M_nn()  { if (CondM())  _regs.State.PC = _regs.Fetched!.OperandData; }

        // ─── JR cc,e ───────────────────────────────────────────────────────
        // Relative-branch cycle cost: 12 taken / 7 not taken. Base count on
        // the instruction record is 7; taken branches bump it to 12.
        private void OpJR_NZ_e() { if (CondNZ()) TakeJR(); }
        private void OpJR_Z_e()  { if (CondZ())  TakeJR(); }
        private void OpJR_NC_e() { if (CondNC()) TakeJR(); }
        private void OpJR_C_e()  { if (CondC())  TakeJR(); }

        private void TakeJR()
        {
            // Five T-states to add the displacement, with the address of the displacement byte on the bus
            // (Zilog p. 265: 12 (4, 3, 5); Sinclair Wiki, "Contended memory": pc+1:1 x 5).
            Idle(LastByteAddress, 5);
            _regs.State.PC = (ushort)_regs.Fetched!.EffectiveAddress;
            // 5 more than not taken: 12 in place of 7. Added, not set, so the 4 T-states of a DD or FD prefix in
            // front of the instruction stay counted.
            _regs.State.Cycles += 5;
        }

        // ─── DJNZ e ────────────────────────────────────────────────────────
        // Decrement B, jump if B != 0. 13 T-states taken, 8 not taken.
        private void OpDJNZ_e()
        {
            _regs.State.B--;
            if (_regs.State.B != 0)
            {
                // As JR (Zilog p. 278: 13 (5, 3, 5)).
                Idle(LastByteAddress, 5);
                _regs.State.PC = (ushort)_regs.Fetched!.EffectiveAddress;
                _regs.State.Cycles += 5;   // 13 in place of 8; added for the same reason as in TakeJR
            }
        }

        // ─── CALL nn / CALL cc,nn ─────────────────────────────────────────
        // Unconditional CALL always 17 T-states. Conditional: 17 taken, 10 not.
        private void OpCALL_nn()
        {
            // At handler entry _regs.State.PC has already been advanced past
            // the 3-byte CALL — so it IS the return address. callerPc = PC − 3.
            uint returnPc = _regs.State.PC;
            uint targetPc = _regs.Fetched!.OperandData;
            // The read of the high address byte is one T-state longer when the call is made (Zilog p. 281:
            // 17 (4, 3, 4, 3, 3); Sinclair Wiki, "Contended memory": pc+2:1).
            Idle(LastByteAddress, 1);
            PushWord(_regs.State.PC);
            _regs.State.PC = (ushort)targetPc;
            _cpu.CallStack?.OnCall(callerPc: returnPc - 3u, targetPc: targetPc, returnPc: returnPc);
        }

        private void OpCALL_NZ_nn() { if (CondNZ()) TakeCALL(); }
        private void OpCALL_Z_nn()  { if (CondZ())  TakeCALL(); }
        private void OpCALL_NC_nn() { if (CondNC()) TakeCALL(); }
        private void OpCALL_C_nn()  { if (CondC())  TakeCALL(); }
        private void OpCALL_PO_nn() { if (CondPO()) TakeCALL(); }
        private void OpCALL_PE_nn() { if (CondPE()) TakeCALL(); }
        private void OpCALL_P_nn()  { if (CondP())  TakeCALL(); }
        private void OpCALL_M_nn()  { if (CondM())  TakeCALL(); }

        private void TakeCALL()
        {
            uint returnPc = _regs.State.PC;
            uint targetPc = _regs.Fetched!.OperandData;
            Idle(LastByteAddress, 1);   // as CALL nn
            PushWord(_regs.State.PC);
            _regs.State.PC = (ushort)targetPc;
            _regs.State.Cycles += 7;   // 17 in place of 10; added for the same reason as in TakeJR
            _cpu.CallStack?.OnCall(callerPc: returnPc - 3u, targetPc: targetPc, returnPc: returnPc);
        }

        // ─── RET / RET cc ─────────────────────────────────────────────────
        // Unconditional RET is always 10. Conditional RET: 11 taken, 5 not.
        private void OpRET()
        {
            _regs.State.PC = PopWord();
            _cpu.CallStack?.OnReturn(_regs.State.PC);
        }

        private void OpRET_NZ() { if (CondNZ()) TakeRET(); }
        private void OpRET_Z()  { if (CondZ())  TakeRET(); }
        private void OpRET_NC() { if (CondNC()) TakeRET(); }
        private void OpRET_C()  { if (CondC())  TakeRET(); }
        private void OpRET_PO() { if (CondPO()) TakeRET(); }
        private void OpRET_PE() { if (CondPE()) TakeRET(); }
        private void OpRET_P()  { if (CondP())  TakeRET(); }
        private void OpRET_M()  { if (CondM())  TakeRET(); }

        private void TakeRET()
        {
            _regs.State.PC = PopWord();
            _regs.State.Cycles += 6;   // 11 in place of 5; added for the same reason as in TakeJR
            _cpu.CallStack?.OnReturn(_regs.State.PC);
        }

        // ─── RST n ────────────────────────────────────────────────────────
        // One-byte call to page-zero vector 0x00 / 0x08 / 0x10 / 0x18 / 0x20
        // / 0x28 / 0x30 / 0x38. Typically used by CP/M firmware, BASIC
        // interpreters, and interrupt-mode-1 (which always vectors to 0x38).
        private void OpRST_00() => DoRST(0x0000);
        private void OpRST_08() => DoRST(0x0008);
        private void OpRST_10() => DoRST(0x0010);
        private void OpRST_18() => DoRST(0x0018);
        private void OpRST_20() => DoRST(0x0020);
        private void OpRST_28() => DoRST(0x0028);
        private void OpRST_30() => DoRST(0x0030);
        private void OpRST_38() => DoRST(0x0038);

        private void DoRST(ushort vector)
        {
            uint returnPc = _regs.State.PC;          // PC already past the 1-byte RST opcode
            PushWord(_regs.State.PC);
            _regs.State.PC = vector;
            _cpu.CallStack?.OnCall(callerPc: returnPc - 1u, targetPc: vector, returnPc: returnPc);
        }
    }
}
