//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Memory;
using RetroCore.Chips.Motorola.SAM.MC6883;
using RetroCore.Testing;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The 64K mode of the Dragon 64: <c>EXEC 48000</c>, typed on the keyboard, copies the second BASIC ROM to RAM
    /// and runs it from there.
    /// </summary>
    /// <remarks>
    /// What the real machine does is from two sources:
    ///  - D. N. Smeed and I. Sommerville, "Inside the Dragon", Addison-Wesley, 1983, appendix 5 "The Dragon 64",
    ///    pages 333 to 335: the bootstrap selects the new BASIC ROM, reads it in map type 0 of the SAM and writes
    ///    it in map type 1, the new BASIC is at $C000 to $FEFF, 48K of RAM is then free for BASIC, <c>EXEC 48000</c>
    ///    calls the bootstrap, FLAG64 ($11A) is $55 afterwards, and a BASIC program in memory is kept.
    ///  - The bootstrap itself, the bytes of the first ROM (IC17) from $BF49 to $BFE8, named DoBoot64 in the Dragon
    ///    ROM listing (https://github.com/prime6809/DragonRom, DragonROM.asm): it clears PB2 of PIA1 ($FF22 bit 2),
    ///    answers ?FC ERROR unless the word at $BFF0 is then $3634 ("64"), copies $8000-$BEFF to $C000-$FEFF, and
    ///    sets the top of RAM to $BFF0 and the stack 200 bytes below it.
    /// </remarks>
    [TestFixture]
    [Category("Dragon64")]
    public class Dragon64RamBasicTests
    {
        // The screen after the start message, in both modes: rows 0 to 2 the message, row 3 empty, row 4 "OK", and
        // from row 5 what is typed and what BASIC answers.

        // One field of instructions more than the copy needs is not known in advance: the screen is asked after
        // every ten fields, at most this many times.
        private const int MostWaits = 60;

        /// <summary>
        /// Every test here builds a Dragon 64, which holds no ROM bytes of its own: fail them with the standard text
        /// when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            TestRoms.Require(typeof(Dragon64Machine));
        }

        /// <summary>
        /// With PB2 of PIA1 an output and low, the second ROM answers at $8000 to $BFFF in map type 0, where the
        /// bootstrap reads it; with PB2 high again the first ROM is back.
        /// </summary>
        [Test]
        public void RomSelectLow_PutsTheSecondRomAt8000()
        {
            byte[] ic17 = TestRoms.Bytes(typeof(Dragon64Machine), "ic17");
            byte[] ic18 = TestRoms.Bytes(typeof(Dragon64Machine), "ic18");
            Assert.That(ic18[1], Is.Not.EqualTo(ic17[1]), "the two ROMs differ in their second byte, so a read tells them apart");
            Dragon64Machine machine = new Dragon64Machine();

            // As the bootstrap does it ($BF7A to $BF97 of IC17): PB2 made an output in the data direction
            // register, then cleared in the port.
            machine.Bus.WriteMemory(0xFF23, (byte)(machine.Bus.ReadMemory(0xFF23) & 0xFB));
            machine.Bus.WriteMemory(0xFF22, (byte)(machine.Bus.ReadMemory(0xFF22) | 0x04));
            machine.Bus.WriteMemory(0xFF23, (byte)(machine.Bus.ReadMemory(0xFF23) | 0x04));
            machine.Bus.WriteMemory(0xFF22, (byte)(machine.Bus.ReadMemory(0xFF22) & 0xFB));
            AssertRomAt8000(machine, ic18, "the second ROM, PB2 low");

            machine.Bus.WriteMemory(0xFF22, (byte)(machine.Bus.ReadMemory(0xFF22) | 0x04));
            AssertRomAt8000(machine, ic17, "the first ROM, PB2 high");
        }

        /// <summary>
        /// <c>EXEC 48000</c> brings the start message of the second ROM, as its bytes hold it, and no error.
        /// </summary>
        [Test]
        public void Exec48000_ShowsTheStartMessageOfTheSecondRom()
        {
            string[] expected = StartMessage(TestRoms.Bytes(typeof(Dragon64Machine), "ic18"));
            string[] first = StartMessage(TestRoms.Bytes(typeof(Dragon64Machine), "ic17"));
            Assert.That(expected[0], Is.Not.EqualTo(first[0]), "the two ROMs have different start messages, so the screen tells them apart");

            Dragon64Machine machine = PoweredOn();
            Assert.That(machine.ReadScreenText()[0].TrimEnd(), Is.EqualTo(first[0]), "the first ROM's message after power-on");

            Type(machine, "EXEC 48000\r", expected[0]);
            string[] screen = machine.ReadScreenText();
            TestContext.Out.WriteLine(string.Join("\n", screen));
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(screen[i].TrimEnd(), Is.EqualTo(expected[i]), "line " + i.ToString() + " of the screen");
            }

            Assert.That(ScreenHolds(screen, "ERROR"), Is.False, "no error on the screen");
            Assert.That(ScreenHolds(screen, "OK"), Is.True, "BASIC is ready");
        }

        /// <summary>
        /// After <c>EXEC 48000</c> the SAM is in the all-RAM map, the RAM from $C000 to $FEFF holds the first $3F00
        /// bytes of the second ROM, and the flag of the 64K mode is set.
        /// </summary>
        [Test]
        public void Exec48000_CopiesTheSecondRomToRam()
        {
            byte[] ic18 = TestRoms.Bytes(typeof(Dragon64Machine), "ic18");
            Dragon64Machine machine = In64KMode();

            Assert.That(machine.Sam.GetRegisters().MapType, Is.EqualTo(MapType.Alternate), "map type 1: all RAM");
            for (int i = 0; i < 0x3F00; i++)
            {
                byte inMemory = machine.Bus.ReadMemory((uint)(0xC000 + i), ReadFlags.Debugger);
                if (inMemory != ic18[i])
                {
                    Assert.Fail("$" + (0xC000 + i).ToString("X4") + " holds $" + inMemory.ToString("X2") + ", the second ROM $"
                        + ic18[i].ToString("X2"));
                }
            }

            // "Inside the Dragon", page 334: FLAG64 (11A) is $55 once the new BASIC has been copied into RAM.
            Assert.That(machine.Bus.ReadMemory(0x011A, ReadFlags.Debugger), Is.EqualTo(0x55), "FLAG64");

            // RAM is written through: a byte poked into the copy reads back.
            machine.Bus.WriteMemory(0xC000, 0xA5);
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(0xA5), "the BASIC at $C000 is in RAM");
        }

        /// <summary>
        /// <c>PRINT MEM</c> in the 64K mode answers more than in the 32K mode, by as much as the bootstrap moves the
        /// stack up.
        /// </summary>
        /// <remarks>
        /// MEM is the stack pointer less the end of the variables (Dragon ROM listing, CmdMEM). The bootstrap keeps
        /// the program and the variables and sets the stack to $BFF0 - 200 = $BF28 (the bytes at $BFCD of IC17:
        /// LDX #$BFF0, LEAX -200,X, STX $21); the same statement uses the same depth of stack in both, so the two
        /// answers differ by the two values of the stack base at $21.
        /// </remarks>
        [Test]
        public void PrintMem_AnswersTheMemoryOfThe64KMode()
        {
            Dragon64Machine machine = PoweredOn();
            int stack32 = Word(machine, 0x21);
            Type(machine, "PRINT MEM\r", "OK", 7);
            int mem32 = NumberOnScreen(machine, 7);

            Type(machine, "EXEC 48000\r", StartMessage(TestRoms.Bytes(typeof(Dragon64Machine), "ic18"))[0]);
            int stack64 = Word(machine, 0x21);
            Type(machine, "PRINT MEM\r", "OK", 7);
            int mem64 = NumberOnScreen(machine, 7);

            TestContext.Out.WriteLine("PRINT MEM: " + mem32.ToString() + " in the 32K mode (stack base $" + stack32.ToString("X4")
                + "), " + mem64.ToString() + " in the 64K mode (stack base $" + stack64.ToString("X4") + ")");
            Assert.That(stack64, Is.EqualTo(0xBFF0 - 200), "the stack base the bootstrap sets");
            Assert.That(mem64 - mem32, Is.EqualTo(stack64 - stack32), "the free memory grows by as much as the stack moved up");
            Assert.That(mem64, Is.GreaterThan(0x8000), "more free memory than the whole RAM of the 32K mode");
        }

        /// <summary>
        /// A small BASIC program, typed in the 64K mode, runs and prints what it works out.
        /// </summary>
        [Test]
        public void SmallProgram_RunsInThe64KMode()
        {
            Dragon64Machine machine = In64KMode();
            // 31 characters: one row of the screen.
            Type(machine, "10 FORI=1TO3:PRINT I*I+100:NEXT\r", null);
            Type(machine, "RUN\r", "OK", 10);
            string[] screen = machine.ReadScreenText();
            TestContext.Out.WriteLine(string.Join("\n", screen));
            Assert.That(screen[7].Trim(), Is.EqualTo("101"));
            Assert.That(screen[8].Trim(), Is.EqualTo("104"));
            Assert.That(screen[9].Trim(), Is.EqualTo("109"));
            Assert.That(screen[10].TrimEnd(), Is.EqualTo("OK"));
        }

        /// <summary>
        /// A BASIC program typed in the 32K mode is still there after <c>EXEC 48000</c>, and runs.
        /// </summary>
        /// <remarks>
        /// "Inside the Dragon", page 334: booting into the 64K mode does not wipe out an existing BASIC program.
        /// </remarks>
        [Test]
        public void ProgramOfThe32KMode_IsKept()
        {
            Dragon64Machine machine = PoweredOn();
            Type(machine, "10 PRINT 7*6+300\r", null);
            Type(machine, "EXEC 48000\r", StartMessage(TestRoms.Bytes(typeof(Dragon64Machine), "ic18"))[0]);
            Type(machine, "RUN\r", "OK", 7);
            string[] screen = machine.ReadScreenText();
            TestContext.Out.WriteLine(string.Join("\n", screen));
            Assert.That(screen[6].Trim(), Is.EqualTo("342"));
        }

        private static void AssertRomAt8000(Dragon64Machine machine, byte[] rom, string which)
        {
            for (int i = 0; i < rom.Length; i++)
            {
                byte read = machine.Bus.ReadMemory((uint)(0x8000 + i));
                if (read != rom[i])
                {
                    Assert.Fail(which + ": $" + (0x8000 + i).ToString("X4") + " reads $" + read.ToString("X2") + ", the ROM holds $"
                        + rom[i].ToString("X2"));
                }
            }
        }

        // A Dragon 64 switched on and run to the OK of the first ROM.
        private static Dragon64Machine PoweredOn()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Cpu6809.TurboMode = true;
            machine.ColdReset();
            CasQuickLoadCheck.RunFrames(machine, 150);
            Assert.That(ScreenHolds(machine.ReadScreenText(), "OK"), Is.True, "BASIC is ready after power-on");
            return machine;
        }

        // A Dragon 64 in the 64K mode: EXEC 48000 typed, and the start message of the second ROM on the screen.
        private static Dragon64Machine In64KMode()
        {
            Dragon64Machine machine = PoweredOn();
            Type(machine, "EXEC 48000\r", StartMessage(TestRoms.Bytes(typeof(Dragon64Machine), "ic18"))[0]);
            return machine;
        }

        // Types a line and waits until a screen row holds the text that shows the answer: the first row when no
        // row is given. With no text to wait for, the line is only given time to be taken in.
        private static void Type(Dragon64Machine machine, string line, string? waitFor, int row = 0)
        {
            CasQuickLoadCheck.Enter(machine, line);
            if (waitFor == null)
            {
                CasQuickLoadCheck.RunFrames(machine, 20);
                return;
            }

            for (int wait = 0; wait < MostWaits; wait++)
            {
                CasQuickLoadCheck.RunFrames(machine, 10);
                if (machine.ReadScreenText()[row].TrimEnd() == waitFor)
                {
                    // The rest of the answer, and the prompt after it.
                    CasQuickLoadCheck.RunFrames(machine, 20);
                    return;
                }
            }

            Assert.Fail("'" + waitFor + "' did not come to row " + row.ToString() + " after '" + line.TrimEnd('\r') + "'. The screen:\n"
                + string.Join("\n", machine.ReadScreenText()));
        }

        // The number BASIC printed in the row above a given row.
        private static int NumberOnScreen(Dragon64Machine machine, int okRow)
        {
            string text = machine.ReadScreenText()[okRow - 1].Trim();
            Assert.That(int.TryParse(text, out int number), Is.True, "a number in row " + (okRow - 1).ToString() + ": '" + text + "'");
            return number;
        }

        private static int Word(Dragon64Machine machine, uint address)
        {
            return (machine.Bus.ReadMemory(address, ReadFlags.Debugger) << 8) | machine.Bus.ReadMemory(address + 1, ReadFlags.Debugger);
        }

        private static bool ScreenHolds(string[] screen, string text)
        {
            for (int i = 0; i < screen.Length; i++)
            {
                if (screen[i].Contains(text, System.StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        // The three lines of the start message, read from the bytes of a Dragon 64 BASIC ROM: the text from "(C)"
        // in front of "DRAGON DATA LTD" to the zero byte that ends it, cut at the carriage returns.
        private static string[] StartMessage(byte[] rom)
        {
            byte[] mark = System.Text.Encoding.ASCII.GetBytes("DRAGON DATA LTD");
            int at = -1;
            for (int i = 0; i + mark.Length <= rom.Length && at < 0; i++)
            {
                int same = 0;
                while (same < mark.Length && rom[i + same] == mark[same])
                {
                    same++;
                }

                if (same == mark.Length)
                {
                    at = i;
                }
            }

            Assert.That(at, Is.GreaterThan(9), "the ROM holds a start message");
            while (rom[at] != (byte)'(')
            {
                at--;
            }

            string[] lines = new string[3];
            for (int line = 0; line < lines.Length; line++)
            {
                System.Text.StringBuilder text = new System.Text.StringBuilder();
                while (rom[at] != 0x0D && rom[at] != 0x00)
                {
                    text.Append((char)rom[at]);
                    at++;
                }

                at++;
                lines[line] = text.ToString().TrimEnd();
            }

            return lines;
        }
    }
}
