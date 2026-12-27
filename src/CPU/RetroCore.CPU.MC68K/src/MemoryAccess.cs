//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
                throw new Cpu68KTrapException(
                    TrapVector.AddressError, cpu.PC, cpu.PPC, addr, isRead: true);
            }
            cpu.PC += 2;
            // FC = program space for instruction/extension word fetches.
            // ALWAYS use program space FC here — never the MOVES FunctionCodeOverride.
            // On real 68K hardware, instruction stream fetches always use FC=6 (supervisor)
            // or FC=2 (user), regardless of MOVES SFC/DFC settings.
            cpu.FunctionCode = cpu.SupervisorFlag != 0 ? 6 : 2;

            // Option E plug-in path — preferred for new MMU machines.
            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (!t.Translate(addr, AccessKind.InstructionFetch, cpu.FunctionCode,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: true);
                }
                return cpu.PhysicalBus!.ReadPhysical16(pa, space);
            }

            // Legacy path — 68030 PMMU via static helper. Retained until all
            // PMMU machines plug in Mc68030Pmmu via cpu.Translator.
            if (cpu.MmuEnabled != 0)
                addr = MmuTranslator.TranslateAddress(ref cpu, addr, isRead: true);
            if (cpu.AccessClock != null) ReportAccess(ref cpu, addr, false);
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

            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (LongNeedsTwoCycles(ref cpu, addr))
                {
                    // Two bus cycles, each translated: see LongNeedsTwoCycles.
                    uint hi = TranslatedRead16(ref cpu, t, addr, AccessKind.InstructionFetch);
                    uint lo = TranslatedRead16(ref cpu, t, (addr + 2) & cpu.AddressMask, AccessKind.InstructionFetch);
                    return (hi << 16) | lo;
                }

                if (!t.Translate(addr, AccessKind.InstructionFetch, cpu.FunctionCode,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: true);
                }
                return cpu.PhysicalBus!.ReadPhysical32(pa, space);
            }

            if (cpu.MmuEnabled != 0)
                addr = MmuTranslator.TranslateAddress(ref cpu, addr, isRead: true);
            if (cpu.AccessClock != null) return ClockedReadLong(ref cpu, addr);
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

        /// <summary>Translate one word bus cycle and read it.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="t">The address translator.</param>
        /// <param name="addr">Masked logical address of the word.</param>
        /// <param name="kind">Read or instruction fetch.</param>
        /// <returns>The word.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort TranslatedRead16(ref CpuState cpu, IAddressTranslator t, uint addr, AccessKind kind)
        {
            if (!t.Translate(addr, kind, cpu.FunctionCode, out uint pa, out int space, out TranslationFault fault))
            {
                throw new Cpu68KTrapException(FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: true);
            }

            return cpu.PhysicalBus!.ReadPhysical16(pa, space);
        }

        /// <summary>Translate one byte bus cycle and read it.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="t">The address translator.</param>
        /// <param name="addr">Masked logical address of the byte.</param>
        /// <returns>The byte.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte TranslatedRead8(ref CpuState cpu, IAddressTranslator t, uint addr)
        {
            if (!t.Translate(addr, AccessKind.Read, cpu.FunctionCode, out uint pa, out int space, out TranslationFault fault))
            {
                throw new Cpu68KTrapException(FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: true);
            }

            return cpu.PhysicalBus!.ReadPhysical(pa, space);
        }

        /// <summary>Translate one word bus cycle and write it.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="t">The address translator.</param>
        /// <param name="addr">Masked logical address of the word.</param>
        /// <param name="value">The word.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TranslatedWrite16(ref CpuState cpu, IAddressTranslator t, uint addr, ushort value)
        {
            if (!t.Translate(addr, AccessKind.Write, cpu.FunctionCode, out uint pa, out int space, out TranslationFault fault))
            {
                throw new Cpu68KTrapException(FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: false);
            }

            cpu.PhysicalBus!.WritePhysical16(pa, space, value);
        }

        /// <summary>Translate one byte bus cycle and write it.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="t">The address translator.</param>
        /// <param name="addr">Masked logical address of the byte.</param>
        /// <param name="value">The byte.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TranslatedWrite8(ref CpuState cpu, IAddressTranslator t, uint addr, byte value)
        {
            if (!t.Translate(addr, AccessKind.Write, cpu.FunctionCode, out uint pa, out int space, out TranslationFault fault))
            {
                throw new Cpu68KTrapException(FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: false);
            }

            cpu.PhysicalBus!.WritePhysical(pa, space, value);
        }

        // ── Reporting each access to the clock (CpuState.AccessClock) ──────

        // A 68000 bus cycle is four clocks and moves its data in the second half (M68000 User's
        // Manual, "Bus operation"), so the access is reported two clocks into it.
        private const int ClocksBeforeData = 2;
        private const int ClocksPerBusCycle = 4;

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
            int clocks = cpu.BusCycleClocks + ClocksBeforeData - cpu.ReportedClocks;
            cpu.ReportedClocks += clocks;
            cpu.BusCycleClocks += ClocksPerBusCycle;
            cpu.WaitClocks += cpu.AccessClock!.BeforeAccess(clocks, addr, isWrite);
        }

        /// <summary>
        /// Reads a long as the two word bus cycles of a 16-bit data bus, high word first.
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
            ReportAccess(ref cpu, addr, false);
            uint high = cpu.Bus.ReadMemory16(addr);
            uint low = (addr + 2) & cpu.AddressMask;
            ReportAccess(ref cpu, low, false);
            return (high << 16) | cpu.Bus.ReadMemory16(low);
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
                throw new Cpu68KTrapException(
                    TrapVector.AddressError, cpu.PC, cpu.PPC, addr, isRead: true);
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
            if (tags[index] == tag)
                return cpu.ICacheWord![index];                          // hit

            ushort word = ReadInstrWordUncached(ref cpu, addr, fc);     // miss → fill
            tags[index] = tag;
            cpu.ICacheWord![index] = word;
            return word;
        }

        /// <summary>
        /// Translate + bus-read a single instruction word (the cache-miss path).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort ReadInstrWordUncached(ref CpuState cpu, uint addr, int fc)
        {
            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (!t.Translate(addr, AccessKind.InstructionFetch, fc,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: true);
                }
                return cpu.PhysicalBus!.ReadPhysical16(pa, space);
            }

            uint a = addr;
            if (cpu.MmuEnabled != 0)
                a = MmuTranslator.TranslateAddress(ref cpu, a, isRead: true);
            return cpu.Bus.ReadMemory16(a);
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

            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (!t.Translate(addr, AccessKind.Read, cpu.FunctionCode,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, addr, isRead: true);
                }
                return cpu.PhysicalBus!.ReadPhysical(pa, space);
            }

            if (cpu.MmuEnabled != 0)
                addr = MmuTranslator.TranslateAddress(ref cpu, addr, isRead: true);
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
                throw new Cpu68KTrapException(
                    TrapVector.AddressError, cpu.PC, cpu.PPC, masked, isRead: true);
            }
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);

            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (!t.Translate(masked, AccessKind.Read, cpu.FunctionCode,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, masked, isRead: true);
                }
                return cpu.PhysicalBus!.ReadPhysical16(pa, space);
            }

            if (cpu.MmuEnabled != 0)
                masked = MmuTranslator.TranslateAddress(ref cpu, masked, isRead: true);
            if (cpu.AccessClock != null) ReportAccess(ref cpu, masked, false);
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
                throw new Cpu68KTrapException(
                    TrapVector.AddressError, cpu.PC, cpu.PPC, masked, isRead: true);
            }
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);

            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (LongNeedsTwoCycles(ref cpu, masked))
                {
                    // Separate bus cycles, each translated: see LongNeedsTwoCycles.
                    if ((masked & 1) != 0)
                    {
                        // 68020+ odd address: byte, aligned word, byte.
                        uint b0 = TranslatedRead8(ref cpu, t, masked);
                        uint w = TranslatedRead16(ref cpu, t, (masked + 1) & cpu.AddressMask, AccessKind.Read);
                        uint b3 = TranslatedRead8(ref cpu, t, (masked + 3) & cpu.AddressMask);
                        return (b0 << 24) | (w << 8) | b3;
                    }

                    uint hi = TranslatedRead16(ref cpu, t, masked, AccessKind.Read);
                    uint lo = TranslatedRead16(ref cpu, t, (masked + 2) & cpu.AddressMask, AccessKind.Read);
                    return (hi << 16) | lo;
                }

                if (!t.Translate(masked, AccessKind.Read, cpu.FunctionCode,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, masked, isRead: true);
                }
                return cpu.PhysicalBus!.ReadPhysical32(pa, space);
            }

            if (cpu.MmuEnabled != 0)
                masked = MmuTranslator.TranslateAddress(ref cpu, masked, isRead: true);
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

            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (!t.Translate(wAddr, AccessKind.Write, cpu.FunctionCode,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, wAddr, isRead: false);
                }
                cpu.PhysicalBus!.WritePhysical(pa, space, value);
                return;
            }

            if (cpu.MmuEnabled != 0)
                wAddr = MmuTranslator.TranslateAddress(ref cpu, wAddr, isRead: false);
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
                throw new Cpu68KTrapException(
                    TrapVector.AddressError, cpu.PC, cpu.PPC, masked, isRead: false);
            }
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);

            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (!t.Translate(masked, AccessKind.Write, cpu.FunctionCode,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, masked, isRead: false);
                }
                cpu.PhysicalBus!.WritePhysical16(pa, space, value);
                return;
            }

            if (cpu.MmuEnabled != 0)
                masked = MmuTranslator.TranslateAddress(ref cpu, masked, isRead: false);
            if (cpu.AccessClock != null) ReportAccess(ref cpu, masked, true);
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
                throw new Cpu68KTrapException(
                    TrapVector.AddressError, cpu.PC, cpu.PPC, masked, isRead: false);
            }
            cpu.FunctionCode = cpu.HasFunctionCodeOverride != 0
                ? cpu.FunctionCodeOverride
                : (cpu.SupervisorFlag != 0 ? 5 : 1);

            IAddressTranslator? t = cpu.Translator;
            if (t != null)
            {
                if (LongNeedsTwoCycles(ref cpu, masked))
                {
                    // Separate bus cycles, each translated: see LongNeedsTwoCycles.
                    if ((masked & 1) != 0)
                    {
                        // 68020+ odd address: byte, aligned word, byte.
                        TranslatedWrite8(ref cpu, t, masked, (byte)(value >> 24));
                        TranslatedWrite16(ref cpu, t, (masked + 1) & cpu.AddressMask, (ushort)(value >> 8));
                        TranslatedWrite8(ref cpu, t, (masked + 3) & cpu.AddressMask, (byte)value);
                        return;
                    }

                    TranslatedWrite16(ref cpu, t, masked, (ushort)(value >> 16));
                    TranslatedWrite16(ref cpu, t, (masked + 2) & cpu.AddressMask, (ushort)value);
                    return;
                }

                if (!t.Translate(masked, AccessKind.Write, cpu.FunctionCode,
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    throw new Cpu68KTrapException(
                        FaultToTrap(fault), cpu.PC, cpu.PPC, masked, isRead: false);
                }
                cpu.PhysicalBus!.WritePhysical32(pa, space, value);
                return;
            }

            if (cpu.MmuEnabled != 0)
                masked = MmuTranslator.TranslateAddress(ref cpu, masked, isRead: false);
            if (cpu.AccessClock != null)
            {
                // Two word bus cycles, high word first. The 68000 writes the low word first in some
                // instructions (add, subtract and logic to memory); that is not done here yet.
                ReportAccess(ref cpu, masked, true);
                cpu.Bus.WriteMemory16(masked, (ushort)(value >> 16));
                uint low = (masked + 2) & cpu.AddressMask;
                ReportAccess(ref cpu, low, true);
                cpu.Bus.WriteMemory16(low, (ushort)value);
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
