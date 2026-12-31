//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The bus tells about its 16-bit word I/O accesses (<c>IOWordAccessed</c>): a read after
    /// it, with the word read; a write just before the device takes it; nothing when no device
    /// answers the port.
    /// </summary>
    [TestFixture]
    public class IOWordAccessedTests
    {
        /// <summary>A device of eight word ports from port 0x100 that remembers what was written.</summary>
        private sealed class WordPorts : IIODevice16
        {
            public readonly ushort[] Words = new ushort[8];

            /// <summary>How many accesses had been told about when the last write reached the device.</summary>
            public int ToldWhenWritten = -1;

            public List<string>? Told;

            public string Name => "word ports";
            public string ChipType => "test";
            public bool IsEnabled { get; set; } = true;
            public uint IOBase => 0x100;
            public uint IOLength => 8;
            public ushort InterruptBits => 0;
            public ushort IdentCode => 0;

            public void Reset() { }
            public void Clock() { }
            public ushort Identify(ushort level) => 0;
            public bool IsMappedPort(uint port) => port >= 0x100 && port < 0x108;
            public ushort ReadPort16(uint port) => Words[port - 0x100];

            public ushort PeekPort16(uint port) => Words[port - 0x100];

            public void WritePort16(uint port, ushort value)
            {
                ToldWhenWritten = Told?.Count ?? 0;
                Words[port - 0x100] = value;
            }
        }

        private SystemBus _bus = null!;
        private WordPorts _device = null!;
        private readonly List<string> _told = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _told.Clear();
            _bus = new SystemBus();
            _device = new WordPorts { Told = _told };
            _bus.AttachIODevice16(_device);
            ((IWordIoAccessSource)_bus).IOWordAccessed += (uint port, ushort value, bool isWrite) =>
                _told.Add((isWrite ? "write " : "read ") + port.ToString("X") + " " + value.ToString("X4"));
        }

        [Test]
        public void ARead_IsToldAfterIt_WithTheWordRead()
        {
            _device.Words[2] = 0xBEEF;

            Assert.That(_bus.ReadIOWord(0x102, out ushort value), Is.True);

            Assert.That(value, Is.EqualTo(0xBEEF));
            Assert.That(_told, Is.EqualTo(new[] { "read 102 BEEF" }));
        }

        [Test]
        public void AWrite_IsToldJustBeforeTheDeviceTakesIt()
        {
            Assert.That(_bus.WriteIOWord(0x103, 0x1234), Is.True);

            Assert.That(_told, Is.EqualTo(new[] { "write 103 1234" }));
            Assert.That(_device.ToldWhenWritten, Is.EqualTo(1), "told before the device got the word");
            Assert.That(_device.Words[3], Is.EqualTo(0x1234));
        }

        [Test]
        public void APortNoDeviceAnswers_IsNotTold()
        {
            Assert.That(_bus.ReadIOWord(0x200, out _), Is.False);
            Assert.That(_bus.WriteIOWord(0x200, 1), Is.False);

            Assert.That(_told, Is.Empty);
        }
    }
}
