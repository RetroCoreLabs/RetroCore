//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The old ND-100 debugger's <c>LOAD</c>. The ND-100 reads and shows numbers in octal: 1000 is 512. Word N of memory
    /// is the two bytes 2N and 2N+1 on the memory bus.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100MemoryCommandTests
    {
        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;
        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
            _folder = Path.Combine(Path.GetTempPath(), "nd100-memory-commands-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private ushort Word(uint wordAddress) => _machine.mem.Bus.ReadMemory16(wordAddress * 2);

        private string FileWith(string name, params byte[] bytes)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        // ── LOAD ─────────────────────────────────────────────────

        [Test]
        public void Load_PutsTheWholeFileAtByteAddress400Hex()
        {
            string file = FileWith("five.bin", 0x11, 0x22, 0x33, 0x44, 0x55);

            _run.RunText("LOAD \"" + file + "\"");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Reading file " + file + " into memory address 0x0400, maxlen = 0, offset=0",
                "Read 5 bytes",
            }));
            Assert.That(Word(0x200), Is.EqualTo(0x1122));
            Assert.That(Word(0x201), Is.EqualTo(0x3344));
            Assert.That(Word(0x202), Is.EqualTo(0x5500));
            Assert.That(Word(0x1FF), Is.EqualTo(0));
        }

        [Test]
        public void Load_WithAddressLengthAndOffset_PutsThatPartOfTheFileThere()
        {
            string file = FileWith("eight.bin", 1, 2, 3, 4, 5, 6, 7, 8);

            _run.RunText("load \"" + file + "\" 0x1000 4 2");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Reading file " + file + " into memory address 0x1000, maxlen = 4, offset=2",
                "Read 4 bytes",
            }));
            Assert.That(Word(0x800), Is.EqualTo(0x0304));
            Assert.That(Word(0x801), Is.EqualTo(0x0506));
            Assert.That(Word(0x802), Is.EqualTo(0));
            Assert.That(Word(0x200), Is.EqualTo(0));
        }

        [Test]
        public void Load_WithAnOffsetAndNoLength_TakesTheRestOfTheFile()
        {
            string file = FileWith("eight.bin", 1, 2, 3, 4, 5, 6, 7, 8);

            _run.RunText("load \"" + file + "\" 0x1000 0 6");

            Assert.That(_run.Lines[1], Is.EqualTo("Read 2 bytes"));
            Assert.That(Word(0x800), Is.EqualTo(0x0708));
            Assert.That(Word(0x801), Is.EqualTo(0));
        }

        [Test]
        public void Load_ALengthLongerThanTheFile_StopsAtTheEndOfTheFile()
        {
            string file = FileWith("two.bin", 0xAA, 0xBB);

            _run.RunText("load \"" + file + "\" 0x1000 0x100");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines[1], Is.EqualTo("Read 2 bytes"));
            Assert.That(Word(0x800), Is.EqualTo(0xAABB));
            Assert.That(Word(0x801), Is.EqualTo(0));
        }

        [Test]
        public void Load_AnOffsetPastTheEnd_IsAnError()
        {
            string file = FileWith("two.bin", 0xAA, 0xBB);

            _run.RunText("load \"" + file + "\" 0x1000 0 7");

            Assert.That(_run.Errors, Is.EqualTo(new[] { "Failed to load file!!" }));
            Assert.That(Word(0x800), Is.EqualTo(0));
        }

        [Test]
        public void Load_AFileThatIsNotThere_ASourceFile_OrANumberThatIsNone_IsAnError_AndLoadsNothing()
        {
            string missing = Path.Combine(_folder, "nofile.bin");
            _run.RunText("load \"" + missing + "\"");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "File " + missing + " doesnt exist!" }));

            string source = FileWith("prog.asm", 0x41, 0x42);
            _run.Clear();
            _run.RunText("load \"" + source + "\"");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "LOAD: " + source + " is a source file; LOAD does not assemble it" }));

            string file = FileWith("two.bin", 0xAA, 0xBB);
            _run.Clear();
            _run.RunText("load \"" + file + "\" here");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Parameter 'here' is not a number" }));

            _run.Clear();
            _run.RunText("load \"" + file + "\" 0x1000 many");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Parameter 'many' is not a number" }));

            _run.Clear();
            _run.RunText("load \"" + file + "\" 0x1000 2 far");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Parameter 'far' is not a number" }));

            Assert.That(_run.Lines, Is.Empty);
            Assert.That(Word(0x200), Is.EqualTo(0));
            Assert.That(Word(0x800), Is.EqualTo(0));
        }
    }
}
