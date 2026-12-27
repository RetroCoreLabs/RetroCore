using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileSystem.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using static RetroCore.Machines.ND100.Utilities.FileSystem.Common.BlockPointer;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.FSElement
{
    /// <summary>
    /// ND Filesystem file types.
    /// Most common file type is the IndexedFile
    /// </summary>
    [Flags]
    public enum FileTypes : ushort
    {
        TerminalFile = 1 << 0,    //T
        PeripheralFile = 1 << 1,  //P
        SpoolingFile = 1 << 2,    //S
        IndexedFile = 1 << 3,     //I
        ContiguousFile = 1 << 4,  // C
        AllocatedFile = 1 << 5,   // A
        MagneticTapeFile = 1 << 6, //M
        LibraryFile = 1 << 7      //L
    }

    /// <summary>
    /// An Object File Entry
    /// </summary>
    public class ObjectEntry : IDisposable
    {

        public ObjectEntry(Stream stream)
        {
            _Stream = stream;
            InitializeObjectEntry();
        }

        #region Internal variables
        /// <summary>
        /// 16 bit header object
        /// 
        /// Bit defintion
        /// 15 - (U) Entry used
        /// 14 - (W) Currently opened for write
        /// 13 - (R) Reserved
        /// 12 - (M) File Modified (Opened for write)
        /// 11 - 
        /// 10-0: Terminal number of last user opening the file. 0 if opened by RT Program. (Sintran III Montor calls, p565 ND-60228-1-EN)
        ///  8 - (F) User/OBject Entry Flag (0 for object entry)
        /// </summary>
        public uint Header { get; internal set; }

        /// <summary>
        /// Filename, max 16 characters
        /// </summary>
        public string ObjectName { get; internal set; }

        /// <summary>
        /// File type, max 4 charcaters
        /// </summary>
        public string Type { get; internal set; }
        public uint ObjectEntryNextVersion { get; internal set; }
        public uint ObjectEntryPrevVersion { get; internal set; }

        /// <summary>
        /// Bits 14-9:  Public access permissions (6 bits)
        /// Bits 9-4:   Friend access permissions(6 bits)
        /// Bits 4-0:   Own access permissions (5 bits)
        /// </summary>
        public uint AccessBits { get; internal set; }
        public string AccessBitsOWN {  get {  return GetAccess(FileAccessType.OWN); }}
        public string AccessBitsFriend { get { return GetAccess(FileAccessType.FRIEND); } }
        public string AccessBitsPublic { get { return GetAccess(FileAccessType.PUBLIC); } }

        public FileTypes FileType { get; internal set; }
        public string FileTypeAsText { get; internal set; }
        public uint DeviceNumber { get; internal set; }
        public uint UserIndexOfReservingUser { get; internal set; }
        public uint ObjectIndexOfThisObjectEntry { get; internal set; }

        /// <summary>
        /// A key that uniquely identifies this entry's slot in the object file.
        /// </summary>
        /// <remarks>
        /// <para><b>Why <see cref="ObjectIndexOfThisObjectEntry"/> cannot be used</b></para>
        /// That value is the on-disk word at entry offset 34: the owner in the high byte and
        /// the slot WITHIN the object block in the low byte. The low byte is 8 bits, so it
        /// cannot distinguish slot 0 of a user's first object block from slot 0 of their
        /// second — both encode as <c>user &lt;&lt; 8</c>. Using it as a dictionary key made
        /// the 257th file collide with the 1st and get dropped as a "duplicate object key".
        /// <para>
        /// The physical location does not have that problem: a directory page block ID plus
        /// the slot within that page names exactly one entry on the whole pack.
        /// </para>
        /// <para>
        /// Doc: <c>DOCS/NDFS-Object-Blocks.md</c>.
        /// </para>
        /// </remarks>
        public long CacheKey => ((long)BlockIDReference * 32) + BlockIDEntry;
        public string UserName { get; internal set; } // Helper property - Set from UserFile via UserIndex
        public uint CurrentOpenCount { get; internal set; }
        public uint TotalOpenCount { get; internal set; }

        public uint DateCreated { get; set; }
        public uint LastDateOpenedForRead { get; set; }
        public uint LastDateOpenedForWrite { get; set; }
        public uint PagesInFile { get; set; }
        public uint BytesInFile { get; set; }

        /// <summary>
        /// Pointer to where data lves
        /// * Index block when filetype is I
        /// * First contiguois block when filetype is C
        /// 
        /// </summary>
        public BlockPointer FilePointer { get; set; }

        /// <summary>
        /// Reference to the block ID on disk. Set when object is loaded from disk
        /// </summary>
        public int BlockIDReference { get; internal set; } = -1;

        /// <summary>
        /// Reference to the entry in the Block on disk.Set when object is loaded from disk
        /// </summary>
        public int BlockIDEntry { get; internal set; } = -1;
        public bool Deleted { get; internal set; } = true;



        #endregion Internal variables

        public enum FileAccessType
        {
            PUBLIC,
            FRIEND,
            OWN
        }

        [Flags]
        public enum FileAccessBits
        {
            /// <summary>
            /// NO ACCESS
            /// </summary>
            NONE = 0,

            /// <summary>
            /// Read
            /// </summary>
            READ = 1<<0,

            /// <summary>
            /// Write
            /// </summary>
            WRITE = 1<<1,

            /// <summary>
            /// Append to file
            /// </summary>
            APPEND = 1<<2,

            /// <summary>
            /// Common ??
            /// </summary>
            COMMON = 1<<3, 

            /// <summary>
            /// Directory = Allows creating, deleting, changing access mode, and creating new versions.
            /// </summary>
            DIRECTORY = 1<<4, // Directory file
        }

        public string GetAccess(FileAccessType fat)
        {
            /// Bits 15-10:  Public access permissions (5 bits)
            /// Bits 9-5:   Friend access permissions(5 bits)
            /// Bits 4-0:   Own access permissions (5 bits)
            FileAccessBits abits = 0;

            switch (fat)
            {
                case FileAccessType.PUBLIC:
                    /// Public access bits are in bits 14-9
                    abits = (FileAccessBits)((this.AccessBits >> 10) & 0x1F); // Keep 5 bits
                    break;
                case FileAccessType.FRIEND:
                    /// Friend access bits are in bits 9-4
                    abits = (FileAccessBits)((this.AccessBits >> 5) & 0x1F); // Keep 5 bits
                    break;
                case FileAccessType.OWN:
                    // Own access bits are in bits 4-0
                    abits = (FileAccessBits)(this.AccessBits & 0x1F); // Keep 5 bits
                    break;
                default:
                    break;
            }            

            return $"{abits}";
        }

        /// <summary>
        /// Clear block information and name it "DELETED" 
        /// </summary>
        internal void MarkDeleted()
        {
            Header = 0;

            Type = "";
            ObjectName = "DELETED";

            ObjectIndexOfThisObjectEntry = 0;

            ObjectEntryNextVersion = ObjectIndexOfThisObjectEntry;
            ObjectEntryPrevVersion = ObjectIndexOfThisObjectEntry;

            AccessBits = 0;
            FileType = 0;
            UserIndexOfReservingUser = 0;

            PagesInFile = 0;
            BytesInFile = 0;

            CurrentOpenCount = 0;
            TotalOpenCount = 0;

            DateCreated = 0;
            LastDateOpenedForRead = 0;
            LastDateOpenedForWrite = 0;

            FilePointer = new BlockPointer(0, BlockPointer.PointerType.Contiguous); // clear pointer to file
        }

        void InitializeObjectEntry()
        {

            Type = "";
            ObjectName = "";

            ObjectIndexOfThisObjectEntry = 0;

            ObjectEntryNextVersion = ObjectIndexOfThisObjectEntry;
            ObjectEntryPrevVersion = ObjectIndexOfThisObjectEntry;

            Header = 0x9000;
            AccessBits = 0x3FF; // TODO ?  0x4F7?
            FileType = 0;


            DeviceNumber = 0;
            UserIndexOfReservingUser = 0;

            CurrentOpenCount = 0;
            TotalOpenCount = 0;

            DateCreated = 0;
            LastDateOpenedForRead = 0;
            LastDateOpenedForWrite = 0;

            PagesInFile = 0;
            BytesInFile = 0;

            FilePointer = new BlockPointer(0);
        }

        /// <summary>
        /// Copy from source ObjectFile
        /// </summary>
        /// <param name="sourceFile"></param>
        /// <param name="fileEntry"></param>
        internal void CopyFromObjectFile(ObjectEntry sourceFile)
        {
            InitializeObjectEntryFileInfo(sourceFile.ObjectName + "." + sourceFile.Type);


            this.BytesInFile = sourceFile.BytesInFile;
            this.PagesInFile = sourceFile.PagesInFile;

            this.AccessBits = sourceFile.AccessBits;

            this.DateCreated = sourceFile.DateCreated;
            this.LastDateOpenedForRead = sourceFile.LastDateOpenedForRead;
            this.LastDateOpenedForWrite = sourceFile.LastDateOpenedForWrite;
        }

        /// <summary>
        /// Set meta information about when the file was created from a DateTime object
        /// </summary>
        /// <param name="dateCreated"></param>
        public void SetDateCreated(DateTime dateCreated)
        {
            // Y2K "hack"/fix
            while (dateCreated.Year > 1995)
                dateCreated = dateCreated.AddYears(-1);

            DateCreated = DateHelper.ToNDDate((DateTime)dateCreated);
            this.LastDateOpenedForRead = DateCreated;
            this.LastDateOpenedForWrite = DateCreated;
        }


        /// <summary>
        /// Initialize an existing OE with a new file info
        /// </summary>
        /// <param name="filname"></param>
        /// <param name="ext"></param>
        public bool InitializeObjectEntryFileInfo(string filname)
        {

            InitializeObjectEntry();
            SetFileName(filname);

            return true;
        }
        /// <summary>
        /// In a newly created/added ObjectEntry youy MUST update userIndex and ObjectIndex before saving
        /// </summary>
        /// <param name="userIndex"></param>
        /// <param name="fileEntry"></param>
        /// <returns></returns>
        public bool SetObjectEntryIndex(uint userIndex, uint fileEntry)
        {

            if (fileEntry > 255) return false;

            UserIndexOfReservingUser = userIndex;
            ObjectIndexOfThisObjectEntry = userIndex << 8 | fileEntry; // High 8 bits= UserIndex, Lo 8 bits = fileIEntry
            ObjectEntryNextVersion = ObjectIndexOfThisObjectEntry;
            ObjectEntryPrevVersion = ObjectIndexOfThisObjectEntry;
            return true;
        }

        /// <summary>
        /// Set a filename in the ObjectEntry. It will be made as "valid" as possible.
        /// </summary>
        /// <param name="filename"></param>
        internal void SetFileName(string filename)
        {
            filename = filename.Replace(":", "."); // PATH object need "." for separation of extension.
            string name = Path.GetFileNameWithoutExtension(filename);
            string ext = Path.GetExtension(filename);


            name = name.Replace(".", "").ToUpper();// remove potential "."
            ext = ext.Replace(".", "").ToUpper(); ; // remove potential "."
            if (ext.Length > 3)
                Type = ext.Substring(0, 4);
            else
                Type = ext;

            if (name.Length > 16)
                ObjectName = name.Substring(0, 16);
            else

                ObjectName = name;
        }


        public void SetFileSize(uint fileSize)
        {
            BytesInFile = fileSize;
            PagesInFile = (fileSize / 2048) + 1;
        }

        public void SetIndexPointer(uint blockID)
        {
            FileType = FileTypes.IndexedFile;
            FilePointer = new BlockPointer(blockID, PointerType.Indexed);
        }


        /// <summary>
        /// Check if FILENAME is a valid SINTRAN filename
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        bool IsValidFilename(string input)
        {
            // Define a regular expression pattern that matches uppercase letters (A-Z), numbers (0-9), and hyphens (-).
            string pattern = @"^[A-Z0-9\-]+$";

            // Use Regex.IsMatch to check if the input matches the pattern.
            return Regex.IsMatch(input, pattern);
        }

        /// <summary>
        /// Validate if ObjectEntry contains valid data
        /// 1. Valid Filename
        /// 2. Valid attributes (?)
        /// </summary>
        /// <returns></returns>
        public bool IsValidFile()
        {
            if (ObjectName.Length > 16) return false;

            if (!IsValidFilename(ObjectName))
            {
                return false;
            }

            // TODO: Add more validation
            return true;
        }

        public void CalculateAttributes()
        {
            string t = "";
            if (FileType.HasFlag(FileTypes.TerminalFile)) t += "T"; // Terminal file
            if (FileType.HasFlag(FileTypes.PeripheralFile)) t += "P"; // Peripheral file
            if (FileType.HasFlag(FileTypes.SpoolingFile)) t += "S"; // Spooling file
            if (FileType.HasFlag(FileTypes.IndexedFile)) t += "I"; // Indexed file
            if (FileType.HasFlag(FileTypes.ContiguousFile)) t += "C"; // Contiguous file
            if (FileType.HasFlag(FileTypes.AllocatedFile)) t += "A"; // Allocated file
            if (FileType.HasFlag(FileTypes.MagneticTapeFile)) t += "M"; // Magnetic tape file
            if (FileType.HasFlag(FileTypes.LibraryFile)) t += "L"; // Library file

            FileTypeAsText = t;
        }



        #region Stream options - that require a stream object set

        private Stream _Stream;


        public void SetStream(Stream stream)
        {
            _Stream = stream;
        }
        /// <summary>
        /// Returns a copy of the File from the Directory in a new MemoryStream
        /// </summary>
        /// <param name="diskStream"></param>
        /// <returns></returns>
        public Stream GetFileBytes()
        {
            if (_Stream == null) return null;

            MemoryStream ms;

            NDDiskBlock indexBlock = new(_Stream, BlockType.IndexBlock);
            NDDiskBlock dataBlock = new(_Stream, BlockType.Data);
            ms = new MemoryStream((int)BytesInFile);

            // Read Index Block
            if (!indexBlock.ReadBlock(FilePointer))
            {
                Logger.Dbg($"Unable to read Index Block for file '{ObjectName}', FilePointer={FilePointer}");
                return null;
            }

            uint bytesLeft = BytesInFile;

            List<BlockPointer> allPages = indexBlock.GetAllBlockPointersForFile(BytesInFile);
            foreach (var p in allPages)
            {
                bool blockIsValid = false;

                if (p.BlockID == 0)
                {
                    // Special case "empty" page
                    dataBlock.Fill(0x00);
                    blockIsValid = true;
                }
                else
                {
                    blockIsValid = dataBlock.ReadBlock(p);
                }

                if (blockIsValid)
                {
                    if (bytesLeft > 2048)
                    {
                        ms.Write(dataBlock.Bytes, 0, 2048);
                        bytesLeft -= 2048;
                    }
                    else
                    {
                        ms.Write(dataBlock.Bytes, 0, (int)bytesLeft);
                        bytesLeft = 0;
                    }
                }
                else
                {
                    Logger.Dbg($"Unable to read Data Block {p} for file {ObjectName} IndexBlock type={FilePointer.Type}");
                    return null;
                }
            }

            return ms;

        }


        public List<BlockPointer> GetAllBlockPointersForFile()
        {

            if (_Stream == null) return null;

            NDDiskBlock indexBlock = new(_Stream, BlockType.IndexBlock);

            if (FilePointer.BlockID == 0) return null; // Block 0 is MasterBlock. So this is not a valid file-pointer

            // Read Index Block
            if (!indexBlock.ReadBlock(FilePointer))
            {
                Logger.Dbg($"Unable to read Index Block for file {ObjectName}");
                return null;
            }

            return indexBlock.GetAllBlockPointersForFile(BytesInFile);
        }


#if _old_
        /// <summary>
        /// Returns a copy of the File from the Directory in a new MemoryStream
        /// </summary>
        /// <param name="diskStream"></param>
        /// <returns></returns>
        public List<uint> GetFileBlocks()
        {
            if (_Stream == null) return null;

            MemoryStream ms;

            NDDiskBlock indexBlock = new(_Stream, BlockType.IndexBlock);

            List<uint> blockList = new List<uint>();


            // Read Index Block
            if (!indexBlock.ReadBlock(FilePointer.BlockID))
            {
                Logger.Dbg($"Unable to read Index Block for file {ObjectName}");
                return null;
            }

            uint filePages = (BytesInFile + 2047) / 2048;
            uint bytesLeft = BytesInFile;

            switch (FilePointer.Type)
            {
                case PointerType.Contiguous:
                    // All blocks are Contiguous, one after the othe - starting with FilePointer
                    uint ciBlockID = FilePointer.BlockID;

                    for (int i = 0; i < filePages; i++)
                    {                        
                        //if (dataBlock.ReadBlock(diskStream, ciBlockID))
                        if (true)
                        {
                            blockList.Add(ciBlockID);

                            // move on to the next block
                            ciBlockID++;

                        }
                        else
                        {
                            Logger.Dbg($"Unable to read Data Block {i} [{ciBlockID}] for file {ObjectName} type {FilePointer.Type}");
                            return null;
                        }
                    }
                    break;
                case PointerType.Indexed:
                    //Debug.Assert(false); // This hasnt been debugged - debugged 13.10.2023 on an image of a real drive. Seems to work.
                    // Indexed file uses the Index Block to point to all data blocks

                    uint IndexPageLimit = 512;
                    if (filePages > IndexPageLimit)
                    {
                        Logger.Dbg($"FilePages is {filePages} for file {ObjectName}  type {FilePointer.Type}. Limit is {IndexPageLimit}!!", Logger.LogLevel.Error);
                        filePages = IndexPageLimit;

                        // probably something wrong, return error
                        return null;
                    }

                    for (uint i = 0; i < filePages; i++)
                    {
                        uint dataBlockPointer = indexBlock.Read2Word(i * 4);

                        if (true)
                        //if (dataBlock.ReadBlock(diskStream, dataBlockPointer))
                        {
                            blockList.Add(dataBlockPointer);
                        }
                        else
                        {
                            Logger.Dbg($"Unable to read Data Block {i} [{dataBlockPointer}] for file {ObjectName}  type {FilePointer.Type}");
                            return null;
                        }
                    }
                    break;
                case PointerType.SubIndexed:
                    Debug.Assert(false); // This hasnt been debugged
                                         // SubIndexed file uses the Index Block to point to a list of Index Blocks  (that again point to datablocks)

                    break;

                default:
                    Logger.Dbg($"ERROR - Unexpected file type [{FilePointer.Type}]");
                    return null;
            }

            return blockList;
        }
#endif // _old_

        #endregion  Stream options - that require a stream object set

        #region Dispose functionality 

        private bool disposedValue;
        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    // TODO: dispose managed state (managed objects)
                    // Release reference to stream
                    _Stream = null;
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~ObjectEntry()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }



        #endregion Dispose functionality 
    }
}
