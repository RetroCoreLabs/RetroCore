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
    /// The TimeMaster II H.O. clock card. Sources: its User Manual 1.2 and ROM, and the ProDOS 8 Technical Reference Manual,
    /// page 105, for the clock that ProDOS knows.
    /// </summary>
    [TestFixture]
    public class TimeMasterCardTests
    {
        private const string RomFile = "TimeMaster II H.O. rev 5.bin";

        private const uint PortA = 0xC0C0;
        private const uint ControlA = 0xC0C1;
        private const uint PortB = 0xC0C2;
        private const uint ControlB = 0xC0C3;

        private static readonly DateTime s_start = new DateTime(2026, 12, 30, 22, 55, 7);    // a Wednesday

        /// <summary>The digits are where the manual says, page 21, and stand still while the clock is held.</summary>
        [Test]
        public void TheDigits_AreReadThroughThe6821()
        {
            AppleIIPlusMachine machine = PlugIn(new byte[TimeMasterCard.RomSize]);
            SetUp(machine, 0x04, 0x04);

            machine.Bus.WriteMemory(PortB, 0x10);
            machine.Run(3_000_000);
            string digits = "";
            for (int digit = 12; digit >= 0; digit--)
            {
                machine.Bus.WriteMemory(PortB, (byte)(0x30 + digit));
                digits += machine.Bus.ReadMemory(PortA) & 0x0F;
            }
            Assert.That(digits, Is.EqualTo("2612303225507"), "year, month, day, day of the week, hour, minute, second");

            machine.Bus.WriteMemory(PortB, 0x20);
            Assert.That(machine.Bus.ReadMemory(PortA) & 0x0F, Is.Not.EqualTo(7), "the seconds go on");
        }

        /// <summary>The interrupts of the table on page 22 of the manual, counted in 61 seconds.</summary>
        /// <param name="controlA">Control register A.</param>
        /// <param name="controlB">Control register B.</param>
        /// <param name="expected">The interrupts.</param>
        [TestCase((byte)0x04, (byte)0x04, 0)]
        [TestCase((byte)0x0C, (byte)0x04, 61)]
        [TestCase((byte)0x04, (byte)0x05, 1)]
        [TestCase((byte)0x05, (byte)0x04, 61 * 1024)]
        public void TheCard_Interrupts(byte controlA, byte controlB, int expected)
        {
            AppleIIPlusMachine machine = PlugIn(new byte[TimeMasterCard.RomSize]);
            SetUp(machine, controlA, controlB);
            machine.Bus.WriteMemory(PortB, 0x2F);
            machine.Bus.ReadMemory(PortA);
            machine.Bus.ReadMemory(PortB);

            long end = machine.DeviceScheduler!.CurrentTick + (long)(61 * AppleIIClock.CpuHz);
            int count = 0;
            while (machine.DeviceScheduler.CurrentTick < end)
            {
                machine.Run(150);
                if (!machine.MOS6502.Registers.ReadIrqFlag(CPU.Base.IrqType.IRQ)) continue;
                count++;
                machine.Bus.ReadMemory(PortA);
                machine.Bus.ReadMemory(PortB);
                Assert.That(machine.MOS6502.Registers.ReadIrqFlag(CPU.Base.IrqType.IRQ), Is.False, "a read of the port ends it");
            }
            Assert.That(count, Is.EqualTo(expected).Within(1));
        }

        /// <summary>The ROM gives the time in the form that is asked for (the manual, page 5).</summary>
        /// <param name="format">The character that asks.</param>
        /// <param name="expected">The text at $0200.</param>
        [TestCase('#', "12,03,30,22,55,")]
        [TestCase(':', "\"3 12/30/26 22:55:")]
        [TestCase('%', "\"WED DEC 30 10:55:")]
        public void TheRom_GivesTheTime(char format, string expected)
        {
            AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIPlusMachine));
            machine.InstallCard(4, new TimeMasterCard(Rom(), s_start));
            byte[] program = { 0xA9, (byte)(format | 0x80), 0x20, 0x0B, 0xC4, 0x20, 0x08, 0xC4, 0x4C, 0x08, 0x03 };
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory((uint)(0x0300 + i), program[i]);
            machine.MOS6502.Registers.State.PC = 0x0300;
            machine.Run(200_000);

            string text = "";
            for (uint i = 0; i < expected.Length; i++) text += (char)(machine.Bus.ReadMemory(0x0200 + i) & 0x7F);
            Assert.That(text, Is.EqualTo(expected));
        }

        /// <summary>ProDOS finds the card by itself, and a file that is saved has the date and time of the clock.</summary>
        /// <remarks>
        /// The card gives ProDOS no year. ProDOS takes it from a table by date and day of the week, and that of version
        /// 2.4.1 says 98 for this day.
        /// </remarks>
        [Test]
        public void ProDos_StampsFilesWithTheTime()
        {
            if (!File.Exists(AppleIIFiles.ProDosDisk)) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.ProDosDisk));
            AppleIIMachine machine = new AppleIIeEnhancedMachine();
            machine.InstallCard(4, new TimeMasterCard(Rom(), s_start));
            machine.Cpu.TurboMode = true;
            Assert.That(machine.LoadDisk(File.ReadAllBytes(AppleIIFiles.ProDosDisk), prodosOrder: false), Is.True);
            machine.ColdReset();
            machine.Run(30_000_000);
            Assert.That(machine.Bus.ReadMemory(0xBF06), Is.EqualTo(0x4C), "ProDOS has a clock");

            const string Right = "\u0015";
            AppleIIBasic.Type(machine, Right + Right + Right + "\r");
            AppleIIBasic.Type(machine, "10 PRINT\rSAVE T\r");
            AppleIIBasic.Type(machine, "CAT\r");

            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Match("T +BAS +[0-9]+ +30-DEC-"));
            Assert.That(machine.Bus.ReadMemory(0xBF93), Is.EqualTo(22), "the hour");
            Assert.That(machine.Bus.ReadMemory(0xBF92), Is.InRange(55, 57), "the minute");
        }

        private static byte[] Rom()
        {
            if (!File.Exists(AppleIIFiles.Rom(RomFile))) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom(RomFile)));
            return File.ReadAllBytes(AppleIIFiles.Rom(RomFile));
        }

        private static AppleIIPlusMachine PlugIn(byte[] rom)
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            machine.InstallCard(4, new TimeMasterCard(rom, s_start));
            machine.Cpu.TurboMode = true;

            // SEI and a jump to itself.
            byte[] program = { 0x78, 0x4C, 0x01, 0x03 };
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory((uint)(0x0300 + i), program[i]);
            machine.MOS6502.Registers.State.PC = 0x0300;
            return machine;
        }

        // The manual, page 20: port A is input, port B output.
        private static void SetUp(AppleIIMachine machine, byte controlA, byte controlB)
        {
            machine.Bus.WriteMemory(ControlA, 0);
            machine.Bus.WriteMemory(ControlB, 0);
            machine.Bus.WriteMemory(PortA, 0);
            machine.Bus.WriteMemory(PortB, 0xFF);
            machine.Bus.WriteMemory(ControlA, controlA);
            machine.Bus.WriteMemory(ControlB, controlB);
        }
    }
}
