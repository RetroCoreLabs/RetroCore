//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Extended boot verification for <see cref="Dragon64Machine"/> — the
    /// short smoke tests only prove construction and a handful of instructions
    /// retire. This fixture runs the machine long enough to catch the classic
    /// "CPU wandered into BASIC keyword table" regression that appears when
    /// the IC17 ROM is wrong (the code once carried a duplicate of IC18 under the IC17
    /// name — the ic17 ROM slot must hold the genuine IC17) or IC18 isn't mapped at $C000 when the reset vector
    /// ($C000) sends PC there.
    /// </summary>
    [TestFixture]
    [Category("Dragon64")]
    [Category("Boot")]
    [Category("Extended")]
    public class Dragon64ExtendedBootTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        [Test]
        public void Ic18IsHidden_AtC000_OnPowerOn()
        {
            // Power-on: PIA1 DDR = 0 → PB2 as input with external pull-up →
            // 32K-compat mode (IC17 at $8000-$BFFF, cart slot at $C000-$FEFF).
            // IC18 only comes into view once BASIC sets DDR bit 2 = OUTPUT
            // and writes PB2 = 0. At reset $C000 therefore reads from the
            // underlying (empty cartridge / RAM) region, not IC18.
            Dragon64Machine machine = new Dragon64Machine();
            byte firstByte = machine.Bus.ReadMemory(0xC000);
            byte[] ic18 = RetroCore.Testing.TestRoms.Bytes(typeof(Dragon64Machine), "ic18");
            Assert.That(firstByte, Is.Not.EqualTo(ic18[0]),
                "At power-on, $C000 must NOT read from IC18 — IC18 bank is hidden until PB2 flip.");
        }

        [Test]
        public void Ic17_At8000_UsesGenuineIC17AltRom()
        {
            // The code once carried an IC18 duplicate under the IC17 name. Verify the machine
            // maps the genuine IC17 (the ic17 ROM slot) by comparing first bytes.
            byte[] ic17 = RetroCore.Testing.TestRoms.Bytes(typeof(Dragon64Machine), "ic17");
            Dragon64Machine machine = new Dragon64Machine();
            for (int i = 0; i < 16; i++)
            {
                byte busByte = machine.Bus.ReadMemory((uint)(0x8000 + i));
                Assert.That(busByte, Is.EqualTo(ic17[i]),
                    $"$8000+{i} must read from the ic17 ROM (the real IC17), not an IC18 duplicate.");
            }
        }

        [Test]
        public void BootRun_LargeBatchRun_MakesSteadyProgress()
        {
            // Dragon 64's 64K-mode boot intentionally relocates BASIC from IC18
            // ROM into RAM and continues running from RAM — so a "PC must be
            // in ROM" assertion is wrong. The right invariant is "instructions
            // keep advancing and frames keep rendering" regardless of where PC
            // ends up. Run in realistic runner-sized batches (17K instructions
            // per frame, matching GraphicsMachineRunner) so timing-sensitive
            // code in IC18 gets the interrupt-cadence it expects.
            Dragon64Machine machine = new Dragon64Machine();

            long totalInstructions = 0;
            for (int frame = 0; frame < 60; frame++)
            {
                long retired = machine.Run(17_000);
                totalInstructions += retired;
                Assert.That(retired, Is.GreaterThan(0), $"Run() stopped retiring instructions at frame {frame}.");
            }

            // 60 frames × 17K ≈ 1M instructions; VDG should have rendered a pile
            // of frames.  No PC assertion — in 64K mode PC is legitimately in RAM.
            Assert.That(totalInstructions, Is.GreaterThan(1_000_000));
            Assert.That(machine.Vdg.GetDisplayStatistics().FrameCount, Is.GreaterThan(20),
                "VDG frame counter must keep ticking during the 60-frame run — stuck / crashed CPU won't reach 20 frames.");
        }

        [Test]
        public void BootRun_VdgRendersAtLeastOneFrame()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Run(maxInstructions: 100_000);

            long frames = machine.Vdg.GetDisplayStatistics().FrameCount;
            Assert.That(frames, Is.GreaterThan(0),
                "After 100 000 CPU instructions the VDG must have rendered at least one frame.");
        }

        [Test]
        public void Ic17AltResetVector_PointsInsideIC17_Not_IC18()
        {
            // IC17's reset vector ($B3B4 actual) points into IC17's
            // own code — 32K-compat BASIC init. (An earlier assumption was
            // that it pointed to $C000 / IC18; that was from reading the
            // WRONG array (then misnamed dragon64ic17, since deleted) which was a duplicate of IC18 and had
            // IC18's reset vector in its tail.)
            byte[] ic17 = RetroCore.Testing.TestRoms.Bytes(typeof(Dragon64Machine), "ic17");
            byte vecHi = ic17[ic17.Length - 2];
            byte vecLo = ic17[ic17.Length - 1];
            ushort resetVector = (ushort)((vecHi << 8) | vecLo);
            Assert.That(resetVector, Is.GreaterThanOrEqualTo(0x8000).And.LessThanOrEqualTo(0xBFFF),
                $"IC17 reset vector ${resetVector:X4} must be inside IC17's own code range ($8000-$BFFF).");
        }

        [Test]
        public void Diagnostic_VectorTable_Dragon64()
        {
            // Dump what the Dragon 64 ROM puts into $FFF0-$FFFF.
            Dragon64Machine machine = new Dragon64Machine();
            TestContext.Out.WriteLine("Dragon 64 vector table (from IC17 mirror):");
            TestContext.Out.WriteLine($"  $FFF2 SWI3: ${machine.Bus.ReadMemory(0xFFF2):X2}{machine.Bus.ReadMemory(0xFFF3):X2}");
            TestContext.Out.WriteLine($"  $FFF4 SWI2: ${machine.Bus.ReadMemory(0xFFF4):X2}{machine.Bus.ReadMemory(0xFFF5):X2}");
            TestContext.Out.WriteLine($"  $FFF6 FIRQ: ${machine.Bus.ReadMemory(0xFFF6):X2}{machine.Bus.ReadMemory(0xFFF7):X2}");
            TestContext.Out.WriteLine($"  $FFF8 IRQ : ${machine.Bus.ReadMemory(0xFFF8):X2}{machine.Bus.ReadMemory(0xFFF9):X2}");
            TestContext.Out.WriteLine($"  $FFFA SWI : ${machine.Bus.ReadMemory(0xFFFA):X2}{machine.Bus.ReadMemory(0xFFFB):X2}");
            TestContext.Out.WriteLine($"  $FFFC NMI : ${machine.Bus.ReadMemory(0xFFFC):X2}{machine.Bus.ReadMemory(0xFFFD):X2}");
            TestContext.Out.WriteLine($"  $FFFE RST : ${machine.Bus.ReadMemory(0xFFFE):X2}{machine.Bus.ReadMemory(0xFFFF):X2}");
            Assert.Pass();
        }

        [Test]
        public void Diagnostic_VectorTable_Dragon32()
        {
            // Dump Dragon 32's vector table for comparison.
            Dragon32Machine machine = new Dragon32Machine();
            TestContext.Out.WriteLine("Dragon 32 vector table:");
            TestContext.Out.WriteLine($"  $FFF2 SWI3: ${machine.Bus.ReadMemory(0xFFF2):X2}{machine.Bus.ReadMemory(0xFFF3):X2}");
            TestContext.Out.WriteLine($"  $FFF4 SWI2: ${machine.Bus.ReadMemory(0xFFF4):X2}{machine.Bus.ReadMemory(0xFFF5):X2}");
            TestContext.Out.WriteLine($"  $FFF6 FIRQ: ${machine.Bus.ReadMemory(0xFFF6):X2}{machine.Bus.ReadMemory(0xFFF7):X2}");
            TestContext.Out.WriteLine($"  $FFF8 IRQ : ${machine.Bus.ReadMemory(0xFFF8):X2}{machine.Bus.ReadMemory(0xFFF9):X2}");
            TestContext.Out.WriteLine($"  $FFFA SWI : ${machine.Bus.ReadMemory(0xFFFA):X2}{machine.Bus.ReadMemory(0xFFFB):X2}");
            TestContext.Out.WriteLine($"  $FFFC NMI : ${machine.Bus.ReadMemory(0xFFFC):X2}{machine.Bus.ReadMemory(0xFFFD):X2}");
            TestContext.Out.WriteLine($"  $FFFE RST : ${machine.Bus.ReadMemory(0xFFFE):X2}{machine.Bus.ReadMemory(0xFFFF):X2}");
            Assert.Pass();
        }

        [Test]
        public void Diagnostic_Dragon32_PcAfterRun()
        {
            // Same trajectory diagnostic for Dragon 32 — for comparison
            // with Dragon 64. Dragon 32 boots fine so its PC should stay
            // in ROM ($8000+) throughout.
            Dragon32Machine machine = new Dragon32Machine();
            uint pcAfterReset = machine.Cpu6809.Registers.PC;
            machine.Run(1000);
            uint pcAfter1k = machine.Cpu6809.Registers.PC;
            machine.Run(9_000);
            uint pcAfter10k = machine.Cpu6809.Registers.PC;
            machine.Run(40_000);
            uint pcAfter50k = machine.Cpu6809.Registers.PC;

            TestContext.Out.WriteLine($"Dragon 32 PC trajectory:");
            TestContext.Out.WriteLine($"  After Reset:    ${pcAfterReset:X4}");
            TestContext.Out.WriteLine($"  After 1K inst:  ${pcAfter1k:X4}");
            TestContext.Out.WriteLine($"  After 10K inst: ${pcAfter10k:X4}");
            TestContext.Out.WriteLine($"  After 50K inst: ${pcAfter50k:X4}");
            Assert.Pass();
        }

        [Test]
        public void Diagnostic_Dragon64_VideoRamAfterRun()
        {
            // Dragon 64 BASIC's screen-clear writes 0x60 (inverted space) to
            // $0400-$05FF during init, then stamps the banner on top. If the
            // screen is stuck on 0x00 (@ glyph) after a long run, BASIC's
            // init never reached the screen-clear step — the machine is hung
            // inside IC18's early init.
            Dragon64Machine machine = new Dragon64Machine();
            machine.Run(maxInstructions: 17_000 * 60); // 60 frames ~ 1 sec

            int zeros = 0;
            int spaces = 0;  // 0x60 = blank / inverted space
            int other = 0;
            byte firstNonZero = 0;
            int firstNonZeroOffset = -1;
            for (uint addr = 0x0400; addr <= 0x05FF; addr++)
            {
                byte b = machine.Bus.ReadMemory(addr);
                if (b == 0x00) zeros++;
                else if (b == 0x60) spaces++;
                else { other++; if (firstNonZeroOffset < 0) { firstNonZero = b; firstNonZeroOffset = (int)(addr - 0x0400); } }
            }
            TestContext.Out.WriteLine($"Dragon 64 video RAM $0400-$05FF after 60 frames:");
            TestContext.Out.WriteLine($"  bytes = 0x00 ({"@".ToString()}): {zeros} / 512");
            TestContext.Out.WriteLine($"  bytes = 0x60 (blank):          {spaces} / 512");
            TestContext.Out.WriteLine($"  other bytes:                    {other} / 512");
            if (firstNonZeroOffset >= 0)
                TestContext.Out.WriteLine($"  first non-zero/non-blank byte:  ${firstNonZero:X2} at $0{(0x0400 + firstNonZeroOffset):X3}");
            Assert.Pass();
        }

        [Test]
        public void Diagnostic_Banner_Dragon32_vs_Dragon64()
        {
            // Decode the 32×16 alphanumeric screen buffer at $0400-$05FF for
            // both machines and print it side-by-side. This is how we tell
            // which firmware is running — the IC17 Dragon 64 BASIC stamps a
            // "(C) 1983 DRAGON DATA LTD" banner (or similar D64-specific
            // string) whereas Dragon 32 says "(C) 1982 ...".
            Dragon32Machine d32 = new Dragon32Machine();
            d32.Run(maxInstructions: 17_000 * 60);

            Dragon64Machine d64 = new Dragon64Machine();
            d64.Run(maxInstructions: 17_000 * 60);

            TestContext.Out.WriteLine("Dragon 32 screen:");
            DumpScreen(d32.Bus);
            TestContext.Out.WriteLine("Dragon 64 screen:");
            DumpScreen(d64.Bus);
            Assert.Pass();
        }

        private static void DumpScreen(RetroCore.Abstractions.ISystemBus bus)
        {
            // MC6847 alphanumeric glyphs: top two bits select the character
            // half (0 = inverse uppercase, 1 = normal uppercase) and the
            // lower 6 bits are ASCII-ish (0x00 = '@' inverse, 0x20 = ' '
            // inverse, 0x40 = '@' normal, 0x60 = ' ' normal, etc.).
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int row = 0; row < 16; row++)
            {
                sb.Clear();
                sb.Append("  | ");
                for (int col = 0; col < 32; col++)
                {
                    byte b = bus.ReadMemory((uint)(0x0400 + row * 32 + col));
                    // Strip the inverse bit: bits 0-5 hold the character code.
                    int code = b & 0x3F;
                    char ch = code < 0x20
                        ? (char)('@' + code)            // 0x00-0x1F → @ABCDE…_
                        : (char)(' ' + (code - 0x20)); // 0x20-0x3F → space, !, ", #, 0-9, :;<=>?
                    if (ch < 0x20 || ch > 0x7E) ch = '.';
                    sb.Append(ch);
                }
                sb.Append(" |");
                TestContext.Out.WriteLine(sb.ToString());
            }
        }

        [Test]
        public void Diagnostic_Acia_ShowsDragon64Identity()
        {
            // The ACIA at $FF04-$FF07 only exists on Dragon 64. On a Dragon 32
            // the same addresses mirror the PIA0 block ($FF00-$FF03 repeats).
            // A clean probe: write/read the ACIA control register — on D64
            // the status/control register pair responds, on D32 it is just a
            // PIA0 mirror.
            Dragon32Machine d32 = new Dragon32Machine();
            Dragon64Machine d64 = new Dragon64Machine();

            byte d32_ff04 = d32.Bus.ReadMemory(0xFF04);
            byte d32_ff00 = d32.Bus.ReadMemory(0xFF00);
            byte d64_ff04 = d64.Bus.ReadMemory(0xFF04);

            TestContext.Out.WriteLine($"Dragon 32 $FF00 (PIA0-A): ${d32_ff00:X2}");
            TestContext.Out.WriteLine($"Dragon 32 $FF04 (mirror): ${d32_ff04:X2}   (same as $FF00 — no ACIA)");
            TestContext.Out.WriteLine($"Dragon 64 $FF04 (ACIA):   ${d64_ff04:X2}   (MC6850 status register)");
            Assert.Pass();
        }

        [Test]
        public void Diagnostic_Dragon64_PiaStateAfterRun()
        {
            // Dump PIA0/PIA1 register values after a realistic run. Dragon 64
            // probes PIA1 Port B bit 2 as a RAM-size sense input (0 = 32 KB,
            // 1 = 64 KB) — if BASIC reads the wrong value it takes the 32 KB
            // path and the 64 KB init sequence never runs.
            Dragon64Machine machine = new Dragon64Machine();
            machine.Run(maxInstructions: 17_000 * 60);

            TestContext.Out.WriteLine($"Dragon 64 PIA state after 60 frames:");
            TestContext.Out.WriteLine($"  $FF00 PIA0-A data:    ${machine.Bus.ReadMemory(0xFF00):X2}");
            TestContext.Out.WriteLine($"  $FF01 PIA0-A ctrl:    ${machine.Bus.ReadMemory(0xFF01):X2}");
            TestContext.Out.WriteLine($"  $FF02 PIA0-B data:    ${machine.Bus.ReadMemory(0xFF02):X2}");
            TestContext.Out.WriteLine($"  $FF03 PIA0-B ctrl:    ${machine.Bus.ReadMemory(0xFF03):X2}");
            TestContext.Out.WriteLine($"  $FF20 PIA1-A data:    ${machine.Bus.ReadMemory(0xFF20):X2}");
            TestContext.Out.WriteLine($"  $FF21 PIA1-A ctrl:    ${machine.Bus.ReadMemory(0xFF21):X2}");
            TestContext.Out.WriteLine($"  $FF22 PIA1-B data:    ${machine.Bus.ReadMemory(0xFF22):X2}  (bit 2 = ROM select / RAM size sense)");
            TestContext.Out.WriteLine($"  $FF23 PIA1-B ctrl:    ${machine.Bus.ReadMemory(0xFF23):X2}");
            TestContext.Out.WriteLine($"  Rom32KModeActive:     {machine.Rom32KModeActive}");
            Assert.Pass();
        }

        [Test]
        public void Diagnostic_Dragon64_PcAfterRun()
        {
            // Diagnostic — prints PC at several points in a runner-sized
            // batch run. Dragon 64 boot: IC17 ($B3B4) → IC18 ($C000-$FEFF)
            // → eventually RAM ($0A10-ish, running BASIC from RAM in 64K mode).
            // PC landing in RAM after enough instructions is EXPECTED — it's
            // Dragon 64's post-boot state.
            Dragon64Machine machine = new Dragon64Machine();
            uint pcAfterReset = machine.Cpu6809.Registers.PC;

            machine.Run(maxInstructions: 17_000);   // 1 frame
            uint pcAfter1Frame = machine.Cpu6809.Registers.PC;

            machine.Run(maxInstructions: 17_000 * 29);  // 30 frames total
            uint pcAfter30Frames = machine.Cpu6809.Registers.PC;

            machine.Run(maxInstructions: 17_000 * 30);  // 60 frames total
            uint pcAfter60Frames = machine.Cpu6809.Registers.PC;

            TestContext.Out.WriteLine($"Dragon 64 PC trajectory (runner-sized batches):");
            TestContext.Out.WriteLine($"  After Reset:     ${pcAfterReset:X4}");
            TestContext.Out.WriteLine($"  After 1 frame:   ${pcAfter1Frame:X4}");
            TestContext.Out.WriteLine($"  After 30 frames: ${pcAfter30Frames:X4}");
            TestContext.Out.WriteLine($"  After 60 frames: ${pcAfter60Frames:X4}");
            TestContext.Out.WriteLine($"  VDG frames:      {machine.Vdg.GetDisplayStatistics().FrameCount}");
            TestContext.Out.WriteLine($"  TotalCycles:     {machine.Cpu.TotalCycles}");
            Assert.Pass();
        }
    }
}
