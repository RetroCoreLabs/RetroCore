//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.MC68K;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Boot-progress milestones for the <b>original Atari TOS 2.06</b> ROM. These
    /// assert TOS-2.06-specific boot landmarks (the memory-sizing loop at
    /// ROM+0x00E2, the MFP Timer B event-count poll at ROM+0x13EC), so they MUST
    /// run against an original TOS image, not the default EmuTOS ROM.
    /// </summary>
    /// <remarks>
    /// The default ROM is now EmuTOS (free, GPL), so the fixture explicitly
    /// switches to the <see cref="AtariSTRom.Tos"/> family via
    /// <see cref="AtariSTMachine.SelectRom"/>, which strictly resolves
    /// <c>tos.img</c> / <c>tos206.img</c> from
    /// <c>%MyDocuments%\RetroCore\Machines\AtariST\ROMs\</c> (no EmuTOS fallback).
    /// When no original TOS image is present (CI without the media) the tests
    /// <see cref="Assert.Ignore(string)"/> with an explicit reason rather than
    /// failing. EmuTOS-specific boot milestones live in
    /// <see cref="AtariSTEmuTosBootProgressTests"/>.
    /// </remarks>
    [TestFixture]
    public class AtariSTBootProgressTests
    {
        /// <summary>Inclusive low / high PC of the MFP Timer B event-count poll loop at ROM+0x13EC.</summary>
        private const uint TimerBPollLow = 0xE013E0;
        private const uint TimerBPollHigh = 0xE013FE;

        private static AtariSTMachine BuildWithRomOrIgnore()
        {
            // The catalogue default is now EmuTOS; these tests are TOS-2.06-specific,
            // so explicitly switch to the original Atari TOS family. SelectRom uses
            // the STRICT resolver (no EmuTOS fallback): if tos.img is absent it keeps
            // EmuTOS and leaves RomFamily == EmuTos, which we then Ignore on.
            AtariSTMachine machine = new AtariSTMachine();
            machine.SelectRom(AtariSTRom.Tos);
            if (machine.RomFamily != AtariSTRom.Tos)
            {
                Assert.Ignore("No original Atari TOS 2.06 ROM (tos.img) available; this TOS-specific boot-progress test needs the real image.");
            }

            uint pc = machine.Cpu68000.State.PC;
            // ROM-less reset leaves PC at 0 (vectors from zeroed RAM) or all-ones
            // (open bus). A real TOS 2.06 image resets to its header entry $E00030.
            if (pc != 0xE00030u)
            {
                Assert.Ignore($"No TOS 2.06 ROM available (reset PC=0x{pc:X6}); boot-progress test needs the real image.");
            }
            return machine;
        }

        [Test]
        public void Reset_EntersTosRomAtHeaderVector()
        {
            AtariSTMachine machine = BuildWithRomOrIgnore();
            Assert.That(machine.Cpu68000.State.PC, Is.EqualTo(0xE00030u),
                "TOS 2.06 reset PC must come from the ROM header via the address translator");
        }

        [Test]
        public void Disassembler_ReadsRomCode_ThroughTranslator()
        {
            // The ST keeps RAM/ROM in a physical memory space reached via the CPU's
            // address translator; the flat bus is empty. The disassembler must therefore
            // read instruction words through the translator (like execution does) — a flat
            // read at the ROM PC would see open bus and return 0xFFFF (ILLEGAL).
            AtariSTMachine machine = BuildWithRomOrIgnore();
            uint pc = machine.Cpu68000.State.PC; // 0xE00030, inside the TOS 2.06 ROM

            MC68KDisassembler disasm = (MC68KDisassembler)machine.Cpu68000.DebuggerDisassembler!;

            // Decisive: the first instruction word must be the real ROM opcode, not the
            // 0xFFFF an empty flat read would yield.
            string firstWord = disasm.FormatBytes(pc, 2);
            Assert.That(firstWord, Is.Not.EqualTo("FFFF"),
                "disassembler must read the TOS ROM opcode through the translator, not 0xFFFF off the empty flat bus");

            string text = disasm.DisassembleSingleInstruction(pc);
            Assert.That(text, Does.Not.Contain("???"),
                $"ROM entry at 0x{pc:X6} should disassemble to a real instruction; got '{text}'");
        }

        [Test]
        public void ReadByteForDebugger_ReadsRomThroughTranslator()
        {
            // The cold debugger read (DAP mem.dump / disasm BYTES) must honour the CPU's
            // address translator. On the ST everything lives in MemorySpace 0, so the flat
            // bus is empty and the OLD path returned 0xFF; the translated path returns the
            // real ROM byte.
            AtariSTMachine machine = BuildWithRomOrIgnore();
            uint pc = machine.Cpu68000.State.PC; // 0xE00030, inside the TOS 2.06 ROM

            byte hi = machine.Cpu68000.ReadByteForDebugger(pc);
            byte lo = machine.Cpu68000.ReadByteForDebugger(pc + 1);
            string viaDebuggerWord = $"{hi:X2}{lo:X2}";

            // Cross-check against the (already translator-aware) disassembler BYTES view:
            // both read the same ROM through the translator, so they must agree, and the
            // word must be real ROM (not the 0xFFFF an empty flat read yields).
            string firstWord = ((MC68KDisassembler)machine.Cpu68000.DebuggerDisassembler!).FormatBytes(pc, 2);
            Assert.That(viaDebuggerWord, Is.EqualTo(firstWord),
                "ReadByteForDebugger must agree with the translator-aware disassembler BYTES");
            Assert.That(viaDebuggerWord, Is.Not.EqualTo("FFFF"),
                "debugger read of the ROM entry must return real ROM, not 0xFF off the empty flat bus");
        }

        [Test]
        public void Boot_AdvancesPastMemorySizing()
        {
            // TOS's RAM-sizing routine lives at ROM+0x00E2..0x0102: it sets the
            // MMU config ($FF8001) and write-then-readback probes each DRAM bank.
            // It only terminates when unpopulated DRAM FLOATS (open bus) instead
            // of bus-erroring — the reference-correct behaviour the translator now
            // models. After sizing, TOS continues into its deeper init in the
            // ROM+0x1xxx region, within the first second. Its later work is spread over the
            // whole ROM, so the place is looked for on the way and not at one moment.
            AtariSTMachine machine = BuildWithRomOrIgnore();
            long end = (long)machine.DeviceScheduler!.CpuClockSpeed;
            bool deeper = false;
            while (!deeper && machine.DeviceScheduler.CurrentTick < end)
            {
                machine.Run(200);
                deeper = (machine.Cpu68000.State.PC & 0xFFFFFF) >= 0xE01000u;
            }

            Assert.That(deeper, Is.True,
                $"boot should run past the ROM+0x00xx RAM-sizing code into deeper TOS init within a second; PC=0x{machine.Cpu68000.State.PC:X6}");
        }

        [Test]
        public void Boot_RendersNonBlackFramebuffer_WithContent()
        {
            // With interrupt delivery working (vectored MFP + the GLUE priority
            // encoder), TOS runs through its memory test and paints the boot
            // screen (Atari logo + "Memory Test ... 1024 KB ... Complete"). Assert
            // the Shifter renders a framebuffer that has BOTH set and clear pixels
            // — i.e. real content, not a solid black or solid white field.
            AtariSTMachine machine = BuildWithRomOrIgnore();
            machine.Run(30_000_000);

            uint[]? fb = machine.Shifter.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null, "Shifter must produce a framebuffer");

            int black = 0, white = 0, other = 0;
            for (int i = 0; i < fb!.Length; i++)
            {
                if (fb[i] == 0xFF000000u) black++;
                else if (fb[i] == 0xFFFFFFFFu) white++;
                else other++;
            }
            // The boot screen is mono (white background, black logo/text), so we
            // expect a large white field AND a meaningful black-pixel count.
            Assert.That(white, Is.GreaterThan(0), "boot screen should have a white background");
            Assert.That(black + other, Is.GreaterThan(1000),
                $"boot screen should have rendered content (logo/text); black={black} other={other} white={white}");
        }

        [Test]
        public void Boot_AdvancesPastMfpTimerBEventCountPark()
        {
            AtariSTMachine machine = BuildWithRomOrIgnore();

            // The MFP Timer B event-count poll at ROM+0x13EC needs ~240
            // display-enable counts (≈1.2 PAL fields) to terminate. Run a
            // generous instruction budget, then assert the PC is no longer
            // trapped in that poll loop — i.e. the DE→Timer-B wiring (Phase 3)
            // let the boot move on.
            machine.Run(5_000_000);
            uint pc = machine.Cpu68000.State.PC;
            TestContext.Out.WriteLine($"[AtariST boot] PC after 5M instructions = 0x{pc:X6}");

            Assert.That(pc, Is.Not.InRange(TimerBPollLow, TimerBPollHigh),
                $"boot should have advanced past the Timer B event-count poll (DE→TBI wiring); PC=0x{pc:X6}");
        }
    }
}
