using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.FSElement
{
    public class UserEntry
    {

        /// <summary>
        /// User Entry
        /// Bit 7: Entry Used (U) 
        /// Bit 0: user/object entry flag (1 for user entry)
        /// </summary>
        public byte UF { get; internal set; }
        public byte EnterCount { get; internal set; }

        /// <summary>
        /// Username, Max 16 characters
        /// </summary>
        public string UserName { get; set; }
        public ushort Password { get; set; }
        public uint DateCreated { get; set; }
        public uint LastDateEntered { get; set; }
        public uint PagesReserved { get; set; }
        public uint PagesUsed { get; set; }
        public byte UserIndex { get; set; }
        public byte DirectoryIndex { get; internal set; }
        public ushort DefaultFileAccess { get; internal set; } = 0x4FF; // 0b010011111111;

        /// <summary>
        /// MXOBL - the maximum number of object blocks this user area may have (1-16).
        /// </summary>
        /// <remarks>
        /// <para>
        /// A SINTRAN user area holds <b>256 files per object block</b>: one block by default, and up
        /// to 16 blocks (4096 files) on version K. The operator raises the ceiling with
        /// <c>@GIVE-OBJECT-BLOCKS</c>; <c>@USER-STATISTICS</c> prints the result as
        /// <c>MAXIMUM NUMBER OF FILES</c>, which is exactly this value times 256.
        /// </para>
        /// <para>
        /// Stored in the <b>high nibble of user-entry byte 47, zero-based</b>, so a default user
        /// stores <c>0x00</c> meaning one block. This byte was documented as "not used" here until
        /// 2026-08-01, which is why 256 files looked like a hard limit.
        /// </para>
        /// <para>
        /// VERIFIED against a live SINTRAN III K pack with a control group: user BIGMAN, granted 3
        /// extra blocks and holding 482 files, stores <c>0x31</c> - MXOBL 4 (matching its reported
        /// maximum of 1024) and ACOBL 2 (matching ceil(482/256)); every other user stores
        /// <c>0x00</c>.
        /// </para>
        /// <para>
        /// Doc: <c>NDInsight SINTRAN/XMSG/DOC/NDFS-OBJECT-BLOCKS-DECODED-2026-08-01.md</c> and
        /// <c>norskdata-ndfs/docs/NDFS-OBJECT-BLOCKS-SPEC.md</c>.
        /// </para>
        /// </remarks>
        public int MaxObjectBlocks { get; set; } = 1;

        /// <summary>
        /// ACOBL - the number of object blocks actually allocated to this user so far
        /// (1 to <see cref="MaxObjectBlocks"/>).
        /// </summary>
        /// <remarks>
        /// SINTRAN allocates a further block on demand when the allocated ones fill up, so this can
        /// be lower than <see cref="MaxObjectBlocks"/>. Stored in the <b>low nibble of byte 47,
        /// zero-based</b>. Object block <c>n</c> for user <c>U</c> lives at object-file pages
        /// <c>n*512 + U*8 .. +7</c>, so this value bounds where the user's entries can be found.
        /// </remarks>
        public int AllocatedObjectBlocks { get; set; } = 1;

        /// <summary>
        /// Gets the maximum number of files this user area may hold - <see cref="MaxObjectBlocks"/>
        /// times 256. This is the number SINTRAN reports as <c>MAXIMUM NUMBER OF FILES</c>.
        /// </summary>
        public int MaxFiles => MaxObjectBlocks * FilesPerObjectBlock;

        /// <summary>
        /// Files held by one object block — 256, being 8 object-file pages of 32 entries each.
        /// </summary>
        public const int FilesPerObjectBlock = 256;

        /// <summary>
        /// The SINTRAN version-K ceiling on object blocks per user — 16, i.e. 4096 files.
        /// </summary>
        /// <remarks>
        /// Byte 47 stores the count in a zero-based nibble, so 16 is simply the largest value
        /// the field can express. Both nibbles are clamped to 1..16 on write.
        /// </remarks>
        public const int MaxObjectBlocksLimit = 16;


        public UserFriend[] userFriends;

        public UserEntry()
        {
            // Initialize user friends structure
            userFriends = new UserFriend[8]; // Each user may have up to 8 friends
            for (int i = 0; i < 8; i++)
                userFriends[i] = new UserFriend();

        }

        internal void SetName(string username)
        {
            UserName = username.ToUpper().Trim();             
        }
    }
}
