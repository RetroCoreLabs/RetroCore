//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/i86/i86.cpp
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/i86/i86.h
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/i86/i186.cpp
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/i86/i286.cpp
//   license:BSD-3-Clause, copyright-holders:Carl
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//
// "Good-enough" table-driven per-CPU instruction-cycle timing data.
//
// Authoritative design: docs/cycle-timing-good-enough.md. This is a
// table-driven cycle ESTIMATE, NOT a cycle-exact prefetch-queue model — see
// that doc for the honest accuracy statement. Cycle-EXACT (the BIU docs) is
// parked.
//
// The timing-slot enum and the value arrays of the 8086, 80186 and 80286 come from
// the timing tables of MAME's i86 processors, named above.
//
// NB: the 8088 uses the SAME timing table as the 8086; the 8088's 8-bit-bus
// penalty comes from its narrower bus (each 16-bit memory access is two byte
// transfers), modelled separately, NOT in the table.
//

using RetroCore.Common;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// Named instruction-timing slots in a fixed order so the per-CPU value
    /// arrays align positionally. Each instruction
    /// handler references the slot for its (operation, operand-form) so the
    /// cycle cost is one array read; the effective-address cost for memory
    /// operands is added separately (see <see cref="CycleTables.Ea8086"/>).
    /// </summary>
    public enum CycleSlot
    {
        /// <summary>CPU exception entry.</summary>
        Exception,
        /// <summary>IRET.</summary>
        Iret,
        /// <summary>INT 3 (one-byte breakpoint).</summary>
        Int3,
        /// <summary>INT imm8.</summary>
        IntImm,
        /// <summary>INTO, no overflow (not taken).</summary>
        IntoNt,
        /// <summary>INTO, overflow (taken).</summary>
        IntoT,
        /// <summary>Segment-override prefix.</summary>
        Override,
        /// <summary>Flag operations (CLC/STC/CLI/STI/CLD/STD/CMC).</summary>
        FlagOps,
        /// <summary>LAHF.</summary>
        Lahf,
        /// <summary>SAHF.</summary>
        Sahf,
        /// <summary>AAA.</summary>
        Aaa,
        /// <summary>AAS.</summary>
        Aas,
        /// <summary>AAM.</summary>
        Aam,
        /// <summary>AAD.</summary>
        Aad,
        /// <summary>DAA.</summary>
        Daa,
        /// <summary>DAS.</summary>
        Das,
        /// <summary>CBW.</summary>
        Cbw,
        /// <summary>CWD.</summary>
        Cwd,
        /// <summary>HLT.</summary>
        Hlt,
        /// <summary>LDS/LES (load pointer).</summary>
        LoadPtr,
        /// <summary>LEA.</summary>
        Lea,
        /// <summary>NOP.</summary>
        Nop,
        /// <summary>WAIT.</summary>
        Wait,
        /// <summary>XLAT.</summary>
        Xlat,
        /// <summary>JMP short (rel8).</summary>
        JmpShort,
        /// <summary>JMP near (rel16).</summary>
        JmpNear,
        /// <summary>JMP far (direct).</summary>
        JmpFar,
        /// <summary>JMP r/m16 (register form).</summary>
        JmpR16,
        /// <summary>JMP m16 (memory near-indirect).</summary>
        JmpM16,
        /// <summary>JMP m32 (memory far-indirect).</summary>
        JmpM32,
        /// <summary>CALL near (rel16).</summary>
        CallNear,
        /// <summary>CALL far (direct).</summary>
        CallFar,
        /// <summary>CALL r16 (register near-indirect).</summary>
        CallR16,
        /// <summary>CALL m16 (memory near-indirect).</summary>
        CallM16,
        /// <summary>CALL m32 (memory far-indirect).</summary>
        CallM32,
        /// <summary>RET near.</summary>
        RetNear,
        /// <summary>RET far.</summary>
        RetFar,
        /// <summary>RET near + imm16 (pop bytes).</summary>
        RetNearImm,
        /// <summary>RET far + imm16 (pop bytes).</summary>
        RetFarImm,
        /// <summary>Jcc not taken.</summary>
        JccNt,
        /// <summary>Jcc taken.</summary>
        JccT,
        /// <summary>JCXZ not taken.</summary>
        JcxzNt,
        /// <summary>JCXZ taken.</summary>
        JcxzT,
        /// <summary>LOOP not taken.</summary>
        LoopNt,
        /// <summary>LOOP taken.</summary>
        LoopT,
        /// <summary>LOOPE/LOOPNE not taken.</summary>
        LoopeNt,
        /// <summary>LOOPE/LOOPNE taken.</summary>
        LoopeT,
        /// <summary>IN AL, imm8.</summary>
        InImm8,
        /// <summary>IN AX, imm8.</summary>
        InImm16,
        /// <summary>IN AL, DX.</summary>
        InDx8,
        /// <summary>IN AX, DX.</summary>
        InDx16,
        /// <summary>OUT imm8, AL.</summary>
        OutImm8,
        /// <summary>OUT imm8, AX.</summary>
        OutImm16,
        /// <summary>OUT DX, AL.</summary>
        OutDx8,
        /// <summary>OUT DX, AX.</summary>
        OutDx16,
        /// <summary>MOV r8, r8.</summary>
        MovRR8,
        /// <summary>MOV r8, m8.</summary>
        MovRM8,
        /// <summary>MOV m8, r8.</summary>
        MovMR8,
        /// <summary>MOV r8, imm8.</summary>
        MovRI8,
        /// <summary>MOV m8, imm8.</summary>
        MovMI8,
        /// <summary>MOV r16, r16.</summary>
        MovRR16,
        /// <summary>MOV r16, m16.</summary>
        MovRM16,
        /// <summary>MOV m16, r16.</summary>
        MovMR16,
        /// <summary>MOV r16, imm16.</summary>
        MovRI16,
        /// <summary>MOV m16, imm16.</summary>
        MovMI16,
        /// <summary>MOV AL, [moffs8].</summary>
        MovAM8,
        /// <summary>MOV AX, [moffs16].</summary>
        MovAM16,
        /// <summary>MOV [moffs8], AL.</summary>
        MovMA8,
        /// <summary>MOV [moffs16], AX.</summary>
        MovMA16,
        /// <summary>MOV sreg, r16.</summary>
        MovSR,
        /// <summary>MOV sreg, m16.</summary>
        MovSM,
        /// <summary>MOV r16, sreg.</summary>
        MovRS,
        /// <summary>MOV m16, sreg.</summary>
        MovMS,
        /// <summary>XCHG r8, r8.</summary>
        XchgRR8,
        /// <summary>XCHG r8, m8.</summary>
        XchgRM8,
        /// <summary>XCHG r16, r16.</summary>
        XchgRR16,
        /// <summary>XCHG r16, m16.</summary>
        XchgRM16,
        /// <summary>XCHG AX, r16.</summary>
        XchgAR16,
        /// <summary>PUSH r16.</summary>
        PushR16,
        /// <summary>PUSH m16.</summary>
        PushM16,
        /// <summary>PUSH sreg.</summary>
        PushSeg,
        /// <summary>PUSHF.</summary>
        Pushf,
        /// <summary>POP r16.</summary>
        PopR16,
        /// <summary>POP m16.</summary>
        PopM16,
        /// <summary>POP sreg.</summary>
        PopSeg,
        /// <summary>POPF.</summary>
        Popf,
        /// <summary>ALU r8, r8.</summary>
        AluRR8,
        /// <summary>ALU r8, m8.</summary>
        AluRM8,
        /// <summary>ALU m8, r8.</summary>
        AluMR8,
        /// <summary>ALU r8, imm8.</summary>
        AluRI8,
        /// <summary>ALU m8, imm8.</summary>
        AluMI8,
        /// <summary>ALU m8, imm8 (read-only, e.g. CMP/TEST — no write-back).</summary>
        AluMI8Ro,
        /// <summary>ALU r16, r16.</summary>
        AluRR16,
        /// <summary>ALU r16, m16.</summary>
        AluRM16,
        /// <summary>ALU m16, r16.</summary>
        AluMR16,
        /// <summary>ALU r16, imm16.</summary>
        AluRI16,
        /// <summary>ALU m16, imm16.</summary>
        AluMI16,
        /// <summary>ALU m16, imm16 (read-only).</summary>
        AluMI16Ro,
        /// <summary>ALU r16, imm8 (sign-extended).</summary>
        AluR16I8,
        /// <summary>ALU m16, imm8 (sign-extended).</summary>
        AluM16I8,
        /// <summary>ALU m16, imm8 (read-only).</summary>
        AluM16I8Ro,
        /// <summary>MUL r8.</summary>
        MulR8,
        /// <summary>MUL r16.</summary>
        MulR16,
        /// <summary>MUL m8.</summary>
        MulM8,
        /// <summary>MUL m16.</summary>
        MulM16,
        /// <summary>IMUL r8.</summary>
        ImulR8,
        /// <summary>IMUL r16.</summary>
        ImulR16,
        /// <summary>IMUL m8.</summary>
        ImulM8,
        /// <summary>IMUL m16.</summary>
        ImulM16,
        /// <summary>DIV r8.</summary>
        DivR8,
        /// <summary>DIV r16.</summary>
        DivR16,
        /// <summary>DIV m8.</summary>
        DivM8,
        /// <summary>DIV m16.</summary>
        DivM16,
        /// <summary>IDIV r8.</summary>
        IdivR8,
        /// <summary>IDIV r16.</summary>
        IdivR16,
        /// <summary>IDIV m8.</summary>
        IdivM8,
        /// <summary>IDIV m16.</summary>
        IdivM16,
        /// <summary>INC/DEC r8.</summary>
        IncDecR8,
        /// <summary>INC/DEC r16.</summary>
        IncDecR16,
        /// <summary>INC/DEC m8.</summary>
        IncDecM8,
        /// <summary>INC/DEC m16.</summary>
        IncDecM16,
        /// <summary>NEG/NOT r8.</summary>
        NegNotR8,
        /// <summary>NEG/NOT r16.</summary>
        NegNotR16,
        /// <summary>NEG/NOT m8.</summary>
        NegNotM8,
        /// <summary>NEG/NOT m16.</summary>
        NegNotM16,
        /// <summary>Shift/rotate register by 1.</summary>
        RotReg1,
        /// <summary>Shift/rotate register by CL — base cost (add per-bit cost separately).</summary>
        RotRegBase,
        /// <summary>Shift/rotate register — per-bit cost (multiply by count).</summary>
        RotRegBit,
        /// <summary>Shift/rotate m8 by 1.</summary>
        RotM81,
        /// <summary>Shift/rotate m8 by CL — base cost.</summary>
        RotM8Base,
        /// <summary>Shift/rotate m8 — per-bit cost.</summary>
        RotM8Bit,
        /// <summary>Shift/rotate m16 by 1.</summary>
        RotM161,
        /// <summary>Shift/rotate m16 by CL — base cost.</summary>
        RotM16Base,
        /// <summary>Shift/rotate m16 — per-bit cost.</summary>
        RotM16Bit,
        /// <summary>CMPSB single.</summary>
        Cmps8,
        /// <summary>REP CMPSB base cost.</summary>
        RepCmps8Base,
        /// <summary>REP CMPSB per-iteration cost.</summary>
        RepCmps8Count,
        /// <summary>CMPSW single.</summary>
        Cmps16,
        /// <summary>REP CMPSW base cost.</summary>
        RepCmps16Base,
        /// <summary>REP CMPSW per-iteration cost.</summary>
        RepCmps16Count,
        /// <summary>SCASB single.</summary>
        Scas8,
        /// <summary>REP SCASB base cost.</summary>
        RepScas8Base,
        /// <summary>REP SCASB per-iteration cost.</summary>
        RepScas8Count,
        /// <summary>SCASW single.</summary>
        Scas16,
        /// <summary>REP SCASW base cost.</summary>
        RepScas16Base,
        /// <summary>REP SCASW per-iteration cost.</summary>
        RepScas16Count,
        /// <summary>LODSB single.</summary>
        Lods8,
        /// <summary>REP LODSB base cost.</summary>
        RepLods8Base,
        /// <summary>REP LODSB per-iteration cost.</summary>
        RepLods8Count,
        /// <summary>LODSW single.</summary>
        Lods16,
        /// <summary>REP LODSW base cost.</summary>
        RepLods16Base,
        /// <summary>REP LODSW per-iteration cost.</summary>
        RepLods16Count,
        /// <summary>STOSB single.</summary>
        Stos8,
        /// <summary>REP STOSB base cost.</summary>
        RepStos8Base,
        /// <summary>REP STOSB per-iteration cost.</summary>
        RepStos8Count,
        /// <summary>STOSW single.</summary>
        Stos16,
        /// <summary>REP STOSW base cost.</summary>
        RepStos16Base,
        /// <summary>REP STOSW per-iteration cost.</summary>
        RepStos16Count,
        /// <summary>MOVSB single.</summary>
        Movs8,
        /// <summary>REP MOVSB base cost.</summary>
        RepMovs8Base,
        /// <summary>REP MOVSB per-iteration cost.</summary>
        RepMovs8Count,
        /// <summary>MOVSW single.</summary>
        Movs16,
        /// <summary>REP MOVSW base cost.</summary>
        RepMovs16Base,
        /// <summary>REP MOVSW per-iteration cost.</summary>
        RepMovs16Count,

        // ── 80186+ slots (appended in the published 80186/80286 table order)
        /// <summary>INSB single (80186+).</summary>
        InsB,
        /// <summary>REP INSB base (80186+).</summary>
        RepInsBBase,
        /// <summary>REP INSB per-iteration (80186+).</summary>
        RepInsBCount,
        /// <summary>INSW single (80186+).</summary>
        InsW,
        /// <summary>REP INSW base (80186+).</summary>
        RepInsWBase,
        /// <summary>REP INSW per-iteration (80186+).</summary>
        RepInsWCount,
        /// <summary>OUTSB single (80186+).</summary>
        OutsB,
        /// <summary>REP OUTSB base (80186+).</summary>
        RepOutsBBase,
        /// <summary>REP OUTSB per-iteration (80186+).</summary>
        RepOutsBCount,
        /// <summary>OUTSW single (80186+).</summary>
        OutsW,
        /// <summary>REP OUTSW base (80186+).</summary>
        RepOutsWBase,
        /// <summary>REP OUTSW per-iteration (80186+).</summary>
        RepOutsWCount,
        /// <summary>PUSH imm (80186+).</summary>
        PushImm,
        /// <summary>PUSHA (80186+).</summary>
        Pusha,
        /// <summary>POPA (80186+).</summary>
        Popa,
        /// <summary>IMUL r16, r/m16, imm8 — register form (80186+).</summary>
        ImulRRI8,
        /// <summary>IMUL r16, m16, imm8 — memory form (80186+).</summary>
        ImulRMI8,
        /// <summary>IMUL r16, r/m16, imm16 — register form (80186+).</summary>
        ImulRRI16,
        /// <summary>IMUL r16, m16, imm16 — memory form (80186+).</summary>
        ImulRMI16,
        /// <summary>ENTER fixed base (80186+) — nesting level 0.</summary>
        Enter0,
        /// <summary>ENTER nesting level 1 (80186+).</summary>
        Enter1,
        /// <summary>ENTER per-level base (80186+).</summary>
        EnterBase,
        /// <summary>ENTER per-level increment (80186+).</summary>
        EnterCount,
        /// <summary>LEAVE (80186+).</summary>
        Leave,
        /// <summary>BOUND (80186+).</summary>
        Bound,

        /// <summary>Sentinel — number of defined timing slots.</summary>
        Count,
    }

    /// <summary>
    /// Per-CPU instruction-timing value tables plus the effective-address cost
    /// table. Indexed by <see cref="CycleSlot"/>. The names of the slots
    /// and the numbers of the 8086, 80186 and 80286 come from MAME (see the top of this file).
    /// </summary>
    public static class CycleTables
    {
        /// <summary>
        /// 8086 / 8088 per-slot base cycle counts, from the published 8086
        /// instruction-timing table, in <see cref="CycleSlot"/> order. The 8088
        /// shares this table (its 8-bit-bus penalty is applied separately, not
        /// here).
        /// </summary>
        public static readonly byte[] I8086 =
        {
            51, 32,                 // Exception, Iret
            2, 0, 4, 2,             // Int3, IntImm, IntoNt, IntoT
            2,                      // Override
            2, 4, 4,                // FlagOps, Lahf, Sahf
            4, 4, 83, 60,           // Aaa, Aas, Aam, Aad
            4, 4,                   // Daa, Das
            2, 5,                   // Cbw, Cwd
            2, 24, 2, 3, 3, 11,     // Hlt, LoadPtr, Lea, Nop, Wait, Xlat (NOP 3: 8086 Family User's Manual Table 2-21 page 2-62; was 2 until 2026-11-11)
            15, 15, 15,             // JmpShort, JmpNear, JmpFar
            11, 18, 24,             // JmpR16, JmpM16, JmpM32
            19, 28,                 // CallNear, CallFar
            16, 21, 37,             // CallR16, CallM16, CallM32
            20, 32, 24, 31,         // RetNear, RetFar, RetNearImm, RetFarImm
            4, 16, 6, 18,           // JccNt, JccT, JcxzNt, JcxzT
            5, 17, 6, 18,           // LoopNt, LoopT, LoopeNt, LoopeT
            10, 14, 8, 12,          // InImm8, InImm16, InDx8, InDx16
            10, 14, 8, 12,          // OutImm8, OutImm16, OutDx8, OutDx16
            2, 8, 9,                // MovRR8, MovRM8, MovMR8
            4, 10,                  // MovRI8, MovMI8
            2, 8, 9,                // MovRR16, MovRM16, MovMR16
            4, 10,                  // MovRI16, MovMI16
            10, 10, 10, 10,         // MovAM8, MovAM16, MovMA8, MovMA16
            2, 8, 2, 9,             // MovSR, MovSM, MovRS, MovMS
            4, 17,                  // XchgRR8, XchgRM8
            4, 17, 3,               // XchgRR16, XchgRM16, XchgAR16
            15, 24, 14, 14,         // PushR16, PushM16, PushSeg, Pushf
            12, 25, 12, 12,         // PopR16, PopM16, PopSeg, Popf
            3, 9, 16,               // AluRR8, AluRM8, AluMR8
            4, 17, 10,              // AluRI8, AluMI8, AluMI8Ro
            3, 9, 16,               // AluRR16, AluRM16, AluMR16
            4, 17, 10,              // AluRI16, AluMI16, AluMI16Ro
            4, 17, 10,              // AluR16I8, AluM16I8, AluM16I8Ro
            70, 118, 76, 128,       // MulR8, MulR16, MulM8, MulM16
            80, 128, 86, 138,       // ImulR8, ImulR16, ImulM8, ImulM16
            80, 144, 86, 154,       // DivR8, DivR16, DivM8, DivM16
            101, 165, 107, 175,     // IdivR8, IdivR16, IdivM8, IdivM16
            3, 2, 15, 15,           // IncDecR8, IncDecR16, IncDecM8, IncDecM16
            3, 3, 16, 16,           // NegNotR8, NegNotR16, NegNotM8, NegNotM16
            2, 8, 4,                // RotReg1, RotRegBase, RotRegBit
            15, 20, 4,              // RotM81, RotM8Base, RotM8Bit
            15, 20, 4,              // RotM161, RotM16Base, RotM16Bit
            22, 9, 21,              // Cmps8, RepCmps8Base, RepCmps8Count
            22, 9, 21,              // Cmps16, RepCmps16Base, RepCmps16Count
            15, 9, 14,              // Scas8, RepScas8Base, RepScas8Count
            15, 9, 14,              // Scas16, RepScas16Base, RepScas16Count
            12, 9, 11,              // Lods8, RepLods8Base, RepLods8Count
            12, 9, 11,              // Lods16, RepLods16Base, RepLods16Count
            11, 9, 10,              // Stos8, RepStos8Base, RepStos8Count
            11, 9, 10,              // Stos16, RepStos16Base, RepStos16Count
            18, 9, 17,              // Movs8, RepMovs8Base, RepMovs8Count
            18, 9, 17,              // Movs16, RepMovs16Base, RepMovs16Count
            // 80186+ slots — the 8086 has none of these instructions (the
            // opcode bytes are Jcc / RET aliases), so the slots are 0 here and
            // never indexed on an 8086 (the per-level opcode map never points an
            // 8086 opcode at them).
            0, 0, 0, 0, 0, 0,       // InsB.., InsW..
            0, 0, 0, 0, 0, 0,       // OutsB.., OutsW..
            0, 0, 0,                // PushImm, Pusha, Popa
            0, 0, 0, 0,             // ImulRRI8, ImulRMI8, ImulRRI16, ImulRMI16
            0, 0, 0, 0, 0,          // Enter0, Enter1, EnterBase, EnterCount, Leave
            0,                      // Bound
        };

        /// <summary>
        /// 8086 effective-address calculation cost, indexed
        /// <c>[mod * 8 + rm]</c> for the 16-bit addressing modes, from the
        /// published 8086 EA-timing table. A
        /// segment-override prefix adds 2 (the <see cref="CycleSlot.Override"/>
        /// slot), applied by the caller — NOT folded in here. mod=3
        /// (register-direct) costs 0.
        /// </summary>
        /// <remarks>
        /// Row layout (mod):
        ///  - mod=0: [BX+SI]7 [BX+DI]8 [BP+SI]8 [BP+DI]7 [SI]5 [DI]5 [disp16]6 [BX]5.
        ///  - mod=1 (+disp8): 11 12 12 11 9 9 9 9.
        ///  - mod=2 (+disp16): 11 12 11 11 9 9 9 9.
        ///  - mod=3 (register): all 0.
        /// </remarks>
        public static readonly byte[] Ea8086 =
        {
            7, 8, 8, 7, 5, 5, 6, 5,        // mod=0
            11, 12, 12, 11, 9, 9, 9, 9,    // mod=1 (+disp8)
            11, 12, 11, 11, 9, 9, 9, 9,    // mod=2 (+disp16)
            0, 0, 0, 0, 0, 0, 0, 0,        // mod=3 (register-direct)
        };

        /// <summary>
        /// 80186 / 80188 per-slot base cycle counts, from the published 80186
        /// instruction-timing table, for the shared 8086 slot set
        /// (Exception..RepMovs16Count); the 80186-only slots (INS/OUTS/PUSHA/
        /// POPA/ENTER/LEAVE/BOUND) are not in <see cref="CycleSlot"/> yet and are
        /// dropped here. The 80188 (8-bit bus) shares this table.
        /// </summary>
        public static readonly byte[] I80186 =
        {
            45, 28,                 // Exception, Iret
            0, 2, 4, 3,             // Int3, IntImm, IntoNt, IntoT
            2,                      // Override
            2, 2, 3,                // FlagOps, Lahf, Sahf
            8, 7, 19, 15,           // Aaa, Aas, Aam, Aad
            4, 4,                   // Daa, Das
            2, 4,                   // Cbw, Cwd
            2, 18, 6, 3, 6, 11,     // Hlt, LoadPtr, Lea, Nop, Wait, Xlat (NOP 3: iAPX 86,88,186,188 Programmer's Reference 210911-001 page 3-121; was 2 until 2026-11-11)
            14, 14, 14,             // JmpShort, JmpNear, JmpFar
            11, 17, 26,             // JmpR16, JmpM16, JmpM32
            15, 23,                 // CallNear, CallFar
            13, 19, 38,             // CallR16, CallM16, CallM32
            16, 22, 18, 25,         // RetNear, RetFar, RetNearImm, RetFarImm
            4, 13, 5, 15,           // JccNt, JccT, JcxzNt, JcxzT
            6, 16, 6, 16,           // LoopNt, LoopT, LoopeNt, LoopeT
            10, 10, 8, 8,           // InImm8, InImm16, InDx8, InDx16
            9, 9, 7, 7,             // OutImm8, OutImm16, OutDx8, OutDx16
            2, 9, 12,               // MovRR8, MovRM8, MovMR8
            3, 12,                  // MovRI8, MovMI8
            2, 9, 12,               // MovRR16, MovRM16, MovMR16
            4, 13,                  // MovRI16, MovMI16
            8, 8, 9, 9,             // MovAM8, MovAM16, MovMA8, MovMA16
            2, 11, 2, 11,           // MovSR, MovSM, MovRS, MovMS
            4, 17,                  // XchgRR8, XchgRM8
            4, 17, 3,               // XchgRR16, XchgRM16, XchgAR16
            10, 16, 9, 9,           // PushR16, PushM16, PushSeg, Pushf
            10, 20, 8, 8,           // PopR16, PopM16, PopSeg, Popf
            3, 10, 10,              // AluRR8, AluRM8, AluMR8
            4, 16, 10,              // AluRI8, AluMI8, AluMI8Ro
            3, 10, 10,              // AluRR16, AluRM16, AluMR16
            4, 16, 10,              // AluRI16, AluMI16, AluMI16Ro
            4, 16, 10,              // AluR16I8, AluM16I8, AluM16I8Ro
            26, 35, 32, 41,         // MulR8, MulR16, MulM8, MulM16
            25, 34, 31, 40,         // ImulR8, ImulR16, ImulM8, ImulM16
            29, 38, 35, 44,         // DivR8, DivR16, DivM8, DivM16
            44, 53, 50, 59,         // IdivR8, IdivR16, IdivM8, IdivM16
            3, 3, 15, 15,           // IncDecR8, IncDecR16, IncDecM8, IncDecM16
            3, 3, 10, 10,           // NegNotR8, NegNotR16, NegNotM8, NegNotM16
            2, 5, 1,                // RotReg1, RotRegBase, RotRegBit
            15, 17, 1,              // RotM81, RotM8Base, RotM8Bit
            15, 17, 1,              // RotM161, RotM16Base, RotM16Bit
            22, 5, 22,              // Cmps8, RepCmps8Base, RepCmps8Count
            22, 5, 22,              // Cmps16, RepCmps16Base, RepCmps16Count
            15, 5, 15,              // Scas8, RepScas8Base, RepScas8Count
            15, 5, 15,              // Scas16, RepScas16Base, RepScas16Count
            12, 6, 11,              // Lods8, RepLods8Base, RepLods8Count
            12, 6, 11,              // Lods16, RepLods16Base, RepLods16Count
            10, 6, 9,               // Stos8, RepStos8Base, RepStos8Count
            10, 6, 9,               // Stos16, RepStos16Base, RepStos16Count
            14, 8, 8,               // Movs8, RepMovs8Base, RepMovs8Count
            14, 8, 8,               // Movs16, RepMovs16Base, RepMovs16Count
            14, 8, 8, 14, 8, 8,     // InsB.., InsW..
            14, 8, 8, 14, 8, 8,     // OutsB.., OutsW..
            14, 68, 83,             // PushImm, Pusha, Popa
            22, 29, 25, 32,         // ImulRRI8, ImulRMI8, ImulRRI16, ImulRMI16
            15, 25, 4, 16, 8,       // Enter0, Enter1, EnterBase, EnterCount, Leave
            33,                     // Bound
        };

        /// <summary>
        /// 80286 per-slot base cycle counts (real mode), from the published
        /// 80286 instruction-timing table, for the shared 8086 slot set. The 286 is
        /// markedly faster than the 8086 (ALU reg ≈2, EA mostly free — see
        /// <see cref="Ea286"/>). Protected-mode timing differs and is out of
        /// scope (this core targets real mode).
        /// </summary>
        public static readonly byte[] I80286 =
        {
            23, 17,                 // Exception, Iret
            0, 2, 3, 1,             // Int3, IntImm, IntoNt, IntoT
            2,                      // Override
            2, 2, 2,                // FlagOps, Lahf, Sahf
            3, 3, 16, 14,           // Aaa, Aas, Aam, Aad
            3, 3,                   // Daa, Das
            2, 2,                   // Cbw, Cwd
            2, 7, 3, 3, 3, 5,       // Hlt, LoadPtr, Lea, Nop, Wait, Xlat
            7, 7, 11,               // JmpShort, JmpNear, JmpFar
            7, 11, 26,              // JmpR16, JmpM16, JmpM32
            7, 13,                  // CallNear, CallFar
            7, 11, 29,              // CallR16, CallM16, CallM32
            11, 15, 11, 15,         // RetNear, RetFar, RetNearImm, RetFarImm
            3, 7, 4, 8,             // JccNt, JccT, JcxzNt, JcxzT
            4, 8, 4, 8,             // LoopNt, LoopT, LoopeNt, LoopeT
            5, 5, 5, 5,             // InImm8, InImm16, InDx8, InDx16
            3, 3, 3, 3,             // OutImm8, OutImm16, OutDx8, OutDx16
            2, 5, 3,                // MovRR8, MovRM8, MovMR8
            2, 3,                   // MovRI8, MovMI8
            2, 5, 3,                // MovRR16, MovRM16, MovMR16
            2, 3,                   // MovRI16, MovMI16
            5, 5, 3, 3,             // MovAM8, MovAM16, MovMA8, MovMA16
            2, 5, 2, 3,             // MovSR, MovSM, MovRS, MovMS
            3, 5,                   // XchgRR8, XchgRM8
            3, 5, 3,                // XchgRR16, XchgRM16, XchgAR16
            5, 5, 3, 3,             // PushR16, PushM16, PushSeg, Pushf
            5, 5, 5, 5,             // PopR16, PopM16, PopSeg, Popf
            2, 7, 7,                // AluRR8, AluRM8, AluMR8
            3, 7, 7,                // AluRI8, AluMI8, AluMI8Ro
            2, 7, 7,                // AluRR16, AluRM16, AluMR16
            3, 7, 7,                // AluRI16, AluMI16, AluMI16Ro
            3, 7, 7,                // AluR16I8, AluM16I8, AluM16I8Ro
            13, 21, 16, 24,         // MulR8, MulR16, MulM8, MulM16
            13, 21, 16, 24,         // ImulR8, ImulR16, ImulM8, ImulM16
            14, 22, 17, 25,         // DivR8, DivR16, DivM8, DivM16
            17, 25, 20, 28,         // IdivR8, IdivR16, IdivM8, IdivM16
            2, 2, 7, 7,             // IncDecR8, IncDecR16, IncDecM8, IncDecM16
            2, 2, 7, 7,             // NegNotR8, NegNotR16, NegNotM8, NegNotM16
            2, 5, 1,                // RotReg1, RotRegBase, RotRegBit
            7, 8, 1,                // RotM81, RotM8Base, RotM8Bit
            7, 8, 1,                // RotM161, RotM16Base, RotM16Bit
            13, 5, 12,              // Cmps8, RepCmps8Base, RepCmps8Count
            13, 5, 12,              // Cmps16, RepCmps16Base, RepCmps16Count
            9, 5, 8,                // Scas8, RepScas8Base, RepScas8Count
            9, 5, 8,                // Scas16, RepScas16Base, RepScas16Count
            5, 5, 4,                // Lods8, RepLods8Base, RepLods8Count
            5, 5, 4,                // Lods16, RepLods16Base, RepLods16Count
            4, 4, 3,                // Stos8, RepStos8Base, RepStos8Count
            4, 4, 3,                // Stos16, RepStos16Base, RepStos16Count
            5, 5, 4,                // Movs8, RepMovs8Base, RepMovs8Count
            5, 5, 4,                // Movs16, RepMovs16Base, RepMovs16Count
            5, 5, 4, 5, 5, 4,       // InsB.., InsW..
            5, 5, 4, 5, 5, 4,       // OutsB.., OutsW..
            3, 17, 19,              // PushImm, Pusha, Popa
            21, 24, 21, 24,         // ImulRRI8, ImulRMI8, ImulRRI16, ImulRMI16
            11, 15, 12, 4, 5,       // Enter0, Enter1, EnterBase, EnterCount, Leave
            13,                     // Bound
        };

        /// <summary>
        /// 80386 per-slot base cycle counts (real mode) — APPROXIMATION. The
        /// available 80386 timing reference uses a structurally different
        /// per-opcode cycle model (not a positional slot array), so a clean 1:1
        /// data port is not possible into this slot model. The 386 in real mode
        /// runs close to the 80286 for the common ALU / MOV / shift forms, so
        /// this seeds from the 286 table. Flagged here so it is not mistaken for
        /// verified data; a proper per-opcode 80386 port is a documented
        /// follow-up (see docs/cycle-timing-good-enough.md). The 80486 also uses
        /// this for now.
        /// </summary>
        public static readonly byte[] I80386 = I80286;

        /// <summary>
        /// 80286 effective-address cost, indexed <c>[mod * 8 + rm]</c>. On the
        /// 286 the EA calculation is essentially free; the published 80286
        /// EA-timing reference charges ONE extra clock only for the
        /// three-element modes ([base+index+disp8/disp16] — mod=1/2, rm=0-3).
        /// Used by the 286 / 386 / 486 levels.
        /// </summary>
        public static readonly byte[] Ea286 =
        {
            0, 0, 0, 0, 0, 0, 0, 0,        // mod=0 (no disp — 2 elements at most)
            1, 1, 1, 1, 0, 0, 0, 0,        // mod=1 (+disp8): [BX+SI/DI+d], [BP+SI/DI+d] = 3 elements → +1
            1, 1, 1, 1, 0, 0, 0, 0,        // mod=2 (+disp16): same 3-element modes → +1
            0, 0, 0, 0, 0, 0, 0, 0,        // mod=3 (register-direct)
        };

        /// <summary>
        /// Resolve the per-slot base cycle table for a CPU level. 8086 / 8088
        /// share <see cref="I8086"/>; 80186 / 80188 use <see cref="I80186"/>;
        /// 80286 uses <see cref="I80286"/>; 80386 / 80486 use the 286-seeded
        /// approximation <see cref="I80386"/> (see its remarks).
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The base-cycle table, indexed by <see cref="CycleSlot"/>.</returns>
        public static byte[] For(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel80186: return I80186;
                case CpuLevel.Intel80286: return I80286;
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return I80386;
                default: return I8086;   // Intel8086 / Intel8088
            }
        }

        /// <summary>
        /// No effective-address cost, for the 80386 and 80486, whose manuals print the memory
        /// form of an instruction WHOLE, address calculation included.
        /// </summary>
        /// <remarks>
        /// 80386 Programmer's Reference Manual (1986) 17.2.2.3: the count to the right of the
        /// slash "is used for a memory operand", with no separate address cost. i486
        /// Programmer's Reference Manual (1992) 26.2.2.3, p. 26-11, the same; its Appendix E
        /// (data sheet excerpt, assumptions 4, 5 and 8) adds one clock for an index register, for
        /// a displacement used with an immediate, and for a base register written by the
        /// previous instruction. Those three 486 clocks are not charged yet (BUGS.md "Intel x86,
        /// the run-time parts of a cycle count are not charged").
        /// </remarks>
        public static readonly byte[] EaNone = new byte[32];

        /// <summary>
        /// Resolve the effective-address cost table for a CPU level. 8086 /
        /// 8088 / 80186 use the classic <see cref="Ea8086"/> table; the 80286
        /// uses the near-free <see cref="Ea286"/> model; the 80386 and 80486 use
        /// <see cref="EaNone"/>, because their manuals count the memory form whole.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The EA cost table, indexed <c>[mod * 8 + rm]</c>.</returns>
        public static byte[] EaFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel80286: return Ea286;
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return EaNone;
                default: return Ea8086;   // 8086 / 8088 / 80186
            }
        }

        /// <summary>
        /// The cost of a segment-override prefix for a CPU level.
        /// </summary>
        /// <remarks>
        /// 8086 to 80286: the Override slot of the per-level table, as before. 80386: 0; its
        /// manual's counts assume the instruction "has been prefetched and decoded and is ready
        /// for execution" (17.2.2.3) and give a prefix no clocks of its own. 80486: 0 here; its
        /// manual (Appendix G.8 and G.10) gives a prefix one decode clock that overlaps with an
        /// instruction before it taking more than one clock. <see cref="ExtraClocks486"/> charges
        /// that clock.
        /// </remarks>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The prefix cost in clocks.</returns>
        public static int OverrideCostFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return 0;
                default: return For(level)[(int)CycleSlot.Override];
            }
        }

        // ── Prefetch / instruction-fetch correction (the "floor") ────────
        //
        // The per-slot tables above are EU EXECUTION clocks, which assume the
        // instruction's bytes are already in the prefetch queue. Real silicon
        // also spends bus cycles FETCHING those bytes. We approximate that as a
        // cheap, pre-calculated cost added ONCE per instruction in
        // Cpu8086.ExecuteOne:  cost += PrefetchBase + codeBytes * PrefetchPerByte
        // (codeBytes = the instruction's length, taken from the IP delta — no
        // per-byte hot-path work). This is an APPROXIMATION, not a BIU: it does
        // not model the emergent queue overlap (a real running queue amortizes
        // most of this away), so the constants are tuned for a believable
        // average rather than the empty-queue single-step worst case. They are
        // INITIAL ESTIMATES — refine against the MooCycleAccuracy fixture.

        /// <summary>
        /// Per-CPU fixed instruction-fetch cost (cycles) added once per
        /// instruction — approximates the bus time to fetch / refill the queue
        /// independent of length. INITIAL ESTIMATE; tune against the corpus.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The fixed fetch-cost component in cycles.</returns>
        public static int PrefetchBaseFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel8088: return 4;    // 8-bit bus, 4-byte queue
                case CpuLevel.Intel80186: return 6;
                // 80286, 80386 and 80486: none. The 80286 manual (80286 and 80287 Programmer's
                // Reference Manual, 1987, 210498-005, chapter 8 "Clocks", p. 8-5/8-6) gives each
                // count whole; its only additions are one clock for base + index + displacement
                // (Ea286), two for a word at an odd address and one per wait state on a memory
                // read, and it says running code averages 5-10% above the counts "due to
                // instruction sequences that execute faster than they can be fetched". The 7
                // used before was tuned against SingleStepTests data (empty queue each time) and
                // made MINIX's floppy driver run at 16.4 clocks an instruction (2026-11-09).
                case CpuLevel.Intel80286:
                // The 80386 and 80486 manuals also count an instruction as already fetched
                // (80386 PRM 17.2.2.3: "prefetched and decoded and is ready for execution";
                // i486 PRM 26.2.2.3: instruction accesses hit in the cache). The 15 used before
                // was tuned against the SingleStepTests data, where every instruction starts
                // with an empty prefetch queue, and charged running code about 20 clocks an
                // instruction too many (measured 2026-11-09 in MINIX's floppy driver).
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return 0;
                default: return 8;                    // 8086 (16-bit bus, 6-byte queue)
            }
        }

        /// <summary>
        /// Per-CPU per-instruction-byte fetch cost (cycles) — the bus time to
        /// fetch each byte of the instruction. The 8088's 8-bit bus pays the
        /// most per byte; the 80286+ 2-clock bus the least. INITIAL ESTIMATE;
        /// tune against the corpus.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The per-byte fetch-cost component in cycles.</returns>
        public static int PrefetchPerByteFor(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.Intel8088: return 4;    // one byte per ~4-clock bus cycle
                case CpuLevel.Intel80286:
                case CpuLevel.Intel80386:
                case CpuLevel.Intel80486DX:   // the later 486 DX: the 486's counts (CpuLevel remarks)
                case CpuLevel.Intel80486: return 0;   // none: see PrefetchBaseFor
                default: return 2;                    // 8086 / 80186 (16-bit)
            }
        }

        // ── 0x0F two-byte opcode EU table (80386+) ───────────────────────
        //
        // Direct per-(second-byte) EU cycle values for the 0x0F escape opcodes,
        // DERIVED from the SingleStepTests/80386 corpus (mean captured total
        // minus the model's fetch floor — see the MooCycleAccuracy386 report's
        // "derived EU" column). These bypass the slot enum (the 386-only 0F
        // operations — IMUL/BSF/BSR/SHLD/SHRD/BT-group/MOVZX/MOVSX/SETcc/
        // Jcc-near/LSS-LFS-LGS — don't map onto the 8086 slots). The
        // per-instruction fetch floor (and EA cost for memory forms) is added on
        // top in ExecuteOne. 0 = not wired (falls back to DefaultEuCycles).
        // VALUES ARE CORPUS-DERIVED ESTIMATES (some 0F ops are data-dependent —
        // IMUL/BSF/BSR — so a fixed figure is a mid-estimate); refine against
        // the report.

        /// <summary>
        /// Resolve the 0x0F two-byte EU table for a CPU level — populated for
        /// the 80386 / 80486 (which add the arithmetic 0F instructions),
        /// all-zero otherwise.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>A 256-entry second-byte → EU-cycles table (0 = unwired).</returns>
        public static byte[] SecondaryEuFor(CpuLevel level)
        {
            byte[] t = new byte[256];
            if (level < CpuLevel.Intel80386)
            {
                return t;   // pre-386 0F opcodes are system instructions, unwired here
            }

            // Jcc near (0F80-0F8F) — branch; ~not-taken base (taken adds later).
            for (int op = 0x80; op <= 0x8F; op++) t[op] = 2;
            // SETcc (0F90-0F9F).
            for (int op = 0x90; op <= 0x9F; op++) t[op] = 3;

            t[0xA0] = 3; t[0xA8] = 3;     // PUSH FS / PUSH GS
            t[0xA1] = 5; t[0xA9] = 5;     // POP FS / POP GS
            t[0xA3] = 6;                  // BT
            t[0xAB] = 6;                  // BTS
            t[0xB3] = 6;                  // BTR
            t[0xBB] = 6;                  // BTC
            t[0xBA] = 6;                  // Group 8 — BT/BTS/BTR/BTC r/m,imm8
            t[0xA4] = 8; t[0xA5] = 8;     // SHLD imm8 / SHLD CL
            t[0xAC] = 8; t[0xAD] = 8;     // SHRD imm8 / SHRD CL
            t[0xAF] = 22;                 // IMUL r,r/m (data-dependent — mid-estimate)
            t[0xB2] = 7; t[0xB4] = 7; t[0xB5] = 7;   // LSS / LFS / LGS
            t[0xB6] = 4; t[0xB7] = 4;     // MOVZX r,r/m8 / r/m16
            t[0xBE] = 4; t[0xBF] = 4;     // MOVSX r,r/m8 / r/m16
            t[0xBC] = 14; t[0xBD] = 14;   // BSF / BSR (data-dependent — mid-estimate)
            return t;
        }

        // ── Central opcode → timing-slot map ─────────────────────────────
        //
        // LEVEL-INDEPENDENT: the SAME opcode uses the SAME timing slot on every
        // x86 variant — only the slot's VALUE differs per level (that lives in
        // the per-level arrays above). So this map is built ONCE and the cost is
        // applied centrally in Cpu8086.ExecuteOne — NO timing code in the ~200
        // instruction handlers. An entry of <see cref="CycleSlot.Count"/> means
        // "not yet mapped" → ExecuteOne uses its DefaultCycles fallback.
        //
        // Two parallel maps select on operand form, which ExecuteOne knows
        // after decode from EaCycles (>0 ⟺ memory operand). The DIRECTION
        // (reg-dest vs mem-dest) is fixed by the opcode byte itself, so a single
        // {reg,mem} pair per opcode is sufficient for non-group opcodes. Group
        // opcodes (0x80-0x83, 0xC0-0xC1, 0xD0-0xD3, 0xF6-0xF7, 0xFE-0xFF) and
        // the 0x0F escape are left unmapped here (sub-op via ModR/M.reg) — a
        // later increment adds a group sub-map; for now they hit DefaultCycles.

        /// <summary>Sentinel: opcode not yet mapped to a timing slot.</summary>
        public const CycleSlot Unmapped = CycleSlot.Count;

        /// <summary>
        /// Build the opcode → timing-slot map for one operand form and CPU
        /// level. The bulk of the map is level-independent; the
        /// <see cref="ApplyLevelOverlay"/> step then fills the opcode bytes whose
        /// MEANING differs by level (0x60-0x6F and 0xC0/0xC1/0xC8/0xC9 are Jcc /
        /// RET aliases on the 8086 but PUSHA/POPA/BOUND/PUSH-imm/IMUL-imm/INS/
        /// OUTS/shift-imm/ENTER/LEAVE on the 80186+). Built once per
        /// <see cref="DispatchTable"/> at construction. Group opcodes
        /// (0x80-0x83, 0xF6/0xF7, 0xFF) are handled by the group sub-map and
        /// left <see cref="Unmapped"/> here.
        /// </summary>
        /// <param name="memoryForm"><c>true</c> for the memory-operand-form map; <c>false</c> for the register/no-memory form.</param>
        /// <param name="level">Silicon variant (drives the alias overlay).</param>
        /// <returns>A 256-entry opcode → <see cref="CycleSlot"/> map.</returns>
        public static CycleSlot[] BuildOpSlotMap(bool memoryForm, CpuLevel level)
        {
            CycleSlot[] map = new CycleSlot[256];
            for (int i = 0; i < 256; i++)
            {
                map[i] = Unmapped;
            }

            // ── ALU strips: ADD/OR/ADC/SBB/AND/SUB/XOR/CMP ───────────────
            // Each occupies 6 opcodes at base+0..5 with the SAME timing slots
            // (CMP shares the slots; its read-only-ness doesn't change cycles).
            //   +0: r/m8,r8   reg=AluRR8  mem=AluMR8
            //   +1: r/m16,r16 reg=AluRR16 mem=AluMR16
            //   +2: r8,r/m8   reg=AluRR8  mem=AluRM8
            //   +3: r16,r/m16 reg=AluRR16 mem=AluRM16
            //   +4: AL,imm8   AluRI8  (no memory operand)
            //   +5: AX,imm16  AluRI16 (no memory operand)
            int[] aluBases = { 0x00, 0x08, 0x10, 0x18, 0x20, 0x28, 0x30, 0x38 };
            for (int k = 0; k < aluBases.Length; k++)
            {
                int b = aluBases[k];
                map[b + 0] = memoryForm ? CycleSlot.AluMR8 : CycleSlot.AluRR8;
                map[b + 1] = memoryForm ? CycleSlot.AluMR16 : CycleSlot.AluRR16;
                map[b + 2] = memoryForm ? CycleSlot.AluRM8 : CycleSlot.AluRR8;
                map[b + 3] = memoryForm ? CycleSlot.AluRM16 : CycleSlot.AluRR16;
                map[b + 4] = CycleSlot.AluRI8;
                map[b + 5] = CycleSlot.AluRI16;
            }

            // ── INC/DEC r16 (0x40-0x4F) — register form only ─────────────
            for (int op = 0x40; op <= 0x4F; op++)
            {
                map[op] = CycleSlot.IncDecR16;
            }

            // ── PUSH r16 (0x50-0x57) / POP r16 (0x58-0x5F) ───────────────
            for (int op = 0x50; op <= 0x57; op++) map[op] = CycleSlot.PushR16;
            for (int op = 0x58; op <= 0x5F; op++) map[op] = CycleSlot.PopR16;

            // ── MOV register/memory forms (0x88-0x8B) ────────────────────
            map[0x88] = memoryForm ? CycleSlot.MovMR8 : CycleSlot.MovRR8;   // MOV r/m8,r8
            map[0x89] = memoryForm ? CycleSlot.MovMR16 : CycleSlot.MovRR16; // MOV r/m16,r16
            map[0x8A] = memoryForm ? CycleSlot.MovRM8 : CycleSlot.MovRR8;   // MOV r8,r/m8
            map[0x8B] = memoryForm ? CycleSlot.MovRM16 : CycleSlot.MovRR16; // MOV r16,r/m16

            // ── MOV r8,imm8 (0xB0-0xB7) / MOV r16,imm16 (0xB8-0xBF) ──────
            for (int op = 0xB0; op <= 0xB7; op++) map[op] = CycleSlot.MovRI8;
            for (int op = 0xB8; op <= 0xBF; op++) map[op] = CycleSlot.MovRI16;

            // ── XCHG AX, r16 (0x91-0x97) ─────────────────────────────────
            for (int op = 0x91; op <= 0x97; op++) map[op] = CycleSlot.XchgAR16;

            // ── NOP (0x90 = XCHG AX,AX) ──────────────────────────────────
            map[0x90] = CycleSlot.Nop;

            // ── TEST r/m,r (0x84/0x85) — reads both, ALU reg/RM slots ────
            map[0x84] = memoryForm ? CycleSlot.AluRM8 : CycleSlot.AluRR8;
            map[0x85] = memoryForm ? CycleSlot.AluRM16 : CycleSlot.AluRR16;

            // ── XCHG r/m,r (0x86/0x87) ───────────────────────────────────
            map[0x86] = memoryForm ? CycleSlot.XchgRM8 : CycleSlot.XchgRR8;
            map[0x87] = memoryForm ? CycleSlot.XchgRM16 : CycleSlot.XchgRR16;

            // ── MOV sreg (0x8C r/m16,sreg; 0x8E sreg,r/m16) ──────────────
            map[0x8C] = memoryForm ? CycleSlot.MovMS : CycleSlot.MovRS;
            map[0x8E] = memoryForm ? CycleSlot.MovSM : CycleSlot.MovSR;

            // ── LEA (0x8D) — no memory access; EA cost is suppressed by the
            // LEA handler clearing s.EaCycles, so this always uses the reg slot.
            map[0x8D] = CycleSlot.Lea;

            // ── MOV AL/AX <-> [moffs] (0xA0-0xA3) — no ModR/M, fixed ─────
            map[0xA0] = CycleSlot.MovAM8;
            map[0xA1] = CycleSlot.MovAM16;
            map[0xA2] = CycleSlot.MovMA8;
            map[0xA3] = CycleSlot.MovMA16;

            // ── String single-iteration (REP adds a delta in-handler) ────
            map[0xA4] = CycleSlot.Movs8;
            map[0xA5] = CycleSlot.Movs16;
            map[0xA6] = CycleSlot.Cmps8;
            map[0xA7] = CycleSlot.Cmps16;
            map[0xAA] = CycleSlot.Stos8;
            map[0xAB] = CycleSlot.Stos16;
            map[0xAC] = CycleSlot.Lods8;
            map[0xAD] = CycleSlot.Lods16;
            map[0xAE] = CycleSlot.Scas8;
            map[0xAF] = CycleSlot.Scas16;

            // ── MOV r/m, imm (0xC6 byte / 0xC7 word) — reg=/0 ────────────
            map[0xC6] = memoryForm ? CycleSlot.MovMI8 : CycleSlot.MovRI8;
            map[0xC7] = memoryForm ? CycleSlot.MovMI16 : CycleSlot.MovRI16;

            // ── PUSH/POP segment (0x06/0x0E/0x16/0x1E push; 0x07/0x17/0x1F pop)
            map[0x06] = CycleSlot.PushSeg;
            map[0x0E] = CycleSlot.PushSeg;
            map[0x16] = CycleSlot.PushSeg;
            map[0x1E] = CycleSlot.PushSeg;
            map[0x07] = CycleSlot.PopSeg;
            map[0x17] = CycleSlot.PopSeg;
            map[0x1F] = CycleSlot.PopSeg;

            // ── Flag ops / adjusts / sign-extend / PUSHF-POPF / SAHF-LAHF ─
            map[0x37] = CycleSlot.Aaa;   // (also 0x27 DAA etc below)
            map[0x27] = CycleSlot.Daa;
            map[0x2F] = CycleSlot.Das;
            map[0x3F] = CycleSlot.Aas;
            map[0x98] = CycleSlot.Cbw;
            map[0x99] = CycleSlot.Cwd;
            map[0x9C] = CycleSlot.Pushf;
            map[0x9D] = CycleSlot.Popf;
            map[0x9E] = CycleSlot.Sahf;
            map[0x9F] = CycleSlot.Lahf;
            map[0xD7] = CycleSlot.Xlat;
            map[0xF5] = CycleSlot.FlagOps;   // CMC
            map[0xF8] = CycleSlot.FlagOps;   // CLC
            map[0xF9] = CycleSlot.FlagOps;   // STC
            map[0xFA] = CycleSlot.FlagOps;   // CLI
            map[0xFB] = CycleSlot.FlagOps;   // STI
            map[0xFC] = CycleSlot.FlagOps;   // CLD
            map[0xFD] = CycleSlot.FlagOps;   // STD

            // ── Direct jumps / calls / returns ───────────────────────────
            map[0xEB] = CycleSlot.JmpShort;
            map[0xE9] = CycleSlot.JmpNear;
            map[0xEA] = CycleSlot.JmpFar;
            map[0xE8] = CycleSlot.CallNear;
            map[0x9A] = CycleSlot.CallFar;
            map[0xC3] = CycleSlot.RetNear;
            map[0xC2] = CycleSlot.RetNearImm;
            map[0xCB] = CycleSlot.RetFar;
            map[0xCA] = CycleSlot.RetFarImm;
            map[0xCF] = CycleSlot.Iret;

            // ── Conditional jumps (0x70-0x7F) — mapped to NOT-TAKEN cost;
            // the taken-branch delta (JccT - JccNt) is added in-handler. ───
            for (int op = 0x70; op <= 0x7F; op++) map[op] = CycleSlot.JccNt;

            // ── Port I/O (IN/OUT imm8 / DX) ──────────────────────────────
            map[0xE4] = CycleSlot.InImm8;
            map[0xE5] = CycleSlot.InImm16;
            map[0xE6] = CycleSlot.OutImm8;
            map[0xE7] = CycleSlot.OutImm16;
            map[0xEC] = CycleSlot.InDx8;
            map[0xED] = CycleSlot.InDx16;
            map[0xEE] = CycleSlot.OutDx8;
            map[0xEF] = CycleSlot.OutDx16;

            // ── Shift/rotate by 1 (0xD0 byte / 0xD1 word) — reg-independent.
            // (0xD2/0xD3 by CL are variable: base here, +per-bit delta in-handler.)
            map[0xD0] = memoryForm ? CycleSlot.RotM81 : CycleSlot.RotReg1;
            map[0xD1] = memoryForm ? CycleSlot.RotM161 : CycleSlot.RotReg1;
            map[0xD2] = memoryForm ? CycleSlot.RotM8Base : CycleSlot.RotRegBase;
            map[0xD3] = memoryForm ? CycleSlot.RotM16Base : CycleSlot.RotRegBase;

            // ── Group 4 (0xFE byte INC/DEC) — both sub-ops same slot ─────
            map[0xFE] = memoryForm ? CycleSlot.IncDecM8 : CycleSlot.IncDecR8;

            // ── LDS/LES load-pointer (0xC4/0xC5) ─────────────────────────
            map[0xC4] = CycleSlot.LoadPtr;
            map[0xC5] = CycleSlot.LoadPtr;

            // ── Level-consistent opcodes that were previously unwired ────
            // (Same instruction on 8086/186/286/386 — safe in the shared map.
            // INT/INTO are intentionally NOT here: their cost is the exception-
            // entry cost composed with a delta, which this flat slot model does
            // not express. The 80186+ alias opcodes — 0x60-0x6F, 0xC0/0xC1,
            // 0xC8/0xC9 — need a level-aware overlay and are handled separately.)
            map[0xF4] = CycleSlot.Hlt;     // HLT
            map[0x9B] = CycleSlot.Wait;    // WAIT / FWAIT
            map[0xD4] = CycleSlot.Aam;     // AAM
            map[0xD5] = CycleSlot.Aad;     // AAD
            map[0xA8] = CycleSlot.AluRI8;  // TEST AL,imm8  (read-only ALU form)
            map[0xA9] = CycleSlot.AluRI16; // TEST AX,imm16
            map[0x8F] = memoryForm ? CycleSlot.PopM16 : CycleSlot.PopR16;   // POP r/m16
            map[0xE0] = CycleSlot.LoopeNt; // LOOPNE (base = not-taken)
            map[0xE1] = CycleSlot.LoopeNt; // LOOPE
            map[0xE2] = CycleSlot.LoopNt;  // LOOP
            map[0xE3] = CycleSlot.JcxzNt;  // JCXZ

            // Level-dependent alias region (0x60-0x6F, 0xC0/0xC1/0xC8/0xC9).
            ApplyLevelOverlay(map, memoryForm, level);

            return map;
        }

        /// <summary>
        /// Fill the opcode bytes whose MEANING depends on the CPU level. On the
        /// 8086 / 8088, 0x60-0x6F are Jcc aliases and 0xC0/0xC1/0xC8/0xC9 are
        /// RET aliases; on the 80186 and later they are the new
        /// PUSHA/POPA/BOUND/PUSH-imm/IMUL-imm/INS/OUTS and shift-by-imm8 /
        /// ENTER / LEAVE instructions. This is why the opcode→slot map cannot be
        /// fully level-independent.
        /// </summary>
        /// <param name="map">The map being built (mutated in place).</param>
        /// <param name="memoryForm"><c>true</c> for the memory-operand-form map.</param>
        /// <param name="level">Silicon variant.</param>
        private static void ApplyLevelOverlay(CycleSlot[] map, bool memoryForm, CpuLevel level)
        {
            if (level >= CpuLevel.Intel80186)
            {
                // ── 80186+ new instructions ──────────────────────────────
                map[0x60] = CycleSlot.Pusha;
                map[0x61] = CycleSlot.Popa;
                map[0x62] = CycleSlot.Bound;                              // BOUND r16, m16&16 (memory)
                map[0x68] = CycleSlot.PushImm;                           // PUSH imm16
                map[0x6A] = CycleSlot.PushImm;                           // PUSH imm8
                map[0x69] = memoryForm ? CycleSlot.ImulRMI16 : CycleSlot.ImulRRI16; // IMUL r16,r/m16,imm16
                map[0x6B] = memoryForm ? CycleSlot.ImulRMI8 : CycleSlot.ImulRRI8;   // IMUL r16,r/m16,imm8
                map[0x6C] = CycleSlot.InsB;
                map[0x6D] = CycleSlot.InsW;
                map[0x6E] = CycleSlot.OutsB;
                map[0x6F] = CycleSlot.OutsW;
                // Shift/rotate by imm8 — reg-field-independent like 0xD2/0xD3;
                // base here (per-bit delta added in-handler later).
                map[0xC0] = memoryForm ? CycleSlot.RotM8Base : CycleSlot.RotRegBase;
                map[0xC1] = memoryForm ? CycleSlot.RotM16Base : CycleSlot.RotRegBase;
                map[0xC8] = CycleSlot.Enter0;   // ENTER (per-level cost added in-handler later)
                map[0xC9] = CycleSlot.Leave;    // LEAVE
            }
            else
            {
                // ── 8086 / 8088 aliases ──────────────────────────────────
                // 0x60-0x6F alias the Jcc strip 0x70-0x7F → not-taken base.
                for (int op = 0x60; op <= 0x6F; op++)
                {
                    map[op] = CycleSlot.JccNt;
                }
                map[0xC0] = CycleSlot.RetNearImm;   // RET imm16 alias
                map[0xC1] = CycleSlot.RetNear;      // RET alias
                map[0xC8] = CycleSlot.RetFarImm;    // RETF imm16 alias
                map[0xC9] = CycleSlot.RetFar;       // RETF alias
            }
        }

        // ── Group sub-op timing (cost depends on ModR/M.reg) ─────────────
        //
        // Group 1 (0x80-0x83 ALU r/m,imm), Group 3 (0xF6/0xF7 unary), and
        // Group 5 (0xFF word INC/DEC/CALL/JMP/PUSH) have per-reg-field costs.
        // Indexed [opcodeGroupId-1][reg]. Group ids: ExecuteOne maps the opcode
        // byte to a group via <see cref="OpGroup"/>. Groups 2 (shift) and 4
        // (byte INC/DEC) are reg-independent and handled in the flat map above.

        /// <summary>Opcode → group id (1=0x80-83, 3=0xF6/F7, 5=0xFF); 0 = not a sub-op-timed group.</summary>
        public static readonly byte[] OpGroup = BuildOpGroup();

        /// <summary>Group sub-op timing slot, register form, indexed [groupId-1][reg].</summary>
        public static readonly CycleSlot[][] GroupSlotReg = BuildGroupMap(memoryForm: false);

        /// <summary>Group sub-op timing slot, memory form, indexed [groupId-1][reg].</summary>
        public static readonly CycleSlot[][] GroupSlotMem = BuildGroupMap(memoryForm: true);

        private static byte[] BuildOpGroup()
        {
            byte[] g = new byte[256];
            g[0x80] = 1; g[0x81] = 1; g[0x82] = 1; g[0x83] = 1;   // immediate ALU
            g[0xF6] = 3; g[0xF7] = 3;                              // unary group
            g[0xFF] = 5;                                            // word INC/DEC/CALL/JMP/PUSH
            return g;
        }

        private static CycleSlot[][] BuildGroupMap(bool memoryForm)
        {
            CycleSlot[][] g = new CycleSlot[5][];
            for (int i = 0; i < 5; i++)
            {
                g[i] = new CycleSlot[8];
                for (int r = 0; r < 8; r++) g[i][r] = Unmapped;
            }

            // Group 1 (id 1): 0x80/0x82 = r/m8,imm8; 0x81 = r/m16,imm16;
            // 0x83 = r/m16,imm8. All ALU sub-ops share the immediate slot; only
            // CMP (reg=7) is read-only (mem uses the _RO slot — no write-back).
            // We key on the WIDEST common case (0x81-style 16-bit) here; the
            // 8-bit / sign-extended variants differ only by the slot the opcode
            // already selects via ExecuteOne. For the starter port we map the
            // 16-bit immediate slots; 8-bit (0x80/0x82) and 0x83 refinement is
            // a follow-up. reg 0-6 = read-modify-write, reg 7 (CMP) = read-only.
            for (int r = 0; r <= 6; r++)
            {
                g[0][r] = memoryForm ? CycleSlot.AluMI16 : CycleSlot.AluRI16;
            }
            g[0][7] = memoryForm ? CycleSlot.AluMI16Ro : CycleSlot.AluRI16;

            // Group 3 (id 3) — 0xF6 (8-bit shown; 0xF7 16-bit uses the *16
            // slots, refined in a follow-up). reg: 0/1 TEST, 2 NOT, 3 NEG,
            // 4 MUL, 5 IMUL, 6 DIV, 7 IDIV.
            g[2][0] = memoryForm ? CycleSlot.AluMI8Ro : CycleSlot.AluRI8;   // TEST r/m8,imm8
            g[2][1] = g[2][0];
            g[2][2] = memoryForm ? CycleSlot.NegNotM8 : CycleSlot.NegNotR8; // NOT
            g[2][3] = memoryForm ? CycleSlot.NegNotM8 : CycleSlot.NegNotR8; // NEG
            g[2][4] = memoryForm ? CycleSlot.MulM8 : CycleSlot.MulR8;       // MUL
            g[2][5] = memoryForm ? CycleSlot.ImulM8 : CycleSlot.ImulR8;     // IMUL
            g[2][6] = memoryForm ? CycleSlot.DivM8 : CycleSlot.DivR8;       // DIV
            g[2][7] = memoryForm ? CycleSlot.IdivM8 : CycleSlot.IdivR8;     // IDIV

            // Group 5 (id 5) — 0xFF word: 0 INC, 1 DEC, 2 CALL r/m16, 3 CALLF
            // m32, 4 JMP r/m16, 5 JMPF m32, 6 PUSH r/m16.
            g[4][0] = memoryForm ? CycleSlot.IncDecM16 : CycleSlot.IncDecR16;
            g[4][1] = memoryForm ? CycleSlot.IncDecM16 : CycleSlot.IncDecR16;
            g[4][2] = memoryForm ? CycleSlot.CallM16 : CycleSlot.CallR16;
            g[4][3] = CycleSlot.CallM32;
            g[4][4] = memoryForm ? CycleSlot.JmpM16 : CycleSlot.JmpR16;
            g[4][5] = CycleSlot.JmpM32;
            g[4][6] = memoryForm ? CycleSlot.PushM16 : CycleSlot.PushR16;

            return g;
        }
    }
}
