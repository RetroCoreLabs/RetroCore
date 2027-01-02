//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Chips.Zilog.SIO;
using NUnit.Framework;

namespace RetroCore.Chips.Zilog.Tests
{
    /// <summary>
    /// What a program sets in a write-only register of a Zilog chip is what the Chip Inspector shows under its name.
    /// </summary>
    [TestFixture]
    public sealed class RegistersByNameTests
    {
        private const uint CtcPort = 0x20;

        /// <summary>
        /// A control word that asks for a time constant, the time constant, and the vector of channel 0.
        /// </summary>
        [Test]
        public void Ctc_ControlWord_TimeConstant_AndVector()
        {
            Z80CTC ctc = new Z80CTC(CtcPort, "CTC0");
            ctc.WritePort(CtcPort, 0x40);
            ctc.WritePort(CtcPort + 1, 0xA5);
            Assert.That(Shown(ctc, "ControlWord", 1), Is.EqualTo(0xA7), "the channel stands still until its time constant comes");

            ctc.WritePort(CtcPort + 1, 0x33);
            Assert.That(Shown(ctc, "TimeConstant", 1), Is.EqualTo(0x33));
            Assert.That(Shown(ctc, "ControlWord", 1), Is.EqualTo(0xA1), "the time constant is no longer awaited");
            Assert.That(Shown(ctc, "Vector"), Is.EqualTo(0x40));
        }

        /// <summary>
        /// Vector, mode, lines and interrupt settings of a port, at the address the map of this layout gives.
        /// </summary>
        /// <param name="layout">
        /// How the two address pins are wired.
        /// </param>
        [TestCase(PioRegisterMap.Standard)]
        [TestCase(PioRegisterMap.Alternate)]
        public void Pio_SettingsOfPortB(PioRegisterMap layout)
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0", layout);
            Assert.That(ChipRegisterInspection.TryResolveRegister(pio, "ControlB", out ChipRegisterDescriptor? control), Is.True);
            uint port = (uint)control!.Offset;

            pio.WritePort(port, 0x10);      // vector
            pio.WritePort(port, 0xFF);      // mode 3, lines follow
            pio.WritePort(port, 0x0F);
            pio.WritePort(port, 0x97);      // interrupts on, mask follows
            pio.WritePort(port, 0xFE);

            Assert.That(Shown(pio, "Vector", 1), Is.EqualTo(0x10));
            Assert.That(Shown(pio, "Mode", 1), Is.EqualTo(3));
            Assert.That(Shown(pio, "InputLines", 1), Is.EqualTo(0x0F));
            Assert.That(Shown(pio, "InterruptMask", 1), Is.EqualTo(0xFE));
            Assert.That(Shown(pio, "InterruptControl", 1) & (ulong)Z80PioInterruptBits.InterruptEnable, Is.Not.Zero);
            Assert.That(Shown(pio, "Vector", 0), Is.Zero, "port A was not touched");
        }

        /// <summary>
        /// The write registers of both channels; showing one leaves the register pointer where the program put it.
        /// </summary>
        [Test]
        public void Scc_WriteRegisters_AndThePointerStays()
        {
            Z8530SCC scc = new Z8530SCC("scc-test");
            scc.Reset();
            scc.WriteByte(1, 12);           // point at WR12 of channel A: point high, 4
            scc.WriteByte(1, 0x5A);
            scc.WriteByte(0, 4);            // WR4 of channel B
            scc.WriteByte(0, 0x44);

            scc.WriteByte(1, 12);
            Assert.That(Shown(scc, "WR12TimeConstantLow", 0), Is.EqualTo(0x5A));
            Assert.That(Shown(scc, "WR4Modes", 1), Is.EqualTo(0x44));
            scc.WriteByte(1, 0xA5);
            Assert.That(Shown(scc, "WR12TimeConstantLow", 0), Is.EqualTo(0xA5), "the pointer still stood at WR12");
        }

        /// <summary>
        /// The write registers of the SIO, one set for each channel.
        /// </summary>
        [Test]
        public void Sio_WriteRegistersOfEachChannel()
        {
            Z80SIO2 sio = new Z80SIO2(0x00, "sio-test");
            Assert.That(ChipRegisterInspection.TryResolveRegister(sio, "ControlB", out ChipRegisterDescriptor? control), Is.True);
            uint port = (uint)control!.Offset;
            sio.WritePort(port, 2);
            sio.WritePort(port, 0xE0);
            sio.WritePort(port, 4);
            sio.WritePort(port, 0x44);

            Assert.That(Shown(sio, "WR2Vector", 1), Is.EqualTo(0xE0));
            Assert.That(Shown(sio, "WR4Modes", 1), Is.EqualTo(0x44));
            Assert.That(Shown(sio, "WR4Modes", 0), Is.Zero);
        }

        /// <summary>
        /// The two channels of the SCC and of the SIO are shown as channel A and channel B and the two ports of the PIO
        /// as port A and port B, as their data sheets write them. The four channels of the CTC keep their numbers.
        /// </summary>
        [Test]
        public void Channels_AreShownAsTheDataSheetsNameThem()
        {
            Z8530SCC scc = new Z8530SCC("scc-test");
            Assert.That(ChannelShown(scc, "WR4Modes", 0), Is.EqualTo("channel A"));
            Assert.That(ChannelShown(scc, "WR4Modes", 1), Is.EqualTo("channel B"));

            Z80SIO2 sio = new Z80SIO2(0x00, "sio-test");
            Assert.That(ChannelShown(sio, "WR4Modes", 0), Is.EqualTo("channel A"));
            Assert.That(ChannelShown(sio, "WR4Modes", 1), Is.EqualTo("channel B"));

            Z80PIO pio = new Z80PIO(0x00, "PIO0", PioRegisterMap.Standard);
            Assert.That(ChannelShown(pio, "Mode", 0), Is.EqualTo("port A"));
            Assert.That(ChannelShown(pio, "Mode", 1), Is.EqualTo("port B"));

            Z80CTC ctc = new Z80CTC(CtcPort, "CTC0");
            Assert.That(ChannelShown(ctc, "TimeConstant", 0), Is.EqualTo("ch0"));
            Assert.That(ChannelShown(ctc, "TimeConstant", 3), Is.EqualTo("ch3"));
        }

        private static string ChannelShown(object chip, string register, int channel)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? found), Is.True, register + " is not listed");
            Assert.That(found!.ChannelCount, Is.GreaterThan(channel), register + " has no such channel");
            return found.ChannelLabel(channel);
        }

        private static ulong Shown(object chip, string register, int channel = 0)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? found), Is.True, register + " is not listed");
            return ChipRegisterInspection.ReadRegister(chip, found!, channel, live: false);
        }
    }
}
