//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Reflection;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Diagnostic test that does NOT just check VRAM bytes — it walks the
    /// full chain a real SDL3 host has to traverse to actually display
    /// pixels:
    /// <list type="number">
    ///   <item><description>boot reaches the OBP banner (serial captured)</description></item>
    ///   <item><description>cgthree's <c>VideoEnabled</c> is still true (S4 register not zeroed)</description></item>
    ///   <item><description>VRAM has more than 0 non-zero bytes (OpenBIOS painted)</description></item>
    ///   <item><description>CMAP got reprogrammed away from the grayscale default (OpenBIOS set real colours)</description></item>
    ///   <item><description><c>Tick()</c> has fired at least once (frame counter advanced) — the SDL3 host gates rendering on <c>HasNewFrame</c>, which is set by <c>Tick</c></description></item>
    ///   <item><description><c>GetDisplayBuffer()</c> returns an ARGB buffer with non-black pixels — what SDL3 actually reads</description></item>
    /// </list>
    /// Each step is asserted separately so a failure pinpoints WHICH link
    /// of the chain is broken. The serial port output is dumped in the
    /// test message so we can see what OpenBIOS reported about the display.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Fails (it used to fall Inconclusive, which hid the gap) when the host does not have
    /// both PROM and FCode ROM in <c>%MyDocuments%\RetroCore\Machines\Sun4m\</c>.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Sun4mDisplayDiagnosticTests
    {
        [Test]
        public void SS5_FullDisplayChain_FromBootToHostFramebuffer()
        {
            string root = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Sun4m");
            string promPath = Path.Combine(root, "ROMs", "openbios-sparc32");
            string fcodePath = Path.Combine(root, "Fcode", "QEMU,cgthree.bin");
            if (!File.Exists(promPath) || !File.Exists(fcodePath))
            {
                Assert.Fail($"Need both PROM (ROMs/openbios-sparc32) and FCode ROM (Fcode/QEMU,cgthree.bin) under {root}.");
                return;
            }

            Sun4mMachine machine = new Sun4mMachine("openbios", File.ReadAllBytes(promPath), File.ReadAllBytes(fcodePath));
            // TLB on: verify the writes-bypass-TLB fix lets graphics boot
            // complete cleanly. With reads via TLB + writes via walker,
            // the Modified bit stays consistent between cached entries
            // and physical PTEs.
            machine.Mmu.TlbEnabled = true;

            System.Text.StringBuilder ttya = new System.Text.StringBuilder();
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if (b >= 0x20 && b < 0x7F) ttya.Append((char)b);
                else if (b == (byte)'\n' || b == (byte)'\r' || b == (byte)'\t') ttya.Append((char)b);
                else ttya.Append($"\\x{b:X2}");
            };

            // Grab the cgthree via the IGraphicsMachine interface — the same
            // way the SDL3 host obtains it.
            IDisplayChip display = ((IGraphicsMachine)machine).Display;
            SunCgThree? cg3 = display as SunCgThree;
            Assert.That(cg3, Is.Not.Null, "Sun4mMachine.Display must be SunCgThree");

            // Snapshot the CMAP and frame counter BEFORE boot so we can see
            // what OpenBIOS changed.
            DisplayStatistics statsBeforeBoot = cg3!.GetDisplayStatistics();
            byte[] cmapRBefore = ReadCmap(cg3, RedShift);
            byte[] cmapGBefore = ReadCmap(cg3, GreenShift);
            byte[] cmapBBefore = ReadCmap(cg3, BlueShift);

            machine.Reset();

            // Boot. 2B is what we use elsewhere — same budget as the OBP
            // prompt baseline.
            // Ring-buffer trap tracker. Detects trap entries by watching
            // TBR.TT change between steps — each new trap writes a fresh
            // TT into bits 11:4. The last 64 traps are dumped on halt so
            // we can see the chain that led to the unhandled exception
            // (the FIRST trap is the real bug — every later one is just
            // bug -> printk -> something faulting inside bug's diagnostics).
            const int TrapHistorySize = 64;
            (long instr, uint faultPc, uint tt, uint fav)[] trapHistory = new (long, uint, uint, uint)[TrapHistorySize];
            int trapHead = 0;
            int trapCount = 0;
            uint lastTbrTt = (machine.Sparc.State.TBR >> 4) & 0xFFu;
            uint prevPc = machine.Sparc.State.PC;

            const int InstructionBudget = 2_000_000_000;
            int executed = 0;
            for (int i = 0; i < InstructionBudget; i++)
            {
                if (machine.Sparc.State.HaltedFlag != 0) break;
                machine.Step();
                executed++;

                // Trap detection: TBR.TT changes when a new trap enters.
                // prevPc captures the PC of the instruction that JUST executed
                // before this Step — that's the faulting PC (the trap fired
                // on its data access). Now Step has moved PC to the trap
                // vector, so prevPc has the value we want.
                uint currentTt = (machine.Sparc.State.TBR >> 4) & 0xFFu;
                if (currentTt != lastTbrTt)
                {
                    trapHistory[trapHead] = (executed, prevPc, currentTt, machine.Mmu.FaultAddress);
                    trapHead = (trapHead + 1) % TrapHistorySize;
                    if (trapCount < TrapHistorySize) trapCount++;
                    lastTbrTt = currentTt;
                }
                prevPc = machine.Sparc.State.PC;
            }

            // ── Step 1: serial output ─────────────────────────────────
            TestContext.Out.WriteLine($"[display-diag] {executed:N0} instr retired, final PC 0x{machine.Sparc.State.PC:X8}");
            if (machine.Sparc.State.HaltedFlag != 0)
            {
                // Capture trap state so we can see WHY the CPU halted.
                // HaltedFlag is set by ExceptionHandling.Trap32 when a
                // trap fires with PSR_ET already cleared (double-fault),
                // or by RETT.cs when RETT runs in error mode (S=0, ET=0).
                // PSR.ET / .S + TBR.TT tell which path was taken.
                uint psr = machine.Sparc.State.PSR;
                uint tbr = machine.Sparc.State.TBR;
                TestContext.Out.WriteLine(
                    $"[display-diag] HALTED. PSR=0x{psr:X8} (ET={(psr & 0x20) != 0}, S={(psr & 0x80) != 0}, " +
                    $"PIL={(psr >> 8) & 0xF}, CWP={psr & 0x1F}) TBR=0x{tbr:X8} " +
                    $"(base=0x{tbr & 0xFFFFF000:X8}, TT=0x{(tbr >> 4) & 0xFF:X2}) " +
                    $"NPC=0x{machine.Sparc.State.NPC:X8}");

                // SRMMU fault registers — the walker sets these when it
                // returns a PageFault. FaultAddress = VA that triggered;
                // FaultStatus encodes which level (L0/L1/L2/L3) failed
                // and which access type.
                //   bits 17:10 EBE   (external bus error — n/a here)
                //   bits  9:8  Level (0..3 — page-table level where fault hit)
                //   bits  6:5  AT    (access type: 0 LD, 1 ST, 2 IF, 3 atomic)
                //   bit     7  FT    (fault type — page fault, etc.)
                //   bits  4:2  P     (privilege)
                //   bit     1  OW    (overwrite)
                //   bit     0  FAV   (fault address valid)
                uint fsr = machine.Mmu.FaultStatus;
                uint fav = machine.Mmu.FaultAddress;
                TestContext.Out.WriteLine(
                    $"[display-diag] SRMMU FSR=0x{fsr:X8} (Level={(fsr >> 8) & 0x3}) " +
                    $"FAV=0x{fav:X8}  (the VA that was unmapped — look this up in OpenBIOS's ofmem dictionary)");
                TestContext.Out.WriteLine(
                    $"[display-diag] TLB stats: hits={machine.Mmu.TlbHits:N0} misses={machine.Mmu.TlbMisses:N0} " +
                    $"explicit-flushes={machine.Mmu.TlbFlushes:N0} snoop-flushes={machine.Mmu.TlbSnoopFlushes:N0}");

                // Dump the trap history (oldest first). The FIRST trap is
                // usually the real bug — anything later is the dump-code
                // path re-trapping while ET=0.
                int dumpCount = trapCount;
                int startIdx = trapCount < TrapHistorySize ? 0 : trapHead;
                TestContext.Out.WriteLine($"[display-diag] Trap history (last {dumpCount} of total trap-TT changes):");
                for (int t = 0; t < dumpCount; t++)
                {
                    var rec = trapHistory[(startIdx + t) % TrapHistorySize];
                    TestContext.Out.WriteLine(
                        $"  #{t,3}  @instr {rec.instr,12:N0}  TT=0x{rec.tt:X2}  faultPC=0x{rec.faultPc:X8}  FAV=0x{rec.fav:X8}");
                }
            }
            TestContext.Out.WriteLine($"[display-diag] ttya ({ttya.Length} bytes):");
            TestContext.Out.WriteLine(ttya.ToString());
            TestContext.Out.WriteLine($"[display-diag] ----");

            // ── Step 2: video-enable bit ──────────────────────────────
            TestContext.Out.WriteLine($"[display-diag] cgthree.VideoEnabled = {cg3.VideoEnabled}");
            TestContext.Out.WriteLine($"[display-diag] cgthree.MasterControl = {cg3.MasterControl}");

            // ── Step 2a: fw_cfg vs chip dimensions ────────────────────
            // OpenBIOS reads FW_CFG_SUN4M_WIDTH/HEIGHT to size the display.
            // If fw_cfg disagrees with the chip's native resolution the
            // banner gets painted at the wrong stride -> visible garbage.
            int chipW = cg3.Capabilities.Width;
            int chipH = cg3.Capabilities.Height;
            int fwW = machine.FwCfg.GraphicWidth;
            int fwH = machine.FwCfg.GraphicHeight;
            int fwD = machine.FwCfg.GraphicDepth;
            TestContext.Out.WriteLine($"[display-diag] chip resolution:    {chipW}x{chipH}");
            TestContext.Out.WriteLine($"[display-diag] fw_cfg resolution:  {fwW}x{fwH}, depth={fwD}");
            // fw_cfg dimensions are constrained by the FCode ROM, not by
            // the chip. The cgthree FCode ROM hard-codes /cg3-off-fb=0xC0000
            // (1024x768x8) in openbios/drivers/cgthree.fs:82 — we MUST
            // feed dimensions whose product fits in 0xC0000 bytes or
            // OpenBIOS's video_fill_rect walks past the mapped VRAM
            // window and faults. So 1024x768x8 is the only legal value
            // with the shipped FCode ROM, even though our SunCgThree
            // silicon is wired for 1152x900x8 internally.
            Assert.That(fwD, Is.EqualTo(8), "FCode ROM only supports 8-bit depth.");
            Assert.That((long)fwW * fwH * (fwD / 8), Is.LessThanOrEqualTo(0xC0000),
                $"fw_cfg framebuffer size {fwW}*{fwH}*{fwD / 8} = {(long)fwW * fwH * (fwD / 8)} bytes " +
                $"exceeds the 0xC0000 (768 KB) window the cgthree FCode ROM maps. " +
                "video_fill_rect would walk past the mapped VRAM and trigger a data-access exception. " +
                "Lower fw_cfg dims OR replace the FCode ROM with one that maps a larger window.");

            // ── Step 3: VRAM contents ─────────────────────────────────
            IMemoryDevice vram = cg3.Vram;
            int nonZero = 0;
            uint firstNonZeroAddr = 0;
            byte firstNonZeroValue = 0;
            for (uint addr = vram.StartAddress; addr <= vram.EndAddress; addr++)
            {
                byte b = vram.ReadByte(addr);
                if (b != 0)
                {
                    if (nonZero == 0) { firstNonZeroAddr = addr; firstNonZeroValue = b; }
                    nonZero++;
                    if (nonZero >= 10000) break;
                }
            }
            TestContext.Out.WriteLine($"[display-diag] VRAM non-zero bytes (cap 10000) = {nonZero}");
            if (nonZero > 0)
            {
                TestContext.Out.WriteLine(
                    $"[display-diag] First non-zero byte: addr=0x{firstNonZeroAddr:X8} value=0x{firstNonZeroValue:X2}");
            }

            // ── Step 4: CMAP reprogramming ────────────────────────────
            byte[] cmapRAfter = ReadCmap(cg3, RedShift);
            byte[] cmapGAfter = ReadCmap(cg3, GreenShift);
            byte[] cmapBAfter = ReadCmap(cg3, BlueShift);
            int cmapChanged = 0;
            for (int i = 0; i < 256; i++)
            {
                if (cmapRAfter[i] != cmapRBefore[i]) cmapChanged++;
                if (cmapGAfter[i] != cmapGBefore[i]) cmapChanged++;
                if (cmapBAfter[i] != cmapBBefore[i]) cmapChanged++;
            }
            TestContext.Out.WriteLine($"[display-diag] CMAP entries changed by OpenBIOS: {cmapChanged} / 768");
            if (cmapChanged > 0)
            {
                TestContext.Out.WriteLine(
                    $"[display-diag] CMAP[0] before=({cmapRBefore[0]},{cmapGBefore[0]},{cmapBBefore[0]}) " +
                    $"after=({cmapRAfter[0]},{cmapGAfter[0]},{cmapBAfter[0]})");
                TestContext.Out.WriteLine(
                    $"[display-diag] CMAP[1] before=({cmapRBefore[1]},{cmapGBefore[1]},{cmapBBefore[1]}) " +
                    $"after=({cmapRAfter[1]},{cmapGAfter[1]},{cmapBAfter[1]})");
            }

            // ── Step 5: Tick() / FrameCount ────────────────────────────
            DisplayStatistics statsAfterBoot = cg3.GetDisplayStatistics();
            TestContext.Out.WriteLine(
                $"[display-diag] FrameCount: before={statsBeforeBoot.FrameCount} after={statsAfterBoot.FrameCount}");
            TestContext.Out.WriteLine(
                $"[display-diag] CurrentFPS: {statsAfterBoot.CurrentFPS}");

            // ── Step 6: host framebuffer (what SDL3 reads) ─────────────
            uint[]? hostBuf = cg3.GetDisplayBuffer();
            int hostNonBlack = 0;
            uint firstNonBlackARGB = 0;
            int firstNonBlackIdx = -1;
            if (hostBuf != null)
            {
                for (int i = 0; i < hostBuf.Length; i++)
                {
                    if ((hostBuf[i] & 0x00FFFFFFu) != 0)
                    {
                        if (firstNonBlackIdx < 0) { firstNonBlackIdx = i; firstNonBlackARGB = hostBuf[i]; }
                        hostNonBlack++;
                        if (hostNonBlack >= 10000) break;
                    }
                }
            }
            TestContext.Out.WriteLine($"[display-diag] Host buffer non-black pixels (cap 10000): {hostNonBlack}");
            if (hostNonBlack > 0)
            {
                TestContext.Out.WriteLine(
                    $"[display-diag] First non-black pixel: idx={firstNonBlackIdx} ARGB=0x{firstNonBlackARGB:X8}");
            }

            // ── Assertions — each isolates a different layer ───────────
            Assert.That(executed, Is.GreaterThan(0), "CPU executed");
            Assert.That(cg3.VideoEnabled, Is.True, "cgthree S4 VIDEO_ENABLE must stay set");
            Assert.That(nonZero, Is.GreaterThan(0),
                "OpenBIOS must paint pixels into VRAM. If 0: FCode ROM didn't execute or display not detected.");
            // CMAP change is informative, NOT a hard requirement — OpenBIOS may
            // leave the grayscale default and still paint with non-zero indices.
            Assert.That(statsAfterBoot.FrameCount, Is.GreaterThan(statsBeforeBoot.FrameCount),
                "cgthree.Tick() must fire at least once during boot. If FrameCount stays 0, the chip " +
                "isn't being scheduled — Sun4mMachine forgot to call RegisterDeviceByFrequency(cgthree, ...).");
            Assert.That(hostNonBlack, Is.GreaterThan(0),
                "GetDisplayBuffer() (what SDL3 reads) must have non-black pixels. If 0 but VRAM has " +
                "non-zero bytes: the CMAP entries at the painted VRAM indices map to black colour " +
                "(R=G=B=0). Check that OpenBIOS programmed sensible CMAP entries.");
            // The picture must show the colours OpenBIOS programs, not the chip's grey start-up
            // table. OpenBIOS writes pale yellow (255, 255, 204) into colour 0 and leaves its paper
            // at byte 0, so the first pixel is that yellow; its text is byte 0xFF, which it makes
            // black. A picture of white text on black, as the one saved here until 2027-01-01,
            // does not show these colours; why that one was drawn so is not known.
            Assert.That(hostBuf, Is.Not.Null, "the card hands out a picture");
            Assert.That(hostBuf![0] & 0x00FFFFFFu,
                Is.EqualTo(((uint)cmapRAfter[0] << RedShift) | ((uint)cmapGAfter[0] << GreenShift) | ((uint)cmapBAfter[0] << BlueShift)),
                "the paper (byte 0 in the picture memory) is drawn in colour 0 of the colour table as OpenBIOS left it");
            Assert.That((cmapRAfter[0], cmapGAfter[0], cmapBAfter[0]), Is.EqualTo(((byte)255, (byte)255, (byte)204)),
                "OpenBIOS programs colour 0 as pale yellow; the chip's start-up value is black");

            // A non-zero count passes on one stray pixel; the saved and measured frame does not.
            // OpenBIOS draws black text on pale yellow: its banner, "Trying disk" lines and the
            // "0 >" prompt are 3113 of 786432 pixels (0.40%, measured 2026-10-29 and 2027-01-01).
            // The measure counts every pixel that is not black, so with the yellow paper it is
            // far above its 0.2%; the two checks above are what tell a right picture from a wrong one.
            FrameProof.AssertShowsSomething(display, "SS5_FullDisplayChain", 0.002, screenshot: "ss5-openbios-boot");
        }

        // Where each colour part sits in a colour the Bt458 hands out (0xAARRGGBB).
        private const int RedShift = 16;
        private const int GreenShift = 8;
        private const int BlueShift = 0;

        /// <summary>
        /// One colour part (red, green or blue) of all 256 colours of the card's Bt458 colour chip
        /// (test-only diagnostic). The card keeps the chip in the private field <c>_dac</c>; the chip
        /// hands out its colours through <see cref="SunBt458.Argb"/>, the same table the card draws from.
        /// </summary>
        /// <param name="chip">The screen card.</param>
        /// <param name="shift">Which part: <see cref="RedShift"/>, <see cref="GreenShift"/> or <see cref="BlueShift"/>.</param>
        /// <returns>256 bytes, one per colour.</returns>
        private static byte[] ReadCmap(SunCgThree chip, int shift)
        {
            FieldInfo? field = typeof(SunCgThree).GetField("_dac", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) throw new InvalidOperationException("SunCgThree._dac not found");
            SunBt458 dac = (SunBt458)field.GetValue(chip)!;
            ReadOnlySpan<uint> colours = dac.Argb;
            byte[] part = new byte[colours.Length];
            for (int i = 0; i < colours.Length; i++)
            {
                part[i] = (byte)(colours[i] >> shift);
            }
            return part;
        }
    }
}
