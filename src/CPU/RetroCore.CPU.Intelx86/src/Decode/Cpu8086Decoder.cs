//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 8086 Family User's Manual, October 1979 — Appendix A (opcode chart)
//   Felix Cloutier mirror — https://www.felixcloutier.com/x86/index.html
//   Legacy semantic reference (mnemonic strings + format choices preserved
//   verbatim where they apply): Emulated.HW/Intel/CPU/IX86/DisAssembler.cs
//

using RetroCore.Abstractions;

namespace RetroCore.CPU.Intelx86.Decode
{
    /// <summary>
    /// Pure, side-effect-free decoder for a single Intel 8086 / 8088
    /// instruction. Reads encoding bytes from an <see cref="ISystemBus"/>
    /// at a caller-supplied linear address, advances a local byte cursor,
    /// and returns a fully-populated <see cref="DecodedInstruction8086"/>.
    /// Never touches <see cref="CpuState8086"/>; never increments any
    /// IP; never allocates.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Shape rationale.</b> Modelled on the shared decoder of
    /// <c>RetroCore.CPU.RiscV</c> (today its
    /// <c>RiscVInstructionset</c>, one table for execute and disassembly) so the
    /// 8086 disassembler (and any future fused decode-and-dispatch hot
    /// path — see the execution plan's Phase 7 perf roadmap) can share one
    /// decode tree.
    /// </para>
    /// <para>
    /// <b>Why this is not used by the hot path yet.</b> The execute path
    /// dispatches off the opcode byte through <see cref="DispatchTable.Primary"/>
    /// and lets each handler decode its own ModR/M / immediate inline —
    /// that produces measurably better hot-path throughput than driving
    /// the same handlers from a structured payload. Switching the hot
    /// path to consume <see cref="DecodedInstruction8086"/> is a Phase 7
    /// decision conditional on a less-than-1 percent overhead measurement.
    /// </para>
    /// <para>
    /// <b>Prefix handling.</b> Segment-override prefixes (0x26 / 0x2E /
    /// 0x36 / 0x3E), REP / REPNE (0xF2 / 0xF3), and LOCK (0xF0) are
    /// consumed in a loop before the opcode. The disassembler reflects
    /// observed prefixes when formatting (memory operand segment override,
    /// REP / REPNE on string instructions).
    /// </para>
    /// </remarks>
    public static class Cpu8086Decoder
    {
        // ── Address-size flag for the duration of a single Decode call ──
        //
        // Wave 4.5b item 5b (2026-05-18) — the disassembler-side DecodeModRm
        // needs to know whether the encoding has a 0x67 address-size override
        // so it can pick the 32-bit ModR/M+SIB table over the 16-bit table.
        // Threading a boolean through every per-opcode helper (~14 sites)
        // would be noisy; instead we stash the flag in a [ThreadStatic]
        // field at the top of Decode and clear it on return. Disassembly
        // is never concurrent on a single CPU instance — and even if
        // multiple threads decoded at once, ThreadStatic gives each its
        // own copy.
        [System.ThreadStatic] private static bool _is32BitAddressing;

        /// <summary>
        /// Decode the single instruction starting at <paramref name="linearAddress"/> on
        /// <paramref name="bus"/> with the 16-bit default operand and address size and the
        /// 80186-and-later opcode map. Pure: reads through the bus, changes no state.
        /// </summary>
        /// <param name="bus">System bus from which to fetch instruction bytes.</param>
        /// <param name="linearAddress">Address of the first byte to decode.</param>
        /// <returns>Structured representation including total length, used by the disassembler to advance.</returns>
        public static DecodedInstruction8086 Decode(ISystemBus bus, uint linearAddress)
            => Decode(new CodeBytes(bus, null), linearAddress, code32: false, is80186OrLater: true);

        /// <summary>
        /// Decode the single instruction starting at <paramref name="linearAddress"/> on
        /// <paramref name="bus"/> for a code segment of the given default size and a CPU of
        /// the given generation. Pure: reads through the bus, changes no state.
        /// </summary>
        /// <param name="bus">System bus from which to fetch instruction bytes.</param>
        /// <param name="linearAddress">Address of the first byte to decode.</param>
        /// <param name="code32">
        /// True when the code segment's D bit is set (a 32-bit code segment in protected mode
        /// on an 80386 or later): the default operand and address size are then 32 bits and
        /// the 0x66 / 0x67 prefixes select 16 bits. 80386 Programmer's Reference Manual 1986,
        /// section 16.1 and Table 17-1 "Effective Size Attributes".
        /// </param>
        /// <param name="is80186OrLater">
        /// False on the 8086 / 8088, where the opcode slots the 80186 gave to SHL-by-immediate,
        /// ENTER and LEAVE (0xC0, 0xC1, 0xC8, 0xC9) repeat RET imm16, RET, RETF imm16 and RETF
        /// (the execution core's dispatch table, <c>DispatchTable</c>, does the same).
        /// </param>
        /// <returns>Structured representation including total length, used by the disassembler to advance.</returns>
        public static DecodedInstruction8086 Decode(ISystemBus bus, uint linearAddress, bool code32, bool is80186OrLater)
            => Decode(new CodeBytes(bus, null), linearAddress, code32, is80186OrLater);

        /// <summary>
        /// Decode one instruction reading its bytes through <paramref name="bus"/> (a plain bus
        /// or, for the debugger, the paging unit; see <see cref="CodeBytes"/>).
        /// </summary>
        /// <param name="bus">Where the instruction bytes come from.</param>
        /// <param name="linearAddress">Address of the first byte to decode.</param>
        /// <param name="code32">True for a 32-bit code segment (see the public overload).</param>
        /// <param name="is80186OrLater">False on the 8086 / 8088 (see the public overload).</param>
        /// <returns>Structured representation including total length.</returns>
        internal static DecodedInstruction8086 Decode(CodeBytes bus, uint linearAddress, bool code32, bool is80186OrLater)
        {
            byte length = 0;
            sbyte segOv = -1;
            byte repPrefix = 0;
            bool lockPrefix = false;
            // 0x66 / 0x67 seen. Booleans, not counts: a repeat changes nothing.
            bool operandSizePrefix = false;
            bool addressSizePrefix = false;

            // ── Prefix loop ───────────────────────────────────────────
            byte op;
            while (true)
            {
                op = bus.ReadMemory(linearAddress + length);
                length++;
                // On the 8086 / 8088 the bytes 64-67 are not prefixes but conditional jumps
                // (aliases of 74-77, mapped below), as the execution core runs them.
                if (!is80186OrLater && op >= 0x64 && op <= 0x67) break;
                switch (op)
                {
                    case 0x26: segOv = 0; continue; // ES:
                    case 0x2E: segOv = 1; continue; // CS:
                    case 0x36: segOv = 2; continue; // SS:
                    case 0x3E: segOv = 3; continue; // DS:
                    case 0x64: segOv = 4; continue; // FS: (80386+)
                    case 0x65: segOv = 5; continue; // GS: (80386+)
                    // A 66 or 67 prefix means "the non-default size" however many
                    // times it appears (80386 PRM Table 17-1 lists only present
                    // Y or N); a repeat does not switch it back.
                    case 0x66: operandSizePrefix = true; continue;
                    case 0x67: addressSizePrefix = true; continue;
                    case 0xF0: lockPrefix = true; continue;
                    case 0xF2: repPrefix = 0xF2; continue; // REPNE
                    case 0xF3: repPrefix = 0xF3; continue; // REP / REPE
                    default: break;
                }
                break;
            }

            // The sizes this instruction runs with: the code segment's default, reversed by
            // a prefix (80386 PRM section 16.2: "These prefixes reverse the default size
            // selected by the D-bit").
            bool operand32 = code32 != operandSizePrefix;
            bool address32 = code32 != addressSizePrefix;

            // 8086 / 8088: 0x60-0x6F and 0xC0 / 0xC1 / 0xC8 / 0xC9 are second copies of RET imm16 / RET /
            // RETF imm16 / RETF. Decode them as the opcode they repeat.
            if (!is80186OrLater)
            {
                switch (op)
                {
                    case 0xC0: op = 0xC2; break;
                    case 0xC1: op = 0xC3; break;
                    case 0xC8: op = 0xCA; break;
                    case 0xC9: op = 0xCB; break;
                }

                // 0x60-0x6F are second copies of the conditional jumps 0x70-0x7F on these CPUs
                // (the CPU runs them so; see CycleTables, the level-dependent alias region).
                if (op >= 0x60 && op <= 0x6F) op = (byte)(op + 0x10);
            }

            // ── Per-opcode decode ─────────────────────────────────────
            // The per-opcode decoder reads the 16-bit immediate widths; the widening for a
            // 32-bit operand size happens after it returns. The ModR/M decoder does need the
            // address size to pick the 16-bit or 32-bit table, so it is stashed in
            // _is32BitAddressing for the duration of this call.
            _is32BitAddressing = address32;
            DecodedInstruction8086 decoded;
            byte lengthBeforeOpcode = length;
            try
            {
                decoded = DecodeOpcode(bus, linearAddress, op, ref length, segOv, repPrefix, lockPrefix);
            }
            finally
            {
                _is32BitAddressing = false;
            }

            if (decoded.Mnemonic == Mnemonic8086.Invalid)
            {
                // A one-byte "db" (DecodedInstruction8086.InvalidByte) does not count the
                // prefixes before it; count them, so the next decode starts after this one.
                // Every other invalid form was built with the running length already.
                byte invalidLength = decoded.Length == 1 ? lengthBeforeOpcode : decoded.Length;
                return decoded.WithLength(invalidLength).WithPrefixOverrides(operand32, address32);
            }

            decoded = WidenForSizes(bus, linearAddress, in decoded, ref length, operand32, address32);
            return decoded.WithPrefixOverrides(operand32, address32);
        }

        /// <summary>
        /// Read the extra immediate, displacement and offset bytes a 32-bit operand or address
        /// size adds, after <see cref="DecodeOpcode"/> has read the 16-bit form.
        /// </summary>
        /// <remarks>
        /// <list type="bullet">
        /// <item><description>An <see cref="OperandKind8086.Imm16"/> operand becomes
        /// <see cref="OperandKind8086.Imm32"/> under a 32-bit operand size, except the stack
        /// count of RET imm16 (0xC2), RETF imm16 (0xCA) and the frame size of ENTER (0xC8),
        /// which are 16 bits in every mode (i486 Programmer's Reference Manual, RET and
        /// ENTER).</description></item>
        /// <item><description>The three-operand IMUL 0x69 carries its immediate outside the
        /// operand kinds; it widens the same way.</description></item>
        /// <item><description>A near CALL / JMP / Jcc displacement (<see cref="OperandKind8086.Rel16"/>)
        /// becomes 32 bits, and the target is computed again from the full displacement and
        /// the new instruction end.</description></item>
        /// <item><description>A direct memory offset (MOV moffs, 0xA0-0xA3) follows the ADDRESS
        /// size, not the operand size.</description></item>
        /// <item><description>A far pointer (0x9A CALL far, 0xEA JMP far) is offset:selector,
        /// with a 32-bit offset under a 32-bit operand size.</description></item>
        /// </list>
        /// </remarks>
        private static DecodedInstruction8086 WidenForSizes(
            CodeBytes bus, uint baseAddr, in DecodedInstruction8086 d, ref byte length, bool operand32, bool address32)
        {
            OperandKind8086 k1 = d.Op1Kind;
            OperandKind8086 k2 = d.Op2Kind;

            if (k1 == OperandKind8086.Moffs16 || k2 == OperandKind8086.Moffs16)
            {
                if (!address32)
                {
                    return d;
                }
                ushort hiOff = ReadWordAt(bus, baseAddr, ref length);
                return d.WithImmAndKinds(d.Imm | ((uint)hiOff << 16),
                    k1 == OperandKind8086.Moffs16 ? OperandKind8086.Moffs32 : k1,
                    k2 == OperandKind8086.Moffs16 ? OperandKind8086.Moffs32 : k2,
                    d.FarSegment, length);
            }

            if (!operand32)
            {
                return d;
            }

            if (k1 == OperandKind8086.Rel16)
            {
                // The decoder stored (end of the 16-bit form + rel16) truncated to 16 bits.
                ushort rel16 = (ushort)(d.Imm - d.Length);
                ushort hiRel = ReadWordAt(bus, baseAddr, ref length);
                uint rel32 = rel16 | ((uint)hiRel << 16);
                return d.WithImmAndKinds(length + rel32, OperandKind8086.Rel32, k2, d.FarSegment, length);
            }

            if (k1 == OperandKind8086.FarPtr)
            {
                // ptr16:32 — four offset bytes, then the selector. Read again from where the
                // 16-bit form's offset started.
                byte at = (byte)(length - 4);
                uint off32 = ReadDwordAt(bus, baseAddr, ref at);
                ushort sel = ReadWordAt(bus, baseAddr, ref at);
                length = at;
                return d.WithImmAndKinds(off32, k1, k2, sel, length);
            }

            bool fixed16 = d.Opcode == 0xC2 || d.Opcode == 0xCA || d.Opcode == 0xC8;
            if (!fixed16 && (k1 == OperandKind8086.Imm16 || k2 == OperandKind8086.Imm16))
            {
                ushort hiImm = ReadWordAt(bus, baseAddr, ref length);
                return d.WithImmAndKinds(d.Imm | ((uint)hiImm << 16),
                    k1 == OperandKind8086.Imm16 ? OperandKind8086.Imm32 : k1,
                    k2 == OperandKind8086.Imm16 ? OperandKind8086.Imm32 : k2,
                    d.FarSegment, length);
            }

            if (d.Mnemonic == Mnemonic8086.Imul && d.Opcode == 0x69)
            {
                ushort hiImm = ReadWordAt(bus, baseAddr, ref length);
                return d.WithImmAndKinds(d.Imm | ((uint)hiImm << 16), k1, k2, d.FarSegment, length);
            }

            return d;
        }

        // ── Internal helpers — pure reads through the bus ────────────────

        private static byte ReadAt(CodeBytes bus, uint baseAddr, ref byte length)
        {
            byte b = bus.ReadMemory(baseAddr + length);
            length++;
            return b;
        }

        private static ushort ReadWordAt(CodeBytes bus, uint baseAddr, ref byte length)
        {
            byte lo = ReadAt(bus, baseAddr, ref length);
            byte hi = ReadAt(bus, baseAddr, ref length);
            return (ushort)(lo | (hi << 8));
        }

        /// <summary>
        /// Decode the ModR/M byte + optional SIB + optional displacement.
        /// Branches on <see cref="_is32BitAddressing"/> to pick the 16-bit
        /// or 32-bit addressing-mode table. Returns a
        /// <see cref="DecodedModRm"/> the disassembler can render — the EA
        /// fields carry the displacement value (not a resolved address —
        /// the disassembler doesn't have register values).
        /// </summary>
        /// <remarks>
        /// 32-bit decode (Wave 4.5b item 5b, 2026-05-18) is activated when
        /// the prefix loop observed a 0x67 byte. The <see cref="_is32BitAddressing"/>
        /// flag is set at the top of <see cref="Decode(ISystemBus, uint, bool, bool)"/> and cleared on
        /// return so each Decode call is self-contained.
        /// </remarks>
        private static DecodedModRm DecodeModRm(CodeBytes bus, uint baseAddr, ref byte length, out ushort displacement)
        {
            if (_is32BitAddressing)
            {
                return DecodeModRm32(bus, baseAddr, ref length, out displacement);
            }
            byte b = ReadAt(bus, baseAddr, ref length);
            byte mod = (byte)((b >> 6) & 0x3);
            byte reg = (byte)((b >> 3) & 0x7);
            byte rm = (byte)(b & 0x7);
            displacement = 0;

            if (mod == 0b11)
            {
                // Register-direct; no displacement bytes.
                return new DecodedModRm(mod, reg, rm, 0, 0, isRegister: true);
            }

            // Special case: mod=0 + rm=6 → [disp16], not [BP].
            if (mod == 0b00 && rm == 0b110)
            {
                displacement = ReadWordAt(bus, baseAddr, ref length);
                return new DecodedModRm(mod, reg, rm, displacement, 0, isRegister: false);
            }

            // 8/16-bit displacement bytes if present.
            switch (mod)
            {
                case 0b01:
                    displacement = (ushort)(sbyte)ReadAt(bus, baseAddr, ref length);
                    break;
                case 0b10:
                    displacement = ReadWordAt(bus, baseAddr, ref length);
                    break;
            }

            return new DecodedModRm(mod, reg, rm, displacement, 0, isRegister: false);
        }

        // ── Per-opcode decode bodies ─────────────────────────────────────

        private static DecodedInstruction8086 DecodeOpcode(
            CodeBytes bus, uint baseAddr, byte op, ref byte length,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            // ── Arithmetic / logical r/m-r and r-r/m forms ───────────
            // The 8086 lays these out in regular 6-opcode strips:
            //   xx0 = r/m, r (byte)   xx2 = r, r/m (byte)   xx4 = AL, imm8
            //   xx1 = r/m, r (word)   xx3 = r, r/m (word)   xx5 = AX, imm16
            // Each strip starts at a multiple of 8 within the chart.
            switch (op)
            {
                // ADD strip 0x00..0x05
                case 0x00: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Add, true, false, segOv, repPrefix, lockPrefix);
                case 0x01: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Add, false, false, segOv, repPrefix, lockPrefix);
                case 0x02: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Add, true, true, segOv, repPrefix, lockPrefix);
                case 0x03: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Add, false, true, segOv, repPrefix, lockPrefix);
                case 0x04: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Add, true, segOv, repPrefix, lockPrefix);
                case 0x05: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Add, false, segOv, repPrefix, lockPrefix);

                // OR strip 0x08..0x0D
                case 0x08: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Or, true, false, segOv, repPrefix, lockPrefix);
                case 0x09: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Or, false, false, segOv, repPrefix, lockPrefix);
                case 0x0A: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Or, true, true, segOv, repPrefix, lockPrefix);
                case 0x0B: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Or, false, true, segOv, repPrefix, lockPrefix);
                case 0x0C: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Or, true, segOv, repPrefix, lockPrefix);
                case 0x0D: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Or, false, segOv, repPrefix, lockPrefix);

                // ADC strip 0x10..0x15
                case 0x10: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Adc, true, false, segOv, repPrefix, lockPrefix);
                case 0x11: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Adc, false, false, segOv, repPrefix, lockPrefix);
                case 0x12: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Adc, true, true, segOv, repPrefix, lockPrefix);
                case 0x13: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Adc, false, true, segOv, repPrefix, lockPrefix);
                case 0x14: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Adc, true, segOv, repPrefix, lockPrefix);
                case 0x15: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Adc, false, segOv, repPrefix, lockPrefix);

                // SBB strip 0x18..0x1D
                case 0x18: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Sbb, true, false, segOv, repPrefix, lockPrefix);
                case 0x19: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Sbb, false, false, segOv, repPrefix, lockPrefix);
                case 0x1A: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Sbb, true, true, segOv, repPrefix, lockPrefix);
                case 0x1B: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Sbb, false, true, segOv, repPrefix, lockPrefix);
                case 0x1C: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Sbb, true, segOv, repPrefix, lockPrefix);
                case 0x1D: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Sbb, false, segOv, repPrefix, lockPrefix);

                // AND strip 0x20..0x25
                case 0x20: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.And, true, false, segOv, repPrefix, lockPrefix);
                case 0x21: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.And, false, false, segOv, repPrefix, lockPrefix);
                case 0x22: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.And, true, true, segOv, repPrefix, lockPrefix);
                case 0x23: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.And, false, true, segOv, repPrefix, lockPrefix);
                case 0x24: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.And, true, segOv, repPrefix, lockPrefix);
                case 0x25: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.And, false, segOv, repPrefix, lockPrefix);

                // SUB strip 0x28..0x2D
                case 0x28: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Sub, true, false, segOv, repPrefix, lockPrefix);
                case 0x29: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Sub, false, false, segOv, repPrefix, lockPrefix);
                case 0x2A: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Sub, true, true, segOv, repPrefix, lockPrefix);
                case 0x2B: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Sub, false, true, segOv, repPrefix, lockPrefix);
                case 0x2C: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Sub, true, segOv, repPrefix, lockPrefix);
                case 0x2D: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Sub, false, segOv, repPrefix, lockPrefix);

                // XOR strip 0x30..0x35
                case 0x30: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Xor, true, false, segOv, repPrefix, lockPrefix);
                case 0x31: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Xor, false, false, segOv, repPrefix, lockPrefix);
                case 0x32: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Xor, true, true, segOv, repPrefix, lockPrefix);
                case 0x33: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Xor, false, true, segOv, repPrefix, lockPrefix);
                case 0x34: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Xor, true, segOv, repPrefix, lockPrefix);
                case 0x35: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Xor, false, segOv, repPrefix, lockPrefix);

                // CMP strip 0x38..0x3D
                case 0x38: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Cmp, true, false, segOv, repPrefix, lockPrefix);
                case 0x39: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Cmp, false, false, segOv, repPrefix, lockPrefix);
                case 0x3A: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Cmp, true, true, segOv, repPrefix, lockPrefix);
                case 0x3B: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Cmp, false, true, segOv, repPrefix, lockPrefix);
                case 0x3C: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Cmp, true, segOv, repPrefix, lockPrefix);
                case 0x3D: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Cmp, false, segOv, repPrefix, lockPrefix);

                // Segment PUSH/POP — 0x06/0x07/0x0E/0x16/0x17/0x1E/0x1F.
                case 0x06: return ZeroOp(Mnemonic8086.Push, OperandKind8086.ES, op, segOv, repPrefix, lockPrefix, length);
                case 0x07: return ZeroOp(Mnemonic8086.Pop, OperandKind8086.ES, op, segOv, repPrefix, lockPrefix, length);
                case 0x0E: return ZeroOp(Mnemonic8086.Push, OperandKind8086.CS, op, segOv, repPrefix, lockPrefix, length);
                case 0x16: return ZeroOp(Mnemonic8086.Push, OperandKind8086.SS, op, segOv, repPrefix, lockPrefix, length);
                case 0x17: return ZeroOp(Mnemonic8086.Pop, OperandKind8086.SS, op, segOv, repPrefix, lockPrefix, length);
                case 0x1E: return ZeroOp(Mnemonic8086.Push, OperandKind8086.DS, op, segOv, repPrefix, lockPrefix, length);
                case 0x1F: return ZeroOp(Mnemonic8086.Pop, OperandKind8086.DS, op, segOv, repPrefix, lockPrefix, length);

                // BCD adjust opcodes — single-byte zero-operand.
                case 0x27: return ZeroOp(Mnemonic8086.Daa, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0x2F: return ZeroOp(Mnemonic8086.Das, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0x37: return ZeroOp(Mnemonic8086.Aaa, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0x3F: return ZeroOp(Mnemonic8086.Aas, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // INC / DEC r16 — opcode encodes register index in low 3 bits.
                case 0x40: case 0x41: case 0x42: case 0x43:
                case 0x44: case 0x45: case 0x46: case 0x47:
                    return SingleReg16(Mnemonic8086.Inc, (byte)(op & 0x07), op, segOv, repPrefix, lockPrefix, length);
                case 0x48: case 0x49: case 0x4A: case 0x4B:
                case 0x4C: case 0x4D: case 0x4E: case 0x4F:
                    return SingleReg16(Mnemonic8086.Dec, (byte)(op & 0x07), op, segOv, repPrefix, lockPrefix, length);

                // PUSH r16 / POP r16 — register in low 3 bits.
                case 0x50: case 0x51: case 0x52: case 0x53:
                case 0x54: case 0x55: case 0x56: case 0x57:
                    return SingleReg16(Mnemonic8086.Push, (byte)(op & 0x07), op, segOv, repPrefix, lockPrefix, length);
                case 0x58: case 0x59: case 0x5A: case 0x5B:
                case 0x5C: case 0x5D: case 0x5E: case 0x5F:
                    return SingleReg16(Mnemonic8086.Pop, (byte)(op & 0x07), op, segOv, repPrefix, lockPrefix, length);

                // Jcc rel8 — 0x70..0x7F
                case 0x70: case 0x71: case 0x72: case 0x73:
                case 0x74: case 0x75: case 0x76: case 0x77:
                case 0x78: case 0x79: case 0x7A: case 0x7B:
                case 0x7C: case 0x7D: case 0x7E: case 0x7F:
                    return DecodeJccRel8(bus, baseAddr, ref length, op, segOv, repPrefix, lockPrefix);

                // Group 1 — immediate arithmetic 0x80..0x83.
                case 0x80: return DecodeGroup1(bus, baseAddr, ref length, op, byteOp: true, sxImm: false, segOv, repPrefix, lockPrefix);
                case 0x81: return DecodeGroup1(bus, baseAddr, ref length, op, byteOp: false, sxImm: false, segOv, repPrefix, lockPrefix);
                case 0x82: return DecodeGroup1(bus, baseAddr, ref length, op, byteOp: true, sxImm: false, segOv, repPrefix, lockPrefix);
                case 0x83: return DecodeGroup1(bus, baseAddr, ref length, op, byteOp: false, sxImm: true, segOv, repPrefix, lockPrefix);

                // 0x84 / 0x85 — TEST r/m, r.
                case 0x84: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Test, true, false, segOv, repPrefix, lockPrefix);
                case 0x85: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Test, false, false, segOv, repPrefix, lockPrefix);

                // 0x86 / 0x87 — XCHG r/m, r.
                case 0x86: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Xchg, true, false, segOv, repPrefix, lockPrefix);
                case 0x87: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Xchg, false, false, segOv, repPrefix, lockPrefix);

                // 0x88..0x8B — MOV r/m, r / MOV r, r/m.
                case 0x88: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Mov, true, false, segOv, repPrefix, lockPrefix);
                case 0x89: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Mov, false, false, segOv, repPrefix, lockPrefix);
                case 0x8A: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Mov, true, true, segOv, repPrefix, lockPrefix);
                case 0x8B: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Mov, false, true, segOv, repPrefix, lockPrefix);

                // 0x8C — MOV r/m16, sreg; 0x8E — MOV sreg, r/m16.
                case 0x8C: return DecodeMovSegRm(bus, baseAddr, ref length, op, regIsDest: false, segOv, repPrefix, lockPrefix);
                case 0x8E: return DecodeMovSegRm(bus, baseAddr, ref length, op, regIsDest: true, segOv, repPrefix, lockPrefix);

                // 0x8D — LEA r16, m16.
                case 0x8D: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Lea, false, true, segOv, repPrefix, lockPrefix);

                // 0x8F — POP r/m16 (Group 1A, only reg=0 legal — disassembled as plain POP).
                case 0x8F:
                    {
                        DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Pop,
                            OperandKind8086.ModRm16, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, m.Reg,
                            in m, 0, 0,
                            length);
                    }

                // 0x90 NOP.
                case 0x90: return ZeroOp(Mnemonic8086.Nop, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0x91..0x97 — XCHG AX, r16.
                case 0x91: case 0x92: case 0x93: case 0x94:
                case 0x95: case 0x96: case 0x97:
                    {
                        return new DecodedInstruction8086(
                            Mnemonic8086.Xchg,
                            OperandKind8086.AX, OperandKind8086.Reg16,
                            segOv, repPrefix, lockPrefix,
                            op, false, (byte)(op & 0x07),
                            default, 0, 0,
                            length);
                    }

                case 0x98: return ZeroOp(Mnemonic8086.Cbw, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0x99: return ZeroOp(Mnemonic8086.Cwd, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0x9A — CALL far direct (offset16, segment16).
                case 0x9A:
                    {
                        ushort offset = ReadWordAt(bus, baseAddr, ref length);
                        ushort segment = ReadWordAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.CallFar,
                            OperandKind8086.FarPtr, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, offset, segment,
                            length);
                    }

                case 0x9B: return ZeroOp(Mnemonic8086.Wait, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0x9C: return ZeroOp(Mnemonic8086.Pushf, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0x9D: return ZeroOp(Mnemonic8086.Popf, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0x9E: return ZeroOp(Mnemonic8086.Sahf, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0x9F: return ZeroOp(Mnemonic8086.Lahf, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0xA0..0xA3 — MOV accumulator <-> moffs.
                case 0xA0: return DecodeMovAccMoffs(bus, baseAddr, ref length, op, isStore: false, isByte: true, segOv, repPrefix, lockPrefix);
                case 0xA1: return DecodeMovAccMoffs(bus, baseAddr, ref length, op, isStore: false, isByte: false, segOv, repPrefix, lockPrefix);
                case 0xA2: return DecodeMovAccMoffs(bus, baseAddr, ref length, op, isStore: true, isByte: true, segOv, repPrefix, lockPrefix);
                case 0xA3: return DecodeMovAccMoffs(bus, baseAddr, ref length, op, isStore: true, isByte: false, segOv, repPrefix, lockPrefix);

                // 0xA4..0xA7, 0xAA..0xAF — string primitives.
                case 0xA4: return ZeroOp(Mnemonic8086.Movsb, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xA5: return ZeroOp(Mnemonic8086.Movsw, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xA6: return ZeroOp(Mnemonic8086.Cmpsb, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xA7: return ZeroOp(Mnemonic8086.Cmpsw, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xAA: return ZeroOp(Mnemonic8086.Stosb, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xAB: return ZeroOp(Mnemonic8086.Stosw, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xAC: return ZeroOp(Mnemonic8086.Lodsb, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xAD: return ZeroOp(Mnemonic8086.Lodsw, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xAE: return ZeroOp(Mnemonic8086.Scasb, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xAF: return ZeroOp(Mnemonic8086.Scasw, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0xA8 / 0xA9 — TEST AL/AX, imm.
                case 0xA8: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Test, true, segOv, repPrefix, lockPrefix);
                case 0xA9: return DecodeAccImm(bus, baseAddr, ref length, op, Mnemonic8086.Test, false, segOv, repPrefix, lockPrefix);

                // 0xB0..0xB7 — MOV r8, imm8.
                case 0xB0: case 0xB1: case 0xB2: case 0xB3:
                case 0xB4: case 0xB5: case 0xB6: case 0xB7:
                    {
                        byte imm = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Mov,
                            OperandKind8086.Reg8, OperandKind8086.Imm8,
                            segOv, repPrefix, lockPrefix,
                            op, true, (byte)(op & 0x07),
                            default, imm, 0,
                            length);
                    }

                // 0xB8..0xBF — MOV r16, imm16.
                case 0xB8: case 0xB9: case 0xBA: case 0xBB:
                case 0xBC: case 0xBD: case 0xBE: case 0xBF:
                    {
                        ushort imm = ReadWordAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Mov,
                            OperandKind8086.Reg16, OperandKind8086.Imm16,
                            segOv, repPrefix, lockPrefix,
                            op, false, (byte)(op & 0x07),
                            default, imm, 0,
                            length);
                    }

                // 0xC2 / 0xC3 — RET near (with / without imm16 stack-pop).
                case 0xC2:
                    {
                        ushort imm = ReadWordAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Ret,
                            OperandKind8086.Imm16, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, imm, 0,
                            length);
                    }
                case 0xC3: return ZeroOp(Mnemonic8086.Ret, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0xC4 / 0xC5 — LES / LDS r16, m32.
                case 0xC4: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Les, false, true, segOv, repPrefix, lockPrefix);
                case 0xC5: return DecodeAluRmR(bus, baseAddr, ref length, op, Mnemonic8086.Lds, false, true, segOv, repPrefix, lockPrefix);

                // 0xC6 / 0xC7 — MOV r/m, imm.
                case 0xC6:
                    {
                        DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                        byte imm = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Mov,
                            OperandKind8086.ModRm8, OperandKind8086.Imm8,
                            segOv, repPrefix, lockPrefix,
                            op, true, m.Reg,
                            in m, imm, 0,
                            length);
                    }
                case 0xC7:
                    {
                        DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                        ushort imm = ReadWordAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Mov,
                            OperandKind8086.ModRm16, OperandKind8086.Imm16,
                            segOv, repPrefix, lockPrefix,
                            op, false, m.Reg,
                            in m, imm, 0,
                            length);
                    }

                // 0xCA / 0xCB — RET far (with / without imm16 stack-pop).
                case 0xCA:
                    {
                        ushort imm = ReadWordAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.RetFar,
                            OperandKind8086.Imm16, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, imm, 0,
                            length);
                    }
                case 0xCB: return ZeroOp(Mnemonic8086.RetFar, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0xCC / 0xCD / 0xCE / 0xCF — INT 3 / INT imm8 / INTO / IRET.
                case 0xCC: return ZeroOp(Mnemonic8086.Int3, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xCD:
                    {
                        byte vec = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Int,
                            OperandKind8086.Imm8, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, true, 0,
                            default, vec, 0,
                            length);
                    }
                case 0xCE: return ZeroOp(Mnemonic8086.Into, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xCF: return ZeroOp(Mnemonic8086.Iret, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0xC0 / 0xC1 — Group 2 shift / rotate by imm8 (80186+).
                case 0xC0: return DecodeGroup2(bus, baseAddr, ref length, op, isByte: true, useCl: false, segOv, repPrefix, lockPrefix);
                case 0xC1: return DecodeGroup2(bus, baseAddr, ref length, op, isByte: false, useCl: false, segOv, repPrefix, lockPrefix);

                // 0xC8 — ENTER imm16, imm8 (80186+): frame size, then nesting level. The
                // frame size goes in Imm, the level in FarSegment (the formatter prints both).
                case 0xC8:
                    {
                        ushort frameSize = ReadWordAt(bus, baseAddr, ref length);
                        byte level = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Enter,
                            OperandKind8086.None, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, frameSize, level,
                            length);
                    }

                // 0xC9 — LEAVE (80186+).
                case 0xC9: return ZeroOp(Mnemonic8086.Leave, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0xD0..0xD3 — Group 2 shift / rotate.
                case 0xD0: return DecodeGroup2(bus, baseAddr, ref length, op, isByte: true, useCl: false, segOv, repPrefix, lockPrefix);
                case 0xD1: return DecodeGroup2(bus, baseAddr, ref length, op, isByte: false, useCl: false, segOv, repPrefix, lockPrefix);
                case 0xD2: return DecodeGroup2(bus, baseAddr, ref length, op, isByte: true, useCl: true, segOv, repPrefix, lockPrefix);
                case 0xD3: return DecodeGroup2(bus, baseAddr, ref length, op, isByte: false, useCl: true, segOv, repPrefix, lockPrefix);

                // 0xD4 / 0xD5 — AAM / AAD imm8.
                case 0xD4:
                    {
                        byte imm = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Aam,
                            OperandKind8086.Imm8, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, true, 0,
                            default, imm, 0,
                            length);
                    }
                case 0xD5:
                    {
                        byte imm = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Aad,
                            OperandKind8086.Imm8, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, true, 0,
                            default, imm, 0,
                            length);
                    }

                case 0xD7: return ZeroOp(Mnemonic8086.Xlat, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0xD8..0xDF — ESC (FPU passthrough).
                case 0xD8: case 0xD9: case 0xDA: case 0xDB:
                case 0xDC: case 0xDD: case 0xDE: case 0xDF:
                    {
                        // ESC consumes a ModR/M but does not use the operand; we
                        // still decode it so the disassembler's length is correct.
                        DecodedModRm mEsc = DecodeModRm(bus, baseAddr, ref length, out _);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Esc,
                            OperandKind8086.Imm8, OperandKind8086.ModRm16,
                            segOv, repPrefix, lockPrefix,
                            op, false, mEsc.Reg,
                            in mEsc, (byte)(op & 0x07), 0,
                            length);
                    }

                // 0xE0..0xE3 — LOOPNE / LOOPE / LOOP / JCXZ — rel8 short jumps.
                case 0xE0: return DecodeJccRel8Like(bus, baseAddr, ref length, op, Mnemonic8086.Loopne, segOv, repPrefix, lockPrefix);
                case 0xE1: return DecodeJccRel8Like(bus, baseAddr, ref length, op, Mnemonic8086.Loope, segOv, repPrefix, lockPrefix);
                case 0xE2: return DecodeJccRel8Like(bus, baseAddr, ref length, op, Mnemonic8086.Loop, segOv, repPrefix, lockPrefix);
                case 0xE3: return DecodeJccRel8Like(bus, baseAddr, ref length, op, Mnemonic8086.Jcxz, segOv, repPrefix, lockPrefix);

                // 0xE4 / 0xE5 / 0xE6 / 0xE7 — IN/OUT imm8.
                case 0xE4:
                    {
                        byte port = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.In,
                            OperandKind8086.AL, OperandKind8086.Imm8,
                            segOv, repPrefix, lockPrefix,
                            op, true, 0,
                            default, port, 0,
                            length);
                    }
                case 0xE5:
                    {
                        byte port = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.In,
                            OperandKind8086.AX, OperandKind8086.Imm8,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, port, 0,
                            length);
                    }
                case 0xE6:
                    {
                        byte port = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Out,
                            OperandKind8086.Imm8, OperandKind8086.AL,
                            segOv, repPrefix, lockPrefix,
                            op, true, 0,
                            default, port, 0,
                            length);
                    }
                case 0xE7:
                    {
                        byte port = ReadAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Out,
                            OperandKind8086.Imm8, OperandKind8086.AX,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, port, 0,
                            length);
                    }

                // 0xE8 — CALL near rel16; 0xE9 — JMP near rel16; 0xEA — JMP far;
                // 0xEB — JMP short rel8.
                case 0xE8:
                    {
                        short rel = (short)ReadWordAt(bus, baseAddr, ref length);
                        ushort target = (ushort)(length + rel); // relative to next IP within decoded window
                        return new DecodedInstruction8086(
                            Mnemonic8086.Call,
                            OperandKind8086.Rel16, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, target, 0,
                            length);
                    }
                case 0xE9:
                    {
                        short rel = (short)ReadWordAt(bus, baseAddr, ref length);
                        ushort target = (ushort)(length + rel);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Jmp,
                            OperandKind8086.Rel16, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, target, 0,
                            length);
                    }
                case 0xEA:
                    {
                        ushort offset = ReadWordAt(bus, baseAddr, ref length);
                        ushort segment = ReadWordAt(bus, baseAddr, ref length);
                        return new DecodedInstruction8086(
                            Mnemonic8086.JmpFar,
                            OperandKind8086.FarPtr, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, offset, segment,
                            length);
                    }
                case 0xEB:
                    {
                        sbyte rel = (sbyte)ReadAt(bus, baseAddr, ref length);
                        ushort target = (ushort)(length + rel);
                        return new DecodedInstruction8086(
                            Mnemonic8086.Jmp,
                            OperandKind8086.Rel8, OperandKind8086.None,
                            segOv, repPrefix, lockPrefix,
                            op, false, 0,
                            default, target, 0,
                            length);
                    }

                // 0xEC / 0xED / 0xEE / 0xEF — IN/OUT DX.
                case 0xEC:
                    return new DecodedInstruction8086(
                        Mnemonic8086.In,
                        OperandKind8086.AL, OperandKind8086.DX,
                        segOv, repPrefix, lockPrefix,
                        op, true, 0,
                        default, 0, 0,
                        length);
                case 0xED:
                    return new DecodedInstruction8086(
                        Mnemonic8086.In,
                        OperandKind8086.AX, OperandKind8086.DX,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0,
                        default, 0, 0,
                        length);
                case 0xEE:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Out,
                        OperandKind8086.DX, OperandKind8086.AL,
                        segOv, repPrefix, lockPrefix,
                        op, true, 0,
                        default, 0, 0,
                        length);
                case 0xEF:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Out,
                        OperandKind8086.DX, OperandKind8086.AX,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0,
                        default, 0, 0,
                        length);

                // 0xF4 / 0xF5 / 0xF8..0xFD — single-byte flag / halt opcodes.
                case 0xF4: return ZeroOp(Mnemonic8086.Hlt, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xF5: return ZeroOp(Mnemonic8086.Cmc, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xF8: return ZeroOp(Mnemonic8086.Clc, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xF9: return ZeroOp(Mnemonic8086.Stc, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xFA: return ZeroOp(Mnemonic8086.Cli, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xFB: return ZeroOp(Mnemonic8086.Sti, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xFC: return ZeroOp(Mnemonic8086.Cld, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);
                case 0xFD: return ZeroOp(Mnemonic8086.Std, OperandKind8086.None, op, segOv, repPrefix, lockPrefix, length);

                // 0xF6 / 0xF7 — Group 3 — TEST/NOT/NEG/MUL/IMUL/DIV/IDIV.
                case 0xF6: return DecodeGroup3(bus, baseAddr, ref length, op, isByte: true, segOv, repPrefix, lockPrefix);
                case 0xF7: return DecodeGroup3(bus, baseAddr, ref length, op, isByte: false, segOv, repPrefix, lockPrefix);

                // 0xFE — Group 4 — INC/DEC r/m8.
                case 0xFE: return DecodeGroup45(bus, baseAddr, ref length, op, isByte: true, segOv, repPrefix, lockPrefix);
                // 0xFF — Group 5 — INC/DEC/CALL/JMP/PUSH r/m16.
                case 0xFF: return DecodeGroup45(bus, baseAddr, ref length, op, isByte: false, segOv, repPrefix, lockPrefix);

                // 0x0F — two-byte instruction escape (80286+).
                // Phase B-2 (2026-05-18) routes the second byte to per-family
                // decoders for the secondary opcodes that have execution
                // handlers wired today: Group 6 (80286), Jcc-near + SETcc +
                // MOVZX/MOVSX (80386), CPUID + BSWAP (80486). Unknown second
                // bytes still render as 'db 0x0F, 0xXX' so newly-added
                // execution handlers without a matching decoder branch are
                // unambiguous in the listing.
                case 0x0F:
                    return DecodeTwoByteEscape(bus, baseAddr, ref length, segOv, repPrefix, lockPrefix);

                // ── 80186+ Primary disasm gap closeout — Phase B-12 ───
                // These execution handlers were wired in Wave 4.5b but the
                // disassembler still rendered them as 'db 0xNN'. On 8086 /
                // 8088 the SAME byte positions were Jcc/RET aliases — the
                // disassembler renders what was encoded, so on a real
                // 8086 binary these would still want to render as the
                // alias form, but since the DispatchTable filter is the
                // CpuLevel gate at EXECUTION time, the disasm here
                // unconditionally picks the 80186+ mnemonic. A 8086-mode
                // disasm path could fork later if needed.

                case 0x60:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Pusha, OperandKind8086.None, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0, default, 0, 0, length);
                case 0x61:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Popa, OperandKind8086.None, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0, default, 0, 0, length);
                case 0x62:
                {
                    DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                    return new DecodedInstruction8086(
                        Mnemonic8086.Bound, OperandKind8086.Reg16, OperandKind8086.ModRm16,
                        segOv, repPrefix, lockPrefix,
                        op, false, m.Reg,
                        in m, 0, 0, length);
                }
                case 0x68:  // PUSH imm16
                {
                    ushort imm = ReadWordAt(bus, baseAddr, ref length);
                    return new DecodedInstruction8086(
                        Mnemonic8086.Push, OperandKind8086.Imm16, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0, default, imm, 0, length);
                }
                case 0x6A:  // PUSH imm8 (sign-extended)
                {
                    sbyte rel = (sbyte)ReadAt(bus, baseAddr, ref length);
                    return new DecodedInstruction8086(
                        Mnemonic8086.Push, OperandKind8086.Imm8Sx, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0, default, (ushort)(short)rel, 0, length);
                }
                case 0x69:  // IMUL r16, r/m16, imm16
                {
                    DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                    ushort imm = ReadWordAt(bus, baseAddr, ref length);
                    return new DecodedInstruction8086(
                        Mnemonic8086.Imul, OperandKind8086.Reg16, OperandKind8086.ModRm16,
                        segOv, repPrefix, lockPrefix,
                        op, false, m.Reg,
                        in m, imm, 0, length);
                }
                case 0x6B:  // IMUL r16, r/m16, imm8 (sign-extended)
                {
                    DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                    sbyte imm = (sbyte)ReadAt(bus, baseAddr, ref length);
                    return new DecodedInstruction8086(
                        Mnemonic8086.Imul, OperandKind8086.Reg16, OperandKind8086.ModRm16,
                        segOv, repPrefix, lockPrefix,
                        op, false, m.Reg,
                        in m, (ushort)(short)imm, 0, length);
                }
                case 0x6C:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Insb, OperandKind8086.None, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, true, 0, default, 0, 0, length);
                case 0x6D:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Insw, OperandKind8086.None, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0, default, 0, 0, length);
                case 0x6E:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Outsb, OperandKind8086.None, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, true, 0, default, 0, 0, length);
                case 0x6F:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Outsw, OperandKind8086.None, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0, default, 0, 0, length);

                // 0xF1 — ICEBP (80386+; Phase B-11). One-byte INT 1 alias.
                // On 8086/186/286 this slot was undocumented / unused;
                // from 80386 it's documented as the in-circuit-emulator
                // breakpoint.
                case 0xF1:
                    return new DecodedInstruction8086(
                        Mnemonic8086.Icebp, OperandKind8086.None, OperandKind8086.None,
                        segOv, repPrefix, lockPrefix,
                        op, false, 0,
                        default, 0, 0,
                        length);

                // 0x63 — ARPL r/m16, r16 (80286+; Phase B-10). On 8086 this
                // primary slot was OpInvalid; from 80286 it's ARPL.
                case 0x63:
                {
                    DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                    return new DecodedInstruction8086(
                        Mnemonic8086.Arpl, OperandKind8086.ModRm16, OperandKind8086.Reg16,
                        segOv, repPrefix, lockPrefix,
                        op, false, m.Reg,
                        in m, 0, 0,
                        length);
                }

                default:
                    return DecodedInstruction8086.InvalidByte(op);
            }
        }

        // ── Convenience builders ─────────────────────────────────────────

        /// <summary>Build a zero-operand or single-implicit-operand decode (NOP, CBW, PUSH ES, etc.).</summary>
        private static DecodedInstruction8086 ZeroOp(
            Mnemonic8086 mn, OperandKind8086 op1,
            byte opcode, sbyte segOv, byte repPrefix, bool lockPrefix, byte length)
            => new DecodedInstruction8086(
                mn, op1, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                opcode, false, 0,
                default, 0, 0,
                length);

        /// <summary>Build a single-register-operand decode (PUSH AX, INC BX, etc.).</summary>
        private static DecodedInstruction8086 SingleReg16(
            Mnemonic8086 mn, byte regIndex,
            byte opcode, sbyte segOv, byte repPrefix, bool lockPrefix, byte length)
            => new DecodedInstruction8086(
                mn, OperandKind8086.Reg16, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                opcode, false, regIndex,
                default, 0, 0,
                length);

        // ── Family-level decoders ────────────────────────────────────────

        /// <summary>
        /// Decode the regular ALU r/m vs r form. <paramref name="regIsDest"/>
        /// flips the operand order so 0x88 (MOV r/m,r) becomes "r/m, r" and
        /// 0x8A (MOV r,r/m) becomes "r, r/m".
        /// </summary>
        private static DecodedInstruction8086 DecodeAluRmR(
            CodeBytes bus, uint baseAddr, ref byte length,
            byte opcode, Mnemonic8086 mn, bool isByte, bool regIsDest,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
            OperandKind8086 rmKind = isByte ? OperandKind8086.ModRm8 : OperandKind8086.ModRm16;
            OperandKind8086 regKind = isByte ? OperandKind8086.Reg8 : OperandKind8086.Reg16;
            OperandKind8086 op1 = regIsDest ? regKind : rmKind;
            OperandKind8086 op2 = regIsDest ? rmKind : regKind;

            return new DecodedInstruction8086(
                mn, op1, op2,
                segOv, repPrefix, lockPrefix,
                opcode, isByte, m.Reg,
                in m, 0, 0,
                length);
        }

        /// <summary>Decode an accumulator-vs-immediate form (ADD AL, imm8 / ADD AX, imm16 / etc.).</summary>
        private static DecodedInstruction8086 DecodeAccImm(
            CodeBytes bus, uint baseAddr, ref byte length,
            byte opcode, Mnemonic8086 mn, bool isByte,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            ushort imm;
            OperandKind8086 immKind;
            OperandKind8086 accKind;
            if (isByte)
            {
                imm = ReadAt(bus, baseAddr, ref length);
                immKind = OperandKind8086.Imm8;
                accKind = OperandKind8086.AL;
            }
            else
            {
                imm = ReadWordAt(bus, baseAddr, ref length);
                immKind = OperandKind8086.Imm16;
                accKind = OperandKind8086.AX;
            }

            return new DecodedInstruction8086(
                mn, accKind, immKind,
                segOv, repPrefix, lockPrefix,
                opcode, isByte, 0,
                default, imm, 0,
                length);
        }

        /// <summary>Decode the MOV r/m16, sreg or MOV sreg, r/m16 form. The ModR/M reg field is the segment register index.</summary>
        private static DecodedInstruction8086 DecodeMovSegRm(
            CodeBytes bus, uint baseAddr, ref byte length, byte opcode,
            bool regIsDest, sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
            OperandKind8086 op1 = regIsDest ? OperandKind8086.Seg : OperandKind8086.ModRm16;
            OperandKind8086 op2 = regIsDest ? OperandKind8086.ModRm16 : OperandKind8086.Seg;
            return new DecodedInstruction8086(
                Mnemonic8086.Mov, op1, op2,
                segOv, repPrefix, lockPrefix,
                opcode, false, m.Reg,
                in m, 0, 0,
                length);
        }

        /// <summary>Decode MOV AL/AX, moffs or MOV moffs, AL/AX.</summary>
        private static DecodedInstruction8086 DecodeMovAccMoffs(
            CodeBytes bus, uint baseAddr, ref byte length, byte opcode,
            bool isStore, bool isByte,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            ushort offset = ReadWordAt(bus, baseAddr, ref length);
            OperandKind8086 moKind = isByte ? OperandKind8086.Moffs8 : OperandKind8086.Moffs16;
            OperandKind8086 accKind = isByte ? OperandKind8086.AL : OperandKind8086.AX;
            OperandKind8086 op1 = isStore ? moKind : accKind;
            OperandKind8086 op2 = isStore ? accKind : moKind;
            return new DecodedInstruction8086(
                Mnemonic8086.Mov, op1, op2,
                segOv, repPrefix, lockPrefix,
                opcode, isByte, 0,
                default, offset, 0,
                length);
        }

        /// <summary>Decode a Jcc rel8 — opcode low nibble selects the condition. Resolves the target to an absolute IP-relative ushort.</summary>
        private static DecodedInstruction8086 DecodeJccRel8(
            CodeBytes bus, uint baseAddr, ref byte length, byte opcode,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            sbyte rel = (sbyte)ReadAt(bus, baseAddr, ref length);
            ushort target = (ushort)(length + rel);
            // Map the low nibble to the conditional mnemonic per Intel manual §3.7.5.
            Mnemonic8086 mn = (opcode & 0x0F) switch
            {
                0x0 => Mnemonic8086.Jo,
                0x1 => Mnemonic8086.Jno,
                0x2 => Mnemonic8086.Jb,    // also JNAE/JC
                0x3 => Mnemonic8086.Jae,   // also JNB/JNC
                0x4 => Mnemonic8086.Je,    // also JZ
                0x5 => Mnemonic8086.Jne,   // also JNZ
                0x6 => Mnemonic8086.Jbe,   // also JNA
                0x7 => Mnemonic8086.Ja,    // also JNBE
                0x8 => Mnemonic8086.Js,
                0x9 => Mnemonic8086.Jns,
                0xA => Mnemonic8086.Jp,    // also JPE
                0xB => Mnemonic8086.Jnp,   // also JPO
                0xC => Mnemonic8086.Jl,    // also JNGE
                0xD => Mnemonic8086.Jge,   // also JNL
                0xE => Mnemonic8086.Jle,   // also JNG
                _   => Mnemonic8086.Jg,    // 0xF, also JNLE
            };
            return new DecodedInstruction8086(
                mn,
                OperandKind8086.Rel8, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                opcode, true, 0,
                default, target, 0,
                length);
        }

        /// <summary>Helper for LOOP/LOOPE/LOOPNE/JCXZ — same rel8 shape, fixed mnemonic.</summary>
        private static DecodedInstruction8086 DecodeJccRel8Like(
            CodeBytes bus, uint baseAddr, ref byte length, byte opcode, Mnemonic8086 mn,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            sbyte rel = (sbyte)ReadAt(bus, baseAddr, ref length);
            ushort target = (ushort)(length + rel);
            return new DecodedInstruction8086(
                mn,
                OperandKind8086.Rel8, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                opcode, true, 0,
                default, target, 0,
                length);
        }

        /// <summary>Group 1 immediate arithmetic dispatch — ModR/M reg field selects ADD/OR/ADC/SBB/AND/SUB/XOR/CMP.</summary>
        private static DecodedInstruction8086 DecodeGroup1(
            CodeBytes bus, uint baseAddr, ref byte length, byte opcode,
            bool byteOp, bool sxImm,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
            Mnemonic8086 mn = m.Reg switch
            {
                0 => Mnemonic8086.Add,
                1 => Mnemonic8086.Or,
                2 => Mnemonic8086.Adc,
                3 => Mnemonic8086.Sbb,
                4 => Mnemonic8086.And,
                5 => Mnemonic8086.Sub,
                6 => Mnemonic8086.Xor,
                _ => Mnemonic8086.Cmp,
            };
            ushort imm;
            OperandKind8086 immKind;
            OperandKind8086 rmKind = byteOp ? OperandKind8086.ModRm8 : OperandKind8086.ModRm16;

            if (byteOp)
            {
                imm = ReadAt(bus, baseAddr, ref length);
                immKind = OperandKind8086.Imm8;
            }
            else if (sxImm)
            {
                // 0x83: imm8 sign-extended to imm16 — present the kind so the
                // disassembler renders the value as the sign-extended word.
                sbyte sx = (sbyte)ReadAt(bus, baseAddr, ref length);
                imm = (ushort)sx;
                immKind = OperandKind8086.Imm8Sx;
            }
            else
            {
                imm = ReadWordAt(bus, baseAddr, ref length);
                immKind = OperandKind8086.Imm16;
            }

            return new DecodedInstruction8086(
                mn, rmKind, immKind,
                segOv, repPrefix, lockPrefix,
                opcode, byteOp, m.Reg,
                in m, imm, 0,
                length);
        }

        /// <summary>Group 2 shift / rotate — ModR/M reg selects ROL/ROR/RCL/RCR/SHL/SHR/(SETMO?)/SAR. Source operand is "1" or "cl" depending on the opcode.</summary>
        private static DecodedInstruction8086 DecodeGroup2(
            CodeBytes bus, uint baseAddr, ref byte length, byte opcode,
            bool isByte, bool useCl,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
            Mnemonic8086 mn = m.Reg switch
            {
                0 => Mnemonic8086.Rol,
                1 => Mnemonic8086.Ror,
                2 => Mnemonic8086.Rcl,
                3 => Mnemonic8086.Rcr,
                4 => Mnemonic8086.Shl,    // alias SAL
                5 => Mnemonic8086.Shr,
                6 => Mnemonic8086.Shl,    // SETMO alias on 8086 — render as SHL
                _ => Mnemonic8086.Sar,
            };
            OperandKind8086 rmKind = isByte ? OperandKind8086.ModRm8 : OperandKind8086.ModRm16;
            // 0xC0 / 0xC1 (80186+): the count is an imm8 after the ModR/M bytes
            // (i486 Programmer's Reference Manual, "RCL/RCR/ROL/ROR" and "SAL/SAR/SHL/SHR":
            // C0 /n ib and C1 /n ib).
            uint count = 0;
            OperandKind8086 srcKind;
            if (opcode == 0xC0 || opcode == 0xC1)
            {
                count = ReadAt(bus, baseAddr, ref length);
                srcKind = OperandKind8086.Imm8;
            }
            else
            {
                srcKind = useCl ? OperandKind8086.CL : OperandKind8086.One;
            }
            return new DecodedInstruction8086(
                mn, rmKind, srcKind,
                segOv, repPrefix, lockPrefix,
                opcode, isByte, m.Reg,
                in m, count, 0,
                length);
        }

        /// <summary>Group 3 — TEST/NOT/NEG/MUL/IMUL/DIV/IDIV. reg=0 takes an immediate (TEST); reg=2..7 take no extra operand bytes.</summary>
        private static DecodedInstruction8086 DecodeGroup3(
            CodeBytes bus, uint baseAddr, ref byte length, byte opcode,
            bool isByte, sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
            OperandKind8086 rmKind = isByte ? OperandKind8086.ModRm8 : OperandKind8086.ModRm16;

            if (m.Reg == 0)
            {
                // TEST r/m, imm — immediate of native operand size.
                ushort imm;
                OperandKind8086 immKind;
                if (isByte)
                {
                    imm = ReadAt(bus, baseAddr, ref length);
                    immKind = OperandKind8086.Imm8;
                }
                else
                {
                    imm = ReadWordAt(bus, baseAddr, ref length);
                    immKind = OperandKind8086.Imm16;
                }
                return new DecodedInstruction8086(
                    Mnemonic8086.Test, rmKind, immKind,
                    segOv, repPrefix, lockPrefix,
                    opcode, isByte, m.Reg,
                    in m, imm, 0,
                    length);
            }

            Mnemonic8086 mn = m.Reg switch
            {
                2 => Mnemonic8086.Not,
                3 => Mnemonic8086.Neg,
                4 => Mnemonic8086.Mul,
                5 => Mnemonic8086.Imul,
                6 => Mnemonic8086.Div,
                7 => Mnemonic8086.Idiv,
                _ => Mnemonic8086.Invalid,    // reg==1 is reserved on real 8086
            };
            return new DecodedInstruction8086(
                mn, rmKind, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                opcode, isByte, m.Reg,
                in m, 0, 0,
                length);
        }

        /// <summary>Group 4 (0xFE byte) / Group 5 (0xFF word) — INC/DEC and (Group-5 only) CALL/JMP/PUSH variants.</summary>
        private static DecodedInstruction8086 DecodeGroup45(
            CodeBytes bus, uint baseAddr, ref byte length, byte opcode,
            bool isByte, sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
            OperandKind8086 rmKind = isByte ? OperandKind8086.ModRm8 : OperandKind8086.ModRm16;
            Mnemonic8086 mn;

            if (isByte)
            {
                mn = m.Reg switch
                {
                    0 => Mnemonic8086.Inc,
                    1 => Mnemonic8086.Dec,
                    _ => Mnemonic8086.Invalid,
                };
            }
            else
            {
                mn = m.Reg switch
                {
                    0 => Mnemonic8086.Inc,
                    1 => Mnemonic8086.Dec,
                    2 => Mnemonic8086.Call,
                    3 => Mnemonic8086.CallFar,
                    4 => Mnemonic8086.Jmp,
                    5 => Mnemonic8086.JmpFar,
                    6 => Mnemonic8086.Push,
                    _ => Mnemonic8086.Invalid,
                };
            }

            return new DecodedInstruction8086(
                mn, rmKind, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                opcode, isByte, m.Reg,
                in m, 0, 0,
                length);
        }

        // ── 0x0F two-byte escape decode (Phase B-2, 2026-05-18) ──────────
        //
        // Routes the second opcode byte to the right per-family decoder
        // for everything the package wires execution handlers for today:
        //
        //   0x00      → Group 6 (SLDT / STR / LLDT / LTR / VERR / VERW)   — 80286+
        //   0x80..8F  → Jcc near rel16 / rel32                             — 80386+
        //   0x90..9F  → SETcc r/m8                                          — 80386+
        //   0xA2      → CPUID                                               — 80486+
        //   0xB6/B7   → MOVZX r16/32, r/m8 — MOVZX r32, r/m16              — 80386+
        //   0xBE/BF   → MOVSX r16/32, r/m8 — MOVSX r32, r/m16              — 80386+
        //   0xC8..CF  → BSWAP r32                                           — 80486+
        //
        // Unknown second bytes fall through to a length-2 Invalid decode
        // so the disassembler still emits "db 0x0F, 0xXX" — matching the
        // pre-Phase-B-2 behaviour for unimplemented secondary opcodes.
        // The decoder is CpuLevel-agnostic; whether a given encoding
        // actually executes is controlled by the DispatchTable filter
        // (which sets unsupported slots to OpInvalid). The disassembler
        // renders what was encoded; CpuLevel gating is an execution
        // concern, not a presentation one.

        private static DecodedInstruction8086 DecodeTwoByteEscape(
            CodeBytes bus, uint baseAddr, ref byte length,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            byte op2 = ReadAt(bus, baseAddr, ref length);

            // Group 6 — 0x0F 0x00 — ModR/M.reg selects sub-op.
            if (op2 == 0x00)
            {
                return DecodeGroup6(bus, baseAddr, ref length, op2, segOv, repPrefix, lockPrefix);
            }

            // Group 7 — 0x0F 0x01 — ModR/M.reg selects sub-op (Phase B-5).
            if (op2 == 0x01)
            {
                return DecodeGroup7(bus, baseAddr, ref length, op2, segOv, repPrefix, lockPrefix);
            }

            // LOADALL286 / LOADALL386 — 0x0F 0x05 / 0x0F 0x07 — Phase B-11.
            // Both encodings carry zero operands (the source memory is
            // implicit — fixed address for 286, [ES:EDI] for 386).
            if (op2 == 0x05 || op2 == 0x07)
            {
                return new DecodedInstruction8086(
                    Mnemonic8086.Loadall, OperandKind8086.None, OperandKind8086.None,
                    segOv, repPrefix, lockPrefix,
                    op2, false, 0,
                    default, 0, 0,
                    length);
            }

            // 80286 cleanup — LAR / LSL / CLTS — 0x0F 0x02 / 0x03 / 0x06 (Phase B-10).
            if (op2 == 0x02 || op2 == 0x03)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                Mnemonic8086 mn = op2 == 0x02 ? Mnemonic8086.Lar : Mnemonic8086.Lsl;
                return new DecodedInstruction8086(
                    mn, OperandKind8086.Reg16, OperandKind8086.ModRm16,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, 0, 0,
                    length);
            }
            if (op2 == 0x06)
            {
                return new DecodedInstruction8086(
                    Mnemonic8086.Clts, OperandKind8086.None, OperandKind8086.None,
                    segOv, repPrefix, lockPrefix,
                    op2, false, 0,
                    default, 0, 0,
                    length);
            }

            // MOV r, CRn / DRn / TRn — 0x0F 0x20..0x26 — Phase B-9 (80386+, TR on 80486+).
            // ModR/M.mod is ignored (see ModRm.DecodeRegister); reg field selects the special
            // register; rm field is the GPR. Disassembler renders as "mov cr0, eax" /
            // "mov eax, cr0" / etc. — Reg32 paired with ControlReg/DebugReg/TestReg.
            if (op2 == 0x20 || op2 == 0x21 || op2 == 0x22 || op2 == 0x23 || op2 == 0x24 || op2 == 0x26)
            {
                byte modRm = ReadAt(bus, baseAddr, ref length);
                DecodedModRm m = new DecodedModRm(0b11, (byte)((modRm >> 3) & 0x7), (byte)(modRm & 0x7), 0, 0, isRegister: true);
                bool toGpr = op2 == 0x20 || op2 == 0x21 || op2 == 0x24;
                OperandKind8086 special = op2 switch
                {
                    0x20 or 0x22 => OperandKind8086.ControlReg,
                    0x21 or 0x23 => OperandKind8086.DebugReg,
                    _            => OperandKind8086.TestReg,    // 0x24 / 0x26
                };
                // For MOV GPR <- special, the disassembler emits "mov eax, cr0":
                //   Op1 = Reg32 (rm), Op2 = ControlReg (reg field).
                // For MOV special <- GPR, the order flips:
                //   Op1 = ControlReg (reg field), Op2 = Reg32 (rm).
                OperandKind8086 op1 = toGpr ? OperandKind8086.Reg32 : special;
                OperandKind8086 op2Kind = toGpr ? special : OperandKind8086.Reg32;
                // RegIndex stores the SPECIAL register index (CRn/DRn/TRn);
                // the GPR index is in m.Rm. The renderer reads RegIndex for
                // the cr/dr/tr operand and Rm via the FormatOperand path.
                // We pack both into the struct by using RegIndex for the
                // *special* register selector; the GPR slot is rendered from
                // m.Rm via the existing ModRm-aware code-path. Since we use
                // OperandKind8086.Reg32 (not ModRm32) for the GPR, the
                // formatter actually reads RegIndex — wrong here. To work
                // around without inventing a new operand kind, pin Rm into
                // RegIndex when emitting Reg32 and stash the special index
                // in a high bit of RegIndex isn't safe either. Simplest fix:
                // ALWAYS set RegIndex = m.Rm so the Reg32 slot renders the
                // GPR correctly, and emit the special operand via a small
                // shim mnemonic-render path keyed off ControlReg/DebugReg/
                // TestReg below — those operand-kind formatter cases read
                // a separate "special index" we'll bring in via FarSegment
                // (reused as a 16-bit "special register index" carrier since
                // no MOV-CR/DR/TR encoding uses FarSegment).
                return new DecodedInstruction8086(
                    Mnemonic8086.Mov, op1, op2Kind,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Rm,                      // RegIndex = GPR index (Rm)
                    in m, 0, (ushort)m.Reg,                // FarSegment = special reg index (Reg)
                    length);
            }

            // FS / GS PUSH / POP — 0x0F 0xA0 / 0xA1 / 0xA8 / 0xA9 — Phase B-8.
            if (op2 == 0xA0 || op2 == 0xA1 || op2 == 0xA8 || op2 == 0xA9)
            {
                bool isPush = (op2 & 0x01) == 0;         // 0xA0/A8 = PUSH, 0xA1/A9 = POP
                OperandKind8086 segKind = (op2 & 0x08) != 0 ? OperandKind8086.GS : OperandKind8086.FS;
                Mnemonic8086 mn = isPush ? Mnemonic8086.Push : Mnemonic8086.Pop;
                return new DecodedInstruction8086(
                    mn, segKind, OperandKind8086.None,
                    segOv, repPrefix, lockPrefix,
                    op2, false, 0,
                    default, 0, 0,
                    length);
            }

            // LSS / LFS / LGS — 0x0F 0xB2 / 0xB4 / 0xB5 — Phase B-8.
            if (op2 == 0xB2 || op2 == 0xB4 || op2 == 0xB5)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                Mnemonic8086 mn = op2 switch
                {
                    0xB2 => Mnemonic8086.Lss,
                    0xB4 => Mnemonic8086.Lfs,
                    _    => Mnemonic8086.Lgs,
                };
                return new DecodedInstruction8086(
                    mn, OperandKind8086.Reg16, OperandKind8086.ModRm16,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, 0, 0,
                    length);
            }

            // INVD / WBINVD — 0x0F 0x08 / 0x09 — zero-operand cache ops (Phase B-7, 80486+).
            if (op2 == 0x08 || op2 == 0x09)
            {
                Mnemonic8086 mn = op2 == 0x08 ? Mnemonic8086.Invd : Mnemonic8086.Wbinvd;
                return new DecodedInstruction8086(
                    mn, OperandKind8086.None, OperandKind8086.None,
                    segOv, repPrefix, lockPrefix,
                    op2, false, 0,
                    default, 0, 0,
                    length);
            }

            // Jcc near — 0x0F 0x80..0x8F — rel16 (or rel32 under 0x66, not yet plumbed).
            if (op2 >= 0x80 && op2 <= 0x8F)
            {
                ushort rel16 = ReadWordAt(bus, baseAddr, ref length);
                Mnemonic8086 jccMn = JccCondMnemonic((byte)(op2 & 0x0F));
                // Resolve to absolute target relative to the END of this
                // instruction. The disassembler renders Rel16 as
                // (pc + Imm) & 0xFFFF, where `pc` is the START of the
                // instruction — so we store (length + rel16) here. That
                // mirrors the 0x70..0x7F Jcc-short path (DecodeRel8).
                ushort target = (ushort)(length + (short)rel16);
                return new DecodedInstruction8086(
                    jccMn, OperandKind8086.Rel16, OperandKind8086.None,
                    segOv, repPrefix, lockPrefix,
                    op2, false, 0,
                    default, target, 0,
                    length);
            }

            // SETcc — 0x0F 0x90..0x9F — ModR/M r/m8; reg field unused.
            if (op2 >= 0x90 && op2 <= 0x9F)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                Mnemonic8086 setMn = SetccCondMnemonic((byte)(op2 & 0x0F));
                return new DecodedInstruction8086(
                    setMn, OperandKind8086.ModRm8, OperandKind8086.None,
                    segOv, repPrefix, lockPrefix,
                    op2, true, m.Reg,
                    in m, 0, 0,
                    length);
            }

            // CPUID — 0x0F 0xA2 — zero operands.
            if (op2 == 0xA2)
            {
                return new DecodedInstruction8086(
                    Mnemonic8086.Cpuid, OperandKind8086.None, OperandKind8086.None,
                    segOv, repPrefix, lockPrefix,
                    op2, false, 0,
                    default, 0, 0,
                    length);
            }

            // MOVZX / MOVSX — 0x0F 0xB6/B7/BE/BF — ModR/M r/m8 (B6/BE) or r/m16 (B7/BF).
            if (op2 == 0xB6 || op2 == 0xBE)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                Mnemonic8086 mn = op2 == 0xB6 ? Mnemonic8086.Movzx : Mnemonic8086.Movsx;
                return new DecodedInstruction8086(
                    mn, OperandKind8086.Reg16, OperandKind8086.ModRm8,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, 0, 0,
                    length);
            }
            if (op2 == 0xB7 || op2 == 0xBF)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                Mnemonic8086 mn = op2 == 0xB7 ? Mnemonic8086.Movzx : Mnemonic8086.Movsx;
                // Destination is 32-bit (Reg32) by definition for the
                // word-source variants — the silicon-correct destination
                // width is 32 regardless of the 0x66 prefix because the
                // source is already 16. We hand the disassembler a Reg32
                // slot so it renders EAX..EDI without needing the
                // operand-size override observation.
                return new DecodedInstruction8086(
                    mn, OperandKind8086.Reg32, OperandKind8086.ModRm16,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, 0, 0,
                    length);
            }

            // BT / BTS / BTR / BTC r/m, r — 0x0F 0xA3/0xAB/0xB3/0xBB.
            if (op2 == 0xA3 || op2 == 0xAB || op2 == 0xB3 || op2 == 0xBB)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                Mnemonic8086 bitMn = op2 switch
                {
                    0xA3 => Mnemonic8086.Bt,
                    0xAB => Mnemonic8086.Bts,
                    0xB3 => Mnemonic8086.Btr,
                    _    => Mnemonic8086.Btc,
                };
                return new DecodedInstruction8086(
                    bitMn, OperandKind8086.ModRm16, OperandKind8086.Reg16,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, 0, 0,
                    length);
            }

            // Group 8 — 0x0F 0xBA /4..7 — BT/BTS/BTR/BTC r/m, imm8.
            if (op2 == 0xBA)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                byte imm8 = ReadAt(bus, baseAddr, ref length);
                Mnemonic8086 grp8Mn = m.Reg switch
                {
                    4 => Mnemonic8086.Bt,
                    5 => Mnemonic8086.Bts,
                    6 => Mnemonic8086.Btr,
                    7 => Mnemonic8086.Btc,
                    _ => Mnemonic8086.Invalid,
                };
                return new DecodedInstruction8086(
                    grp8Mn, OperandKind8086.ModRm16, OperandKind8086.Imm8,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, imm8, 0,
                    length);
            }

            // BSF / BSR r, r/m — 0x0F 0xBC / 0xBD.
            if (op2 == 0xBC || op2 == 0xBD)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                Mnemonic8086 mn = op2 == 0xBC ? Mnemonic8086.Bsf : Mnemonic8086.Bsr;
                return new DecodedInstruction8086(
                    mn, OperandKind8086.Reg16, OperandKind8086.ModRm16,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, 0, 0,
                    length);
            }

            // SHLD / SHRD r/m, r, imm8 — 0x0F 0xA4 / 0xAC.
            // SHLD / SHRD r/m, r, CL   — 0x0F 0xA5 / 0xAD.
            // Three-operand encoding: the disassembler renders the third
            // operand via the dedicated FormatShldShrd path. We pin Op1=ModRm16,
            // Op2=Reg16, store the imm8 in Imm; the CL form uses imm = 0xFFFF
            // as a sentinel so the formatter knows to emit "cl" instead of an
            // imm hex literal. (0xFFFF is harmless because the imm8 path masks
            // count to 5 bits at execution time.)
            if (op2 == 0xA4 || op2 == 0xAC || op2 == 0xA5 || op2 == 0xAD)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                Mnemonic8086 mn = (op2 == 0xA4 || op2 == 0xA5) ? Mnemonic8086.Shld : Mnemonic8086.Shrd;
                ushort imm;
                if (op2 == 0xA4 || op2 == 0xAC)
                {
                    imm = ReadAt(bus, baseAddr, ref length);
                }
                else
                {
                    imm = 0xFFFF;   // CL-variant sentinel
                }
                return new DecodedInstruction8086(
                    mn, OperandKind8086.ModRm16, OperandKind8086.Reg16,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, imm, 0,
                    length);
            }

            // CMPXCHG r/m, r — 0x0F 0xB0 (byte) / 0xB1 (word) — Phase B-6.
            if (op2 == 0xB0 || op2 == 0xB1)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                bool isByte = op2 == 0xB0;
                OperandKind8086 rmKind = isByte ? OperandKind8086.ModRm8 : OperandKind8086.ModRm16;
                OperandKind8086 regKind = isByte ? OperandKind8086.Reg8 : OperandKind8086.Reg16;
                return new DecodedInstruction8086(
                    Mnemonic8086.Cmpxchg, rmKind, regKind,
                    segOv, repPrefix, lockPrefix,
                    op2, isByte, m.Reg,
                    in m, 0, 0,
                    length);
            }

            // XADD r/m, r — 0x0F 0xC0 (byte) / 0xC1 (word) — Phase B-6.
            if (op2 == 0xC0 || op2 == 0xC1)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                bool isByte = op2 == 0xC0;
                OperandKind8086 rmKind = isByte ? OperandKind8086.ModRm8 : OperandKind8086.ModRm16;
                OperandKind8086 regKind = isByte ? OperandKind8086.Reg8 : OperandKind8086.Reg16;
                return new DecodedInstruction8086(
                    Mnemonic8086.Xadd, rmKind, regKind,
                    segOv, repPrefix, lockPrefix,
                    op2, isByte, m.Reg,
                    in m, 0, 0,
                    length);
            }

            // Two-operand IMUL r, r/m — 0x0F 0xAF — Phase B-4.
            if (op2 == 0xAF)
            {
                DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
                return new DecodedInstruction8086(
                    Mnemonic8086.Imul, OperandKind8086.Reg16, OperandKind8086.ModRm16,
                    segOv, repPrefix, lockPrefix,
                    op2, false, m.Reg,
                    in m, 0, 0,
                    length);
            }

            // BSWAP r32 — 0x0F 0xC8..0xCF — register encoded in low 3 bits.
            if (op2 >= 0xC8 && op2 <= 0xCF)
            {
                byte regIndex = (byte)(op2 & 0x07);
                return new DecodedInstruction8086(
                    Mnemonic8086.Bswap, OperandKind8086.Reg32, OperandKind8086.None,
                    segOv, repPrefix, lockPrefix,
                    op2, false, regIndex,
                    default, 0, 0,
                    length);
            }

            // Unknown — emit "db 0x0F, 0xXX".
            return new DecodedInstruction8086(
                Mnemonic8086.Invalid,
                OperandKind8086.None, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                0x0F, false, 0,
                default, op2, 0,
                length);
        }

        /// <summary>Decode the Group 7 sub-table (<c>0x0F 0x01 /<i>n</i></c>) — SGDT/SIDT/LGDT/LIDT (m48 memory operand) and SMSW/LMSW (r/m16); reg field 5/7 reserved on 286/386 (7 becomes INVLPG on 486+, handled separately).</summary>
        private static DecodedInstruction8086 DecodeGroup7(
            CodeBytes bus, uint baseAddr, ref byte length, byte op2,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
            Mnemonic8086 mn = m.Reg switch
            {
                0 => Mnemonic8086.Sgdt,
                1 => Mnemonic8086.Sidt,
                2 => Mnemonic8086.Lgdt,
                3 => Mnemonic8086.Lidt,
                4 => Mnemonic8086.Smsw,
                6 => Mnemonic8086.Lmsw,
                7 => Mnemonic8086.Invlpg,     // 80486+ INVLPG (Phase B-7); /7 was reserved on 286/386
                _ => Mnemonic8086.Invalid,    // /5 reserved
            };
            // SGDT/SIDT/LGDT/LIDT take an m48 operand; SMSW/LMSW take r/m16.
            // The disassembler renders both via the existing ModRm16 path —
            // the per-mnemonic context disambiguates the operand semantics
            // for any reader. Width hints could be added later if real
            // 80386 programs need explicit size prefixes in the listing.
            return new DecodedInstruction8086(
                mn, OperandKind8086.ModRm16, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                op2, false, m.Reg,
                in m, 0, 0,
                length);
        }

        /// <summary>Decode the Group 6 sub-table (<c>0x0F 0x00 /<i>n</i></c>) — SLDT / STR / LLDT / LTR / VERR / VERW; reg field 6/7 reserved.</summary>
        private static DecodedInstruction8086 DecodeGroup6(
            CodeBytes bus, uint baseAddr, ref byte length, byte op2,
            sbyte segOv, byte repPrefix, bool lockPrefix)
        {
            DecodedModRm m = DecodeModRm(bus, baseAddr, ref length, out _);
            Mnemonic8086 mn = m.Reg switch
            {
                0 => Mnemonic8086.Sldt,
                1 => Mnemonic8086.Str,
                2 => Mnemonic8086.Lldt,
                3 => Mnemonic8086.Ltr,
                4 => Mnemonic8086.Verr,
                5 => Mnemonic8086.Verw,
                _ => Mnemonic8086.Invalid,    // /6 and /7 are reserved
            };
            return new DecodedInstruction8086(
                mn, OperandKind8086.ModRm16, OperandKind8086.None,
                segOv, repPrefix, lockPrefix,
                op2, false, m.Reg,
                in m, 0, 0,
                length);
        }

        /// <summary>Map the 4-bit Jcc condition selector to its canonical Intel mnemonic. Same selector encoding as the 8086 <c>0x70..0x7F</c> short forms.</summary>
        private static Mnemonic8086 JccCondMnemonic(byte cond) => cond switch
        {
            0x0 => Mnemonic8086.Jo,
            0x1 => Mnemonic8086.Jno,
            0x2 => Mnemonic8086.Jb,    // = JC = JNAE
            0x3 => Mnemonic8086.Jae,   // = JNB = JNC
            0x4 => Mnemonic8086.Je,    // = JZ
            0x5 => Mnemonic8086.Jne,   // = JNZ
            0x6 => Mnemonic8086.Jbe,   // = JNA
            0x7 => Mnemonic8086.Ja,    // = JNBE
            0x8 => Mnemonic8086.Js,
            0x9 => Mnemonic8086.Jns,
            0xA => Mnemonic8086.Jp,    // = JPE
            0xB => Mnemonic8086.Jnp,   // = JPO
            0xC => Mnemonic8086.Jl,    // = JNGE
            0xD => Mnemonic8086.Jge,   // = JNL
            0xE => Mnemonic8086.Jle,   // = JNG
            _   => Mnemonic8086.Jg,    // 0xF = JNLE
        };

        /// <summary>Map the 4-bit SETcc condition selector to its canonical Intel mnemonic. Same condition encoding as Jcc.</summary>
        private static Mnemonic8086 SetccCondMnemonic(byte cond) => cond switch
        {
            0x0 => Mnemonic8086.Seto,
            0x1 => Mnemonic8086.Setno,
            0x2 => Mnemonic8086.Setb,
            0x3 => Mnemonic8086.Setae,
            0x4 => Mnemonic8086.Sete,
            0x5 => Mnemonic8086.Setne,
            0x6 => Mnemonic8086.Setbe,
            0x7 => Mnemonic8086.Seta,
            0x8 => Mnemonic8086.Sets,
            0x9 => Mnemonic8086.Setns,
            0xA => Mnemonic8086.Setp,
            0xB => Mnemonic8086.Setnp,
            0xC => Mnemonic8086.Setl,
            0xD => Mnemonic8086.Setge,
            0xE => Mnemonic8086.Setle,
            _   => Mnemonic8086.Setg,
        };

        // ── 32-bit ModR/M + SIB decode (Wave 4.5b item 5b, 2026-05-18) ──
        //
        // 80386 32-bit addressing-mode table per Intel SDM Vol 2 §2.1.5:
        //
        //   RM=0..3, 6..7  → [EAX] / [ECX] / [EDX] / [EBX] / [ESI] / [EDI]
        //   RM=4           → SIB byte follows; addressing form selected by
        //                    (mod, sib.base, sib.index, sib.scale)
        //   RM=5 MOD=0     → [disp32] direct addressing (no base)
        //   RM=5 MOD!=0    → [EBP+disp]
        //
        // SIB encoding (scale[7:6] | index[5:3] | base[2:0]):
        //   index=4 (ESP) → "no index" (term suppressed)
        //   base=5 + MOD=0 → "no base"; disp32 follows instead
        //
        // Displacement schedule:
        //   MOD=01 → disp8 (sign-extended)
        //   MOD=10 → disp32
        //   MOD=00 + RM=5 → disp32 (no base form)
        //   MOD=00 + RM=4 + SIB.base=5 → disp32 (follows SIB)
        //
        // The disassembler doesn't compute an EA — it stores the raw
        // displacement in DecodedModRm.EffectiveAddress32 + the SIB byte
        // in the Sib field. The FormatModRm path renders the form text.

        private static DecodedModRm DecodeModRm32(CodeBytes bus, uint baseAddr, ref byte length, out ushort displacement)
        {
            byte b = ReadAt(bus, baseAddr, ref length);
            byte mod = (byte)((b >> 6) & 0x3);
            byte reg = (byte)((b >> 3) & 0x7);
            byte rm = (byte)(b & 0x7);
            displacement = 0;
            uint disp32 = 0;
            DecodedSib sib = default;

            if (mod == 0b11)
            {
                return new DecodedModRm(mod, reg, rm, 0u, 0, isRegister: true, sib);
            }

            // SIB byte present whenever rm=4 and we're not in mod=3.
            if (rm == 0b100)
            {
                byte sibByte = ReadAt(bus, baseAddr, ref length);
                sib = new DecodedSib(sibByte);
                // mod=0 + sib.base=5 → disp32 follows in place of base.
                if (mod == 0b00 && sib.Base == 5)
                {
                    disp32 = ReadDwordAt(bus, baseAddr, ref length);
                    return new DecodedModRm(mod, reg, rm, disp32, 0, isRegister: false, sib);
                }
            }
            else if (mod == 0b00 && rm == 0b101)
            {
                // [disp32] direct — no base / no SIB.
                disp32 = ReadDwordAt(bus, baseAddr, ref length);
                return new DecodedModRm(mod, reg, rm, disp32, 0, isRegister: false, sib);
            }

            // Apply mod=01 / 10 displacement.
            switch (mod)
            {
                case 0b01:
                    disp32 = (uint)(sbyte)ReadAt(bus, baseAddr, ref length);  // sign-extend disp8 → 32-bit
                    break;
                case 0b10:
                    disp32 = ReadDwordAt(bus, baseAddr, ref length);
                    break;
                // mod==00 falls through with disp32=0 (no displacement).
            }

            return new DecodedModRm(mod, reg, rm, disp32, 0, isRegister: false, sib);
        }

        private static uint ReadDwordAt(CodeBytes bus, uint baseAddr, ref byte length)
        {
            byte b0 = ReadAt(bus, baseAddr, ref length);
            byte b1 = ReadAt(bus, baseAddr, ref length);
            byte b2 = ReadAt(bus, baseAddr, ref length);
            byte b3 = ReadAt(bus, baseAddr, ref length);
            return (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
        }
    }
}
