//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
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

        /// <summary>
        /// A look by the debugger at the keyboard port does not move the keyboard to its next column.
        /// </summary>
        [Test]
        public void PeekAtTheKeyboardPort_DoesNotMoveTheScan()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            m.Keyboard.KeyDown(HostKey.A);
            IIODevice keyboard = PortDevice(m, 0x00);
            m.Bus.ReadIO(0x00);     // column 0
            byte peeked = keyboard.PeekPort(0x00);
            Assert.That(keyboard.PeekPort(0x00), Is.EqualTo(peeked));
            Assert.That(m.Bus.ReadIO(0x00), Is.EqualTo(peeked), "the read gives column 1, the one that was peeked");
            Assert.That(peeked & (1 << 3), Is.Zero, "A is down in column 1");
        }

        /// <summary>
        /// A look by the debugger at the hard disk's data port does not take a byte out of the sector.
        /// </summary>
        [Test]
        public void PeekAtTheHardDiskDataPort_TakesNoByte()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            Assert.That(m.StorageManager.MountFromData("hdd0", 0, "hd0.dsk", new byte[16 * 1024 * 1024], readOnly: false), Is.True);
            IIODevice data = PortDevice(m, 0x20);
            m.Bus.ReadIO(0x20);
            // After a reset the sector buffer holds 0, 1, 2 and so on (WD1010HDC.Reset).
            Assert.That(data.PeekPort(0x20), Is.EqualTo((byte)1));
            Assert.That(data.PeekPort(0x20), Is.EqualTo((byte)1));
            Assert.That(m.Bus.ReadIO(0x20), Is.EqualTo((byte)1));
        }

        /// <summary>
        /// A look by the debugger at the floppy controller gives its registers.
        /// </summary>
        [Test]
        public void PeekAtTheFloppyPorts_GivesTheRegisters()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            m.Bus.WriteIO(0x1C, 0x01);      // drive 0
            m.Bus.WriteIO(0x11, 0x12);
            m.Bus.WriteIO(0x12, 0x34);
            IIODevice floppy = PortDevice(m, 0x10);
            Assert.That(floppy.PeekPort(0x11), Is.EqualTo(m.Bus.ReadIO(0x11)));
            Assert.That(floppy.PeekPort(0x12), Is.EqualTo(m.Bus.ReadIO(0x12)));
            Assert.That(floppy.PeekPort(0x10), Is.EqualTo(m.Bus.ReadIO(0x10)));
        }

        private static IIODevice PortDevice(Tiki100Machine machine, uint port)
        {
            System.Collections.Generic.IReadOnlyList<IIODevice> devices = ((RetroCore.SystemBus.SystemBus)machine.Bus).GetIODevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].IsMappedPort(port)) return devices[i];
            }
            throw new AssertionException("nothing on port " + port);
        }
    }
}
