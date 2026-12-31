//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.Devices.S370.Dasd;
using RetroIO.Storage.Ckd;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// Disks on the device list (3330, 3350, 3380, 3390 with a CKD image) and the load key
    /// (GA22-7000-4 "Initial Program Loading", pages 54-55).
    /// </summary>
    [TestFixture]
    public class S370MachineDiskTests
    {
        /// <summary>A folder in %TEMP% for this test's images, deleted after it.</summary>
        private string _folder = string.Empty;

        /// <summary>The machines a test made; disposed in TearDown so their image files close.</summary>
        private readonly System.Collections.Generic.List<System370Machine> _machines = new System.Collections.Generic.List<System370Machine>();

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-disk-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _machines.Count; i++) _machines[i].Dispose();
            _machines.Clear();
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // An image still open after a failed test; NUnit reports the failure itself.
            }
        }

        // ------------------------------------------------------------------ device list entries

        [Test]
        public void A_disk_entry_reads_with_and_without_ro_and_with_a_full_path()
        {
            string path = NewImage("3350", "a.350");
            S370DeviceRegistry registry = MachineRegistry();

            S370DeviceEntry rw = S370DeviceEntry.Parse("3350:190:" + path, registry)!;
            Assert.That(rw.TypeName, Is.EqualTo("3350"));
            Assert.That(rw.Address, Is.EqualTo((ushort)0x190));
            Assert.That(rw.Parameters[1], Is.EqualTo(path), "the drive letter stays on the path");
            Assert.That(rw.ToString(), Is.EqualTo("3350:190:" + path));

            S370DeviceEntry ro = S370DeviceEntry.Parse("3350:191:" + path + ":ro", registry)!;
            Assert.That(ro.Parameters.Length, Is.EqualTo(3));
            Assert.That(ro.Parameters[2], Is.EqualTo("ro"));
        }

        [Test]
        public void A_disk_entry_without_an_image_is_refused()
        {
            ArgumentException? e = Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3350:190", MachineRegistry()));
            Assert.That(e!.Message, Does.Contain("3350"));
        }

        [Test]
        public void A_disk_entry_whose_file_does_not_exist_is_refused_in_plain_words()
        {
            string missing = Path.Combine(_folder, "nothing-here.350");
            ArgumentException? e = Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3350:190:" + missing, MachineRegistry()));
            Assert.That(e!.Message, Does.Contain("does not exist"));
            Assert.That(e.Message, Does.Contain(missing));
        }

        [Test]
        public void A_disk_entry_with_a_bad_access_value_is_refused()
        {
            string path = NewImage("3350", "a.350");
            ArgumentException? e = Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("3350:190:" + path + ":rx", MachineRegistry()));
            Assert.That(e!.Message, Does.Contain("rw or ro"));
        }

        [Test]
        public void A_relative_image_path_is_taken_from_the_machines_media_folder()
        {
            System370Machine m = NewMachine();
            m.DeviceTypes.TryFind("3350", out IS370DeviceType? type);
            string expected = Path.GetFullPath(Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineMediaRoot("S370"), "vol.350"));
            Assert.That(((S370DasdDeviceType)type!).ResolvePath("vol.350"), Is.EqualTo(expected));
        }

        [Test]
        public void An_image_of_another_device_type_is_refused_and_the_old_list_stays()
        {
            string path = NewImage("3380", "a.380");
            System370Machine m = NewMachine();
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path }));
            Assert.That(m.InstalledDevices.Count, Is.EqualTo(1), "only the default 3215");
            Assert.DoesNotThrow(() => File.Delete(path), "the refused image was closed again");
        }

        [Test]
        public void A_cut_short_image_is_refused_with_its_name_and_device()
        {
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "short-" + Guid.NewGuid().ToString("N") + ".390");
            // A compressed 3390 image cut off inside its table of tables, which starts at 1024.
            byte[] cut = new byte[1100];
            System.Text.Encoding.ASCII.GetBytes("CKD_C370").CopyTo(cut, 0);
            cut[8] = 15;                    // heads
            cut[13] = 0xDE;                 // track size 56832 = X'DE00'
            cut[16] = 0x90;                 // device type 3390
            cut[516] = 66;                  // table entries
            cut[521] = 1;                   // 256 tracks a table
            cut[552] = 100;                 // cylinders
            File.WriteAllBytes(path, cut);
            try
            {
                System370Machine m = new System370Machine();
                Exception? ex = Assert.Catch(() => m.ConfigureFromArgs(new[] { "--device1=3390:390:" + path }));
                Assert.That(ex!.Message, Does.Contain(Path.GetFileName(path)).And.Contain("390"));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void A_read_only_3380_is_mounted_and_its_image_is_not_open_for_writing()
        {
            // A read-only 3380 was refused as not modeled; the drive now answers a write with
            // equipment check and write inhibited (the disk package's README and its tests).
            string path = NewImage("3380", "a.380");
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                System370Machine m = NewMachine();
                m.ConfigureFromArgs(new[] { "--device1=3380:190:" + path + ":ro" });
                Assert.That(m.InstalledDevices[1].Device, Is.InstanceOf<S370Dasd>());
                m.ConfigureFromArgs(new[] { "--device1=none" });
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }

        [Test]
        public void Changing_the_device_list_closes_the_old_image()
        {
            string path = NewImage("3350", "a.350");
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path });
            Assert.That(m.InstalledDevices[1].Device, Is.InstanceOf<S370Dasd>());
            m.ConfigureFromArgs(new[] { "--device1=none" });
            Assert.DoesNotThrow(() => File.Delete(path));
        }

        // ------------------------------------------------------------------ a disk answering through the machine

        [Test]
        public void A_3350_on_the_device_list_answers_TIO_SIO_and_Sense_ID()
        {
            // 0x200 TIO X'190' (takes the mount's not-ready-to-ready device end), SIO X'190' on
            // the CAW at 72 -> CCW 0x300 Sense ID into 0x400 (SLI, count 7), LPSW 0x220 = wait
            // with channel 1 enabled. I/O new PSW: disabled wait at 0x123.
            // The disk is mounted after the storage image is loaded: loading resets the machine,
            // and the system reset that goes with it clears a device end the drive holds
            // (GA26-1661-9 page 2-2), so the mount must come after it to leave one pending.
            string path = NewImage("3350", "a.350");
            System370Machine m = NewMachine();
            byte[] image = new byte[0x410];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 72, 0x00, 0x00, 0x03, 0x00);
            Put(image, 120, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x23);
            Put(image, 0x200, 0x9D, 0x00, 0x01, 0x90, 0x9C, 0x00, 0x01, 0x90, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0x40, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            Put(image, 0x300, S370DasdCommand.SenseId, 0x00, 0x04, 0x00, 0x20, 0x00, 0x00, 0x07);
            ((IProgramLoadable)m).LoadProgram(image, false);
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path });

            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(1), "TIO: status pending at the drive");
            Assert.That(m.MainStorage[68], Is.EqualTo((byte)0x04), "CSW unit status: device end from the mount (GA26-1661-9 page 2-9)");

            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(0), "SIO accepted");

            m.Run(100_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "I/O new PSW taken");
            Assert.That(Read16(m, 58), Is.EqualTo((ushort)0x0190), "interruption code = I/O address");
            Assert.That(m.MainStorage[68], Is.EqualTo((byte)0x0C), "channel end + device end");
            byte[] expected = { 0xFF, 0x38, 0x80, 0x01, 0x33, 0x50, 0x00 };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(m.MainStorage[0x400 + i], Is.EqualTo(expected[i]), "Sense ID byte " + i + " (GA26-1661-9 page 4-59)");
            }
        }

        // ------------------------------------------------------------------ the load key

        [Test]
        public void The_ipl_device_setting_reads_three_hex_digits_or_none()
        {
            System370Machine m = NewMachine();
            Assert.That(m.IplDevice, Is.EqualTo(-1));
            m.ConfigureFromArgs(new[] { "--ipl-device=1a0" });
            Assert.That(m.IplDevice, Is.EqualTo(0x1A0));
            m.ConfigureFromArgs(new[] { "--ipl-device=none" });
            Assert.That(m.IplDevice, Is.EqualTo(-1));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--ipl-device=1G0" }));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--ipl-device=1900" }));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--ipl-clear=maybe" }));
        }

        [Test]
        public void The_load_key_without_an_ipl_device_is_refused()
        {
            System370Machine m = NewMachine();
            Assert.Throws<InvalidOperationException>(() => m.PressLoadKey());
        }

        [Test]
        public void IPL_from_an_address_with_no_device_idles_with_the_load_indicator_on_and_stores_nothing()
        {
            // GA22-7000-4 page 55: not operational -> "the CPU idles, and the load indicator
            // remains on ... The address of the I/O device used in the IPL operation is not
            // stored ... the contents of other main-storage locations remain unchanged."
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--ipl-device=0C0" });
            for (int a = 0; a < 0x200; a++) m.MainStorage[a] = 0xA5;

            m.PressLoadKey();

            Assert.That(m.LoadIndicator, Is.True);
            Assert.That(m.LoadFailure, Does.Contain("0C0"));
            Assert.That(m.MainStorage[2], Is.EqualTo((byte)0xA5), "no I/O address stored at 2-3");
            Assert.That(m.MainStorage[186], Is.EqualTo((byte)0xA5), "nor at 186-187");
            Assert.That(m.MainStorage[0x1FF], Is.EqualTo((byte)0xA5));
            Assert.That(m.Run(1000), Is.EqualTo(0), "the CPU idles");
        }

        [Test]
        public void IPL_from_a_3350_reads_the_IPL_record_loads_its_PSW_and_runs_the_program()
        {
            // Track 0 of cylinder 0: R1 data = the 24-byte IPL record, R2 data = the program.
            // IPL record: PSW (BC mode, disabled, PC 0x200); CCW1 at 8 = Read Data of the next
            // record (R2) into 0x200, SLI, count 24; CCW2 at 16 unused.
            // Program at 0x200: LA 1,X'5A'; LPSW 0x210; 0x210 = disabled wait PSW at 0xABC.
            byte[] ipl =
            {
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00,
                S370DasdCommand.ReadData, 0x00, 0x02, 0x00, 0x20, 0x00, 0x00, 0x18,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            };
            byte[] program =
            {
                0x41, 0x10, 0x00, 0x5A, 0x82, 0x00, 0x02, 0x10,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x0A, 0xBC,
            };
            string path = NewImage("3350", "ipl.350", ipl, program);
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path, "--ipl-device=190" });

            // The loading is an access of the CPU, so a listener on the bus hears it.
            string heard = " ";
            m.Bus.MemoryAccessed += (address, _, _, isWrite, _, _) => heard += (isWrite ? "W" : "R") + address + " ";

            m.PressLoadKey();
            m.Run(100_000);

            Assert.That(heard, Does.Contain(" R0 R1 R2 R3 R4 R5 R6 R7 W2 W3 "));
            Assert.That(m.LoadIndicator, Is.False, "the load completed");
            Assert.That(Read16(m, 2), Is.EqualTo((ushort)0x0190), "BC-mode PSW: the I/O address stored at 2-3 (page 54)");
            Assert.That(m.S370.Registers.GetGeneral(1), Is.EqualTo(0x5Au), "the program ran");
            Assert.That(m.S370.Registers.WaitState, Is.True);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0xABCu));
        }

        [Test]
        public void IPL_with_an_EC_mode_PSW_stores_the_address_at_185_to_187()
        {
            // PSW 00080000 00000200: EC mode (bit 12), disabled, PC 0x200. Page 54: "when the EC
            // mode is specified, the I/O address is stored at locations 186-187, and zeros are
            // stored at location 185".
            byte[] ipl =
            {
                0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00,
                S370DasdCommand.ReadData, 0x00, 0x02, 0x00, 0x20, 0x00, 0x00, 0x18,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            };
            string path = NewImage("3350", "ec.350", ipl, WaitProgram());
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path, "--ipl-device=190" });
            m.MainStorage[185] = 0xA5;

            // The loading is an access of the CPU, so a listener on the bus hears it.
            string heard = " ";
            m.Bus.MemoryAccessed += (address, _, _, isWrite, _, _) => heard += (isWrite ? "W" : "R") + address + " ";

            m.PressLoadKey();
            m.Run(100_000);

            Assert.That(heard, Does.Contain(" R0 R1 R2 R3 R4 R5 R6 R7 W185 W186 W187 "));
            Assert.That(m.LoadIndicator, Is.False, m.LoadFailure);
            Assert.That(m.MainStorage[185], Is.EqualTo((byte)0));
            Assert.That(Read16(m, 186), Is.EqualTo((ushort)0x0190));
            Assert.That(Read16(m, 2), Is.EqualTo((ushort)0x0000), "not at 2-3 in EC mode: the PSW bytes read there stay");
            Assert.That(m.S370.Registers.GetGeneral(1), Is.EqualTo(0x5Au), "the program ran");
        }

        [Test]
        public void IPL_ending_with_incorrect_length_idles_with_the_load_indicator_on()
        {
            // CCW at 8: Read Data of R2 (24 bytes) with count 10 and no SLI -> incorrect length,
            // a channel condition: page 55, the load does not complete and the address is not
            // stored.
            byte[] ipl =
            {
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00,
                S370DasdCommand.ReadData, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x0A,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            };
            string path = NewImage("3350", "il.350", ipl, WaitProgram());
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path, "--ipl-device=190" });

            m.PressLoadKey();
            Assert.That(m.Run(100_000), Is.EqualTo(0), "no instruction runs");

            Assert.That(m.LoadIndicator, Is.True);
            Assert.That(m.LoadFailure, Does.Contain("did not complete").And.Contain("channel status 40"));
            Assert.That(Read16(m, 2), Is.EqualTo((ushort)0x0000), "the I/O address is not stored");
            Assert.That(m.Run(1000), Is.EqualTo(0), "the CPU idles");
            Assert.That(m.S370.Registers.GetGeneral(1), Is.Not.EqualTo(0x5Au));
        }

        [Test]
        public void IPL_with_a_PSW_format_error_idles_with_the_load_indicator_on()
        {
            // PSW 80080000 00000200: EC mode with bit 0 on, an unassigned EC bit (page 34).
            byte[] ipl =
            {
                0x80, 0x08, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00,
                S370DasdCommand.ReadData, 0x00, 0x02, 0x00, 0x20, 0x00, 0x00, 0x18,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            };
            string path = NewImage("3350", "fmt.350", ipl, WaitProgram());
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path, "--ipl-device=190" });

            m.PressLoadKey();
            Assert.That(m.Run(100_000), Is.EqualTo(0));

            Assert.That(m.LoadIndicator, Is.True);
            Assert.That(m.LoadFailure, Does.Contain("format error"));
            Assert.That(Read16(m, 186), Is.EqualTo((ushort)0x0000), "the I/O address is not stored");
        }

        [Test]
        public void A_system_reset_clears_the_device_end_a_disk_holds_from_its_mount()
        {
            // GA26-1661-9 page 2-2 (3880): at a system reset "the interrupt for the channel is
            // reset, as well as each device connected to the channel".
            string path = NewImage("3350", "r.350");
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path });
            S370Dasd disk = (S370Dasd)m.InstalledDevices[1].Device;
            Assert.That(disk.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd), "the mount's not-ready-to-ready device end");

            m.Reset();

            Assert.That(disk.PendingStatus, Is.EqualTo(S370UnitStatus.None));
        }

        // ------------------------------------------------------------------ the real TK5 system volume

        [Test]
        [Explicit("Copies the 52 MB TK5 system volume and tries an IPL from it; needs the TK5 download.")]
        public void IPL_TK5_from_a_copy_of_its_system_volume()
        {
            string original = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "S370", "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd", "tk5res.390");
            if (!File.Exists(original)) Assert.Fail("The TK5 volume is not at " + original);
            string copy = Path.Combine(_folder, "tk5res.390");
            File.Copy(original, copy);

            // TK5's own configuration (conf/tk5.cnf) has the volume at 0390 on a 3990.
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3390:390:" + copy, "--ipl-device=390" });
            try
            {
                m.PressLoadKey();
                long executed = m.Run(1_000_000);
                TestContext.Out.WriteLine("Load indicator " + m.LoadIndicator + ", " + executed + " instructions, PSW "
                    + m.S370.Registers.Psw.ToString("X16") + ", stop " + m.S370.StopMode + (m.LoadFailure == null ? string.Empty : ", " + m.LoadFailure));
            }
            finally
            {
                m.Dispose();
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>The registry of a new machine (with the disk types, which need a machine).</summary>
        /// <returns>The registry.</returns>
        private S370DeviceRegistry MachineRegistry() => NewMachine().DeviceTypes;

        /// <summary>A machine disposed after the test.</summary>
        /// <returns>The machine.</returns>
        private System370Machine NewMachine()
        {
            System370Machine m = new System370Machine();
            _machines.Add(m);
            return m;
        }

        /// <summary>A new plain CKD image of one cylinder; track 0 of cylinder 0 gets R0 and the records given.</summary>
        /// <param name="model">The device, such as 3350.</param>
        /// <param name="name">The file name in the test folder.</param>
        /// <param name="records">Data of records 1, 2, ... (no keys).</param>
        /// <returns>The full path.</returns>
        private string NewImage(string model, string name, params byte[][] records)
        {
            string path = Path.Combine(_folder, name);
            using CkdImage image = CkdImage.Create(path, CkdDeviceTable.FindByName(model), CkdImageFormat.Plain, 1, CkdCompression.None, "TEST");
            if (records.Length > 0)
            {
                CkdTrackBuilder b = new CkdTrackBuilder(0, 0, image.TrackSize);
                b.AddRecord0();
                for (int i = 0; i < records.Length; i++) b.AddRecord((byte)(i + 1), Array.Empty<byte>(), records[i]);
                image.WriteTrack(0, 0, b.Finish().Span);
            }

            return path;
        }

        /// <summary>The program of record 2 at 0x200: LA 1,X'5A'; LPSW 0x210 (disabled wait at 0xABC).</summary>
        /// <returns>The 24 bytes.</returns>
        private static byte[] WaitProgram() => new byte[]
        {
            0x41, 0x10, 0x00, 0x5A, 0x82, 0x00, 0x02, 0x10,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x0A, 0xBC,
        };

        private static void Put(byte[] image, int at, params byte[] bytes) => bytes.CopyTo(image, at);

        private static ushort Read16(System370Machine m, int a) => (ushort)((m.MainStorage[a] << 8) | m.MainStorage[a + 1]);
    }
}
