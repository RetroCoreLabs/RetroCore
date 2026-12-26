//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Hosting.Machines.Session;
using RetroCore.Hosting.Machines.Tests.Samples;
using RetroCore.Abstractions.Paths;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// Pins where a machine's startup script lives (its home folder under the Machines root), that it
    /// resolves only when the file exists, and that a new script's template carries no machine path.
    /// </summary>
    [TestFixture]
    public sealed class MachineStartupScriptTests
    {
        private string _root = string.Empty;
        // The folders in use before this test gave its own (RetroCorePaths.UseFoldersUntilDisposed).
        private RetroCorePaths.FoldersScope? _savedRoot;

        [SetUp]
        public void PointTheRootAtATempFolder()
        {
            _root = Path.Combine(Path.GetTempPath(), "retrocore-startup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_root, _root);
        }

        [TearDown]
        public void RestoreTheRoot()
        {
            _savedRoot?.Dispose();
            _savedRoot = null;
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }

        [Test]
        public void PathFor_IsOneScriptPerMachineId_InTheMachinesHomeFolder()
        {
            // One script PER MACHINE, named after the machine id, never one shared file per folder:
            // the Macintosh folder serves five models and a shared script put a System 7 floppy into
            // a 512K at every start.
            string path = MachineStartupScript.PathFor(typeof(FakeZ80Machine));

            Assert.That(path, Is.EqualTo(Path.Combine(_root, "Machines", "FakeZ80", "startup-fakez80.cli")));
            Assert.That(MachineStartupScript.FileNameFor("mac512"), Is.EqualTo("startup-mac512.cli"));
            Assert.That(MachineStartupScript.PathFor("FakeZ80", "fakez80"), Is.EqualTo(path), "the folder-name form agrees");
            Assert.That(() => MachineStartupScript.FileNameFor(""), Throws.ArgumentException, "no id, no shared script");
        }

        [Test]
        public void Resolve_IsNullUntilTheFileExists()
        {
            Assert.That(MachineStartupScript.Resolve(typeof(FakeZ80Machine)), Is.Null);

            string path = MachineStartupScript.PathFor(typeof(FakeZ80Machine));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "echo hello");

            Assert.That(MachineStartupScript.Resolve(typeof(FakeZ80Machine)), Is.EqualTo(path));
        }

        [Test]
        public void Template_NamesTheMachine_AndIsAllComments()
        {
            string template = MachineStartupScript.Template("Fake Z80 Machine");
            string[] lines = template.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

            Assert.That(lines[0], Is.EqualTo("# Startup script for Fake Z80 Machine"));
            Assert.That(template, Does.Contain("THIS machine"), "the template says the file belongs to one machine");
            for (int i = 0; i < lines.Length; i++)
            {
                Assert.That(lines[i], Does.StartWith("#"), "a fresh script runs nothing until the user uncomments a line");
            }
            Assert.That(template, Does.Contain("machine.mount"));
            Assert.That(template, Does.Contain("console.attach"));
            Assert.That(template, Does.Contain("disk.put"), "the template shows how to copy a file onto a disk image");
            Assert.That(template, Does.Not.Contain(":\\"), "no machine path in the template");
        }
    }
}
