//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.Text;

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// File type flags from the SINTRAN III file system.
    /// <para>
    /// This word lives at <see cref="ObjectEntry"/> byte offset 28 (the FileType word).
    /// The very same Indexed/Contiguous distinction is ALSO carried at runtime in the
    /// Open-File-Table (OFT) slot at word offset +5, where bit 0o10 (0x08) is the Indexed
    /// bit - i.e. the runtime OFT slot mirrors offset-28 bit 3 (see <see cref="Indexed"/>).
    /// </para>
    /// <para>
    /// OFT geometry (SINTRAN L version, VERIFIED): the table base OPTAB = octal 147515 =
    /// 0xCF4D, with 2 words per entry and 64 entries; the matching per-file
    /// descriptor/buffer pool BPOOL = 0xCFCD.
    /// </para>
    /// <para>
    /// Why the Indexed bit matters beyond the file system: when a file is connected as an
    /// ND-500 segment (CONNECT-FILE), this flag - TOGETHER WITH whether the file actually
    /// has disk pages backing it - governs whether the resulting segment is growable. A page
    /// fault on a segment that already has disk pages is serviced by swapping the existing
    /// page in (LNEWSWAP), regardless of the segment STATE; only a FRESH, UNBACKED writable
    /// segment must take the grow path, and that path is gated on the segment STATE nibble.
    /// See <c>SintranSegmentState</c> in the parent Sintran folder for the full grow rule.
    /// </para>
    /// </summary>
    [Flags]
    public enum FileTypeFlags : ushort
    {
        /// <summary>No file-type flags set.</summary>
        None = 0,
        /// <summary>T - Terminal file (character device).</summary>
        Terminal = 1 << 0,      // T - Terminal file
        /// <summary>P - Peripheral file.</summary>
        Peripheral = 1 << 1,    // P - Peripheral file
        /// <summary>S - Spooling file.</summary>
        Spooling = 1 << 2,      // S - Spooling file
        /// <summary>
        /// I - Indexed file. Bit 3 (0x08) of the offset-28 FileType word.
        /// <para>
        /// The same bit is mirrored at runtime in the OFT slot at word offset +5 as bit 0o10
        /// (0x08). An indexed file is grown lazily: pages are allocated the first time the
        /// file is written (ref ND-60.128.5:2151, "indexed the first time written"), so a
        /// freshly-created EMPTY indexed file legitimately has 0 pages (offset-52
        /// PagesInFile = 0) and a contiguous-shaped, zero-valued offset-60 FilePointer. That
        /// is NORMAL for an unwritten indexed file - it is NOT corruption and NOT a sign the
        /// Indexed flag was lost.
        /// </para>
        /// <para>
        /// Combined with disk backing, this flag decides whether a file-as-segment connect
        /// yields a growable segment (see the enum summary above and <c>SintranSegmentState</c>).
        /// </para>
        /// </summary>
        Indexed = 1 << 3,       // I - Indexed file
        /// <summary>C - Contiguous file.</summary>
        Contiguous = 1 << 4,    // C - Contiguous file
        /// <summary>A - Allocated file.</summary>
        Allocated = 1 << 5,     // A - Allocated file
        /// <summary>M - Magnetic tape file.</summary>
        MagTape = 1 << 6,       // M - Magnetic tape file
        /// <summary>L - Library file.</summary>
        Library = 1 << 7        // L - Library file
    }

    /// <summary>
    /// Header bits for ObjectEntry.
    /// </summary>
    [Flags]
    public enum ObjectEntryHeader : ushort
    {
        None = 0,
        Used = 1 << 15,         // U - Entry used
        WriteOpen = 1 << 14,    // W - Currently opened for write
        Reserved = 1 << 13,     // R - Reserved
        Modified = 1 << 12      // M - File modified
    }

    /// <summary>
    /// SINTRAN III ObjectEntry - 64-byte file metadata structure.
    ///
    /// Layout:
    ///   Offset  Size  Field
    ///   ------  ----  -----
    ///   0       2     Header (bit 15=Used, 14=Write, 13=Reserved, 12=Modified)
    ///   2       16    ObjectName (0x27 terminated)
    ///   18      4     Type/Extension (0x27 terminated)
    ///   22      2     NextVersion pointer
    ///   24      2     PrevVersion pointer
    ///   26      2     AccessBits (Public/Friend/Own)
    ///   28      2     FileType (T/P/S/I/C/A/M/L flags)
    ///   30      2     DeviceNumber
    ///   32      2     (Reserved)
    ///   34      2     ObjectIndex (UserIndex &lt;&lt; 8 | EntryOffset)
    ///   36      2     CurrentOpenCount
    ///   38      2     TotalOpenCount
    ///   40      4     DateCreated
    ///   44      4     LastDateOpenedForRead
    ///   48      4     LastDateOpenedForWrite
    ///   52      4     PagesInFile     (0 for a fresh, never-written indexed file - lazy alloc)
    ///   56      4     BytesInFile (stored as value-1)
    ///   60      4     FilePointer (block pointer; 0 / contiguous-shaped for an unwritten indexed file)
    ///
    /// Lazy-allocation note (VERIFIED, ref ND-60.128.5:2151 "indexed the first time
    /// written"): an indexed file allocates its pages only when it is first written.
    /// So a freshly-created EMPTY indexed file shows offset-52 PagesInFile = 0 and a
    /// zero-valued, contiguous-shaped offset-60 FilePointer. This is NORMAL for an
    /// unwritten indexed file, NOT corruption - do not "repair" it.
    /// </summary>
    public class ObjectEntry
    {
        public const int Size = 64;
        public const byte SintranStringEnd = 0x27;

        public ObjectEntryHeader Header { get; set; }
        public string ObjectName { get; set; } = "";
        public string Type { get; set; } = "";
        public ushort NextVersion { get; set; }
        public ushort PrevVersion { get; set; }
        public ushort AccessBits { get; set; }
        public FileTypeFlags FileType { get; set; }
        public ushort DeviceNumber { get; set; }
        public ushort Reserved { get; set; }
        public ushort ObjectIndex { get; set; }
        public ushort CurrentOpenCount { get; set; }
        public ushort TotalOpenCount { get; set; }
        public uint DateCreated { get; set; }
        public uint DateRead { get; set; }
        public uint DateWritten { get; set; }

        /// <summary>
        /// Offset 52: number of pages the file occupies on disk. For an indexed file this is
        /// allocated lazily on first write (ND-60.128.5:2151), so a freshly-created empty
        /// indexed file legitimately reports 0 here - that is normal, not corruption.
        /// </summary>
        public uint PagesInFile { get; set; }

        public uint BytesInFile { get; set; }

        /// <summary>
        /// Offset 60: block pointer. Because indexed-file pages are allocated lazily, an
        /// unwritten indexed file carries a zero-valued, contiguous-shaped pointer here until
        /// its first write; that shape does NOT mean the file lost its Indexed flag.
        /// </summary>
        public uint FilePointer { get; set; }

        /// <summary>
        /// Create an empty ObjectEntry.
        /// </summary>
        public ObjectEntry()
        {
        }

        /// <summary>
        /// Create an ObjectEntry for a terminal/character device.
        /// </summary>
        public static ObjectEntry CreateTerminal(string name, ushort deviceNumber)
        {
            return new ObjectEntry
            {
                Header = ObjectEntryHeader.Used,
                ObjectName = name ?? "TERMINAL",
                Type = "",
                FileType = FileTypeFlags.Terminal,
                DeviceNumber = deviceNumber,
                AccessBits = 0x1F,  // Full access
                CurrentOpenCount = 1,
                TotalOpenCount = 1
            };
        }

        /// <summary>
        /// Create an ObjectEntry for a file.
        /// </summary>
        public static ObjectEntry CreateFile(string name, string type, uint sizeBytes, FileTypeFlags fileTypeFlags)
        {
            return new ObjectEntry
            {
                Header = ObjectEntryHeader.Used,
                ObjectName = name ?? "",
                Type = type ?? "",
                FileType = fileTypeFlags,
                BytesInFile = sizeBytes,
                PagesInFile = (sizeBytes + 2047) / 2048,  // 2KB pages
                AccessBits = 0x07  // Read/Write/Append for owner
            };
        }

        /// <summary>
        /// Serialize to 64-byte big-endian buffer.
        /// </summary>
        public byte[] ToBuffer()
        {
            byte[] buffer = new byte[Size];

            // Offset 0-1: Header
            WriteBE16(buffer, 0, (ushort)Header);

            // Offset 2-17: ObjectName (16 bytes, 0x27 terminated)
            WriteSintranString(buffer, 2, ObjectName, 16);

            // Offset 18-21: Type (4 bytes, 0x27 terminated)
            WriteSintranString(buffer, 18, Type, 4);

            // Offset 22-23: NextVersion
            WriteBE16(buffer, 22, NextVersion);

            // Offset 24-25: PrevVersion
            WriteBE16(buffer, 24, PrevVersion);

            // Offset 26-27: AccessBits
            WriteBE16(buffer, 26, AccessBits);

            // Offset 28-29: FileType flags
            WriteBE16(buffer, 28, (ushort)FileType);

            // Offset 30-31: DeviceNumber
            WriteBE16(buffer, 30, DeviceNumber);

            // Offset 32-33: Reserved
            WriteBE16(buffer, 32, Reserved);

            // Offset 34-35: ObjectIndex
            WriteBE16(buffer, 34, ObjectIndex);

            // Offset 36-37: CurrentOpenCount
            WriteBE16(buffer, 36, CurrentOpenCount);

            // Offset 38-39: TotalOpenCount
            WriteBE16(buffer, 38, TotalOpenCount);

            // Offset 40-43: DateCreated
            WriteBE32(buffer, 40, DateCreated);

            // Offset 44-47: LastDateOpenedForRead
            WriteBE32(buffer, 44, DateRead);

            // Offset 48-51: LastDateOpenedForWrite
            WriteBE32(buffer, 48, DateWritten);

            // Offset 52-55: PagesInFile
            WriteBE32(buffer, 52, PagesInFile);

            // Offset 56-59: BytesInFile (stored as value-1)
            WriteBE32(buffer, 56, BytesInFile > 0 ? BytesInFile - 1 : 0);

            // Offset 60-63: FilePointer
            WriteBE32(buffer, 60, FilePointer);

            return buffer;
        }

        /// <summary>
        /// Deserialize from 64-byte big-endian buffer.
        /// </summary>
        public static ObjectEntry FromBuffer(byte[] buffer)
        {
            if (buffer == null || buffer.Length < Size)
                throw new ArgumentException("Buffer must be at least 64 bytes", nameof(buffer));

            ObjectEntry entry = new ObjectEntry
            {
                Header = (ObjectEntryHeader)ReadBE16(buffer, 0),
                ObjectName = ReadSintranString(buffer, 2, 16),
                Type = ReadSintranString(buffer, 18, 4),
                NextVersion = ReadBE16(buffer, 22),
                PrevVersion = ReadBE16(buffer, 24),
                AccessBits = ReadBE16(buffer, 26),
                FileType = (FileTypeFlags)ReadBE16(buffer, 28),
                DeviceNumber = ReadBE16(buffer, 30),
                Reserved = ReadBE16(buffer, 32),
                ObjectIndex = ReadBE16(buffer, 34),
                CurrentOpenCount = ReadBE16(buffer, 36),
                TotalOpenCount = ReadBE16(buffer, 38),
                DateCreated = ReadBE32(buffer, 40),
                DateRead = ReadBE32(buffer, 44),
                DateWritten = ReadBE32(buffer, 48),
                PagesInFile = ReadBE32(buffer, 52),
                BytesInFile = ReadBE32(buffer, 56) + 1,  // Stored as value-1
                FilePointer = ReadBE32(buffer, 60)
            };

            return entry;
        }

        #region Serialization Helpers

        private static void WriteBE16(byte[] buf, int offset, ushort val)
        {
            buf[offset] = (byte)(val >> 8);
            buf[offset + 1] = (byte)(val & 0xFF);
        }

        private static void WriteBE32(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)(val >> 24);
            buf[offset + 1] = (byte)((val >> 16) & 0xFF);
            buf[offset + 2] = (byte)((val >> 8) & 0xFF);
            buf[offset + 3] = (byte)(val & 0xFF);
        }

        private static ushort ReadBE16(byte[] buf, int offset)
        {
            return (ushort)((buf[offset] << 8) | buf[offset + 1]);
        }

        private static uint ReadBE32(byte[] buf, int offset)
        {
            return ((uint)buf[offset] << 24) |
                   ((uint)buf[offset + 1] << 16) |
                   ((uint)buf[offset + 2] << 8) |
                   buf[offset + 3];
        }

        private static void WriteSintranString(byte[] buf, int offset, string str, int maxLen)
        {
            int len = str?.Length ?? 0;
            if (len > maxLen) len = maxLen;

            for (int i = 0; i < len; i++)
            {
                buf[offset + i] = (byte)str[i];
            }

            if (len < maxLen)
            {
                buf[offset + len] = SintranStringEnd;
            }
        }

        private static string ReadSintranString(byte[] buf, int offset, int maxLen)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < maxLen; i++)
            {
                byte ch = buf[offset + i];
                if (ch == 0 || ch == SintranStringEnd || ch == 0xFF)
                    break;
                sb.Append((char)ch);
            }
            return sb.ToString();
        }

        #endregion
    }
}

#endif
