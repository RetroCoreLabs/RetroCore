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

        /// <summary>
        /// A word or a dword goes straight when all its bytes are on one page of plain memory, low
        /// byte first, and gives what the bus gives. One that reaches the next page is left to the
        /// bus, as the next page may be a register or another bank.
        /// </summary>
        [Test]
        public void WordsAndDwords_GoStraightOnlyInsideOnePage_AndMatchTheBus()
        {
            SystemBus bus = new SystemBus();
            PagedDevice device = new PagedDevice();
            bus.AttachMemoryDevice(device);
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(device);
            for (int i = 0; i < 0x80; i++)
            {
                device.Cells[i] = (byte)(i * 7 + 3);
            }

            for (uint address = 0; address <= 0x801; address++)
            {
                bool plain = address <= 0x7FF && ((address & 0x7F) >> 4) != PagedDevice.RegisterPage;
                uint inPage = address & 0x0F;
                string where = "address " + address.ToString("X3");
                Assert.That(window.TryReadWord(address, out ushort word), Is.EqualTo(plain && inPage <= 0x0E), where + ": word");
                Assert.That(window.TryReadDword(address, out uint dword), Is.EqualTo(plain && inPage <= 0x0C), where + ": dword");
                Assert.That(word, Is.EqualTo(plain && inPage <= 0x0E ? bus.ReadMemory16(address) : (ushort)0), where + ": word");
                Assert.That(dword, Is.EqualTo(plain && inPage <= 0x0C ? bus.ReadMemory32(address) : 0u), where + ": dword");
            }

            Assert.That(window.TryWriteWord(0x011, 0xA55A), Is.True);
            Assert.That(bus.ReadMemory16(0x011), Is.EqualTo((ushort)0xA55A), "low byte first");
            Assert.That(window.TryWriteDword(0x020, 0x12345678), Is.True);
            Assert.That(bus.ReadMemory32(0x020), Is.EqualTo(0x12345678u));
            byte last = device.Cells[0x01F];
            Assert.That(window.TryWriteWord(0x01F, 0xFFFF), Is.False, "over the end of a page");
            Assert.That(window.TryWriteDword(0x01D, 0xFFFFFFFF), Is.False, "over the end of a page");
            Assert.That(device.Cells[0x01F], Is.EqualTo(last), "a refused write changes nothing");
            uint readOnly = (uint)PagedDevice.ReadOnlyPage << 4;
            Assert.That(window.TryWriteWord(readOnly, 0x1111), Is.False, "a page with no write table entry");
            Assert.That(window.TryWriteDword(readOnly, 0x11111111), Is.False, "a page with no write table entry");

            MemoryAccessedHandler watcher = (uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) => { };
            bus.MemoryAccessed += watcher;
            Assert.That(window.TryReadWord(0, out _) || window.TryReadDword(0, out _) || window.TryWriteWord(0, 0) || window.TryWriteDword(0, 0), Is.False, "someone watches the bus");
            bus.MemoryAccessed -= watcher;
            device.IsEnabled = false;
            Assert.That(window.TryReadWord(0, out _) || window.TryReadDword(0, out _) || window.TryWriteWord(0, 0) || window.TryWriteDword(0, 0), Is.False, "a switched-off device");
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

        /// <summary>
        /// A block is the aligned 16 bytes round the address, the lowest address in the lowest bits, and is
        /// refused on a page that is not plain memory and while the window is closed.
        /// </summary>
        [Test]
        public void Block_IsTheAligned16BytesOfThePage()
        {
            SystemBus bus = new SystemBus();
            PagedDevice device = new PagedDevice();
            bus.AttachMemoryDevice(device);
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(device);
            for (int i = 0; i < 0x80; i++)
            {
                device.Cells[i] = (byte)(i * 7 + 3);
            }

            Assert.That(window.TryReadBlock(0x2B, out ulong low, out ulong high), Is.True);
            for (int i = 0; i < 8; i++)
            {
                Assert.That((byte)(low >> (8 * i)), Is.EqualTo(device.Cells[0x20 + i]), "byte " + i);
                Assert.That((byte)(high >> (8 * i)), Is.EqualTo(device.Cells[0x28 + i]), "byte " + (8 + i));
            }
            Assert.That(window.TryReadBlock((uint)PagedDevice.RegisterPage << 4, out _, out _), Is.False, "a register page");
            bus.SetMemoryIntercept(new NothingIntercept());
            Assert.That(window.TryReadBlock(0x20, out _, out _), Is.False, "closed");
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
            AssertClosed(window, "switched off");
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

        /// <summary>
        /// The window on the bus's own memory gives what the bus gives, straight only on pages that
        /// one RAM or ROM range holds whole: not where a device answers, where two ranges meet on a
        /// page, on a mirrored range, or for a write into ROM.
        /// </summary>
        [Test]
        public void OwnMemory_IsStraightOnWholePagesOfOneRange_AndMatchesTheBus()
        {
            SystemBus bus = new SystemBus();
            byte[] low = Pattern(0x3800, 1);
            byte[] rom = Pattern(0x2000, 2);
            bus.InstallFastMemory(0x0000, 0x37FF, low, false, "RAM");
            bus.InstallFastMemory(0x3800, 0x3FFF, Pattern(0x800, 3), false, "Half a page");
            bus.InstallFastMemory(0x5000, 0x6FFF, rom, true, "ROM");
            bus.InstallFastMemory(0x7000, 0x8FFF, Pattern(0x1000, 4), true, "Mirrored ROM");
            PagedDevice device = new PagedDevice();
            bus.AttachMirroredMemoryDevice(device, 0x7FF);
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(0xBFFF);

            for (uint page = 0; page < 0xE; page++)
            {
                bool ram = page < 3;
                bool plain = ram || page == 5 || page == 6;
                for (uint offset = 0; offset < 0x1000; offset += 0x3FF)
                {
                    uint address = (page << 12) + offset;
                    string where = "address " + address.ToString("X4");
                    Assert.That(window.TryRead(address, out byte value), Is.EqualTo(plain), where + ": read");
                    Assert.That(value, Is.EqualTo(plain ? bus.ReadMemory(address) : (byte)0), where);
                    Assert.That(window.TryWrite(address, (byte)(value + 1)), Is.EqualTo(ram), where + ": write");
                    if (ram)
                    {
                        Assert.That(bus.ReadMemory(address), Is.EqualTo((byte)(value + 1)), where + ": written");
                    }
                }
            }
            Assert.That(rom, Is.EqualTo(Pattern(0x2000, 2)), "the ROM is as it was");
        }

        /// <summary>
        /// The window on the bus's own memory follows every change of the memory map, and is closed
        /// while anyone watches the bus.
        /// </summary>
        [Test]
        public void OwnMemory_FollowsTheMap_AndClosesWhileAnyoneWatches()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0x3FFF, new byte[0x4000], false, "RAM");
            PagedMemoryWindow window = bus.OpenPagedMemoryWindow(0x7FFF);

            // An overlay takes away its own page only.
            bus.InstallOverlay(0x1800, 0x18FF, Pattern(0x100, 5), readOnly: true, "Overlay", enabled: true);
            Assert.That(window.TryRead(0x1000, out _), Is.False, "the overlay's page");
            Assert.That(window.TryWrite(0x1000, 1), Is.False, "the overlay's page");
            Assert.That(window.TryRead(0x2000, out _), Is.True, "the next page");
            bus.SetOverlayEnabled("Overlay", false);
            Assert.That(window.TryRead(0x1800, out _), Is.True, "overlay off");

            // Memory put in, taken out and replaced.
            Assert.That(window.TryRead(0x4000, out _), Is.False);
            byte[] more = new byte[0x1000];
            bus.InstallFastMemory(0x4000, 0x4FFF, more, false, "More");
            Assert.That(window.TryWrite(0x4001, 0x55), Is.True);
            Assert.That(more[1], Is.EqualTo((byte)0x55));
            bus.RemoveFastMemory(0x4000);
            Assert.That(window.TryRead(0x4001, out _), Is.False, "taken out");
            bus.InstallFastMemory(0x4000, 0x4FFF, new byte[0x1000], false, "Other");
            Assert.That(window.TryRead(0x4001, out byte value), Is.True);
            Assert.That(value, Is.EqualTo((byte)0), "the new memory, not the old");

            MemoryAccessedHandler watcher = (uint address, int space, byte seen, bool isWrite, string region, MemoryAccessType type) => { };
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
            bus.SetMemoryIntercept(new NothingIntercept());
            AssertClosed(window, "intercept");
            bus.SetMemoryIntercept(null);
            AssertOpen(window, "nobody watches");

            bus.SetAddressBusMask(12);
            Assert.That(window.TryWrite(0x1002, 0x66), Is.True);
            Assert.That(bus.ReadMemory(0x0002), Is.EqualTo((byte)0x66), "the bus drops A12 and up, so does the window");
        }

        private static byte[] Pattern(int length, int seed)
        {
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++)
            {
                bytes[i] = (byte)(i * 7 + (i >> 8) + seed * 31);
            }
            return bytes;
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
            private bool _isEnabled = true;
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
            public event ChipEnabledChangedHandler? EnabledChanged;
            public bool IsEnabled
            {
                get => _isEnabled;
                set
                {
                    _isEnabled = value;
                    EnabledChanged?.Invoke();
                }
            }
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
