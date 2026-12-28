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

        /// <summary>
        /// Two timer channels that reach zero together are both served, channel 0 first. The routine lets
        /// interrupts in at once, and channel 3 still waits for RETI.
        /// </summary>
        [Test]
        public void TwoTimerChannels_AreBothServed_OneAfterTheOther()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();
            const uint program = 0x4000, routines = 0x5000, vectors = 0x6000, log = 0x7000;
            byte[] main =
            {
                0xF3, 0x31, 0x00, 0x7F, 0x21, 0x00, 0x70,       // DI; LD SP,7F00; LD HL,7000
                0x3E, 0x60, 0xED, 0x47, 0xED, 0x5E,             // LD A,60; LD I,A; IM 2
                0x3E, 0x20, 0xD3, 0x18,                         // vector 20 (channel 0)
                0x3E, 0xA5, 0xD3, 0x18, 0x3E, 0x04, 0xD3, 0x18, // channel 0: timer / 256, interrupt, constant 4
                0x3E, 0xA5, 0xD3, 0x1B, 0x3E, 0x04, 0xD3, 0x1B, // channel 3: the same
                0xFB, 0x18, 0xFE,                               // EI; JR $
            };
            // LD (HL),mark; INC L; EI; 8 NOPs; LD (HL),mark+1; INC L; RETI
            byte[] routine = { 0x36, 0x00, 0x2C, 0xFB, 0, 0, 0, 0, 0, 0, 0, 0, 0x36, 0x01, 0x2C, 0xED, 0x4D };
            for (uint i = 0; i < main.Length; i++)
            {
                m.Bus.WriteMemory(program + i, main[i]);
            }

            for (uint channel = 0; channel < 4; channel++)
            {
                uint at = routines + (channel * 0x20);
                for (uint i = 0; i < routine.Length; i++)
                {
                    m.Bus.WriteMemory(at + i, routine[i]);
                }

                m.Bus.WriteMemory(at + 1, (byte)(channel << 4));
                m.Bus.WriteMemory(at + 13, (byte)((channel << 4) + 1));
                m.Bus.WriteMemory(vectors + 0x20 + (channel * 2), (byte)at);
                m.Bus.WriteMemory(vectors + 0x21 + (channel * 2), (byte)(at >> 8));
            }

            m.Z80.Registers.PC = (ushort)program;
            m.Run(600);

            byte[] served = new byte[4];
            for (uint i = 0; i < served.Length; i++)
            {
                served[i] = m.Bus.ReadMemory(log + i);
            }

            Assert.That(served, Is.EqualTo(new byte[] { 0x00, 0x01, 0x30, 0x31 }));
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
