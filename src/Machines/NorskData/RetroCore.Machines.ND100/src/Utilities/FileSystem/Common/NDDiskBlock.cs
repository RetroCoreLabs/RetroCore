using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSElement;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSObject;
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Security.AccessControl;
using System.Text;
using System.Threading.Tasks;
using static RetroCore.Machines.ND100.Utilities.FileSystem.Common.BlockPointer;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.Common
{

    public enum BlockType
    {
        Unknown,
        IndexBlock,
        MasterBlock,
        ObjectFile,
        UserFile,
        Data
    }

    /// <summary>
    /// Helper class to access ND block information
    /// It will first be read into memory, and after you can read information from it
    /// 
    /// TODO: Add manipulation and write back 
    /// </summary>
    public class NDDiskBlock : IDisposable
    {

        #region Constructor
        public NDDiskBlock()
        {
            BlockType = BlockType.Unknown;
            Clear();
        }

        public NDDiskBlock(Stream stream)
        {
            BlockType = BlockType.Unknown;
            _stream = stream;
            Clear();
        }
        public NDDiskBlock(BlockType type)
        {            
            BlockType = type;
            Clear();
        }

        public NDDiskBlock(Stream stream,BlockType type)
        {
            _stream = stream;
            BlockType = type;
            Clear();
        }


        void Clear()
        {
            blockData = new byte[PAGE_SIZE];
            Array.Fill<byte>(blockData, 0);
            readFromDisk = false;
            isDirty = false;
        }

        public void Fill(byte fillValue)
        {
            Array.Fill<byte>(blockData, fillValue);
            isDirty = true;
        }

        #endregion Constructor

        #region Internal variables

        BlockType BlockType = BlockType.Unknown;

        public const int PAGE_SIZE = 2048;
        byte[] blockData;

        /// <summary>
        /// Had the block been read from disk successfully?
        /// </summary>
        bool readFromDisk;

        /// <summary>
        /// Has the Block been changes
        /// </summary>
        bool isDirty;

        #endregion Internal variables

        #region Public Properties of the Block object
        /// <summary>
        /// The Block id when read from disk
        /// </summary>
        public int BlockID
        {
            get
            {
                if (BlockPointer != null)
                    return (int)BlockPointer.BlockID;

                return -1;
            }
        }

        /// <summary>
        /// The BlockPointer (Block Type + BlockID) set when reading from disk
        /// </summary>
        public BlockPointer BlockPointer { get; private set; }

        public byte[] Bytes { get { return blockData; } }



        #endregion Public Properties of the Block object

        #region Read and Write Block

        Stream _stream;
        private bool disposedValue;

        public void SetStream(Stream stream)
        {
            _stream = stream;
        }

        public bool ReadBlock(BlockPointer bp)
        {

            if (_stream == null) return false;
            if (bp == null) return false;

            this.BlockPointer = bp;

            long blockStart = bp.BlockID * PAGE_SIZE;

            if (_stream.Length < blockStart) return false;
            if (_stream.Seek(blockStart, SeekOrigin.Begin) != blockStart) return false;

            int newPos = _stream.Read(blockData, 0, blockData.Length);
            if (newPos < 0) return false;

            readFromDisk = true;
            isDirty = false;
            return true;
        }

        public bool ReadBlock(uint blockID)
        {            
            return ReadBlock(new BlockPointer(blockID));
        }

        /// <summary>
        /// Write the block back to disk from the same place is was read
        /// </summary>
        /// <returns></returns>
        public bool WriteBlock()
        {
            if (!readFromDisk) return false;
            if (_stream == null) return false;

            long blockStart = BlockPointer.BlockID * PAGE_SIZE;
            if (_stream.Seek(blockStart, SeekOrigin.Begin) != blockStart) return false;
            try
            {
                _stream.Write(blockData, 0, blockData.Length);
                _stream.Flush();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Exception in WriteBlock: " + ex.Message);
                return false;
            }

            isDirty = false;
            return true;
        }

        /// <summary>
        /// Write the block back to disk on the given blockID
        /// </summary>
        /// <param name="blockID"></param>
        /// <returns></returns>
        public bool WriteBlock(uint blockID)
        {
            if (_stream == null) return false;

            // Todo: Add validation of block address
            long blockStart = blockID * PAGE_SIZE;
            if (_stream.Seek(blockStart, SeekOrigin.Begin) != blockStart) return false;

            try
            {
                _stream.Write(blockData, 0, blockData.Length);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Exception in WriteBlock: " + ex.Message);
                return false;
            }
            isDirty = false;
            return true;
        }
        #endregion Read and Write Block

        #region Read and Write Content of Block

        /// <summary>
        /// Read a string from the Block
        /// </summary>
        /// <param name="offset"></param>
        /// <param name="maxSize"></param>
        /// <returns></returns>
        public string ReadString(uint offset, int maxSize)
        {
            string result = string.Empty;

            for (int i = 0; i < maxSize; i++)
            {
                byte b = blockData[offset + i];
                if (b == 0x27) return result; // END of string
                result += Convert.ToChar(b);
            }

            return result;
        }

        /// <summary>
        /// Write a string into the block
        /// </summary>
        /// <param name="offset"></param>
        /// <param name="maxSize"></param>
        /// <param name="s"></param>
        /// <returns></returns>
        public bool WriteString(uint offset, int maxSize, string s)
        {
            if (s.Length < maxSize) s += (char)0x27;
            for (int i = 0; i < maxSize; i++)
            {
                byte b = 0;

                if (i < s.Length) b = (byte)s[i];
                blockData[offset + i] = b;
                isDirty = true;
            }

            return true;
        }



        /// <summary>
        /// Read Byte
        /// </summary>
        /// <param name="offset">In WORD's </param>
        /// <returns></returns>
        public byte ReadByte(uint offset)
        {
            return blockData[offset];

        }


        /// <summary>
        /// Read Byte
        /// </summary>
        /// <param name="offset">In WORD's </param>
        /// <param name="b">The byte to write.</param>
        /// <returns></returns>
        public void WriteByte(uint offset, byte b)
        {
            blockData[offset] = b;
            isDirty = true;
        }

        /// <summary>
        /// Read Word
        /// </summary>
        /// <param name="offset">In WORD's </param>
        /// <returns></returns>
        public ushort ReadWord(uint offset)
        {
            uint hi = blockData[offset];
            uint lo = blockData[offset + 1];

            return (ushort)(hi << 8 | lo);
        }


        /// <summary>
        /// Write Word
        /// </summary>
        /// <param name="offset">In WORD's </param>
        /// <param name="w">The word to write.</param>
        /// <returns></returns>
        public void WriteWord(uint offset, ushort w)
        {
            byte hi = (byte)(w >> 8 & 0xFF);
            byte lo = (byte)(w & 0xFF);

            blockData[offset] = hi;
            blockData[offset + 1] = lo;

            isDirty = true;
        }


        /// <summary>
        /// Read INT
        /// </summary>
        /// <param name="offset">In WORD's </param>
        /// <returns></returns>
        public uint Read2Word(uint offset)
        {
            int lsh = 24;

            uint result = 0;
            for (int i = 0; i < 4; i++)
            {
                uint b = blockData[offset + i];
                result = result | b << lsh;
                lsh -= 8;

            }

            return result;
        }


        /// <summary>
        /// Get a block pointer from this block
        /// </summary>
        /// <param name="pointerOffset"></param>
        /// <returns></returns>
        public BlockPointer GetBlockPointer(uint pointerOffset)
        {
            // Can be all kinds of pointer types! removed check!
            //if (this.BlockPointer.Type != PointerType.Indexed)  return null; // Not a index block, what is happening ?

            uint offset = pointerOffset * 4; // each pointer takes 2 words/4 bytes
            if (offset > 2044) return null;
            return new BlockPointer(Read2Word(offset));
        }


        /// <summary>
        /// Set a block pointer in this block
        /// </summary>
        /// <param name="pointerOffset"></param>
        /// <param name="pt">The block pointer to store.</param>
        /// <returns></returns>
        public bool SetBlockPointer(uint pointerOffset, BlockPointer pt)
        {
            // Can be all kinds of pointer types! removed check!
            //if (this.BlockPointer.Type != PointerType.Indexed) return false; // Not a index block, what is happening ?

            uint offset = pointerOffset * 4; // each pointer takes 2 words/4 bytes
            if (offset > 2044) return false;
            Write2Word(offset, pt.Native);

            return true;
        }


        /// <summary>
        /// Write int to block
        /// </summary>
        /// <param name="offset"></param>
        /// <param name="w2"></param>
        /// <returns></returns>
        public uint Write2Word(uint offset, uint w2)
        {
            int rsh = 24;

            uint result = 0;
            for (int i = 0; i < 4; i++)
            {
                byte b = (byte)(w2 >> rsh & 0xFF);
                blockData[offset + i] = b;
                rsh -= 8;
            }
            isDirty = true;

            return result;
        }

        /// <summary>
        /// Write byte array into Block object
        /// </summary>
        /// <param name="offset"></param>
        /// <param name="bytes"></param>
        /// <returns></returns>
        internal bool WriteBytes(int offset, byte[] bytes)
        {

            // Validation
            if (bytes == null) return false;
            if (bytes.Length > PAGE_SIZE) return false;
            if (offset + bytes.Length > PAGE_SIZE) return false;

            for (int i = 0; i < bytes.Length; i++)
            {
                blockData[offset + i] = bytes[i];
            }

            isDirty = true;

            return true;
        }

        #endregion Read Content of Block

        #region security

        public string md5()
        {
            using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] hashBytes = md5.ComputeHash(blockData);
                return Convert.ToHexString(hashBytes);
            }
        }
        #endregion security


        #region Bitmap Block
        internal bool IsBitSet(int blockOffset)
        {
            uint wordOffset = (uint)(blockOffset / 16);
            if (wordOffset > PAGE_SIZE) return false;

            ushort bits = this.ReadWord(wordOffset * 2);

            if (bits == 0) return false;

            ushort bitPosition = (ushort)(blockOffset - (wordOffset * 16));
            //bitPosition = (ushort)(16 - bitPosition); // Seems bitusage starts with high bits

            bool isBitSet = (bits & (1 << bitPosition)) != 0;

            //if (!isBitSet) Debug.Assert(false);
            return isBitSet;

        }

        internal bool BitSet(int blockOffset, bool value)
        {
            uint wordOffset = (uint)(blockOffset / 16);
            if (wordOffset > PAGE_SIZE) return false;

            ushort bits = this.ReadWord(wordOffset * 2);

            ushort bitPosition = (ushort)(blockOffset - (wordOffset * 16));

            if (value)
            {
                // Set bit
                bits = (ushort)(bits | 1 << bitPosition);
            }
            else
            {
                // Clear bit
                bits = (ushort)(bits & ~(1 << bitPosition));
            }
            this.WriteWord(wordOffset * 2, bits);

            return true;
        }
        #endregion Bitmap Block

        #region ObjectEntry (= File object)
        /// <summary>
        /// Initialize an ObjectEntry object from a section of the loaded page
        /// </summary>
        /// <param name="entry">Up to 32 entries pr page</param>
        /// <returns></returns>
        internal ObjectEntry GetObjectEntry(uint entry)
        {

            if (entry > 32) return null;
            ObjectEntry file = new ObjectEntry(_stream);

            // Point to this block
            file.BlockIDEntry = (int)entry;
            file.BlockIDReference = (int)this.BlockID;

            uint offset = entry * 64;
            file.Header = ReadWord(offset); //

            /* Example dump from filsys-inv
             
            User 000  object entry 0011 dump:

            110000            U/W/R/M  Term. no of reserving user
            040503 041517 052516 052123 023400 000000 000000 000000 ACCOUNTS
            042101 052101    Type  ( DATA )
            000011 000011    Pointers to next and previous version
            000167           Access word
            000010           OBJBL (bits 017-014)/TEMP/L/M/A/C/I/S/P/T
            000000           Device number
            000000           Main dir index / User index of reserving user
            000011           Object index of this entry
            000000 000002    Current and total open count
            104000 023664    Date created  ( 1984.0.0  02.30.52 )
            104000 023664    Last date opened for read  ( 1984.0.0  02.30.52 )
            104000 023664    Last date opened for write  ( 1984.0.0  02.30.52 )
            000000 000001    Pages in file
            000000 000005    Max. byte pointer
            040000 022372    File pointer
            */

            // If bit 15 (U-used) set
            if ((file.Header & 1 << 15) != 0)
            {

                // Section 3.1.4, Page 3-4 of ND-60052-04-EN NORD FILE SYSTEM
                file.ObjectName = ReadString(offset + 2, 16);  // File name
                file.Type = ReadString(offset + 18, 4); // 4 charecters
                file.ObjectEntryNextVersion = ReadWord(offset + 22);
                file.ObjectEntryPrevVersion = ReadWord(offset + 24);
                file.AccessBits = ReadWord(offset + 26); // Same as for Friends in UserEntry (Public Access, Friends Accces, Owener access)

                file.FileType = (FileTypes)ReadWord(offset + 28); //L M A C I B P T
                file.CalculateAttributes();

                file.DeviceNumber = ReadWord(offset + 30);


                // Bytes 32-33 : Unknown                                
                file.UserIndexOfReservingUser = ReadByte(offset + 34); // User index in main directory of reserving user (Max 255)
                file.ObjectIndexOfThisObjectEntry = ReadWord(offset + 34); // Object index of this object entry = [USER-8bits][Offset-8bits

                file.CurrentOpenCount = ReadWord(offset + 36);
                file.TotalOpenCount = ReadWord(offset + 38);
                file.DateCreated = Read2Word(offset + 40);
                file.LastDateOpenedForRead = Read2Word(offset + 44);
                file.LastDateOpenedForWrite = Read2Word(offset + 48);
                file.PagesInFile = Read2Word(offset + 52);
                file.BytesInFile = Read2Word(offset + 56) + 1;
                file.FilePointer = new BlockPointer(Read2Word(offset + 60));

                //Debug.WriteLine($"Objectname: {file.ObjectName}  UserIndexOfReservingUser={file.UserIndexOfReservingUser} ObjectIndexOfThisObjectEntry={file.ObjectIndexOfThisObjectEntry} ");

                file.Deleted = false;

                return file;
            }
            else
            {
                file.Deleted = true;
            }

            return file;


        }

        internal bool SetObjectEntry(uint entry, ObjectEntry file)
        {

            if (entry > 32) return false;


            // Pointing to this block ? 
            if (file.BlockIDEntry != entry) return false;
            if (file.BlockIDReference != this.BlockID) return false;


            uint offset = entry * 64;

            // This should be set before calling. To decide if its a create or delete of a file object
            // file.Header = file.Header | 1 << 15; // Set bit 15 (U) = USED

            WriteWord(offset, (ushort)file.Header);

            /* Example dump from filsys-inv
             
            User 000  object entry 0011 dump:

            110000            U/W/R/M  Term. no of reserving user
            040503 041517 052516 052123 023400 000000 000000 000000 ACCOUNTS
            042101 052101    Type  ( DATA )
            000011 000011    Pointers to next and previous version
            000167           Access word
            000010           OBJBL (bits 017-014)/TEMP/L/M/A/C/I/S/P/T
            000000           Device number
            000000           Main dir index / User index of reserving user
            000011           Object index of this entry
            000000 000002    Current and total open count
            104000 023664    Date created  ( 1984.0.0  02.30.52 )
            104000 023664    Last date opened for read  ( 1984.0.0  02.30.52 )
            104000 023664    Last date opened for write  ( 1984.0.0  02.30.52 )
            000000 000001    Pages in file
            000000 000005    Max. byte pointer
            040000 022372    File pointer
            */

            // If bit 15 (U-used) set
            if ((file.Header & 1 << 15) != 0)
            {

                // Section 3.1.4, Page 3-4 of ND-60052-04-EN NORD FILE SYSTEM

                WriteString(offset + 2, 16, file.ObjectName);  // File name
                WriteString(offset + 18, 4, file.Type); // max 4 charecters filetype
                WriteWord(offset + 22, (ushort)file.ObjectEntryNextVersion);
                WriteWord(offset + 24, (ushort)file.ObjectEntryPrevVersion);

                WriteWord(offset + 26, (ushort)file.AccessBits); // Same as for Friends in UserEntry (Public Access, Friends Accces, Owener access)
                WriteWord(offset + 28, (ushort)file.FileType); //L M A C I B P T                
                WriteWord(offset + 30, (ushort)file.DeviceNumber);

                // Bytes 32-33 : Unknown                                
                
                WriteWord(offset + 34, (ushort)file.ObjectIndexOfThisObjectEntry); // Object index of this object entry = [USER-8bits][Offset-8bits
                WriteByte(offset + 34, (byte)file.UserIndexOfReservingUser); // User index in main directory of reserving user (Max 255)

                WriteWord(offset + 36, (ushort)file.CurrentOpenCount);
                WriteWord(offset + 38, (ushort)file.TotalOpenCount);
                Write2Word(offset + 40, file.DateCreated);
                Write2Word(offset + 44, file.LastDateOpenedForRead);
                Write2Word(offset + 48, file.LastDateOpenedForWrite);
                Write2Word(offset + 52, file.PagesInFile);
                Write2Word(offset + 56, file.BytesInFile - 1); // ND stores bytelen starting at 0=1 bytes
                Write2Word(offset + 60, file.FilePointer.Native);

                //Debug.WriteLine($"Objectname: {file.ObjectName}  UserIndexOfReservingUser={file.UserIndexOfReservingUser} ObjectIndexOfThisObjectEntry={file.ObjectIndexOfThisObjectEntry} ");


                return true;
            }

            return true;

        }


        /// <summary>
        /// Return a List of BlockPointers for a file. 
        /// Will traverse SubIndex and Index pages to read data.
        /// Will also read Contiguous pages.
        /// </summary>
        /// <param name="BytesInFile"></param>
        /// <returns></returns>
        public List<BlockPointer> GetAllBlockPointersForFile(uint BytesInFile)
        {
            if (_stream == null) return null;

            List<BlockPointer> blockList = new List<BlockPointer>();

            uint filePages = (BytesInFile + 2047) / 2048;
            uint bytesLeft = BytesInFile;

            switch (BlockPointer.Type)
            {
                case PointerType.Contiguous:
                    var clist = GetBlockPointersContigous(this.BlockPointer, filePages);
                    blockList.AddRange(clist);
                    break;
                case PointerType.Indexed:
                    var ilist = GetBlockPointersIndexed(this.BlockPointer, ref filePages);
                    blockList.AddRange(ilist);

                    break;
                case PointerType.SubIndexed:

                    var slist = GetBlockPointersSubIndexed(this.BlockPointer, ref filePages);
                    blockList.AddRange(slist);
                    break;

                default:
                    Logger.Dbg($"ERROR - Unexpected BlockPointer type: {this.BlockPointer}");
                    return null;
            }

            return blockList;
        }

        /// <summary>
        /// Read out a list of data pages - from this one and continuing.
        /// All blocks are Contiguous, one after the other - starting with FilePointer
        /// </summary>
        /// <param name="bp">The first block.</param>
        /// <param name="filePages">Max number of pages</param>
        /// <returns></returns>
        private List<BlockPointer> GetBlockPointersContigous(BlockPointer bp, uint filePages)
        {
            // MAYBE: Add in a max check ?
            if (_stream == null) return null;

            List<BlockPointer> blockList = new List<BlockPointer>();

            uint ciBlockID = bp.BlockID;

            for (int i = 0; i < filePages; i++)
            {
                blockList.Add(new BlockPointer(ciBlockID, PointerType.Contiguous));

                // move on to the next block
                ciBlockID++;
            }

            return blockList;
        }

        /// <summary>
        /// Get a list of BlockPointers from an Indexed-block
        /// </summary>
        /// <param name="bp"></param>
        /// <param name="filePages"></param>
        /// <returns></returns>
        public List<BlockPointer> GetBlockPointersIndexed(BlockPointer bp, ref uint filePages)
        {
            if (_stream == null) return null;
            List<BlockPointer> blockList = new List<BlockPointer>();

            // Limit the number of pages to be read by 1024. (there can be 1024 page pointers in one Index Data Block.
            // Might be a part of a sub-indexed chain,so keep track of how many filePages that has been identified.

            uint pagesToRead = filePages;
            if (pagesToRead > 512)
                pagesToRead = 512;


            for (uint i = 0; i < pagesToRead; i++)
            {
                uint iBlockPointer = this.Read2Word(i * 4);
                blockList.Add(new BlockPointer(iBlockPointer));

                filePages--;
            }

            return blockList;
        }

        /// <summary>
        /// Get a list of BlockPointers from a subindex-block 
        /// </summary>
        /// <param name="bp"></param>
        /// <param name="filePages"></param>
        /// <returns></returns>
        public List<BlockPointer> GetBlockPointersSubIndexed(BlockPointer bp, ref uint filePages)
        {
            if (_stream == null) return null;
            // SubIndexed file uses the Index Block to point to a list of Index Blocks  (that again point to datablocks)


            List<BlockPointer> blockList = new List<BlockPointer>();

            if (bp.Type != PointerType.SubIndexed) return null;

            uint IndexPageLimit = 512;

            for (uint i = 0; i < IndexPageLimit; i++)
            {
                uint iBlockPointer = this.Read2Word(i * 4);

                if (iBlockPointer == 0) continue; // ignore empty pointers ??

                BlockPointer new_bp = new BlockPointer(iBlockPointer);

                switch (new_bp.Type)
                {
                    case PointerType.Indexed:
                        NDDiskBlock indexBlock = new(_stream,BlockType.IndexBlock);                        
                        if (indexBlock.ReadBlock(new_bp))
                        {
                            var idp = indexBlock.GetBlockPointersIndexed(bp, ref filePages);
                            blockList.AddRange(idp);
                        }
                        break;

                    default:
                        // Only Indexed pages are allowed to be pointed to by a sub-indexed page
                        Logger.Dbg($"ERROR - INVALID BlockPointer type in GetBlockPointersSubIndexed(): {new_bp}");
                        Debug.Assert(false);
                        return blockList;
                }

                // Has all pages been identifed ?
                if (filePages <= 0)
                    return blockList;
            }

            return blockList;
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    // TODO: dispose managed state (managed objects)

                    // Release reference to stream object
                    _stream = null;
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~NDDiskBlock()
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
    }

    #endregion ObjectEntry (= File object)

}


