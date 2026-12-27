//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Sun-4m boot-progress tracer tests. Mirrors the Sun-4c
    /// <c>Sun4cSS1PlusBootTracerTests</c> rhythm — runs a finite number of
    /// SPARC instructions from cold reset, dumps the final PC + register
    /// state, and reports forward progress. Falls <see cref="Assert.Inconclusive"/>
    /// when no OpenBIOS PROM image is on disk.
    /// </summary>
    /// <remarks>
    /// <para>
    /// PROM source: the ROM sources list (kept outside this repository)
    /// — the SPARC32 OpenBIOS image is the file <c>openbios-sparc32</c>.
    /// Drop the file anywhere on a host-supplied roms-root then run with
    /// <c>SUN4M_ROMS_ROOT</c> set to the parent of <c>ROMs/</c>.
    /// </para>
    /// <para>
    /// The Sun-4m machine constructs cleanly with a 0xFF placeholder PROM
    /// even when no image is found — these tests deliberately Inconclusive
    /// rather than run against the placeholder, because executing 0xFF
    /// bytes as instructions tells us nothing about boot progress.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Sun4mBootTracerTests
    {
        // Sun-4m PROM resides at 0xFFD00000 (1 MiB OpenBIOS / OBP window).
        // The CPU is started at that address — same convention as Sun-4c's
        // 0xF6000000 start (no real silicon mux modeled; PROM is position-
        // independent enough that this works for early boot).
        private const uint Sun4mPromBase = 0xFFD0_0000u;

        /// <summary>
        /// Resolve the host roms root for Sun-4m. Order of preference:
        /// <list type="number">
        ///   <item><description><c>SUN4M_ROMS_ROOT</c> environment variable (full path to the dir containing <c>ROMs/</c>).</description></item>
        ///   <item><description><c>%MyDocuments%\RetroCore\Machines\Sun4m</c> (host UI runtime default).</description></item>
        /// </list>
        /// </summary>
        private static string ResolveRomsRoot()
        {
            string? env = Environment.GetEnvironmentVariable("SUN4M_ROMS_ROOT");
            if (!string.IsNullOrEmpty(env)) return env;
            string dataRoot = RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot();
            return Path.Combine(dataRoot, "Machines", "Sun4m");
        }

        [Test]
        public void SS5_PromBoot_MakesForwardProgress_OrInconclusiveWithoutImage()
        {
            string romsRoot = ResolveRomsRoot();
            string romsSubdir = Path.Combine(romsRoot, "ROMs");
            if (!Directory.Exists(romsSubdir))
            {
                Assert.Inconclusive(
                    $"OpenBIOS not in expected layout. Expected one of: " +
                    $"{romsSubdir}\\ss5.bin / openbios-sparc32. " +
                    "Set SUN4M_ROMS_ROOT or drop the image into the MyDocuments path. " +
                    "Get the openbios-sparc32 image (docs/Adding_ROM_Files.md says where ROM files go).");
                return;
            }

            // OpenBIOS by NAME: this traces OpenBIOS's boot, and with the real Sun PROM (ss5.bin)
            // in the ROMs folder FromRomDirectory would load that instead.
            string loadedPath = Path.Combine(romsSubdir, "openbios-sparc32");
            if (!File.Exists(loadedPath))
            {
                Assert.Inconclusive($"OpenBIOS PROM not at {loadedPath}.");
                return;
            }
            Sun4mMachine machine = new Sun4mMachine("ss5", File.ReadAllBytes(loadedPath));

            TestContext.Out.WriteLine($"[Sun-4m tracer] loaded PROM: {loadedPath}");

            // Capture every byte the SCC console (ttya = channel A on SCC1)
            // emits. OpenBIOS / OBP prints its banner + POST messages here
            // before handing off to a boot loader. Both channel A and B are
            // tapped to be safe — if PROM picked the other channel for output,
            // we still see it.
            System.Text.StringBuilder ttya = new System.Text.StringBuilder();
            System.Text.StringBuilder ttyb = new System.Text.StringBuilder();
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if (b >= 0x20 && b < 0x7F) ttya.Append((char)b);
                else if (b == (byte)'\n' || b == (byte)'\r' || b == (byte)'\t') ttya.Append((char)b);
                else ttya.Append($"\\x{b:X2}");
            };
            machine.SccConsole.OnChannelBTransmit += b =>
            {
                if (b >= 0x20 && b < 0x7F) ttyb.Append((char)b);
                else if (b == (byte)'\n' || b == (byte)'\r' || b == (byte)'\t') ttyb.Append((char)b);
                else ttyb.Append($"\\x{b:X2}");
            };

            // Ring buffer of recent SPARC instructions — capture the path
            // TO the halt rather than waiting to see what bus access fires.
            // OpenBIOS halts at 0xFFD06540 (decoded ba . + nop, intentional
            // halt-on-error) without touching any wired chip in 10M instr;
            // the diagnosis lives in the instruction stream, not the bus log.
            const int RecentInstructionCount = 256;
            string[] recentInstructions = new string[RecentInstructionCount];
            int recentInstrHead = 0;
            int recentInstrTotal = 0;
            machine.Sparc.OnTraceLine += line =>
            {
                recentInstructions[recentInstrHead] = line;
                recentInstrHead = (recentInstrHead + 1) % RecentInstructionCount;
                recentInstrTotal++;
            };
            machine.Sparc.Tracer = machine.Sparc.CreateDisassemblyTracer();
            machine.Sparc.TracingEnabled = true;

            // Ring buffer of recent bus accesses — when PROM stalls we can
            // see which device it's polling. Same pattern as Sun-4c's
            // boot-tracer 0xFFEC1124 / 0xFFE812A0 diagnosis.
            const int RecentAccessCount = 64;
            (uint addr, int space, byte value, bool isWrite)[] recentAccesses =
                new (uint, int, byte, bool)[RecentAccessCount];
            int recentAccessHead = 0;
            int recentAccessTotal = 0;
            RetroCore.Abstractions.Bus.MemoryAccessedHandler memHandler =
                (uint address, int space, byte value, bool isWrite, string deviceName,
                 RetroCore.Abstractions.Memory.MemoryAccessType accessType) =>
                {
                    recentAccesses[recentAccessHead] = (address, space, value, isWrite);
                    recentAccessHead = (recentAccessHead + 1) % RecentAccessCount;
                    recentAccessTotal++;
                };
            machine.Bus.MemoryAccessed += memHandler;

            machine.Reset();
            // PROM is position-independent for its first phase; jump straight
            // to its base address (same pragmatic shortcut as Sun-4c).
            machine.Sparc.State.PC = Sun4mPromBase;
            machine.Sparc.State.NPC = Sun4mPromBase + 4;
            machine.Sparc.State.TBR = Sun4mPromBase;
            machine.Sparc.State.PSR |= RetroCore.CPU.SPARC.CpuState.PSR_ET;

            // 100M tested 2026-05-17 — PC moved to arch_init (0xFFD014F8 +
            // 0x78 = 0xFFD01570) but no console output yet. OpenBIOS is
            // executing real arch-init code, not stuck, but takes longer
            // than 100M instr to reach the banner-emit path. Either it's
            // genuinely that slow, or we're still missing pieces of the
            // sun4m machine setup that arch_init expects to
            // probe. Reverted to 10M for the default test pass speed;
            // bump locally to investigate further.
            const int InstructionBudget = 10_000_000;
            uint startPc = machine.Sparc.State.PC;
            int executed = 0;
            // Spin detection — if PC pins on the same instruction for >100k
            // iterations, we're stuck in a poll loop; stop early and dump
            // diagnostics rather than burn the rest of the budget.
            uint stuckPc = uint.MaxValue;
            int stuckCount = 0;
            const int StuckThreshold = 200_000;
            for (int i = 0; i < InstructionBudget; i++)
            {
                if (machine.Sparc.State.HaltedFlag != 0) break;
                uint pc = machine.Sparc.State.PC;
                if (pc == stuckPc) { stuckCount++; if (stuckCount >= StuckThreshold) break; }
                else { stuckPc = pc; stuckCount = 0; }
                machine.Sparc.ExecuteOne();
                executed++;
            }

            machine.Bus.MemoryAccessed -= memHandler;

            uint endPc = machine.Sparc.State.PC;
            TestContext.Out.WriteLine(
                $"[Sun-4m tracer] {executed:N0} instr retired, " +
                $"PC: 0x{startPc:X8} → 0x{endPc:X8}, " +
                $"halted={machine.Sparc.State.HaltedFlag != 0}, " +
                $"stuck on PC={stuckPc:X8} for {stuckCount} iters");
            TestContext.Out.WriteLine($"[Sun-4m tracer] ttya ({ttya.Length} bytes):\n{ttya}");
            if (ttyb.Length > 0)
                TestContext.Out.WriteLine($"[Sun-4m tracer] ttyb ({ttyb.Length} bytes):\n{ttyb}");

            machine.Sparc.TracingEnabled = false;

            // Dump the recent SPARC instruction stream. The tail shows the
            // exact path INTO the halt — what conditional set the flags,
            // what address was loaded, what register held zero.
            TestContext.Out.WriteLine($"\n[Sun-4m tracer] Last {RecentInstructionCount} SPARC instructions (total: {recentInstrTotal:N0}):");
            int instrStart = recentInstrTotal < RecentInstructionCount
                ? 0
                : recentInstrHead;
            int instrCount = recentInstrTotal < RecentInstructionCount
                ? recentInstrTotal
                : RecentInstructionCount;
            for (int i = 0; i < instrCount; i++)
            {
                string entry = recentInstructions[(instrStart + i) % RecentInstructionCount];
                if (entry == null) continue;
                TestContext.Out.WriteLine($"  {entry}");
            }

            // Dump the recent-access ring. Most recent at the bottom.
            TestContext.Out.WriteLine($"\n[Sun-4m tracer] Last {RecentAccessCount} bus accesses (total: {recentAccessTotal:N0}):");
            int recentStart = recentAccessTotal < RecentAccessCount
                ? 0
                : recentAccessHead;
            int recentCount = recentAccessTotal < RecentAccessCount
                ? recentAccessTotal
                : RecentAccessCount;
            for (int i = 0; i < recentCount; i++)
            {
                var entry = recentAccesses[(recentStart + i) % RecentAccessCount];
                string dir = entry.isWrite ? "W" : "R";
                TestContext.Out.WriteLine(
                    $"  #{recentAccessTotal - recentCount + i,8}  {dir}  space={entry.space}  PA=0x{entry.addr:X8}  val=0x{entry.value:X2}");
            }

            Assert.That(executed, Is.GreaterThan(0), "CPU must execute at least one instruction");
            Assert.That(endPc, Is.Not.EqualTo(startPc),
                "PROM must move PC away from the start address (otherwise the first instruction trapped or stalled)");
        }
    }
}
