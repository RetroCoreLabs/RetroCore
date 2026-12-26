//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.CpmZ80.Tests
{
    /// <summary>
    /// Integration tests for the cpuville CP/M Z80 machine — boots the real
    /// monitor ROM, exercises the ROM-switch I/O port, and verifies disk
    /// controller plumbing. No mocks: runs the production CPU + SystemBus
    /// + MachineBuilder stack end-to-end.
    /// </summary>
    [TestFixture]
    public class CpmZ80MachineTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the monitor ROM file is
        /// not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CpmZ80Machine));
        }

        [Test]
        public void Reset_EnablesRomOverlay_FirstFetchSeesMonitor()
        {
            CpmZ80Machine machine = new CpmZ80Machine();
            // First byte of the monitor ROM (the file monitor-v8-rom.bin in the machine's ROMs folder), which is not zero.
            byte first = machine.Bus.ReadMemory(0x0000);
            Assert.That(first, Is.Not.EqualTo((byte)0x00), "Monitor ROM overlay must be active at reset — RAM (zero) should not be visible.");
        }

        [Test]
        public void WritingIOPort1_DisablesRomOverlay_ExposesRAM()
        {
            CpmZ80Machine machine = new CpmZ80Machine();
            // Port 1 write disables the ROM overlay → subsequent read at 0x0000 should see RAM.
            machine.Bus.WriteIO(0x01, 0x00);
            byte ramByte = machine.Bus.ReadMemory(0x0000);
            Assert.That(ramByte, Is.EqualTo((byte)0x00), "With the ROM overlay off, 0x0000 should read RAM (initially zero).");

            machine.Bus.WriteIO(0x00, 0x00);
            byte romByte = machine.Bus.ReadMemory(0x0000);
            Assert.That(romByte, Is.Not.EqualTo((byte)0x00), "Port 0 write re-enables the ROM overlay.");
        }

        [Test]
        public void SerialOutput_Port2_EmitsEveryByteViaPrimaryConsole()
        {
            CpmZ80Machine machine = new CpmZ80Machine();
            StringBuilder captured = new StringBuilder();
            machine.PrimaryConsole.OnByteOutput += ch => captured.Append((char)ch);

            machine.Bus.WriteIO(0x02, (byte)'H');
            machine.Bus.WriteIO(0x02, (byte)'i');
            Assert.That(captured.ToString(), Is.EqualTo("Hi"));
        }

        [Test]
        public void SerialInput_QueuedByte_DeliveredViaPort2()
        {
            CpmZ80Machine machine = new CpmZ80Machine();
            machine.PushSerialInput((byte)'A');

            byte status = machine.Bus.ReadIO(0x03);
            Assert.That(status & 0x02, Is.Not.EqualTo(0), "RxRDY bit should be set when a key is queued.");

            byte data = machine.Bus.ReadIO(0x02);
            Assert.That(data, Is.EqualTo((byte)'A'));

            byte next = machine.Bus.ReadIO(0x02);
            Assert.That(next, Is.EqualTo((byte)0x00), "Second read drains the queue.");
        }

        [Test]
        public void SerialInput_PushedViaPort_DeliveredOnRead()
        {
            // The host pushes bytes via PrimaryConsole.TryWriteByte; the guest
            // drains them through port 0x02. Tests don't enable blocking, so
            // an empty ring returns 0 — no deadlock.
            CpmZ80Machine machine = new CpmZ80Machine();
            machine.PrimaryConsole.TryWriteByte((byte)'Z');

            byte first = machine.Bus.ReadIO(0x02);
            Assert.That(first, Is.EqualTo((byte)'Z'));
            byte second = machine.Bus.ReadIO(0x02);
            Assert.That(second, Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Disk_RoundTrip_SectorReadWrite()
        {
            CpmZ80Machine machine = new CpmZ80Machine();
            MemoryStream img = new MemoryStream(new byte[machine.Disk.CalculateMaxDiscSize()]);
            machine.MountDisk(0, img);

            // Load the scratch buffer by driving the disk controller:
            // select disk 0, track 0, sector 0, write sector (0x30), stream 256 bytes of data, then read it back.
            machine.Bus.WriteIO(0x0D, 0x00);  // disk 0
            machine.Bus.WriteIO(0x0C, 0x00);  // track 0
            machine.Bus.WriteIO(0x0B, 0x00);  // sector 0
            machine.Bus.WriteIO(0x0E, 0xE0);  // LBA / drive-head
            machine.Bus.WriteIO(0x0F, 0x30);  // write-sector command
            for (int i = 0; i < 256; i++) machine.Bus.WriteIO(0x08, (byte)(i ^ 0x55));

            machine.Bus.WriteIO(0x0F, 0x20);  // read-sector command — populates scratch buffer from the disk
            for (int i = 0; i < 256; i++)
            {
                byte b = machine.Bus.ReadIO(0x08);
                Assert.That(b, Is.EqualTo((byte)(i ^ 0x55)), $"Byte {i} mismatch after write→read round-trip.");
            }
        }

        [Test]
        public void Run_ExecutesBatch_WithoutCrash()
        {
            CpmZ80Machine machine = new CpmZ80Machine();
            long executed = machine.Run(maxInstructions: 10_000);
            Assert.That(executed, Is.EqualTo(10_000));
            Assert.That(machine.RunState, Is.EqualTo(RetroCore.Machines.Base.MachineRunState.Stopped));
        }
    }
}
