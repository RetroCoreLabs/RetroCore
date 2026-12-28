//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The memory dump words of the old ND-100 debugger: the word dump, <c>M!</c>, <c>MP</c>
    /// and <c>Opcodes</c>. The ND-100 reads and shows numbers in octal: 1000 is 512, and word
    /// 1000 is the bytes 0x400 and 0x401 on the memory bus.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100MemoryDumpCommandTests
    {
        private const string ZeroWords = "000000 000000 000000 000000 000000 000000 000000 000000   -  ................";

        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);

            // "AB" in word 1000, all ones in 1001, "BC" in 1010.
            _run.RunText("deposit 1000 040502");
            _run.RunText("deposit 177777");
            _run.RunText("deposit 1010 041103");
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();
        }

        // ── the word dump ────────────────────────────────────────

        [Test]
        public void Mem_ShowsEightWordsALine_WithTheWordAddress_AndTheCharactersHighByteFirst()
        {
            _run.RunText("nd100 mem 1000 12");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "[00001000] 040502 177777 000000 000000 000000 000000 000000 000000   -  AB..............",
                "[00001010] 041103 000000                                     -  BC..",
                string.Empty,
            }));
        }

        [Test]
        public void Mem_WithNoAddress_GoesOnAfterTheLastWordDump()
        {
            _run.RunText("nd100 mem 770 10");
            _run.Clear();

            _run.RunText("nd100 mem");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines.Count, Is.EqualTo(33));
            Assert.That(_run.Lines[0], Is.EqualTo("[00001000] 040502 177777 000000 000000 000000 000000 000000 000000   -  AB.............."));
            Assert.That(_run.Lines[1], Is.EqualTo("[00001010] 041103 000000 000000 000000 000000 000000 000000 000000   -  BC.............."));
            Assert.That(_run.Lines[31], Is.EqualTo("[00001370] " + ZeroWords));
            Assert.That(_run.Lines[32], Is.Empty);
        }

        [Test]
        public void Mem_TheFirstDumpWithNoAddress_StartsAtTheProgramCounter()
        {
            _machine.cpu.CpuRegisters.PC = 512;

            _run.RunText("nd100 mem");

            Assert.That(_run.Lines[0], Is.EqualTo("[00001000] 040502 177777 000000 000000 000000 000000 000000 000000   -  AB.............."));
        }

        [Test]
        public void Mem_AnAddressOrCountThatIsNoNumber_IsAnError_AndDumpsNothing()
        {
            _run.RunText("nd100 mem x");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'x' is not a valid value for the address" }));

            _run.Clear();
            _run.RunText("nd100 mem 1000 y");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'y' is not a valid value for the count" }));
            Assert.That(_run.Lines, Is.Empty);
        }

        // ── M! and MP ────────────────────────────────────────────

        [Test]
        public void PhysicalDump_ShowsSixteenBytesALine_InHex()
        {
            _run.RunText("m! 0x400 22");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Physical memory dump at 0x00000400, 18 bytes:",
                "[0x00000400] 41 42 FF FF 00 00 00 00 00 00 00 00 00 00 00 00   -  AB..............",
                "[0x00000410] 42 43                                       -  BC",
                string.Empty,
            }));
        }

        [Test]
        public void PhysicalDump_WithNoAddress_GoesOnAfterTheLastByteDump_With128Bytes()
        {
            _run.RunText("m! 0x400 20");
            _run.Clear();

            _run.RunText("m!");

            Assert.That(_run.Lines.Count, Is.EqualTo(10));
            Assert.That(_run.Lines[0], Is.EqualTo("Physical memory dump at 0x00000410, 128 bytes:"));
            Assert.That(_run.Lines[1], Is.EqualTo("[0x00000410] 42 43 00 00 00 00 00 00 00 00 00 00 00 00 00 00   -  BC.............."));
            Assert.That(_run.Lines[8], Is.EqualTo("[0x00000480] 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00   -  ................"));
        }

        [Test]
        public void PhysicalDump_TheFirstDumpWithNoAddress_StartsAtTheBytesOfTheWordTheProgramCounterPointsAt()
        {
            _machine.cpu.CpuRegisters.PC = 512;

            _run.RunText("m!");

            Assert.That(_run.Lines[0], Is.EqualTo("Physical memory dump at 0x00000400, 128 bytes:"));
            Assert.That(_run.Lines[1], Does.StartWith("[0x00000400] 41 42 FF FF 00"));
        }

        [Test]
        public void ProgramDump_ShowsTheSameBytes_UnderItsOwnFirstLine()
        {
            _run.RunText("mp 0x400 3");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Program memory dump (via PC capability) at 0x00000400, 3 bytes:",
                "[0x00000400] 41 42 FF                                    -  AB.",
                string.Empty,
            }));
        }

        [Test]
        public void TheWordDumpAndTheByteDumps_KeepTheirOwnPlaces()
        {
            _run.RunText("nd100 mem 1000 10");
            _run.RunText("m! 0x400 2");
            _run.Clear();

            _run.RunText("nd100 mem");
            Assert.That(_run.Lines[0], Does.StartWith("[00001010] 041103"));

            _run.Clear();
            _run.RunText("mp");
            Assert.That(_run.Lines[0], Is.EqualTo("Program memory dump (via PC capability) at 0x00000402, 128 bytes:"));
        }

        [Test]
        public void PhysicalDump_AnAddressOrLengthThatIsNoNumber_IsAnError()
        {
            _run.RunText("m! here");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'here' is not a valid value for the address" }));

            _run.Clear();
            _run.RunText("mp 0 y");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'y' is not a valid value for the length" }));
            Assert.That(_run.Lines, Is.Empty);
        }

        // ── Opcodes ──────────────────────────────────────────────

        [Test]
        public void Opcodes_ListsEveryInstructionTheCpuKnows()
        {
            _run.RunText("cpu.opcodes");

            Assert.That(_run.Errors, Is.Empty);
            System.Collections.Generic.List<string> known = ((RetroCore.CPU.ND100.CpuND100)_machine.cpu).DumpOpCodes();
            Assert.That(known.Count, Is.GreaterThan(100));
            Assert.That(_run.Lines, Is.EqualTo(known));
            Assert.That(_run.Lines[0], Is.EqualTo("OpCode: STZ   Mask: 0xF800   Signature: 0x0000 Cycles:1"));
        }
    }
}
