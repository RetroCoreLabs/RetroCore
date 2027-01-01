// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The address translation of the 68040 and the 68060: transparent blocks, then the translations that are kept,
    /// then the tables.
    /// </summary>
    /// <remarks>
    /// <para>Written from section 3 of the M68040 User's Manual,
    /// https://www.nxp.com/docs/en/reference-manual/MC68040UM.pdf, and section 4 of the M68060 User's Manual,
    /// https://www.nxp.com/docs/en/data-sheet/MC68060UM.pdf</para>
    /// <para>The tables always have three levels: 128 root, 128 pointer and 64 page descriptors, or 32 with pages of
    /// 8 KB. That is simpler than the 68030, which has a search of its own in <see cref="MmuTableSearch"/>.</para>
    /// <para><b>The translations that are kept</b></para>
    /// The chips keep 64 for instructions and 64 for data. Here there are 4096 places for both, because a search costs
    /// far more than it does in the chip. A page that is not there or not allowed is not kept: the tables are searched
    /// again each time, as the 68060 does. The 68040 keeps that too, until a PFLUSH; a program that forgets the PFLUSH
    /// sees its new tables at once here.
    /// </remarks>
    internal static class Mc68040Mmu
    {
        // The reasons of a fault are the bits of the 68060's fault status long word, figure 8-6 of its manual.

        /// <summary>
        /// Fault: the root descriptor is invalid.
        /// </summary>
        internal const uint RootInvalid = 0x1000;

        /// <summary>
        /// Fault: the pointer descriptor is invalid.
        /// </summary>
        internal const uint PointerInvalid = 0x0800;

        /// <summary>
        /// Fault: an indirect descriptor points to another indirect one.
        /// </summary>
        internal const uint SecondIndirect = 0x0400;

        /// <summary>
        /// Fault: the page descriptor is invalid.
        /// </summary>
        internal const uint PageInvalid = 0x0200;

        /// <summary>
        /// Fault: a user program at a page for the supervisor.
        /// </summary>
        internal const uint SupervisorViolation = 0x0100;

        /// <summary>
        /// Fault: a write to a protected page or block.
        /// </summary>
        internal const uint WriteViolation = 0x0080;

        /// <summary>
        /// Fault: a bus error while the tables were read.
        /// </summary>
        internal const uint SearchBusError = 0x0040;

        /// <summary>
        /// Goes with <see cref="WriteViolation"/>: the address is in a transparent block.
        /// </summary>
        internal const uint InBlock = 0x0008;

        /// <summary>
        /// What the configuration register of a 68060 tells about the chip: $0430 in bits 31 to 16, and the revision in
        /// bits 15 to 8 (figure 3-5 of its manual). The revision is 0, which the manual calls the first one; it does not
        /// say which numbers later chips have.
        /// </summary>
        internal const uint Identity060 = 0x0430_0000;

        // TC, figure 3-4; the last one is only in the 68060 (DWO, figure 4-4).
        private const uint Enable = 0x8000;
        private const uint LargePages = 0x4000;
        private const uint DefaultWriteProtect = 0x0020;
        // The cache modes of a 68060 for addresses that no block and no table tells about: DCO and DCI.
        private const int DefaultDataModeBit = 8;
        private const int DefaultInstructionModeBit = 3;
        private const uint DefaultModes = (CacheModeMask << DefaultDataModeBit) | (CacheModeMask << DefaultInstructionModeBit);

        private const uint ControlBits040 = Enable | LargePages;
        private const uint ControlBits060 = 0xFFFE;

        // The transparent translation registers, figure 3-5. Write protect is the same bit in every descriptor.
        private const uint BlockBits = 0xFFFF_E364;
        // Bits 6 and 5 of a transparent translation register, a descriptor and a kept translation: how it is cached.
        private const int CacheModeBit = 5;
        private const uint CacheModeMask = 3;

        private const uint BlockForSupervisor = 0x2000;
        private const uint BlockForBoth = 0x4000;
        private const uint WriteProtected = 0x0004;

        // Descriptors, figures 3-11 and 3-12.
        private const uint TableResident = 2;
        private const uint PageIndirect = 2;
        private const uint TypeMask = 3;
        private const uint Used = 0x0008;
        private const uint Modified = 0x0010;
        private const uint SupervisorOnly = 0x0080;
        private const uint Global = 0x0400;
        private const uint PointerTable = 0xFFFF_FE00;
        private const uint PageTable4K = 0xFFFF_FF00;
        private const uint PageTable8K = 0xFFFF_FF80;

        // The MMU status register, figure 3-6. G, U1, U0, S, CM and M are where the page descriptor has them.
        private const uint StatusBusError = 0x0800;
        private const uint StatusFromDescriptor = 0xFFFF_F7F0;
        private const uint StatusTransparent = 0x0002;
        private const uint StatusResident = 0x0001;

        // A page has 4 KB at least, so the low 12 bits of an entry are free for marks: writable here, Global and the cache mode.
        private const uint KeptWritable = 1;
        private const uint NothingKept = 0xFFFF_FFFF;

        private const uint Supervisor = 4;

        /// <summary>
        /// A write to TC: keeps the bits this processor has and switches the translation on or off.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        internal static void WriteControl(ref CpuState cpu, uint value)
        {
            cpu.TC = value & (cpu.Is060 != 0 ? ControlBits060 : ControlBits040);
            UpdateEnabled(ref cpu);
        }

        /// <summary>
        /// A write to one of the transparent translation registers.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="register">
        /// The register, a field of <paramref name="cpu"/>.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        internal static void WriteBlock(ref CpuState cpu, ref uint register, uint value)
        {
            register = value & BlockBits;
            UpdateEnabled(ref cpu);
        }

        /// <summary>
        /// A reset: switches the tables and the transparent blocks off. The page size of a 68040 stays (section 3.6.1);
        /// a 68060 clears all of TC (section 4.1.2).
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        internal static void Reset(ref CpuState cpu)
        {
            cpu.TC = cpu.Is060 != 0 ? 0 : cpu.TC & LargePages;
            cpu.ITT0 &= ~Enable;
            cpu.ITT1 &= ~Enable;
            cpu.DTT0 &= ~Enable;
            cpu.DTT1 &= ~Enable;
            cpu.MmuEnabled = 0;
            cpu.CacheMode = Mc68040Caches.WriteThrough;
        }

        /// <summary>
        /// Tells whether the tables are switched on (the E bit of TC).
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <returns>
        /// True when addresses outside the transparent blocks go through the tables.
        /// </returns>
        internal static bool UsesTables(ref CpuState cpu) => (cpu.TC & Enable) != 0;

        // The blocks work without the tables too. They only matter then when one of them is write protected, or has
        // another cache mode than write-through, which is the one without a block.
        private static void UpdateEnabled(ref CpuState cpu)
        {
            bool isOn = (cpu.TC & Enable) != 0 || (cpu.Is060 != 0 && (cpu.TC & (DefaultWriteProtect | DefaultModes)) != 0)
                || IsSpecialBlock(cpu.DTT0) || IsSpecialBlock(cpu.DTT1) || IsSpecialBlock(cpu.ITT0) || IsSpecialBlock(cpu.ITT1);
            cpu.MmuEnabled = isOn ? 1 : 0;
            cpu.CacheMode = Mc68040Caches.WriteThrough;
        }

        private static bool IsSpecialBlock(uint register)
            => (register & Enable) != 0 && (register & (WriteProtected | (CacheModeMask << CacheModeBit))) != 0;

        /// <summary>
        /// Translates an address of the program. The function code is taken from the state, where the access has put it.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="logical">
        /// The logical address.
        /// </param>
        /// <param name="isRead">
        /// True for a read or an instruction fetch.
        /// </param>
        /// <param name="bytes">
        /// The size of the access.
        /// </param>
        /// <returns>
        /// The physical address.
        /// </returns>
        /// <exception cref="Cpu68KTrapException">
        /// An access error: no page, a page for the supervisor only, or a write to something protected.
        /// </exception>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static uint Translate(ref CpuState cpu, uint logical, bool isRead, int bytes)
        {
            uint functionCode = (uint)cpu.FunctionCode;

            // A bus error of the access itself is reported with these: the bus only knows the physical address.
            cpu.AccessLogical = logical;
            cpu.AccessBytes = bytes;

            // MOVES with a function code that is neither data nor program goes past the translation (table 3-2).
            uint kind = functionCode & 3;
            // ASSUMPTION: it goes past the caches too; the manual does not say.
            if (kind == 0 || kind == 3)
            {
                cpu.CacheMode = Mc68040Caches.NotCached;
                return logical;
            }

            uint block = FindBlock(ref cpu, logical, functionCode, isProgram: kind == 2);
            if (block != 0)
            {
                if (!isRead && (block & WriteProtected) != 0) ThrowFault(ref cpu, logical, isRead, WriteViolation | InBlock);
                cpu.CacheMode = (block >> CacheModeBit) & CacheModeMask;
                return logical;
            }

            if ((cpu.TC & Enable) == 0)
            {
                if (!isRead && cpu.Is060 != 0 && (cpu.TC & DefaultWriteProtect) != 0) ThrowFault(ref cpu, logical, isRead, WriteViolation);

                // These bits of a 68040's TC are always 0: write-through.
                cpu.CacheMode = (cpu.TC >> (kind == 2 ? DefaultInstructionModeBit : DefaultDataModeBit)) & CacheModeMask;
                return logical;
            }

            uint offsetMask = OffsetMask(ref cpu);
            uint[]? tags = cpu.MmuTlbTag;
            if (tags != null)
            {
                uint place = PlaceOf(ref cpu, logical, functionCode);
                if (tags[place] == TagOf(logical, offsetMask, functionCode))
                {
                    uint entry = cpu.MmuTlbEntry[place];
                    if (isRead || (entry & KeptWritable) != 0)
                    {
                        cpu.CacheMode = (entry >> CacheModeBit) & CacheModeMask;
                        return (entry & ~offsetMask) | (logical & offsetMask);
                    }
                }
            }

            // A write to a page that is kept but not marked as written comes here too, and sets the M bit.
            uint reason = Search(ref cpu, logical, functionCode, isRead ? MmuSearchKind.Read : MmuSearchKind.Write, out uint page);
            if (reason == 0) reason = Violation(page, functionCode, isRead);
            if (reason != 0) ThrowFault(ref cpu, logical, isRead, reason);
            Keep(ref cpu, logical, functionCode, page);
            cpu.CacheMode = (page >> CacheModeBit) & CacheModeMask;
            return (page & ~offsetMask) | (logical & offsetMask);
        }

        /// <summary>
        /// The physical address a read would get now, for a debugger. Nothing is changed.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="logical">
        /// The logical address.
        /// </param>
        /// <param name="functionCode">
        /// The function code of the access.
        /// </param>
        /// <param name="physical">
        /// The physical address.
        /// </param>
        /// <returns>
        /// False when the access would be an access error.
        /// </returns>
        internal static bool TryLook(ref CpuState cpu, uint logical, int functionCode, out uint physical)
        {
            physical = logical;
            uint code = (uint)functionCode;
            if ((cpu.TC & Enable) == 0 || FindBlock(ref cpu, logical, code, isProgram: (code & 3) == 2) != 0) return true;

            uint offsetMask = OffsetMask(ref cpu);
            uint place = PlaceOf(ref cpu, logical, code);
            if (cpu.MmuTlbTag != null && cpu.MmuTlbTag[place] == TagOf(logical, offsetMask, code))
            {
                physical = (cpu.MmuTlbEntry[place] & ~offsetMask) | (logical & offsetMask);
                return true;
            }

            uint reason = Search(ref cpu, logical, code, MmuSearchKind.Look, out uint page);
            if (reason == 0) reason = Violation(page, code, isRead: true);
            physical = reason == 0 ? (page & ~offsetMask) | (logical & offsetMask) : 0;
            return reason == 0;
        }

        /// <summary>
        /// PTEST of a 68040: searches the tables for the address and DFC, and tells the result in the status register.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="logical">
        /// The logical address.
        /// </param>
        /// <param name="isRead">
        /// False for PTESTW, which sets the M bit as a write does.
        /// </param>
        internal static void Test(ref CpuState cpu, uint logical, bool isRead)
        {
            uint functionCode = cpu.DFC;
            if (FindBlock(ref cpu, logical, functionCode, isProgram: (functionCode & 3) == 2) != 0)
            {
                cpu.MMUSR = StatusTransparent | StatusResident;
                return;
            }

            // Without the tables the result is undefined (section 3.1.2): the address itself is the best answer.
            if ((cpu.TC & Enable) == 0)
            {
                cpu.MMUSR = (logical & StatusFromDescriptor & ~0xFFFu) | StatusResident;
                return;
            }

            FlushPage(ref cpu, logical, isGlobalToo: true);
            uint reason = Search(ref cpu, logical, functionCode, isRead ? MmuSearchKind.Read : MmuSearchKind.Write, out uint page);
            if (reason != 0)
            {
                cpu.MMUSR = reason == SearchBusError ? StatusBusError : 0;
                return;
            }

            // Protection is told as it stands in the tables, not as a violation.
            cpu.MMUSR = (page & StatusFromDescriptor) | (page & WriteProtected) | StatusResident;
            if (Violation(page, functionCode, isRead: true) == 0) Keep(ref cpu, logical, functionCode, page);
        }

        /// <summary>
        /// PLPAR and PLPAW of a 68060: the physical address, found as a data access with the function code in DFC would.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="logical">
        /// The logical address.
        /// </param>
        /// <param name="isRead">
        /// False for PLPAW.
        /// </param>
        /// <returns>
        /// The physical address.
        /// </returns>
        internal static uint LoadPhysicalAddress(ref CpuState cpu, uint logical, bool isRead)
        {
            const int Data = 1;
            cpu.FunctionCode = (int)(cpu.DFC & Supervisor) | Data;
            return cpu.MmuEnabled != 0 ? Translate(ref cpu, logical, isRead, bytes: 1) : logical;
        }

        /// <summary>
        /// PFLUSH and PFLUSHN: forgets the page of an address, for the user or the supervisor as DFC says.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="logical">
        /// The logical address.
        /// </param>
        /// <param name="isGlobalToo">
        /// False for PFLUSHN, which leaves a global page alone.
        /// </param>
        internal static void FlushPage(ref CpuState cpu, uint logical, bool isGlobalToo)
        {
            uint[]? tags = cpu.MmuTlbTag;
            if (tags == null) return;
            uint place = PlaceOf(ref cpu, logical, cpu.DFC);
            if (tags[place] != TagOf(logical, OffsetMask(ref cpu), cpu.DFC)) return;
            if (isGlobalToo || (cpu.MmuTlbEntry[place] & Global) == 0) tags[place] = NothingKept;
        }

        /// <summary>
        /// PFLUSHAN: forgets all pages that are not global.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        internal static void FlushNotGlobal(ref CpuState cpu)
        {
            uint[]? tags = cpu.MmuTlbTag;
            if (tags == null) return;
            for (int i = 0; i < tags.Length; i++)
            {
                if ((cpu.MmuTlbEntry[i] & Global) == 0) tags[i] = NothingKept;
            }
        }

        // The first transparent block that holds the address; 0 for none. The Enable bit keeps a match from being 0.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint FindBlock(ref CpuState cpu, uint logical, uint functionCode, bool isProgram)
        {
            uint first = isProgram ? cpu.ITT0 : cpu.DTT0;
            uint second = isProgram ? cpu.ITT1 : cpu.DTT1;
            if (((first | second) & Enable) == 0) return 0;
            if (IsInBlock(first, logical, functionCode)) return first;
            return IsInBlock(second, logical, functionCode) ? second : 0;
        }

        // The S field: 00 for the user, 01 for the supervisor, 1x for both. A bit that is set in the mask is not compared.
        private static bool IsInBlock(uint register, uint logical, uint functionCode)
        {
            if ((register & Enable) == 0) return false;
            if ((register & BlockForBoth) == 0 && ((register & BlockForSupervisor) != 0) != ((functionCode & Supervisor) != 0)) return false;
            return (((logical ^ register) >> 24) & ~(register >> 16) & 0xFF) == 0;
        }

        /// <summary>
        /// The bits of an address inside its page.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <returns>
        /// The mask.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint OffsetMask(ref CpuState cpu) => (cpu.TC & LargePages) != 0 ? 0x1FFFu : 0xFFFu;

        // The page and the privilege. The other low bits are 0, so no tag is NothingKept.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint TagOf(uint logical, uint offsetMask, uint functionCode) => (logical & ~offsetMask) | (functionCode & Supervisor);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint PlaceOf(ref CpuState cpu, uint logical, uint functionCode)
        {
            int pageBits = (cpu.TC & LargePages) != 0 ? 13 : 12;
            return ((logical >> pageBits) ^ ((functionCode & Supervisor) << 9)) & (uint)(MmuTranslator.TlbSize - 1);
        }

        private static void Keep(ref CpuState cpu, uint logical, uint functionCode, uint page)
        {
            if (cpu.MmuTlbTag == null) MmuTranslator.AllocateTlb(ref cpu);
            uint offsetMask = OffsetMask(ref cpu);
            uint place = PlaceOf(ref cpu, logical, functionCode);
            bool isWritable = (page & (Modified | WriteProtected)) == Modified;
            cpu.MmuTlbTag![place] = TagOf(logical, offsetMask, functionCode);
            cpu.MmuTlbEntry[place] = (page & ~offsetMask) | (page & (Global | (CacheModeMask << CacheModeBit))) | (isWritable ? KeptWritable : 0);
        }

        private static uint Violation(uint page, uint functionCode, bool isRead)
        {
            if ((page & SupervisorOnly) != 0 && (functionCode & Supervisor) == 0) return SupervisorViolation;
            return !isRead && (page & WriteProtected) != 0 ? WriteViolation : 0;
        }

        // Goes through the tables, figure 3-9. Gives 0 and the page descriptor, with the write protection of the tables
        // above it added, or the reason why there is none.
        private static uint Search(ref CpuState cpu, uint logical, uint functionCode, MmuSearchKind kind, out uint page)
        {
            page = 0;
            try
            {
                return Walk(ref cpu, logical, functionCode, kind, ref page);
            }
            catch (BusErrorException)
            {
                return SearchBusError;
            }
        }

        private static uint Walk(ref CpuState cpu, uint logical, uint functionCode, MmuSearchKind kind, ref uint page)
        {
            uint root = (functionCode & Supervisor) != 0 ? cpu.SRP : cpu.URP;
            uint at = (root & PointerTable) | ((logical >> 25) << 2);
            uint descriptor = Read(ref cpu, kind, at);
            if ((descriptor & TableResident) == 0) return RootInvalid;
            Mark(ref cpu, kind, at, descriptor, Used);
            uint protection = descriptor;

            at = (descriptor & PointerTable) | (((logical >> 18) & 0x7F) << 2);
            descriptor = Read(ref cpu, kind, at);
            if ((descriptor & TableResident) == 0) return PointerInvalid;
            Mark(ref cpu, kind, at, descriptor, Used);
            protection |= descriptor;

            at = (cpu.TC & LargePages) != 0
                ? (descriptor & PageTable8K) | (((logical >> 13) & 0x1F) << 2)
                : (descriptor & PageTable4K) | (((logical >> 12) & 0x3F) << 2);
            descriptor = Read(ref cpu, kind, at);
            if ((descriptor & TypeMask) == PageIndirect)
            {
                at = descriptor & ~TypeMask;
                descriptor = Read(ref cpu, kind, at);
                if ((descriptor & TypeMask) == PageIndirect) return SecondIndirect;
            }
            if ((descriptor & TypeMask) == 0) return PageInvalid;
            descriptor |= protection & WriteProtected;
            page = descriptor | MarkPage(ref cpu, kind, at, descriptor, protection, functionCode);
            return 0;
        }

        // Tables 3-1 (68040) and 4-1 (68060). Gives the bits that were set.
        private static uint MarkPage(ref CpuState cpu, MmuSearchKind kind, uint at, uint descriptor, uint protection, uint functionCode)
        {
            uint bits = Used;
            if (kind == MmuSearchKind.Write)
            {
                uint violation = Violation(descriptor, functionCode, isRead: false);
                if (violation == 0) bits |= Modified;
                else if (violation == WriteViolation && cpu.Is060 != 0) return 0;
            }

            // The protection of a table above is not a bit of this descriptor in memory.
            uint inMemory = descriptor;
            if ((protection & WriteProtected) != 0) inMemory = Read(ref cpu, kind, at);
            Mark(ref cpu, kind, at, inMemory, bits);
            return bits;
        }

        private static void Mark(ref CpuState cpu, MmuSearchKind kind, uint at, uint descriptor, uint bits)
        {
            if (kind != MmuSearchKind.Look && (descriptor & bits) != bits) cpu.Bus.WriteMemory32(at, descriptor | bits);
        }

        // A debugger looks, so that a root pointer that names a chip by mistake does not read the chip.
        private static uint Read(ref CpuState cpu, MmuSearchKind kind, uint address)
            => kind == MmuSearchKind.Look ? cpu.Bus.ReadMemory32(address, ReadFlags.Debugger) : cpu.Bus.ReadMemory32(address);

        [DoesNotReturn]
        private static void ThrowFault(ref CpuState cpu, uint logical, bool isRead, uint reason)
        {
            cpu.FaultReason = reason;
            throw new Cpu68KTrapException(TrapVector.BusError, cpu.PC, cpu.PPC, logical, isRead);
        }
    }
}
