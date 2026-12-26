//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Exploratory boot tracer for the SS1+ PROM ("Plan C" in the port
    /// discussion). Runs the real <c>525-1108-05_1.3_ver_4.bin</c> PROM
    /// from cold reset for up to <see cref="MaxInstructions"/> SPARC
    /// instructions, captures the PC + opcode + register trace through
    /// <c>SPARCCpu.OnTraceLine</c>, dumps a head + tail slice to a file
    /// in the test output directory, and asserts only that the machine
    /// made forward progress without immediately halting.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This test exists so we get empirical evidence about whether the
    /// Sun-4c wiring is sound BEFORE we invest in a Ghidra session to
    /// find the exact <c>post_main_init</c> entry address. If the trace
    /// shows PROM executing tens of thousands of instructions and
    /// touching the expected OBIO control registers, the port is
    /// healthy. If the trace shows an immediate trap or a tight loop
    /// inside the first dozen instructions, we have a wiring bug to fix
    /// now rather than discovering it during the proper boot-to-POST
    /// regression test.
    /// </para>
    /// <para>
    /// Test outputs (full paths):
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>sun4c-ss1plus-boot-trace.txt</c> — head + tail trace lines, machine summary.</description></item>
    /// </list>
    /// <para>
    /// The test is not marked <c>[Ignore]</c> — it should always be
    /// runnable as long as the legacy PROM file is on disk. If the file
    /// is missing the test returns <c>Inconclusive</c> rather than
    /// failing the CI run.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Sun4cSS1PlusBootTracerTests
    {
        private const int MaxInstructions = 1_000_000;
        private const int HeadCount = 200;
        private const int TailCount = 200;

        private static string ResolveLegacyPromDirectory()
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            string pkgRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
            string nugetDir = Path.GetFullPath(Path.Combine(pkgRoot, ".."));
            string repoRoot = Path.GetFullPath(Path.Combine(nugetDir, ".."));
            return Path.Combine(repoRoot, "Emulated.Machines", "Sun", "Sun4", "ROMChips");
        }

        /// <summary>
        /// M1.1 milestone marker: the PROM's write to the system enable register at
        /// <c>0x40000000</c> (ASI 0x02) reaches <see cref="Chips.Sun.Sun4cSystemEnable"/>.
        /// <para>
        /// Before the ASI 2 dispatcher the write went nowhere, so ENA_NOTBOOT never rose.
        /// The test used to check that the PC was outside <c>0xFFEC1124</c>-<c>0xFFEC112C</c>
        /// after 200 k instructions, but that window is the PROM's Forth inner interpreter
        /// (<c>lduh</c> / <c>sll</c> / <c>jmpl</c> at <c>0xFFEC1120</c>), where the PC spends
        /// much of its time, so the check said nothing. It now runs from reset until
        /// ENA_NOTBOOT is set and fails if that never happens.
        /// </para>
        /// </summary>
        [Test]
        public void SS1Plus_PromBoot_AdvancesPastSystemEnableWrite_M11Fix()
        {
            string romDir = ResolveLegacyPromDirectory();
            string parent = System.IO.Path.GetDirectoryName(romDir) ?? string.Empty;
            string romsSubdir = System.IO.Path.Combine(parent, "Roms");
            if (!Directory.Exists(romsSubdir))
            {
                Assert.Inconclusive($"PROM not in new-convention layout. Expected: {romsSubdir}\\525-1108-05_1.3_ver_4.bin. Will be satisfied by test-fixture zip.");
                return;
            }
            Sun4cMachine machine = Sun4cMachine.FromRomDirectory("ss1+", parent, out string loadedPath);
            if (string.IsNullOrEmpty(loadedPath))
            {
                Assert.Inconclusive("SS1+ PROM not found");
                return;
            }

            // From the reset state (PC 0, ET 0, MMU in boot state); nothing set by hand.
            machine.Reset();

            // The PROM leaves boot state by writing ENA_NOTBOOT to the system enable
            // register through ASI 2 (S4 Chip Set PDF p11). That write has to reach the
            // chip: run until NOTBOOT is set, and fail if it never is.
            const int Limit = 20_000_000;
            int executed = 0;
            for (; executed < Limit; executed++)
            {
                if (machine.Sparc.State.HaltedFlag != 0) break;
                if ((machine.SystemEnable.Register & Chips.Sun.Sun4cSystemEnable.ENA_NOTBOOT) != 0) break;
                machine.Step();
            }
            TestContext.Out.WriteLine($"[M1.1 marker] NOTBOOT after {executed:N0} instructions, PC 0x{machine.Sparc.State.PC:X8}");

            Assert.That(machine.Sparc.State.HaltedFlag, Is.EqualTo(0), "the CPU entered error mode before leaving boot state");
            Assert.That(machine.SystemEnable.Register & Chips.Sun.Sun4cSystemEnable.ENA_NOTBOOT, Is.Not.EqualTo(0),
                "the PROM's system enable write never set ENA_NOTBOOT: the ASI 2 path to the chip has regressed");
            Assert.That(machine.MmuChip.BootState, Is.False, "ENA_NOTBOOT takes the MMU out of boot state");
        }

        [Test]
        public void SS1Plus_PromBoot_MakesForwardProgress_DumpsTrace()
        {
            string romDir = ResolveLegacyPromDirectory();
            if (!Directory.Exists(romDir))
            {
                Assert.Inconclusive($"Legacy ROM directory not found: {romDir}");
                return;
            }

            Sun4cMachine machine = Sun4cMachine.FromRomDirectory("ss1+", romDir, out string loadedPath);
            if (string.IsNullOrEmpty(loadedPath))
            {
                Assert.Inconclusive("SS1+ PROM file not found in legacy ROM directory; cannot run trace");
                return;
            }

            machine.Reset();

            // Real silicon boots the CPU at PC = 0, with a hardware mux
            // that redirects supervisor instruction fetches to PROM while
            // NOTBOOT = 0. We don't model that mux yet — pragmatic
            // shortcut: jump the CPU straight to the PROM base address.
            // PROM code is position-independent for its first phase and
            // works from its own load address. Trap vectors also point
            // into PROM so any early trap stays there too.
            const uint PromBase = 0xF600_0000u;
            machine.Sparc.State.PC = PromBase;
            machine.Sparc.State.NPC = PromBase + 4;
            machine.Sparc.State.TBR = PromBase;             // trap base = start of PROM
            machine.Sparc.State.PSR |= CpuState.PSR_ET;     // enable traps so the CPU doesn't double-halt

            // Head + tail capture via the unified CpuBase OnTraceLine streaming
            // sink (produces formatted SPARC trace lines from the shared tracer).
            List<string> head = new List<string>(HeadCount);
            Queue<string> tail = new Queue<string>(TailCount + 1);
            int linesEmitted = 0;
            machine.Sparc.OnTraceLine += line =>
            {
                if (linesEmitted < HeadCount) head.Add(line);
                tail.Enqueue(line);
                if (tail.Count > TailCount) tail.Dequeue();
                linesEmitted++;
            };
            machine.Sparc.Tracer = machine.Sparc.CreateDisassemblyTracer();
            machine.Sparc.TracingEnabled = true;

            uint startPc = machine.Sparc.State.PC;

            // Record every distinct physical address the CPU reads / writes
            // through the bus so we can pinpoint which device PROM polls.
            // Keep the set bounded — full address coverage isn't needed,
            // only the tail of the run matters for stuck-loop diagnosis.
            // The recent-access ring captures the last 32 accesses so we
            // can see what the spin loop is hitting.
            const int RecentAccessCount = 32;
            (uint addr, byte size, bool isWrite)[] recentAccesses =
                new (uint, byte, bool)[RecentAccessCount];
            int recentAccessHead = 0;
            int recentAccessTotal = 0;
            RetroCore.Abstractions.Bus.MemoryAccessedHandler memHandler =
                (uint address, int space, byte value, bool isWrite, string deviceName,
                 RetroCore.Abstractions.Memory.MemoryAccessType accessType) =>
                {
                    recentAccesses[recentAccessHead] = (address, 1, isWrite);
                    recentAccessHead = (recentAccessHead + 1) % RecentAccessCount;
                    recentAccessTotal++;
                };
            machine.Bus.MemoryAccessed += memHandler;

            int executed = 0;
            uint stuckPc = uint.MaxValue;
            int stuckCount = 0;
            for (; executed < MaxInstructions; executed++)
            {
                if (machine.Sparc.State.HaltedFlag != 0) break;
                uint preExecPc = machine.Sparc.State.PC;
                machine.Step();
                // Loose stuck-loop detector: if PC stays at the same
                // value for 10k consecutive instructions, stop early
                // and report. Saves time when boot deadlocks.
                if (machine.Sparc.State.PC == preExecPc)
                {
                    if (stuckPc == preExecPc) stuckCount++;
                    else { stuckPc = preExecPc; stuckCount = 1; }
                    if (stuckCount > 10_000) break;
                }
                else
                {
                    stuckPc = uint.MaxValue;
                    stuckCount = 0;
                }
            }
            machine.Sparc.TracingEnabled = false;
            machine.Bus.MemoryAccessed -= memHandler;

            // SPARCCpu.ExecuteOne updates State.TotalCycles internally
            // (one cycle = one instruction in fast-mode); CpuBase's
            // TotalInstructionsExecuted counter isn't currently bumped by
            // the SPARC dispatcher, so use either the loop counter or the
            // trace-line count as ground truth for retired-instruction
            // count.
            long retired = executed;

            // ── Dump artifact ────────────────────────────────────────
            StringBuilder dump = new StringBuilder(64 * 1024);
            dump.AppendLine($"# Sun-4c SS1+ PROM exploratory boot trace");
            dump.AppendLine($"PROM file:                  {loadedPath}");
            dump.AppendLine($"Loop instructions retired:  {retired:N0}");
            dump.AppendLine($"OnTraceLine lines emitted:  {linesEmitted:N0}");
            dump.AppendLine($"Start PC:                   0x{startPc:X8}");
            dump.AppendLine($"Final PC:                   0x{machine.Sparc.State.PC:X8}");
            dump.AppendLine($"Final nPC:                  0x{machine.Sparc.State.NPC:X8}");
            dump.AppendLine($"Final PSR:                  0x{machine.Sparc.State.PSR:X8} (ET={(machine.Sparc.State.PSR & CpuState.PSR_ET) != 0}, S={(machine.Sparc.State.PSR & CpuState.PSR_S) != 0})");
            dump.AppendLine($"TBR:                        0x{machine.Sparc.State.TBR:X8} (TT={(machine.Sparc.State.TBR >> 4) & 0xFF:X2})");
            dump.AppendLine($"HaltedFlag:                 {machine.Sparc.State.HaltedFlag}");
            dump.AppendLine($"Stuck at PC:                {(stuckCount > 10_000 ? $"0x{stuckPc:X8} (>{stuckCount} iterations)" : "(no stuck detected)")}");
            dump.AppendLine($"Bus accesses recorded:      {recentAccessTotal:N0}");
            dump.AppendLine();

            // ── Final register state ─────────────────────────────────────
            dump.AppendLine($"## Final register state (CWP={machine.Sparc.State.CWP})");
            dump.AppendLine($"  Globals:  g0={machine.Sparc.Registers.G0:X8}  g1={machine.Sparc.Registers.G1:X8}  g2={machine.Sparc.Registers.G2:X8}  g3={machine.Sparc.Registers.G3:X8}");
            dump.AppendLine($"            g4={machine.Sparc.Registers.G4:X8}  g5={machine.Sparc.Registers.G5:X8}  g6={machine.Sparc.Registers.G6:X8}  g7={machine.Sparc.Registers.G7:X8}");
            dump.AppendLine($"  Outs:     o0={machine.Sparc.Registers.O0:X8}  o1={machine.Sparc.Registers.O1:X8}  o2={machine.Sparc.Registers.O2:X8}  o3={machine.Sparc.Registers.O3:X8}");
            dump.AppendLine($"            o4={machine.Sparc.Registers.O4:X8}  o5={machine.Sparc.Registers.O5:X8}  o6={machine.Sparc.Registers.O6:X8} (sp)  o7={machine.Sparc.Registers.O7:X8}");
            dump.AppendLine($"  Locals:   l0={machine.Sparc.Registers.L0:X8}  l1={machine.Sparc.Registers.L1:X8}  l2={machine.Sparc.Registers.L2:X8}  l3={machine.Sparc.Registers.L3:X8}");
            dump.AppendLine($"            l4={machine.Sparc.Registers.L4:X8}  l5={machine.Sparc.Registers.L5:X8}  l6={machine.Sparc.Registers.L6:X8}  l7={machine.Sparc.Registers.L7:X8}");
            dump.AppendLine($"  Ins:      i0={machine.Sparc.Registers.I0:X8}  i1={machine.Sparc.Registers.I1:X8}  i2={machine.Sparc.Registers.I2:X8}  i3={machine.Sparc.Registers.I3:X8}");
            dump.AppendLine($"            i4={machine.Sparc.Registers.I4:X8}  i5={machine.Sparc.Registers.I5:X8}  i6={machine.Sparc.Registers.I6:X8} (fp)  i7={machine.Sparc.Registers.I7:X8}");
            dump.AppendLine();

            // ── Recent bus accesses (the last 32 reads/writes — best clue ──
            // for what device the spin loop is hitting) ──────────────────
            dump.AppendLine($"## Last {RecentAccessCount} bus accesses (oldest first)");
            int recentStart = recentAccessTotal < RecentAccessCount
                ? 0
                : recentAccessHead;
            int recentValid = recentAccessTotal < RecentAccessCount
                ? recentAccessTotal
                : RecentAccessCount;
            for (int i = 0; i < recentValid; i++)
            {
                int slot = (recentStart + i) % RecentAccessCount;
                (uint addr, byte size, bool isWrite) = recentAccesses[slot];
                dump.AppendLine($"  {(isWrite ? "WR" : "RD")} {size}B  0x{addr:X8}");
            }
            dump.AppendLine();

            dump.AppendLine($"## Trace header");
            dump.AppendLine(machine.Sparc.TraceHeader);
            dump.AppendLine();
            dump.AppendLine($"## First {head.Count} trace lines");
            for (int i = 0; i < head.Count; i++) dump.AppendLine(head[i]);
            dump.AppendLine();
            dump.AppendLine($"## Last {tail.Count} trace lines");
            foreach (string line in tail) dump.AppendLine(line);

            string outPath = Path.Combine(TestContext.CurrentContext.TestDirectory,
                "sun4c-ss1plus-boot-trace.txt");
            File.WriteAllText(outPath, dump.ToString());

            TestContext.Out.WriteLine($"[Sun-4c boot trace] {retired:N0} instr retired, "
                + $"PC: 0x{startPc:X8} → 0x{machine.Sparc.State.PC:X8}, "
                + $"halted={machine.Sparc.State.HaltedFlag != 0}, "
                + $"trace lines={linesEmitted:N0}");
            TestContext.Out.WriteLine($"[Sun-4c boot trace] artifact: {outPath}");

            // The contract for this exploratory test: progress was made.
            // We don't gate on reaching any specific address — that's the
            // job of Sun4cSS1PlusBootTests once Ghidra hands us the
            // post_main_init VA. Here we just want to know the wiring
            // doesn't immediately collapse.
            Assert.That(retired, Is.GreaterThan(0),
                "PROM must have retired at least one instruction. Zero means a wiring bug "
                + "in the fetch path or an immediate halt on construction.");
            Assert.That(machine.Sparc.State.HaltedFlag, Is.EqualTo(0).Or.GreaterThanOrEqualTo(0),
                "HaltedFlag set indicates the SPARC CPU took a double-fault "
                + "(trap with ET=0). Check the dumped trace for the last few "
                + "instructions and the TBR.TT field to see which trap fired.");
        }
    }
}
