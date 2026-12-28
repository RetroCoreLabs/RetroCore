//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols
{
    /// <summary>
    /// Shared base for read-only <see cref="ISymbolProvider"/>s backed by
    /// a <see cref="FrozenSymbolTable"/>. Every concrete reader (VICE
    /// labels, Mac ROM <c>.symmap</c>, stabs, future a.out / map / DWARF)
    /// delegates the 11 lookup / enumeration methods to the frozen table;
    /// only identity (<see cref="Name"/>), the module list, and the
    /// source-file list vary per format. Subclasses supply those three
    /// via the protected ctor.
    /// </summary>
    /// <remarks>
    /// Lives at the package root (not under <c>Internal/</c>) because
    /// out-of-tree readers can — and should — inherit it rather than copy
    /// the 70-line boilerplate. The base is sealed-by-default for the
    /// delegated methods; subclasses override only when they need
    /// non-default behaviour (e.g. inlining info, source content fallback).
    /// </remarks>
    public abstract class FrozenTableSymbolProviderBase : ISymbolProvider
    {
        /// <summary>The underlying immutable storage. Subclasses access this only when they need non-delegated behaviour.</summary>
        protected readonly FrozenSymbolTable Table;

        private readonly SymbolModule[] _modules;
        private readonly SourceFileEntry[] _sourceFiles;

        /// <summary>Construct with the frozen table + pre-built module / source-file lists.</summary>
        /// <param name="table">Frozen symbol storage. Required; pass <see cref="FrozenSymbolTable.Empty"/> for "no symbols yet".</param>
        /// <param name="modules">Modules to report through <see cref="EnumerateModules"/>. Empty when the provider doesn't model modules.</param>
        /// <param name="sourceFiles">Source-file entries to report through <see cref="EnumerateSourceFiles"/>. Empty when the provider has no source paths (e.g. ROM maps).</param>
        protected FrozenTableSymbolProviderBase(FrozenSymbolTable table, SymbolModule[] modules, SourceFileEntry[] sourceFiles)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
            _modules = modules ?? throw new ArgumentNullException(nameof(modules));
            _sourceFiles = sourceFiles ?? throw new ArgumentNullException(nameof(sourceFiles));
        }

        /// <inheritdoc/>
        public abstract string Name { get; }

        /// <inheritdoc/>
        public virtual bool HasSymbols => Table.HasSymbols;

        /// <inheritdoc/>
        public bool TryResolveAddress(uint address, out SymbolEntry entry)
            => Table.TryResolveAddress(address, out entry);

        /// <inheritdoc/>
        public bool TryResolveExactAddress(uint address, out SymbolEntry entry)
            => Table.TryResolveExactAddress(address, out entry);

        /// <inheritdoc/>
        public IReadOnlyList<SymbolEntry> GetSymbolsAt(uint address)
            => Table.GetSymbolsAt(address);

        /// <inheritdoc/>
        public bool TryResolveName(string name, out SymbolEntry entry)
            => Table.TryResolveName(name, out entry);

        /// <inheritdoc/>
        public bool TryGetSourceLocation(uint address, out SourceLocation location)
            => Table.TryGetSourceLocation(address, out location);

        /// <inheritdoc/>
        public AddressLookupResult FindAddress(string sourcePath, int line)
            => Table.FindAddress(sourcePath, line);

        /// <inheritdoc/>
        public IReadOnlyList<uint> FindAllAddresses(string sourcePath, int line)
            => Table.FindAllAddresses(sourcePath, line);

        /// <inheritdoc/>
        public bool TryResolveAddressName(uint address, out ReadOnlySpan<char> name, out uint baseAddress)
            => Table.TryResolveAddressName(address, out name, out baseAddress);

        /// <inheritdoc/>
        public bool TryGetSourceLine(uint address, out ReadOnlySpan<char> filePath, out int line)
            => Table.TryGetSourceLine(address, out filePath, out line);

        /// <inheritdoc/>
        public IReadOnlyList<SymbolEntry> GetSymbolsInScope(uint pc, SymbolScopeFilter filter)
            => Table.GetSymbolsInScope(pc, filter);

        /// <inheritdoc/>
        public IReadOnlyList<SourceLineRef> GetExecutableLines(string sourcePath, int startLine, int endLine)
            => Table.GetExecutableLines(sourcePath, startLine, endLine);

        /// <inheritdoc/>
        /// <remarks>Default: empty. Stabs / DWARF override when they have inlining info.</remarks>
        public virtual IReadOnlyList<InlineFrame> GetInlineFrames(uint pc)
            => Array.Empty<InlineFrame>();

        /// <inheritdoc/>
        public IReadOnlyList<SymbolEntry> EnumerateSymbols()
        {
            // Project FrozenSymbolTable.Entries (ReadOnlySpan) into an
            // IReadOnlyList<SymbolEntry>. Cold path — one allocation per call.
            ReadOnlySpan<SymbolEntry> span = Table.Entries;
            if (span.Length == 0) return Array.Empty<SymbolEntry>();
            SymbolEntry[] arr = new SymbolEntry[span.Length];
            for (int i = 0; i < span.Length; i++) arr[i] = span[i];
            return arr;
        }

        /// <inheritdoc/>
        public IReadOnlyList<SourceFileEntry> EnumerateSourceFiles() => _sourceFiles;

        /// <inheritdoc/>
        public IReadOnlyList<SymbolModule> EnumerateModules() => _modules;

        /// <inheritdoc/>
        /// <remarks>Default: <see langword="null"/>, telling the DAP server to fall back to its file-system + sourcePaths search. Override for providers that hold synthetic source content (in-memory BASIC tokenisation, ROM-resident listings).</remarks>
        public virtual string? TryGetSourceContent(string sourcePathOrReference) => null;
    }
}
