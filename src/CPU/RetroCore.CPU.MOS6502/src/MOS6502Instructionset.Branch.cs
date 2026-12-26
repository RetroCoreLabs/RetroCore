//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Branch / jump / subroutine category — conditional branches (<c>BCC / BCS /
    /// BEQ / BNE / BMI / BPL / BVC / BVS</c>), unconditional jumps (<c>JMP</c>),
    /// and subroutine call / return (<c>JSR / RTS</c>). Branch-taken and page-cross
    /// cycle penalties are charged inline inside the shared <see cref="Branch"/>
    /// helper.
    /// </summary>
    public partial class MOS6502Instructionset
    {
        /// <summary>
        /// Shared conditional-branch helper. When <paramref name="branch"/> is true:
        /// computes the taken target (PC + signed offset), charges +1 cycle, and an
        /// extra +1 cycle if the target is on a different page. Sets
        /// <see cref="CpuMOS6502.BranchTaken"/> so the call-stack tracker can see which
        /// way the branch went when a conditional CALL / RET is in the same family.
        /// </summary>
        internal void Branch(bool branch)
        {
            _cpu.BranchTaken = branch;

            if (branch)
            {
                _regs.State.Cycles++;

                _regs.AddressAbsolute = (ushort)(_regs.State.PC + _regs.AddressRelative);

                if ((_regs.AddressAbsolute & 0xFF00) != (_regs.State.PC & 0xFF00))
                {
                    _regs.State.Cycles++;   // page-cross penalty
                }

                _regs.State.PC = _regs.AddressAbsolute;
            }
        }

        internal void BPL() => Branch(!_regs.State.N);
        internal void BMI() => Branch(_regs.State.N);
        internal void BCC() => Branch(!_regs.State.C);
        internal void BCS() => Branch(_regs.State.C);
        internal void BVC() => Branch(!_regs.State.V);
        internal void BVS() => Branch(_regs.State.V);
        internal void BNE() => Branch(!_regs.State.Z);
        internal void BEQ() => Branch(_regs.State.Z);

        /// <summary>BRA — Branch Always. 65C02 only. Unconditional relative branch.</summary>
        internal void BRA() => Branch(true);

        /// <summary>JMP — Jump to target. Target address already resolved by the fetch pipeline.</summary>
        internal void JMP()
        {
            _regs.State.PC = _regs.AddressAbsolute;
        }

        /// <summary>
        /// JSR — Jump to Subroutine. Pushes (PC - 1) onto the stack then jumps to
        /// target. The -1 matches silicon; RTS adds 1 back when it pops, so the return
        /// address ends up on the byte AFTER the JSR instruction.
        /// </summary>
        internal void JSR()
        {
            // At handler entry _regs.State.PC has already been advanced past
            // the 3-byte JSR instruction — so it IS the return address.
            // callerPc = return − 3 = address of the JSR opcode itself.
            uint returnPc = _regs.State.PC;
            _regs.State.PC = (ushort)((_regs.State.PC - 1) & 0xFFFF);
            Push16(_regs.State.PC);

            // Silicon-quirk: the 6502 JSR fetches operand-low BEFORE the push
            // but operand-high AFTER. If the push happens to land on the
            // same address as the operand-high byte (the JSR opcode is at
            // $XXFD where the target is $YYYY, so operand-high lives at
            // $XXFF — and the push of return-PC-1 = $XX(FE) lands at
            // $XXFF for some configurations), the operand-high byte the
            // CPU reads is the byte we just pushed, NOT the original.
            //
            // The EA decoder reads both bytes upfront into AddressAbsolute,
            // so we need to re-read operand-high AFTER the push and
            // reconstruct the target. operand-high lives at returnPc - 1
            // (the third byte of the JSR instruction).
            //
            // Verified against Tom Harte 6502 SingleStepTests case "20 55 13":
            // PC=$017B, JSR operand bytes at $017C/$017D, JSR's own operand-high
            // byte is overwritten when SP=$7D pushes return-PC-1 = $017D ← $01.
            // Silicon reads operand-high = $01 (not $13), target = $0155.
            byte operandLow = (byte)(_regs.AddressAbsolute & 0xFF);
            byte operandHighAfterPush = _bus.ReadMemory((uint)(returnPc - 1));
            uint targetPc = (uint)((operandHighAfterPush << 8) | operandLow);

            _regs.State.PC = (ushort)targetPc;
            _cpu.CallStack?.OnCall(callerPc: returnPc - 3u, targetPc: targetPc, returnPc: returnPc);
        }

        /// <summary>RTS — Return from Subroutine. Pops 16-bit return address, increments by 1.</summary>
        internal void RTS()
        {
            _regs.State.PC = Pop16();
            _regs.State.PC = (ushort)((_regs.State.PC + 1) & 0xFFFF);
            _cpu.CallStack?.OnReturn(_regs.State.PC);
        }

        /// <summary>BRK — Software interrupt. Defers to the shared <see cref="ServiceBRK"/> routine (Phase 6).</summary>
        internal void BRK() => ServiceBRK();

        /// <summary>RTI — Return from Interrupt. Defers to the shared <see cref="ServiceRTI"/> routine.</summary>
        internal void RTI() => ServiceRTI();
    }
}
