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
    /// Covers <see cref="SystemBus.RemoveFastMemory"/> (the default space),
    /// and <see cref="SystemBus.RemoveSpaceFastMemory"/> /
    /// <see cref="MemorySpace.RemoveFastMemory"/> — the hot-swap primitive that
    /// lets a fixed-base region (most notably a ROM) be replaced at runtime.
    /// </summary>
    /// <remarks>
    /// The bug this guards against: <see cref="MemorySpace.Read(uint)"/> scans the
    /// fast ranges linearly and returns the FIRST match, so a second
    /// <see cref="MemorySpace.InstallFastMemory"/> at the same base merely APPENDS
    /// a shadowed range and the original keeps winning. The Atari ST
    /// <c>--rom=</c> switch relies on removal to swap EmuTOS for an original TOS
    /// image (and vice-versa) at the same TOS base.
    /// </remarks>
    [TestFixture]
    public class FastMemoryHotSwapTests
    {
        private const int Space = 0;
        private const uint RomBase = 0xE00000;
        private const uint RomEnd = 0xE0000F;

        private static SystemBus NewBusWithOneSpace()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("Physical");
            return bus;
        }

        [Test]
        public void Reinstall_WithoutRemove_IsShadowedByOriginal()
        {
            // Demonstrates the trap: append a second range at the same base and the
            // FIRST (original) range still wins the linear scan.
            SystemBus bus = NewBusWithOneSpace();
            byte[] first = { 0x11, 0x22 };
            byte[] second = { 0xAA, 0xBB };

            bus.InstallSpaceFastMemory(Space, RomBase, RomEnd, first, isReadOnly: true, name: "ROM");
            bus.InstallSpaceFastMemory(Space, RomBase, RomEnd, second, isReadOnly: true, name: "ROM");

            Assert.That(bus.ReadPhysical(RomBase, Space), Is.EqualTo(0x11),
                "without removal the original range shadows the re-installed one (first match wins)");
        }

        [Test]
        public void RemoveThenReinstall_NewRangeWins()
        {
            // The hot-swap contract: remove the old range, install the new one, and
            // the new bytes are read back.
            SystemBus bus = NewBusWithOneSpace();
            byte[] first = { 0x11, 0x22 };
            byte[] second = { 0xAA, 0xBB };

            bus.InstallSpaceFastMemory(Space, RomBase, RomEnd, first, isReadOnly: true, name: "ROM");

            int removed = bus.RemoveSpaceFastMemory(Space, RomBase);
            Assert.That(removed, Is.EqualTo(1), "exactly one range starts at the ROM base");

            bus.InstallSpaceFastMemory(Space, RomBase, RomEnd, second, isReadOnly: true, name: "ROM");

            Assert.That(bus.ReadPhysical(RomBase, Space), Is.EqualTo(0xAA),
                "after removal the freshly installed range wins");
            Assert.That(bus.ReadPhysical(RomBase + 1, Space), Is.EqualTo(0xBB));
        }

        [Test]
        public void Remove_NonMatchingBase_RemovesNothing()
        {
            SystemBus bus = NewBusWithOneSpace();
            byte[] rom = { 0x11, 0x22 };
            bus.InstallSpaceFastMemory(Space, RomBase, RomEnd, rom, isReadOnly: true, name: "ROM");

            int removed = bus.RemoveSpaceFastMemory(Space, 0xFC0000);
            Assert.That(removed, Is.EqualTo(0), "no range starts at the unrelated base");
            Assert.That(bus.ReadPhysical(RomBase, Space), Is.EqualTo(0x11),
                "the existing range is untouched");
        }

        [Test]
        public void Remove_LeavesOtherRangesIntact()
        {
            // Removing the ROM range must not disturb a separate RAM range — the
            // compaction preserves every non-matching range.
            SystemBus bus = NewBusWithOneSpace();
            byte[] ram = { 0x55, 0x66 };
            byte[] rom = { 0x11, 0x22 };
            bus.InstallSpaceFastMemory(Space, 0x000000, 0x00000F, ram, isReadOnly: false, name: "RAM");
            bus.InstallSpaceFastMemory(Space, RomBase, RomEnd, rom, isReadOnly: true, name: "ROM");

            bus.RemoveSpaceFastMemory(Space, RomBase);

            Assert.That(bus.ReadPhysical(0x000000, Space), Is.EqualTo(0x55),
                "the RAM range at a different base survives the ROM removal");
            Assert.That(bus.ReadPhysical(0x000001, Space), Is.EqualTo(0x66));
        }

        // ── Default space (no ConfigureMemorySpaces) ─────────────────────

        [Test]
        public void Default_RemoveThenInstallLarger_NewRangeAnswers_AndTheOldEndIsUnmapped()
        {
            // A PC/AT's extended RAM changed at run time: remove the range at 0x100000 and
            // install a bigger one; reads see the new array, and an address past the new end
            // that the old range did not cover stays unmapped (0xFF).
            SystemBus bus = new SystemBus();
            byte[] small = new byte[0x100];
            small[0] = 0x11;
            bus.InstallFastMemory(0x100000, 0x1000FF, small, false, "Extended RAM");

            Assert.That(bus.RemoveFastMemory(0x100000), Is.EqualTo(1), "exactly one range starts at 0x100000");
            Assert.That(bus.ReadMemory(0x100000), Is.EqualTo((byte)0xFF), "nothing answers once the range is removed");

            byte[] large = new byte[0x200];
            large[0] = 0xAA;
            large[0x1FF] = 0xBB;
            bus.InstallFastMemory(0x100000, 0x1001FF, large, false, "Extended RAM");
            Assert.That(bus.ReadMemory(0x100000), Is.EqualTo((byte)0xAA));
            Assert.That(bus.ReadMemory(0x1001FF), Is.EqualTo((byte)0xBB));
            Assert.That(bus.ReadMemory(0x100200), Is.EqualTo((byte)0xFF), "past the new end");
        }

        [Test]
        public void Default_Remove_LeavesOtherRangesIntact_AndUnknownBaseRemovesNothing()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x000000, 0x0000FF, MakeRam(0x100, 0x55), false, "Conventional RAM");
            bus.InstallFastMemory(0x100000, 0x1000FF, new byte[0x100], false, "Extended RAM");

            Assert.That(bus.RemoveFastMemory(0xFC0000), Is.EqualTo(0), "no range starts there");
            bus.RemoveFastMemory(0x100000);
            Assert.That(bus.ReadMemory(0x000000), Is.EqualTo((byte)0x55), "the range at another base survives");
        }

        [Test]
        public void Default_Remove_ClosesADirectWindowOnTheRemovedRange()
        {
            // A CPU holding a direct window must not keep reading the old array.
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x100000, 0x1000FF, new byte[0x100], false, "Extended RAM");
            DirectMemoryWindow window = bus.OpenDirectWindow(0x100000);
            Assert.That(window.Data, Is.Not.Null, "open on plain RAM");

            bus.RemoveFastMemory(0x100000);
            Assert.That(window.Data, Is.Null, "closed once its range is removed");

            bus.InstallFastMemory(0x100000, 0x1000FF, new byte[0x100], false, "Extended RAM");
            Assert.That(window.Data, Is.Null, "a new array at the same base does not reopen the old window");
        }

        [Test]
        public void TryOpenDirectWindow_gives_null_where_there_is_no_plain_memory_for_all_of_it()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0, 0xFF, new byte[0x100], false, "RAM");
            bus.InstallFastMemory(0x1000, 0x10FF, new byte[0x100], true, "ROM");
            Assert.That(bus.TryOpenDirectWindow(0, 0x100)!.Data, Is.Not.Null);
            Assert.That(bus.TryOpenDirectWindow(0, 0x101), Is.Null, "longer than the range");
            Assert.That(bus.TryOpenDirectWindow(0x1000, 0x10), Is.Null, "read only");
            Assert.That(bus.TryOpenDirectWindow(0x2000, 0x10), Is.Null, "nothing there");
        }

        // A RAM array of the given size whose first byte is the given value.
        private static byte[] MakeRam(int size, byte first)
        {
            byte[] ram = new byte[size];
            ram[0] = first;
            return ram;
        }
    }
}
