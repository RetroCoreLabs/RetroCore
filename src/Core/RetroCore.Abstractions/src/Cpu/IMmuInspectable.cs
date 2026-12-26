//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Cpu
{
    /// <summary>
    /// A generic, debug-only window into a memory-management unit's current state and
    /// its logical-to-physical mappings. Implemented by any MMU-owning component —
    /// GIME bank table, MC68030 PMMU, Sun segment/page MMU, SPARC SRMMU, ND-100
    /// paging — so a single <c>mmu.*</c> CLI / MCP surface can inspect every machine.
    /// </summary>
    /// <remarks>
    /// <para><b>Discovery.</b> The CLI host finds the active MMU by scanning the
    /// attached machine (and its bus chips) for an instance of this interface — the
    /// same reflection convention used for <c>ISoundMixer</c>. A machine with no MMU
    /// simply exposes none and the <c>mmu.*</c> commands report "no MMU".</para>
    /// <para><b>Debug-safe.</b> Every method here is inspection-only: it MUST NOT
    /// update PTE reference/modified bits, advance a TLB, raise a fault, or mutate any
    /// live CPU state. Implementations read their tables and return snapshots.</para>
    /// </remarks>
    public interface IMmuInspectable
    {
        /// <summary>
        /// Short human-readable MMU name (e.g. "GIME TCC1014 MMU", "MC68030 PMMU",
        /// "Sun-3 MMU"). Shown as the heading of <c>mmu.status</c> / <c>mmu.map</c>.
        /// </summary>
        string MmuName { get; }

        /// <summary>
        /// Whether address translation is currently active. When <see langword="false"/>
        /// the CPU sees physical addresses directly (or a fixed boot map) and
        /// <see cref="GetMmuMappings"/> reflects that pass-through / default map.
        /// </summary>
        bool MmuEnabled { get; }

        /// <summary>
        /// Architecture-specific status as ordered name/value lines — e.g. enable bit,
        /// active task/context register, page size, RAM size, ROM-gating state. Used
        /// to render the <c>mmu.status</c> table.
        /// </summary>
        /// <returns>The status lines, in display order.</returns>
        IReadOnlyList<MmuStatusEntry> GetMmuStatus();

        /// <summary>
        /// The MMU's current logical-to-physical mappings, one entry per mapped window
        /// (GIME: the 8 active-task banks; segment/page MMUs: the valid segments or TLB
        /// entries). Ordered by logical address.
        /// </summary>
        /// <returns>The current mappings.</returns>
        IReadOnlyList<MmuMappingEntry> GetMmuMappings();

        /// <summary>
        /// Translate one logical address for debugging, without any side effects.
        /// </summary>
        /// <param name="logicalAddress">The logical (CPU-visible) address to translate.</param>
        /// <param name="result">On return, the translation outcome.</param>
        /// <returns><see langword="true"/> if the address maps to something; <see langword="false"/> if unmapped/faulting.</returns>
        bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result);
    }

    /// <summary>
    /// One name/value status line from an <see cref="IMmuInspectable"/>.
    /// </summary>
    public readonly struct MmuStatusEntry
    {
        /// <summary>The field name (e.g. "Enabled", "Active task", "Page size").</summary>
        public readonly string Name;

        /// <summary>The field value, already formatted for display.</summary>
        public readonly string Value;

        /// <summary>Construct a status line.</summary>
        /// <param name="name">Field name.</param>
        /// <param name="value">Formatted value.</param>
        public MmuStatusEntry(string name, string value)
        {
            Name = name;
            Value = value;
        }
    }

    /// <summary>
    /// One logical-to-physical mapping window from an <see cref="IMmuInspectable"/>.
    /// </summary>
    public readonly struct MmuMappingEntry
    {
        /// <summary>First logical address covered by this mapping (inclusive).</summary>
        public readonly ulong LogicalStart;

        /// <summary>Last logical address covered by this mapping (inclusive).</summary>
        public readonly ulong LogicalEnd;

        /// <summary>Physical address the start of the window maps to.</summary>
        public readonly ulong PhysicalStart;

        /// <summary>What the window resolves to — e.g. "RAM", "ROM", "I/O", "unmapped".</summary>
        public readonly string Kind;

        /// <summary>
        /// Architecture-specific detail — e.g. "block 59", "task 1 PMEG $12 RW",
        /// "page valid, ref, mod". Rendered as the right-hand column of <c>mmu.map</c>.
        /// </summary>
        public readonly string Detail;

        /// <summary>Construct a mapping entry.</summary>
        /// <param name="logicalStart">First logical address (inclusive).</param>
        /// <param name="logicalEnd">Last logical address (inclusive).</param>
        /// <param name="physicalStart">Physical address the window start maps to.</param>
        /// <param name="kind">RAM / ROM / I/O / unmapped.</param>
        /// <param name="detail">Architecture-specific detail string.</param>
        public MmuMappingEntry(ulong logicalStart, ulong logicalEnd, ulong physicalStart, string kind, string detail)
        {
            LogicalStart = logicalStart;
            LogicalEnd = logicalEnd;
            PhysicalStart = physicalStart;
            Kind = kind;
            Detail = detail;
        }
    }

    /// <summary>
    /// The outcome of a single debug translation from <see cref="IMmuInspectable.TryTranslateForDebug"/>.
    /// </summary>
    public readonly struct MmuTranslationResult
    {
        /// <summary>Whether the address resolved to a physical location.</summary>
        public readonly bool Mapped;

        /// <summary>The physical address, when <see cref="Mapped"/> is <see langword="true"/>.</summary>
        public readonly ulong PhysicalAddress;

        /// <summary>What the address resolved to — "RAM", "ROM", "I/O", "unmapped", "fault".</summary>
        public readonly string Kind;

        /// <summary>Architecture-specific detail (block / PMEG / page flags / fault reason).</summary>
        public readonly string Detail;

        /// <summary>Construct a translation result.</summary>
        /// <param name="mapped">Whether the address resolved.</param>
        /// <param name="physicalAddress">The physical address (when mapped).</param>
        /// <param name="kind">RAM / ROM / I/O / unmapped / fault.</param>
        /// <param name="detail">Architecture-specific detail string.</param>
        public MmuTranslationResult(bool mapped, ulong physicalAddress, string kind, string detail)
        {
            Mapped = mapped;
            PhysicalAddress = physicalAddress;
            Kind = kind;
            Detail = detail;
        }
    }
}
