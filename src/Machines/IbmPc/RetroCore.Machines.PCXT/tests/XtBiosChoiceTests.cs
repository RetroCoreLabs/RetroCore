//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The PC/XT's BIOS choice (the <c>bios</c> option, <c>PcXtMachine.Bios.cs</c>): each BIOS
    /// is loaded where its chips sit and runs its power-on self test to text on the screen.
    /// </summary>
    /// <remarks>
    /// The BIOS files are the user's, in the PCXT ROMs folder; they are read, never written. A
    /// missing file fails the test and says which one (no test is skipped). The machine has no
    /// floppy disk, so each BIOS ends its start-up where it ends with no disk: the IBM BIOSes
    /// in cassette BASIC, GLaBIOS and the Turbo XT BIOS at their "no boot disk" text.
    /// </remarks>
    [TestFixture]
    public class XtBiosChoiceTests
    {
        // How many instructions a start-up may take before the test gives up, and how many run
        // between two looks at the screen.
        private const long MaxInstructions = 150_000_000;
        private const int Chunk = 1_000_000;

        [Test]
        public void Default_bios_is_ibm_1986_05()
        {
            PcXtMachine machine = new PcXtMachine();
            Assert.That(machine.BiosChoice, Is.EqualTo(PcXtMachine.BiosIbm860509));
            AssertSlotsInReport(machine, PcXtMachine.SlotIbm860509U19, PcXtMachine.SlotIbm860509U18);
        }

        [Test]
        public void Bios_option_picks_the_slots_of_that_bios()
        {
            PcXtMachine machine = new PcXtMachine();
            machine.ConfigureFromArgs(new[] { "--bios=ibm-1982" });
            Assert.That(machine.BiosChoice, Is.EqualTo(PcXtMachine.BiosIbm821108));
            AssertSlotsInReport(machine, PcXtMachine.SlotIbm821108U19, PcXtMachine.SlotIbm821108U18);

            machine.ConfigureFromArgs(new[] { "--bios=glabios" });
            Assert.That(machine.BiosChoice, Is.EqualTo(PcXtMachine.BiosGlaBios));
            AssertSlotsInReport(machine, PcXtMachine.SlotGlaBios);
        }

        [Test]
        public void Ibm_bios_chips_sit_at_f0000_and_f8000()
        {
            PcXtMachine machine = new PcXtMachine();
            byte[] u19 = DataOf(machine, PcXtMachine.SlotIbm860509U19);
            byte[] u18 = DataOf(machine, PcXtMachine.SlotIbm860509U18);
            Assert.That(machine.Bus.ReadMemory(0xF0000), Is.EqualTo(u19[0]));
            Assert.That(machine.Bus.ReadMemory(0xF7FFF), Is.EqualTo(u19[0x7FFF]));
            Assert.That(machine.Bus.ReadMemory(0xF8000), Is.EqualTo(u18[0]));
            // The reset vector: JMP F000:E05B (EA 5B E0 00 F0) at FFFF0h, in chip U18.
            Assert.That(machine.Bus.ReadMemory(0xFFFF0), Is.EqualTo(0xEA));
            Assert.That(machine.Bus.ReadMemory(0xFFFF1), Is.EqualTo(0x5B));
            Assert.That(machine.Bus.ReadMemory(0xFFFF2), Is.EqualTo(0xE0));
        }

        [Test]
        public void Free_bios_fills_the_top_8_kb_and_the_rest_reads_ff()
        {
            PcXtMachine machine = new PcXtMachine();
            machine.ConfigureFromArgs(new[] { "--bios=glabios" });
            byte[] image = DataOf(machine, PcXtMachine.SlotGlaBios);
            Assert.That(machine.Bus.ReadMemory(0xFE000), Is.EqualTo(image[0]));
            Assert.That(machine.Bus.ReadMemory(0xFFFFF), Is.EqualTo(image[0x1FFF]));
            Assert.That(machine.Bus.ReadMemory(0xF0000), Is.EqualTo(0xFF));
            Assert.That(machine.Bus.ReadMemory(0xFDFFF), Is.EqualTo(0xFF));
        }

        [Test, Explicit("BIOS start-up, about a minute")]
        public void Ibm_1986_05_starts_to_cassette_basic()
        {
            StartsTo(PcXtMachine.BiosIbm860509, "The IBM Personal Computer Basic");
        }

        [Test, Explicit("BIOS start-up, about a minute")]
        public void Ibm_1986_01_starts_to_cassette_basic()
        {
            StartsTo(PcXtMachine.BiosIbm860110, "The IBM Personal Computer Basic");
        }

        [Test, Explicit("BIOS start-up, about a minute")]
        public void Ibm_1982_starts_to_cassette_basic()
        {
            StartsTo(PcXtMachine.BiosIbm821108, "The IBM Personal Computer Basic");
        }

        [Test, Explicit("BIOS start-up, about a minute")]
        public void Glabios_starts_to_its_banner()
        {
            StartsTo(PcXtMachine.BiosGlaBios, "GLaBIOS");
        }

        [Test, Explicit("BIOS start-up, about a minute")]
        public void Turbo_xt_bios_starts_to_its_banner()
        {
            StartsTo(PcXtMachine.BiosTurboXt, "Turbo XT BIOS");
        }

        // Builds the machine with the BIOS, runs until the text is on the screen (the default CGA card), and
        // checks the screen the video card draws has lit pixels.
        private static void StartsTo(string bios, string text)
        {
            PcXtMachine machine = new PcXtMachine();
            machine.ConfigureFromArgs(new[] { "--bios=" + bios });
            AssertComplete(machine);
            OsTestReport? report = OsTestReport.Current;
            report?.Option("BIOS", bios);
            RetroCore.Machines.PCAT.Tests.PcFamilyReport.Describe(machine);
            machine.Reset();

            string screen = string.Empty;
            long ran = 0;
            // Counted in calls too: a halted CPU retires nothing, and the run must still end.
            for (long calls = 0; calls < MaxInstructions / Chunk; calls++)
            {
                ran += machine.Run(Chunk);
                screen = ReadScreenText(machine);
                if (screen.Contains(text)) break;
            }
            TestContext.Progress.WriteLine($"BIOS {bios}: {ran} instructions, state {machine.RunState}, CS:IP {machine.Intel8086.Registers.State.CS:X4}:{machine.Intel8086.Registers.State.IP:X4}, screen:\n{screen}");
            report?.Step("power on (no disk)", screen.Contains(text) ? "\"" + text + "\" on the screen after " + ran + " instructions" : "\"" + text + "\" never came in " + ran + " instructions", report.SaveScreen(machine.Video, "start-up"));
            report?.ScreenText("screen at the end", screen);
            report?.Measure("text on the screen", "\"" + text + "\"", screen.Contains(text) ? "found" : "not found", screen.Contains(text));
            Assert.That(screen, Does.Contain(text), $"BIOS {bios} did not put \"{text}\" on the screen in {ran} instructions.");

            // Count the lit pixels the card draws from that screen now, while the text is on
            // it: running on first lets a BIOS that finds no disk clear the screen (the Turbo
            // XT BIOS does, after "booting from disk...").
            uint[]? frame = machine.Video.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null, "The video card gave no frame.");
            int lit = 0;
            for (int i = 0; i < frame!.Length; i++)
            {
                if ((frame[i] & 0x00FFFFFFu) != 0) lit++;
            }
            TestContext.Progress.WriteLine($"BIOS {bios}: {lit} lit pixels of {frame.Length}.");
            report?.Measure("lit pixels the card drew", "more than 500", lit + " of " + frame.Length, lit > 500);
            Assert.That(lit, Is.GreaterThan(500), $"BIOS {bios}: the text is in video memory but the card drew only {lit} lit pixels.");
        }

        private static void AssertComplete(PcXtMachine machine)
        {
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].Slot == "xtide") continue;
                Assert.That(report[i].IsSatisfied, Is.True, $"ROM slot {report[i].Slot} is not found in the PCXT ROMs folder: {report[i].Message}");
            }
        }

        private static void AssertSlotsInReport(PcXtMachine machine, params string[] slots)
        {
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int s = 0; s < slots.Length; s++)
            {
                bool found = false;
                for (int i = 0; i < report.Count; i++)
                {
                    if (report[i].Slot == slots[s]) found = true;
                }
                Assert.That(found, Is.True, $"ROM slot {slots[s]} is not in the ROM report.");
            }
            // The slots of the BIOS and the XT-IDE option ROM; nothing else.
            Assert.That(report.Count, Is.EqualTo(slots.Length + 1));
        }

        private static byte[] DataOf(PcXtMachine machine, string slot)
        {
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].Slot == slot)
                {
                    Assert.That(report[i].IsSatisfied, Is.True, $"ROM slot {slot} is not found in the PCXT ROMs folder: {report[i].Message}");
                    return report[i].Data;
                }
            }
            Assert.Fail($"ROM slot {slot} is not in the ROM report.");
            return System.Array.Empty<byte>();
        }

        private static string ReadScreenText(PcXtMachine machine)
        {
            StringBuilder sb = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(machine.Video.VideoRamBase + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
