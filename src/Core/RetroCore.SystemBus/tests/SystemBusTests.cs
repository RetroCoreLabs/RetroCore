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
    /// Composition tests for the canonical <see cref="SystemBus"/> —
    /// verifies the fast-path, overlay, and device-dispatch tiers behave as
    /// a machine will exercise them. No hot-path timing — the throughput
    /// floor lives alongside the CPU perf gates, not here.
    /// </summary>
    [TestFixture]
    public class SystemBusTests
    {
        [Test]
        public void InstallFastMemory_RAM_ReadWriteRoundTrip()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x10000];
            bus.InstallFastMemory(0x0000, 0xFFFF, ram, isReadOnly: false, "RAM");

            bus.WriteMemory(0x1234, 0xAA);
            Assert.That(bus.ReadMemory(0x1234), Is.EqualTo((byte)0xAA));
            Assert.That(ram[0x1234], Is.EqualTo((byte)0xAA), "Fast path writes the byte[] directly.");
        }

        [Test]
        public void InstallFastMemory_ROM_SilentlyDiscardsWrites()
        {
            SystemBus bus = new SystemBus();
            byte[] rom = new byte[] { 0x11, 0x22, 0x33, 0x44 };
            bus.InstallFastMemory(0x0000, 0x0003, rom, isReadOnly: true, "ROM");

            bus.WriteMemory(0x0002, 0xFF);
            Assert.That(bus.ReadMemory(0x0002), Is.EqualTo((byte)0x33), "ROM contents unchanged after write.");
        }

        [Test]
        public void InstallFastMemory_ROM_MirroringViaAddressMask()
        {
            // 2KB ROM, 4KB region → ROM mirrored twice.
            SystemBus bus = new SystemBus();
            byte[] rom = new byte[0x800];
            for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i & 0xFF);
            bus.InstallFastMemory(0x0000, 0x0FFF, rom, isReadOnly: true, "ROM-Mirror");

            Assert.That(bus.ReadMemory(0x0005), Is.EqualTo((byte)0x05));
            Assert.That(bus.ReadMemory(0x0805), Is.EqualTo((byte)0x05), "Mirrored 2KB later.");
        }

        [Test]
        public void InstallOverlay_TogglesOverFastPathRAM()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x10000];
            bus.InstallFastMemory(0x0000, 0xFFFF, ram, isReadOnly: false, "RAM");

            byte[] rom = new byte[] { 0xC3, 0x00, 0x80 }; // JP 0x8000
            bus.InstallOverlay(0x0000, 0x0002, rom, readOnly: true, "BootRom", enabled: true);

            Assert.That(bus.ReadMemory(0x0000), Is.EqualTo((byte)0xC3), "Overlay wins over RAM when enabled.");

            bus.SetOverlayEnabled("BootRom", false);
            Assert.That(bus.ReadMemory(0x0000), Is.EqualTo((byte)0x00), "RAM visible when overlay disabled.");

            bus.SetOverlayEnabled("BootRom", true);
            Assert.That(bus.ReadMemory(0x0000), Is.EqualTo((byte)0xC3));
        }

        [Test]
        public void InstallOverlay_WriteThroughToRAMBelow_WhenROMOverlay()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x10000];
            bus.InstallFastMemory(0x0000, 0xFFFF, ram, isReadOnly: false, "RAM");

            byte[] rom = new byte[0x0003];
            bus.InstallOverlay(0x0000, 0x0002, rom, readOnly: true, "BootRom", enabled: true);

            bus.WriteMemory(0x0001, 0xAB);
            Assert.That(ram[0x0001], Is.EqualTo((byte)0xAB), "Write-through: RAM beneath the ROM overlay still captures writes.");
            Assert.That(bus.ReadMemory(0x0001), Is.EqualTo((byte)0x00), "Read still returns ROM byte while overlay enabled.");
        }

        [Test]
        public void AttachIODevice_LambdaHandler_RoutesReadAndWrite()
        {
            SystemBus bus = new SystemBus();
            byte captured = 0;
            LambdaIOHandler serial = new LambdaIOHandler(
                startPort: 0x02,
                endPort: 0x02,
                readHandler: port => 0x42,
                writeHandler: (port, value) => { captured = value; },
                name: "serial");
            bus.AttachIODevice(serial);

            Assert.That(bus.ReadIO(0x02), Is.EqualTo((byte)0x42));
            bus.WriteIO(0x02, 0x99);
            Assert.That(captured, Is.EqualTo((byte)0x99));
        }

        [Test]
        public void ReadIO_UnmappedPort_ReturnsFF()
        {
            SystemBus bus = new SystemBus();
            Assert.That(bus.ReadIO(0x20), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void AttachMemoryDevice_RoutesThroughSlowPath()
        {
            SystemBus bus = new SystemBus();
            MemoryMappedCounter counter = new MemoryMappedCounter(0x8000, 0x8000);
            bus.AttachMemoryDevice(counter);

            bus.WriteMemory(0x8000, 0x55);
            Assert.That(counter.LastWriteValue, Is.EqualTo((byte)0x55));
            Assert.That(bus.ReadMemory(0x8000), Is.EqualTo((byte)0x01), "Counter increments on each read.");
        }

        // ReadFlags.Debugger is a peek: the device's PeekByte answers, so a device whose read
        // changes it (a counter here; a status register or an interrupt claim on a real chip)
        // is not changed by a debugger looking at it.
        [Test]
        public void DebuggerRead_PeeksTheDevice_AndDoesNotReadIt()
        {
            SystemBus bus = new SystemBus();
            MemoryMappedCounter counter = new MemoryMappedCounter(0x8000, 0x8000);
            bus.AttachMemoryDevice(counter);

            Assert.That(bus.ReadMemory(0x8000, ReadFlags.Debugger), Is.EqualTo((byte)0x01), "what a read would return");
            Assert.That(bus.ReadMemory(0x8000, ReadFlags.Debugger), Is.EqualTo((byte)0x01), "and still the same");
            Assert.That(counter.ReadCount, Is.EqualTo(0), "the debugger's look is not a read");

            Assert.That(bus.ReadMemory(0x8000), Is.EqualTo((byte)0x01));
            Assert.That(counter.ReadCount, Is.EqualTo(1), "a plain read still reads");
        }

        // The other ReadFlags values read for real, as before.
        [Test]
        public void DataReadFlag_StillReadsTheDevice()
        {
            SystemBus bus = new SystemBus();
            MemoryMappedCounter counter = new MemoryMappedCounter(0x8000, 0x8000);
            bus.AttachMemoryDevice(counter);

            bus.ReadMemory(0x8000, ReadFlags.DataRead);
            bus.ReadMemory(0x8000, ReadFlags.InstructionFetch);

            Assert.That(counter.ReadCount, Is.EqualTo(2));
        }

        // A debugger read raises no access event (data breakpoints and traces hang off it) and
        // does not call the unmapped-access handler (which may latch a bus error or throw).
        [Test]
        public void DebuggerRead_RaisesNoEvent_AndSkipsTheUnmappedHandler()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x100];
            ram[0x10] = 0x5A;
            bus.InstallFastMemory(0x0000, 0x00FF, ram, isReadOnly: false, "RAM");
            int handlerCalls = 0;
            bus.SetUnmappedAccessHandler((uint pa, int sp, bool isRead) => handlerCalls++, defaultByte: 0xEE);
            int events = 0;
            bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) => events++;

            Assert.That(bus.ReadMemory(0x0010, ReadFlags.Debugger), Is.EqualTo((byte)0x5A));
            Assert.That(bus.ReadMemory(0x4000, ReadFlags.Debugger), Is.EqualTo((byte)0xEE), "the unmapped default");

            Assert.That(handlerCalls, Is.EqualTo(0));
            Assert.That(events, Is.EqualTo(0));
        }

        // The flat-path IsAddressMapped answers "would an access reach anything" without making
        // one: RAM, ROM and enabled devices are mapped, a hole and a disabled device are not, and
        // neither the device nor the unmapped handler sees the question. The RISC-V hart uses it
        // for the one fault it raises without accessing memory (a failed store-conditional).
        [Test]
        public void IsAddressMapped_FlatPath_AnswersWithoutTouchingAnything()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0x00FF, new byte[0x100], isReadOnly: false, "RAM");
            bus.InstallFastMemory(0x1000, 0x10FF, new byte[0x100], isReadOnly: true, "ROM");
            MemoryMappedCounter counter = new MemoryMappedCounter(0x8000, 0x80FF);
            bus.AttachMemoryDevice(counter);
            int handlerCalls = 0;
            bus.SetUnmappedAccessHandler((uint pa, int sp, bool isRead) => handlerCalls++);

            Assert.That(bus.IsAddressMapped(0x0010), Is.True, "RAM");
            Assert.That(bus.IsAddressMapped(0x1010), Is.True, "ROM");
            Assert.That(bus.IsAddressMapped(0x8010), Is.True, "device");
            Assert.That(bus.IsAddressMapped(0x4000), Is.False, "hole");
            counter.IsEnabled = false;
            Assert.That(bus.IsAddressMapped(0x8010), Is.False, "disabled device");

            Assert.That(counter.ReadCount, Is.EqualTo(0), "the device was not read");
            Assert.That(handlerCalls, Is.EqualTo(0), "the unmapped handler was not called");
        }

        // The debugger read of an MMU machine (68K, SPARC) arrives as a physical address in a
        // space. A peek there must not read the device, and an unmapped address must not reach
        // the space's handler: on the Sun-3 that handler latches the bus-error register or throws.
        [Test]
        public void PhysicalPeek_DoesNotReadTheDevice_AndSkipsTheSpaceHandler()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("Control", "OBIO");
            MemoryMappedCounter counter = new MemoryMappedCounter(0x100, 0x10F);
            bus.GetSpaceMapper(1).InstallDevice(counter, "Counter");
            int handlerCalls = 0;
            bus.SetSpaceUnmappedAccessHandler(1, (uint pa, int sp, bool isRead) =>
            {
                handlerCalls++;
                throw new System.InvalidOperationException("bus error");
            }, defaultByte: 0xEE);

            Assert.That(bus.PeekPhysical(0x100, 1), Is.EqualTo((byte)1), "what the next read would return");
            Assert.That(bus.PeekPhysical(0x100, 1), Is.EqualTo((byte)1), "looking twice changes nothing");
            Assert.That(counter.ReadCount, Is.EqualTo(0));
            Assert.That(bus.PeekPhysical(0x4000, 1), Is.EqualTo((byte)0xEE), "the space's unmapped default");
            Assert.That(handlerCalls, Is.EqualTo(0));

            // The guest read of the same unmapped address does reach the handler.
            Assert.Throws<System.InvalidOperationException>(() => bus.ReadPhysical(0x4000, 1));
            Assert.That(handlerCalls, Is.EqualTo(1));
        }

        [Test]
        public void PhysicalPeek_WordsAndLongs_FollowTheBusByteOrder()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("Main");
            byte[] ram = { 0x12, 0x34, 0x56, 0x78 };
            bus.InstallSpaceFastMemory(0, 0, 3, ram, isReadOnly: false, "RAM");

            bus.SetEndian(Endian.BigEndian);
            Assert.That(bus.PeekPhysical16(0, 0), Is.EqualTo(bus.ReadPhysical16(0, 0)));
            Assert.That(bus.PeekPhysical16(0, 0), Is.EqualTo((ushort)0x1234));
            Assert.That(bus.PeekPhysical32(0, 0), Is.EqualTo(0x12345678u));

            bus.SetEndian(Endian.LittleEndian);
            Assert.That(bus.PeekPhysical16(0, 0), Is.EqualTo(bus.ReadPhysical16(0, 0)));
            Assert.That(bus.PeekPhysical32(0, 0), Is.EqualTo(bus.ReadPhysical32(0, 0)));
            Assert.That(bus.PeekPhysical32(0, 0), Is.EqualTo(0x78563412u));
        }

        [Test]
        public void Reset_CallsResetOnEveryDevice()
        {
            SystemBus bus = new SystemBus();
            MemoryMappedCounter counter = new MemoryMappedCounter(0x8000, 0x8000);
            bus.AttachMemoryDevice(counter);
            bus.ReadMemory(0x8000);
            Assert.That(counter.ReadCount, Is.EqualTo(1));
            bus.Reset();
            Assert.That(counter.ReadCount, Is.EqualTo(0));
        }

        [Test]
        public void SetAddressBusMask_16Bits_MasksTopBits()
        {
            SystemBus bus = new SystemBus();
            bus.SetAddressBusMask(16);
            byte[] ram = new byte[0x10000];
            bus.InstallFastMemory(0x0000, 0xFFFF, ram, isReadOnly: false, "RAM");

            bus.WriteMemory(0x10005, 0xAA);   // address gets masked to 0x0005
            Assert.That(bus.ReadMemory(0x0005), Is.EqualTo((byte)0xAA));
        }

        [Test]
        public void SetIOPortMask_8Bits_MasksHighByte()
        {
            SystemBus bus = new SystemBus();
            bus.SetIOPortMask(8);
            byte captured = 0;
            LambdaIOHandler handler = new LambdaIOHandler(
                0x00, 0xFF,
                readHandler: port => (byte)port,
                writeHandler: (port, value) => { captured = value; },
                name: "latch");
            bus.AttachIODevice(handler);

            bus.WriteIO(0xAB34, 0x77);
            Assert.That(captured, Is.EqualTo((byte)0x77));
            // Port seen by the handler is 0x34 (low byte only) because the bus masks to 8 bits.
            Assert.That(bus.ReadIO(0xCD12), Is.EqualTo((byte)0x12));
        }

        [Test]
        public void ReadMemory16_LittleEndian_Default()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x10000];
            ram[0x1000] = 0x34;
            ram[0x1001] = 0x12;
            bus.InstallFastMemory(0x0000, 0xFFFF, ram, false, "RAM");
            Assert.That(bus.ReadMemory16(0x1000), Is.EqualTo((ushort)0x1234));
        }

        // A 16- or 32-bit access that lies inside one fast range is done in one step; these
        // check it moves the same bytes, in the same order, as two or four byte accesses.
        [Test]
        public void Words_InOneRange_ReadAndWriteInBothByteOrders()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x100];
            bus.InstallFastMemory(0x0000, 0x00FF, ram, false, "RAM");

            bus.WriteMemory32(0x10, 0x11223344);
            bus.WriteMemory16(0x20, 0x5566);
            Assert.That(new[] { ram[0x10], ram[0x11], ram[0x12], ram[0x13], ram[0x20], ram[0x21] },
                Is.EqualTo(new byte[] { 0x44, 0x33, 0x22, 0x11, 0x66, 0x55 }), "little-endian bytes");
            Assert.That(bus.ReadMemory32(0x10), Is.EqualTo(0x11223344u));
            Assert.That(bus.ReadMemory16(0x20), Is.EqualTo((ushort)0x5566));

            bus.SetEndian(Endian.BigEndian);
            bus.WriteMemory32(0x30, 0x11223344);
            bus.WriteMemory16(0x40, 0x5566);
            Assert.That(new[] { ram[0x30], ram[0x31], ram[0x32], ram[0x33], ram[0x40], ram[0x41] },
                Is.EqualTo(new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66 }), "big-endian bytes");
            Assert.That(bus.ReadMemory32(0x30), Is.EqualTo(0x11223344u));
            Assert.That(bus.ReadMemory16(0x40), Is.EqualTo((ushort)0x5566));
        }

        [Test]
        public void Word_AcrossTwoRanges_TakesEachByteFromItsOwnRange()
        {
            SystemBus bus = new SystemBus();
            byte[] low = new byte[0x100];
            byte[] high = new byte[0x100];
            bus.InstallFastMemory(0x0000, 0x00FF, low, false, "Low");
            bus.InstallFastMemory(0x0100, 0x01FF, high, false, "High");

            bus.WriteMemory32(0xFE, 0x11223344);
            Assert.That(new[] { low[0xFE], low[0xFF], high[0x00], high[0x01] },
                Is.EqualTo(new byte[] { 0x44, 0x33, 0x22, 0x11 }));
            Assert.That(bus.ReadMemory32(0xFE), Is.EqualTo(0x11223344u));
        }

        [Test]
        public void Word_RunningOffTheEndOfRam_ReachesTheUnmappedHandlerForTheMissingBytes()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x100];
            ram[0xFE] = 0x44;
            ram[0xFF] = 0x33;
            bus.InstallFastMemory(0x0000, 0x00FF, ram, false, "RAM");
            int handlerCalls = 0;
            bus.SetUnmappedAccessHandler((uint pa, int sp, bool isRead) => handlerCalls++);

            Assert.That(bus.ReadMemory32(0xFE), Is.EqualTo(0xFFFF3344u), "the hole reads as bus float");
            Assert.That(handlerCalls, Is.EqualTo(2), "once for each missing byte");
        }

        [Test]
        public void Word_UnderAnEnabledOverlay_ReadsTheOverlayByte()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x100];
            bus.InstallFastMemory(0x0000, 0x00FF, ram, false, "RAM");
            bus.InstallOverlay(0x0012, 0x0012, new byte[] { 0xAA }, readOnly: true, "Patch", enabled: true);

            Assert.That(bus.ReadMemory32(0x10), Is.EqualTo(0x00AA0000u));
            bus.SetOverlayEnabled("Patch", false);
            Assert.That(bus.ReadMemory32(0x10), Is.EqualTo(0u), "with the overlay off the RAM shows again");
        }

        // A Sun-3 lays a vector ROM over bulk RAM: a write goes past the ROM range to the RAM.
        [Test]
        public void WordWrite_ToRomLaidOverRam_LandsInTheRamUnderneath()
        {
            SystemBus bus = new SystemBus();
            byte[] rom = new byte[0x100];
            byte[] ram = new byte[0x100];
            bus.InstallFastMemory(0x0000, 0x00FF, rom, true, "ROM");
            bus.InstallFastMemory(0x0000, 0x00FF, ram, false, "RAM");

            bus.WriteMemory32(0x10, 0x11223344);
            Assert.That(ram[0x10], Is.EqualTo((byte)0x44));
            Assert.That(ram[0x13], Is.EqualTo((byte)0x11));
            Assert.That(rom[0x10], Is.EqualTo((byte)0), "the ROM is not written");
            Assert.That(bus.ReadMemory32(0x10), Is.EqualTo(0u), "a read still sees the ROM");
        }

        [Test]
        public void Word_InAMirroredRange_FollowsTheMirror()
        {
            SystemBus bus = new SystemBus();
            byte[] rom = { 1, 2, 3, 4, 5, 6, 7, 8 };
            bus.InstallFastMemory(0x0000, 0x00FF, rom, true, "ROM");

            Assert.That(bus.ReadMemory32(0x0C), Is.EqualTo(0x08070605u));
            Assert.That(bus.ReadMemory16(0x0E), Is.EqualTo((ushort)0x0807));
        }

        [Test]
        public void Word_WithAWatcher_StillRaisesOneEventPerByte()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0x00FF, new byte[0x100], false, "RAM");
            int reads = 0;
            int writes = 0;
            bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) =>
            {
                if (isWrite) writes++; else reads++;
            };

            bus.WriteMemory32(0x10, 0x11223344);
            bus.WriteMemory16(0x20, 0x5566);
            Assert.That(bus.ReadMemory32(0x10), Is.EqualTo(0x11223344u));
            Assert.That(bus.ReadMemory16(0x20), Is.EqualTo((ushort)0x5566));
            Assert.That(writes, Is.EqualTo(6));
            Assert.That(reads, Is.EqualTo(6));
        }

        // A direct window hands out the RAM array only while a direct access is the same as a
        // bus access; each of these must close it, and taking it away must open it again.
        [Test]
        public void DirectWindow_IsOpenOnPlainRam_AndShowsTheSameBytes()
        {
            SystemBus bus = new SystemBus();
            byte[] ram = new byte[0x100];
            bus.InstallFastMemory(0x1000, 0x10FF, ram, false, "RAM");
            DirectMemoryWindow window = bus.OpenDirectWindow(0x1000);

            Assert.That(window.Data, Is.SameAs(ram));
            Assert.That(window.Start, Is.EqualTo(0x1000u));
            Assert.That(window.End, Is.EqualTo(0x10FFu));
            window.Data![0x10] = 0x5A;
            Assert.That(bus.ReadMemory(0x1010), Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void DirectWindow_ClosesWhileAnyoneWatchesMemoryAccessed()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0x00FF, new byte[0x100], false, "RAM");
            DirectMemoryWindow window = bus.OpenDirectWindow(0x0000);
            MemoryAccessedHandler watcher = (uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) => { };

            bus.MemoryAccessed += watcher;
            Assert.That(window.Data, Is.Null, "watched");
            bus.MemoryAccessed -= watcher;
            Assert.That(window.Data, Is.Not.Null, "no longer watched");
        }

        [Test]
        public void DirectWindow_ClosesUnderAStreamerOrAnIntercept()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0x00FF, new byte[0x100], false, "RAM");
            DirectMemoryWindow window = bus.OpenDirectWindow(0x0000);

            using MemoryStreamer streamer = new MemoryStreamer();
            bus.MemoryStreamer = streamer;
            Assert.That(window.Data, Is.Null, "streamer");
            bus.MemoryStreamer = null;
            Assert.That(window.Data, Is.Not.Null);

            bus.SetMemoryIntercept(new NothingIntercept());
            Assert.That(window.Data, Is.Null, "intercept");
            bus.SetMemoryIntercept(null);
            Assert.That(window.Data, Is.Not.Null);
        }

        [Test]
        public void DirectWindow_ClosesWhileAnOverlayCoversPartOfIt()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0x00FF, new byte[0x100], false, "RAM");
            bus.InstallOverlay(0x0080, 0x0080, new byte[1], readOnly: true, "Patch", enabled: false);
            bus.InstallOverlay(0x0200, 0x02FF, new byte[0x100], readOnly: true, "Elsewhere", enabled: true);
            DirectMemoryWindow window = bus.OpenDirectWindow(0x0000);

            Assert.That(window.Data, Is.Not.Null, "an overlay elsewhere, and a disabled one, change nothing");
            bus.SetOverlayEnabled("Patch", true);
            Assert.That(window.Data, Is.Null, "an enabled overlay over one byte");
            bus.SetOverlayEnabled("Patch", false);
            Assert.That(window.Data, Is.Not.Null);
        }

        [Test]
        public void DirectWindow_StaysClosedUnderAnotherRange_OrAnAddressMask()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], false, "RAM");
            DirectMemoryWindow window = bus.OpenDirectWindow(0x0000);
            bus.InstallFastMemory(0x0000, 0x00FF, new byte[0x100], true, "Vector ROM");
            Assert.That(window.Data, Is.Null, "a ROM range laid over the RAM");

            SystemBus masked = new SystemBus();
            masked.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], false, "RAM");
            DirectMemoryWindow small = masked.OpenDirectWindow(0x0000);
            masked.SetAddressBusMask(12);
            Assert.That(small.Data, Is.Null, "the mask folds the top of the range onto the bottom");
            masked.SetAddressBusMask(32);
            Assert.That(small.Data, Is.Not.Null);
        }

        [Test]
        public void DirectWindow_OnlyOpensOnWritableUnmirroredRam()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0x00FF, new byte[0x100], true, "ROM");
            bus.InstallFastMemory(0x1000, 0x1FFF, new byte[0x100], false, "Mirrored RAM");
            Assert.Throws<System.ArgumentException>(() => bus.OpenDirectWindow(0x0000), "ROM");
            Assert.Throws<System.ArgumentException>(() => bus.OpenDirectWindow(0x1000), "mirrored");
            Assert.Throws<System.ArgumentException>(() => bus.OpenDirectWindow(0x2000), "nothing there");
        }

        [Test]
        public void DetachDevice_RemovesFromIOMapper()
        {
            SystemBus bus = new SystemBus();
            LambdaIOHandler handler = new LambdaIOHandler(
                0x10, 0x10,
                port => 0xAB,
                (port, v) => { },
                "latch");
            bus.AttachIODevice(handler);
            Assert.That(bus.ReadIO(0x10), Is.EqualTo((byte)0xAB));
            bus.DetachDevice("latch");
            Assert.That(bus.ReadIO(0x10), Is.EqualTo((byte)0xFF), "Detached device leaves port unmapped.");
        }

        [Test]
        public void PeekMemory_AsksTheInterceptForALook_NotForARead()
        {
            SystemBus bus = new SystemBus();
            CountingIntercept intercept = new CountingIntercept();
            bus.SetMemoryIntercept(intercept);

            Assert.That(bus.PeekMemory(0x10), Is.EqualTo((byte)0x5A));
            Assert.That(intercept.Reads, Is.Zero, "a look is not a read");

            Assert.That(bus.ReadMemory(0x10), Is.EqualTo((byte)0x5A));
            Assert.That(intercept.Reads, Is.EqualTo(1));
        }

        // An intercept whose read has an effect, so it answers a look by itself.
        private sealed class CountingIntercept : IMemoryIntercept
        {
            public int Reads;

            public bool TryReadMemory(uint address, out byte value)
            {
                Reads++;
                value = 0x5A;
                return true;
            }

            public bool TryPeekMemory(uint address, out byte value)
            {
                value = 0x5A;
                return true;
            }

            public bool TryWriteMemory(uint address, byte value) => false;
        }

        // ── Minimal IMemoryDevice for the slow-path test ──
        // An intercept that takes nothing: installing it is enough to close a direct window.
        private sealed class NothingIntercept : IMemoryIntercept
        {
            public bool TryReadMemory(uint address, out byte value)
            {
                value = 0;
                return false;
            }

            public bool TryWriteMemory(uint address, byte value) => false;
        }

        private sealed class MemoryMappedCounter : IMemoryDevice
        {
            public uint StartAddress { get; }
            public uint EndAddress { get; }
            public uint Size => EndAddress - StartAddress + 1;
            public string Name => "Counter";
            public string ChipType => "Counter";
            public bool IsEnabled { get; set; } = true;
            public ushort MemoryType { get; set; } = 0;
            public int ReadCount;
            public byte LastWriteValue;

            public MemoryMappedCounter(uint start, uint end)
            {
                StartAddress = start;
                EndAddress = end;
            }

            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address)
            {
                ReadCount++;
                return (byte)ReadCount;
            }
            // What the next read would return, without counting it: a debugger's look.
            public byte PeekByte(uint address) => (byte)(ReadCount + 1);
            public void WriteByte(uint address, byte value) => LastWriteValue = value;
            public void Reset()
            {
                ReadCount = 0;
                LastWriteValue = 0;
            }
        }
    }
}
