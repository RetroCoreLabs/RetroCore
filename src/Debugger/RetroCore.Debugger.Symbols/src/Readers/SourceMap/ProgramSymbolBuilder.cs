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
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Readers.SourceMap
{
    /// <summary>
    /// Gathers the names and source lines of one program, from its own file and from a source map beside it.
    /// </summary>
    /// <remarks>
    /// A source map is a text file that a linker writes, one entry on each line. Read here:
    ///  - <c>hello.c:12 -> 000053</c>, the code of a source line.
    ///  - <c>FUNC:main -> 000043</c>, a function.
    ///  - <c>GLOBAL:total:4 bytes -> 000146</c>, a variable with a fixed address.
    /// An address is octal (the ND-100 linkers), or hexadecimal after 0x (the ND-500 linker). A line that begins
    /// with a number sign or a semicolon is a comment. Parameters, local variables and the words of the code are in
    /// some maps too and are passed over.
    /// </remarks>
    public sealed class ProgramSymbolBuilder
    {
        private const uint Module = 1;

        private readonly SymbolTableBuilder _table = new SymbolTableBuilder();
        private readonly List<SourceFileEntry> _files = new List<SourceFileEntry>();
        private readonly Dictionary<string, string> _paths = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly string _programPath;
        private readonly string _folder;
        private bool _hasNames;

        /// <summary>
        /// Starts an empty collection.
        /// </summary>
        /// <param name="programPath">
        /// The program's file name. A source file that lies in the same folder, or beside a folder above it, is given with its
        /// whole name.
        /// </param>
        public ProgramSymbolBuilder(string programPath)
        {
            ArgumentNullException.ThrowIfNull(programPath);
            _programPath = programPath;
            _folder = Path.GetDirectoryName(Path.GetFullPath(programPath)) ?? string.Empty;
        }

        /// <summary>
        /// Gets whether a source line has been added.
        /// </summary>
        /// <value>
        /// True after the first line.
        /// </value>
        public bool HasLines { get; private set; }

        /// <summary>
        /// Adds a name.
        /// </summary>
        /// <param name="name">
        /// The name.
        /// </param>
        /// <param name="address">
        /// Its address, counted as the processor's program counter counts.
        /// </param>
        /// <param name="kind">
        /// What it names.
        /// </param>
        /// <param name="binding">
        /// Whether other parts of the program can use it.
        /// </param>
        /// <param name="last">
        /// The last address that can belong to it, or 0 when that is not known. An address after it is not shown
        /// as this name and a distance.
        /// </param>
        public void AddName(string name, uint address, SymbolKind kind, SymbolBinding binding, uint last = 0)
        {
            _table.AddSymbol(new SymbolEntry(
                name: name,
                address: address,
                endAddress: Math.Max(address, last),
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

        /// <summary>
        /// Adds the address where the code of a source line begins.
        /// </summary>
        /// <param name="file">
        /// The source file as the compiler wrote it down. Without a name the line is passed over.
        /// </param>
        /// <param name="line">
        /// The line, from 1.
        /// </param>
        /// <param name="address">
        /// The address.
        /// </param>
        public void AddLine(string file, int line, uint address)
        {
            if (string.IsNullOrEmpty(file) || line <= 0) return;
            if (!_paths.TryGetValue(file, out string? path))
            {
                path = FindSource(file);
                _paths.Add(file, path);
                _files.Add(new SourceFileEntry(Path.GetFileName(file), path, 0, null));
            }
            _table.AddSourceLine(path, line, address);
            HasLines = true;
        }

        /// <summary>
        /// Tells that the code of the lines before it ends at an address, so that what lies after it has no line.
        /// </summary>
        /// <param name="address">
        /// The first address after the code.
        /// </param>
        public void AddLineEnd(uint address) => _table.AddSourceLineEnd(address);

        /// <summary>
        /// Adds what a source map tells.
        /// </summary>
        /// <param name="text">
        /// The text of the map.
        /// </param>
        /// <param name="withLines">
        /// False to take the names only, when the program itself gave the lines.
        /// </param>
        /// <param name="withVariables">
        /// False for a program whose data has an address space of its own: there the address of a variable is also
        /// the address of an instruction.
        /// </param>
        public void AddSourceMap(string text, bool withLines, bool withVariables)
        {
            ArgumentNullException.ThrowIfNull(text);
            int from = 0;
            while (from < text.Length)
            {
                int end = text.IndexOf('\n', from);
                if (end < 0) end = text.Length;
                AddMapLine(text.AsSpan(from, end - from).Trim(), withLines, withVariables);
                from = end + 1;
            }
        }

        /// <summary>
        /// Makes the finished table.
        /// </summary>
        /// <param name="name">
        /// What to call it, for example "ND-100 program".
        /// </param>
        /// <returns>
        /// The names and lines, or null when there are none.
        /// </returns>
        public ProgramSymbols? Build(string name)
        {
            if (!_hasNames && !HasLines) return null;
            SymbolModule module = new SymbolModule(Module, Path.GetFileName(_programPath), _programPath, _programPath, "loaded");
            return new ProgramSymbols(name, _table.Freeze(), module, _files.ToArray());
        }

        // The compiler wrote the name as seen from the folder it was started in. The program lies in that folder, or in
        // one below it such as build/.
        private string FindSource(string file)
        {
            string? folder = _folder;
            for (int up = 0; up < 4 && !string.IsNullOrEmpty(folder); up++)
            {
                string there = Path.Combine(folder, file);
                if (File.Exists(there)) return Path.GetFullPath(there);
                folder = Path.GetDirectoryName(folder);
            }
            return file;
        }

        private void AddMapLine(ReadOnlySpan<char> text, bool withLines, bool withVariables)
        {
            if (text.IsEmpty || text[0] == '#' || text[0] == ';') return;
            int arrow = text.LastIndexOf(" -> ");
            if (arrow < 0) return;
            ReadOnlySpan<char> left = text.Slice(0, arrow);
            if (!TryReadAddress(text.Slice(arrow + 4), out uint address)) return;

            if (left.StartsWith("FUNC:"))
            {
                AddName(left.Slice(5).ToString(), address, SymbolKind.Function, SymbolBinding.Global);
                return;
            }
            if (left.StartsWith("GLOBAL:"))
            {
                // The type stands behind the name.
                left = left.Slice(7);
                int type = left.IndexOf(':');
                if (type >= 0) left = left.Slice(0, type);
                if (withVariables) AddName(left.ToString(), address, SymbolKind.GlobalVariable, SymbolBinding.Global);
                return;
            }
            // CODE looks like a source line of a file with that name: a number stands behind the colon.
            if (left.StartsWith("PARAM:") || left.StartsWith("LOCAL:") || left.StartsWith("LBRAC:") || left.StartsWith("RBRAC:") || left.StartsWith("CODE:")) return;

            int colon = left.LastIndexOf(':');
            if (!withLines || colon <= 0) return;
            if (int.TryParse(left.Slice(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int line))
            {
                AddLine(left.Slice(0, colon).ToString(), line, address);
            }
        }

        private static bool TryReadAddress(ReadOnlySpan<char> text, out uint value)
        {
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return uint.TryParse(text.Slice(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
            }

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
