//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Pins the numeric values of enums that are persisted, logged, or exchanged
    /// across API boundaries. A failing test here means a breaking change —
    /// bump the package's major version intentionally.
    /// </summary>
    [TestFixture]
    public class EnumStabilityTests
    {
        [Test]
        public void Endian_Values_AreStable()
        {
            Assert.That((int)Endian.LittleEndian, Is.EqualTo(0));
            Assert.That((int)Endian.BigEndian, Is.EqualTo(1));
        }

        [Test]
        public void DataSize_Values_AreStable()
        {
            Assert.That((int)DataSize.Byte, Is.EqualTo(0));
            Assert.That((int)DataSize.Word, Is.EqualTo(1));
            Assert.That((int)DataSize.Long, Is.EqualTo(2));
        }

        [Test]
        public void MemoryAccessType_FlagsAreDistinct()
        {
            Assert.That((byte)MemoryAccessType.Read, Is.EqualTo(1));
            Assert.That((byte)MemoryAccessType.Write, Is.EqualTo(2));
            Assert.That((byte)MemoryAccessType.Execute, Is.EqualTo(8));
            Assert.That((byte)MemoryAccessType.IORead, Is.EqualTo(16));
            Assert.That((byte)MemoryAccessType.IOWrite, Is.EqualTo(32));
            Assert.That((byte)MemoryAccessType.DMA, Is.EqualTo(64));
            Assert.That((byte)MemoryAccessType.Debug, Is.EqualTo(128));
        }

        [Test]
        public void ReadFlags_Values_AreStable()
        {
            Assert.That((int)ReadFlags.DataRead, Is.EqualTo(1));
            Assert.That((int)ReadFlags.InstructionFetch, Is.EqualTo(2));
            Assert.That((int)ReadFlags.Debugger, Is.EqualTo(7));
        }

        [Test]
        public void CartridgeType_Values_AreStable()
        {
            Assert.That((int)CartridgeType.ROM, Is.EqualTo(0));
            Assert.That((int)CartridgeType.ROMWithRAM, Is.EqualTo(1));
            Assert.That((int)CartridgeType.MegaROM, Is.EqualTo(2));
            Assert.That((int)CartridgeType.Custom, Is.EqualTo(3));
        }

        [Test]
        public void MachineMediaType_Values_AreStable()
        {
            Assert.That((int)MachineMediaType.Disks, Is.EqualTo(0));
            Assert.That((int)MachineMediaType.Drives, Is.EqualTo(1));
            Assert.That((int)MachineMediaType.Cartridges, Is.EqualTo(2));
            Assert.That((int)MachineMediaType.Tapes, Is.EqualTo(3));
            Assert.That((int)MachineMediaType.SaveStates, Is.EqualTo(4));
            Assert.That((int)MachineMediaType.Screenshots, Is.EqualTo(5));
            Assert.That((int)MachineMediaType.HardDisks, Is.EqualTo(6));
            Assert.That((int)MachineMediaType.OpticalDisks, Is.EqualTo(7));
            Assert.That((int)MachineMediaType.MemoryCards, Is.EqualTo(8));
            Assert.That((int)MachineMediaType.Programs, Is.EqualTo(9));
            Assert.That((int)MachineMediaType.Demos, Is.EqualTo(10));
            Assert.That((int)MachineMediaType.Games, Is.EqualTo(11));
            Assert.That((int)MachineMediaType.Utilities, Is.EqualTo(12));
            Assert.That((int)MachineMediaType.BIOS, Is.EqualTo(13));
            Assert.That((int)MachineMediaType.Firmware, Is.EqualTo(14));
        }

        [Test]
        public void MouseType_Values_AreStable()
        {
            Assert.That((int)MouseType.None, Is.EqualTo(0));
            Assert.That((int)MouseType.MacQuadrature, Is.EqualTo(1));
            Assert.That((int)MouseType.SunMouseSystems, Is.EqualTo(2));
            Assert.That((int)MouseType.AtariIKBD, Is.EqualTo(3));
            Assert.That((int)MouseType.AppleADB, Is.EqualTo(4));
            Assert.That((int)MouseType.MicrosoftSerial, Is.EqualTo(5));
            Assert.That((int)MouseType.Commodore1351, Is.EqualTo(6));
        }
    }
}
