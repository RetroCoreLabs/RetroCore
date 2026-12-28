//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// Symbol-table oracle consumed by the DAP server, concrete CPU
    /// disassemblers, the CPU tracer, the call-stack tracker, halt/error
    /// log formatting, the memory inspector, and CLI symbol commands.
    /// Implementations live in
    /// <c>RetroCore.Debugger.Symbols</c>; machines opt in
    /// by overriding <c>MachineBase.SymbolProvider</c>.
    /// </summary>
    /// <remarks>
    /// <para>The full design rationale and per-consumer call map is at
    /// <c>src/docs/symbol-provider.md</c>. Performance contract
    /// (zero-allocation hot paths, sorted-array binary search, no LINQ /
    /// Dictionary in hot paths) is in §5.13 of that doc.</para>
    /// <para>Methods group into three buckets by performance class:
    /// <list type="bullet">
    /// <item><term>Cold path</term><description><see cref="TryResolveAddress"/>, <see cref="TryResolveExactAddress"/>, <see cref="TryResolveName"/>, <see cref="TryGetSourceLocation"/>, <see cref="FindAddress"/>, <see cref="FindAllAddresses"/>, <see cref="EnumerateSymbols"/>, <see cref="EnumerateSourceFiles"/>, <see cref="EnumerateModules"/>, <see cref="TryGetSourceContent"/> — one allocation per call OK.</description></item>
    /// <item><term>Hot path</term><description><see cref="TryResolveAddressName"/>, <see cref="TryGetSourceLine"/> — zero per-call allocation required. <see cref="ReadOnlySpan{T}"/> returns reference provider-owned strings; caller MUST NOT store the span past the next provider mutation.</description></item>
    /// <item><term>Scope-filtered</term><description><see cref="GetSymbolsInScope"/>, <see cref="GetExecutableLines"/>, <see cref="GetInlineFrames"/> — one list allocation per call, called per-frame-focus or per-gutter-render.</description></item>
    /// </list></para>
    /// </remarks>
    public interface ISymbolProvider
    {
        // ── Identity & lifecycle ──────────────────────────────────────────

        /// <summary>Friendly name for logs and the DAP <c>modules</c> response (e.g. <c>"ND-100 stabs+srcmap"</c>, <c>"VICE labels"</c>).</summary>
        string Name { get; }

        /// <summary><c>true</c> when at least one reader is loaded and the provider can answer non-trivial queries. A provider with <see cref="HasSymbols"/> = <c>false</c> is a valid no-op — every lookup returns "not found" without throwing.</summary>
        bool HasSymbols { get; }

        // ── Cold-path lookups (stackTrace, evaluate, CLI) ─────────────────

        /// <summary>Resolve an address to the containing function or nearest preceding label. Returns <c>false</c> when no symbol is in scope.</summary>
        /// <param name="address">PC to resolve.</param>
        /// <param name="entry">The resolved entry on success; default on failure.</param>
        bool TryResolveAddress(uint address, out SymbolEntry entry);

        /// <summary>Resolve an address only when it matches <see cref="SymbolEntry.Address"/> exactly — no nearest-preceding tolerance. Used by disassembler operand decoration and memory inspectors where a <c>+0xNN</c> suffix would be misleading (you want <c>LD A, (cursor_x)</c>, not <c>LD A, (text_buf+0x3)</c>).</summary>
        /// <param name="address">PC / data address to resolve.</param>
        /// <param name="entry">The resolved entry on success; default on failure.</param>
        bool TryResolveExactAddress(uint address, out SymbolEntry entry);

        /// <summary>Every symbol that sits exactly at <paramref name="address"/>. An address can have several names (a routine and its alias, or a routine and the object file it starts). The lookups that give one name pick one of these. Empty list = no symbol there.</summary>
        /// <param name="address">Address to look up.</param>
        IReadOnlyList<SymbolEntry> GetSymbolsAt(uint address);

        /// <summary>Resolve a name to its <see cref="SymbolEntry"/>. First match wins across loaded readers (priority per <c>CompositeSymbolProvider</c>).</summary>
        /// <param name="name">Symbol name (case-sensitive, ordinal compare).</param>
        /// <param name="entry">The resolved entry on success; default on failure.</param>
        bool TryResolveName(string name, out SymbolEntry entry);

        /// <summary>Resolve an address to its source file + line. Used for stack-frame source info and the IDE gutter highlight at the paused PC.</summary>
        /// <param name="address">PC to resolve.</param>
        /// <param name="location">The source location on success; default on failure.</param>
        bool TryGetSourceLocation(uint address, out SourceLocation location);

        /// <summary>Resolve a (file, line) pair to a PC, with nearest-match tolerance. For DAP <c>setBreakpoints</c> (single result). Caller decides the tolerance threshold (libdap convention: accept ≤ 10 lines drift, reject > 10).</summary>
        /// <param name="sourcePath">Source-file path.</param>
        /// <param name="line">1-based line number.</param>
        /// <returns>Lookup result — see <see cref="AddressLookupResult.MatchKind"/>.</returns>
        AddressLookupResult FindAddress(string sourcePath, int line);

        /// <summary>Resolve a (file, line) pair to every PC associated with the line. A single source line can lower to multiple basic blocks (e.g. <c>for (i=0; i less than n; i++)</c>). Returned addresses are sorted ascending. Empty list = no match. Feeds DAP <c>gotoTargets</c>.</summary>
        /// <param name="sourcePath">Source-file path.</param>
        /// <param name="line">1-based line number.</param>
        IReadOnlyList<uint> FindAllAddresses(string sourcePath, int line);

        // ── Hot-path lookups (tracer, profiler, listing generator) ────────

        /// <summary>Allocation-free variant of <see cref="TryResolveAddress"/>. <paramref name="name"/> is a span over the provider's owned string — caller MUST NOT store the span past the next provider mutation (e.g. after a <c>machine.mount</c> reload). <paramref name="baseAddress"/> lets the caller render <c>name+0xNN</c> without a second lookup.</summary>
        /// <param name="address">PC to resolve.</param>
        /// <param name="name">Resolved name as a span (lifetime: until next provider mutation).</param>
        /// <param name="baseAddress">The resolved symbol's entry address (so caller can compute the offset).</param>
        bool TryResolveAddressName(uint address, out ReadOnlySpan<char> name, out uint baseAddress);

        /// <summary>Allocation-free variant of <see cref="TryGetSourceLocation"/>. Same span-lifetime contract as <see cref="TryResolveAddressName"/>.</summary>
        /// <param name="address">PC to resolve.</param>
        /// <param name="filePath">Resolved source-file path as a span (lifetime: until next provider mutation).</param>
        /// <param name="line">1-based line number.</param>
        bool TryGetSourceLine(uint address, out ReadOnlySpan<char> filePath, out int line);

        // ── Scope-filtered lookups (scopes, variables, breakpointLocations) ─

        /// <summary>Every Local / Parameter / Global / Register entry visible at <paramref name="pc"/> inside whatever function <paramref name="pc"/> belongs to. Walks ScopeBegin/End brackets internally so callers don't reimplement scope nesting. Feeds DAP <c>scopes</c> + <c>variables</c>.</summary>
        /// <param name="pc">Current PC (selects the enclosing function + lexical block).</param>
        /// <param name="filter">Which kinds to include.</param>
        IReadOnlyList<SymbolEntry> GetSymbolsInScope(uint pc, SymbolScopeFilter filter);

        /// <summary>Every executable line in <c>[startLine, endLine]</c> within <paramref name="sourcePath"/>. Feeds DAP <c>breakpointLocations</c> so the IDE renders gutter dots only on lines that have code.</summary>
        /// <param name="sourcePath">Source-file path.</param>
        /// <param name="startLine">1-based start of the range.</param>
        /// <param name="endLine">1-based end of the range (inclusive).</param>
        IReadOnlyList<SourceLineRef> GetExecutableLines(string sourcePath, int startLine, int endLine);

        /// <summary>Inlining tree at <paramref name="pc"/>, outer-to-inner (index 0 = enclosing real function, last = innermost inlined). Empty when <paramref name="pc"/> is not in any inlined region. v1 readers (no DWARF) always return empty. Feeds DAP <c>stackTrace</c> multi-level frame emission.</summary>
        /// <param name="pc">PC to walk.</param>
        IReadOnlyList<InlineFrame> GetInlineFrames(uint pc);

        // ── Cold-path enumeration ─────────────────────────────────────────

        /// <summary>All symbols across loaded readers, no filtering. libdap <c>symbolList</c> semantics — clients filter / page locally. The returned list is provider-owned and immutable for the provider's lifetime.</summary>
        IReadOnlyList<SymbolEntry> EnumerateSymbols();

        /// <summary>One entry per distinct source file referenced by any loaded symbol. Returned as DAP-Source-shaped records so the DAP handler doesn't re-synthesise name / path / sourceReference / origin. Feeds DAP <c>loadedSources</c>.</summary>
        IReadOnlyList<SourceFileEntry> EnumerateSourceFiles();

        /// <summary>One entry per loaded reader / symbol file. Feeds DAP <c>modules</c>.</summary>
        IReadOnlyList<SymbolModule> EnumerateModules();

        // ── Source content (optional) ────────────────────────────────────

        /// <summary>Synthetic source content — used only when the file is NOT on disk (in-memory BASIC tokenisation, ROM-resident source, etc.). File-system fallback stays in the DAP server; this method is the override seam for synthetic sources only. Return <c>null</c> to let the DAP handler fall through to its file-system + sourcePaths search.</summary>
        /// <param name="sourcePathOrReference">Either a path or a stringified <c>sourceReference</c>.</param>
        string? TryGetSourceContent(string sourcePathOrReference);
    }
}
