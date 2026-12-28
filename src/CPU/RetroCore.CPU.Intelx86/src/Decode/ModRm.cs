//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Intelx86.CycleTiming;

namespace RetroCore.CPU.Intelx86.Decode
{
    /// <summary>
    /// ModR/M decoder for the Intel x86 family. Defaults to the 16-bit
    /// real-mode 8086 addressing-mode table; switches to the 80386 32-bit
    /// addressing-mode table (including the SIB byte) when
    /// <see cref="CpuState8086.AddressSize"/> is 4. Returns a
    /// <see cref="DecodedModRm"/> with the resolved effective address,
    /// default segment selector, an optional <see cref="DecodedSib"/> for
    /// 32-bit modes, and the raw <c>mod</c> / <c>reg</c> / <c>rm</c>
    /// bitfields so instruction handlers can branch on the register-direct
    /// case (<c>mod == 0b11</c>) versus the memory cases.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The decoder fetches the ModR/M byte at <c>CS:IP</c>, optionally
    /// fetches a SIB byte (32-bit mode + <c>mod != 3</c> + <c>rm == 4</c>),
    /// fetches 0 / 1 / 2 / 4 displacement bytes per the relevant table,
    /// advances IP past everything consumed, and returns the structured
    /// payload. The active segment selector (DS unless the addressing mode
    /// defaults to SS, with prefix overrides applied) is computed once
    /// here so handlers don't re-derive it.
    /// </para>
    /// <para>
    /// <b>16-bit default-segment rules</b> (Intel 8086 manual §2.7.1):
    /// addressing modes that include BP default to SS; everything else
    /// defaults to DS. A segment-override prefix
    /// (<see cref="CpuState8086.SegmentOverride"/>) always wins.
    /// </para>
    /// <para>
    /// <b>32-bit default-segment rules</b> (Intel SDM Vol 1 §3.7.4):
    /// addressing modes that use EBP or ESP as base default to SS; everything
    /// else defaults to DS. With SIB, the rule is based on the SIB.base
    /// field (5=EBP→SS when MOD≠0, 4=ESP→SS, anything else→DS). A
    /// segment-override prefix still wins.
    /// </para>
    /// <para>
    /// <b>16-bit RM encoding</b> (Intel 8086 manual §B.2 — copied verbatim
    /// because the table is the spec):
    /// <code>
    /// RM=0 → [BX+SI]      default DS
    /// RM=1 → [BX+DI]      default DS
    /// RM=2 → [BP+SI]      default SS
    /// RM=3 → [BP+DI]      default SS
    /// RM=4 → [SI]         default DS
    /// RM=5 → [DI]         default DS
    /// RM=6 → [BP]         default SS  -- EXCEPT when MOD=0 → [disp16] default DS
    /// RM=7 → [BX]         default DS
    /// </code>
    /// </para>
    /// <para>
    /// <b>32-bit RM encoding</b> (Intel SDM Vol 2 §2.1.5, Table 2-2 — also
    /// preserved verbatim):
    /// <code>
    /// RM=0 → [EAX]        default DS
    /// RM=1 → [ECX]        default DS
    /// RM=2 → [EDX]        default DS
    /// RM=3 → [EBX]        default DS
    /// RM=4 → SIB follows  -- always; segment derived from SIB.base
    /// RM=5 → [EBP]        default SS  -- EXCEPT when MOD=0 → [disp32] default DS
    /// RM=6 → [ESI]        default DS
    /// RM=7 → [EDI]        default DS
    /// </code>
    /// </para>
    /// </remarks>
    public readonly struct DecodedModRm
    {
        /// <summary>Raw <c>mod</c> field (bits 7:6). <c>0,1,2</c> = memory variants, <c>3</c> = register-direct.</summary>
        public readonly byte Mod;
        /// <summary>Raw <c>reg</c> field (bits 5:3). Encodes the secondary operand register OR the group sub-opcode for Group 1-5 instructions.</summary>
        public readonly byte Reg;
        /// <summary>Raw <c>rm</c> field (bits 2:0). Selects the addressing mode (memory) or the primary operand register (when <see cref="Mod"/> = 3).</summary>
        public readonly byte Rm;
        /// <summary>
        /// Computed effective address for 16-bit addressing modes (offset
        /// within the active segment, low 16 bits). Undefined when
        /// <see cref="IsRegister"/> is true or when <see cref="Is32Bit"/>
        /// is true (in which case <see cref="EffectiveAddress32"/> carries
        /// the full 32-bit EA).
        /// </summary>
        public readonly ushort EffectiveAddress;

        /// <summary>
        /// Computed effective address for 32-bit addressing modes (80386+
        /// with <see cref="CpuState8086.AddressSize"/>=4). Undefined when
        /// <see cref="IsRegister"/> is true or when <see cref="Is32Bit"/>
        /// is false. Wave 4.5b handlers consume this when running on
        /// 80386+ paths; the 8086 / 80186 / 80286 paths never see it.
        /// </summary>
        public readonly uint EffectiveAddress32;
        /// <summary>Segment selector for the memory access, with override prefix applied. Undefined when <see cref="IsRegister"/> is true.</summary>
        public readonly ushort Segment;
        /// <summary>
        /// The segment REGISTER the memory access goes through (0 = ES, 1 = CS, 2 = SS, 3 = DS,
        /// 4 = FS, 5 = GS; <see cref="Translation.SegmentRegisterIndex"/>), with the override prefix
        /// applied. <see cref="Segment"/> is the selector that register held at decode time. The
        /// address translators use this register's own cached descriptor, never a register found
        /// by matching the selector value. <see cref="Translation.SegmentRegisterIndex.None"/> when
        /// the operand was built without one (register operands, hand-built test operands).
        /// </summary>
        public readonly byte SegmentReg;
        /// <summary>True when the operand is a register (<see cref="Mod"/> = 3). Handlers branch on this before computing an EA.</summary>
        public readonly bool IsRegister;
        /// <summary>True when this decode used the 80386 32-bit addressing-mode table (so <see cref="EffectiveAddress"/> may exceed 64 KB and <see cref="Sib"/> is populated when applicable).</summary>
        public readonly bool Is32Bit;
        /// <summary>SIB byte payload — populated only when 32-bit mode is active AND <see cref="Mod"/>≠3 AND <see cref="Rm"/>==4. <see cref="DecodedSib.HasSib"/> indicates presence.</summary>
        public readonly DecodedSib Sib;

        /// <summary>Construct a 16-bit-EA decoded ModR/M. Internal — only the decoder builds these.</summary>
        internal DecodedModRm(byte mod, byte reg, byte rm, ushort ea, ushort seg, bool isRegister, byte segReg = Translation.SegmentRegisterIndex.None)
        {
            SegmentReg = segReg;
            Mod = mod;
            Reg = reg;
            Rm = rm;
            EffectiveAddress = ea;
            EffectiveAddress32 = ea;
            Segment = seg;
            IsRegister = isRegister;
            Is32Bit = false;
            Sib = default;
        }

        /// <summary>Construct a 32-bit-EA decoded ModR/M. Internal — only the decoder builds these.</summary>
        internal DecodedModRm(byte mod, byte reg, byte rm, uint ea, ushort seg, bool isRegister, DecodedSib sib, byte segReg = Translation.SegmentRegisterIndex.None)
        {
            SegmentReg = segReg;
            Mod = mod;
            Reg = reg;
            Rm = rm;
            EffectiveAddress = (ushort)ea;
            EffectiveAddress32 = ea;
            Segment = seg;
            IsRegister = isRegister;
            Is32Bit = true;
            Sib = sib;
        }

        /// <summary>
        /// A copy of this 32-bit-EA operand with a different effective address; every other field
        /// (segment, segment register, SIB, mod/reg/rm) is kept. Used by POP r/m when the address
        /// is ESP-based and must be computed from ESP after the pop.
        /// </summary>
        /// <param name="ea">The new 32-bit effective address.</param>
        /// <returns>The operand with <see cref="EffectiveAddress32"/> (and its low 16 bits) replaced.</returns>
        internal DecodedModRm WithEffectiveAddress32(uint ea)
        {
            DecodedModRm copy = new DecodedModRm(Mod, Reg, Rm, ea, Segment, IsRegister, Sib, SegmentReg);
            return copy;
        }
    }

    /// <summary>
    /// 80386 SIB (Scale-Index-Base) byte payload. Format per
    /// Intel SDM Vol 2 §2.1.5: <c>scale[7:6] | index[5:3] | base[2:0]</c>.
    /// The effective address contribution is
    /// base plus (index shifted left by scale) plus displacement, with two
    /// special cases:
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    ///   <item><description><b>Index = 4 (ESP)</b>: the index is suppressed (no scaled-index term). This is how 32-bit silicon encodes "no index" — ESP can never be the index register.</description></item>
    ///   <item><description><b>Base = 5 AND MOD = 0</b>: the base is suppressed and a 32-bit displacement is fetched instead. This is how 32-bit silicon encodes <c>[disp32]</c> with an optional scaled index.</description></item>
    /// </list>
    /// </remarks>
    public readonly struct DecodedSib
    {
        /// <summary>Scale bits (00 → ×1, 01 → ×2, 10 → ×4, 11 → ×8). Use <see cref="ScaleFactor"/> for the multiplier.</summary>
        public readonly byte Scale;
        /// <summary>Index register field (0-7 → EAX/ECX/EDX/EBX/ESP/EBP/ESI/EDI). 4 (ESP) means "no index" — index term is suppressed.</summary>
        public readonly byte Index;
        /// <summary>Base register field (0-7 → EAX/ECX/EDX/EBX/ESP/EBP/ESI/EDI). 5 (EBP) is special-cased when MOD=0 (see remarks on <see cref="DecodedSib"/>).</summary>
        public readonly byte Base;
        /// <summary>True when this struct carries a real SIB payload (vs default-initialised on the 16-bit-EA path).</summary>
        public readonly bool HasSib;

        /// <summary>Scaled index multiplier (1 / 2 / 4 / 8) decoded from <see cref="Scale"/>.</summary>
        public byte ScaleFactor => (byte)(1 << Scale);

        /// <summary>Internal — decode a raw SIB byte. Only the ModR/M decoder constructs these.</summary>
        internal DecodedSib(byte sib)
        {
            Scale = (byte)((sib >> 6) & 0x3);
            Index = (byte)((sib >> 3) & 0x7);
            Base = (byte)(sib & 0x7);
            HasSib = true;
        }
    }

    /// <summary>
    /// Static decoder for the 8086 / 80386 ModR/M byte + optional SIB +
    /// optional displacement bytes. All methods are
    /// <see cref="MethodImplOptions.AggressiveInlining"/>-decorated so the
    /// JIT folds them into the calling instruction handler. No CpuState
    /// mutation other than advancing <c>cpu.IP</c> past the consumed bytes.
    /// </summary>
    public static class ModRm
    {
        /// <summary>
        /// Decode the ModR/M byte + any SIB + displacement bytes at the
        /// current <c>CS:IP</c>. Picks the 16-bit or 32-bit addressing-mode
        /// table based on <see cref="CpuState8086.AddressSize"/> (2 → 16-bit,
        /// 4 → 32-bit). Advances <c>cpu.IP</c> past everything consumed.
        /// </summary>
        /// <param name="cpu">Mutable CPU state; only <c>IP</c> changes.</param>
        /// <returns>Structured ModR/M with the resolved effective address and segment.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static DecodedModRm Decode(ref CpuState8086 cpu)
        {
            // Fast-path the 16-bit case — that is the only path 8086 / 8088 /
            // 80186 / 80286 silicon and 80386+ in 16-bit mode without 0x67
            // ever take. AddressSize defaults to 2 on reset; the 0x67 prefix
            // toggles to 4 (or back, depending on default).
            if (cpu.AddressSize != 4)
            {
                return Decode16(ref cpu);
            }
            return Decode32(ref cpu);
        }

        /// <summary>
        /// Decode the ModR/M byte of a MOV from or to a control, debug or test register, whose r/m field
        /// is a general register whatever the mod field says.
        /// </summary>
        /// <remarks>
        /// i486 Programmer's Reference Manual 1990, page 26-214: "The two bits in the mod field are always
        /// 11". Intel's later Software Developer's Manual, Volume 2, MOV to and from control registers:
        /// "The 2 bits in the mod field are ignored."
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <returns>The register form of the byte.</returns>
        public static DecodedModRm DecodeRegister(ref CpuState8086 cpu)
        {
            byte b = MemoryAccess.FetchByte(ref cpu);
            byte reg = (byte)((b >> 3) & 0x7);
            byte rm = (byte)(b & 0x7);
            cpu.ModRmReg = reg;
            cpu.MemoryOperand = false;
            cpu.AddressForm = (AddressForm)rm;
            return new DecodedModRm(0b11, reg, rm, (ushort)0, (ushort)0, isRegister: true);
        }

        // The AddressForm of the eight 16-bit addresses: BX+SI, BX+DI, BP+SI, BP+DI, SI, DI, BP, BX.
        private static ReadOnlySpan<byte> AddressForms16 =>
        [
            (byte)(AddressForm.Base | AddressForm.Index) | 3,
            (byte)(AddressForm.Base | AddressForm.Index) | 3,
            (byte)(AddressForm.Base | AddressForm.Index) | 5,
            (byte)(AddressForm.Base | AddressForm.Index) | 5,
            (byte)AddressForm.Base | 6,
            (byte)AddressForm.Base | 7,
            (byte)AddressForm.Base | 5,
            (byte)AddressForm.Base | 3,
        ];

        // ── 16-bit addressing-mode decode (8086 base path) ───────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static DecodedModRm Decode16(ref CpuState8086 cpu)
        {
            byte b = MemoryAccess.FetchByte(ref cpu);
            byte mod = (byte)((b >> 6) & 0x3);
            byte reg = (byte)((b >> 3) & 0x7);
            byte rm = (byte)(b & 0x7);

            // Stash the reg sub-op field so the central timing path can index
            // the Group 1/3/5 sub-op cost tables (see CycleTables groups), and
            // record whether this is a memory operand (mod != 3) so the central
            // timing path picks the reg vs mem slot WITHOUT inferring it from
            // the EA cost (which is legitimately 0 for some 80286+ operands).
            cpu.ModRmReg = reg;
            cpu.MemoryOperand = mod != 0b11;

            // mod == 0b11 → register-direct operand; RM selects the register, no EA.
            if (mod == 0b11)
            {
                cpu.AddressForm = (AddressForm)rm;
                return new DecodedModRm(mod, reg, rm, (ushort)0, (ushort)0, isRegister: true);
            }

            cpu.AddressForm = mod == 0b00
                ? rm == 6 ? AddressForm.Displacement : (AddressForm)AddressForms16[rm]
                : (AddressForm)AddressForms16[rm] | AddressForm.Displacement;

            // Compute the effective address per the 8086 16-bit RM table.
            // Each RM produces a (base + index) sum; mod=0/1/2 add 0 / sbyte / sword displacement.
            ushort ea;
            bool defaultsToSs;

            switch (rm)
            {
                case 0: ea = (ushort)(cpu.BX + cpu.SI); defaultsToSs = false; break;
                case 1: ea = (ushort)(cpu.BX + cpu.DI); defaultsToSs = false; break;
                case 2: ea = (ushort)(cpu.BP + cpu.SI); defaultsToSs = true; break;
                case 3: ea = (ushort)(cpu.BP + cpu.DI); defaultsToSs = true; break;
                case 4: ea = cpu.SI; defaultsToSs = false; break;
                case 5: ea = cpu.DI; defaultsToSs = false; break;
                case 6:
                    // Special case: mod=0 + rm=6 → [disp16], NOT [BP].
                    // RCA 2026-05-17: previously this branch built the
                    // DecodedModRm inline with cpu.DS hard-coded, ignoring
                    // an active segment-override prefix. SingleStepTests/
                    // 8088 failures like 'mov dh, byte [cs:5839h]' (opcode
                    // 8A) read from DS instead of CS and returned 0. We
                    // now consume the disp16 inline and fall through to
                    // the shared segment-override-aware resolution below;
                    // mod stays 0b00 so the post-switch displacement loop
                    // is a no-op for this case. defaultsToSs=false because
                    // [disp16] has no implicit-SS rule.
                    if (mod == 0b00)
                    {
                        ea = MemoryAccess.FetchWord(ref cpu);
                        defaultsToSs = false;
                        break;
                    }
                    ea = cpu.BP;
                    defaultsToSs = true;
                    break;
                default /* 7 */: ea = cpu.BX; defaultsToSs = false; break;
            }

            // Apply 8-bit or 16-bit displacement.
            switch (mod)
            {
                case 0b00:
                    // No displacement.
                    break;
                case 0b01:
                    {
                        // Signed 8-bit displacement.
                        sbyte d8 = (sbyte)MemoryAccess.FetchByte(ref cpu);
                        ea = (ushort)(ea + d8);
                        break;
                    }
                case 0b10:
                    {
                        // Signed 16-bit displacement.
                        ushort d16 = MemoryAccess.FetchWord(ref cpu);
                        ea = (ushort)(ea + d16);
                        break;
                    }
            }

            // Resolve segment: explicit override prefix wins; else default per table.
            byte segReg = Translation.SegmentRegisterIndex.Resolve(in cpu,
                defaultsToSs ? Translation.SegmentRegisterIndex.Ss : Translation.SegmentRegisterIndex.Ds);
            ushort seg = Translation.SegmentRegisterIndex.SelectorOf(ref cpu, segReg);

            // "Good-enough" timing: record the effective-address calculation
            // cost for this (mod,rm) so memory-operand handlers can add it via
            // Timing.AddMem. Register-direct (mod=3) returns above with
            // EaCycles left at its per-instruction reset value of 0. The
            // segment-override surcharge (+2) is added once by ExecuteOne, not
            // folded in here. (No-op when no timing table is wired.)
            byte[]? eaTable = cpu.DispatchTable?.Ea;
            if (eaTable != null)
            {
                cpu.EaCycles = eaTable[(mod << 3) | rm];
            }

            return new DecodedModRm(mod, reg, rm, ea, seg, isRegister: false, segReg: segReg);
        }

        // ── 32-bit addressing-mode decode (80386+ with AddressSize=4) ────

        // Not copied into the handlers: the 32-bit forms are many, and most handlers see the 16-bit ones.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static DecodedModRm Decode32(ref CpuState8086 cpu)
        {
            byte b = MemoryAccess.FetchByte(ref cpu);
            byte mod = (byte)((b >> 6) & 0x3);
            byte reg = (byte)((b >> 3) & 0x7);
            byte rm = (byte)(b & 0x7);

            // Stash the reg sub-op field + memory-operand flag (see Decode16).
            cpu.ModRmReg = reg;
            cpu.MemoryOperand = mod != 0b11;

            // mod == 0b11 → register-direct operand; RM selects the 32-bit
            // register (or 16-bit per OperandSize — that's the handler's
            // concern). No EA, no SIB, no displacement.
            if (mod == 0b11)
            {
                cpu.AddressForm = (AddressForm)rm;
                return new DecodedModRm(mod, reg, rm, (uint)0, (ushort)0, isRegister: true, sib: default);
            }

            // ── SIB byte? Required when mod != 3 AND rm == 4 ─────────────
            DecodedSib sibStruct = default;
            if (rm == 4)
            {
                byte sibByte = MemoryAccess.FetchByte(ref cpu);
                sibStruct = new DecodedSib(sibByte);
            }

            // The base is the r/m field, or that of the SIB byte; with mod 00 the number 5 is no base
            // but a 32-bit displacement. Index 4 is no index.
            int baseRegister = rm == 4 ? sibStruct.Base : rm;
            AddressForm form = mod == 0b00 && baseRegister == 5
                ? AddressForm.Displacement
                : AddressForm.Base | (AddressForm)baseRegister;
            if (mod != 0b00) form |= AddressForm.Displacement;
            if (rm == 4 && sibStruct.Index != 4) form |= AddressForm.Index;
            cpu.AddressForm = form;

            // Compute the effective address per the 80386 32-bit table.
            uint ea;
            bool defaultsToSs;

            if (rm == 4)
            {
                // SIB-driven EA: base + (index << scale) + disp.
                // Special case: mod=0 + base=5 → use disp32 in place of base,
                // optional scaled index still applies.
                uint baseVal;
                bool baseIsStackLike;
                if (mod == 0b00 && sibStruct.Base == 5)
                {
                    baseVal = 0;
                    baseIsStackLike = false;     // [disp32] without base uses DS
                }
                else
                {
                    baseVal = GetReg32(ref cpu, sibStruct.Base);
                    baseIsStackLike = (sibStruct.Base == 4) || (sibStruct.Base == 5);
                }

                uint indexTerm;
                if (sibStruct.Index == 4)
                {
                    // ESP-as-index is the "no index" encoding — suppressed.
                    indexTerm = 0;

                    // The 80386 still applies the scale when there is no index: it
                    // shifts the BASE left by the scale bits. Table 17-4 of the 80386
                    // Programmer's Reference Manual (1986, page 245) lists the four
                    // index=100 rows (SIB 20-27, 60-67, A0-A7, E0-E7) as "none" for
                    // every scale and says nothing about what the scale does there.
                    // The real chip was measured: in the SingleStepTests/80386 corpus
                    // (taken from an 80386EX) every case with index=100 and a scale of
                    // 2, 4 or 8 reads, writes or (LEA) computes base * scale + disp,
                    // never base + disp - 6402 memory cases and all 56 LEA cases of
                    // the 0x67-prefixed files, none the other way (checked 2026-11-08;
                    // for example 670FA3 #150, bt [ds:esi],di with SIB E6, reads the
                    // word at DS base + ESI * 8 - 772h). The corpus notes say the same:
                    // "the scale factor is applied to the base register in the absence
                    // of an index register". With mod=00 and base=101 there is no base
                    // (disp32 only), baseVal is 0 and nothing changes. Kept to the
                    // 80386 level: the corpus is 80386EX silicon, and whether the
                    // 80486 does the same has not been checked, so the 80486 keeps the
                    // manual's "no index" reading. Not checked either: whether an
                    // 80386DX (the PC/AT 386) behaves like the 80386EX here.
                    if (cpu.Level == (byte)CpuLevel.Intel80386)
                    {
                        baseVal <<= sibStruct.Scale;
                    }
                }
                else
                {
                    indexTerm = GetReg32(ref cpu, sibStruct.Index) << sibStruct.Scale;
                }

                ea = baseVal + indexTerm;
                defaultsToSs = baseIsStackLike;
            }
            else if (rm == 5 && mod == 0b00)
            {
                // [disp32] direct-addressing special case for RM=5 + MOD=0.
                ea = MemoryAccess.FetchDword(ref cpu);
                defaultsToSs = false;
            }
            else
            {
                // Plain register-direct EA (no SIB): rm selects EAX..EDI.
                ea = GetReg32(ref cpu, rm);
                // EBP (rm=5, mod != 0) defaults to SS — stack-frame addressing.
                defaultsToSs = (rm == 5);
            }

            // Apply mod=0/1/2 displacement (mod=0 special cases handled inline).
            switch (mod)
            {
                case 0b00:
                    // [disp32] for SIB.base=5 already fetched above; rm=5
                    // direct case also fetched above. Plain register-only
                    // EA on the remaining RM values uses no displacement.
                    if (rm == 4 && sibStruct.Base == 5)
                    {
                        // Per Intel SDM: when SIB.base==5 and MOD==0, a
                        // disp32 takes the place of the base. Fetch it now.
                        ea += MemoryAccess.FetchDword(ref cpu);
                    }
                    break;
                case 0b01:
                    {
                        // Signed 8-bit displacement, sign-extended to 32.
                        sbyte d8 = (sbyte)MemoryAccess.FetchByte(ref cpu);
                        ea = (uint)((int)ea + d8);
                        break;
                    }
                case 0b10:
                    {
                        // 32-bit displacement.
                        uint d32 = MemoryAccess.FetchDword(ref cpu);
                        ea += d32;
                        break;
                    }
            }

            byte segReg = Translation.SegmentRegisterIndex.Resolve(in cpu,
                defaultsToSs ? Translation.SegmentRegisterIndex.Ss : Translation.SegmentRegisterIndex.Ds);
            ushort seg = Translation.SegmentRegisterIndex.SelectorOf(ref cpu, segReg);

            return new DecodedModRm(mod, reg, rm, ea, seg, isRegister: false, sib: sibStruct, segReg: segReg);
        }

        /// <summary>
        /// Read a 32-bit GP register by SIB / RM index. Mirrors the legacy
        /// <c>Registers.GetRegister32(int idx)</c> helper.
        /// Index order matches Intel SDM Vol 2 Table 2-1: 0=EAX, 1=ECX,
        /// 2=EDX, 3=EBX, 4=ESP, 5=EBP, 6=ESI, 7=EDI.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint GetReg32(ref CpuState8086 cpu, int idx)
        {
            switch (idx)
            {
                case 0: return cpu.EAX;
                case 1: return cpu.ECX;
                case 2: return cpu.EDX;
                case 3: return cpu.EBX;
                case 4: return cpu.ESP;
                case 5: return cpu.EBP;
                case 6: return cpu.ESI;
                default: return cpu.EDI;
            }
        }
    }
}
