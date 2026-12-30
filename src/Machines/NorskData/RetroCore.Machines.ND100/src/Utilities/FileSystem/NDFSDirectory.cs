using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileSystem.Common;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSElement;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSObject;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace RetroCore.Machines.ND100.Utilities.FileSystem
{
    public class NDFSDirectory : IDisposable
    {

        Stream _stream;
        public MasterBlock MasterBlock;
        private bool disposedValue;

        /// <summary>
        /// The bit file contains a free/ reserved map of the device unit. Each bit in the bit file corresponds to ane page(1 K) of the device unit.The page is free if the bit is O, and occupied if the bit is ane.
        /// </summary>

        public NDFSDirectory()
        {
            MasterBlock = new MasterBlock();
        }

        internal bool Initialize(Stream stream)
        {
            // Save the pointer
            _stream = stream;

            // Read the master block
            MasterBlock.Initialize(stream);
            if (!MasterBlock.ReadMasterBlock()) return false;

            return true;
        }







        /// <summary>
        /// Checks all files in the file-system, 
        /// and checks if all block pointers for the files are marked as "used" in the BitFile.
        /// </summary>
        public string GenerateBitmapReport()
        {

            int err = 0;

            StringBuilder sb = new StringBuilder();
            if (_stream == null)
            {
                return "File system not initialized !?";
            }

            try
            {


                foreach (var o in MasterBlock.ObjectFile.objectFiles.Values)
                {

                    bool isUsed = MasterBlock.BitFile.IsBlockUsed(o.FilePointer);

                    if (!isUsed)
                        sb.AppendLine($"BitMap error for ObjIdx:{o.FilePointer} NAME:{o.ObjectName} [INDEX POINTER NOT MARKED AS USED]");

                    //var blocks = o.GetFileBlocks();

                    if (o.PagesInFile > 0)
                    {


                        var blockPointers = o.GetAllBlockPointersForFile();

                        //if ((blocks != null) && (blockPointers != null))
                        //{
                        //    if (blocks.Count != blockPointers.Count)
                        //    {
                        //        Debug.Assert(false);
                        //        continue;
                        //    }
                        //}


                        if (blockPointers != null)
                        {
                            foreach (var bp in blockPointers)
                            {
                                isUsed = MasterBlock.BitFile.IsBlockUsed(bp);

                                if (!isUsed)
                                {
                                    sb.AppendLine($"BitMap error for Obj:{o.FilePointer} NAME:{o.ObjectName} BLOCK:{bp} [BLOCK NOT MARKED AS USED]");
                                    err++;
                                }
                            }
                        }
                        else
                        {
                            sb.AppendLine($"BitMap error for ObjIdx:{o.FilePointer} NAME:{o.ObjectName} [UNABLE TO LOAD INDEX POINTER FROM DISK]");
                            err++;
                        }
                    }

                    if (err > 100)
                    {
                        sb.Append("Reached ERRROR limit = 100");
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("GenerateBitmapReport failed unexpectedly: " + ex.Message);
            }

            return sb.ToString();

        }

        #region User Manipulation


        /// <summary>
        /// Add a new user
        /// </summary>
        /// <param name="username"></param>
        /// <returns>The new user ID, if it fails it returns -1 </returns>
        public int AddUser(string username)
        {
            return MasterBlock.UserFile.AddUser(username, _stream);
        }

        /// <summary>
        /// Delete a user
        /// </summary>
        /// <param name="username"></param>
        /// <returns></returns>
        public bool DeleteUser(string username)
        {
            return MasterBlock.UserFile.DeleteUser(username, _stream);
        }


        /// <summary>
        /// Save a UserEntry to disk
        /// </summary>
        /// <param name="user"></param>
        /// <returns>The new user ID, if it fails it returns -1 </returns>
        public bool SaveUser(UserEntry user)
        {
            return MasterBlock.UserFile.SaveUserToDisk(user, _stream);
        }

        /// <summary>
        /// Change only the password for a user on disk.
        /// Only the 2 password bytes are modified in the block; all other data remains untouched.
        /// </summary>
        /// <param name="user">The user entry</param>
        /// <param name="newPassword">New password value (16-bit octal word)</param>
        /// <returns>True if password was changed and written to disk</returns>
        public bool ChangeUserPassword(UserEntry user, ushort newPassword)
        {
            return MasterBlock.UserFile.ChangePassword(user, newPassword, _stream);
        }

        /// <summary>
        /// Find UserID based on UserName
        /// </summary>
        /// <param name="username"></param>
        /// <returns></returns>
        public int GetUserID(string username)
        {
            if (MasterBlock.UserFile.userEntries.Count > 0)
            {
                foreach (UserEntry ue in MasterBlock.UserFile.userEntries.Values)
                {
                    if (username == ue.UserName) return ue.UserIndex;
                }
            }
            return -1;
        }

        /// <summary>
        /// Return UserEntry object based on UserName
        /// </summary>
        /// <param name="username"></param>
        /// <returns></returns>
        public UserEntry? GetUserByName(string username)
        {
            if (MasterBlock.UserFile.userEntries.Count > 0)
            {
                foreach (UserEntry ue in MasterBlock.UserFile.userEntries.Values)
                {
                    if (username == ue.UserName) return ue;
                }
            }

            return null;
        }

        /// <summary>
        /// Return UserEntry object based on User ID
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        public UserEntry? GetUserByID(int id)
        {
            if (id < 0) return null;

            if (MasterBlock.UserFile.userEntries.Count > 0)
            {
                foreach (UserEntry ue in MasterBlock.UserFile.userEntries.Values)
                {
                    if (id == ue.UserIndex) return ue;
                }
            }

            return null;
        }

        /// <summary>
        /// Give user some space to spend for files
        /// Updates user.PagesReserved with the increased blockcount
        /// (And at the same time reduces the ReservedPages in MasterBlock)
        /// </summary>
        /// <param name="id">User idx</param>
        /// <param name="blockCount">Number of blocks to allocate for user. Can be negative to take away space</param>
        /// <returns></returns>
        public bool GiveUserSpaceByID(int id, int blockCount)
        {
            UserEntry? ue = GetUserByID(id);
            if (ue == null) return false;

            // Removing pages ?
            if (blockCount < 0)
            {
                // Calculate max pages to give back
                int MaxFree = (int)(ue.PagesReserved - ue.PagesUsed);

                // Limit blocks to give back to max
                if (MaxFree > int.Abs(blockCount))
                {
                    blockCount = -MaxFree;
                }

            }

            if (blockCount > 0)
            {
                // Reserve pages 
                bool masterUpdatedOk = MasterBlock.ReserveNewPages((uint)blockCount);
                if (!masterUpdatedOk)
                {
                    Logger.Log($"FATAL!! Unable to reserve new pages in MasterBlock for user {ue.UserName}, blocksCount = {blockCount}", Logger.LogLevel.Error);
                    return false;

                }
            }
            else
            {
                // Give this pages back to directory..
                bool masterUpdatedOk = MasterBlock.UnReservePages((uint)int.Abs(blockCount));
                Logger.Log($"FATAL!! Unable to un-reserve new pages in MasterBlock for user {ue.UserName}, blocksCount = {blockCount}", Logger.LogLevel.Error);
                return false;

            }

            // Update user object
            ue.PagesReserved = (uint)(ue.PagesReserved + blockCount);
            if (!SaveUser(ue))
            {
                Logger.Log($"FATAL! Failed to save user with index {id} after PagesReserved was updated", Logger.LogLevel.Error);

                // try to reverse MasterBlock changes
                if (blockCount > 0)
                {
                    // Reserve pages 
                    bool masterUpdatedOk = MasterBlock.UnReservePages((uint)blockCount);
                    if (!masterUpdatedOk)
                        Logger.Log($"FATAL!! Unable to reverse the update to MasterBlock for user {ue.UserName}, blocksCount = {blockCount}", Logger.LogLevel.Error);
                }
                else
                {
                    bool masterUpdatedOk = MasterBlock.ReserveNewPages((uint)int.Abs(blockCount));
                    if (!masterUpdatedOk)
                        Logger.Log($"FATAL!! Unable to reverse the update to MasterBlock for user {ue.UserName}, blocksCount = {blockCount}", Logger.LogLevel.Error);
                }

            }

            return true;
        }


        /// <summary>
        /// Grants a user additional object blocks, raising the number of files they may hold.
        /// </summary>
        /// <param name="id">
        /// The user index.
        /// </param>
        /// <param name="count">
        /// Object blocks to ADD. Must be 1 or more.
        /// </param>
        /// <param name="message">
        /// Receives a description of what happened, suitable for showing to an operator.
        /// </param>
        /// <returns>
        /// True when the grant was applied and saved.
        /// </returns>
        /// <remarks>
        /// <para><b>The <c>@GIVE-OBJECT-BLOCKS</c> equivalent</b></para>
        /// This mirrors the SINTRAN operator command
        /// <c>@GIVE-OBJECT-BLOCKS &lt;user&gt;,&lt;count&gt;</c>, which likewise ADDS to the
        /// maximum rather than setting it. One object block is 256 files; a user gets one block
        /// when created and may hold up to 16, i.e. 4096 files, which is the version-K ceiling.
        /// The stored counts live in the two nibbles of user-entry byte 47 (MXOBL high, ACOBL
        /// low, both zero-based).
        /// <para>
        /// VERIFIED on a live SINTRAN III K pack: user BIGMAN reported MAXIMUM NUMBER OF FILES
        /// 256 before, and 1024 after <c>@GIVE-OBJECT-BLOCKS BIGMAN,3</c>, with byte 47 reading
        /// back <c>0x31</c>.
        /// </para>
        /// <para><b>What this does not do</b></para>
        ///  - It does not allocate the blocks. Only the maximum moves; SINTRAN allocates a block
        ///    the first time a file needs it.
        ///  - It does not reserve disk pages. Object blocks cap the number of FILES, not their
        ///    size — page quota is separate, see <see cref="GiveUserSpaceByID"/>.
        ///  - It does not make this implementation able to WRITE into a second object block. That
        ///    needs a SubIndexed object file, which
        ///    <c>ObjectFile.AddObjectFileToDirectory</c> does not yet handle. Reading a pack that
        ///    already has one works; creating file 257 here still fails.
        /// <para>
        /// Doc: <c>DOCS/NDFS-Object-Blocks.md</c>.
        /// </para>
        /// </remarks>
        public bool GiveObjectBlocksByID(int id, int count, out string message)
        {
            UserEntry? ue = GetUserByID(id);
            if (ue == null)
            {
                message = $"No user with index {id}";
                return false;
            }

            if (count < 1)
            {
                message = "The number of object blocks to give must be 1 or more";
                return false;
            }

            int newMax = ue.MaxObjectBlocks + count;
            if (newMax > UserEntry.MaxObjectBlocksLimit)
            {
                int grantable = UserEntry.MaxObjectBlocksLimit - ue.MaxObjectBlocks;
                message = $"Cannot give user {ue.UserName} {count} more object block(s): they have "
                    + $"{ue.MaxObjectBlocks} and SINTRAN allows at most "
                    + $"{UserEntry.MaxObjectBlocksLimit} "
                    + $"({UserEntry.MaxObjectBlocksLimit * UserEntry.FilesPerObjectBlock} files). "
                    + $"At most {grantable} more can be granted.";
                return false;
            }

            int previousMax = ue.MaxObjectBlocks;
            ue.MaxObjectBlocks = newMax;

            if (!SaveUser(ue))
            {
                // Put the entry back the way it was so the in-memory view does not claim a
                // ceiling the disk does not have.
                ue.MaxObjectBlocks = previousMax;
                message = $"Failed to save user {ue.UserName} after raising the object block count";
                Logger.Log(message, Logger.LogLevel.Error);
                return false;
            }

            message = $"User {ue.UserName} now has {newMax} object block(s) - "
                + $"{newMax * UserEntry.FilesPerObjectBlock} files maximum "
                + $"(was {previousMax * UserEntry.FilesPerObjectBlock}).";
            Logger.Log(message, Logger.LogLevel.Device);
            return true;
        }

        /// <summary>
        /// Lowers a user's object-block maximum.
        /// </summary>
        /// <param name="id">
        /// The user index.
        /// </param>
        /// <param name="count">
        /// Object blocks to remove. Must be 1 or more.
        /// </param>
        /// <param name="message">
        /// Receives a description of what happened, suitable for showing to an operator.
        /// </param>
        /// <returns>
        /// True when the reduction was applied and saved.
        /// </returns>
        /// <remarks>
        /// <b>This has no SINTRAN equivalent.</b> No command to remove object blocks is
        /// documented in the manuals, nor was one found while carving the kernel — consistent
        /// with the structure, since a file's number is derived from the block it sits in, so
        /// dropping a block would orphan every file in it. This exists only so a tool can undo
        /// its own grant, and refuses to drop the maximum below the number of blocks actually
        /// allocated.
        /// </remarks>
        public bool TakeObjectBlocksByID(int id, int count, out string message)
        {
            UserEntry? ue = GetUserByID(id);
            if (ue == null)
            {
                message = $"No user with index {id}";
                return false;
            }

            if (count < 1)
            {
                message = "The number of object blocks to take must be 1 or more";
                return false;
            }

            int newMax = ue.MaxObjectBlocks - count;
            if (newMax < ue.AllocatedObjectBlocks)
            {
                message = $"Cannot take {count} object block(s) from user {ue.UserName}: "
                    + $"{ue.AllocatedObjectBlocks} of {ue.MaxObjectBlocks} are allocated and hold "
                    + "files. Lowering the maximum below the allocated count would orphan them.";
                return false;
            }

            if (newMax < 1)
            {
                message = "A user must keep at least one object block";
                return false;
            }

            int previousMax = ue.MaxObjectBlocks;
            ue.MaxObjectBlocks = newMax;

            if (!SaveUser(ue))
            {
                ue.MaxObjectBlocks = previousMax;
                message = $"Failed to save user {ue.UserName} after lowering the object block count";
                Logger.Log(message, Logger.LogLevel.Error);
                return false;
            }

            message = $"User {ue.UserName} now has {newMax} object block(s) - "
                + $"{newMax * UserEntry.FilesPerObjectBlock} files maximum.";
            Logger.Log(message, Logger.LogLevel.Device);
            return true;
        }

        /// <summary>
        /// Counts the files currently held by a user.
        /// </summary>
        /// <param name="userIndex">
        /// The user index to count for.
        /// </param>
        /// <returns>
        /// The number of object entries owned by that user.
        /// </returns>
        /// <remarks>
        /// Counted live rather than read from a stored total: SINTRAN never compacts the object
        /// table, so deleting a file leaves a hole and any cached figure drifts.
        /// </remarks>
        public int CountUserFiles(int userIndex)
        {
            int count = 0;
            if (MasterBlock?.ObjectFile?.objectFiles == null)
                return 0;

            // The owner is the HIGH byte of the word at entry offset 34. That byte is the true
            // owner on disk and stays correct however many object blocks a user holds - unlike the
            // LOW byte, which is only the slot within the block and therefore cannot express a
            // file number above 255. That distinction is why directory listings always looked
            // right while the derived file NUMBER was wrong past a user's first block.
            // Doc: DOCS/NDFS-Object-Blocks.md
            foreach (ObjectEntry oe in MasterBlock.ObjectFile.objectFiles.Values)
            {
                if (oe != null && (int)(oe.ObjectIndexOfThisObjectEntry >> 8) == userIndex)
                    count++;
            }

            return count;
        }

        #endregion User Manipulation


        #region OBjectEntry manipluation (= FILES)
        /// <summary>
        /// Return ObjectEntry based on Object ID (=file-id, =ObjectIndexOfThisObjectEntry)
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        public ObjectEntry? GetObjectEntryByID(int id)
        {
            if (id < 0) return null;

            if (MasterBlock.ObjectFile.objectFiles.Count > 0)
            {
                foreach (ObjectEntry oe in MasterBlock.ObjectFile.objectFiles.Values)
                {
                    if (id == oe.ObjectIndexOfThisObjectEntry) return oe;
                }
            }

            return null;
        }




        public ObjectEntry? GetObjectEntryByUserAndFile(ObjectEntry oe, ushort userID)
        {
            string filename = oe.ObjectName + ":" + oe.Type;
            return GetObjectEntryByUserAndFile(filename, userID);
        }

        /// <summary>
        /// Return ObjectEntry based on Object ID (=file-id, =ObjectIndexOfThisObjectEntry)
        /// </summary>
        /// <param name="fileName">Name and type, with a colon or a dot between.</param>
        /// <param name="userID">The user the file belongs to.</param>
        /// <returns></returns>
        public ObjectEntry? GetObjectEntryByUserAndFile(string fileName, ushort userID)
        {
            fileName = fileName.Replace(".", ":");

            string[] fi = fileName.Split(":");
            string fname = fi[0].Trim();
            string fext = "";
            if (fi.Length > 1)
            {
                fext = fi[1].Trim();
            }

            foreach (ObjectEntry oe in MasterBlock.ObjectFile.objectFiles.Values)
            {
                if (
                    ((oe.ObjectIndexOfThisObjectEntry >> 8 & 0xFF) == userID) &&
                    (string.Equals(oe.Type, fext)) &&
                    (string.Equals(oe.ObjectName, fname))
                    )
                {
                    return oe;
                }
            }

            return null;
        }

        /// <summary>
        /// Save a ObjectEntry to disk
        /// </summary>
        /// <param name="oe"></param>
        /// <returns>True if successful</returns>
        public bool SaveObjectEntry(ObjectEntry oe)
        {
            return MasterBlock.ObjectFile.SaveObjectEntry(oe);
        }


        #endregion OBjectEntry manipluation (= FILES)


        #region High level file helper functions
        /// <summary>
        /// Import all files from the "windows" path into the filesystem of the ND image
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public int ImportDirectoryFiles(string path)
        {
            int fileCnt = 0;
            int userCnt = 0;

            string[] dirs = Directory.GetDirectories(path, "*", SearchOption.TopDirectoryOnly);

            foreach (string fullDirname in dirs)
            {
                string dirname = Path.GetFileName(fullDirname);
                if ((dirname[0] == '(') && (dirname[dirname.Length - 1] == ')') && Directory.Exists(fullDirname))
                {
                    // User, we need to create user if he doesnt exists
                    string userName = dirname.Substring(1, dirname.Length - 2);

                    int userID = GetUserID(userName);

                    if (userID < 0)
                    {
                        userID = AddUser(userName);

                        if (userID > 0)
                        {
                            userCnt++;
                            Logger.Log($"Adding user {userName}, got UserID = {userID}", Logger.LogLevel.Device);
                        }
                        else
                        {
                            Logger.Log($"Couldn't add user {userName}. Error!", Logger.LogLevel.Error);
                        }

                    }

                    if (userID >= 0)
                    {
                        // We have a valid user
                        //Scan all files in the catalog, and add to userID in the ND file system

                        try
                        {
                            // Import files from subddir(
                            string[] fileEntries = Directory.GetFiles($"{fullDirname}");
                            foreach (string fileName in fileEntries)
                            {
                                if (File.Exists(fileName)) // Not a directory then..
                                {
                                    byte[] fileData = File.ReadAllBytes(fileName);

                                    FileInfo fileInfo = new FileInfo(fileName);
                                    DateTime fileDate = fileInfo.CreationTime;

                                    string shortName = fileInfo.Name;


                                    bool addOk = AddFile(shortName, (ushort)userID, fileDate, fileData);
                                    if (addOk)
                                    {
                                        Logger.Log($"Added file '({userName}){shortName}', {fileData.Length} bytes", Logger.LogLevel.Device);
                                        fileCnt++;
                                    }
                                    else
                                    {
                                        Logger.Log($"FAILED to add file '({userName}){shortName}', {fileData.Length} bytes", Logger.LogLevel.Error);
                                    }
                                }
                            }

                        }
                        catch (Exception ex)
                        {
                            //Console.WriteLine($"Unexpected exception in ImportDirectoryFiles : {ex.ToString()}");
                            Debug.WriteLine($"Unexpected exception in ImportDirectoryFiles : {ex.ToString()}");
                        }
                    }
                }
            }


            Logger.Log($"Added {fileCnt} files and {userCnt} users", Logger.LogLevel.Device);

            return fileCnt;
        }


        /// <summary>
        /// Get ObjectEntry for file
        /// Wrapper function to help make cleaner API
        /// </summary>
        /// <param name="filename"></param>
        /// <param name="userID"></param>
        /// <returns></returns>
        public ObjectEntry GetFileObject(string filename, ushort userID)
        {

            return this.GetObjectEntryByUserAndFile(filename, userID);
        }


        /// <summary>
        /// Rename a file
        /// </summary>
        /// <param name="orgName"></param>
        /// <param name="newName"></param>
        /// <param name="userID">The user the file belongs to.</param>
        /// <returns></returns>
        public bool RenameFile(string orgName, string newName, ushort userID)
        {
            Debug.Assert(false);
            // TODO: debug

            var oe = this.GetObjectEntryByUserAndFile(orgName, userID);

            if (oe == null)
            {
                // Error = unable to find file
                return false;
            }


            oe.SetFileName(newName);
            if (!oe.IsValidFile()) return false;
            if (!SaveObjectEntry(oe))
            {
                return false;
            }

            return true;
        }


        /// <summary>
        /// Delete file. Return true if success
        /// </summary>
        /// <param name="filename"></param>
        /// <param name="userID"></param>
        /// <returns></returns>
        public bool DeleteFile(string filename, ushort userID)
        {
            var oe = this.GetObjectEntryByUserAndFile(filename, userID);





            if (oe == null)
            {
                // Error = unable to find file
                Logger.Log($"DeletFile -Unable to find objectEntry for '{filename}' for userID {userID}", Logger.LogLevel.Device);
                return false;
            }


            Logger.Log($"INFO: DeleteFile - ObjectEntry found. Key={oe.ObjectIndexOfThisObjectEntry} ", Logger.LogLevel.Device);


            // Store key to cached object. The cache (ObjectFile.objectFiles) is keyed by CacheKey,
            // the slot in the object file (object block * 32 + entry), since 7ee8dd811 (more than
            // 256 files per user). DeleteFile kept removing by ObjectIndexOfThisObjectEntry, which
            // is a different number, so a deleted file stayed in the cache: a new file put in the
            // freed slot got the same CacheKey and AddFile turned it away as a duplicate
            // (ND100_FileSystemTests.TestAddSmallFilex2 / TestAddLargeFilex2, found 2026-11-23).
            // Read it before MarkDeleted, which clears the entry.
            long key = oe.CacheKey;

            var indexPtr = oe.FilePointer;
            if (indexPtr.BlockID > 0)
            {
                var blocks = oe.GetAllBlockPointersForFile();
                foreach (var b in blocks)
                {
                    // Valid pointer ? (we might have "zero" pointers for "empty" data)
                    if (b.BlockID != 0)
                    {
                        // Release data blocks 
                        this.MasterBlock.BitFile.SetBlockUsed(b, false);
                        DecreasePagesUsed(userID, 1);
                    }
                }

                // Release Index block
                this.MasterBlock.BitFile.SetBlockUsed(indexPtr, false);

            }

            oe.MarkDeleted();

            if (!SaveObjectEntry(oe))
            {
                return false;
            }

            // Delete the entry from the cache
            if (MasterBlock.ObjectFile.objectFiles.ContainsKey(key))
                MasterBlock.ObjectFile.objectFiles.Remove(key);


            return true;
        }

        /// <summary>
        /// Add a file to ND file system using a "fake" ObjectEntry with some details about the file.
        /// </summary>
        /// <param name="filename"></param>
        /// <param name="userID"></param>
        /// <param name="fileDate"></param>
        /// <param name="fileData"></param>
        /// <returns></returns>
        public bool AddFile(string filename, ushort userID, DateTime fileDate, byte[] fileData)
        {
            ObjectEntry tempOE = new ObjectEntry(null);
            tempOE.InitializeObjectEntryFileInfo(filename);
            tempOE.SetDateCreated(fileDate);
            tempOE.SetFileSize((uint)fileData.Length);
            return AddFile(tempOE, userID, fileData);
        }
        /// <summary>
        /// Add file, return objectFile ?
        /// </summary>
        /// <param name="sourceOE">The entry of the file to add.</param>
        /// <param name="userID"></param>
        /// <param name="fileData"></param>
        /// <param name="autoAllocatePages">True to give the user more pages when the file does not fit; false refuses it.</param>
        /// <returns></returns>
        public bool AddFile(ObjectEntry sourceOE, ushort userID, byte[] fileData, bool autoAllocatePages = true)
        {

            UserEntry ue = MasterBlock.UserFile.FindUserByID(userID);
            if (ue == null)
            {
                //ErrorMSG = "Unable to find user";
                Logger.Log($"AddFile - Unable to find user with idx {userID}", Logger.LogLevel.Error);
                return false;
            }


            if (GetObjectEntryByUserAndFile(sourceOE, userID) != null)
            {
                Logger.Log($"AddFile - File already exists", Logger.LogLevel.Error);
                return false;
            }

            int fileTotalPages = 0;
            // Calculate pageSize
            if (fileData != null)
            {
                fileTotalPages = (fileData.Length + 2047) / 2048;
            }


            // Check if we have enough space. Allocate more space if possible.
            int availUserPages = (int)(ue.PagesReserved - ue.PagesUsed);
            if (availUserPages < fileTotalPages)
            {
                if (autoAllocatePages == false) return false; // ErrorMsg = out of space



                // try to allocate pages to user..
                int pagesNeeded = fileTotalPages - availUserPages;


                if (MasterBlock.UnreservedPages < pagesNeeded)
                {

                    Logger.Log($"Drive has no more free space. UnreservedPages = 0", Logger.LogLevel.Error);
                    // No more space on device, 
                    return false;

                }
                else
                {
                    if (!GiveUserSpaceByID(userID, pagesNeeded))
                    {
                        Logger.Log($"ErrorMsg = Unable to allocate more pages for user", Logger.LogLevel.Error);
                        return false;
                    }
                }
            }

            int allocatedBlocksBefore = ue.AllocatedObjectBlocks;

            var new_OE = MasterBlock.ObjectFile.AddObjectFileToDirectory(sourceOE, userID, ue);

            if (new_OE == null)
            {
                Logger.Log($"AddObjectFileToDirectory() failed", Logger.LogLevel.Error);
                return false; // failed to add file to directory
            }

            // If that file opened a new object block, the raised ACOBL has to reach the disk. It is
            // the low nibble of user-entry byte 47, and a directory walk uses it to decide how many
            // blocks to look in - so losing it here would make every file in the new block
            // invisible on the next mount.
            if (ue.AllocatedObjectBlocks != allocatedBlocksBefore)
            {
                if (!SaveUser(ue))
                {
                    Logger.Log($"FATAL! Failed to save user {ue.UserName} after growing to "
                        + $"{ue.AllocatedObjectBlocks} object block(s)", Logger.LogLevel.Error);
                    return false;
                }
            }


            // Now start saving the actual data to disk

            // Create an dataIndexPointer to point to a new Index block where we can store pointers to the actual data.
            // This datablock is NOT counted as "PagesUsed" for the actual user.
            BlockPointer dataIndexPointer = MasterBlock.BitFile.AllocateOneBlock(BlockPointer.PointerType.Indexed);

            // Check if we have a valid pointer
            if ((dataIndexPointer == null) || (dataIndexPointer.BlockID == 0))
            {
                Logger.Log($"Unable to allocate pointer for indexblock. Disk full?", Logger.LogLevel.Error);
                return false;
            }


            // Need to update the directory-index for thes file with the pointer to the newly created index block
            new_OE.FilePointer = dataIndexPointer;
            new_OE.FileType = FileTypes.IndexedFile;

            if (!MasterBlock.ObjectFile.SaveObjectEntry(new_OE))
            {
                Logger.Log($"Unable to update objectEntry. Trying to release the block: {dataIndexPointer} ", Logger.LogLevel.Error);

                // try to release newly allocated block
                if (MasterBlock.BitFile.SetBlockUsed(dataIndexPointer, false))
                {
                    Logger.Log($"Unable to update objectEntry. Now we have one used block that is lost: {dataIndexPointer} ", Logger.LogLevel.Error);
                }
                return false;
            }


            // Load the newly allocated block from disk
            NDDiskBlock indexBlock = new NDDiskBlock(_stream, BlockType.IndexBlock);
            if (!indexBlock.ReadBlock(dataIndexPointer))
            {
                Logger.Log($"ERROR! Unable to read indexblock {dataIndexPointer} ", Logger.LogLevel.Device);
                return false;
            }

            // Clear the block and save it back to disk
            indexBlock.Fill(0x00);
            indexBlock.WriteBlock();


            int offset = 0;
            int emptyBlocks = 0;
            int actualDataPages = 0;

            for (int i = 0; i < fileTotalPages; i++)
            {

                // Copy source data bytes into a buffer
                byte[] dataBuffer = new byte[2048];
                Array.Fill<byte>(dataBuffer, 0x00); // make sure its clear                
                int bytesToCopy = Math.Min(2048, fileData.Length - offset);
                Array.Copy(fileData, offset, dataBuffer, 0, bytesToCopy);
                offset += bytesToCopy;


                // Check if we have a special "empty" block (all zeros = no allocation needed)
                bool blockIsEmpty = true;
                for (int cnt = 0; cnt < dataBuffer.Length; cnt++)
                {
                    if (dataBuffer[cnt] != 0) { blockIsEmpty = false; break; }
                }


                BlockPointer dataPointer = new BlockPointer(0);

                // Allocate data block
                if (!blockIsEmpty)
                {
                    dataPointer = MasterBlock.BitFile.AllocateOneBlock(BlockPointer.PointerType.Contiguous);

                    // Used data pages are counted as used for the user
                    // Load user from disk. Update pages used. Save user
                    IncreasePagesUsed(userID, 1);
                    actualDataPages++;
                }

                // Debug log
                Logger.Log($"Debug! Saving block {i + 1} out of total {new_OE.PagesInFile} blocks to newly allocated {dataPointer}", Logger.LogLevel.Device); //DEBUG!


                // Update Index block.
                if (!indexBlock.SetBlockPointer((uint)i, dataPointer))
                {

                    Logger.Log($"ERROR! Unable to update indexblock via SetBlockPointer ({i},{dataPointer})", Logger.LogLevel.Device);
                    return false;
                }

                // Save Index Block to disk (with new infomration about datapointer)
                if (!indexBlock.WriteBlock())
                {
                    Logger.Log($"ERROR! Unable to update IndexBlock back to disk (I={i}, DataBlockPointer={dataPointer})", Logger.LogLevel.Device);
                    return false;
                }

                if (blockIsEmpty)
                {
                    Logger.Log($"Found empty block at block position {i}.", Logger.LogLevel.Debug); // Debug
                    emptyBlocks++;
                }
                else
                {
                    // Fill data into DataBlock
                    NDDiskBlock dataBlock = new NDDiskBlock(_stream, BlockType.Data);
                    if (!dataBlock.ReadBlock(dataPointer))
                    {
                        Logger.Log("ERROR! Unable to read empty datablock", Logger.LogLevel.Device);
                        return false;
                    }

                    try
                    {
                        // Clear block just read from disk
                        dataBlock.Fill(0x00);

                        // Now add data to the block and save it back to disk

                        dataBlock.WriteBytes(0, dataBuffer);

                    }
                    catch (Exception ex)
                    {

                        Logger.Log($"Exception! Filling Datablock (I={i}, DataBlockPointer={dataPointer}): {ex.Message}", Logger.LogLevel.Error);
                        Debug.Assert(false);
                    }


                    if (!dataBlock.WriteBlock())
                    {

                        Logger.Log($"ERROR! Unable to write filled datablock (I={i}, DataBlockPointer={dataPointer})", Logger.LogLevel.Device);
                        return false;
                    }

                    // Clear the block from memory
                    dataBlock.Dispose();
                    dataBlock = null;
                }
            }


            if (emptyBlocks != 0)
            {
                // Need to update the directory-index for this file with updated PagesInFile because we found empty-blocks
                if (new_OE.PagesInFile > emptyBlocks)
                {
                    new_OE.PagesInFile = (uint)(new_OE.PagesInFile - emptyBlocks);
                }
                else
                {
                    // More empty blocks than pages in file?? How?
                    Logger.Log($"More empty blocks ({emptyBlocks}) than pages ({new_OE.PagesInFile})", Logger.LogLevel.Device);
                    new_OE.PagesInFile = 0;
                }

                if (!MasterBlock.ObjectFile.SaveObjectEntry(new_OE))
                {
                    // Log, but its not much we can do at this point..
                    Logger.Log($"Unable to update objectEntry with {emptyBlocks} emptyBlocsk", Logger.LogLevel.Error);
                }
            }

            // If we have had files with "holes" in the source, then we now dont have holes, and more allocated pages. 
            // Make sure to update the ObjectEntry (aka file) with the correct info on actual pages used.
            if (new_OE.PagesInFile != (uint)actualDataPages)
            {
                new_OE.PagesInFile = (uint)actualDataPages;
                if (!MasterBlock.ObjectFile.SaveObjectEntry(new_OE))
                {
                    // Log, but its not much we can do at this point..
                    Logger.Log($"Unable to update objectEntry with PagesInFile={actualDataPages}", Logger.LogLevel.Error);
                }
            }


            if (new_OE != null)
            {
                if (MasterBlock.ObjectFile.objectFiles.ContainsKey(new_OE.CacheKey))
                {
                    // The file is on the disk by now, but the cache already holds an entry for its
                    // slot: the cache and the object file disagree. Say which file and which slot.
                    Logger.Log($"AddFile - '{new_OE.ObjectName}' for user {ue.UserName} (index {userID}) was written to object-file slot {new_OE.CacheKey} "
                        + $"(object block {new_OE.BlockIDReference}, entry {new_OE.BlockIDEntry}), but the directory cache already holds "
                        + $"'{MasterBlock.ObjectFile.objectFiles[new_OE.CacheKey].ObjectName}' for that slot; the add is refused", Logger.LogLevel.Error);
                    Debug.WriteLine($"Duplicate object key {new_OE.ObjectIndexOfThisObjectEntry} Name:{new_OE.ObjectName}");
                }
                else
                {
                    // Update username into the object entry structure for ease of use later!!
                    new_OE.UserName = ue.UserName;
                    MasterBlock.ObjectFile.objectFiles.Add(new_OE.CacheKey, new_OE);

                    return true;
                }

            }

            return false;
        }

        /// <summary>
        /// Increase number of pages used for this user (when files are added)
        /// </summary>
        /// <param name="userID"></param>
        /// <param name="pages"></param>
        private bool IncreasePagesUsed(ushort userID, uint pages)
        {
            UserEntry ue = GetUserByID(userID);
            if (ue != null)
            {
                ue.PagesUsed += pages;
                if (SaveUser(ue)) return true;
            }
            return false;
        }

        /// <summary>
        /// Decrease number of pages used for this user (when files are deleted)
        /// </summary>
        /// <param name="userID"></param>
        /// <param name="pages"></param>
        private bool DecreasePagesUsed(ushort userID, uint pages)
        {
            UserEntry ue = GetUserByID(userID);
            if (ue != null)
            {
                if (ue.PagesUsed < pages) return false; // Can't go negative!

                ue.PagesUsed -= pages;
                if (SaveUser(ue)) return true;
            }
            return false;
        }

        #endregion High level file helper functions


        #region Dispose
        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    _stream = null;
                    this.MasterBlock.Dispose();
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~NDFSDirectory()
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
        #endregion Dispose
    }
}
