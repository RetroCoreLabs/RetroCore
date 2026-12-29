//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The memory the ND-100 and the ND-500 share.
    public partial class NDBusND500IF
    {
        #region Shared Memory Initialization

        /// <summary>
        /// Initialize shared memory RAM accessible by both ND-100 and ND-500
        /// </summary>
        /// <param name="startAddress">Physical start address in ND-100 address space</param>
        /// <param name="size">Size in bytes</param>
        /// <summary>
        /// The ND-100 context to stamp on a traced shared-memory access: the currently executing
        /// program counter in the low half, the interrupt level in the high half.
        /// </summary>
        /// <remarks>
        /// The PIL matters as much as the PC here. SINTRAN runs its drivers and its swapper on
        /// DIFFERENT interrupt levels, so the level alone separates "the program did this" from
        /// "a driver did this" even when the PC lands in shared code.
        ///
        /// Both values are plain statics updated by the ND-100 instruction loop. A read from
        /// another thread can therefore be torn or one instruction stale - acceptable for a
        /// diagnostic that answers "which routine is doing this", and NOT to be relied on for
        /// exact instruction attribution.
        /// </remarks>
        private static uint Nd100ExecutingPc()
        {
            // AN ND-500 PORT B ACCESS GETS NO PC AT ALL. It reaches the same RAM, so the trace
            // would otherwise stamp it with whatever the ND-100 happened to be executing -
            // which is the parked wait loop while the ND-500 runs, and is not evidence about
            // anything. Recording 0 makes the dump print no pc, so a MISSING pc reads as "this
            // did not come from the ND-100" rather than as a real instruction address.
            if (RetroCore.CPU.ND500.CpuND500.Nd500PortBDepth > 0) return 0u;

            return (uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPC
                 | ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL << 16);
        }

        /// <summary>
        /// Register snapshot for the MPM trace: X/B and A/L of the ND-100 at the access.
        /// </summary>
        /// <remarks>
        /// Same Port-B rule as <see cref="Nd100ExecutingPc"/> - an ND-500 Port B access is not
        /// the ND-100 executing anything, so stamping it with the parked wait loop's registers
        /// would be inventing evidence. Zeros there, and the dump prints no registers.
        /// The registers themselves only move while
        /// <c>CpuND100.DiagCaptureRegs</c> is set, so this reports whatever the gate allowed.
        /// </remarks>
        private static void Nd100TraceRegs(out uint xb, out uint al)
        {
            if (RetroCore.CPU.ND500.CpuND500.Nd500PortBDepth > 0)
            {
                xb = 0;
                al = 0;
                return;
            }

            xb = (uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentX
               | ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentB << 16);
            al = (uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentA
               | ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentL << 16);
        }

        /// <summary>
        /// Non-zero while an ND-100-side HELPER is writing shared memory directly (the
        /// WriteSharedMemory* / LoadSharedMemory family, used by the servicer's block copies).
        /// </summary>
        /// <remarks>
        /// These bypass BOTH the CPU store path and DMAWrite - they poke the device RAM object
        /// straight - so without this marker their writes land in the trace as `unattributed`
        /// and look like something mysterious. MEASURED 2026-09-23: with CPU, Port B and DMA all
        /// identified, 3120 of 6970 writes were still unattributed.
        /// </remarks>
        public static int SharedMemHelperDepth;

        /// <summary>
        /// Non-zero while the SERVICER / mailbox engine is writing shared memory on the ND-500
        /// side (the WriteNd100Word answer and block-copy path).
        /// </summary>
        public static int ServicerWriteDepth;

        /// <summary>
        /// WHO is performing the current MPM access, where it can be PROVEN.
        /// </summary>
        /// <remarks>
        /// Only paths that mark themselves are named; nothing is inferred. Anything else stays
        /// <c>WriterUnattributed</c> - deliberately, because "not the things I can detect" is not
        /// a proof of who did it. Reporting an unproven write as a CPU store is the exact mistake
        /// this exists to prevent (2026-09-23: 1064 writes attributed to a five-word ND-100 wait
        /// loop that contains no memory reference at all).
        /// </remarks>
        private static byte Nd100WriterId()
        {
            if (RetroCore.CPU.ND500.CpuND500.Nd500PortBDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterNd500PortB;
            if (NDBusDeviceBase.DeviceDmaDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterDeviceDma;
            if (RetroCore.CPU.ND500.CpuND500.Nd500CpuStoreDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterNd500Cpu;
            if (ServicerWriteDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterServicer;
            if (SharedMemHelperDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterSharedMemHelper;
            if (RetroCore.CPU.ND100.CpuND100.Nd100CpuStoreDepth > 0)
                return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterNd100Cpu;
            return RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterUnattributed;
        }

        private void InitializeSharedMemory(uint startAddress, uint size)
        {
            // TracingRam (not plain RAM) so the MPM5 access ring buffer can observe
            // every ND-100/ND-500 access through this one backing store.
            _deviceRam = new TracingRam(startAddress, size, $"ND500_SharedRAM_{MemoryName}", _mpmTrace);
            // STAMP EVERY TRACED ACCESS WITH THE ND-100 CONTEXT. A managed thread id can show
            // that two different writers touched a page frame, but it cannot name either of
            // them, and guessing has already been wrong once here. CpuND100.DiagCurrentPC is
            // updated every instruction and is read the same way by the SCSI controller and the
            // octobus station, so this is the established route rather than a new mechanism.
            ((TracingRam)_deviceRam).Nd100ExecutingPcSource = Nd100ExecutingPc;
            // ...and the register snapshot, on the TRACE rather than the RAM so direct
            // Record calls are stamped too. Costs nothing until CpuND100.DiagCaptureRegs is set.
            _mpmTrace.Nd100RegsSource = Nd100TraceRegs;
            _mpmTrace.WriterSource = Nd100WriterId;
            _mpmTrace.Nd500ExecutingPSource = () => RetroCore.CPU.ND500.CpuND500.Nd500StoreP;
            _mpmTrace.Nd500MnemonicSource = () => RetroCore.CPU.ND500.CpuND500.Nd500StoreMnemonic;
            _mpmTrace.Nd500BitSource = (out byte bn, out byte bv, out byte br) =>
            {
                bn = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitNo;
                bv = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitValue;
                br = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitReg;
            };
            _mpmTrace.Nd500RegsSource = (out uint a, out uint b, out uint c, out uint d) =>
            {
                a = RetroCore.CPU.ND500.CpuND500.Nd500StoreI1;
                b = RetroCore.CPU.ND500.CpuND500.Nd500StoreI2;
                c = RetroCore.CPU.ND500.CpuND500.Nd500StoreI3;
                d = RetroCore.CPU.ND500.CpuND500.Nd500StoreI4;
            };
            _deviceRam.MemoryType = 0x04; // KMPM5 - MPM5 memory (ND-500 interface)

            // Expose to ND-100 memory system via base class property
            base.DeviceRAM = _deviceRam;

#if DEBUG_DETAIL
            Log($"Shared memory initialized: Start=0x{startAddress:X8}, Size={size / 1024}KB");
#endif
        }

        /// <summary>
        /// Reconfigure shared memory at runtime (e.g., based on thumbwheel settings discovered later)
        /// </summary>
        /// <param name="startAddress">New physical start address</param>
        /// <param name="size">New size in bytes</param>
        public void ReconfigureSharedMemory(uint startAddress, uint size)
        {
            SharedMemoryStart = startAddress;
            SharedMemorySize = size;

            // Recreate the RAM object (TracingRam so the access ring buffer survives
            // a reconfigure and keeps observing the new backing store).
            _deviceRam = new TracingRam(startAddress, size, $"ND500_SharedRAM_{MemoryName}", _mpmTrace);
            // STAMP EVERY TRACED ACCESS WITH THE ND-100 CONTEXT. A managed thread id can show
            // that two different writers touched a page frame, but it cannot name either of
            // them, and guessing has already been wrong once here. CpuND100.DiagCurrentPC is
            // updated every instruction and is read the same way by the SCSI controller and the
            // octobus station, so this is the established route rather than a new mechanism.
            ((TracingRam)_deviceRam).Nd100ExecutingPcSource = Nd100ExecutingPc;
            // ...and the register snapshot, on the TRACE rather than the RAM so direct
            // Record calls are stamped too. Costs nothing until CpuND100.DiagCaptureRegs is set.
            _mpmTrace.Nd100RegsSource = Nd100TraceRegs;
            _mpmTrace.WriterSource = Nd100WriterId;
            _mpmTrace.Nd500ExecutingPSource = () => RetroCore.CPU.ND500.CpuND500.Nd500StoreP;
            _mpmTrace.Nd500MnemonicSource = () => RetroCore.CPU.ND500.CpuND500.Nd500StoreMnemonic;
            _mpmTrace.Nd500BitSource = (out byte bn, out byte bv, out byte br) =>
            {
                bn = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitNo;
                bv = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitValue;
                br = RetroCore.CPU.ND500.CpuND500.Nd500StoreBitReg;
            };
            _mpmTrace.Nd500RegsSource = (out uint a, out uint b, out uint c, out uint d) =>
            {
                a = RetroCore.CPU.ND500.CpuND500.Nd500StoreI1;
                b = RetroCore.CPU.ND500.CpuND500.Nd500StoreI2;
                c = RetroCore.CPU.ND500.CpuND500.Nd500StoreI3;
                d = RetroCore.CPU.ND500.CpuND500.Nd500StoreI4;
            };
            _deviceRam.MemoryType = 0x04; // KMPM5 - MPM5 memory (ND-500 interface)
            base.DeviceRAM = _deviceRam;

            // Re-hand the NEW RAM to an attached ND-500 CPU - without this, Port B
            // keeps pointing at the OLD RAM object and the two sides stop seeing each
            // other's writes after a reconfiguration.
            if (nd500Cpu != null)
            {
                nd500Cpu.SetMpmMemory(_deviceRam, SharedMemorySize);
            }

#if DEBUG_DETAIL
            Log($"Shared memory reconfigured: Start=0x{startAddress:X8}, Size={size / 1024}KB");
#endif
        }

        /// <summary>
        /// Read byte from shared memory (zero-based offset).
        /// Uses physical address access to avoid ReadZ masking issues with large memory.
        /// </summary>
        /// <param name="offset">Offset from start of shared memory</param>
        /// <returns>Byte value at offset</returns>
        public byte ReadSharedMemoryByte(uint offset)
        {
            if (_deviceRam == null || offset >= SharedMemorySize)
                return 0xFF;

            return _deviceRam.Read(SharedMemoryStart + offset);
        }

        /// <summary>
        /// Write byte to shared memory (zero-based offset).
        /// Uses physical address access to avoid WriteZ masking issues with large memory.
        /// </summary>
        /// <param name="offset">Offset from start of shared memory</param>
        /// <param name="value">Value to write</param>
        public void WriteSharedMemoryByte(uint offset, byte value)
        {
            if (_deviceRam == null || offset >= SharedMemorySize)
                return;

            // Marked so the MPM trace can name this writer - see SharedMemHelperDepth.
            SharedMemHelperDepth++;
            try { _deviceRam.Write(SharedMemoryStart + offset, value); }
            finally { SharedMemHelperDepth--; }
        }

        /// <summary>
        /// Read 16-bit word from shared memory (big-endian, ND-100 native format).
        /// This is the NATURAL access method for ND-100 which always reads/writes 16-bit words.
        /// ND-100 has no byte addressing - every memory access is 16 bits.
        ///
        /// NOTE: The offset parameter is a BYTE offset for C# array access.
        /// To convert ND-100 word address to byte offset: byteOffset = wordAddress * 2
        /// </summary>
        /// <param name="offset">Byte offset from start of shared memory (must be even for word alignment)</param>
        /// <returns>16-bit word value</returns>
        public ushort ReadSharedMemoryWord(uint offset)
        {
            if (_deviceRam == null || offset + 1 >= SharedMemorySize)
                return 0xFFFF;

            // Big-endian: high byte at lower address
            byte hi = _deviceRam.Read(SharedMemoryStart + offset);
            byte lo = _deviceRam.Read(SharedMemoryStart + offset + 1);
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>
        /// Write 16-bit word to shared memory (big-endian, ND-100 native format).
        /// This is the NATURAL access method for ND-100 which always reads/writes 16-bit words.
        /// ND-100 has no byte addressing - every memory access is 16 bits.
        ///
        /// NOTE: The offset parameter is a BYTE offset for C# array access.
        /// To convert ND-100 word address to byte offset: byteOffset = wordAddress * 2
        /// </summary>
        /// <param name="offset">Byte offset from start of shared memory (must be even for word alignment)</param>
        /// <param name="value">16-bit word to write</param>
        public void WriteSharedMemoryWord(uint offset, ushort value)
        {
            if (_deviceRam == null || offset + 1 >= SharedMemorySize)
                return;

            // Big-endian: high byte at lower address
            SharedMemHelperDepth++;
            try
            {
                _deviceRam.Write(SharedMemoryStart + offset, (byte)(value >> 8));
                _deviceRam.Write(SharedMemoryStart + offset + 1, (byte)(value & 0xFF));
            }
            finally { SharedMemHelperDepth--; }
        }

        /// <summary>
        /// Read 32-bit value from shared memory (big-endian, ND-500 format)
        /// </summary>
        /// <param name="offset">Offset from start of shared memory (must be word-aligned)</param>
        /// <returns>32-bit value</returns>
        public uint ReadSharedMemoryDWord(uint offset)
        {
            if (_deviceRam == null || offset + 3 >= SharedMemorySize)
                return 0xFFFFFFFF;

            // Big-endian: MSB at lowest address
            byte b0 = _deviceRam.Read(SharedMemoryStart + offset);
            byte b1 = _deviceRam.Read(SharedMemoryStart + offset + 1);
            byte b2 = _deviceRam.Read(SharedMemoryStart + offset + 2);
            byte b3 = _deviceRam.Read(SharedMemoryStart + offset + 3);
            return (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);
        }

        /// <summary>
        /// Write 32-bit value to shared memory (big-endian, ND-500 format)
        /// </summary>
        /// <param name="offset">Offset from start of shared memory (must be word-aligned)</param>
        /// <param name="value">32-bit value to write</param>
        public void WriteSharedMemoryDWord(uint offset, uint value)
        {
            if (_deviceRam == null || offset + 3 >= SharedMemorySize)
                return;

            // Big-endian: MSB at lowest address
            SharedMemHelperDepth++;
            try
            {
                _deviceRam.Write(SharedMemoryStart + offset, (byte)(value >> 24));
                _deviceRam.Write(SharedMemoryStart + offset + 1, (byte)((value >> 16) & 0xFF));
                _deviceRam.Write(SharedMemoryStart + offset + 2, (byte)((value >> 8) & 0xFF));
                _deviceRam.Write(SharedMemoryStart + offset + 3, (byte)(value & 0xFF));
            }
            finally { SharedMemHelperDepth--; }
        }

        /// <summary>
        /// Load byte array into shared memory.
        /// Uses WriteSharedMemoryByte for consistent physical address access.
        /// </summary>
        /// <param name="offset">Start offset in shared memory</param>
        /// <param name="data">Byte array to load</param>
        /// <returns>True if all data was loaded</returns>
        public bool LoadSharedMemory(uint offset, byte[] data)
        {
            if (_deviceRam == null)
                return false;

            if (offset + data.Length > SharedMemorySize)
                return false;

            SharedMemHelperDepth++;
            try
            {
                for (int i = 0; i < data.Length; i++)
                {
                    _deviceRam.Write(SharedMemoryStart + offset + (uint)i, data[i]);
                }
            }
            finally { SharedMemHelperDepth--; }
            return true;
        }

        /// <summary>
        /// Clear shared memory to specified value
        /// </summary>
        /// <param name="value">Value to fill memory with (default 0)</param>
        public void ClearSharedMemory(byte value = 0)
        {
            if (_deviceRam == null)
                return;

            _deviceRam.ClearMemory(value);
        }

        #endregion
    }
}
