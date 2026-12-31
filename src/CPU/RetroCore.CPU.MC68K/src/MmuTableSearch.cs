// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//
// Follows m68kmmu.h of MAME (https://github.com/mamedev/mame) in places,
// Copyright R. Belmont, Hans Ostermeyer, Sven Schnelle, BSD-3-Clause. See THIRD-PARTY-NOTICES.txt.

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Why the translation tables are searched. It decides what the search writes into them.
    /// </summary>
    internal enum MmuSearchKind
    {
        /// <summary>
        /// For a read of the program: sets the U bits.
        /// </summary>
        Read,

        /// <summary>
        /// For a write of the program: sets the U bits, and the M bit of the page.
        /// </summary>
        Write,

        /// <summary>
        /// For PTEST: reads the tables and writes nothing.
        /// </summary>
        Test,

        /// <summary>
        /// For a debugger: looks at the tables without any effect on the machine.
        /// </summary>
        Look
    }

    /// <summary>
    /// What a search of the translation tables found.
    /// </summary>
    internal struct MmuSearchResult
    {
        /// <summary>
        /// The physical address. Only of use when the search found a page.
        /// </summary>
        public uint PhysicalAddress;

        /// <summary>
        /// The physical address of the last descriptor that was read; 0 when none was.
        /// </summary>
        public uint LastDescriptor;

        /// <summary>
        /// The bits of the 68030's MMU status register, with the number of tables in bits 2 to 0.
        /// </summary>
        public uint Status;
    }

    /// <summary>
    /// The one search through the translation tables of the 68030, used by the program, by PTEST and PLOAD, and by the
    /// debugger.
    /// </summary>
    /// <remarks>
    /// <para>The rules are those of the MC68030 User's Manual, section 9.5, with the flow charts of figures 9-25 to
    /// 9-29: https://www.nxp.com/docs/en/reference-manual/MC68030UM.pdf</para>
    /// <para>A 68040 has tables of another shape. It uses this search with the 68030's registers and without
    /// protection and marks, as it did before.</para>
    /// </remarks>
    internal static class MmuTableSearch
    {
        /// <summary>
        /// Status: a bus error while the tables were read.
        /// </summary>
        internal const uint StatusBusError = 0x8000;

        /// <summary>
        /// Status: an index outside the limit of a long descriptor.
        /// </summary>
        internal const uint StatusLimit = 0x4000;

        /// <summary>
        /// Status: a user access to something for the supervisor only.
        /// </summary>
        internal const uint StatusSupervisor = 0x2000;

        /// <summary>
        /// Status: one of the descriptors is write protected.
        /// </summary>
        internal const uint StatusProtected = 0x0800;

        /// <summary>
        /// Status: no translation.
        /// </summary>
        internal const uint StatusInvalid = 0x0400;

        /// <summary>
        /// Status: the page has been written to.
        /// </summary>
        internal const uint StatusModified = 0x0200;

        /// <summary>
        /// Status: the address is in a transparent block.
        /// </summary>
        internal const uint StatusTransparent = 0x0040;

        /// <summary>
        /// The most tables a search can go through: function code, A to D, and an indirect descriptor.
        /// </summary>
        internal const int AllLevels = 7;

        /// <summary>
        /// The status bits with which no access is allowed.
        /// </summary>
        private const uint NoAccess = StatusBusError | StatusLimit | StatusSupervisor | StatusInvalid;

        // TC, figure 9-36.
        private const uint SupervisorRootEnable = 0x0200_0000;
        private const uint FunctionCodeLookup = 0x0100_0000;

        // Descriptors, section 9.5.1.1. The type is in bits 1 and 0.
        private const uint TypeInvalid = 0;
        private const uint TypePage = 1;
        private const uint TypeLongTable = 3;
        private const uint WriteProtected = 0x004;
        private const uint Used = 0x008;
        private const uint Modified = 0x010;
        private const uint SupervisorOnly = 0x100;
        private const uint LowerLimit = 0x8000_0000;

        private const uint TableAddress = 0xFFFF_FFF0;
        private const uint DescriptorAddress = 0xFFFF_FFFC;

        /// <summary>
        /// Searches the tables for a logical address.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state with the MMU registers. Not changed.
        /// </param>
        /// <param name="logical">
        /// The logical address.
        /// </param>
        /// <param name="functionCode">
        /// The function code of the access; bit 2 is set for the supervisor.
        /// </param>
        /// <param name="kind">
        /// What the search is for.
        /// </param>
        /// <param name="levels">
        /// The most tables to go through; <see cref="AllLevels"/> but for PTEST.
        /// </param>
        /// <param name="result">
        /// What was found.
        /// </param>
        /// <returns>
        /// True when the address has a page and this function code may read it. Write protection is in the status.
        /// </returns>
        internal static bool Search(ref CpuState cpu, uint logical, int functionCode, MmuSearchKind kind, int levels, out MmuSearchResult result)
        {
            result = default;
            try
            {
                Walk(ref cpu, logical, functionCode, kind, levels, ref result);
            }
            catch (BusErrorException)
            {
                result.Status |= StatusBusError | StatusInvalid;
            }
            catch (Cpu68KTrapException)
            {
                result.Status |= StatusBusError | StatusInvalid;
            }
            return (result.Status & NoAccess) == 0;
        }

        private static void Walk(ref CpuState cpu, uint logical, int functionCode, MmuSearchKind kind, int levels, ref MmuSearchResult result)
        {
            uint tc = cpu.TC;
            uint pageMask = 0xFFFF_FFFFu << (int)((tc >> 20) & 0xF);
            bool supervisor = (functionCode & 4) != 0;
            bool useSupervisorRoot = supervisor && (tc & SupervisorRootEnable) != 0;
            bool is030 = cpu.Is040Plus == 0;

            // The descriptor in hand: first the root pointer, which has the long format.
            uint status = useSupervisorRoot ? cpu.SRPLimit : cpu.CRPLimit;
            uint address = useSupervisorRoot ? cpu.SRP : cpu.CRP;
            bool isLong = true;
            uint type = status & 3;
            result.PhysicalAddress = logical;
            if (!is030 && (address == 0 || type <= TypePage)) return;
            if (type == TypeInvalid)
            {
                result.Status = StatusInvalid;
                return;
            }

            // The widths of the indexes A to D, the next one always in bits 15 to 12.
            uint widths = tc & 0xFFFF;
            int bit = (int)((tc >> 16) & 0xF);

            if (type == TypePage)
            {
                // No table: the address in the root pointer is added to the logical one. The limit counts here
                // whatever the FCL bit says (section 9.7.1).
                if (IsOutsideLimit(status, logical, bit, widths)) result.Status = StatusLimit | StatusInvalid;
                result.PhysicalAddress = (((logical & pageMask) + (address & TableAddress)) & pageMask) | (logical & ~pageMask);
                return;
            }

            bool byFunctionCode = (tc & FunctionCodeLookup) != 0 && is030;
            bool isIndirect = false;
            uint count = 0;
            while (true)
            {
                uint size = type == TypeLongTable ? 8u : 4u;
                uint at;
                if (byFunctionCode)
                {
                    // The limit of the root pointer does not count for this table.
                    byFunctionCode = false;
                    at = (address & TableAddress) + ((uint)functionCode * size);
                }
                else if ((widths & 0xF000) != 0)
                {
                    if (is030 && isLong && IsOutsideLimit(status, logical, bit, widths))
                    {
                        result.Status |= StatusLimit | StatusInvalid;
                        return;
                    }
                    int width = (int)(widths >> 12);
                    at = (address & TableAddress) + (Index(logical, bit, width) * size);
                    bit += width;
                    widths = (widths << 4) & 0xFFFF;
                }
                else
                {
                    // All indexes are used and this is still no page: it points to the page's descriptor.
                    isIndirect = true;
                    at = address & DescriptorAddress;
                }

                status = Read(ref cpu, kind, at);
                address = size == 8 ? Read(ref cpu, kind, at + 4) : status;
                isLong = size == 8;
                type = status & 3;
                count++;
                result.LastDescriptor = at;
                result.Status = (result.Status & ~7u) | count;

                if (type == TypeInvalid || (isIndirect && type != TypePage))
                {
                    result.Status |= StatusInvalid;
                    return;
                }

                if (is030) CheckAndMark(ref cpu, kind, supervisor, isLong, at, ref status, ref result);

                if (type == TypePage)
                {
                    if (is030 && isLong && (widths & 0xF000) != 0 && IsOutsideLimit(status, logical, bit, widths))
                    {
                        result.Status |= StatusLimit | StatusInvalid;
                    }

                    // A page found before the last table covers more than one page: the index bits that were not
                    // used are added to its address. The address itself is cut at the page size, not at the bits
                    // that were used; cut there, the display of a Mac IIci in slot $B came out at address 0.
                    result.PhysicalAddress = (address & pageMask) + (bit >= 32 ? 0 : logical & (0xFFFF_FFFFu >> bit));
                    return;
                }

                if (count == (uint)levels) return;
            }
        }

        // Protection, and the marks of figure 9-29. PTEST and a debugger leave the marks alone.
        private static void CheckAndMark(ref CpuState cpu, MmuSearchKind kind, bool supervisor, bool isLong, uint at, ref uint status, ref MmuSearchResult result)
        {
            if (isLong && (status & SupervisorOnly) != 0 && !supervisor) result.Status |= StatusSupervisor;
            if ((status & WriteProtected) != 0) result.Status |= StatusProtected;

            bool isPage = (status & 3) == TypePage;
            if (kind <= MmuSearchKind.Write && (result.Status & StatusSupervisor) == 0)
            {
                uint marked = status | Used;
                if (isPage && kind == MmuSearchKind.Write && (result.Status & StatusProtected) == 0) marked |= Modified;
                if (marked != status)
                {
                    cpu.Bus.WriteMemory32(at, marked);
                    status = marked;
                }
            }
            if (isPage && (status & Modified) != 0) result.Status |= StatusModified;
        }

        // The limit of a descriptor is for the index into the table it points to.
        private static bool IsOutsideLimit(uint status, uint logical, int bit, uint widths)
        {
            uint index = Index(logical, bit, (int)(widths >> 12));
            uint limit = (status >> 16) & 0x7FFF;
            return (status & LowerLimit) != 0 ? index < limit : index > limit;
        }

        // The bits of the logical address from bit position "bit", counted from the top, as a number.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Index(uint logical, int bit, int width)
            => width == 0 ? 0 : (logical << bit) >> (32 - width);

        // A debugger looks, so that a root pointer that names a chip by mistake does not read the chip.
        private static uint Read(ref CpuState cpu, MmuSearchKind kind, uint address)
            => kind == MmuSearchKind.Look ? cpu.Bus.ReadMemory32(address, ReadFlags.Debugger) : cpu.Bus.ReadMemory32(address);
    }
}
