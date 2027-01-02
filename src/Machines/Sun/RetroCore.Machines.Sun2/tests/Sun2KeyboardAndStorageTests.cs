//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Host keyboard input and SCSI storage on the Sun-2/120, checked against its real boot PROM.
    /// </summary>
    /// <remarks>
    /// The two boot tests run POST to the monitor (about 21 million instructions) and then use
    /// the PROM itself as the judge: a monitor command typed through <see cref="IInputMachine"/>
    /// has to change memory, and a mounted disk and tape have to be selected and read by the
    /// PROM's own boot drivers.
    /// </remarks>
    [TestFixture]
    public class Sun2KeyboardAndStorageTests
    {
        /// <summary>
        /// Instructions to finish POST (about 21 million) and the auto-boot attempt. With no media
        /// the PROM probes the SCSI disk and tape for roughly another 110 million instructions
        /// before it prints "No default boot devices" and gives the monitor prompt.
        /// </summary>
        private const int BootInstructions = 160_000_000;

        /// <summary>
        /// Keyboard SCC channel A data register on the Sun-2/120: SCC1 at OBMEM 0x780000,
        /// A2 selects the channel and A1 the data register (same pin wiring as the Sun-3 test).
        /// </summary>
        private const uint KbdChannelADataPort = 0x0078_0000u + (1u << 2) + (1u << 1);

        /// <summary>Records what the initiator selects and the opcode of every command it sends.</summary>
        private sealed class ScsiRecorder : IScsiBusMonitor
        {
            /// <summary>Target ID of every SELECTION, in order.</summary>
            public readonly List<int> SelectedTargets = new List<int>();

            /// <summary>First CDB byte (the opcode) of every command, in order.</summary>
            public readonly List<byte> Opcodes = new List<byte>();

            private bool _inCommand;
            private int _commandIndex;

            /// <inheritdoc/>
            public void OnBusEdge(SCSIControl previous, SCSIControl current, byte data)
            {
                // During SELECTION the data lines carry the target's ID bit (the Sun-2 board does
                // not arbitrate, so only the target bit is driven).
                bool selRising = (current & SCSIControl.Select) != 0 && (previous & SCSIControl.Select) == 0;
                if (selRising)
                {
                    for (int id = 0; id < 7; id++)
                    {
                        if ((data & (1 << id)) != 0) SelectedTargets.Add(id);
                    }
                }

                bool command = ((uint)current & 7u) == (uint)SCSIControl.PhaseCommand;
                if (command && !_inCommand) _commandIndex = 0;
                _inCommand = command;

                bool ackRising = (current & SCSIControl.Acknowledge) != 0 && (previous & SCSIControl.Acknowledge) == 0;
                if (command && ackRising)
                {
                    if (_commandIndex == 0) Opcodes.Add(data);
                    _commandIndex++;
                }
            }
        }

        private static void RunFor(Sun2Machine machine, int instructions)
        {
            for (int done = 0; done < instructions; done += 10_000)
            {
                machine.Run(10_000);
            }
        }

        /// <summary>Type text one character at a time, giving the PROM time to take each key.</summary>
        private static void Type(Sun2Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                ((IInputMachine)machine).TextInput(text[i]);
                RunFor(machine, 300_000);
            }
        }

        /// <summary>Read a byte at a supervisor-data virtual address through the live MMU.</summary>
        private static int ReadVirtualByte(Sun2Machine machine, uint va)
        {
            bool ok = machine.Cpu68010.State.Translator!.TestAddress(
                va, AccessKind.Read, 5, out uint pa, out int space, out _);
            return ok ? machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space) : -1;
        }

        /// <summary>
        /// Wrap the SCSI board's DMA write so every byte that really landed in memory (the write
        /// succeeded and reads back through the MMU) is appended to <paramref name="landed"/>.
        /// </summary>
        private static void RecordDmaIntoMemory(Sun2Machine machine, List<byte> landed)
        {
            RetroCore.Chips.Sun.SCSI.Sun2SCSIBoardDmaWrite inner = machine.Scsi!.DmaWrite!;
            machine.Scsi.DmaWrite = (uint address, uint data, RetroCore.Chips.Sun.SCSI.Sun2SCSIDmaSize size) =>
            {
                bool ok = inner(address, data, size);
                if (ok && machine.Mmu.TestAddress(address & 0x00FF_FFFFu, AccessKind.Read, 5, out uint pa, out int space, out _)
                    && machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space) == (byte)data)
                {
                    landed.Add((byte)data);
                }

                return ok;
            };
        }

        /// <summary>Whether <paramref name="marker"/> occurs in <paramref name="stream"/>.</summary>
        private static bool Contains(List<byte> stream, byte[] marker)
        {
            for (int a = 0; a + marker.Length <= stream.Count; a++)
            {
                int i = 0;
                while (i < marker.Length && stream[a + i] == marker[i]) i++;
                if (i == marker.Length) return true;
            }

            return false;
        }
        [Test]
        public void KeyPressAndRelease_SendMakeBreakThenIdle()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();

            ((IInputMachine)machine).KeyDown(HostKey.A);
            ((IInputMachine)machine).KeyDown(HostKey.A); // host auto-repeat: a real keyboard does not repeat
            ((IInputMachine)machine).KeyUp(HostKey.A);

            Assert.Multiple(() =>
            {
                Assert.That(machine.SccKeyboardMouse.ReadByte(KbdChannelADataPort), Is.EqualTo((byte)77), "make code for A");
                Assert.That(machine.SccKeyboardMouse.ReadByte(KbdChannelADataPort), Is.EqualTo((byte)(77 | 0x80)), "break code for A");
                Assert.That(machine.SccKeyboardMouse.ReadByte(KbdChannelADataPort), Is.EqualTo((byte)0x7F), "IDLE once no key is held");
            });
        }

        [Test]
        public void StorageSlots_AreOneScsiBus_WithAnyDeviceTypePerTarget_AndNoFloppy()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            IReadOnlyList<StorageSlotDescriptor> slots = ((IStorageMountable)machine).GetStorageSlots();

            Assert.That(slots.Count, Is.EqualTo(1),
                "One SCSI bus and nothing else: none of the Sun-2/120 PROMs knows a floppy.");
            StorageSlotDescriptor scsi = slots[0];

            List<string> types = new List<string>();
            for (int i = 0; i < scsi.DeviceTypes!.Length; i++) types.Add(scsi.DeviceTypes[i].Id);

            Assert.Multiple(() =>
            {
                Assert.That(scsi.SlotId, Is.EqualTo(Sun2Machine.ScsiSlotId));
                Assert.That(scsi.MaxUnits, Is.EqualTo(7), "targets 0-6; 7 is the board itself");
                Assert.That(types, Is.EqualTo(new[] { "disk", "tape", "cdrom" }));
            });
        }

        /// <summary>Write a one-block CPTP tape image (block, filemark, end of tape) holding <paramref name="marker"/>.</summary>
        private static void WriteTapeImage(string path, byte[] marker)
        {
            using (FileStream fs = File.Create(path))
            {
                byte[] head = Encoding.ASCII.GetBytes("CPTP:BLK 000512\n");
                fs.Write(head, 0, head.Length);
                byte[] block = new byte[512];
                System.Array.Copy(marker, 0, block, 16, marker.Length);
                fs.Write(block, 0, block.Length);
                byte[] tail = Encoding.ASCII.GetBytes("\nCPTP:MRK\nCPTP:EOT\n");
                fs.Write(tail, 0, tail.Length);
            }
        }

        /// <summary>
        /// One SCSI target takes every device type in turn: a disk, a QIC tape drive and a CD-ROM,
        /// each chosen from the file by default and each overridable by naming the type.
        /// </summary>
        [Test]
        public void ScsiTarget_AcceptsEachDeviceType_ChosenFromTheFileOrNamed()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            IStorageMountable storage = machine;
            const int Target = 3;

            string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "sun2-types-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string disk = Path.Combine(dir, "disk.img");
            File.WriteAllBytes(disk, new byte[512 * 64]);
            string tape = Path.Combine(dir, "tape.tap");
            WriteTapeImage(tape, Encoding.ASCII.GetBytes("TAPE"));
            string tapeNoExtension = Path.Combine(dir, "tape-file-01");
            WriteTapeImage(tapeNoExtension, Encoding.ASCII.GetBytes("TAPE"));
            string cd = Path.Combine(dir, "cd.iso");
            File.WriteAllBytes(cd, new byte[2048 * 16]);

            Assert.Multiple(() =>
            {
                Assert.That(storage.SuggestDeviceType("scsi", disk), Is.EqualTo("disk"));
                Assert.That(storage.SuggestDeviceType("scsi", tape), Is.EqualTo("tape"));
                Assert.That(storage.SuggestDeviceType("scsi", tapeNoExtension), Is.EqualTo("tape"), "a CPTP header means a tape whatever the name");
                Assert.That(storage.SuggestDeviceType("scsi", cd), Is.EqualTo("cdrom"));
            });

            // Chosen from the file.
            Assert.That(storage.MountFile("scsi", Target, disk, true), Is.True, "disk mounts");
            Assert.That(storage.GetMountInfo("scsi", Target)!.Value.DeviceType, Is.EqualTo("disk"));
            Assert.That(machine.Scsi!.GetSCSIDevice(Target), Is.InstanceOf<RetroCore.Devices.SCSI.SCSIConfigurableHDD>());
            Assert.That(storage.MountFile("scsi", Target, tape, true), Is.False, "a target with media mounted must be ejected before it changes");
            Assert.That(storage.Unmount("scsi", Target), Is.True);

            Assert.That(storage.MountFile("scsi", Target, tape, true), Is.True, "tape mounts on the same target");
            Assert.That(storage.GetMountInfo("scsi", Target)!.Value.DeviceType, Is.EqualTo("tape"));
            Assert.That(machine.Scsi.GetSCSIDevice(Target), Is.InstanceOf<RetroCore.Devices.SCSI.SCSITape>());
            Assert.That(storage.Unmount("scsi", Target), Is.True);

            Assert.That(storage.MountFile("scsi", Target, cd, true), Is.True, "CD-ROM mounts on the same target");
            Assert.That(storage.GetMountInfo("scsi", Target)!.Value.DeviceType, Is.EqualTo("cdrom"));
            Assert.That(machine.Scsi.GetSCSIDevice(Target), Is.InstanceOf<RetroCore.Devices.SCSI.SCSICDROM>());
            Assert.That(storage.Unmount("scsi", Target), Is.True);

            // A named type overrides the file, and an unknown type is refused.
            Assert.That(storage.MountFile("scsi", Target, tapeNoExtension, true, "tape"), Is.True);
            Assert.That(machine.Scsi.GetSCSIDevice(Target), Is.InstanceOf<RetroCore.Devices.SCSI.SCSITape>());
            Assert.That(storage.Unmount("scsi", Target), Is.True);
            Assert.That(storage.MountFile("scsi", Target, disk, true, "scanner"), Is.False, "no scanner device class yet");
        }

        /// <summary>
        /// Type a monitor command on the host keyboard and check that the PROM carried it out.
        /// </summary>
        /// <remarks>
        /// "o 10000" opens virtual address 0x10000 as a byte; "5a" plus Return stores 0x5A there.
        /// The byte reads 0xFF (memory-test fill) before, so a change to exactly 0x5A can only come
        /// from the PROM having decoded every one of those key strokes.
        /// </remarks>
        [Test]
        public void Sun2_120_Keyboard_TypedMonitorCommandWritesMemory()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            // With an Ethernet board and no disk the PROM waits for the network instead of showing its prompt.
            machine.ConfigureFromArgs(new[] { "--ethernet=none" });
            machine.Reset();
            RunFor(machine, BootInstructions);

            Assert.That(ReadVirtualByte(machine, 0x10000), Is.EqualTo(0xFF),
                "Before typing, 0x10000 holds the memory-test fill.");

            Type(machine, "o 10000\r5a\r");

            Assert.That(ReadVirtualByte(machine, 0x10000), Is.EqualTo(0x5A),
                "The PROM monitor must have taken 'o 10000', '5a', Return from the keyboard and stored 0x5A.");
        }

        /// <summary>
        /// Mount a disk at SCSI target 0 and a tape at target 4 and let the PROM's auto-boot use
        /// them: it must select both, send READ to both, and the blocks must land in RAM by DMA.
        /// </summary>
        /// <remarks>
        /// The disk carries no Sun label, so the PROM gives up on sd() after reading block 0 and
        /// moves on to st() - the order its auto-boot already uses. The target IDs are the PROM's
        /// own choice for sd(0,0,0) and st(0,0,0), which is what this test pins.
        /// </remarks>
        [Test]
        public void Sun2_120_Storage_PromAutoBootReadsMountedDiskAndTape()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            // With an Ethernet board the PROM goes from the disk to the network and stays there.
            machine.ConfigureFromArgs(new[] { "--ethernet=none" });
            machine.Reset();
            ScsiRecorder recorder = new ScsiRecorder();
            machine.Scsi!.Bus.AttachMonitor(recorder);
            List<byte> landed = new List<byte>();
            RecordDmaIntoMemory(machine, landed);

            string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "sun2-storage-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);

            byte[] diskMarker = Encoding.ASCII.GetBytes("SUN2 DISK BLOCK ZERO MARKER");
            byte[] tapeMarker = Encoding.ASCII.GetBytes("SUN2 QIC TAPE BLOCK MARKER");

            string disk = Path.Combine(dir, "disk.img");
            byte[] diskImage = new byte[1024 * 1024];
            System.Array.Copy(diskMarker, 0, diskImage, 16, diskMarker.Length);
            File.WriteAllBytes(disk, diskImage);

            // One 512-byte block, a filemark, end of tape (the CPTP layout SCSITapeFile reads).
            string tape = Path.Combine(dir, "tape.tap");
            WriteTapeImage(tape, tapeMarker);

            Assert.That(machine.MountFile("scsi", 0, disk, readOnly: true), Is.True, "mount disk at target 0");
            Assert.That(machine.MountFile("scsi", 4, tape, readOnly: true), Is.True, "mount tape at target 4");

            // With media present the auto-boot reaches both devices well inside POST plus
            // 20 million instructions; no need for the long no-media probe budget.
            RunFor(machine, 40_000_000);

            Assert.Multiple(() =>
            {
                Assert.That(recorder.SelectedTargets, Does.Contain(0), "auto-boot must select the disk at target 0");
                Assert.That(recorder.SelectedTargets, Does.Contain(4), "auto-boot must select the tape at target 4");
                Assert.That(recorder.Opcodes, Does.Contain((byte)0x08), "the PROM must send READ(6)");
                Assert.That(Contains(landed, diskMarker), Is.True, "disk block 0 must arrive in memory by DMA");
                Assert.That(Contains(landed, tapeMarker), Is.True, "the tape block must arrive in memory by DMA");
            });

            machine.Unmount("scsi", 0);
            machine.Unmount("scsi", 4);
        }
    }
}
