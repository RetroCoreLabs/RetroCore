//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.WesternDigital.SCSI.WD33C93;
using RetroCore.Devices.SCSI;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// The WD33C93A against its data sheet of December 1990 (section numbers in the tests), with a real
    /// disk of this library or a target that plays a script on the other end of the bus.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class WD33C93ATests
    {
        private const int ClockHz = 8_000_000;
        private const int Disk = 6;
        private const int BlockBytes = 512;

        private SCSIBus _bus = null!;
        private WD33C93A _chip = null!;
        private byte[] _media = null!;

        [OneTimeSetUp]
        public void RegisterDisks() => SCSIConfigurableHDDRegistration.Register();

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            _chip = new WD33C93A(_bus, ClockHz);
            _media = new byte[64 * BlockBytes];
            for (int i = 0; i < _media.Length; i++) _media[i] = (byte)(i * 7 + i / BlockBytes);
        }

        // ── Registers ───────────────────────────────────────────────────────

        [Test]
        public void Address_GoesUpAfterEachAccess_ButNotAtCommandDataAndStatus()
        {
            Start();
            _chip.Write(false, 0x03);
            for (int i = 0; i < 12; i++) _chip.Write(true, (byte)(0xA0 + i));
            Assert.That(Register(0x03), Is.EqualTo(0xA0), "first byte of the command block");
            Assert.That(Register(0x0E), Is.EqualTo(0xAB), "last byte of the command block");

            _chip.Write(false, 0x19);
            _chip.Read(true);
            _chip.Read(true);
            Assert.That(_chip.Peek(true), Is.EqualTo(_chip.PeekRegister(0x19)), "stays at the data register");
            Set(0x19, 0x5A);
            _chip.Write(false, 0x17);
            _chip.Read(true);
            _chip.Read(true);
            Assert.That(_chip.Peek(true), Is.EqualTo(_chip.PeekRegister(0x18)), "17 goes on to 18 and stays there");
        }

        [TestCase((byte)0x1A)]
        [TestCase((byte)0x1E)]
        public void RegisterThatDoesNotExist_ReadsFF(byte number)
        {
            _chip.Write(false, number);
            _chip.Write(true, 0x12);
            _chip.Write(false, number);
            Assert.That(_chip.Read(true), Is.EqualTo(0xFF));
        }

        // Section 6.3.1.
        [Test]
        public void HardwareReset_InterruptsWithStatusZero_AndKeepsRegisters1To15()
        {
            Start();
            Set(0x02, 0x55);
            Set(0x15, 0x06);
            Set(0x16, 0xE3);
            _chip.Reset();
            _bus.Run(10);
            Assert.That(_chip.InterruptRequest, Is.True);
            Assert.That(ReadStatus(), Is.EqualTo(0x00));
            Assert.That(_chip.InterruptRequest, Is.False, "the read of the status takes the interrupt away");
            Assert.That(Register(0x02), Is.EqualTo(0x55));
            Assert.That(Register(0x15), Is.EqualTo(0x06));
            Assert.That(Register(0x16), Is.EqualTo(0x03), "ER, ES and DSP go to 0");
            Assert.That(Register(0x00), Is.EqualTo(0x00));
        }

        // Section 6.3.2: status 1 tells that the advanced features are there.
        [TestCase((byte)0x07, (byte)0x00)]
        [TestCase((byte)0x0F, (byte)0x01)]
        public void ResetCommand_ClearsRegisters1To16_AndTellsOfAdvancedFeatures(byte ownId, byte status)
        {
            Start();
            Set(0x02, 0x55);
            Set(0x16, 0x80);
            Set(0x00, ownId);
            Command(0x00);
            _bus.Run(10);
            Assert.That(ReadStatus(), Is.EqualTo(status));
            Assert.That(Register(0x02), Is.EqualTo(0));
            Assert.That(Register(0x16), Is.EqualTo(0));
            Assert.That(Register(0x00), Is.EqualTo(ownId));
        }

        // Section 6.2.1, LCI.
        [Test]
        public void CommandWhileAnInterruptWaits_IsIgnored_AndLciSaysSo()
        {
            _bus.Run(10);
            Command(0x07);
            Assert.That(_chip.Read(false), Is.EqualTo(0xC0), "INT and LCI, not BSY");
            ReadStatus();
            Command(0x07);
            Assert.That(_chip.Read(false), Is.EqualTo(0x20), "BSY");
        }

        [TestCase((byte)0x20, TestName = "Transfer Info while not connected is invalid")]
        [TestCase((byte)0x15, TestName = "A target command is invalid")]
        [TestCase((byte)0x3F, TestName = "A command that does not exist is invalid")]
        public void InvalidCommand_Interrupts40(byte command)
        {
            Start();
            Command(command);
            Assert.That(WaitForStatus(100), Is.EqualTo(0x40));
        }

        // ── Selection ───────────────────────────────────────────────────────

        // Section 6.2.5: register = ms x MHz / 80. 25 at 8 MHz is 250 ms, 2,000,000 clocks. Before it
        // the bus is taken and after it the target has 200 us more: together less than 210 us.
        [Test]
        public void Select_NobodyAnswers_TimesOutAfterTheTimeInTheRegister()
        {
            Start();
            Set(0x02, 25);
            Set(0x15, 3);
            Command(0x06);
            _bus.Run(2_000_000);
            Assert.That(_chip.InterruptRequest, Is.False, "not before 250 ms");
            Assert.That(WaitForStatus(1_680), Is.EqualTo(0x42));
            Assert.That(_bus.ControlRead(), Is.EqualTo(0), "the bus is free again");
        }

        [Test]
        public void Select_TimeoutZero_WaitsUntilAbort()
        {
            Start();
            Set(0x15, 3);
            Command(0x07);
            _bus.Run(100_000_000);
            Assert.That(_chip.Read(false), Is.EqualTo(0x20), "still busy");
            Command(0x01);
            Assert.That(WaitForStatus(2_000), Is.EqualTo(0x22));
        }

        // Section 7.5.1 and the table of the 8x interrupts.
        [Test]
        public void SelectWithAtn_TellsOfTheSelection_AndThenOfTheMessageOutPhase()
        {
            Start();
            AddDisk();
            Set(0x02, 25);
            Set(0x15, Disk);
            Command(0x06);
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x11));
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x8E));
        }

        // ── Step by step, processor transfers ───────────────────────────────

        // INQUIRY one phase at a time with Transfer Info, as a driver without combined commands does.
        [Test]
        public void TransferInfo_RunsACommandPhaseByPhase()
        {
            Start();
            AddDisk();
            Set(0x02, 25);
            Set(0x15, Disk);
            Command(0x06);
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x11));
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x8E), "message out");

            SetCount(1);
            Command(0x20);
            Give(0x80);
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x1A), "done, command phase next");

            SetCount(6);
            Command(0x20);
            Give(0x12, 0, 0, 0, 36, 0);
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x19), "done, data in next");

            SetCount(36);
            Command(0x20);
            byte[] inquiry = Take(36);
            Assert.That(inquiry[0], Is.EqualTo(0), "a disk");
            Assert.That(System.Text.Encoding.ASCII.GetString(inquiry, 8, 5), Is.EqualTo("RETRO"));
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x1B), "done, status next");

            Command(0xA0);
            AssertTheByteComesBeforeTheInterrupt();
            Assert.That(Take(1)[0], Is.EqualTo(0), "good");
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x1F), "done, message in next");

            Command(0xA0);
            AssertTheByteComesBeforeTheInterrupt();
            Assert.That(Take(1)[0], Is.EqualTo(0), "command complete");
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x20), "paused with ACK held");
            _bus.Run(10_000);
            Assert.That(_chip.InterruptRequest, Is.False, "the target waits for ACK to go");

            Command(0x03);
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x85), "the target left");
        }

        // Section 6.2.16: the count holds what was not moved.
        [Test]
        public void TransferInfo_TargetEndsEarly_LeavesTheRestInTheCount()
        {
            Start();
            new ScriptedTarget(_bus, 2).Takes(SCSIControl.PhaseCommand, 6)
                .Sends(SCSIControl.PhaseDataIn, 1, 2, 3).Sends(SCSIControl.PhaseStatus, 0);
            Set(0x15, 2);
            Command(0x07);
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x11));
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x8A));
            SetCount(6);
            Command(0x20);
            Give(1, 2, 3, 4, 5, 6);
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x19));
            SetCount(0x10005);
            Command(0x20);
            _bus.Run(10_000);
            Assert.That(_chip.InterruptRequest, Is.False, "not before the buffer is empty");
            Assert.That(Take(3), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(WaitForStatus(1_000), Is.EqualTo(0x4B), "unexpected phase: status");
            Assert.That(Count(), Is.EqualTo(0x10002));
        }

        // ── Select-and-Transfer ─────────────────────────────────────────────

        [Test]
        public void SelectAndTransfer_ReadsABlockByDma_WithOneInterrupt()
        {
            Start();
            AddDisk();
            byte[] read = new byte[2 * BlockBytes];
            int moved = 0;
            _chip.OnDmaRequestChanged += up =>
            {
                while (_chip.DmaRequest && moved < read.Length) read[moved++] = _chip.ReadDma();
            };
            PrepareRead(5, 2);
            Command(0x08);
            Assert.That(WaitForStatus(100_000), Is.EqualTo(0x16));
            Assert.That(moved, Is.EqualTo(read.Length));
            Assert.That(read, Is.EqualTo(_media.AsSpan(5 * BlockBytes, read.Length).ToArray()));
            Assert.That(Register(0x0F), Is.EqualTo(0), "status byte: good");
            Assert.That(Register(0x10), Is.EqualTo(0x60), "command complete");
            Assert.That(Count(), Is.EqualTo(0));
            Assert.That(WaitForStatus(100), Is.EqualTo(0x85), "and one more when the bus is free");
        }

        [Test]
        public void SelectAndTransfer_WritesABlockByDma()
        {
            Start();
            AddDisk();
            int moved = 0;
            _chip.OnDmaRequestChanged += up =>
            {
                while (_chip.DmaRequest) _chip.WriteDma((byte)(0xC3 ^ moved++));
            };
            PrepareRead(9, 1);
            Set(0x03, 0x0A);
            Set(0x15, Disk);
            Command(0x08);
            Assert.That(WaitForStatus(100_000), Is.EqualTo(0x16));
            Assert.That(moved, Is.EqualTo(BlockBytes), "the chip asks for no more than the count");
            for (int i = 0; i < BlockBytes; i++) Assert.That(_media[9 * BlockBytes + i], Is.EqualTo((byte)(0xC3 ^ i)), "byte " + i);
            Assert.That(_media[10 * BlockBytes], Is.EqualTo(10), "the next block is as it was");
        }

        // Section 6.2.4, EDI: one interrupt, after the target has left.
        [Test]
        public void EndingDisconnect_HoldsTheInterruptUntilTheBusIsFree()
        {
            Start();
            new ScriptedTarget(_bus, 2) { LeavesAtEnd = false }.Takes(SCSIControl.PhaseCommand, 6)
                .Sends(SCSIControl.PhaseStatus, 0x08).Sends(SCSIControl.PhaseMessageIn, 0);
            Set(0x15, 2);
            Set(0x01, 0x08);
            Command(0x09);
            _bus.Run(100_000);
            Assert.That(_chip.InterruptRequest, Is.False);
            Assert.That(Register(0x10), Is.EqualTo(0x60));
            Assert.That(Register(0x0F), Is.EqualTo(0x08), "busy status");
        }

        [Test]
        public void SelectAndTransfer_NobodyAnswers_LeavesCommandPhaseZero()
        {
            Start();
            Set(0x02, 1);
            Set(0x15, 3);
            Set(0x10, 0x60);
            Command(0x08);
            Assert.That(WaitForStatus(100_000), Is.EqualTo(0x42));
            Assert.That(Register(0x10), Is.EqualTo(0));
        }

        // Section 7.6.1: 10000ttt, or 11000ttt with ER, and ATN away before the byte is taken.
        [TestCase((byte)0x00, (byte)0x85)]
        [TestCase((byte)0x80, (byte)0xC5)]
        public void Identify_CarriesTheUnitAndTheLeaveToDisconnect(byte sourceId, byte message)
        {
            Start();
            ScriptedTarget target = new ScriptedTarget(_bus, 2).Takes(SCSIControl.PhaseMessageOut, 1)
                .Takes(SCSIControl.PhaseCommand, 6).Sends(SCSIControl.PhaseStatus, 2).Sends(SCSIControl.PhaseMessageIn, 0);
            Set(0x15, 2);
            Set(0x16, sourceId);
            Set(0x0F, 5);
            Command(0x08);
            Assert.That(WaitForStatus(10_000), Is.EqualTo(0x16));
            Assert.That(target.Received[0], Is.EqualTo(message));
            Assert.That(target.Attention[0], Is.False);
            Assert.That(Register(0x0F), Is.EqualTo(2), "check condition");
        }

        // Sections 6.2.3 and 7.3.2.
        [TestCase((byte)0x07, (byte)0x25, 10)]
        [TestCase((byte)0x07, (byte)0xA8, 12)]
        [TestCase((byte)0x07, (byte)0xC0, 6)]
        [TestCase((byte)0x0F, (byte)0xC0, 9)]
        public void CommandBlock_HasTheLengthOfItsGroup(byte ownId, byte first, int length)
        {
            Start(ownId);
            ScriptedTarget target = new ScriptedTarget(_bus, 2).Takes(SCSIControl.PhaseCommand, length)
                .Sends(SCSIControl.PhaseStatus, 0).Sends(SCSIControl.PhaseMessageIn, 0);
            Set(0x00, 9);
            Set(0x15, 2);
            Set(0x03, first);
            for (int i = 1; i < 12; i++) Set(0x03 + i, (byte)i);
            Command(0x09);
            Assert.That(WaitForStatus(10_000), Is.EqualTo(0x16));
            Assert.That(target.Received[0], Is.EqualTo(first));
            Assert.That(target.Received[length - 1], Is.EqualTo(length - 1));
        }

        // The target gives fewer bytes than the count. The host puts the phase to $46 and goes on.
        [Test]
        public void StatusWithBytesLeft_StopsTheCommand_AndItResumesAt46()
        {
            Start();
            new ScriptedTarget(_bus, 2).Takes(SCSIControl.PhaseCommand, 6).Sends(SCSIControl.PhaseDataIn, 7)
                .Sends(SCSIControl.PhaseStatus, 2).Sends(SCSIControl.PhaseMessageIn, 0);
            Set(0x15, 2);
            SetCount(4);
            Command(0x09);
            Assert.That(Take(1)[0], Is.EqualTo(7));
            Assert.That(WaitForStatus(10_000), Is.EqualTo(0x4B));
            Assert.That(Count(), Is.EqualTo(3));
            Set(0x10, 0x46);
            Command(0x09);
            Assert.That(WaitForStatus(10_000), Is.EqualTo(0x16));
            Assert.That(Register(0x0F), Is.EqualTo(2));
        }

        // Section 7.3.3: only the advanced features look at the direction bit.
        [TestCase((byte)0x07, (byte)0x16)]
        [TestCase((byte)0x0F, (byte)0x49)]
        public void WrongDataDirection_IsAnUnexpectedPhase_WithAdvancedFeatures(byte ownId, byte status)
        {
            Start(ownId);
            new ScriptedTarget(_bus, 2).Takes(SCSIControl.PhaseCommand, 6).Sends(SCSIControl.PhaseDataIn, 7)
                .Sends(SCSIControl.PhaseStatus, 0).Sends(SCSIControl.PhaseMessageIn, 0);
            Set(0x15, 2);
            SetCount(1);
            Command(0x09);
            _bus.Run(5_000);
            if (status == 0x16) Take(1);
            Assert.That(WaitForStatus(10_000), Is.EqualTo(status));
        }

        [Test]
        public void SaveDataPointerAndDisconnect_AreToldToTheHost()
        {
            Start();
            new ScriptedTarget(_bus, 2).Takes(SCSIControl.PhaseCommand, 6).Sends(SCSIControl.PhaseMessageIn, 2, 4);
            Set(0x15, 2);
            Set(0x01, 0x04);
            SetCount(512);
            Command(0x09);
            Assert.That(WaitForStatus(10_000), Is.EqualTo(0x21));
            Assert.That(Register(0x10), Is.EqualTo(0x41));
            Command(0x09);
            Assert.That(WaitForStatus(10_000), Is.EqualTo(0x85));
            Assert.That(Register(0x10), Is.EqualTo(0x43));
            Assert.That(Count(), Is.EqualTo(512));
        }

        [Test]
        public void UnknownMessage_IsLeftInTheDataRegister_WithAckHeld()
        {
            Start();
            new ScriptedTarget(_bus, 2).Takes(SCSIControl.PhaseCommand, 6).Sends(SCSIControl.PhaseMessageIn, 7);
            Set(0x15, 2);
            Command(0x09);
            Assert.That(WaitForStatus(10_000), Is.EqualTo(0x4F));
            Assert.That(_chip.Read(false) & 1, Is.EqualTo(1), "DBR");
            Assert.That(Take(1)[0], Is.EqualTo(7));
            Assert.That((SCSIControl)_bus.ControlRead() & SCSIControl.Acknowledge, Is.EqualTo(SCSIControl.Acknowledge));
        }

        [Test]
        public void TargetGoesAway_EndsTheCommandWith41()
        {
            Start();
            new ScriptedTarget(_bus, 2).Takes(SCSIControl.PhaseCommand, 6).Sends(SCSIControl.PhaseDataIn, 1);
            Set(0x15, 2);
            SetCount(512);
            Command(0x09);
            Take(1);
            Assert.That(WaitForStatus(10_000), Is.EqualTo(0x41));
            Assert.That(Count(), Is.EqualTo(511));
        }

        // Section 6.2.15: with 0 in the register 8 cycles of 1 / (2 x 8 MHz / 2) = 1 us, 8 clocks, a byte.
        // With the value 2, 2 cycles.
        [TestCase((byte)0x00, 8)]
        [TestCase((byte)0x20, 2)]
        public void BytesComeAtTheTransferPeriod(byte period, int clocksPerByte)
        {
            Start();
            _bus.ZeroWaits = true;
            AddDisk();
            int moved = 0;
            _chip.OnDmaRequestChanged += up =>
            {
                while (_chip.DmaRequest)
                {
                    _chip.ReadDma();
                    moved++;
                }
            };
            Set(0x11, period);
            PrepareRead(0, 8);
            Command(0x08);
            while (moved == 0) _bus.Run(1);
            int first = moved;
            _bus.Run(1000 * clocksPerByte);
            Assert.That(moved - first, Is.EqualTo(1000));
        }

        [Test]
        public void IdleChip_NeedsNoClocks()
        {
            Start();
            _bus.Run(1);
            Assert.That(_bus.ClocksUntilWork(), Is.EqualTo(long.MaxValue));
            Set(0x02, 1);
            Command(0x07);
            Assert.That(_bus.ClocksUntilWork(), Is.EqualTo(0));
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private void Start(byte ownId = 0x07)
        {
            _bus.Run(10);
            ReadStatus();
            Set(0x00, ownId);
            Command(0x00);
            _bus.Run(10);
            ReadStatus();
        }

        private void AddDisk()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 2,
                Heads = 2,
                SectorsPerTrack = 16,
                SectorBytes = BlockBytes,
                Vendor = "RETRO",
                Product = "TEST",
                Revision = "1.0",
                ScsiVersion = 1,
                ResponseFormat = 1,
                UnitAttention = false
            };
            SCSIFullDevice disk = SCSIDeviceFactory.Create(_bus, Disk, ClockHz, config);
            disk.BlockReadCallback = (controller, unit, offset, length) => _media.AsSpan((int)offset, length).ToArray();
            disk.BlockWriteCallback = (controller, unit, offset, data) => data.CopyTo(_media, (int)offset);
            disk.IsMountedCallback = (controller, unit) => true;
            disk.DeviceInfoCallback = (controller, unit) => new DeviceInfo { FilePath = "memory", Size = _media.Length };
            disk.DeviceStart();
        }

        // READ(6) with DMA, one byte a request.
        private void PrepareRead(int block, int blocks)
        {
            Set(0x01, 0x80);
            Set(0x02, 25);
            Set(0x03, 0x08);
            Set(0x04, 0);
            Set(0x05, 0);
            Set(0x06, (byte)block);
            Set(0x07, (byte)blocks);
            Set(0x08, 0);
            Set(0x0F, 0);
            Set(0x15, Disk | 0x40);
            SetCount(blocks * BlockBytes);
        }

        private void Set(int number, byte value)
        {
            _chip.Write(false, (byte)number);
            _chip.Write(true, value);
        }

        private byte Register(int number)
        {
            _chip.Write(false, (byte)number);
            return _chip.Read(true);
        }

        private void SetCount(int count)
        {
            Set(0x12, (byte)(count >> 16));
            Set(0x13, (byte)(count >> 8));
            Set(0x14, (byte)count);
        }

        private int Count() => Register(0x12) << 16 | Register(0x13) << 8 | Register(0x14);

        private void Command(byte command) => Set(0x18, command);

        private byte ReadStatus() => Register(0x17);

        private byte WaitForStatus(int clocks)
        {
            for (int i = 0; i < clocks && !_chip.InterruptRequest; i++) _bus.Run(1);
            Assert.That(_chip.InterruptRequest, Is.True, "no interrupt in " + clocks + " clocks");
            return ReadStatus();
        }

        private void WaitForData()
        {
            for (int i = 0; i < 100_000 && (_chip.Read(false) & 1) == 0; i++) _bus.Run(1);
            Assert.That(_chip.Read(false) & 1, Is.EqualTo(1), "DBR never came");
        }

        private void Give(params byte[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                WaitForData();
                Set(0x19, values[i]);
            }
        }

        // Boot ROM 6.0 of the A590 gives up when it sees the interrupt before the byte.
        private void AssertTheByteComesBeforeTheInterrupt()
        {
            _bus.Run(10_000);
            Assert.That(_chip.Read(false) & 0x81, Is.EqualTo(0x01), "DBR without INT");
        }

        private byte[] Take(int count)
        {
            byte[] values = new byte[count];
            for (int i = 0; i < count; i++)
            {
                WaitForData();
                values[i] = Register(0x19);
            }
            return values;
        }
    }
}
