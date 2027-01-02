//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86).
//   "page" in this file is the printed page number of that manual.
//

using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Every register bit of the NCR 5380, read and written through the chip's registers, with
    /// a second device on the bus to see and to make the line levels (section 6, pages 10 to 17).
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380RegisterTests
    {
        private Ncr5380Bench _b = null!;

        /// <summary>
        /// A new chip on a new bus for every test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _b = new Ncr5380Bench();
        }

        /// <summary>
        /// Page 10: Output Data holds the byte; page 12: it reaches the data lines only with
        /// ASSERT DATA BUS.
        /// </summary>
        [Test]
        public void OutputData_ReachesTheBus_OnlyWithAssertDataBus()
        {
            _b.Write(Ncr5380Bench.Data, 0x5A);
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00), "drivers off");
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            Assert.That(_b.Other.BusData, Is.EqualTo(0x5A), "drivers on");
            _b.Write(Ncr5380Bench.Data, 0xA5);
            Assert.That(_b.Other.BusData, Is.EqualTo(0xA5), "a new byte while the drivers are on");
            _b.Write(Ncr5380Bench.Icr, 0);
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00), "drivers off again");
        }

        /// <summary>
        /// Page 10: Current SCSI Data reads the active data bus, whoever drives it.
        /// </summary>
        [Test]
        public void CurrentData_ReadsWhatAnotherDeviceDrives()
        {
            _b.Other.PutData(0xC3);
            Assert.That(_b.Read(Ncr5380Bench.Data), Is.EqualTo(0xC3));
            _b.Other.PutData(0x00);
            Assert.That(_b.Read(Ncr5380Bench.Data), Is.EqualTo(0x00), "not latched");
        }

        /// <summary>
        /// Page 12: as initiator the data drivers are on only while the received I/O is false.
        /// </summary>
        [Test]
        public void DataDrivers_AsInitiator_AreOffWhileIoIsTrue()
        {
            _b.Write(Ncr5380Bench.Data, 0x5A);
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Input);
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00), "I/O true: off, though the phase matches");
            _b.Write(Ncr5380Bench.Tcr, 0);
            _b.Other.Drive(SCSIControl.Busy);
            Assert.That(_b.Other.BusData, Is.EqualTo(0x5A), "I/O false and phase match: on");
        }

        /// <summary>
        /// Page 12: as initiator the data drivers are on only while the phase lines match Target
        /// Command. Page 22: a mismatch takes the chip's data off the bus.
        /// </summary>
        [Test]
        public void DataDrivers_AsInitiator_AreOffAtAPhaseMismatch()
        {
            _b.Write(Ncr5380Bench.Data, 0x5A);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            Assert.That(_b.Other.BusData, Is.EqualTo(0x5A));
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Control);
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00), "bus says COMMAND, Target Command says DATA OUT");
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrCd);
            Assert.That(_b.Other.BusData, Is.EqualTo(0x5A), "match again");
        }

        /// <summary>
        /// Page 12: the I/O and phase conditions are those of an initiator; with TARGETMODE the
        /// bit alone turns the drivers on.
        /// </summary>
        [Test]
        public void DataDrivers_InTargetMode_NeedOnlyTheBit()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget);
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            _b.Write(Ncr5380Bench.Data, 0x77);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            Assert.That(_b.Line(SCSIControl.Input), Is.True, "the chip drives I/O itself");
            Assert.That(_b.Other.BusData, Is.EqualTo(0x77));
        }

        /// <summary>
        /// Page 12: each of the bits 0 to 4 and bit 7 of Initiator Command reads back as written.
        /// </summary>
        /// <param name="bit">
        /// The bit as a mask.
        /// </param>
        [TestCase(Ncr5380Bits.IcrDataBus)]
        [TestCase(Ncr5380Bits.IcrAtn)]
        [TestCase(Ncr5380Bits.IcrSel)]
        [TestCase(Ncr5380Bits.IcrBsy)]
        [TestCase(Ncr5380Bits.IcrAck)]
        public void InitiatorCommand_LineBit_ReadsBackAsWritten(int bit)
        {
            _b.Write(Ncr5380Bench.Icr, bit);
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(bit));
            _b.Write(Ncr5380Bench.Icr, 0);
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(0));
        }

        /// <summary>
        /// Page 12: ASSERT BSY, ASSERT SEL, ASSERT ATN and ASSERT ACK put their line on the bus,
        /// and writing 0 takes it off.
        /// </summary>
        /// <param name="bit">
        /// The bit as a mask.
        /// </param>
        /// <param name="line">
        /// The bus line of that bit.
        /// </param>
        [TestCase(Ncr5380Bits.IcrBsy, SCSIControl.Busy)]
        [TestCase(Ncr5380Bits.IcrSel, SCSIControl.Select)]
        [TestCase(Ncr5380Bits.IcrAtn, SCSIControl.Attention)]
        [TestCase(Ncr5380Bits.IcrAck, SCSIControl.Acknowledge)]
        public void InitiatorCommand_LineBit_DrivesItsLine(int bit, SCSIControl line)
        {
            _b.Write(Ncr5380Bench.Icr, bit);
            Assert.That(_b.Other.BusLines, Is.EqualTo(line), "this line and no other");
            _b.Write(Ncr5380Bench.Icr, 0);
            Assert.That(_b.Other.BusLines, Is.EqualTo((SCSIControl)0));
        }

        /// <summary>
        /// Pages 12 and 13: ACK and ATN are asserted only while TARGETMODE is false. The bit
        /// still reads back.
        /// </summary>
        /// <param name="bit">
        /// The bit as a mask.
        /// </param>
        /// <param name="line">
        /// The bus line of that bit.
        /// </param>
        [TestCase(Ncr5380Bits.IcrAtn, SCSIControl.Attention)]
        [TestCase(Ncr5380Bits.IcrAck, SCSIControl.Acknowledge)]
        public void InitiatorCommand_AckAndAtn_AreNotDrivenInTargetMode(int bit, SCSIControl line)
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget);
            _b.Write(Ncr5380Bench.Icr, bit);
            Assert.That(_b.Line(line), Is.False);
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(bit), "the register reflects the bit");
            _b.Write(Ncr5380Bench.Mode, 0);
            Assert.That(_b.Line(line), Is.True, "target mode off: driven");
        }

        /// <summary>
        /// Page 12: bit 5 is DIFF ENBL when written and means nothing on the 5380; when read it is LA.
        /// </summary>
        /// <remarks>
        /// Bit 6 is TEST MODE when written and AIP when read. Neither reads back.
        /// </remarks>
        [Test]
        public void InitiatorCommand_Bits5And6_DoNotReadBack()
        {
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrLa);
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(0), "no LA without arbitration");
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest);
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(0), "no AIP without arbitration");
        }

        /// <summary>
        /// Page 12: TEST MODE disables all output drivers; resetting the bit returns the part to
        /// normal operation.
        /// </summary>
        [Test]
        public void TestMode_TurnsAllDriversOff_AndBackOn()
        {
            int lines = Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrSel | Ncr5380Bits.IcrAtn | Ncr5380Bits.IcrAck | Ncr5380Bits.IcrDataBus;
            _b.Write(Ncr5380Bench.Data, 0xFF);
            _b.Write(Ncr5380Bench.Icr, lines);
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Busy | SCSIControl.Select | SCSIControl.Attention | SCSIControl.Acknowledge));
            Assert.That(_b.Other.BusData, Is.EqualTo(0xFF));

            _b.Write(Ncr5380Bench.Icr, lines | Ncr5380Bits.IcrAipOrTest);
            Assert.That(_b.Other.BusLines, Is.EqualTo((SCSIControl)0), "test mode: nothing driven");
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00));
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(lines), "the line bits are still stored");

            _b.Write(Ncr5380Bench.Icr, lines);
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Busy | SCSIControl.Select | SCSIControl.Attention | SCSIControl.Acknowledge), "normal again");
            Assert.That(_b.Other.BusData, Is.EqualTo(0xFF));
        }

        /// <summary>
        /// Page 12: TEST MODE also keeps the target lines and RST off the bus ("all output
        /// drivers").
        /// </summary>
        [Test]
        public void TestMode_AlsoTurnsTheTargetLinesOff()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget);
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo | Ncr5380Bits.TcrCd | Ncr5380Bits.TcrMsg | Ncr5380Bits.TcrReq);
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Input | SCSIControl.Control | SCSIControl.Message | SCSIControl.Request));
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest);
            Assert.That(_b.Other.BusLines, Is.EqualTo((SCSIControl)0));
        }

        /// <summary>
        /// Page 13: the Mode register "may be read to check the value of these internal control
        /// bits". DMA MODE is left out here: it needs BSY (page 14).
        /// </summary>
        /// <param name="bit">
        /// The bit as a mask.
        /// </param>
        [TestCase(Ncr5380Bits.ModeEopInterrupt)]
        [TestCase(Ncr5380Bits.ModeParityInterrupt)]
        [TestCase(Ncr5380Bits.ModeParityCheck)]
        [TestCase(Ncr5380Bits.ModeTarget)]
        [TestCase(Ncr5380Bits.ModeBlock)]
        public void Mode_Bit_ReadsBackAsWritten(int bit)
        {
            _b.Write(Ncr5380Bench.Mode, bit);
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(bit));
            _b.Write(Ncr5380Bench.Mode, 0);
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(0));
        }

        /// <summary>
        /// Page 13: ARBITRATE and MONITOR BUSY read back too. They are tested with BSY held by
        /// the other device, so that neither starts anything.
        /// </summary>
        /// <param name="bit">
        /// The bit as a mask.
        /// </param>
        [TestCase(Ncr5380Bits.ModeArbitrate)]
        [TestCase(Ncr5380Bits.ModeMonitorBusy)]
        [TestCase(Ncr5380Bits.ModeDma)]
        public void Mode_BitThatWatchesBsy_ReadsBackWhileBsyIsTrue(int bit)
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, bit);
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(bit));
            _b.Write(Ncr5380Bench.Mode, 0);
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(0));
        }

        /// <summary>
        /// Page 14, the note under DMA MODE: "BSY must be active in order to set the DMA Mode
        /// bit."
        /// </summary>
        [Test]
        public void Mode_DmaMode_IsSetOnlyWhileBsyIsActive()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            Assert.That(_b.Read(Ncr5380Bench.Mode) & Ncr5380Bits.ModeDma, Is.EqualTo(0), "BSY false: not set");
            Assert.That(_b.Chip.IsDmaModeActive, Is.False);

            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            Assert.That(_b.Read(Ncr5380Bench.Mode) & Ncr5380Bits.ModeDma, Is.EqualTo(Ncr5380Bits.ModeDma), "BSY true: set");
            Assert.That(_b.Chip.IsDmaModeActive, Is.True);

            _b.Other.Drive(0);
            Assert.That(_b.Chip.IsDmaModeActive, Is.True, "BSY going false later does not clear it without MONITOR BUSY");
        }

        /// <summary>
        /// Page 14: the four bits of Target Command read back as written.
        /// </summary>
        /// <param name="bit">
        /// The bit as a mask.
        /// </param>
        [TestCase(Ncr5380Bits.TcrIo)]
        [TestCase(Ncr5380Bits.TcrCd)]
        [TestCase(Ncr5380Bits.TcrMsg)]
        [TestCase(Ncr5380Bits.TcrReq)]
        public void TargetCommand_Bit_ReadsBackAsWritten(int bit)
        {
            _b.Write(Ncr5380Bench.Tcr, bit);
            Assert.That(_b.Read(Ncr5380Bench.Tcr), Is.EqualTo(bit));
            _b.Write(Ncr5380Bench.Tcr, 0);
            Assert.That(_b.Read(Ncr5380Bench.Tcr), Is.EqualTo(0));
        }

        /// <summary>
        /// Pages 13 and 14: C/D, I/O, MSG and REQ are asserted from Target Command only while
        /// TARGETMODE is set.
        /// </summary>
        /// <param name="bit">
        /// The bit as a mask.
        /// </param>
        /// <param name="line">
        /// The bus line of that bit.
        /// </param>
        [TestCase(Ncr5380Bits.TcrIo, SCSIControl.Input)]
        [TestCase(Ncr5380Bits.TcrCd, SCSIControl.Control)]
        [TestCase(Ncr5380Bits.TcrMsg, SCSIControl.Message)]
        [TestCase(Ncr5380Bits.TcrReq, SCSIControl.Request)]
        public void TargetCommand_Bit_DrivesItsLine_OnlyInTargetMode(int bit, SCSIControl line)
        {
            _b.Write(Ncr5380Bench.Tcr, bit);
            Assert.That(_b.Other.BusLines, Is.EqualTo((SCSIControl)0), "initiator: not driven");
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget);
            Assert.That(_b.Other.BusLines, Is.EqualTo(line), "target mode: this line and no other");
            _b.Write(Ncr5380Bench.Tcr, 0);
            Assert.That(_b.Other.BusLines, Is.EqualTo((SCSIControl)0));
        }

        /// <summary>
        /// Page 14: the NCR 5380 has no LAST BYTE SENT bit; bit 7 of Target Command cannot be
        /// set by a write.
        /// </summary>
        [Test]
        public void TargetCommand_Bit7_CannotBeWritten()
        {
            _b.Write(Ncr5380Bench.Tcr, 0x80);
            Assert.That(_b.Read(Ncr5380Bench.Tcr) & 0x80, Is.EqualTo(0));
        }

        /// <summary>
        /// Page 15: each bit of Current SCSI Bus Status shows its bus line as it is now.
        /// </summary>
        /// <param name="line">
        /// The line the other device drives.
        /// </param>
        /// <param name="bit">
        /// The register bit of that line.
        /// </param>
        [TestCase(SCSIControl.Busy, Ncr5380Bits.StatusBsy)]
        [TestCase(SCSIControl.Request, Ncr5380Bits.StatusReq)]
        [TestCase(SCSIControl.Message, Ncr5380Bits.StatusMsg)]
        [TestCase(SCSIControl.Control, Ncr5380Bits.StatusCd)]
        [TestCase(SCSIControl.Input, Ncr5380Bits.StatusIo)]
        [TestCase(SCSIControl.Select, Ncr5380Bits.StatusSel)]
        [TestCase(SCSIControl.Reset, Ncr5380Bits.StatusRst)]
        public void BusStatus_Bit_FollowsItsLine(SCSIControl line, int bit)
        {
            Assert.That(_b.Read(Ncr5380Bench.Status), Is.EqualTo(0), "free bus");
            _b.Other.Drive(line);
            Assert.That(_b.Read(Ncr5380Bench.Status), Is.EqualTo(bit), "this bit and no other");
            _b.Other.Drive(0);
            Assert.That(_b.Read(Ncr5380Bench.Status), Is.EqualTo(0), "not latched");
        }

        /// <summary>
        /// Page 16: bits 1 and 0 of Bus and Status show ATN and ACK as they are now.
        /// </summary>
        /// <param name="line">
        /// The line the other device drives.
        /// </param>
        /// <param name="bit">
        /// The register bit of that line.
        /// </param>
        [TestCase(SCSIControl.Attention, Ncr5380Bits.BasAtn)]
        [TestCase(SCSIControl.Acknowledge, Ncr5380Bits.BasAck)]
        public void BusAndStatus_AtnAndAck_FollowTheirLines(SCSIControl line, int bit)
        {
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, bit), Is.False);
            _b.Other.Drive(line);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, bit), Is.True);
            _b.Other.Drive(0);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, bit), Is.False);
        }

        /// <summary>
        /// Page 16: PHASE MATCH is 1 exactly when MSG, C/D and I/O on the bus equal the three
        /// low bits of Target Command. All 64 pairs.
        /// </summary>
        [Test]
        public void BusAndStatus_PhaseMatch_IsEqualityOfAllThreeLines()
        {
            for (int bus = 0; bus < 8; bus++)
            {
                SCSIControl lines = 0;
                if ((bus & 1) != 0) lines |= SCSIControl.Input;
                if ((bus & 2) != 0) lines |= SCSIControl.Control;
                if ((bus & 4) != 0) lines |= SCSIControl.Message;
                _b.Other.Drive(lines);
                for (int expected = 0; expected < 8; expected++)
                {
                    _b.Write(Ncr5380Bench.Tcr, expected);
                    Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasPhaseMatch), Is.EqualTo(bus == expected), "bus phase " + bus + ", Target Command " + expected);
                }
            }
        }

        /// <summary>
        /// Page 15: Select Enable is write-only; address 4 reads the bus status, not the byte
        /// written.
        /// </summary>
        [Test]
        public void SelectEnable_IsWriteOnly()
        {
            _b.Write(Ncr5380Bench.Status, 0xFF);
            Assert.That(_b.Read(Ncr5380Bench.Status), Is.EqualTo(0));
        }

        /// <summary>
        /// Page 17: reading address 7 resets the INTERRUPT REQUEST bit, and with it the IRQ pin
        /// (page 19). Page 16: bit 4 of Bus and Status reflects the pin.
        /// </summary>
        [Test]
        public void ResetParityInterrupts_Read_ClearsTheInterrupt()
        {
            _b.Other.Drive(SCSIControl.Reset);
            _b.Other.Drive(0);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasIrq), Is.True);

            _b.Read(Ncr5380Bench.ResetIrq);
            Assert.That(_b.Irq, Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasIrq), Is.False);
        }

        /// <summary>
        /// A look that must change nothing (the debugger, the register window) does not clear
        /// the interrupt at address 7. This is a rule of the program, not of the manual.
        /// </summary>
        [Test]
        public void Peek_OfAddress7_ClearsNothing()
        {
            _b.Other.Drive(SCSIControl.Reset);
            _b.Other.Drive(0);
            _b.Chip.ReadRegister(Ncr5380Bench.ResetIrq, peek: true);
            _b.Chip.PeekByte(7);
            Assert.That(_b.Irq, Is.True);
            _b.Chip.ReadByte(7);
            Assert.That(_b.Irq, Is.False, "the real read clears it");
        }

        /// <summary>
        /// Page 16: the start registers need DMA MODE. Without it a write to address 5 starts
        /// nothing.
        /// </summary>
        [Test]
        public void StartDmaSend_WithoutDmaMode_MakesNoRequest()
        {
            _b.TargetHoldsBus(0);
            _b.Write(Ncr5380Bench.BusAndStatus, 0);
            Assert.That(_b.Drq, Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasDrq), Is.False);
        }

        /// <summary>
        /// The chip as a memory device: eight addresses from its start address, each the register
        /// of its number (page 10).
        /// </summary>
        [Test]
        public void MemoryWindow_MapsEightRegisters()
        {
            Ncr5380Bench bench = new Ncr5380Bench();
            bench.Chip.SetAddressRange(0x1000, 0x1007);
            Assert.That(bench.Chip.Size, Is.EqualTo(NCR5380SCSI.Window));
            Assert.That(bench.Chip.IsMappedAddress(0x1007), Is.True);
            Assert.That(bench.Chip.IsMappedAddress(0x1008), Is.False);
            bench.Chip.WriteByte(0x1003, Ncr5380Bits.TcrCd);
            Assert.That(bench.Chip.ReadByte(0x1003), Is.EqualTo(Ncr5380Bits.TcrCd));
            Assert.That(bench.Read(Ncr5380Bench.Tcr), Is.EqualTo(Ncr5380Bits.TcrCd));
        }

        /// <summary>
        /// The chip answers on a system bus: a write and a read through the bus reach the
        /// registers of page 10.
        /// </summary>
        [Test]
        public void SystemBus_ReachesTheRegisters()
        {
            const uint Base = 0xFF8000;
            SCSIBus scsi = new SCSIBus();
            NCR5380SCSI chip = new NCR5380SCSI(scsi, 7, 0, startAddress: Base);
            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(chip);

            bus.WriteMemory(Base + Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            bus.WriteMemory(Base + Ncr5380Bench.Data, 0x5A);
            Assert.That(bus.ReadMemory(Base + Ncr5380Bench.Data), Is.EqualTo(0x5A));
            Assert.That(chip.StartAddress, Is.EqualTo(Base));
            Assert.That(chip.EndAddress, Is.EqualTo(Base + 7));
        }
    }
}
