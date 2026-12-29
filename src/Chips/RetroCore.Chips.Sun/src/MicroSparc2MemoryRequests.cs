//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The CPU's recent requests to main memory on a microSPARC-II, kept so a read of the Memory
    /// Fault Status and Address Registers can say which one was last (manual 5.7.8, 5.7.9).
    /// </summary>
    /// <remarks>
    /// <para><b>What the registers hold</b></para>
    /// The MFSR "is loaded on every request to memory unless it is locked", and so is the MFAR
    /// (pages 96 and 98). The lock holds them only after a parity error, and the SS5 machine
    /// refuses a PCR write that turns parity on, so with no error they show the last request:
    /// S, CP, BM, C and Type (Figure 5.22, Table 32), and its physical address.
    /// <para><b>The requests recorded</b></para>
    /// Only requests to main memory, physical space 0 (PA 30:28 = 0, Table 15):
    ///  - a data cache line fill: RD128, 16 bytes (6.5).
    ///  - an instruction cache line fill: RD256, 32 bytes (Table 45, page 136).
    ///  - a load or fetch that is not cached: RD64. Table 46 (page 143) lists every read the memory
    ///    controller makes: d.rd.32b fills an instruction cache line, d.rd.16b a data cache line,
    ///    and d.rd.8b, "Used for IU and SBus longword reads", reads 8 bytes. There is no smaller
    ///    read. A read that fills no line can only be d.rd.8b (DERIVED by elimination from that
    ///    list).
    ///  - a store: every store goes to memory through the write buffer (6.2, 6.4). STB is WR8,
    ///    STH WR16, ST and STF WR32, STD and STDF WR64: "A double word store occupies only one write
    ///    buffer entry and takes one memory access" (page 31). The size comes from the
    ///    instruction word, because the CPU hands an STD over as two words.
    ///  - a table entry a live walk reads, or a PTE whose R or M bit the walk writes. A walk is a
    ///    memory request with an ordinary type: Table 43 (page 122) pairs the request type with a
    ///    separate "Tablewalk Type" field. The read is RD64 by the same elimination; the PTE write
    ///    is one word, d.wr.4b, WR32.
    /// A fetch from the boot PROM or a load from a device goes over the SBus, not to memory.
    /// <para><b>A walk access</b></para>
    /// A walk the CPU's MMU makes is a CPU transaction: Table 43 tells a walk from an instruction
    /// fetch or a data reference apart from one for DVMA. S is "CPU was in Supervisor mode"
    /// (page 97), so it is the CPU's mode when the walk is made, not the ASI the walk reads
    /// with. C is "Address of error was mapped cacheable"; "Accesses by the MMU during
    /// tablewalks" are never cached (page 131), so a walk access is never mapped cacheable and
    /// C is 0 (DERIVED from those two sentences).
    /// <para><b>The order of requests</b></para>
    /// The model makes every access when the instruction executes, one after the other. The chip
    /// does not, and these rules decide when the recorded order is the real one:
    ///  - the write buffer: "The WRB is emptied during (actually before completion of) a LD/ST
    ///    miss fill sequence" (6.4). So a store recorded before a data fill also reached memory
    ///    before it.
    ///  - ASSUMPTION (chosen 2026-11-02, not in the manual): the buffer is emptied before a read
    ///    that is not cached, and before a walk's table read, as before a miss fill. Neither is
    ///    named in 6.4, which covers only "a LD/ST miss fill sequence"; the walk for a load is
    ///    part of that load's miss handling, and a read that is not cached is the same kind of
    ///    read from memory (Table 46, d.rd.8b). If the chip lets such a read pass a buffered
    ///    store, the MFSR shows the store, not the read.
    ///  - for an instruction fill or a walk's PTE write after a store, the manual does not say
    ///    whether the store drains first: that throws.
    ///  - the pipeline fetches ahead of execution, so an instruction fill can come before the data
    ///    requests of the two instructions before it. When the last request is a fetch and such a
    ///    data request is recorded, that throws. The fetch's own table walk is not one of them: it
    ///    gives the address to fetch from, so it comes before the fetch.
    ///  - the fetches of the two instructions after the reading load: the caller checks those
    ///    make no request (<see cref="MicroSparc2CachePath.FetchMakesNoMemoryRequest"/>).
    /// <para><b>Not settled, so it throws</b></para>
    ///  - the last request is the store half of an atomic load-store (LDSTUB, SWAP): its type is
    ///    not given.
    ///  - the MFAR of a read that is not cached or a walk read, at an address that is not
    ///    doubleword aligned:
    ///    d.rd.8b reads the doubleword, and whether the MFAR keeps PA bits 2:0 is not given.
    ///  - the last request was made with no PTE (MMU off, or ASI 0x20): C comes "from the C bit of
    ///    the PTE" (page 97).
    ///  - the MFAR of a line fill asked for in the middle of the line: whether it holds the line
    ///    address or the address of the doubleword asked for first is not given.
    ///  - nothing is recorded since reset.
    ///  - the MFSR or MFAR was written and no request to memory is recorded after the write: what
    ///    a written value does is not given (<see cref="FaultRegisterWritten"/>).
    /// <para><b>DVMA</b></para>
    /// An SBus master's transfer through the IOMMU is a request to memory too: CP (Figure 5.22)
    /// tells the CPU's requests from it. The machine records each one (<see cref="DvmaRequest"/>).
    /// What the MFSR shows for it is not built: its Type follows the SBus transfer size, which
    /// the device models do not keep (they move one byte at a time), and S and BM for a request
    /// the CPU did not make are not given. So a read of either register whose last request was
    /// DVMA throws.
    /// </remarks>
    public sealed class MicroSparc2MemoryRequests
    {
        private readonly MicroSparc2Mmu _mmu;
        private readonly InstructionCounter _instructionCount;
        private readonly InstructionWordSource _instructionWord;
        private readonly Request[] _ring = new Request[RingSize];
        private SupervisorSource? _cpuSupervisor;

        // Requests recorded since reset; the last is _ring[(_recorded - 1) % RingSize].
        private long _recorded;
        // The sequence numbers (1-based, 0 = none) of the last read the write buffer is emptied
        // before (a data fill; by the ASSUMPTION in the remarks, a read that is not cached or a
        // walk's table read) and of the last store.
        private long _lastDrainingRead;
        private long _lastStore;
        // _recorded when the MFSR or MFAR was last written; -1 = not written since reset.
        private long _faultRegisterWrittenAt = -1;

        private const int RingSize = 16;
        private const int RequestsShown = 6;
        private const uint InstructionLineBytes = 32;       // Table 45, page 136
        private const uint DataLineBytes = 16;              // 6.5
        private const uint MemorySpaceEnd = 0x1000_0000u;   // PA 30:28 = 0 (Table 15)
        private const uint PteCacheable = 0x80u;            // C, PTE bit 7
        private const int AsiUserInstruction = 0x08;
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorData = 0x0B;

        /// <summary>
        /// Returns the number of instructions the CPU has finished.
        /// </summary>
        /// <returns>
        /// The count; an instruction's fetch and data accesses are made under the same value.
        /// </returns>
        public delegate long InstructionCounter();

        /// <summary>
        /// Returns the word of the instruction now executing.
        /// </summary>
        /// <returns>
        /// The instruction word.
        /// </returns>
        public delegate uint InstructionWordSource();

        /// <summary>
        /// Returns whether the CPU is in supervisor mode.
        /// </summary>
        /// <returns>
        /// The PSR S bit.
        /// </returns>
        public delegate bool SupervisorSource();

        /// <summary>
        /// Creates an empty record.
        /// </summary>
        /// <param name="mmu">
        /// The MMU: the PCR boot mode bit at the time of each request.
        /// </param>
        /// <param name="instructionCount">
        /// The CPU's finished instruction count.
        /// </param>
        /// <param name="instructionWord">
        /// The word of the instruction now executing, to size a store.
        /// </param>
        public MicroSparc2MemoryRequests(MicroSparc2Mmu mmu, InstructionCounter instructionCount, InstructionWordSource instructionWord)
        {
            _mmu = mmu;
            _instructionCount = instructionCount;
            _instructionWord = instructionWord;
        }

        /// <summary>
        /// The CPU's supervisor bit, read when a walk access is recorded (S of a walk access).
        /// </summary>
        /// <remarks>
        /// With none set, a walk access cannot be recorded and throws.
        /// </remarks>
        public SupervisorSource? CpuSupervisor
        {
            get => _cpuSupervisor;
            set => _cpuSupervisor = value;
        }

        /// <summary>
        /// Forgets every request, as at reset.
        /// </summary>
        public void Reset()
        {
            _recorded = 0;
            _lastDrainingRead = 0;
            _lastStore = 0;
            _faultRegisterWrittenAt = -1;
        }

        /// <summary>
        /// Software wrote the MFSR or the MFAR.
        /// </summary>
        /// <remarks>
        /// Table 30 marks both registers RW, and nothing says what a written value does. Both are
        /// "loaded on every request to memory" (pages 96 and 98), so the value cannot outlive the
        /// next request. Until one is made, a read throws.
        /// </remarks>
        public void FaultRegisterWritten()
        {
            _faultRegisterWrittenAt = _recorded;
        }

        /// <summary>
        /// A data cache line fill.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address the miss asked for.
        /// </param>
        /// <param name="asi">
        /// The ASI of the access.
        /// </param>
        /// <param name="pte">
        /// The PTE the translation used.
        /// </param>
        public void DataFill(uint physicalAddress, int asi, uint pte)
        {
            if (Add(Kind.DataFill, physicalAddress, asi, pte, pteKnown: true, Sun4mIommu.MemoryRequestType.Read128))
            {
                _lastDrainingRead = _recorded;
            }
        }

        /// <summary>
        /// An instruction cache line fill.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address the miss asked for.
        /// </param>
        /// <param name="asi">
        /// The ASI of the fetch.
        /// </param>
        /// <param name="pte">
        /// The PTE the translation used.
        /// </param>
        public void InstructionFill(uint physicalAddress, int asi, uint pte)
        {
            Add(Kind.Fetch, physicalAddress, asi, pte, pteKnown: true, Sun4mIommu.MemoryRequestType.Read256);
        }

        /// <summary>
        /// A load or a fetch that is not cached: RD64 (Table 46, d.rd.8b).
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address.
        /// </param>
        /// <param name="asi">
        /// The ASI of the access.
        /// </param>
        /// <param name="pte">
        /// The PTE the translation used, when <paramref name="pteKnown"/>.
        /// </param>
        /// <param name="pteKnown">
        /// False with the MMU off or for ASI 0x20.
        /// </param>
        /// <param name="fetch">
        /// True for an instruction fetch.
        /// </param>
        public void UncachedRead(uint physicalAddress, int asi, uint pte, bool pteKnown, bool fetch)
        {
            if (Add(fetch ? Kind.UncachedFetch : Kind.UncachedRead, physicalAddress, asi, pte, pteKnown, Sun4mIommu.MemoryRequestType.Read64))
            {
                _lastDrainingRead = _recorded;
            }
        }

        /// <summary>
        /// A store, sized from the instruction executing.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address of the word, halfword or byte written.
        /// </param>
        /// <param name="asi">
        /// The ASI of the store.
        /// </param>
        /// <param name="pte">
        /// The PTE the translation used, when <paramref name="pteKnown"/>.
        /// </param>
        /// <param name="pteKnown">
        /// False with the MMU off or for ASI 0x20.
        /// </param>
        public void Store(uint physicalAddress, int asi, uint pte, bool pteKnown)
        {
            if (physicalAddress >= MemorySpaceEnd)
            {
                return;
            }
            long instruction = _instructionCount();
            // The second word of an STD: the same write buffer entry and memory access. A line fill
            // for the first word can sit between the two.
            long oldest = _recorded > 2 ? _recorded - 2 : 0;
            for (long i = _recorded - 1; i >= oldest; i--)
            {
                ref Request earlier = ref _ring[i % RingSize];
                if (earlier.Instruction == instruction && earlier.Kind == Kind.Store && earlier.Type == Sun4mIommu.MemoryRequestType.Write64)
                {
                    return;
                }
            }
            Sun4mIommu.MemoryRequestType type = StoreType(_instructionWord(), out bool atomic);
            if (Add(atomic ? Kind.AtomicStore : Kind.Store, physicalAddress, asi, pte, pteKnown, type))
            {
                _lastStore = _recorded;
            }
        }

        /// <summary>
        /// A table entry read by a live table walk: RD64 (Table 46, d.rd.8b).
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address of the entry.
        /// </param>
        public void TableWalk(uint physicalAddress)
        {
            if (Add(Kind.Walk, physicalAddress, WalkAsi(), 0, pteKnown: false, Sun4mIommu.MemoryRequestType.Read64))
            {
                _lastDrainingRead = _recorded;
            }
        }

        /// <summary>
        /// A PTE written by a live table walk to set its R or M bit: WR32 (Table 46, d.wr.4b).
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address of the PTE.
        /// </param>
        public void TableWalkWrite(uint physicalAddress)
        {
            Add(Kind.Walk, physicalAddress, WalkAsi(), 0, pteKnown: false, Sun4mIommu.MemoryRequestType.Write32);
        }

        /// <summary>
        /// A DVMA transfer an SBus master made to main memory through the IOMMU.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address the IOMMU gave.
        /// </param>
        /// <param name="isWrite">
        /// True for a write to memory.
        /// </param>
        public void DvmaRequest(uint physicalAddress, bool isWrite)
        {
            Add(Kind.Dvma, physicalAddress, AsiUserData, 0, pteKnown: false,
                isWrite ? Sun4mIommu.MemoryRequestType.Write8 : Sun4mIommu.MemoryRequestType.Read64);
        }

        /// <summary>
        /// The last request to memory, for a read of the MFSR or MFAR.
        /// </summary>
        /// <param name="forAddress">
        /// True for the MFAR: the physical address must be known as well.
        /// </param>
        /// <returns>
        /// The request.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The manual does not settle which request was last, or what the registers show for it
        /// (see the remarks on the class).
        /// </exception>
        public Sun4mIommu.MemoryRequest LastRequest(bool forAddress)
        {
            if (_recorded == 0)
            {
                throw Unsettled("no memory request has been made since reset, and what the registers hold then is not given");
            }
            if (_faultRegisterWrittenAt == _recorded)
            {
                throw Unsettled("the MFSR or MFAR was written and no request to memory has been made since; what a written value does is not given");
            }
            ref Request last = ref _ring[(_recorded - 1) % RingSize];
            if (last.Kind == Kind.Dvma)
            {
                throw Unsettled($"the last request is a DVMA {(last.Type == Sun4mIommu.MemoryRequestType.Read64 ? "read" : "write")} at PA 0x{last.PhysicalAddress:X8}; " +
                    "what the registers show for a request an SBus master made is not built (see the class remarks)");
            }

            if (last.Kind == Kind.Fetch || last.Kind == Kind.UncachedFetch)
            {
                long oldest = _recorded > RingSize ? _recorded - RingSize : 0;
                bool ownWalk = true;
                for (long i = _recorded - 2; i >= oldest; i--)
                {
                    ref Request earlier = ref _ring[i % RingSize];
                    // The model fetches an instruction before it makes that instruction's data access,
                    // so walk accesses of the same instruction right before the fetch translated the
                    // fetch itself: they gave its address and came before it.
                    ownWalk = ownWalk && earlier.Kind == Kind.Walk && earlier.Instruction == last.Instruction;
                    if (ownWalk)
                    {
                        continue;
                    }
                    if (last.Instruction - earlier.Instruction > 2)
                    {
                        break;
                    }
                    if (earlier.Kind != Kind.Fetch && earlier.Kind != Kind.UncachedFetch)
                    {
                        throw Unsettled($"the last request is an instruction fetch at PA 0x{last.PhysicalAddress:X8}, and a data request at PA " +
                            $"0x{earlier.PhysicalAddress:X8} was made {last.Instruction - earlier.Instruction} instructions before it; the pipeline fetches ahead, " +
                            "and which reached memory last is not given");
                    }
                }
            }
            // A store is in order behind the stores before it: the buffer is a queue (6.4).
            if (last.Kind != Kind.Store && last.Kind != Kind.AtomicStore && _lastStore > _lastDrainingRead && _lastStore < _recorded)
            {
                throw Unsettled($"a store to PA 0x{_ring[(_lastStore - 1) % RingSize].PhysicalAddress:X8} may still be in the write buffer behind the last request " +
                    $"({last.Kind} at PA 0x{last.PhysicalAddress:X8}); the buffer is emptied before a data miss fill (6.4), and the manual does not say it is before this one");
            }
            if (last.Kind == Kind.AtomicStore)
            {
                throw Unsettled($"the last request is the store of an atomic load-store at PA 0x{last.PhysicalAddress:X8}; its request type is not given");
            }
            // A walk access has no PTE and C is 0 (class remarks, A walk access).
            if (last.Kind != Kind.Walk && !last.PteKnown)
            {
                throw Unsettled($"the last request ({last.Kind} at PA 0x{last.PhysicalAddress:X8}) was made with no PTE (MMU off or ASI 0x20), and C comes from the PTE (page 97)");
            }
            if (forAddress && last.Type == Sun4mIommu.MemoryRequestType.Read64 && (last.PhysicalAddress & 7) != 0)
            {
                throw Unsettled($"the MFAR after a read that is not cached at PA 0x{last.PhysicalAddress:X8}: the request reads the doubleword (Table 46, " +
                    "d.rd.8b), and whether the MFAR keeps PA bits 2:0 is not given");
            }
            // At the start of a line both readings give the same address.
            uint lineOffset = last.Kind == Kind.Fetch ? InstructionLineBytes - 1 : DataLineBytes - 1;
            if (forAddress && (last.Kind == Kind.DataFill || last.Kind == Kind.Fetch) && (last.PhysicalAddress & lineOffset) != 0)
            {
                throw Unsettled($"the MFAR after a line fill (PA 0x{last.PhysicalAddress:X8} asked for): whether it holds the line address or the address asked for first is not given");
            }
            return new Sun4mIommu.MemoryRequest(last.Type, last.Supervisor, fromCpu: true, last.BootMode, last.Cacheable, last.PhysicalAddress);
        }

        /// <summary>
        /// The last request recorded, whether or not the manual settles that the chip made it last.
        /// </summary>
        /// <returns>
        /// The request, or an empty one (all zero) when none is recorded since reset.
        /// </returns>
        /// <remarks>
        /// ASSUMPTION: for a machine that has to give software a value where
        /// <see cref="LastRequest"/> refuses. The address is the one asked for, C is 0 without a
        /// PTE, and a request of an SBus master shows S = 0 and CP = 0.
        /// </remarks>
        public Sun4mIommu.MemoryRequest LastRecorded()
        {
            if (_recorded == 0)
            {
                return default;
            }
            ref Request last = ref _ring[(_recorded - 1) % RingSize];
            return new Sun4mIommu.MemoryRequest(last.Type, last.Supervisor, fromCpu: last.Kind != Kind.Dvma, last.BootMode, last.Cacheable, last.PhysicalAddress);
        }

        /// <summary>
        /// Adds the last few requests to a list for the debugger, newest first.
        /// </summary>
        /// <param name="lines">
        /// The list.
        /// </param>
        internal void AddStatus(List<MmuStatusEntry> lines)
        {
            long now = _instructionCount();
            for (int back = 1; back <= RequestsShown && back <= _recorded; back++)
            {
                ref Request r = ref _ring[(_recorded - back) % RingSize];
                lines.Add(new MmuStatusEntry("Memory request -" + back,
                    r.Kind + " PA 0x" + r.PhysicalAddress.ToString("X8") + ", " + r.Type
                    + (r.Supervisor ? ", supervisor" : ", user") + (r.Cacheable ? ", cacheable" : "")
                    + ", " + (now - r.Instruction) + " instructions ago"));
            }
        }

        // A walk access is recorded with the CPU's mode: the supervisor data ASI when the PSR S
        // bit is set, the user data ASI when it is clear, so SupervisorAsi gives S back.
        private int WalkAsi()
        {
            if (_cpuSupervisor == null)
            {
                throw Unsettled("a walk access was made and no CPU supervisor source is set, so its S bit is not known");
            }
            return _cpuSupervisor() ? AsiSupervisorData : AsiUserData;
        }

        // ASI 0x08 and 0x0A are the user spaces; every other ASI a CPU access uses needs
        // supervisor mode (an alternate-space instruction is privileged).
        private static bool SupervisorAsi(int asi) => asi != AsiUserInstruction && asi != AsiUserData;

        private bool Add(Kind kind, uint physicalAddress, int asi, uint pte, bool pteKnown, Sun4mIommu.MemoryRequestType type)
        {
            if (physicalAddress >= MemorySpaceEnd)
            {
                return false;
            }
            ref Request r = ref _ring[_recorded % RingSize];
            r.Kind = kind;
            r.Type = type;
            r.PhysicalAddress = physicalAddress;
            r.Supervisor = SupervisorAsi(asi);
            r.BootMode = _mmu.BootMode;
            r.PteKnown = pteKnown;
            r.Cacheable = pteKnown && (pte & PteCacheable) != 0;
            r.Instruction = _instructionCount();
            _recorded++;
            return true;
        }

        /// <summary>
        /// The Table 32 type of the store an instruction word makes (SPARC V8 appendix F: op = 3,
        /// op3 in bits 24:19).
        /// </summary>
        private static Sun4mIommu.MemoryRequestType StoreType(uint instruction, out bool atomic)
        {
            atomic = false;
            if ((instruction >> 30) == 3)
            {
                switch ((instruction >> 19) & 0x3F)
                {
                    case 0x05: // STB
                    case 0x15: // STBA
                        return Sun4mIommu.MemoryRequestType.Write8;
                    case 0x06: // STH
                    case 0x16: // STHA
                        return Sun4mIommu.MemoryRequestType.Write16;
                    case 0x04: // ST
                    case 0x14: // STA
                    case 0x24: // STF
                    case 0x25: // STFSR
                        return Sun4mIommu.MemoryRequestType.Write32;
                    case 0x07: // STD
                    case 0x17: // STDA
                    case 0x26: // STDFQ
                    case 0x27: // STDF
                        return Sun4mIommu.MemoryRequestType.Write64;
                    case 0x0D: // LDSTUB
                    case 0x1D: // LDSTUBA
                    case 0x0F: // SWAP
                    case 0x1F: // SWAPA
                        atomic = true;
                        return Sun4mIommu.MemoryRequestType.Nop;
                }
            }
            throw new NotSupportedException(
                $"microSPARC-II memory requests: a store made by instruction word 0x{instruction:X8}, which is not a store this model can size.");
        }

        private static NotSupportedException Unsettled(string why)
        {
            return new NotSupportedException($"microSPARC-II memory fault registers (5.7.8, 5.7.9): {why}.");
        }

        private enum Kind
        {
            DataFill,
            Fetch,
            UncachedRead,
            UncachedFetch,
            Store,
            AtomicStore,
            Walk,
            Dvma,
        }

        private struct Request
        {
            public Kind Kind;
            public Sun4mIommu.MemoryRequestType Type;
            public uint PhysicalAddress;
            public bool Supervisor;
            public bool BootMode;
            public bool PteKnown;
            public bool Cacheable;
            public long Instruction;
        }
    }
}
