// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// 68030 / 68040 on-chip PMMU as a pluggable <see cref="IAddressTranslator"/>.
    ///
    /// <para>
    /// Implements the Option E MMU architecture: machines plug this into
    /// <see cref="CpuState.Translator"/> when they have a 68030 with PMMU
    /// (Sun-3x, Mac SE/30, Mac IIci, NeXTstation). 68000/010/020-based machines
    /// leave the translator null. Sun-3 with 68020 + external Sun-3 MMU plugs
    /// in a separate <c>Sun3MMU</c> implementation from <c>Chips.Sun</c> instead.
    /// </para>
    ///
    /// <para>
    /// MMU register state (TC, SRP, CRP, ITT0/1, DTT0/1, MMUSR, MmuEnabled)
    /// stays on <see cref="CpuState"/> so the existing PMOVE / PFLUSH / PTEST
    /// instruction handlers in <c>Templates\MMU.template.cs</c> keep working
    /// without modification — they continue to mutate <c>cpu.TC</c>,
    /// <c>cpu.SRP</c>, etc. directly. After a TC write, the handler should
    /// call <see cref="Flush"/> to drop any cached translations.
    /// </para>
    ///
    /// <para>
    /// The search through the tables is <see cref="MmuTableSearch"/>, the same one the processor uses without a translator.
    /// </para>
    /// </summary>
    public sealed class Mc68030Pmmu : IAddressTranslator
    {
        private readonly MC68KCpu _cpu;

        /// <summary>
        /// Construct the PMMU bound to a CPU instance. The PMMU reads its
        /// register state from <c>_cpu.State</c> on every translation, so the
        /// existing PMOVE handlers don't need to know the PMMU exists.
        /// </summary>
        /// <param name="cpu">Owning CPU; back-reference so we can read TC / CRP / SRP / ITT0 / ITT1 / supervisor flag / MmuEnabled.</param>
        public Mc68030Pmmu(MC68KCpu cpu)
        {
            _cpu = cpu;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Never raised. A data breakpoint on a logical address is served by the CPU, for every way it has to
        /// memory: see <see cref="MC68KCpu.WatchLogicalAccesses"/>.
        /// </remarks>
#pragma warning disable CS0067 // Event is never used: the interface asks for it, the CPU reports the accesses itself.
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return Translate(virtualAddr, sideChannel, kind,
                kind == AccessKind.Write ? MmuSearchKind.Write : MmuSearchKind.Read, out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            // There are no tables per context, so contextOverride has nothing to choose. The caller is the
            // debugger: the descriptors are looked at and not read.
            return Translate(virtualAddr, sideChannel, kind, MmuSearchKind.Look, out physicalAddr, out space, out fault);
        }

        private bool Translate(uint logical, int functionCode, AccessKind kind, MmuSearchKind search,
            out uint physical, out int space, out TranslationFault fault)
        {
            ref CpuState cpu = ref _cpu.State;
            bool isWrite = kind == AccessKind.Write;
            space = 0;
            physical = logical;
            fault = TranslationFault.None;
            if (cpu.MmuEnabled == 0 || MmuTranslator.IsTransparent(ref cpu, logical, functionCode, !isWrite)) return true;

            bool found = MmuTableSearch.Search(ref cpu, logical, functionCode, search, MmuTableSearch.AllLevels, out MmuSearchResult result);
            physical = result.PhysicalAddress;
            if ((result.Status & MmuTableSearch.StatusBusError) != 0) fault = TranslationFault.BusError;
            else if ((result.Status & MmuTableSearch.StatusInvalid) != 0) fault = TranslationFault.PageFault;
            else if (!found) fault = TranslationFault.SupervisorViolation;
            else if (isWrite && (result.Status & MmuTableSearch.StatusProtected) != 0) fault = TranslationFault.WriteToReadOnly;
            if (fault == TranslationFault.None) return true;
            physical = 0;
            return false;
        }

        /// <inheritdoc/>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return TranslateAtContext(virtualAddr, kind, sideChannel, -1,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing to do: this translator searches the tables for every access and keeps nothing.
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
        }

        /// <inheritdoc/>
        public void Reset()
        {
            // PMMU register state lives on CpuState — the CPU's Reset() clears
            // it. Nothing to reset on the translator itself.
        }
    }
}
