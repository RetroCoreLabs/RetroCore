//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.TDV2215.Roms;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The ER3400 through the machine: the NVSEL window, the A10 erase decode, the factory image and
    /// the power-on test table's ROM checksum.
    /// </summary>
    [TestFixture]
    public class Tdv2215EaromTests
    {
        private const byte ControlPort1PowerOn = 0x48;
        private const byte ControlPort1Nvsel = 0x04;

        private static int WalkEnd(int code, int running)
        {
            if (code == 0) return 0x8000;
            if (code == 7) return 0xC000;
            return (running + (0x400 << (code - 1))) & 0xFFFF;
        }

        [Test]
        public void FactoryTestTable_ChecksumsTheFittedRoms_To0xAA()
        {
            byte[] mem = new byte[0x10000];
            System.Array.Copy(Tdv2215Roms.U31, 0, mem, 0x0000, 0x2000);
            System.Array.Copy(Tdv2215Roms.U32, 0, mem, 0x2000, 0x2000);
            System.Array.Copy(Tdv2215Roms.U33, 0, mem, 0x4000, 0x0800);

            byte[] table = TDV2215Machine.FactoryPowerOnTestTable;
            Assert.That(table[0], Is.EqualTo(0x80));
            Assert.That(table[15], Is.EqualTo(0x80));

            int running = 0;
            int sum = 0;
            for (int i = 1; i <= 14; i++)
            {
                byte record = table[i];
                int end = WalkEnd((record >> 3) & 7, running);
                if ((record & 0xC0) == 0x80)
                {
                    for (int a = running; a < end; a++) sum = (sum + mem[a]) & 0xFF;
                }
                Assert.That(record & 0xC0, Is.Not.EqualTo(0x40), $"record {i} must not ask for a RAM test");
                running = WalkEnd(record & 7, running);
            }
            Assert.That(sum, Is.EqualTo(0xAA));
        }

        [Test]
        public void FactoryImage_IsInTheChip()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            Assert.That(machine.Earom.ReadPackedByte(0x01), Is.EqualTo(0x8B));
            Assert.That(machine.Earom.ReadPackedByte(0x50), Is.EqualTo(0x80));
            Assert.That(machine.Earom.ReadPackedByte(0x51), Is.EqualTo(0xA4));
            Assert.That(machine.Earom.ReadPackedByte(0x5F), Is.EqualTo(0x80));
            Assert.That(machine.Earom.ReadPackedByte(0x1FF), Is.EqualTo(0xFF), "unprogrammed bytes are erased");
        }

        [Test]
        public void Window_ReadsWordsWithNvsel_CharacterRamWithout()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();

            machine.Bus.WriteIO(0x50, ControlPort1PowerOn | ControlPort1Nvsel);
            Assert.That(machine.Bus.ReadMemory(0x6051) & 0x0F, Is.EqualTo(0x04), "low nibble of 0xA4 at word 0x051");
            Assert.That(machine.Bus.ReadMemory(0x6251) & 0x0F, Is.EqualTo(0x0A), "high nibble of 0xA4 at word 0x251");

            machine.Bus.WriteIO(0x50, ControlPort1PowerOn);
            Assert.That(machine.MemoryMap.Decode(0x6051), Is.EqualTo(TdvMemoryMap.ChipSelect.Cnvd));
            Assert.That(machine.Bus.ReadMemory(0x6051), Is.EqualTo(0x00), "character RAM is clear after reset");
        }

        [Test]
        public void BusProtocol_EraseWithA10_WriteClearsBits()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Bus.WriteIO(0x50, ControlPort1PowerOn | ControlPort1Nvsel);

            const uint word = 0x123;
            machine.Bus.WriteMemory(0x6000 + word, 0x05);
            Assert.That(machine.Bus.ReadMemory(0x6000 + word) & 0x0F, Is.EqualTo(0x05));

            machine.Bus.WriteMemory(0x6000 + word, 0x0A);
            Assert.That(machine.Bus.ReadMemory(0x6000 + word) & 0x0F, Is.EqualTo(0x00), "0101 AND 1010 without an erase");

            machine.Bus.WriteMemory(0x6400 + word, 0x00);
            Assert.That(machine.Bus.ReadMemory(0x6000 + word) & 0x0F, Is.EqualTo(0x0F), "a write with A10 set is a word erase");

            machine.Bus.WriteMemory(0x6000 + word, 0x0A);
            Assert.That(machine.Bus.ReadMemory(0x6000 + word) & 0x0F, Is.EqualTo(0x0A));
            Assert.That(machine.Earom.NvramDirty, Is.True);
        }

        [Test]
        public void MemoryMap_PowerOnDecode()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.Bus.WriteIO(0x50, ControlPort1PowerOn);
            Assert.That(machine.MemoryMap.Decode(0x0000), Is.EqualTo(TdvMemoryMap.ChipSelect.Ces0));
            Assert.That(machine.MemoryMap.Decode(0x2000), Is.EqualTo(TdvMemoryMap.ChipSelect.Ces1));
            Assert.That(machine.MemoryMap.Decode(0x4000), Is.EqualTo(TdvMemoryMap.ChipSelect.Ces2));
            Assert.That(machine.MemoryMap.Decode(0x5800), Is.EqualTo(TdvMemoryMap.ChipSelect.Ces5));
            Assert.That(machine.MemoryMap.Decode(0x7800), Is.EqualTo(TdvMemoryMap.ChipSelect.Cnvd));
            Assert.That(machine.MemoryMap.Decode(0x8000), Is.EqualTo(TdvMemoryMap.ChipSelect.NotInUse));
            Assert.That(machine.Bus.ReadMemory(0x0000), Is.EqualTo(Tdv2215Roms.U31[0]));
            Assert.That(machine.Bus.ReadMemory(0x2000), Is.EqualTo(Tdv2215Roms.U32[0]));
        }
    }
}
