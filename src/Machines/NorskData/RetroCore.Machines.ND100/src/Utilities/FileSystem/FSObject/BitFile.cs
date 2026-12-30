using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileSystem.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using static RetroCore.Machines.ND100.Utilities.FileSystem.Common.BlockPointer;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.FSObject
{
    /// <summary>
    /// The bit file contains a free/reserved map of the device unit. 
    /// Each bit in the bit file corresponds to one page(1K) of the device unit.The page is free if the bit is 0, and occupied if the bit is 1.
    /// 
    /// When the "CREATE-DIRECTORY" command is executed, the directory name is written onto the first page of the device.
    /// The device is tested for bad spots (tracks) and a bit file is created.
    /// 
    /// The bit file has one bit for each page on the unit. This bit is set to one if the page is occupied.
    /// 
    /// On disks, the default value of the bit file allocates the bit file in the middle of the disk
    /// (The maximum length of a contiguous file is, thereby, half the total length of the disk.)
    /// </summary>
    public class BitFile : IDisposable
    {

        Dictionary<uint, NDDiskBlock> bitBlocks = new Dictionary<uint, NDDiskBlock>();
        public BlockPointer IndexPointer { get; internal set; }

        /// <summary>
        /// Number of block set (ie BITS) pr page
        /// </summary>
        public readonly int BLOCKS_PR_PAGE = 16384;
        /// <summary>
        /// NUmber of Blocks for the bitfile
        /// </summary>
        public uint BitBlocks { get; internal set; }

        // Copy of the value from MasterBlock
        internal uint directorySize;

        /// <summary>
        /// Internal reference to the stream object for easy access
        /// </summary>
        Stream _stream;
        /// <summary>
        /// Initialize BitFile to "empty" and ready to be laoded
        /// </summary>
        /// <param name="blockPointer"></param>
        public void Initialize(uint blockPointer)
        {       
            IndexPointer = new BlockPointer(blockPointer);
            bitBlocks.Clear();
        }

        /*
            From FILSYS-INV

            Bit file dump:

            000000    177777 177777 177777 177777 177777 177777 177777 177777
                       same
            000040    177777 177777 177777 177777 177777 000007 000370


            The 000010  leftmost bits in the last word are irrelevant !


        
            DUMP-PAGE

            Page no. ( 0-001147 ): 01146
            First wordno. (0-01777):
            Second wordno. (000000  - 001777): 1777
            Ascii or octal (A/O): O

            Dump of page 001146   wordnos. 000000  to 001777

            000000    177777 177777 177777 177777 177777 177777 177777 177777
                       same
            000040    177777 177777 177777 177777 177777 000007 000370 000000
            000050    000000 000000 000000 000000 000000 000000 000000 000000
                       same
            000100    135645 135636 124056 000624 044624 050055 143065 124051
            000110    135642 124045 171402 044625 146151 050626 135641 171047
            000120    142065 124003 171023 142067 124006 144017 050601 135646
            000130    144017 124364 050601 146117 170472 135646 170502 135646
            000140    170520 135646 170525 135646 170516 135646 170447 135646

         */


        /// <summary>
        /// Read all bit-blocks from the FileStram 
        /// </summary>
        /// <param name="stream">The disk image.</param>
        /// <param name="DirectorySize"></param>
        /// <returns></returns>
        public bool ReadBitFile(Stream stream, uint DirectorySize)
        {
            _stream = stream;

            directorySize = DirectorySize;
            NDDiskBlock bitFileBlock = new(_stream);
            NDDiskBlock dataBlock = new(_stream);

            uint bytesLeft = DirectorySize;

            if (!bitFileBlock.ReadBlock(IndexPointer.BlockID)) return false;
            bitBlocks.Clear();

            BitBlocks = (DirectorySize + 16383) / 16384; // In blocks

            switch (IndexPointer.Type)
            {
                // TODO - do something with the information ??
                case PointerType.Contiguous:

                    for (uint i = 0; i < BitBlocks; i++)
                    {
                        uint blockid = (uint)(i + IndexPointer.BlockID);
                        bitFileBlock = new(_stream);
                        if (!bitFileBlock.ReadBlock(blockid)) return false;

                        // Keep the bit information blocks in memory for easy access
                        bitBlocks.Add(i, bitFileBlock);
                    }
                    break;
                case PointerType.Indexed:
                    Debug.Assert(false); // this hasent been debugged!
                    for (uint i = 0; i < BitBlocks; i++)
                    {
                        uint blockPointer = bitFileBlock.Read2Word(i * 4);

                        if (blockPointer > 0)
                        {
                            BlockPointer BitBlockPointer = new BlockPointer(blockPointer);
                            if (dataBlock.ReadBlock(BitBlockPointer.BlockID))
                            {
                                // Keep the bit information blocks in memory for easy access
                                bitBlocks.Add(i, dataBlock);

                            }
                            else
                            {
                                Logger.Dbg($"Unable to read Data Block {i} [{BitBlockPointer}] (for BitFile)  type {BitBlockPointer.Type}");
                                return false;
                            }
                        }
                    }
                    break;
                case PointerType.SubIndexed:
                    Debug.Assert(false);
                    break;
                case PointerType.Reserved:
                    Debug.Assert(false);
                    break;
                default:
                    Debug.Assert(false);
                    break;
            }

            // Calculate size in blocks
            return true;
        }

        /// <summary>
        /// Calculate number of TOTAL used pages by looking at the bitmap
        /// </summary>
        /// <returns></returns>
        public int CalcUsedPages()
        {
            int usedPages = 0;
            uint lastBitWord = directorySize / 16; // Calculate the number of 16 bits words to keep bitmap information 
            foreach (var page in bitBlocks)
            {
                for (uint idx = 0; idx < 2048; idx += 2)
                {
                    ushort bitWord = page.Value.ReadWord(idx);

                    // Todo: Validate if the last 0010B/8D bits in the laste page should count
                    if (lastBitWord == 0)
                        bitWord = (ushort)(bitWord & 0x00FF);

                    usedPages += Count1BitsInWord(bitWord);
                    lastBitWord--;

                    // We are on the last bits now, dont count anymore
                    if (lastBitWord <= 0)
                        break;
                }
            }



            return usedPages;
        }

        /// <summary>
        /// Return the whole bitfile as a byte array
        /// </summary>
        /// <returns></returns>
        public byte[] GetBitFileAsBytes()
        {
            MemoryStream memoryStream = new MemoryStream();

            int usedPages = 0;
            uint lastBitWord = directorySize / 16; // Calculate the number of 16 bits words to keep bitmap information 
            foreach (var page in bitBlocks)
            {
                for (uint idx = 0; idx < 2048; idx += 2)
                {
                    ushort bitWord = page.Value.ReadWord(idx);

                    byte b1 = (byte)(bitWord & 0xFF);
                    byte b2 = (byte)(bitWord >> 8 & 0xFF);

                    memoryStream.WriteByte(b1);
                    memoryStream.WriteByte(b2);

                    lastBitWord--;
                    // We are on the last bits now, dont count anymore
                    if (lastBitWord <= 0)
                        break;
                }
            }


            return memoryStream.ToArray();
        }

        /// <summary>
        /// Count the number of bits set to 1
        /// </summary>
        /// <param name="w">Word value</param>
        /// <returns></returns>
        private int Count1BitsInWord(ushort w)
        {
            int bits = 0;
            for (int i = 0; i <= 15; i++)
            {
                if ((w & 1 << i) != 0) bits++;
            }

            return bits;
        }

        /// <summary>
        /// Count the number of bits set to 1
        /// </summary>
        /// <param name="b">Byte value</param>
        /// <returns></returns>
        private int Count1BitsInByte(byte b)
        {
            int bits = 0;
            for (int i = 0; i < 8; i++)
            {
                if ((b & 1 << i) != 0) bits++;
            }

            return bits;
        }

        /// <summary>
        /// Find (and return) the Block that contains the bit-used information for the specfic BlockPointer
        /// </summary>
        /// <param name="bp">Block pointer that we need to find the bitmap used for</param>
        /// <param name="blockOffset">The offset inside this Block that gives the bit information for the BlockPointer</param>
        /// <returns></returns>
        internal NDDiskBlock? IdentifyBitBlock(BlockPointer bp, out int blockOffset)
        {

            // 16 pages pr ushort.
            // 1024 ushort pr page
            // =16384 blocks pr page

            // Check if we are inside max bits
            uint actualBitBlock = (uint)(bp.BlockID / 16384);
            blockOffset = (int)(bp.BlockID - (actualBitBlock * 16384));

            // TODO: Does bits get allocated from high bit to low, or oposite ?


            // Sometimes the diretory size is not correct..(?)
            //if (bp.BlockID > directorySize)
            //{
            //    return null;
            //}

            if (actualBitBlock >= bitBlocks.Count)
            {
                //Debug.Assert(false);
                return null; // not used as its not valid
            }

            var theBlock = bitBlocks[actualBitBlock];

            return theBlock;
        }

        internal bool IsBlockUsed(BlockPointer bp)
        {
            int blockOffset = -1;
            var theBlock = IdentifyBitBlock(bp, out blockOffset);

            if (theBlock != null)
            {
                return theBlock.IsBitSet(blockOffset);
            }
            return false;
        }

        /// <summary>
        /// Set a bit i the BitBlock to flag that the page is used
        /// 
        /// Will update BitFile and flush changes back to disk
        /// </summary>
        /// <param name="bp">The page.</param>
        /// <param name="used"></param>
        /// <returns></returns>
        internal bool SetBlockUsed(BlockPointer bp, bool used)
        {

            int blockOffset = -1;
            var theBlock = IdentifyBitBlock(bp, out blockOffset);

            if (blockOffset >= 0)
            {
                if (theBlock != null)
                {
                    if (theBlock.BitSet(blockOffset, used))
                    {
                        Logger.Log($"SetBlockUsed {bp} value={used}. (BitBlock={theBlock}, blockOffset={blockOffset}) ", Logger.LogLevel.Device);
                        theBlock.WriteBlock();
                        return true;
                    }
                }
            }

            Logger.Log($"ERROR! SetBlockUsed {bp} value={used} failed!", Logger.LogLevel.Device);
            return false;
        }

        /// <summary>
        /// Find 'nBlocks' number of blocks that are one after the other.
        /// Use BitFile to detect where the free blocks are
        /// 
        /// Will update BitFile and flush changes back to disk
        /// </summary>        
        /// <returns>List of newly allocated block-id. Returns NULL is unable to find so many Contiguous Blocks</returns>        
        public uint[] AllocateContiguousBlocks(int nBlocks)
        {
            Logger.Log($"ERROR! AllocateContiguousBlocks {nBlocks} failed! (NOT IMPLEMENTED)", Logger.LogLevel.Device);

            //TODO: IMPLEMENT
            return null;
        }

        /// <summary>
        /// Allocate one block and return blockID
        /// 
        /// Will update BitFile and flush changes back to disk
        /// </summary>
        /// <returns>Returns -1 if unable to find free block</returns>        
        public BlockPointer AllocateOneBlock(BlockPointer.PointerType type)
        {
            int maxBlocks = bitBlocks.Count;

            for (uint i = 0; i < maxBlocks; i++)
            {

                NDDiskBlock block = bitBlocks[i];
                for (int j = 0; j < BLOCKS_PR_PAGE; j++)
                {
                    if (!block.IsBitSet(j))
                    {
                        int allocated_block = (int)((i * BLOCKS_PR_PAGE) + j);
                        BlockPointer blockPointer = new BlockPointer((uint)allocated_block, type);
                        SetBlockUsed(blockPointer, true);

                        return blockPointer;
                    }
                }
            }

            return null;
        }


        /// <summary>
        /// Dispose allocated objects and reference pointers
        /// </summary>
        public void Dispose()
        {
            _stream = null;

            bitBlocks.Clear();
            bitBlocks = null;
        }
    }

}
