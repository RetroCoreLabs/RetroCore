using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileSystem.Common;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSElement;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using static RetroCore.Machines.ND100.Utilities.FileSystem.Common.BlockPointer;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.FSObject
{

    /// <summary>
    /// Object File
    /// </summary>
    public class ObjectFile : IDisposable
    {
        /*
            The object file contains information about all user's files on the device unit.             
            Each file has one entry in the object file. 
        
            This entry contains the name and type of the object, access restrictions, file length, version pointers, and a point to the file.

            Each device unit may have 64K files, divided into 256 files for each user. 
            User zero has object entry 0-255, user one object entry 256-511, etc.

            Each Index Page is 2048 bytes, and each object pointer is 4 bytes. So there is 512 indexes, or 2 users pr page (with up to 256 files each)
            
            This means that we need a total of 128 Index Pages for all 64K files. They are allocated as needed (not pre-allocated)
        */

        // Keyed by ObjectEntry.CacheKey - the entry's PHYSICAL slot, which is unique across the
        // whole pack. It used to be keyed by ObjectIndexOfThisObjectEntry, whose low byte is only
        // the slot within an object block, so a user's 257th file collided with their 1st.
        public Dictionary<long, ObjectEntry> objectFiles = new Dictionary<long, ObjectEntry>();
        private BitFile _bitFile;

        // 256 files is what ONE object block holds, and one block is what a user gets by default -
        // it is NOT the per-user limit. A user may be granted up to 16 object blocks (4096 files)
        // with @GIVE-OBJECT-BLOCKS; see UserEntry.MaxObjectBlocksLimit and DOCS/NDFS-Object-Blocks.md.
        const uint MAX_OBJECTFILE_IDX = 255; // highest slot number within ONE object block

        /// <summary>
        /// Refeence to the stream object for later use
        /// </summary>
        Stream _stream;

        public BlockPointer IndexPointer { get; internal set; }

        public void Initialize(uint blockPointer)
        {
            IndexPointer = new BlockPointer(blockPointer);
            Clear();
        }

        public void Clear()
        {
            objectFiles.Clear();
        }




        #region Read Object File Index block and the Object Files it points to 
        //and an object file points to a real file

        /*
        The object file contains information about all user's files on the device unit. 
        Each file has one entry in the object file. 
        This entry contains the name and type of the object, access restrictions, file length, version pointers, and a point to the file.

        Each device unit may have 64K files, divided into 256 files for each user.
        User zero has object entry 0-255, user one object entry 256-511, etc.
        */


        /// <summary>
        /// Read all ObjectFile pages and fetch all file-information to local cache
        /// </summary>
        /// <param name="stream"></param>
        /// <returns></returns>
        public bool InitializeObjectFile(Stream stream)
        {

            _stream = stream;

            if (this.IndexPointer.Type == PointerType.SubIndexed)
            {
                // Sub-indexed
                NDDiskBlock oSubIndexBlock = new(stream, BlockType.IndexBlock);
                if (!oSubIndexBlock.ReadBlock(IndexPointer)) return false;

                // Page contains up to 512 pointers pages with up to 256 "Object file" entry
                for (uint i = 0; i < 512; i++)
                {
                    uint ofi = oSubIndexBlock.Read2Word((i * 4)) & 0x3fffffff;
                    if (ofi == 0) continue;

                    BlockPointer bp = new BlockPointer(ofi, PointerType.Indexed);

                    if (!ReadIndexedObjectFileBlock(bp, i)) return false;
                }
            }
            else if (this.IndexPointer.Type == PointerType.Indexed)
            {
                // Indexed
                return ReadIndexedObjectFileBlock(IndexPointer, 0);
            }
            else return false;

            return true;
        }
        /// <summary>
        /// Open an IndexBlock and loop through all 512 pointers.                    
        /// If valid pointer (not 0, and type==Contiguous), look for valid objectEntry in the block pointed to.
        /// </summary>
        /// <param name="blockPointer"></param>
        /// <param name="subindex"></param>
        /// <returns>True if no errors</returns>
        bool ReadIndexedObjectFileBlock(BlockPointer blockPointer, uint subindex)
        {
            if (_stream == null) return false;
            NDDiskBlock oIndexBlock = new(_stream, BlockType.IndexBlock);
            if (!oIndexBlock.ReadBlock(blockPointer)) return false;


            for (uint i = 0; i < 512; i++)
            {
                uint ofp = oIndexBlock.Read2Word(i * 4);

                if (ofp != 0)
                {
                    BlockPointer pt = new BlockPointer(ofp);

                    if (pt.Type == PointerType.Contiguous)
                    {
                        // There is a valid file pointer - now read the page it points to
                        uint filePointer = i + (subindex * 512);

                        //Logger.Dbg($"Object File Pointer {filePointer} = 0x{ofp:X8}");                        
                        if (!ReadAllObjectEntryFromBlock(pt)) return false;
                    }

                }


                // TODO: Store this objects in a collection - or make this a "live" collection that reads from Stram ?
            }
            return true;
        }

        #endregion Read Object Files

        /// <summary>
        /// A Object File Block can have up to 32 Object entries of 64 bytes
        /// Loop through all entries in a block, and if found a valid ObjectEntry - add it to the cache
        /// </summary>
        /// <param name="bp">The block to read.</param>
        /// <returns></returns>
        public bool ReadAllObjectEntryFromBlock(BlockPointer bp)
        {
            if (_stream == null) return false;

            NDDiskBlock block = new NDDiskBlock(_stream, BlockType.ObjectFile);
            if (!block.ReadBlock(bp)) return false;

            // Each block 32 object entries
            for (uint i = 0; i < 32; i++)
            {
                ObjectEntry oe = block.GetObjectEntry(i);

                if ((oe != null) && (!oe.Deleted))
                {
                    if (oe.IsValidFile())
                    {
                        if (objectFiles.ContainsKey(oe.CacheKey))
                        {
                            Logger.Log($"Duplicate object key {oe.ObjectIndexOfThisObjectEntry}", Logger.LogLevel.Error);
                            Debug.WriteLine($"Duplicate object key {oe.ObjectIndexOfThisObjectEntry} Name:{oe.ObjectName}");
                        }
                        else
                        {
                            objectFiles.Add(oe.CacheKey, oe);
                        }
                    }
                    else
                    {
                        Debug.WriteLine($"File invalid in block {bp} entry {i} : {oe.ObjectName}");
                    }
                }
            }


            return true;
        }
        /// <summary>
        /// Keep a reference to the BitFile object. Needed when allocating/deallocating disk pages
        /// </summary>
        /// <param name="bitFile"></param>
        internal void SetBitFileRef(BitFile bitFile)
        {
            _bitFile = bitFile;
        }

        /// <summary>
        /// Called to persist a new object-file root pointer into the master block.
        /// </summary>
        /// <remarks>
        /// Set by <see cref="MasterBlock"/>. Only used when the object file is converted from
        /// Indexed to SubIndexed, which moves its root — see <see cref="ConvertToSubIndexed"/>.
        /// </remarks>
        internal Func<uint, bool> SaveIndexPointer;

        /// <summary>
        /// Object-file pages that make up one object block — 8 pages of 32 entries = 256 files.
        /// </summary>
        private const uint PagesPerObjectBlock = 8;

        /// <summary>
        /// Block pointers in one index block, at 4 bytes each in a 2048-byte page. This is both the
        /// stride between a user's successive object blocks and the number of groups a sub-index
        /// block can address.
        /// </summary>
        private const uint PointersPerIndexBlock = 512;

        /// <summary>
        /// Returns the index block holding object-block group <paramref name="group"/>.
        /// </summary>
        /// <param name="group">
        /// The zero-based object block number. Group 0 holds every user's first object block;
        /// group <c>n</c> holds object block <c>n</c> of each user.
        /// </param>
        /// <param name="allocateIfMissing">
        /// When true, create the group (converting the object file to SubIndexed if that is what it
        /// takes). When false, return null rather than changing anything.
        /// </param>
        /// <returns>
        /// The loaded index block, or null when it does not exist and was not created.
        /// </returns>
        /// <remarks>
        /// <para><b>The object file is a two-dimensional array</b></para>
        /// Object block <c>n</c> for user <c>U</c> occupies object-file pages
        /// <c>n*512 + U*8 .. +7</c>. Since an index block holds exactly 512 page pointers, group
        /// <c>n</c> IS index block <c>n</c>, and within it a user's eight pages start at
        /// <c>U*8</c>. So resolving a group means picking the right index block, after which the
        /// per-user offset arithmetic is the same as it always was.
        /// <para>
        /// An <b>Indexed</b> object file has only one index block, so it can hold group 0 alone.
        /// Anything beyond that needs the <b>SubIndexed</b> form.
        /// </para>
        /// </remarks>
        private NDDiskBlock GetGroupIndexBlock(uint group, bool allocateIfMissing)
        {
            if (IndexPointer.Type == PointerType.Indexed)
            {
                if (group == 0)
                {
                    NDDiskBlock only = new NDDiskBlock(_stream, BlockType.IndexBlock);
                    if (!only.ReadBlock(IndexPointer))
                    {
                        Logger.Log($"ERROR! Unable to read indexblock ({IndexPointer}) for Directory", Logger.LogLevel.Error);
                        return null;
                    }
                    return only;
                }

                // Group 1+ is unreachable in the Indexed form: its pages start at 512, past the
                // 512 pointers this single index block has. Growing needs the SubIndexed form.
                if (!allocateIfMissing) return null;
                if (!ConvertToSubIndexed()) return null;
                // Falls through to the SubIndexed path below, now that IndexPointer has changed.
            }

            if (IndexPointer.Type != PointerType.SubIndexed)
            {
                Logger.Log($"ERROR! Unexpected indexpointer type: {IndexPointer} for Directory. Must be Indexed or SubIndexed!", Logger.LogLevel.Error);
                return null;
            }

            NDDiskBlock subIndexBlock = new NDDiskBlock(_stream, BlockType.IndexBlock);
            if (!subIndexBlock.ReadBlock(IndexPointer))
            {
                Logger.Log($"ERROR! Unable to read sub-index block ({IndexPointer}) for Directory", Logger.LogLevel.Error);
                return null;
            }

            if (group >= PointersPerIndexBlock)
            {
                Logger.Log($"ERROR! Object block group {group} is past the {PointersPerIndexBlock} a sub-index block can hold", Logger.LogLevel.Error);
                return null;
            }

            BlockPointer groupPtr = subIndexBlock.GetBlockPointer(group);
            if ((groupPtr is null) || (groupPtr.BlockID == 0))
            {
                if (!allocateIfMissing) return null;

                // Allocate a fresh index block for this group and link it into the sub-index.
                BlockPointer newGroup = _bitFile.AllocateOneBlock(PointerType.Indexed);
                if ((newGroup is null) || (newGroup.BlockID == 0))
                {
                    Logger.Log("ERROR! Unable to allocate index block for a new object block group. No more free pages ?", Logger.LogLevel.Error);
                    return null;
                }

                // Clear it first: a recycled block may still hold a previous owner's pointers, and
                // a stale pointer here would make the directory walk read another file's pages.
                NDDiskBlock fresh = new NDDiskBlock(_stream, BlockType.IndexBlock);
                if (!fresh.ReadBlock(newGroup))
                {
                    Logger.Log($"ERROR! Unable to load newly allocated group index block {newGroup}", Logger.LogLevel.Error);
                    return null;
                }
                fresh.Fill(0x00);
                if (!fresh.WriteBlock())
                {
                    Logger.Log($"ERROR! Unable to clear newly allocated group index block {newGroup}", Logger.LogLevel.Error);
                    _bitFile.SetBlockUsed(newGroup, false);
                    return null;
                }

                subIndexBlock.SetBlockPointer(group, newGroup);
                if (!subIndexBlock.WriteBlock())
                {
                    Logger.Log($"ERROR! Unable to link new group index block {newGroup} into the sub-index", Logger.LogLevel.Error);
                    _bitFile.SetBlockUsed(newGroup, false);
                    return null;
                }

                Logger.Log($"Allocated object block group {group}, new index block = {newGroup}", Logger.LogLevel.Device);
                return fresh;
            }

            NDDiskBlock groupBlock = new NDDiskBlock(_stream, BlockType.IndexBlock);
            if (!groupBlock.ReadBlock(groupPtr))
            {
                Logger.Log($"ERROR! Unable to read group index block ({groupPtr}) for object block group {group}", Logger.LogLevel.Error);
                return null;
            }
            return groupBlock;
        }

        /// <summary>
        /// Converts the object file from Indexed to SubIndexed, in place.
        /// </summary>
        /// <returns>
        /// True when the conversion succeeded and the master block was updated.
        /// </returns>
        /// <remarks>
        /// <para><b>No directory data moves</b></para>
        /// The existing index block becomes group 0 of a new sub-index block, keeping every page
        /// pointer exactly where it is. Only a level of indirection is added above it, so all
        /// existing files keep their positions, their file numbers, and their contents.
        /// <para><b>Why the master block must be updated</b></para>
        /// The conversion changes where the object file starts. If the new root is not written to
        /// the master block, the next mount reads the old index block and behaves as though the
        /// conversion never happened — quietly losing every file added afterwards. So a failure to
        /// write the master block rolls the whole conversion back rather than leaving the pack in a
        /// half-converted state.
        /// </remarks>
        private bool ConvertToSubIndexed()
        {
            if (IndexPointer.Type != PointerType.Indexed) return false;

            if (SaveIndexPointer is null)
            {
                Logger.Log("ERROR! Cannot convert the object file to SubIndexed: no way to update the master block", Logger.LogLevel.Error);
                return false;
            }

            BlockPointer oldIndex = IndexPointer;

            BlockPointer subPtr = _bitFile.AllocateOneBlock(PointerType.SubIndexed);
            if ((subPtr is null) || (subPtr.BlockID == 0))
            {
                Logger.Log("ERROR! Unable to allocate a sub-index block for the object file. No more free pages ?", Logger.LogLevel.Error);
                return false;
            }

            NDDiskBlock subBlock = new NDDiskBlock(_stream, BlockType.IndexBlock);
            if (!subBlock.ReadBlock(subPtr))
            {
                Logger.Log($"ERROR! Unable to load newly allocated sub-index block {subPtr}", Logger.LogLevel.Error);
                _bitFile.SetBlockUsed(subPtr, false);
                return false;
            }

            subBlock.Fill(0x00);

            // Slot 0 reuses the existing index block verbatim - it stays an Indexed block holding
            // the same 512 page pointers, so nothing about the existing files changes.
            subBlock.SetBlockPointer(0, new BlockPointer(oldIndex.BlockID, PointerType.Indexed));

            if (!subBlock.WriteBlock())
            {
                Logger.Log($"ERROR! Unable to write the new sub-index block {subPtr}", Logger.LogLevel.Error);
                _bitFile.SetBlockUsed(subPtr, false);
                return false;
            }

            if (!SaveIndexPointer(subPtr.Native))
            {
                // The master block still points at the old Indexed root, so the pack is unchanged
                // and consistent. Release the block we allocated and report failure.
                Logger.Log("ERROR! Unable to store the new object-file pointer in the master block; conversion rolled back", Logger.LogLevel.Error);
                _bitFile.SetBlockUsed(subPtr, false);
                return false;
            }

            IndexPointer = subPtr;
            Logger.Log($"Object file converted from Indexed ({oldIndex}) to SubIndexed ({subPtr}); old index block is now group 0", Logger.LogLevel.Device);
            return true;
        }


        /// <summary>
        /// Dispose allocated objects and reference pointers
        /// </summary>
        public void Dispose()
        {
            objectFiles.Clear();
            objectFiles = null;
            _bitFile = null;
        }





        /// <summary>
        /// Add an "file" to the ND-FILESYSTEM, return ObjectEntry if success
        /// </summary>
        /// <param name="sourceFile">The entry to add.</param>
        /// <param name="userID"></param>
        /// <param name="owner">The user the file belongs to.</param>
        /// <returns></returns>
        internal ObjectEntry AddObjectFileToDirectory(ObjectEntry sourceFile, int userID, UserEntry? owner)
        {

            Logger.Log($"INFO: Adding new file to directory for user {userID}, Filename {sourceFile.ObjectName}", Logger.LogLevel.Device);

            int idx = -1;
            ObjectEntry oe = null;
            NDDiskBlock? direntryIndexBlock = null;
            int file_entry = -1;

            if (!sourceFile.IsValidFile())
            {
                Logger.Log($"ERROR! SourceFile doesn't pass validation!!", Logger.LogLevel.Device);
                return null;
            }



            if ((IndexPointer.Type != PointerType.Indexed) && (IndexPointer.Type != PointerType.SubIndexed))
            {
                Logger.Log($"ERROR! Unexpected indexpointer type: {IndexPointer} for Directory. Must be Indexed or SubIndexed!", Logger.LogLevel.Device);
                return null;
            }


            // Each "Index block" is filled with 4 bytes pointers that points to "object-blocks".
            // This means every "Index block" can point to max 512 "file object blocks".
            // 
            // Object blocks may be a "null" pointer if not yet needed to be allocated.
            // If more is needed, NDFILSYSTEM will allocate a new "file object block"
            //
            // Each having up to 32 file-entries (ObjectEntry)
            //

            // Each user can have up to 255 files. Each object-file-entry takes 64 bytes. Each block is 2048 bytes. There is 32 block-entries pr block
            // We need 4 blocks pr user to list all 256 files.


            // IndexPointer => IndexBlock (Containing 512x 4-byte pointers to blocks)


            // Move to the correct "Index block" for 


            // A user's files live in OBJECT BLOCKS of 256 (8 pages x 32 entries): one block when the
            // user is created, up to 16 (4096 files) once @GIVE-OBJECT-BLOCKS has raised MXOBL.
            // Object block n for user U is at object-file pages n*512 + U*8 .. +7, i.e. group n IS
            // index block n, and within it the user's pages still start at U*8.
            //
            // Search every block the user has ALLOCATED; if they are all full, open the next one
            // while their maximum still permits it. That is what SINTRAN does, and it is what makes
            // creating file 257 work at all.
            // Doc: DOCS/NDFS-Object-Blocks.md
            int maxBlocks = (owner != null) ? owner.MaxObjectBlocks : 1;
            int allocatedBlocks = (owner != null) ? owner.AllocatedObjectBlocks : 1;
            if (maxBlocks < 1) maxBlocks = 1;
            if (maxBlocks > UserEntry.MaxObjectBlocksLimit) maxBlocks = UserEntry.MaxObjectBlocksLimit;
            if (allocatedBlocks < 1) allocatedBlocks = 1;
            if (allocatedBlocks > maxBlocks) allocatedBlocks = maxBlocks;

            // Searching one past the allocated count is how a new block gets opened. The extra pass
            // only runs while the user's maximum still allows another block.
            int searchLimit = (allocatedBlocks < maxBlocks) ? allocatedBlocks + 1 : allocatedBlocks;
            int usedBlock = -1;

            for (int block = 0; (block < searchLimit && file_entry < 0); block++)
            {
                bool growing = block >= allocatedBlocks;

                // Only create structure on the growth pass; for blocks the user already has, a
                // missing group means the pack is inconsistent, not that we should build one.
                NDDiskBlock indexBlock = GetGroupIndexBlock((uint)block, growing);
                if (indexBlock == null)
                {
                    if (growing)
                    {
                        Logger.Log($"ERROR! Unable to open object block {block} for user {userID}. "
                            + "Growing past the first object block needs a SubIndexed object file.", Logger.LogLevel.Error);
                    }
                    break;
                }

            // Look for the first free objectfile
            // We need 8 block pointers in total, each with 32 file entries
            for (uint i = 0; (i < PagesPerObjectBlock && file_entry < 0); i++)
            {
                direntryIndexBlock = null;

                // Find empty object

                // Each PAGE the index block points have 32 file entries. For all 255 files we need 8 blocks pr user.
                uint blockOffset = (uint)(userID * PagesPerObjectBlock) + i;

                BlockPointer pt = indexBlock.GetBlockPointer(blockOffset);


                // If pt = 0, we need to create a page and link it here!!

                if ((pt is null) || (pt.BlockID == 0))
                {
                    // Allocate new Indexed block (Must be of type=Contiguous)
                    pt = _bitFile.AllocateOneBlock(PointerType.Contiguous);
                    if ((pt is null) || (pt.BlockID == 0))
                    {
                        Logger.Log("ERROR! Unable to allocate block for directory. No more free pages ?", Logger.LogLevel.Error);
                        return null;
                    }

                    Logger.Log($"Allocated new directory entry at {blockOffset} for user {userID}, New block = {pt}", Logger.LogLevel.Device);
                    indexBlock.SetBlockPointer(blockOffset, pt);

                    if (!indexBlock.WriteBlock())
                    {
                        // This is bad - and shouldnt happen, must be some seriuous shit going on
                        Logger.Log($"Unable to save updated directory index for user {userID}, BlockID = {indexBlock.BlockID}", Logger.LogLevel.Error);

                        // Try to free the block we just allocated                        
                        if (!_bitFile.SetBlockUsed(pt, false))
                        {
                            Logger.Log($"Unable to save updated directory index for user {userID}, BlockID = {pt.BlockID}", Logger.LogLevel.Error);
                        }
                        return null;
                    }

                    // Clear directory index block to make sure, just in case it had some "old" shit in it
                    direntryIndexBlock = new NDDiskBlock(_stream, BlockType.ObjectFile);
                    if (direntryIndexBlock.ReadBlock(pt))
                    {
                        Logger.Log($"Clearing new directory entry block for user {userID}, BlockID = {pt.BlockID}", Logger.LogLevel.Device);

                        direntryIndexBlock.Fill(0x00);
                        if (!direntryIndexBlock.WriteBlock())
                        {
                            Logger.Log($"Unable to save newly created index block for {userID}, BlockID = {pt.BlockID}", Logger.LogLevel.Error);

                            // What now ?
                            return null;
                        }
                    }
                    else
                    {
                        Logger.Log($"ERROR! Unable to load directory index block for user {userID}, BlockID = {pt.BlockID}", Logger.LogLevel.Error);
                        return null;
                    }
                }


                // Load directory index block for user (if it hasnt already been loaded)
                if (direntryIndexBlock is null)
                {
                    direntryIndexBlock = new NDDiskBlock(_stream, BlockType.ObjectFile);
                    if (!direntryIndexBlock.ReadBlock(pt))
                    {
                        Logger.Log($"ERROR! Unable to load directory index block for user {userID}, BlockID = {pt.BlockID}", Logger.LogLevel.Error);
                        return null;
                    }
                }

                // *******************************************************************************************************************************
                // Arriving here is good, now we have valid directoryIndexBlock. Try to find a free spot for the FileEntry in the directory index
                // *******************************************************************************************************************************

                // Walk throughthe directory index block looking for the first free directory-entry 
                for (uint f = 0; f < 32; f++)
                {
                    int fileEntry = (int)((i * 32) + f);
                    oe = direntryIndexBlock.GetObjectEntry(f);
                    if (oe == null)
                    {
                        Logger.Log($"FileEntry {fileEntry} = (NULL) for Directory Index Block {pt} ??", Logger.LogLevel.Device);
                    }
                    else
                    {
                        if ((oe.Header & 1 << 15) == 0)
                        {
                            // YEAH, found a free entry.
                            //Logger.Log($"FileEntry {fileEntry} IDX: {oe.ObjectIndexOfThisObjectEntry} => FREE", Logger.LogLevel.Debug); // debug!
                            file_entry = (int)((i * 32) + f); // Yeah, this spot is mine!!! exit loop and continue below to save updated info
                            break;
                        }
                        else
                        {
                            //if (fileEntry > 31) Debug.Assert(false);
                            //Logger.Log($"FileEntry {fileEntry} IDX: {oe.ObjectIndexOfThisObjectEntry} => NOT FREE: {oe.ObjectName}",Logger.LogLevel.Debug); // DEBUG!

                            if (string.Equals(oe.ObjectName, sourceFile.ObjectName, StringComparison.OrdinalIgnoreCase)
                                    && string.Equals(oe.Type, sourceFile.Type, StringComparison.OrdinalIgnoreCase))
                            {
                                // File already exist!!!                                
                                Logger.Log($"ERROR! File alredy exists ??? {oe.ObjectName}, IDX: {oe.ObjectIndexOfThisObjectEntry}", Logger.LogLevel.Error); //WTF? Always check if the file exists before trying to add it                                
                                return null;
                            }
                        }
                    }
                }
            }

                // Remember which object block the slot came from: the file number depends on it,
                // and growing into a new one has to be recorded on the user entry.
                if (file_entry >= 0) usedBlock = block;
            }

            // Validate that we did find a free spot in the directory index.
            //
            // Reaching here means every object block the user is ALLOWED is full. That is a real
            // limit now, not the premature one the old single-block search reported at 256 files.
            // Which limit it is decides the remedy, so say so: below 16 blocks an operator can
            // grant more, at 16 nothing can help. Silently returning null is what made "creating
            // file 257 failed" look like a bug in the tool.
            // Doc: DOCS/NDFS-Object-Blocks.md
            if (file_entry < 0)
            {
                if (owner == null)
                {
                    Logger.Log($"ERROR! User area {userID} is full at {UserEntry.FilesPerObjectBlock} files "
                        + "(one object block).", Logger.LogLevel.Error);
                }
                else if (owner.MaxObjectBlocks >= UserEntry.MaxObjectBlocksLimit)
                {
                    Logger.Log($"ERROR! User {owner.UserName} has reached the SINTRAN maximum of "
                        + $"{owner.MaxFiles} files ({owner.MaxObjectBlocks} object blocks). This is a "
                        + "hard limit: no further object blocks can be granted. Delete files or use "
                        + "another user area.", Logger.LogLevel.Error);
                }
                else
                {
                    Logger.Log($"ERROR! User {owner.UserName} is full at "
                        + $"{owner.AllocatedObjectBlocks * UserEntry.FilesPerObjectBlock} files "
                        + $"({owner.AllocatedObjectBlocks} of {owner.MaxObjectBlocks} object blocks "
                        + "allocated). Grant more with GiveObjectBlocksByID here, or "
                        + $"@GIVE-OBJECT-BLOCKS {owner.UserName},n on the machine. The ceiling is "
                        + $"{UserEntry.MaxObjectBlocksLimit} blocks = "
                        + $"{UserEntry.MaxObjectBlocksLimit * UserEntry.FilesPerObjectBlock} files.",
                        Logger.LogLevel.Error);
                }

                return null;
            }

            if (oe == null) return null;

            // Copy properties from source file
            oe.CopyFromObjectFile(sourceFile);

            // Validate that we have a valid object entry
            if (!oe.IsValidFile())
            {
                Logger.Log($"ERROR! ObjectEntry doesn't pass validation!!", Logger.LogLevel.Error);
                return null;
            }



            // Update properties in ObjectEntry (to make sure its values are correct).
            //
            // file_entry is the slot WITHIN its object block, 0..255, which is exactly what belongs
            // in byte 35 - the on-disk field is only 8 bits wide and cannot express more. The
            // user-visible file number is usedBlock*256 + file_entry; see compute_file_number in
            // the reference ports. Byte 34 stays the owner, so a directory walk still attributes
            // the file correctly however many blocks the user holds.
            if (!oe.SetObjectEntryIndex((uint)userID, (uint)file_entry))
            {
                Logger.Log($"ERROR! Unable to SetObjectEntryIndex", Logger.LogLevel.Error);
                return null;
            }

            // Record growth into a new object block. Byte 47's low nibble (ACOBL) is how a later
            // directory walk knows how many blocks to search, so it must reach the user entry -
            // the caller saves the user after this returns.
            if ((owner != null) && (usedBlock + 1 > owner.AllocatedObjectBlocks))
            {
                owner.AllocatedObjectBlocks = usedBlock + 1;
                Logger.Log($"User {owner.UserName} now uses {owner.AllocatedObjectBlocks} of "
                    + $"{owner.MaxObjectBlocks} object block(s)", Logger.LogLevel.Device);
            }


            // Copy objectIndex data into directoryIndexBlock
            if (!direntryIndexBlock.SetObjectEntry((uint)oe.BlockIDEntry, oe))
            {
                Logger.Log($"ERROR! Unable to SetObjectEntry", Logger.LogLevel.Error);
                return null;
            }

            // Save the directoryIndex block back to disk
            if (!direntryIndexBlock.WriteBlock())
            {
                Logger.Log($"ERROR! Unable to save updated block ID:{direntryIndexBlock.BlockID} with new objectEntry IDX:{oe.ObjectIndexOfThisObjectEntry}", Logger.LogLevel.Error);
                return null;
            }

            return oe;
        }

        /// <summary>
        /// Save objectentry back to disk
        /// Uses internal references to block and position (entry) within the block
        /// </summary>
        /// <param name="oe"></param>
        /// <returns></returns>
        internal bool SaveObjectEntry(ObjectEntry oe)
        {
            if (oe.BlockIDReference <= 0) return false;

            BlockPointer pt = new BlockPointer((uint)oe.BlockIDReference, PointerType.Contiguous);

            NDDiskBlock objectBlock = new NDDiskBlock(_stream, BlockType.ObjectFile);
            if (objectBlock.ReadBlock(pt))
            {
                if (!objectBlock.SetObjectEntry((uint)oe.BlockIDEntry, oe))
                {
                    Logger.Log($"ERROR! Unable to SetObjectEntry", Logger.LogLevel.Device);
                    return false;
                }

                if (!objectBlock.WriteBlock())
                {
                    Logger.Log($"ERROR! Unable to save updated block ID:{objectBlock.BlockID} with new objectEntry IDX:{oe.ObjectIndexOfThisObjectEntry}", Logger.LogLevel.Device);
                    return false;
                }

                return true;
            }
            else
            {
                Logger.Log($"ERROR! Unable to read block {pt}", Logger.LogLevel.Device);
            }


            return false;
        }
    }
}
