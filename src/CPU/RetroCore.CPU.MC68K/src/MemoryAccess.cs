//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Memory access helpers that operate on CpuState.Bus.
    /// Handles address masking, address error checks, and PC-relative fetches.
    ///
    /// <para>
    /// MMU dispatch precedence (Option E architecture):
    /// </para>
    /// <list type="number">
    ///   <item><description>If <see cref="CpuState.Translator"/> is non-null, translate via
    ///   the plug-in and dispatch to <see cref="CpuState.PhysicalBus"/>.<c>ReadPhysical*</c>
    ///   / <c>WritePhysical*</c>.</description></item>
    ///   <item><description>Otherwise, if <see cref="CpuState.MmuEnabled"/> is non-zero,
    ///   fall through to the legacy <see cref="MmuTranslator"/> static helper. Existing
    ///   1500+ MC68K test fixtures use this path because they don't plug in a translator.</description></item>
    ///   <item><description>Otherwise, direct <see cref="CpuState.Bus"/>.<c>ReadMemory*</c> /
    ///   <c>WriteMemory*</c> (flat machines: Atari ST, Mac 128, classic 68000 setups).</description></item>
    /// </list>
    /// <para>
    /// Once Sun-3x / Mac IIci / Mac SE-30 ports adopt the plug-in path, the legacy
    /// <see cref="MmuTranslator"/> branch becomes unused and can be removed.
    /// See <c>retrocore-cpu-mmu</c> skill for the migration playbook.
    /// </para>
    /// </summary>
    public static class MemoryAccess
    {
        /// <summary>
        /// Map a <see cref="TranslationFault"/> from the translator plug-in onto the
        /// 68K trap vector the CPU should raise. Defined as a switch expression so the
        /// JIT folds it; the hot path only calls it on fault.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static TrapVector FaultToTrap(TranslationFault fault) => fault switch
        {
            TranslationFault.None => TrapVector.BusError, // unreachable
            TranslationFault.BusError => TrapVector.BusError,
            TranslationFault.PageFault => TrapVector.BusError, // 68K signals via BusError frame
            TranslationFault.ProtectionError => TrapVector.BusError,
            TranslationFault.WriteToReadOnly => TrapVector.BusError,
            TranslationFault.SupervisorViolation => TrapVector.BusError,
            _ => TrapVector.BusError,
        };
        /// <summary>
        /// Fetch a 16-bit word at PC and advance PC by 2.
        /// Sets FC to program space (supervisor=6, user=2) per Motorola spec.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort FetchWord(ref CpuState cpu)
        {
            // 68030 instruction cache (EI-gated). Off for every non-030-boot path,
            // so the common case falls straight through with a single branch.
            if (cpu.ICacheEnabled != 0) return FetchWordCached(ref cpu);

            uint addr = cpu.PC & cpu.AddressMask;
            if ((addr & 1) != 0)
            {
                ThrowAddressError(ref cpu, addr, isRead: true);
            }
            cpu.PC += 2;
            // FC = program space for instruction/extension word fetches.
            // ALWAYS use program space FC here — never the MOVES FunctionCodeOverride.
            // On real 68K hardware, instruction stream fetches always use FC=6 (supervisor)
            // or FC=2 (user), regardless of MOVES SFC/DFC settings.
            cpu.FunctionCode = cpu.SupervisorFlag != 0 ? 6 : 2;

            // Option E plug-in path — preferred for new MMU machines.
            if (cpu.Translator != null) return TranslatedRead16(ref cpu, addr, AccessKind.InstructionFetch);

            // Legacy path — 68030 PMMU via static helper. Retained until all
            // PMMU machines plug in Mc68030Pmmu via cpu.Translator.
            if (cpu.MmuEnabled != 0)
                addr = MmuTranslator.TranslateAddress(ref cpu, addr, isRead: true, bytes: 2);
            if (cpu.AccessClock != null)
            {
                if (cpu.Is020Plus != 0) return ClockedFetchWord(ref cpu, addr);
                ReportAccess(ref cpu, addr, false);
            }
            return cpu.Bus.ReadMemory16(addr);
        }

        /// <summary>
        /// Fetch a 32-bit long at PC and advance PC by 4.
        /// Sets FC to program space (supervisor=6, user=2) per Motorola spec.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint FetchLong(ref CpuState cpu)
        {
            // 68030 instruction cache (EI-gated): serve the long as two cached words
            // so the same logical-tagged cache handles word- and long-aligned fetches.
            if (cpu.ICacheEnabled != 0)
            {
                uint a = cpu.PC & cpu.AddressMask;
                cpu.PC += 4;
                int fc = cpu.SupervisorFlag != 0 ? 6 : 2;
                cpu.FunctionCode = fc;
                uint hi = ReadInstrWordCached(ref cpu, a, fc);
                uint lo = ReadInstrWordCached(ref cpu, (a + 2) & cpu.AddressMask, fc);
                return (hi << 16) | lo;
            }

            uint addr = cpu.PC & cpu.AddressMask;
            cpu.PC += 4;
            // FC = program space — never uses MOVES FunctionCodeOverride
            cpu.FunctionCode = cpu.SupervisorFlag != 0 ? 6 : 2;

            if (cpu.Translator != null) return TranslatedFetchLong(ref cpu, addr);

            if (cpu.MmuEnabled != 0)
            {
                if (IsOverPageBorder(addr, 4)) return FetchLongOverPageBorder(ref cpu, addr);
                addr = MmuTranslator.TranslateAddress(ref cpu, addr, isRead: true);
            }
            if (cpu.AccessClock != null)
            {
                if (cpu.Is020Plus == 0) return ClockedReadLong(ref cpu, addr);
                uint high = ClockedFetchWord(ref cpu, addr);
                return (high << 16) | ClockedFetchWord(ref cpu, (addr + 2) & cpu.AddressMask);
            }
            return cpu.Bus.ReadMemory32(addr);
        }

        /// <summary>
        /// True when a 32-bit access at <paramref name="addr"/> is more than one bus cycle, so
        /// each part must go through the address translator on its own.
        /// </summary>
        /// <param name="cpu">CPU state (for the CPU level).</param>
        /// <param name="addr">Masked logical address of the long.</param>
        /// <returns>True for every long on a 68000/68010, and for a long that is not long-aligned on a 68020 or later.</returns>
        /// <remarks>
        /// <para>The 68000 and 68010 have a 16-bit data bus, so a long is two word bus cycles, at A
        /// and A+2. An external MMU (the Sun-2 MMU, for one) translates each cycle on its own, and
        /// the two words of a long that straddles a page boundary go to two different physical
        /// pages. A 68020 or later has a 32-bit bus and does an aligned long in one cycle, but
        /// splits a misaligned one into several.</para>
        /// <para>This used to translate only the first address and then do one 32-bit physical
        /// access, so the second word of a long across a page boundary went to the wrong physical
        /// page. SunOS 4.0.3 on the Sun-2 hit it in splx(): the saved status register was pushed
        /// with MOVE.L to 0x37FE-0x3801, across the 0x3800 page boundary of the kernel stack, the
        /// word read back from 0x3800 was not the one written, and the kernel dropped into user
        /// mode at a kernel address. The legacy Sun-2 machine read and wrote longs as two words,
        /// each with its own translation (MachineSun2Memory.ReadMemoryL / WriteMemoryL).</para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool LongNeedsTwoCycles(ref CpuState cpu, uint addr)
        {
            return cpu.Is020Plus == 0 || (addr & 3) != 0;
        }

        // ── Accesses over the border of two pages ────

        // The smallest page of the 68030. An access that does not leave 256 bytes does not leave a page of any size.
        private const uint SmallestPage = 0x100;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsOverPageBorder(uint addr, uint bytes) => (addr & (SmallestPage - 1)) > SmallestPage - bytes;

        /// <summary>
        /// Reads a word or long that may lie in two pages. Each bus cycle is translated by itself, because the second
        /// page can be anywhere in memory, or not there.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state, with the function code of the access.
        /// </param>
        /// <param name="addr">
        /// The logical address.
        /// </param>
        /// <param name="bytes">
        /// 2 or 4.
        /// </param>
        /// <returns>
        /// The data.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint ReadOverPageBorder(ref CpuState cpu, uint addr, int bytes)
        {
            uint value = 0;
            uint physical = 0;
            for (int i = 0; i < bytes; i++)
            {
                NextByteOverPageBorder(ref cpu, addr, i, bytes, isRead: true, ref physical);
                value = (value << 8) | cpu.Bus.ReadMemory(physical);
            }
            cpu.AccessBytesBefore = 0;
            if (cpu.Is060 != 0) CountMisaligned(ref cpu, addr, (uint)bytes, isWrite: false);
            return value;
        }

        /// <summary>
        /// Writes a word or long that may lie in two pages. See <see cref="ReadOverPageBorder"/>.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state, with the function code of the access.
        /// </param>
        /// <param name="addr">
        /// The logical address.
        /// </param>
        /// <param name="value">
        /// The data, in the low bytes.
        /// </param>
        /// <param name="bytes">
        /// 2 or 4.
        /// </param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteOverPageBorder(ref CpuState cpu, uint addr, uint value, int bytes)
        {
            uint physical = 0;
            for (int i = 0; i < bytes; i++)
            {
                NextByteOverPageBorder(ref cpu, addr, i, bytes, isRead: false, ref physical);
                cpu.Bus.WriteMemory(physical, (byte)(value >> ((bytes - 1 - i) * 8)));
            }
            cpu.AccessBytesBefore = 0;
            if (cpu.Is060 != 0) CountMisaligned(ref cpu, addr, (uint)bytes, isWrite: true);
        }

        // The border of two pages is also where the second bus cycle starts: the first cycle ends at an address that
        // divides by four.
        private static void NextByteOverPageBorder(ref CpuState cpu, uint addr, int i, int bytes, bool isRead, ref uint physical)
        {
            uint logical = (addr + (uint)i) & cpu.AddressMask;
            if (i != 0 && (logical & 3) != 0)
            {
                physical++;
                return;
            }

            cpu.AccessBytesBefore = i;
            physical = MmuTranslator.TranslateAddress(ref cpu, logical, isRead, bytes);
            if (cpu.AccessClock == null) return;
            ReportAccess(ref cpu, physical, !isRead);
            if (i != 0) cpu.ClocksInTable -= cpu.TableClocksPerCycle;   // the table counts one cycle for the operand
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint FetchLongOverPageBorder(ref CpuState cpu, uint addr)
        {
            uint high = FetchTranslatedWord(ref cpu, addr);
            return (high << 16) | FetchTranslatedWord(ref cpu, (addr + 2) & cpu.AddressMask);
        }

        private static ushort FetchTranslatedWord(ref CpuState cpu, uint addr)
        {
            uint physical = MmuTranslator.TranslateAddress(ref cpu, addr, isRead: true, bytes: 2);
            return cpu.AccessClock != null ? ClockedFetchWord(ref cpu, physical) : cpu.Bus.ReadMemory16(physical);
        }

        // ── Accesses through the address translator (CpuState.Translator) ────
        //
        // These, the address errors and MmuTranslator.TranslateAddress are methods of their own and not
        // inlined. The operand methods (EAExecute) hold up to thirty memory accesses each. With all of
        // this inside every one, ReadEA was 20 KB of machine code and cleared 1.2 KB of its stack on
        // each call, also on a machine without address translation.

        /// <summary>
        /// Raises the address error of a word or long access at an odd address.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked address of the access.</param>
        /// <param name="isRead">True for a read.</param>
        [DoesNotReturn]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowAddressError(ref CpuState cpu, uint addr, bool isRead)
        {
            throw new Cpu68KTrapException(TrapVector.AddressError, cpu.PC, cpu.PPC, addr, isRead);
        }

        /// <summary>
        /// Asks the plug-in translator for the physical address.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state, with the function code of the access.
        /// </param>
        /// <param name="addr">
        /// The logical address.
        /// </param>
        /// <param name="kind">
        /// Read, write or instruction fetch.
        /// </param>
        /// <param name="pa">
        /// The physical address.
        /// </param>
        /// <param name="space">
        /// The space of the physical bus.
        /// </param>
        /// <param name="fault">
        /// The reason, when it refuses.
        /// </param>
        /// <returns>
        /// False when the translator refuses: a fault, or a debugger that watches (see
        /// <see cref="LogicalAccessWatch"/>). The caller goes on in <see cref="RefusedRead"/> or
        /// <see cref="RefusedWrite"/>.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Translate(ref CpuState cpu, uint addr, AccessKind kind, out uint pa, out int space, out TranslationFault fault)
        {
            return cpu.Translator!.Translate(addr, kind, cpu.FunctionCode, out pa, out space, out fault);
        }

        /// <summary>
        /// A read the translator refused: a bus error, or an access a debugger watches.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state.
        /// </param>
        /// <param name="fault">
        /// The reason.
        /// </param>
        /// <param name="addr">
        /// The logical address.
        /// </param>
        /// <param name="kind">
        /// Read or instruction fetch.
        /// </param>
        /// <param name="bytes">
        /// The size of the bus cycle: 1, 2 or 4.
        /// </param>
        /// <returns>
        /// The data.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint RefusedRead(ref CpuState cpu, TranslationFault fault, uint addr, AccessKind kind, int bytes)
        {
            uint pa = LocateWatched(ref cpu, fault, addr, kind, out LogicalAccessWatch watch, out int space);
            if (bytes != 4 && cpu.AccessClock != null && cpu.Is020Plus == 0) ReportAccess(ref cpu, pa, false);
            uint value;
            if (cpu.AccessClock != null && cpu.Is020Plus != 0)
            {
                value = ClockedRead020(ref cpu, pa, kind, bytes);
            }
            else if (watch.Inner != null)
            {
                value = bytes switch
                {
                    1 => cpu.PhysicalBus!.ReadPhysical(pa, space),
                    2 => cpu.PhysicalBus!.ReadPhysical16(pa, space),
                    _ => cpu.PhysicalBus!.ReadPhysical32(pa, space),
                };
            }
            else
            {
                value = bytes switch
                {
                    1 => cpu.Bus.ReadMemory(pa),
                    2 => cpu.Bus.ReadMemory16(pa),
                    _ => cpu.AccessClock != null ? ClockedReadLong(ref cpu, pa) : cpu.Bus.ReadMemory32(pa),
                };
            }

            if (kind != AccessKind.InstructionFetch) watch.Report(ref cpu, addr, value, bytes, isWrite: false);
            else if (((cpu.PC - (uint)bytes) & cpu.AddressMask) == addr) watch.LeaveIfDone(ref cpu); // PC is past the last word already
            return value;
        }

        /// <summary>
        /// A write the translator refused: a bus error, or an access a debugger watches.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state.
        /// </param>
        /// <param name="fault">
        /// The reason.
        /// </param>
        /// <param name="addr">
        /// The logical address.
        /// </param>
        /// <param name="value">
        /// The data, in the low bytes.
        /// </param>
        /// <param name="bytes">
        /// The size of the bus cycle: 1, 2 or 4.
        /// </param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RefusedWrite(ref CpuState cpu, TranslationFault fault, uint addr, uint value, int bytes)
        {
            uint pa = LocateWatched(ref cpu, fault, addr, AccessKind.Write, out LogicalAccessWatch watch, out int space);
            bool isOddWord = bytes == 2 && (pa & 1) != 0;   // only a 68020 or later gets here with one
            if (bytes != 4 && !isOddWord && cpu.AccessClock != null) ReportAccess(ref cpu, pa, true);
            if (watch.Inner != null)
            {
                if (bytes == 1) cpu.PhysicalBus!.WritePhysical(pa, space, (byte)value);
                else if (bytes == 2) cpu.PhysicalBus!.WritePhysical16(pa, space, (ushort)value);
                else cpu.PhysicalBus!.WritePhysical32(pa, space, value);
            }
            else if (bytes == 1) cpu.Bus.WriteMemory(pa, (byte)value);
            else if (isOddWord && cpu.AccessClock != null) ClockedWriteOddWord(ref cpu, pa, (ushort)value);
            else if (bytes == 2) cpu.Bus.WriteMemory16(pa, (ushort)value);
            else if (cpu.AccessClock != null) ClockedWriteLong(ref cpu, pa, value);
            else cpu.Bus.WriteMemory32(pa, value);

            watch.Report(ref cpu, addr, value, bytes, isWrite: true);
        }

        /// <summary>
        /// The physical address of a watched access, by the way the machine has without the watch.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state.
        /// </param>
        /// <param name="fault">
        /// The reason.
        /// </param>
        /// <param name="addr">
        /// The logical address.
        /// </param>
        /// <param name="kind">
        /// Read, write or instruction fetch.
        /// </param>
        /// <param name="watch">
        /// The watch.
        /// </param>
        /// <param name="space">
        /// The space of the physical bus.
        /// </param>
        /// <returns>
        /// The physical address. A fault is thrown as the CPU's bus error.
        /// </returns>
        private static uint LocateWatched(ref CpuState cpu, TranslationFault fault, uint addr, AccessKind kind, out LogicalAccessWatch watch, out int space)
        {
            if (cpu.Translator is LogicalAccessWatch found)
            {
                watch = found;
                space = 0;
                if (found.Inner == null)
                {
                    return cpu.MmuEnabled != 0 ? MmuTranslator.TranslateAddress(ref cpu, addr, isRead: kind != AccessKind.Write) : addr;
                }

                if (found.Inner.Translate(addr, kind, cpu.FunctionCode, out uint pa, out space, out fault)) return pa;
            }

            throw new Cpu68KTrapException(FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: kind != AccessKind.Write);
        }

        /// <summary>Translates one byte bus cycle and reads it.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked logical address of the byte.</param>
        /// <returns>The byte.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static byte TranslatedRead8(ref CpuState cpu, uint addr)
        {
            if (!Translate(ref cpu, addr, AccessKind.Read, out uint pa, out int space, out TranslationFault fault)) return (byte)RefusedRead(ref cpu, fault, addr, AccessKind.Read, 1);
            if (cpu.AccessClock != null) ReportAccess(ref cpu, pa, false);
            return cpu.PhysicalBus!.ReadPhysical(pa, space);
        }

        /// <summary>Translates one word bus cycle and reads it.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked logical address of the word.</param>
        /// <param name="kind">Read or instruction fetch.</param>
        /// <returns>The word.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ushort TranslatedRead16(ref CpuState cpu, uint addr, AccessKind kind)
        {
            if (IsOverPageBorder(addr, 2))
            {
                // Only an odd address can get here: a byte in each page.
                uint high = TranslatedRead8(ref cpu, addr);
                return (ushort)((high << 8) | TranslatedRead8(ref cpu, (addr + 1) & cpu.AddressMask));
            }

            if (!Translate(ref cpu, addr, kind, out uint pa, out int space, out TranslationFault fault)) return (ushort)RefusedRead(ref cpu, fault, addr, kind, 2);
            if (cpu.AccessClock != null) ReportAccess(ref cpu, pa, false);
            return cpu.PhysicalBus!.ReadPhysical16(pa, space);
        }

        /// <summary>Translates and fetches a long of the instruction stream.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked logical address of the long.</param>
        /// <returns>The long.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint TranslatedFetchLong(ref CpuState cpu, uint addr)
        {
            if (LongNeedsTwoCycles(ref cpu, addr))
            {
                // Two bus cycles, each translated: see LongNeedsTwoCycles.
                uint hi = TranslatedRead16(ref cpu, addr, AccessKind.InstructionFetch);
                uint lo = TranslatedRead16(ref cpu, (addr + 2) & cpu.AddressMask, AccessKind.InstructionFetch);
                return (hi << 16) | lo;
            }

            if (!Translate(ref cpu, addr, AccessKind.InstructionFetch, out uint pa, out int space, out TranslationFault fault)) return RefusedRead(ref cpu, fault, addr, AccessKind.InstructionFetch, 4);
            return cpu.PhysicalBus!.ReadPhysical32(pa, space);
        }

        /// <summary>Translates and reads a long.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked logical address of the long.</param>
        /// <returns>The long.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint TranslatedRead32(ref CpuState cpu, uint addr)
        {
            if (LongNeedsTwoCycles(ref cpu, addr))
            {
                // Separate bus cycles, each translated: see LongNeedsTwoCycles.
                if ((addr & 1) != 0)
                {
                    // 68020+ odd address: byte, aligned word, byte.
                    uint b0 = TranslatedRead8(ref cpu, addr);
                    uint w = TranslatedRead16(ref cpu, (addr + 1) & cpu.AddressMask, AccessKind.Read);
                    uint b3 = TranslatedRead8(ref cpu, (addr + 3) & cpu.AddressMask);
                    return (b0 << 24) | (w << 8) | b3;
                }

                uint hi = TranslatedRead16(ref cpu, addr, AccessKind.Read);
                uint lo = TranslatedRead16(ref cpu, (addr + 2) & cpu.AddressMask, AccessKind.Read);
                return (hi << 16) | lo;
            }

            if (!Translate(ref cpu, addr, AccessKind.Read, out uint pa, out int space, out TranslationFault fault)) return RefusedRead(ref cpu, fault, addr, AccessKind.Read, 4);
            return cpu.PhysicalBus!.ReadPhysical32(pa, space);
        }

        /// <summary>Translates one byte bus cycle and writes it.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked logical address of the byte.</param>
        /// <param name="value">The byte.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TranslatedWrite8(ref CpuState cpu, uint addr, byte value)
        {
            if (Translate(ref cpu, addr, AccessKind.Write, out uint pa, out int space, out TranslationFault fault))
            {
                if (cpu.AccessClock != null) ReportAccess(ref cpu, pa, true);
                cpu.PhysicalBus!.WritePhysical(pa, space, value);
                return;
            }

            RefusedWrite(ref cpu, fault, addr, value, 1);
        }

        /// <summary>Translates one word bus cycle and writes it.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked logical address of the word.</param>
        /// <param name="value">The word.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TranslatedWrite16(ref CpuState cpu, uint addr, ushort value)
        {
            if (IsOverPageBorder(addr, 2))
            {
                TranslatedWrite8(ref cpu, addr, (byte)(value >> 8));
                TranslatedWrite8(ref cpu, (addr + 1) & cpu.AddressMask, (byte)value);
                return;
            }

            if (Translate(ref cpu, addr, AccessKind.Write, out uint pa, out int space, out TranslationFault fault))
            {
                if (cpu.AccessClock != null) ReportAccess(ref cpu, pa, true);
                cpu.PhysicalBus!.WritePhysical16(pa, space, value);
                return;
            }

            RefusedWrite(ref cpu, fault, addr, value, 2);
        }

        /// <summary>Translates and writes a long.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked logical address of the long.</param>
        /// <param name="value">The long.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TranslatedWrite32(ref CpuState cpu, uint addr, uint value)
        {
            if (LongNeedsTwoCycles(ref cpu, addr))
            {
                // Separate bus cycles, each translated: see LongNeedsTwoCycles.
                if ((addr & 1) != 0)
                {
                    // 68020+ odd address: byte, aligned word, byte.
                    TranslatedWrite8(ref cpu, addr, (byte)(value >> 24));
                    TranslatedWrite16(ref cpu, (addr + 1) & cpu.AddressMask, (ushort)(value >> 8));
                    TranslatedWrite8(ref cpu, (addr + 3) & cpu.AddressMask, (byte)value);
                    return;
                }

                TranslatedWrite16(ref cpu, addr, (ushort)(value >> 16));
                TranslatedWrite16(ref cpu, (addr + 2) & cpu.AddressMask, (ushort)value);
                return;
            }

            if (Translate(ref cpu, addr, AccessKind.Write, out uint pa, out int space, out TranslationFault fault))
            {
                cpu.PhysicalBus!.WritePhysical32(pa, space, value);
                return;
            }

            RefusedWrite(ref cpu, fault, addr, value, 4);
        }

        // ── Reporting each access to the clock (CpuState.AccessClock) ──────

        // A 68000 bus cycle is four clocks and moves its data in the second half (M68000 User's
        // Manual, "Bus operation"), so the access is reported two clocks into it. The three clocks
        // of a 68020 bus cycle (MC68020 User's Manual, "Bus operation") are set in AttachAccessClock.
        private const int ClocksBeforeData = 2;

        /// <summary>
        /// Tells the clock that a word or byte bus cycle is about to move its data, and takes the
        /// wait clocks.
        /// </summary>
        /// <remarks>
        /// Only the clocks of the bus cycles themselves are reported here. What an instruction spends
        /// between them comes at its end, so a data access can be reported too early in an
        /// instruction that thinks first (measured with BusAccessOrderMeasurement).
        /// </remarks>
        /// <param name="cpu">
        /// CPU state.
        /// </param>
        /// <param name="addr">
        /// Address on the bus.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReportAccess(ref CpuState cpu, uint addr, bool isWrite)
        {
            if (cpu.DataCacheOn != 0) Mc68040Caches.Access(ref cpu, addr, isWrite);
            else ReportBusCycle(ref cpu, addr, isWrite);
        }

        /// <summary>
        /// Tells the clock of one bus cycle, without asking a cache. See <see cref="ReportAccess"/>.
        /// </summary>
        /// <param name="cpu">
        /// CPU state.
        /// </param>
        /// <param name="addr">
        /// Address on the bus.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        internal static void ReportBusCycle(ref CpuState cpu, uint addr, bool isWrite)
        {
            bool first = cpu.BusCycleClocks == 0;
            int clocks = cpu.BusCycleClocks + ClocksBeforeData - cpu.ReportedClocks;
            cpu.ReportedClocks += clocks;
            cpu.BusCycleClocks += cpu.ClocksPerBusCycle;
            if (first) cpu.BusCycleClocks += cpu.OverlapClocks;
            cpu.ClocksInTable += cpu.TableClocksPerCycle;
            cpu.WaitClocks += cpu.AccessClock!.BeforeAccess(clocks, addr, isWrite);
        }

        /// <summary>
        /// Counts clocks in which the CPU works without the bus before its next access.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state.
        /// </param>
        /// <param name="clocks">
        /// The number of clocks. They are part of the instruction's own count, not added to it.
        /// </param>
        /// <remarks>
        /// These are clocks of a 68000. What a 68020 spends beside its accesses is counted for the whole
        /// instruction at its end, so nothing is counted here for it.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WorkWithoutBus(ref CpuState cpu, int clocks)
        {
            if (cpu.Is020Plus == 0) cpu.BusCycleClocks += clocks;
        }

        /// <summary>
        /// Counts the clock a 68020 works after each read of a MOVEM from memory, before the next one. Where the
        /// next read must wait for the bus, it costs nothing.
        /// </summary>
        /// <param name="cpu">
        /// The CPU's state.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WorkAfterReadOfMany(ref CpuState cpu)
        {
            // MC68020 User's Manual, 9.2.7: four clocks for a register, three of them the bus cycle.
            if (cpu.Is020Plus == 0 || cpu.AccessClock == null) return;
            cpu.BusCycleClocks++;
            cpu.ClocksInTable++;
        }

        /// <summary>
        /// Reports the fetch of a branch's target word that the instruction itself does.
        /// </summary>
        /// <remarks>
        /// A branch ends with the first two words of its target fetched. The handlers do not read the
        /// first of them, as the next instruction does; only its time is reported here.
        /// </remarks>
        /// <param name="cpu">
        /// The CPU's state after the branch.
        /// </param>
        internal static void ReportTargetFetch(ref CpuState cpu) => ReportAccess(ref cpu, cpu.PC & cpu.AddressMask, false);

        /// <summary>
        /// Reads a long as the two word bus cycles of a 16-bit data bus, high word first, or as one
        /// bus cycle on a 68020 where the memory is 32 bits wide and the address divides by four.
        /// </summary>
        /// <param name="cpu">
        /// CPU state.
        /// </param>
        /// <param name="addr">
        /// Address of the high word.
        /// </param>
        /// <returns>
        /// The long.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint ClockedReadLong(ref CpuState cpu, uint addr)
        {
            if (cpu.Is020Plus != 0)
            {
                if ((addr & 3) != 0 && cpu.Is060 != 0) CountMisaligned(ref cpu, addr, 4, isWrite: false);
                if ((addr & 1) != 0) return ReadOddLong(ref cpu, addr);
                if ((addr & 2) == 0 && cpu.AccessClock!.Is32BitsWide(addr))
                {
                    ReportAccess(ref cpu, addr, false);
                    return cpu.Bus.ReadMemory32(addr);
                }
            }
            ReportAccess(ref cpu, addr, false);
            uint high = cpu.Bus.ReadMemory16(addr);
            uint low = (addr + 2) & cpu.AddressMask;
            ReportAccess(ref cpu, low, false);
            cpu.ClocksInTable -= cpu.TableClocksPerCycle;
            return (high << 16) | cpu.Bus.ReadMemory16(low);
        }

        /// <summary>
        /// Writes a long as one bus cycle where the memory is 32 bits wide and the address divides
        /// by four, or as word bus cycles, high word first.
        /// </summary>
        /// <param name="cpu">
        /// CPU state.
        /// </param>
        /// <param name="addr">
        /// Address of the high word.
        /// </param>
        /// <param name="value">
        /// The long.
        /// </param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClockedWriteLong(ref CpuState cpu, uint addr, uint value)
        {
            uint low = (addr + 2) & cpu.AddressMask;
            if (cpu.Is020Plus != 0)
            {
                if ((addr & 3) != 0 && cpu.Is060 != 0) CountMisaligned(ref cpu, addr, 4, isWrite: true);
                if ((addr & 1) != 0)
                {
                    ClockedWriteOddWord(ref cpu, addr, (ushort)(value >> 16));
                    ClockedWriteOddWord(ref cpu, low, (ushort)value);
                    cpu.ClocksInTable -= cpu.TableClocksPerCycle;
                    return;
                }
                if ((addr & 2) == 0 && cpu.AccessClock!.Is32BitsWide(addr))
                {
                    ReportAccess(ref cpu, addr, true);
                    cpu.Bus.WriteMemory32(addr, value);
                    return;
                }
            }
            // The 68000 writes the low word first in some instructions (add, subtract and logic to
            // memory); that is not done here yet.
            ReportAccess(ref cpu, addr, true);
            cpu.Bus.WriteMemory16(addr, (ushort)(value >> 16));
            ReportAccess(ref cpu, low, true);
            cpu.ClocksInTable -= cpu.TableClocksPerCycle;
            cpu.Bus.WriteMemory16(low, (ushort)value);
        }

        // Only a 68020 or later comes here: a word or long at an odd address. It is read as bytes, two
        // to a bus cycle, so that no device sees a wide access at an odd address. The real CPU needs
        // one cycle less for some of them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ushort ClockedReadOddWord(ref CpuState cpu, uint addr)
        {
            if (cpu.Is060 != 0) CountMisaligned(ref cpu, addr, 2, isWrite: false);
            ReportAccess(ref cpu, addr, false);
            int high = cpu.Bus.ReadMemory(addr);
            uint low = (addr + 1) & cpu.AddressMask;
            if ((low & 3) == 0)
            {
                ReportAccess(ref cpu, low, false);
                cpu.ClocksInTable -= cpu.TableClocksPerCycle;
            }
            return (ushort)((high << 8) | cpu.Bus.ReadMemory(low));
        }

        // A read of a 68020 on a plain bus that a debugger watches: the same bus cycles as without the watch.
        private static uint ClockedRead020(ref CpuState cpu, uint addr, AccessKind kind, int bytes)
        {
            if (kind == AccessKind.InstructionFetch)
            {
                uint word = ClockedFetchWord(ref cpu, addr);
                return bytes == 2 ? word : (word << 16) | ClockedFetchWord(ref cpu, (addr + 2) & cpu.AddressMask);
            }

            if (bytes == 4) return ClockedReadLong(ref cpu, addr);
            if (bytes == 2 && (addr & 1) != 0) return ClockedReadOddWord(ref cpu, addr);
            ReportAccess(ref cpu, addr, false);
            return bytes == 1 ? cpu.Bus.ReadMemory(addr) : cpu.Bus.ReadMemory16(addr);
        }

        private static uint ReadOddLong(ref CpuState cpu, uint addr)
        {
            uint high = ClockedReadOddWord(ref cpu, addr);
            cpu.ClocksInTable -= cpu.TableClocksPerCycle;
            return (high << 16) | ClockedReadOddWord(ref cpu, (addr + 2) & cpu.AddressMask);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClockedWriteOddWord(ref CpuState cpu, uint addr, ushort value)
        {
            if (cpu.Is060 != 0) CountMisaligned(ref cpu, addr, 2, isWrite: true);
            ReportAccess(ref cpu, addr, true);
            cpu.Bus.WriteMemory(addr, (byte)(value >> 8));
            uint low = (addr + 1) & cpu.AddressMask;
            if ((low & 3) == 0)
            {
                ReportAccess(ref cpu, low, true);
                cpu.ClocksInTable -= cpu.TableClocksPerCycle;
            }
            cpu.Bus.WriteMemory(low, (byte)value);
        }

        // M68060 User's Manual, section 10.2, assumption 5: in a cached page an operand that is not aligned takes one clock
        // more to read, and two to write or to read and write. A long at an odd address comes here again for each of its
        // words, which are inside the operand that was counted.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CountMisaligned(ref CpuState cpu, uint addr, uint bytes, bool isWrite)
        {
            if (cpu.DataCacheOn == 0 || cpu.CacheMode >= Mc68040Caches.NotCached) return;
            bool isInside = cpu.MisalignedBytes != 0 && addr - cpu.MisalignedAddress <= cpu.MisalignedBytes - bytes;
            if (isInside && (cpu.MisalignedIsWritten || !isWrite)) return;

            // The write after the read of the same operand brings the two to the two clocks of both.
            cpu.MisalignedClocks += isWrite && !isInside ? 2 : 1;
            cpu.MisalignedAddress = addr;
            cpu.MisalignedBytes = bytes;
            cpu.MisalignedIsWritten = isWrite;
        }

        /// <summary>
        /// Counts a floating point operand of more than one long after its longs were read or written: it is one operand,
        /// and a double has to be at an address that divides by eight.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state, with the cache mode of the operand.
        /// </param>
        /// <param name="clocksBefore">
        /// <see cref="CpuState.MisalignedClocks"/> before its first long.
        /// </param>
        /// <param name="address">
        /// Its address.
        /// </param>
        /// <param name="bytes">
        /// 8 or 12.
        /// </param>
        /// <param name="isWrite">
        /// True when it was written.
        /// </param>
        internal static void CountWideOperand(ref CpuState cpu, int clocksBefore, uint address, int bytes, bool isWrite)
        {
            if (cpu.Is060 == 0 || cpu.DataCacheOn == 0) return;
            uint alignment = bytes == 8 ? 8u : 4u;
            bool isAligned = (address & (alignment - 1)) == 0 || cpu.CacheMode >= Mc68040Caches.NotCached;
            cpu.MisalignedClocks = clocksBefore + (isAligned ? 0 : isWrite ? 2 : 1);
        }

        /// <summary>
        /// Fetches one instruction word on a 68020 or later. It fetches a whole long from memory that
        /// is 32 bits wide and keeps it, so the other word of the long needs no bus cycle, also with
        /// the instruction cache off.
        /// </summary>
        /// <param name="cpu">
        /// CPU state.
        /// </param>
        /// <param name="addr">
        /// Address of the word.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ushort ClockedFetchWord(ref CpuState cpu, uint addr)
        {
            uint start = addr & ~3u;
            if (cpu.FetchedAddress != start)
            {
                cpu.ClocksInTable -= cpu.TableClocksPerCycle;
                bool isWide = cpu.AccessClock!.Is32BitsWide(start);
                if (cpu.InstructionCacheOn != 0) Mc68040Caches.Fetch(ref cpu, isWide ? start : addr);
                else ReportBusCycle(ref cpu, isWide ? start : addr, false);
                if (!isWide) return cpu.Bus.ReadMemory16(addr);
                cpu.FetchedLong = cpu.Bus.ReadMemory32(start);
                cpu.FetchedAddress = start;
            }
            return (ushort)((addr & 2) == 0 ? cpu.FetchedLong >> 16 : cpu.FetchedLong);
        }

        // ── 68030 instruction-cache helpers (only reached when CACR EI is set) ──────

        /// <summary>
        /// Cached opcode/extension-word fetch at PC (advances PC by 2). Mirrors
        /// <see cref="FetchWord"/> but consults the logical instruction cache.
        /// </summary>
        private static ushort FetchWordCached(ref CpuState cpu)
        {
            uint addr = cpu.PC & cpu.AddressMask;
            if ((addr & 1) != 0)
            {
                ThrowAddressError(ref cpu, addr, isRead: true);
            }
            cpu.PC += 2;
            int fc = cpu.SupervisorFlag != 0 ? 6 : 2;
            cpu.FunctionCode = fc;
            return ReadInstrWordCached(ref cpu, addr, fc);
        }

        /// <summary>
        /// Look up a 16-bit instruction word in the logical I-cache; on a miss,
        /// translate + read from the bus and fill the entry. Does not change PC.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort ReadInstrWordCached(ref CpuState cpu, uint addr, int fc)
        {
            int index = (int)((addr >> 1) & 0x7F);                       // 128 word entries
            uint tag = (addr & 0xFFFFFF00u) | (fc == 6 ? 2u : 0u) | 1u;  // bit0 = valid, bit1 = FC2 (S/U)
            uint[] tags = cpu.ICacheTag!;
            if (tags[index] == tag) return cpu.ICacheWord![index];      // hit

            return FillInstrWord(ref cpu, addr, index, tag);            // miss
        }

        /// <summary>
        /// The cache miss: translates the address, reads the instruction word from the bus and puts it
        /// in the cache. The caller has set the function code.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="addr">Masked logical address of the word.</param>
        /// <param name="index">The cache entry.</param>
        /// <param name="tag">The entry's new tag.</param>
        /// <returns>The word.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ushort FillInstrWord(ref CpuState cpu, uint addr, int index, uint tag)
        {
            ushort word;
            if (cpu.Translator != null)
            {
                word = TranslatedRead16(ref cpu, addr, AccessKind.InstructionFetch);
            }
            else
            {
                uint a = cpu.MmuEnabled != 0 ? MmuTranslator.TranslateAddress(ref cpu, addr, isRead: true, bytes: 2) : addr;
                word = cpu.AccessClock != null ? ClockedFetchWord(ref cpu, a) : cpu.Bus.ReadMemory16(a);
            }

            cpu.ICacheTag![index] = tag;
            cpu.ICacheWord![index] = word;
            return word;
        }

        /// <summary>
        /// Apply a CACR write to the 68020/030 instruction-cache control state.
        /// EI/E (bit 0) gates the cache; CI/C (bit 3) flushes it. The cache arrays
        /// are lazily allocated the first time the cache is enabled (so a
        /// <c>_state = default</c> reset that nulls them is handled transparently).
        /// Called from the MOVEC CACR handler.
        /// </summary>
        internal static void UpdateInstructionCacheControl(ref CpuState cpu, uint value)
        {
            cpu.ICacheEnabled = value & 1u;   // EI / E — enable instruction cache
            if (cpu.ICacheEnabled != 0 && cpu.ICacheTag == null)
            {
                cpu.ICacheTag = new uint[128];
                cpu.ICacheWord = new ushort[128];
            }
            cpu.FetchedAddress = CpuState.NothingFetched;
            if ((value & 0x08u) != 0 && cpu.ICacheTag != null)   // CI / C — clear instruction cache
                System.Array.Clear(cpu.ICacheTag, 0, cpu.ICacheTag.Length);
        }

        /// <summary>
        /// Read an 8-bit byte from the given address.
        /// Sets FC to data space (supervisor=5, user=1) unless MOVES override active.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadByte(ref CpuState cpu, uint address)
        {
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);
            uint addr = address & cpu.AddressMask;

            if (cpu.Translator != null) return TranslatedRead8(ref cpu, addr);

            if (cpu.MmuEnabled != 0)
                addr = MmuTranslator.TranslateAddress(ref cpu, addr, isRead: true, bytes: 1);
            if (cpu.AccessClock != null) ReportAccess(ref cpu, addr, false);
            return cpu.Bus.ReadMemory(addr);
        }

        /// <summary>
        /// Read a 16-bit word from the given address.
        /// Sets FC to data space (supervisor=5, user=1) unless MOVES override active.
        /// Throws AddressError on odd addresses (68000/68010 only — 68020+ handles unaligned).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadWord(ref CpuState cpu, uint address)
        {
            uint masked = address & cpu.AddressMask;
            if (cpu.Is020Plus == 0 && (masked & 1) != 0)
            {
                ThrowAddressError(ref cpu, masked, isRead: true);
            }
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);

            if (cpu.Translator != null) return TranslatedRead16(ref cpu, masked, AccessKind.Read);

            if (cpu.MmuEnabled != 0)
            {
                if (IsOverPageBorder(masked, 2)) return (ushort)ReadOverPageBorder(ref cpu, masked, 2);
                masked = MmuTranslator.TranslateAddress(ref cpu, masked, isRead: true, bytes: 2);
            }
            if (cpu.AccessClock != null)
            {
                if ((masked & 1) != 0) return ClockedReadOddWord(ref cpu, masked);
                ReportAccess(ref cpu, masked, false);
            }
            return cpu.Bus.ReadMemory16(masked);
        }

        /// <summary>
        /// Read a 32-bit long from the given address.
        /// Sets FC to data space (supervisor=5, user=1) unless MOVES override active.
        /// Throws AddressError on odd addresses (68000/68010 only — 68020+ handles unaligned).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadLong(ref CpuState cpu, uint address)
        {
            uint masked = address & cpu.AddressMask;
            if (cpu.Is020Plus == 0 && (masked & 1) != 0)
            {
                ThrowAddressError(ref cpu, masked, isRead: true);
            }
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);

            if (cpu.Translator != null) return TranslatedRead32(ref cpu, masked);

            if (cpu.MmuEnabled != 0)
            {
                if (IsOverPageBorder(masked, 4)) return ReadOverPageBorder(ref cpu, masked, 4);
                masked = MmuTranslator.TranslateAddress(ref cpu, masked, isRead: true);
            }
            if (cpu.AccessClock != null) return ClockedReadLong(ref cpu, masked);
            return cpu.Bus.ReadMemory32(masked);
        }

        /// <summary>
        /// Write an 8-bit byte to the given address.
        /// Sets FC to data space (supervisor=5, user=1) unless MOVES override active.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteByte(ref CpuState cpu, uint address, byte value)
        {
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);
            uint wAddr = address & cpu.AddressMask;

            if (cpu.Translator != null)
            {
                TranslatedWrite8(ref cpu, wAddr, value);
                return;
            }

            if (cpu.MmuEnabled != 0)
                wAddr = MmuTranslator.TranslateAddress(ref cpu, wAddr, isRead: false, bytes: 1);
            if (cpu.AccessClock != null) ReportAccess(ref cpu, wAddr, true);
            cpu.Bus.WriteMemory(wAddr, value);
        }

        /// <summary>
        /// Write a 16-bit word to the given address.
        /// Sets FC to data space (supervisor=5, user=1) unless MOVES override active.
        /// Throws AddressError on odd addresses (68000/68010 only — 68020+ handles unaligned).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteWord(ref CpuState cpu, uint address, ushort value)
        {
            uint masked = address & cpu.AddressMask;
            if (cpu.Is020Plus == 0 && (masked & 1) != 0)
            {
                ThrowAddressError(ref cpu, masked, isRead: false);
            }
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);

            if (cpu.Translator != null)
            {
                TranslatedWrite16(ref cpu, masked, value);
                return;
            }

            if (cpu.MmuEnabled != 0)
            {
                if (IsOverPageBorder(masked, 2))
                {
                    WriteOverPageBorder(ref cpu, masked, value, 2);
                    return;
                }
                masked = MmuTranslator.TranslateAddress(ref cpu, masked, isRead: false, bytes: 2);
            }
            if (cpu.AccessClock != null)
            {
                if ((masked & 1) != 0)
                {
                    ClockedWriteOddWord(ref cpu, masked, value);
                    return;
                }
                ReportAccess(ref cpu, masked, true);
            }
            cpu.Bus.WriteMemory16(masked, value);
        }

        /// <summary>
        /// Write a 32-bit long to the given address.
        /// Sets FC to data space (supervisor=5, user=1) unless MOVES override active.
        /// Throws AddressError on odd addresses (68000/68010 only — 68020+ handles unaligned).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteLong(ref CpuState cpu, uint address, uint value)
        {
            uint masked = address & cpu.AddressMask;
            if (cpu.Is020Plus == 0 && (masked & 1) != 0)
            {
                ThrowAddressError(ref cpu, masked, isRead: false);
            }
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);

            if (cpu.Translator != null)
            {
                TranslatedWrite32(ref cpu, masked, value);
                return;
            }

            if (cpu.MmuEnabled != 0)
            {
                if (IsOverPageBorder(masked, 4))
                {
                    WriteOverPageBorder(ref cpu, masked, value, 4);
                    return;
                }
                masked = MmuTranslator.TranslateAddress(ref cpu, masked, isRead: false);
            }
            if (cpu.AccessClock != null)
            {
                ClockedWriteLong(ref cpu, masked, value);
                return;
            }
            cpu.Bus.WriteMemory32(masked, value);
        }

        /// <summary>
        /// Read a value from memory using the given operation size.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadSized(ref CpuState cpu, uint address, OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return ReadByte(ref cpu, address);
                case OperationSize.Word: return ReadWord(ref cpu, address);
                case OperationSize.Long: return ReadLong(ref cpu, address);
                default: return 0;
            }
        }

        /// <summary>
        /// Write a value to memory using the given operation size.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteSized(ref CpuState cpu, uint address, uint value, OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte:
                    WriteByte(ref cpu, address, (byte)value);
                    break;
                case OperationSize.Word:
                    WriteWord(ref cpu, address, (ushort)value);
                    break;
                case OperationSize.Long:
                    WriteLong(ref cpu, address, value);
                    break;
            }
        }

        /// <summary>
        /// Read an immediate value from the instruction stream (at PC) for the given size.
        /// Byte immediates are in the low byte of a word fetch.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint FetchImmediate(ref CpuState cpu, OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte:
                    return (uint)(FetchWord(ref cpu) & 0xFF);
                case OperationSize.Word:
                    return FetchWord(ref cpu);
                case OperationSize.Long:
                    return FetchLong(ref cpu);
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Get the size mask for a given operation size.
        /// Byte=0xFF, Word=0xFFFF, Long=0xFFFFFFFF.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint SizeMask(OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return 0xFF;
                case OperationSize.Word: return 0xFFFF;
                case OperationSize.Long: return 0xFFFFFFFF;
                default: return 0;
            }
        }

        /// <summary>
        /// Get the MSB position for a given operation size.
        /// Byte=7, Word=15, Long=31.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int MsbBit(OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return 7;
                case OperationSize.Word: return 15;
                case OperationSize.Long: return 31;
                default: return 0;
            }
        }

        /// <summary>
        /// Get the number of bits for a given operation size.
        /// Byte=8, Word=16, Long=32.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int SizeBits(OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return 8;
                case OperationSize.Word: return 16;
                case OperationSize.Long: return 32;
                default: return 0;
            }
        }
    }
}
