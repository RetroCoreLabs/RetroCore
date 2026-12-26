//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86.Decode
{
    /// <summary>
    /// Operand access helpers — read/write the 8086's register file and
    /// ModR/M-resolved operands. Every method is
    /// <see cref="MethodImplOptions.AggressiveInlining"/>-decorated so the
    /// JIT folds them into the calling instruction handler.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>8-bit register encoding</b> (the <c>reg</c> field of ModR/M when
    /// the W bit in the opcode is 0, and the <c>rm</c> field when MOD=11
    /// + W=0) — Intel 8086 manual §B.2:
    /// <code>
    /// 0 → AL   4 → AH
    /// 1 → CL   5 → CH
    /// 2 → DL   6 → DH
    /// 3 → BL   7 → BH
    /// </code>
    /// </para>
    /// <para>
    /// <b>16-bit register encoding</b> (W=1):
    /// <code>
    /// 0 → AX   4 → SP
    /// 1 → CX   5 → BP
    /// 2 → DX   6 → SI
    /// 3 → BX   7 → DI
    /// </code>
    /// </para>
    /// <para>
    /// <b>Segment register encoding</b> (when the opcode uses sreg):
    /// <code>
    /// 0 → ES   2 → SS
    /// 1 → CS   3 → DS
    /// </code>
    /// (Some opcodes only accept 0-3; encoding 4+ is undefined on real 8086.)
    /// </para>
    /// </remarks>
    public static class Operand
    {
        // ── 8-bit register access ────────────────────────────────────────

        /// <summary>Read an 8-bit register by encoded index 0-7.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadReg8(in CpuState8086 cpu, int index)
        {
            // Low half = bits 0..3 → 0=AL, 1=CL, 2=DL, 3=BL; high half = bits 0..3 + 4 → 4=AH, ...
            return index switch
            {
                0 => (byte)(cpu.AX & 0xFF),    // AL
                1 => (byte)(cpu.CX & 0xFF),    // CL
                2 => (byte)(cpu.DX & 0xFF),    // DL
                3 => (byte)(cpu.BX & 0xFF),    // BL
                4 => (byte)(cpu.AX >> 8),      // AH
                5 => (byte)(cpu.CX >> 8),      // CH
                6 => (byte)(cpu.DX >> 8),      // DH
                _ => (byte)(cpu.BX >> 8),      // BH (index 7)
            };
        }

        /// <summary>Write an 8-bit register by encoded index 0-7; preserves the unmodified half of the 16-bit register.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteReg8(ref CpuState8086 cpu, int index, byte value)
        {
            switch (index)
            {
                case 0: cpu.AX = (ushort)((cpu.AX & 0xFF00) | value); break;          // AL
                case 1: cpu.CX = (ushort)((cpu.CX & 0xFF00) | value); break;          // CL
                case 2: cpu.DX = (ushort)((cpu.DX & 0xFF00) | value); break;          // DL
                case 3: cpu.BX = (ushort)((cpu.BX & 0xFF00) | value); break;          // BL
                case 4: cpu.AX = (ushort)((cpu.AX & 0x00FF) | (value << 8)); break;   // AH
                case 5: cpu.CX = (ushort)((cpu.CX & 0x00FF) | (value << 8)); break;   // CH
                case 6: cpu.DX = (ushort)((cpu.DX & 0x00FF) | (value << 8)); break;   // DH
                default: cpu.BX = (ushort)((cpu.BX & 0x00FF) | (value << 8)); break;  // BH (index 7)
            }
        }

        // ── 16-bit register access ───────────────────────────────────────

        /// <summary>Read a 16-bit register by encoded index 0-7.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadReg16(in CpuState8086 cpu, int index)
        {
            return index switch
            {
                0 => cpu.AX,
                1 => cpu.CX,
                2 => cpu.DX,
                3 => cpu.BX,
                4 => cpu.SP,
                5 => cpu.BP,
                6 => cpu.SI,
                _ => cpu.DI,        // 7
            };
        }

        /// <summary>Write a 16-bit register by encoded index 0-7.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteReg16(ref CpuState8086 cpu, int index, ushort value)
        {
            switch (index)
            {
                case 0: cpu.AX = value; break;
                case 1: cpu.CX = value; break;
                case 2: cpu.DX = value; break;
                case 3: cpu.BX = value; break;
                case 4: cpu.SP = value; break;
                case 5: cpu.BP = value; break;
                case 6: cpu.SI = value; break;
                default: cpu.DI = value; break;    // 7
            }
        }

        // ── 32-bit register access (80386+) ──────────────────────────────
        //
        // The 32-bit GPRs (EAX..EDI) live at the same memory addresses as
        // their 16-bit counterparts (AX..DI) via the StructLayout.Explicit
        // FieldOffset aliasing in CpuState8086. Writing EAX therefore makes
        // AX = (ushort)EAX automatically — exactly the silicon contract.

        /// <summary>Read a 32-bit register by encoded index 0-7 (EAX/ECX/EDX/EBX/ESP/EBP/ESI/EDI).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadReg32(in CpuState8086 cpu, int index)
        {
            return index switch
            {
                0 => cpu.EAX,
                1 => cpu.ECX,
                2 => cpu.EDX,
                3 => cpu.EBX,
                4 => cpu.ESP,
                5 => cpu.EBP,
                6 => cpu.ESI,
                _ => cpu.EDI,        // 7
            };
        }

        /// <summary>Write a 32-bit register by encoded index 0-7 (EAX/ECX/EDX/EBX/ESP/EBP/ESI/EDI).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteReg32(ref CpuState8086 cpu, int index, uint value)
        {
            switch (index)
            {
                case 0: cpu.EAX = value; break;
                case 1: cpu.ECX = value; break;
                case 2: cpu.EDX = value; break;
                case 3: cpu.EBX = value; break;
                case 4: cpu.ESP = value; break;
                case 5: cpu.EBP = value; break;
                case 6: cpu.ESI = value; break;
                default: cpu.EDI = value; break;    // 7
            }
        }

        // ── Segment register access ──────────────────────────────────────

        /// <summary>Read a segment register by encoded index 0-5 (ES/CS/SS/DS/FS/GS). Out-of-range indices read DS as a safe fallback (8086 silicon is undefined here).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadSeg(in CpuState8086 cpu, int index)
        {
            return index switch
            {
                0 => cpu.ES,
                1 => cpu.CS,
                2 => cpu.SS,
                3 => cpu.DS,
                4 => cpu.FS,
                5 => cpu.GS,
                _ => cpu.DS,
            };
        }

        /// <summary>
        /// Write a segment register by encoded index (0=ES, 1=CS, 2=SS, 3=DS,
        /// 4=FS, 5=GS). Routes through
        /// <see cref="Translation.SegmentLoader.Load"/> so the hidden
        /// shadow descriptor (Base/Limit/Access cached on CpuState) stays
        /// consistent with the visible selector — required by the
        /// Phase C-5 protected-mode segmenter. SS writes still engage the
        /// 8086 one-instruction interrupt-inhibit errata; SegmentLoader
        /// applies the latch.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteSeg(ref CpuState8086 cpu, int index, ushort value)
        {
            // Phase 3 (mode-handling fix): explicit data/stack segment loads go
            // through the validating path so protected mode enforces the
            // descriptor type / DPL / RPL / CPL / present rules (#GP/#NP/#SS).
            // CS far transfers / IRET / INT delivery call SegmentLoader.Load
            // directly and keep their own privilege handling.
            Translation.SegmentLoader.LoadDataChecked(ref cpu, index, value);
        }

        // ── ModR/M-resolved 8-bit operand ────────────────────────────────

        /// <summary>Read the 8-bit operand selected by a decoded ModR/M (register-direct via <c>rm</c>, or memory at the computed EA in the resolved segment).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadRm8(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (m.IsRegister)
            {
                return ReadReg8(in cpu, m.Rm);
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit) MemoryAccess.GuardEa32(ref cpu, m.EffectiveAddress32, 1);
            if (MemoryAccess.NeedsOffset32(m.Is32Bit, m.EffectiveAddress32, 1)) return MemoryAccess.ReadByte32(ref cpu, m.EffectiveAddress32);
            return MemoryAccess.ReadByte(ref cpu, m.EffectiveAddress);
        }

        /// <summary>Write the 8-bit operand selected by a decoded ModR/M.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteRm8(ref CpuState8086 cpu, in DecodedModRm m, byte value)
        {
            if (m.IsRegister)
            {
                WriteReg8(ref cpu, m.Rm, value);
                return;
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit) MemoryAccess.GuardEa32(ref cpu, m.EffectiveAddress32, 1);
            if (MemoryAccess.NeedsOffset32(m.Is32Bit, m.EffectiveAddress32, 1)) { MemoryAccess.WriteByte32(ref cpu, m.EffectiveAddress32, value); return; }
            MemoryAccess.WriteByte(ref cpu, m.EffectiveAddress, value);
        }

        // ── ModR/M-resolved 16-bit operand ───────────────────────────────

        /// <summary>Read the 16-bit operand selected by a decoded ModR/M.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadRm16(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (m.IsRegister)
            {
                return ReadReg16(in cpu, m.Rm);
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit) MemoryAccess.GuardEa32(ref cpu, m.EffectiveAddress32, 2);
            if (MemoryAccess.NeedsOffset32(m.Is32Bit, m.EffectiveAddress32, 2)) return MemoryAccess.ReadWord32(ref cpu, m.EffectiveAddress32);
            return MemoryAccess.ReadWord(ref cpu, m.EffectiveAddress);
        }

        /// <summary>Write the 16-bit operand selected by a decoded ModR/M.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteRm16(ref CpuState8086 cpu, in DecodedModRm m, ushort value)
        {
            if (m.IsRegister)
            {
                WriteReg16(ref cpu, m.Rm, value);
                return;
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit) MemoryAccess.GuardEa32(ref cpu, m.EffectiveAddress32, 2);
            if (MemoryAccess.NeedsOffset32(m.Is32Bit, m.EffectiveAddress32, 2)) { MemoryAccess.WriteWord32(ref cpu, m.EffectiveAddress32, value); return; }
            MemoryAccess.WriteWord(ref cpu, m.EffectiveAddress, value);
        }

        // ── ModR/M-resolved 32-bit operand (80386+) ──────────────────────
        //
        // Used by 32-bit-operand-size handlers (the 0x66 prefix in 16-bit
        // mode). The memory form reads / writes a dword at the resolved
        // effective address. For a 16-bit address size the offset is the
        // 16-bit EffectiveAddress; for a 32-bit address size (0x67) the EA was
        // computed full-width by Decode32 but the real-mode memory accessor
        // takes a 16-bit offset, so an EA above 0xFFFF (which real silicon
        // faults on as a segment-limit violation) is truncated here — those
        // out-of-limit cases are a separate fault-delivery gap.
        //
        // Phase 1b (2026-09-06): the paragraph above describes the pre-1b
        // state. GuardEa32 now checks the operand against the CACHED limit
        // on the 80386+ (a real-mode segment that kept a 4 GB limit from a
        // protected-mode load — "unreal mode"), and an addr32 EA that
        // passes the guard but lies above 0xFFFF goes through the 32-bit
        // offset accessors (ReadByte32 / ReadWord32 / ReadDword32 and the
        // write twins) instead of being truncated to 16 bits. The same
        // routing fixes 32-bit protected-mode operands above 64 KB, which
        // used to alias into the low 64 KB of the segment. Since 2026-11-18
        // the test is on the LAST byte of the operand (MemoryAccess.
        // NeedsOffset32), so a dword at FFFD also ends at 10000. The 16-bit
        // address path (the common case) is untouched. All six ModR/M
        // helpers below share this rule.

        /// <summary>Read the 32-bit operand selected by a decoded ModR/M (register-direct via <c>rm</c>, or a dword in memory at the resolved EA).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadRm32(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (m.IsRegister)
            {
                return ReadReg32(in cpu, m.Rm);
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit) MemoryAccess.GuardEa32(ref cpu, m.EffectiveAddress32, 4);
            if (MemoryAccess.NeedsOffset32(m.Is32Bit, m.EffectiveAddress32, 4)) return MemoryAccess.ReadDword32(ref cpu, m.EffectiveAddress32);
            return MemoryAccess.ReadDword(ref cpu, m.EffectiveAddress);
        }

        // ── ModR/M-resolved far pointer (m16:16 / m16:32) ────────────────
        //
        // Intel 80386 Programmer's Reference Manual (1986), CALL / JMP / LDS
        // pages: the far pointer in memory is m16:16 under a 16-bit operand
        // size (offset word, then selector word at +2) and m16:32 under a
        // 32-bit operand size (offset dword, then selector word at +4). The
        // ADDRESS size picks how the effective address itself is formed: a
        // 16-bit EA wraps at 64 KB, a 32-bit EA is the full 32-bit offset.
        //
        // Before 2026-11-04 the indirect far CALL / JMP (FF /3, FF /5) always
        // read m16:16 and the far-pointer loads (LDS / LES / LSS / LFS / LGS)
        // read through the 16-bit EA even in 32-bit code. In 32-bit code the
        // first took the low word of the offset dword as the selector: QNX 4
        // calls `CALL FAR [SS:EDX+4]` on 00 50 00 00 F0 00 (offset 00005000,
        // selector 00F0) and got selector 0000 → #GP(0), its kernel's
        // "kernel fault ldt 0 fault d+0".

        /// <summary>
        /// Read the far pointer selected by a decoded ModR/M: <c>m16:16</c> under a 16-bit operand
        /// size, <c>m16:32</c> under a 32-bit operand size (80386+), at a 16-bit or a 32-bit effective
        /// address as the address size decoded it.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="m">The decoded ModR/M (memory form).</param>
        /// <param name="offset">The offset part: a word zero-extended (m16:16) or a dword (m16:32).</param>
        /// <param name="selector">The selector word that follows the offset.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ReadFarPointer(ref CpuState8086 cpu, in DecodedModRm m, out uint offset, out ushort selector)
        {
            bool op32 = cpu.OperandSize == 4;
            uint selectorAt = op32 ? 4u : 2u;
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit)
            {
                uint ea = m.EffectiveAddress32;
                MemoryAccess.GuardEa32(ref cpu, ea, op32 ? 6 : 4);
                offset = op32 ? MemoryAccess.ReadDword32(ref cpu, ea) : MemoryAccess.ReadWord32(ref cpu, ea);
                Translation.SegmentRegisterIndex.Use(ref cpu, in m);
                selector = MemoryAccess.ReadWord32(ref cpu, ea + selectorAt);
                return;
            }
            ushort ea16 = m.EffectiveAddress;
            offset = op32 ? MemoryAccess.ReadDword(ref cpu, ea16) : MemoryAccess.ReadWord(ref cpu, ea16);
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            selector = MemoryAccess.ReadWord(ref cpu, (ushort)(ea16 + selectorAt));
        }

        /// <summary>Write the 32-bit operand selected by a decoded ModR/M.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteRm32(ref CpuState8086 cpu, in DecodedModRm m, uint value)
        {
            if (m.IsRegister)
            {
                WriteReg32(ref cpu, m.Rm, value);
                return;
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit) MemoryAccess.GuardEa32(ref cpu, m.EffectiveAddress32, 4);
            if (MemoryAccess.NeedsOffset32(m.Is32Bit, m.EffectiveAddress32, 4)) { MemoryAccess.WriteDword32(ref cpu, m.EffectiveAddress32, value); return; }
            MemoryAccess.WriteDword(ref cpu, m.EffectiveAddress, value);
        }
    }
}
