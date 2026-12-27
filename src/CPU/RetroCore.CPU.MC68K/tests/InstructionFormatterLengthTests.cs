// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Checks the text the debugger shows for every 68000 opcode: its length against the processor core,
    /// and its size letter against the official opcode map.
    /// </summary>
    /// <remarks>
    /// A wrong length also spoils every line after it, because the next line starts in the middle of
    /// an instruction. <see cref="OpcodeMapValidationTests"/> cannot see that: it compares the map with a
    /// listing routine of its own, not with <see cref="InstructionFormatter"/>.
    /// </remarks>
    [TestFixture]
    public class InstructionFormatterLengthTests
    {
        /// <summary>
        /// Where the instruction under test is placed.
        /// </summary>
        private const uint CodeAddress = 0x1000;

        /// <summary>
        /// Where every exception vector points, so an instruction that traps is recognised.
        /// </summary>
        private const uint TrapAddress = 0x8000;

        /// <summary>
        /// The value of all extension words and of the memory around: even, so that no address made from it
        /// is odd, and not 0, so that no division traps.
        /// </summary>
        private const ushort Filler = 0x0002;

        /// <summary>
        /// The length in the listing is the distance the processor core moves its program counter.
        /// </summary>
        /// <remarks>
        /// Instructions that go somewhere else are left out here; <see cref="Branches_HaveTheLengthOfTheirDisplacement"/>
        /// takes the relative ones.
        /// </remarks>
        [Test]
        public void EveryOpcode_HasTheLengthTheProcessorStepsOver()
        {
            DispatchTableBuilder.BuildTableAndMnemonics(CpuLevel.M68000, out _, out string[] mnemonics);
            MockSystemBus bus = new MockSystemBus();
            for (uint address = 0; address < 0x40000; address += 2) bus.WriteMemory16(address, Filler);
            MC68KCpu cpu = new MC68KCpu(bus);

            int compared = 0;
            int wrong = 0;
            StringBuilder report = new StringBuilder();
            for (int opcode = 0; opcode < 65536; opcode++)
            {
                if (GoesElsewhere(mnemonics[opcode])) continue;

                PrepareMemory(bus, (ushort)opcode);
                cpu.Reset();
                SetRegisters(cpu);
                cpu.ExecuteOneSafe();
                uint after = cpu.State.PC;
                if (after == TrapAddress) continue;

                // The instruction may have written over the code or the vectors.
                PrepareMemory(bus, (ushort)opcode);
                string text = InstructionFormatter.Format((ushort)opcode, bus, CodeAddress, CpuLevel.M68000, out int size);
                compared++;
                if (after - CodeAddress == size) continue;

                wrong++;
                if (wrong <= 40) report.AppendLine($"${opcode:X4} {text}: listed as {size} bytes, the processor steps over {after - CodeAddress}");
            }

            TestContext.Out.WriteLine($"{compared} opcodes compared");
            Assert.That(wrong, Is.EqualTo(0), report.ToString());
            Assert.That(compared, Is.GreaterThan(35000), "most of the opcodes must really have been compared");
        }

        /// <summary>
        /// A branch whose opcode holds its displacement is one word, any other relative branch is two.
        /// </summary>
        [Test]
        public void Branches_HaveTheLengthOfTheirDisplacement()
        {
            DispatchTableBuilder.BuildTableAndMnemonics(CpuLevel.M68000, out _, out string[] mnemonics);
            MockSystemBus bus = new MockSystemBus();
            for (int opcode = 0; opcode < 65536; opcode++)
            {
                string mnemonic = mnemonics[opcode];
                bool branch = mnemonic == "BRA" || mnemonic == "BSR" || mnemonic == "Bcc";
                if (!branch && mnemonic != "DBcc") continue;

                PrepareMemory(bus, (ushort)opcode);
                string text = InstructionFormatter.Format((ushort)opcode, bus, CodeAddress, CpuLevel.M68000, out int size);
                int expected = branch && (opcode & 0xFF) != 0 ? 2 : 4;
                Assert.That(size, Is.EqualTo(expected), $"${opcode:X4} {text}");
            }
        }

        /// <summary>
        /// The displacement $FF is -1 up to the 68010 and announces a 32-bit displacement from the 68020 on.
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        /// <param name="size">
        /// The length of the branch in bytes.
        /// </param>
        /// <param name="text">
        /// The line in the listing.
        /// </param>
        [TestCase(CpuLevel.M68000, 2, "BRA.B $00001001")]
        [TestCase(CpuLevel.M68010, 2, "BRA.B $00001001")]
        [TestCase(CpuLevel.M68020, 6, "BRA.L $00021004")]
        [TestCase(CpuLevel.M68040, 6, "BRA.L $00021004")]
        public void BranchWithDisplacementFF_DependsOnTheProcessor(CpuLevel level, int size, string text)
        {
            MockSystemBus bus = new MockSystemBus();
            PrepareMemory(bus, 0x60FF);
            Assert.That(InstructionFormatter.Format(0x60FF, bus, CodeAddress, level, out int listed), Is.EqualTo(text));
            Assert.That(listed, Is.EqualTo(size));
        }

        /// <summary>
        /// Where the official map gives a size (.b, .w or .l) and the listing gives one, they are the same.
        /// </summary>
        [Test]
        public void EveryOpcode_HasTheSizeLetterOfTheOfficialMap()
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "SingleStep", "68000.official.json");
            Assert.That(File.Exists(path), Is.True, path);

            MockSystemBus bus = new MockSystemBus();
            int compared = 0;
            int wrong = 0;
            StringBuilder report = new StringBuilder();
            using (JsonDocument map = JsonDocument.Parse(File.ReadAllText(path)))
            {
                // One walk through the map: asking for each opcode by name searches all of it every time.
                JsonElement.ObjectEnumerator entries = map.RootElement.EnumerateObject();
                while (entries.MoveNext())
                {
                    if (!ushort.TryParse(entries.Current.Name, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort opcode)) continue;

                    string official = entries.Current.Value.GetString() ?? "";
                    PrepareMemory(bus, opcode);
                    string text = InstructionFormatter.Format(opcode, bus, CodeAddress, CpuLevel.M68000, out _);
                    char expected = SizeLetter(official);
                    char actual = SizeLetter(text);
                    if (expected == '\0' || actual == '\0') continue;

                    compared++;
                    if (expected == actual) continue;

                    wrong++;
                    if (wrong <= 40) report.AppendLine($"${opcode:X4} {text}: the map says {official}");
                }
            }

            TestContext.Out.WriteLine($"{compared} opcodes compared");
            Assert.That(wrong, Is.EqualTo(0), report.ToString());
            Assert.That(compared, Is.GreaterThan(25000), "most of the opcodes with a size must really have been compared");
        }

        /// <summary>
        /// Puts the opcode, its extension words and the exception vectors in memory.
        /// </summary>
        /// <param name="bus">
        /// The memory.
        /// </param>
        /// <param name="opcode">
        /// The opcode under test.
        /// </param>
        private static void PrepareMemory(MockSystemBus bus, ushort opcode)
        {
            bus.WriteMemory32(0, 0x4000);
            bus.WriteMemory32(4, CodeAddress);
            for (uint vector = 2; vector < 64; vector++) bus.WriteMemory32(vector * 4, TrapAddress);
            bus.WriteMemory16(CodeAddress, opcode);
            for (uint word = 1; word <= 5; word++) bus.WriteMemory16(CodeAddress + (word * 2), Filler);
        }

        /// <summary>
        /// Gives all registers even values inside the memory, away from the code.
        /// </summary>
        /// <param name="cpu">
        /// The processor.
        /// </param>
        private static void SetRegisters(MC68KCpu cpu)
        {
            for (int register = 0; register < 8; register++) RegisterAccess.WriteD(ref cpu.State, register, Filler, OperationSize.Long);
            for (int register = 0; register < 7; register++) RegisterAccess.WriteA(ref cpu.State, register, 0x4000);
        }

        /// <summary>
        /// Tells whether an instruction leaves the program counter somewhere else than after itself.
        /// </summary>
        /// <param name="mnemonic">
        /// The name in the table of the core.
        /// </param>
        /// <returns>
        /// True for jumps, branches, returns, traps and opcodes the 68000 does not have.
        /// </returns>
        private static bool GoesElsewhere(string mnemonic)
        {
            switch (mnemonic)
            {
                case "BRA":
                case "BSR":
                case "Bcc":
                case "DBcc":
                case "JMP":
                case "JSR":
                case "RTS":
                case "RTE":
                case "RTR":
                case "TRAP":
                case "ILLEGAL":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Finds the size letter behind the point in the name of an instruction.
        /// </summary>
        /// <param name="text">
        /// A line of the listing or of the map.
        /// </param>
        /// <returns>
        /// B, W or L, or the zero character when the name has no size.
        /// </returns>
        private static char SizeLetter(string text)
        {
            int space = text.IndexOf(' ');
            int point = text.IndexOf('.');
            if (point < 0 || point + 1 >= text.Length || (space >= 0 && point > space)) return '\0';

            char letter = char.ToUpperInvariant(text[point + 1]);
            return letter == 'B' || letter == 'W' || letter == 'L' ? letter : '\0';
        }
    }
}
