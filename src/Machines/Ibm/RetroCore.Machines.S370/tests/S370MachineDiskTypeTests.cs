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
using RetroCore.Devices.S370.Dasd;
using RetroIO.Storage.Ckd;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The disk types of the device list besides 3330/3350/3380/3390: 3330-11, 3340-35, 3340-70,
    /// 3375, 2314, 2311 and 3350-3830 (a 3350 on a 3830 Model 2). Each is accepted as an entry,
    /// mounts an image of its own type, and answers Sense ID through the machine as its disk
    /// package profile gives it (the profile's sources are in the disk package README).
    /// </summary>
    [TestFixture]
    public class S370MachineDiskTypeTests
    {
        /// <summary>The machines a test made; disposed in TearDown so their image files close.</summary>
        private readonly List<System370Machine> _machines = new List<System370Machine>();

        /// <summary>A folder in %TEMP% for this test's images, deleted after it.</summary>
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-disktype-tests-" + Guid.NewGuid().ToString("N"));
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

        /// <summary>Every new type is a choice of the device list dropdown, with a label and the disk fields.</summary>
        /// <param name="name">The type name.</param>
        [TestCase("3330-11")]
        [TestCase("3340-35")]
        [TestCase("3340-70")]
        [TestCase("3375")]
        [TestCase("2314")]
        [TestCase("2311")]
        [TestCase("3350-3830")]
        public void The_type_is_a_dropdown_choice_with_a_label_and_the_disk_fields(string name)
        {
            Assert.That(("|" + S370DeviceOptions.Values + "|").Contains("|" + name + "|", StringComparison.Ordinal), Is.True, "in the choices");
            Assert.That(("|" + S370DeviceOptions.Labels).Contains("|" + name + "=", StringComparison.Ordinal), Is.True, "has a label");
            Assert.That(("|" + S370DeviceOptions.Parameters).Contains("|" + name + "=" + S370DasdDeviceType.Declaration, StringComparison.Ordinal), Is.True, "has the disk fields");
            string help = S370DeviceOptions.Description;
            Assert.That(help, Does.Contain(name), "named in the help text");
        }

        /// <summary>The entry is read, mounts an image made for that drive and answers Sense ID (GA26-1661-9 page 4-59; GA26-1617-5 page 47).</summary>
        /// <param name="name">The type name.</param>
        /// <param name="imageModel">The CKD device table row the image is made as.</param>
        /// <param name="b1">Sense ID byte 1 (control unit type, high).</param>
        /// <param name="b2">Sense ID byte 2 (control unit type, low).</param>
        /// <param name="b3">Sense ID byte 3 (control unit model).</param>
        /// <param name="b4">Sense ID byte 4 (device type, high).</param>
        /// <param name="b5">Sense ID byte 5 (device type, low).</param>
        /// <param name="b6">Sense ID byte 6 (device model).</param>
        [TestCase("3330-11", "3330-11", 0x38, 0x80, 0x01, 0x33, 0x30, 0x11)]
        [TestCase("3340-35", "3340-35", 0x38, 0x80, 0x01, 0x33, 0x40, 0x01)]
        [TestCase("3340-70", "3340-70", 0x38, 0x80, 0x01, 0x33, 0x40, 0x02)]
        [TestCase("3375", "3375", 0x38, 0x80, 0x01, 0x33, 0x75, 0x00)]
        [TestCase("3350-3830", "3350", 0x38, 0x30, 0x02, 0x33, 0x50, 0x00)]
        public void The_drive_answers_Sense_ID_through_the_machine(string name, string imageModel, int b1, int b2, int b3, int b4, int b5, int b6)
        {
            System370Machine m = SenseIdMachine(name, imageModel);

            m.Run(1);
            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(0), "SIO accepted");

            m.Run(100_000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "I/O new PSW taken");
            Assert.That(Read16(m, 58), Is.EqualTo((ushort)0x0190), "interruption code = I/O address");
            Assert.That(m.MainStorage[68], Is.EqualTo((byte)0x0C), "channel end + device end");
            byte[] expected = { 0xFF, (byte)b1, (byte)b2, (byte)b3, (byte)b4, (byte)b5, (byte)b6 };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(m.MainStorage[0x400 + i], Is.EqualTo(expected[i]), "Sense ID byte " + i);
            }
        }

        /// <summary>
        /// The 2314 and the 2311 on a 2841 have no Sense ID in their command tables (the disk
        /// package profiles carry none): the drive answers unit check in initial status, so SIO
        /// stores the CSW with condition code 1.
        /// </summary>
        /// <param name="name">The type name.</param>
        [TestCase("2314")]
        [TestCase("2311")]
        public void The_drive_without_Sense_ID_rejects_it_through_the_machine(string name)
        {
            System370Machine m = SenseIdMachine(name, name);

            m.Run(1);
            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(1), "SIO: CSW stored");
            Assert.That(m.MainStorage[68], Is.EqualTo((byte)0x02), "CSW unit status: unit check in initial status");
            Assert.That(m.InstalledDevices[1].Device, Is.InstanceOf<S370Dasd>());
        }

        /// <summary>An image made for another drive is refused when the list is applied.</summary>
        [Test]
        public void A_3330_image_on_a_3375_entry_is_refused()
        {
            string path = NewImage("3330", "a.330");
            System370Machine m = NewMachine();
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--device1=3375:190:" + path }));
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// A machine with the disk at 190 and a program: 0x200 TIO X'190' (takes any status the
        /// mount left), SIO X'190' on the CAW at 72 -> CCW 0x300 Sense ID into 0x400 (SLI, count
        /// 7), LPSW 0x220 = enabled wait with channel 1 enabled; I/O new PSW = disabled wait at
        /// 0x123. The disk is mounted after the storage image is loaded (loading resets).
        /// </summary>
        /// <param name="name">The type name.</param>
        /// <param name="imageModel">The CKD device table row the image is made as.</param>
        /// <returns>The machine.</returns>
        private System370Machine SenseIdMachine(string name, string imageModel)
        {
            string path = NewImage(imageModel, "disk.img");
            System370Machine m = NewMachine();
            byte[] image = new byte[0x410];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 72, 0x00, 0x00, 0x03, 0x00);
            Put(image, 120, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x23);
            Put(image, 0x200, 0x9D, 0x00, 0x01, 0x90, 0x9C, 0x00, 0x01, 0x90, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0x40, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            Put(image, 0x300, S370DasdCommand.SenseId, 0x00, 0x04, 0x00, 0x20, 0x00, 0x00, 0x07);
            ((IProgramLoadable)m).LoadProgram(image, false);
            m.ConfigureFromArgs(new[] { "--device1=" + name + ":190:" + path });
            Assert.That(m.InstalledDevices[1].Entry.TypeName, Is.EqualTo(name));
            return m;
        }

        /// <summary>A machine disposed after the test.</summary>
        /// <returns>The machine.</returns>
        private System370Machine NewMachine()
        {
            System370Machine m = new System370Machine();
            _machines.Add(m);
            return m;
        }

        /// <summary>A new empty plain CKD image of one cylinder.</summary>
        /// <param name="model">The CKD device table row, such as 3330-11.</param>
        /// <param name="name">The file name in the test folder.</param>
        /// <returns>The full path.</returns>
        private string NewImage(string model, string name)
        {
            string path = Path.Combine(_folder, name);
            using CkdImage image = CkdImage.Create(path, CkdDeviceTable.FindByName(model), CkdImageFormat.Plain, 1, CkdCompression.None, "TEST");
            return path;
        }

        private static void Put(byte[] image, int at, params byte[] bytes) => bytes.CopyTo(image, at);

        private static ushort Read16(System370Machine m, int a) => (ushort)((m.MainStorage[a] << 8) | m.MainStorage[a + 1]);
    }
}
