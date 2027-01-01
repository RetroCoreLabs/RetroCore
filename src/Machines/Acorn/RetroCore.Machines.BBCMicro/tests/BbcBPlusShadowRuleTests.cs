//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Which memory of the BBC Model B+ each program address sees: normal memory, the shadow screen, the
    /// 12K paged memory or the sideways ROM.
    /// </summary>
    /// <remarks>
    /// Source: Acorn, "BBC Microcomputer Service Manual", October 1985, section 2 (Model B+): 5.4.1 ROM
    /// operation, 5.4.2 Paged RAM operation, 5.4.3 RAM access, and the description of IC36 (the two
    /// latches VDUSEL and SRAM, and which code counts as a VDU driver).
    /// </remarks>
    [TestFixture]
    public class BbcBPlusShadowRuleTests
    {
        private const byte Normal = 0x11;
        private const byte Shadow = 0x22;
        private const byte Rom = 0x33;
        private const byte Paged = 0x44;

        /// <summary>
        /// Memory where each kind holds its own value: fills it through the display and program doors.
        /// </summary>
        private static BbcBPlusMemory Filled()
        {
            byte[] rom = new byte[SidewaysRomBank.BankSize];
            for (int i = 0; i < rom.Length; i++)
            {
                rom[i] = Rom;
            }

            SidewaysRomBank sideways = new SidewaysRomBank();
            sideways.LoadBank(3, rom);
            sideways.SetActiveBank(3);
            BbcBPlusMemory memory = new BbcBPlusMemory(sideways);
            memory.CurrentInstructionAddress = 0x2000;
            for (uint address = 0; address < 0x8000; address++)
            {
                memory.WriteByte(address, Normal);
            }

            memory.ShadowDisplay = true;
            memory.CurrentInstructionAddress = 0xC000;
            for (uint address = 0x3000; address < 0x8000; address++)
            {
                memory.WriteByte(address, Shadow);
            }

            memory.MemSel = true;
            for (uint address = 0x8000; address < 0xB000; address++)
            {
                memory.WriteByte(address, Paged);
            }

            return memory;
        }

        /// <summary>
        /// 5.4.3: the shadow memory is seen only in shadow mode, only for 3000 to 7FFF, and only by code of a
        /// VDU driver: code at C000 to DFFF, and code at A000 to AFFF while the paged memory is there.
        /// </summary>
        [Test]
        public void Reads_ForEachPlaceOfTheProgram([Values(false, true)] bool isShadow, [Values(false, true)] bool isPaged)
        {
            int[] programs =
            {
                0x0000, 0x2FFF, 0x3000, 0x7FFF, 0x8000, 0x9FFF, 0xA000, 0xA123, 0xAFFF, 0xB000, 0xBFFF, 0xC000, 0xC001, 0xD7A5,
                0xDFFF, 0xE000, 0xFFFF
            };
            uint[] operands = { 0x0000, 0x01FF, 0x2FFF, 0x3000, 0x3001, 0x57FF, 0x7C00, 0x7FFF, 0x8000, 0x9FFF, 0xA000, 0xAFFF, 0xB000, 0xBFFF };
            BbcBPlusMemory memory = Filled();
            memory.ShadowDisplay = isShadow;
            memory.MemSel = isPaged;
            for (int i = 0; i < programs.Length; i++)
            {
                int program = programs[i];
                memory.CurrentInstructionAddress = (ushort)program;
                bool isDriver = (program >= 0xC000 && program <= 0xDFFF) || (isPaged && program >= 0xA000 && program <= 0xAFFF);
                for (int j = 0; j < operands.Length; j++)
                {
                    uint operand = operands[j];
                    byte expected = Normal;
                    if (operand >= 0xB000)
                    {
                        expected = Rom;
                    }
                    else if (operand >= 0x8000)
                    {
                        expected = isPaged ? Paged : Rom;
                    }
                    else if (operand >= 0x3000 && isShadow && isDriver)
                    {
                        expected = Shadow;
                    }

                    Assert.That(memory.ReadByte(operand), Is.EqualTo(expected), "program at " + program.ToString("X4") + " reads " + operand.ToString("X4"));
                }
            }
        }

        /// <summary>
        /// A write goes to the same memory as a read, and to no other.
        /// </summary>
        [TestCase(0xDFFF, false, true)]
        [TestCase(0xE000, false, false)]
        [TestCase(0xBFFF, true, false)]
        [TestCase(0xAFFF, true, true)]
        [TestCase(0xA000, true, true)]
        [TestCase(0x9FFF, true, false)]
        [TestCase(0xA000, false, false)]
        public void Writes_GoToOneMemoryOnly(int program, bool isPaged, bool isShadowWritten)
        {
            uint[] operands = { 0x3000, 0x4321, 0x7FFF };
            for (int i = 0; i < operands.Length; i++)
            {
                BbcBPlusMemory memory = Filled();
                memory.MemSel = isPaged;
                memory.CurrentInstructionAddress = (ushort)program;
                memory.WriteByte(operands[i], 0x99);
                memory.CurrentInstructionAddress = 0xC000;
                Assert.That(memory.ReadByte(operands[i]), Is.EqualTo(isShadowWritten ? 0x99 : Shadow), "shadow " + operands[i].ToString("X4"));
                memory.CurrentInstructionAddress = 0x2000;
                Assert.That(memory.ReadByte(operands[i]), Is.EqualTo(isShadowWritten ? Normal : 0x99), "normal " + operands[i].ToString("X4"));
                Assert.That(memory.ReadByte(operands[i] - 1), Is.EqualTo(Normal), "the byte before");
            }
        }

        /// <summary>
        /// 5.4.2: the paged memory is 12K, 8000 to AFFF, each byte of its own; the top 4K stay the chosen ROM. It
        /// keeps its contents while it is not in the memory map.
        /// </summary>
        [Test]
        public void PagedMemory_IsTwelveK()
        {
            BbcBPlusMemory memory = Filled();
            for (uint address = 0x8000; address < 0xC000; address++)
            {
                memory.WriteByte(address, (byte)((address * 7) + (address >> 8)));
            }

            memory.MemSel = false;
            for (uint address = 0x8000; address < 0xC000; address++)
            {
                Assert.That(memory.ReadByte(address), Is.EqualTo(Rom), address.ToString("X4") + " without the paged memory");
            }

            memory.MemSel = true;
            for (uint address = 0x8000; address < 0xC000; address++)
            {
                byte expected = address < 0xB000 ? (byte)((address * 7) + (address >> 8)) : Rom;
                Assert.That(memory.ReadByte(address), Is.EqualTo(expected), address.ToString("X4"));
            }

            memory.CurrentInstructionAddress = 0x2000;
            for (uint address = 0; address < 0x8000; address++)
            {
                Assert.That(memory.ReadByte(address), Is.EqualTo(Normal), address.ToString("X4") + " is another memory");
            }
        }

        /// <summary>
        /// The picture comes from the shadow memory in shadow mode, whatever program runs.
        /// </summary>
        [Test]
        public void Picture_FollowsTheMode()
        {
            BbcBPlusMemory memory = Filled();
            int[] programs = { 0x2000, 0xA800, 0xC800, 0xE000 };
            for (int i = 0; i < programs.Length; i++)
            {
                memory.CurrentInstructionAddress = (ushort)programs[i];
                for (uint address = 0x3000; address < 0x8000; address += 0x0FFF)
                {
                    memory.ShadowDisplay = true;
                    Assert.That(memory.ReadDisplayByte(address), Is.EqualTo(Shadow), "shadow mode, " + address.ToString("X4"));
                    memory.ShadowDisplay = false;
                    Assert.That(memory.ReadDisplayByte(address), Is.EqualTo(Normal), "normal mode, " + address.ToString("X4"));
                }
            }
        }

        /// <summary>
        /// IC36: the latch at FE34 takes bit 7 only (shadow mode), the one at FE30 bit 7 (paged memory) and
        /// bits 3 to 0 (ROM number). Neither changes the other.
        /// </summary>
        [Test]
        public void Latches_OfTheMachine()
        {
            BbcModelBPlus64Machine machine = new BbcModelBPlus64Machine();
            machine.Reset();
            BbcBPlusMemory memory = machine.BPlusMemory!;
            machine.Bus.WriteMemory(0xFE30, 0x05);
            machine.Bus.WriteMemory(0xFE34, 0x7F);
            Assert.That(memory.ShadowDisplay, Is.False, "bits 6 to 0 do nothing at FE34");
            Assert.That(memory.MemSel, Is.False, "FE30 without bit 7");
            Assert.That(machine.SidewaysRom.ActiveBank, Is.EqualTo(5), "ROM number");
            machine.Bus.WriteMemory(0xFE34, 0x80);
            Assert.That(memory.ShadowDisplay, Is.True, "bit 7 at FE34");
            Assert.That(memory.MemSel, Is.False, "FE34 leaves the paged memory alone");
            Assert.That(machine.SidewaysRom.ActiveBank, Is.EqualTo(5), "FE34 leaves the ROM number alone");
            machine.Bus.WriteMemory(0xFE34, 0x00);
            machine.Bus.WriteMemory(0xFE30, 0x8E);
            Assert.That(memory.ShadowDisplay, Is.False, "FE30 leaves the shadow mode alone");
            Assert.That(memory.MemSel, Is.True, "bit 7 at FE30");
            Assert.That(machine.SidewaysRom.ActiveBank, Is.EqualTo(14), "ROM number with bit 7");
            machine.Bus.WriteMemory(0xFE34, 0x80);
            machine.Reset();
            Assert.That(memory.ShadowDisplay || memory.MemSel, Is.False, "both off after a reset");
        }

        /// <summary>
        /// The same with the processor of the machine: a small program stores a byte at 4000. From A800 in the
        /// paged memory it goes to the shadow screen, from 9800 in the same memory and from 2000 to normal
        /// memory; and only the place of the opcode counts, so a program that begins at 9FFF and has the
        /// rest at A000 sees normal memory.
        /// </summary>
        [TestCase(0xA800, true)]
        [TestCase(0xAFFD, true)]
        [TestCase(0x9800, false)]
        [TestCase(0x9FFF, false)]
        [TestCase(0x2000, false)]
        public void Program_StoresWhereItsOpcodeSays(int program, bool isShadowWritten)
        {
            BbcModelBPlus64Machine machine = new BbcModelBPlus64Machine();
            machine.Reset();
            machine.Run(1); // the processor's own reset, which loads its program counter
            BbcBPlusMemory memory = machine.BPlusMemory!;
            machine.Bus.WriteMemory(0xFE34, 0x80);
            machine.Bus.WriteMemory(0xFE30, 0x80);
            memory.CurrentInstructionAddress = 0x2000;
            memory.WriteByte(0x4000, Normal);
            byte[] store = { 0x8D, 0x00, 0x40 }; // STA $4000
            for (int i = 0; i < store.Length; i++)
            {
                memory.WriteByte((uint)(program + i), store[i]);
            }

            machine.MOS6502.Registers.PC = (ushort)program;
            machine.MOS6502.Registers.A = 0x77;
            machine.Run(1);
            Assert.That(memory.ReadDisplayByte(0x4000), Is.EqualTo(isShadowWritten ? 0x77 : 0x00), "shadow memory");
            memory.CurrentInstructionAddress = 0x2000;
            Assert.That(memory.ReadByte(0x4000), Is.EqualTo(isShadowWritten ? Normal : 0x77), "normal memory");
        }
    }
}
