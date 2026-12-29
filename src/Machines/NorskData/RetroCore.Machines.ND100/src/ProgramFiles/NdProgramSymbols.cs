//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Machines.ND100.ProgramFiles
{
    /// <summary>
    /// The names and source lines of an ND-100 program.
    /// </summary>
    /// <remarks>
    /// They come from the symbol table of the a.out file, and from the file <c>.srcmap</c> that the linker
    /// <c>nd100-ld -m</c> writes beside it. The linker takes the source lines out of the program and puts them
    /// in that file, so a linked program has them only there; an object file has them inside.
    /// </remarks>
    public sealed class NdProgramSymbols : FrozenTableSymbolProviderBase
    {
        // Types of the debugger's entries (stabs).
        private const byte SourceLine = 0x44;
        private const byte SourceFile = 0x64;
        private const byte IncludedFile = 0x84;

        // Types of the linker's entries, and the bit for a name that other files may use.
        private const byte Absolute = 0x01;
        private const byte Code = 0x02;
        private const byte Data = 0x03;
        private const byte Cleared = 0x04;
        private const byte External = 0x20;

        private const uint Module = 1;

        private NdProgramSymbols(FrozenSymbolTable table, SymbolModule[] modules, SourceFileEntry[] files)
            : base(table, modules, files)
        {
        }

        /// <inheritdoc/>
        public override string Name => "ND-100 program";

        /// <summary>
        /// Reads the names and source lines.
        /// </summary>
        /// <param name="aout">
        /// The program, or null when it is in a format without names.
        /// </param>
        /// <param name="sourceMap">
        /// The text of the <c>.srcmap</c> file, or null when there is none.
        /// </param>
        /// <param name="programPath">
        /// The program's file name. A source file that lies in the same folder is given with its whole name.
        /// </param>
        /// <returns>
        /// The names and lines, or null when there are none.
        /// </returns>
        public static NdProgramSymbols? Read(NdAoutFile? aout, string? sourceMap, string programPath)
        {
            Collector collector = new Collector(Path.GetDirectoryName(Path.GetFullPath(programPath)) ?? string.Empty);
            if (aout != null) collector.AddProgram(aout);
            if (sourceMap != null) collector.AddSourceMap(sourceMap);
            if (collector.IsEmpty) return null;

            SymbolModule module = new SymbolModule(Module, Path.GetFileName(programPath), programPath, programPath, "loaded");
            return new NdProgramSymbols(collector.Table.Freeze(), new[] { module }, collector.Files.ToArray());
        }

        private sealed class Collector
        {
            private readonly string _folder;
            private readonly Dictionary<string, string> _paths = new Dictionary<string, string>(StringComparer.Ordinal);
            private bool _hasLines;
            private bool _hasNames;

            public Collector(string folder)
            {
                _folder = folder;
            }

            public SymbolTableBuilder Table { get; } = new SymbolTableBuilder();

            public List<SourceFileEntry> Files { get; } = new List<SourceFileEntry>();

            public bool IsEmpty => !_hasLines && !_hasNames;

            public void AddProgram(NdAoutFile aout)
            {
                string file = string.Empty;
                for (int i = 0; i < aout.Symbols.Count; i++)
                {
                    NdAoutSymbol symbol = aout.Symbols[i];
                    switch (symbol.Type)
                    {
                        case SourceFile:
                        case IncludedFile:
                            // An entry without a name marks the end of the file.
                            if (symbol.Name.Length > 0) file = symbol.Name;
                            break;
                        case SourceLine:
                            AddLine(file, LineOf(symbol), symbol.Value);
                            break;
                        default:
                            AddLinkerSymbol(symbol, aout.IsSplit);
                            break;
                    }
                }
            }

            public void AddSourceMap(string text)
            {
                // The names in the map are those of the program, without the C compiler's leading "_".
                bool wantsLines = !_hasLines;
                int from = 0;
                while (from < text.Length)
                {
                    int end = text.IndexOf('\n', from);
                    if (end < 0) end = text.Length;
                    AddMapLine(text.AsSpan(from, end - from).Trim(), wantsLines);
                    from = end + 1;
                }
            }

            // "file:line -> address" or "FUNC:name -> address", the address octal.
            private void AddMapLine(ReadOnlySpan<char> text, bool wantsLines)
            {
                if (text.IsEmpty || text[0] == '#') return;
                int arrow = text.LastIndexOf(" -> ");
                if (arrow < 0) return;
                ReadOnlySpan<char> left = text.Slice(0, arrow);
                if (!TryReadOctal(text.Slice(arrow + 4), out uint address)) return;

                if (left.StartsWith("FUNC:"))
                {
                    AddName(left.Slice(5).ToString(), address, SymbolKind.Function, SymbolBinding.Global);
                    return;
                }
                if (left.StartsWith("PARAM:") || left.StartsWith("LOCAL:") || left.StartsWith("LBRAC:") || left.StartsWith("RBRAC:")) return;

                int colon = left.LastIndexOf(':');
                if (!wantsLines || colon <= 0) return;
                if (int.TryParse(left.Slice(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int line))
                {
                    AddLine(left.Slice(0, colon).ToString(), line, address);
                }
            }

            private void AddLinkerSymbol(NdAoutSymbol symbol, bool split)
            {
                // The debugger's entries for functions and variables have the same type numbers as the linker's,
                // but always a ":" in the name.
                if (symbol.Name.Length == 0 || symbol.Name.Contains(':')) return;
                bool external = (symbol.Type & External) != 0;
                SymbolKind kind;
                switch (symbol.Type & ~External)
                {
                    case Code:
                        kind = external ? SymbolKind.Function : SymbolKind.Label;
                        break;
                    case Data:
                    case Cleared:
                        // In a split program this is an address in the data space, where the same number
                        // in the code space is an instruction.
                        if (split) return;
                        kind = SymbolKind.GlobalVariable;
                        break;
                    case Absolute:
                        kind = SymbolKind.Constant;
                        break;
                    default:
                        return;
                }
                AddName(symbol.Name, symbol.Value, kind, external ? SymbolBinding.Global : SymbolBinding.Local);
            }

            private void AddName(string name, uint address, SymbolKind kind, SymbolBinding binding)
            {
                Table.AddSymbol(new SymbolEntry(
                    name: name,
                    address: address,
                    endAddress: address,
                    kind: kind,
                    attributes: SymbolAttributes.None,
                    binding: binding,
                    visibility: SymbolVisibility.Default,
                    storage: StorageLocation.None,
                    typeString: null,
                    scopeFunctionName: null,
                    sourcePath: null,
                    line: 0,
                    moduleId: Module));
                _hasNames = true;
            }

            private void AddLine(string file, int line, uint address)
            {
                if (file.Length == 0 || line <= 0) return;
                if (!_paths.TryGetValue(file, out string? path))
                {
                    string beside = Path.Combine(_folder, file);
                    path = File.Exists(beside) ? Path.GetFullPath(beside) : file;
                    _paths.Add(file, path);
                    Files.Add(new SourceFileEntry(Path.GetFileName(file), path, 0, null));
                }
                Table.AddSourceLine(path, line, address);
                _hasLines = true;
            }

            // The type word has room for eight bits of the line number; the name is the whole number.
            private static int LineOf(NdAoutSymbol symbol)
            {
                return int.TryParse(symbol.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int line) ? line : symbol.Description;
            }

            private static bool TryReadOctal(ReadOnlySpan<char> text, out uint value)
            {
                value = 0;
                if (text.IsEmpty) return false;
                for (int i = 0; i < text.Length; i++)
                {
                    int digit = text[i] - '0';
                    if (digit < 0 || digit > 7) return false;
                    value = (value << 3) | (uint)digit;
                }
                return true;
            }
        }
    }
}
