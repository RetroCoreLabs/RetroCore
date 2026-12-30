using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Machines.ND100.Utilities.FileSystem.Common;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSElement;
using static RetroCore.Machines.ND100.Utilities.FileSystem.Common.BlockPointer;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.FSObject
{


    /// <summary>
    /// The user file contains information about all users of the device unit. Each user has an entry in the user file. 
    /// The MasterBlock "User file index pointer" points to 8 Contiguous blocks. Each block can hold 32 users. Which gives a max of 256 users pr directory
    /// 
    /// This entry contains the name of the user and a table of friends.
    /// Each user may have eight friends, and each friend may have different access restrictuions to the users file.    
    /// </summary>
    public class UserFile
    {

        const uint MAX_USER_IDX = 255;

        public Dictionary<uint, UserEntry> userEntries = new Dictionary<uint, UserEntry>();
        private BitFile _bitFile;

        public BlockPointer IndexPointer { get; internal set; }

        public void Initialize(uint blockPointer)
        {
            IndexPointer = new BlockPointer(blockPointer);
        }

        internal void Clear()
        {
            userEntries.Clear();
        }


        #region Read User File Index block - then read each of the User File elements

        /// <summary>
        /// Read all users.
        /// Updates UserFile collection object with information about all users
        /// </summary>
        /// <param name="fs"></param>
        /// <returns></returns>
        public bool InitializeUserFile(Stream fs)
        {
            NDDiskBlock block = new(fs);
            NDDiskBlock userFileIndexBlock = new(fs);
            Clear();

            if (IndexPointer == null) return false;

            // Double check that the pointer is Indexed, if not something is very wrong
            if (IndexPointer.Type != PointerType.Indexed) return false;

            // The IndexPointer points to a block containing pointers to other block containing actual UserFile details
            if (!block.ReadBlock(IndexPointer.BlockID)) return false;

            // There is 8 pointers in this block, as each block has 32 user entries it gives a max of 256 users.
            for (uint i = 0; i < 8; i++)
            {
                BlockPointer ufp = new BlockPointer(block.Read2Word((i * 4)));
                if (ufp.BlockID != 0)
                {
                    if (ufp.Type == PointerType.Contiguous)
                    {
                        if (!userFileIndexBlock.ReadBlock(ufp.BlockID))
                        {
                            Debug.WriteLine($"Unable to read user block {ufp.BlockID}");
                            return false;
                        }
                        ProcessBlock(userFileIndexBlock);
                    }
                }
            }
            return true;
        }
        #endregion Read User File

        /// <summary>
        /// A User File Block can have up to 32 user entries of 64 bytes
        /// </summary>
        /// <param name="block"></param>
        /// <returns></returns>
        public bool ProcessBlock(NDDiskBlock block)
        {
            for (uint i = 0; i < 32; i++)
            {
                InitializeUserEntry(i, block);
            }


            return true;
        }



        /// <summary>
        /// Read userinformation from the image and update a developer friendly collection with information about the user
        /// </summary>
        /// <param name="entry"></param>
        /// <param name="block"></param>
        void InitializeUserEntry(uint entry, NDDiskBlock block)
        {
            uint offset = entry * 64;

            UserEntry user = new UserEntry();
            user.UF = block.ReadByte(offset);

            if ((user.UF & 0x81) != 0)
            {
                user.EnterCount = block.ReadByte(offset + 1);  // Enter count
                user.UserName = block.ReadString(offset + 2, 16); // User name
                user.Password = block.ReadWord(offset + 18); // Encypted password
                user.DateCreated = block.Read2Word(offset + 20); // Date created
                user.LastDateEntered = block.Read2Word(offset + 24); // Last date logged in
                user.PagesReserved = block.Read2Word(offset + 28); // Number of reserved pages
                user.PagesUsed = block.Read2Word(offset + 32); // number of pages in use                
                user.DirectoryIndex = block.ReadByte(offset + 36);  // Directory Index  - not sure what this is, seems to be 0
                user.UserIndex = block.ReadByte(offset + 37); // User Index
                // 38-39 Not used
                user.DefaultFileAccess = block.ReadWord(offset + 40); // Default file access
                // 42-43 Address of the prvious user entry on the directory
                // 44-45 Address of the next user entry on the directory
                // 46    Not used

                // 47: MXOBL/ACOBL - object block counts, two ZERO-BASED nibbles.
                //   high = MXOBL - 1   maximum object blocks this user may have
                //   low  = ACOBL - 1   object blocks actually allocated so far
                // A user holds 256 files per object block: 1 block by default, up to 16 (4096
                // files) on version K, raised by @GIVE-OBJECT-BLOCKS and reported by
                // @USER-STATISTICS as MAXIMUM NUMBER OF FILES. A default user stores 0x00, which
                // is why this byte was recorded as "not used" until 2026-08-01 and why 256 files
                // looked like a hard limit.
                // Verified on a live SINTRAN III K pack: user BIGMAN (3 extra blocks, 482 files)
                // stores 0x31 = MXOBL 4 / ACOBL 2; every other user stores 0x00.
                // Doc: norskdata-ndfs/docs/NDFS-OBJECT-BLOCKS-SPEC.md
                byte objectBlocks = block.ReadByte(offset + 47);
                user.MaxObjectBlocks = (objectBlocks >> 4) + 1;
                user.AllocatedObjectBlocks = (objectBlocks & 0x0F) + 1;

                // 48-63 Friend table: Two bytes for each of the 8 possible friends
                // Each user can have up to 8 friends :)
                for (uint i = 0; i < 8; i++)
                {
                    // Read friend access
                    ushort friendAccess = block.ReadWord(offset + 48 + i * 2);
                    user.userFriends[i].Initialize(friendAccess);
                }

                if (userEntries.ContainsKey(user.UserIndex))
                {
                    Debug.WriteLine($"Unexpected duplicate UserID in InitializeUserEntry. UserID ='{user.UserIndex}', Name='{user.UserName}'");
                }
                else
                    userEntries.Add(user.UserIndex, user);
            }
        }


        void WriteUserEntryToBlock(uint entry, UserEntry user, NDDiskBlock block)
        {
            uint offset = entry * 64;

            block.WriteByte(offset, user.UF);

            block.WriteByte(offset + 1, user.EnterCount);  // Enter count

            block.WriteString(offset + 2, 16, user.UserName); // User name
            block.WriteWord(offset + 18, user.Password); // Encypted password
            block.Write2Word(offset + 20, user.DateCreated); // Date created
            block.Write2Word(offset + 24, user.LastDateEntered) ; // Last date logged in
            block.Write2Word(offset + 28, user.PagesReserved); // Number of reserved pages
            block.Write2Word(offset + 32,user.PagesUsed); // number of pages in use                
            block.WriteByte(offset + 36, user.DirectoryIndex);  // Directory Index  - not sure what this is, seems to be 0
            block.WriteByte(offset + 37, user.UserIndex); // User Index
                                                          // 38-39 Not used
            block.WriteWord(offset + 40, user.DefaultFileAccess); // Default file access
                                                                  // 42-43 Address of the prvious user entry on the directory
                                                                  // 44-45 Address of the next user entry on the directory
                                                                  // 46    Not used

            // 47: MXOBL/ACOBL back to zero-based nibbles (see the read path above). Clamped to
            // 1..16 so we cannot write a count SINTRAN could not express - 16 blocks of 256 files
            // is the version-K ceiling of 4096.
            int maxBlocks = user.MaxObjectBlocks < 1 ? 1 : (user.MaxObjectBlocks > 16 ? 16 : user.MaxObjectBlocks);
            int allocatedBlocks = user.AllocatedObjectBlocks < 1 ? 1 : user.AllocatedObjectBlocks;
            if (allocatedBlocks > maxBlocks) allocatedBlocks = maxBlocks;
            block.WriteByte(offset + 47, (byte)(((maxBlocks - 1) << 4) | (allocatedBlocks - 1)));

            // 48-63 Friend table: Two bytes for each of the 8 possible friends
            // Each user can have up to 8 friends :)
            for (uint i = 0; i < 8; i++)
            {
                // Write friend access
                block.WriteWord(offset + 48 + i * 2, user.userFriends[i].Bits);
            }                        
        }



        /// <summary>
        /// Returns the entry id for the user or -1 if error
        /// </summary>
        /// <param name="user">The user to find.</param>
        /// <param name="fs">The disk image.</param>
        /// <param name="entry">Set to the place of the user in the block.</param>
        /// <returns>The block with userEntry inside</returns>
        NDDiskBlock FindUserBlock(UserEntry user, Stream fs, ref uint entry)
        {
            NDDiskBlock block = new(fs);
            NDDiskBlock userFileIndexBlock = new(fs);

            entry = 0;

            if (user.UserIndex < 0) return null;
            if (user.UserIndex > MAX_USER_IDX) return null;

            // The IndexPointer points to a block containing pointers to other block containing actual UserFile details            
            if (!userFileIndexBlock.ReadBlock(IndexPointer.BlockID)) return null;

            // Now find the pointer to the block where this user lives
            uint bpOffset = (uint)(user.UserIndex / 32); // (32 users pr block)
            BlockPointer ufp = new BlockPointer(userFileIndexBlock.Read2Word(bpOffset * 4));

            // No block there, so we need to allocate one - and store the updated block 
            if (ufp.BlockID == 0)
            {
                var newBlockId = AllocateOneBlock(PointerType.Contiguous);
                if (newBlockId is not null)
                {
                    userFileIndexBlock.Write2Word(bpOffset * 4, (uint)newBlockId.Native);
                    if (!userFileIndexBlock.WriteBlock()) // Save the updated index-block to disk
                        return null;

                    ufp = newBlockId;
                }
                else
                {
                    // Something bad happened
                    return null;
                }
            }

            // Validate that the block poiner is correct
            if (ufp.BlockID == 0) return null;

            // Now we have the pointer to the block, read the block from disk
            if (ufp.Type != PointerType.Contiguous) return null;
            if (!block.ReadBlock(ufp.BlockID)) return null;

            //string h1 = block.md5(); // debug

            // Calculat record entry within the block (64 bytes pr entry, max 32 entries in a block = 2048KB)
            // Update user object with helper information
            entry = (uint)(user.UserIndex - (bpOffset * 8));

            return block;
        }


        /// <summary>
        /// Change only the password for a user on disk.
        /// Reads the user's block, modifies only the 2 password bytes at offset+18, writes the block back.
        /// All other bytes in the block remain untouched.
        /// </summary>
        /// <param name="user">The user entry (must have UserIndex set)</param>
        /// <param name="newPassword">The new password value (16-bit octal word)</param>
        /// <param name="fs">The filesystem stream</param>
        /// <returns>True if password was changed and written to disk</returns>
        internal bool ChangePassword(UserEntry user, ushort newPassword, Stream fs)
        {
            uint entry = 0;

            NDDiskBlock block = FindUserBlock(user, fs, ref entry);
            if (block == null) return false;

            // Only write the 2 password bytes at offset + 18 within the user's 64-byte entry
            uint offset = entry * 64;
            block.WriteWord(offset + 18, newPassword);

            // Update the in-memory user entry
            user.Password = newPassword;

            // Write block back to disk
            return block.WriteBlock();
        }

        /// <summary>
        /// Find the correct block on disk. Load block.
        /// Find the correct row in the block. Update Row, Save Block
        /// </summary>
        /// <param name="user"></param>
        /// <param name="fs">The disk image.</param>
        /// <returns></returns>
        internal bool SaveUserToDisk(UserEntry user, Stream fs)
        {
            uint entry = 0;

            NDDiskBlock block =  FindUserBlock(user, fs, ref entry);

            if (block == null) return false;

            // Update block with this user's information at position 'Entry'
            WriteUserEntryToBlock(entry, user, block);

            //string h2 = block.md5(); // debug
            //if (!h1.Equals(h2))
            //    Debug.Assert(false);

            // And write block back to disk
            if (block.WriteBlock()) return true;

            return false;
        }

      
        /// <summary>
        /// Add a new user. If user already exists, return existsing UserIndex
        /// </summary>
        /// <param name="username"></param>
        /// <param name="fs">The disk image.</param>
        /// <returns>The new user ID, if it fails it returns -1 </returns>        
        internal int AddUser(string username, Stream fs)
        {
            int idx = -1;

            username = username.ToUpper();
            // First make sure that user doesnt exists, if so return UserIndex
            foreach (var kv in userEntries)
            {
                string u1 = kv.Value.UserName.ToUpper();
                if (u1.Equals(username))
                    return (int)kv.Value.UserIndex;
            }


            // Look for the first free usernumber
            for (uint i=0; i<=MAX_USER_IDX; i++)
            {                
                if (!userEntries.ContainsKey(i))
                {
                    idx = (int)i; break;
                }    
            }

            if (idx < 0) return -1;

            UserEntry user = new UserEntry();
            user.UserIndex = (byte)idx;
            user.SetName(username);
            user.UF = 0x81; // set as used;

            // Find the correct block ID, load block, update block, save to disk
            if (SaveUserToDisk(user, fs))
            {
                userEntries.Add(user.UserIndex, user);
                return (int)user.UserIndex;
            }
            else
                return -1; ;
        }

        
        /// <summary>
        /// Delete a user
        /// </summary>
        /// <param name="username"></param>
        /// <param name="fs">The disk image.</param>
        /// <returns>True if successfull</returns>        
        internal bool DeleteUser(string username, Stream fs)
        {
            UserEntry user = null;
            username = username.ToUpper();

            // First make sure that user exists, if not return false (error = user doesnt exist)
            foreach (var kv in userEntries)
            {
                string u1 = kv.Value.UserName.ToUpper();
                if (u1.Equals(username))
                {
                    user = kv.Value;
                    break;
                }
            }
            if (user == null) return false;


            //TODO: Dont allow delete if the user has files!

            // Clear userentry object 
            user.SetName(""); // clear username
            user.UF = 0x00; // not used;
            user.Password = 0;
            // Maybe .. clear some other fields?

            // Find the correct block ID, load block, update block, save to disk
            if (SaveUserToDisk(user, fs))
            {
                // Remove from memory collection
                userEntries.Remove(user.UserIndex);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Find 'nBlocks' number of blocks that are one after the other.
        /// Use BitFile to detect where the free areas are, and the bitfile will also be updated to disk
        /// </summary>
        /// <param name="nBlocks">Number of block to allocate</param>
        /// <returns></returns>        
        private uint[] AllocateContiguousBlocks(int nBlocks)
        {
            if (_bitFile == null) return null;
            return _bitFile.AllocateContiguousBlocks(nBlocks);
        }

        /// <summary>
        /// Find 'nBlocks' number of blocks that are one after the other.
        /// Use BitFile to detect where the free areas are, and the bitfile will also be updated to disk
        /// </summary>
        /// <param name="type">The kind of block pointer to return.</param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        private BlockPointer AllocateOneBlock(BlockPointer.PointerType type)
        {
            if (_bitFile == null) return null;
            return _bitFile.AllocateOneBlock(type);
        }

        /// <summary>
        /// Keep a reference to the BitFile object. Needed when allocating/deallocating disk pages
        /// </summary>
        /// <param name="bitFile"></param>
        internal void SetBitFile(BitFile bitFile)
        {
            _bitFile = bitFile;
        }

        /// <summary>
        /// Dispose allocated objects and reference pointers
        /// </summary>
        public void Dispose()
        {
            userEntries.Clear();
            userEntries = null;
            _bitFile = null;
        }

        internal UserEntry FindUserByID(ushort userID)
        {
            if (userEntries.ContainsKey(userID)) return userEntries[userID];
            return null;
        }
    }

}
