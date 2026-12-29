//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

using RetroCore.CPU.ND500; namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Simulated ND-500 CPU for testing ND-100/ND-500 interface
    ///
    /// IMPORTANT ARCHITECTURE NOTE:
    /// The addresses 0x30000000 and 0x38000000 are ND-500 VIRTUAL addresses.
    /// In real hardware, these are translated by the ND-500 MMU to physical addresses.
    /// The ND-100 (with 24-bit addressing) accesses the PHYSICAL RAM via DMA.
    ///
    /// In the emulator:
    /// - ND-500 uses virtual addresses (0x30000000, 0x38000000)
    /// - Shared memory simulates the physical RAM
    /// - ND-100 would access via physical addresses (provided by ND-500 via dton())
    ///
    /// This allows both CPUs to access same physical memory without requiring
    /// ND-100 to have 30-bit addressing capability.
    /// </summary>
    public class SimulatedND500 : IND500Cpu
    {
        /// <summary>
        /// PSTP as written by the microprogram-start path. The simulated CPU does no address
        /// translation, so it only stores and returns the value - but it must not silently drop
        /// it, or a read-back would lie about what was set.
        /// </summary>
        private uint _pstp;

        private Registers registers;
        private NDSharedMemory sharedMemory;
        private Mailbox terminalInputMailbox;
        private Mailbox terminalOutputMailbox;

        // Local memory (not shared) - simulates ND-500 private memory
        private byte[] localMemory;
        private const int LOCAL_MEMORY_SIZE = 16 * 1024 * 1024; // 16MB local memory

        /// <summary>
        /// MPM (Multiport Memory) RAM object for Port B access.
        /// Same physical memory as NDBusND500IF.DeviceRAM (Port A).
        /// ND-500 accesses MPM when bit 31 is set in DATA memory address.
        /// </summary>
        private RAM _mpmMemory;

        /// <summary>
        /// Size of MPM in bytes (default 8MB).
        /// Valid offsets for Port B are 0 to (_mpmSize - 1).
        /// </summary>
        private uint _mpmSize;

        /// <summary>
        /// Physical start address of MPM in ND-100 address space.
        /// Used to calculate actual RAM offset for Port B accesses.
        /// Typically 0x00420000 for standard ND-500 interface configuration.
        /// </summary>
        private uint _mpmStartAddress;

        /// <summary>
        /// Event raised when ND-500 writes to its TAG register.
        /// NDBusND500IF subscribes to this to trigger Level 12 interrupt on ND-100.
        /// </summary>
        public event Action<ushort> TagWritten;

        /// <summary>
        /// Get CPU registers (compatible with NDBusND500IF)
        /// </summary>
        public RegistersBase CpuRegisters => registers;

        /// <summary>
        /// Read CPU register by enum
        /// </summary>
        public uint ReadRegister(IND500Cpu.ND500Register register)
        {
            if (registers == null)
                return 0;

            switch (register)
            {
                case IND500Cpu.ND500Register.PC:
                case IND500Cpu.ND500Register.P:
                    return registers.PC;
                case IND500Cpu.ND500Register.ST1:
                    return registers.ST?.ST1 ?? 0;
                case IND500Cpu.ND500Register.ST2:
                    return registers.ST?.ST2 ?? 0;
                case IND500Cpu.ND500Register.I1: return registers.I1;
                case IND500Cpu.ND500Register.I2: return registers.I2;
                case IND500Cpu.ND500Register.I3: return registers.I3;
                case IND500Cpu.ND500Register.I4: return registers.I4;
                case IND500Cpu.ND500Register.A1: return registers.A1;
                case IND500Cpu.ND500Register.A2: return registers.A2;
                case IND500Cpu.ND500Register.A3: return registers.A3;
                case IND500Cpu.ND500Register.A4: return registers.A4;
                case IND500Cpu.ND500Register.E1: return registers.E1;
                case IND500Cpu.ND500Register.E2: return registers.E2;
                case IND500Cpu.ND500Register.E3: return registers.E3;
                case IND500Cpu.ND500Register.E4: return registers.E4;
                case IND500Cpu.ND500Register.L: return registers.L;
                case IND500Cpu.ND500Register.B: return registers.B;
                case IND500Cpu.ND500Register.R: return registers.R;
                case IND500Cpu.ND500Register.TOS: return registers.TOS;
                case IND500Cpu.ND500Register.LL: return registers.LL;
                case IND500Cpu.ND500Register.HL: return registers.HL;
                case IND500Cpu.ND500Register.THA: return registers.THA;
                case IND500Cpu.ND500Register.CED: return registers.CED;
                case IND500Cpu.ND500Register.CAD: return registers.CAD;
                case IND500Cpu.ND500Register.PS: return registers.PS;
                case IND500Cpu.ND500Register.DITBASE: return registers.DITBASE;
                case IND500Cpu.ND500Register.PSTP: return _pstp;
                case IND500Cpu.ND500Register.OTE1: return registers.OTE1;
                case IND500Cpu.ND500Register.OTE2: return registers.OTE2;
                case IND500Cpu.ND500Register.CTE1: return registers.CTE1;
                case IND500Cpu.ND500Register.CTE2: return registers.CTE2;
                case IND500Cpu.ND500Register.MTE1: return registers.MTE1;
                case IND500Cpu.ND500Register.MTE2: return registers.MTE2;
                case IND500Cpu.ND500Register.TEMM1: return registers.TEMM1;
                case IND500Cpu.ND500Register.TEMM2: return registers.TEMM2;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Write CPU register by enum
        /// </summary>
        public void WriteRegister(IND500Cpu.ND500Register register, uint value)
        {
            if (registers == null)
                return;

            switch (register)
            {
                case IND500Cpu.ND500Register.PC:
                case IND500Cpu.ND500Register.P:
                    registers.PC = value;
                    break;
                case IND500Cpu.ND500Register.ST1:
                    if (registers.ST != null)
                        registers.ST.ST1 = value;
                    break;
                case IND500Cpu.ND500Register.ST2:
                    if (registers.ST != null)
                        registers.ST.ST2 = value;
                    break;
                case IND500Cpu.ND500Register.I1: registers.I1 = value; break;
                case IND500Cpu.ND500Register.I2: registers.I2 = value; break;
                case IND500Cpu.ND500Register.I3: registers.I3 = value; break;
                case IND500Cpu.ND500Register.I4: registers.I4 = value; break;
                case IND500Cpu.ND500Register.A1: registers.A1 = value; break;
                case IND500Cpu.ND500Register.A2: registers.A2 = value; break;
                case IND500Cpu.ND500Register.A3: registers.A3 = value; break;
                case IND500Cpu.ND500Register.A4: registers.A4 = value; break;
                case IND500Cpu.ND500Register.E1: registers.E1 = value; break;
                case IND500Cpu.ND500Register.E2: registers.E2 = value; break;
                case IND500Cpu.ND500Register.E3: registers.E3 = value; break;
                case IND500Cpu.ND500Register.E4: registers.E4 = value; break;
                case IND500Cpu.ND500Register.L: registers.L = value; break;
                case IND500Cpu.ND500Register.B: registers.B = value; break;
                case IND500Cpu.ND500Register.R: registers.R = value; break;
                case IND500Cpu.ND500Register.TOS: registers.TOS = value; break;
                case IND500Cpu.ND500Register.LL: registers.LL = value; break;
                case IND500Cpu.ND500Register.HL: registers.HL = value; break;
                case IND500Cpu.ND500Register.THA: registers.THA = value; break;
                case IND500Cpu.ND500Register.CED: registers.CED = value; break;
                case IND500Cpu.ND500Register.CAD: registers.CAD = value; break;
                case IND500Cpu.ND500Register.PS: registers.PS = value; break;
                case IND500Cpu.ND500Register.DITBASE: registers.DITBASE = value; break;
                case IND500Cpu.ND500Register.PSTP: _pstp = value; break;
                case IND500Cpu.ND500Register.OTE1: registers.OTE1 = value; break;
                case IND500Cpu.ND500Register.OTE2: registers.OTE2 = value; break;
                case IND500Cpu.ND500Register.CTE1: registers.CTE1 = value; break;
                case IND500Cpu.ND500Register.CTE2: registers.CTE2 = value; break;
                case IND500Cpu.ND500Register.MTE1: registers.MTE1 = value; break;
                case IND500Cpu.ND500Register.MTE2: registers.MTE2 = value; break;
                case IND500Cpu.ND500Register.TEMM1: registers.TEMM1 = value; break;
                case IND500Cpu.ND500Register.TEMM2: registers.TEMM2 = value; break;
            }
        }

        /// <summary>
        /// Write to the TAG register (ND-500 → ND-100 communication).
        /// This triggers the TagWritten event which NDBusND500IF handles.
        /// Used by ND-500 microcode to request monitor calls, signal page faults, etc.
        /// </summary>
        /// <param name="tagValue">TAG value: bits 0-4 = code, bits 8-11 = process number</param>
        public void WriteTag(ushort tagValue)
        {
#if DEBUG_DETAIL
            byte code = (byte)(tagValue & 0x1F);
            byte processNum = (byte)((tagValue >> 8) & 0x0F);
            Logger.Log($"[SimulatedND500] WriteTag: code={code}, process={processNum}, raw=0x{tagValue:X4}", Logger.LogLevel.Device);
#endif

            // Raise event for NDBusND500IF to handle
            TagWritten?.Invoke(tagValue);
        }

        #region MPM (Multiport Memory) Port B Access
        // ═══════════════════════════════════════════════════════
        // MPM (MULTIPORT MEMORY) PORT B ACCESS
        // ═══════════════════════════════════════════════════════
        //
        // The MPM (Multiport Memory) is shared RAM accessible by both ND-100 and ND-500.
        // It has two ports:
        //   - Port A: ND-100 access at physical addresses starting at 0x00420000
        //   - Port B: ND-500 access when bit 31 is set in DATA memory address
        //
        // ND-500 Address Bit 31 Convention:
        //   - When bit 31 is SET (0x80000000+): Access MPM via Port B
        //   - When bit 31 is CLEAR: Access normal ND-500 memory (local or shared)
        //   - MPM offset = address & 0x7FFFFFFF (clears bit 31)
        //
        // Example:
        //   ND-500 address 0x80000100 → MPM offset 0x00000100
        //   ND-500 address 0x80020000 → MPM offset 0x00020000
        //
        // This allows both CPUs to share data without ND-100 needing 32-bit addressing.
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Configure the MPM (Multiport Memory) for Port B access from ND-500.
        /// Called by NDBusND500IF.AttachCpu() when connecting the ND-500 to the interface.
        ///
        /// The MPM is dual-ported shared memory:
        /// - Port A: ND-100 accesses at physical addresses 0x00420000-0x0043FFFF
        /// - Port B: ND-500 accesses when bit 31 is set in DATA memory addresses
        ///
        /// After this call, any ND-500 DATA memory access with bit 31 set (0x80000000+)
        /// will be routed to the MPM at offset = address &amp; 0x7FFFFFFF.
        /// </summary>
        /// <param name="mpmMemory">The MPM RAM object (same as NDBusND500IF.DeviceRAM)</param>
        /// <param name="mpmSize">Size of MPM in bytes (default 8MB)</param>
        public void SetMpmMemory(RAM mpmMemory, uint mpmSize)
        {
            _mpmMemory = mpmMemory;
            _mpmSize = mpmSize;
            _mpmStartAddress = mpmMemory?.StartAddress ?? 0;

#if DEBUG_DETAIL
            Logger.Log($"[SimulatedND500] MPM Port B configured: Start=0x{_mpmStartAddress:X8}, Size={mpmSize / 1024}KB", Logger.LogLevel.Device);
#endif
        }

        /// <summary>
        /// Read a single byte from MPM via Port B (ND-500 side).
        ///
        /// The caller should first check if the address has bit 31 set using IND500Cpu.IsMpmAddress().
        /// The offset parameter should be the address with bit 31 cleared using IND500Cpu.GetMpmOffset().
        /// </summary>
        /// <param name="offset">Byte offset into MPM (0 to mpmSize-1)</param>
        /// <returns>Byte value at offset, or 0xFF if MPM not configured or offset out of range</returns>
        public byte ReadMpmByte(uint offset)
        {
            if (_mpmMemory == null || offset >= _mpmSize)
            {
#if DEBUG_MPM_ACCESS
				Logger.Log($"[MPM-PortB] ReadByte FAIL: offset=0x{offset:X8}, mpm={(_mpmMemory != null ? "configured" : "null")}, size=0x{_mpmSize:X8}", Logger.LogLevel.Warning);
#endif
                return 0xFF;
            }

            byte value = _mpmMemory.Read(_mpmStartAddress + offset);
#if DEBUG_MPM_ACCESS
			Logger.Log($"[MPM-PortB] ReadByte: offset=0x{offset:X8} -> 0x{value:X2}", Logger.LogLevel.Device);
#endif
            return value;
        }

        /// <summary>
        /// Write a single byte to MPM via Port B (ND-500 side).
        ///
        /// The caller should first check if the address has bit 31 set using IND500Cpu.IsMpmAddress().
        /// The offset parameter should be the address with bit 31 cleared using IND500Cpu.GetMpmOffset().
        /// </summary>
        /// <param name="offset">Byte offset into MPM (0 to mpmSize-1)</param>
        /// <param name="value">Byte value to write</param>
        public void WriteMpmByte(uint offset, byte value)
        {
            if (_mpmMemory == null || offset >= _mpmSize)
            {
#if DEBUG_MPM_ACCESS
				Logger.Log($"[MPM-PortB] WriteByte FAIL: offset=0x{offset:X8}, value=0x{value:X2}, mpm={(_mpmMemory != null ? "configured" : "null")}, size=0x{_mpmSize:X8}", Logger.LogLevel.Warning);
#endif
                return;
            }

#if DEBUG_MPM_ACCESS
			Logger.Log($"[MPM-PortB] WriteByte: offset=0x{offset:X8} <- 0x{value:X2}", Logger.LogLevel.Device);
#endif
            _mpmMemory.Write(_mpmStartAddress + offset, value);
        }

        /// <summary>
        /// Read a 32-bit word from MPM via Port B (ND-500 side, big-endian byte order).
        ///
        /// ND-500 is big-endian: the most significant byte is at the lowest address.
        /// For example, reading 0x12345678 from offset 0:
        ///   - Offset 0: 0x12 (MSB)
        ///   - Offset 1: 0x34
        ///   - Offset 2: 0x56
        ///   - Offset 3: 0x78 (LSB)
        ///
        /// This matches the byte order used by ND-100 when writing via Port A.
        /// </summary>
        /// <param name="offset">Byte offset into MPM (0 to mpmSize-4), should be 4-byte aligned</param>
        /// <returns>32-bit value in big-endian byte order, or 0xFFFFFFFF if MPM not configured or offset out of range</returns>
        public uint ReadMpmWord32(uint offset)
        {
            if (_mpmMemory == null || offset + 3 >= _mpmSize)
            {
#if DEBUG_MPM_ACCESS
				Logger.Log($"[MPM-PortB] ReadWord32 FAIL: offset=0x{offset:X8}, mpm={(_mpmMemory != null ? "configured" : "null")}, size=0x{_mpmSize:X8}", Logger.LogLevel.Warning);
#endif
                return 0xFFFFFFFF;
            }

            // Big-endian: MSB at lowest address
            byte b0 = _mpmMemory.Read(_mpmStartAddress + offset);
            byte b1 = _mpmMemory.Read(_mpmStartAddress + offset + 1);
            byte b2 = _mpmMemory.Read(_mpmStartAddress + offset + 2);
            byte b3 = _mpmMemory.Read(_mpmStartAddress + offset + 3);
            uint value = (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);
#if DEBUG_MPM_ACCESS
			Logger.Log($"[MPM-PortB] ReadWord32: offset=0x{offset:X8} -> 0x{value:X8} (bytes: {b0:X2} {b1:X2} {b2:X2} {b3:X2})", Logger.LogLevel.Device);
#endif
            return value;
        }

        /// <summary>
        /// Write a 32-bit word to MPM via Port B (ND-500 side, big-endian byte order).
        ///
        /// ND-500 is big-endian: the most significant byte is stored at the lowest address.
        /// For example, writing 0x12345678 to offset 0:
        ///   - Offset 0: 0x12 (MSB)
        ///   - Offset 1: 0x34
        ///   - Offset 2: 0x56
        ///   - Offset 3: 0x78 (LSB)
        ///
        /// Data written by ND-500 via Port B can be read by ND-100 via Port A
        /// without byte-swapping (both systems use big-endian for multi-byte values).
        /// </summary>
        /// <param name="offset">Byte offset into MPM (0 to mpmSize-4), should be 4-byte aligned</param>
        /// <param name="value">32-bit value to write</param>
        public void WriteMpmWord32(uint offset, uint value)
        {
            if (_mpmMemory == null || offset + 3 >= _mpmSize)
            {
#if DEBUG_MPM_ACCESS
				Logger.Log($"[MPM-PortB] WriteWord32 FAIL: offset=0x{offset:X8}, value=0x{value:X8}, mpm={(_mpmMemory != null ? "configured" : "null")}, size=0x{_mpmSize:X8}", Logger.LogLevel.Warning);
#endif
                return;
            }

#if DEBUG_MPM_ACCESS
			byte b0 = (byte)((value >> 24) & 0xFF);
			byte b1 = (byte)((value >> 16) & 0xFF);
			byte b2 = (byte)((value >> 8) & 0xFF);
			byte b3 = (byte)(value & 0xFF);
			Logger.Log($"[MPM-PortB] WriteWord32: offset=0x{offset:X8} <- 0x{value:X8} (bytes: {b0:X2} {b1:X2} {b2:X2} {b3:X2})", Logger.LogLevel.Device);
#endif
            // Big-endian: MSB at lowest address
            _mpmMemory.Write(_mpmStartAddress + offset, (byte)((value >> 24) & 0xFF));
            _mpmMemory.Write(_mpmStartAddress + offset + 1, (byte)((value >> 16) & 0xFF));
            _mpmMemory.Write(_mpmStartAddress + offset + 2, (byte)((value >> 8) & 0xFF));
            _mpmMemory.Write(_mpmStartAddress + offset + 3, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Check if MPM (Multiport Memory) is configured for this CPU.
        /// MPM is configured via SetMpmMemory() when the CPU is attached to NDBusND500IF.
        /// </summary>
        /// <returns>True if MPM is configured and available for Port B access</returns>
        public bool HasMpm => _mpmMemory != null;

        /// <summary>
        /// Get the size of MPM (Multiport Memory) in bytes.
        /// Default is 8MB for the ND-500/ND-100 interface.
        /// </summary>
        /// <returns>Size of MPM in bytes, or 0 if not configured</returns>
        public uint MpmSize => _mpmSize;

        #endregion

        public SimulatedND500(NDSharedMemory sharedMemory)
        {
            this.sharedMemory = sharedMemory;
            registers = new Registers();
            localMemory = new byte[LOCAL_MEMORY_SIZE];

            // Initialize mailboxes for terminal I/O
            // These use ND-500 virtual addresses which map to physical RAM
            terminalInputMailbox = new Mailbox(
                sharedMemory,
                NDSharedMemory.TERMINAL_INPUT_BUFFER,  // ND-500 virtual: 0x3801A8E0
                1000  // 1000 character buffer
            );

            terminalOutputMailbox = new Mailbox(
                sharedMemory,
                NDSharedMemory.TERMINAL_OUTPUT_BUFFER,  // ND-500 virtual: 0x3801B0E0
                1000
            );

            // Initialize registers to reasonable defaults
            Reset();

#if DEBUG_DETAIL
            Logger.Log("[SimulatedND500] Initialized with shared memory and mailbox support", Logger.LogLevel.Device);
            Logger.Log("[SimulatedND500] NOTE: Shared memory addresses are ND-500 virtual, mapped to physical RAM", Logger.LogLevel.Device);
#endif
        }

        /// <summary>
        /// Reset simulated CPU to initial state
        /// </summary>
        public void Reset()
        {
            registers.Clear();
            registers.PC = 0x1000;         // Start at 0x1000
            registers.TOS = 0xFFFF0000;    // Top of stack
            registers.LL = 0;              // Lower limit
            registers.HL = 0x00FFFFFF;     // Upper limit (16MB)
            registers.THA = 0x100;         // Trap handler address
            registers.DITBASE = 0x10000;   // Domain table base
            registers.CAD = 0;             // Current domain
            registers.CED = 0;             // Executing domain

            // Clear local memory
            for (int i = 0; i < localMemory.Length; i++)
                localMemory[i] = 0;

            // Reset mailboxes
            terminalInputMailbox.Reset();
            terminalOutputMailbox.Reset();

#if DEBUG_DETAIL
            Logger.Log("[SimulatedND500] Reset complete", Logger.LogLevel.Device);
#endif
        }

        /// <summary>
        /// Read 32-bit word from memory
        /// Priority: 1) MPM (bit 31 set), 2) Shared memory, 3) Local memory
        /// </summary>
        public uint ReadMemory(uint address)
        {
            // Check if bit 31 is set - route to MPM Port B
            if (IND500Cpu.IsMpmAddress(address))
            {
                uint offset = IND500Cpu.GetMpmOffset(address);
                uint value = ReadMpmWord32(offset);
#if DEBUG_DETAIL
                Logger.Log($"[SimulatedND500] Read MPM Port B [0x{offset:X8}] = 0x{value:X8}", Logger.LogLevel.Device);
#endif
                return value;
            }

            // Check if address is in shared memory regions (ND-500 virtual addresses)
            if (IsSharedMemoryAddress(address))
            {
                return sharedMemory.ReadWord32(address);
            }

            // Local memory - ND-500 is BIG-ENDIAN (MSB at lowest address)
            if (address < localMemory.Length - 3)
            {
                uint value = (uint)((localMemory[address] << 24) |
                                   (localMemory[address + 1] << 16) |
                                   (localMemory[address + 2] << 8) |
                                   localMemory[address + 3]);
#if DEBUG_DETAIL
                Logger.Log($"[SimulatedND500] Read local memory [{Numeric.Num2Str(address)}] = {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif
                return value;
            }

#if DEBUG_DETAIL
            Logger.Log($"[SimulatedND500] Memory read out of range: {Numeric.Num2Str(address)}", Logger.LogLevel.Device);
#endif
            return 0;
        }

        /// <summary>
        /// Write 32-bit word to memory
        /// Priority: 1) MPM (bit 31 set), 2) Shared memory, 3) Local memory
        /// </summary>
        public void WriteMemory(uint address, uint value)
        {
            // Check if bit 31 is set - route to MPM Port B
            if (IND500Cpu.IsMpmAddress(address))
            {
                uint offset = IND500Cpu.GetMpmOffset(address);
#if DEBUG_DETAIL
                Logger.Log($"[SimulatedND500] Write MPM Port B [0x{offset:X8}] = 0x{value:X8}", Logger.LogLevel.Device);
#endif
                WriteMpmWord32(offset, value);
                return;
            }

            // Check if address is in shared memory regions (ND-500 virtual addresses)
            if (IsSharedMemoryAddress(address))
            {
                sharedMemory.WriteWord32(address, value);
                return;
            }

            // Local memory - ND-500 is BIG-ENDIAN (MSB at lowest address)
            if (address < localMemory.Length - 3)
            {
                localMemory[address] = (byte)((value >> 24) & 0xFF);
                localMemory[address + 1] = (byte)((value >> 16) & 0xFF);
                localMemory[address + 2] = (byte)((value >> 8) & 0xFF);
                localMemory[address + 3] = (byte)(value & 0xFF);

#if DEBUG_DETAIL
                Logger.Log($"[SimulatedND500] Write local memory [{Numeric.Num2Str(address)}] = {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif
                return;
            }

#if DEBUG_DETAIL
            Logger.Log($"[SimulatedND500] Memory write out of range: {Numeric.Num2Str(address)}", Logger.LogLevel.Device);
#endif
        }

        /// <summary>
        /// Check if address is in shared memory regions
        /// These are ND-500 virtual addresses that map to physical RAM
        /// </summary>
        private bool IsSharedMemoryAddress(uint address)
        {
            return (address >= NDSharedMemory.SHARED_SEG_START &&
                    address < NDSharedMemory.SHARED_SEG_START + NDSharedMemory.SHARED_SEG_SIZE) ||
                   (address >= NDSharedMemory.NO_CACHE_SEG_START &&
                    address < NDSharedMemory.NO_CACHE_SEG_START + NDSharedMemory.NO_CACHE_SEG_SIZE);
        }

        /// <summary>
        /// Simulate execution for a given number of cycles
        /// Processes terminal I/O mailboxes
        /// </summary>
        public void ExecuteCycles(int cycles)
        {
            uint oldPC = registers.PC;

            // Simple simulation: just increment PC
            registers.PC += (uint)(cycles / 100);

            // Poll terminal input mailbox (simulates 50Hz polling)
            PollTerminalInput();

#if DEBUG_DETAIL
            Logger.Log($"[SimulatedND500] ExecuteCycles({cycles}): PC {Numeric.Num2Str(oldPC)} -> {Numeric.Num2Str(registers.PC)}", Logger.LogLevel.Device);
#endif
        }

        /// <summary>
        /// Poll terminal input mailbox (ND-500 consumer side)
        /// Called during ExecuteCycles to simulate 50Hz polling
        /// </summary>
        public void PollTerminalInput()
        {
            while (!terminalInputMailbox.IsEmpty)
            {
                int c = terminalInputMailbox.Read();
                if (c >= 0)
                {
                    // Simulate TTY input handling
                    HandleTerminalInput((char)c);
                }
            }
        }

        /// <summary>
        /// Handle terminal input character (override this for actual TTY integration)
        /// </summary>
        protected virtual void HandleTerminalInput(char c)
        {
            // Default: just log it
            Logger.Log($"[SimulatedND500] Terminal input: '{c}' (0x{(int)c:X2})", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Write character to terminal output mailbox (ND-500 producer side)
        /// </summary>
        public void WriteTerminalOutput(char c)
        {
            if (!terminalOutputMailbox.Write((ushort)c))
            {
                Logger.Log($"[SimulatedND500] Terminal output buffer full", Logger.LogLevel.Warning);
            }
            else
            {
#if DEBUG_DETAIL
                Logger.Log($"[SimulatedND500] Terminal output: '{c}' (0x{(int)c:X2})", Logger.LogLevel.Device);
#endif
            }
        }

        /// <summary>
        /// Write string to terminal output
        /// </summary>
        public void WriteTerminalOutput(string str)
        {
            for (int i = 0; i < str.Length; i++)
            {
                WriteTerminalOutput(str[i]);
            }
        }

        /// <summary>
        /// Load test program into local memory
        /// </summary>
        public void LoadTestProgram(uint startAddress, byte[] program)
        {
            if (startAddress + program.Length > localMemory.Length)
            {
                Logger.Log($"[SimulatedND500] Test program too large: {program.Length} bytes at {Numeric.Num2Str(startAddress)}", Logger.LogLevel.Error);
                return;
            }

            for (int i = 0; i < program.Length; i++)
            {
                localMemory[startAddress + i] = program[i];
            }

#if DEBUG_DETAIL
            Logger.Log($"[SimulatedND500] Loaded test program: {program.Length} bytes at {Numeric.Num2Str(startAddress)}", Logger.LogLevel.Device);
#endif
        }

        /// <summary>
        /// Fill local memory with test pattern for debugging
        /// </summary>
        public void FillMemoryPattern(uint startAddress, uint length, byte pattern)
        {
            if (startAddress + length > localMemory.Length)
                length = (uint)(localMemory.Length - startAddress);

            for (uint i = 0; i < length; i++)
            {
                localMemory[startAddress + i] = pattern;
            }

#if DEBUG_DETAIL
            Logger.Log($"[SimulatedND500] Filled {length} bytes at {Numeric.Num2Str(startAddress)} with pattern {Numeric.Num2Str(pattern)}", Logger.LogLevel.Device);
#endif
        }

        /// <summary>
        /// Dump memory region for debugging
        /// </summary>
        public string DumpMemory(uint startAddress, uint length)
        {
            string result = $"Memory dump at {Numeric.Num2Str(startAddress)}, {length} bytes:\n";

            // Determine which memory to dump
            bool isShared = IsSharedMemoryAddress(startAddress);

            if (isShared)
            {
                result += $"(Shared Memory Region - ND-500 Virtual Address)\n";
            }
            else
            {
                result += $"(Local Memory Region)\n";
                if (startAddress >= localMemory.Length)
                    return "Address out of range";

                if (startAddress + length > localMemory.Length)
                    length = (uint)(localMemory.Length - startAddress);
            }

            for (uint i = 0; i < length; i += 16)
            {
                result += $"{Numeric.Num2Str(startAddress + i)}: ";

                // Hex bytes
                for (uint j = 0; j < 16 && (i + j) < length; j++)
                {
                    byte b;
                    if (isShared)
                    {
                        b = sharedMemory.ReadByte(startAddress + i + j);
                    }
                    else
                    {
                        b = localMemory[startAddress + i + j];
                    }
                    result += $"{b:X2} ";
                }

                result += "\n";
            }

            return result;
        }

        /// <summary>
        /// Get simulated CPU status for debugging
        /// </summary>
        public string GetStatus()
        {
            return $"SimulatedND500 Status:\n" +
                   $"  PC: {Numeric.Num2Str(registers.PC)}\n" +
                   $"  CAD (Domain): {Numeric.Num2Str(registers.CAD)}\n" +
                   $"  TOS: {Numeric.Num2Str(registers.TOS)}\n" +
                   $"  LL: {Numeric.Num2Str(registers.LL)}\n" +
                   $"  HL: {Numeric.Num2Str(registers.HL)}\n" +
                   $"  I1-I4: {Numeric.Num2Str(registers.I1)}, {Numeric.Num2Str(registers.I2)}, {Numeric.Num2Str(registers.I3)}, {Numeric.Num2Str(registers.I4)}\n" +
                   $"  Local Memory: {localMemory.Length} bytes\n" +
                   $"  Terminal Input: {terminalInputMailbox.GetStatus()}\n" +
                   $"  Terminal Output: {terminalOutputMailbox.GetStatus()}";
        }

        /// <summary>
        /// Get terminal input mailbox status
        /// </summary>
        public string GetTerminalInputStatus()
        {
            return terminalInputMailbox.GetStatus();
        }

        /// <summary>
        /// Get terminal output mailbox status
        /// </summary>
        public string GetTerminalOutputStatus()
        {
            return terminalOutputMailbox.GetStatus();
        }

        /// <summary>
        /// Access shared memory directly (for advanced scenarios)
        /// </summary>
        public NDSharedMemory SharedMemory => sharedMemory;

        /// <summary>
        /// Access terminal input mailbox directly (for advanced scenarios)
        /// </summary>
        public Mailbox TerminalInputMailbox => terminalInputMailbox;

        /// <summary>
        /// Access terminal output mailbox directly (for advanced scenarios)
        /// </summary>
        public Mailbox TerminalOutputMailbox => terminalOutputMailbox;
    }
}
