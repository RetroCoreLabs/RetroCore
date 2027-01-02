//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// CB-prefix dispatch — rotate / shift / bit-manipulation group. All 256
    /// CB slots are populated. Layout follows Zilog's programmer's manual:
    /// <list type="table">
    ///   <item><term>0x00-0x07</term><description>RLC r</description></item>
    ///   <item><term>0x08-0x0F</term><description>RRC r</description></item>
    ///   <item><term>0x10-0x17</term><description>RL  r</description></item>
    ///   <item><term>0x18-0x1F</term><description>RR  r</description></item>
    ///   <item><term>0x20-0x27</term><description>SLA r</description></item>
    ///   <item><term>0x28-0x2F</term><description>SRA r</description></item>
    ///   <item><term>0x30-0x37</term><description>SLL r (undocumented — shift-left with bit0=1)</description></item>
    ///   <item><term>0x38-0x3F</term><description>SRL r</description></item>
    ///   <item><term>0x40-0x7F</term><description>BIT b,r (b = bits 3-5, r = bits 0-2)</description></item>
    ///   <item><term>0x80-0xBF</term><description>RES b,r</description></item>
    ///   <item><term>0xC0-0xFF</term><description>SET b,r</description></item>
    /// </list>
    /// Cycle counts: 8 T-states for reg operand, 15 for (HL) — 12 for BIT b,(HL)
    /// because it doesn't write back.
    /// </summary>
    public partial class Z80Instructionset
    {
        private static readonly string[] s_cbRegNames = { "B", "C", "D", "E", "H", "L", "(HL)", "A" };
        private static readonly string[] s_cbRotShiftNames = { "RLC", "RRC", "RL", "RR", "SLA", "SRA", "SLL", "SRL" };

        /// <summary>Register every CB-prefix instruction. Called from <see cref="initializeInstructions"/>.</summary>
        private void RegisterCBPrefix()
        {
            // 0x00-0x3F — rotates / shifts
            for (int op = 0; op < 0x40; op++)
            {
                int operation = op >> 3;         // 0..7 → RLC,RRC,RL,RR,SLA,SRA,SLL,SRL
                int regIdx    = op & 0x07;
                int opCopy = operation;          // capture for closure
                int regCopy = regIdx;
                byte cycles = regIdx == 6 ? (byte)15 : (byte)8;
                string name = $"{s_cbRotShiftNames[operation]} {s_cbRegNames[regIdx]}";
                AddCB((byte)op, name, () => DoCbRotShift(opCopy, regCopy), cycles);
            }

            // 0x40-0x7F — BIT b,r
            for (int op = 0x40; op < 0x80; op++)
            {
                int bit    = (op >> 3) & 0x07;
                int regIdx =  op       & 0x07;
                int bitCopy = bit;
                int regCopy = regIdx;
                byte cycles = regIdx == 6 ? (byte)12 : (byte)8;
                string name = $"BIT {bit},{s_cbRegNames[regIdx]}";
                AddCB((byte)op, name, () => DoCbBit(bitCopy, regCopy), cycles);
            }

            // 0x80-0xBF — RES b,r
            for (int op = 0x80; op < 0xC0; op++)
            {
                int bit    = (op >> 3) & 0x07;
                int regIdx =  op       & 0x07;
                int bitCopy = bit;
                int regCopy = regIdx;
                byte cycles = regIdx == 6 ? (byte)15 : (byte)8;
                string name = $"RES {bit},{s_cbRegNames[regIdx]}";
                AddCB((byte)op, name, () => DoCbResSet(bitCopy, regCopy, setBit: false), cycles);
            }

            // 0xC0-0xFF — SET b,r
            for (int op = 0xC0; op <= 0xFF; op++)
            {
                int bit    = (op >> 3) & 0x07;
                int regIdx =  op       & 0x07;
                int bitCopy = bit;
                int regCopy = regIdx;
                byte cycles = regIdx == 6 ? (byte)15 : (byte)8;
                string name = $"SET {bit},{s_cbRegNames[regIdx]}";
                AddCB((byte)op, name, () => DoCbResSet(bitCopy, regCopy, setBit: true), cycles);
            }
        }

        // ─── CB register read / write via reg index 0..5/6/7 ───────────────
        // Slot 6 is (HL), not a register — routed through the bus.
        private byte ReadCbOperand(int regIdx)
        {
            if (regIdx != 6) return ReadGpr(regIdx);

            // The read of (HL) is one T-state longer: RLC (HL) 15 (4, 4, 4, 3), BIT b,(HL) 12 (4, 4, 4)
            // (Zilog p. 215, 245).
            byte value = _bus.ReadMemory(HL);
            Idle(HL, 1);
            return value;
        }

        private void WriteCbOperand(int regIdx, byte value)
        {
            if (regIdx == 6) _bus.WriteMemory(HL, value);
            else WriteGpr(regIdx, value);
        }

        // ─── Rotate / shift handler ────────────────────────────────────────
        // operation: 0=RLC, 1=RRC, 2=RL, 3=RR, 4=SLA, 5=SRA, 6=SLL, 7=SRL.
        // All of these set S/Z/P/N/C from the result and clear H/N.
        private void DoCbRotShift(int operation, int regIdx)
        {
            byte v = ReadCbOperand(regIdx);
            byte result;
            bool newCarry;
            bool oldCarry = _regs.State.F.HasFlag(Z80Flags.C);

            switch (operation)
            {
                case 0: // RLC r — rotate left circular, bit 7 → carry and bit 0
                    newCarry = (v & 0x80) != 0;
                    result = (byte)((v << 1) | (newCarry ? 1 : 0));
                    break;
                case 1: // RRC r — rotate right circular, bit 0 → carry and bit 7
                    newCarry = (v & 0x01) != 0;
                    result = (byte)((v >> 1) | (newCarry ? 0x80 : 0));
                    break;
                case 2: // RL r — rotate left through carry
                    newCarry = (v & 0x80) != 0;
                    result = (byte)((v << 1) | (oldCarry ? 1 : 0));
                    break;
                case 3: // RR r — rotate right through carry
                    newCarry = (v & 0x01) != 0;
                    result = (byte)((v >> 1) | (oldCarry ? 0x80 : 0));
                    break;
                case 4: // SLA r — shift left arithmetic, bit 0 = 0
                    newCarry = (v & 0x80) != 0;
                    result = (byte)(v << 1);
                    break;
                case 5: // SRA r — shift right arithmetic, bit 7 preserved
                    newCarry = (v & 0x01) != 0;
                    result = (byte)((v >> 1) | (v & 0x80));
                    break;
                case 6: // SLL r — undocumented shift left, bit 0 = 1
                    newCarry = (v & 0x80) != 0;
                    result = (byte)((v << 1) | 1);
                    break;
                case 7: // SRL r — shift right logical
                    newCarry = (v & 0x01) != 0;
                    result = (byte)(v >> 1);
                    break;
                default:
                    result = v;
                    newCarry = oldCarry;
                    break;
            }

            WriteCbOperand(regIdx, result);

            // Flags: S = bit7, Z = result==0, H = 0, P = parity, N = 0, C = newCarry.
            Z80Flags f = (Z80Flags)(result & 0x28);                            // X/U from bits 3,5 of result
            if ((result & 0x80) != 0)  f |= Z80Flags.S;
            if (result == 0)           f |= Z80Flags.Z;
            if (s_parity[result] == 1) f |= Z80Flags.P;
            if (newCarry)              f |= Z80Flags.C;
            _regs.State.F = f;
        }

        // ─── BIT b,r ───────────────────────────────────────────────────────
        // BIT sets Z if the tested bit is zero. Also sets H always, N=0, S only
        // if bit 7 and bit 7 is being tested (per Z80 spec). P/V mirrors Z.
        // C is preserved.
        private void DoCbBit(int bit, int regIdx)
        {
            byte v = ReadCbOperand(regIdx);
            byte masked = (byte)(v & (1 << bit));
            Z80Flags f = _regs.State.F & Z80Flags.C;   // preserve C
            f |= Z80Flags.H;                           // H always set
            if (masked == 0) f |= Z80Flags.Z | Z80Flags.P;
            if (bit == 7 && masked != 0) f |= Z80Flags.S;
            // X/U bits for BIT b,r come from the operand register (not for (HL) —
            // that uses MEMPTR, deferred until MEMPTR support lands).
            if (regIdx != 6) f |= (Z80Flags)(v & 0x28);
            _regs.State.F = f;
        }

        // ─── RES b,r / SET b,r ─────────────────────────────────────────────
        // No flag side-effects.
        private void DoCbResSet(int bit, int regIdx, bool setBit)
        {
            byte v = ReadCbOperand(regIdx);
            byte mask = (byte)(1 << bit);
            byte result = setBit ? (byte)(v | mask) : (byte)(v & ~mask);
            WriteCbOperand(regIdx, result);
        }
    }
}
