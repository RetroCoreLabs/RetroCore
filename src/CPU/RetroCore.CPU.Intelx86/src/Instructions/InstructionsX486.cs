//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Common;
using RetroCore.CPU.Intelx86.CycleTiming;
using RetroCore.CPU.Intelx86.Decode;

namespace RetroCore.CPU.Intelx86.Instructions
{
    /// <summary>
    /// Intel 80486+ instructions encoded via the <c>0x0F</c> two-byte
    /// escape — CPUID (<c>0x0F 0xA2</c>) and BSWAP r32
    /// (<c>0x0F 0xC8 .. 0x0F 0xCF</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b>
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x0F 0xA2</c> — CPUID: returns processor identification and feature flags in EAX/EBX/ECX/EDX based on the function number passed in EAX.</description></item>
    ///   <item><description><c>0x0F 0xC8 + rd</c> — BSWAP r32: byte-swap the 32-bit register encoded by the low 3 bits of the second opcode byte.</description></item>
    /// </list>
    /// <para>
    /// <b>CpuLevel filter.</b> Both handlers are wired into
    /// <c>DispatchTable.Secondary[...]</c> only when the constructed
    /// <see cref="Cpu8086"/> reports
    /// <see cref="CpuLevel"/> as at least <see cref="CpuLevel.Intel80486"/>. On
    /// 80286 / 80386 silicon those Secondary slots stay at
    /// <see cref="DispatchTable.OpInvalid"/> — matching real silicon, which
    /// would raise #UD if these encodings appeared in the instruction
    /// stream on pre-486 hardware. The per-CpuLevel filter happens once at
    /// table-construction time; the hot path never branches on level.
    /// </para>
    /// <para>
    /// <b>CPUID vendor + feature table</b> mirrored from the legacy
    /// <c>Emulated.HW/Intel/CPU/IX86/CpuX86.CPUID.cs</c> baseline 486DX
    /// configuration: vendor string "GenuineIntel", family=4 model=0
    /// stepping=0, single feature bit FPU=1, max basic function 1. The
    /// legacy stores these in <c>CpuX86</c> instance fields populated at
    /// init time; the port hard-codes them as constants. A future Pentium-tier
    /// port can lift these into per-instance fields the same way the legacy does.
    /// </para>
    /// <para>
    /// <see cref="CpuLevel.Intel80486"/> is the early i486 SX, which has no CPUID
    /// (Early486Tests). Since 2026-12-26 the later 486 DX (<see cref="CpuLevel.Intel80486DX"/>)
    /// installs it, with the answers of Intel's SL Enhanced Intel486 data sheet addendum
    /// (241696-002, November 1993, section 5.4.1); tests <c>Later486DxTests</c>.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── CPUID vendor string + feature constants (Intel 486DX) ────────
        //
        // Vendor ID "GenuineIntel" split into three 32-bit little-endian
        // values: "Genu" = EBX, "ineI" = EDX, "ntel" = ECX (Function 0).
        // Identical bytes to the legacy CpuX86.CPUID.cs table.

        /// <summary>Function 0 EBX — vendor string bytes "Genu".</summary>
        private const uint CpuidVendorId0 = 0x756E6547;

        /// <summary>Function 0 EDX — vendor string bytes "ineI".</summary>
        private const uint CpuidVendorId1 = 0x49656E69;

        /// <summary>Function 0 ECX — vendor string bytes "ntel".</summary>
        private const uint CpuidVendorId2 = 0x6C65746E;

        /// <summary>
        /// Function 0 EAX — maximum input value for basic CPUID information.
        /// Basic 486 supports functions 0 and 1 only.
        /// </summary>
        private const uint CpuidMaxBasicFunction = 1;

        /// <summary>
        /// Function 1 EAX, and EDX after reset: the signature of the later Intel486 DX
        /// (<see cref="CpuLevel.Intel80486DX"/>): family 4, model 1, stepping 5 = 0415h.
        /// </summary>
        /// <remarks>
        /// <para>Family and model are Intel's: "EAX[7:4] Model: i486 DX CPU = 1 ... EAX[11:8]
        /// Family: i486 CPU = 4, EAX[15:12] 0000" (SL Enhanced Intel486 data sheet addendum, order number 241696-002, November 1993,
        /// section 5.4.1, page 2-756), and for reset "The upper byte of DX (DH) will contain 04
        /// and the lower byte of DX (DL) will contain a CPU type/stepping identifier", Table 5-1
        /// "Intel486 DX CPU 04 1x" (section 5.4, page 2-755).</para>
        /// <para>THE STEPPING DIGIT 5 IS NOT FROM INTEL. The addendum says "Please contact Intel
        /// for stepping ID details", and no Intel document found gives it. 0415h is the value
        /// tables on the web that are not Intel's list for the SL Enhanced Intel486 DX; the
        /// owner chose it on 2026-12-26 (BUGS.md). Until then this constant was 0400h (family 4,
        /// model 0, stepping 0), which the addendum's model number contradicts.</para>
        /// </remarks>
        internal const uint CpuidVersion486DX = 0x00000415;

        /// <summary>
        /// Function 1 EDX — feature flags. Bit 0 = FPU on-chip
        /// (486DX integrated x87). All other features disabled in the
        /// legacy baseline 486 configuration.
        /// </summary>
        /// <remarks>
        /// "EBX[31:0] 00000000, ECX[31:0] 00000000, EDX[31:0] 00000001, bit 0 = FPU"
        /// (SL Enhanced Intel486 data sheet addendum, order number 241696-002, November 1993, section 5.4.1, page 2-756).
        /// The later "Intel486 Processor Family" data sheet (242202-001, December 1994, Appendix
        /// B) prints "EDX[3:1] 1" for the whole family including the DX4 and sends the reader to
        /// a confidential appendix; the addendum is the one document that speaks for this part.
        /// </remarks>
        private const uint CpuidFeatures486DX = 0x00000001;

        // ── 0x0F 0xA2 — CPUID ────────────────────────────────────────────

        /// <summary>
        /// <c>0x0F 0xA2</c> — CPUID. Returns CPU identification and feature
        /// information in EAX/EBX/ECX/EDX based on the function number in
        /// EAX. 80486+ only — wired into Secondary[0xA2] only when the
        /// constructed CPU is 80486 or later. No flags affected.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Function 0 returns max basic function in EAX and the 12-byte
        /// vendor string "GenuineIntel" split across EBX:EDX:ECX. Function
        /// 1 returns version info in EAX, brand/etc in EBX (zero for the
        /// baseline 486), extended features in ECX (zero), and feature
        /// flags in EDX (FPU only). Any other function returns all zeros,
        /// matching the legacy CPUID.cs default path.
        /// </para>
        /// <para>
        /// On real Intel 486 silicon, early steppings did NOT support
        /// CPUID and the encoding raised #UD. The legacy emulator checks
        /// <c>cpuidInfo.id0 == 0</c> and dispatches INT 6 in that case;
        /// the port assumes any CpuLevel.Intel80486 instance has CPUID
        /// support (the filter at the dispatch table level already
        /// guarantees 80386 / 80286 / earlier instances never reach this
        /// handler). A future per-instance "early 486 without CPUID" flag
        /// can be added if a target machine requires it.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80486, Source = "i486 PRM (1992), not in 486prm.txt (the 1992 manual has no CPUID page and no App E row); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        internal static void OpCpuid_0FA2(ref CpuState8086 cpu)
        {
            uint function = cpu.EAX;
            switch (function)
            {
                case 0:
                    // Function 0: vendor ID string + max basic function.
                    // "EAX 1, EBX 756E6547, ECX 6C65746E, EDX 49656E69" (SL Enhanced Intel486 data sheet addendum
                    // addendum, 241696-002, November 1993, section 5.4.1, page 2-755).
                    cpu.EAX = CpuidMaxBasicFunction;
                    cpu.EBX = CpuidVendorId0;
                    cpu.EDX = CpuidVendorId1;
                    cpu.ECX = CpuidVendorId2;
                    break;

                case 1:
                    // Function 1: version info + feature flags.
                    cpu.EAX = CpuidVersion486DX;
                    cpu.EBX = 0;                    // Brand index / CLFLUSH size — zero for basic 486
                    cpu.ECX = 0;                    // Extended features — none on baseline 486
                    cpu.EDX = CpuidFeatures486DX;   // FPU only
                    break;

                default:
                    // "When the parameter passed in EAX is greater than one, the register
                    // values returned upon instruction execution are: EAX 00000000, EBX
                    // 00000000, ECX 00000000, EDX 00000000" (SL Enhanced Intel486 data sheet addendum, order number 241696-002, November 1993,
                    // section 5.4.1, page 2-756).
                    // Unsupported function. Intel spec says return the
                    // highest-basic-leaf data; the legacy returns zeros
                    // and we mirror to stay byte-identical.
                    cpu.EAX = 0;
                    cpu.EBX = 0;
                    cpu.ECX = 0;
                    cpu.EDX = 0;
                    break;
            }
            // CPUID does not affect any flags.
            _ = function;
        }

        // ── 0x0F 0xC8..0xCF — BSWAP r32 ──────────────────────────────────

        /// <summary>
        /// <c>0x0F 0xC8 + rd</c> — BSWAP r32. Reverses the byte order of
        /// the 32-bit register encoded in the low 3 bits of the second
        /// opcode byte (i.e. state.CurrentOpcode AND 0x07 — the
        /// 0x0F escape promotes the secondary opcode into CurrentOpcode).
        /// Register encoding: 0=EAX, 1=ECX, 2=EDX, 3=EBX, 4=ESP, 5=EBP,
        /// 6=ESI, 7=EDI. 80486+ only. No flags affected.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Real 486 silicon swaps all four bytes of the 32-bit register:
        /// <c>0x12345678 → 0x78563412</c>. The port honours that —
        /// Wave 4.5a added the 32-bit register file (EAX / EBX / etc. as
        /// uint, overlapping the 16-bit silicon names via Explicit-layout
        /// FieldOffset aliasing), so a true 32-bit BSWAP is correct.
        /// </para>
        /// <para>
        /// The legacy BSWAP.cs only swaps the low 16 bits (it predates the
        /// 32-bit-register Wave 4.5a) and explicitly notes this is a
        /// limitation. The port supersedes that limitation — the full
        /// 32-bit swap is the silicon-correct behaviour and now matches
        /// what real 486 hardware does.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), App E 486prm.txt line 35342 (page E-6, PDF p.818); ch26 486prm.txt line 24183 (clock unreadable in OCR)")]
        internal static void OpBswap_0FC8(ref CpuState8086 cpu)
        {
            // The 0x0F escape promotes the second byte into CurrentOpcode
            // (see DispatchTable.OpTwoByteEscape). Low 3 bits encode the
            // 32-bit register index.
            int regIndex = cpu.CurrentOpcode & 0x07;
            uint v = ReadReg32(in cpu, regIndex);
            uint swapped = ((v & 0x000000FFu) << 24)
                         | ((v & 0x0000FF00u) << 8)
                         | ((v & 0x00FF0000u) >> 8)
                         | ((v & 0xFF000000u) >> 24);
            WriteReg32(ref cpu, regIndex, swapped);
        }

        // ── Internal helpers — 32-bit register read / write by index ─────
        //
        // Intel canonical register order for the low 3 bits of an opcode
        // (matches the 16-bit Operand.ReadReg16 / WriteReg16 order):
        //   0=A, 1=C, 2=D, 3=B, 4=SP, 5=BP, 6=SI, 7=DI.
        // The CpuState8086 struct uses Explicit-layout aliasing so writing
        // EAX clobbers AX (low 16) and the upper 16 bits in a single store.

        /// <summary>Read a 32-bit GPR by Intel canonical index. Internal — only BSWAP currently uses this.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ReadReg32(in CpuState8086 cpu, int index)
        {
            switch (index)
            {
                case 0: return cpu.EAX;
                case 1: return cpu.ECX;
                case 2: return cpu.EDX;
                case 3: return cpu.EBX;
                case 4: return cpu.ESP;
                case 5: return cpu.EBP;
                case 6: return cpu.ESI;
                case 7: return cpu.EDI;
                default:
                    Logger.Log(
                        $"[8086] ReadReg32 invalid index {index} at CS:{cpu.CS:X4} IP:{(cpu.IP - 1) & 0xFFFF:X4}",
                        Logger.LogLevel.CPU);
                    return 0;
            }
        }

        /// <summary>Write a 32-bit GPR by Intel canonical index. Internal — only BSWAP currently uses this.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteReg32(ref CpuState8086 cpu, int index, uint value)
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
                case 7: cpu.EDI = value; break;
                default:
                    Logger.Log(
                        $"[8086] WriteReg32 invalid index {index} at CS:{cpu.CS:X4} IP:{(cpu.IP - 1) & 0xFFFF:X4}",
                        Logger.LogLevel.CPU);
                    break;
            }
        }

        // ── 0x0F 0xB0 / 0xB1 — CMPXCHG (80486+) ─────────────────────────
        //
        // Compare-and-Exchange: a primitive used for locking and
        // optimistic concurrency.
        //
        //   if (AL == r/m8) { r/m8 = r8;  ZF = 1 }
        //   else            { AL = r/m8;  ZF = 0;  r/m8 = r/m8 }
        //
        // The destination is written in both cases: "The destination operand is written back
        // if the comparison fails ... the destination operand receives a write cycle without
        // regard to the result of the comparison" (Intel SDM vol. 2, CMPXCHG: "ELSE ZF := 0;
        // accumulator := TEMP; DEST := TEMP"). The i486 PRM 1992 agrees in its exceptions:
        // "#GP(0) if the result is in a nonwritable segment" (486prm.txt, CMPXCHG). So a failed
        // compare on a read-only segment or page faults. Until 2026-11-10 the failed case did
        // not write, and did not fault.
        //
        // Flags are set as if a CMP between the implicit accumulator and
        // r/m had been performed (CF, OF, SF, ZF, AF, PF). The 0xB0 form
        // uses AL as the implicit accumulator; 0xB1 uses AX, or EAX with a
        // 32-bit operand size (register and memory r/m alike).

        /// <summary><c>0x0F 0xB0</c> — CMPXCHG r/m8, r8 (80486+). Implicit accumulator AL.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80486, Reg = 6, Mem = 7, Source = "i486 PRM (1992), ch26 486prm.txt line 25310; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpCmpxchg_0FB0_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte al = (byte)(cpu.AX & 0xFF);
            // Flags = CMP AL, r/m  (i.e. AL - r/m).
            FlagCompute.Sub8(ref cpu, al, dst);
            if (al == dst)
            {
                byte src = Operand.ReadReg8(in cpu, m.Reg);
                Operand.WriteRm8(ref cpu, in m, src);
                // ZF was set true by the equal compare; no further work.
            }
            else
            {
                // AL gets the destination value; ZF was false from the compare. The
                // destination is written back unchanged (see above).
                cpu.AX = (ushort)((cpu.AX & 0xFF00) | dst);
                Operand.WriteRm8(ref cpu, in m, dst);
            }
        }

        /// <summary>
        /// <c>0x0F 0xB1</c> — CMPXCHG r/m16, r16 (80486+). Implicit accumulator AX, or EAX with
        /// r/m32, r32 under a 32-bit operand size (register and memory forms).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80486, Reg = 6, Mem = 7, Source = "i486 PRM (1992), ch26 486prm.txt line 25312; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpCmpxchg_0FB1_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                // CMPXCHG r/m32, r32. i486 Processor Programmer's Reference Manual (1990),
                // CMPXCHG, page 26-62: "Compare EAX with r/m dword. If equal, set ZF and load
                // dword reg into r/m dword. Else, clear ZF and load r/m dword into EAX." The
                // whole dword is read and written, in a register and in memory alike. This
                // path used to read and write only the low 16 bits (ReadRm16 / WriteRm16), so
                // a dword compare saw a zero-extended word and a successful exchange stored
                // only half of the new value.
                uint dst = Operand.ReadRm32(ref cpu, in m);
                uint eax = cpu.EAX;
                // Flags as for CMP EAX, r/m32 (same page: "The CF, PF, AF, SF, and OF flags
                // are affected as if a CMP instruction had been executed"), the same operand
                // order as the byte and word forms above.
                FlagCompute.Sub32(ref cpu, eax, dst);
                if (eax == dst)
                {
                    uint src = Operand.ReadReg32(in cpu, m.Reg);
                    Operand.WriteRm32(ref cpu, in m, src);
                }
                else
                {
                    cpu.EAX = dst;
                    Operand.WriteRm32(ref cpu, in m, dst);   // written back unchanged
                }
            }
            else
            {
                ushort dst = Operand.ReadRm16(ref cpu, in m);
                ushort ax = cpu.AX;
                FlagCompute.Sub16(ref cpu, ax, dst);
                if (ax == dst)
                {
                    ushort src = Operand.ReadReg16(in cpu, m.Reg);
                    Operand.WriteRm16(ref cpu, in m, src);
                }
                else
                {
                    cpu.AX = dst;
                    Operand.WriteRm16(ref cpu, in m, dst);   // written back unchanged
                }
            }
        }

        // ── 0x0F 0xC0 / 0xC1 — XADD (80486+) ────────────────────────────
        //
        // Exchange-and-Add: TEMP = r/m + r; r = r/m; r/m = TEMP.
        // Flags set as if ADD r/m, r had been performed.

        /// <summary><c>0x0F 0xC0</c> — XADD r/m8, r8 (80486+).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 34090; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpXadd_0FC0_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte sum = FlagCompute.Add8(ref cpu, dst, src);   // sets ADD flags
            Operand.WriteReg8(ref cpu, m.Reg, dst);           // r gets ORIGINAL r/m
            Operand.WriteRm8(ref cpu, in m, sum);             // r/m gets sum
        }

        /// <summary>
        /// <c>0x0F 0xC1</c> — XADD r/m16, r16 (80486+), or XADD r/m32, r32 under a 32-bit operand size.
        /// </summary>
        /// <remarks>
        /// i486 Processor Programmer's Reference Manual (1990), XADD, page 26-283: the same
        /// opcode is "XADD r/m32,r32 ... Exchange dword register and r/m dword; load sum into
        /// r/m dword" when the operand size is 32 bits, with the flags "affected as if an ADD
        /// instruction had been executed". This handler used to run the 16-bit form whatever
        /// the operand size, so the top 16 bits of both operands were never added or exchanged.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 34091; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpXadd_0FC1_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint dst32 = Operand.ReadRm32(ref cpu, in m);
                uint src32 = Operand.ReadReg32(in cpu, m.Reg);
                uint sum32 = FlagCompute.Add32(ref cpu, dst32, src32);   // sets ADD flags
                Operand.WriteReg32(ref cpu, m.Reg, dst32);              // r gets ORIGINAL r/m
                Operand.WriteRm32(ref cpu, in m, sum32);                // r/m gets sum
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort sum = FlagCompute.Add16(ref cpu, dst, src);
            Operand.WriteReg16(ref cpu, m.Reg, dst);
            Operand.WriteRm16(ref cpu, in m, sum);
        }

        // ── 0x0F 0x08 / 0x09 — INVD / WBINVD (80486+ cache management) ─

        /// <summary><c>0x0F 0x08</c> — INVD (80486+). Invalidate internal caches without writeback. No operands, no flags. We have no cache to model — log + no-op.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80486, Reg = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 29231; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpInvd_0F08(ref CpuState8086 cpu)
        {
            // Privileged (i486 PRM 1992, 486prm.txt lines 21338-21348): #GP(0) at CPL above 0
            // and in virtual-8086 mode. Until 2026-11-09 it ran at any privilege
            // (V86TrapRestartTests). Otherwise nothing to do: the 486's internal cache is
            // write-through, so emptying it loses no data, and no cache is modelled.
            if (RaiseGpIfCplNonZero(ref cpu))
            {
                return;
            }
            Logger.Log(
                $"[8086] INVD (stub) at CS:{cpu.CS:X4} IP:{cpu.IP:X4}",
                Logger.LogLevel.CPU);
        }

        /// <summary><c>0x0F 0x09</c> — WBINVD (80486+). Write back then invalidate internal caches. No operands, no flags. We have no cache — log + no-op.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80486, Reg = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 34048; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpWbinvd_0F09(ref CpuState8086 cpu)
        {
            // Privileged (i486 PRM 1992, 486prm.txt lines 21338-21348): #GP(0) at CPL above 0
            // and in virtual-8086 mode. Until 2026-11-09 it ran at any privilege
            // (V86TrapRestartTests). Otherwise nothing to do: the 486's internal cache is
            // write-through, so emptying it loses no data, and no cache is modelled.
            if (RaiseGpIfCplNonZero(ref cpu))
            {
                return;
            }
            Logger.Log(
                $"[8086] WBINVD (stub) at CS:{cpu.CS:X4} IP:{cpu.IP:X4}",
                Logger.LogLevel.CPU);
        }
    }
}
