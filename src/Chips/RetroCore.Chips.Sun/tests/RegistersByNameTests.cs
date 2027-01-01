//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Sun.Sun4mBus;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// What the processor writes at the address a document gives is what the Chip Inspector shows under the name of the
    /// register: the maps have the right place, width and byte order.
    /// </summary>
    [TestFixture]
    public sealed class RegistersByNameTests
    {
        private const uint Base = 0x0014_0000;

        /// <summary>
        /// The DMA chip of the onboard Sun-3 SCSI board has registers up to 0x5A, and its pointer keeps bits 6 to 1. The
        /// pattern register at 0x48 was put in 0x08, because the board kept only six bits.
        /// </summary>
        [Test]
        public void Sun3Scsi_ADmaChipRegisterAbove0x3F_HasItsOwnPlace()
        {
            Sun3SIBoard board = new Sun3SIBoard(Base, 0x40, "si", Sun3SIBoard.SIBoardType.Onboard);
            Write16(board, 0x18, (ushort)Sun3SICsrBits.ResetController); // takes the DMA chip out of reset
            Write16(board, 0x12, 0x08);
            Write16(board, 0x10, 0x1111);
            Write16(board, 0x12, 0x48);
            Write16(board, 0x10, 0x2222);

            Assert.That(Shown(board, "Channel2AddressALow"), Is.EqualTo(0x1111));
            Assert.That(Shown(board, "Channel2Pattern"), Is.EqualTo(0x2222));
        }

        /// <summary>
        /// The control and status register of the Sun-3 SCSI board is one 16-bit register, the high byte first.
        /// </summary>
        [Test]
        public void Sun3Scsi_TheControlRegister_IsOneRegister()
        {
            Sun3SIBoard board = new Sun3SIBoard(Base, 0x40, "si", Sun3SIBoard.SIBoardType.Onboard);
            // Both resets are active at 0, so the first write empties the FIFO.
            Write16(board, 0x18, 0);
            Write16(board, 0x18, (ushort)(Sun3SICsrBits.InterruptEnable | Sun3SICsrBits.DmaSend | Sun3SICsrBits.ResetFifo | Sun3SICsrBits.ResetController));

            ulong shown = Shown(board, "Csr");
            Assert.That(shown, Is.EqualTo(((ulong)board.ReadByte(Base + 0x18) << 8) | board.ReadByte(Base + 0x19)));
            Assert.That(shown & (ulong)Sun3SICsrBits.InterruptEnable, Is.Not.Zero);
            Assert.That(shown & (ulong)Sun3SICsrBits.FifoEmpty, Is.Not.Zero);
        }

        /// <summary>
        /// The VME board has its own DMA registers and no DMA chip; the onboard one is the other way round.
        /// </summary>
        [Test]
        public void Sun3Scsi_EachBoard_ListsOnlyTheRegistersItHas()
        {
            Sun3SIBoard onboard = new Sun3SIBoard(Base, 0x40, "si", Sun3SIBoard.SIBoardType.Onboard);
            Sun3SIBoard vme = new Sun3SIBoard(Base, 0x40, "si", Sun3SIBoard.SIBoardType.VME);

            Assert.That(ChipRegisterInspection.TryResolveRegister(onboard, "UdcAddress", out _), Is.True);
            Assert.That(ChipRegisterInspection.TryResolveRegister(onboard, "VectorAndModifier", out _), Is.False);
            Assert.That(ChipRegisterInspection.TryResolveRegister(vme, "UdcAddress", out _), Is.False);
            Assert.That(ChipRegisterInspection.TryResolveRegister(vme, "MasterMode", out _), Is.False);

            Write32(vme, 0x08, 0x0012_3456);
            Assert.That(Shown(vme, "DmaAddress"), Is.EqualTo(0x0012_3456));
        }

        /// <summary>
        /// The registers of the I/O MMU are 32 bits, the high byte first, and the fault registers are listed only where the
        /// window reaches them.
        /// </summary>
        [Test]
        public void Sun4mIommu_BaseAddress_AndTheFaultRegistersOfTheLongWindow()
        {
            Sun4mIommu iommu = new Sun4mIommu();
            Sun4mIommuBusAdapter shortWindow = new Sun4mIommuBusAdapter(iommu, Base);
            Sun4mIommuBusAdapter longWindow = new Sun4mIommuBusAdapter(iommu, Base, 0x2004);
            Write32(shortWindow, 0x04, 0x0123_4400);

            Assert.That(Shown(shortWindow, "BaseAddress"), Is.EqualTo(iommu.BaseRegister));
            Assert.That(iommu.BaseRegister, Is.EqualTo(0x0123_4400));
            Assert.That(ChipRegisterInspection.TryResolveRegister(shortWindow, "AsyncFaultStatus", out _), Is.False);

            iommu.AsyncFaultStatus = 0x8080_0000;
            Assert.That(Shown(longWindow, "AsyncFaultStatus"), Is.EqualTo(0x8080_0000));
            Assert.That(Shown(longWindow, "AsyncFaultStatus"), Is.EqualTo(0x8080_0000), "looking does not clear it");
        }

        /// <summary>
        /// The registers that describe the last memory request cannot be looked at from outside a load; the tools say so and
        /// show no made-up value.
        /// </summary>
        [Test]
        public void Sun4mIommu_MemoryFaultStatus_IsShownAsNotKnown()
        {
            Sun4mIommuBusAdapter adapter = new Sun4mIommuBusAdapter(new Sun4mIommu(), Base, 0x2004);
            Assert.That(ChipRegisterInspection.TryResolveRegister(adapter, "MemoryFaultStatus", out ChipRegisterDescriptor? register), Is.True);

            bool known = ChipRegisterInspection.TryReadRegister(adapter, register!, 0, live: false, out _, out string? reason);

            Assert.That(known, Is.False);
            Assert.That(reason, Is.Not.Empty);
        }

        /// <summary>
        /// The limit register of the Sun-4c timer is one 32-bit register with the reached bit on top.
        /// </summary>
        [Test]
        public void Sun4cTimer_Limit_IsOneRegister()
        {
            Sun4cCounterTimer timer = new Sun4cCounterTimer(Base);
            Write32(timer, 0x04, 0x0000_2800);

            Assert.That(Shown(timer, "Limit10") & (ulong)Sun4cCounterTimerBits.Microseconds, Is.EqualTo(0x2800));
        }

        /// <summary>
        /// The memory error register of the SPARCstation 2 and the IPX is not listed on the models that do not have it.
        /// </summary>
        [Test]
        public void Sun4cParity_TheMemoryErrorRegister_IsListedWhereItExists()
        {
            Sun4cParityRegister without = new Sun4cParityRegister(Base);
            Sun4cParityRegister with = new Sun4cParityRegister(Base, hasMemoryErrorRegister: true);
            with.WriteByte(Base + 7, Sun4cParityRegister.MER_SIMM33);

            Assert.That(ChipRegisterInspection.TryResolveRegister(without, "MemoryError", out _), Is.False);
            Assert.That(Shown(with, "MemoryError"), Is.EqualTo(Sun4cParityRegister.MER_SIMM33));
        }

        /// <summary>
        /// The parallel port shows its 32-bit address register and its 16-bit configuration as the processor wrote them.
        /// </summary>
        [Test]
        public void Dma2ParallelPort_RegistersOfFourAndTwoBytes()
        {
            Dma2ParallelPort port = new Dma2ParallelPort(Base);
            Write32(port, 0x04, 0xFE12_3456);
            Write16(port, 0x10, 0x1234);

            Assert.That(Shown(port, "Address"), Is.EqualTo(0xFE12_3456));
            Assert.That(Shown(port, "HardwareConfiguration"), Is.EqualTo(0x1234));
        }

        private static ulong Shown(object chip, string register)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? found), Is.True, register + " is not listed");
            return ChipRegisterInspection.ReadRegister(chip, found!, 0, live: false);
        }

        private static void Write16(IMemoryDevice chip, uint offset, ushort value) => chip.Write16(Base + offset, value, bigEndian: true);

        private static void Write32(IMemoryDevice chip, uint offset, uint value) => chip.Write32(Base + offset, value, bigEndian: true);
    }
}
