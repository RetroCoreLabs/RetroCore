//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Silicon variant for the Intel x86 family. The package is named
    /// <c>Intelx86</c> (renamed from <c>Intel8086</c> in Phase 8 of the port)
    /// because the enum spans the full Intel x86 line from the original 1978
    /// 8086 through the 1989 80486 so the per-instruction
    /// handler tables can branch on silicon generation when the legacy
    /// <c>Emulated.HW/Intel/CPU/IX86/InstructionSet.Init.cs</c> registers
    /// generation-specific opcodes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Ordering is load-bearing.</b> The integer values are monotonically
    /// increasing so that the comparison "level is at least CpuLevel.Intel80186"
    /// works as a "this CPU is at least an 80186" predicate. Mirrors the legacy
    /// <c>Emulated.HW/Intel/CPU/IX86/Enums.cs</c> <c>CpuType</c> enum which
    /// uses the same ordering and the same at-least comparison idiom
    /// throughout <c>CpuX86.Fetch.cs</c>.
    /// </para>
    /// <para>
    /// <b>Init-time filtering, not hot-path branching.</b> The dispatch table
    /// is populated based on the CPU level at construction time — opcodes
    /// only valid on 80186+ are wired only when the constructed CPU is
    /// 80186 or later. The hot-path <c>ExecuteOne</c> never branches on
    /// <see cref="CpuLevel"/>; it just calls whatever delegate sits in
    /// <c>DispatchTable.Primary[opcode]</c>.
    /// </para>
    /// </remarks>
    public enum CpuLevel
    {
        /// <summary>
        /// Intel 8086 — the original 1978 16-bit part with 16-bit registers,
        /// 20-bit addressing (1 MB), 4 segment registers, and ~90 base
        /// instructions. Matches legacy <c>CpuType.CPU8086</c> at
        /// <c>Emulated.HW/Intel/CPU/IX86/Enums.cs</c>.
        /// </summary>
        Intel8086 = 0,

        /// <summary>
        /// Intel 8088 — software-identical to the 8086; differs only in
        /// external data-bus width (8-bit vs 16-bit). Instruction set,
        /// register file, and FLAGS layout are bit-identical. Slotted at
        /// the same ordinal range as the 8086 for level-comparison
        /// purposes — anything testing "level is at least CpuLevel.Intel80186"
        /// must reject the 8088 the same way it rejects the 8086.
        /// </summary>
        Intel8088 = 1,

        /// <summary>
        /// Intel 80186 (1982) — adds PUSHA / POPA / BOUND / ENTER / LEAVE,
        /// shift / rotate by imm8, PUSH imm, three-operand IMUL, INSB/INSW/
        /// OUTSB/OUTSW string I/O. New opcode ranges: 0x60-0x6F, 0xC0-0xC1,
        /// 0xC8-0xC9. Matches legacy <c>CpuType.CPU80186</c>.
        /// </summary>
        Intel80186 = 2,

        /// <summary>
        /// Intel 80286 (1982) — introduces protected mode (16-bit), 24-bit
        /// addressing (16 MB), an MMU with privilege levels, and the
        /// 0x0F two-byte instruction escape (which on 8086/80186 was POP CS).
        /// New instructions: ARPL, LAR, LSL, SLDT, STR, LLDT, LTR, VERR, VERW.
        /// Matches legacy <c>CpuType.CPU80286</c>.
        /// </summary>
        Intel80286 = 3,

        /// <summary>
        /// Intel 80386 (1985) — first 32-bit member of the family. Adds
        /// 32-bit registers (EAX/EBX/ECX/EDX/ESI/EDI/ESP/EBP), 32-bit
        /// addressing (4 GB), paging, FS / GS segment registers, 32-bit
        /// protected mode, virtual 8086 mode, the operand-size (0x66) and
        /// address-size (0x67) override prefixes, the SIB byte for complex
        /// addressing, and 32-bit instruction variants of most opcodes.
        /// Matches legacy <c>CpuType.CPU80386</c>.
        /// </summary>
        Intel80386 = 4,

        /// <summary>
        /// Intel 80486 (1989), modelled as the early i486 SX: the 80386 plus BSWAP r32
        /// (0x0F 0xC8-0xCF), XADD, CMPXCHG, INVD, WBINVD, INVLPG and the AC flag.
        /// </summary>
        /// <remarks>
        /// No CPUID, no ID flag, no CR4 and no math unit, as the i486 Programmer's Reference
        /// Manual (1992) describes the processor (owner's decision of 2026-11-10, tests
        /// <c>Early486Tests</c>). A later 486 DX with CPUID, CR4 and a math unit is planned as a
        /// separate value in src/docs/architecture/i486dx-later-cpu-plan.md.
        /// </remarks>
        Intel80486 = 5,

        /// <summary>
        /// The later Intel486 DX that has the CPUID instruction: an "SL Enhanced" Intel486 DX
        /// (1993). Everything <see cref="Intel80486"/> has, plus CPUID (0x0F 0xA2), the ID flag
        /// (EFLAGS bit 21) a program flips to find out that CPUID exists, the chip's signature
        /// in EDX after reset, CR4, and the math unit always on the chip.
        /// </summary>
        /// <remarks>
        /// <para>Source for CPUID, the ID flag and the reset signature: "Intel486 Microprocessor
        /// Family Data Sheet Addendum: SL Enhanced Intel486 Microprocessor Family", order number
        /// 241696-002, November 1993, sections 5.4 and 5.4.1 (pages 2-755 and 2-756 of the data
        /// book "Intel Microprocessors Volume 2", 1994). The answers are in
        /// <c>Instructions.OpCpuid_0FA2</c>.</para>
        /// <para>CR4: that addendum names no CR4 feature for this part. Intel's data book for the
        /// family (241731-002, January 1995, section 4.2.3.1, page 2-56) describes CR4 with VME, PVI
        /// and PSE, for particular models only. What CR4 does on a part without those features is in
        /// no Intel document found; here it keeps every bit written. See
        /// <c>Instructions.OpMovCrFromReg_0F22</c> and BUGS.md.</para>
        /// <para>The math unit: the addendum's CPUID answer says "bit 0 = FPU", so this type
        /// always has the unit fitted (<c>Cpu8086.FitMathUnit</c> refuses to take it out).</para>
        /// <para>Cycle counts are the 486's: the labels are keyed by level and a higher level
        /// takes the nearest one below it (<c>CycleLabels.Pick</c>); the 1992 tables they come
        /// from are the 486 DX's.</para>
        /// </remarks>
        Intel80486DX = 6,
    }
}
