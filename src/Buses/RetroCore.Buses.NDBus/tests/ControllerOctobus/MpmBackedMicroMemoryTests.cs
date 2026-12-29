//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Unit tests for <see cref="MpmBackedMicroMemory"/> - the unified memory a microword
    /// CpuND5000UC sees when attached to an octobus station. The one behaviour that matters for
    /// P5.1: an access inside the 5MPM window reaches the SAME backing RAM the ND-100 / station
    /// touch (so the mailbox is genuinely shared), while every other address is served by the
    /// process's local memory. A silently-unshared window is the "13B zero-readback" failure -
    /// these tests exist so it cannot regress unnoticed.
    /// </summary>
    [TestFixture]
    public class MpmBackedMicroMemoryTests
    {
        // Real ND-5000 default window base; any absolute base exercises the same path.
        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 0x10000;   // 64 KB window is plenty for the unit test

        private RAM _mpm = null;
        private ArrayMicroMemory _local = null;
        private MpmBackedMicroMemory _mem = null;

        [SetUp]
        public void SetUp()
        {
            _mpm = new RAM(MpmStart, MpmSize, "mpm-backed-test");
            // Local backing only needs to cover the low addresses the non-MPM tests touch.
            _local = new ArrayMicroMemory(0x1000);
            _mem = new MpmBackedMicroMemory(_mpm, MpmStart, MpmSize, _local);
        }

        [Test]
        public void WriteInsideWindow_LandsInSharedRam_BigEndian()
        {
            // A 32-bit write in the window must appear in the shared RAM MSB-first (the byte order
            // the ND-100 Port A window and MpmWindow.ReadWord expose).
            uint addr = MpmStart + 0x100;
            _mem.Write(addr, 4, 0x12345678u);

            Assert.That(_mpm.Read(addr + 0), Is.EqualTo((byte)0x12), "MSB at lowest address");
            Assert.That(_mpm.Read(addr + 1), Is.EqualTo((byte)0x34));
            Assert.That(_mpm.Read(addr + 2), Is.EqualTo((byte)0x56));
            Assert.That(_mpm.Read(addr + 3), Is.EqualTo((byte)0x78), "LSB at highest address");
        }

        [Test]
        public void ReadInsideWindow_SeesWhatTheStationWrote()
        {
            // The station/ND-100 write the RAM directly; the CPU must read the same bytes back
            // through its IMicroMemory. This is the "one backing, two ports" contract.
            uint addr = MpmStart + 0x200;
            _mpm.Write(addr + 0, 0xDE);
            _mpm.Write(addr + 1, 0xAD);
            _mpm.Write(addr + 2, 0xBE);
            _mpm.Write(addr + 3, 0xEF);

            Assert.That(_mem.Read(addr, 4), Is.EqualTo(0xDEADBEEFu));
            Assert.That(_mem.Read(addr, 2), Is.EqualTo(0xDEADu));
            Assert.That(_mem.Read(addr, 1), Is.EqualTo(0xDEu));
        }

        [Test]
        public void RoundTripInsideWindow_AllWidths()
        {
            uint addr = MpmStart + 0x40;
            _mem.Write(addr, 1, 0xA5u);
            Assert.That(_mem.Read(addr, 1), Is.EqualTo(0xA5u));

            _mem.Write(addr, 2, 0xBEEFu);
            Assert.That(_mem.Read(addr, 2), Is.EqualTo(0xBEEFu));

            _mem.Write(addr, 4, 0xCAFEF00Du);
            Assert.That(_mem.Read(addr, 4), Is.EqualTo(0xCAFEF00Du));
        }

        [Test]
        public void OutsideWindow_UsesLocalBacking_NotRam()
        {
            // A non-MPM address must be served by the local process memory, and must NOT disturb
            // the shared RAM (the mailbox window).
            uint addr = 0x80;
            _mem.Write(addr, 4, 0x11223344u);

            // Visible through the local backing directly (big-endian).
            Assert.That(_local.Read(addr, 4), Is.EqualTo(0x11223344u));
            Assert.That(_local.Bytes[addr + 0], Is.EqualTo((byte)0x11));
            Assert.That(_local.Bytes[addr + 3], Is.EqualTo((byte)0x44));

            // And read back through the unified view.
            Assert.That(_mem.Read(addr, 4), Is.EqualTo(0x11223344u));
        }

        [Test]
        public void StraddlingWindowStart_RoutesWholeAccessToLocal_NeverSplit()
        {
            // An access whose range crosses the window's LOWER edge (last local byte + first MPM
            // byte) must be served entirely by local, not silently split across both backings.
            // MpmWindow.ContainsRange has the same all-or-nothing rule.
            //
            // Use a SMALL synthetic window base here so the local backing can actually hold the
            // pre-window bytes (with the real 0x00420000 base the straddling address would need a
            // 4 MB local array). The routing logic is base-independent.
            const uint smallBase = 0x0800;
            const uint smallSize = 0x0400;
            RAM smallMpm = new RAM(smallBase, smallSize, "mpm-straddle-test");
            ArrayMicroMemory local = new ArrayMicroMemory(0x1000);   // covers [0, 0x1000): includes smallBase-2
            MpmBackedMicroMemory mem = new MpmBackedMicroMemory(smallMpm, smallBase, smallSize, local);

            uint addr = smallBase - 2;   // width-4 access spans [Base-2, Base+2)
            mem.Write(addr, 4, 0x99887766u);

            // The shared RAM's first two bytes must be untouched (still zero) - the access was not split.
            Assert.That(smallMpm.Read(smallBase + 0), Is.EqualTo((byte)0x00), "window byte 0 must not be written by a straddling access");
            Assert.That(smallMpm.Read(smallBase + 1), Is.EqualTo((byte)0x00), "window byte 1 must not be written by a straddling access");

            // The whole value went to local and reads back from local.
            Assert.That(local.Read(addr, 4), Is.EqualTo(0x99887766u));
        }

        [Test]
        public void WindowBounds_AreExposed()
        {
            Assert.That(_mem.MpmStart, Is.EqualTo(MpmStart));
            Assert.That(_mem.MpmEnd, Is.EqualTo(MpmStart + MpmSize));
        }

        [Test]
        public void LastWordInWindow_IsInside_AndShared()
        {
            // The very last 16-bit word of the window is inside; one past it is not.
            uint lastWord = MpmStart + MpmSize - 2;
            _mem.Write(lastWord, 2, 0x1357u);
            Assert.That(_mpm.Read(lastWord + 0), Is.EqualTo((byte)0x13));
            Assert.That(_mpm.Read(lastWord + 1), Is.EqualTo((byte)0x57));
            Assert.That(_mem.Read(lastWord, 2), Is.EqualTo(0x1357u));
        }
    }
}
