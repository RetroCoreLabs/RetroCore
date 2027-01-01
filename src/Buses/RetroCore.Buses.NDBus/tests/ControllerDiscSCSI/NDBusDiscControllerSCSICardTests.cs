//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common;
using RetroCore.CPU.ND100;
using RetroCore.Machines.ND100;

namespace RetroCore.Buses.NDBus.Tests.ControllerDiscSCSI
{
    /// <summary>
    /// The SCSI card (3201/3204/3207) driven as SINTRAN's driver drives it: IOX for IOX, with the
    /// ND-100's real memory behind it and a drive on its SCSI bus.
    /// </summary>
    /// <remarks>
    /// The documents: ND-12.048 chapter 4 (the registers and the test mode), the logic drawing of the
    /// 3207 card sheets 23 (busy flip-flop, interrupt, DMA error) and 24 (the byte latches of the data
    /// register), and the driver IP-P2-SCSI-DRIV:NPL printed in NDBusDiscControllerSCSI.cs.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class NDBusDiscControllerSCSICardTests
    {
        // Registers, the offset from the card's address (octal in the manual).
        private const int ReadAddress = 0;
        private const int LoadAddress = 1;
        private const int ReadData = 2;
        private const int LoadData = 3;
        private const int ReadStatus = 4;
        private const int LoadControl = 5;
        private const int LoadAddressHigh = 7;
        private const int NcrCommand = 0x23;
        private const int NcrDestination = 0x27;
        private const int NcrInterrupt = 0x2C;
        private const int NcrCountHigh = 0x39;
        private const int NcrCountMiddle = 0x3B;
        private const int NcrCountLow = 0x3D;

        // Control word.
        private const ushort InterruptEnable = 1 << 0;
        private const ushort Activate = 1 << 2;
        private const ushort Test = 1 << 3;
        private const ushort DeviceClear = 1 << 4;
        private const ushort Dma = 1 << 5;
        private const ushort ToMemory = 1 << 6;
        private const ushort ResetBus = 1 << 10;

        // Status word.
        private const ushort Busy = 1 << 2;
        private const ushort Ready = 1 << 3;
        private const ushort AnyError = 1 << 4;
        private const ushort ChipRequest = 1 << 8;
        private const ushort ChipInterrupt = 1 << 9;
        private const ushort DmaError = 1 << 11;

        // The NCR 5386's commands.
        private const ushort SelectWithoutAttention = 0x09;
        private const ushort TransferWithDma = 0x94;

        private const uint MemoryWords = 1024 * 1024;
        private const uint CommandAt = 0x200;
        private const uint DataAt = 0x1000;

        private ND100Memory _memory = null!;
        private NDBusDiscControllerSCSI _card = null!;

        /// <summary>One megaword of memory and one card with a drive as unit 0.</summary>
        [SetUp]
        public void SetUp()
        {
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _memory = new ND100Memory(2 * MemoryWords, CpuND100.CpuType.ND110, MachineEnvironment.Test);
            _card = new NDBusDiscControllerSCSI(0);
            _card.IsMountedCallback = (controller, unit) => unit == 0;
            _card.WireSCSIDiskCallbacks();
            _memory.RegisterIODevice(_card);
            _card.Reset();
        }

        // ----- ready and interrupt (3207 sheet 23) -----

        /// <summary>The master clear clears the busy flip-flop 14C, and not busy IS ready.</summary>
        [Test]
        public void MasterClear_LeavesTheCardReady()
        {
            Assert.That(_card.Read(ReadStatus) & (Ready | Busy), Is.EqualTo(Ready));
            _card.Write(LoadControl, Activate);
            Assert.That(_card.Read(ReadStatus) & (Ready | Busy), Is.EqualTo(Busy));
            _card.Reset();
            Assert.That(_card.Read(ReadStatus) & (Ready | Busy), Is.EqualTo(Ready));
        }

        /// <summary>
        /// The interrupt is "enabled AND ready" (gate 2A), not a pulse: it goes away when the enable
        /// goes, when the card gets busy, and at a master clear.
        /// </summary>
        [Test]
        public void TheInterrupt_IsEnabledAndReady()
        {
            _card.Write(LoadControl, InterruptEnable);
            Assert.That(Interrupting(), Is.True, "enabled and ready");
            _card.Write(LoadControl, 0);
            Assert.That(Interrupting(), Is.False, "enable taken away");
            _card.Write(LoadControl, InterruptEnable);
            _card.Write(LoadControl, InterruptEnable | Activate);
            Assert.That(Interrupting(), Is.False, "busy");
            _card.Write(LoadControl, InterruptEnable);
            _card.Reset();
            Assert.That(Interrupting(), Is.False, "master clear");
        }

        // ----- DMA error (3207 sheet 23) -----

        /// <summary>
        /// Data for an address with no memory: the card stops, is ready, says DMA error and gives the
        /// interrupt. The words before it are in memory, and the address is that of the word that failed.
        /// </summary>
        [Test]
        public void DataIn_PastTheEndOfMemory_IsADmaErrorWithInterrupt()
        {
            StartInquiry(8);
            StartDataIn(MemoryWords - 2, 8);
            CheckDmaError();
            Assert.That(ReadMar(), Is.EqualTo((ushort)((MemoryWords) & 0xFFFF)));
            byte[] inquiry = Inquiry(8);
            Assert.That(Word(MemoryWords - 2), Is.EqualTo((ushort)((inquiry[0] << 8) | inquiry[1])));
            Assert.That(Word(MemoryWords - 1), Is.EqualTo((ushort)((inquiry[2] << 8) | inquiry[3])));
        }

        /// <summary>The same for words the card reads from memory.</summary>
        [Test]
        public void CommandOut_FromAnAddressWithNoMemory_IsADmaErrorWithInterrupt()
        {
            Select();
            SetMar(MemoryWords + 5);
            Transfer(6, InterruptEnable | Activate | Dma);
            CheckDmaError();
            Assert.That(ReadMar(), Is.EqualTo((ushort)((MemoryWords + 5) & 0xFFFF)));
        }

        /// <summary>The memory cycle of the test mode can fail too.</summary>
        /// <param name="direction">To memory, or 0 for from memory.</param>
        [TestCase(ToMemory)]
        [TestCase((ushort)0)]
        public void TestMode_WithNoMemory_IsADmaErrorWithInterrupt(ushort direction)
        {
            SetMar(MemoryWords);
            _card.Write(LoadControl, (ushort)(InterruptEnable | Test | Dma | direction));
            _card.Read(ReadAddress);
            CheckDmaError();
        }

        /// <summary>
        /// After a DMA error the SCSI chip still holds out a byte nobody takes. A device clear resets
        /// the chip, so its request and its interrupt are gone and the next command runs clean.
        /// </summary>
        [Test]
        public void DeviceClear_AfterADmaError_StartsClean()
        {
            byte[] want = Inquiry(8);
            StartInquiry(8);
            StartDataIn(MemoryWords, 8);
            CheckDmaError();
            for (int i = 0; i < 10000; i++) _card.Clock();
            Assert.That(_card.Read(ReadStatus) & ChipRequest, Is.Not.Zero, "the chip holds out the next byte");
            _card.Write(LoadControl, DeviceClear);
            Assert.That(_card.Read(ReadStatus) & (ChipRequest | ChipInterrupt), Is.Zero, "chip reset");
            Assert.That(Inquiry(8), Is.EqualTo(want));
        }

        /// <summary>
        /// The chip's interrupt does not outlive the device clear, which resets the chip: the next
        /// activation must not end at once because of it.
        /// </summary>
        [Test]
        public void DeviceClear_TakesTheChipsInterruptAway()
        {
            _card.Write(NcrDestination, 5); // no drive there: the selection times out
            _card.Write(NcrCommand, SelectWithoutAttention);
            _card.Write(LoadControl, Activate);
            for (int i = 0; i < 1000000 && (_card.Read(ReadStatus) & ChipInterrupt) == 0; i++) _card.Clock();
            Assert.That(_card.Read(ReadStatus) & ChipInterrupt, Is.Not.Zero);
            _card.Write(LoadControl, DeviceClear);
            Assert.That(_card.Read(ReadStatus) & ChipInterrupt, Is.Zero);
        }

        /// <summary>The next control word clears the error.</summary>
        [Test]
        public void DmaError_IsClearedByTheNextControlWord()
        {
            SetMar(MemoryWords);
            _card.Write(LoadControl, Test | Dma);
            _card.Read(ReadAddress);
            Assert.That(_card.Read(ReadStatus) & DmaError, Is.Not.Zero);
            _card.Write(LoadControl, 0);
            Assert.That(_card.Read(ReadStatus) & (DmaError | AnyError), Is.Zero);
        }

        // ----- the data register and the odd last byte (sheet 24, sections 4.1 and 4.2) -----

        /// <summary>
        /// An odd number of bytes into memory: the last one stays in the high half of the data
        /// register, and the driver gets it into memory ("force last byte to memory") with control
        /// word 150, a read of the address register and control word 0. The address register then
        /// points past it.
        /// </summary>
        [Test]
        public void OddLastByte_IsForcedToMemoryByTheDriver()
        {
            byte[] inquiry = Inquiry(6);
            Assert.That(inquiry[4], Is.Not.Zero, "the byte this test follows");
            for (uint i = 0; i < 4; i++) Store(DataAt + i, 0x5A5A);

            StartInquiry(5);
            StartDataIn(DataAt, 5);
            WaitForChip();
            Assert.That(Word(DataAt), Is.EqualTo((ushort)((inquiry[0] << 8) | inquiry[1])));
            Assert.That(Word(DataAt + 1), Is.EqualTo((ushort)((inquiry[2] << 8) | inquiry[3])));

            _card.Write(LoadControl, Test | Dma | ToMemory);
            Assert.That(_card.Read(ReadAddress), Is.EqualTo((ushort)(DataAt + 2)));
            _card.Write(LoadControl, 0);
            Assert.That(ReadMar(), Is.EqualTo((ushort)(DataAt + 3)));
            Assert.That(Word(DataAt + 2) >> 8, Is.EqualTo((int)inquiry[4]), "the last byte");
            Assert.That(Word(DataAt + 3), Is.EqualTo((ushort)0x5A5A), "nothing after it");
        }

        /// <summary>
        /// Test mode with DMA: each read of the address register gives the address and then does one
        /// memory cycle there. The control word itself does none, and a debugger's look does none.
        /// </summary>
        [Test]
        public void TestMode_TheMemoryCycleIsAtTheAddressRead()
        {
            Store(DataAt, 0x1111);
            Store(DataAt + 1, 0x2222);
            SetMar(DataAt);
            _card.Write(LoadData, 0xABCD);
            _card.Write(LoadControl, Test | Dma | ToMemory);
            _card.Peek(ReadAddress);
            Assert.That(Word(DataAt), Is.EqualTo((ushort)0x1111), "not at the control word");
            _card.Read(ReadAddress);
            Assert.That(Word(DataAt), Is.EqualTo((ushort)0xABCD));

            _card.Write(LoadControl, Test | Dma);
            Assert.That(_card.Read(ReadAddress), Is.EqualTo((ushort)(DataAt + 1)));
            Assert.That(_card.Read(ReadData), Is.EqualTo((ushort)0x2222));
        }

        /// <summary>Test mode without DMA only counts the address: no memory cycle.</summary>
        [Test]
        public void TestMode_WithoutDma_OnlyCounts()
        {
            Store(DataAt, 0x1111);
            SetMar(DataAt);
            _card.Write(LoadData, 0xABCD);
            _card.Write(LoadControl, Test | ToMemory);
            Assert.That(_card.Read(ReadAddress), Is.EqualTo((ushort)DataAt));
            Assert.That(_card.Read(ReadAddress), Is.EqualTo((ushort)(DataAt + 1)));
            Assert.That(Word(DataAt), Is.EqualTo((ushort)0x1111));
        }

        // ----- helpers -----

        private bool Interrupting() => (_card.InterruptBits & (1 << 11)) != 0;

        private ushort Word(uint address) => _memory.Bus.ReadMemory16(address << 1);

        private void Store(uint address, ushort value) => _memory.Bus.WriteMemory16(address << 1, value);

        private void SetMar(uint address)
        {
            _card.Write(LoadAddressHigh, (ushort)(address >> 16));
            _card.Write(LoadAddress, (ushort)address);
        }

        private ushort ReadMar() => _card.Read(ReadAddress);

        private void CheckDmaError()
        {
            for (int i = 0; i < 100000 && (_card.Read(ReadStatus) & Busy) != 0; i++) _card.Clock();
            Assert.That(
                _card.Read(ReadStatus) & (Busy | Ready | AnyError | DmaError | ChipInterrupt),
                Is.EqualTo(Ready | AnyError | DmaError));
            Assert.That(Interrupting(), Is.True, "interrupt");
        }

        // Waits for the chip's interrupt and takes it.
        private void WaitForChip()
        {
            for (int i = 0; i < 1000000; i++)
            {
                if ((_card.Read(ReadStatus) & ChipInterrupt) != 0)
                {
                    _card.Read(NcrInterrupt);
                    return;
                }
                _card.Clock();
            }
            Assert.Fail("The SCSI chip gives no interrupt.");
        }

        // Device clear, a reset of the SCSI bus and the selection of unit 0.
        private void Select()
        {
            _card.Write(LoadControl, DeviceClear | ResetBus);
            _card.Write(LoadControl, 0);
            for (int i = 0; i < 1000; i++) _card.Clock();
            _card.Read(NcrInterrupt);
            _card.Write(NcrDestination, 0);
            _card.Write(NcrCommand, SelectWithoutAttention);
            _card.Write(LoadControl, Activate);
            WaitForChip(); // selected
            WaitForChip(); // the drive asks for the command
        }

        private void Transfer(int bytes, int control)
        {
            _card.Write(NcrCountHigh, 0);
            _card.Write(NcrCountMiddle, (ushort)(bytes >> 8));
            _card.Write(NcrCountLow, (ushort)(bytes & 0xFF));
            _card.Write(NcrCommand, TransferWithDma);
            _card.Write(LoadControl, (ushort)control);
        }

        private void StartInquiry(byte length)
        {
            Store(CommandAt, 0x1200);
            Store(CommandAt + 1, 0x0000);
            Store(CommandAt + 2, (ushort)(length << 8));
            Select();
            SetMar(CommandAt);
            Transfer(6, Activate | Dma);
            WaitForChip();
        }

        private void StartDataIn(uint address, int bytes)
        {
            SetMar(address);
            Transfer(bytes, InterruptEnable | Activate | Dma | ToMemory);
        }

        // An INQUIRY of an even number of bytes, by the same road.
        private byte[] Inquiry(byte length)
        {
            StartInquiry(length);
            StartDataIn(DataAt, length);
            WaitForChip();
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                ushort word = Word(DataAt + (uint)(i / 2));
                data[i] = (byte)((i & 1) == 0 ? word >> 8 : word);
            }
            return data;
        }
    }
}
