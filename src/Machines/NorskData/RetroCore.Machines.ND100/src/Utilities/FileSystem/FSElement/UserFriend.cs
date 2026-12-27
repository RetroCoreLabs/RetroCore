using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.FSElement
{

    public class UserFriend
    {

        // Bit format
        // 15 - Entry used
        // 
        // 12 - Directory Access
        // 11 - Common Access
        // 10 - Append Access
        // 9 - Write access
        // 8 - Read acces
        // 7-0 - Friend Index (User index)

        public ushort Bits { get; internal set; }

        public bool EntryUsed
        {
            get
            {
                return ((Bits & 1 << 15) != 0);
            }
        }


        public bool DirectoryAccess {
            get
            {
                return ((Bits & 1 << 12) != 0);
            }
        }
        public bool CommonAccess
        {
            get
            {
                return ((Bits & 1 << 11) != 0);
            }
        }

        public bool AppendAccess
        {
            get
            {
                return ((Bits & 1 << 10) != 0);
            }
        }
        public bool WriteAccess
        {
            get
            {
                return ((Bits & 1 << 9) != 0);
            }
        }
        public bool ReadAccess
        {
            get
            {
                return ((Bits & 1 << 8) != 0);
            }
        }


        public ushort UserIndex
        {
            get
            {
                return (ushort)(Bits & 0xFF);
            }
        }

        public void Initialize(ushort bits)
        {
            Bits = bits;
        }
    }

}
