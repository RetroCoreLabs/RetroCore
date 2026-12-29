//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Abstractions;
using RetroCore.SystemBus;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// What the code analysis says an ND-100 instruction does (jump, call, skip, return, read,
    /// write), where it can go, and what it sees when the program runs. Numbers are octal.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100CodeAnalysisFlowTests
    {
        private const InstructionFlags Control = InstructionFlags.IsControlInstruction;
        private const InstructionFlags Call = InstructionFlags.IsCallInstruction;
        private const InstructionFlags Return = InstructionFlags.IsReturnInstruction;
        private const InstructionFlags Branch = InstructionFlags.IsConditionalBranch;
        private const InstructionFlags Indirect = InstructionFlags.UsesIndirectAddressing;
        private const InstructionFlags Read = InstructionFlags.ReadsMemory | InstructionFlags.IsDataReference;
        private const InstructionFlags Write = InstructionFlags.WritesMemory | InstructionFlags.IsDataReference;
        private const InstructionFlags Stack = InstructionFlags.IsStackInstruction;

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
        }

        // Each word stands at 2000. The word at 2010 holds 3000, for the indirect forms.
        [TestCase("124003", Control, "2003", TestName = "JMP to a fixed place")]
        [TestCase("124376", Control, "1776", TestName = "JMP backwards")]
        [TestCase("125010", Control | Indirect, "3000", TestName = "JMP through a word in memory")]
        [TestCase("124403", Control | Indirect, "", TestName = "JMP relative to B is known only when it runs")]
        [TestCase("126003", Control | Indirect, "", TestName = "JMP relative to X is known only when it runs")]
        [TestCase("134003", Call, "2003", TestName = "JPL to a fixed place")]
        [TestCase("135010", Call | Indirect, "3000", TestName = "JPL through a word in memory")]
        [TestCase("146142", Return, "", TestName = "EXIT")]
        [TestCase("146152", Control | Indirect, "", TestName = "COPY from another register to P")]
        [TestCase("146145", InstructionFlags.None, "", TestName = "COPY to another register")]
        [TestCase("130003", Branch, "2003", TestName = "JAP")]
        [TestCase("131003", Branch, "2003", TestName = "JAZ")]
        [TestCase("132003", Branch, "2003", TestName = "JPC")]
        [TestCase("133403", Branch, "2003", TestName = "JXN")]
        [TestCase("140065", Branch, "2002", TestName = "SKP")]
        [TestCase("175045", Branch, "2002", TestName = "BSKP")]
        [TestCase("174045", InstructionFlags.None, "", TestName = "BSET is no skip")]
        [TestCase("040003", Read | Write | Branch, "2002", TestName = "MIN")]
        [TestCase("004003", Write, "", TestName = "STA")]
        [TestCase("000003", Write, "", TestName = "STZ")]
        [TestCase("030003", Write, "", TestName = "STF")]
        [TestCase("044003", Read, "", TestName = "LDA")]
        [TestCase("045010", Read | Indirect, "", TestName = "LDA through a word in memory")]
        [TestCase("060003", Read, "", TestName = "ADD")]
        [TestCase("170401", InstructionFlags.None, "", TestName = "SAA")]
        [TestCase("140130", Write | Branch, "2002", TestName = "BFILL")]
        [TestCase("140131", Read | Write | Branch, "2002", TestName = "MOVB")]
        [TestCase("140120", Read | Write | Branch, "2002", TestName = "ADDD")]
        [TestCase("140134", Control | Stack, "2006,2007", TestName = "INIT")]
        [TestCase("140135", Control | Stack, "2002,2003", TestName = "ENTR")]
        [TestCase("140136", Return | Stack, "", TestName = "LEAVE")]
        [TestCase("140137", Return | Stack, "", TestName = "ELEAV")]
        [TestCase("153001", Branch, "2002", TestName = "MON")]
        public void OneInstruction_HasItsMarks_AndItsTargets(string word, InstructionFlags marks, string targets)
        {
            Put(Octal("2000"), word);
            Put(Octal("2010"), "3000");
            ND100InstructionDecoder decoder = new ND100InstructionDecoder(_cpu);
            FetchedInstruction fetched = (FetchedInstruction)decoder.FetchInstruction(Octal("2000"));

            List<uint> found = new List<uint>();
            decoder.AddJumpTargets(fetched, found);
            found.Sort();

            string[] expected = targets.Length == 0 ? Array.Empty<string>() : targets.Split(',');
            string[] actual = new string[found.Count];
            for (int i = 0; i < actual.Length; i++) actual[i] = Convert.ToString(found[i], 8);
            Assert.That(decoder.GetFlags(fetched), Is.EqualTo(marks), fetched.Instruction?.OpCodeName);
            Assert.That(actual, Is.EqualTo(expected), fetched.Instruction?.OpCodeName);
        }

        [Test]
        public void AnAddressMadeFromARegister_IsNotKnown_HoweverTheRegisterStandsNow()
        {
            Put(Octal("2000"), "044403"); // LDA 3,B
            ((Registers)_cpu.CpuRegisters).currentRegisters.B = (ushort)Octal("4000");
            ND100InstructionDecoder decoder = new ND100InstructionDecoder(_cpu);

            Assert.That(decoder.GetEffectiveAddress(decoder.FetchInstruction(Octal("2000"))), Is.Null);
        }

        // 2000 JAZ 3     to 2003 when A is zero
        // 2001 SKP       to 2003 or on
        // 2002 MIN *7    counts the word at 2011
        // 2003 STA *6    into 2011
        // 2004 JMP I *6  through 2012, to 2006
        // 2005 BSKP      nobody comes here
        // 2006 JMP 0,B   to where B points
        // 2007 WAIT, 2010 EXIT, 2011 a counter, 2012 the pointer
        private SetUpScriptRunner LoadTheSecondProgram()
        {
            string[] words = { "131003", "140065", "040007", "004006", "125006", "175045", "124400", "151000", "146142", "0", "002006" };
            for (uint i = 0; i < words.Length; i++) Put(Octal("2000") + i, words[i]);
            RegisterBlock().B = (ushort)Octal("2000");
            RegisterBlock().A = 0;
            return new SetUpScriptRunner(_machine);
        }

        [Test]
        public void ARun_FindsWhereTheIndirectJumpsWent_AndHowOften()
        {
            SetUpScriptRunner run = LoadTheSecondProgram();

            run.RunText("analysis.run 2000 2013 --execute --max 24"); // 20 instructions, five rounds of four
            run.Clear();
            run.RunText("analysis.indirect");

            Assert.That(run.Errors, Is.Empty);
            Assert.That(run.Lines, Is.EqualTo(new[]
            {
                "All Resolved Indirect Instructions:",
                "===================================",
                string.Empty,
                "00002004: Jump",
                "  -> 00002006 (hit 5 times)",
                string.Empty,
                "00002006: Jump",
                "  -> 00002000 (hit 4 times)",     // the fifth time was the last instruction of the run
            }));
        }

        [Test]
        public void ARun_TellsWhatWasRun_AndWhatCouldHaveBeen()
        {
            SetUpScriptRunner run = LoadTheSecondProgram();

            run.RunText("analysis.run 2000 2013 --execute --max 24");
            run.Clear();
            run.RunText("analysis.coverage");

            Assert.That(run.Lines, Does.Contain("Total instructions:     11"));
            Assert.That(run.Lines, Does.Contain("Executed instructions:  4"));
            Assert.That(run.Lines, Does.Contain("Unexecuted reachable:   2"));
        }

        [Test]
        public void ARun_LeftOutOfTheRange_IsNotCountedInIt()
        {
            // 1000 calls 3000, which comes back; only 1000 and 1001 are analysed.
            Put(Octal("1000"), "135001"); // JPL I *1
            Put(Octal("1001"), "3000");
            Put(Octal("3000"), "146142"); // EXIT
            SetUpScriptRunner run = new SetUpScriptRunner(_machine);

            run.RunText("analysis.run 1000 1002 --execute --max 2");

            Assert.That(run.Errors, Is.Empty);
            Assert.That(run.Lines, Does.Contain("Instructions executed:  2"));
            Assert.That(run.Lines, Does.Contain("  Executed:             1/2"));
        }

        [Test]
        public void ARun_WithAMemoryRecorder_ShowsTheDataAccesses_WithoutTheInstructionWords()
        {
            _machine.mem.Bus.MemoryStreamer = new MemoryStreamer();
            SetUpScriptRunner run = LoadTheSecondProgram();

            run.RunText("analysis.run 2000 2013 --execute --max 4");

            // STA writes 2011 and JMP I reads its pointer; JAZ and JMP 0,B touch no data.
            Assert.That(run.Errors, Is.Empty);
            Assert.That(run.Lines, Does.Contain("  Tracked instructions: 2"));
            Assert.That(run.Lines, Does.Contain("  Total accesses:       2"));
        }

        [Test]
        public void Strings_AreFound_AtTheirWordAddress_WithBothKindsOfEnd()
        {
            // 1000 LDA *2, 1001 WAIT, 1002 HELLO WORLD' (LDA reads its first word),
            // 1010 the text SINTRAN and a zero, which no instruction refers to.
            Put(Octal("1000"), "044002");
            Put(Octal("1001"), "146142"); // EXIT
            PutText(Octal("1002"), "HELLO WORLD'");
            PutText(Octal("1010"), "SINTRAN\0");
            SetUpScriptRunner run = new SetUpScriptRunner(_machine);

            run.RunText("analysis.run 1000 1014");
            run.Clear();
            run.RunText("analysis.strings");

            Assert.That(run.Errors, Is.Empty);
            Assert.That(run.Lines, Is.EqualTo(new[]
            {
                "Detected String Literals:",
                "========================",
                "00001002: \"HELLO WORLD\" [11 bytes, ']",
                "00001010: \"SINTRAN\" [7 bytes, \\0]",
                string.Empty,
                "Total strings found: 2",
            }));
        }

        // Two letters in a word, the first in the upper half.
        private void PutText(uint address, string text)
        {
            for (int i = 0; i < text.Length; i += 2)
                _machine.mem.Bus.WriteMemory16((address + (uint)(i / 2)) << 1, (ushort)((text[i] << 8) | text[i + 1]));
        }

        private GeneralRegisters RegisterBlock() => ((Registers)_cpu.CpuRegisters).currentRegisters;

        private static uint Octal(string number) => Convert.ToUInt32(number, 8);

        private void Put(uint address, string word) => _machine.mem.Bus.WriteMemory16(address << 1, Convert.ToUInt16(word, 8));
    }
}
