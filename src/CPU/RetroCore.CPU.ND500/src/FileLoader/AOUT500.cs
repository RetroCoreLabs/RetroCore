//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.FileLoader
{
    /// <summary>
    /// ND-500 a.out file format loader
    /// Loads executable and object files in the ND-500/NDIX-C a.out format
    /// </summary>
    public class AOUT500
    {
        #region a.out Header Structure

        /// <summary>
        /// Magic numbers for a.out file types
        /// </summary>
        public const uint OMAGIC = 0x0107;  // Old impure format
        public const uint NMAGIC = 0x0108;  // Read-only text
        public const uint ZMAGIC = 0x010B;  // Demand paged
        public const uint IMAGIC = 0x0109;  // ND-500 specific (most common)

        /// <summary>
        /// a.out file header (struct exec) - 32 bytes total
        /// </summary>
        public class AoutHeader
        {
            public uint a_magic;    // Magic number (OMAGIC/NMAGIC/ZMAGIC/IMAGIC)
            public uint a_text;     // Size of text segment in bytes
            public uint a_data;     // Size of initialized data in bytes
            public uint a_bss;      // Size of uninitialized data in bytes
            public uint a_syms;     // Size of symbol table in bytes
            public uint a_entry;    // Entry point address
            public uint a_trsize;   // Size of text relocation in bytes
            public uint a_drsize;   // Size of data relocation in bytes

            /// <summary>
            /// Validate magic number
            /// </summary>
            public bool IsBadMagic()
            {
                return a_magic != OMAGIC && a_magic != NMAGIC &&
                       a_magic != ZMAGIC && a_magic != IMAGIC;
            }

            /// <summary>
            /// Get magic number name for display
            /// </summary>
            public string GetMagicName()
            {
                switch (a_magic)
                {
                    case OMAGIC: return "OMAGIC (0407 - old impure)";
                    case NMAGIC: return "NMAGIC (0410 - read-only text)";
                    case IMAGIC: return "IMAGIC (0411 - ND-500 specific)";
                    case ZMAGIC: return "ZMAGIC (0413 - demand paged)";
                    default: return $"UNKNOWN ({Numeric.Num2Str(a_magic, 2, Numeric.NumericPresentation.Hex, false)})";
                }
            }

            /// <summary>
            /// Total memory required (text + data + bss)
            /// </summary>
            public uint TotalMemorySize => a_text + a_data + a_bss;
        }

        /// <summary>
        /// Symbol table entry (struct nlist) - 12 bytes total
        /// Standard Unix nlist format used by nd500x/pcc-nd500/nd500-dis/nd500-dump
        /// </summary>
        public class SymbolTableEntry
        {
            public uint n_strx;      // String table offset (bytes 0-3)
            public byte n_type;      // Type and binding (byte 4)
            public byte n_other;     // Auxiliary info (byte 5, unused on ND-500)
            public short n_desc;     // Description field (bytes 6-7)
            public uint n_value;     // Symbol value/address (bytes 8-11)

            // Symbol type constants
            public const byte N_UNDF = 0x00;  // Undefined
            public const byte N_ABS = 0x02;   // Absolute
            public const byte N_TEXT = 0x04;  // Text segment
            public const byte N_DATA = 0x06;  // Data segment
            public const byte N_BSS = 0x08;   // BSS segment
            public const byte N_COMM = 0x12;  // Common symbol
            public const byte N_EXT = 0x01;   // External symbol
            public const byte N_STAB = 0xE0;  // Debugging symbol
            public const byte N_TYPE = 0x1E;  // Type mask

            /// <summary>
            /// Get symbol type name for display
            /// </summary>
            public string GetTypeName()
            {
                byte baseType = (byte)(n_type & N_TYPE);
                string typeName;

                switch (baseType)
                {
                    case N_UNDF: typeName = "UNDF"; break;
                    case N_ABS: typeName = "ABS"; break;
                    case N_TEXT: typeName = "TEXT"; break;
                    case N_DATA: typeName = "DATA"; break;
                    case N_BSS: typeName = "BSS"; break;
                    case N_COMM: typeName = "COMM"; break;
                    default: typeName = Numeric.Num2Str(baseType, 1, Numeric.NumericPresentation.Hex, false); break;
                }

                if ((n_type & N_EXT) != 0) typeName += "|EXT";
                if ((n_type & N_STAB) != 0) typeName += "|STAB";

                return typeName;
            }
        }

        /// <summary>
        /// Relocation entry (struct relocation_info) - 8 bytes total
        /// </summary>
        public class RelocationEntry
        {
            public uint r_address;      // Offset in segment to relocate (bytes 0-3)
            public uint r_symbolnum;    // Symbol table index or segment (24 bits)
            public bool r_pcrel;        // PC-relative flag (1 bit)
            public byte r_length;       // 0=byte, 1=word(16-bit), 2=long(32-bit) (2 bits)
            public bool r_extern;       // External symbol flag (1 bit)

            /// <summary>
            /// Get length name for display
            /// </summary>
            public string GetLengthName()
            {
                switch (r_length)
                {
                    case 0: return "byte";
                    case 1: return "word";
                    case 2: return "long";
                    default: return "?" + Numeric.Num2Str(r_length, 1, Numeric.NumericPresentation.Decimal, false);
                }
            }
        }

        /// <summary>
        /// High-level symbol information for storage and CPU registration
        /// Extends SymbolTableEntry with additional metadata and convenience properties
        /// </summary>
        public class AoutSymbolInfo
        {
            public uint Address { get; set; }
            public string Name { get; set; }
            public SymbolType Type { get; set; }
            public uint Size { get; set; }

            // a.out specific fields (from nlist structure)
            public byte n_type { get; set; }      // Raw type byte
            public byte n_other { get; set; }     // Auxiliary field
            public short n_desc { get; set; }     // Stabs type code

            // Convenience properties
            public bool IsExternal { get; set; }
            public bool IsUndefined { get; set; }
            public bool IsDebug { get; set; }
            public string Comment { get; set; }

            // File order index (critical for relocations!)
            public int FileIndex { get; set; }

            /// <summary>
            /// Create AoutSymbolInfo from raw SymbolTableEntry
            /// </summary>
            public static AoutSymbolInfo FromSymbolTableEntry(SymbolTableEntry entry, string name, int fileIndex)
            {
                byte baseType = (byte)(entry.n_type & SymbolTableEntry.N_TYPE);
                bool isExternal = (entry.n_type & SymbolTableEntry.N_EXT) != 0;
                bool isDebug = (entry.n_type & SymbolTableEntry.N_STAB) != 0;
                bool isUndefined = (baseType == SymbolTableEntry.N_UNDF);

                // Map a.out type to SymbolType enum
                SymbolType symType = SymbolType.Unknown;
                if (isDebug)
                    symType |= SymbolType.Debug;
                if (isExternal)
                    symType |= SymbolType.External;

                switch (baseType)
                {
                    case SymbolTableEntry.N_TEXT:
                        symType |= SymbolType.Text;
                        break;
                    case SymbolTableEntry.N_DATA:
                        symType |= SymbolType.Data;
                        break;
                    case SymbolTableEntry.N_BSS:
                        symType |= SymbolType.Bss;
                        break;
                    case SymbolTableEntry.N_ABS:
                        symType |= SymbolType.Absolute;
                        break;
                    case SymbolTableEntry.N_UNDF:
                        symType |= SymbolType.Undefined;
                        break;
                    case SymbolTableEntry.N_COMM:
                        symType |= SymbolType.Common;
                        break;
                }

                return new AoutSymbolInfo
                {
                    Address = entry.n_value,
                    Name = name,
                    Type = symType,
                    Size = 0,  // Not stored in a.out format
                    n_type = entry.n_type,
                    n_other = entry.n_other,
                    n_desc = entry.n_desc,
                    IsExternal = isExternal,
                    IsUndefined = isUndefined,
                    IsDebug = isDebug,
                    Comment = "",
                    FileIndex = fileIndex
                };
            }
        }

        /// <summary>
        /// High-level relocation information with resolved symbol names
        /// Extends RelocationEntry with additional context for disassembly
        /// </summary>
        public class RelocationInfo
        {
            public uint Address { get; set; }        // Location to fix
            public int SymbolIndex { get; set; }     // Into symbol table
            public string SymbolName { get; set; }   // Resolved name
            public bool IsPCRelative { get; set; }
            public byte Length { get; set; }         // 0=byte, 1=word, 2=long
            public bool IsExternal { get; set; }
            public bool IsUndefined { get; set; }    // For unresolved externals

            /// <summary>
            /// Get length name for display
            /// </summary>
            public string GetLengthName()
            {
                switch (Length)
                {
                    case 0: return "byte";
                    case 1: return "word";
                    case 2: return "long";
                    default: return "?" + Numeric.Num2Str(Length, 1, Numeric.NumericPresentation.Decimal, false);
                }
            }

            /// <summary>
            /// Create RelocationInfo from raw RelocationEntry
            /// </summary>
            public static RelocationInfo FromRelocationEntry(RelocationEntry entry, AoutSymbolInfo[] symbols)
            {
                string symbolName = "";
                bool isUndefined = false;

                if (entry.r_extern && entry.r_symbolnum < symbols.Length)
                {
                    var sym = symbols[entry.r_symbolnum];
                    symbolName = sym.Name;
                    isUndefined = sym.IsUndefined;
                }

                return new RelocationInfo
                {
                    Address = entry.r_address,
                    SymbolIndex = (int)entry.r_symbolnum,
                    SymbolName = symbolName,
                    IsPCRelative = entry.r_pcrel,
                    Length = entry.r_length,
                    IsExternal = entry.r_extern,
                    IsUndefined = isUndefined
                };
            }
        }

        #endregion

        #region File Offset Calculations

        private const uint HEADER_SIZE = 32;  // sizeof(struct exec)

        private const uint ZMAGIC_TEXT_OFFSET = 2048;  // a.out.h: a demand paged file has its text on the first page

        private uint N_TXTOFF(AoutHeader hdr) => hdr.a_magic == ZMAGIC ? ZMAGIC_TEXT_OFFSET : HEADER_SIZE;
        private uint N_DATOFF(AoutHeader hdr) => N_TXTOFF(hdr) + hdr.a_text;
        private uint N_TRELOFF(AoutHeader hdr) => N_DATOFF(hdr) + hdr.a_data;
        private uint N_DRELOFF(AoutHeader hdr) => N_TRELOFF(hdr) + hdr.a_trsize;
        private uint N_SYMOFF(AoutHeader hdr) => N_DRELOFF(hdr) + hdr.a_drsize;
        private uint N_STROFF(AoutHeader hdr) => N_SYMOFF(hdr) + hdr.a_syms;

        #endregion

        #region Public API

        /// <summary>
        /// Entry point address after loading (for execution)
        /// </summary>
        public uint EntryPoint { get; private set; }

        /// <summary>
        /// Base address where text segment was loaded
        /// </summary>
        public uint TextBaseAddress { get; private set; }

        /// <summary>
        /// Base address where data segment was loaded
        /// </summary>
        public uint DataBaseAddress { get; private set; }

        /// <summary>
        /// Base address where BSS segment was allocated
        /// </summary>
        public uint BssBaseAddress { get; private set; }

        /// <summary>
        /// Loaded symbols from a.out file (available after successful load)
        /// </summary>
        public AoutSymbolInfo[] LoadedSymbols { get; private set; }

        /// <summary>
        /// Text segment relocations (available after successful load)
        /// </summary>
        public RelocationInfo[] TextRelocations { get; private set; }

        /// <summary>
        /// Data segment relocations (available after successful load)
        /// </summary>
        public RelocationInfo[] DataRelocations { get; private set; }

        // PERFORMANCE OPTIMIZATION: Hash-based O(1) relocation lookup dictionaries
        // Keyed by segment-relative address for instant access during disassembly
        private System.Collections.Generic.Dictionary<uint, RelocationInfo> textRelocationMap;
        private System.Collections.Generic.Dictionary<uint, RelocationInfo> dataRelocationMap;

        /// <summary>
        /// Load ND-500 a.out file into memory via system bus
        /// </summary>
        /// <param name="fname">Path to a.out file</param>
        /// <param name="systemBus">System bus for memory access</param>
        /// <param name="baseAddress">Base address to load text segment (default: 0)</param>
        /// <param name="dumpHex">Show a hex dump.</param>
        /// <param name="showSymbols">Show the symbols.</param>
        /// <param name="showRelocs">Show the relocations.</param>
        /// <param name="showStrings">Show the strings.</param>
        /// <returns>True if successful, false on error</returns>
        public bool LoadAOUT(string fname, ISystemBus systemBus, uint baseAddress = 0, bool dumpHex=false, bool showSymbols=false, bool showRelocs=false, bool showStrings=false)
        {
            if (!File.Exists(fname))
            {
                Logger.Dbg($"File doesn't exist [{fname}]", Logger.LogLevel.Error);
                return false;
            }


            try
            {
                using (FileStream fs = new FileStream(fname, FileMode.Open, FileAccess.Read))
                using (BinaryReader reader = new BinaryReader(fs))
                {
                    // STEP 1: Read and validate header
                    AoutHeader header = ReadHeader(reader);
                    if (header == null)
                    {
                        Logger.Dbg($"Failed to read header from [{fname}]", Logger.LogLevel.Error);
                        return false;
                    }

                    if (header.IsBadMagic())
                    {
                        Logger.Dbg($" Invalid magic number {Numeric.Num2Str(header.a_magic, 2, Numeric.NumericPresentation.Hex, false)} in [{fname}]", Logger.LogLevel.Error);
                        return false;
                    }

                    // Display complete file information
                    DisplayHeader(header);
                    DisplayFileLayout(header);

                    // Calculate memory layout
                    TextBaseAddress = baseAddress;
                    DataBaseAddress = TextBaseAddress + header.a_text;
                    BssBaseAddress = DataBaseAddress + header.a_data;
                    EntryPoint = TextBaseAddress + header.a_entry;

                    // Read text and data for optional display
                    byte[] textData = null;
                    byte[] dataData = null;

                    // STEP 2: Load text segment (code)
                    if (header.a_text > 0)
                    {
                        Logger.Dbg($"Loading text segment at {Numeric.Num2Str(TextBaseAddress)} ({header.a_text} bytes)", Logger.LogLevel.Information);
                        fs.Seek(N_TXTOFF(header), SeekOrigin.Begin);
                        textData = reader.ReadBytes((int)header.a_text);
                        WriteMemoryBytes(systemBus, TextBaseAddress, textData);
                    }

                    // STEP 3: Load data segment (initialized data)
                    if (header.a_data > 0)
                    {
                        Logger.Dbg($"Loading data segment at {Numeric.Num2Str(DataBaseAddress)} ({header.a_data} bytes)", Logger.LogLevel.Information);
                        fs.Seek(N_DATOFF(header), SeekOrigin.Begin);
                        dataData = reader.ReadBytes((int)header.a_data);
                        WriteMemoryBytes(systemBus, DataBaseAddress, dataData);
                    }

                    // STEP 4: Initialize BSS segment (uninitialized data - zero it)
                    if (header.a_bss > 0)
                    {
                        Logger.Dbg($"Zeroing BSS segment at {Numeric.Num2Str(BssBaseAddress)} ({header.a_bss} bytes)", Logger.LogLevel.Information);
                        ZeroMemory(systemBus, BssBaseAddress, header.a_bss);
                    }

                    // STEP 4.5: Read and STORE symbols and relocations (NEW!)
                    LoadedSymbols = ReadAndStoreSymbols(fs, reader, header);
                    if (LoadedSymbols.Length > 0)
                    {
                        Logger.Dbg($"Loaded {LoadedSymbols.Length} symbols from file", Logger.LogLevel.Information);
                    }

                    // STEP 4.6: Read and STORE relocations (NEW!)
                    TextRelocations = ReadAndStoreRelocations(fs, reader, header, N_TRELOFF(header), header.a_trsize, LoadedSymbols);
                    DataRelocations = ReadAndStoreRelocations(fs, reader, header, N_DRELOFF(header), header.a_drsize, LoadedSymbols);
                    if (TextRelocations.Length > 0 || DataRelocations.Length > 0)
                    {
                        Logger.Dbg($"Loaded {TextRelocations.Length} text relocations, {DataRelocations.Length} data relocations", Logger.LogLevel.Information);
                    }

                    // STEP 4.7: Build hash-based lookup dictionaries for O(1) relocation queries
                    BuildRelocationMaps();

                    // STEP 5: Display hex dumps if requested
                    if (dumpHex)
                    {
                        if (textData != null && textData.Length > 0)
                            DisplayHexDump("TEXT SECTION HEX DUMP", textData, 0);

                        if (dataData != null && dataData.Length > 0)
                            DisplayHexDump("DATA SECTION HEX DUMP", dataData, header.a_text);
                    }

                    // STEP 6: Display symbol table if requested
                    if (showSymbols)
                    {
                        DisplaySymbolTable(fs, reader, header);
                    }

                    // STEP 7: Display relocation tables if requested
                    if (showRelocs)
                    {
                        DisplayRelocationTables(fs, reader, header);
                    }

                    // STEP 8: Display string table if requested
                    if (showStrings)
                    {
                        DisplayStringTable(fs, reader, header);
                    }

                    Logger.Dbg($" Successfully loaded [{fname}], entry point at {Numeric.Num2Str(EntryPoint)}", Logger.LogLevel.Information);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Exception loading [{fname}]: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }
        }

        /// <summary>
        /// Register loaded symbols with the CPU for use in disassembly and debugging
        /// Call this after successfully loading an a.out file
        /// </summary>
        /// <param name="cpu">CPU instance to register symbols with</param>
        public void RegisterSymbolsWithCpu(RetroCore.CPU.ND500.CpuND500 cpu)
        {
            if (cpu == null)
            {
                Logger.Dbg("Cannot register symbols: CPU is null", Logger.LogLevel.Error);
                return;
            }

            if (LoadedSymbols == null || LoadedSymbols.Length == 0)
            {
                Logger.Dbg("No symbols to register (file may not have been loaded yet)", Logger.LogLevel.Warning);
                return;
            }

            int registeredCount = 0;
            int unresolvedCount = 0;

            // PASS 1: Register all DEFINED symbols (skip undefined/debug)
            for (int i = 0; i < LoadedSymbols.Length; i++)
            {
                var sym = LoadedSymbols[i];

                // Skip undefined symbols in first pass
                if (sym.IsUndefined)
                    continue;

                // Skip debug symbols (stabs - we may support these later)
                if (sym.IsDebug)
                    continue;

                // Calculate absolute address (add base address for text/data symbols)
                uint absoluteAddress = sym.Address;
                if ((sym.Type & SymbolType.Text) != 0)
                {
                    absoluteAddress += TextBaseAddress;
                }
                else if ((sym.Type & SymbolType.Data) != 0)
                {
                    absoluteAddress += DataBaseAddress;
                }
                else if ((sym.Type & SymbolType.Bss) != 0)
                {
                    absoluteAddress += BssBaseAddress;
                }

                // Register with CPU using new overload (isUnresolved=false for defined symbols)
                cpu.AddSymbol(absoluteAddress, sym.Name, sym.Type, isUnresolved: false);
                registeredCount++;
            }

            // PASS 2: Register UNRESOLVED symbols from text relocations
            // These show up as "; _write (UNRESOLVED)" comments in disassembly
            if (TextRelocations != null && TextRelocations.Length > 0)
            {
                for (int i = 0; i < TextRelocations.Length; i++)
                {
                    var reloc = TextRelocations[i];
                    if (reloc.IsUndefined && reloc.IsExternal)
                    {
                        // Register unresolved symbol at the relocation address
                        // Address is segment-relative, so add TextBaseAddress
                        uint absoluteAddress = TextBaseAddress + reloc.Address;
                        cpu.AddSymbol(absoluteAddress, reloc.SymbolName, SymbolType.Undefined, isUnresolved: true);
                        unresolvedCount++;
                    }
                }
            }

            Logger.Dbg($"Registered {registeredCount} symbols and {unresolvedCount} unresolved externals with CPU", Logger.LogLevel.Information);
        }

        /// <summary>
        /// Find relocation at a specific address (for disassembly comments)
        /// Returns null if no relocation found at this address
        /// </summary>
        /// <param name="address">Address to check (relative to segment base)</param>
        /// <param name="isTextSegment">True for text segment, false for data segment</param>
        /// <returns>RelocationInfo if found, null otherwise</returns>
        public RelocationInfo FindRelocationAt(uint address, bool isTextSegment = true)
        {
            // PERFORMANCE OPTIMIZATION: Use O(1) dictionary lookup instead of O(n) linear search
            var relocMap = isTextSegment ? textRelocationMap : dataRelocationMap;

            if (relocMap == null || relocMap.Count == 0)
                return null;

            // Adjust address to segment-relative
            uint segmentRelativeAddr = address;
            if (isTextSegment)
                segmentRelativeAddr -= TextBaseAddress;
            else
                segmentRelativeAddr -= DataBaseAddress;

            // O(1) hash lookup - MUCH faster than linear search!
            if (relocMap.TryGetValue(segmentRelativeAddr, out RelocationInfo reloc))
            {
                return reloc;
            }

            return null;
        }

        #endregion

        #region Private Helper Methods

        /// <summary>
        /// Read a.out header (32 bytes, 8 fields of 4 bytes each)
        /// ND-500 uses little-endian byte order for header
        /// </summary>
        private AoutHeader ReadHeader(BinaryReader reader)
        {
            try
            {
                AoutHeader header = new AoutHeader();
                // The ND-500 has the high byte first, and so has the file. Files of an early linker build
                // have the low byte first; the first word tells which it is (as nd500x does).
                lowByteFirst = false;
                header.a_magic = ReadUInt32BigEndian(reader);
                if (header.IsBadMagic())
                {
                    uint turned = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(header.a_magic);
                    AoutHeader other = new AoutHeader { a_magic = turned };
                    if (!other.IsBadMagic())
                    {
                        lowByteFirst = true;
                        header.a_magic = turned;
                    }
                }
                header.a_text = ReadFileUInt32(reader);
                header.a_data = ReadFileUInt32(reader);
                header.a_bss = ReadFileUInt32(reader);
                header.a_syms = ReadFileUInt32(reader);
                header.a_entry = ReadFileUInt32(reader);
                header.a_trsize = ReadFileUInt32(reader);
                header.a_drsize = ReadFileUInt32(reader);
                return header;
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Error reading header: {ex.Message}", Logger.LogLevel.Error);
                return null;
            }
        }

        // Whether the open file has the low byte first; set with the header.
        private bool lowByteFirst;

        private uint ReadFileUInt32(BinaryReader reader) => lowByteFirst ? reader.ReadUInt32() : ReadUInt32BigEndian(reader);

        private short ReadFileInt16(BinaryReader reader) => lowByteFirst ? reader.ReadInt16() : ReadInt16BigEndian(reader);

        /// <summary>
        /// Read big-endian uint32 from binary reader
        /// Symbol tables use big-endian byte order
        /// </summary>
        private uint ReadUInt32BigEndian(BinaryReader reader)
        {
            byte b1 = reader.ReadByte();
            byte b2 = reader.ReadByte();
            byte b3 = reader.ReadByte();
            byte b4 = reader.ReadByte();
            return ((uint)b1 << 24) | ((uint)b2 << 16) | ((uint)b3 << 8) | b4;
        }

        /// <summary>
        /// Read big-endian int16 from binary reader
        /// Symbol tables use big-endian byte order
        /// </summary>
        private short ReadInt16BigEndian(BinaryReader reader)
        {
            byte b1 = reader.ReadByte();
            byte b2 = reader.ReadByte();
            return (short)(((short)b1 << 8) | b2);
        }

        /// <summary>
        /// Write byte array to memory via system bus
        /// </summary>
        private void WriteMemoryBytes(ISystemBus systemBus, uint address, byte[] data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                systemBus.WriteMemory(address + (uint)i, data[i], MemoryAccessType.Write);
            }
        }

        /// <summary>
        /// Zero memory region via system bus (for BSS segment)
        /// </summary>
        private void ZeroMemory(ISystemBus systemBus, uint address, uint size)
        {
            for (uint i = 0; i < size; i++)
            {
                systemBus.WriteMemory(address + i, 0, MemoryAccessType.Write);
            }
        }

        /// <summary>
        /// Read and store symbols from a.out file (doesn't display, just stores)
        /// Uses standard 12-byte Unix nlist format (nd500x/pcc-nd500/nd500-dis/nd500-dump compatible)
        /// </summary>
        private AoutSymbolInfo[] ReadAndStoreSymbols(FileStream fs, BinaryReader reader, AoutHeader header)
        {
            if (header.a_syms == 0)
            {
                return new AoutSymbolInfo[0];
            }

            try
            {
                // Read symbol table entries - standard 12-byte Unix nlist format
                int nsyms = (int)(header.a_syms / 12);  // 12 bytes per symbol (standard nlist)
                SymbolTableEntry[] rawSymbols = new SymbolTableEntry[nsyms];

                fs.Seek(N_SYMOFF(header), SeekOrigin.Begin);
                for (int i = 0; i < nsyms; i++)
                {
                    // Standard Unix nlist structure (12 bytes)
                    rawSymbols[i] = new SymbolTableEntry
                    {
                        n_strx = ReadFileUInt32(reader),   // Bytes 0-3: String offset
                        n_type = reader.ReadByte(),     // Byte 4: Type
                        n_other = reader.ReadByte(),    // Byte 5: Other
                        n_desc = ReadFileInt16(reader),    // Bytes 6-7: Desc
                        n_value = ReadFileUInt32(reader)   // Bytes 8-11: Value/address
                    };
                }

                // Read string table
                fs.Seek(N_STROFF(header), SeekOrigin.Begin);
                uint strsize = ReadFileUInt32(reader);
                byte[] stringData = new byte[strsize];
                fs.Seek(N_STROFF(header), SeekOrigin.Begin);
                reader.Read(stringData, 0, (int)strsize);

                // Convert to AoutSymbolInfo array
                AoutSymbolInfo[] symbols = new AoutSymbolInfo[nsyms];
                for (int i = 0; i < nsyms; i++)
                {
                    string name;
                    if (rawSymbols[i].n_strx == 0)
                    {
                        name = "(null)";
                    }
                    else if (rawSymbols[i].n_strx >= strsize)
                    {
                        name = "(invalid)";
                    }
                    else
                    {
                        // Extract null-terminated string
                        int strIdx = (int)rawSymbols[i].n_strx;
                        int endIdx = strIdx;
                        while (endIdx < stringData.Length && stringData[endIdx] != 0)
                            endIdx++;
                        name = System.Text.Encoding.ASCII.GetString(stringData, strIdx, endIdx - strIdx);
                    }

                    symbols[i] = AoutSymbolInfo.FromSymbolTableEntry(rawSymbols[i], name, i);
                }

                return symbols;
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Error reading symbols: {ex.Message}", Logger.LogLevel.Error);
                return new AoutSymbolInfo[0];
            }
        }

        /// <summary>
        /// Read and store relocations from a.out file (doesn't display, just stores)
        /// </summary>
        private RelocationInfo[] ReadAndStoreRelocations(FileStream fs, BinaryReader reader, AoutHeader header, uint offset, uint size, AoutSymbolInfo[] symbols)
        {
            if (size == 0)
            {
                return new RelocationInfo[0];
            }

            try
            {
                int nreloc = (int)(size / 8);  // 8 bytes per relocation
                RelocationInfo[] relocs = new RelocationInfo[nreloc];

                fs.Seek(offset, SeekOrigin.Begin);
                for (int i = 0; i < nreloc; i++)
                {
                    RelocationEntry rawReloc = ReadRelocationEntry(reader);
                    relocs[i] = RelocationInfo.FromRelocationEntry(rawReloc, symbols);
                }

                return relocs;
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Error reading relocations: {ex.Message}", Logger.LogLevel.Error);
                return new RelocationInfo[0];
            }
        }
     

        /// <summary>
        /// Build hash-based O(1) lookup dictionaries from relocation arrays
        /// PERFORMANCE OPTIMIZATION: Converts O(n) linear search to O(1) hash lookup
        /// </summary>
        private void BuildRelocationMaps()
        {
            // Build text relocation dictionary (keyed by segment-relative address)
            if (TextRelocations != null && TextRelocations.Length > 0)
            {
                textRelocationMap = new System.Collections.Generic.Dictionary<uint, RelocationInfo>(TextRelocations.Length);
                for (int i = 0; i < TextRelocations.Length; i++)
                {
                    // Use TryAdd to handle potential duplicate addresses gracefully
                    textRelocationMap.TryAdd(TextRelocations[i].Address, TextRelocations[i]);
                }
            }
            else
            {
                textRelocationMap = new System.Collections.Generic.Dictionary<uint, RelocationInfo>(0);
            }

            // Build data relocation dictionary (keyed by segment-relative address)
            if (DataRelocations != null && DataRelocations.Length > 0)
            {
                dataRelocationMap = new System.Collections.Generic.Dictionary<uint, RelocationInfo>(DataRelocations.Length);
                for (int i = 0; i < DataRelocations.Length; i++)
                {
                    // Use TryAdd to handle potential duplicate addresses gracefully
                    dataRelocationMap.TryAdd(DataRelocations[i].Address, DataRelocations[i]);
                }
            }
            else
            {
                dataRelocationMap = new System.Collections.Generic.Dictionary<uint, RelocationInfo>(0);
            }
        }

        #endregion

        #region Metadata Display (Optional)

        /// <summary>
        /// Display header information for debugging
        /// </summary>
        public void DisplayHeader(AoutHeader header)
        {
            Logger.Dbg("=== A.OUT HEADER ===", Logger.LogLevel.Information);
            Logger.Dbg($"Magic number:   {Numeric.Num2Str(header.a_magic, 2)}  {header.GetMagicName()}", Logger.LogLevel.Information);
            Logger.Dbg($"Text size:      {header.a_text} bytes ({Numeric.Num2Str(header.a_text)})", Logger.LogLevel.Information);
            Logger.Dbg($"Data size:      {header.a_data} bytes ({Numeric.Num2Str(header.a_data)})", Logger.LogLevel.Information);
            Logger.Dbg($"BSS size:       {header.a_bss} bytes ({Numeric.Num2Str(header.a_bss)})", Logger.LogLevel.Information);
            Logger.Dbg($"Symbol table:   {header.a_syms} bytes ({Numeric.Num2Str(header.a_syms)})", Logger.LogLevel.Information);
            Logger.Dbg($"Entry point:    {Numeric.Num2Str(header.a_entry)}", Logger.LogLevel.Information);
            Logger.Dbg($"Text reloc:     {header.a_trsize} bytes ({Numeric.Num2Str(header.a_trsize)})", Logger.LogLevel.Information);
            Logger.Dbg($"Data reloc:     {header.a_drsize} bytes ({Numeric.Num2Str(header.a_drsize)})", Logger.LogLevel.Information);
            Logger.Dbg("", Logger.LogLevel.Information);
        }

        /// <summary>
        /// Display file layout information for debugging
        /// </summary>
        public void DisplayFileLayout(AoutHeader header)
        {
            uint txtoff = N_TXTOFF(header);
            uint datoff = N_DATOFF(header);
            uint treloff = N_TRELOFF(header);
            uint dreloff = N_DRELOFF(header);
            uint symoff = N_SYMOFF(header);
            uint stroff = N_STROFF(header);

            Logger.Dbg("=== FILE LAYOUT ===", Logger.LogLevel.Information);
            Logger.Dbg($"Header:         0x0000 - {Numeric.Num2Str(HEADER_SIZE, 2, Numeric.NumericPresentation.Hex, false)} ({Numeric.Num2Str(HEADER_SIZE, 4, Numeric.NumericPresentation.Decimal, false)} bytes)", Logger.LogLevel.Information);
            Logger.Dbg($"Text segment:   {Numeric.Num2Str(txtoff, 2, Numeric.NumericPresentation.Hex, false)} - {Numeric.Num2Str(datoff, 2, Numeric.NumericPresentation.Hex, false)} ({Numeric.Num2Str(header.a_text, 4, Numeric.NumericPresentation.Decimal, false)} bytes)", Logger.LogLevel.Information);
            Logger.Dbg($"Data segment:   {Numeric.Num2Str(datoff, 2, Numeric.NumericPresentation.Hex, false)} - {Numeric.Num2Str(treloff, 2, Numeric.NumericPresentation.Hex, false)} ({Numeric.Num2Str(header.a_data, 4, Numeric.NumericPresentation.Decimal, false)} bytes)", Logger.LogLevel.Information);
            Logger.Dbg($"Text reloc:     {Numeric.Num2Str(treloff, 2, Numeric.NumericPresentation.Hex, false)} - {Numeric.Num2Str(dreloff, 2, Numeric.NumericPresentation.Hex, false)} ({Numeric.Num2Str(header.a_trsize, 4, Numeric.NumericPresentation.Decimal, false)} bytes)", Logger.LogLevel.Information);
            Logger.Dbg($"Data reloc:     {Numeric.Num2Str(dreloff, 2, Numeric.NumericPresentation.Hex, false)} - {Numeric.Num2Str(symoff, 2, Numeric.NumericPresentation.Hex, false)} ({Numeric.Num2Str(header.a_drsize, 4, Numeric.NumericPresentation.Decimal, false)} bytes)", Logger.LogLevel.Information);
            Logger.Dbg($"Symbol table:   {Numeric.Num2Str(symoff, 2, Numeric.NumericPresentation.Hex, false)} - {Numeric.Num2Str(stroff, 2, Numeric.NumericPresentation.Hex, false)} ({Numeric.Num2Str(header.a_syms, 4, Numeric.NumericPresentation.Decimal, false)} bytes)", Logger.LogLevel.Information);
            Logger.Dbg($"String table:   {Numeric.Num2Str(stroff, 2, Numeric.NumericPresentation.Hex, false)} - (size at offset)", Logger.LogLevel.Information);
            Logger.Dbg("", Logger.LogLevel.Information);
        }

        /// <summary>
        /// Display hex dump of a memory section
        /// Format: address | 16 hex bytes (with space in middle) | ASCII
        /// </summary>
        private void DisplayHexDump(string label, byte[] data, uint baseAddress)
        {
            Logger.Dbg($"=== {label} ===", Logger.LogLevel.Information);
            Logger.Dbg($"Size: {Numeric.Num2Str((uint)data.Length, 4, Numeric.NumericPresentation.Decimal, false)} bytes ({Numeric.Num2Str((uint)data.Length, 4, Numeric.NumericPresentation.Hex, false)})", Logger.LogLevel.Information);
            Logger.Dbg("", Logger.LogLevel.Information);

            if (data.Length == 0)
            {
                Logger.Dbg("(empty)", Logger.LogLevel.Information);
                Logger.Dbg("", Logger.LogLevel.Information);
                return;
            }

            // Hexdump format: address | hex bytes (16 per line) | ASCII
            for (int i = 0; i < data.Length; i += 16)
            {
                // Build hex part
                string hexPart = "";
                for (int j = 0; j < 16; j++)
                {
                    if (i + j < data.Length)
                    {
                        // Use current numeric presentation (respects Octal for ND)
                        hexPart += Numeric.Num2Str(data[i + j], 1) + " ";
                    }
                    else
                    {
                        hexPart += "   ";
                    }
                    if (j == 7) hexPart += " ";  // Extra space in middle
                }

                // Build ASCII part
                string asciiPart = "";
                for (int j = 0; j < 16 && i + j < data.Length; j++)
                {
                    byte c = data[i + j];
                    asciiPart += (c >= 32 && c < 127) ? (char)c : '.';
                }

                // Use current numeric presentation for address (respects Octal for ND)
                Logger.Dbg($"{Numeric.Num2Str(baseAddress + (uint)i)}  {hexPart} |{asciiPart}|", Logger.LogLevel.Information);
            }

            Logger.Dbg("", Logger.LogLevel.Information);
        }

        /// <summary>
        /// Display symbol table
        /// </summary>
        private void DisplaySymbolTable(FileStream fs, BinaryReader reader, AoutHeader header)
        {
            if (header.a_syms == 0)
            {
                Logger.Dbg("=== SYMBOL TABLE ===", Logger.LogLevel.Information);
                Logger.Dbg("(no symbols)", Logger.LogLevel.Information);
                Logger.Dbg("", Logger.LogLevel.Information);
                return;
            }

            try
            {
                // Read symbol table - standard 12-byte Unix nlist format
                int nsyms = (int)(header.a_syms / 12);  // 12 bytes per symbol (standard nlist)
                SymbolTableEntry[] symbols = new SymbolTableEntry[nsyms];

                fs.Seek(N_SYMOFF(header), SeekOrigin.Begin);
                for (int i = 0; i < nsyms; i++)
                {
                    // Standard Unix nlist structure (12 bytes)
                    symbols[i] = new SymbolTableEntry
                    {
                        n_strx = ReadFileUInt32(reader),   // Bytes 0-3: String offset
                        n_type = reader.ReadByte(),     // Byte 4: Type
                        n_other = reader.ReadByte(),    // Byte 5: Other
                        n_desc = ReadFileInt16(reader),    // Bytes 6-7: Desc
                        n_value = ReadFileUInt32(reader)   // Bytes 8-11: Value/address
                    };
                }

                // Read string table
                fs.Seek(N_STROFF(header), SeekOrigin.Begin);
                uint strsize = ReadFileUInt32(reader);
                byte[] stringData = new byte[strsize];
                fs.Seek(N_STROFF(header), SeekOrigin.Begin);
                reader.Read(stringData, 0, (int)strsize);

                // Display symbols
                Logger.Dbg("=== SYMBOL TABLE ===", Logger.LogLevel.Information);
                Logger.Dbg($"Total symbols: {Numeric.Num2Str((uint)nsyms, 4, Numeric.NumericPresentation.Decimal, false)}", Logger.LogLevel.Information);
                Logger.Dbg($"String table size: {Numeric.Num2Str(strsize, 4, Numeric.NumericPresentation.Decimal, false)} bytes", Logger.LogLevel.Information);
                Logger.Dbg("", Logger.LogLevel.Information);

                string headerLine = string.Format("{0,-4} {1,-20} {2,-12} {3,-10} {4}", "Idx", "Name", "Type", "Value", "Desc");
                Logger.Dbg(headerLine, Logger.LogLevel.Information);
                Logger.Dbg(string.Format("{0,-4} {1,-20} {2,-12} {3,-10} {4}", "---", "----", "----", "-----", "----"), Logger.LogLevel.Information);

                for (int i = 0; i < nsyms; i++)
                {
                    string name;
                    if (symbols[i].n_strx == 0)
                    {
                        name = "(null)";
                    }
                    else if (symbols[i].n_strx >= strsize)
                    {
                        name = "(invalid)";
                    }
                    else
                    {
                        // Extract null-terminated string
                        int strIdx = (int)symbols[i].n_strx;
                        int endIdx = strIdx;
                        while (endIdx < stringData.Length && stringData[endIdx] != 0)
                            endIdx++;
                        name = System.Text.Encoding.ASCII.GetString(stringData, strIdx, endIdx - strIdx);
                    }

                    string valueStr = Numeric.Num2Str(symbols[i].n_value, 4, Numeric.NumericPresentation.Hex, false);
                    string line = string.Format("{0,-4} {1,-20} {2,-12} {3,-10} {4}",
                        Numeric.Num2Str((uint)i, 4, Numeric.NumericPresentation.Decimal, false),
                        name.Length > 20 ? name.Substring(0, 20) : name,
                        symbols[i].GetTypeName(),
                        valueStr,
                        Numeric.Num2Str((uint)symbols[i].n_desc, 2, Numeric.NumericPresentation.Decimal, false));
                    Logger.Dbg(line, Logger.LogLevel.Information);
                }

                Logger.Dbg("", Logger.LogLevel.Information);
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Error reading symbol table: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        /// <summary>
        /// Display relocation tables
        /// </summary>
        private void DisplayRelocationTables(FileStream fs, BinaryReader reader, AoutHeader header)
        {
            Logger.Dbg("=== RELOCATION INFORMATION ===", Logger.LogLevel.Information);
            Logger.Dbg("", Logger.LogLevel.Information);

            try
            {
                // Text relocations
                if (header.a_trsize > 0)
                {
                    int nreloc = (int)(header.a_trsize / 8);  // 8 bytes per relocation
                    RelocationEntry[] relocs = new RelocationEntry[nreloc];

                    fs.Seek(N_TRELOFF(header), SeekOrigin.Begin);
                    for (int i = 0; i < nreloc; i++)
                    {
                        relocs[i] = ReadRelocationEntry(reader);
                    }

                    Logger.Dbg($"Text Relocations: {Numeric.Num2Str((uint)nreloc, 4, Numeric.NumericPresentation.Decimal, false)} entries", Logger.LogLevel.Information);
                    string headerLine = string.Format("{0,-10} {1,-10} {2,-8} {3,-8} {4,-8}",
                        "Address", "Symbol", "PCrel", "Length", "Extern");
                    Logger.Dbg(headerLine, Logger.LogLevel.Information);
                    Logger.Dbg(string.Format("{0,-10} {1,-10} {2,-8} {3,-8} {4,-8}",
                        "-------", "------", "-----", "------", "------"), Logger.LogLevel.Information);

                    for (int i = 0; i < nreloc; i++)
                    {
                        string addrStr = Numeric.Num2Str(relocs[i].r_address, 4, Numeric.NumericPresentation.Hex, false);
                        string line = string.Format("{0,-10} {1,-10} {2,-8} {3,-8} {4,-8}",
                            addrStr,
                            Numeric.Num2Str(relocs[i].r_symbolnum, 4, Numeric.NumericPresentation.Decimal, false),
                            relocs[i].r_pcrel ? "1" : "0",
                            Numeric.Num2Str(relocs[i].r_length, 1, Numeric.NumericPresentation.Decimal, false),
                            relocs[i].r_extern ? "1" : "0");
                        Logger.Dbg(line, Logger.LogLevel.Information);
                    }
                }
                else
                {
                    Logger.Dbg("Text Relocations: (none)", Logger.LogLevel.Information);
                }

                Logger.Dbg("", Logger.LogLevel.Information);

                // Data relocations
                if (header.a_drsize > 0)
                {
                    int nreloc = (int)(header.a_drsize / 8);  // 8 bytes per relocation
                    RelocationEntry[] relocs = new RelocationEntry[nreloc];

                    fs.Seek(N_DRELOFF(header), SeekOrigin.Begin);
                    for (int i = 0; i < nreloc; i++)
                    {
                        relocs[i] = ReadRelocationEntry(reader);
                    }

                    Logger.Dbg($"Data Relocations: {Numeric.Num2Str((uint)nreloc, 4, Numeric.NumericPresentation.Decimal, false)} entries", Logger.LogLevel.Information);
                    string headerLine = string.Format("{0,-10} {1,-10} {2,-8} {3,-8} {4,-8}",
                        "Address", "Symbol", "PCrel", "Length", "Extern");
                    Logger.Dbg(headerLine, Logger.LogLevel.Information);
                    Logger.Dbg(string.Format("{0,-10} {1,-10} {2,-8} {3,-8} {4,-8}",
                        "-------", "------", "-----", "------", "------"), Logger.LogLevel.Information);

                    for (int i = 0; i < nreloc; i++)
                    {
                        string addrStr = Numeric.Num2Str(relocs[i].r_address, 4, Numeric.NumericPresentation.Hex, false);
                        string line = string.Format("{0,-10} {1,-10} {2,-8} {3,-8} {4,-8}",
                            addrStr,
                            Numeric.Num2Str(relocs[i].r_symbolnum, 4, Numeric.NumericPresentation.Decimal, false),
                            Numeric.Num2Str(relocs[i].r_length, 1, Numeric.NumericPresentation.Decimal, false),
                            relocs[i].r_pcrel ? "1" : "0",
                            relocs[i].r_extern ? "1" : "0");
                        Logger.Dbg(line, Logger.LogLevel.Information);
                    }
                }
                else
                {
                    Logger.Dbg("Data Relocations: (none)", Logger.LogLevel.Information);
                }

                Logger.Dbg("", Logger.LogLevel.Information);
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Error reading relocation tables: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        /// <summary>
        /// Read a single relocation entry (8 bytes)
        /// </summary>
        private RelocationEntry ReadRelocationEntry(BinaryReader reader)
        {
            uint address = ReadFileUInt32(reader);
            uint packedFlags = ReadFileUInt32(reader);

            if (!lowByteFirst)
            {
                // struct relocation_info of a.out.h as the ND-500 lays it out: the first field is at
                // the top of the word. 24 bits symbol, pcrel, 2 bits length, extern, 4 bits unused.
                return new RelocationEntry
                {
                    r_address = address,
                    r_symbolnum = packedFlags >> 8,
                    r_pcrel = (packedFlags & 0x80) != 0,
                    r_length = (byte)((packedFlags >> 5) & 0x03),
                    r_extern = (packedFlags & 0x10) != 0
                };
            }

            return new RelocationEntry
            {
                r_address = address,
                r_symbolnum = packedFlags & 0x00FFFFFF,  // Lower 24 bits
                r_pcrel = (packedFlags & 0x01000000) != 0,  // Bit 24
                r_length = (byte)((packedFlags >> 25) & 0x03),  // Bits 25-26
                r_extern = (packedFlags & 0x08000000) != 0   // Bit 27
            };
        }

        /// <summary>
        /// Display string table
        /// </summary>
        private void DisplayStringTable(FileStream fs, BinaryReader reader, AoutHeader header)
        {
            try
            {
                fs.Seek(N_STROFF(header), SeekOrigin.Begin);
                uint strsize = ReadFileUInt32(reader);

                byte[] stringData = new byte[strsize];
                fs.Seek(N_STROFF(header), SeekOrigin.Begin);
                reader.Read(stringData, 0, (int)strsize);

                Logger.Dbg("=== STRING TABLE ===", Logger.LogLevel.Information);
                Logger.Dbg($"Total size: {Numeric.Num2Str(strsize, 4, Numeric.NumericPresentation.Decimal, false)} bytes", Logger.LogLevel.Information);
                Logger.Dbg("", Logger.LogLevel.Information);

                string headerLine = string.Format("{0,-6} {1}", "Offset", "String");
                Logger.Dbg(headerLine, Logger.LogLevel.Information);
                Logger.Dbg(string.Format("{0,-6} {1}", "------", "------"), Logger.LogLevel.Information);

                // First 4 bytes are the size
                int pos = 4;
                while (pos < strsize)
                {
                    if (stringData[pos] != 0)
                    {
                        // Find null terminator
                        int endPos = pos;
                        while (endPos < strsize && stringData[endPos] != 0)
                            endPos++;

                        string str = System.Text.Encoding.ASCII.GetString(stringData, pos, endPos - pos);
                        Logger.Dbg(string.Format("{0,-6} {1}", Numeric.Num2Str((uint)pos, 4, Numeric.NumericPresentation.Decimal, false), str), Logger.LogLevel.Information);

                        pos = endPos + 1;
                    }
                    else
                    {
                        pos++;
                    }
                }

                Logger.Dbg("", Logger.LogLevel.Information);
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Error reading string table: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        #endregion
    }
}
