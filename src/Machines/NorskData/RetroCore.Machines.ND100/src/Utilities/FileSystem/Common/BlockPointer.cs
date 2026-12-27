using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.Machines.ND100.Utilities.FileSystem.Common
{
    public class BlockPointer
    {
        private uint blockPointer;
        public enum PointerType
        {
            Contiguous,   // b00
            Indexed,      // b01 <= Index bit set
            SubIndexed,   // b10 <= SubIndex bit set
            Reserved      // b11 <= Index AND SubIndex bit set <= INVALID/RESERVED
        }

        public BlockPointer(uint blockPointer)
        {
            InitializePointer(blockPointer);
        }

        public BlockPointer(uint blockPointer, PointerType type)
        {

            Type = type;
            BlockID = (uint)(blockPointer & 0x3fffffff);
        }

      
        /// <summary>
        /// Return 4 byte/2 word native ND represntation of pointer
        /// </summary>
        public uint Native { get
            {
                return ((uint)(Type) << 30) | (BlockID & 0x3fffffff);
            }
        }

        internal void InitializePointer(uint blockPointer)
        {

            Type = (PointerType)(blockPointer >> 30);
            BlockID = (uint)(blockPointer & 0x3fffffff);
        }

        public PointerType Type { get; internal set; }
        public uint BlockID { get; internal set; }

        public override string ToString()
        {
            return $"{BlockID} ({Type})";
        }

    }
}
