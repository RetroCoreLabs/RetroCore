//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The memory words of the old ND-100 debugger: <c>Deposit</c>, <c>DepositOut</c> and
    /// <c>LOAD</c>. The ND-100 reads and shows numbers in octal: 1000 is 512. Word N of memory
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

        // ── Deposit ──────────────────────────────────────────────

        [Test]
        public void Deposit_WritesTheWordAtTheAddress_AndSaysNothing()
        {
            _run.RunText("Deposit 1000 123456");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.Empty);
            Assert.That(Word(512), Is.EqualTo(0xA72E));
            Assert.That(Word(511), Is.EqualTo(0));
            Assert.That(Word(513), Is.EqualTo(0));
        }

        [Test]
        public void Deposit_WithOneNumber_GoesOnAtTheNextAddress()
        {
            _run.RunText("deposit 1000 1");
            _run.RunText("deposit 2");
            _run.RunText("deposit 3");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(Word(512), Is.EqualTo(1));
            Assert.That(Word(513), Is.EqualTo(2));
            Assert.That(Word(514), Is.EqualTo(3));
            Assert.That(Word(515), Is.EqualTo(0));
        }

        [Test]
        public void Deposit_EachMachineKeepsItsOwnPlace()
        {
            ND100Machine other = new ND100Machine(MachineEnvironment.Test);
            SetUpScriptRunner otherRun = new SetUpScriptRunner(other);

            _run.RunText("deposit 1000 1");
            otherRun.RunText("deposit 2000 5");
            _run.RunText("deposit 2");
            otherRun.RunText("deposit 6");

            Assert.That(Word(513), Is.EqualTo(2));
            Assert.That(Word(1025), Is.EqualTo(0));
            Assert.That(other.mem.Bus.ReadMemory16(1025 * 2), Is.EqualTo(6));
            Assert.That(other.mem.Bus.ReadMemory16(513 * 2), Is.EqualTo(0));
        }

        [Test]
        public void Deposit_WithNoNumber_OrSomethingThatIsNoNumber_IsAnError_AndWritesNothing()
        {
            _run.RunText("deposit 1000 1");
            _run.Clear();

            _run.RunText("deposit");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Usage: Deposit <address> <value>, or Deposit <value> for the address after the last one" }));

            _run.Clear();
            _run.RunText("deposit x 7");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'x' is not a number" }));

            _run.Clear();
            _run.RunText("deposit 1000 y");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'y' is not a number" }));

            _run.Clear();
            _run.RunText("deposit z");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'z' is not a number" }));

            Assert.That(Word(512), Is.EqualTo(1));
            Assert.That(Word(513), Is.EqualTo(0));

            // The place did not move: the next value still goes to the address after 1000.
            _run.Clear();
            _run.RunText("deposit 2");
            Assert.That(Word(513), Is.EqualTo(2));
        }

        // ── DepositOut ───────────────────────────────────────────

        [Test]
        public void DepositOut_PrintsOneDepositLineForEachWord_FirstToLast()
        {
            _run.RunText("deposit 1000 123456");
            _run.RunText("deposit 177777");
            _run.RunText("deposit 7");
            _run.Clear();

            _run.RunText("DepositOut 777 1003");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "DEPOSIT 00000000777 000000",
                "DEPOSIT 00000001000 123456",
                "DEPOSIT 00000001001 177777",
                "DEPOSIT 00000001002 000007",
                "DEPOSIT 00000001003 000000",
            }));
        }

        [Test]
        public void DepositOut_ItsLinesRunOnAnotherMachine_GiveTheSameMemory()
        {
            _run.RunText("deposit 1000 123456");
            _run.RunText("deposit 177777");
            _run.RunText("deposit 7");
            _run.Clear();
            _run.RunText("depositout 1000 1002");

            ND100Machine other = new ND100Machine(MachineEnvironment.Test);
            SetUpScriptRunner otherRun = new SetUpScriptRunner(other);
            for (int i = 0; i < _run.Lines.Count; i++)
                otherRun.RunText(_run.Lines[i]);

            Assert.That(otherRun.Errors, Is.Empty);
            Assert.That(other.mem.Bus.ReadMemory16(512 * 2), Is.EqualTo(0xA72E));
            Assert.That(other.mem.Bus.ReadMemory16(513 * 2), Is.EqualTo(0xFFFF));
            Assert.That(other.mem.Bus.ReadMemory16(514 * 2), Is.EqualTo(7));
        }

        [Test]
        public void DepositOut_WithoutBothAddresses_OrWithOneThatIsNoNumber_IsAnError()
        {
            _run.RunText("depositout 5");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Failed! Needs START and END address" }));

            _run.Clear();
            _run.RunText("depositout a 5");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'a' is not a valid value for START" }));

            _run.Clear();
            _run.RunText("depositout 5 b");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'b' is not a valid value for END" }));
            Assert.That(_run.Lines, Is.Empty);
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
