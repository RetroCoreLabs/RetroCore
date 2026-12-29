//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Hosting;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Machines.Base;
using RetroCore.Machines.MacIIci;
using RetroCore.Machines.Sun4c;
using RetroCore.Machines.Sun4m;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// A machine that gets its ROM after it is built says so on the screen when the file is not there.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class DeferredRomNoticeTests
    {
        private string _home = string.Empty;
        private IDisposable _folders = null!;

        [SetUp]
        public void EmptyHome()
        {
            _home = Path.Combine(Path.GetTempPath(), "RetroCore.DeferredRomNotice", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_home);
            _folders = RetroCorePaths.UseFoldersUntilDisposed(_home, _home);
        }

        [TearDown]
        public void Restore()
        {
            _folders.Dispose();
            Directory.Delete(_home, recursive: true);
        }

        [TestCase(typeof(MacIIciMachine), "MacIIci.ROM")]
        [TestCase(typeof(Sun4cMachine), "ss2-29.rom")]
        [TestCase(typeof(Sun4cSS1Machine), "ss1v29.rom")]
        [TestCase(typeof(Sun4cSS1PlusMachine), "525-1108-05_1.3_ver_4.bin")]
        [TestCase(typeof(Sun4cIPCMachine), "ipc.bin")]
        [TestCase(typeof(Sun4cIPXMachine), "ipx-29.rom")]
        [TestCase(typeof(Sun4mSs5Machine), "ss5.bin")]
        [TestCase(typeof(Sun4mSS4Machine), "ss4.bin")]
        [TestCase(typeof(Sun4mLxMachine), "lx.bin")]
        public void WithoutItsRom_TheScreenNamesTheFile(Type type, string file)
        {
            MachineBase machine = Attach(type);

            Assert.That(machine.HasMissingRequiredRoms, Is.True);
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            Assert.That(engine.HasNotice, Is.True);
            Assert.That(engine.NoticeText, Does.Contain(file));
        }

        [Test]
        public void WithItsRom_ThereIsNoNotice()
        {
            string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(Sun4cSS1Machine)), "ROMs");
            Directory.CreateDirectory(roms);
            File.WriteAllBytes(Path.Combine(roms, "ss1v29.rom"), new byte[128 * 1024]);

            MachineBase machine = Attach(typeof(Sun4cSS1Machine));

            Assert.That(machine.HasMissingRequiredRoms, Is.False);
            Assert.That(machine.RomReport, Has.Count.EqualTo(3), "the ROM button has the boot PROM and the ROMs of the two screen cards");
        }

        private static MachineBase Attach(Type type)
        {
            MachineBase machine = (MachineBase)Activator.CreateInstance(type)!;
            MachineSession session = new MachineSession(factory: _ => machine);
            session.Attach(new MachineCatalogueEntry { Id = type.Name, DisplayName = type.Name });
            return machine;
        }
    }
}
