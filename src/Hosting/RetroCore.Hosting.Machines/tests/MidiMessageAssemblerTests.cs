//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Audio;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The MIDI byte stream put together into whole messages, by the rules of the MIDI 1.0
    /// Detailed Specification.
    /// </summary>
    [TestFixture]
    public sealed class MidiMessageAssemblerTests
    {
        /// <summary>Two-byte and one-byte channel messages, with running status.</summary>
        [Test]
        public void ChannelMessages_WithRunningStatus()
        {
            Assert.That(Run(0x90, 0x3C, 0x64, 0x40, 0x00, 0xC1, 0x05, 0x06),
                Is.EqualTo(new[] { "90 3C 64", "90 40 00", "C1 05", "C1 06" }));
        }

        /// <summary>A real-time byte between the data bytes of a message goes out at once and changes nothing.</summary>
        [Test]
        public void RealTimeByte_InsideAMessage_GoesOutAtOnce()
        {
            Assert.That(Run(0x90, 0x3C, 0xF8, 0x64), Is.EqualTo(new[] { "F8", "90 3C 64" }));
        }

        /// <summary>System exclusive data goes out whole with its F7h; a data byte after it has no status and is ignored.</summary>
        [Test]
        public void SystemExclusive_GoesOutWhole_AndClearsTheRunningStatus()
        {
            Assert.That(Run(0x90, 0x3C, 0x64, 0xF0, 0x41, 0x10, 0xF7, 0x3C, 0x64),
                Is.EqualTo(new[] { "90 3C 64", "F0 41 10 F7" }));
        }

        /// <summary>A status byte other than real time ends system exclusive data, which goes out as it came.</summary>
        [Test]
        public void StatusByte_EndsSystemExclusive()
        {
            Assert.That(Run(0xF0, 0x7E, 0xF8, 0x01, 0xB0, 0x07, 0x7F),
                Is.EqualTo(new[] { "F8", "F0 7E 01", "B0 07 7F" }));
        }

        /// <summary>System common messages take their own data counts and clear the running status; data with no status is ignored.</summary>
        [Test]
        public void SystemCommon_AndDataWithNoStatus()
        {
            Assert.That(Run(0x40, 0xF2, 0x10, 0x20, 0x30, 0xF6, 0xF3, 0x02, 0xF4, 0x11),
                Is.EqualTo(new[] { "F2 10 20", "F6", "F3 02" }));
        }

        private static string[] Run(params byte[] bytes)
        {
            Recorder device = new Recorder();
            MidiMessageAssembler assembler = new MidiMessageAssembler(device);
            for (int i = 0; i < bytes.Length; i++) assembler.Write(bytes[i]);
            return device.Messages.ToArray();
        }

        private sealed class Recorder : IMidiOutputDevice
        {
            public List<string> Messages { get; } = new List<string>();

            public string Name => "recorder";

            public void SendShort(byte status, byte data1, byte data2, int length)
            {
                byte[] all = { status, data1, data2 };
                Messages.Add(BitConverter.ToString(all, 0, length).Replace('-', ' '));
            }

            public void SendSystemExclusive(byte[] data, int count)
            {
                Messages.Add(BitConverter.ToString(data, 0, count).Replace('-', ' '));
            }

            public void Dispose()
            {
            }
        }
    }
}
