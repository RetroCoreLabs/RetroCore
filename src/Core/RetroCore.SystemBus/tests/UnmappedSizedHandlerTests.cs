//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// <see cref="MemorySpace.UnmappedSizedHandler"/>: an access nothing answers is reported once,
    /// with its width, instead of once per byte.
    /// </summary>
    [TestFixture]
    public class UnmappedSizedHandlerTests
    {
        private const uint Nowhere = 0x7000_0010;

        [Test]
        public void WordWriteToNothing_IsOneReportOfFourBytes()
        {
            SystemBus bus = BusWith(out Log log, out int[] byteReports);

            bus.WritePhysical32(Nowhere, 0, 0x1234_5678);

            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(log.Address, Is.EqualTo(Nowhere));
            Assert.That(log.Width, Is.EqualTo(4));
            Assert.That(log.IsRead, Is.False);
            Assert.That(byteReports[0], Is.EqualTo(0), "the byte-wide handler is not called when the sized one is set");
        }

        [Test]
        public void HalfWordReadOfNothing_IsOneReportOfTwoBytes_AndReadsTheDefault()
        {
            SystemBus bus = BusWith(out Log log, out _);

            ushort value = bus.ReadPhysical16(Nowhere, 0);

            Assert.That(value, Is.EqualTo((ushort)0xFFFF));
            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(log.Width, Is.EqualTo(2));
            Assert.That(log.IsRead, Is.True);
        }

        [Test]
        public void ByteWriteToNothing_IsOneReportOfOneByte()
        {
            SystemBus bus = BusWith(out Log log, out _);

            bus.WritePhysical(Nowhere + 3, 0, 0x80);

            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(log.Address, Is.EqualTo(Nowhere + 3));
            Assert.That(log.Width, Is.EqualTo(1));
        }

        [Test]
        public void WordReadOfRam_IsNotReported()
        {
            SystemBus bus = BusWith(out Log log, out _);
            byte[] ram = new byte[16];
            ram[0] = 0xAB;
            bus.GetSpace(0)!.InstallFastMemory(0, 15, ram, isReadOnly: false, "RAM");

            Assert.That(bus.ReadPhysical32(0, 0), Is.EqualTo(0xAB00_0000u));
            Assert.That(log.Count, Is.EqualTo(0));
        }

        [Test]
        public void WithoutTheSizedHandler_TheByteHandlerSeesEveryByte()
        {
            // The old behaviour, unchanged: a 4-byte access is reported once per byte.
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("A");
            int[] byteReports = new int[1];
            bus.SetSpaceUnmappedAccessHandler(0, (address, space, isRead) => byteReports[0]++);

            bus.WritePhysical32(Nowhere, 0, 0);

            Assert.That(byteReports[0], Is.EqualTo(4));
        }

        private static SystemBus BusWith(out Log log, out int[] byteReports)
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("A");
            int[] bytes = new int[1];
            bus.SetSpaceUnmappedAccessHandler(0, (address, space, isRead) => bytes[0]++);
            Log l = new Log();
            bus.GetSpace(0)!.UnmappedSizedHandler = l.OnUnmapped;
            log = l;
            byteReports = bytes;
            return bus;
        }

        private sealed class Log
        {
            public int Count;
            public uint Address;
            public int Width;
            public bool IsRead;

            public void OnUnmapped(uint address, int space, int widthBytes, bool isRead)
            {
                Count++;
                Address = address;
                Width = widthBytes;
                IsRead = isRead;
            }
        }
    }
}
