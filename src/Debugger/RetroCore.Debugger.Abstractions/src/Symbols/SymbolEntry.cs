//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// One entry in a symbol table. Carries everything every consumer
    /// (DAP server, disassembler, tracer, CLI commands, listing
    /// generator) might want, in a single allocation-free struct copy.
    /// </summary>
    /// <remarks>
    /// <para>Roughly 80 bytes when packed — readonly struct, returned via
    /// <c>out</c> from cold-path lookups (<see cref="ISymbolProvider.TryResolveAddress"/>
    /// etc.). Hot-path consumers (tracer, profiler) bypass this struct
    /// and use <see cref="ISymbolProvider.TryResolveAddressName"/> +
    /// <see cref="ISymbolProvider.TryGetSourceLine"/> which return
    /// <see cref="System.ReadOnlySpan{T}"/> into the provider's owned
    /// strings — zero per-call allocation.</para>
    /// <para>Field-population conventions per reader: non-ELF/DWARF
    /// readers (VICE labels, stabs, a.out, linker map) default
    /// <see cref="Binding"/> = <see cref="SymbolBinding.Global"/>,
    /// <see cref="Visibility"/> = <see cref="SymbolVisibility.Default"/>,
    /// <see cref="Attributes"/> = <see cref="SymbolAttributes.None"/>,
    /// <see cref="EndAddress"/> = 0 (unknown), <see cref="TypeString"/>
    /// = null unless the source format carries a C type string (nd100-ld
    /// PARAM/LOCAL do; VICE doesn't).</para>
    /// </remarks>
    public readonly struct SymbolEntry
    {
        /// <summary>Symbol name (e.g. <c>"main"</c>, <c>"cursor_x"</c>, <c>"arg1"</c>).</summary>
        public string Name { get; }

        /// <summary>Entry-point address / global address. <c>0</c> for scope-only entries (ScopeBegin / ScopeEnd / IncludedFile).</summary>
        public uint Address { get; }

        /// <summary>Exclusive upper bound — meaningful for Function (DWARF <c>DW_AT_high_pc</c>), ScopeBegin/ScopeEnd lexical-block ranges, and the inlined-body extent of <c>Attributes.Inlined</c> functions. <c>0</c> when not applicable / unknown (non-DWARF readers).</summary>
        public uint EndAddress { get; }

        /// <summary>What kind of symbol this is.</summary>
        public SymbolKind Kind { get; }

        /// <summary>Composable modifiers — see <see cref="SymbolAttributes"/>. Defaults to <see cref="SymbolAttributes.None"/>.</summary>
        public SymbolAttributes Attributes { get; }

        /// <summary>ELF binding. Defaults to <see cref="SymbolBinding.Global"/> for non-ELF readers.</summary>
        public SymbolBinding Binding { get; }

        /// <summary>ELF visibility. Defaults to <see cref="SymbolVisibility.Default"/> for non-ELF readers.</summary>
        public SymbolVisibility Visibility { get; }

        /// <summary>Where the runtime value lives (memory / register / frame-relative). <see cref="StorageLocation.None"/> for kinds without runtime storage (Label / SourceFile / scope markers).</summary>
        public StorageLocation Storage { get; }

        /// <summary>C / Pascal type string from the source format (e.g. <c>"int"</c>, <c>"char *"</c>). Null when unknown. Surfaced opaquely — we do NOT parse it into a type tree.</summary>
        public string? TypeString { get; }

        /// <summary>Owning function name for Parameter / LocalVariable / ScopeBegin / ScopeEnd entries. Null for other kinds.</summary>
        public string? ScopeFunctionName { get; }

        /// <summary>Source-file path where the symbol is declared. Null when the symbol has no source info (asm labels, VICE labels).</summary>
        public string? SourcePath { get; }

        /// <summary>1-based source line. <c>0</c> when no line info is available.</summary>
        public int Line { get; }

        /// <summary>Module id (matches <see cref="SymbolModule.Id"/>). <c>0</c> = ambient / no module.</summary>
        public uint ModuleId { get; }

        /// <summary>Construct a symbol entry. Use named arguments — there are a lot of fields and ordering mistakes are subtle.</summary>
        public SymbolEntry(
            string name,
            uint address,
            uint endAddress,
            SymbolKind kind,
            SymbolAttributes attributes,
            SymbolBinding binding,
            SymbolVisibility visibility,
            StorageLocation storage,
            string? typeString,
            string? scopeFunctionName,
            string? sourcePath,
            int line,
            uint moduleId)
        {
            Name = name;
            Address = address;
            EndAddress = endAddress;
            Kind = kind;
            Attributes = attributes;
            Binding = binding;
            Visibility = visibility;
            Storage = storage;
            TypeString = typeString;
            ScopeFunctionName = scopeFunctionName;
            SourcePath = sourcePath;
            Line = line;
            ModuleId = moduleId;
        }
    }
}
