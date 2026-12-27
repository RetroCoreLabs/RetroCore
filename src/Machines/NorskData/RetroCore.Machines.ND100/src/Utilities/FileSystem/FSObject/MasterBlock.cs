using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileSystem.Common;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSElement;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Text;
using System.Threading.Tasks;
using static RetroCore.Machines.ND100.Utilities.FileSystem.Common.BlockPointer;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.FSObject
{
    public class MasterBlock : IDisposable
    {
        private bool disposedValue;

        /// <summary>
        /// In PAGES of 2048 (ND uses 2048 bytes pages, =1024 WORD pages)
        /// </summary>
        public uint ImageSize { get; set; }

        /// <summary>
        /// Directoryname, max 16 bytes
        /// </summary>
        public string DirectoryName { get; internal set; }

        public ObjectFile ObjectFile { get; internal set; }
        public UserFile UserFile { get; internal set; }

        /// <summary>
        /// Reference to the BitFile object that handles all disk-allocation
        /// </summary>
        public BitFile BitFile { get; internal set; }

        /// <summary>
        /// Calculated ?
        /// </summary>
        public uint UnreservedPages { get; internal set; }

        /// <summary>
        /// Calculated from filesize on disk
        /// </summary>
        public uint DirectorySize { get; internal set; }

        // Extended information

        public uint ExtPagesAvailable { get; internal set; }
        public uint ExtLastSystemNumber { get; internal set; }
        public uint ExtFlagWord { get; internal set; }

        public uint ExtReserved1 { get; internal set; }
        public uint ExtReserved2 { get; internal set; }
        public uint ExtReserved3 { get; internal set; }
        public uint ExtCheckSum { get; internal set; }

        public bool ExtValid { get; internal set; }


        /// <summary>
        /// Internal reference to the stream object for easy access
        /// </summary>
        Stream _fs;


        public MasterBlock()
        {
            ObjectFile = new ObjectFile();
            UserFile = new UserFile();            
            BitFile = new BitFile();
        }

        public bool Initialize(Stream fs)
        {
            _fs = fs;
            return ReadMasterBlock();
        }

        /// <summary>
        /// The Extended Info checksum the way the SINTRAN kernel computes it: the 16-bit sum of the
        /// seven words 1751B-1757B (reserved 3, 2, 1, flag word, system number, pages-available high
        /// word, pages-available low word), overflow past bit 15 dropped. Kernel: WXDIR writes it
        /// (loop at 037714-037721), CHDSI checks it at ENTER-DIRECTORY (loop at 040007-040014).
        /// </summary>
        public static uint ComputeExtChecksum(uint reserved3, uint reserved2, uint reserved1,
                                              uint flagWord, uint systemNumber, uint pagesHi, uint pagesLo)
        {
            uint sum = reserved3 + reserved2 + reserved1 + flagWord + systemNumber + pagesHi + pagesLo;
            return sum & 0xFFFF;
        }
           

        /// <summary>
        /// Read the Master Block
        /// </summary>
        /// <param name="dir"></param>
        /// The mast block is a 1 K block located at lowest address on the unit. Only the last part of the master block is used by the file systerm.
        /// The remaining part of the master block may be used, for instanoe, for a restart program. The last part of the master block is called the directory entry.
        /// The directory entry contains the name of the device unit (the "directory name"), pointers to three files:
        ///     * The bit file
        ///     * The user file 
        ///     * The object file
        /// And number of pages not reserved for any users.
        internal bool ReadMasterBlock()
        {
            // The first part (2016 bytes) is reserved for bootstrap program

            // For Floppies, the "Binary Loader" bootstrap program looks BPUN but its actual FLOMON.
            // You read in the data from block 0, process it "almost" like BPUN and executes it. Autostart if code=0

            // For HDD Mass Storage Load: (ref MicroProgram listing for ND-110)
            //  Write 0 to Core Address (DEV+1)
            //  Write 0 to Core Address (DEV+1)
            //  Write 0 to Block Address (Dev+3)
            //  Write 2000 to Word Count (Dev+7) (decimal=1024 word or 2048 bytes)
            //  Write 4 (Activate Device)  (Dev+5)
            //  Read Status (Dev+4) - until device finished
            //  Go to address 0 and leave MOPC



            // Masterblock is in the last 32 bytes
            /*
             * Directory entry
             * 0x00-0x0F Directory name (up to 16 characters)
             * 0x10-0x13 Object file pointer (2 words)
             * 0x14-0x17 User file pointer (2 words)
             * 0x18-0x1B Bit file pointer (2 words)
             * 0x1C-0x20 Number of unreserved pages in the directory (2 words)


            From FILSYS-INV:

            Directory entry dump:

            050101 041513 026517 047105 023400 000000 000000 000000 PACK-ONE
            040000 022374    Object file pointer
            040000 022376    User file pointer
            000000 022033    Bit file pointer
            000000 011564    Pages not reserved

            */


            /*
             *  From SINTRAN III Release Information N 
             *  
             *  3.1.1 @CHANGE-DIRECTORY-ENTRY 
             *  It is now possible to access the extended part (first 10 words - addresses 1750-1757 (oct) of the directory entry. 
             *  Use negative displacement to change the extended part: 
             *      -1 Number of pages available, least significant part (word 1757
             *      -2 Number of pages available, most significant part (word 1756) 
             *      -3 System number last entering (word 1755 in master block) 
             *      -4 Flag word (word 1754 in master block) 
             *      -5 Reserved (word 1753 in master block) 
             *      -6 Reserved (word 1752 in master block) 
             *      -7 Reserved (word 1751 in master block) 
             *      -10 Checksum (word 1750 in master block) 
             */
            DirectorySize = 0;

           

            uint mbStart = 2016;

            ImageSize = (uint)((_fs.Length + 2047) / 2048); // 

            // A filesystem needs at least six pages even if empty.
            // (Master block / user file index block / object file index block / user entry file/object file/bitfile)            
            if (ImageSize < 154)
            {
                Logger.Dbg("Corrupt directory. Image size smaller than 8'' Floppy");
                return false;
            }

            NDDiskBlock block = new(_fs);

            //Masterblock is ALWAYS block 0
            if (!block.ReadBlock(0)) return false;

            // Read extended info (not always availabe, only on new filesystem (>=K) and harddrive)
            uint PagesLo = block.ReadWord(mbStart - 2); // 2 bytes 
            uint PagesHi = block.ReadWord(mbStart - 4); // 2 bytes 
            uint ExtPagesAvailable = PagesHi << 16 | PagesLo;  // 4 bytes  75MB = 0x9051, 74MB=0x8E2C

            ExtLastSystemNumber = block.ReadWord(mbStart - 6); // 2 bytes 
            ExtFlagWord = block.ReadWord(mbStart - 8); // 2 bytes 
            ExtReserved1 = block.ReadWord(mbStart - 10); // 2 bytes 
            ExtReserved2 = block.ReadWord(mbStart - 12); // 2 bytes 
            ExtReserved3 = block.ReadWord(mbStart - 14); // 2 bytes 
            ExtCheckSum = block.ReadWord(mbStart - 16); // 2 bytes

            // The kernel's checksum is a plain 16-bit ADDITIVE SUM of the seven words that follow the
            // checksum slot (1751B-1757B). Both the writer WXDIR (37702B) and the enter-directory check
            // CHDSI (37763B) run the same "ADD ,X 0" loop over them (carved S3FS segment; see the
            // NDInsight chapter SINTRAN/OS/28-CPU-NUMBER-AND-TYPE-ON-DISK.md and RetroIO.Storage.Ndfs
            // MasterBlock.ComputeExtChecksum). The XOR-plus-system-number formula that stood here
            // agreed with real packs only when at most one of the other words was non-zero.
            uint calculatedChecksum = ComputeExtChecksum(ExtReserved3, ExtReserved2, ExtReserved1,
                                                         ExtFlagWord, ExtLastSystemNumber, PagesHi, PagesLo);

            ExtValid = (calculatedChecksum == ExtCheckSum);

            if (ImageSize <= 0x280) ExtValid = false; // only if we have Harddrive 
            if (ExtCheckSum == 0) ExtValid = false; // on empty disks all is 0000 and then we need to dected that
            if (PagesHi == 0xf6f6) ExtValid = false; //  
            if (ExtLastSystemNumber == 0xf6f6) ExtValid = false;
            if (ExtLastSystemNumber == 0x4040) ExtValid = false; // 8" floppy

            // TODO: Do some validation of the values

            // Now read normal directory info
            DirectoryName = block.ReadString(mbStart , 16); 

            ObjectFile.Initialize(block.Read2Word(mbStart + 0x10));
            UserFile.Initialize(block.Read2Word(mbStart + 0x14));
            BitFile.Initialize(block.Read2Word(mbStart + 0x18));
            UnreservedPages = block.Read2Word(mbStart + 0x1c);



            // Read the UserFileIndexBlock and all block that this index points to, and initialize collection this.UserFile
            if (!UserFile.InitializeUserFile(_fs)) return false;


            if (ExtValid)
            {
                DirectorySize = ExtPagesAvailable;
            }
            else
            {
                // Calculate total Directory Size (UnreservedPages + all users reserved pages)
                DirectorySize = UnreservedPages;

                foreach (var u in UserFile.userEntries.Values)
                    DirectorySize += u.PagesReserved;

            }
            // Read the ObjectFileIndexBlock and all the "Object Files" blocks that this index points to, and initialize collection this.ObjectFile
            if (!ObjectFile.InitializeObjectFile(_fs)) return false;            


            // Update Usernames in all ObjectFiles (via UserIndex) to a "real" name from UserFile (for ease of use later)
            if (ObjectFile.objectFiles.Count > 0)
            {
                foreach (ObjectEntry fe in ObjectFile.objectFiles.Values)
                {
                    UserEntry ue;

                    fe.UserName = $"[{fe.UserIndexOfReservingUser}]";
                    if (UserFile.userEntries.TryGetValue(fe.UserIndexOfReservingUser, out ue))
                    {
                        fe.UserName = ue.UserName;
                    }
                    else
                    {
                        // Something wrong in the filesystem, file has owner - but owner doesnt exist
                        UserEntry ue_new = new UserEntry();
                        ue_new.UF = 0x81;
                        ue_new.UserIndex = (byte)fe.UserIndexOfReservingUser;
                        ue_new.SetName($"UNKNOWN-{ue_new.UserIndex}");
                        UserFile.userEntries.Add(ue_new.UserIndex, ue_new);

                        fe.UserName = ue_new.UserName;
                    }
                }
            }


            // Read the BitFile
            if (!BitFile.ReadBitFile(_fs, DirectorySize)) return false;

            // Give UserFile and ObjectFile access to BitFile Object
            UserFile.SetBitFile(this.BitFile);
            ObjectFile.SetBitFileRef(this.BitFile);

            // Let the object file store a new root pointer in the master block. It needs this only
            // when growing past a user's first object block forces an Indexed -> SubIndexed
            // conversion, which moves where the object file starts.
            ObjectFile.SaveIndexPointer = UpdateObjectFilePointer;


            return true;
        }

        /// <summary>
        /// Update UnreservedPages and reduce it with the number of pages requested
        /// </summary>
        /// <param name="blocks"></param>
        /// <returns>True if successfull</returns>
        internal bool ReserveNewPages(uint blocks)
        {

            uint mbStart = 2016;

            NDDiskBlock block = new(_fs);

            //Masterblock is ALWAYS block 0
            if (!block.ReadBlock(0)) return false;

            
            UnreservedPages = block.Read2Word(mbStart + 0x1c);
            if (UnreservedPages < blocks) return false;

            UnreservedPages = UnreservedPages - blocks;
            block.Write2Word(mbStart + 0x1c, UnreservedPages);

            if (!block.WriteBlock()) return false;

            return true;
        }

        /// <summary>
        /// Writes a new object-file pointer into the master block on disk.
        /// </summary>
        /// <param name="nativePointer">
        /// The packed <see cref="BlockPointer"/> value (type plus block ID) to store.
        /// </param>
        /// <returns>
        /// True when the master block was updated and written.
        /// </returns>
        /// <remarks>
        /// <para><b>Why this is needed</b></para>
        /// A user's second object block lives at object-file page 512 and up, which a plain
        /// <b>Indexed</b> object file cannot address at all — its single index block holds exactly
        /// 512 page pointers. Growing past a user's first 256 files therefore requires converting
        /// the object file to <b>SubIndexed</b>, and that conversion changes where the whole object
        /// file starts. The new root has to reach the master block, or the next mount reads the old
        /// index block and every file added past the conversion disappears.
        /// <para>
        /// The pointer lives at offset <c>0x10</c> in the master block, which is always block 0.
        /// </para>
        /// </remarks>
        internal bool UpdateObjectFilePointer(uint nativePointer)
        {
            uint mbStart = 2016;

            NDDiskBlock block = new(_fs);

            // Masterblock is ALWAYS block 0
            if (!block.ReadBlock(0)) return false;

            block.Write2Word(mbStart + 0x10, nativePointer);

            if (!block.WriteBlock()) return false;

            return true;
        }

        /// <summary>
        /// Updated UnreservedPages, increase with the number of blocks you free.
        /// </summary>
        /// <param name="blocks"></param>
        /// <returns>True if successfull</returns>
        internal bool UnReservePages(uint blocks)
        {
            uint mbStart = 2016;

            NDDiskBlock block = new(_fs);

            //Masterblock is ALWAYS block 0
            if (!block.ReadBlock(0)) return false;


            UnreservedPages = block.Read2Word(mbStart + 0x1c);
            if (UnreservedPages < blocks) return false;

            UnreservedPages = UnreservedPages + blocks;
            block.Write2Word(mbStart + 0x1c, UnreservedPages);

            if (!block.WriteBlock()) return false;

            return true;
        }


        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {

                    ObjectFile.Dispose();
                    ObjectFile = null;
                    UserFile.Dispose();
                    UserFile = null;
                    BitFile.Dispose();
                    BitFile = null;
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~MasterBlock()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        public void Dispose()
        {
            _fs = null; // release pointer to filesystem

            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
