//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Sun.SCSI;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The DMA half of the Sun-2 SCSI board against its manuals.
    /// </summary>
    /// <remarks>
    /// "PM" is the Sun SCSI Programmers' Manual (W. M. Bradley, July 1983). "TO" is Sun SCSI Theory of
    /// Operation (August 1983). "AM" is the Sun-2 Architecture Manual (15 December 1983). A target that
    /// the test drives by hand stands on the SCSI bus.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class Sun2SCSIBoardManualTests
    {
        private const uint Base = 0x00200000;

        // Register offsets (PM page 8).
        private const uint DataHigh = 0x0;
        private const uint DataLow = 0x1;
        private const uint Command = 0x2;
        private const uint ControlHigh = 0x4;
        private const uint ControlLow = 0x5;
        private const uint AddressTop = 0x8;
        private const uint CountHigh = 0xC;

        // Interface control register, low byte (PM pages 5 and 6).
        private const byte IntEnable = 0x01;
        private const byte DmaEnable = 0x02;
        private const byte WordMode = 0x04;
        private const byte Rst = 0x10;
        private const byte Sel = 0x20;

        // Interface control register, high byte (PM pages 6 and 7).
        private const byte IntRequest = 0x10;
        private const byte OddLength = 0x20;
        private const byte BusError = 0x40;

        // DMA reaches the top megabyte of the system's virtual addresses (AM page 22).
        private const uint DmaSpace = 0x00F00000;

        /// <summary>
        /// A target whose lines the test sets itself.
        /// </summary>
        private sealed class HandTarget : SCSIDevice
        {
            public HandTarget(SCSIBus bus) : base(bus, 0)
            {
                DeviceName = "HAND";
            }

            public override void DeviceStart() { }

            public override void DeviceReset() { }

            public override void ControlLinesChanged() { }

            public void Drive(SCSIControl lines, SCSIControl mask) => Bus!.ControlWrite(BusSlot, lines, mask);

            public void Put(byte data) => Bus!.DataWrite(BusSlot, data);
        }

        private const SCSIControl Phase = SCSIControl.Message | SCSIControl.Control | SCSIControl.Input;

        private Sun2SCSIBoard _board = null!;
        private HandTarget _target = null!;
        private Dictionary<uint, byte> _memory = null!;
        private List<uint> _accesses = null!;
        private bool _memoryAnswers;
        private bool _interrupt;

        [SetUp]
        public void SetUp() => Build(Sun2SCSIBoard.Sun2SCSIBoardType.Multibus);

        private void Build(Sun2SCSIBoard.Sun2SCSIBoardType type)
        {
            _board = new Sun2SCSIBoard(Base, 0x10, "sc", type);
            _target = new HandTarget(_board.Bus);
            _memory = new Dictionary<uint, byte>();
            _accesses = new List<uint>();
            _memoryAnswers = true;
            _interrupt = false;
            _board.OnInterrupt += asserted => _interrupt = asserted;
            _board.DmaWrite = (uint address, uint data, Sun2SCSIDmaSize size) =>
            {
                Assert.That(size, Is.EqualTo(Sun2SCSIDmaSize.Byte), "the callback takes one byte at a time");
                _accesses.Add(address);
                if (_memoryAnswers) _memory[address] = (byte)data;
                return _memoryAnswers;
            };
            _board.DmaRead = (uint address, out uint data, Sun2SCSIDmaSize size) =>
            {
                Assert.That(size, Is.EqualTo(Sun2SCSIDmaSize.Byte), "the callback takes one byte at a time");
                _accesses.Add(address);
                data = _memoryAnswers && _memory.TryGetValue(address, out byte value) ? value : 0u;
                return _memoryAnswers;
            };
        }

        private void Write(uint register, byte value) => _board.WriteByte(Base + register, value);

        private byte Read(uint register) => _board.ReadByte(Base + register);

        private void SetAddress(uint address)
        {
            for (int i = 0; i < 4; i++) Write(AddressTop + (uint)i, (byte)(address >> (24 - (8 * i))));
        }

        private void SetCount(int count)
        {
            Write(CountHigh, (byte)(count >> 8));
            Write(CountHigh + 1, (byte)count);
        }

        // The count for a transfer of at most so many bytes (PM page 4).
        private void AllowBytes(int bytes) => SetCount(-bytes - 1);

        private int Count => (short)((Read(CountHigh) << 8) | Read(CountHigh + 1));

        private void Run(int steps)
        {
            for (int i = 0; i < steps; i++) _board.Tick();
        }

        private bool Acknowledged => ((SCSIControl)_board.Bus.ControlRead() & SCSIControl.Acknowledge) != 0;

        // Selects the target and sends one command byte, which is what comes before the data.
        private void Connect(byte mode = 0)
        {
            Write(DataHigh, 0x01);
            Write(ControlLow, (byte)(Sel | mode));
            _target.Drive(SCSIControl.Busy, SCSIControl.Busy);
            Run(20);
            Write(ControlLow, mode);
            _target.Drive(SCSIControl.Request | SCSIControl.Control, SCSIControl.Request | Phase);
            Run(20);
            Write(Command, 0x08);
            Run(20);
            Assert.That(Acknowledged, Is.True, "set-up: the command byte");
            _target.Drive(0, SCSIControl.Request);
            Run(50);
        }

        // One byte from the target. True when the board acknowledged it.
        private bool FromTarget(byte data, SCSIControl phase = SCSIControl.Input)
        {
            _target.Put(data);
            _target.Drive(SCSIControl.Request | phase, SCSIControl.Request | Phase);
            Run(50);
            if (!Acknowledged) return false;
            _target.Put(0);
            _target.Drive(0, SCSIControl.Request);
            Run(50);
            return true;
        }

        // One byte to the target, or -1 when the board gave none.
        private int ToTarget()
        {
            _target.Drive(SCSIControl.Request, SCSIControl.Request | Phase);
            Run(50);
            if (!Acknowledged) return -1;
            int data = _board.Bus.DataRead();
            _target.Drive(0, SCSIControl.Request);
            Run(50);
            return data;
        }

        private void AssertMemory(uint address, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Assert.That(_memory.TryGetValue(address + (uint)i, out byte value), Is.True, $"nothing at {address + (uint)i:X}");
                Assert.That(value, Is.EqualTo(bytes[i]), $"at {address + (uint)i:X}");
            }
        }

        // ── Bytes into memory ──

        /// <summary>
        /// Without word mode each byte is one memory access, and address and count go up by 1 (PM page 3; TO page 4).
        /// </summary>
        [Test]
        public void ByteMode_In_OneAccessAByte()
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(16);
            Write(ControlLow, DmaEnable);
            Assert.That(FromTarget(0xA1), Is.True);
            Assert.That(_accesses, Has.Count.EqualTo(1));
            Assert.That(Count, Is.EqualTo(-16));
            Assert.That(FromTarget(0xA2), Is.True);
            Assert.That(FromTarget(0xA3), Is.True);
            AssertMemory(DmaSpace + 0x1000, 0xA1, 0xA2, 0xA3);
            Assert.That(Count, Is.EqualTo(-14));
            Assert.That(Read(ControlHigh) & OddLength, Is.Zero, "no packing, so no odd byte");
        }

        /// <summary>
        /// In word mode the first byte waits in the upper half of the data register; with the second the
        /// word goes to memory, the first byte at the lower address, and both counters go up by 2 (PM page 4; TO page 4).
        /// </summary>
        [Test]
        public void WordMode_In_OneAccessForTwoBytes()
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(16);
            Write(ControlLow, DmaEnable | WordMode);
            Assert.That(FromTarget(0xA1), Is.True, "the first byte is taken at once");
            Assert.That(_accesses, Is.Empty);
            Assert.That(Count, Is.EqualTo(-17));
            Assert.That(FromTarget(0xA2), Is.True);
            AssertMemory(DmaSpace + 0x1000, 0xA1, 0xA2);
            Assert.That(Count, Is.EqualTo(-15));
            Assert.That(FromTarget(0xA3), Is.True);
            Assert.That(FromTarget(0xA4), Is.True);
            AssertMemory(DmaSpace + 0x1002, 0xA3, 0xA4);
            Assert.That(Count, Is.EqualTo(-13));
        }

        /// <summary>
        /// An odd last byte in word mode is not written to memory. It stays in the upper half of the data
        /// register, and the odd length bit says so (PM pages 4 and 7).
        /// </summary>
        [Test]
        public void WordMode_In_OddByteStaysInTheDataRegister()
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(16);
            Write(ControlLow, DmaEnable | WordMode);
            FromTarget(0xA1);
            FromTarget(0xA2);
            Assert.That(Read(ControlHigh) & OddLength, Is.Zero, "two bytes");
            FromTarget(0xA3);
            FromTarget(0x00, SCSIControl.Control | SCSIControl.Input);

            Assert.That(Read(ControlHigh) & OddLength, Is.EqualTo(OddLength), "three bytes");
            Assert.That(_accesses, Has.Count.EqualTo(2));
            Assert.That(Count, Is.EqualTo(-15));
            Assert.That(_board.PeekByte(Base + DataHigh), Is.EqualTo(0xA3));
        }

        /// <summary>
        /// Turning word mode off for a moment starts the packing afresh (PM page 5).
        /// </summary>
        [Test]
        public void WordModeOff_ForgetsTheOddByte()
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(16);
            Write(ControlLow, DmaEnable | WordMode);
            FromTarget(0xA1);
            Write(ControlHigh, 0);
            Assert.That(Read(ControlHigh) & OddLength, Is.EqualTo(OddLength), "a write reaches the lower byte only (TO page 2)");
            Write(ControlLow, 0);
            Assert.That(Read(ControlHigh) & OddLength, Is.Zero);

            Write(ControlLow, DmaEnable | WordMode);
            FromTarget(0xB1);
            Assert.That(_accesses, Is.Empty);
            FromTarget(0xB2);
            AssertMemory(DmaSpace + 0x1000, 0xB1, 0xB2);
        }

        // ── Bytes out of memory ──

        /// <summary>
        /// Without word mode each byte sent is fetched on its own (PM page 4; TO page 4).
        /// </summary>
        [Test]
        public void ByteMode_Out_OneAccessAByte()
        {
            Connect();
            _memory[DmaSpace + 0x2001] = 0xC1;
            _memory[DmaSpace + 0x2002] = 0xC2;
            SetAddress(0x2001);
            AllowBytes(8);
            Write(ControlLow, DmaEnable);
            Assert.That(ToTarget(), Is.EqualTo(0xC1));
            Assert.That(_accesses, Has.Count.EqualTo(1));
            Assert.That(Count, Is.EqualTo(-8));
            Assert.That(ToTarget(), Is.EqualTo(0xC2));
            Assert.That(Count, Is.EqualTo(-7));
        }

        /// <summary>
        /// In word mode one access fetches two bytes; the one from the lower address goes out first and
        /// the other needs no access (PM page 4; TO page 4).
        /// </summary>
        [Test]
        public void WordMode_Out_OneAccessForTwoBytes()
        {
            Connect();
            for (uint i = 0; i < 4; i++) _memory[DmaSpace + 0x2000 + i] = (byte)(0xC1 + i);
            SetAddress(0x2000);
            AllowBytes(4);
            Write(ControlLow, DmaEnable | WordMode);
            Assert.That(ToTarget(), Is.EqualTo(0xC1));
            Assert.That(_accesses, Has.Count.EqualTo(2));
            Assert.That(Count, Is.EqualTo(-3));
            Assert.That(ToTarget(), Is.EqualTo(0xC2));
            Assert.That(_accesses, Has.Count.EqualTo(2));
            Assert.That(ToTarget(), Is.EqualTo(0xC3));
            Assert.That(ToTarget(), Is.EqualTo(0xC4));
            Assert.That(Count, Is.EqualTo(-1));
            Assert.That(Read(ControlHigh) & (OddLength | BusError), Is.Zero);
        }

        /// <summary>
        /// Sending an odd number of bytes reads one more from memory than goes out, the count is one more, and the odd length bit is set (PM page 4).
        /// </summary>
        [Test]
        public void WordMode_Out_OddLength()
        {
            Connect();
            SetAddress(0x2000);
            AllowBytes(8);
            Write(ControlLow, DmaEnable | WordMode);
            ToTarget();
            ToTarget();
            ToTarget();
            Assert.That(_accesses, Has.Count.EqualTo(4));
            Assert.That(Count, Is.EqualTo(-9 + 4));
            Assert.That(Read(ControlHigh) & OddLength, Is.EqualTo(OddLength));
        }

        // ── The count ──

        /// <summary>
        /// Loaded with minus the number of bytes minus 1, the count reads -1 when all have gone, and nothing is wrong (PM page 4; TO pages 5 to 7).
        /// </summary>
        [TestCase(0)]
        [TestCase(WordMode)]
        public void Count_ReadsMinusOneAfterTheLastByte(byte mode)
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(6);
            Write(ControlLow, (byte)(DmaEnable | IntEnable | mode));
            for (int i = 0; i < 6; i++) Assert.That(FromTarget((byte)i), Is.True);
            Assert.That(Count, Is.EqualTo(-1));
            Assert.That(_accesses, Has.Count.EqualTo(6));
            Assert.That(Read(ControlHigh) & BusError, Is.Zero);
            Assert.That(_interrupt, Is.False);
        }

        /// <summary>
        /// A byte too many: no strobe goes out, the access times out as a bus error, and the count goes past
        /// -1 to 0, or to 1 in word mode (PM pages 4 and 7; TO page 7).
        /// </summary>
        [TestCase(0, 0)]
        [TestCase(WordMode, 1)]
        public void Overrun_IsABusError_AndTheCountTells(byte mode, int count)
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(2);
            Write(ControlLow, (byte)(DmaEnable | IntEnable | mode));
            for (int i = 0; i < 2; i++) FromTarget(0x11);
            FromTarget(0x22);
            if (mode == WordMode) FromTarget(0x23);

            Assert.That(_accesses, Has.Count.EqualTo(2), "memory does not see the extra byte");
            Assert.That(Read(ControlHigh) & (BusError | IntRequest), Is.EqualTo(BusError | IntRequest));
            Assert.That(Count, Is.EqualTo(count));
            Assert.That(_interrupt, Is.True);
        }

        /// <summary>
        /// The same for a byte too many to the target (TO page 7).
        /// </summary>
        [Test]
        public void Overrun_Out_IsABusError()
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(1);
            Write(ControlLow, DmaEnable);
            ToTarget();
            ToTarget();
            Assert.That(_accesses, Has.Count.EqualTo(1));
            Assert.That(Read(ControlHigh) & BusError, Is.EqualTo(BusError));
            Assert.That(Count, Is.Zero);
        }

        /// <summary>
        /// A command without data leaves the count as it was loaded: it only counts bytes that DMA moved (PM page 4; TO page 5).
        /// </summary>
        [Test]
        public void CommandWithoutData_LeavesTheCount()
        {
            Connect();
            AllowBytes(512);
            Write(ControlLow, DmaEnable | WordMode);
            FromTarget(0x00, SCSIControl.Control | SCSIControl.Input);
            Read(Command);
            Run(50);
            _target.Drive(0, SCSIControl.Request);
            Run(50);
            FromTarget(0x00, SCSIControl.Message | SCSIControl.Control | SCSIControl.Input);
            Assert.That(Count, Is.EqualTo(-513));
        }

        // ── Bus errors ──

        /// <summary>
        /// Memory that does not answer is a bus error: the bit is set, an interrupt is asked for, and the
        /// count steps at the end of the access as always (TO page 7).
        /// </summary>
        [Test]
        public void NoAnswer_IsABusError()
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(16);
            _memoryAnswers = false;
            Write(ControlLow, DmaEnable | IntEnable);
            FromTarget(0x11);
            Assert.That(Read(ControlHigh) & (BusError | IntRequest), Is.EqualTo(BusError | IntRequest));
            Assert.That(_interrupt, Is.True);
            Assert.That(Count, Is.EqualTo(-16));
        }

        /// <summary>
        /// The end of an access acknowledges the byte, and a timeout ends the access too (TO pages 4 and 7). After that DMA does nothing more: the next request waits.
        /// </summary>
        [Test]
        public void AfterABusError_NoMoreDma()
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(16);
            _memoryAnswers = false;
            Write(ControlLow, DmaEnable | IntEnable);
            Assert.That(FromTarget(0x11), Is.True);
            _memoryAnswers = true;
            Assert.That(FromTarget(0x22), Is.False);
            Assert.That(_accesses, Has.Count.EqualTo(1));
            Assert.That(Count, Is.EqualTo(-16));
            Assert.That(Read(ControlHigh) & (BusError | IntRequest), Is.EqualTo(BusError | IntRequest), "and the interrupt request stays");
            Assert.That(_interrupt, Is.True);
        }

        /// <summary>
        /// Without the interrupt enable bit the host gets no interrupt for a bus error (PM page 5).
        /// </summary>
        [Test]
        public void BusError_WithoutInterruptEnable_IsSilent()
        {
            Connect();
            AllowBytes(16);
            _memoryAnswers = false;
            Write(ControlLow, DmaEnable);
            FromTarget(0x11);
            Assert.That(Read(ControlHigh) & BusError, Is.EqualTo(BusError));
            Assert.That(_interrupt, Is.False);
        }

        /// <summary>
        /// Only a reset of the board takes a bus error away, and DMA works again after it (PM page 7; TO page 7).
        /// </summary>
        [Test]
        public void Rst_ClearsTheBusError()
        {
            Connect();
            AllowBytes(16);
            _memoryAnswers = false;
            Write(ControlLow, DmaEnable | IntEnable | WordMode);
            FromTarget(0x11);
            FromTarget(0x12);
            FromTarget(0x13);
            Write(ControlLow, 0);
            Assert.That(Read(ControlHigh) & BusError, Is.EqualTo(BusError), "turning DMA off is not enough");

            _target.Drive(0, SCSIControl.All);
            Write(ControlLow, Rst);
            Assert.That(_interrupt, Is.False);
            Write(ControlLow, 0);
            Assert.That(Read(ControlHigh) & (BusError | IntRequest), Is.Zero);

            _memoryAnswers = true;
            _accesses.Clear();
            Connect();
            SetAddress(0x1000);
            AllowBytes(16);
            Write(ControlLow, DmaEnable);
            Assert.That(FromTarget(0x44), Is.True);
            AssertMemory(DmaSpace + 0x1000, 0x44);
        }

        /// <summary>
        /// The machine's reset clears the odd byte and the bus error as well (TO page 2: the register is all zeros after Init).
        /// </summary>
        [Test]
        public void Reset_ClearsOddByteAndBusError()
        {
            Connect();
            AllowBytes(2);
            Write(ControlLow, DmaEnable | WordMode);
            for (int i = 0; i < 5; i++) FromTarget(0x11);
            Assert.That(Read(ControlHigh) & (BusError | OddLength), Is.EqualTo(BusError | OddLength));
            _target.Drive(0, SCSIControl.All);
            _board.Reset();
            Assert.That(Read(ControlHigh) & (BusError | OddLength), Is.Zero);

            // Word mode stays on here all the time, so that only the reset can have cleared the odd byte.
            Connect(WordMode);
            AllowBytes(8);
            Write(ControlLow, DmaEnable | WordMode);
            _accesses.Clear();
            FromTarget(0x31);
            Assert.That(_accesses, Is.Empty);
            FromTarget(0x32);
            Assert.That(_accesses, Has.Count.EqualTo(2));
        }

        // ── The address ──

        /// <summary>
        /// The Multibus board puts out 20 address bits (PM page 3; TO page 5) and the CPU board answers
        /// them at F00000 in the system's virtual addresses (AM page 22).
        /// </summary>
        [TestCase(0x00000000u, 0x00F00000u)]
        [TestCase(0x00012345u, 0x00F12345u)]
        [TestCase(0xFFF12345u, 0x00F12345u)]
        public void Multibus_Uses20Bits(uint register, uint expected)
        {
            Connect();
            SetAddress(register);
            AllowBytes(1);
            Write(ControlLow, DmaEnable);
            FromTarget(0x11);
            Assert.That(_accesses, Is.EqualTo(new uint[] { expected }));
        }

        /// <summary>
        /// The counter carries through all its chips and goes round at 20 bits on the Multibus (TO page 5).
        /// </summary>
        [Test]
        public void Address_CarriesAndGoesRound()
        {
            Connect();
            SetAddress(0x0001FFFF);
            AllowBytes(8);
            Write(ControlLow, DmaEnable);
            FromTarget(1);
            FromTarget(2);
            SetAddress(0x000FFFFF);
            FromTarget(3);
            FromTarget(4);
            Assert.That(_accesses, Is.EqualTo(new uint[] { 0xF1FFFF, 0xF20000, 0xFFFFFF, 0xF00000 }));
        }

        /// <summary>
        /// The single-board version uses 24 bits (PM page 3), and there the top megabyte of the bus is the same megabyte of the virtual addresses (AM page 25).
        /// </summary>
        [Test]
        public void SingleBoard_Uses24Bits()
        {
            Build(Sun2SCSIBoard.Sun2SCSIBoardType.SingleBoard);
            Connect();
            SetAddress(0xAAF12345);
            AllowBytes(8);
            Write(ControlLow, DmaEnable);
            FromTarget(1);
            SetAddress(0xAAFFFFFF);
            FromTarget(2);
            FromTarget(3);
            Assert.That(_accesses, Is.EqualTo(new uint[] { 0xF12345, 0xFFFFFF, 0x000000 }));
        }

        /// <summary>
        /// A word access does not put out address bit 0: it always moves an even byte and the odd one behind it (equations of the bus chip U300; TO page 9).
        /// </summary>
        [Test]
        public void WordMode_TakesNoNoticeOfAddressBit0()
        {
            Connect();
            SetAddress(0x1001);
            AllowBytes(4);
            Write(ControlLow, DmaEnable | WordMode);
            FromTarget(0xA1);
            FromTarget(0xA2);
            AssertMemory(DmaSpace + 0x1000, 0xA1, 0xA2);
        }

        // ── What DMA does not do ──

        /// <summary>
        /// With DMA off a data byte waits for the program (TO page 5, the table of requests).
        /// </summary>
        [Test]
        public void DmaOff_LeavesTheByteToTheProgram()
        {
            Connect();
            SetAddress(0x1000);
            AllowBytes(8);
            Write(ControlLow, 0);
            Assert.That(FromTarget(0x77), Is.False);
            Assert.That(_accesses, Is.Empty);
            Assert.That(Read(DataHigh), Is.EqualTo(0x77));
            Run(50);
            Assert.That(Acknowledged, Is.True);
            Assert.That(Count, Is.EqualTo(-9));
        }

        /// <summary>
        /// Status and message bytes never go by DMA (PM page 5).
        /// </summary>
        [Test]
        public void StatusAndMessage_AreNotMovedByDma()
        {
            Connect();
            AllowBytes(8);
            Write(ControlLow, DmaEnable);
            FromTarget(0x02, SCSIControl.Control | SCSIControl.Input);
            Assert.That(Read(Command), Is.EqualTo(0x02));
            Assert.That(_accesses, Is.Empty);
            Assert.That(Count, Is.EqualTo(-9));
        }

        /// <summary>
        /// The ID bits of a selection stand in the upper byte of the data register (TO page 3); the lower byte does not reach the SCSI bus.
        /// </summary>
        [Test]
        public void DataRegister_OnlyTheUpperByteIsOnTheScsiBus()
        {
            Write(DataHigh, 0x81);
            Write(DataLow, 0x00);
            Assert.That(_board.Bus.DataRead(), Is.EqualTo(0x81));
        }
    }
}
