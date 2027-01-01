// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Numerics;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The instruction cache and the data cache of a 68040 and a 68060. They only decide which accesses take time on the
    /// bus.
    /// </summary>
    /// <remarks>
    /// <para>Written from section 4 of the M68040 User's Manual,
    /// https://www.nxp.com/docs/en/reference-manual/MC68040UM.pdf, and section 5 of the M68060 User's Manual,
    /// https://www.nxp.com/docs/en/data-sheet/MC68060UM.pdf</para>
    /// <para><b>No data is kept</b></para>
    /// Every read and every write still goes to the bus, so memory is always right and a debugger sees all of them. What
    /// the real chip would do inside is not reported to <see cref="CpuState.AccessClock"/>, and a line that it would
    /// read or push is reported as its bus cycles. A program that forgets to clear a cache therefore works here.
    /// <para><b>Simpler than the chips</b></para>
    /// Differences:
    ///  - The processor waits for the whole line. The chips go on when the long they want is there.
    ///  - A line is four separate longs on the bus, as with memory that has no bursts.
    ///  - A write is waited for. The chips go on while one is under way; the 68060 keeps four of them waiting.
    ///  - Searches of the translation tables are not reported at all.
    ///  - Lines stay when another bus master writes to their memory.
    /// </remarks>
    internal static class Mc68040Caches
    {
        /// <summary>
        /// <see cref="CpuState.CacheUse"/>: the access brings no new line in. The stack and the vector of an exception
        /// (section 4.3.3 of both manuals).
        /// </summary>
        internal const int NothingNew = 1;

        /// <summary>
        /// <see cref="CpuState.CacheUse"/>: MOVE16. Reads from the cache, brings nothing in, and a write takes the line
        /// out.
        /// </summary>
        internal const int LineMove = 2;

        /// <summary>
        /// <see cref="CpuState.CacheUse"/>: the locked accesses of TAS, CAS and CAS2, which go past the cache.
        /// </summary>
        internal const int Locked = 3;

        /// <summary>
        /// <see cref="CpuState.CacheMode"/>: each write goes to memory.
        /// </summary>
        internal const uint WriteThrough = 0;

        /// <summary>
        /// <see cref="CpuState.CacheMode"/>: a write stays in the cache.
        /// </summary>
        internal const uint CopyBack = 1;

        /// <summary>
        /// <see cref="CpuState.CacheMode"/>: not cached. The mode after it, 3, is not cached either.
        /// </summary>
        internal const uint NotCached = 2;

        private const int SizeOf040 = 4096;
        private const int SizeOf060 = 8192;

        // CACR, figure 4-4 of the 68040; the other bits are only in the 68060 (figure 5-5).
        private const uint DataOn = 0x8000_0000;
        private const uint InstructionsOn = 0x0000_8000;
        private const uint NothingNewInData = 0x4000_0000;
        private const uint NothingNewInInstructions = 0x0000_4000;
        private const uint KeepPushed = 0x1000_0000;
        private const uint HalfData = 0x0800_0000;
        private const uint HalfInstructions = 0x0000_2000;
        private const uint KeptBits060 = 0xF880_E000;

        /// <summary>
        /// Gives the bits of CACR that the chip keeps; all others read 0.
        /// </summary>
        /// <remarks>
        /// The 68060: figure 5-5 of its manual, without the two bits that clear the branch cache. The manual of the 68040
        /// calls the other bits undefined (figure 4-4). Not in that manual: they read 0. Kickstart 3.1 for the Amiga 4000
        /// counts on it: from F80C48h it writes 0A09h, reads it back, and takes the processor for a 68040 when bit 0 is 0.
        /// </remarks>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <returns>
        /// A mask with a 1 for each bit.
        /// </returns>
        internal static uint BitsOfTheControlRegister(ref CpuState cpu) => cpu.Is060 != 0 ? KeptBits060 : DataOn | InstructionsOn;

        /// <summary>
        /// Brings the switches up to date after a change of CACR or of the access clock. The lines stay as they are: a
        /// reset does not empty the caches either.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        internal static void UpdateEnabled(ref CpuState cpu)
        {
            bool isUsed = cpu.Is040Plus != 0 && cpu.AccessClock != null;
            cpu.DataCacheOn = isUsed && (cpu.CACR & DataOn) != 0 ? 1 : 0;
            cpu.InstructionCacheOn = isUsed && (cpu.CACR & InstructionsOn) != 0 ? 1 : 0;
            cpu.FetchedAddress = CpuState.NothingFetched;
            if (!isUsed || cpu.DataCache != null) return;
            int bytes = cpu.Is060 != 0 ? SizeOf060 : SizeOf040;
            cpu.DataCache = new Mc68040Cache(bytes);
            cpu.InstructionCache = new Mc68040Cache(bytes);
        }

        /// <summary>
        /// Reports the fetch of an instruction long.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state, with the cache mode of the address.
        /// </param>
        /// <param name="address">
        /// The physical address.
        /// </param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Fetch(ref CpuState cpu, uint address)
        {
            if (cpu.CacheMode >= NotCached)
            {
                MemoryAccess.ReportBusCycle(ref cpu, address, false);
                return;
            }

            Mc68040Cache cache = cpu.InstructionCache!;
            if (cache.Find(address) != Mc68040Cache.NotInside) return;
            ReportLine(ref cpu, address, false);
            bool isKept = cpu.Is060 == 0 || (cpu.CACR & NothingNewInInstructions) == 0;
            if (!isKept || !cpu.AccessClock!.MayCache(address, isInstruction: true)) return;
            cache.Put(cache.ChoosePlace(address, cpu.Is060 != 0 && (cpu.CACR & HalfInstructions) != 0), address);
        }

        /// <summary>
        /// Reports a read or write of data.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state, with the cache mode of the address.
        /// </param>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Access(ref CpuState cpu, uint address, bool isWrite)
        {
            Mc68040Cache cache = cpu.DataCache!;
            int place = cache.Find(address);
            bool isPast = cpu.CacheMode >= NotCached || cpu.CacheUse == Locked || (isWrite && cpu.CacheUse == LineMove);
            if (isPast)
            {
                if (place != Mc68040Cache.NotInside)
                {
                    Push(ref cpu, cache, place);
                    cache.Remove(place);
                }

                MemoryAccess.ReportBusCycle(ref cpu, address, isWrite);
                return;
            }

            if (place == Mc68040Cache.NotInside)
            {
                // A write in write-through mode never brings a line in.
                bool isLineWanted = cpu.CacheUse == 0 && (!isWrite || (cpu.CacheMode == CopyBack && MayBringDataIn(ref cpu)));
                if (!isLineWanted)
                {
                    MemoryAccess.ReportBusCycle(ref cpu, address, isWrite);
                    return;
                }

                place = BringIn(ref cpu, cache, address);
                if (!isWrite) return;
                if (place == Mc68040Cache.NotInside)
                {
                    MemoryAccess.ReportBusCycle(ref cpu, address, true);
                    return;
                }
            }

            if (cpu.CacheMode == CopyBack)
            {
                if (isWrite) cache.MarkWritten(place, address);
                return;
            }

            // The page was in copyback mode before: what waits is written first (M68060 User's Manual, sections 5.5.3
            // and 5.5.4). The 68040's manual calls this an error of the system.
            Push(ref cpu, cache, place);
            if (isWrite) MemoryAccess.ReportBusCycle(ref cpu, address, true);
        }

        /// <summary>
        /// CINV and CPUSH.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="opcode">
        /// The instruction: the caches in bits 7 and 6, a line, page or everything in bits 4 and 3, the address register
        /// in bits 2 to 0.
        /// </param>
        /// <param name="isPush">
        /// True for CPUSH.
        /// </param>
        internal static void Clear(ref CpuState cpu, ushort opcode, bool isPush)
        {
            const int OneLine = 1;
            const int OnePage = 2;
            cpu.FetchedAddress = CpuState.NothingFetched;
            Mc68040Cache? data = cpu.DataCache;
            Mc68040Cache? instructions = cpu.InstructionCache;
            if (data == null || instructions == null) return;

            int scope = (opcode >> 3) & 3;
            uint mask = scope switch
            {
                OneLine => ~(Mc68040Cache.LineBytes - 1),
                OnePage => ~Mc68040Mmu.OffsetMask(ref cpu),
                _ => 0,
            };
            uint address = RegisterAccess.ReadA(ref cpu, opcode & 7);

            if ((opcode & 0x40) != 0)
            {
                bool isKept = isPush && cpu.Is060 != 0 && (cpu.CACR & KeepPushed) != 0;
                Clear(ref cpu, data, address, mask, isPush, isKept);
            }

            if ((opcode & 0x80) != 0) Clear(ref cpu, instructions, address, mask, isPush: false, isKept: false);
        }

        private static void Clear(ref CpuState cpu, Mc68040Cache cache, uint address, uint mask, bool isPush, bool isKept)
        {
            for (int i = 0; i < cache.Count; i++)
            {
                if (!cache.IsIn(i, address, mask)) continue;
                if (isPush) Push(ref cpu, cache, i);
                if (!isKept) cache.Remove(i);
            }
        }

        private static bool MayBringDataIn(ref CpuState cpu) => cpu.Is060 == 0 || (cpu.CACR & NothingNewInData) == 0;

        // Reads the line, and keeps it when it may be kept.
        private static int BringIn(ref CpuState cpu, Mc68040Cache cache, uint address)
        {
            ReportLine(ref cpu, address, false);
            if (!MayBringDataIn(ref cpu) || !cpu.AccessClock!.MayCache(address, isInstruction: false)) return Mc68040Cache.NotInside;

            // ASSUMPTION: half a cache is two lines of each set. The 68060's manual only says "1/2-cache mode".
            int place = cache.ChoosePlace(address, cpu.Is060 != 0 && (cpu.CACR & HalfData) != 0);
            Push(ref cpu, cache, place);
            cache.Put(place, address);
            return place;
        }

        // Writes what is newer than memory. The 68040 writes one long when it is only one (section 4.6.2); the 68060
        // knows only that the line was written (figure 5-3).
        private static void Push(ref CpuState cpu, Mc68040Cache cache, int place)
        {
            int written = cache.TakeWritten(place);
            if (written == 0) return;
            uint line = cache.AddressOf(place);
            if (cpu.Is060 == 0 && BitOperations.IsPow2(written)) ReportLong(ref cpu, line + ((uint)BitOperations.TrailingZeroCount(written) * 4), true);
            else ReportLine(ref cpu, line, true);
        }

        // The long that is wanted comes first, then the rest round the end of the line (section 4.6.1).
        private static void ReportLine(ref CpuState cpu, uint address, bool isWrite)
        {
            uint line = address & ~(Mc68040Cache.LineBytes - 1);
            for (uint i = 0; i < Mc68040Cache.LineBytes; i += 4)
            {
                ReportLong(ref cpu, line + (((address & 0xC) + i) & 0xC), isWrite);
            }
        }

        private static void ReportLong(ref CpuState cpu, uint address, bool isWrite)
        {
            MemoryAccess.ReportBusCycle(ref cpu, address, isWrite);
            if (!cpu.AccessClock!.Is32BitsWide(address)) MemoryAccess.ReportBusCycle(ref cpu, address + 2, isWrite);
        }
    }
}
