//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Readers.MacRom
{
    /// <summary>
    /// Reader for the <c>.symmap</c> binary format used by RetroCoreLabs
    /// MacTest to ship the 21 Apple MPW 3.5 Mac ROM symbol tables
    /// (MacintoshIIci, MacintoshIIfx, MacintoshSE, ...). Adopts the format
    /// verbatim so MacTest-generated <c>.symmap</c> files load directly
    /// into the RetroCore DAP symbol provider.
    /// </summary>
    /// <remarks>
    /// <para><b>Source format</b> (little-endian, version 1) — verbatim
    /// from <c>MacTest/src/RetroCoreLabs.Tools.MacTestLib/Trace/SymbolMap.cs:23-33</c>:</para>
    /// <code>
    /// Header (16 bytes):
    ///   +0   uint32   magic 'MSYM' (0x4D59534D LE)
    ///   +4   uint16   version (1)
    ///   +6   uint16   machineType ordinal (informational)
    ///   +8   uint32   symbolCount N
    ///   +12  uint32   nameBlobLen M
    ///
    /// Records[N], each 9 bytes:
    ///   uint32   address (LE) — ROM-relative offset, sorted ascending
    ///   uint32   nameOff (LE) — byte offset into name blob
    ///   uint8    flag (0=label, 1=entry, 2=data, 3=data+entry, 4=resource)
    ///
    /// NameBlob[M] — NUL-terminated UTF-8 strings.
    /// </code>
    ///
    /// <para><b>Flag mapping to <see cref="SymbolKind"/></b>:</para>
    /// <list type="bullet">
    ///   <item><description><c>0</c> label → <see cref="SymbolKind.Label"/></description></item>
    ///   <item><description><c>1</c> entry → <see cref="SymbolKind.Function"/></description></item>
    ///   <item><description><c>2</c> data → <see cref="SymbolKind.GlobalVariable"/></description></item>
    ///   <item><description><c>3</c> data+entry → <see cref="SymbolKind.Function"/> (entry takes priority for the kind, the data-aspect is informational only)</description></item>
    ///   <item><description><c>4</c> resource → <see cref="SymbolKind.Label"/></description></item>
    /// </list>
    ///
    /// <para><b>Caveats</b>:</para>
    /// <list type="bullet">
    ///   <item><description>Mac ROM symbols carry no source paths — Apple's MPW maps reference linker segment offsets only. <see cref="SymbolEntry.SourcePath"/> is always null; <see cref="SymbolEntry.Line"/> is always 0.</description></item>
    ///   <item><description>Addresses are ROM-relative offsets. The machine wiring adds the ROM base (0x40000000 for Mac IIci) before publishing to the DAP layer — or the reader's caller does it via the <c>baseAddress</c> parameter.</description></item>
    ///   <item><description>The Mac IIci ROM is 512 KB, addresses fit in 20 bits — but we use uint32 throughout for forward compatibility with PowerPC ROMs.</description></item>
    /// </list>
    /// </remarks>
    public static class MacRomSymMapReader
    {
        private const uint Magic = 0x4D59534Du; // 'MSYM' LE
        private const ushort SupportedVersion = 1;

        /// <summary>Header length in bytes.</summary>
        public const int HeaderSize = 16;

        /// <summary>Record length in bytes (address + nameOff + flag).</summary>
        public const int RecordSize = 9;

        /// <summary>
        /// Parse a <c>.symmap</c> byte blob and produce a
        /// <see cref="MacRomSymMapProvider"/>. The optional
        /// <paramref name="baseAddress"/> is added to every record's ROM
        /// offset so the returned addresses are absolute (e.g.
        /// <c>0x40000000</c> for Mac IIci).
        /// </summary>
        /// <param name="data">Raw <c>.symmap</c> bytes.</param>
        /// <param name="modulePath">Source file path for the <see cref="SymbolModule"/> entry. Surfaces in DAP <c>modules</c> response.</param>
        /// <param name="moduleName">Human-readable module name (e.g. "MacintoshIIci ROM").</param>
        /// <param name="baseAddress">Optional offset added to every record address. Use <c>0</c> for ROM-relative semantics, <c>0x40000000</c> for the Mac IIci CPU view.</param>
        /// <returns>A loaded provider, or <see cref="MacRomSymMapProvider.Empty"/> when <paramref name="data"/> is null or empty.</returns>
        /// <exception cref="InvalidDataException">Bad magic / unsupported version / truncated buffer.</exception>
        public static MacRomSymMapProvider FromBytes(byte[] data, string modulePath, string moduleName, uint baseAddress = 0)
        {
            if (data is null || data.Length == 0) return MacRomSymMapProvider.Empty;
            if (data.Length < HeaderSize)
                throw new InvalidDataException($".symmap too short ({data.Length} bytes; need >= {HeaderSize})");

            ReadOnlySpan<byte> span = data.AsSpan();
            uint magic = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(0, 4));
            if (magic != Magic)
                throw new InvalidDataException($".symmap bad magic 0x{magic:X8} (expected 0x{Magic:X8} 'MSYM')");

            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
            if (version != SupportedVersion)
                throw new InvalidDataException($".symmap unsupported version {version} (need {SupportedVersion})");

            ushort machineOrd = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
            uint blobLen = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(12, 4));

            int recordsStart = HeaderSize;
            long recordsLen = (long)count * RecordSize;
            long blobStart = recordsStart + recordsLen;
            long expected = blobStart + blobLen;
            if (data.Length < expected)
                throw new InvalidDataException($".symmap truncated: expected >= {expected} bytes, got {data.Length}");
            if (recordsLen > int.MaxValue || blobStart > int.MaxValue)
                throw new InvalidDataException($".symmap too large to address in 32-bit (count={count}, blobLen={blobLen})");

            SymbolTableBuilder builder = new SymbolTableBuilder();
            const uint moduleId = 1u; // single module — the ROM map
            for (uint i = 0; i < count; i++)
            {
                int rec = recordsStart + (int)(i * RecordSize);
                uint romOffset = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(rec, 4));
                uint nameOff = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(rec + 4, 4));
                byte flag = data[rec + 8];

                if (nameOff >= blobLen)
                    throw new InvalidDataException($".symmap record {i}: nameOff {nameOff} out of range (blobLen {blobLen})");

                string name = ReadName(span, (int)blobStart + (int)nameOff, (int)blobStart + (int)blobLen);
                SymbolKind kind = MapFlag(flag);
                uint absoluteAddr = unchecked(romOffset + baseAddress);

                SymbolEntry entry = new SymbolEntry(
                    name: name,
                    address: absoluteAddr,
                    endAddress: absoluteAddr,         // ROM maps have no explicit size; lookups use nearest-preceding
                    kind: kind,
                    attributes: SymbolAttributes.None,
                    binding: SymbolBinding.Global,    // ROM-resident symbols are all globally visible
                    visibility: SymbolVisibility.Default,
                    storage: StorageLocation.None,    // No structured storage info from MPW maps
                    typeString: null,
                    scopeFunctionName: null,
                    sourcePath: null,                  // Apple MPW maps don't carry source paths
                    line: 0,
                    moduleId: moduleId);
                builder.AddSymbol(entry);
            }

            FrozenSymbolTable table = builder.Freeze();
            SymbolModule[] modules = new SymbolModule[]
            {
                new SymbolModule(
                    id: moduleId,
                    name: moduleName,
                    path: modulePath,
                    symbolFilePath: modulePath,
                    symbolStatus: "loaded"),
            };

            return new MacRomSymMapProvider(table, modules, machineOrd);
        }

        /// <summary>Convenience overload — read the file from disk.</summary>
        /// <param name="path">Absolute or working-directory-relative path to a <c>.symmap</c> file.</param>
        /// <param name="moduleName">Human-readable module name. Defaults to the file name without extension.</param>
        /// <param name="baseAddress">Optional offset added to every record address.</param>
        /// <returns>A loaded provider, or <see cref="MacRomSymMapProvider.Empty"/> when the file is missing.</returns>
        public static MacRomSymMapProvider FromFile(string path, string? moduleName = null, uint baseAddress = 0)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return MacRomSymMapProvider.Empty;
            byte[] data = File.ReadAllBytes(path);
            return FromBytes(data, path, moduleName ?? Path.GetFileNameWithoutExtension(path), baseAddress);
        }

        /// <summary>Map the .symmap flag byte to the canonical <see cref="SymbolKind"/>.</summary>
        private static SymbolKind MapFlag(byte flag) => flag switch
        {
            0 => SymbolKind.Label,
            1 => SymbolKind.Function,
            2 => SymbolKind.GlobalVariable,
            3 => SymbolKind.Function,        // data+entry — entry takes priority
            4 => SymbolKind.Label,           // Mac OS resource — represent as a label
            _ => SymbolKind.Unknown,
        };

        /// <summary>Read a NUL-terminated UTF-8 string from <paramref name="span"/> starting at <paramref name="start"/>, bounded by <paramref name="endExclusive"/>.</summary>
        private static string ReadName(ReadOnlySpan<byte> span, int start, int endExclusive)
        {
            int end = start;
            while (end < endExclusive && span[end] != 0) end++;
            return Encoding.UTF8.GetString(span.Slice(start, end - start));
        }
    }
}
