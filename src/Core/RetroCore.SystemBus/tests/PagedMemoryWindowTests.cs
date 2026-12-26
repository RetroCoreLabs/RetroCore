//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The paged memory window: a CPU reads and writes a paged device's plain memory straight
    /// only while that is the same as going through the bus, and the bus closes the window for
    /// everything that would make it differ.
    /// </summary>
    [TestFixture]
    public class PagedMemoryWindowTests
    {
        [Test]
        public void OpenWindow_ReadsAndWritesTheSameBytesAsTheBus_OnEveryAddress()
        {
            SystemBus bus = new SystemBus();
            PagedDevice device = new PagedDevice();
            bus.AttachMemoryDevice(device);
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(device);
            for (int i = 0; i < 0x80; i++)
            {
                device.Cells[i] = (byte)(i * 7 + 3);
            }

            Assert.That(window.ReadPages, Is.Not.Null, "open on a bus with nothing else on it");
            for (uint address = 0; address <= 0x7FF; address++)
            {
                int readsBefore = device.ByteReads;
                byte busValue = bus.ReadMemory(address);
                bool bySelf = device.ByteReads != readsBefore;
                bool direct = window.TryRead(address, out byte value);
                bool registerPage = ((address & 0x7F) >> 4) == PagedDevice.RegisterPage;
                Assert.That(direct, Is.EqualTo(!registerPage), "address " + address.ToString("X3") + ": straight read only off the register page");
                Assert.That(bySelf, Is.True, "the bus reaches the device");
                if (direct)
                {
                    Assert.That(value, Is.EqualTo(busValue), "address " + address.ToString("X3"));
                }
            }

            // A write lands where the bus write lands, and the read-only page is left to the bus.
            Assert.That(window.TryWrite(0x012, 0xA5), Is.True);
            Assert.That(bus.ReadMemory(0x012), Is.EqualTo((byte)0xA5));
            Assert.That(bus.ReadMemory(0x092), Is.EqualTo((byte)0xA5), "the mirror one decode up");
            int writesBefore = device.ByteWrites;
            Assert.That(window.TryWrite((uint)PagedDevice.ReadOnlyPage << 4, 0x11), Is.False, "a page with no write table entry");
            Assert.That(device.ByteWrites, Is.EqualTo(writesBefore), "nothing written by the refused try");
            Assert.That(bus.ReadMemory(0x800), Is.EqualTo((byte)0xFF), "above the table: the device does not answer, the bus floats");
            Assert.That(window.TryRead(0x800, out _), Is.False);
        }

        [Test]
        public void Window_ClosesWhileAnyoneWatchesTheBus()
        {
            MemoryMapper mapper = new MemoryMapper();
            SystemBus bus = new SystemBus(mapper, new IOPortMapper());
            PagedDevice device = new PagedDevice();
            bus.AttachMemoryDevice(device);
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(device);
            MemoryAccessedHandler watcher = (uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) => { };

            bus.MemoryAccessed += watcher;
            AssertClosed(window, "MemoryAccessed subscriber");
            bus.MemoryAccessed -= watcher;
            AssertOpen(window, "no subscriber");

            using (MemoryStreamer streamer = new MemoryStreamer())
            {
                bus.MemoryStreamer = streamer;
                AssertClosed(window, "streamer");
                bus.MemoryStreamer = null;
            }
            AssertOpen(window, "no streamer");

            bus.SetMemoryIntercept(new NothingIntercept());
            AssertClosed(window, "intercept");
            bus.SetMemoryIntercept(null);
            AssertOpen(window, "no intercept");

            mapper.DebuggingEnabled = true;
            AssertClosed(window, "mapper logging");
            mapper.DebuggingEnabled = false;
            AssertOpen(window, "no mapper logging");
        }

        [Test]
        public void Window_ClosesWhileAnOverlayOrFastRangeCoversTheTable()
        {
            SystemBus bus = new SystemBus();
            PagedDevice device = new PagedDevice();
            bus.AttachMemoryDevice(device);
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(device);

            bus.InstallOverlay(0x0400, 0x0400, new byte[1], readOnly: true, "Patch", enabled: false);
            AssertOpen(window, "a disabled overlay changes nothing");
            bus.SetOverlayEnabled("Patch", true);
            AssertClosed(window, "an enabled overlay over a mirror of the table");
            bus.SetOverlayEnabled("Patch", false);
            AssertOpen(window, "overlay off again");

            bus.InstallFastMemory(0x1000, 0x10FF, new byte[0x100], false, "Above");
            AssertOpen(window, "a fast range above the table");
            bus.InstallFastMemory(0x0700, 0x07FF, new byte[0x100], false, "Inside");
            AssertClosed(window, "a fast range inside the table answers first");
            bus.RemoveFastMemory(0x0700);
            AssertOpen(window, "fast range removed");
        }

        [Test]
        public void Window_StaysClosedWhileAnotherDeviceIsAskedFirst()
        {
            SystemBus bus = new SystemBus();
            PagedDevice first = new PagedDevice();
            PagedDevice second = new PagedDevice();
            bus.AttachMemoryDevice(first);
            bus.AttachMemoryDevice(second);

            AssertClosed(bus.OpenPagedMemoryWindow(second), "the first device answers every address");
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(first);
            AssertOpen(window, "the first device's own window");
            bus.DetachDevice(first.Name);
            AssertClosed(window, "detached");
        }

        [Test]
        public void DisabledDevice_IsNotReadOrWrittenStraight()
        {
            SystemBus bus = new SystemBus();
            PagedDevice device = new PagedDevice();
            bus.AttachMemoryDevice(device);
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(device);
            device.Cells[5] = 0x42;

            device.IsEnabled = false;
            Assert.That(window.TryRead(5, out _), Is.False, "a switched-off device is left to the bus");
            Assert.That(window.TryWrite(5, 0x99), Is.False);
            Assert.That(bus.ReadMemory(5), Is.EqualTo((byte)0xFF), "and the bus floats there");
            device.IsEnabled = true;
            Assert.That(window.TryRead(5, out byte value), Is.True);
            Assert.That(value, Is.EqualTo((byte)0x42), "the refused write changed nothing");
        }

        [Test]
        public void Window_TakesTheBusAddressMaskFirst()
        {
            SystemBus bus = new SystemBus();
            PagedDevice device = new PagedDevice();
            bus.AttachMemoryDevice(device);
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(device);
            device.Cells[0x10] = 0x77;

            Assert.That(window.TryRead(0x1010, out _), Is.False, "above the table without a mask");
            bus.SetAddressBusMask(12);
            Assert.That(bus.ReadMemory(0x1010), Is.EqualTo((byte)0x77), "the bus drops A12 and up");
            Assert.That(window.TryRead(0x1010, out byte value), Is.True, "so does the window");
            Assert.That(value, Is.EqualTo((byte)0x77));
        }

        private static void AssertOpen(PagedMemoryWindow window, string what)
        {
            Assert.That(window.ReadPages, Is.Not.Null, what + ": read table");
            Assert.That(window.WritePages, Is.Not.Null, what + ": write table");
            Assert.That(window.TryRead(0, out _), Is.True, what + ": a read");
        }

        private static void AssertClosed(PagedMemoryWindow window, string what)
        {
            Assert.That(window.ReadPages, Is.Null, what + ": read table");
            Assert.That(window.WritePages, Is.Null, what + ": write table");
            Assert.That(window.TryRead(0, out _), Is.False, what + ": a read");
            Assert.That(window.TryWrite(0, 0), Is.False, what + ": a write");
        }

        // Eight 16-byte pages over 0x00-0x7F, mirrored up to 0x7FF (A7-A10 not decoded). Page 6
        // is a register (read through ReadByte, never straight), page 7 is read-only.
        private sealed class PagedDevice : IPagedMemoryDevice
        {
            public const int RegisterPage = 6;
            public const int ReadOnlyPage = 7;

            public readonly byte[] Cells = new byte[0x80];
            public int ByteReads;
            public int ByteWrites;
            private static int s_count;
            private readonly byte[]?[] _readPages = new byte[]?[8];
            private readonly byte[]?[] _writePages = new byte[]?[8];
            private readonly int[] _base = new int[8];

            public PagedDevice()
            {
                Name = "Paged" + (++s_count);
                for (int p = 0; p < 8; p++)
                {
                    _base[p] = p << 4;
                    _readPages[p] = p == RegisterPage ? null : Cells;
                    _writePages[p] = p == RegisterPage || p == ReadOnlyPage ? null : Cells;
                }
            }

            public string Name { get; }
            public string ChipType => "PagedDevice";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0;
            public uint EndAddress => 0x7FF;
            public uint Size => 0x800;
            public ushort MemoryType { get; set; }
            public int DirectPageShift => 4;
            public uint DirectAddressMask => 0x7F;
            public uint DirectLastAddress => 0x7FF;
            public byte[]?[] DirectReadPages => _readPages;
            public int[] DirectReadPageBase => _base;
            public byte[]?[] DirectWritePages => _writePages;
            public int[] DirectWritePageBase => _base;

            public bool IsMappedAddress(uint address) => address <= 0x7FF;

            public byte ReadByte(uint address)
            {
                ByteReads++;
                int offset = (int)(address & 0x7F);
                return (offset >> 4) == RegisterPage ? (byte)0xEE : Cells[offset];
            }

            public void WriteByte(uint address, byte value)
            {
                ByteWrites++;
                int offset = (int)(address & 0x7F);
                if ((offset >> 4) < ReadOnlyPage - 1)
                {
                    Cells[offset] = value;
                }
            }

            public void Reset()
            {
            }
        }

        private sealed class NothingIntercept : IMemoryIntercept
        {
            public bool TryReadMemory(uint address, out byte value)
            {
                value = 0;
                return false;
            }

            public bool TryWriteMemory(uint address, byte value) => false;
        }
    }
}
