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
    /// The inputs of the CTC on the board (Kontiki-100 Teknisk Beskrivelse Rev. C, 3.2 and figure 3.1).
    /// </summary>
    [TestFixture]
    public sealed class Tiki100CtcWiringTests
    {
        /// <summary>
        /// The manual's own example: control word 45 and time constant 13 on channel 0 divide the 2 MHz clock on its
        /// input for 9600 baud. Channel 2 counts its pulses and channel 3 those of channel 2; channel 1 has the
        /// 2 MHz clock too.
        /// </summary>
        [Test]
        public void ChannelsCount_WhatFigure31Connects()
        {
            const uint program = 0x4000;
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            m.Bus.WriteMemory(program, 0x18);       // JR $
            m.Bus.WriteMemory(program + 1, 0xFE);
            m.Z80.Registers.PC = program;
            byte[] words = { 0x1B, 0x45, 0x1B, 100, 0x1A, 0x45, 0x1A, 10, 0x19, 0x45, 0x19, 200, 0x18, 0x45, 0x18, 13 };
            for (int i = 0; i < words.Length; i += 2) m.Bus.WriteIO(words[i], words[i + 1]);

            long start = m.DeviceScheduler!.CurrentTick;
            for (int look = 0; look < 200; look++)
            {
                m.Run(7);
                long pulses = (m.DeviceScheduler.CurrentTick - start) / 2;
                Assert.That(m.Bus.ReadIO(0x18), Is.EqualTo((byte)(13 - (pulses % 13))), "channel 0: 2 MHz");
                Assert.That(m.Bus.ReadIO(0x19), Is.EqualTo((byte)(200 - (pulses % 200))), "channel 1: 2 MHz");
                Assert.That(m.Bus.ReadIO(0x1A), Is.EqualTo((byte)(10 - (pulses / 13 % 10))), "channel 2: the output of channel 0");
                Assert.That(m.Bus.ReadIO(0x1B), Is.EqualTo((byte)(100 - (pulses / 130 % 100))), "channel 3: the output of channel 2");
            }
        }
    }
}
