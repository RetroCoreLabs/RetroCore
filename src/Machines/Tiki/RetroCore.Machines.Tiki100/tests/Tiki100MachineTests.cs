//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Construction + reset smoke tests for <see cref="Tiki100Machine"/> —
    /// verifies the bus composes, every chip attaches, the ROM overlay sits
    /// at 0x0000 after reset, and the machine can execute a handful of
    /// instructions without throwing.  Full boot-to-TIKO verification lives
    /// at the runner / end-to-end level (Phase 7) once SDL2 is wired.
    /// </summary>
    [TestFixture]
    public class Tiki100MachineTests
    {
        [Test]
        public void Construct_Succeeds()
        {
            Tiki100Machine m = new Tiki100Machine();
            Assert.That(m.Z80, Is.Not.Null);
            Assert.That(m.Display, Is.Not.Null);
            Assert.That(m.Keyboard, Is.Not.Null);
            Assert.That(m.HardDisk, Is.Not.Null);
        }

        [Test]
        public void Reset_InstallsRomAtZero()
        {
            // Reads the boot ROM's first byte: needs the ROM file.
            RetroCore.Testing.TestRoms.Require(typeof(Tiki100Machine));
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            // First byte of KONTIKI ROM is 0xF3 (DI instruction).
            byte firstByte = m.Bus.ReadMemory(0x0000);
            Assert.That(firstByte, Is.EqualTo((byte)0xF3));
        }

        [Test]
        public void Reset_PutsPCAtZero()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            Assert.That(m.Z80.Registers.PC, Is.EqualTo((uint)0x0000));
        }

        [Test]
        public void KeyboardPortRead_ReturnsMatrixData()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            m.Keyboard.KeyDown(HostKey.A);
            byte col0 = m.Bus.ReadIO(0x00);
            byte col1 = m.Bus.ReadIO(0x01);
            Assert.That(col0, Is.EqualTo((byte)0xFF), "Column 0 should be all-high — A is in column 1.");
            Assert.That((col1 & (1 << 3)), Is.EqualTo(0), "Row 3 should be low (A pressed).");
        }

        [Test]
        public void Run_ExecutesWithoutThrowing()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            long executed = m.Run(100);
            Assert.That(executed, Is.EqualTo(100L));
        }

        [Test]
        public void AutoMountFromDirectory_PicksUpHddAndFloppy_FromConventionalPaths()
        {
            // Build a fake media directory on disk with the conventional layout
            // (Disks/Disk0.dsk + HardDisks/HD0.dsk) and verify AutoMount hooks
            // them up so the runner's --media flag is regression-protected.
            string root = Path.Combine(Path.GetTempPath(), "Tiki100AutoMountTest_" + System.Guid.NewGuid().ToString("N"));
            string disksDir = Path.Combine(root, "Disks");
            string hddDir = Path.Combine(root, "HardDisks");
            Directory.CreateDirectory(disksDir);
            Directory.CreateDirectory(hddDir);
            try
            {
                byte[] disk0 = new byte[100 * 1024];
                byte[] hd0 = new byte[16 * 1024 * 1024];
                File.WriteAllBytes(Path.Combine(disksDir, "Disk0.dsk"), disk0);
                File.WriteAllBytes(Path.Combine(hddDir, "HD0.dsk"), hd0);

                Tiki100Machine m = new Tiki100Machine();
                m.Reset();
                int mounted = m.AutoMountFromDirectory(root);
                Assert.That(mounted, Is.EqualTo(2), "Expected Disk0.dsk + HD0.dsk both mounted.");
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
            }
        }

        [Test]
        public void SystemRegister_ToggleRomOverlay_ExposesUnderlyingRam()
        {
            // Reads the boot ROM's first byte: needs the ROM file.
            RetroCore.Testing.TestRoms.Require(typeof(Tiki100Machine));
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            // Boot state: ROM visible at 0x0000 → first byte 0xF3.
            Assert.That(m.Bus.ReadMemory(0x0000), Is.EqualTo((byte)0xF3));

            // Write system register with "page all RAM" bit set (bit 2 = 0x04 = 1 → ROM off).
            m.Bus.WriteIO(0x1C, 0x04);
            // The lower RAM at 0x0000 is still 0 (never written) so post-toggle read yields 0x00.
            Assert.That(m.Bus.ReadMemory(0x0000), Is.EqualTo((byte)0x00));

            // Flip it back — ROM visible again.
            m.Bus.WriteIO(0x1C, 0x00);
            Assert.That(m.Bus.ReadMemory(0x0000), Is.EqualTo((byte)0xF3));
        }
    }
}
