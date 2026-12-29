//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Readers.SourceMap;

namespace RetroCore.Machines.ND500.ProgramFiles
{
    /// <summary>
    /// Reads the names and source lines of an ND-500 program from its domain file.
    /// </summary>
    /// <remarks>
    /// <para>The names are in the domain file: the linker leaves its table of names there, as the link information.
    /// One entry of that table (ND-860289-2, ND Linker User Guide and Reference Manual, appendix G), most significant
    /// byte first:</para>
    ///  - bytes 0 to 3: the linker's own address of the next entry; its low 27 bits are the place in the file. 0 ends the table.
    ///  - byte 4: the length of the name.
    ///  - byte 5: how a reference is worked out.
    ///  - byte 6: the language of the module.
    ///  - byte 7: bit 0 a name that nothing defines, bit 2 a name of data.
    ///  - bytes 8 to 11: the address.
    ///  - bytes 12 to 17: the size of a common block, and two unused bytes.
    ///  - from byte 18: the name.
    /// <para>The link must be followed: older linkers fill an entry up to a whole word. Read so on 2026-12-29, the
    /// table came to its end in every one of 647 domain files that have one.</para>
    /// <para>Source lines are in a source map beside the program, which the linker <c>ndlink -m</c> writes.</para>
    /// </remarks>
    public static class Nd500DomainSymbols
    {
        private const int HeaderBytes = 4096;
        private const int LinkInformationField = 0xD0; // octal 320: where it begins; octal 324: how many bytes
        private const uint PlaceInFile = 0x07FFFFFF;
        private const int NameOffset = 18;
        private const byte Undefined = 0x01;
        private const byte OfData = 0x04;

        /// <summary>
        /// Reads the names and source lines.
        /// </summary>
        /// <param name="domainPath">
        /// The domain file. The source map is the file with the same name and the ending <c>.map</c> or
        /// <c>.srcmap</c> beside it.
        /// </param>
        /// <returns>
        /// The names and lines, or null when there are none.
        /// </returns>
        public static ProgramSymbols? Read(string domainPath)
        {
            ProgramSymbolBuilder symbols = new ProgramSymbolBuilder(domainPath);
            using (FileStream file = new FileStream(domainPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                AddLinkInformation(symbols, file);
            }

            string map = Path.ChangeExtension(domainPath, ".map");
            if (!File.Exists(map)) map = Path.ChangeExtension(domainPath, ".srcmap");
            // Program and data have an address space each, so a variable has no place among the names of the code.
            if (File.Exists(map)) symbols.AddSourceMap(File.ReadAllText(map), withLines: true, withVariables: false);
            return symbols.Build("ND-500 program");
        }

        private static void AddLinkInformation(ProgramSymbolBuilder symbols, FileStream file)
        {
            byte[] header = new byte[HeaderBytes];
            if (file.ReadAtLeast(header, HeaderBytes, throwOnEndOfStream: false) < HeaderBytes) return;
            uint begin = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(LinkInformationField));
            uint size = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(LinkInformationField + 4));
            if (size == 0 || (long)begin + size > file.Length) return;

            byte[] table = new byte[size];
            file.Seek(begin, SeekOrigin.Begin);
            file.ReadExactly(table);

            int at = 0;
            while (at + NameOffset <= table.Length)
            {
                ReadOnlySpan<byte> entry = table.AsSpan(at);
                uint link = BinaryPrimitives.ReadUInt32BigEndian(entry);
                if (link == 0) return;
                long next = (long)(link & PlaceInFile) - begin;
                // Not a link to a later entry: the file is damaged from here on.
                if (next < at + NameOffset || next > table.Length) return;

                int length = Math.Min(entry[4], (int)next - at - NameOffset);
                if ((entry[7] & (Undefined | OfData)) == 0)
                {
                    string name = NameOf(entry.Slice(NameOffset, length));
                    if (name.Length > 0) symbols.AddName(name, BinaryPrimitives.ReadUInt32BigEndian(entry.Slice(8)), SymbolKind.Function, SymbolBinding.Global);
                }
                at = (int)next;
            }
        }

        // A name ends at the first byte that is no printing character: a linker has left other bytes in a name.
        private static string NameOf(ReadOnlySpan<byte> bytes)
        {
            int length = 0;
            while (length < bytes.Length && bytes[length] > 0x20 && bytes[length] < 0x7F) length++;
            return Encoding.ASCII.GetString(bytes.Slice(0, length));
        }
    }
}
