//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;

namespace RetroCore.Abstractions.Cpu
{
    /// <summary>
    /// Why the CPU is reaching the bus on this access. The translator dispatches
    /// permission checks and (for split-table architectures such as ND-100) page-
    /// table selection based on this kind.
    /// </summary>
    public enum AccessKind : byte
    {
        /// <summary>Operand data read.</summary>
        Read = 0,
        /// <summary>Operand data write.</summary>
        Write = 1,
        /// <summary>Instruction prefetch / opcode fetch.</summary>
        InstructionFetch = 2,
    }

    /// <summary>
    /// Result classification of a failed <see cref="IAddressTranslator.Translate"/>
    /// call. The CPU's MemoryAccess wrapper maps this to its architecture-specific
    /// trap (Cpu68KTrapException, SPARC DataAccessException, etc.). Translators
    /// MUST NOT throw on the hot path — fault reporting goes through this enum.
    /// </summary>
    public enum TranslationFault : byte
    {
        /// <summary>Translation succeeded — sentinel; not returned with <c>false</c>.</summary>
        None = 0,
        /// <summary>Page-table entry invalid / page not present.</summary>
        PageFault,
        /// <summary>PTE present but access kind not permitted.</summary>
        ProtectionError,
        /// <summary>Write attempt to a read-only page.</summary>
        WriteToReadOnly,
        /// <summary>User-mode access to a supervisor-only page.</summary>
        SupervisorViolation,
        /// <summary>Page-table walk hit non-existent physical memory.</summary>
        BusError,
        /// <summary>
        /// An error the hardware reports as a peremptory access error rather than a blocking access exception.
        /// </summary>
        /// <remarks>
        /// SPARC V8 Table 7-1 keeps the two apart: instruction_access_error (tt 0x21) and
        /// data_access_error (tt 0x29) against instruction_access_exception (0x01) and
        /// data_access_exception (0x09). The TI TMS390S10 microSPARC guide, Table 10.1, sends
        /// a translation error (FT 4) to the access error traps.
        /// </remarks>
        AccessError,
    }

    /// <summary>
    /// Granularity for <see cref="IAddressTranslator.Flush"/>. Translators that
    /// don't yet cache translations (no software TLB) implement these as no-ops.
    /// </summary>
    public enum FlushScope : byte
    {
        /// <summary>PFLUSHA on 68030+ / SPARC FLUSH / context-register write. Drop the entire cache.</summary>
        All,
        /// <summary>PFLUSH with an ASN / context match. Drop entries for one address space.</summary>
        ByContext,
        /// <summary>PFLUSH (An) / single-VA invalidation. Drop one entry by virtual address.</summary>
        ByVirtualAddress,
        /// <summary>PFLUSHN — drop non-global entries only.</summary>
        NonGlobal,
    }

    /// <summary>
    /// Pluggable address translator (MMU / PMMU). CPUs hold a nullable reference
    /// to an instance and consult it (when non-null) before every memory access.
    /// Translators are owned by the machine, constructed once at startup, and live
    /// for the machine's lifetime.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why an interface instead of a base class: each architecture has its own
    /// internal state (Sun-3 segmap/pagemap, 68030 TC/CRP/SRP, SPARC contexts,
    /// ND-100 per-PIL tables). The interface only constrains the verbs the CPU
    /// and DAP need; storage and walk algorithms are entirely the implementation's.
    /// </para>
    /// <para>
    /// Performance contract: implementations should be sealed classes so the JIT
    /// can apply guarded devirtualisation. <see cref="Translate"/> is marked
    /// <c>AggressiveInlining</c> on every implementation. Faults are returned via
    /// the <c>out</c> parameter; throwing inside the hot path is a measurable
    /// regression.
    /// </para>
    /// <para>
    /// Companion skill: <c>retrocore-cpu-mmu</c> documents the architectural
    /// pattern and per-CPU porting playbooks.
    /// </para>
    /// </remarks>
    public interface IAddressTranslator
    {
        /// <summary>
        /// Hot-path translation. Never throws — returns <c>false</c> on fault and
        /// sets <paramref name="fault"/>. The CPU caller is responsible for raising
        /// the architecture-specific trap (BusError on 68K, DataAccessException on
        /// SPARC, etc.).
        /// </summary>
        /// <param name="virtualAddr">Virtual address from the CPU.</param>
        /// <param name="kind">Whether this is a read, write, or instruction fetch.</param>
        /// <param name="sideChannel">Per-access qualifier: FC0-FC2 on 68K, ASI on SPARC, 0 elsewhere.</param>
        /// <param name="physicalAddr">Output post-translation physical address.</param>
        /// <param name="space">Output bus memory-space discriminator for <c>SystemBus.ReadPhysical*</c>.</param>
        /// <param name="fault">Output fault classification; <see cref="TranslationFault.None"/> on success.</param>
        /// <returns><c>true</c> on success; <c>false</c> means <paramref name="fault"/> is set.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault);

        /// <summary>
        /// Cold-path inspection translation with explicit context override. Used by
        /// DAP <c>readMemory</c> / <c>writeMemory</c> / <c>disassemble</c> /
        /// <c>dataBreakpointInfo</c> when the operator inspects memory at a non-
        /// current context (e.g. ND-100 <c>dspace:0x1000@5</c> reads the
        /// data-space mapping as it would be at PIL 5).
        /// </summary>
        /// <param name="virtualAddr">Virtual address from the CPU.</param>
        /// <param name="kind">Whether this is a read, write, or instruction fetch.</param>
        /// <param name="sideChannel">Per-access qualifier: FC0-FC2 on 68K, ASI on SPARC, 0 elsewhere.</param>
        /// <param name="contextOverride">Per-architecture context override; -1 = use the CPU's current context.</param>
        /// <param name="physicalAddr">Output post-translation physical address.</param>
        /// <param name="space">Output bus memory-space discriminator for <c>SystemBus.ReadPhysical*</c>.</param>
        /// <param name="fault">Output fault classification; <see cref="TranslationFault.None"/> on success.</param>
        /// <returns><c>true</c> on success; <c>false</c> means <paramref name="fault"/> is set.</returns>
        /// <remarks>
        /// MUST NOT update PTE ref / mod / access bits — debugger inspection is
        /// expected to be side-effect-free from the program's viewpoint.
        /// </remarks>
        bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault);

        /// <summary>
        /// Dry-run translation for PTEST / debugger introspection. Same algorithm
        /// as <see cref="Translate"/> but never updates ref / mod bits and never
        /// throws. The architecture-specific PTEST instruction handler reads the
        /// result into its MMUSR-equivalent register.
        /// </summary>
        /// <param name="virtualAddr">Virtual address from the CPU.</param>
        /// <param name="kind">Whether this is a read, write, or instruction fetch.</param>
        /// <param name="sideChannel">Per-access qualifier: FC0-FC2 on 68K, ASI on SPARC, 0 elsewhere.</param>
        /// <param name="physicalAddr">Output post-translation physical address.</param>
        /// <param name="space">Output bus memory-space discriminator for <c>SystemBus.ReadPhysical*</c>.</param>
        /// <param name="fault">Output fault classification; <see cref="TranslationFault.None"/> on success.</param>
        /// <returns><c>true</c> on success; <c>false</c> means <paramref name="fault"/> is set.</returns>
        bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault);

        /// <summary>
        /// Invalidate cached translations matching <paramref name="scope"/>.
        /// PFLUSH-family instruction handlers call this after TC writes,
        /// context-register writes, and after explicit PFLUSH (An) / PFLUSHA /
        /// PFLUSHN. Translators without a software TLB implement as no-op.
        /// </summary>
        /// <param name="scope">Which entries to invalidate.</param>
        /// <param name="context">ASN / context number for <see cref="FlushScope.ByContext"/>; ignored otherwise.</param>
        /// <param name="virtualAddr">VA for <see cref="FlushScope.ByVirtualAddress"/>; ignored otherwise.</param>
        void Flush(FlushScope scope, int context, uint virtualAddr);

        /// <summary>Power-on reset of all translator state.</summary>
        void Reset();

        /// <summary>
        /// Optional pre-translation event for virtual-address watchpoints. The CPU's
        /// MemoryAccess fires this before calling <see cref="Translate"/> when at
        /// least one subscriber is attached; when no subscriber, the call site
        /// pays one null-check and skips. Translators that don't expose a virtual
        /// surface (rare — every real MMU has one) may leave this null.
        /// </summary>
        event MemoryAccessedHandler? VirtualMemoryAccessed;
    }
}
