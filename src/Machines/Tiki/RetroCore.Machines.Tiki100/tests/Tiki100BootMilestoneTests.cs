//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Tiki100.Video;
using NUnit.Framework;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Boot-milestone regression suite for <see cref="Tiki100Machine"/>.
    /// Each <see cref="BootMilestone"/> names an observable step in the boot
    /// sequence; the runner executes the machine in batches and records the
    /// instruction count at which each step fires.  When the test fails it
    /// prints the full reach-report so the author can see <i>exactly</i>
    /// which step in the chain diverged from expected behaviour.
    ///
    /// <para>Observation comes from three sources — all of which exist in
    /// production code for legitimate reasons and are tapped without
    /// modifying the machine class:</para>
    /// <list type="bullet">
    ///   <item><description><b>Bus events</b> (<c>ISystemBus.IOPortAccessed</c>) to count floppy / HDD port I/O.</description></item>
    ///   <item><description><b>Chip-level counters</b> already exposed on <see cref="TikiDisplay"/> (<c>VramWriteCount</c>, <c>PaletteApplyCount</c>, etc.) — these are chip diagnostics, not machine plumbing.</description></item>
    ///   <item><description><b>CPU / machine state</b> — PC, GFX overlay flag, SP.</description></item>
    /// </list>
    /// </summary>
    [TestFixture]
    [Timeout(60000)]
    public class Tiki100BootMilestoneTests
    {
        /// <summary>
        /// Every test here runs the boot ROM: fail them with the standard text when a required ROM
        /// file is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Tiki100Machine));
        }

        [Test]
        public void Tiki100_Boot_ReachesExpectedMilestones()
        {
            Tiki100Machine m = new Tiki100Machine();

            // ── Observation taps (do not touch machine internals) ───────
            long fdcCmdWrites = 0;
            long fdcStatusReads = 0;
            long fdcRestoreAcceptedReads = 0;
            long hdcStatusReads = 0;

            // Enable port-access event firing on the bus's I/O mapper.
            m.Bus.EnableIOPortLogging(true);

            m.Bus.IOPortAccessed += (port, value, isWrite) =>
            {
                // FDC at 0x10-0x13; HDC at 0x24-0x27.
                if (port >= 0x10 && port <= 0x13)
                {
                    if (isWrite && port == 0x10) fdcCmdWrites++;
                    if (!isWrite && port == 0x10)
                    {
                        fdcStatusReads++;
                        if (value == 0x24) fdcRestoreAcceptedReads++;
                    }
                }
                else if (port >= 0x24 && port <= 0x27)
                {
                    if (!isWrite && port == 0x27) hdcStatusReads++;
                }
            };

            // CTC interrupt hook — the Z80CTC chip's own event, not a
            // machine-level counter.  Subscribe at the machine's boundary.
            // (We need reflection or a helper; pragmatic route: subscribe
            // by wrapping the CPU SetINT — but the simplest is to expose
            // CTC via the machine.  For now we count indirectly via the
            // CPU's "interrupt count" once the CPU exposes it.  Until then
            // we skip this milestone without blocking the test.)

            // ── Milestone definitions ───────────────────────────────────
            List<BootMilestone> milestones = new List<BootMilestone>
            {
                new BootMilestone("ROM handoff to RAM (PC >= 0x2000)",
                    obj => ((Tiki100Machine)obj).Z80.Registers.PC >= 0x2000),
                new BootMilestone("GFX overlay enabled at least once",
                    obj => ((Tiki100Machine)obj).Display.IsEnabled),
                new BootMilestone("Video-mode register programmed (>= 1 write)",
                    obj => ((Tiki100Machine)obj).Display.ModeRegisterWriteCount > 0),
                new BootMilestone("Palette register written (>= 16 writes)",
                    obj => ((Tiki100Machine)obj).Display.PaletteWriteCount >= 16),
                new BootMilestone("Palette actually applied (>= 16 applies)",
                    obj => ((Tiki100Machine)obj).Display.PaletteApplyCount >= 16),
                new BootMilestone("VRAM written (>= 1 byte)",
                    obj => ((Tiki100Machine)obj).Display.VramWriteCount > 0),
                new BootMilestone("FDC command write (BIOS driving FDC)",
                    _ => fdcCmdWrites > 0),
                new BootMilestone("FDC Restore accepted (status 0x24 seen)",
                    _ => fdcRestoreAcceptedReads > 0),
                new BootMilestone("HDC status read (BIOS probes HDD)",
                    _ => hdcStatusReads > 0),
            };

            const long MaxInstructions = 5_000_000;
            IReadOnlyList<MilestoneResult> results = MachineBootTestRunner.Run(m, milestones, MaxInstructions);

            string report = MachineBootTestRunner.FormatReport(results);
            TestContext.Out.WriteLine("=== Tiki100 boot milestone report ===");
            TestContext.Out.WriteLine(report);
            TestContext.Out.WriteLine($"Final PC=0x{m.Z80.Registers.PC:X4}  SP=0x{m.Z80.Registers.SP:X4}  GFX={(m.Display.IsEnabled ? "on" : "off")}");
            TestContext.Out.WriteLine($"Counters: FDC cmd={fdcCmdWrites} FDC statusReads={fdcStatusReads} FDC restoreAccepted={fdcRestoreAcceptedReads} HDC statusReads={hdcStatusReads}");
            TestContext.Out.WriteLine($"Display:  VramWrites={m.Display.VramWriteCount} PaletteWrites={m.Display.PaletteWriteCount} PaletteApplies={m.Display.PaletteApplyCount} ModeWrites={m.Display.ModeRegisterWriteCount}");

            // Assert that the ROM-only milestones (0-5) all reached.
            // FDC/HDC milestones (6-8) are expected to fail without a mounted
            // disk image — they exist in the milestone list for future tests
            // that mount a real disk, and so the report shows their status for
            // diagnostic completeness.
            bool romMilestonesOk = true;
            for (int i = 0; i < 6; i++) if (!results[i].Reached) { romMilestonesOk = false; break; }

            Assert.That(romMilestonesOk, Is.True,
                "One or more ROM-boot milestones (0-5) were not reached:\n" + report);
        }

        [Test]
        public void Tiki100_BootFromFloppy_ReachesDiskMilestones()
        {
            // This test requires the real TIKO floppy image on disk.
            // Skip gracefully if the file isn't present.
            string floppyPath = System.IO.Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Tiki100", "Media", "Disks", "tiko_kjerne_v4.01.dsk");
            if (!System.IO.File.Exists(floppyPath))
            {
                Assert.Ignore($"TIKO floppy image not found: {floppyPath}");
                return;
            }

            string hddPath = System.IO.Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Tiki100", "Media", "HardDisks", "HD0.dsk");
            if (!System.IO.File.Exists(hddPath))
            {
                Assert.Ignore($"HDD image not found: {hddPath}");
                return;
            }

            Tiki100Machine m = new Tiki100Machine();
            bool floppyMounted = m.MountFloppy(0, floppyPath, copyToMemory: true, writeProtected: true);
            Assert.That(floppyMounted, Is.True, $"Failed to mount floppy: {floppyPath}");
            bool hddMounted = m.MountHardDiskFile(0, hddPath);
            Assert.That(hddMounted, Is.True, $"Failed to mount HDD: {hddPath}");

            // Observation taps via bus event
            long fdcCmdWrites = 0;
            long fdcRestoreAcceptedReads = 0;
            long fdcSectorReads = 0;

            m.Bus.EnableIOPortLogging(true);
            m.Bus.IOPortAccessed += (port, value, isWrite) =>
            {
                // Count FDC activity for milestones
                if (port >= 0x10 && port <= 0x13)
                {
                    if (isWrite && port == 0x10) fdcCmdWrites++;
                    // Bit 6 is write protect, and this disk is mounted so (FD179X-02 data sheet, page 23).
                    if (!isWrite && port == 0x10 && (value & 0xBF) == 0x24) fdcRestoreAcceptedReads++;
                    if (!isWrite && port == 0x13) fdcSectorReads++;
                }
                // Trace all FDC + HDC port traffic to test output
                if (port >= 0x10 && port <= 0x13)
                {
                    string dir = isWrite ? "OUT" : "IN ";
                    string name = (port & 0x03) switch { 0 => "Cmd/Status", 1 => "Track", 2 => "Sector", 3 => "Data", _ => "?" };
                    TestContext.Out.WriteLine($"[FDC] {dir} 0x{port:X2} {name,-10} {(isWrite ? "<-" : "->")} 0x{value:X2}");
                }
                else if (port >= 0x20 && port <= 0x27)
                {
                    string dir = isWrite ? "OUT" : "IN ";
                    string name = port <= 0x23
                        ? (port & 0x03) switch { 0 => "Data", 1 => "Error/WPC", 2 => "NumSec", 3 => "Sector", _ => "?" }
                        : (port & 0x03) switch { 0 => "Track", 1 => "TrackHi", 2 => "SDH", 3 => "Cmd/Status", _ => "?" };
                    TestContext.Out.WriteLine($"[HDC] {dir} 0x{port:X2} {name,-10} {(isWrite ? "<-" : "->")} 0x{value:X2}");
                }
            };

            List<BootMilestone> milestones = new List<BootMilestone>
            {
                new BootMilestone("ROM handoff to RAM",
                    obj => ((Tiki100Machine)obj).Z80.Registers.PC >= 0x2000),
                new BootMilestone("FDC command write (BIOS driving FDC)",
                    _ => fdcCmdWrites > 0),
                new BootMilestone("FDC Restore accepted (status 0x24)",
                    _ => fdcRestoreAcceptedReads > 0),
                new BootMilestone("FDC sector data read (>12 = past address marks)",
                    _ => fdcSectorReads > 12),
            };

            const long MaxInstructions = 50_000_000;
            IReadOnlyList<MilestoneResult> results = MachineBootTestRunner.Run(m, milestones, MaxInstructions);

            string report = MachineBootTestRunner.FormatReport(results);
            TestContext.Out.WriteLine("=== Tiki100 floppy-boot milestone report ===");
            TestContext.Out.WriteLine(report);
            TestContext.Out.WriteLine($"Final PC=0x{m.Z80.Registers.PC:X4}  FDC cmds={fdcCmdWrites}  restoreOK={fdcRestoreAcceptedReads}  sectorReads={fdcSectorReads}");

            bool allReached = true;
            for (int i = 0; i < results.Count; i++) if (!results[i].Reached) { allReached = false; break; }

            Assert.That(allReached, Is.True,
                "One or more floppy-boot milestones were not reached:\n" + report);
        }
    }
}
