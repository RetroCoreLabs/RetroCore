//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Readers.Vice
{
    /// <summary>
    /// Parses VICE-format label files and assembler-emitted
    /// <c>name = $ADDR</c> equates. The de-facto symbol format for
    /// cross-development on Commodore 8-bit targets (C64, Vic20, C128,
    /// PET, Plus/4) — emitted by ACME, Kick Assembler, cc65, 64tass,
    /// the VICE monitor itself, and most others.
    /// </summary>
    /// <remarks>
    /// <para>Two formats recognised per line:</para>
    /// <list type="bullet">
    /// <item><description><c>add_label C:$1000 .main</c> — VICE monitor's own emission. The <c>C:</c> bank prefix is accepted but ignored (we don't model banks at the symbol level). The leading <c>.</c> on the name is stripped.</description></item>
    /// <item><description><c>main = $1000</c> — assembler equate form. <c>=</c> may be surrounded by any whitespace; the address may be <c>$ABCD</c>, <c>0xABCD</c>, or a plain decimal integer.</description></item>
    /// </list>
    /// <para>Comments (<c>;</c> or <c>//</c>) and blank lines are silently
    /// skipped. Lines that don't match either pattern are skipped (a single
    /// malformed line shouldn't crash the loader).</para>
    /// <para>Every parsed entry becomes a <see cref="SymbolKind.Label"/>
    /// with <see cref="SymbolBinding.Global"/> / <see cref="SymbolVisibility.Default"/>
    /// and no source info — the format doesn't carry kind / scope / file
    /// data.</para>
    /// </remarks>
    public static class ViceLabelReader
    {
        /// <summary>Default origin tag emitted on <see cref="SymbolModule"/>s built by this reader.</summary>
        public const string Origin = "vice-labels";

        /// <summary>Parse VICE labels from <paramref name="path"/> into a frozen table.</summary>
        public static FrozenSymbolTable LoadFromFile(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            using FileStream fs = File.OpenRead(path);
            using StreamReader reader = new StreamReader(fs);
            return LoadFromReader(reader, moduleId: 1u, modulePath: path);
        }

        /// <summary>Parse VICE labels from a string into a frozen table.</summary>
        public static FrozenSymbolTable LoadFromString(string content)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            using StringReader reader = new StringReader(content);
            return LoadFromReader(reader, moduleId: 1u, modulePath: null);
        }

        /// <summary>Parse VICE labels from <paramref name="reader"/> into a frozen table.</summary>
        public static FrozenSymbolTable LoadFromReader(TextReader reader, uint moduleId, string? modulePath)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            SymbolTableBuilder builder = new SymbolTableBuilder();
            LoadInto(reader, builder, moduleId);
            return builder.Freeze();
        }

        /// <summary>
        /// Append every parsed label as a <see cref="SymbolEntry"/> on
        /// <paramref name="builder"/>. Use this overload when composing
        /// multiple readers (e.g. machine bundles both a VICE labels file
        /// and a separate map file).
        /// </summary>
        public static int LoadInto(TextReader reader, SymbolTableBuilder builder, uint moduleId)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            int parsed = 0;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (TryParseLine(line, out string name, out uint address))
                {
                    builder.AddSymbol(new SymbolEntry(
                        name: name,
                        address: address,
                        endAddress: 0u,
                        kind: SymbolKind.Label,
                        attributes: SymbolAttributes.None,
                        binding: SymbolBinding.Global,
                        visibility: SymbolVisibility.Default,
                        storage: StorageLocation.Absolute(),
                        typeString: null,
                        scopeFunctionName: null,
                        sourcePath: null,
                        line: 0,
                        moduleId: moduleId));
                    parsed++;
                }
            }
            return parsed;
        }

        /// <summary>
        /// Parse one line — returns <c>true</c> on success with the
        /// extracted name + address. Public for testing; production
        /// callers should use <see cref="LoadInto"/> which threads through
        /// the builder.
        /// </summary>
        public static bool TryParseLine(string line, out string name, out uint address)
        {
            name = string.Empty;
            address = 0;

            ReadOnlySpan<char> span = line.AsSpan().Trim();
            if (span.IsEmpty) return false;

            // Comment lines.
            if (span[0] == ';') return false;
            if (span.Length >= 2 && span[0] == '/' && span[1] == '/') return false;

            // Try `add_label <addr> .<name>` first.
            const string AddLabelPrefix = "add_label";
            if (span.Length > AddLabelPrefix.Length
                && span.StartsWith(AddLabelPrefix.AsSpan(), StringComparison.OrdinalIgnoreCase)
                && char.IsWhiteSpace(span[AddLabelPrefix.Length]))
            {
                return TryParseAddLabel(span.Slice(AddLabelPrefix.Length).TrimStart(), out name, out address);
            }

            // Otherwise try `<name> = <addr>`.
            return TryParseEqu(span, out name, out address);
        }

        /// <summary>
        /// Parse the tail of an <c>add_label</c> line: <c>[bank:]ADDR
        /// .NAME</c>. <paramref name="rest"/> is the slice after
        /// the <c>add_label</c> keyword (already trimmed).
        /// </summary>
        private static bool TryParseAddLabel(ReadOnlySpan<char> rest, out string name, out uint address)
        {
            name = string.Empty;
            address = 0;

            int sep = IndexOfWhitespace(rest);
            if (sep <= 0) return false;
            ReadOnlySpan<char> addrToken = rest.Slice(0, sep);
            ReadOnlySpan<char> nameToken = rest.Slice(sep).TrimStart();
            if (nameToken.IsEmpty) return false;

            // Trim any trailing whitespace or comment from the name token —
            // VICE writes the name as a single identifier; anything past
            // the next whitespace or `;` / `//` marker is unrelated.
            int nameEnd = nameToken.Length;
            for (int i = 0; i < nameToken.Length; i++)
            {
                char c = nameToken[i];
                if (char.IsWhiteSpace(c) || c == ';'
                    || (c == '/' && i + 1 < nameToken.Length && nameToken[i + 1] == '/'))
                {
                    nameEnd = i;
                    break;
                }
            }
            nameToken = nameToken.Slice(0, nameEnd);

            // Strip optional `C:` / `R:` / `RAM:` etc. bank prefix.
            int colon = addrToken.IndexOf(':');
            if (colon >= 0) addrToken = addrToken.Slice(colon + 1);

            if (!TryParseAddress(addrToken, out address)) return false;

            // VICE name tokens start with a `.` — strip it for the canonical name.
            if (nameToken[0] == '.') nameToken = nameToken.Slice(1);
            if (nameToken.IsEmpty || !IsValidIdentifier(nameToken)) return false;

            name = nameToken.ToString();
            return true;
        }

        /// <summary>
        /// Parse a <c>name = address</c> equate. Whitespace around the
        /// <c>=</c> is allowed.
        /// </summary>
        private static bool TryParseEqu(ReadOnlySpan<char> span, out string name, out uint address)
        {
            name = string.Empty;
            address = 0;

            int eq = span.IndexOf('=');
            if (eq <= 0 || eq >= span.Length - 1) return false;

            ReadOnlySpan<char> nameToken = span.Slice(0, eq).TrimEnd();
            ReadOnlySpan<char> addrToken = span.Slice(eq + 1).TrimStart();

            // Some assemblers add a trailing comment after the address.
            int commentAt = -1;
            for (int i = 0; i < addrToken.Length; i++)
            {
                char c = addrToken[i];
                if (c == ';' || (c == '/' && i + 1 < addrToken.Length && addrToken[i + 1] == '/'))
                {
                    commentAt = i;
                    break;
                }
            }
            if (commentAt >= 0) addrToken = addrToken.Slice(0, commentAt).TrimEnd();

            if (nameToken.IsEmpty || addrToken.IsEmpty) return false;
            if (!IsValidIdentifier(nameToken)) return false;
            if (!TryParseAddress(addrToken, out address)) return false;

            name = nameToken.ToString();
            return true;
        }

        /// <summary>Parse a numeric address token — <c>$ABCD</c>, <c>0xABCD</c>, or plain decimal.</summary>
        private static bool TryParseAddress(ReadOnlySpan<char> token, out uint address)
        {
            if (token.IsEmpty) { address = 0; return false; }
            if (token[0] == '$')
                return uint.TryParse(token.Slice(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
            if (token.Length >= 2 && token[0] == '0' && (token[1] == 'x' || token[1] == 'X'))
                return uint.TryParse(token.Slice(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
            return uint.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out address);
        }

        /// <summary>C-style identifier: letter/underscore start, alphanumeric/underscore continuation.</summary>
        private static bool IsValidIdentifier(ReadOnlySpan<char> token)
        {
            if (token.IsEmpty) return false;
            char c0 = token[0];
            if (!(char.IsLetter(c0) || c0 == '_')) return false;
            for (int i = 1; i < token.Length; i++)
            {
                char c = token[i];
                if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
            }
            return true;
        }

        /// <summary>Find the first whitespace index in <paramref name="span"/>, or <c>-1</c> if none.</summary>
        private static int IndexOfWhitespace(ReadOnlySpan<char> span)
        {
            for (int i = 0; i < span.Length; i++)
            {
                if (char.IsWhiteSpace(span[i])) return i;
            }
            return -1;
        }
    }
}
