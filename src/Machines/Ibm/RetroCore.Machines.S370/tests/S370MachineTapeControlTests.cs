//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Devices.S370.Tape;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The 2401 tape entry (a 2401 on a 2803 or 2804, A22-6866-4) and tape units sharing one
    /// named tape control (the tape package README, "Shared 3803"), through the machine's device list.
    /// </summary>
    [TestFixture]
    public class S370MachineTapeControlTests
    {
        /// <summary>The machines a test made; disposed in TearDown so their files close.</summary>
        private readonly List<System370Machine> _machines = new List<System370Machine>();

        /// <summary>A folder in %TEMP% for this test's files, deleted after it.</summary>
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-tapectl-tests-" + Guid.NewGuid().ToString("N"));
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
                // A tape image still open after a failed test; NUnit reports the failure itself.
            }
        }

        [Test]
        public void The_2401_is_a_dropdown_choice_with_a_label_its_fields_and_help()
        {
            Assert.That(("|" + S370DeviceOptions.Values + "|").Contains("|2401|", StringComparison.Ordinal), Is.True);
            Assert.That(S370DeviceOptions.Labels.Contains("|2401=", StringComparison.Ordinal), Is.True);
            Assert.That(S370DeviceOptions.Parameters.Contains("|2401=" + S370Tape2401DeviceType.Declaration, StringComparison.Ordinal), Is.True);
            string help = S370DeviceOptions.Description;
            Assert.That(help, Does.Contain("2401:180"));
            Assert.That(help, Does.Contain("share one 3803"));
        }

        [Test]
        public void A_2401_Model_3_read_only_answers_the_six_2401_sense_bytes_through_the_machine()
        {
            // A22-6866-4 pages 23-25: byte 1 = TU status A (40) + load point (08) + file protect
            // (02); byte 2 = 03 on an NRZI unit; byte 3 bit 5 (04) only on a PE unit.
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=2401:180:" + NewTape("a.aws") + ":ro:3:-:2803-1" });
            S370TapeDrive drive = (S370TapeDrive)m.InstalledDevices[1].Device;
            Assert.That(drive.Profile.Family, Is.EqualTo(S370TapeFamily.Ibm2401));
            Assert.That(drive.Control.Model, Is.EqualTo(S370TapeControlModel.Ibm2803Model1));

            RunSense(m, 0x180, 6);
            Assert.That(m.MainStorage[0x400], Is.EqualTo((byte)0x00), "byte 0");
            Assert.That(m.MainStorage[0x401], Is.EqualTo((byte)0x4A), "byte 1");
            Assert.That(m.MainStorage[0x402], Is.EqualTo((byte)0x03), "byte 2");
            Assert.That(m.MainStorage[0x403], Is.EqualTo((byte)0x00), "byte 3");
        }

        [Test]
        public void A_2401_left_at_its_defaults_is_a_Model_6_on_a_2803_Model_2_in_phase_encoded_mode()
        {
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=2401:180:" + NewTape("a.aws") });
            S370TapeDrive drive = (S370TapeDrive)m.InstalledDevices[1].Device;
            Assert.That(drive.Profile.Model, Is.EqualTo(6));
            Assert.That(drive.Control.Model, Is.EqualTo(S370TapeControlModel.Ibm2803Model2));
            RunSense(m, 0x180, 6);
            Assert.That(m.MainStorage[0x403], Is.EqualTo((byte)0x04), "byte 3 bit 5: PE mode (A22-6866-4 page 25)");
        }

        [Test]
        public void A_2401_with_no_tape_answers_intervention_required()
        {
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=2401:180" });
            RunSense(m, 0x180, 6);
            Assert.That(m.MainStorage[0x400] & 0x40, Is.EqualTo(0x40));
        }

        [Test]
        public void Bad_2401_values_are_refused_in_plain_words()
        {
            S370DeviceRegistry r = NewMachine().DeviceTypes;
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2401:180:*:rw:7", r))!.Message, Does.Contain("1 to 6"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2401:180:*:rw:2D", r))!.Message, Does.Contain("dual density"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2401:180:*:rw:3:-:2805-1", r))!.Message, Does.Contain("2803-1"));
            Assert.That(Assert.Throws<ArgumentException>(() => S370DeviceEntry.Parse("2401:180:*:rw:3:-:2803-2:9track", r))!.Message, Does.Contain("7track"));
        }

        [Test]
        public void A_2401_Model_4_on_a_2803_Model_1_is_refused()
        {
            // A22-6866-4 page 10: the Model 1 control takes 2401 Models 1-3 only.
            System370Machine m = NewMachine();
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=2401:180:*:rw:4:-:2803-1" }));
        }

        [Test]
        public void A_seven_track_2401_needs_the_seven_track_feature_on_its_control()
        {
            System370Machine m = NewMachine();
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=2401:180:*:rw:2S" }));
            m.ConfigureFromArgs(new[] { "--device1=2401:180:*:rw:2S:-:2803-1:7track+conv" });
            S370TapeDrive drive = (S370TapeDrive)m.InstalledDevices[1].Device;
            Assert.That(drive.Control.SevenTrackFeature, Is.True);
            Assert.That(drive.Control.DataConverterFeature, Is.True);
        }

        [Test]
        public void Units_with_the_same_control_name_share_one_3803_and_the_others_get_their_own()
        {
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[]
            {
                "--device1=3420:480:*:rw:8:A", "--device2=3420:481:*:rw:6:A", "--device3=3420:482", "--device4=3420:483:*:rw:8:-",
            });
            S370TapeDrive a0 = (S370TapeDrive)m.InstalledDevices[1].Device;
            S370TapeDrive a1 = (S370TapeDrive)m.InstalledDevices[2].Device;
            S370TapeDrive own1 = (S370TapeDrive)m.InstalledDevices[3].Device;
            S370TapeDrive own2 = (S370TapeDrive)m.InstalledDevices[4].Device;
            Assert.That(a1.Control, Is.SameAs(a0.Control));
            Assert.That(a0.Control.UnitCount, Is.EqualTo(2));
            Assert.That(own1.Control, Is.Not.SameAs(a0.Control));
            Assert.That(own2.Control, Is.Not.SameAs(own1.Control));
        }

        [Test]
        public void A_device_list_applied_again_gets_new_controls_with_only_its_own_units()
        {
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3420:480:*:rw:8:A", "--device2=3420:481:*:rw:8:A" });
            S370TapeControl first = ((S370TapeDrive)m.InstalledDevices[1].Device).Control;
            m.ConfigureFromArgs(new[] { "--device2=none" });
            S370TapeControl second = ((S370TapeDrive)m.InstalledDevices[1].Device).Control;
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(second.UnitCount, Is.EqualTo(1));
        }

        [Test]
        public void A_ninth_unit_on_one_control_is_refused()
        {
            // GA32-0021-1 page 9: a 3803 addresses at most eight tape units.
            List<string> args = new List<string>();
            for (int i = 0; i < 9; i++) args.Add("--device" + (i + 1) + "=3420:48" + i + ":*:rw:8:A");
            System370Machine m = NewMachine();
            Assert.Throws<InvalidOperationException>(() => m.ConfigureFromArgs(args.ToArray()));
        }

        [Test]
        public void Units_sharing_a_control_must_be_on_one_channel()
        {
            System370Machine m = NewMachine();
            ArgumentException? e = Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=3420:480:*:rw:8:A", "--device2=3420:580:*:rw:8:A" }));
            Assert.That(e!.Message, Does.Contain("same channel"));
        }

        [Test]
        public void A_2401_cannot_join_a_3803_and_a_shared_2803_keeps_its_model()
        {
            System370Machine m = NewMachine();
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=3420:480:*:rw:8:A", "--device2=2401:481:*:rw:3:A" }));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=2401:180:*:rw:3:B:2803-1", "--device2=2401:181:*:rw:3:B:2803-2" }));
            m.ConfigureFromArgs(new[] { "--device1=2401:180:*:rw:3:B:2804-1", "--device2=2401:181:*:rw:2:B:2804-1" });
            Assert.That(((S370TapeDrive)m.InstalledDevices[2].Device).Control, Is.SameAs(((S370TapeDrive)m.InstalledDevices[1].Device).Control));
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>A machine disposed after the test.</summary>
        /// <returns>The machine.</returns>
        private System370Machine NewMachine()
        {
            System370Machine m = new System370Machine();
            _machines.Add(m);
            return m;
        }

        /// <summary>An AWS tape image with one block and a tape mark.</summary>
        /// <param name="name">File name in the test folder.</param>
        /// <returns>The full path.</returns>
        private string NewTape(string name)
        {
            string path = Path.Combine(_folder, name);
            using (AwsTapeImage image = AwsTapeImage.Create(path))
            {
                image.AppendBlock(new byte[] { 0xC1, 0xC2, 0xC3 });
                image.AppendTapeMark();
            }

            return path;
        }

        /// <summary>
        /// SIO with one Sense CCW (data to 0x400, SLI) and wait for the interruption: the I/O new
        /// PSW (disabled wait at 0x123) must be taken with channel end and device end, no unit check.
        /// </summary>
        /// <param name="m">The machine, its device list already set.</param>
        /// <param name="address">Device address.</param>
        /// <param name="count">Sense byte count.</param>
        private static void RunSense(System370Machine m, ushort address, int count)
        {
            byte[] image = new byte[0x500];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 72, 0x00, 0x00, 0x03, 0x00);
            Put(image, 120, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x23);
            Put(image, 0x200, 0x9C, 0x00, (byte)(address >> 8), (byte)address, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0xFE, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            Put(image, 0x300, 0x04, 0x00, 0x04, 0x00, 0x20, 0x00, (byte)(count >> 8), (byte)count);
            ((IProgramLoadable)m).LoadProgram(image, false);
            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(0), "SIO accepted");
            m.Run(100_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "I/O new PSW taken");
            Assert.That((m.MainStorage[58] << 8) | m.MainStorage[59], Is.EqualTo((int)address), "interruption code = I/O address");
            Assert.That(m.MainStorage[68] & 0x0C, Is.EqualTo(0x0C), "channel end + device end");
            Assert.That(m.MainStorage[68] & 0x02, Is.EqualTo(0), "no unit check");
        }

        private static void Put(byte[] image, int at, params byte[] bytes) => bytes.CopyTo(image, at);
    }
}
