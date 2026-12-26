//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System.Collections.Generic;
using System.IO;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// What a port is connected to has to survive closing the window, and closing the program.
    /// </summary>
    /// <remarks>
    /// Written for a reported fault: a serial port was mapped, the window was closed and reopened,
    /// and every card read "Nothing". Two things had to be true and only one was. The settings do
    /// round-trip through the config file, which these tests hold; but only the Save button wrote
    /// them, so a person who pressed Apply, saw it work and closed the window had saved nothing.
    /// Apply and Disconnect now write them down too.
    /// </remarks>
    [TestFixture]
    public sealed class PortBindingPersistenceTests
    {
        /// <summary>
        /// The machine these tests configure: one model, in its own folder.
        /// </summary>
        private static readonly MachineConfigKey Folder =
            new MachineConfigKey("TDV2215", "tdv2215");

        private string _root = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCorePortsTest_" + TestContext.CurrentContext.Test.ID);
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, true);
            }
            catch
            {
                // A file still held open must not fail the test that already passed.
            }
        }

        [Test]
        public void ASerialBinding_ComesBackFromDiskUnchanged()
        {
            PortBinding saved = new PortBinding
            {
                Kind = PortBinding.KindSerial,
                Device = "COM11",
                Baud = 9600,
                DataBits = 7,
                Parity = "Even",
                StopBits = "One",
                Flow = "rtscts",
                AutoAttach = true,
            };

            RetroCoreConfigService saver = new RetroCoreConfigService(_root);
            saver.Machines.SetMachinePorts(Folder,
                new Dictionary<string, PortBinding> { ["serial0"] = saved });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            saver.Machines.SaveSetup(Folder, out _);

            // A second service reads the file rather than the first one's cache, which is what
            // reopening the program does.
            Dictionary<string, PortBinding> read = new RetroCoreConfigService(_root).Machines.GetMachinePorts(Folder);

            Assert.That(read.ContainsKey("serial0"), Is.True, "the port is still there");
            PortBinding back = read["serial0"];
            Assert.That(back.Kind, Is.EqualTo(PortBinding.KindSerial));
            Assert.That(back.Device, Is.EqualTo("COM11"));
            Assert.That(back.Baud, Is.EqualTo(9600));
            Assert.That(back.DataBits, Is.EqualTo(7));
            Assert.That(back.Parity, Is.EqualTo("Even"));
            Assert.That(back.StopBits, Is.EqualTo("One"));
            Assert.That(back.Flow, Is.EqualTo("rtscts"));
            Assert.That(back.AutoAttach, Is.True);
            Assert.That(back.ToSpec(), Is.EqualTo("serial:COM11:9600:7E1:rtscts"), "and still means the same thing");
        }

        [Test]
        public void EveryKind_SurvivesTheRoundTrip()
        {
            Dictionary<string, PortBinding> written = new Dictionary<string, PortBinding>();
            for (int i = 0; i < PortBinding.AllKinds.Length; i++)
            {
                written["port" + i] = new PortBinding
                {
                    Kind = PortBinding.AllKinds[i],
                    Device = "COM7",
                    Host = "localhost",
                    TcpPort = 2323,
                    Raw = true,
                    Path = "tape.bin",
                    AutoAttach = i % 2 == 0,
                };
            }

            RetroCoreConfigService saver = new RetroCoreConfigService(_root);
            saver.Machines.SetMachinePorts(Folder, written);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            saver.Machines.SaveSetup(Folder, out _);
            Dictionary<string, PortBinding> read = new RetroCoreConfigService(_root).Machines.GetMachinePorts(Folder);

            Assert.That(read.Count, Is.EqualTo(written.Count));
            foreach (KeyValuePair<string, PortBinding> entry in written)
            {
                PortBinding back = read[entry.Key];
                Assert.That(back.Kind, Is.EqualTo(entry.Value.Kind), entry.Key);
                Assert.That(back.ToSpec(), Is.EqualTo(entry.Value.ToSpec()), entry.Key + " spec");
                Assert.That(back.AutoAttach, Is.EqualTo(entry.Value.AutoAttach), entry.Key + " auto-attach");
            }
        }

        [Test]
        public void AMachineWithNothingSaved_ReadsBackEmptyRatherThanFailing()
        {
            Dictionary<string, PortBinding> read = new RetroCoreConfigService(_root).Machines.GetMachinePorts(Folder);
            Assert.That(read, Is.Empty);
        }

        [Test]
        public void ClearingThePorts_RemovesThemFromTheFile()
        {
            RetroCoreConfigService service = new RetroCoreConfigService(_root);
            service.Machines.SetMachinePorts(Folder, new Dictionary<string, PortBinding>
            {
                ["serial0"] = new PortBinding { Kind = PortBinding.KindNull },
            });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            service.Machines.SaveSetup(Folder, out _);
            Assert.That(new RetroCoreConfigService(_root).Machines.GetMachinePorts(Folder), Is.Not.Empty);

            service.Machines.SetMachinePorts(Folder, null);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            service.Machines.SaveSetup(Folder, out _);

            Assert.That(new RetroCoreConfigService(_root).Machines.GetMachinePorts(Folder), Is.Empty);
        }

        [Test]
        public void SavingPorts_LeavesTheMachinesOtherSettingsAlone()
        {
            RetroCoreConfigService service = new RetroCoreConfigService(_root);
            service.Machines.SetMachineOptions(Folder, new Dictionary<string, string> { ["display"] = "green" });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            service.Machines.SaveSetup(Folder, out _);

            service.Machines.SetMachinePorts(Folder, new Dictionary<string, PortBinding>
            {
                ["serial0"] = new PortBinding { Kind = PortBinding.KindSerial, Device = "COM11", Baud = 9600 },
            });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            service.Machines.SaveSetup(Folder, out _);

            RetroCoreConfigService reopened = new RetroCoreConfigService(_root);
            Assert.That(reopened.Machines.GetMachineOptions(Folder)["display"], Is.EqualTo("green"), "the options are still there");
            Assert.That(reopened.Machines.GetMachinePorts(Folder)["serial0"].Device, Is.EqualTo("COM11"));
        }
    }
}
