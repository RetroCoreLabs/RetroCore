//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   System V ABI, generic ELF specification (gABI): chapter 4 "Object Files" (ELF header,
//   section header, symbol table) and chapter 5 "Program Loading" (program header).
//   ELF32: https://refspecs.linuxfoundation.org/elf/elf.pdf
//   ELF64: https://www.sco.com/developers/gabi/latest/contents.html
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RetroCore.Common.Format
{
    /// <summary>
    /// ELF reader for PROM images and test programs. Returns the entry point, every
    /// <c>PT_LOAD</c> segment and the symbol table, so the caller can place the bytes at
    /// their load addresses and look up symbols such as <c>tohost</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What it reads:
    ///  - ELFCLASS32 and ELFCLASS64.
    ///  - Big-endian and little-endian (the <c>e_ident[EI_DATA]</c> byte picks at parse time).
    ///  - Only <c>PT_LOAD</c> (type 1) segments; PT_NULL, PT_DYNAMIC, PT_INTERP and the rest are skipped.
    ///  - The <c>SHT_SYMTAB</c> symbol table, if the file has one; a stripped file gives no symbols.
    ///  - Segments are returned in declaration order. The caller decides what to do with overlaps.
    /// </para>
    /// <para>
    /// Every offset and size is checked against the file before it is used: a truncated or
    /// damaged file throws <see cref="FormatException"/>, it never reads past the end.
    /// </para>
    /// </remarks>
    public static class ElfReader
    {
        private const int ElfClass32 = 1, ElfClass64 = 2;
        private const uint PtLoad = 1;
        private const uint ShtSymtab = 2;
        private const int ShnLoreserve = 0xFF00;

        /// <summary>
        /// One loadable ELF segment.
        /// </summary>
        /// <remarks>
        /// <see cref="Bytes"/> holds the segment's file content (length = <c>p_filesz</c>);
        /// <see cref="MemorySize"/> is <c>p_memsz</c>, which may be larger. The gap from
        /// <c>filesz</c> to <c>memsz</c> is the BSS the caller must zero-fill at the load address.
        /// </remarks>
        public readonly struct LoadSegment
        {
            /// <summary>
            /// Physical load address (<c>p_paddr</c>).
            /// </summary>
            public readonly ulong PhysicalAddress;

            /// <summary>
            /// Virtual address (<c>p_vaddr</c>). Almost always equal to <see cref="PhysicalAddress"/> for PROM images.
            /// </summary>
            public readonly ulong VirtualAddress;

            /// <summary>
            /// Raw bytes from the file (length = <c>p_filesz</c>).
            /// </summary>
            public readonly byte[] Bytes;

            /// <summary>
            /// <c>p_memsz</c>: the segment occupies this many bytes in memory; bytes beyond <c>Bytes.Length</c> are BSS (caller zero-fills).
            /// </summary>
            public readonly ulong MemorySize;

            /// <summary>
            /// Constructs a load segment.
            /// </summary>
            /// <param name="paddr">
            /// Physical load address.
            /// </param>
            /// <param name="vaddr">
            /// Virtual address.
            /// </param>
            /// <param name="bytes">
            /// The file content of the segment.
            /// </param>
            /// <param name="memsz">
            /// Size of the segment in memory.
            /// </param>
            public LoadSegment(ulong paddr, ulong vaddr, byte[] bytes, ulong memsz)
            {
                PhysicalAddress = paddr;
                VirtualAddress = vaddr;
                Bytes = bytes;
                MemorySize = memsz;
            }
        }

        /// <summary>
        /// One entry of the ELF symbol table.
        /// </summary>
        public readonly struct Symbol
        {
            /// <summary>
            /// The symbol's name; empty for unnamed entries such as section symbols.
            /// </summary>
            public readonly string Name;

            /// <summary>
            /// <c>st_value</c>: for a symbol in an executable, its address.
            /// </summary>
            public readonly ulong Value;

            /// <summary>
            /// <c>st_size</c>: the size of the object, 0 when unknown.
            /// </summary>
            public readonly ulong Size;

            /// <summary>
            /// <c>ELF_ST_TYPE(st_info)</c>: 0 NOTYPE, 1 OBJECT, 2 FUNC, 3 SECTION, 4 FILE.
            /// </summary>
            public readonly byte Type;

            /// <summary>
            /// <c>ELF_ST_BIND(st_info)</c>: 0 LOCAL, 1 GLOBAL, 2 WEAK.
            /// </summary>
            public readonly byte Binding;

            /// <summary>
            /// <c>st_shndx</c>: the section the symbol is defined in; 0 means undefined.
            /// </summary>
            public readonly ushort SectionIndex;

            /// <summary>
            /// Constructs a symbol.
            /// </summary>
            /// <param name="name">
            /// The symbol's name.
            /// </param>
            /// <param name="value">
            /// <c>st_value</c>.
            /// </param>
            /// <param name="size">
            /// <c>st_size</c>.
            /// </param>
            /// <param name="info">
            /// <c>st_info</c>: binding in the high nibble, type in the low nibble.
            /// </param>
            /// <param name="sectionIndex">
            /// <c>st_shndx</c>.
            /// </param>
            public Symbol(string name, ulong value, ulong size, byte info, ushort sectionIndex)
            {
                Name = name;
                Value = value;
                Size = size;
                Type = (byte)(info & 0xF);
                Binding = (byte)(info >> 4);
                SectionIndex = sectionIndex;
            }
        }

        /// <summary>
        /// Parsed ELF metadata.
        /// </summary>
        public readonly struct ElfInfo
        {
            /// <summary>
            /// True for ELFCLASS32, false for ELFCLASS64.
            /// </summary>
            public readonly bool Is32Bit;

            /// <summary>
            /// True when the file is encoded big-endian (ELFDATA2MSB).
            /// </summary>
            public readonly bool IsBigEndian;

            /// <summary>
            /// <c>e_type</c>, typically 2 (EXEC).
            /// </summary>
            public readonly ushort Type;

            /// <summary>
            /// <c>e_machine</c>: 2 SPARC, 3 x86, 8 MIPS, 243 RISC-V, and so on.
            /// </summary>
            public readonly ushort Machine;

            /// <summary>
            /// <c>e_entry</c>, the program's entry-point virtual address.
            /// </summary>
            public readonly ulong EntryPoint;

            /// <summary>
            /// The PT_LOAD segments in declaration order.
            /// </summary>
            public readonly IReadOnlyList<LoadSegment> LoadSegments;

            /// <summary>
            /// The symbol table in file order, without the null entry 0; empty for a stripped file.
            /// </summary>
            public readonly IReadOnlyList<Symbol> Symbols;

            /// <summary>
            /// Constructs the parsed metadata.
            /// </summary>
            /// <param name="is32Bit">
            /// True for ELFCLASS32.
            /// </param>
            /// <param name="isBigEndian">
            /// True for ELFDATA2MSB.
            /// </param>
            /// <param name="type">
            /// <c>e_type</c>.
            /// </param>
            /// <param name="machine">
            /// <c>e_machine</c>.
            /// </param>
            /// <param name="entry">
            /// <c>e_entry</c>.
            /// </param>
            /// <param name="segs">
            /// The PT_LOAD segments.
            /// </param>
            /// <param name="symbols">
            /// The symbol table.
            /// </param>
            public ElfInfo(bool is32Bit, bool isBigEndian, ushort type, ushort machine, ulong entry,
                IReadOnlyList<LoadSegment> segs, IReadOnlyList<Symbol> symbols)
            {
                Is32Bit = is32Bit;
                IsBigEndian = isBigEndian;
                Type = type;
                Machine = machine;
                EntryPoint = entry;
                LoadSegments = segs;
                Symbols = symbols;
            }

            /// <summary>
            /// Finds the first symbol called <paramref name="name"/>.
            /// </summary>
            /// <param name="name">
            /// The exact symbol name, for example <c>tohost</c>.
            /// </param>
            /// <param name="symbol">
            /// The symbol when found.
            /// </param>
            /// <returns>
            /// True when the symbol table holds <paramref name="name"/>.
            /// </returns>
            public bool TryGetSymbol(string name, out Symbol symbol)
            {
                for (int i = 0; i < Symbols.Count; i++)
                {
                    if (string.Equals(Symbols[i].Name, name, StringComparison.Ordinal))
                    {
                        symbol = Symbols[i];
                        return true;
                    }
                }
                symbol = default;
                return false;
            }
        }

        /// <summary>
        /// Parses the ELF image and returns its load metadata, segment list and symbols.
        /// </summary>
        /// <param name="image">
        /// The whole ELF file.
        /// </param>
        /// <returns>
        /// The parsed metadata.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="image"/> is null.
        /// </exception>
        /// <exception cref="FormatException">
        /// Thrown when the file is not ELF, or a header, segment or table reaches past its end.
        /// </exception>
        public static ElfInfo Parse(byte[] image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (image.Length < 52)
                throw new FormatException($"ELF too short ({image.Length} bytes; minimum is 52)");

            // e_ident: magic [0..3] + class [4] + data [5] + version [6] + osabi [7]
            if (image[0] != 0x7F || image[1] != (byte)'E' || image[2] != (byte)'L' || image[3] != (byte)'F')
                throw new FormatException(
                    $"not an ELF (magic 0x{image[0]:X2}{image[1]:X2}{image[2]:X2}{image[3]:X2})");
            int elfClass = image[4];
            int elfData = image[5];
            if (elfClass != ElfClass32 && elfClass != ElfClass64)
                throw new FormatException($"bad ELF class {elfClass} (1=ELF32, 2=ELF64)");
            if (elfData != 1 && elfData != 2)
                throw new FormatException($"bad ELF data encoding {elfData} (1=LE, 2=BE)");
            bool be = elfData == 2;
            bool is32 = elfClass == ElfClass32;

            // ELF header. Offsets differ only from e_entry on, where the address fields widen:
            //            ELF32  ELF64
            //   e_ident     0      0   (16 bytes)
            //   e_type     16     16
            //   e_machine  18     18
            //   e_version  20     20
            //   e_entry    24     24   (4 / 8 bytes)
            //   e_phoff    28     32   (4 / 8)
            //   e_shoff    32     40   (4 / 8)
            //   e_flags    36     48
            //   e_ehsize   40     52
            //   e_phentsize 42    54
            //   e_phnum    44     56
            //   e_shentsize 46    58
            //   e_shnum    48     60
            //   e_shstrndx 50     62
            //   total      52     64
            CheckRange(image, 0, is32 ? 52u : 64u, "ELF header");
            ushort e_type = Read16(image, 16, be);
            ushort e_machine = Read16(image, 18, be);
            ulong e_entry, e_phoff, e_shoff;
            ushort e_phentsize, e_phnum, e_shentsize, e_shnum;
            if (is32)
            {
                e_entry = Read32(image, 24, be);
                e_phoff = Read32(image, 28, be);
                e_shoff = Read32(image, 32, be);
                e_phentsize = Read16(image, 42, be);
                e_phnum = Read16(image, 44, be);
                e_shentsize = Read16(image, 46, be);
                e_shnum = Read16(image, 48, be);
            }
            else
            {
                e_entry = Read64(image, 24, be);
                e_phoff = Read64(image, 32, be);
                e_shoff = Read64(image, 40, be);
                e_phentsize = Read16(image, 54, be);
                e_phnum = Read16(image, 56, be);
                e_shentsize = Read16(image, 58, be);
                e_shnum = Read16(image, 60, be);
            }

            List<LoadSegment> segments = ReadLoadSegments(image, is32, be, e_phoff, e_phentsize, e_phnum);
            List<Symbol> symbols = ReadSymbols(image, is32, be, e_shoff, e_shentsize, e_shnum);

            return new ElfInfo(
                is32Bit: is32,
                isBigEndian: be,
                type: e_type,
                machine: e_machine,
                entry: e_entry,
                segs: segments,
                symbols: symbols);
        }

        /// <summary>
        /// Reads <paramref name="elfFilePath"/> from disk and parses it.
        /// </summary>
        /// <param name="elfFilePath">
        /// Path of the ELF file.
        /// </param>
        /// <returns>
        /// The parsed metadata.
        /// </returns>
        public static ElfInfo ParseFile(string elfFilePath)
            => Parse(File.ReadAllBytes(elfFilePath));

        /// <summary>
        /// True if <paramref name="image"/> starts with the ELF magic bytes.
        /// Used by loaders that want to auto-detect ELF vs raw binary.
        /// </summary>
        /// <param name="image">
        /// The file content to test.
        /// </param>
        /// <returns>
        /// True when the first four bytes are 7F 'E' 'L' 'F'.
        /// </returns>
        public static bool IsElf(byte[] image)
        {
            if (image == null || image.Length < 4) return false;
            return image[0] == 0x7F && image[1] == (byte)'E' && image[2] == (byte)'L' && image[3] == (byte)'F';
        }

        // ── Program headers ─────────────────────────────────────────────

        // Program header layout:
        //            ELF32       ELF64
        //   p_type    0 (4)       0 (4)
        //   p_flags  24 (4)       4 (4)
        //   p_offset  4 (4)       8 (8)
        //   p_vaddr   8 (4)      16 (8)
        //   p_paddr  12 (4)      24 (8)
        //   p_filesz 16 (4)      32 (8)
        //   p_memsz  20 (4)      40 (8)
        //   p_align  28 (4)      48 (8)
        //   size     32          56
        private static List<LoadSegment> ReadLoadSegments(byte[] image, bool is32, bool be,
            ulong phoff, ushort phentsize, ushort phnum)
        {
            List<LoadSegment> segments = new List<LoadSegment>(phnum);
            if (phnum == 0) return segments;

            uint minSize = is32 ? 32u : 56u;
            if (phentsize < minSize)
                throw new FormatException($"e_phentsize {phentsize} too small (need {minSize})");
            CheckRange(image, phoff, (ulong)phnum * phentsize, "program header table");

            for (int i = 0; i < phnum; i++)
            {
                int ph = (int)(phoff + (ulong)i * phentsize);
                if (Read32(image, ph, be) != PtLoad) continue;

                ulong offset, vaddr, paddr, filesz, memsz;
                if (is32)
                {
                    offset = Read32(image, ph + 4, be);
                    vaddr = Read32(image, ph + 8, be);
                    paddr = Read32(image, ph + 12, be);
                    filesz = Read32(image, ph + 16, be);
                    memsz = Read32(image, ph + 20, be);
                }
                else
                {
                    offset = Read64(image, ph + 8, be);
                    vaddr = Read64(image, ph + 16, be);
                    paddr = Read64(image, ph + 24, be);
                    filesz = Read64(image, ph + 32, be);
                    memsz = Read64(image, ph + 40, be);
                }

                // gABI chapter 5: "The file size may not be larger than the memory size."
                if (filesz > memsz)
                    throw new FormatException(
                        $"PT_LOAD segment {i}: p_filesz 0x{filesz:X} is larger than p_memsz 0x{memsz:X}");
                CheckRange(image, offset, filesz, $"PT_LOAD segment {i} file content");

                byte[] bytes = new byte[filesz];
                if (filesz > 0)
                {
                    Array.Copy(image, (int)offset, bytes, 0, (int)filesz);
                }
                segments.Add(new LoadSegment(paddr, vaddr, bytes, memsz));
            }
            return segments;
        }

        // ── Section headers and the symbol table ───────────────────────

        // Section header layout:
        //               ELF32       ELF64
        //   sh_name      0 (4)       0 (4)
        //   sh_type      4 (4)       4 (4)
        //   sh_offset   16 (4)      24 (8)
        //   sh_size     20 (4)      32 (8)
        //   sh_link     24 (4)      40 (4)
        //   sh_entsize  36 (4)      56 (8)
        //   size        40          64
        private static List<Symbol> ReadSymbols(byte[] image, bool is32, bool be,
            ulong shoff, ushort shentsize, ushort shnum)
        {
            List<Symbol> symbols = new List<Symbol>();
            if (shoff == 0) return symbols;

            uint minSize = is32 ? 40u : 64u;
            if (shentsize < minSize)
                throw new FormatException($"e_shentsize {shentsize} too small (need {minSize})");
            CheckRange(image, shoff, minSize, "section header 0");

            // gABI: with SHN_LORESERVE or more sections, e_shnum is 0 and section 0's sh_size holds the count.
            ulong count = shnum;
            if (count == 0)
            {
                count = SectionSize(image, (int)shoff, is32, be);
                if (count < ShnLoreserve)
                    throw new FormatException($"e_shnum is 0 but section 0 gives {count} sections");
            }
            CheckRange(image, shoff, count * shentsize, "section header table");

            for (ulong s = 0; s < count; s++)
            {
                int sh = (int)(shoff + s * shentsize);
                if (Read32(image, sh + 4, be) != ShtSymtab) continue;

                ulong symOff = is32 ? Read32(image, sh + 16, be) : Read64(image, sh + 24, be);
                ulong symSize = SectionSize(image, sh, is32, be);
                uint link = Read32(image, sh + (is32 ? 24 : 40), be);
                ulong entSize = is32 ? Read32(image, sh + 36, be) : Read64(image, sh + 56, be);
                ulong minEnt = is32 ? 16u : 24u;
                if (entSize < minEnt)
                    throw new FormatException($"symbol table sh_entsize {entSize} too small (need {minEnt})");
                if (link >= count)
                    throw new FormatException($"symbol table sh_link {link} names no section ({count} sections)");
                CheckRange(image, symOff, symSize, "symbol table");

                // sh_link names the string table that holds the symbol names.
                int strHeader = (int)(shoff + link * (ulong)shentsize);
                ulong strOff = is32 ? Read32(image, strHeader + 16, be) : Read64(image, strHeader + 24, be);
                ulong strSize = SectionSize(image, strHeader, is32, be);
                CheckRange(image, strOff, strSize, "symbol string table");

                // Symbol layout:
                //            ELF32       ELF64
                //   st_name   0 (4)       0 (4)
                //   st_value  4 (4)       8 (8)
                //   st_size   8 (4)      16 (8)
                //   st_info  12 (1)       4 (1)
                //   st_other 13 (1)       5 (1)
                //   st_shndx 14 (2)       6 (2)
                ulong n = symSize / entSize;
                for (ulong k = 1; k < n; k++)   // entry 0 is the null symbol
                {
                    int st = (int)(symOff + k * entSize);
                    uint nameOff = Read32(image, st, be);
                    ulong value, size;
                    byte info;
                    ushort shndx;
                    if (is32)
                    {
                        value = Read32(image, st + 4, be);
                        size = Read32(image, st + 8, be);
                        info = image[st + 12];
                        shndx = Read16(image, st + 14, be);
                    }
                    else
                    {
                        info = image[st + 4];
                        shndx = Read16(image, st + 6, be);
                        value = Read64(image, st + 8, be);
                        size = Read64(image, st + 16, be);
                    }
                    symbols.Add(new Symbol(ReadName(image, strOff, strSize, nameOff), value, size, info, shndx));
                }
                break;   // gABI: an object file has at most one SHT_SYMTAB
            }
            return symbols;
        }

        private static ulong SectionSize(byte[] image, int sh, bool is32, bool be)
            => is32 ? Read32(image, sh + 20, be) : Read64(image, sh + 32, be);

        // A NUL-terminated name inside the string table; running off its end is a damaged file.
        private static string ReadName(byte[] image, ulong strOff, ulong strSize, uint nameOff)
        {
            if (nameOff >= strSize)
                throw new FormatException($"symbol name offset 0x{nameOff:X} is outside the string table (0x{strSize:X} bytes)");
            int start = (int)(strOff + nameOff);
            int end = (int)(strOff + strSize);
            int p = start;
            while (p < end && image[p] != 0) p++;
            if (p == end)
                throw new FormatException($"symbol name at 0x{start:X} has no terminating NUL");
            return Encoding.UTF8.GetString(image, start, p - start);
        }

        // Throws unless [offset, offset + length) lies inside the image. ulong sums cannot wrap for any real file.
        private static void CheckRange(byte[] image, ulong offset, ulong length, string what)
        {
            if (offset > (ulong)image.Length || length > (ulong)image.Length - offset)
                throw new FormatException(
                    $"{what} out of range (offset 0x{offset:X} + size 0x{length:X} > image size 0x{image.Length:X})");
        }

        // ── Endian-aware readers ────────────────────────────────────────

        private static ushort Read16(byte[] b, int o, bool be)
            => be ? (ushort)((b[o] << 8) | b[o + 1])
                  : (ushort)((b[o + 1] << 8) | b[o]);

        private static uint Read32(byte[] b, int o, bool be)
            => be ? (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3])
                  : (uint)((b[o + 3] << 24) | (b[o + 2] << 16) | (b[o + 1] << 8) | b[o]);

        private static ulong Read64(byte[] b, int o, bool be)
            => be ? ((ulong)Read32(b, o, true) << 32) | Read32(b, o + 4, true)
                  : ((ulong)Read32(b, o + 4, false) << 32) | Read32(b, o, false);
    }
}
