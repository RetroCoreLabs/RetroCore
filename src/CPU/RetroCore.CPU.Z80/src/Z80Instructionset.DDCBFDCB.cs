//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// DDCB- and FDCB-prefix dispatch: 4-byte instructions of the form <c>DD CB d op</c> and <c>FD CB d op</c>.
    /// </summary>
    /// <remarks>
    /// What they do:
    ///  - Rotate and shift (IX+d) and (IY+d): 23 T-states. Some encodings also store the result in a register
    ///    (undocumented).
    ///  - BIT b,(IX+d) and BIT b,(IY+d): 20 T-states.
    ///  - RES b,(IX+d) and SET b,(IX+d), and the same with IY: 23 T-states. Some encodings also copy the result into a
    ///    register (undocumented).
    /// <para>
    /// The opcode layout mirrors the CB table, but the operand is always the indexed memory byte. Bits 0 to 2 name the
    /// register that also gets the result; 6 means no copy, and BIT ignores them.
    /// </para>
    /// </remarks>
    public partial class Z80Instructionset
    {
        /// <summary>
        /// Register every DDCB and FDCB handler. Called from <see cref="InitializeInstructions"/>.
        /// </summary>
        private void RegisterDDCBFDCBPrefix()
        {
            RegisterCBIndexed(isIY: false);
            RegisterCBIndexed(isIY: true);
        }

        private void RegisterCBIndexed(bool isIY)
        {
            // 0x00-0x3F — rotates / shifts on (IX+d) / (IY+d)
            for (int op = 0; op < 0x40; op++)
            {
                int operation = op >> 3;
                int copyReg = op & 0x07;      // which register to also write (undocumented); 6 = no copy
                int opCopy = operation;
                int regCopy = copyReg;
                if (isIY) AddFDCB((byte)op, $"{s_cbRotShiftNames[operation]} (IY+d)", () => DoCBIndexedRotShift(isIY: true,  opCopy, regCopy), cycles: 23);
                else      AddDDCB((byte)op, $"{s_cbRotShiftNames[operation]} (IX+d)", () => DoCBIndexedRotShift(isIY: false, opCopy, regCopy), cycles: 23);
            }

            // 0x40-0x7F — BIT b,(IX+d). Register bits ignored — BIT always
            // targets the indexed memory byte.
            for (int op = 0x40; op < 0x80; op++)
            {
                int bit = (op >> 3) & 0x07;
                int bitCopy = bit;
                if (isIY) AddFDCB((byte)op, $"BIT {bit},(IY+d)", () => DoCBIndexedBit(isIY: true,  bitCopy), cycles: 20);
                else      AddDDCB((byte)op, $"BIT {bit},(IX+d)", () => DoCBIndexedBit(isIY: false, bitCopy), cycles: 20);
            }

            // 0x80-0xBF — RES b,(IX+d). With register-copy variants (undoc).
            for (int op = 0x80; op < 0xC0; op++)
            {
                int bit = (op >> 3) & 0x07;
                int copyReg = op & 0x07;
                int bitCopy = bit;
                int regCopy = copyReg;
                if (isIY) AddFDCB((byte)op, $"RES {bit},(IY+d)", () => DoCBIndexedResSet(isIY: true,  bitCopy, regCopy, setBit: false), cycles: 23);
                else      AddDDCB((byte)op, $"RES {bit},(IX+d)", () => DoCBIndexedResSet(isIY: false, bitCopy, regCopy, setBit: false), cycles: 23);
            }

            // 0xC0-0xFF — SET b,(IX+d).
            for (int op = 0xC0; op <= 0xFF; op++)
            {
                int bit = (op >> 3) & 0x07;
                int copyReg = op & 0x07;
                int bitCopy = bit;
                int regCopy = copyReg;
                if (isIY) AddFDCB((byte)op, $"SET {bit},(IY+d)", () => DoCBIndexedResSet(isIY: true,  bitCopy, regCopy, setBit: true), cycles: 23);
                else      AddDDCB((byte)op, $"SET {bit},(IX+d)", () => DoCBIndexedResSet(isIY: false, bitCopy, regCopy, setBit: true), cycles: 23);
            }
        }

        // ─── Rotate / shift (IX+d) ─────────────────────────────────────────
        // regCopy in 0..5/7 means "also write the result to that register" —
        // an undocumented Z80 feature that some real code exploits. 6 = no
        // register copy (the common case).
        private void DoCBIndexedRotShift(bool isIY, int operation, int regCopy)
        {
            ushort ea = EffIdx(isIY);
            byte v = _bus.ReadMemory(ea);
            Idle(ea, 1);   // the read is one T-state longer: (4, 4, 3, 5, 4, ...), Zilog p. 217, 247, 255
            byte result;
            bool newCarry;
            bool oldCarry = _regs.State.F.HasFlag(Z80Flags.C);

            switch (operation)
            {
                case 0: newCarry = (v & 0x80) != 0; result = (byte)((v << 1) | (newCarry ? 1 : 0)); break;
                case 1: newCarry = (v & 0x01) != 0; result = (byte)((v >> 1) | (newCarry ? 0x80 : 0)); break;
                case 2: newCarry = (v & 0x80) != 0; result = (byte)((v << 1) | (oldCarry ? 1 : 0)); break;
                case 3: newCarry = (v & 0x01) != 0; result = (byte)((v >> 1) | (oldCarry ? 0x80 : 0)); break;
                case 4: newCarry = (v & 0x80) != 0; result = (byte)(v << 1); break;
                case 5: newCarry = (v & 0x01) != 0; result = (byte)((v >> 1) | (v & 0x80)); break;
                case 6: newCarry = (v & 0x80) != 0; result = (byte)((v << 1) | 1); break;   // undoc SLL
                case 7: newCarry = (v & 0x01) != 0; result = (byte)(v >> 1); break;
                default: result = v; newCarry = oldCarry; break;
            }

            _bus.WriteMemory(ea, result);
            if (regCopy != 6) WriteGpr(regCopy, result);   // undocumented register copy

            Z80Flags f = (Z80Flags)(result & 0x28);
            if ((result & 0x80) != 0) f |= Z80Flags.S;
            if (result == 0)           f |= Z80Flags.Z;
            if (s_parity[result] == 1) f |= Z80Flags.P;
            if (newCarry)              f |= Z80Flags.C;
            _regs.State.F = f;
        }

        // ─── BIT b,(IX+d) ──────────────────────────────────────────────────
        private void DoCBIndexedBit(bool isIY, int bit)
        {
            ushort ea = EffIdx(isIY);
            byte v = _bus.ReadMemory(ea);
            Idle(ea, 1);   // the read is one T-state longer: (4, 4, 3, 5, 4, ...), Zilog p. 217, 247, 255
            byte masked = (byte)(v & (1 << bit));
            Z80Flags f = _regs.State.F & Z80Flags.C;
            f |= Z80Flags.H;
            if (masked == 0) f |= Z80Flags.Z | Z80Flags.P;
            if (bit == 7 && masked != 0) f |= Z80Flags.S;
            // BIT b,(IX+d) X/U come from the high byte of the effective
            // address — approximated by using ea >> 8 per Sean Young's docs.
            f |= (Z80Flags)((ea >> 8) & 0x28);
            _regs.State.F = f;
        }

        // ─── RES b,(IX+d) / SET b,(IX+d) ──────────────────────────────────
        private void DoCBIndexedResSet(bool isIY, int bit, int regCopy, bool setBit)
        {
            ushort ea = EffIdx(isIY);
            byte v = _bus.ReadMemory(ea);
            Idle(ea, 1);   // the read is one T-state longer: (4, 4, 3, 5, 4, ...), Zilog p. 217, 247, 255
            byte mask = (byte)(1 << bit);
            byte result = setBit ? (byte)(v | mask) : (byte)(v & ~mask);
            _bus.WriteMemory(ea, result);
            if (regCopy != 6) WriteGpr(regCopy, result);   // undoc register copy
        }
    }
}
