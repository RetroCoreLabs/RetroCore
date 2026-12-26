//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using RetroCore.Devices.S370.Display3270;
using RetroIO.Storage.Ckd;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The machine's side of the 3270 greeting screen (Ronny, 2026-12-07): the tn3270-greeting and
    /// tn3270-greeting-file settings, the machine facts the greeting shows, and where the greeting
    /// file (TK5's herclogo.txt) is found by default.
    /// </summary>
    [TestFixture]
    public class S370MachineGreetingTests
    {
        private string _folder = string.Empty;
        private readonly List<System370Machine> _machines = new List<System370Machine>();

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-greeting-tests-" + Guid.NewGuid().ToString("N"));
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

        [Test]
        public void Every_3270_gets_the_greeting_on_by_default_with_the_machine_facts()
        {
            System370Machine m = NewMachine("--device1=3270:0C0:0:2:127.0.0.1", "--model=158", "--cpu-id=74565");
            Ibm3270Greeting? greeting = ((Ibm3270Display)m.InstalledDevices[1].Device).Greeting;
            Assert.That(greeting, Is.Not.Null);
            Assert.That(greeting!.Enabled, Is.True);
            Assert.That(greeting.MachineName, Is.EqualTo("IBM System/370 (generic)"));
            Assert.That(greeting.CpuModel, Is.EqualTo(m.S370.Identity.ModelNumber.ToString("X4", CultureInfo.InvariantCulture)));
            Assert.That(greeting.CpuSerial, Is.EqualTo("012345"), "74565 is 12345 hex");
            Assert.That(greeting.Processors, Is.EqualTo(1));
            Assert.That(greeting.File, Is.Empty, "no IPL device, so no greeting file is found");
        }

        [Test]
        public void Auto_finds_herclogo_txt_in_the_folder_above_the_ipl_disk_image_as_in_a_tk5_folder()
        {
            // A TK5 folder: dasd\tk5res.390 and herclogo.txt beside dasd.
            string dasd = Path.Combine(_folder, "tk5", "dasd");
            Directory.CreateDirectory(dasd);
            string image = Path.Combine(dasd, "tk5res.390");
            using (CkdImage.Create(image, CkdDeviceTable.FindByName("3390"), CkdImageFormat.Plain, 1, CkdCompression.None, "TEST"))
            {
            }

            string logo = Path.Combine(_folder, "tk5", Ibm3270GreetingFile.FileName);
            File.WriteAllText(logo, "@ALIGN LEFT\nHELLO\n");

            System370Machine m = NewMachine("--device1=3390:390:" + image, "--device2=3270:0C0:0:2:127.0.0.1", "--ipl-device=390");
            Assert.That(Greeting(m, 2).File, Is.EqualTo(Path.GetFullPath(logo)));

            // Beside the image itself comes first.
            string beside = Path.Combine(dasd, Ibm3270GreetingFile.FileName);
            File.WriteAllText(beside, "@ALIGN LEFT\nNEAR\n");
            m.ConfigureFromArgs(new[] { "--ipl-device=390" });
            Assert.That(Greeting(m, 2).File, Is.EqualTo(Path.GetFullPath(beside)));
        }

        [Test]
        public void The_settings_switch_the_greeting_off_and_name_or_drop_the_file()
        {
            string logo = Path.Combine(_folder, "my-logo.txt");
            System370Machine m = NewMachine("--device1=3270:0C0:0:2:127.0.0.1", "--tn3270-greeting=false", "--tn3270-greeting-file=" + logo);
            Assert.That(Greeting(m, 1).Enabled, Is.False);
            Assert.That(Greeting(m, 1).File, Is.EqualTo(Path.GetFullPath(logo)), "a path is taken as given, even when the file is not there yet");

            m.ConfigureFromArgs(new[] { "--tn3270-greeting=true", "--tn3270-greeting-file=none" });
            Assert.That(Greeting(m, 1).Enabled, Is.True);
            Assert.That(Greeting(m, 1).File, Is.Empty);

            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--tn3270-greeting=maybe" }));
        }

        /// <summary>A machine with the arguments, disposed after the test.</summary>
        private System370Machine NewMachine(params string[] args)
        {
            System370Machine m = new System370Machine();
            _machines.Add(m);
            m.ConfigureFromArgs(args);
            return m;
        }

        /// <summary>The greeting of the 3270 at a position of the installed device list.</summary>
        private static Ibm3270Greeting Greeting(System370Machine m, int index) => ((Ibm3270Display)m.InstalledDevices[index].Device).Greeting!;
    }
}
