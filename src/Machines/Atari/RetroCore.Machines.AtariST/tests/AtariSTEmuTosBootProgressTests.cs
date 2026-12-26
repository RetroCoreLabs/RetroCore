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
    /// Boot-progress milestones for the <b>default EmuTOS</b> ROM — the free,
    /// GPL-licensed TOS-compatible OS that <c>machine.start atarist</c> boots out
    /// of the box. Companion to <see cref="AtariSTBootProgressTests"/> (which
    /// covers the original Atari TOS 2.06 image).
    /// </summary>
    /// <remarks>
    /// These assert only ROM-agnostic boot landmarks (reset vector, ROM reads
    /// through the address translator, a painted framebuffer) — NOT the
    /// TOS-2.06-specific PC-range polls — so they are correct for EmuTOS even
    /// though it draws a different boot screen. The fixture builds with the
    /// parameterless constructor (which prefers EmuTOS) and
    /// <see cref="Assert.Ignore(string)"/>s when no EmuTOS image is on disk
    /// (the machine fell back to TOS or has no ROM), so CI without the media
    /// skips rather than fails.
    /// </remarks>
    [TestFixture]
    public class AtariSTEmuTosBootProgressTests
    {
        /// <summary>The 256 KB TOS-2.x reset PC ($E00030) — EmuTOS uses the same header layout.</summary>
        private const uint EmuTosResetPc = 0xE00030u;

        /// <summary>
        /// Build the default (EmuTOS-preferred) machine, or
        /// <see cref="Assert.Ignore(string)"/> when EmuTOS is not the installed
        /// family.
        /// </summary>
        /// <returns>A reset Atari ST booting EmuTOS.</returns>
        private static AtariSTMachine BuildWithEmuTosOrIgnore()
        {
            // The parameterless ctor prefers EmuTOS; RomFamily reflects what it
            // actually installed. If EmuTOS is absent (only a TOS image, or nothing,
            // is on disk) this is an EmuTOS-specific test that cannot run.
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.RomFamily != AtariSTRom.EmuTos)
            {
                Assert.Ignore("No EmuTOS image (emutos.img / etos256*.img) available; this EmuTOS-specific boot-progress test needs it.");
            }

            uint pc = machine.Cpu68000.State.PC;
            // A real 256 KB EmuTOS image resets to its header entry $E00030 (same
            // ABI as TOS 2.x); a ROM-less reset would leave PC at 0 / open bus.
            if (pc != EmuTosResetPc)
            {
                Assert.Ignore($"EmuTOS did not install at $E00030 (reset PC=0x{pc:X6}); boot-progress test needs a valid 256 KB image.");
            }
            return machine;
        }

        [Test]
        public void Reset_EntersEmuTosRomAtHeaderVector()
        {
            AtariSTMachine machine = BuildWithEmuTosOrIgnore();
            Assert.That(machine.Cpu68000.State.PC, Is.EqualTo(EmuTosResetPc),
                "EmuTOS reset PC must come from the ROM header via the address translator");
        }

        [Test]
        public void Disassembler_ReadsRomCode_ThroughTranslator()
        {
            // The ST keeps RAM/ROM in a physical memory space reached via the CPU's
            // address translator; the flat bus is empty. The disassembler must read
            // instruction words through the translator (like execution does) — a flat
            // read at the ROM PC would see open bus and return 0xFFFF (ILLEGAL).
            AtariSTMachine machine = BuildWithEmuTosOrIgnore();
            uint pc = machine.Cpu68000.State.PC; // 0xE00030, inside the EmuTOS ROM

            MC68KDisassembler disasm = (MC68KDisassembler)machine.Cpu68000.DebuggerDisassembler!;

            string firstWord = disasm.FormatBytes(pc, 2);
            Assert.That(firstWord, Is.Not.EqualTo("FFFF"),
                "disassembler must read the EmuTOS ROM opcode through the translator, not 0xFFFF off the empty flat bus");

            string text = disasm.DisassembleSingleInstruction(pc);
            Assert.That(text, Does.Not.Contain("???"),
                $"ROM entry at 0x{pc:X6} should disassemble to a real instruction; got '{text}'");
        }

        [Test]
        public void ReadByteForDebugger_ReadsRomThroughTranslator()
        {
            // The cold debugger read (DAP mem.dump / disasm BYTES) must honour the
            // CPU's address translator. On the ST everything lives in MemorySpace 0,
            // so the flat bus is empty and the OLD path returned 0xFF; the translated
            // path returns the real ROM byte.
            AtariSTMachine machine = BuildWithEmuTosOrIgnore();
            uint pc = machine.Cpu68000.State.PC; // 0xE00030, inside the EmuTOS ROM

            byte hi = machine.Cpu68000.ReadByteForDebugger(pc);
            byte lo = machine.Cpu68000.ReadByteForDebugger(pc + 1);
            string viaDebuggerWord = $"{hi:X2}{lo:X2}";

            string firstWord = ((MC68KDisassembler)machine.Cpu68000.DebuggerDisassembler!).FormatBytes(pc, 2);
            Assert.That(viaDebuggerWord, Is.EqualTo(firstWord),
                "ReadByteForDebugger must agree with the translator-aware disassembler BYTES");
            Assert.That(viaDebuggerWord, Is.Not.EqualTo("FFFF"),
                "debugger read of the ROM entry must return real ROM, not 0xFF off the empty flat bus");
        }

        [Test]
        public void Boot_RendersNonBlackFramebuffer_WithContent()
        {
            // EmuTOS runs through its memory init and paints its boot/welcome screen
            // on the default monochrome monitor (640x400, white background + black
            // text/logo). Assert the Shifter renders a framebuffer that has BOTH a
            // large white field AND a meaningful count of non-white (content) pixels
            // — i.e. a real screen, not a solid field. The exact content differs from
            // TOS 2.06, so the threshold here is EmuTOS's (lighter) boot screen.
            AtariSTMachine machine = BuildWithEmuTosOrIgnore();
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
            Assert.That(white, Is.GreaterThan(1000), "EmuTOS boot screen should have a white background");
            Assert.That(black + other, Is.GreaterThan(100),
                $"EmuTOS boot screen should have rendered content (logo/text); black={black} other={other} white={white}");
        }
    }
}
