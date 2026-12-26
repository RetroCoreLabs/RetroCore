//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The port-access hook (<c>IOAccessed</c>) reports a 16-bit port access as the two byte
    /// accesses the devices see: the low byte at the port, then the high byte at port + 1.
    /// </summary>
    /// <remarks>
    /// An x86 <c>OUT DX, AX</c> to an 8-bit card's index / data pair (the VGA's 3CEh / 3CFh)
    /// writes the index to the first port and the data to the next. The hook used to report
    /// only the first byte, so a trace of the VGA graphics controller showed no data writes
    /// at all (measured on QNX 4's Photon, 2026-11-05).
    /// </remarks>
    [TestFixture]
    public class IOAccessedWordTests
    {
        /// <summary>A 16-bit write is reported as the low byte at the port and the high byte at port + 1.</summary>
        [Test]
        public void WriteIO16_ReportsBothBytes()
        {
            SystemBus bus = new SystemBus();
            byte[] ports = new byte[2];
            bus.AttachIODevice(new LambdaIOHandler(0x3CE, 0x3CF, (uint port) => 0xFF,
                (uint port, byte value) => ports[port - 0x3CE] = value, "index / data pair"));
            int count = 0;
            ushort[] seenPort = new ushort[4];
            byte[] seenValue = new byte[4];
            bool[] seenWrite = new bool[4];
            bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (count < 4)
                {
                    seenPort[count] = port;
                    seenValue[count] = value;
                    seenWrite[count] = isWrite;
                }
                count++;
            };

            bus.WriteIO16(0x3CE, 0x0F05);

            Assert.That(ports[0], Is.EqualTo(0x05), "the device gets the low byte at 3CEh");
            Assert.That(ports[1], Is.EqualTo(0x0F), "the device gets the high byte at 3CFh");
            Assert.That(count, Is.EqualTo(2), "one report per byte the devices saw");
            Assert.That(seenPort[0], Is.EqualTo(0x3CE));
            Assert.That(seenValue[0], Is.EqualTo(0x05));
            Assert.That(seenWrite[0], Is.True);
            Assert.That(seenPort[1], Is.EqualTo(0x3CF));
            Assert.That(seenValue[1], Is.EqualTo(0x0F));
            Assert.That(seenWrite[1], Is.True);
        }

        /// <summary>A 16-bit read is reported as the low byte at the port and the high byte at port + 1.</summary>
        [Test]
        public void ReadIO16_ReportsBothBytes()
        {
            SystemBus bus = new SystemBus();
            bus.AttachIODevice(new LambdaIOHandler(0x1F0, 0x1F1, (uint port) => port == 0x1F0 ? (byte)0x34 : (byte)0x12,
                (uint port, byte value) => { }, "data pair"));
            int count = 0;
            ushort[] seenPort = new ushort[4];
            byte[] seenValue = new byte[4];
            bool[] seenWrite = new bool[4];
            bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (count < 4)
                {
                    seenPort[count] = port;
                    seenValue[count] = value;
                    seenWrite[count] = isWrite;
                }
                count++;
            };

            ushort read = bus.ReadIO16(0x1F0);

            Assert.That(read, Is.EqualTo(0x1234));
            Assert.That(count, Is.EqualTo(2), "one report per byte the devices saw");
            Assert.That(seenPort[0], Is.EqualTo(0x1F0));
            Assert.That(seenValue[0], Is.EqualTo(0x34));
            Assert.That(seenWrite[0], Is.False);
            Assert.That(seenPort[1], Is.EqualTo(0x1F1));
            Assert.That(seenValue[1], Is.EqualTo(0x12));
            Assert.That(seenWrite[1], Is.False);
        }

        /// <summary>
        /// A write is reported before the device takes it, byte by byte, so whatever the device
        /// does about the write (raise an interrupt, ask for DMA) comes after it in a trace. A
        /// read is reported after the device answered, with its value.
        /// </summary>
        [Test]
        public void AWriteIsReportedBeforeTheDeviceTakesIt_AReadAfter()
        {
            SystemBus bus = new SystemBus();
            byte[] ports = new byte[2];
            bus.AttachIODevice(new LambdaIOHandler(0x2F8, 0x2F9, (uint port) => ports[port - 0x2F8],
                (uint port, byte value) => ports[port - 0x2F8] = value, "pair"));
            int count = 0;
            byte[] deviceHeld = new byte[8];
            bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (count < 8)
                {
                    deviceHeld[count] = ports[port - 0x2F8];
                }
                count++;
            };

            bus.WriteIO(0x2F8, 0x11);
            bus.WriteIO16(0x2F8, 0x3322);
            byte read = bus.ReadIO(0x2F9);

            Assert.That(count, Is.EqualTo(4));
            Assert.That(deviceHeld[0], Is.EqualTo(0x00), "8-bit write: the device has not taken 11h yet");
            Assert.That(deviceHeld[1], Is.EqualTo(0x11), "16-bit write, low byte: the device still holds the old 11h");
            Assert.That(deviceHeld[2], Is.EqualTo(0x00), "16-bit write, high byte: port + 1 has not taken 33h yet");
            Assert.That(read, Is.EqualTo(0x33));
            Assert.That(deviceHeld[3], Is.EqualTo(0x33), "a read is reported after the device answered");
        }
    }
}
