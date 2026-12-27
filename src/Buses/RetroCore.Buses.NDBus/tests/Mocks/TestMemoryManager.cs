using System;
using System.Diagnostics;

namespace RetroCore.Machines.ND100.Tests.Mocks
{
    /// <summary>
    /// Simple memory manager for testing DMA operations
    /// Provides word-based memory access with read/write tracking
    /// </summary>
    public class TestMemoryManager
    {
        private readonly ushort[] _memory;
        private int _readCount;
        private int _writeCount;

        public int Size => _memory.Length;
        public int ReadCount => _readCount;
        public int WriteCount => _writeCount;

        public TestMemoryManager(int sizeInBytes)
        {
            _memory = new ushort[sizeInBytes / 2]; // Words
        }

        /// <summary>
        /// Read word via DMA callback (used by NDBusHDLC)
        /// Tracks number of reads
        /// </summary>
        public void ReadWord(uint address, out int data)
        {
            if (address >= _memory.Length)
            {
                throw new Exception($"Attempted to read outside of memory bounds: Address= 0x{address:X8}");                
            }

            data = _memory[address];
            _readCount++;
        }

        /// <summary>
        /// Write word via DMA callback (used by NDBusHDLC)
        /// Tracks number of writes
        /// </summary>
        public void WriteWord(uint address, ushort data)
        {
            if (address >= _memory.Length)
            {
                throw new Exception($"Attempted to write outside of memory bounds: Address= 0x{address:X8} Data=0x{data:X4}");
            }

            _memory[address] = data;
            _writeCount++;
        }

        /// <summary>
        /// Direct read without tracking (for test verification)
        /// </summary>
        public ushort ReadDirectWord(uint address)
        {
            if (address >= _memory.Length)
            {
                throw new Exception($"Attempted to read outside of memory bounds: Address= 0x{address:X8}");
            }


            return _memory[address];
        }

        /// <summary>
        /// Direct write without tracking (for test setup)
        /// </summary>
        public void WriteDirectWord(uint address, ushort data)
        {
            if (address >= _memory.Length)
            {
                throw new Exception($"Attempted to write outside of memory bounds: Address= 0x{address:X8} Data=0x{data:X4}");
            }


            _memory[address] = data;
        }


        /// <summary>
        /// Write a byte buffer directly into memory (for test setup)
        /// (Does not track writes)
        /// </summary>
        /// <param name="startAddress"></param>
        /// <param name="data"></param>
        public void WriteDirectByteBuffer(uint startAddress, byte[] data)
        {
            if (startAddress >= _memory.Length)
                return;

            uint writeAddr = startAddress;
            for (int i = 0; i < data.Length; i += 2)
            {
                ushort word = data[i];

                if (i + 1 < data.Length)
                    word = (ushort)((word << 8) | data[i + 1]);
                else
                    word <<= 8;        

                WriteDirectWord(writeAddr++, word);
            }
        }

        /// <summary>
        /// Read a byte buffer direct from memory
        /// </summary>
        /// <param name="startAddress"></param>
        /// <param name="data"></param>
        public void ReadDirectByteBuffer(uint startAddress, byte[] data)
        {
            if (startAddress >= _memory.Length)
                return;

            uint readAddr = startAddress;
            ushort memword = 0;
            for (int i = 0; i < data.Length; i += 2)
            {
                memword = ReadDirectWord(readAddr++);
                data[i] = (byte)(memword & 0xFF);
                data[i+1] = (byte)((memword>>8) & 0xFF);
            }
        }

        /// <summary>
        /// Clear all memory and reset tracking counters
        /// </summary>
        public void Clear()
        {
            Array.Clear(_memory, 0, _memory.Length);
            _readCount = 0;
            _writeCount = 0;
        }
    }
}
