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
using RetroCore.Debugger.Symbols.Readers.SourceMap;

namespace RetroCore.Debugger.Symbols.Readers.Cc65
{
    /// <summary>
    /// Reads the debug file that ld65, the linker of the cc65 tools, writes with <c>--dbgfile</c>: the names and the
    /// source lines of an assembler or C program for a 6502 processor.
    /// </summary>
    /// <remarks>
    /// The file is text. Each line is a kind of record, a tab, and fields such as <c>id=0,name="game.s"</c>. Used here:
    ///  - <c>file</c>, a source file.
    ///  - <c>seg</c>, a segment and its address; <c>span</c>, a piece of a segment.
    ///  - <c>line</c>, a source line and the spans that hold its code. Type 1 is a line of C, type 2 a line inside a macro.
    ///  - <c>sym</c>, a name; <c>csym</c>, the name as it stands in the C source; <c>scope</c>, which tells a C function.
    /// Several lines can name one address. The C line wins over the assembler code the C compiler made of it, and
    /// the line that uses a macro wins over the line inside the macro.
    /// The programs must be made with <c>-g</c>, or the file has no lines. Lines of the cc65 library are left out:
    /// nobody has its source beside the program, and a step by line then passes over a library routine.
    /// </remarks>
    public static class Cc65DebugFile
    {
        /// <summary>
        /// The ending of the debug file's name.
        /// </summary>
        public const string Ending = ".dbg";

        /// <summary>
        /// The <see cref="ISymbolProvider.Name"/> of what is read here.
        /// </summary>
        public const string ProviderName = "cc65 program";

        private const int CLine = 1;
        private const int MacroLine = 2;

        /// <summary>
        /// Reads the debug file that lies beside a program: <c>game.dbg</c> for <c>game.prg</c>.
        /// </summary>
        /// <param name="programPath">
        /// The program.
        /// </param>
        /// <returns>
        /// The names and lines, or null when there is no debug file from ld65.
        /// </returns>
        /// <exception cref="IOException">
        /// The debug file is there and cannot be read.
        /// </exception>
        public static ProgramSymbols? ReadBeside(string programPath)
        {
            ArgumentNullException.ThrowIfNull(programPath);
            string path = Path.ChangeExtension(programPath, Ending);
            return File.Exists(path) ? Read(File.ReadAllText(path), programPath) : null;
        }

        /// <summary>
        /// Reads the text of a debug file.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="programPath">
        /// The program it belongs to. Source files are looked for in its folder and the folders above.
        /// </param>
        /// <returns>
        /// The names and lines, or null when the text is not a debug file from ld65, or names nothing.
        /// </returns>
        public static ProgramSymbols? Read(string text, string programPath)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(programPath);

            // Other programs write files that end in .dbg too.
            if (!text.StartsWith("version\t", StringComparison.Ordinal)) return null;

            Dictionary<int, string> files = new Dictionary<int, string>();
            Dictionary<int, Segment> segments = new Dictionary<int, Segment>();
            Dictionary<int, CodeSpan> spans = new Dictionary<int, CodeSpan>();
            Dictionary<int, string> cNames = new Dictionary<int, string>();
            Dictionary<int, int> scopeModules = new Dictionary<int, int>();
            HashSet<int> functions = new HashSet<int>();
            HashSet<int> cScopes = new HashSet<int>();
            HashSet<int> libraryModules = new HashSet<int>();
            Dictionary<int, string> fileModules = new Dictionary<int, string>();
            List<Line> lines = new List<Line>();
            List<Symbol> symbols = new List<Symbol>();

            int from = 0;
            while (from < text.Length)
            {
                int end = text.IndexOf('\n', from);
                if (end < 0) end = text.Length;
                Record record = new Record(text.AsSpan(from, end - from).TrimEnd('\r'));
                from = end + 1;
                int id = record.Number("id");
                if (id < 0) continue;

                switch (record.Kind)
                {
                    case "file":
                        files[id] = record.Text("name");
                        fileModules[id] = record.Text("mod");
                        break;
                    case "mod":
                        if (record.Number("lib") >= 0) libraryModules.Add(id);
                        break;
                    case "seg":
                        segments[id] = new Segment((uint)record.Number("start"), (uint)record.Number("size"));
                        break;
                    case "span":
                        spans[id] = new CodeSpan(record.Number("seg"), (uint)record.Number("start"), (uint)record.Number("size"));
                        break;
                    case "line":
                        string pieces = record.Text("span");
                        if (pieces.Length > 0) lines.Add(new Line(record.Number("file"), record.Number("line"), Math.Max(0, record.Number("type")), pieces));
                        break;
                    case "scope":
                        scopeModules[id] = record.Number("mod");
                        if (record.Number("sym") >= 0) functions.Add(record.Number("sym"));
                        break;
                    case "csym":
                        if (record.Number("sym") >= 0) cNames[record.Number("sym")] = record.Text("name");
                        cScopes.Add(record.Number("scope"));
                        break;
                    case "sym":
                        symbols.Add(new Symbol(id, record.Text("name"), record.Text("type"), record.Text("addrsize"),
                            record.Number("val"), record.Number("seg"), record.Number("scope")));
                        break;
                }
            }

            ProgramSymbolBuilder builder = new ProgramSymbolBuilder(programPath);
            RemoveLibraryFiles(files, fileModules, libraryModules);
            AddLines(builder, lines, spans, segments, files);
            AddNames(builder, symbols, segments, cNames, functions, ModulesInC(cScopes, scopeModules), scopeModules);
            return builder.Build(ProviderName);
        }

        private static HashSet<int> ModulesInC(HashSet<int> cScopes, Dictionary<int, int> scopeModules)
        {
            HashSet<int> modules = new HashSet<int>();
            Dictionary<int, int>.Enumerator e = scopeModules.GetEnumerator();
            while (e.MoveNext())
            {
                if (cScopes.Contains(e.Current.Key)) modules.Add(e.Current.Value);
            }
            return modules;
        }

        // A file belongs to the library when each module that uses it does. The list looks like "3+4".
        private static void RemoveLibraryFiles(Dictionary<int, string> files, Dictionary<int, string> fileModules, HashSet<int> libraryModules)
        {
            Dictionary<int, string>.Enumerator e = fileModules.GetEnumerator();
            while (e.MoveNext())
            {
                bool own = false;
                ReadOnlySpan<char> list = e.Current.Value;
                while (!list.IsEmpty)
                {
                    int plus = list.IndexOf('+');
                    ReadOnlySpan<char> one = plus < 0 ? list : list.Slice(0, plus);
                    list = plus < 0 ? default : list.Slice(plus + 1);
                    own |= !int.TryParse(one, NumberStyles.None, CultureInfo.InvariantCulture, out int module) || !libraryModules.Contains(module);
                }
                if (!own) files.Remove(e.Current.Key);
            }
        }

        private static void AddLines(ProgramSymbolBuilder builder, List<Line> lines, Dictionary<int, CodeSpan> spans,
            Dictionary<int, Segment> segments, Dictionary<int, string> files)
        {
            List<Piece> pieces = new List<Piece>();
            for (int i = 0; i < lines.Count; i++)
            {
                Line line = lines[i];
                if (line.Number <= 0 || !files.ContainsKey(line.File)) continue;
                ReadOnlySpan<char> list = line.Spans;
                while (!list.IsEmpty)
                {
                    int plus = list.IndexOf('+');
                    ReadOnlySpan<char> one = plus < 0 ? list : list.Slice(0, plus);
                    list = plus < 0 ? default : list.Slice(plus + 1);
                    if (!int.TryParse(one, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || !spans.TryGetValue(id, out CodeSpan span)) continue;
                    if (span.Size == 0 || !segments.TryGetValue(span.Segment, out Segment segment)) continue;
                    uint start = segment.Start + span.Start;
                    pieces.Add(new Piece(start, start + span.Size, Rank(line.Type), i));
                }
            }

            // By address, the line that counts most first; of equals the one the assembler named first.
            pieces.Sort((a, b) =>
            {
                int c = a.Start.CompareTo(b.Start);
                if (c == 0) c = b.Rank.CompareTo(a.Rank);
                return c != 0 ? c : a.Line.CompareTo(b.Line);
            });

            // How far the code of the lines of each rank reaches.
            Span<uint> covered = stackalloc uint[3];
            uint end = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                Piece piece = pieces[i];
                if (i > 0 && pieces[i - 1].Start == piece.Start) continue;

                // Inside the code of a C line the assembler code of the compiler is no line of its own, and inside the
                // code of a line that uses a macro the lines of the macro are not.
                bool inside = false;
                for (int rank = piece.Rank + 1; rank < covered.Length; rank++) inside |= piece.Start < covered[rank];
                if (inside) continue;
                if (i > 0 && piece.Start > end) builder.AddLineEnd(end);
                builder.AddLine(files[lines[piece.Line].File], lines[piece.Line].Number, piece.Start);
                covered[piece.Rank] = Math.Max(covered[piece.Rank], piece.End);
                end = Math.Max(end, piece.End);
            }
            if (pieces.Count > 0) builder.AddLineEnd(end);
        }

        private static int Rank(int type) => type == CLine ? 2 : type == MacroLine ? 0 : 1;

        private static void AddNames(ProgramSymbolBuilder builder, List<Symbol> symbols, Dictionary<int, Segment> segments,
            Dictionary<int, string> cNames, HashSet<int> functions, HashSet<int> cModules, Dictionary<int, int> scopeModules)
        {
            // The table expects names of one address beside each other.
            symbols.Sort((a, b) =>
            {
                int c = a.Value.CompareTo(b.Value);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            for (int i = 0; i < symbols.Count; i++)
            {
                Symbol symbol = symbols[i];
                if (symbol.Value < 0) continue; // An import: the module that has the name gives the address.
                uint address = (uint)symbol.Value;

                if (segments.TryGetValue(symbol.Segment, out Segment segment))
                {
                    bool inC = cNames.TryGetValue(symbol.Id, out string? cName);
                    string name = inC ? cName! : symbol.Name;

                    // "@loop" has a meaning only beside its label. L0004 is a jump the C compiler made.
                    if (name.StartsWith('@')) continue;
                    if (!inC && scopeModules.TryGetValue(symbol.Scope, out int module) && cModules.Contains(module))
                    {
                        if (IsCompilerLabel(name)) continue;

                        // The compiler puts an underscore before a name; a variable has only this entry.
                        inC = name.Length > 1 && name[0] == '_';
                        if (inC) name = name.Substring(1);
                    }

                    SymbolKind kind = functions.Contains(symbol.Id) && inC ? SymbolKind.Function : inC ? SymbolKind.GlobalVariable : SymbolKind.Label;
                    uint last = segment.Size == 0 ? address : segment.Start + segment.Size - 1;
                    builder.AddName(name, address, kind, SymbolBinding.Global, Math.Max(address, last));
                }
                else if (symbol.Type == "equ" && symbol.AddressSize == "absolute" && address > 0xFF)
                {
                    // VIC_BORDER = $D020. A small number is as often a count as an address, so it is left out.
                    builder.AddName(symbol.Name, address, SymbolKind.Constant, SymbolBinding.Global);
                }
            }
        }

        private static bool IsCompilerLabel(string name)
        {
            if (name.Length != 5 || name[0] != 'L') return false;
            for (int i = 1; i < name.Length; i++)
            {
                if (!char.IsAsciiHexDigitUpper(name[i])) return false;
            }
            return true;
        }

        private readonly record struct Segment(uint Start, uint Size);

        private readonly record struct CodeSpan(int Segment, uint Start, uint Size);

        private readonly record struct Line(int File, int Number, int Type, string Spans);

        private readonly record struct Piece(uint Start, uint End, int Rank, int Line);

        private readonly record struct Symbol(int Id, string Name, string Type, string AddressSize, int Value, int Segment, int Scope);

        // One line of the file. Fields are looked for each time: a record has ten at most.
        private readonly ref struct Record
        {
            private readonly ReadOnlySpan<char> _fields;

            internal Record(ReadOnlySpan<char> line)
            {
                int tab = line.IndexOf('\t');
                Kind = tab < 0 ? string.Empty : line.Slice(0, tab).ToString();
                _fields = tab < 0 ? default : line.Slice(tab + 1);
            }

            internal string Kind { get; }

            // The value without its quotation marks, or nothing.
            internal string Text(string name) => Find(name).Trim('"').ToString();

            // A decimal number, or a hexadecimal one after 0x; -1 when the field is not there or is a list.
            internal int Number(string name)
            {
                ReadOnlySpan<char> value = Find(name);
                if (value.StartsWith("0x")) return int.TryParse(value.Slice(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int hex) ? hex : -1;
                return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : -1;
            }

            private ReadOnlySpan<char> Find(string name)
            {
                ReadOnlySpan<char> rest = _fields;
                while (!rest.IsEmpty)
                {
                    // A comma inside quotation marks belongs to a file name.
                    bool quoted = false;
                    int end = 0;
                    while (end < rest.Length && (quoted || rest[end] != ','))
                    {
                        if (rest[end] == '"') quoted = !quoted;
                        end++;
                    }
                    ReadOnlySpan<char> field = rest.Slice(0, end);
                    if (field.Length > name.Length && field[name.Length] == '=' && field.StartsWith(name)) return field.Slice(name.Length + 1);
                    rest = end < rest.Length ? rest.Slice(end + 1) : default;
                }
                return default;
            }
        }
    }
}
