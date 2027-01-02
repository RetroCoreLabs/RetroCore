//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Storage;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// What a host (the RetroCore UI) needs from a Sun-4c: one catalogue entry per model, the
    /// PROM loaded after construction, the serial consoles, the keyboard and the mouse.
    /// </summary>
    [TestFixture]
    public sealed class Sun4cHostInputTests
    {
        // SCC0 (keyboard and mouse) at PA 0xF0000000. Address bit 2 picks the channel
        // (1 = A) and bit 1 picks data (1) or control (0), so A data is +6 and B data is +2.
        private const uint Scc0ChannelAData = 0xF000_0006;
        private const uint Scc0ChannelBData = 0xF000_0002;

        /// <summary>
        /// Every catalogue type, the configId its constructor builds, and its PROM file.
        /// </summary>
        private static readonly object[] s_catalogue =
        {
            new object[] { typeof(Sun4cMachine), "ss2", "sun4c", "ss2-29.rom" },
            new object[] { typeof(Sun4cSS1Machine), "ss1", "sun4c-ss1", "ss1v29.rom" },
            new object[] { typeof(Sun4cSS1PlusMachine), "ss1+", "sun4c-ss1p", "525-1108-05_1.3_ver_4.bin" },
            new object[] { typeof(Sun4cIPCMachine), "ipc", "sun4c-ipc", "ipc.bin" },
            new object[] { typeof(Sun4cIPXMachine), "ipx", "sun4c-ipx", "ipx-29.rom" },
        };

        // SunOS's "format" shows this drive as "SUN2.1G cyl 2733 alt 2 hd 19 sec 80".
        [TestCase("ss1")]
        [TestCase("ss1+")]
        [TestCase("ss2")]
        [TestCase("ipc")]
        [TestCase("ipx")]
        public void NewDisk_IsADriveSunOsKnows_AndNotOfferedForTheCdRom(string config)
        {
            MachineBase machine = new Sun4cMachine(config);

            IReadOnlyList<StorageImageSize> sizes = machine.GetImageSizes("scsi0", 3);

            Assert.That(sizes, Has.Count.EqualTo(1));
            Assert.That(sizes[0].Id, Is.EqualTo("SUN2.1G"));
            Assert.That(sizes[0].Bytes, Is.EqualTo((2733L + 2) * 19 * 80 * 512));
            Assert.That(machine.GetImageSizes("scsi0", 6), Is.Empty, "target 6 is the CD-ROM's");
        }

        /// <summary>
        /// The new disk is the same as before the list could hold other kinds of disk: one unformatted
        /// entry with the drive's cylinders, heads and sectors, any name ending, and a file of exactly
        /// that many bytes, which the drive takes.
        /// </summary>
        [Test]
        public void NewDisk_IsTheSameFileAsBefore()
        {
            MachineBase machine = new Sun4cMachine("ss2");
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-sun4c-newdisk-" + System.Guid.NewGuid().ToString("N"), "Media", "HardDisks");
            string path = Path.Combine(folder, "sd3.img");
            try
            {
                StorageImageSize size = machine.GetImageSizes("scsi0", 3)[0];
                Assert.That(size.DisplayName, Is.EqualTo("SUN2.1G"));
                Assert.That((size.Cylinders, size.Heads, size.SectorsPerTrack), Is.EqualTo((2735, 19, 80)));
                Assert.That(size.FileExtension, Is.Null);

                Assert.That(machine.CreateImage("scsi0", 3, "SUN2.1G", path, false, out string? problem), Is.True, problem);

                // The file has no blocks of its own until something is written (it is made with SetLength).
                Assert.That(new FileInfo(path).Length, Is.EqualTo(2128486400L));
                byte[] start = new byte[65536];
                using (FileStream fs = File.OpenRead(path))
                {
                    fs.ReadExactly(start);
                }
                Assert.That(System.Array.FindIndex(start, b => b != 0), Is.EqualTo(-1), "a new disk starts with zeros");

                // The drive takes the new disk, as the storage window does straight after making it.
                Assert.That(machine.MountFile("scsi0", 3, path, false), Is.True);
                Assert.That(machine.IsMounted("scsi0", 3), Is.True);
                Assert.That(machine.Unmount("scsi0", 3), Is.True);
            }
            finally
            {
                try { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!, true); } catch (IOException) { }
            }
        }

        [TestCaseSource(nameof(s_catalogue))]
        public void EachModel_IsItsOwnCatalogueEntry_WithItsOwnProm(Type type, string configId, string id, string promFile)
        {
            MachineAttribute? machine = (MachineAttribute?)Attribute.GetCustomAttribute(type, typeof(MachineAttribute), inherit: false);
            Assert.That(machine, Is.Not.Null, $"{type.Name} has no [Machine] of its own");
            Assert.That(machine!.Id, Is.EqualTo(id));
            Assert.That(machine.FolderName, Is.EqualTo("Sun4c"), "all models share one media folder");
            Assert.That(machine.Mouse, Is.EqualTo(MouseType.SunMouseSystems));

            // The ROMs of the screen cards are listed too; the machine starts without them.
            MachineRomAttribute[] roms = (MachineRomAttribute[])Attribute.GetCustomAttributes(type, typeof(MachineRomAttribute), inherit: false);
            MachineRomAttribute[] required = Array.FindAll(roms, r => r.Required);
            Assert.That(required, Has.Length.EqualTo(1), $"{type.Name} needs its own boot PROM and nothing else");
            Assert.That(required[0].Files, Is.EqualTo(new[] { promFile }));

            // The host builds the machine with its parameterless constructor.
            Sun4cMachine built = (Sun4cMachine)Activator.CreateInstance(type)!;
            Assert.That(built.Config.ConfigId, Is.EqualTo(configId));
            Assert.That(built.Config.PromFileNames, Is.EqualTo(new[] { promFile }),
                "a model's PROM list holds only its own PROM");
            Assert.That(built.IsRomLoaded, Is.False, "the parameterless constructor loads no PROM");
            Assert.That(built.Config.CpuClockHz, Is.EqualTo((uint)machine.CpuClockHz));
        }

        [Test]
        public void TryLoadRomFromDirectory_InstallsTheModelsOwnProm_AndIgnoresAnother()
        {
            string root = Path.Combine(Path.GetTempPath(), "sun4c-rom-" + Guid.NewGuid().ToString("N"));
            string roms = Path.Combine(root, "ROMs");
            Directory.CreateDirectory(roms);
            try
            {
                Sun4cSS1PlusMachine machine = new Sun4cSS1PlusMachine();

                // Only another model's PROM present: nothing loads.
                File.WriteAllBytes(Path.Combine(roms, "ss2-29.rom"), new byte[256 * 1024]);
                Assert.That(machine.TryLoadRomFromDirectory(root), Is.False);
                Assert.That(machine.IsRomLoaded, Is.False);

                byte[] image = new byte[128 * 1024];
                image[0] = 0xA0;
                image[1] = 0x1B;
                image[2] = 0x2C;
                image[3] = 0x3D;
                File.WriteAllBytes(Path.Combine(roms, "525-1108-05_1.3_ver_4.bin"), image);
                Assert.That(machine.TryLoadRomFromDirectory(root), Is.True);
                Assert.That(machine.IsRomLoaded, Is.True);

                // The EPROM is type 1 at 0xF6000000, big endian.
                SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
                Assert.That(bus.ReadPhysical32(0xF600_0000, (int)Chips.Sun.Sun4cMemorySpace.OBIO), Is.EqualTo(0xA01B2C3Du));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public void ScsiSlot_MountsADiskOnTarget0_AndRefusesTheHostId()
        {
            Sun4cSS1PlusMachine machine = new Sun4cSS1PlusMachine();
            Assert.That(machine.EspBoard!.GetSCSIDevice(0), Is.Null, "no target before a mount");

            Assert.That(machine.Storage.Mount("scsi0", 0, new MemoryStream(new byte[1024 * 1024]), "sd0.img", readOnly: false), Is.True);
            Assert.That(machine.Storage.IsMounted("scsi0", 0), Is.True);
            Assert.That(machine.EspBoard.GetSCSIDevice(0), Is.Not.Null, "the mount puts a disk target on the ESP");

            // ID 7 is the ESP itself.
            Assert.That(machine.Storage.Mount("scsi0", 7, new MemoryStream(new byte[512]), "host.img", readOnly: false), Is.False);

            Assert.That(machine.Storage.Unmount("scsi0", 0), Is.True);
            Assert.That(machine.EspBoard.GetSCSIDevice(0), Is.Null, "the unmount takes the target away");
        }

        // The SS2's PROM boots a CD from target 6 and a disk from target 3 (its devalias).
        [Test]
        public void ScsiSlot_MountsAnIsoAsACdRom_WithTheBlocksSunOsReads()
        {
            string iso = Path.Combine(Path.GetTempPath(), "sun4c-cd-" + Guid.NewGuid().ToString("N") + ".iso");
            File.WriteAllBytes(iso, new byte[2048 * 16]);
            Sun4cMachine machine = new Sun4cMachine();
            try
            {
                Assert.That(((IStorageMountable)machine).MountFile("scsi0", 6, iso, readOnly: true), Is.True);

                SCSICDROM drive = (SCSICDROM)machine.EspBoard!.GetSCSIDevice(6)!;
                Assert.That(drive.Config.SectorBytes, Is.EqualTo(512));
            }
            finally
            {
                machine.Storage.Unmount("scsi0", 6);
                File.Delete(iso);
            }
        }

        [Test]
        public void ConfigureFromArgs_MountsADiskFile_AndSetsTheHostCursor()
        {
            string image = Path.Combine(Path.GetTempPath(), "sun4c-sd0-" + Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(image, new byte[64 * 1024]);
            Sun4cMachine machine = new Sun4cMachine();
            try
            {
                Assert.That(machine.ShowHostCursor, Is.True, "on by default: the PROM draws no pointer");
                machine.ConfigureFromArgs(new[] { "--mount=scsi0:0=" + image, "--" + AbsolutePointerOptions.HostCursor + "=false" });
                Assert.That(machine.Storage.IsMounted("scsi0", 0), Is.True);
                Assert.That(machine.EspBoard!.GetSCSIDevice(0), Is.Not.Null);
                Assert.That(machine.ShowHostCursor, Is.False);

                // A storage-only call leaves the cursor choice alone.
                machine.ConfigureFromArgs(new[] { "--dir", Path.GetTempPath() });
                Assert.That(machine.ShowHostCursor, Is.False);
            }
            finally
            {
                machine.Storage.Unmount("scsi0", 0);
                File.Delete(image);
            }
        }

        [TestCaseSource(nameof(s_catalogue))]
        public void EachModel_OffersTheHostCursorOption(Type type, string configId, string id, string promFile)
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(type);
            bool found = false;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == AbsolutePointerOptions.HostCursor)
                {
                    found = true;
                    Assert.That(options[i].Kind, Is.EqualTo(MachineOptionKind.Bool));
                    Assert.That(options[i].Default, Is.EqualTo("true"));
                }
            }
            Assert.That(found, Is.True, id + " offers no host-cursor option");
        }

        [Test]
        public void Consoles_AreTtyaThenTtyb_OnTheConsoleScc()
        {
            Sun4cMachine machine = new Sun4cMachine();
            IConsoleHost host = machine;
            Assert.That(host.PrimaryConsole, Is.SameAs(machine.Ttya));
            Assert.That(host.Consoles.Count, Is.EqualTo(2));
            Assert.That(host.Consoles[0], Is.SameAs(machine.Ttya));
            Assert.That(host.Consoles[1], Is.SameAs(machine.Ttyb));
        }

        [Test]
        public void KeyboardResetCommand_IsAnsweredWithTheType4Reply()
        {
            Sun4cMachine machine = new Sun4cMachine();
            machine.Reset();
            machine.SccKeyboard.WriteByte(Scc0ChannelAData, 0x01);

            // Reset acknowledge, keyboard type 4, then IDLE.
            Assert.That(machine.SccKeyboard.ReadByte(Scc0ChannelAData), Is.EqualTo((byte)0xFF));
            Assert.That(machine.SccKeyboard.ReadByte(Scc0ChannelAData), Is.EqualTo((byte)0x04));
            Assert.That(machine.SccKeyboard.ReadByte(Scc0ChannelAData), Is.EqualTo((byte)0x7F));
        }

        [Test]
        public void KeyboardLayoutCommand_IsAnsweredWithTheUnitedStatesLayout()
        {
            // SPARC Keyboard Specification 3.2.2 / 3.2.3 and Table 3: 0x0F gets 0xFE, then the
            // layout switch byte, 0x00 for UNITED STATES.
            Sun4cMachine machine = new Sun4cMachine();
            machine.Reset();
            machine.SccKeyboard.WriteByte(Scc0ChannelAData, 0x0F);
            Assert.That(machine.SccKeyboard.ReadByte(Scc0ChannelAData), Is.EqualTo((byte)0xFE));
            Assert.That(machine.SccKeyboard.ReadByte(Scc0ChannelAData), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void KeyboardLedCommand_TakesTheNextByteAsItsStatus_NotAsACommand()
        {
            // 0x0E is followed by an LED status byte. Status 0x01 (Num Lock) is also the reset
            // command's value, so a keyboard that took it as a command would answer 0xFF 0x04 0x7F.
            Sun4cMachine machine = new Sun4cMachine();
            machine.Reset();
            machine.SccKeyboard.WriteByte(Scc0ChannelAData, 0x0E);
            machine.SccKeyboard.WriteByte(Scc0ChannelAData, 0x01);
            machine.SccKeyboard.WriteByte(Scc0ChannelAData, 0x0F);
            Assert.That(machine.SccKeyboard.ReadByte(Scc0ChannelAData), Is.EqualTo((byte)0xFE),
                "the first answer is the layout reply, so the status byte gave no reset reply");
        }

        [Test]
        public void HostKey_ReachesTheKeyboardChannel_AsAMakeCode()
        {
            Sun4cMachine machine = new Sun4cMachine();
            machine.Reset();
            machine.TextInput('a');

            // Sun Type-4 'A' is key 0x4D (77). Typing gives the make code first.
            Assert.That(machine.SccKeyboard.ReadByte(Scc0ChannelAData), Is.EqualTo((byte)0x4D));
        }

        [Test]
        public void MovePointer_IsSentOnScc0ChannelB_ByTheScheduler()
        {
            // The CPU needs a program that runs on: with nothing in the PROM the watchdog resets
            // the machine, SCC included, over and over.
            byte[] prom = new byte[128 * 1024];
            BinaryPrimitives.WriteUInt32BigEndian(prom, 0x1080_0000u);                  // ba .
            BinaryPrimitives.WriteUInt32BigEndian(prom.AsSpan(sizeof(uint)), 0x0100_0000u); // nop
            Sun4cMachine machine = new Sun4cMachine("ss2", prom);
            machine.Reset();
            machine.MovePointer(5, 3, button1: true, button2: false);
            Assert.That(machine.Mouse.HasPendingState, Is.True);

            for (int i = 0; i < 64 && machine.Mouse.HasPendingState; i++) machine.Run(65536);

            Assert.That(machine.Mouse.HasPendingState, Is.False, "the scheduler never ticked the mouse");
            // Mouse Systems header: 0x80 plus the three button bits, a pressed button is 0.
            Assert.That(machine.Mouse.LastButtonByte, Is.EqualTo((byte)0x83));
            Assert.That(machine.SccKeyboard.ReadByte(Scc0ChannelBData), Is.EqualTo((byte)0x83));

            // The middle button is bit 1 of the header. SunView moves windows with it.
            machine.MoveThreeButtonPointer(0, 0, button1: false, button2: false, button3: true);
            for (int i = 0; i < 64 && machine.Mouse.HasPendingState; i++) machine.Run(65536);
            Assert.That(machine.Mouse.LastButtonByte, Is.EqualTo((byte)0x85));
        }
    }
}
