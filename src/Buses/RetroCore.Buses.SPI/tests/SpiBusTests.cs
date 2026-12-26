//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Buses.SPI.Tests
{
    /// <summary>
    /// Select lines, the pulled-up MISO line and byte routing of <see cref="SpiBus"/>.
    /// </summary>
    [TestFixture]
    [Category("SPI")]
    public class SpiBusTests
    {
        /// <summary>
        /// A device that echoes each byte plus a fixed offset and records its select changes.
        /// </summary>
        private sealed class EchoDevice : ISpiDevice
        {
            private readonly byte _add;

            public EchoDevice(byte add)
            {
                _add = add;
            }

            public List<bool> SelectChanges { get; } = new List<bool>();

            public List<byte> Received { get; } = new List<byte>();

            public void SetSelected(bool selected)
            {
                SelectChanges.Add(selected);
            }

            public byte Exchange(byte mosi, SpiMode mode)
            {
                Received.Add(mosi);
                return (byte)(mosi + _add);
            }
        }

        [Test]
        public void NothingSelected_MisoReadsPullUp()
        {
            SpiBus bus = new SpiBus();
            EchoDevice dev = new EchoDevice(1);
            bus.Attach(dev, 0);

            Assert.That(bus.Exchange(0x10, SpiMode.Mode0), Is.EqualTo(0xFF));
            Assert.That(dev.Received.Count, Is.EqualTo(0), "an unselected device must not see the byte");
        }

        [Test]
        public void SelectedDevice_GetsByteAndDrivesMiso()
        {
            SpiBus bus = new SpiBus();
            EchoDevice dev0 = new EchoDevice(1);
            EchoDevice dev1 = new EchoDevice(2);
            bus.Attach(dev0, 0);
            bus.Attach(dev1, 1);

            bus.SetSelectLines(0xFD); // /SEL1 low
            Assert.That(bus.Exchange(0x10, SpiMode.Mode0), Is.EqualTo(0x12));
            Assert.That(dev0.Received.Count, Is.EqualTo(0));
            Assert.That(dev1.Received.Count, Is.EqualTo(1));
        }

        [Test]
        public void SelectChanges_AreReportedOnlyOnEdges()
        {
            SpiBus bus = new SpiBus();
            EchoDevice dev = new EchoDevice(0);
            bus.Attach(dev, 0);
            Assert.That(dev.SelectChanges, Is.EqualTo(new[] { false }), "attach reports the current level");

            bus.SetSelectLines(0xFE);
            bus.SetSelectLines(0xFE);
            bus.SetSelectLines(0xFF);
            Assert.That(dev.SelectChanges, Is.EqualTo(new[] { false, true, false }));
        }

        [Test]
        public void TwoSelected_CountsContention()
        {
            SpiBus bus = new SpiBus();
            bus.Attach(new EchoDevice(0), 0);
            bus.Attach(new EchoDevice(0), 1);
            bus.SetSelectLines(0xFC);
            bus.Exchange(0xF0, SpiMode.Mode0);
            Assert.That(bus.ContentionCount, Is.EqualTo(1));
        }
    }
}
