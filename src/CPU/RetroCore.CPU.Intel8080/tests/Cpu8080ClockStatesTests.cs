//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Clock states of every instruction on the 8085 and the 8080, one case for each opcode and,
    /// for conditional instructions, one for each outcome.
    /// </summary>
    /// <remarks>
    /// The numbers are Intel's, copied from table 5-1 "8080A/8085A Instruction Set Index", page
    /// 5-19 of the MCS-80/85 Family User's Manual, January 1983. The ten opcodes Intel leaves out
    /// of the 8085 are copied from table 2-10 "CA80C85B Extended Instruction Set", page 2-16 of
    /// Tundra's 8000 Series Components Manual, 1996, the maker of a compatible 8085. That Intel's
    /// own chip takes the same number of states for those ten is not shown by either book.
    /// Every 8080 number was read a second time in the summary on page 4-15 of Intel's 8080
    /// Microcomputer Systems User's Manual, September 1975, and it is the same there. The twelve
    /// opcodes no book lists for the 8080 have a table of their own, and those numbers are worked
    /// out: they act as NOP, JMP, CALL or RET, and are expected to take what that instruction takes.
    /// </remarks>
    [TestFixture]
    public class Cpu8080ClockStatesTests
    {
        private const ushort ProgramStart = 0x1000;
        private const int NotOnThe8080 = 0;
        private const int SeeTheOtherTables = 0;

        /// <summary>
        /// Opcodes with no line in Intel's table: 10 on the 8085, and RIM and SIM too on the 8080.
        /// </summary>
        private const int OpcodesMissing8085 = 10;
        private const int OpcodesMissing8080 = 12;

        /// <summary>
        /// Which flag decides a conditional instruction.
        /// </summary>
        private enum Condition
        {
            None,
            Coded,
            Overflow,
            NotUnsignedIndicator,
            UnsignedIndicator,
        }

        /// <summary>
        /// One line of the table. The code is written as the manual has it: D and S are register
        /// numbers (never 110, which is memory and has a line of its own), P a register pair, C a
        /// condition, N a restart number and X a bit that may be either.
        /// </summary>
        private readonly record struct Row(
            string Name, string Code, int States8085, int States8080,
            Condition Condition = Condition.None, int Taken8085 = 0, int Taken8080 = 0);

        private static readonly Row[] s_intelTable =
        {
            new("ACI", "11001110", 7, 7),
            new("ADC r", "10001SSS", 4, 4),
            new("ADC M", "10001110", 7, 7),
            new("ADD r", "10000SSS", 4, 4),
            new("ADD M", "10000110", 7, 7),
            new("ADI", "11000110", 7, 7),
            new("ANA r", "10100SSS", 4, 4),
            new("ANA M", "10100110", 7, 7),
            new("ANI", "11100110", 7, 7),
            new("CALL", "11001101", 18, 17),
            new("Ccc", "11CCC100", 9, 11, Condition.Coded, 18, 17),
            new("CMA", "00101111", 4, 4),
            new("CMC", "00111111", 4, 4),
            new("CMP r", "10111SSS", 4, 4),
            new("CMP M", "10111110", 7, 7),
            new("CPI", "11111110", 7, 7),
            new("DAA", "00100111", 4, 4),
            new("DAD", "00PP1001", 10, 10),
            new("DCR r", "00SSS101", 4, 5),
            new("DCR M", "00110101", 10, 10),
            new("DCX", "00PP1011", 6, 5),
            new("DI", "11110011", 4, 4),
            new("EI", "11111011", 4, 4),
            new("HLT", "01110110", 5, 7),
            new("IN", "11011011", 10, 10),
            new("INR r", "00SSS100", 4, 5),
            new("INR M", "00110100", 10, 10),
            new("INX", "00PP0011", 6, 5),
            new("Jcc", "11CCC010", 7, 10, Condition.Coded, 10, 10),
            new("JMP", "11000011", 10, 10),
            new("LDA", "00111010", 13, 13),
            new("LDAX", "000X1010", 7, 7),
            new("LHLD", "00101010", 16, 16),
            new("LXI", "00PP0001", 10, 10),
            new("MOV r,r", "01DDDSSS", 4, 5),
            new("MOV M,r", "01110SSS", 7, 7),
            new("MOV r,M", "01DDD110", 7, 7),
            new("MVI r", "00DDD110", 7, 7),
            new("MVI M", "00110110", 10, 10),
            new("NOP", "00000000", 4, 4),
            new("ORA r", "10110SSS", 4, 4),
            new("ORA M", "10110110", 7, 7),
            new("ORI", "11110110", 7, 7),
            new("OUT", "11010011", 10, 10),
            new("PCHL", "11101001", 6, 5),
            new("POP", "11PP0001", 10, 10),
            new("PUSH", "11PP0101", 12, 11),
            new("RAL", "00010111", 4, 4),
            new("RAR", "00011111", 4, 4),
            new("Rcc", "11CCC000", 6, 5, Condition.Coded, 12, 11),
            new("RET", "11001001", 10, 10),
            new("RIM", "00100000", 4, NotOnThe8080),
            new("RLC", "00000111", 4, 4),
            new("RRC", "00001111", 4, 4),
            new("RST", "11NNN111", 12, 11),
            new("SBB r", "10011SSS", 4, 4),
            new("SBB M", "10011110", 7, 7),
            new("SBI", "11011110", 7, 7),
            new("SHLD", "00100010", 16, 16),
            new("SIM", "00110000", 4, NotOnThe8080),
            new("SPHL", "11111001", 6, 5),
            new("STA", "00110010", 13, 13),
            new("STAX", "000X0010", 7, 7),
            new("STC", "00110111", 4, 4),
            new("SUB r", "10010SSS", 4, 4),
            new("SUB M", "10010110", 7, 7),
            new("SUI", "11010110", 7, 7),
            new("XCHG", "11101011", 4, 4),
            new("XRA r", "10101SSS", 4, 4),
            new("XRA M", "10101110", 7, 7),
            new("XRI", "11101110", 7, 7),
            new("XTHL", "11100011", 16, 18),
        };

        private static readonly Row[] s_tundraTable =
        {
            new("ARHL", "00010000", 7, NotOnThe8080),
            new("DSUB", "00001000", 10, NotOnThe8080),
            new("JNUI", "11011101", 7, NotOnThe8080, Condition.NotUnsignedIndicator, 10),
            new("JUI", "11111101", 7, NotOnThe8080, Condition.UnsignedIndicator, 10),
            new("LDHI", "00101000", 10, NotOnThe8080),
            new("LDSI", "00111000", 10, NotOnThe8080),
            new("LHLX", "11101101", 10, NotOnThe8080),
            new("RDEL", "00011000", 10, NotOnThe8080),
            new("RSTV", "11001011", 6, NotOnThe8080, Condition.Overflow, 12),
            new("SHLX", "11011001", 10, NotOnThe8080),
        };

        /// <summary>
        /// The 8080 column of opcodes no manual lists for it: worked out, not documented.
        /// </summary>
        private static readonly Row[] s_workedOut8080Table =
        {
            new("as NOP", "00001000", SeeTheOtherTables, 4),
            new("as NOP", "00010000", SeeTheOtherTables, 4),
            new("as NOP", "00011000", SeeTheOtherTables, 4),
            new("as NOP", "00100000", SeeTheOtherTables, 4),
            new("as NOP", "00101000", SeeTheOtherTables, 4),
            new("as NOP", "00110000", SeeTheOtherTables, 4),
            new("as NOP", "00111000", SeeTheOtherTables, 4),
            new("as JMP", "11001011", SeeTheOtherTables, 10),
            new("as RET", "11011001", SeeTheOtherTables, 10),
            new("as CALL", "11011101", SeeTheOtherTables, 17),
            new("as CALL", "11101101", SeeTheOtherTables, 17),
            new("as CALL", "11111101", SeeTheOtherTables, 17),
        };

        [TestCaseSource(nameof(AllCases))]
        public void Instruction_TakesTheStatesOfTheManual(
            Cpu8080.CpuType cpuType, int opcode, int condition, bool taken, int states)
        {
            Cpu8080TestFixture.TestBus bus = new Cpu8080TestFixture.TestBus();
            Cpu8080 cpu = new Cpu8080(bus, cpuType);
            cpu.Reset();
            cpu.Registers.PC = ProgramStart;
            cpu.Registers.SP = 0xFF00;
            bus.WriteMemory(ProgramStart, (byte)opcode);
            SetCondition(cpu.Registers, (Condition)condition, opcode, taken);

            Assert.That(cpu.ExecuteOne(), Is.EqualTo(states));
        }

        /// <summary>
        /// Every opcode of the book must have been turned into exactly one line, so that a slip in
        /// copying a code cannot leave an instruction unchecked.
        /// </summary>
        [Test]
        public void Tables_CoverEveryOpcodeOnce()
        {
            int[] lines8085 = new int[256];
            int[] lines8080 = new int[256];
            for (int r = 0; r < s_intelTable.Length; r++)
            {
                for (int opcode = 0; opcode < 256; opcode++)
                {
                    if (Matches(s_intelTable[r].Code, opcode))
                    {
                        lines8085[opcode]++;
                        lines8080[opcode] += s_intelTable[r].States8080 != NotOnThe8080 ? 1 : 0;
                    }
                }
            }

            Assert.That(CountOf(lines8085, 0), Is.EqualTo(OpcodesMissing8085));
            Assert.That(CountOf(lines8085, 1), Is.EqualTo(256 - OpcodesMissing8085));
            Assert.That(CountOf(lines8080, 0), Is.EqualTo(OpcodesMissing8080));
            Assert.That(CountOf(lines8080, 1), Is.EqualTo(256 - OpcodesMissing8080));
            for (int r = 0; r < s_tundraTable.Length; r++)
            {
                int opcode = int.Parse(s_tundraTable[r].Code, NumberStyles.BinaryNumber, CultureInfo.InvariantCulture);
                Assert.That(lines8085[opcode], Is.Zero, s_tundraTable[r].Name + " must not be in Intel's table");
                lines8085[opcode]++;
            }

            for (int r = 0; r < s_workedOut8080Table.Length; r++)
            {
                int opcode = int.Parse(s_workedOut8080Table[r].Code, NumberStyles.BinaryNumber, CultureInfo.InvariantCulture);
                Assert.That(lines8080[opcode], Is.Zero, s_workedOut8080Table[r].Code + " must not be in Intel's table");
                lines8080[opcode]++;
            }

            Assert.That(CountOf(lines8085, 1), Is.EqualTo(256), "every opcode is checked on the 8085");
            Assert.That(CountOf(lines8080, 1), Is.EqualTo(256), "every opcode is checked on the 8080");
        }

        /// <summary>
        /// The CA80C85B is an 8085 with the same states (Tundra, page 2-1: fully compatible with the
        /// 8085A), so it is run through every 8085 case.
        /// </summary>
        /// <param name="cpuType">
        /// The processor the case is for.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        /// <param name="condition">
        /// The flag that decides a conditional instruction.
        /// </param>
        /// <param name="taken">
        /// Whether the condition is met.
        /// </param>
        /// <param name="states">
        /// The states the manual gives.
        /// </param>
        [TestCaseSource(nameof(Cases8085))]
        public void Ca80C85B_TakesTheStatesOfThe8085(
            Cpu8080.CpuType cpuType, int opcode, int condition, bool taken, int states)
        {
            Assert.That(cpuType, Is.EqualTo(Cpu8080.CpuType.CPU8085), "the list holds 8085 cases only");

            Instruction_TakesTheStatesOfTheManual(Cpu8080.CpuType.CPU80C85B, opcode, condition, taken, states);
        }

        private static IEnumerable<TestCaseData> Cases8085()
        {
            List<TestCaseData> all = (List<TestCaseData>)AllCases();
            List<TestCaseData> cases = new List<TestCaseData>();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Arguments[0] is Cpu8080.CpuType.CPU8085)
                {
                    cases.Add(all[i].SetName("CA80C85B_" + all[i].TestName));
                }
            }

            return cases;
        }

        private static IEnumerable<TestCaseData> AllCases()
        {
            List<TestCaseData> cases = new List<TestCaseData>();
            AddCases(cases, s_intelTable);
            AddCases(cases, s_tundraTable);
            AddCases(cases, s_workedOut8080Table);
            return cases;
        }

        private static void AddCases(List<TestCaseData> cases, Row[] table)
        {
            for (int r = 0; r < table.Length; r++)
            {
                Row row = table[r];
                for (int opcode = 0; opcode < 256; opcode++)
                {
                    if (!Matches(row.Code, opcode))
                    {
                        continue;
                    }

                    if (row.States8085 != SeeTheOtherTables)
                    {
                        AddCase(cases, Cpu8080.CpuType.CPU8085, row, opcode, false, row.States8085);
                    }

                    if (row.States8080 != NotOnThe8080)
                    {
                        AddCase(cases, Cpu8080.CpuType.Cpu8080, row, opcode, false, row.States8080);
                    }

                    if (row.Condition == Condition.None)
                    {
                        continue;
                    }

                    AddCase(cases, Cpu8080.CpuType.CPU8085, row, opcode, true, row.Taken8085);
                    if (row.States8080 != NotOnThe8080)
                    {
                        AddCase(cases, Cpu8080.CpuType.Cpu8080, row, opcode, true, row.Taken8080);
                    }
                }
            }
        }

        private static void AddCase(
            List<TestCaseData> cases, Cpu8080.CpuType cpuType, Row row, int opcode, bool taken, int states)
        {
            string outcome = row.Condition == Condition.None ? string.Empty : taken ? " taken" : " not taken";
            string processor = cpuType == Cpu8080.CpuType.CPU8085 ? "8085" : "8080";
            TestCaseData data = new TestCaseData(cpuType, opcode, (int)row.Condition, taken, states);
            data.SetName("States_" + processor + " " + opcode.ToString("X2", CultureInfo.InvariantCulture)
                + " " + row.Name + outcome + " = " + states.ToString(CultureInfo.InvariantCulture));
            cases.Add(data);
        }

        /// <summary>
        /// Tells whether an opcode is one of those a code of the manual stands for.
        /// </summary>
        private static bool Matches(string code, int opcode)
        {
            int destination = 0;
            int source = 0;
            for (int i = 0; i < 8; i++)
            {
                int bit = (opcode >> (7 - i)) & 1;
                char letter = code[i];
                if ((letter == '0' && bit != 0) || (letter == '1' && bit != 1))
                {
                    return false;
                }

                if (letter == 'D')
                {
                    destination = (destination << 1) | bit;
                }
                else if (letter == 'S')
                {
                    source = (source << 1) | bit;
                }
            }

            const int Memory = 0b110;
            return destination != Memory && source != Memory;
        }

        /// <summary>
        /// Sets the flag that decides the instruction, so that it is taken or not as asked.
        /// </summary>
        private static void SetCondition(Intel8080Registers registers, Condition condition, int opcode, bool taken)
        {
            switch (condition)
            {
                case Condition.Coded:
                    // Bits 5-4 pick the flag, bit 3 the value it must have (NZ Z NC C PO PE P M).
                    bool flag = ((opcode >> 3) & 1) != 0 ? taken : !taken;
                    switch ((opcode >> 4) & 3)
                    {
                        case 0: registers.ZF = flag; break;
                        case 1: registers.CF = flag; break;
                        case 2: registers.PF = flag; break;
                        default: registers.SF = flag; break;
                    }

                    break;
                case Condition.Overflow:
                    registers.VF = taken;
                    break;
                case Condition.NotUnsignedIndicator:
                    registers.UIF = !taken;
                    break;
                case Condition.UnsignedIndicator:
                    registers.UIF = taken;
                    break;
            }
        }

        private static int CountOf(int[] values, int wanted)
        {
            int count = 0;
            for (int i = 0; i < values.Length; i++)
            {
                count += values[i] == wanted ? 1 : 0;
            }

            return count;
        }
    }
}
