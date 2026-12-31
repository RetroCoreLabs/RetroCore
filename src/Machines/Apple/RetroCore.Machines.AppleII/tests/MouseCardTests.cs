//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The AppleMouse II card. Sources: Apple drawing 050-0101-A, the card's ROM 342-0270-C, and the Apple IIc Technical
    /// Reference Manual, chapter 9 and appendix E, for what the calls of the ROM do.
    /// </summary>
    [TestFixture]
    public class MouseCardTests
    {
        private const string RomFile = "342-0270-C.bin";

        // The ROM has the low bytes of its calls at these places of its first page (the manual, table 9-3).
        private const int SetMouse = 0x12;
        private const int ServeMouse = 0x13;
        private const int ReadMouse = 0x14;
        private const int ClearMouse = 0x15;
        private const int PosMouse = 0x16;
        private const int ClampMouse = 0x17;
        private const int HomeMouse = 0x18;
        private const int InitMouse = 0x19;

        private long _interruptTick;

        private const int CyclesPerPicture = AppleIIClock.CyclesPerLine * AppleIIClock.LinesPerPicture;

        /// <summary>The three lines of port B that are the upper address lines of the ROM choose its page.</summary>
        [Test]
        public void PortB_ChoosesThePageOfTheRom()
        {
            byte[] rom = new byte[MouseCard.RomSize];
            for (int page = 0; page < 8; page++) rom[page * 0x100 + 5] = (byte)(0x30 + page);
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            machine.InstallCard(4, new MouseCard(rom));
            Assert.That(machine.Bus.ReadMemory(0xC405), Is.EqualTo(0x30), "the lines are pulled low");

            machine.Bus.WriteMemory(0xC0C2, 0x3E);
            machine.Bus.WriteMemory(0xC0C3, 0x04);
            for (int page = 0; page < 8; page++)
            {
                machine.Bus.WriteMemory(0xC0C2, (byte)(page << 1));
                Assert.That(machine.Bus.ReadMemory(0xC405), Is.EqualTo(0x30 + page));
            }
        }

        /// <summary>The host's mouse is taken only while the card is there.</summary>
        [Test]
        public void TheMouse_IsPluggedInWithTheCard()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            Assert.That(machine.PointerPluggedIn, Is.False);
            machine.InstallCard(4, new MouseCard(new byte[MouseCard.RomSize]));
            Assert.That(machine.PointerPluggedIn, Is.True);
        }

        /// <summary>The position follows the mouse inside the limits, and the status tells of movement and button.</summary>
        [TestCase(typeof(AppleIIPlusMachine))]
        [TestCase(typeof(AppleIIeEnhancedMachine))]
        public void TheRom_ReadsPositionAndButton(Type model)
        {
            AppleIIMachine machine = Start(model);
            Call(machine, InitMouse, 0);
            Call(machine, SetMouse, 1);

            machine.MovePointer(30, 20, true, false);
            Assert.That(Read(machine), Is.EqualTo((30, 20, 0xA0)), "moved, the button is down now");
            Assert.That(Read(machine), Is.EqualTo((30, 20, 0xC0)), "not moved, the button is down as before");
            machine.MovePointer(5000, -5000, false, false);
            Assert.That(Read(machine), Is.EqualTo((1023, 0, 0x60)), "the limits after a start are 0 and 1023");

            Limit(machine, 0, 10, 279);
            Limit(machine, 1, 300, 400);
            machine.MovePointer(1, 1, false, false);
            Assert.That(Read(machine), Is.EqualTo((279, 300, 0x20)));
            Call(machine, HomeMouse, 0);
            Assert.That(Read(machine), Is.EqualTo((10, 300, 0)));

            Poke16(machine, 0x047C, 0x057C, 77);
            Poke16(machine, 0x04FC, 0x05FC, 333);
            Call(machine, PosMouse, 0);
            Assert.That(Read(machine), Is.EqualTo((77, 333, 0)));
            Call(machine, ClearMouse, 0);
            Assert.That(Read(machine), Is.EqualTo((0, 0, 0)), "also outside the limits");

            Call(machine, SetMouse, 0);
            machine.MovePointer(50, 50, false, false);
            Call(machine, SetMouse, 1);
            Assert.That(Read(machine), Is.EqualTo((0, 0, 0)), "a mouse that is off does not count");
        }

        /// <summary>The card interrupts at the end of the picture, for what the mode asks.</summary>
        [TestCase(typeof(AppleIIPlusMachine))]
        [TestCase(typeof(AppleIIeEnhancedMachine))]
        public void TheCard_InterruptsWhenAPictureEnds(Type model)
        {
            AppleIIMachine machine = Start(model);
            Call(machine, InitMouse, 0);
            Call(machine, SetMouse, 0x09);

            Assert.That(NextInterrupt(machine), Is.EqualTo(0x08));
            long first = _interruptTick;
            Assert.That(first % CyclesPerPicture / AppleIIClock.CyclesPerLine, Is.InRange(AppleIIClock.ShownLines - 1, AppleIIClock.ShownLines + 4),
                "the line of the picture");
            Assert.That(NextInterrupt(machine), Is.EqualTo(0x08));
            Assert.That(_interruptTick - first, Is.EqualTo(CyclesPerPicture).Within(2 * AppleIIClock.CyclesPerLine));

            Call(machine, SetMouse, 0x07);
            Assert.That(NextInterrupt(machine), Is.Zero, "nothing moved");
            machine.MovePointer(1, 0, false, false);
            Assert.That(NextInterrupt(machine), Is.EqualTo(0x02));
            machine.MovePointer(0, 0, true, false);
            Assert.That(NextInterrupt(machine), Is.EqualTo(0x04));
            Assert.That(Call(machine, ServeMouse, 0), Is.True, "carry: the interrupt was not from the mouse");
        }

        /// <summary>BASIC reads the mouse as in the manual, page 196.</summary>
        [Test]
        public void Basic_ReadsTheMouse()
        {
            AppleIIMachine machine = Start(typeof(AppleIIPlusMachine));
            AppleIIBasic.Type(machine, "10 D$=CHR$(4):PR#4:PRINT CHR$(1):PR#0:IN#4\r20 INPUT X,Y,S:IF X=0 THEN 20\r30 IN#0:PRINT X\"/\"Y\"/\"S\rRUN\r");

            machine.MovePointer(120, 45, true, false);
            machine.Run(3_000_000);

            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Contain("120/45/"));
        }

        private static AppleIIMachine Start(Type model)
        {
            if (!File.Exists(AppleIIFiles.Rom(RomFile))) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom(RomFile)));
            AppleIIMachine machine = AppleIIBasic.Start(model);
            machine.ConfigureFromArgs(new[] { "--slot4=mouse" });
            machine.Run(3_000_000);
            return machine;
        }

        // Calls a routine of the ROM as the manual says, from a program at $0300. Gives the carry back.
        private static bool Call(AppleIIMachine machine, int routine, byte a)
        {
            // BASIC may be in the ROM of the //e that lies over the slots while it waits for a key.
            machine.Bus.WriteMemory(0xC006, 0);
            byte low = machine.Bus.ReadMemory((uint)(0xC400 + routine));
            byte[] program =
            {
                0x78, 0xA9, a, 0xA2, 0xC4, 0xA0, 0x40, 0x20, low, 0xC4,     // SEI, the registers, JSR
                0x08, 0x68, 0x8D, 0x80, 0x03,                               // PHP, PLA, STA $0380
                0x4C, 0x0F, 0x03,                                           // stay here
            };
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory((uint)(0x0300 + i), program[i]);
            machine.MOS6502.Registers.State.PC = 0x0300;
            for (int i = 0; i < 4_000_000 && machine.MOS6502.Registers.State.PC != 0x030F; i++) machine.Run(1);
            Assert.That(machine.MOS6502.Registers.State.PC, Is.EqualTo(0x030F), "the routine came back");
            return (machine.Bus.ReadMemory(0x0380) & 1) != 0;
        }

        private static (int X, int Y, int Status) Read(AppleIIMachine machine)
        {
            Assert.That(Call(machine, ReadMouse, 0), Is.False);
            return (Peek16(machine, 0x047C, 0x057C), Peek16(machine, 0x04FC, 0x05FC), machine.Bus.ReadMemory(0x077C));
        }

        // Waits up to two pictures for the interrupt line; gives the cause, or 0.
        private int NextInterrupt(AppleIIMachine machine)
        {
            long end = machine.DeviceScheduler!.CurrentTick + 2 * CyclesPerPicture;
            while (!machine.MOS6502.Registers.ReadIrqFlag(CPU.Base.IrqType.IRQ))
            {
                if (machine.DeviceScheduler.CurrentTick > end) return 0;
                machine.Run(1);
            }
            _interruptTick = machine.DeviceScheduler.CurrentTick;
            Assert.That(Call(machine, ServeMouse, 0), Is.False, "the interrupt was from the mouse");
            return machine.Bus.ReadMemory(0x077C) & 0x0E;
        }

        private static void Limit(AppleIIMachine machine, byte axis, int min, int max)
        {
            Poke16(machine, 0x0478, 0x0578, min);
            Poke16(machine, 0x04F8, 0x05F8, max);
            Call(machine, ClampMouse, axis);
        }

        private static int Peek16(AppleIIMachine machine, uint low, uint high) => machine.Bus.ReadMemory(low) | (machine.Bus.ReadMemory(high) << 8);

        private static void Poke16(AppleIIMachine machine, uint low, uint high, int value)
        {
            machine.Bus.WriteMemory(low, (byte)value);
            machine.Bus.WriteMemory(high, (byte)(value >> 8));
        }
    }
}
