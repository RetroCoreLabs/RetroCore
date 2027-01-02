//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behaviour of the NCR 53C90 SCSI controller: register and command values, interrupts, and the chip on a bus
// with a hard disk (SCSIConfigurableHDD) whose data lie in memory.

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;
using RetroCore.Devices.SCSI;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    [TestFixture]
    [Category("SCSI")]
    public class NCR53C90Tests
    {
        const int ClockSpeed = 25_000_000; // 25 MHz
        const byte OwnId = 7;     // controller SCSI ID
        const byte TargetId = 0;  // target device SCSI ID

        NCR53C90 _ncr = null!;
        SCSIBus _bus = null!;
        SCSIConfigurableHDD _hdd = null!;
        InMemoryBackend _backend = null!;

        bool _irqState;
        bool _drqState;
        int _irqCount;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // Belt-and-braces target factory registration (module
            // initializer may not have run yet under some runners).
            SCSIConfigurableHDDRegistration.Register();
        }

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            _ncr = new NCR53C90(_bus, OwnId, ClockSpeed);
            _ncr.OnInterruptChanged += OnIrqChanged;
            _ncr.OnDmaRequestChanged += OnDrqChanged;

            SCSIDeviceConfig cfg = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 8,
                Heads = 4,
                SectorsPerTrack = 4,
                SectorBytes = 512,
                Vendor = "HCL",
                Product = "NCR53C90Test",
                Revision = "1.00",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                RotationRateRPM = 3600,
                ByteTransferNs = 100,
                SeekTimeMs = 0
            };

            _backend = new InMemoryBackend(8 * 4 * 4 * 512);
            _hdd = (SCSIConfigurableHDD)SCSIDeviceFactory.Create(_bus, TargetId, ClockSpeed, cfg);
            _hdd.ControllerId = "scsi0";
            _hdd.DeviceUnit = 0;
            _backend.WireTo(_hdd);
            _hdd.DeviceStart();

            _irqState = false;
            _drqState = false;
            _irqCount = 0;
        }

        // ─────────────────────────────────────────────────────────────────
        // Enum value verification — the bit positions of the data sheet
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Enums")]
        public void StatusFlags_TransferCountZero_IsBit4()
        {
            Assert.That((byte)StatusFlags.TransferCountZero, Is.EqualTo(0x10));
        }

        [Test]
        [Category("Enums")]
        public void StatusFlags_TransferComplete_IsBit3()
        {
            Assert.That((byte)StatusFlags.TransferComplete, Is.EqualTo(0x08));
        }

        [Test]
        [Category("Enums")]
        public void StatusFlags_GrossError_IsBit6()
        {
            Assert.That((byte)StatusFlags.GrossError, Is.EqualTo(0x40));
        }

        [Test]
        [Category("Enums")]
        public void StatusFlags_ParityError_IsBit5()
        {
            Assert.That((byte)StatusFlags.ParityError, Is.EqualTo(0x20));
        }

        [Test]
        [Category("Enums")]
        public void InterruptFlags_HaveTheBitsOfTheDataSheet()
        {
            Assert.That((byte)InterruptFlags.Selected, Is.EqualTo(0x01));
            Assert.That((byte)InterruptFlags.SelectedWithATN, Is.EqualTo(0x02));
            Assert.That((byte)InterruptFlags.Reselected, Is.EqualTo(0x04));
            Assert.That((byte)InterruptFlags.FunctionComplete, Is.EqualTo(0x08));
            Assert.That((byte)InterruptFlags.BusService, Is.EqualTo(0x10));
            Assert.That((byte)InterruptFlags.Disconnect, Is.EqualTo(0x20));
            Assert.That((byte)InterruptFlags.IllegalCommand, Is.EqualTo(0x40));
            Assert.That((byte)InterruptFlags.SCSIReset, Is.EqualTo(0x80));
        }

        [Test]
        [Category("Enums")]
        public void CommandCodes_AreThoseOfTheDataSheet()
        {
            Assert.That((byte)CommandCode.NOP, Is.EqualTo(0x00));
            Assert.That((byte)CommandCode.FlushFIFO, Is.EqualTo(0x01));
            Assert.That((byte)CommandCode.ResetChip, Is.EqualTo(0x02));
            Assert.That((byte)CommandCode.ResetSCSIBus, Is.EqualTo(0x03));
            Assert.That((byte)CommandCode.Reselect, Is.EqualTo(0x40));
            Assert.That((byte)CommandCode.SelectWithoutATN, Is.EqualTo(0x41));
            Assert.That((byte)CommandCode.SelectWithATN, Is.EqualTo(0x42));
            Assert.That((byte)CommandCode.SelectWithATNAndStop, Is.EqualTo(0x43));
            Assert.That((byte)CommandCode.EnableSelectionReselection, Is.EqualTo(0x44));
            Assert.That((byte)CommandCode.DisableSelectionReselection, Is.EqualTo(0x45));
            Assert.That((byte)CommandCode.TransferInfo, Is.EqualTo(0x10));
            Assert.That((byte)CommandCode.InitiatorCommandComplete, Is.EqualTo(0x11));
            Assert.That((byte)CommandCode.MessageAccepted, Is.EqualTo(0x12));
            Assert.That((byte)CommandCode.TransferPad, Is.EqualTo(0x18));
            Assert.That((byte)CommandCode.SetATN, Is.EqualTo(0x1A));
            Assert.That((byte)CommandCode.ResetATN, Is.EqualTo(0x1B));
        }

        // ─────────────────────────────────────────────────────────────────
        // Reset
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Reset")]
        public void PowerOn_DefaultState()
        {
            byte status = _ncr.Read(4);
            Assert.That(status & 0xF8, Is.EqualTo(0));

            byte seq = _ncr.Read(6);
            Assert.That(seq, Is.EqualTo(0));

            byte fifoFlags = _ncr.Read(7);
            Assert.That(fifoFlags, Is.EqualTo(0));

            byte config = _ncr.Read(8);
            Assert.That(config, Is.EqualTo(0));
        }

        [Test]
        [Category("Reset")]
        public void ResetChipCommand_ClearsState()
        {
            _ncr.Write(2, 0xAA);
            _ncr.Write(2, 0xBB);
            Assert.That(_ncr.Read(7), Is.GreaterThan(0));

            _ncr.Write(3, (byte)CommandCode.ResetChip);
            ClockBus(100);

            Assert.That(_ncr.Read(7), Is.EqualTo(0));
            Assert.That(_ncr.Read(4) & 0xF8, Is.EqualTo(0));
        }

        [Test]
        [Category("ChipBrowser")]
        public void ChipRegisterMap_DeclaresRegisterAddressEnum()
        {
            RetroCore.Abstractions.Chips.ChipRegisterMapAttribute? map =
                (RetroCore.Abstractions.Chips.ChipRegisterMapAttribute?)
                System.Attribute.GetCustomAttribute(typeof(NCR53C90),
                    typeof(RetroCore.Abstractions.Chips.ChipRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "NCR53C90 must declare [ChipRegisterMap]");
            Assert.That(map!.RegisterEnum, Is.EqualTo(typeof(Ncr53C90Register)));

            System.Reflection.FieldInfo[] fields =
                typeof(Ncr53C90Register).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                System.ComponentModel.DescriptionAttribute? desc =
                    (System.ComponentModel.DescriptionAttribute?)System.Attribute.GetCustomAttribute(
                        fields[i], typeof(System.ComponentModel.DescriptionAttribute));
                Assert.That(desc, Is.Not.Null, $"{fields[i].Name} must carry a [Description]");
            }
        }

        [Test]
        [Category("ChipBrowser")]
        public void Peek_OnFifo_DoesNotPop_ButLiveReadDoes()
        {
            // Push two bytes into the FIFO (offset 2).
            _ncr.Write(2, 0xAA);
            _ncr.Write(2, 0xBB);

            byte flagsBefore = _ncr.Read(7);          // FIFO flags = byte count
            byte peeked1 = _ncr.PeekByte(2);
            byte peeked2 = _ncr.PeekByte(2);
            byte flagsAfterPeek = _ncr.Read(7);

            Assert.That(peeked1, Is.EqualTo((byte)0xAA), "Peek returns FIFO head");
            Assert.That(peeked2, Is.EqualTo((byte)0xAA), "Repeated peek must not advance the FIFO");
            Assert.That(flagsAfterPeek, Is.EqualTo(flagsBefore), "Peek must not change the FIFO byte count");

            // A live read pops the head.
            byte live = _ncr.ReadByte(2);
            Assert.That(live, Is.EqualTo((byte)0xAA), "Live read returns the head");
            Assert.That(_ncr.PeekByte(2), Is.EqualTo((byte)0xBB), "Live read advanced the FIFO");
        }

        [Test]
        [Category("Reset")]
        public void ResetSCSIBus_GeneratesInterrupt()
        {
            _irqCount = 0;
            _ncr.Write(3, (byte)CommandCode.ResetSCSIBus);
            ClockBus(500);

            Assert.That(_irqState, Is.True);
            byte istatus = _ncr.Read(5);
            Assert.That(istatus & (byte)InterruptFlags.SCSIReset, Is.Not.EqualTo(0));
        }

        [Test]
        [Category("Reset")]
        public void ResetSCSIBus_NoInterruptWhenDisabled()
        {
            _ncr.Write(8, (byte)(OwnId | 0x40));
            _irqCount = 0;

            _ncr.Write(3, (byte)CommandCode.ResetSCSIBus);
            ClockBus(500);

            Assert.That(_irqCount, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Registers
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Registers")]
        public void TransferCount_WriteAndRead()
        {
            _ncr.Write(0, 0x34);
            _ncr.Write(1, 0x12);

            Assert.That(_ncr.Read(0), Is.EqualTo(0));
            Assert.That(_ncr.Read(1), Is.EqualTo(0));
        }

        [Test]
        [Category("Registers")]
        public void FIFO_WriteAndRead()
        {
            _ncr.Write(2, 0x11);
            _ncr.Write(2, 0x22);
            _ncr.Write(2, 0x33);

            Assert.That(_ncr.Read(7), Is.EqualTo(3));

            Assert.That(_ncr.Read(2), Is.EqualTo(0x11));
            Assert.That(_ncr.Read(2), Is.EqualTo(0x22));
            Assert.That(_ncr.Read(2), Is.EqualTo(0x33));
            Assert.That(_ncr.Read(7), Is.EqualTo(0));
        }

        [Test]
        [Category("Registers")]
        public void FIFO_MaxCapacity16Bytes()
        {
            for (int i = 0; i < 16; i++)
                _ncr.Write(2, (byte)(i + 1));

            Assert.That(_ncr.Read(7), Is.EqualTo(16));

            _ncr.Write(2, 0xFF);
            Assert.That(_ncr.Read(7), Is.EqualTo(16));

            Assert.That(_ncr.Read(2), Is.EqualTo(1));
        }

        [Test]
        [Category("Registers")]
        public void FIFO_ReadEmpty_ReturnsZero()
        {
            Assert.That(_ncr.Read(2), Is.EqualTo(0));
        }

        [Test]
        [Category("Registers")]
        public void FlushFIFO_ClearsContent()
        {
            _ncr.Write(2, 0xAA);
            _ncr.Write(2, 0xBB);

            _ncr.Write(3, (byte)CommandCode.FlushFIFO);
            ClockBus(10);

            Assert.That(_ncr.Read(7), Is.EqualTo(0));
        }

        [Test]
        [Category("Registers")]
        public void Config_WritePreservesBusID()
        {
            _ncr.Write(8, 0x35);
            byte config = _ncr.Read(8);
            Assert.That(config, Is.EqualTo(0x35));
            Assert.That(config & 0x07, Is.EqualTo(5));
        }

        // ─────────────────────────────────────────────────────────────────
        // Commands
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Commands")]
        public void NOP_DoesNotGenerateInterrupt()
        {
            _irqCount = 0;
            _ncr.Write(3, (byte)CommandCode.NOP);
            ClockBus(100);
            Assert.That(_irqCount, Is.EqualTo(0));
        }

        [Test]
        [Category("Commands")]
        public void InvalidCommand_GeneratesIllegalCommandInterrupt()
        {
            _irqCount = 0;
            _ncr.Write(3, 0x7F);
            ClockBus(100);

            Assert.That(_irqState, Is.True);
            byte istatus = _ncr.Read(5);
            Assert.That(istatus & (byte)InterruptFlags.IllegalCommand, Is.Not.EqualTo(0));
        }

        [Test]
        [Category("Commands")]
        public void ThirdCommandInBuffer_CausesGrossError()
        {
            _ncr.Write(4, TargetId);
            _ncr.Write(0, 0x01);
            _ncr.Write(1, 0x00);

            _ncr.Write(3, (byte)CommandCode.SelectWithATN);
            _ncr.Write(3, (byte)CommandCode.NOP);
            _ncr.Write(3, (byte)CommandCode.NOP);

            byte status = _ncr.Read(4);
            Assert.That(status & (byte)StatusFlags.GrossError, Is.Not.EqualTo(0));
        }

        [Test]
        [Category("Commands")]
        public void DisableSelectionReselection_GeneratesFunctionComplete()
        {
            _ncr.Write(3, (byte)CommandCode.DisableSelectionReselection);
            ClockBus(100);

            byte istatus = _ncr.Read(5);
            Assert.That(istatus & (byte)InterruptFlags.FunctionComplete, Is.Not.EqualTo(0));
        }

        [Test]
        [Category("Commands")]
        public void TransferInfo_InvalidInDisconnectedMode()
        {
            _ncr.Write(3, (byte)CommandCode.TransferInfo);
            ClockBus(100);

            byte istatus = _ncr.Read(5);
            Assert.That(istatus & (byte)InterruptFlags.IllegalCommand, Is.Not.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupts
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Interrupts")]
        public void ReadingIStatus_ClearsInterrupt()
        {
            _ncr.Write(3, 0x7F);
            ClockBus(10);
            Assert.That(_irqState, Is.True);

            byte istatus = _ncr.Read(5);
            Assert.That(istatus, Is.Not.EqualTo(0));
            Assert.That(_irqState, Is.False);

            Assert.That(_ncr.Read(5), Is.EqualTo(0));
        }

        [Test]
        [Category("Interrupts")]
        public void ReadingIStatus_ClearsStatusErrorBits_WhenIrqActive()
        {
            _ncr.Write(3, 0x7F);

            byte istatus = _ncr.Read(5);
            Assert.That(istatus & (byte)InterruptFlags.IllegalCommand, Is.Not.EqualTo(0));

            byte status = _ncr.Read(4);
            Assert.That(status & (byte)(StatusFlags.GrossError | StatusFlags.ParityError | StatusFlags.TransferComplete),
                Is.EqualTo(0));
        }

        [Test]
        [Category("Interrupts")]
        public void GrossError_NotClearedByIStatusRead_WhenNoIrq()
        {
            _ncr.Write(4, TargetId);
            _ncr.Write(0, 0x01);
            _ncr.Write(1, 0x00);

            _ncr.Write(3, (byte)CommandCode.SelectWithATN);
            _ncr.Write(3, (byte)CommandCode.NOP);
            _ncr.Write(3, (byte)CommandCode.NOP);

            byte status = _ncr.Read(4);
            Assert.That(status & (byte)StatusFlags.GrossError, Is.Not.EqualTo(0));

            _ncr.Read(5);

            status = _ncr.Read(4);
            Assert.That(status & (byte)StatusFlags.GrossError, Is.Not.EqualTo(0));
        }

        [Test]
        [Category("Interrupts")]
        public void ReadingIStatus_ClearsSequenceStep()
        {
            _ncr.Write(3, 0x7F);
            ClockBus(10);

            _ncr.Read(5);

            byte seq = _ncr.Read(6);
            Assert.That(seq, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // Command validation
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("CommandValidation")]
        public void CheckValidCommand_Misc_ValidRange()
        {
            Assert.That(_ncr.CheckValidCommand(0x00), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x01), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x02), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x03), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x04), Is.False);
        }

        [Test]
        [Category("CommandValidation")]
        public void CheckValidCommand_Disconnected_ValidRange()
        {
            Assert.That(_ncr.CheckValidCommand(0x40), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x41), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x42), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x43), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x44), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x45), Is.True);
            Assert.That(_ncr.CheckValidCommand(0x46), Is.False);
        }

        [Test]
        [Category("CommandValidation")]
        public void CheckValidCommand_Initiator_InvalidInDisconnected()
        {
            Assert.That(_ncr.CheckValidCommand(0x10), Is.False);
            Assert.That(_ncr.CheckValidCommand(0x11), Is.False);
            Assert.That(_ncr.CheckValidCommand(0x12), Is.False);
        }

        [Test]
        [Category("CommandValidation")]
        public void CheckValidCommand_Target_InvalidInDisconnected()
        {
            Assert.That(_ncr.CheckValidCommand(0x20), Is.False);
            Assert.That(_ncr.CheckValidCommand(0x21), Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // Selection with target
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Selection")]
        public void SelectWithATN_DrivesArbitrationAgainstRealTarget()
        {
            // The disk takes part in the command phase as a real one does (it
            // waits for a command block and reports UNIT ATTENTION after the
            // first reset), so the chip waits for REQ after a successful
            // selection and does not raise FunctionComplete on its own.
            //
            // We verify the observable contract: arbitration WAS driven on
            // the bus (the chip's state machine left IDLE).
            _ncr.Write(8, OwnId); // the chip's own bus ID is bits 2-0 of configuration register 1
            _ncr.Write(4, TargetId);
            _ncr.Write(5, 0x80);
            _ncr.Write(0, 0x00);
            _ncr.Write(1, 0x00);

            _ncr.Write(2, 0x80); // IDENTIFY

            _ncr.Write(3, (byte)CommandCode.SelectWithATN);
            ClockBus(5000);

            // 53C90 data sheet page 51: with no command byte in the FIFO the chip sends pad
            // bytes while the target asks for command bytes, and ends with function complete
            // and bus service when the target leaves the command phase.
            Assert.That(_irqCount, Is.GreaterThan(0), "the select command ends with an interrupt");
            Assert.That(_ncr.Read(5), Is.EqualTo(0x18), "function complete and bus service");
            // Chip is now in initiator mode after winning arbitration + selection
            Assert.That(_ncr.Mode, Is.EqualTo(ChipMode.Initiator),
                "Chip should have switched to Initiator mode after selection");
        }

        [Test]
        [Category("Selection")]
        public void SelectWithATN_NoTarget_TimesOut()
        {
            _ncr.Write(8, OwnId); // the chip's own bus ID is bits 2-0 of configuration register 1
            _ncr.Write(4, 5);     // no device at ID 5
            _ncr.Write(5, 0x01);
            _ncr.Write(0, 0x01);
            _ncr.Write(1, 0x00);
            _ncr.Write(2, 0x80);

            _irqCount = 0;
            _ncr.Write(3, (byte)CommandCode.SelectWithATN);
            // The data sheet's selection timeout is 8192 x STIMREG x CCF input clocks: 8192 x 1 x 2
            // (the reset CCF) = 16384, then the arbitration and abort steps. 10000 clocks was
            // enough only while the chip shortened the timeout to one CCF unit (2026-11-03).
            ClockBus(8192 * 1 * 2 + 4096);

            Assert.That(_irqCount, Is.GreaterThan(0));
            byte istatus = _ncr.Read(5);
            Assert.That(istatus & (byte)InterruptFlags.Disconnect, Is.Not.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // DMA interface
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("DMA")]
        public void DmaWrite_PushesToFIFO()
        {
            _ncr.DmaWrite(0xAA);
            _ncr.DmaWrite(0xBB);

            Assert.That(_ncr.Read(7), Is.EqualTo(2));
        }

        [Test]
        [Category("DMA")]
        public void DmaRead_PopsFromFIFO()
        {
            _ncr.Write(2, 0x11);
            _ncr.Write(2, 0x22);

            byte b1 = _ncr.DmaRead();
            Assert.That(b1, Is.EqualTo(0x11));

            Assert.That(_ncr.Read(7), Is.EqualTo(1));
        }

        // ─────────────────────────────────────────────────────────────────
        // Status register phase bits
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Status")]
        public void StatusRegister_ReflectsBusPhase()
        {
            byte status = _ncr.Read(4);
            byte phase = (byte)(status & 0x07);
            Assert.That(phase, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // IMemoryDevice + MachineBuilder integration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("IMemoryDevice")]
        public void IMemoryDevice_AddressRange_DefaultsToWindow()
        {
            // ctor maps 0..15 by default
            Assert.That(_ncr.StartAddress, Is.EqualTo(0u));
            Assert.That(_ncr.EndAddress, Is.EqualTo(15u));
            Assert.That(_ncr.Size, Is.EqualTo(16u));
            Assert.That(_ncr.IsMappedAddress(0), Is.True);
            Assert.That(_ncr.IsMappedAddress(15), Is.True);
            Assert.That(_ncr.IsMappedAddress(16), Is.False);
        }

        [Test]
        [Category("IMemoryDevice")]
        public void IMemoryDevice_ReadWriteByte_RoutesThroughOffset()
        {
            _ncr.SetAddressRange(0x1000, 0x100F);

            // Write FIFO via WriteByte at base+2
            _ncr.WriteByte(0x1002, 0xAA);
            _ncr.WriteByte(0x1002, 0xBB);

            // FIFO flags via ReadByte at base+7 should report 2
            Assert.That(_ncr.ReadByte(0x1007), Is.EqualTo(2));

            // Read FIFO via ReadByte at base+2
            Assert.That(_ncr.ReadByte(0x1002), Is.EqualTo(0xAA));
            Assert.That(_ncr.ReadByte(0x1002), Is.EqualTo(0xBB));
        }

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusWritesReachChip()
        {
            // Detach the SetUp chip + bring up a fresh one at a non-zero base.
            const uint Base = 0xFF8000;
            SCSIBus bus = new SCSIBus();
            NCR53C90 chip = new NCR53C90(bus, OwnId, ClockSpeed, Base);

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(chip);

            // Write to FIFO via the bus
            sb.WriteMemory(Base + 2, 0x12);
            sb.WriteMemory(Base + 2, 0x34);

            // FIFO flags via bus read
            Assert.That(sb.ReadMemory(Base + 7), Is.EqualTo(2));
            Assert.That(sb.ReadMemory(Base + 2), Is.EqualTo(0x12));
            Assert.That(sb.ReadMemory(Base + 2), Is.EqualTo(0x34));
        }

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusReset_AssertsIrq()
        {
            const uint Base = 0xFF8000;
            SCSIBus bus = new SCSIBus();
            NCR53C90 chip = new NCR53C90(bus, OwnId, ClockSpeed, Base);

            bool hostIrq = false;
            chip.OnInterruptChanged += a => hostIrq = a;

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(chip);

            // Issue ResetSCSIBus via the bus path. Pump bus clock so the
            // time the chip drives RST is over and the IRQ fires.
            sb.WriteMemory(Base + 3, (byte)CommandCode.ResetSCSIBus);
            for (int i = 0; i < 500; i++) bus.Clock();

            Assert.That(hostIrq, Is.True);

            // Reading istatus via the bus should clear IRQ.
            _ = sb.ReadMemory(Base + 5);
            Assert.That(hostIrq, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // INQUIRY round-trip through Buses.SCSI + Devices.SCSI.SCSIConfigurableHDD
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("Integration")]
        public void Selection_AgainstSCSIConfigurableHDD_ReachesInitiatorMode()
        {
            // End-to-end wiring test: NCR53C90 on a Buses.SCSI bus that
            // also has a Devices.SCSI SCSIConfigurableHDD attached as a
            // target. After SelectWithATN the chip should have completed
            // arbitration, won, transitioned the bus to selection, and
            // ended up in Initiator mode, where it waits for the target to
            // assert REQ for the COMMAND phase.
            _ncr.Write(4, TargetId);
            _ncr.Write(5, 0x80);
            _ncr.Write(0, 0x00);
            _ncr.Write(1, 0x00);
            _ncr.Write(2, 0x80); // IDENTIFY

            _ncr.Write(3, (byte)CommandCode.SelectWithATN);
            ClockBus(20000);

            Assert.That(_ncr.Mode, Is.EqualTo(ChipMode.Initiator));
        }

        void OnIrqChanged(bool state)
        {
            _irqState = state;
            if (state)
                _irqCount++;
        }

        void OnDrqChanged(bool state) => _drqState = state;

        /// <summary>
        /// Pump the SCSI bus clock for a number of iterations.
        /// </summary>
        void ClockBus(int iterations = 2000)
        {
            for (int i = 0; i < iterations; i++)
                _bus.Clock();
        }

        // ----- Stream-backed ISCSIStorageBackend ---------------------------

        sealed class InMemoryBackend
        {
            readonly byte[] _data;

            public InMemoryBackend(int size) { _data = new byte[size]; }

            /// <summary>
            /// Wire this mock as the standard block-device callbacks on <paramref name="dev"/>.
            /// </summary>
            /// <param name="dev">
            /// The drive that is to read and write this medium.
            /// </param>
            public void WireTo(SCSIFullDevice dev)
            {
                dev.BlockReadCallback = BlockRead;
                dev.BlockWriteCallback = (c, u, o, d) => BlockWrite(c, u, o, d, d.Length);
                dev.IsMountedCallback = IsMounted;
                dev.DeviceInfoCallback = DeviceInfo;
            }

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
    }
}
