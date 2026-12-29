//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System.Globalization;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Readers.SourceMap;

namespace RetroCore.Machines.ND100.ProgramFiles
{
    /// <summary>
    /// Reads the names and source lines of an ND-100 program.
    /// </summary>
    /// <remarks>
    /// They come from the symbol table of the a.out file, and from the file <c>.srcmap</c> that the linker
    /// <c>nd100-ld -m</c> writes beside it. The linker takes the source lines out of the program and puts them
    /// in that file, so a linked program has them only there; an object file has them inside.
    /// </remarks>
    public static class NdProgramSymbols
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
        public static ProgramSymbols? Read(NdAoutFile? aout, string? sourceMap, string programPath)
        {
            ProgramSymbolBuilder symbols = new ProgramSymbolBuilder(programPath);
            if (aout != null) AddProgram(symbols, aout);
            // The names in the map are those of the program, without the C compiler's leading "_".
            if (sourceMap != null) symbols.AddSourceMap(sourceMap, withLines: !symbols.HasLines, withVariables: aout == null || !aout.IsSplit);
            return symbols.Build("ND-100 program");
        }

        private static void AddProgram(ProgramSymbolBuilder symbols, NdAoutFile aout)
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
                        symbols.AddLine(file, LineOf(symbol), symbol.Value);
                        break;
                    default:
                        AddLinkerSymbol(symbols, symbol, aout.IsSplit);
                        break;
                }
            }
        }

        private static void AddLinkerSymbol(ProgramSymbolBuilder symbols, NdAoutSymbol symbol, bool split)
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
            symbols.AddName(symbol.Name, symbol.Value, kind, external ? SymbolBinding.Global : SymbolBinding.Local);
        }

        // The type word has room for eight bits of the line number; the name is the whole number.
        private static int LineOf(NdAoutSymbol symbol)
        {
            return int.TryParse(symbol.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int line) ? line : symbol.Description;
        }
    }
}
