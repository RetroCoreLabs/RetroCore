//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Common.SoftFloat.Tests
{
    /// <summary>
    /// How the TestFloat vector tests get their files, with a small stand-in for the real script: nothing
    /// is downloaded here.
    /// </summary>
    [TestFixture]
    public class TestFloatVectorFilesTests
    {
        private static readonly string[] Wanted = { "a.tv.gz", "b.tv.gz" };

        private string _root = string.Empty;
        private string _machine = string.Empty;
        private string _scripts = string.Empty;
        private readonly List<string> _said = new List<string>();

        [SetUp]
        public void MakeFolders()
        {
            // A space in the path, as in a Windows user folder.
            _root = Path.Combine(Path.GetTempPath(), "retrocore testfloat " + Guid.NewGuid().ToString("N"));
            _machine = Path.Combine(_root, "Machines", "RiscV");
            _scripts = Path.Combine(_root, "scripts");
            Directory.CreateDirectory(_machine);
            Directory.CreateDirectory(_scripts);
            _said.Clear();
        }

        [TearDown]
        public void RemoveFolders()
        {
            Directory.Delete(_root, true);
        }

        [Test]
        public void Command_OnWindows_RunsThePs1_IntoTheMachineFolder()
        {
            ProcessStartInfo command = TestFloatVectorFiles.Command(true, _scripts, _machine);
            Assert.That(command.FileName, Is.EqualTo("powershell"));
            Assert.That(command.ArgumentList, Is.EqualTo(new[]
            {
                "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(_scripts, "build-guests.ps1"),
                "-Out", _machine, "-Only", "testfloat",
            }));
        }

        [Test]
        public void Command_OnTheOthers_RunsTheSh_IntoTheMachineFolder()
        {
            ProcessStartInfo command = TestFloatVectorFiles.Command(false, _scripts, _machine);
            Assert.That(command.FileName, Is.EqualTo("bash"));
            Assert.That(command.ArgumentList, Is.EqualTo(new[]
            {
                Path.Combine(_scripts, "build-guests.sh"), "--out", _machine, "--only", "testfloat",
            }));
        }

        [Test]
        public void ScriptFolder_HoldsBothScripts()
        {
            Assert.That(File.Exists(Path.Combine(TestFloatVectorFiles.ScriptFolder(), "build-guests.sh")), Is.True);
            Assert.That(File.Exists(Path.Combine(TestFloatVectorFiles.ScriptFolder(), "build-guests.ps1")), Is.True);
        }

        [Test]
        public void FirstMissing_NamesTheFile_AlsoOneThatCountsDoesNotList()
        {
            string folder = Path.Combine(_machine, "softfloat");
            Assert.That(TestFloatVectorFiles.FirstMissing(folder, Wanted), Is.EqualTo("COUNTS.txt"));

            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "a.tv.gz"), "x");
            File.WriteAllText(Path.Combine(folder, "b.tv.gz"), "cut off");
            File.WriteAllText(Path.Combine(folder, "COUNTS.txt"), "a.tv.gz 1 command\n");
            Assert.That(TestFloatVectorFiles.FirstMissing(folder, Wanted), Is.EqualTo("b.tv.gz"), "written but never listed");

            File.AppendAllText(Path.Combine(folder, "COUNTS.txt"), "b.tv.gz 1 command\n");
            Assert.That(TestFloatVectorFiles.FirstMissing(folder, Wanted), Is.Null);

            File.Delete(Path.Combine(folder, "a.tv.gz"));
            Assert.That(TestFloatVectorFiles.FirstMissing(folder, Wanted), Is.EqualTo("a.tv.gz"), "listed but gone");
        }

        [Test]
        public void MakeWhenMissing_RunsTheScript_Once_AndTellsSizeAndCommand()
        {
            // The stand-in takes the arguments the real script takes and writes the two files and the list.
            StandIn(
                "echo run >> \"$(dirname \"$0\")/runs.txt\"\n"
                + "[ \"$1 $3 $4\" = \"--out --only testfloat\" ] || exit 9\n"
                + "mkdir -p \"$2/softfloat\"; cd \"$2/softfloat\"\n"
                + "for f in a b; do echo x > $f.tv.gz; echo \"$f.tv.gz 1 command\" >> COUNTS.txt; done\n"
                + "echo made them\n",
                "param([string]$Out, [string]$Only)\n"
                + "Add-Content (Join-Path $PSScriptRoot 'runs.txt') 'run'\n"
                + "if ($Only -ne 'testfloat') { exit 9 }\n"
                + "$d = Join-Path $Out 'softfloat'; New-Item -ItemType Directory -Force $d | Out-Null\n"
                + "foreach ($f in 'a','b') { Set-Content (Join-Path $d \"$f.tv.gz\") 'x'; Add-Content (Join-Path $d 'COUNTS.txt') \"$f.tv.gz 1 command\" }\n"
                + "Write-Output 'made them'\n");

            TestFloatVectorFiles.MakeWhenMissing(_machine, Wanted, _scripts, Say);
            Assert.That(File.Exists(Path.Combine(_machine, "softfloat", "b.tv.gz")), Is.True);
            string said = string.Join("\n", _said);
            Assert.That(said, Does.Contain("about 1.2 GB"));
            Assert.That(said, Does.Contain("takes long"));
            Assert.That(said, Does.Contain(Path.Combine(_machine, "softfloat")), "where the files go");
            Assert.That(said, Does.Contain("build-guests."), "the command");
            Assert.That(said, Does.Contain("made them"), "the script's own output");

            _said.Clear();
            TestFloatVectorFiles.MakeWhenMissing(_machine, Wanted, _scripts, Say);
            Assert.That(_said, Is.Empty);
            Assert.That(File.ReadAllLines(Path.Combine(_scripts, "runs.txt")).Length, Is.EqualTo(1), "files that are there are not made again");
        }

        [Test]
        public void MakeWhenMissing_ScriptFails_SaysWhy()
        {
            StandIn("echo no network >&2\nexit 3\n", "[Console]::Error.WriteLine('no network')\nexit 3\n");
            InvalidOperationException? error = Assert.Throws<InvalidOperationException>(
                () => TestFloatVectorFiles.MakeWhenMissing(_machine, Wanted, _scripts, Say));
            Assert.That(error!.Message, Does.Contain("exit code 3").And.Contain("no network").And.Contain("build-guests."));
        }

        [Test]
        public void MakeWhenMissing_ScriptLeavesAFileOut_IsAnError()
        {
            StandIn("exit 0\n", "exit 0\n");
            InvalidOperationException? error = Assert.Throws<InvalidOperationException>(
                () => TestFloatVectorFiles.MakeWhenMissing(_machine, Wanted, _scripts, Say));
            Assert.That(error!.Message, Does.Contain("still missing"));
        }

        private void Say(string text) => _said.Add(text);

        private void StandIn(string shell, string powershell)
        {
            File.WriteAllText(Path.Combine(_scripts, "build-guests.sh"), shell);
            File.WriteAllText(Path.Combine(_scripts, "build-guests.ps1"), powershell);
        }
    }
}
