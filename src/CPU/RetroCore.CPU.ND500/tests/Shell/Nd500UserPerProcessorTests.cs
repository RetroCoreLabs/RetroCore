//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
#nullable enable
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Machines.ND500.Shell;

namespace RetroCore.CPU.ND500.Tests.Shell
{
    /// <summary>A login on one ND-500 is that processor's own; another one keeps its user.</summary>
    [TestFixture]
    [Category("ND500")]
    public sealed class Nd500UserPerProcessorTests
    {
        private string _root = string.Empty;
        private CpuND500 _first = null!;
        private CpuND500 _second = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "nd500user-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _first = Processor();
            _second = Processor();
        }

        [TearDown]
        public void TearDown()
        {
            _first.SintranEmulation!.OpenFileTable.CloseAllForExit();   // each has its scratch file open
            _second.SintranEmulation!.OpenFileTable.CloseAllForExit();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private CpuND500 Processor()
        {
            CpuND500 cpu = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            cpu.SintranEmulation!.FileBaseDirectory = _root;
            return cpu;
        }

        [Test]
        public void Login_OnOneProcessor_LeavesTheOtherAlone()
        {
            Nd500MachineShell firstShell = new Nd500MachineShell(new ConsoleShellTerminal(), _root, _first);
            Nd500MachineShell secondShell = new Nd500MachineShell(new ConsoleShellTerminal(), _root, _second);

            firstShell.Dispatch("LOGIN RONNY");
            secondShell.Dispatch("LOGIN GUEST");

            Assert.That(_first.SintranEmulation!.CurrentUser, Is.EqualTo("RONNY"));
            Assert.That(_second.SintranEmulation!.CurrentUser, Is.EqualTo("GUEST"));

            firstShell.Dispatch("LOGOUT");

            Assert.That(_first.SintranEmulation.CurrentUser, Is.EqualTo("SYSTEM"));
            Assert.That(_second.SintranEmulation.CurrentUser, Is.EqualTo("GUEST"));
        }

        [Test]
        public void FilesOfAProgram_AreTheUsersOfItsOwnProcessor()
        {
            _first.SintranEmulation!.CurrentUser = "RONNY";
            _second.SintranEmulation!.CurrentUser = "OTHER";
            Directory.CreateDirectory(Path.Combine(_root, "RONNY"));
            Directory.CreateDirectory(Path.Combine(_root, "OTHER"));

            int file = _first.SintranEmulation.OpenFileTable.Open("\"MINE\"", "DATA", FileAccessMode.RandomReadWrite);
            _first.SintranEmulation.OpenFileTable.CloseAllForExit();

            Assert.That(file, Is.GreaterThan(0));
            Assert.That(File.Exists(Path.Combine(_root, "RONNY", "MINE.DATA")), Is.True);
            Assert.That(Directory.GetFiles(Path.Combine(_root, "OTHER")), Is.Empty);
        }
    }
}
