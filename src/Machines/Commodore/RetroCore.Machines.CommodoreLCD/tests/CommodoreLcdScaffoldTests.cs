//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Input;
using RetroCore.CPU.Base;
using RetroCore.Machines.CommodoreLCD.Roms;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Phase 0 scaffold validation: the package composes the canonical CPU + bus + machine
    /// stack, the embedded prototype ROM set has the expected geometry, and the run loop
    /// retires instructions without faulting. Boot to the BASIC banner is validated in later
    /// phases once the MMU (Phase 1) and LCD gate array (Phase 2) are in place.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdScaffoldTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        [Test]
        public void Construct_ParameterlessCtor_Succeeds()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            Assert.That(machine, Is.Not.Null);
            Assert.That(machine.Cpu65C02, Is.Not.Null, "CPU must be wired.");
            Assert.That(machine.Bus, Is.Not.Null, "Bus must be wired.");
        }

        [Test]
        public void InstalledRoms_HaveExpectedSizes()
        {
            // The ROMs are files in the machine's ROMs folder now, read through the ROM lookup.
            Assert.That(CommodoreLcdTestRoms.KernalU102.Length, Is.EqualTo(CommodoreLcdRoms.ApplicationRomSize));
            Assert.That(CommodoreLcdTestRoms.ApplicationsU103.Length, Is.EqualTo(CommodoreLcdRoms.ApplicationRomSize));
            Assert.That(CommodoreLcdTestRoms.WordProcessorU104.Length, Is.EqualTo(CommodoreLcdRoms.ApplicationRomSize));
            Assert.That(CommodoreLcdTestRoms.SpreadsheetU105.Length, Is.EqualTo(CommodoreLcdRoms.ApplicationRomSize));
            Assert.That(CommodoreLcdTestRoms.CharacterRomU16.Length, Is.EqualTo(CommodoreLcdRoms.CharacterRomSize));
        }

        [Test]
        public void ColdInit_ReachesFormat_ViaKeyboardForceFormat()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            // On a fresh (no-NVRAM) cold start the keyboard reports the CBM+SHIFT+STOP combo, so the
            // KERNAL's L8582 check (MODKEY == $15) must branch to the format routine at $87C5
            // ("ESTABLISHING SYSTEM PARAMETERS"). Single-step until we observe that PC — proof the
            // keyboard's modifier read reaches the guest correctly.
            const uint FormatEntry = 0x87C5;
            bool reached = false;
            for (int i = 0; i < 500_000 && !reached; i++)
            {
                if (machine.Cpu65C02.Registers.PC == FormatEntry) reached = true;
                machine.Run(1);
            }
            Assert.That(reached, Is.True, "Cold init must reach the V1541 format ($87C5) via the force-format combo.");
        }

        [Test]
        public void BootToApp_Basic_LaunchesBasicAndRunsATypedLine()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // Pin the RTC to a fixed instant so the boot is deterministic. Otherwise the MSM58321
            // feeds the picker/BASIC the live DateTime.Now, whose digits make the KERNAL's clock
            // rendering take a wall-clock-dependent number of cycles each run — that jitters the
            // keyboard-scan phase and intermittently drops a pasted character ("?3+4" → no "7").
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));

            // Fresh-launch BASIC via the KERNAL's own menu launch routines.
            machine.BootToApp(CommodoreLcdApp.Basic);

            // The launch must have brought up BASIC's READY prompt — its banner is in screen RAM.
            Assert.That(ScreenContains(machine, "COMMODORE LCD BASIC"), Is.True, "BootToApp(Basic) must launch BASIC (banner in screen RAM).");
            Assert.That(ScreenContains(machine, "READY"), Is.True, "BASIC must be at its READY prompt.");

            // Type a BASIC line and RETURN — it must EXECUTE: "?3+4" prints "7".
            string typed = "?3+4\r";
            for (int i = 0; i < typed.Length; i++)
                machine.Keyboard.QueueChar(typed[i]);
            for (int t = 0; t < 120 && machine.Keyboard.QueuedCount > 0; t++)
                machine.Run(250_000);
            machine.Run(8_000_000);

            Assert.That(ScreenContains(machine, "7"), Is.True, "BASIC must execute the typed line and print the result 7.");
        }

        // True when the visible character page (decoded from CBM screen codes) contains the text.
        private static bool ScreenContains(CommodoreLcdMachine machine, string text)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int row = 0; row < 16; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    char ch = c == 0x20 ? ' '
                        : (c >= 0x01 && c <= 0x1A) ? (char)('A' + c - 1)
                        : (c >= 0x30 && c <= 0x3F) ? (char)c
                        : (c >= 32 && c < 127) ? (char)c : ' ';
                    sb.Append(ch);
                }
                sb.Append('\n');
            }
            return sb.ToString().Contains(text);
        }

        [Test]
        public void TypedText_DecodesWithoutGarble_AcrossMatrixRows()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // Deterministic RTC so the paste/scan timing doesn't jitter run-to-run (see BootToApp test).
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);
            machine.Run(20_000_000); // settle at the application's input loop

            // Type two letters that sit on DIFFERENT matrix rows (I = col4/row1, N = col4/row7). The
            // serial-scan shift alignment bug decoded the row-7 key one column out (N read as R), so
            // "in" came out "ir". With the SL-triggered shift reset the column is read correctly.
            string typed = "in";
            for (int i = 0; i < typed.Length; i++)
                machine.Keyboard.QueueChar(typed[i]);
            for (int t = 0; t < 60 && machine.Keyboard.QueuedCount > 0; t++)
                machine.Run(300_000);
            machine.Run(4_000_000);

            // The echoed line must contain the screen codes for I ($09) then N ($0E) adjacent — not
            // I then R ($12). Scan the visible page at the live scroll base.
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            bool foundIn = false;
            for (int row = 0; row < 16 && !foundIn; row++)
            {
                for (int col = 0; col < 79; col++)
                {
                    int p = (scanBase + row * 128 + col) & (ram.Length - 1);
                    if ((ram[p] & 0x7F) == 0x09 && (ram[(p + 1) & (ram.Length - 1)] & 0x7F) == 0x0E)
                    {
                        foundIn = true;
                        break;
                    }
                }
            }
            Assert.That(foundIn, Is.True, "Typed \"in\" must decode as I,N (screen codes $09,$0E) — proving the cross-row serial-scan decode is correct.");
        }

        [Test]
        public void Reset_LandsPcInKernalRom()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            // The MMU maps KERNAL at the top of the CPU window, so the reset vector at $FFFC/$FFFD
            // must point into the ROM-backed region (not $0000 zero-page).
            uint pc = machine.Cpu65C02.Registers.PC;
            Assert.That(pc, Is.GreaterThanOrEqualTo(0x1000), $"Reset PC should be in a ROM-mapped region, was ${pc:X4}.");
        }

        [Test]
        public void Boot_DrivesKeyboardScan_AndConsumesInput()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(8_000_000); // boot to an interactive state

            // The KERNAL must be actively scanning the keyboard over the VIA shift register, and a
            // queued character must be drip-fed and read (consumed) — proves end-to-end interactivity.
            Assert.That(machine.Keyboard.DbgSlPulses, Is.GreaterThan(50), "KERNAL must be scanning the keyboard.");
            Assert.That(machine.Keyboard.DbgShiftBits, Is.GreaterThan(50), "Keyboard bytes must clock through the VIA SR.");

            // Press a key and confirm the KERNAL actually decodes it into its KEYD ring buffer — the
            // write pointer at $03F7 advances. This is end-to-end proof the keyboard reaches the guest,
            // not merely that the matrix was scanned.
            //
            // The key is held only until the KERNAL has taken it once, then released, the way a person
            // taps a key. Holding it for a fixed long time lets the KERNAL's auto-repeat fill the small
            // ring until the write pointer wraps back round to where it started, and the check then
            // depends on where in the repeat the hold happened to end.
            byte writePtrBefore = machine.Mmu.Ram[0x03F7];
            machine.Keyboard.KeyDown(HostKey.A);
            for (int t = 0; t < 200 && machine.Mmu.Ram[0x03F7] == writePtrBefore; t++)
                machine.Run(10_000);
            machine.Keyboard.KeyUp(HostKey.A);
            byte writePtrTaken = machine.Mmu.Ram[0x03F7];
            Assert.That(writePtrTaken, Is.Not.EqualTo(writePtrBefore), "A pressed key must be decoded into the KEYD buffer.");

            // After the release no further copy of the key may arrive: one tap, one key.
            machine.Run(1_000_000);
            Assert.That(machine.Mmu.Ram[0x03F7], Is.EqualTo(writePtrTaken), "A released key must not repeat.");
        }

        [Test]
        public void Run_ExecutesKernalCode_WithoutFaulting()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            // With the real MMU + KERNAL ROM the CPU executes genuine KERNAL startup code. The VIAs
            // are not attached yet (Phase 3), so the boot can't complete — but it must run without
            // faulting/halting and retire many instructions.
            long executed = machine.Run(20000);

            Assert.That(executed, Is.GreaterThan(0), "The run loop must retire instructions.");
            Assert.That(machine.Cpu65C02.StopMode, Is.EqualTo(StopMode.NONE), "The CPU must not have latched a halt.");
        }
    }
}
