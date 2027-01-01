//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// The wires to the inputs of the counter chip, from "KONTIKI-100 Teknisk beskrivelse, rev. C", Figure 3.1 (page 1.12):
    /// 2 MHz to channels 0 and 1, channel 0 to channel 2, channel 2 to channel 3. The chip runs at 4 MHz (page 1.10).
    /// </summary>
    [TestFixture]
    public class Tiki100CounterWiringTests
    {
        private const ushort Channel0 = 0x18;
        private const byte Counter = 0x47;      // counter mode, reset, time constant follows
        private const byte TimerBy16 = 0x07;    // timer mode, reset, time constant follows

        private static Tiki100Machine MachineWith(ushort port, byte control, byte constant)
        {
            Tiki100Machine machine = new Tiki100Machine();
            Program(machine, port, control, constant);
            return machine;
        }

        private static void Program(Tiki100Machine machine, ushort port, byte control, byte constant)
        {
            machine.Bus.WriteIO(port, control);
            machine.Bus.WriteIO(port, constant);
        }

        /// <summary>
        /// Channels 0 and 1 count 2 MHz: 100 counts in 200 clocks of the 4 MHz.
        /// </summary>
        /// <param name="channel">
        /// Channel number.
        /// </param>
        [TestCase(0)]
        [TestCase(1)]
        public void ChannelsZeroAndOne_CountTwoMegahertz(int channel)
        {
            ushort port = (ushort)(Channel0 + channel);
            Tiki100Machine machine = MachineWith(port, Counter, 250);

            machine.DeviceScheduler!.ProcessTicks(200);

            Assert.That(machine.Bus.ReadIO(port), Is.EqualTo(150));
        }

        /// <summary>
        /// Channel 2 counts the zero counts of channel 0, and channel 3 those of channel 2.
        /// </summary>
        [Test]
        public void ChannelZeroDrivesTwo_AndTwoDrivesThree()
        {
            Tiki100Machine machine = MachineWith(Channel0 + 3, Counter, 200);
            Program(machine, Channel0 + 2, Counter, 10);
            Program(machine, Channel0, TimerBy16, 1);

            machine.DeviceScheduler!.ProcessTicks(16 * 10 * 7 + 16 * 4);

            Assert.That(machine.Bus.ReadIO(Channel0 + 2), Is.EqualTo(6), "channel 2 has seen 74 zero counts");
            Assert.That(machine.Bus.ReadIO(Channel0 + 3), Is.EqualTo(193), "channel 3 has seen 7");
        }
    }
}
