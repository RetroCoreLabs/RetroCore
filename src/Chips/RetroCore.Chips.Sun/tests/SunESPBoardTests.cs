//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behavioural tests for the Sun ESP board (NCR 53C90 + DMA gate array
// wrapper). Ports the six legacy tests from
// Emulated.Tests/SCSI/SunESPBoard_test.cs verbatim (mapped to the new
// API surface) and adds fresh fixtures for the IMemoryDevice register
// windows, DMA forwarding, and MachineBuilder end-to-end integration.

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Devices.SCSI;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="SunESPBoard"/>.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class SunESPBoardTests
    {
        const uint BoardBase = 0x66000000; // Sun-3x ESP address
        const uint BoardSize = 0x40;       // 16 NCR registers × 4-byte stride
        const uint DmaBase = 0x66001000;   // Sun-3x DMA gate array
        const uint DmaSize = 0x0C;         // 3 × 4 bytes

        SunESPBoard _board = null!;
        bool _irqState;
        int _irqCount;

        [SetUp]
        public void Setup()
        {
            _board = new SunESPBoard(BoardBase, BoardSize, "Test ESP", DmaBase);
            _board.OnInterrupt += OnBoardInterrupt;
            _irqState = false;
            _irqCount = 0;
        }

        void OnBoardInterrupt(bool state)
        {
            _irqState = state;
            if (state) _irqCount++;
        }

        void ClockBoard(int ticks = 500)
        {
            for (int i = 0; i < ticks; i++) _board.Tick();
        }

        // ─────────────────────────────────────────────────────────────────
        // Construction / addressing (legacy: Construction)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Construction")]
        public void Constructor_CreatesBoard()
        {
            Assert.That(_board, Is.Not.Null);
            Assert.That(_board.MaxSCSIDevices, Is.EqualTo(7));
        }

        [Test]
        [Category("Construction")]
        public void Constructor_ExposesEspChip()
        {
            Assert.That(_board.Esp, Is.Not.Null);
        }

        [Test]
        [Category("Construction")]
        public void Constructor_ExposesScsiBus()
        {
            Assert.That(_board.Bus, Is.Not.Null);
        }

        [Test]
        [Category("Construction")]
        public void Constructor_ExposesDmaRegistersWindow()
        {
            Assert.That(_board.DmaRegisters, Is.Not.Null);
            Assert.That(_board.DmaRegisters.StartAddress, Is.EqualTo(DmaBase));
            Assert.That(_board.DmaRegisters.Size, Is.EqualTo(DmaSize));
        }

        [Test]
        [Category("Construction")]
        public void StartEndAddress_MatchWindow()
        {
            Assert.That(_board.StartAddress, Is.EqualTo(BoardBase));
            Assert.That(_board.EndAddress, Is.EqualTo(BoardBase + BoardSize - 1));
            Assert.That(_board.Size, Is.EqualTo(BoardSize));
        }

        [Test]
        [Category("Construction")]
        public void IsMappedAddress_WithinEspWindow_True()
        {
            Assert.That(_board.IsMappedAddress(BoardBase), Is.True);
            Assert.That(_board.IsMappedAddress(BoardBase + BoardSize - 1), Is.True);
            Assert.That(_board.IsMappedAddress(BoardBase + BoardSize), Is.False);
            Assert.That(_board.IsMappedAddress(BoardBase - 1), Is.False);
        }

        [Test]
        [Category("Construction")]
        public void SetAddressRange_RemapsEspWindow()
        {
            _board.SetAddressRange(0x08800000, 0x0880003F);
            Assert.That(_board.StartAddress, Is.EqualTo(0x08800000u));
            Assert.That(_board.EndAddress, Is.EqualTo(0x0880003Fu));
        }

        [Test]
        [Category("Construction")]
        public void SetDmaAddressRange_RemapsDmaWindow()
        {
            _board.SetDmaAddressRange(0x08400000, 0x0840000B);
            Assert.That(_board.DmaRegisters.StartAddress, Is.EqualTo(0x08400000u));
            Assert.That(_board.DmaRegisters.EndAddress, Is.EqualTo(0x0840000Bu));
        }

        [Test]
        [Category("Construction")]
        public void Reset_ClearsState()
        {
            // Legacy: write some DMA state then reset
            _board.WriteDmaRegister((uint)SunESPDmaRegister.Address, 0x12345678);
            _board.WriteDmaRegister((uint)SunESPDmaRegister.ByteCount, 0x1000);

            _board.Reset();

            uint addr = _board.ReadDmaRegister((uint)SunESPDmaRegister.Address);
            uint count = _board.ReadDmaRegister((uint)SunESPDmaRegister.ByteCount);
            Assert.That(addr, Is.EqualTo(0u), "DMA address should be 0 after reset");
            Assert.That(count, Is.EqualTo(0u), "DMA byte count should be 0 after reset");
        }

        // ─────────────────────────────────────────────────────────────────
        // ESP Register tests (legacy: ESPRegisters)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("ESPRegisters")]
        public void ReadConfig_ReturnsValidValue()
        {
            // ESP config register is at offset 8 (NCR53C90 register 8)
            // After reset, config should be 0 (default)
            byte config = _board.ReadEspRegister(8);
            Assert.That(config, Is.EqualTo(0), "Config should be 0 after power-on");
        }

        [Test]
        [Category("ESPRegisters")]
        public void WriteConfig_SetsOwnId()
        {
            _board.WriteEspRegister(8, 0x07);
            byte config = _board.ReadEspRegister(8);
            Assert.That(config & 0x07, Is.EqualTo(7), "Bus ID should be 7");
        }

        [Test]
        [Category("ESPRegisters")]
        public void FifoWriteRead_ThroughBoard()
        {
            // Write to FIFO (ESP register 2)
            _board.WriteEspRegister(2, 0xAA);
            _board.WriteEspRegister(2, 0xBB);

            // Read FIFO flags (ESP register 7) — should show 2 bytes
            byte flags = _board.ReadEspRegister(7);
            Assert.That(flags, Is.EqualTo(2), "FIFO should have 2 bytes");

            byte b1 = _board.ReadEspRegister(2);
            byte b2 = _board.ReadEspRegister(2);
            Assert.That(b1, Is.EqualTo(0xAA));
            Assert.That(b2, Is.EqualTo(0xBB));
        }

        // ─────────────────────────────────────────────────────────────────
        // ESP IMemoryDevice surface — 4-byte stride, upper byte lane
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("ESPMemoryWindow")]
        public void ReadByte_RegisterIsExposedOnLane0_Only()
        {
            _board.WriteEspRegister(8, 0x07); // bus ID

            // Register 8 lives at offset 8*4 = 0x20. Only byte 0 (upper byte lane) carries the value.
            Assert.That(_board.ReadByte(BoardBase + 0x20), Is.EqualTo(0x07));
            // Other lanes within the same 32-bit word read 0xFF (unmasked).
            Assert.That(_board.ReadByte(BoardBase + 0x21), Is.EqualTo(0xFF));
            Assert.That(_board.ReadByte(BoardBase + 0x22), Is.EqualTo(0xFF));
            Assert.That(_board.ReadByte(BoardBase + 0x23), Is.EqualTo(0xFF));
        }

        [Test]
        [Category("ESPMemoryWindow")]
        public void WriteByte_OnlyLane0WritesRegister()
        {
            // Writing to byte lanes 1..3 should not change the register.
            _board.WriteByte(BoardBase + 0x21, 0x42); // lane 1
            _board.WriteByte(BoardBase + 0x22, 0x42); // lane 2
            _board.WriteByte(BoardBase + 0x23, 0x42); // lane 3
            Assert.That(_board.ReadEspRegister(8), Is.EqualTo(0));

            // Now write to lane 0 — this should land in the register.
            _board.WriteByte(BoardBase + 0x20, 0x05);
            Assert.That(_board.ReadEspRegister(8) & 0x07, Is.EqualTo(5));
        }

        [Test]
        [Category("ESPMemoryWindow")]
        public void ReadByte_OutOfRangeReturnsFF()
        {
            // Offset past register 15 → out of range.
            Assert.That(_board.ReadByte(BoardBase + 0x80), Is.EqualTo(0xFF));
        }

        [Test]
        [Category("ESPMemoryWindow")]
        public void ReadByte_AllSixteenRegistersAddressable()
        {
            // For each register N, the lane-0 byte at offset N*4 returns the register's current value.
            // After reset many registers default to 0; the round-trip via lane 0 is the contract under test.
            for (byte reg = 0; reg < 16; reg++)
            {
                uint addr = BoardBase + (uint)(reg * 4);
                byte direct = _board.ReadEspRegister(reg);
                byte mapped = _board.ReadByte(addr);
                Assert.That(mapped, Is.EqualTo(direct),
                    $"register {reg} via IMemoryDevice should match typed ReadEspRegister");
            }
        }

        // ─────────────────────────────────────────────────────────────────
        // DMA Register tests (legacy: DMARegisters)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("DMARegisters")]
        public void DmaCsr_DeviceIdBitSet()
        {
            // DMA CSR always has DeviceID bit set on read.
            uint csr = _board.ReadDmaRegister((uint)SunESPDmaRegister.CSR);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.DeviceID, Is.Not.EqualTo(0u),
                "DeviceID bit should always be set");
        }

        [Test]
        [Category("DMARegisters")]
        public void DmaAddress_WriteAndRead()
        {
            _board.WriteDmaRegister((uint)SunESPDmaRegister.Address, 0xDEADBEEF);
            uint addr = _board.ReadDmaRegister((uint)SunESPDmaRegister.Address);
            Assert.That(addr, Is.EqualTo(0xDEADBEEFu));
        }

        [Test]
        [Category("DMARegisters")]
        public void DmaByteCount_WriteAndRead()
        {
            _board.WriteDmaRegister((uint)SunESPDmaRegister.ByteCount, 0x00001000);
            uint count = _board.ReadDmaRegister((uint)SunESPDmaRegister.ByteCount);
            Assert.That(count, Is.EqualTo(0x00001000u));
        }

        [Test]
        [Category("DMARegisters")]
        public void DmaCsr_WritableBitsStored_ReadOnlyDropped()
        {
            // IntEnable is writable; DeviceID is read-only and always returned set.
            _board.WriteDmaRegister((uint)SunESPDmaRegister.CSR,
                (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.EnableDMA));
            uint csr = _board.ReadDmaRegister((uint)SunESPDmaRegister.CSR);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.IntEnable, Is.Not.EqualTo(0u));
            Assert.That(csr & (uint)SunESPDmaCSRFlags.EnableDMA, Is.Not.EqualTo(0u));
            Assert.That(csr & (uint)SunESPDmaCSRFlags.DeviceID, Is.Not.EqualTo(0u));
        }

        // ─────────────────────────────────────────────────────────────────
        // DMA IMemoryDevice — byte-granular big-endian access to 32-bit regs
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("DMAMemoryWindow")]
        public void DmaAddress_ByteAccess_RoundTripBigEndian()
        {
            IMemoryDevice dma = _board.DmaRegisters;
            uint addrOffset = DmaBase + (uint)SunESPDmaRegister.Address;
            dma.WriteByte(addrOffset + 0, 0xDE);
            dma.WriteByte(addrOffset + 1, 0xAD);
            dma.WriteByte(addrOffset + 2, 0xBE);
            dma.WriteByte(addrOffset + 3, 0xEF);

            Assert.That(_board.ReadDmaRegister((uint)SunESPDmaRegister.Address),
                Is.EqualTo(0xDEADBEEFu));

            Assert.That(dma.ReadByte(addrOffset + 0), Is.EqualTo(0xDE));
            Assert.That(dma.ReadByte(addrOffset + 3), Is.EqualTo(0xEF));
        }

        [Test]
        [Category("DMAMemoryWindow")]
        public void DmaCsr_ByteRead_ReflectsDeviceIdInMsb()
        {
            // DeviceID is bit 31 → top byte (MSB) reads 0x80.
            IMemoryDevice dma = _board.DmaRegisters;
            byte msb = dma.ReadByte(DmaBase + (uint)SunESPDmaRegister.CSR);
            Assert.That(msb & 0x80, Is.EqualTo(0x80));
        }

        [Test]
        [Category("DMAMemoryWindow")]
        public void IsMappedAddress_OnDmaWindow_WithinBounds()
        {
            IMemoryDevice dma = _board.DmaRegisters;
            Assert.That(dma.IsMappedAddress(DmaBase), Is.True);
            Assert.That(dma.IsMappedAddress(DmaBase + DmaSize - 1), Is.True);
            Assert.That(dma.IsMappedAddress(DmaBase + DmaSize), Is.False);
            Assert.That(dma.IsMappedAddress(DmaBase - 1), Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupt tests (legacy: Interrupts)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Interrupts")]
        public void EspIrq_NotPropagated_WhenIntEnableNotSet()
        {
            _irqCount = 0;
            _board.WriteEspRegister(3, 0x7F); // illegal command
            ClockBoard(100);

            // INT_EN clear: no interrupt reaches the IU, but INT_PEND still shows the ESP's
            // interrupt. SPARCstation-1 Programmer's Model v8.4 p16-17 ("INT_PEND ... Set when
            // TC=1 or when external device raises an interrupt") and the S4-DMA chapter ("The
            // INT_EN bit is provided to enable or disable the generation of an interrupt to the
            // IU"). The SS1+ PROM polls INT_PEND this way after a SCSI selection.
            uint csr = _board.ReadDmaRegister((uint)SunESPDmaRegister.CSR);
            Assert.That(_irqCount, Is.EqualTo(0), "no board interrupt while IntEnable is clear");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.IntPending, Is.Not.EqualTo(0u),
                "IntPending shows the ESP's interrupt even when IntEnable is clear");
        }

        [Test]
        [Category("Interrupts")]
        public void EspIrq_Propagated_WhenIntEnableSet()
        {
            // Enable DMA interrupts
            _board.WriteDmaRegister((uint)SunESPDmaRegister.CSR,
                (uint)SunESPDmaCSRFlags.IntEnable);

            _irqCount = 0;

            _board.WriteEspRegister(3, 0x7F); // illegal command
            ClockBoard(100);

            uint csr = _board.ReadDmaRegister((uint)SunESPDmaRegister.CSR);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.IntPending, Is.Not.EqualTo(0u),
                "IntPending should be set when IntEnable is set and ESP has IRQ");
            Assert.That(_irqCount, Is.GreaterThan(0), "Board interrupt should fire");
        }

        // ─────────────────────────────────────────────────────────────────
        // ISCSIHostAdapter tests (legacy: HostAdapter)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("HostAdapter")]
        public void CreateDevice_AddsToSlot()
        {
            SCSIConfigurableHDDRegistration.Register();
            _board.CreateSCSIDevice(0);
            SCSIFullDevice? dev = _board.GetSCSIDevice(0);
            Assert.That(dev, Is.Not.Null, "Device at ID 0 should exist");
        }

        [Test]
        [Category("HostAdapter")]
        public void GetDevice_EmptySlot_ReturnsNull()
        {
            SCSIFullDevice? dev = _board.GetSCSIDevice(3);
            Assert.That(dev, Is.Null, "Empty slot should return null");
        }

        [Test]
        [Category("HostAdapter")]
        public void RemoveDevice_ClearsSlot()
        {
            SCSIConfigurableHDDRegistration.Register();
            _board.CreateSCSIDevice(0);
            Assert.That(_board.GetSCSIDevice(0), Is.Not.Null);

            _board.RemoveSCSIDevice(0);
            Assert.That(_board.GetSCSIDevice(0), Is.Null, "Slot should be empty after remove");
        }

        [Test]
        [Category("HostAdapter")]
        public void StorageBackend_SetBeforeCreate_IsWiredAtCreate()
        {
            SCSIConfigurableHDDRegistration.Register();
            InMemoryBackend backend = new InMemoryBackend(64 * 1024);
            backend.WireTo(_board);
            _board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);

            SCSIFullDevice? d = _board.GetSCSIDevice(0);
            Assert.That(d!.BlockReadCallback, Is.Not.Null);
            Assert.That(d.ControllerId, Is.EqualTo("scsi0"));
            Assert.That(d.DeviceUnit, Is.EqualTo(0));
        }

        [Test]
        [Category("HostAdapter")]
        public void StorageBackend_SetAfterCreate_PropagatesToExistingDevice()
        {
            SCSIConfigurableHDDRegistration.Register();
            _board.CreateSCSIDevice(1, SCSIDevicePresets.Sun3Disk);
            InMemoryBackend backend = new InMemoryBackend(64 * 1024);
            backend.WireTo(_board);

            SCSIFullDevice? d = _board.GetSCSIDevice(1);
            Assert.That(d!.BlockReadCallback, Is.Not.Null);
        }

        // ─────────────────────────────────────────────────────────────────
        // Clock / Tick (legacy: Clock)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Clock")]
        public void Clock_DoesNotCrash()
        {
            SCSIConfigurableHDDRegistration.Register();
            _board.CreateSCSIDevice(0);
            ClockBoard(1000);
            Assert.Pass("Tick ran 1000 ticks without crash");
        }

        [Test]
        [Category("Clock")]
        public void Tick_RespectsIsEnabledFlag()
        {
            _board.IsEnabled = false;
            for (int i = 0; i < 100; i++) _board.Tick();
            Assert.That(_board.IsEnabled, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // MachineBuilder end-to-end integration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusWriteReachesEspRegister()
        {
            SunESPBoard board = new SunESPBoard(0x66000000, 0x40, "esp", 0x66001000);

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(board);
            sb.AttachMemoryDevice(board.DmaRegisters);

            // Write the bus ID register (NCR53C90 reg 8) through the bus — lane 0 carries the byte.
            sb.WriteMemory(0x66000020, 0x07);
            Assert.That(sb.ReadMemory(0x66000020), Is.EqualTo(0x07));

            // Round-trip the DMA address through the bus.
            sb.WriteMemory(0x66001000 + (uint)SunESPDmaRegister.Address + 0, 0x12);
            sb.WriteMemory(0x66001000 + (uint)SunESPDmaRegister.Address + 1, 0x34);
            sb.WriteMemory(0x66001000 + (uint)SunESPDmaRegister.Address + 2, 0x56);
            sb.WriteMemory(0x66001000 + (uint)SunESPDmaRegister.Address + 3, 0x78);

            Assert.That(board.ReadDmaRegister((uint)SunESPDmaRegister.Address),
                Is.EqualTo(0x12345678u));
        }

        [Test]
        [Category("Integration")]
        public void EndToEnd_BoardPlusTarget_InMemoryBackendMounted()
        {
            SCSIConfigurableHDDRegistration.Register();

            SunESPBoard board = new SunESPBoard(BoardBase, BoardSize, "esp", DmaBase);
            new InMemoryBackend(64 * 1024).WireTo(board);
            board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);

            SCSIFullDevice? dev = board.GetSCSIDevice(0);
            Assert.That(dev, Is.Not.Null);
            Assert.That(dev!.BlockReadCallback, Is.Not.Null);

            // Tick the board to confirm wiring is alive (no crash, no thrown exception).
            for (int i = 0; i < 1000; i++) board.Tick();
        }

        // ─────────────────────────────────────────────────────────────────
        // Helpers
        // ─────────────────────────────────────────────────────────────────

        sealed class InMemoryBackend
        {
            readonly byte[] _data;

            public InMemoryBackend(int size) { _data = new byte[size]; }

            /// <summary>Wire this mock into a host adapter via the standard IStorageCallbackReceiver surface.</summary>
            public void WireTo(IStorageCallbackReceiver board)
                => board.WireStorageCallbacks("scsi0", BlockRead, (c, u, o, d) => BlockWrite(c, u, o, d, d.Length), IsMounted, DeviceInfo);

            public byte[] BlockRead(string controllerId, int deviceNum, long offset, int length)
            {
                byte[] buf = new byte[length];
                int n = Math.Min(length, _data.Length - (int)offset);
                if (n > 0) Array.Copy(_data, (int)offset, buf, 0, n);
                return buf;
            }

            public void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data, int length)
            {
                int n = Math.Min(length, _data.Length - (int)offset);
                if (n > 0) Array.Copy(data, 0, _data, (int)offset, n);
            }

            public bool IsMounted(string controllerId, int deviceNum) => true;

            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum) =>
                new DeviceInfo { FilePath = ":memory:", Size = _data.Length, IsReadOnly = false };
        }

        /// <summary>
        /// A look at the interrupt register leaves the interrupt up (NCR 53C90: a read of the Interrupt
        /// Status register clears it), and a look at the DMA registers shows what a read shows.
        /// </summary>
        [Test]
        public void ALookAtTheRegisters_LeavesTheInterruptUp()
        {
            _board.WriteByte(BoardBase + 3 * 4, 0x03);    // command register: Reset SCSI Bus
            ClockBoard();
            Assert.That(_board.Esp.PeekByte(_board.Esp.StartAddress + 5), Is.Not.Zero, "the chip has an interrupt");
            RetroCore.Abstractions.Chips.IMemoryDevice window = _board;

            byte seen = window.PeekByte(BoardBase + 5 * 4);
            Assert.That(seen, Is.Not.Zero, "a look shows the interrupt register");
            Assert.That(window.PeekByte(BoardBase + 5 * 4), Is.EqualTo(seen), "and leaves it");
            Assert.That(window.PeekByte(BoardBase + 5 * 4 + 1), Is.EqualTo(0xFF), "the lanes the chip does not drive");
            Assert.That(_board.DmaRegisters.PeekByte(DmaBase), Is.EqualTo(_board.DmaRegisters.ReadByte(DmaBase)));
            Assert.That(window.ReadByte(BoardBase + 5 * 4), Is.EqualTo(seen), "the program reads the same");
            Assert.That(window.PeekByte(BoardBase + 5 * 4), Is.Not.EqualTo(seen), "and its read clears it");
        }
    }
}
