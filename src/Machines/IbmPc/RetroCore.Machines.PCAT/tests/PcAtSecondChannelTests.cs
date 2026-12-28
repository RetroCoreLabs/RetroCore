//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Intelx86;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The second serial port and the second IDE channel work when a program uses them, on the machine's own
    /// scheduler: nothing here clocks a chip by hand.
    /// </summary>
    /// <remarks>
    /// The two serial lines run on one clock, so the scheduler calls them together. The IDE channel sleeps
    /// until its drive is spoken to, so the test lets it sleep first.
    /// </remarks>
    [TestFixture]
    public class PcAtSecondChannelTests
    {
        private const ushort ProgramAt = 0x7C00;

        // Time with nothing to do before the port or the channel is used.
        private const int IdleInstructions = 200_000;

        /// <summary>
        /// COM2 at 9600 baud gets two characters: each asks for IRQ 3, and the second is there one character
        /// time after the first (ten bits, 1.04 ms), not at half that time.
        /// </summary>
        [Test]
        public void Com2_ReceivesCharacters_AtTheSpeedSet()
        {
            PcAt486Machine machine = WaitingMachine();
            Assert.That(IsScheduled(machine, "COM2 serial line"), Is.True, "COM2 is registered with the scheduler");
            // Divisor 12 is 9600 baud (1.8432 MHz / 16 / 12); 8 data bits, no parity, 1 stop bit.
            machine.Bus.WriteIO(0x2FB, 0x83);
            machine.Bus.WriteIO(0x2F8, 12);
            machine.Bus.WriteIO(0x2F9, 0);
            machine.Bus.WriteIO(0x2FB, 0x03);
            machine.Bus.WriteIO(0x2FC, 0x08);   // OUT 2: the interrupt reaches the bus
            machine.Bus.WriteIO(0x2F9, 0x01);   // received data available
            machine.Run(IdleInstructions);

            Assert.That(machine.SerialCard(1).Line.Console.TryWriteByte(0x5A), Is.True);
            Assert.That(machine.SerialCard(1).Line.Console.TryWriteByte(0x3C), Is.True);
            RunFor(machine, 100_000);
            Assert.That(RequestRegister(machine, 0x20) & 0x08, Is.EqualTo(0x08), "IRQ 3");
            Assert.That(machine.Bus.ReadIO(0x2F8), Is.EqualTo(0x5A));

            RunFor(machine, 500_000);
            Assert.That(machine.Bus.ReadIO(0x2FD) & 0x01, Is.EqualTo(0), "the second is still on the line");
            RunFor(machine, 600_000);
            Assert.That(machine.Bus.ReadIO(0x2FD) & 0x01, Is.EqualTo(1), "data ready");
            Assert.That(machine.Bus.ReadIO(0x2F8), Is.EqualTo(0x3C));
            machine.Dispose();
        }

        /// <summary>
        /// COM2 sends a character written to its port.
        /// </summary>
        [Test]
        public void Com2_SendsACharacter()
        {
            PcAt486Machine machine = WaitingMachine();
            List<byte> sent = new List<byte>();
            machine.SerialCard(1).Line.Console.OnByteOutput += b => sent.Add(b);
            machine.Run(IdleInstructions);

            machine.Bus.WriteIO(0x2F8, 0xA7);
            RunFor(machine, 5_000_000);

            Assert.That(sent, Is.EqualTo(new byte[] { 0xA7 }));
            machine.Dispose();
        }

        /// <summary>
        /// The second IDE channel, asleep in the scheduler, gets IDENTIFY PACKET DEVICE for the CD-ROM drive: the drive's data
        /// comes, with IRQ 15.
        /// </summary>
        [Test]
        public void SecondIdeChannel_AnswersACommand()
        {
            PcAt486Machine machine = WaitingMachine();
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            StartWaiting(machine);
            Assert.That(IsScheduled(machine, "IDE channel 2"), Is.True, "the channel is registered with the scheduler");
            machine.Run(IdleInstructions);

            machine.Bus.WriteIO(0x176, 0xA0);
            machine.Bus.WriteIO(0x177, 0xA1);
            RunFor(machine, 20_000_000);

            Assert.That(RequestRegister(machine, 0xA0) & 0x80, Is.EqualTo(0x80), "IRQ 15");
            byte status = machine.Bus.ReadIO(0x177);
            Assert.That(status & 0x88, Is.EqualTo(0x08), "not busy, data request; status " + status.ToString("X2"));
            Assert.That(machine.Bus.ReadIO16(0x170) & 0xC000, Is.EqualTo(0x8000), "word 0 of a packet device");
            machine.Dispose();
        }

        private static PcAt486Machine WaitingMachine()
        {
            PcAt486Machine machine = new PcAt486Machine();
            StartWaiting(machine);
            return machine;
        }

        // The processor stands on a jump to itself with interrupts off, so only the chips do anything.
        private static void StartWaiting(PcAt486Machine machine)
        {
            machine.Bus.WriteMemory(ProgramAt, 0xEB);
            machine.Bus.WriteMemory(ProgramAt + 1, 0xFE);
            Cpu8086 cpu = machine.Cpu80x86;
            cpu.Registers.CS = 0;
            cpu.Registers.State.CsShadowSelector = 0;
            cpu.Registers.State.CsBase = 0;
            cpu.Registers.IP = ProgramAt;
        }

        private static void RunFor(PcAt486Machine machine, long nanoseconds)
        {
            long end = machine.DeviceScheduler!.CurrentTime.Nanoseconds + nanoseconds;
            while (machine.DeviceScheduler!.CurrentTime.Nanoseconds < end) machine.Run(100);
            Assert.That(machine.Cpu80x86.Registers.IP, Is.EqualTo(ProgramAt), "the processor still waits");
        }

        private static bool IsScheduled(PcAt486Machine machine, string name)
        {
            List<string> info = machine.DeviceScheduler!.GetScheduledDeviceInfo();
            return info.Contains(name + ":");
        }

        // Interrupt request register of an 8259A: OCW3 0Ah, then a read of the same port.
        private static int RequestRegister(PcAt486Machine machine, ushort port)
        {
            machine.Bus.WriteIO(port, 0x0A);
            return machine.Bus.ReadIO(port);
        }
    }
}
