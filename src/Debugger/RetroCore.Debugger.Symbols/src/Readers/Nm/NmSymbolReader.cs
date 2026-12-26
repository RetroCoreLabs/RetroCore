//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Readers.Nm
{
    /// <summary>
    /// Reader for the classic BSD <c>nm(1)</c> output format — the most
    /// portable way to ship kernel / .COM / a.out symbols as plain text.
    /// Each line:
    ///
    /// <code>
    /// AAAAAAAA T _function_name
    /// </code>
    ///
    /// where the address is 8 hex digits (zero-padded, no <c>0x</c>),
    /// the type is a single character per <c>nm(1)</c>'s conventions
    /// (uppercase = global, lowercase = local), and the symbol name is
    /// the rest of the line.
    /// </summary>
    /// <remarks>
    /// <para><b>Type-char mapping</b> (BSD <c>nm(1)</c> convention):</para>
    /// <list type="bullet">
    ///   <item><description><c>T</c>/<c>t</c> — text (code): <see cref="SymbolKind.Function"/></description></item>
    ///   <item><description><c>D</c>/<c>d</c> — initialised data: <see cref="SymbolKind.GlobalVariable"/></description></item>
    ///   <item><description><c>B</c>/<c>b</c> — uninitialised (BSS) data: <see cref="SymbolKind.GlobalVariable"/></description></item>
    ///   <item><description><c>A</c>/<c>a</c> — absolute (equates, base addresses): <see cref="SymbolKind.Constant"/></description></item>
    ///   <item><description><c>R</c>/<c>r</c> — read-only data: <see cref="SymbolKind.GlobalVariable"/></description></item>
    ///   <item><description><c>U</c> — undefined external: skipped (no address)</description></item>
    ///   <item><description><c>L</c>/<c>l</c>/anything else — <see cref="SymbolKind.Label"/></description></item>
    /// </list>
    ///
    /// <para><b>Binding</b>: uppercase → <see cref="SymbolBinding.Global"/>,
    /// lowercase → <see cref="SymbolBinding.Local"/>.</para>
    ///
    /// <para><b>Edge cases the parser handles</b>:</para>
    /// <list type="bullet">
    ///   <item><description>Empty-name lines (single tab as the name field — BSD <c>nm</c> emits these as file-boundary markers).</description></item>
    ///   <item><description>Duplicate addresses (e.g. <c>00004000 T _start</c> + <c>00004000 t locore.o</c> at the same PC — both stored as separate entries; lookups return the first match).</description></item>
    ///   <item><description>Skipped comment lines starting with <c>#</c> (some tools prepend a banner).</description></item>
    ///   <item><description>Non-ASCII garbage names from stripped binaries — kept verbatim; consumers can filter.</description></item>
    /// </list>
    ///
    /// <para><b>Validated formats</b>: SunOS 2.0 / 3.2 / 4.x kernel
    /// (<c>vmunix</c>) symbol dumps, BSD a.out <c>nm</c> output for any
    /// machine. Sample data in <c>~/repos/emulator-sun-2/sunos/ksym*.txt</c>.</para>
    /// </remarks>
    public static class NmSymbolReader
    {
        /// <summary>
        /// Parse an <c>nm</c>-format text stream and return a
        /// <see cref="NmSymbolProvider"/> wrapping the symbols. Calls
        /// <see cref="LoadFromString"/> after reading.
        /// </summary>
        /// <param name="path">Absolute or working-directory-relative path. Returns <see cref="NmSymbolProvider.Empty"/> when the file doesn't exist.</param>
        /// <param name="moduleName">Optional human-readable module name surfaced in DAP <c>modules</c>. Defaults to the file-name without extension.</param>
        /// <param name="baseAddress">Optional offset added to every parsed address. Use when the binary is relocated at load time.</param>
        public static NmSymbolProvider FromFile(string path, string? moduleName = null, uint baseAddress = 0)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return NmSymbolProvider.Empty;
            string text = File.ReadAllText(path);
            return LoadFromString(text, moduleName ?? Path.GetFileNameWithoutExtension(path), path, baseAddress);
        }

        /// <summary>
        /// Parse an <c>nm</c>-format string content and return a populated
        /// <see cref="NmSymbolProvider"/>.
        /// </summary>
        /// <param name="content">The nm output text. Lines are delimited by <c>\n</c> or <c>\r\n</c>.</param>
        /// <param name="moduleName">Human-readable module name for the DAP <c>modules</c> response.</param>
        /// <param name="sourcePath">Optional path the module came from. Surfaces in <see cref="SymbolModule.Path"/>.</param>
        /// <param name="baseAddress">Optional offset added to every parsed address.</param>
        public static NmSymbolProvider LoadFromString(string content, string moduleName, string? sourcePath = null, uint baseAddress = 0)
        {
            if (string.IsNullOrEmpty(content)) return NmSymbolProvider.Empty;

            SymbolTableBuilder builder = new SymbolTableBuilder();
            const uint moduleId = 1u;

            int pos = 0;
            int len = content.Length;
            while (pos < len)
            {
                int eol = content.IndexOf('\n', pos);
                if (eol < 0) eol = len;
                int lineEnd = eol;
                if (lineEnd > pos && content[lineEnd - 1] == '\r') lineEnd--;

                ReadOnlySpan<char> line = content.AsSpan(pos, lineEnd - pos);
                ParseLine(line, builder, moduleId, baseAddress);

                pos = eol + 1;
            }

            FrozenSymbolTable table = builder.Freeze();
            SymbolModule[] modules = table.HasSymbols
                ? new[]
                {
                    new SymbolModule(
                        id: moduleId,
                        name: moduleName,
                        path: sourcePath,
                        symbolFilePath: sourcePath,
                        symbolStatus: "loaded"),
                }
                : Array.Empty<SymbolModule>();

            return new NmSymbolProvider(table, modules);
        }

        /// <summary>Parse a single <c>nm</c> line; silently skips comments / blanks / unparseable rows.</summary>
        private static void ParseLine(ReadOnlySpan<char> line, SymbolTableBuilder builder, uint moduleId, uint baseAddress)
        {
            // Trim trailing whitespace ourselves — we want to preserve a tab-only
            // name field (BSD nm uses it as a file-boundary marker).
            // Don't trim leading: BSD nm always produces 8-hex-digit addresses
            // starting at column 0.
            if (line.Length == 0) return;
            if (line[0] == '#') return; // comment

            // Field 1 — exactly 8 hex digits
            if (line.Length < 11) return; // 8 hex + space + 1 type minimum
            uint addr = 0;
            for (int i = 0; i < 8; i++)
            {
                int d = HexDigit(line[i]);
                if (d < 0) return; // malformed — skip
                addr = (addr << 4) | (uint)d;
            }
            if (line[8] != ' ') return;

            // Field 2 — single type char
            char type = line[9];
            if (type == 'U' || type == 'u') return; // undefined — skip (no real address)

            if (line.Length < 11 || line[10] != ' ') return;

            // Field 3 — name (everything else, verbatim — may include tabs)
            ReadOnlySpan<char> nameSpan = line.Slice(11);
            // Some tools double-space; collapse the leading repeat (the FIRST
            // char after the second space is the start of the name).
            while (nameSpan.Length > 0 && nameSpan[0] == ' ') nameSpan = nameSpan.Slice(1);
            string name = nameSpan.IsEmpty ? string.Empty : new string(nameSpan);
            if (string.IsNullOrEmpty(name)) return; // BSD file-boundary marker — skip

            (SymbolKind kind, SymbolBinding binding) = MapType(type);
            // BSD compilers emit a "compilation unit marker" symbol at the
            // first byte of each .o file's text segment (`locore.o`,
            // `init_main.o`, etc) — same type char as a static function
            // (lowercase `t`), but it's not actually a callable entry. Demote
            // these to Label so DAP frame-name tie-break prefers the real
            // function at the same address.
            if (kind == SymbolKind.Function && IsCompilationUnitMarker(name))
            {
                kind = SymbolKind.Label;
            }
            uint absoluteAddr = unchecked(addr + baseAddress);

            SymbolEntry entry = new SymbolEntry(
                name: name,
                address: absoluteAddr,
                endAddress: absoluteAddr,
                kind: kind,
                attributes: SymbolAttributes.None,
                binding: binding,
                visibility: SymbolVisibility.Default,
                storage: StorageLocation.None,
                typeString: null,
                scopeFunctionName: null,
                sourcePath: null,
                line: 0,
                moduleId: moduleId);
            builder.AddSymbol(entry);
        }

        /// <summary>
        /// True when <paramref name="name"/> looks like a BSD compilation-
        /// unit marker (a source-file label the linker emits at the start of
        /// each .o file's text — e.g. <c>locore.o</c>, <c>init_main.o</c>,
        /// <c>conf.c</c>). These share an address with the file's first real
        /// function and confuse the nearest-preceding lookup if left as
        /// Function-kind symbols.
        /// </summary>
        private static bool IsCompilationUnitMarker(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.EndsWith(".o", System.StringComparison.Ordinal)
                || name.EndsWith(".s", System.StringComparison.Ordinal)
                || name.EndsWith(".S", System.StringComparison.Ordinal)
                || name.EndsWith(".c", System.StringComparison.Ordinal);
        }

        /// <summary>Map a BSD <c>nm</c> type-char to a (<see cref="SymbolKind"/>, <see cref="SymbolBinding"/>) pair.</summary>
        private static (SymbolKind kind, SymbolBinding binding) MapType(char type)
        {
            SymbolBinding binding = char.IsUpper(type) ? SymbolBinding.Global : SymbolBinding.Local;
            char lower = char.ToLowerInvariant(type);
            SymbolKind kind = lower switch
            {
                't' => SymbolKind.Function,
                'd' => SymbolKind.GlobalVariable,
                'b' => SymbolKind.GlobalVariable, // BSS — uninitialised but still a global/static variable
                'r' => SymbolKind.GlobalVariable, // read-only data
                'a' => SymbolKind.Constant,        // absolute equate
                _ => SymbolKind.Label,
            };
            return (kind, binding);
        }

        private static int HexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }
    }
}
