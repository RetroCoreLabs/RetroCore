//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Boot-progress instrument for the SunOS 4.1.1 vmunix hang. Mounts the
    /// gitignored working-copy disk image, runs the PROM through autoboot
    /// past the bootblock load, and reports where execution stops -- by PC
    /// bucket, LED stage, ttya output, exception counts, and a tail of the
    /// most recently retired PCs. Always passes (it's a diagnostic, not a
    /// regression gate); skips when the image is absent.
    /// </summary>
    /// <remarks>
    /// <para>Port of the legacy <c>Sun3BootSequenceTests.Sun3Boot_FullProgressReport</c>
    /// from <c>Emulated.Tests/</c>, slimmed to the post-Enable=0xA8 territory.
    /// The legacy test stopped at the monitor prompt; this one continues with
    /// a real disk attached so we can see vmunix execution.</para>
    ///
    /// <para>vmunix sits at virtual <c>0x0E004000..0x0E143CD8</c> (per Ghidra
    /// load) and its <c>_start</c> assumes the PROM left a valid MMU
    /// segment-map low-mirror (sys/sun3/locore.s, lines 192-237). The first
    /// dozen instructions of vmunix run position-independent code that
    /// replicates segment-map entries via <c>movsb</c> through FC=3, then
    /// <c>jmp cont:l</c> jumps to the high-address virtual location. After
    /// that, PTEs for EEPROM/CLOCK/MEMERR/INTERREG/ECC get installed, BSS
    /// zeroed, stack set up, FPU probed, and finally <c>jsr _main</c> --
    /// none of which produces any output until inside <c>main()</c>'s
    /// <c>cpu_startup</c> calls <c>consinit</c>.</para>
    ///
    /// <para>Likely hang phases the diagnostic distinguishes:</para>
    /// <list type="bullet">
    ///   <item><description>PC stays in PROM range <c>0x0FEF0000..0x0FEFFFFF</c>
    ///   forever -- autoboot dispatch broken (we never even reach the bootblock).</description></item>
    ///   <item><description>PC oscillates in low RAM bootblock area
    ///   <c>0x00004000..0x00040000</c> -- bootblock can't load vmunix.</description></item>
    ///   <item><description>PC enters kernel-virtual range <c>0x0E000000..0x0E1FFFFF</c>
    ///   then exits (e.g. address error) -- locore.s relocation step failed.</description></item>
    ///   <item><description>PC stays in kernel-virtual range, exception counters
    ///   climbing -- kernel exception loop without proper handler.</description></item>
    ///   <item><description>PC stays in kernel-virtual range, no exceptions,
    ///   no ttya output -- kernel waiting for an MMIO that never asserts
    ///   (probably LANCE / RTC / SCSI device probe).</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public sealed class Sun3_60_SunosVmunixHangDiagnosticTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        /// <summary>How many CPU instructions to drive. 1.5B is roughly 30 s wall-clock at the new emulator's perf gate.</summary>
        private const long MaxInstructions = 1_500_000_000L;

        /// <summary>Batch size for the inner Run() loop. Matches Sun3Machine.Run's inner stride.</summary>
        private const int BatchSize = 4096;

        /// <summary>Size of the PC-history ring (tail of last-N retired PCs).</summary>
        private const int PcRingSize = 32;

        /// <summary>vmunix .text base per a.out load address (Ghidra: 0x0E004000).</summary>
        private const uint KernelVirtualLow = 0x0E000000u;
        /// <summary>vmunix end-of-bss virtual cap, padded for slop.</summary>
        private const uint KernelVirtualHigh = 0x0E200000u;
        /// <summary>PROM physical/virtual base.</summary>
        private const uint PromLow = 0x0FEF0000u;
        /// <summary>PROM end.</summary>
        private const uint PromHigh = 0x0FF00000u;

        [Test]
        public void Sun3_60_SunosVmunix_BootDiagnostic()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore(
                    "SunOS 4.1.1 disk image not present at " + imagePath
                    + " -- see reference_sun3_sunos_image memory entry for "
                    + "how to populate the working copy from the master.");
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            bool mounted = disk.Mounted;
            Assert.That(mounted, Is.True, "MountFile precondition.");

            machine.Reset();

            // ── PC-bucket counters ────────────────────────────────────────
            long countInProm = 0;        // 0x0FEF0000..0x0FEFFFFF (PROM)
            long countInKernel = 0;      // 0x0E000000..0x0E1FFFFF (vmunix)
            long countInLowRam = 0;      // 0x00000000..0x000FFFFF (bootblock / kernel-low pre-jmp)
            long countOther = 0;         // anything else (DVMA, FC=3 stragglers...)

            // ── LED progression ──────────────────────────────────────────
            byte lastLed = machine.DiagLed.Register;
            var ledHistory = new List<(long instr, byte led)>();
            ledHistory.Add((0, lastLed));

            // ── ttya output capture (PROM banner + any kernel printf) ────
            var ttyaBytes = new List<byte>(4096);
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if (ttyaBytes.Count < 8192) ttyaBytes.Add(b);
            };

            // ── PC history ring + halted/last-PC tracking ────────────────
            uint[] pcRing = new uint[PcRingSize];
            int pcRingIdx = 0;
            uint lastPc = machine.M68K.State.PC;
            uint prevPc = 0;
            long retired = 0;
            long stuckRunCount = 0;        // longest contiguous-same-PC stretch observed
            long stuckRunBest = 0;
            uint stuckRunPc = 0;
            string stopReason = "max instructions reached";
            bool sawSunosBanner = false;

            try
            {
                while (retired < MaxInstructions)
                {
                    int remaining = (int)(MaxInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;

                    if (thisBatch == 0) { stopReason = "Run() retired 0 instructions"; break; }
                    if (machine.M68K.State.HaltedFlag != 0) { stopReason = "CPU halted (double fault)"; break; }

                    uint pc = machine.M68K.State.PC;
                    if (pc >= PromLow && pc < PromHigh) countInProm += thisBatch;
                    else if (pc >= KernelVirtualLow && pc < KernelVirtualHigh) countInKernel += thisBatch;
                    else if (pc < 0x00100000u) countInLowRam += thisBatch;
                    else countOther += thisBatch;

                    // PC ring -- only push on change so the ring shows distinct PCs.
                    if (pc != lastPc)
                    {
                        pcRing[pcRingIdx] = pc;
                        pcRingIdx = (pcRingIdx + 1) % PcRingSize;

                        if (stuckRunCount > stuckRunBest)
                        {
                            stuckRunBest = stuckRunCount;
                            stuckRunPc = prevPc;
                        }
                        stuckRunCount = 0;
                    }
                    else
                    {
                        stuckRunCount += thisBatch;
                    }
                    prevPc = lastPc;
                    lastPc = pc;

                    // LED progression -- captures POST stages plus anything the
                    // kernel might poke (it does write the diag LED in locore.s
                    // via the LED pattern table during clock interrupts).
                    byte led = machine.DiagLed.Register;
                    if (led != lastLed)
                    {
                        ledHistory.Add((retired, led));
                        lastLed = led;
                    }

                    // Banner-detect: if ttya stream contains "SunOS" we've
                    // succeeded -- exit early so the test doesn't burn budget.
                    if (!sawSunosBanner && ttyaBytes.Count >= 5)
                    {
                        for (int i = 0; i + 4 < ttyaBytes.Count; i++)
                        {
                            if (ttyaBytes[i] == (byte)'S' && ttyaBytes[i + 1] == (byte)'u'
                                && ttyaBytes[i + 2] == (byte)'n' && ttyaBytes[i + 3] == (byte)'O'
                                && ttyaBytes[i + 4] == (byte)'S')
                            {
                                sawSunosBanner = true;
                                stopReason = "ttya emitted 'SunOS' banner";
                                break;
                            }
                        }
                        if (sawSunosBanner) break;
                    }
                }
            }
            catch (System.Exception ex)
            {
                stopReason = "exception: " + ex.GetType().Name + ": " + ex.Message;
            }

            if (stuckRunCount > stuckRunBest)
            {
                stuckRunBest = stuckRunCount;
                stuckRunPc = lastPc;
            }

            // ── Build diagnostic report ──────────────────────────────────
            StringBuilder sb = new StringBuilder(4096);
            sb.AppendLine();
            sb.AppendLine("================================================================");
            sb.AppendLine(" Sun-3/60 + SunOS 4.1.1 vmunix boot diagnostic");
            sb.AppendLine("================================================================");
            sb.AppendLine("  image path             : " + imagePath);
            sb.AppendLine("  instructions retired   : " + retired.ToString("N0") + " / " + MaxInstructions.ToString("N0"));
            sb.AppendLine("  stop reason            : " + stopReason);
            sb.AppendLine("  final PC               : 0x" + machine.M68K.State.PC.ToString("X8"));
            sb.AppendLine("  HaltedFlag             : " + machine.M68K.State.HaltedFlag);
            sb.AppendLine("  Enable register        : 0x" + machine.EnableRegister.Register.ToString("X2"));
            sb.AppendLine("  DiagLed                : 0x" + machine.DiagLed.Register.ToString("X2"));
            sb.AppendLine("  saw 'SunOS' on ttya    : " + sawSunosBanner);

            sb.AppendLine();
            sb.AppendLine("---- PC bucket distribution (instructions retired) ----");
            sb.AppendLine("  PROM      0x0FEF0000..0x0FEFFFFF : " + countInProm.ToString("N0"));
            sb.AppendLine("  KERNEL    0x0E000000..0x0E1FFFFF : " + countInKernel.ToString("N0"));
            sb.AppendLine("  LOW-RAM   0x00000000..0x000FFFFF : " + countInLowRam.ToString("N0"));
            sb.AppendLine("  OTHER                            : " + countOther.ToString("N0"));

            sb.AppendLine();
            sb.AppendLine("---- LED history (instr@LED) ----");
            int ledCap = ledHistory.Count > 16 ? 16 : ledHistory.Count;
            for (int i = 0; i < ledCap; i++)
            {
                sb.AppendLine("  @" + ledHistory[i].instr.ToString("N0").PadLeft(15) + "  LED=0x" + ledHistory[i].led.ToString("X2"));
            }
            if (ledHistory.Count > 16)
            {
                sb.AppendLine("  ... and " + (ledHistory.Count - 16) + " more");
            }

            sb.AppendLine();
            sb.AppendLine("---- Last " + PcRingSize + " distinct PCs (oldest -> newest) ----");
            int startIdx = pcRingIdx;
            for (int i = 0; i < PcRingSize; i++)
            {
                int idx = (startIdx + i) % PcRingSize;
                if (pcRing[idx] != 0)
                {
                    sb.AppendLine("  0x" + pcRing[idx].ToString("X8"));
                }
            }

            sb.AppendLine();
            sb.AppendLine("---- Longest contiguous-same-PC run ----");
            sb.AppendLine("  PC                : 0x" + stuckRunPc.ToString("X8"));
            sb.AppendLine("  contiguous count  : " + stuckRunBest.ToString("N0"));

            sb.AppendLine();
            sb.AppendLine("---- ttya output (PROM banner + anything beyond) ----");
            int ttyaPrintable = 0;
            foreach (byte b in ttyaBytes)
                if (b >= 0x20 && b < 0x7F || b == '\r' || b == '\n') ttyaPrintable++;
            sb.AppendLine("  bytes captured  : " + ttyaBytes.Count + " (" + ttyaPrintable + " printable)");
            sb.AppendLine("  ---- BEGIN ttya ----");
            StringBuilder tt = new StringBuilder(ttyaBytes.Count);
            foreach (byte b in ttyaBytes)
            {
                if (b == '\r') continue;
                if (b == '\n') { tt.AppendLine(); continue; }
                if (b >= 0x20 && b < 0x7F) tt.Append((char)b);
                else tt.Append('.');
            }
            sb.AppendLine(tt.ToString());
            sb.AppendLine("  ---- END ttya ----");

            sb.AppendLine("================================================================");

            string report = sb.ToString();
            TestContext.Out.WriteLine(report);

            // Save to a file so the user can read it without scrolling test output.
            string reportPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "Sun3_SunOS_VmunixHang_Diagnostic.txt");
            try { File.WriteAllText(reportPath, report); } catch { /* best effort */ }
            TestContext.Out.WriteLine("Report saved to: " + reportPath);

            // Diagnostic, not a gate. Always passes.
            Assert.Pass("Diagnostic complete. See report above and " + reportPath + ".");
        }
    }
}
