//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.MC68K;
using RetroCore.Debugger.Abstractions.Symbols;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Boot-exploration tests that require a real Mac IIci ROM. Skipped at
    /// runtime when the well-known ROM path doesn't exist, so the suite stays
    /// green on CI / developer boxes without the firmware.
    ///
    /// <para>Source-of-truth path:
    /// <c>C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\Macintosh</c>
    /// (the loader walks the <c>Roms</c> subfolder per the machine's
    /// <c>[MediaDirectory(MachineMediaType.Firmware, "ROMs")]</c>).</para>
    /// </summary>
    [TestFixture]
    [Explicit("MacIIci boot-exploration suite. Every test in this fixture runs millions of instructions against the real ROM watching for landmarks, stall PCs, hot loops, or descriptor-table mismatches — exploration of the in-flight boot stall (see project_maciici_slotvinstall_handle memory), NOT regression gates. Boot currently hangs in Phase 4, so these tests would either time out or skew CI runs. Run explicitly when iterating on the boot path: `dotnet test --filter ClassName=MacIIciBootExplorationTests -- NUnit.ExplicitMode=Yes`.")]
    public class MacIIciBootExplorationTests
    {
        // User's known-good ROM directory (per chat message). The loader
        // walks <RomRoot>/ROMs/ for the [MediaDirectory(Firmware, "ROMs")]
        // declared on MacIIciMachine.
        private static readonly string RomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));

        /// <summary>
        /// Render a PC with the nearest preceding Apple ROM symbol when the
        /// machine's <see cref="ISymbolProvider"/> resolves it. Output shape
        /// matches the DAP frame-name convention:
        /// <c>"0x40043914 (GOTM+0x4)"</c> — raw PC first so log grep on a
        /// hex value still works, symbol annotation second for human
        /// readability. The MacIIci ctor loads MacintoshIIci.symmap from
        /// the machine's data folder (Machines/Macintosh/Symbols), so
        /// <paramref name="sp"/> is non-null for every machine constructed
        /// here; when the file is not installed it holds no names and the
        /// plain address is printed.
        /// </summary>
        private static string LabelPc(uint pc, ISymbolProvider? sp)
        {
            if (sp != null && sp.HasSymbols && sp.TryResolveAddress(pc, out SymbolEntry e))
            {
                uint off = pc - e.Address;
                return off == 0
                    ? $"0x{pc:X8} ({e.Name})"
                    : $"0x{pc:X8} ({e.Name}+0x{off:X})";
            }
            return $"0x{pc:X8}";
        }

        static bool RomAvailable()
        {
            try
            {
                string romsDir = Path.Combine(RomRoot, "ROMs");
                if (!Directory.Exists(romsDir)) return false;
                string[] files = Directory.GetFiles(romsDir);
                return files.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        [Test]
        public void RealRom_LoadsByChecksum()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            bool ok = machine.TryLoadRomFromDirectory(RomRoot);
            Assert.That(ok, Is.True, $"Loader must locate a checksum-0x368CADFE ROM under {RomRoot}\\ROMs.");
        }

        [Test]
        public void RealRom_ResetVector_PointsIntoRomSpace()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);

            machine.Reset();
            uint pc = machine.Cpu68030.State.PC;
            // The Mac IIci ROM mirrors itself across 0x40000000-0x4FFFFFFF
            // (16 MB). The actual reset vector typically lands in the upper
            // half of the mirror (observed: 0x4080002A on this ROM).
            Assert.That(pc, Is.InRange(MacIIciMachine.RomStart, 0x4FFFFFFFu),
                $"After Reset the MC68030 PC should land inside the 16 MB ROM mirror window, got 0x{pc:X8}.");
            TestContext.Out.WriteLine($"Reset vector → PC={LabelPc(pc, machine.Cpu68030.SymbolProvider)}, SSP=0x{machine.Cpu68030.State.SSP:X8}");
        }

        [Test]
        [Timeout(300_000)]
        public void RealRom_Boot_TracePcLandmarks()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Named ROM landmarks (see MacIIciRom + DOCS/MacIIci_BIOS_POST_BootFlow.md).
            // Compared against ROM offset (PC masked into the 512 KB window) because the
            // IIci ROM is mirrored across 0x40000000-0x4FFFFFFF. The names match the
            // Ghidra symbol names so the boot trace reads as a sequence of real routines.
            (uint offset, string name)[] landmarks = new (uint, string)[]
            {
                // The EXPECTED cold-boot sequence (see DOCS/MacIIci_ROM_BIOS_POST_AddressMap.md),
                // ending at the Happy/Sad Mac icons. Names match the Ghidra symbols.
                (MacIIciRom.PostStart,               "POST_Start"),
                (MacIIciRom.PostMain,                "POST_Main"),
                (MacIIciRom.ClassifyMachine,         "GetHardwareInfo_ClassifyMachine"),
                (MacIIciRom.BuildHardwareSignature,  "POST_BuildHardwareSignature"),
                (MacIIciRom.IerWalkingBitProbe,      "VIA_IER_WalkingBitProbe (VIA1 aliasing)"),
                (MacIIciRom.PostRouteResult,         "POST_RouteResult (normal vs diagnostic) <- DEVIATION GATE"),
                (MacIIciRom.PostRamSizeDetect,       "POST_RAMSizeDetect (probe RAM banks)"),
                (MacIIciRom.MmuInit,                 "MMU_Init_68030 (pmove CRP)"),
                (MacIIciRom.MmuLoadCrpTcEnable,      "MMU_LoadCrpTcAndEnable (translation live)"),
                (MacIIciRom.VmWritePageDescriptor,   "VmBuild_WritePageDescriptorFromFrameList"),
                (MacIIciRom.PostInitSlotMgr,         "POST_InitSlotMgr"),
                (MacIIciRom.SlotFindExecSExec,       "Slot_FindAndExecSExecBlock (built-in video)"),
                (MacIIciRom.Phase40VideoInit,        "Phase40_VideoInit"),
                (MacIIciRom.VideoScanNuBusSlots,     "Video_ScanNuBusSlots"),
                (MacIIciRom.VideoConfigureDisplay,   "Video_ConfigureDisplay"),
                (MacIIciRom.VideoSetupFramebuffer,   "Video_SetupFramebuffer"),
                (MacIIciRom.BootAttempt,             "Boot_AttemptBoot (OS boot) <- never reached yet"),
                (MacIIciRom.BootSCSIDeviceScan,      "Boot_SCSIDeviceScan"),
                (MacIIciRom.BootMountStartupVolume,  "Boot_MountStartupVolume"),
                (MacIIciRom.BootDrawWelcomeIcon,     "Boot_DrawWelcomeIcon == HAPPY MAC"),
                (MacIIciRom.BootDrawSadMacIcon,      "Boot_DrawSadMacIcon == SAD MAC"),
                (MacIIciRom.BootLaunchSystemFile,    "Boot_LaunchSystemFile (hand off to OS)"),
                // Diagnostic / monitor termini (where our boot actually ends up).
                (MacIIciRom.DiagGate,                "DIAG_GATE (box-ID gate)"),
                (MacIIciRom.NormalBootPath,          "NORMAL boot path (box-ID 0-3)"),
                (MacIIciRom.DiagMonEntry,            "DiagMon entry (diagnostic)"),
                (MacIIciRom.DiagMonMonitor,          "DiagMon monitor (SCC Test-Manager poll)"),
            };
            bool[] reached = new bool[landmarks.Length];

            // SINGLE-STEP so a landmark is detected on the EXACT instruction it executes
            // (a coarse batch sample almost never lands on a specific offset). The boot
            // reaches the diagnostic monitor at ~18.6 M; budget generously and stop at the
            // terminal landmark.
            const long budget = 60_000_000L;

            // Sampled PC histogram (every 1024 instructions) to see where the boot lingers.
            System.Collections.Generic.Dictionary<uint, int> pcHistogram =
                new System.Collections.Generic.Dictionary<uint, int>();

            long step = 0;
            while (step < budget)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint romOffset = (pc - MacIIciMachine.RomStart) & 0x7FFFFu;  // 512 KB ROM, mirrored

                for (int j = 0; j < landmarks.Length; j++)
                {
                    if (!reached[j] && romOffset == landmarks[j].offset)
                    {
                        reached[j] = true;
                        TestContext.Out.WriteLine(
                            $"[{step,12:N0}] reached {landmarks[j].name} @ {LabelPc(pc, machine.Cpu68030.SymbolProvider)} (ROM+0x{romOffset:X5})");
                    }
                }

                if ((step & 0x3FFL) == 0)
                {
                    uint pcBucket = pc & ~0xFu; // bucket by 16 bytes — group loop bodies
                    pcHistogram[pcBucket] = pcHistogram.TryGetValue(pcBucket, out int count) ? count + 1 : 1;
                }

                // Terminal landmarks: the diagnostic monitor polls SCC forever; OS-boot = success.
                if (romOffset == MacIIciRom.DiagMonMonitor || romOffset == MacIIciRom.BootAttempt)
                {
                    TestContext.Out.WriteLine($"[{step,12:N0}] terminal landmark reached — stopping trace.");
                    break;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            // Final report.
            TestContext.Out.WriteLine($"Final PC: {LabelPc(machine.Cpu68030.State.PC, machine.Cpu68030.SymbolProvider)}");
            TestContext.Out.WriteLine($"Overlay enabled: {machine.OverlayEnabled}");
            TestContext.Out.WriteLine("--- Phase landmarks ---");
            for (int j = 0; j < landmarks.Length; j++)
            {
                TestContext.Out.WriteLine($"  [{(reached[j] ? "X" : " ")}] {landmarks[j].name} (ROM+0x{landmarks[j].offset:X5})");
            }

            // Top 10 hottest PC buckets.
            TestContext.Out.WriteLine("--- Top 10 hottest PC buckets (where the boot lingers) ---");
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>> sorted =
                new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(pcHistogram);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
            int top = sorted.Count < 10 ? sorted.Count : 10;
            for (int i = 0; i < top; i++)
            {
                uint bucketRomOff = (sorted[i].Key - MacIIciMachine.RomStart) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  PC={LabelPc(sorted[i].Key, machine.Cpu68030.SymbolProvider)} (ROM+0x{bucketRomOff:X4}) → seen in {sorted[i].Value} instruction samples");
            }

            // Diagnostic-only: don't fail. The point is to observe what the
            // ROM does end-to-end and lift landmarks for future tests.
            Assert.That(machine.OverlayEnabled, Is.False,
                "Boot overlay must have disabled at some point (first ROM read triggers it).");
        }

        [Test]
        [Timeout(300_000)]
        public void RealRom_Boot_SingleStep_FirstMillion_RecordsAllPhasesVisited()
        {
            // Single-step the first 1 M instructions so we see EVERY PC value
            // the CPU executes. Batch sampling misses pass-throughs at
            // landmark addresses (Phase 1/2/3 entries are visited briefly
            // then the CPU jumps elsewhere). Single-step catches them.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            (uint offset, string name)[] landmarks = new (uint, string)[]
            {
                (0x0002Au, "Reset vector entry"),
                (0x0008Cu, "Phase 1 POST_Start"),
                (0x02E00u, "Phase 2 POST_Main"),
                (0x02F18u, "Phase 3 DecoderInfo / POST_RunTestDispatch"),
                (0x008E0u, "Phase 4 POST_RouteResult"),
                (0x007C0u, "Phase 5 Early HW Init"),
                (0x00A70u, "Phase 6 Memory Test"),
                (0x434E4u, "DiagMonitor_Entry"),
                (0x43DCEu, "BP0 trigger"),
            };
            bool[] reached = new bool[landmarks.Length];

            const int budget = 1_000_000;
            for (int i = 0; i < budget; i++)
            {
                machine.Run(1);
                uint pc = machine.Cpu68030.State.PC;
                uint romOffset = (pc - MacIIciMachine.RomStart) & 0x7FFFFu;
                for (int j = 0; j < landmarks.Length; j++)
                {
                    if (!reached[j] && romOffset == landmarks[j].offset)
                    {
                        reached[j] = true;
                        TestContext.Out.WriteLine($"[instr {i:N0}] reached {landmarks[j].name} @ 0x{pc:X8} (ROM+0x{romOffset:X5})");
                    }
                }
            }

            TestContext.Out.WriteLine($"After {budget:N0} single-stepped instructions:");
            TestContext.Out.WriteLine($"  Final PC: 0x{machine.Cpu68030.State.PC:X8}");
            TestContext.Out.WriteLine("--- Phase landmarks ---");
            for (int j = 0; j < landmarks.Length; j++)
            {
                TestContext.Out.WriteLine($"  [{(reached[j] ? "X" : " ")}] {landmarks[j].name}");
            }

            // The boot must at minimum reach Phase 1 POST_Start (very early
            // in the reset sequence). If even that doesn't fire, the CPU
            // isn't executing ROM correctly.
            Assert.That(reached[1], Is.True,
                "Boot must reach Phase 1 POST_Start within 1 M instructions.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TraceD2_AtDispatcher_FindUnmatchedDescriptorKey()
        {
            // Diagnostic: single-step boot for N M instructions, log every D2
            // value the CPU has when it reaches the dispatcher key-compare at
            // PC=0x40802F84 (CMP.B (0x13,A1),D2). If one D2.b value dominates
            // the histogram and the "restart from beginning" PC 0x40802F52 is
            // hit repeatedly, that D2.b is what no descriptor matches → tells
            // us which test handler is misbehaving.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Histograms — no LINQ, manual sort later.
            System.Collections.Generic.Dictionary<byte, int> d2bHist = new System.Collections.Generic.Dictionary<byte, int>();
            System.Collections.Generic.Dictionary<uint, int> d2fullHist = new System.Collections.Generic.Dictionary<uint, int>();
            int dispatcherKeyCompares = 0;
            int restartsFromBeginning = 0;

            // First 80 distinct D2 transitions, sample of WHO writes D2.
            System.Collections.Generic.List<(uint pc, uint oldD2, uint newD2)> d2Updates =
                new System.Collections.Generic.List<(uint, uint, uint)>();

            uint prevD2 = machine.Cpu68030.State.D2;
            uint prevPc = machine.Cpu68030.State.PC;

            const int budget = 3_000_000; // 3 M single-stepped instructions

            for (int i = 0; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint d2 = machine.Cpu68030.State.D2;

                if (pc == 0x40802F84u)
                {
                    dispatcherKeyCompares++;
                    byte d2b = (byte)(d2 & 0xFFu);
                    if (d2bHist.TryGetValue(d2b, out int n)) d2bHist[d2b] = n + 1;
                    else d2bHist[d2b] = 1;
                    if (d2fullHist.TryGetValue(d2, out int m)) d2fullHist[d2] = m + 1;
                    else d2fullHist[d2] = 1;
                }
                if (pc == 0x40802F52u) restartsFromBeginning++;

                if (d2 != prevD2 && d2Updates.Count < 80)
                    d2Updates.Add((prevPc, prevD2, d2));

                prevD2 = d2;
                prevPc = pc;
                machine.Run(1);
            }

            TestContext.Out.WriteLine($"After {budget:N0} single-stepped instructions:");
            TestContext.Out.WriteLine($"  Dispatcher key-compare hits at ROM+0x2F84: {dispatcherKeyCompares:N0}");
            TestContext.Out.WriteLine($"  Restart-from-beginning hits at ROM+0x2F52: {restartsFromBeginning:N0}");
            TestContext.Out.WriteLine($"  Distinct D2.b values seen at dispatcher: {d2bHist.Count}");
            TestContext.Out.WriteLine($"  Distinct full D2 values seen at dispatcher: {d2fullHist.Count}");

            // Manual sort (no LINQ) — convert to arrays + bubble for small N.
            byte[] d2bKeys = new byte[d2bHist.Count];
            int[] d2bCounts = new int[d2bHist.Count];
            int idx = 0;
            foreach (System.Collections.Generic.KeyValuePair<byte, int> kv in d2bHist)
            {
                d2bKeys[idx] = kv.Key;
                d2bCounts[idx] = kv.Value;
                idx++;
            }
            for (int a = 0; a < d2bKeys.Length - 1; a++)
            {
                for (int b = 0; b < d2bKeys.Length - 1 - a; b++)
                {
                    if (d2bCounts[b] < d2bCounts[b + 1])
                    {
                        (d2bCounts[b], d2bCounts[b + 1]) = (d2bCounts[b + 1], d2bCounts[b]);
                        (d2bKeys[b], d2bKeys[b + 1]) = (d2bKeys[b + 1], d2bKeys[b]);
                    }
                }
            }
            TestContext.Out.WriteLine("\nD2.b histogram at dispatcher (sorted by count, descending):");
            for (int a = 0; a < d2bKeys.Length; a++)
                TestContext.Out.WriteLine($"  D2.b = 0x{d2bKeys[a]:X2}  ({d2bCounts[a]:N0} hits)");

            // Full-D2 — same manual sort.
            uint[] d2fKeys = new uint[d2fullHist.Count];
            int[] d2fCounts = new int[d2fullHist.Count];
            idx = 0;
            foreach (System.Collections.Generic.KeyValuePair<uint, int> kv in d2fullHist)
            {
                d2fKeys[idx] = kv.Key;
                d2fCounts[idx] = kv.Value;
                idx++;
            }
            for (int a = 0; a < d2fKeys.Length - 1; a++)
            {
                for (int b = 0; b < d2fKeys.Length - 1 - a; b++)
                {
                    if (d2fCounts[b] < d2fCounts[b + 1])
                    {
                        (d2fCounts[b], d2fCounts[b + 1]) = (d2fCounts[b + 1], d2fCounts[b]);
                        (d2fKeys[b], d2fKeys[b + 1]) = (d2fKeys[b + 1], d2fKeys[b]);
                    }
                }
            }
            int topN = d2fKeys.Length < 15 ? d2fKeys.Length : 15;
            TestContext.Out.WriteLine($"\nTop {topN} full D2 values at dispatcher (sorted by count):");
            for (int a = 0; a < topN; a++)
                TestContext.Out.WriteLine($"  D2 = 0x{d2fKeys[a]:X8}  ({d2fCounts[a]:N0} hits)");

            TestContext.Out.WriteLine($"\nFirst {d2Updates.Count} D2 transitions (PC that just executed, old D2 -> new D2):");
            for (int a = 0; a < d2Updates.Count; a++)
            {
                var u = d2Updates[a];
                uint romOff = (u.pc - 0x40000000u) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  PC=ROM+0x{romOff:X5}  D2: 0x{u.oldD2:X8} -> 0x{u.newD2:X8}");
            }

            Assert.That(dispatcherKeyCompares, Is.GreaterThan(0),
                "Boot should reach the dispatcher key-compare PC at least once.");
        }

        [Test]
        [Timeout(900_000)]
        public void RealRom_Boot_Pc_FrequencyHistogram()
        {
            // Single-step boot and build a real per-PC FREQUENCY histogram so
            // we know which addresses are the actual hot loop body (not just
            // visited once). Top-N tells us where to look in Ghidra.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            System.Collections.Generic.Dictionary<uint, int> pcHist = new System.Collections.Generic.Dictionary<uint, int>();
            const int budget = 30_000_000;
            for (int i = 0; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint key = pc & 0x4007FFFFu; // strip upper-mirror bit
                if (pcHist.TryGetValue(key, out int n)) pcHist[key] = n + 1;
                else pcHist[key] = 1;
                machine.Run(1);
                if (machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            uint[] keys = new uint[pcHist.Count];
            int[] counts = new int[pcHist.Count];
            int idx = 0;
            foreach (var kv in pcHist) { keys[idx] = kv.Key; counts[idx] = kv.Value; idx++; }
            // Manual sort top-30 by count desc
            for (int a = 0; a < keys.Length - 1; a++)
                for (int b = 0; b < keys.Length - 1 - a; b++)
                    if (counts[b] < counts[b + 1])
                    {
                        (counts[b], counts[b + 1]) = (counts[b + 1], counts[b]);
                        (keys[b], keys[b + 1]) = (keys[b + 1], keys[b]);
                    }

            TestContext.Out.WriteLine($"PC frequency histogram after {budget:N0} single-stepped instructions:");
            TestContext.Out.WriteLine($"  Distinct PCs: {pcHist.Count}");
            TestContext.Out.WriteLine($"  Top 30 hottest PCs (true frequency, not bucket):");
            int top = Math.Min(30, keys.Length);
            for (int a = 0; a < top; a++)
            {
                uint romOff = keys[a] & 0x7FFFFu;
                double pct = 100.0 * counts[a] / budget;
                TestContext.Out.WriteLine($"  PC=0x{keys[a]:X8} (ROM+0x{romOff:X5})  {counts[a]:N0} hits  ({pct:F2}%)");
            }
            Assert.That(pcHist.Count, Is.GreaterThan(100));
        }

        [Test]
        [Timeout(900_000)]
        public void RealRom_TraceRtc_5MInstr()
        {
            // Captures every byte the BIOS sends to the MacRTC during the
            // boot loop, plus every byte the RTC returns. Used to identify
            // why the BIOS keeps retrying RTC operations.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);

            System.Collections.Generic.Dictionary<byte, int> rxHist = new System.Collections.Generic.Dictionary<byte, int>();
            System.Collections.Generic.Dictionary<byte, int> txHist = new System.Collections.Generic.Dictionary<byte, int>();
            System.Collections.Generic.List<(string dir, byte b)> firstN = new System.Collections.Generic.List<(string, byte)>();

            machine.Rtc.OnByteReceived += b =>
            {
                if (rxHist.TryGetValue(b, out int n)) rxHist[b] = n + 1; else rxHist[b] = 1;
                if (firstN.Count < 40) firstN.Add(("RX", b));
            };
            machine.Rtc.OnByteSent += b =>
            {
                if (txHist.TryGetValue(b, out int n)) txHist[b] = n + 1; else txHist[b] = 1;
                if (firstN.Count < 40) firstN.Add(("TX", b));
            };

            // Also trace VIA1 Port B writes — if the chip mappings are wrong,
            // OnPortBOutput won't fire even though the CPU is doing the bit-bang.
            int via1PortBWrites = 0;
            byte lastPortB = 0;
            int distinctPortBValues = 0;
            System.Collections.Generic.HashSet<byte> uniquePortB = new System.Collections.Generic.HashSet<byte>();
            machine.Via1.OnPortBOutput += (data, mask) =>
            {
                via1PortBWrites++;
                if (uniquePortB.Add(data)) distinctPortBValues++;
                lastPortB = data;
            };

            machine.Reset();
            const int budget = 5_000_000;
            for (int i = 0; i < budget; i++)
            {
                machine.Run(1);
                if (machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            int rxSum = 0; foreach (var kv in rxHist) rxSum += kv.Value;
            int txSum = 0; foreach (var kv in txHist) txSum += kv.Value;
            TestContext.Out.WriteLine($"After {budget:N0} instructions:");
            TestContext.Out.WriteLine($"  VIA1.OnPortBOutput fired: {via1PortBWrites:N0} times");
            TestContext.Out.WriteLine($"  Distinct Port B values written: {distinctPortBValues}");
            TestContext.Out.WriteLine($"  Last Port B value: 0x{lastPortB:X2}");
            TestContext.Out.WriteLine($"  RTC RX bytes total: {rxSum:N0}, TX bytes total: {txSum:N0}");
            TestContext.Out.WriteLine();
            TestContext.Out.WriteLine("RX byte histogram (command + write-payload bytes sent to RTC):");
            DumpSortedHist(rxHist);
            TestContext.Out.WriteLine("TX byte histogram (read-response bytes RTC returns):");
            DumpSortedHist(txHist);
            TestContext.Out.WriteLine($"First {firstN.Count} transitions (chronological):");
            for (int i = 0; i < firstN.Count; i++)
                TestContext.Out.WriteLine($"  [{i,2}] {firstN[i].dir} 0x{firstN[i].b:X2}");

            Assert.That(rxHist.Count + txHist.Count, Is.GreaterThan(0));
        }

        static void DumpSortedHist(System.Collections.Generic.Dictionary<byte, int> d)
        {
            byte[] keys = new byte[d.Count];
            int[] counts = new int[d.Count];
            int idx = 0;
            foreach (var kv in d) { keys[idx] = kv.Key; counts[idx] = kv.Value; idx++; }
            for (int a = 0; a < keys.Length - 1; a++)
                for (int b = 0; b < keys.Length - 1 - a; b++)
                    if (counts[b] < counts[b + 1])
                    {
                        (counts[b], counts[b + 1]) = (counts[b + 1], counts[b]);
                        (keys[b], keys[b + 1]) = (keys[b + 1], keys[b]);
                    }
            for (int a = 0; a < keys.Length; a++)
                TestContext.Out.WriteLine($"  0x{keys[a]:X2}  {counts[a]:N0} hits");
            TestContext.Out.WriteLine();
        }

        [Test]
        [Timeout(900_000)]
        public void RealRom_Boot_TrackAllPcs_SingleStep()
        {
            // Single-step boot, track every distinct PC bucket visited. Doesn't
            // suffer batch-end sampling artifact — gives true reach picture.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            System.Collections.Generic.HashSet<uint> bucketsHit = new System.Collections.Generic.HashSet<uint>();
            uint highWaterRomOff = 0;
            uint highWaterPc = 0;

            const int budget = 300_000_000;  // 300 M single-stepped
            for (int i = 0; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint romOff = (pc - 0x40000000u) & 0x7FFFFu;
                bucketsHit.Add(pc & ~0xFu);
                if (romOff > highWaterRomOff && pc >= 0x40000000u && pc < 0x50000000u)
                {
                    highWaterRomOff = romOff;
                    highWaterPc = pc;
                }
                machine.Run(1);
                if (machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            TestContext.Out.WriteLine($"After {budget:N0} single-stepped instructions:");
            TestContext.Out.WriteLine($"  Final PC: 0x{machine.Cpu68030.State.PC:X8}");
            TestContext.Out.WriteLine($"  Distinct 16-byte PC buckets visited: {bucketsHit.Count}");
            TestContext.Out.WriteLine($"  High-water ROM offset reached: 0x{highWaterRomOff:X5} (PC=0x{highWaterPc:X8})");

            // Check key landmarks (any in the set?)
            (uint offset, string name)[] landmarks = new (uint, string)[]
            {
                (0x434E4u, "DiagMonitor_Entry"),
                (0x43DCEu, "BP0 trigger (DiagMon poll)"),
                (0x44424u, "Phase 7 SCC Init"),
                (0x444D2u, "Phase 10 ADB Init"),
                (0x0010Eu, "Phase 11 Config Store"),
                (0x00124u, "Phase 12 Config Tables"),
                (0x00128u, "Phase 13 VIA/RBV Init"),
                (0x00182u, "Phase 19 Exception Vectors"),
            };
            TestContext.Out.WriteLine("Landmarks:");
            foreach (var l in landmarks)
            {
                uint absLow = 0x40000000u | l.offset;
                uint absUpper = 0x40800000u | l.offset;
                bool hit = bucketsHit.Contains(absLow & ~0xFu) || bucketsHit.Contains(absUpper & ~0xFu);
                TestContext.Out.WriteLine($"  [{(hit ? "X" : " ")}] ROM+0x{l.offset:X5}  {l.name}");
            }

            Assert.That(bucketsHit.Count, Is.GreaterThan(100), "Boot should visit many PC buckets");
        }

        [Test]
        [Timeout(900_000)]
        public void RealRom_Boot_DistinctPcSet_NoStallDetector()
        {
            // The previous stall detector was misleading because frequent PC=0x4C0C
            // hits are normal (it's a hot MMU mode-switch function called from outer
            // loops). This test records the SET of distinct PC buckets seen in the
            // last N batches — if the set is large, boot is progressing; if small,
            // it really is stuck.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            System.Collections.Generic.Dictionary<uint, int> pcHist = new System.Collections.Generic.Dictionary<uint, int>();
            uint highWater = 0;
            uint highWaterMirror = 0;

            const int batchSize = 1_000_000;
            const long totalBudget = 500_000_000L;

            for (long total = 0; total < totalBudget; total += batchSize)
            {
                long executed = machine.Run(batchSize);
                if (executed == 0) break;
                uint pc = machine.Cpu68030.State.PC;
                uint mirror = pc & 0x4007FFFFu;
                if (mirror > highWaterMirror)
                {
                    highWaterMirror = mirror;
                    highWater = pc;
                }
                uint bucket = pc & ~0xFu;
                if (pcHist.TryGetValue(bucket, out int n)) pcHist[bucket] = n + 1;
                else pcHist[bucket] = 1;
            }

            TestContext.Out.WriteLine($"Final PC: 0x{machine.Cpu68030.State.PC:X8}");
            TestContext.Out.WriteLine($"High-water PC mirror: 0x{highWaterMirror:X8} (last at 0x{highWater:X8})");
            TestContext.Out.WriteLine($"Distinct PC buckets seen: {pcHist.Count}");

            // Top 15 hottest buckets — manual sort (no LINQ)
            uint[] keys = new uint[pcHist.Count];
            int[] counts = new int[pcHist.Count];
            int idx = 0;
            foreach (var kv in pcHist) { keys[idx] = kv.Key; counts[idx] = kv.Value; idx++; }
            for (int a = 0; a < keys.Length - 1; a++)
                for (int b = 0; b < keys.Length - 1 - a; b++)
                    if (counts[b] < counts[b + 1])
                    {
                        (counts[b], counts[b + 1]) = (counts[b + 1], counts[b]);
                        (keys[b], keys[b + 1]) = (keys[b + 1], keys[b]);
                    }
            int top = Math.Min(15, keys.Length);
            TestContext.Out.WriteLine("Top hottest PC buckets:");
            for (int a = 0; a < top; a++)
                TestContext.Out.WriteLine($"  PC=0x{keys[a]:X8}  ROM+0x{keys[a] & 0x7FFFFu:X5}  ({counts[a]} batch samples)");

            Assert.That(pcHist.Count, Is.GreaterThan(1), "Boot should visit multiple PC areas");
        }

        [Test]
        [Timeout(900_000)]
        public void RealRom_Boot_LandmarkProgress_Over1BInstructions()
        {
            // Bump the boot budget to 1 B instructions to see if BP10's
            // downstream stall at ROM+0x43250 (RAM sizing) is genuine stalling
            // or just slow progress. If a NEW landmark is reached past
            // ROM+0x43250, boot is just slow — schedule a proper landmark
            // gate. If still no landmark crossed, the loop is pathological.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            (uint offset, string name)[] landmarks = new (uint, string)[]
            {
                (0x43250u, "current stall (RAM sizing inner loop)"),
                (0x434E4u, "DiagMonitor_Entry"),
                (0x43DCEu, "BP0 trigger (DiagMon poll)"),
                (0x44424u, "SCC Init"),
                (0x44480u, "VIA Timer"),
                (0x444D2u, "ADB Init"),
                (0x0010Eu, "Phase 11 Config Store"),
                (0x00182u, "Phase 19 Exception Vectors"),
            };
            bool[] reached = new bool[landmarks.Length];

            const int batchSize = 1_000_000;
            const int totalBudget = 1_000_000_000; // 1 B instructions

            uint highWaterPc = 0;

            for (int chunks = 0; chunks < totalBudget / batchSize; chunks++)
            {
                long executed = machine.Run(batchSize);
                if (executed == 0) break;

                uint pc = machine.Cpu68030.State.PC;
                uint romOffset = (pc - 0x40000000u) & 0x7FFFFu;
                if (romOffset > highWaterPc) highWaterPc = romOffset;

                for (int j = 0; j < landmarks.Length; j++)
                {
                    if (!reached[j] && romOffset == landmarks[j].offset)
                    {
                        reached[j] = true;
                        TestContext.Out.WriteLine($"[{(long)chunks * batchSize:N0}] reached {landmarks[j].name} @ 0x{pc:X8}");
                    }
                }
            }

            TestContext.Out.WriteLine($"Final PC: 0x{machine.Cpu68030.State.PC:X8}");
            TestContext.Out.WriteLine($"High-water ROM offset seen: 0x{highWaterPc:X5}");
            TestContext.Out.WriteLine("Landmarks:");
            for (int j = 0; j < landmarks.Length; j++)
                TestContext.Out.WriteLine($"  [{(reached[j] ? "X" : " ")}] ROM+0x{landmarks[j].offset:X5}  {landmarks[j].name}");

            Assert.That(machine.OverlayEnabled, Is.False);
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_CaptureState_At_PMMU_Stall_4C0C()
        {
            // After the I/O rebase, boot reaches a new stall at ROM+0x4C0C — right
            // after the ROM enables PMMU via pmove TC. Capture CPU state to see
            // whether MMU translation is breaking the next memory access.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            int captures = 0;
            const int budget = 3_000_000;
            for (int i = 0; i < budget && captures < 3; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint pcLow = pc & 0x4007FFFFu;
                if (pcLow == 0x40004C0Cu || pcLow == 0x40004BFCu || pcLow == 0x40004C02u || pcLow == 0x40004C06u)
                {
                    captures++;
                    var s = machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"capture #{captures} at PC=0x{pc:X8} (ROM+0x{pcLow & 0x7FFFFu:X5}):");
                    TestContext.Out.WriteLine($"  D0=0x{s.D0:X8}  D1=0x{s.D1:X8}  D2=0x{s.D2:X8}");
                    TestContext.Out.WriteLine($"  A0=0x{s.A0:X8}  A1=0x{s.A1:X8}  SSP=0x{s.SSP:X8}");
                    TestContext.Out.WriteLine($"  TC=0x{s.TC:X8}  CRP=0x{s.CRP:X8}  CRPLimit=0x{s.CRPLimit:X8}");
                    TestContext.Out.WriteLine($"  SRP=0x{s.SRP:X8}  SRPLimit=0x{s.SRPLimit:X8}");
                    TestContext.Out.WriteLine($"  ITT0=0x{s.ITT0:X8}  ITT1=0x{s.ITT1:X8}");
                    TestContext.Out.WriteLine($"  MmuEnabled={s.MmuEnabled}  SupervisorFlag={s.SupervisorFlag}  FunctionCode={s.FunctionCode}");
                    // Read first 4 descriptor longs from CRP via physical bus
                    if (s.CRP < 0x800000u)
                    {
                        uint d0 = ((uint)machine.Bus.ReadMemory(s.CRP) << 24) | ((uint)machine.Bus.ReadMemory(s.CRP + 1) << 16) | ((uint)machine.Bus.ReadMemory(s.CRP + 2) << 8) | machine.Bus.ReadMemory(s.CRP + 3);
                        uint d4 = ((uint)machine.Bus.ReadMemory(s.CRP + 4) << 24) | ((uint)machine.Bus.ReadMemory(s.CRP + 5) << 16) | ((uint)machine.Bus.ReadMemory(s.CRP + 6) << 8) | machine.Bus.ReadMemory(s.CRP + 7);
                        TestContext.Out.WriteLine($"  CRP[0]=0x{d0:X8}  CRP[4]=0x{d4:X8}  (RAM physical reads)");
                    }
                }
                machine.Run(1);
            }
            TestContext.Out.WriteLine($"Captured {captures} samples in {budget:N0} instructions. Final PC=0x{machine.Cpu68030.State.PC:X8}");
            Assert.That(captures, Is.GreaterThan(0), "Boot should reach the PMMU enable area.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TracePcFrom_4C0C_100steps()
        {
            // From PC=0x40804C0C, single-step 100 instructions and log every distinct
            // PC transition to see the actual code path. This avoids the batch-end
            // sampling confusion that made it look like a stall.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            uint stallPc = 0x40804C0Cu;
            const int budget = 5_000_000;
            for (int i = 0; i < budget; i++)
            {
                if (machine.Cpu68030.State.PC == stallPc) break;
                machine.Run(1);
            }
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(stallPc));

            // Trace 200 single-step instructions, logging every PC.
            TestContext.Out.WriteLine($"Starting trace from PC=0x{stallPc:X8}:");
            uint prevPc = 0;
            int step = 0;
            for (int i = 0; i < 200; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != prevPc)
                {
                    TestContext.Out.WriteLine($"  step {step}: PC=0x{pc:X8} (ROM+0x{(pc & 0x7FFFFu):X5})");
                    prevPc = pc;
                }
                step++;
                machine.Run(1);
            }
            TestContext.Out.WriteLine($"Final PC: 0x{machine.Cpu68030.State.PC:X8}");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_SimulateWriteAt_4C0C()
        {
            // Walk boot until PC = 0x40804C0C, then DIRECTLY do machine.Bus.WriteMemory(0xCB2, 0)
            // and verify RAM[0xCB2] receives 0. If yes, the walker is fine — issue is elsewhere
            // (maybe instruction not executing). If no, walker is broken.
            //
            // Also: try calling Cpu.ExecuteOneSafe ONCE manually after pumping to stall PC,
            // and check whether PC advances past 0x4C0C.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            uint stallPc = 0x40804C0Cu;
            const int budget = 5_000_000;
            for (int i = 0; i < budget; i++)
            {
                if (machine.Cpu68030.State.PC == stallPc) break;
                machine.Run(1);
            }

            uint pc = machine.Cpu68030.State.PC;
            TestContext.Out.WriteLine($"Reached PC=0x{pc:X8} (expected 0x{stallPc:X8})");
            Assert.That(pc, Is.EqualTo(stallPc), "Should reach stall PC within budget");

            // Now try to step exactly ONE instruction.
            byte beforeCb2 = machine.Bus.ReadMemory(0x0CB2u);
            uint d1Before = machine.Cpu68030.State.D1;
            TestContext.Out.WriteLine($"BEFORE step: RAM[0xCB2]=0x{beforeCb2:X2}, D1.b=0x{d1Before & 0xFF:X2}");

            int cyclesUsed = machine.Cpu68030.ExecuteOneSafe();

            byte afterCb2 = machine.Bus.ReadMemory(0x0CB2u);
            uint pcAfter = machine.Cpu68030.State.PC;
            TestContext.Out.WriteLine($"AFTER step: PC=0x{pcAfter:X8} (advance={pcAfter - pc}), RAM[0xCB2]=0x{afterCb2:X2}, cycles={cyclesUsed}");
            TestContext.Out.WriteLine($"  Cpu.State.HaltedFlag = {machine.Cpu68030.State.HaltedFlag}");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_CaptureState_AtStall_4C0C()
        {
            // Walk boot until PC stalls at 0x40804C0C, then capture state THERE.
            // Earlier capture caught state during PMOVE; this catches state AT the
            // faulting write to confirm whether we're bus-error-looping.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            int captures = 0;
            uint stallPc = 0x40804C0Cu;
            const int budget = 5_000_000;
            for (int i = 0; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == stallPc && captures < 3)
                {
                    captures++;
                    var s = machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"capture #{captures} AT STALL PC=0x{pc:X8}:");
                    TestContext.Out.WriteLine($"  D0=0x{s.D0:X8}  D1=0x{s.D1:X8}");
                    TestContext.Out.WriteLine($"  A0=0x{s.A0:X8}  SSP=0x{s.SSP:X8}");
                    TestContext.Out.WriteLine($"  TC=0x{s.TC:X8}  CRP=0x{s.CRP:X8}");
                    TestContext.Out.WriteLine($"  MmuEnabled={s.MmuEnabled}  Supervisor={s.SupervisorFlag}  FC={s.FunctionCode}");
                    TestContext.Out.WriteLine($"  HaltedFlag={s.HaltedFlag}  StopFlag={s.StopFlag}");
                    // Read 0xCB2 directly via bus (physical) to see what's there
                    byte cb2 = machine.Bus.ReadMemory(0x0CB2u);
                    TestContext.Out.WriteLine($"  RAM[0x0CB2] (physical) = 0x{cb2:X2}");
                    // Read bus error vector (VBR + 0x8)
                    uint vbr = s.VBR;
                    uint busErrVecAddr = vbr + 0x8;
                    uint busErrHandler = ((uint)machine.Bus.ReadMemory(busErrVecAddr) << 24)
                                       | ((uint)machine.Bus.ReadMemory(busErrVecAddr + 1) << 16)
                                       | ((uint)machine.Bus.ReadMemory(busErrVecAddr + 2) << 8)
                                       | machine.Bus.ReadMemory(busErrVecAddr + 3);
                    TestContext.Out.WriteLine($"  VBR=0x{vbr:X8}, BusErrVec @ 0x{busErrVecAddr:X8} = 0x{busErrHandler:X8}");
                    // Read top of stack to see what saved
                    if (s.SSP >= 0x100 && s.SSP < 0x800000)
                    {
                        uint sp = s.SSP;
                        for (int j = 0; j < 6; j++)
                        {
                            uint addr = sp + (uint)(j * 4);
                            uint val = ((uint)machine.Bus.ReadMemory(addr) << 24)
                                     | ((uint)machine.Bus.ReadMemory(addr + 1) << 16)
                                     | ((uint)machine.Bus.ReadMemory(addr + 2) << 8)
                                     | machine.Bus.ReadMemory(addr + 3);
                            TestContext.Out.WriteLine($"    SSP+{j * 4}: 0x{addr:X8} = 0x{val:X8}");
                        }
                    }
                }
                machine.Run(1);
                if (machine.Cpu68030.State.HaltedFlag != 0) break;
            }
            TestContext.Out.WriteLine($"Final PC=0x{machine.Cpu68030.State.PC:X8}, captures={captures}");
        }

        [Test]
        public void Verify_Via1_Ier_Mapped_At_HighMirror_50F01C00()
        {
            // VIA1 IER address per NetBSD viareg.h: IOBase + vIER = 0x50F00000 + 0x1C00.
            // POST reads from this address. If our chip isn't mapped there, read
            // returns the unmapped-bus default and POST self-tests fail.
            MacIIciMachine machine = new MacIIciMachine();
            machine.Reset();

            byte ier = machine.Bus.ReadMemory(0x50F01C00u); // NetBSD vIER address
            TestContext.Out.WriteLine($"VIA1 IER read at 0x50F01C00 (NetBSD/POST) = 0x{ier:X2}");

            // 6522 spec: IER read forces bit 7 high → 0x80 on fresh reset.
            // Per NetBSD viareg.h line 146: VIA1_addr at PA 0x50f00000.
            Assert.That(ier, Is.EqualTo((byte)0x80),
                "VIA1 must be mapped at NetBSD's IOBase 0x50F00000 — POST/NetBSD both read here.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_CaptureA2_AtPostTestHandlerEntry()
        {
            // Captures A2 (the chip register address being self-tested) every
            // time PC reaches the POST test handler entry. The handler does
            // walking-1 / NEG / cmp on (A2). If we know A2's value we can
            // identify which chip register is failing.
            //
            // Handler addresses of interest:
            //   ROM+0x3122 — full handler (moveq #0,D2; tst.b (A2+D2); ...)
            //   ROM+0x3150 — alternate handler (called from 0x2FB2 path)
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            System.Collections.Generic.Dictionary<uint, int> a2Hist3122 = new System.Collections.Generic.Dictionary<uint, int>();
            System.Collections.Generic.Dictionary<uint, int> a2Hist3150 = new System.Collections.Generic.Dictionary<uint, int>();
            System.Collections.Generic.Dictionary<uint, int> d2Hist3122 = new System.Collections.Generic.Dictionary<uint, int>();
            int hits3122_movEq = 0;  // entry at 0x3122 (with moveq #0, D2)
            int hits3124_skip = 0;   // entry at 0x3124 (skipping moveq, D2 preserved)
            int hits3122 = 0;
            int hits3150 = 0;

            const int budget = 5_000_000;
            for (int i = 0; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint a2 = machine.Cpu68030.State.A2;
                // Boot runs in upper-mirror; PC-relative JMPs keep us there.
                // Check both lower (Ghidra base) and upper (runtime) mirror PCs.
                uint pcLow = pc & 0x4007FFFFu; // mask to lower mirror equivalent
                if (pcLow == 0x40003122u)
                {
                    hits3122_movEq++;
                    hits3122++;
                    if (a2Hist3122.TryGetValue(a2, out int n)) a2Hist3122[a2] = n + 1;
                    else a2Hist3122[a2] = 1;
                    uint d2 = machine.Cpu68030.State.D2;
                    if (d2Hist3122.TryGetValue(d2, out int dn)) d2Hist3122[d2] = dn + 1;
                    else d2Hist3122[d2] = 1;
                }
                else if (pcLow == 0x40003124u)
                {
                    hits3124_skip++;
                    hits3122++;
                    if (a2Hist3122.TryGetValue(a2, out int n)) a2Hist3122[a2] = n + 1;
                    else a2Hist3122[a2] = 1;
                    uint d2 = machine.Cpu68030.State.D2;
                    if (d2Hist3122.TryGetValue(d2, out int dn)) d2Hist3122[d2] = dn + 1;
                    else d2Hist3122[d2] = 1;
                }
                else if (pcLow == 0x40003150u)
                {
                    hits3150++;
                    if (a2Hist3150.TryGetValue(a2, out int n)) a2Hist3150[a2] = n + 1;
                    else a2Hist3150[a2] = 1;
                }
                machine.Run(1);
            }

            TestContext.Out.WriteLine($"After {budget:N0} single-stepped instructions:");
            TestContext.Out.WriteLine($"  Hits at ROM+0x3122 (moveq entry, bit-11 path):  {hits3122_movEq:N0}");
            TestContext.Out.WriteLine($"  Hits at ROM+0x3124 (skip-moveq, test setup):    {hits3124_skip:N0}");
            TestContext.Out.WriteLine($"  Hits at ROM+0x3150 (alt handler):        {hits3150:N0}");
            TestContext.Out.WriteLine($"  Distinct A2 values at 0x3122/0x3124: {a2Hist3122.Count}");
            foreach (System.Collections.Generic.KeyValuePair<uint, int> kv in a2Hist3122)
                TestContext.Out.WriteLine($"    A2 = 0x{kv.Key:X8}  ({kv.Value:N0} times)");
            TestContext.Out.WriteLine($"  Distinct D2 values at 0x3122/0x3124: {d2Hist3122.Count}");
            foreach (System.Collections.Generic.KeyValuePair<uint, int> kv in d2Hist3122)
                TestContext.Out.WriteLine($"    D2 = 0x{kv.Key:X8}  ({kv.Value:N0} times)");
            TestContext.Out.WriteLine($"  Distinct A2 values at 0x3150: {a2Hist3150.Count}");
            foreach (System.Collections.Generic.KeyValuePair<uint, int> kv in a2Hist3150)
                TestContext.Out.WriteLine($"    A2 = 0x{kv.Key:X8}  ({kv.Value:N0} times)");

            Assert.That(hits3122 + hits3150, Is.GreaterThan(0), "Test handler must be reached at least once.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_CaptureRegs_AtRomOffset_43250_DuringStall()
        {
            // Walk boot to the new (post-BP10) stall at ROM+0x43250 and dump
            // A0, A1, A2, D0, D1, D2 at the hot PC. Tells us whether the loop
            // step (D0) is zero or whether A0/A1 bracket an unusable region.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            int capturedCount = 0;
            const int budget = 5_000_000;
            for (int i = 0; i < budget && capturedCount < 5; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == 0x40843250u || pc == 0x40843248u)
                {
                    capturedCount++;
                    var s = machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"capture #{capturedCount} at PC=0x{pc:X8} (ROM+0x{(pc - 0x40000000u) & 0x7FFFFu:X5}):");
                    TestContext.Out.WriteLine($"  D0=0x{s.D0:X8}  D1=0x{s.D1:X8}  D2=0x{s.D2:X8}  D6=0x{s.D6:X8}");
                    TestContext.Out.WriteLine($"  A0=0x{s.A0:X8}  A1=0x{s.A1:X8}  A2=0x{s.A2:X8}  A6=0x{s.A6:X8}  SSP=0x{s.SSP:X8}");
                }
                machine.Run(1);
            }
            TestContext.Out.WriteLine($"Captured {capturedCount} samples in {budget:N0} instructions; final PC=0x{machine.Cpu68030.State.PC:X8}");
            Assert.That(capturedCount, Is.GreaterThan(0), "Boot should reach the post-BP10 hot loop within the budget.");
        }

        [Test]
        public void RealRom_DisassembleHotLoop_AtRomOffset_43200_to_43300()
        {
            // Diagnostic for BP10's downstream stall — boot now stalls at
            // ROM+0x43250 instead of the old Phase 3 hot loop. Dump the
            // surrounding region.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            machine.Run(1); // disable overlay via reset-vector read

            MC68KDisassembler disasm = new MC68KDisassembler(machine.Bus, CpuLevel.M68030);
            uint start = 0x40843100u;
            uint end = 0x40843270u;

            TestContext.Out.WriteLine($"Disassembly of ROM+0x{(start & 0x7FFFFu):X5}..0x{(end & 0x7FFFFu):X5}:");
            System.Collections.Generic.Dictionary<uint, string> lines = disasm.Disassemble(start, end);
            System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(lines.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                uint pc = keys[i];
                uint romOff = (pc - 0x40000000u) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  ROM+0x{romOff:X5} (0x{pc:X8}): {lines[pc]}");
            }
            Assert.That(lines.Count, Is.GreaterThan(0));
        }

        [Test]
        public void RealRom_DisassembleHotLoop_AtRomOffset_2F50_to_3150()
        {
            // Diagnostic: print the disassembly of the Phase 3 hot-loop region
            // (ROM+0x2F50..0x3150) so we can see what the CPU is actually
            // executing. The boot trace shows these PC buckets are hottest:
            //   0x2F80, 0x2F70, 0x3130, 0x3140, 0x3120, 0x2F50, 0x2F60, 0x2F30,
            //   0x3040, 0x3070
            // The doc analyzes POST_RunTestDispatch entry (0x2F18) and the
            // resume-from-failure path (0x2F22-0x2F50) but NOT the
            // "run from beginning" path at 0x2F52+. That path is the suspect.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);

            // Disassembler reads through the bus, so the ROM-overlay must be
            // disabled first (otherwise PC<0x100000 hits the overlay, not ROM).
            // Cleanest way: do one Reset then a small Run to fire the
            // RomBootOverlayTrigger via the reset-vector fetch.
            machine.Reset();
            machine.Run(1);

            MC68KDisassembler disasm = new MC68KDisassembler(machine.Bus, CpuLevel.M68030);
            uint start = 0x40802F50u;
            uint end = 0x40803150u;

            TestContext.Out.WriteLine($"Disassembly of ROM+0x{(start & 0x7FFFFu):X5}..0x{(end & 0x7FFFFu):X5}:");
            System.Collections.Generic.Dictionary<uint, string> lines = disasm.Disassemble(start, end);
            // Print in PC order.
            System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(lines.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                uint pc = keys[i];
                uint romOff = (pc - 0x40000000u) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  ROM+0x{romOff:X5} (0x{pc:X8}): {lines[pc]}");
            }

            Assert.That(lines.Count, Is.GreaterThan(0), "Disassembler returned no instructions.");
        }

        [Test]
        public void RealRom_DisassembleSubroutines_CalledFromHotLoop()
        {
            // The state-machine loop at PC=0x40842AA4 calls subroutines via
            // PC-relative JMPs. They are responsible for setting D7 bits
            // 16/17 (and others). Dump them so we can see what hardware
            // they poll.
            //
            // From the loop:
            //   0x429AC: JMP ($049A,PC)  -> target = 0x429AE + 0x49A = 0x42E48
            //   0x429B4: JMP ($04C0,PC)  -> target = 0x429B6 + 0x4C0 = 0x42E76
            //   0x429BC: JMP ($05AC,PC)  -> target = 0x429BE + 0x5AC = 0x42F6A (already in 42A00..42FA0 dump)
            //   0x42A02: JMP ($05B4,PC)  -> target = 0x42A04 + 0x5B4 = 0x42FB8
            //   0x42A7C: JMP ($0458,PC)  -> target = 0x42A7E + 0x458 = 0x42ED6
            //   0x42A8A: JMP ($044A,PC)  -> target = 0x42A8C + 0x44A = 0x42ED6 (same)
            //   0x42A98: JMP ($0568,PC)  -> target = 0x42A9A + 0x568 = 0x43002
            //   0x42AB6: JMP ($0486,PC)  -> target = 0x42AB8 + 0x486 = 0x42F3E
            //   0x42AC6: JMP ($042A,PC)  -> target = 0x42AC8 + 0x42A = 0x42EF2
            //   0x42ADA: JMP ($0526,PC)  -> target = 0x42ADC + 0x526 = 0x43002 (same)
            // So the unique targets are: 0x42E48, 0x42E76, 0x42ED6, 0x42EF2,
            // 0x42F3E, 0x42FB8, 0x43002. Dump 0x42E40..0x43080 to cover.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            machine.Run(1);

            MC68KDisassembler disasm = new MC68KDisassembler(machine.Bus, CpuLevel.M68030);
            uint start = 0x40842E40u;
            uint end = 0x40843080u;

            TestContext.Out.WriteLine($"Disassembly of ROM+0x{(start & 0x7FFFFu):X5}..0x{(end & 0x7FFFFu):X5}:");
            System.Collections.Generic.Dictionary<uint, string> lines = disasm.Disassemble(start, end);
            System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(lines.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                uint pc = keys[i];
                uint romOff = (pc - 0x40000000u) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  ROM+0x{romOff:X5} (0x{pc:X8}): {lines[pc]}");
            }
            Assert.That(lines.Count, Is.GreaterThan(0));
        }

        [Test]
        public void RealRom_DisassembleHotLoop_AtRomOffset_42A00_to_42FA0()
        {
            // Diagnostic for the post-RTC-fix stall. After the AppleADBModem
            // wiring landed (2026-05-18 PM2) the CPU still spins at
            // PC=0x40842AA4 with hot PC buckets at:
            //   ROM+0x42F70, 0x42AA0, 0x429B0, 0x42F60, 0x42F90, 0x42B20
            // None of these match the previously-documented RTC bit-bang
            // regions (0xB23A / 0x44538 / 0x44556 / 0x44CB6). Dump the
            // surrounding code so we can identify the polled register.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            machine.Run(1); // disable overlay via reset-vector read

            MC68KDisassembler disasm = new MC68KDisassembler(machine.Bus, CpuLevel.M68030);
            uint start = 0x408429A0u;
            uint end = 0x40842FA0u;

            TestContext.Out.WriteLine($"Disassembly of ROM+0x{(start & 0x7FFFFu):X5}..0x{(end & 0x7FFFFu):X5}:");
            System.Collections.Generic.Dictionary<uint, string> lines = disasm.Disassemble(start, end);
            System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(lines.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                uint pc = keys[i];
                uint romOff = (pc - 0x40000000u) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  ROM+0x{romOff:X5} (0x{pc:X8}): {lines[pc]}");
            }
            Assert.That(lines.Count, Is.GreaterThan(0));
        }

        [Test]
        public void RealRom_TraceHotLoop_42AA4_DumpVia1AndD7()
        {
            // Diagnostic for the post-AppleADBModem-wiring stall. The CPU
            // spins in a state machine driven by D7 bits 16 and 17 (see
            // RealRom_DisassembleHotLoop_AtRomOffset_42A00_to_42FA0). One of
            // those bits is supposed to get set by an interrupt handler.
            //
            // Dump VIA1's interrupt state (IFR / IER / ACR / PCR / SR /
            // timer counts) at the stall point, and watch D7 over the next
            // 1000 instructions to see if it ever changes.
            //
            // VIA1 register layout in the IIci: base 0x50000000, stride 0x200.
            //   Reg 0x0 = ORB         (offset 0x000)
            //   Reg 0xB = ACR         (offset 0x1600)
            //   Reg 0xC = PCR         (offset 0x1800)
            //   Reg 0xD = IFR         (offset 0x1A00)
            //   Reg 0xE = IER         (offset 0x1C00)
            //   Reg 0xA = SR          (offset 0x1400)
            //   Reg 0x4 = T1C-L       (offset 0x0800)
            //   Reg 0x8 = T2C-L       (offset 0x1000)
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Walk until the CPU enters the hot loop (PC == 0x40842AA4).
            const uint TargetPc = 0x40842AA4u;
            long stepped = 0;
            const long maxSteps = 200_000_000L;
            while (stepped < maxSteps && machine.Cpu68030.State.PC != TargetPc)
            {
                machine.Run(1);
                stepped++;
            }

            if (machine.Cpu68030.State.PC != TargetPc)
            {
                TestContext.Out.WriteLine($"FAILED to reach 0x{TargetPc:X8} in {maxSteps:N0} instructions. Final PC: 0x{machine.Cpu68030.State.PC:X8}");
                Assert.Inconclusive("Could not reach hot-loop PC.");
                return;
            }

            TestContext.Out.WriteLine($"Reached 0x{TargetPc:X8} after {stepped:N0} instructions.");
            TestContext.Out.WriteLine($"  D7 = 0x{machine.Cpu68030.State.D7:X8}  (bit16={((machine.Cpu68030.State.D7 >> 16) & 1)} bit17={((machine.Cpu68030.State.D7 >> 17) & 1)} bit22={((machine.Cpu68030.State.D7 >> 22) & 1)})");
            TestContext.Out.WriteLine($"  IPL = {machine.Cpu68030.State.InterruptMask}");

            // Dump VIA1 registers via the bus (reads through the chip).
            const uint Via1Base = 0x50F00000u;
            byte ifr = machine.Bus.ReadMemory(Via1Base + 0x1A00u);
            byte ier = machine.Bus.ReadMemory(Via1Base + 0x1C00u);
            byte acr = machine.Bus.ReadMemory(Via1Base + 0x1600u);
            byte pcr = machine.Bus.ReadMemory(Via1Base + 0x1800u);
            byte sr = machine.Bus.ReadMemory(Via1Base + 0x1400u);
            byte t1l = machine.Bus.ReadMemory(Via1Base + 0x0800u);
            byte t1h = machine.Bus.ReadMemory(Via1Base + 0x0A00u);
            byte t2l = machine.Bus.ReadMemory(Via1Base + 0x1000u);
            byte t2h = machine.Bus.ReadMemory(Via1Base + 0x1200u);
            TestContext.Out.WriteLine($"  VIA1 IFR=0x{ifr:X2}  IER=0x{ier:X2}  ACR=0x{acr:X2}  PCR=0x{pcr:X2}  SR=0x{sr:X2}");
            TestContext.Out.WriteLine($"  VIA1 T1=0x{t1h:X2}{t1l:X2}  T2=0x{t2h:X2}{t2l:X2}");

            // Single-step 1000 instructions; log PC + D7 every time D7 changes.
            uint lastD7 = machine.Cpu68030.State.D7;
            uint origD7 = lastD7;
            int changes = 0;
            for (int i = 0; i < 1000; i++)
            {
                machine.Run(1);
                uint d7 = machine.Cpu68030.State.D7;
                if (d7 != lastD7)
                {
                    changes++;
                    if (changes <= 20)
                    {
                        TestContext.Out.WriteLine($"  [step +{i}] PC=0x{machine.Cpu68030.State.PC:X8} D7: 0x{lastD7:X8} -> 0x{d7:X8} (diff=0x{(lastD7 ^ d7):X8})");
                    }
                    lastD7 = d7;
                }
            }
            TestContext.Out.WriteLine($"D7 changed {changes} times in 1000 instructions. Original D7=0x{origD7:X8}, final D7=0x{lastD7:X8}.");

            Assert.That(stepped, Is.LessThan(maxSteps), "Did reach the hot loop within the budget.");
        }

        [Test]
        public void RealRom_CaptureD2_AtPostRouteResultEntry()
        {
            // Ghidra analysis (2026-05-18 PM3) identified POST_RouteResult at
            // ROM+0x008E0 (0x400008E0 in Ghidra's image, 0x408008E0 in our
            // mirrored image): it reads D2.high, adds 3, and BTSTs into
            // DIAG_ROUTING_MASK = 0x00003900. Bits 8/11/12/13 set means
            // phases producing D2.high ∈ {5,8,9,10} route to DiagMonitor.
            //
            // POST_Main (0x40002E00) starts with D2=0, then dispatches tests.
            // Each test handler can write D2 high byte on failure. POST_Main
            // returns to A4 = 0x400000B4 which BRA's into POST_RouteResult.
            //
            // The CPU enters POST_RouteResult through the high-half mirror,
            // so the actual PC is 0x408008E0 in our emulator (Ghidra has
            // 0x400008E0 but execution at runtime sees 0x408XXXXX).
            //
            // Capture D2 at the moment of entry — that names which POST
            // phase failed. Then the next session knows exactly which test
            // handler to disassemble + which chip behaviour to fix.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint TargetPc = 0x408008E0u;
            long stepped = 0;
            const long maxSteps = 200_000_000L;
            while (stepped < maxSteps && machine.Cpu68030.State.PC != TargetPc)
            {
                machine.Run(1);
                stepped++;
            }

            if (machine.Cpu68030.State.PC != TargetPc)
            {
                TestContext.Out.WriteLine($"FAILED to reach POST_RouteResult at 0x{TargetPc:X8} in {maxSteps:N0} instructions. Final PC=0x{machine.Cpu68030.State.PC:X8}.");
                Assert.Inconclusive("Could not reach POST_RouteResult.");
                return;
            }

            uint d2 = machine.Cpu68030.State.D2;
            byte phaseHigh = (byte)((d2 >> 8) & 0xFF);
            int bitIndex = phaseHigh + 3;
            bool routesToDiag = (0x00003900u >> bitIndex & 1u) != 0u;
            TestContext.Out.WriteLine($"Reached POST_RouteResult after {stepped:N0} instructions.");
            TestContext.Out.WriteLine($"  D2 = 0x{d2:X8}  (high byte = 0x{phaseHigh:X2} = phase {phaseHigh})");
            TestContext.Out.WriteLine($"  Bit index = phase + 3 = {bitIndex}");
            TestContext.Out.WriteLine($"  Routes to: {(routesToDiag ? "DIAGNOSTIC (DiagMonitor)" : "NORMAL boot")}");
            TestContext.Out.WriteLine($"  A0=0x{machine.Cpu68030.State.A0:X8}  A1=0x{machine.Cpu68030.State.A1:X8}  A2=0x{machine.Cpu68030.State.A2:X8}  A3=0x{machine.Cpu68030.State.A3:X8}  A4=0x{machine.Cpu68030.State.A4:X8}");
            TestContext.Out.WriteLine($"  D0=0x{machine.Cpu68030.State.D0:X8}  D1=0x{machine.Cpu68030.State.D1:X8}  D2=0x{machine.Cpu68030.State.D2:X8}  D3=0x{machine.Cpu68030.State.D3:X8}");

            Assert.That(stepped, Is.LessThan(maxSteps));
        }

        [Test]
        public void RealRom_PostRoute_To_Stall_DistinctPcPath()
        {
            // From POST_RouteResult entry (0x408008E0) to the stall PC
            // (0x40842AA4), capture the first 300 DISTINCT PCs in order.
            // That gives the real boot control flow that the static
            // disassembler can't follow (computed JMPs, table dispatch).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Walk to POST_RouteResult entry.
            const uint PostRoutePc = 0x408008E0u;
            long stepped = 0;
            const long maxSteps = 200_000_000L;
            while (stepped < maxSteps && machine.Cpu68030.State.PC != PostRoutePc)
            {
                machine.Run(1);
                stepped++;
            }
            if (machine.Cpu68030.State.PC != PostRoutePc)
            {
                Assert.Inconclusive("Could not reach POST_RouteResult.");
                return;
            }

            // Now record PC trace until we see the stall PC (or 5M instructions).
            const uint StallPc = 0x40842AA4u;
            System.Collections.Generic.HashSet<uint> seen = new System.Collections.Generic.HashSet<uint>();
            System.Collections.Generic.List<uint> order = new System.Collections.Generic.List<uint>();
            long postSteps = 0;
            const long postBudget = 5_000_000L;
            bool reachedStall = false;
            while (postSteps < postBudget && order.Count < 300)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (seen.Add(pc))
                {
                    order.Add(pc);
                }
                if (pc == StallPc)
                {
                    reachedStall = true;
                    // Continue capturing a few more steps inside the loop body.
                    if (order.Count >= 50) break;
                }
                machine.Run(1);
                postSteps++;
            }

            TestContext.Out.WriteLine($"POST_RouteResult -> stall path: {order.Count} distinct PCs after {postSteps:N0} instructions. Stall reached: {reachedStall}.");
            for (int i = 0; i < order.Count; i++)
            {
                uint pc = order[i];
                uint romOff = (pc - 0x40000000u) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  [{i,3}] 0x{pc:X8} (ROM+0x{romOff:X5})");
            }
            Assert.That(order.Count, Is.GreaterThan(0));
        }

        [Test]
        public void RealRom_DumpSccState_AtStall_42AA4()
        {
            // Run to the stall, dump A3 (the SCC base the BIOS has computed)
            // plus all readable SCC registers via Peek (side-effect-free).
            //
            // Mac SCC layout (per NetBSD mac68k/dev/zs.c):
            //   0x50F04000 + 0 = channel B control (RR0..RR15 via WR0 pointer)
            //   0x50F04000 + 2 = channel A control
            //   0x50F04000 + 4 = channel B data
            //   0x50F04000 + 6 = channel A data
            //
            // The BIOS stall reads (0x2, A3) = channel A RR0 (default
            // register pointer after master reset = 0). It also reads
            // (0x6, A3) = channel A data port for received bytes.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint StallPc = 0x40842AA4u;
            long stepped = 0;
            const long maxSteps = 200_000_000L;
            while (stepped < maxSteps && machine.Cpu68030.State.PC != StallPc)
            {
                machine.Run(1);
                stepped++;
            }

            if (machine.Cpu68030.State.PC != StallPc)
            {
                TestContext.Out.WriteLine($"FAILED to reach 0x{StallPc:X8} in {maxSteps:N0} instructions. Final PC=0x{machine.Cpu68030.State.PC:X8}.");
                Assert.Inconclusive("Could not reach stall PC.");
                return;
            }

            TestContext.Out.WriteLine($"Reached stall PC=0x{StallPc:X8} after {stepped:N0} instructions.");
            uint a3 = machine.Cpu68030.State.A3;
            uint a2 = machine.Cpu68030.State.A2;
            uint d7 = machine.Cpu68030.State.D7;
            TestContext.Out.WriteLine($"  A2 = 0x{a2:X8}  (expected VIA1 base 0x50F00000)");
            TestContext.Out.WriteLine($"  A3 = 0x{a3:X8}  (expected SCC base 0x50F04000)");
            TestContext.Out.WriteLine($"  D7 = 0x{d7:X8}");

            // Probe SCC via the chip's Peek (side-effect free).
            // Channel A control port (BIOS polls (0x2, A3)).
            // Each Peek returns the register currently selected by WR0;
            // since we don't manipulate WR0 here, the value is whatever
            // the BIOS last pointed to (likely RR0 since it just read it).
            const uint SccBase = 0x50F04000u;
            byte chAStatus = machine.Scc.PeekByte(SccBase + 2u);
            byte chBStatus = machine.Scc.PeekByte(SccBase + 0u);
            byte chAData = machine.Scc.PeekByte(SccBase + 6u);
            byte chBData = machine.Scc.PeekByte(SccBase + 4u);
            TestContext.Out.WriteLine($"  SCC peek @ 0x50F04002 (chA ctrl) = 0x{chAStatus:X2}");
            TestContext.Out.WriteLine($"  SCC peek @ 0x50F04000 (chB ctrl) = 0x{chBStatus:X2}");
            TestContext.Out.WriteLine($"  SCC peek @ 0x50F04006 (chA data) = 0x{chAData:X2}");
            TestContext.Out.WriteLine($"  SCC peek @ 0x50F04004 (chB data) = 0x{chBData:X2}");

            // Also do real bus reads (which may have side effects on RR0).
            // The disassembly shows the BIOS does exactly this read repeatedly.
            byte busA3_2 = machine.Bus.ReadMemory(a3 + 2u);
            byte busA3_6 = machine.Bus.ReadMemory(a3 + 6u);
            TestContext.Out.WriteLine($"  Bus read (0x2,A3) at 0x{(a3 + 2u):X8} = 0x{busA3_2:X2}  (BIOS reads bit 0 = Rx ready)");
            TestContext.Out.WriteLine($"  Bus read (0x6,A3) at 0x{(a3 + 6u):X8} = 0x{busA3_6:X2}");

            // SCC RR0 bit decoding (what the BIOS cares about):
            //   bit 0: Rx character available
            //   bit 1: Zero count
            //   bit 2: Tx buffer empty
            //   bit 3: DCD
            //   bit 4: SYNC/HUNT
            //   bit 5: CTS
            //   bit 6: TX underrun / EOM
            //   bit 7: Break / Abort
            TestContext.Out.WriteLine($"  RR0(2,A3) decoded: RxReady={(busA3_2 & 1)} ZeroCnt={(busA3_2 >> 1) & 1} TxEmpty={(busA3_2 >> 2) & 1} DCD={(busA3_2 >> 3) & 1} SyncHunt={(busA3_2 >> 4) & 1} CTS={(busA3_2 >> 5) & 1} TxUnder={(busA3_2 >> 6) & 1} Break={(busA3_2 >> 7) & 1}");

            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(StallPc));
        }

        [Test]
        public void RealRom_TraceLastPcsBefore_SccMonitorEntry()
        {
            // Walk boot until PC enters the SCC monitor state-machine
            // (0x40842AA0). Record the 80 distinct PCs IMMEDIATELY before
            // that entry. The transition tells us which routine called the
            // monitor — and whether it was a deliberate jump or a fall-through.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint MonitorTop = 0x40842AA0u;
            uint[] ring = new uint[80];
            int idx = 0;
            int seen = 0;
            uint lastPc = 0;
            long stepped = 0;
            const long maxSteps = 200_000_000L;
            while (stepped < maxSteps && machine.Cpu68030.State.PC != MonitorTop)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != lastPc)
                {
                    ring[idx] = pc;
                    idx = (idx + 1) % ring.Length;
                    if (seen < ring.Length) seen++;
                    lastPc = pc;
                }
                machine.Run(1);
                stepped++;
            }

            if (machine.Cpu68030.State.PC != MonitorTop)
            {
                Assert.Inconclusive($"Did not reach SCC monitor entry at 0x{MonitorTop:X8} in {maxSteps:N0} steps.");
                return;
            }

            TestContext.Out.WriteLine($"Reached SCC monitor entry 0x{MonitorTop:X8} after {stepped:N0} instructions.");
            TestContext.Out.WriteLine($"Last {seen} distinct PCs (oldest -> newest, then monitor entry):");
            // Print in order from oldest to newest using the ring buffer.
            int start = (idx - seen + ring.Length) % ring.Length;
            for (int i = 0; i < seen; i++)
            {
                uint pc = ring[(start + i) % ring.Length];
                uint romOff = (pc - 0x40000000u) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  [{i,3}] 0x{pc:X8} (ROM+0x{romOff:X5})");
            }
            TestContext.Out.WriteLine($"  [   ] 0x{MonitorTop:X8} <-- SCC monitor entry");

            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(MonitorTop));
        }

        /// <summary>
        /// Identifies WHY the banked-RAM boot routes into the DiagMon / SCC Test-Manager
        /// monitor: captures the deterministic diagnostic gate (ROM+0x42930
        /// <c>btst D2,D3 ; jmp 0x40843D94</c>) decision and the DiagMon-entry registers
        /// (<c>D7</c>=test#, <c>D6</c>=result) so we know which POST test failed.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_DiagMonRoutingCause()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Dump the 8 video-selector descriptor records (ROM 0x35C0, stride 0x40,
            // mirrored at 0x408035C0) so we can compute which one the signature scan
            // SHOULD select. Fields (per Ghidra): +0x12 box-ID, +0x13 class,
            // +0x20 sig-mask, +0x24 sig-match.  Live signature is 0xC7380000.
            const uint sig = 0xC7380000u;
            TestContext.Out.WriteLine($"Descriptor records (live signature = 0x{sig:X8}):");
            for (uint r = 0; r < 8u; r++)
            {
                uint rec = 0x408035C0u + r * 0x40u;
                byte boxId = machine.Bus.ReadMemory(rec + 0x12u);
                byte cls = machine.Bus.ReadMemory(rec + 0x13u);
                uint mask = (uint)((machine.Bus.ReadMemory(rec + 0x20u) << 24) | (machine.Bus.ReadMemory(rec + 0x21u) << 16) | (machine.Bus.ReadMemory(rec + 0x22u) << 8) | machine.Bus.ReadMemory(rec + 0x23u));
                uint match = (uint)((machine.Bus.ReadMemory(rec + 0x24u) << 24) | (machine.Bus.ReadMemory(rec + 0x25u) << 16) | (machine.Bus.ReadMemory(rec + 0x26u) << 8) | machine.Bus.ReadMemory(rec + 0x27u));
                uint flags = (uint)((machine.Bus.ReadMemory(rec + 0x18u) << 24) | (machine.Bus.ReadMemory(rec + 0x19u) << 16) | (machine.Bus.ReadMemory(rec + 0x1Au) << 8) | machine.Bus.ReadMemory(rec + 0x1Bu));
                bool sigMatch = (sig & mask) == match;
                TestContext.Out.WriteLine($"  rec[{r}] @0x{rec:X8} boxID=0x{boxId:X2} class=0x{cls:X2} flags=0x{flags:X8} mask=0x{mask:X8} match=0x{match:X8}  (sig&mask)=0x{sig & mask:X8} -> {(sigMatch ? "MATCH" : "no")}");
            }

            const uint DiagMonJmp = 0x40843D94u;  // diagnostic-monitor entry (clears D6/D7)
            const uint DiagMonEnter = 0x40843D98u; // ProgressPastPOST's DiagMon anchor
            const long maxSteps = 200_000_000L;

            // Ring of the last distinct PCs so we can see the FULL path into DiagMon
            // (which branch actually routes there) — the two Ghidra passes disagree
            // on whether the 0x42930 selector gate is on the executed path.
            const int RingSize = 64;
            uint[] ring = new uint[RingSize];
            int ringIdx = 0;
            int ringSeen = 0;

            bool gateSeen = false;
            long step = 0;
            uint prevPc = 0;
            uint lastDistinct = 0xFFFFFFFFu;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;

                // Record distinct PCs into the ring.
                if (pc != lastDistinct)
                {
                    ring[ringIdx] = pc;
                    ringIdx = (ringIdx + 1) % RingSize;
                    if (ringSeen < RingSize) ringSeen++;
                    lastDistinct = pc;
                }

                // Capture the descriptor-scan setup (the loop that picks the record):
                // the TARGET CLASS the scan filters on lives in a register here. Our
                // machine resolves to class 0x05 (diagnostic) but a normal IIci is 0x04.
                if (pc == 0x40802F72u && !gateSeen && step > 18_000_000L)
                {
                    gateSeen = true;
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"--- Descriptor-scan setup @ ROM+0x2F72 (step {step:N0}) ---");
                    TestContext.Out.WriteLine($"  D0=0x{s.D0:X8} D1=0x{s.D1:X8} D2=0x{s.D2:X8} D3=0x{s.D3:X8}");
                    TestContext.Out.WriteLine($"  D4=0x{s.D4:X8} D5=0x{s.D5:X8} D6=0x{s.D6:X8} D7=0x{s.D7:X8}");
                    TestContext.Out.WriteLine($"  A0=0x{s.A0:X8} A1=0x{s.A1:X8} A2=0x{s.A2:X8} A3=0x{s.A3:X8} A4=0x{s.A4:X8} A5=0x{s.A5:X8}");
                }

                // Capture the moment we actually jump into the diagnostic monitor.
                if (pc == DiagMonJmp || pc == DiagMonEnter)
                {
                    TestContext.Out.WriteLine($"--- Entered DiagMon @ 0x{pc:X8} (step {step:N0}), from PC 0x{prevPc:X8} ---");
                    TestContext.Out.WriteLine($"  gate 0x42930 executed? {gateSeen}");
                    TestContext.Out.WriteLine($"  D6(result)=0x{machine.Cpu68030.State.D6:X8}  D7(test#)=0x{machine.Cpu68030.State.D7:X8}");
                    TestContext.Out.WriteLine($"  D7.w (POST test#) = 0x{(ushort)machine.Cpu68030.State.D7:X4}");
                    TestContext.Out.WriteLine($"  D0=0x{machine.Cpu68030.State.D0:X8} D1=0x{machine.Cpu68030.State.D1:X8} D4=0x{machine.Cpu68030.State.D4:X8} D5=0x{machine.Cpu68030.State.D5:X8}");
                    TestContext.Out.WriteLine($"  A0=0x{machine.Cpu68030.State.A0:X8} A5=0x{machine.Cpu68030.State.A5:X8} A6=0x{machine.Cpu68030.State.A6:X8}");
                    TestContext.Out.WriteLine($"  Last {ringSeen} distinct PCs leading into DiagMon (oldest -> newest):");
                    int start = (ringIdx - ringSeen + RingSize) % RingSize;
                    for (int i = 0; i < ringSeen; i++)
                    {
                        uint p = ring[(start + i) % RingSize];
                        uint romOff = (p - 0x40000000u) & 0x7FFFFu;
                        TestContext.Out.WriteLine($"    [{i,3}] 0x{p:X8} (ROM+0x{romOff:X5})");
                    }
                    Assert.Pass("DiagMon routing cause captured.");
                    return;
                }

                prevPc = pc;
                long executed = machine.Run(1);
                if (executed == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"Did not reach DiagMon entry in {step:N0} steps (gateSeen={gateSeen}). Final PC=0x{machine.Cpu68030.State.PC:X8}.");
            Assert.Inconclusive("DiagMon entry not reached.");
        }

        /// <summary>
        /// Traces the VIA-IER walking-bit register-presence probe (ROM+0x3124) that
        /// the classifier uses to pick machine class 0x04 (normal) vs 0x05 (diagnostic).
        /// Logs the probe's target address and the byte stream it reads back, to see
        /// whether the walking bit round-trips through our chip (it must, for class 0x04).
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_IerWalkingBitProbe()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint ProbeEntry = 0x40003124u;  // VIA_IER_WalkingBitProbe (Ghidra)
            const uint DecideBranch = 0x4000307Au; // present(class04) vs absent(class05) decision
            const long maxSteps = 200_000_000L;

            long step = 0;
            bool tracing = false;
            int traced = 0;
            while (step < maxSteps && traced < 90)
            {
                uint pcLow = machine.Cpu68030.State.PC & 0x4007FFFFu;

                // Start tracing at the LATE probe call (the one feeding the classifier).
                if (!tracing && pcLow == ProbeEntry && step > 18_000_000L)
                {
                    tracing = true;
                    TestContext.Out.WriteLine($"=== VIA_IER_WalkingBitProbe entry @ step {step:N0} ===");
                    ref RetroCore.CPU.MC68K.CpuState s0 = ref machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"  on entry: A2=0x{s0.A2:X8} D0=0x{s0.D0:X8} D1=0x{s0.D1:X8} D2=0x{s0.D2:X8}");
                }

                if (tracing)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    // IER is side-effect-free to peek; show what the chip currently returns at A2.
                    byte atA2 = (s.A2 >= 0x50F00000u && s.A2 <= 0x50F01FFFu) ? machine.Bus.ReadMemory(s.A2) : (byte)0;
                    TestContext.Out.WriteLine($"  [{traced,2}] PC=0x{s.PC & 0x4007FFFF:X5} D0=0x{s.D0:X8} D1=0x{s.D1:X8} D2=0x{s.D2:X8} A2=0x{s.A2:X8} byte@A2=0x{atA2:X2}");
                    traced++;
                    if ((machine.Cpu68030.State.PC & 0x4007FFFFu) == DecideBranch)
                    {
                        TestContext.Out.WriteLine($"  >>> reached decision branch 0x307A: D1=0x{machine.Cpu68030.State.D1:X8} (non-zero -> present/class04, zero -> absent/class05)");
                    }
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"traced={traced}");
            Assert.Pass("IER walking-bit probe traced.");
        }

        /// <summary>
        /// Traces the threaded-code classifier dispatch (ROM+0x2F52 head) to see the
        /// exact descriptor chain and where the target CLASS byte (D2.b at ROM+0x2F74)
        /// becomes 0x05 (diagnostic) instead of 0x04 (normal). Logs each dispatch
        /// (ROM+0x2F60 jmp), each class load, and the walking-bit probe decision points.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_ClassifierDispatchChain()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Mask off the ROM-mirror high bits so we can compare on the offset.
            const uint Mask = 0x4007FFFFu;
            const uint DispatchJmp = 0x40002F60u;  // jmp (0,A0,A2) — the threaded dispatch
            const uint ClassLoad = 0x40002F74u;    // move.b (-0x4,A0),D2b — target class
            const uint ProbeDecide1 = 0x4000307Au; // pass-1 probe result branch
            const uint ProbeDecide2 = 0x40003098u; // pass-2 probe result branch
            const uint DiagMon = 0x40043D94u;
            const long maxSteps = 200_000_000L;

            long step = 0;
            int logged = 0;
            bool started = false;
            while (step < maxSteps && logged < 80)
            {
                uint pcLow = machine.Cpu68030.State.PC & Mask;

                // Begin logging at the late classifier call (the one before DiagMon).
                if (!started && pcLow == 0x40002F52u && step > 18_000_000L)
                {
                    started = true;
                    TestContext.Out.WriteLine($"=== Classifier default-path entry @ step {step:N0} ===");
                }

                if (started)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    if (pcLow == DispatchJmp)
                    {
                        uint target = (s.A0 + s.A2) & Mask;
                        TestContext.Out.WriteLine($"  [{logged,2}] DISPATCH @2F60: A0=0x{s.A0:X8} A2=0x{s.A2:X8} -> target ROM+0x{target & 0x7FFFF:X5}  D1(sig)=0x{s.D1:X8} D2=0x{s.D2:X8}");
                        logged++;
                    }
                    else if (pcLow == ClassLoad)
                    {
                        // D2.b about to be loaded from (A0-4); show the descriptor + the value there.
                        uint descClassAddr = s.A0 - 4u;
                        byte cls = machine.Bus.ReadMemory(descClassAddr);
                        TestContext.Out.WriteLine($"  [{logged,2}] CLASS-LOAD @2F74: A0=0x{s.A0:X8} -> class byte (A0-4=0x{descClassAddr & 0x7FFFF:X5}) = 0x{cls:X2}  {(cls == 0x04 ? "NORMAL" : cls == 0x05 ? "DIAGNOSTIC" : "?")}");
                        logged++;
                    }
                    else if (pcLow == ProbeDecide1 || pcLow == ProbeDecide2)
                    {
                        TestContext.Out.WriteLine($"  [{logged,2}] PROBE-RESULT @{pcLow & 0x7FFFF:X5}: D1.w=0x{(ushort)s.D1:X4} ({((ushort)s.D1 != 0 ? "nonzero->bne 0x2F58" : "zero->bra 0x2F64")})  A0=0x{s.A0:X8}");
                        logged++;
                    }
                }

                if ((machine.Cpu68030.State.PC & Mask) == DiagMon) { TestContext.Out.WriteLine("  reached DiagMon."); break; }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"logged={logged}");
            Assert.Pass("Classifier dispatch chain traced.");
        }

        /// <summary>
        /// Captures the FIRST entry into the SCC Test-Manager monitor (ROM+0x42AA0) now
        /// that the classifier no longer diverts to DiagMon — dumps D7 (test#)/D6 (result)
        /// and the preceding distinct PCs to identify which POST check routes there.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_SccMonitorRoutingCause()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Mon = 0x40842AA0u;     // SCC Test-Manager monitor state-machine top
            const uint Mask = 0x4007FFFFu;
            const long maxSteps = 200_000_000L;
            const int RingSize = 56;
            uint[] ring = new uint[RingSize];
            int ringIdx = 0, ringSeen = 0;
            uint lastDistinct = 0xFFFFFFFFu;

            long step = 0;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != lastDistinct)
                {
                    ring[ringIdx] = pc;
                    ringIdx = (ringIdx + 1) % RingSize;
                    if (ringSeen < RingSize) ringSeen++;
                    lastDistinct = pc;
                }

                if ((pc & Mask) == (Mon & Mask))
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"--- Entered SCC monitor 0x{pc:X8} (ROM+0x42AA0) @ step {step:N0} ---");
                    TestContext.Out.WriteLine($"  D6(result)=0x{s.D6:X8}  D7=0x{s.D7:X8}  D7.w(test#)=0x{(ushort)s.D7:X4}");
                    TestContext.Out.WriteLine($"  D0=0x{s.D0:X8} D1=0x{s.D1:X8} D2=0x{s.D2:X8} D3=0x{s.D3:X8} D4=0x{s.D4:X8} D5=0x{s.D5:X8}");
                    TestContext.Out.WriteLine($"  A0=0x{s.A0:X8} A1=0x{s.A1:X8} A2=0x{s.A2:X8} A5=0x{s.A5:X8} A6=0x{s.A6:X8}");
                    TestContext.Out.WriteLine($"  Last {ringSeen} distinct PCs into the monitor (oldest -> newest):");
                    int start = (ringIdx - ringSeen + RingSize) % RingSize;
                    for (int i = 0; i < ringSeen; i++)
                    {
                        uint p = ring[(start + i) % RingSize];
                        TestContext.Out.WriteLine($"    [{i,3}] 0x{p:X8} (ROM+0x{(p - 0x40000000u) & 0x7FFFF:X5})");
                    }
                    Assert.Pass("SCC monitor routing captured.");
                    return;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"Did not reach the SCC monitor in {step:N0} steps. Final PC=0x{machine.Cpu68030.State.PC:X8}.");
            Assert.Inconclusive("SCC monitor not reached.");
        }

        /// <summary>
        /// Captures the SECOND GETHARDWAREINFO call (the first-level box-ID match at
        /// ROM+0x2F30, D2=box-ID) that routes the boot into the SCC monitor — logs the
        /// box-ID the caller passes and the descriptor it matches (boot-capable = the
        /// flags bit-17/0x20000 records with box-ID 0x06xx/0x07xx).
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_FirstLevelMatch_BoxId()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Mask = 0x4007FFFFu;
            const uint FirstLevelEntry = 0x40002F26u; // do{piVar8++; ...}while(D2.w!=rec[+0x12]) — first-level match head
            const uint MatchExit = 0x40002F36u;       // matched: D0=rec[+0x10], A0=rec base
            const long maxSteps = 200_000_000L;

            long step = 0;
            int captured = 0;
            uint lastEntryD2 = 0xFFFFFFFFu;
            while (step < maxSteps && captured < 12)
            {
                uint pcLow = machine.Cpu68030.State.PC & Mask;
                ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;

                // Log each time the first-level match is entered with a NEW box-ID in D2.w.
                if (pcLow == FirstLevelEntry && (s.D2 & 0xFFFFu) != lastEntryD2)
                {
                    lastEntryD2 = s.D2 & 0xFFFFu;
                    TestContext.Out.WriteLine($"[{step,12:N0}] first-level match @2F26: D2.w=0x{(ushort)s.D2:X4} (box-ID being searched)  A6=0x{s.A6:X8}");
                    captured++;
                }
                if (pcLow == MatchExit && step > 100_000L)
                {
                    // Matched a record: A1 points at it (set just before). Show flags @+0x18.
                    uint rec = s.A1;
                    uint flags = (uint)((machine.Bus.ReadMemory(rec + 0x18u) << 24) | (machine.Bus.ReadMemory(rec + 0x19u) << 16) | (machine.Bus.ReadMemory(rec + 0x1Au) << 8) | machine.Bus.ReadMemory(rec + 0x1Bu));
                    ushort boxId = (ushort)((machine.Bus.ReadMemory(rec + 0x12u) << 8) | machine.Bus.ReadMemory(rec + 0x13u));
                    bool bootCapable = (flags & 0x20000u) != 0u;
                    TestContext.Out.WriteLine($"[{step,12:N0}]   MATCHED rec @0x{rec:X8} (ROM+0x{(rec - 0x40000000u) & 0x7FFFF:X5}) boxID/class=0x{boxId:X4} flags=0x{flags:X8} -> {(bootCapable ? "BOOT-CAPABLE (bit17)" : "not boot-capable -> monitor")}");
                    captured++;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"captured={captured}");
            Assert.Pass("First-level match box-ID captured.");
        }

        /// <summary>
        /// Traces the exact instruction path from the FIRST entry into
        /// MMU_Init_68030_AddressTranslation (ROM+0x42FE) to find where the boot deviates
        /// inside the MMU/page-table-build phase. Logs the distinct PCs (named where they
        /// match a known landmark) until it loops or runs the window out.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_MmuInitPath()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint MmuInit = 0x000042FEu;
            const long maxSteps = 200_000_000L;

            // ROM offsets of the routines MMU_Init calls (from the Ghidra decompile), so we
            // can name each step the boot takes.
            (uint off, string name)[] named = new (uint, string)[]
            {
                (0x042FE, "MMU_Init_68030 ENTRY"),
                (0x04392, "POST_SetupBusErrorVector"),
                (0x04538, "POST_RAMSizeDetect"),
                (0x0463E, "VmInit_WalkRegionListByType"),
                (0x0476C, "VmBuild_BuildPageTables"),
                (0x04480, "POST_TestDataBus"),
                (0x043FE, "POST_SetupNMIVector"),
                (0x04350, "pmove CRP"),
                (0x04508, "VmBuild_WalkInstalledRamDescriptors"),
                (0x04AD4, "VmBuild_WritePageDescriptorFromFrameList"),
                (0x04B86, "MMU_LoadCrpTcAndEnable"),
            };

            long step = 0;
            bool started = false;
            int logged = 0;
            uint lastDistinct = 0xFFFFFFFFu;
            while (step < maxSteps && logged < 120)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint off = (pc - 0x40000000u) & 0x7FFFFu;

                if (!started && off == MmuInit && step > 10_000_000L)
                {
                    started = true;
                    TestContext.Out.WriteLine($"=== MMU_Init entry @ step {step:N0} (A6=0x{machine.Cpu68030.State.A6:X8}) ===");
                }

                if (started && off != (lastDistinct & 0x7FFFF))
                {
                    lastDistinct = pc;
                    string name = "";
                    for (int j = 0; j < named.Length; j++) if (named[j].off == off) { name = "  <== " + named[j].name; break; }
                    if (name.Length > 0 || (logged < 60))
                    {
                        ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                        TestContext.Out.WriteLine($"  [{logged,3}] ROM+0x{off:X5} D0=0x{s.D0:X8} A6=0x{s.A6:X8} SSP=0x{s.SSP:X8}{name}");
                        logged++;
                    }
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"logged={logged}");
            Assert.Pass("MMU_Init path traced.");
        }

        /// <summary>
        /// Traces the boot's branch path through the divergence window [0x41202, 0x42930]
        /// (per NEXT_SESSION_HANDOFF.md) — the boot does POST + MMU + video init then enters
        /// this window and reaches DIAG_GATE (0x42930) instead of Boot_AttemptBoot. Logs the
        /// distinct PCs in the window so we can find the branch that should go OS-path.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_DivergenceWindow()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint GatePrep = 0x42922u;   // the entry to the gate-path (jmp 0x41400 then DIAG_GATE)
            const long maxSteps = 200_000_000L;
            const int RingSize = 56;
            uint[] ring = new uint[RingSize];
            int ringIdx = 0, ringSeen = 0;
            uint lastDistinct = 0xFFFFFFFFu;

            long step = 0;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint off = (pc - 0x40000000u) & 0x7FFFFu;
                if (pc != lastDistinct)
                {
                    ring[ringIdx] = pc;
                    ringIdx = (ringIdx + 1) % RingSize;
                    if (ringSeen < RingSize) ringSeen++;
                    lastDistinct = pc;
                }

                if (off == GatePrep && step > 18_000_000L)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"--- Reached gate-path entry ROM+0x42922 @ step {step:N0} ---");
                    TestContext.Out.WriteLine($"  D0=0x{s.D0:X8} D1=0x{s.D1:X8} D2=0x{s.D2:X8} D7=0x{s.D7:X8} A0=0x{s.A0:X8} A1=0x{s.A1:X8} A5=0x{s.A5:X8}");
                    TestContext.Out.WriteLine($"  Last {ringSeen} distinct PCs leading here (oldest -> newest):");
                    int start = (ringIdx - ringSeen + RingSize) % RingSize;
                    for (int i = 0; i < ringSeen; i++)
                    {
                        uint p = ring[(start + i) % RingSize];
                        TestContext.Out.WriteLine($"    [{i,3}] 0x{p:X8} (ROM+0x{(p - 0x40000000u) & 0x7FFFF:X5})");
                    }
                    Assert.Pass("Gate-path predecessor captured.");
                    return;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"Did not reach gate-path entry. Final PC=0x{machine.Cpu68030.State.PC:X8}.");
        }

        /// <summary>
        /// Captures the bad Memory-Manager handle that bus-errors in HandleValidator_24bitPath
        /// (ROM+0xDBAE, tst.b (A0)) — the crash that routes the boot to DiagMon. Logs the
        /// handle (A0), the masked block-header address, and the caller.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_HeapValidatorFault()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long maxSteps = 200_000_000L;

            // The 68k trap-handler band (Trap_CrashHandler .. Trap_BusErrorHandler). The FIRST
            // transition INTO this band from normal code is the ORIGINAL fault; log the faulting
            // PC + the operand registers (the access that bus-errored).
            long step = 0;
            uint prevOff = 0xFFFFu, prevA0 = 0, prevA1 = 0, prevA6 = 0, prevD0 = 0, prevD1 = 0, prevPc = 0;
            bool inBand(uint o) => o >= 0x025F0u && o <= 0x02B00u;
            while (step < maxSteps)
            {
                ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                uint off = (s.PC - 0x40000000u) & 0x7FFFFu;

                if (inBand(off) && !inBand(prevOff) && prevOff != 0xFFFFu && step > 18_000_000L)
                {
                    TestContext.Out.WriteLine($"--- ORIGINAL fault @ step {step:N0} ---");
                    TestContext.Out.WriteLine($"  faulting instruction: live PC 0x{prevPc:X8} (ROM+0x{prevOff:X5})  -> vectored to ROM+0x{off:X5}");
                    TestContext.Out.WriteLine($"  operands at fault: A0=0x{prevA0:X8} A1=0x{prevA1:X8} A6=0x{prevA6:X8} D0=0x{prevD0:X8} D1=0x{prevD1:X8}");
                    TestContext.Out.WriteLine($"  MMU enabled={s.MmuEnabled} TC=0x{s.TC:X8} CRP=0x{s.CRP:X8}");
                    // Low-mem globals: logical 0..1MB maps to Bank B (phys 0x04000000) per the page
                    // table, so read them at 0x04000000+offset (NOT phys 0 = the framebuffer).
                    uint Rd(uint logOff) => ((uint)machine.Bus.ReadMemory(0x04000000u + logOff) << 24) | ((uint)machine.Bus.ReadMemory(0x04000000u + logOff + 1) << 16) | ((uint)machine.Bus.ReadMemory(0x04000000u + logOff + 2) << 8) | machine.Bus.ReadMemory(0x04000000u + logOff + 3);
                    TestContext.Out.WriteLine($"  low-mem (Bank B view): MemTop(0x108)=0x{Rd(0x108):X8} BufPtr(0x10C)=0x{Rd(0x10C):X8} TheZone(0x118)=0x{Rd(0x118):X8} SysZone(0x2A6)=0x{Rd(0x2A6):X8} HeapEnd(0x114)=0x{Rd(0x114):X8} ApplLimit(0x130)=0x{Rd(0x130):X8}");
                    Assert.Pass("Original fault captured.");
                    return;
                }

                prevOff = off; prevPc = s.PC; prevA0 = s.A0; prevA1 = s.A1; prevA6 = s.A6; prevD0 = s.D0; prevD1 = s.D1;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"Did not reach a fault. Final PC=0x{machine.Cpu68030.State.PC:X8}.");
            Assert.Inconclusive("fault not reached.");
        }

        /// <summary>
        /// Traces the caller path that delivers the corrupt handle (A0~0x86C3E0) to the
        /// Memory-Manager A-trap which then bus-errors in HandleValidator_24bitPath. Rings
        /// the distinct PCs leading into the validator entry (0xDB9C) on the faulting call.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_CorruptHandleSource()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint ValEntry = 0x0DB9Cu;  // HandleValidator_24bitPath
            const long maxSteps = 200_000_000L;
            const int RingSize = 64;
            uint[] ring = new uint[RingSize];
            uint[] ringA0 = new uint[RingSize];
            int ringIdx = 0, ringSeen = 0;
            uint lastDistinct = 0xFFFFFFFFu;

            long step = 0;
            while (step < maxSteps)
            {
                ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                uint pc = s.PC;
                uint off = (pc - 0x40000000u) & 0x7FFFFu;
                if (pc != lastDistinct)
                {
                    ring[ringIdx] = pc; ringA0[ringIdx] = s.A0;
                    ringIdx = (ringIdx + 1) % RingSize;
                    if (ringSeen < RingSize) ringSeen++;
                    lastDistinct = pc;
                }

                // Catch the validator entry whose handle is the corrupt high one (> MemTop 8MB).
                if (off == ValEntry && (s.A0 & 0x00FFFFFFu) > 0x00800000u && step > 18_000_000L)
                {
                    TestContext.Out.WriteLine($"--- Corrupt-handle validator call @ step {step:N0} ---");
                    TestContext.Out.WriteLine($"  handle A0=0x{s.A0:X8} (masked 0x{s.A0 & 0xFFFFFFu:X6}, > MemTop 0x800000)  D1=0x{s.D1:X8} A1=0x{s.A1:X8} A6=0x{s.A6:X8}");
                    TestContext.Out.WriteLine($"  Last {ringSeen} distinct PCs (with A0) leading here:");
                    int start = (ringIdx - ringSeen + RingSize) % RingSize;
                    for (int i = 0; i < ringSeen; i++)
                    {
                        int idx = (start + i) % RingSize;
                        uint p = ring[idx];
                        TestContext.Out.WriteLine($"    [{i,3}] 0x{p:X8} (ROM+0x{(p - 0x40000000u) & 0x7FFFF:X5})  A0=0x{ringA0[idx]:X8}");
                    }
                    Assert.Pass("Corrupt handle source captured.");
                    return;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"Did not catch a corrupt-handle validator call. Final PC=0x{machine.Cpu68030.State.PC:X8}.");
            Assert.Inconclusive("not reached.");
        }

        /// <summary>
        /// At the heap-validator fault, uses the real 68030 PMMU walker to translate the
        /// faulting logical address (0x86C3D8) and the 24-bit ROM window (0x800000..0x8FFFFF)
        /// to confirm whether the ROM window is mapped — the suspected root of the crash.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_RomWindowMapping()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Run up to just before the heap-validator fault.
            long step = 0;
            const long maxSteps = 200_000_000L;
            while (step < maxSteps)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off == 0x0DBAEu && step > 18_000_000L && (machine.Cpu68030.State.A0 & 0x00FFFFFFu) > 0x00800000u) break;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"At validator fault @ step {step:N0}, A0=0x{machine.Cpu68030.State.A0:X8}");
            TestContext.Out.WriteLine($"  MMU: enabled={machine.Cpu68030.State.MmuEnabled} TC=0x{machine.Cpu68030.State.TC:X8} CRP=0x{machine.Cpu68030.State.CRP:X8}");

            RetroCore.CPU.MC68K.Mc68030Pmmu pmmu =
                new RetroCore.CPU.MC68K.Mc68030Pmmu(machine.Cpu68030);
            uint[] addrs = new uint[] { 0x0086C3D8u, 0x0086C3E0u, 0x00800000u, 0x00880000u, 0x008C0000u, 0x0000234Cu, 0x00002000u, 0x40000000u, 0x4086C3E0u };
            string[] labels = new string[] { "fault addr (handle&FFFFFF)-8", "master ptr (24-bit)", "24-bit ROM window base", "24-bit ROM +0x80000", "24-bit ROM +0xC0000", "the handle (0x234C, low RAM)", "TheZone 0x2000", "ROM 32-bit base", "master ptr (32-bit, unmasked)" };
            for (int i = 0; i < addrs.Length; i++)
            {
                bool ok = pmmu.Translate(addrs[i], RetroCore.Abstractions.Cpu.AccessKind.Read, 5,
                    out uint phys, out int sp, out RetroCore.Abstractions.Cpu.TranslationFault flt);
                TestContext.Out.WriteLine($"  V=0x{addrs[i]:X8} ({labels[i]}): ok={ok} fault={flt} -> PHYS=0x{phys:X8}");
            }
            Assert.Pass("ROM-window mapping probed.");
        }

        /// <summary>
        /// Write-watches the master-pointer slot of handle 0x234C (phys Bank-B 0x0400234C)
        /// to find which instruction stores the corrupt 32-bit ROM pointer 0x4086C3E0.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_MasterPointerWriter()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Phys = 0x0400234Cu;   // logical 0x234C -> Bank B (the handle's master-pointer slot)
            const long maxSteps = 200_000_000L;
            uint RdPhys() => ((uint)machine.Bus.ReadMemory(Phys) << 24) | ((uint)machine.Bus.ReadMemory(Phys + 1) << 16) | ((uint)machine.Bus.ReadMemory(Phys + 2) << 8) | machine.Bus.ReadMemory(Phys + 3);

            long step = 0;
            uint prev = RdPhys();
            uint prevPc = 0;
            int changes = 0;
            while (step < maxSteps)
            {
                uint cur = RdPhys();
                if (cur != prev)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    bool isTarget = cur == 0x4086C3E0u;
                    TestContext.Out.WriteLine($"[{step,12:N0}] *(0x{Phys:X8}) 0x{prev:X8} -> 0x{cur:X8}  by instr near live PC 0x{prevPc:X8} (ROM+0x{(prevPc - 0x40000000u) & 0x7FFFF:X5})  D0=0x{s.D0:X8} A0=0x{s.A0:X8} A1=0x{s.A1:X8}{(isTarget ? "  <== CORRUPT 0x4086C3E0" : "")}");
                    changes++;
                    prev = cur;
                    if (isTarget) { TestContext.Out.WriteLine("  found the corrupt write — stopping."); break; }
                    if (changes > 40) { TestContext.Out.WriteLine("  (40 changes logged — stopping)"); break; }
                }
                prevPc = machine.Cpu68030.State.PC;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"changes={changes}");
            Assert.Pass("master-pointer writer traced.");
            Assert.Pass("Divergence window traced.");
        }

        /// <summary>
        /// After aligning RAM to MAME's contiguous model, verifies the boot now passes the
        /// old HandleValidator crash (ROM+0xDBAE) and reaches Boot_AttemptBoot (ROM+0x2FC),
        /// exactly like the MAME oracle (which reaches 0x2FC with no boot disk).
        /// </summary>
        /// <summary>
        /// Traces calls to VmBuild_AppendFrameListEntry (ROM+0x4914): each region's frame
        /// (A0), level (D2, entry bits 3-4) and status (D1), plus the caller (the region-
        /// walker). Pinpoints which region gets LEVEL=B (1MB) on the non-1MB-aligned frame
        /// 0x50000 — the descriptor that masks the system to phys 0.
        /// </summary>
        [Test]
        [Explicit]
        [Timeout(600_000)]
        public void RealRom_Capture_FrameListAppends()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long maxSteps = 12_000_000L;
            long step = 0; int calls = 0;
            while (step < maxSteps && calls < 60)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off == 0x04914u)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    // return address = top of supervisor stack (caller of this bsr)
                    uint a7 = s.SupervisorFlag != 0 ? s.SSP : s.USP;
                    uint ret = machine.Bus.ReadMemory32(a7);
                    uint retOff = (ret - 0x40000000u) & 0x7FFFFu;
                    TestContext.Out.WriteLine($"[{step,10:N0}] AppendFrameList frame=A0=0x{s.A0:X8} level=D2={s.D2 & 3} status=D1=0x{s.D1:X2} D3=0x{s.D3:X8} <- caller ROM+0x{retOff:X5}");
                    calls++;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"appends logged={calls} at step {step:N0}");
            Assert.Pass("frame-list appends traced.");
        }

        /// <summary>
        /// Walks the live 68030 page table for logical 0 (system/vectors) and logical
        /// 0xFBB08000 (framebuffer), dumping every level's descriptor, to see exactly where
        /// they both resolve to phys 0 (the collision that lets the video RAM test clobber
        /// the vectors).
        /// </summary>
        [Test]
        [Explicit]
        [Timeout(600_000)]
        public void RealRom_Capture_PageTableWalkDump()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Run until just after the page table is built + MMU live (well past 8M, before 20M).
            long step = 0;
            while (step < 12_000_000L)
            {
                if (machine.Cpu68030.State.CRP != 0 && (machine.Cpu68030.State.TC & 0x80000000u) != 0 && step > 9_000_000L) break;
                if (machine.Run(1) == 0) break; step++;
            }
            ref RetroCore.CPU.MC68K.CpuState st = ref machine.Cpu68030.State;
            uint tc = st.TC;
            int isB = (int)((tc >> 16) & 0xF), taB = (int)((tc >> 12) & 0xF), tbB = (int)((tc >> 8) & 0xF), tcB = (int)((tc >> 4) & 0xF);
            TestContext.Out.WriteLine($"step={step:N0} TC=0x{tc:X8} (IS={isB} TIA={taB} TIB={tbB} TIC={tcB}) CRP=0x{st.CRP:X8} CRPLimit=0x{st.CRPLimit:X8}");
            uint[] probes = { 0x00000000u, 0x00000008u, 0xFBB08000u, 0xFBB0800Cu };
            int[] widths = { taB, tbB, tcB };
            string[] lvln = { "A", "B", "C" };
            for (int pi = 0; pi < probes.Length; pi++)
            {
                uint la = probes[pi];
                TestContext.Out.WriteLine($"--- logical 0x{la:X8} ---");
                uint tableBase = st.CRP & 0xFFFFFFFCu;
                int descSize = ((st.CRPLimit & 3) == 3) ? 8 : 4;
                int bitPos = isB; bool done = false;
                for (int lv = 0; lv < 3 && !done; lv++)
                {
                    int w = widths[lv]; if (w == 0) break;
                    int index = (int)((la >> (32 - bitPos - w)) & ((1u << w) - 1u));
                    uint descAddr = tableBase + (uint)(index * descSize);
                    uint d0 = machine.Bus.ReadMemory32(descAddr);
                    uint d1 = descSize == 8 ? machine.Bus.ReadMemory32(descAddr + 4) : 0;
                    int dt = (int)(d0 & 3);
                    string dts = dt == 0 ? "INVALID" : dt == 1 ? "PAGE(early-term)" : dt == 2 ? "TABLE4" : "TABLE8";
                    TestContext.Out.WriteLine($"  L{lvln[lv]} idx={index,3} @0x{descAddr:X8} desc=0x{d0:X8}{(descSize == 8 ? $",0x{d1:X8}" : "")} dt={dt}({dts})");
                    if (dt == 0) { done = true; break; }
                    if (dt == 1)
                    {
                        uint frame = descSize == 8 ? d1 : d0;
                        TestContext.Out.WriteLine($"     -> EARLY-TERM frame=0x{frame & 0xFFFFFF00u:X8}, page covers {32 - (bitPos + w)} offset bits -> phys high bits from frame, low from logical");
                        done = true; break;
                    }
                    tableBase = (descSize == 8 ? d1 : d0) & 0xFFFFFFF0u;
                    descSize = dt == 3 ? 8 : 4; bitPos += w;
                }
            }
            Assert.Pass("page-table walk dumped.");
        }

        /// <summary>
        /// Traces every change to the VIA1 ACR (reg 11 @ +0x1600), with the writing PC.
        /// MAME has ACR=0x0C (shift-register mode 3 = ADB clock) at Boot_AttemptBoot; ours
        /// is 0x00. Shows whether our boot ever programs the SR for ADB, and where it
        /// diverges if it does not.
        /// </summary>
        [Test]
        [Explicit]
        [Timeout(600_000)]
        public void RealRom_Capture_Via1AcrWrites()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long maxSteps = 30_000_000L;
            long step = 0; byte prev = machine.Bus.ReadMemory(0x50F01600u); uint prevPc = 0; int changes = 0;
            bool reachedAttempt = false;
            // Coverage of the ADB shift-register routine MAME runs (ROM+0xA67C writes
            // ACR=0x0C). If our boot never enters [0xA640,0xA6A0] the ADB init that calls
            // it is skipped/diverges upstream.
            long adbRegionHits = 0; uint adbMaxOff = 0;
            while (step < maxSteps)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off == 0x002FCu) { reachedAttempt = true; break; }
                if (off >= 0x0A600u && off < 0x0A700u) { adbRegionHits++; if (off > adbMaxOff) adbMaxOff = off; }
                byte cur = machine.Bus.ReadMemory(0x50F01600u);
                if (cur != prev)
                {
                    uint pcOff = (prevPc - 0x40000000u) & 0x7FFFFu;
                    TestContext.Out.WriteLine($"[{step,10:N0}] VIA1 ACR 0x{prev:X2} -> 0x{cur:X2}  by instr near ROM+0x{pcOff:X5}  (SR mode bits2-4={(cur >> 2) & 7}, T2 bit5={(cur >> 5) & 1})");
                    prev = cur; if (++changes > 40) break;
                }
                prevPc = machine.Cpu68030.State.PC;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"final ACR=0x{machine.Bus.ReadMemory(0x50F01600u):X2} reachedAttempt={reachedAttempt} changes={changes} step={step:N0}");
            TestContext.Out.WriteLine($"ADB-SR region [0xA600,0xA700) hits={adbRegionHits} maxOff=0x{adbMaxOff:X5} (MAME runs 0xA67C bclr#4,ACR)");
            Assert.Pass("ACR-write trace captured.");
        }

        /// <summary>
        /// At the boot loader (vectors already clobbered), forces the RBV VBL slot IRQ
        /// (exactly what RBV.Tick does every 20000 ticks in the live host) and checks
        /// whether it drives a level-2 CPU interrupt that vectors through the garbage
        /// vectors into oblivion — reproducing the live-host black-screen deterministically.
        /// MAME survives the same point, so if this derails us, the spurious VBL assertion
        /// (or its enable state) is the bug.
        /// </summary>
        [Test]
        [Explicit]
        [Timeout(600_000)]
        public void RealRom_Capture_VblInterruptKillsBoot()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            long step = 0; bool reached = false;
            while (step < 30_000_000L)
            {
                if (((machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu) == 0x002FCu) { reached = true; break; }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"reached Boot_AttemptBoot={reached} at step {step:N0}");
            Assert.That(reached, Is.True, "must reach the boot loader first");

            int lvlBefore = machine.Cpu68030.PendingInterruptLevel;
            byte slotStatusBefore = machine.Rbv.SlotIRQStatus;
            // VIA1 IFR (reg13 @ +0x1A00) + IER (reg14 @ +0x1C00). 6522 IFR bits:
            // 0=CA2,1=CA1(VBL via the 60Hz tick),2=SR,3=CB2,4=CB1,5=T2,6=T1,7=IRQ-any.
            byte via1Ifr = machine.Bus.ReadMemory(0x50F01A00u);
            byte via1Ier = machine.Bus.ReadMemory(0x50F01C00u);
            byte via1Acr = machine.Bus.ReadMemory(0x50F01600u); // reg 11 (ACR): bit5 = T2 mode (0=timed/PHI2, 1=PB6 count)
            TestContext.Out.WriteLine($"VIA1 ACR=0x{via1Acr:X2}  (T2 mode bit5: {((via1Acr & 0x20) != 0 ? "PB6-count" : "timed/PHI2")})");
            uint vec2 = ((uint)machine.Bus.ReadMemory(0x8) << 24) | ((uint)machine.Bus.ReadMemory(0x9) << 16) | ((uint)machine.Bus.ReadMemory(0xA) << 8) | machine.Bus.ReadMemory(0xB);
            TestContext.Out.WriteLine($"before VBL: PendingIntLevel={lvlBefore} RBV slotStatus=0x{slotStatusBefore:X2} vec2@phys8=0x{vec2:X8}");
            TestContext.Out.WriteLine($"VIA1 IFR=0x{via1Ifr:X2} IER=0x{via1Ier:X2}  (MAME had IFR=0x50 IER=0xA7, bit7 clear=not asserting)");

            // Force the VBL slot IRQ exactly like RBV.Tick (line 458: SetSlotIRQ(0x40,true)).
            machine.Rbv.SetSlotIRQ(0x40, true);
            int lvlAfter = machine.Cpu68030.PendingInterruptLevel;
            TestContext.Out.WriteLine($"after  VBL: PendingIntLevel={lvlAfter}  (RBV asserted CPU IRQ: {lvlAfter > lvlBefore})");

            // Step and watch for the CPU leaving ROM into garbage (the derail).
            bool derailed = false; uint finalPc = 0;
            for (int i = 0; i < 2000; i++)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                uint pc = machine.Cpu68030.State.PC;
                finalPc = pc;
                bool inRom = (pc & 0xFFF80000u) == 0x40800000u;
                bool inLowRam = pc < 0x00200000u;
                if (!inRom && !inLowRam) { derailed = true; break; }
            }
            TestContext.Out.WriteLine($"after stepping: derailed={derailed} finalPC=0x{finalPc:X8} SSP=0x{machine.Cpu68030.State.SSP:X8} halted={machine.Cpu68030.State.HaltedFlag}");
            Assert.Pass("VBL-interrupt reproduction captured.");
        }

        /// <summary>
        /// Traces every VmBumpAlloc call (ROM+0x48D6) during the page-table build: the
        /// requested size (D0) and the running pool pointer, to see the physical layout
        /// the ROM allocates (framebuffer vs system) and whether the system region lands
        /// on a non-1MB-aligned frame (the cause of the 1MB-page mask folding it to phys 0).
        /// </summary>
        [Test]
        [Explicit]
        [Timeout(600_000)]
        public void RealRom_Capture_BumpAllocCalls()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long maxSteps = 30_000_000L;
            long step = 0; int calls = 0;
            while (step < maxSteps && calls < 40)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off == 0x048D6u)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    // A0 just loaded = (-0x64,A5) framebuffer base global; the pool ptr is
                    // (-0x54,A4). Log D0 (requested size) + A4/A5 so we can correlate frames.
                    TestContext.Out.WriteLine($"[{step,12:N0}] VmBumpAlloc#{calls} size=D0=0x{s.D0:X8} A4=0x{s.A4:X8} A5=0x{s.A5:X8} A0=0x{s.A0:X8}");
                    calls++;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"total VmBumpAlloc calls logged={calls} at step {step:N0}");
            Assert.Pass("bump-alloc trace captured.");
        }

        /// <summary>
        /// Watches the bus-error exception vector (phys 0x8) across the whole boot to find
        /// whether/where the ROM installs a valid handler (0x4080xxxx) — MAME has it set to
        /// 0x408026F0 at Boot_AttemptBoot; ours is RAM garbage, so the boot never survives
        /// the first interrupt. Logs every transition with the writing PC.
        /// </summary>
        [Test]
        [Explicit]
        [Timeout(600_000)]
        public void RealRom_Capture_VectorTableWriter()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint V = 0x00000008u;     // bus-error vector, physical low memory (VBR=0)
            const long maxSteps = 30_000_000L;
            uint RdV() => ((uint)machine.Bus.ReadMemory(V) << 24) | ((uint)machine.Bus.ReadMemory(V + 1) << 16) | ((uint)machine.Bus.ReadMemory(V + 2) << 8) | machine.Bus.ReadMemory(V + 3);

            long step = 0; uint prev = RdV(); uint prevPc = 0; int changes = 0;
            while (step < maxSteps)
            {
                uint cur = RdV();
                if (cur != prev)
                {
                    bool rom = (cur & 0xFFF80000u) == 0x40800000u;
                    bool prevRom = (prev & 0xFFF80000u) == 0x40800000u;
                    // Log every clobber FROM a ROM handler TO non-ROM (the bug). Skip the
                    // routine ROM<->ROM Memory-Manager BERR-vector swaps.
                    if (!rom && prevRom)
                    {
                        uint off = (prevPc - 0x40000000u) & 0x7FFFFu;
                        TestContext.Out.WriteLine($"[{step,12:N0}] CLOBBER *(phys 0x8) 0x{prev:X8} -> 0x{cur:X8}  by instr near ROM+0x{off:X5} (live 0x{prevPc:X8})  A0=0x{machine.Cpu68030.State.A0:X8} A1=0x{machine.Cpu68030.State.A1:X8} D0=0x{machine.Cpu68030.State.D0:X8}");
                        if (++changes > 20) { TestContext.Out.WriteLine("(20 clobbers — stop)"); break; }
                    }
                    prev = cur;
                }
                prevPc = machine.Cpu68030.State.PC;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"final *(phys 0x8)=0x{RdV():X8} after {step:N0} steps, changes={changes}");
            Assert.Pass("vector-table writer traced.");
        }

        [Test]
        [Explicit]
        [Timeout(600_000)]
        public void RealRom_Capture_AlignedBootReachesAttempt()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long maxSteps = 60_000_000L;
            long step = 0;
            long firstFramebuffer = -1, firstValidator = -1, firstAttempt = -1, firstHappy = -1, firstSad = -1;
            uint maxOff = 0;
            while (step < maxSteps)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off > maxOff && off < 0x80000u) maxOff = off;
                if (off == 0x0680Au && firstFramebuffer < 0) firstFramebuffer = step;   // Video_SetupFramebuffer
                if (off == 0x0DBAEu && firstValidator < 0) firstValidator = step;        // old crash point
                if (off == 0x002FCu && firstAttempt < 0)
                {
                    firstAttempt = step;                                                 // Boot_AttemptBoot (GOAL)
                    // Dump the 68030 exception vector table at the boot loader. VBR=0,
                    // so vectors live at LOGICAL 0x0 (vec N at 0x0+N*4), read through the
                    // live PMMU. The live real-time host crashes here when a VBL/level-7
                    // interrupt fires and vectors through a BAD vector — so check whether
                    // these are valid ROM handler addresses (0x4080xxxx) or RAM garbage.
                    RetroCore.CPU.MC68K.Mc68030Pmmu vpmmu = new(machine.Cpu68030);
                    uint vbr = machine.Cpu68030.State.VBR;
                    TestContext.Out.WriteLine($"  --- exception vectors at Boot_AttemptBoot (VBR=0x{vbr:X8}) ---");
                    int[] vnums = { 2, 3, 4, 9, 24, 25, 26, 27, 28, 29, 30, 31 };          // bus/addr/illegal/trace/spurious/autovec1-7
                    string[] vname = { "BusErr", "AddrErr", "Illegal", "Trace", "Spurious", "AutoVec1", "AutoVec2", "AutoVec3(VBL?)", "AutoVec4", "AutoVec5", "AutoVec6", "AutoVec7(NMI)" };
                    for (int vi = 0; vi < vnums.Length; vi++)
                    {
                        uint la = vbr + (uint)(vnums[vi] * 4);
                        uint val = 0xDEADBEEFu; bool okv = vpmmu.Translate(la, RetroCore.Abstractions.Cpu.AccessKind.Read, 5, out uint pa, out _, out _);
                        if (okv) val = ((uint)machine.Bus.ReadMemory(pa) << 24) | ((uint)machine.Bus.ReadMemory(pa + 1) << 16) | ((uint)machine.Bus.ReadMemory(pa + 2) << 8) | machine.Bus.ReadMemory(pa + 3);
                        TestContext.Out.WriteLine($"    vec{vnums[vi],2} {vname[vi],-14} @log 0x{la:X4} -> {(okv ? $"phys 0x{pa:X8} = 0x{val:X8} {((val & 0xFFF80000u) == 0x40800000u ? "(ROM ok)" : "<<< NOT ROM")}" : "TRANSLATE FAULT")}");
                    }
                }
                if (off == 0x017DAu && firstHappy < 0) firstHappy = step;                // Happy Mac (UNVERIFIED landmark)
                if (off == 0x02240u && firstSad < 0) firstSad = step;                    // boot-device-scan helper (_SlotManager A06E) — NOT a Sad Mac
                // After reaching Boot_AttemptBoot, run a window to confirm a HEALTHY loop
                // (no halt) — the same no-boot-disk state MAME sits in (blinking "?").
                if (firstAttempt >= 0 && step > firstAttempt + 1_000_000L) break;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            bool halted = machine.Cpu68030.State.HaltedFlag != 0;
            TestContext.Out.WriteLine($"steps={step:N0} maxOff=0x{maxOff:X5} halted={halted}");
            TestContext.Out.WriteLine($"  Video_SetupFramebuffer(0x680A): {(firstFramebuffer < 0 ? "NOT REACHED" : firstFramebuffer.ToString("N0"))}");
            TestContext.Out.WriteLine($"  HandleValidator(0xDBAE old crash): {(firstValidator < 0 ? "not hit" : firstValidator.ToString("N0"))}");
            TestContext.Out.WriteLine($"  Boot_AttemptBoot(0x2FC GOAL): {(firstAttempt < 0 ? "NOT REACHED" : firstAttempt.ToString("N0"))}");
            TestContext.Out.WriteLine($"  Happy Mac(0x17DA,unverified): {(firstHappy < 0 ? "no" : firstHappy.ToString("N0"))}");
            TestContext.Out.WriteLine($"  boot-scan helper(0x2240): {(firstSad < 0 ? "no" : firstSad.ToString("N0"))}");
            // Healthy outcome = reached Boot_AttemptBoot and kept running (no halt),
            // i.e. the no-disk boot-loader loop. This is the verified milestone.
            Assert.That(firstAttempt, Is.GreaterThanOrEqualTo(0), "boot should reach Boot_AttemptBoot");
            Assert.That(halted, Is.False, "boot should keep running the boot-loader loop, not halt");
        }

        [Test]
        public void RealRom_TracePcsBefore_SccInitEntry_42E76()
        {
            // Walk boot until PC enters the SCC-init-from-table routine
            // (0x40842E76). Record the 60 distinct PCs IMMEDIATELY before
            // it. Tells us what upstream routine called SCC init — that
            // caller is the entry to the "wait-for-debugger / serial monitor"
            // block, and is where D7 bit 22 (timeout-enable) would be set
            // before jumping into the monitor.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint InitEntry = 0x40842E76u;
            uint[] ring = new uint[60];
            int idx = 0;
            int seen = 0;
            uint lastPc = 0;
            long stepped = 0;
            const long maxSteps = 200_000_000L;
            while (stepped < maxSteps && machine.Cpu68030.State.PC != InitEntry)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != lastPc)
                {
                    ring[idx] = pc;
                    idx = (idx + 1) % ring.Length;
                    if (seen < ring.Length) seen++;
                    lastPc = pc;
                }
                machine.Run(1);
                stepped++;
            }

            if (machine.Cpu68030.State.PC != InitEntry)
            {
                Assert.Inconclusive($"Did not reach SCC init entry at 0x{InitEntry:X8} in {maxSteps:N0} steps.");
                return;
            }

            TestContext.Out.WriteLine($"Reached SCC init entry 0x{InitEntry:X8} after {stepped:N0} instructions.");
            TestContext.Out.WriteLine($"D7 = 0x{machine.Cpu68030.State.D7:X8}");
            TestContext.Out.WriteLine($"A3 = 0x{machine.Cpu68030.State.A3:X8}  D3 = 0x{machine.Cpu68030.State.D3:X8}  A6 = 0x{machine.Cpu68030.State.A6:X8}");
            TestContext.Out.WriteLine($"Last {seen} distinct PCs (oldest -> newest, then SCC init entry):");
            int start = (idx - seen + ring.Length) % ring.Length;
            for (int i = 0; i < seen; i++)
            {
                uint pc = ring[(start + i) % ring.Length];
                uint romOff = (pc - 0x40000000u) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  [{i,3}] 0x{pc:X8} (ROM+0x{romOff:X5})");
            }
            TestContext.Out.WriteLine($"  [   ] 0x{InitEntry:X8} <-- SCC init entry");

            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(InitEntry));
        }

        [Test]
        public void RealRom_TraceD2_AtEachDispatcherReentry()
        {
            // Capture D2 every time the CPU enters POST_DispatchTests
            // (PC == 0x40802F18). The sequence of D2 values is exactly the
            // sequence of phase result codes the BIOS has emitted; one of
            // them will be a fault code (0xFDxx high byte) that selects
            // the fault-recovery descriptor whose handler chains to the
            // SCC monitor.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint DispatchPc = 0x40802F18u;
            System.Collections.Generic.List<(long stepIdx, uint d2)> hits =
                new System.Collections.Generic.List<(long, uint)>();
            long stepped = 0;
            const long maxSteps = 200_000_000L;
            uint lastPc = 0;
            while (stepped < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == DispatchPc && lastPc != DispatchPc)
                {
                    hits.Add((stepped, machine.Cpu68030.State.D2));
                    if (hits.Count >= 200) break;
                }
                lastPc = pc;
                machine.Run(1);
                stepped++;
            }

            TestContext.Out.WriteLine($"POST_DispatchTests reentries (first {hits.Count}):");
            for (int i = 0; i < hits.Count; i++)
            {
                uint d2 = hits[i].d2;
                ushort key = (ushort)(d2 & 0xFFFFu);
                byte highByte = (byte)((d2 >> 8) & 0xFFu);
                string note = highByte == 0xFD ? "  <-- FAULT (0xFDxx)" : "";
                TestContext.Out.WriteLine($"  [{i,3}] step={hits[i].stepIdx,10:N0}  D2=0x{d2:X8}  key=0x{key:X4}  highByte=0x{highByte:X2}{note}");
            }

            Assert.That(hits.Count, Is.GreaterThan(0), "Boot should hit POST_DispatchTests at least once");
        }

        [Test]
        public void RealRom_FindWhereD2_BecomesFD05()
        {
            // Record a sliding window of the last 64 PCs. Stop the moment D2's
            // low word transitions to 0xFD05. Print the PC ring buffer + the
            // CPU state at that step. This is the upstream chip-probe whose
            // failure feeds 0xFD05 into the POST_DispatchTests descriptor
            // walker.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const int WindowSize = 350;
            uint[] ring = new uint[WindowSize];
            int ringIdx = 0;
            long stepped = 0;
            const long maxSteps = 5_000L; // first fault is at step ~962, so 5k is plenty
            uint prevD2Low = 0;
            long foundStep = -1;
            uint foundD2 = 0;
            uint foundPc = 0;
            while (stepped < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                ring[ringIdx] = pc;
                ringIdx = (ringIdx + 1) % WindowSize;

                uint d2 = machine.Cpu68030.State.D2;
                uint d2Low = d2 & 0xFFFFu;
                if (d2Low == 0xFD05u && prevD2Low != 0xFD05u)
                {
                    foundStep = stepped;
                    foundD2 = d2;
                    foundPc = pc;
                    break;
                }
                prevD2Low = d2Low;
                machine.Run(1);
                stepped++;
            }

            TestContext.Out.WriteLine($"D2.W -> 0xFD05 transition:");
            TestContext.Out.WriteLine($"  step:  {foundStep}");
            TestContext.Out.WriteLine($"  PC:    0x{foundPc:X8}");
            TestContext.Out.WriteLine($"  D2:    0x{foundD2:X8}");
            TestContext.Out.WriteLine($"  D0=0x{machine.Cpu68030.State.D0:X8}  D1=0x{machine.Cpu68030.State.D1:X8}  D2=0x{machine.Cpu68030.State.D2:X8}  D3=0x{machine.Cpu68030.State.D3:X8}");
            TestContext.Out.WriteLine($"  D4=0x{machine.Cpu68030.State.D4:X8}  D5=0x{machine.Cpu68030.State.D5:X8}  D6=0x{machine.Cpu68030.State.D6:X8}  D7=0x{machine.Cpu68030.State.D7:X8}");
            TestContext.Out.WriteLine($"  A0=0x{machine.Cpu68030.State.A0:X8}  A1=0x{machine.Cpu68030.State.A1:X8}  A2=0x{machine.Cpu68030.State.A2:X8}  A3=0x{machine.Cpu68030.State.A3:X8}");
            TestContext.Out.WriteLine($"  A4=0x{machine.Cpu68030.State.A4:X8}  A5=0x{machine.Cpu68030.State.A5:X8}  A6=0x{machine.Cpu68030.State.A6:X8}");
            TestContext.Out.WriteLine($"Last {WindowSize} PCs (oldest first):");
            for (int i = 0; i < WindowSize; i++)
            {
                int idx = (ringIdx + i) % WindowSize;
                TestContext.Out.WriteLine($"  [{i,3}] 0x{ring[idx]:X8}");
            }

            Assert.That(foundStep, Is.GreaterThanOrEqualTo(0), "D2.W=0xFD05 should appear within the trace window");
        }

        // ------------------------------------------------------------------
        // Phase 6 — Composite boot-progress landmark test.
        //
        // This is the regression-locked checkpoint for the boot path. As the
        // emulator fixes successive issues (currently the VIA1 cross-probe in
        // Phase 2.5), more landmarks will flip from "not reached" to visited.
        //
        // Re-baseline the Assert minimums whenever a new phase becomes
        // reliably reachable.
        // ------------------------------------------------------------------

        // Every PC mapped through Phase 1..Phase 5 of the BIOS walkthrough.
        // PCs are runtime form (upper-mirror flag 0x40800000); ROM offsets
        // are (PC & 0x7FFFF). See DOCS/BIOS_POST_Walkthrough.md for context.
        private static readonly (uint Pc, string Name, string Phase)[] BootProgressLandmarks = new (uint, string, string)[]
        {
            // --- Phase 1: reset + early POST ----------------------------------
            (0x4080002Au, "ResetTrampoline",                         "Phase1"),
            (0x4080008Cu, "ResetEntry",                              "Phase1"),
            (0x408000B4u, "ResetEntry+0x28 (post-POST return)",      "Phase1"),
            (0x40802E00u, "POST_Main",                               "Phase1"),
            (0x40802E2Au, "POST_Main continuation",                  "Phase1"),

            // --- Phase 2: POST_DispatchTests internals ------------------------
            (0x40802F18u, "POST_DispatchTests entry",                "Phase2"),
            (0x40802F52u, "POST_DispatchTests fresh-test path",      "Phase2"),
            (0x40802F64u, "POST_DispatchTests classifier-return",    "Phase2"),
            (0x40802F72u, "POST_DispatchTests post-classifier",      "Phase2"),

            // --- Phase 2.5: failing chip-presence test ------------------------
            (0x40803064u, "POST_Test01_VIA1_DecodeAliasProbe",       "Phase2.5"),
            (0x40803124u, "POST_Test01_InnerProbe_WalkVIADecode",    "Phase2.5"),
            (0x4080321Au, "POST_Test01_Classifier_VIARegisterRMW",   "Phase2.5"),

            // --- Phase 3: POST_RouteResult routing math -----------------------
            (0x408008E0u, "POST_RouteResult",                        "Phase3"),

            // --- Phase 4: POST_NormalBootEntry chip-init chain ----------------
            (0x40840EEEu, "Runtime VBR target (set by Phase 4)",     "Phase4"),
            (0x40841118u, "POST_NormalBootEntry",                    "Phase4"),
            (0x4084142Cu, "POST_DispatchTests (Phase 4 re-entry)",   "Phase4"),
            (0x40843148u, "Phase4 settle-delay helper",              "Phase4"),
            (0x40844690u, "Phase4 primary chip-init dispatcher",     "Phase4"),

            // --- Phase 5: SCC fault monitor chain -----------------------------
            (0x408429ACu, "SCC_MonitorBlock_Entry",                  "Phase5"),
            (0x408429BCu, "SCC CmdParser",                           "Phase5"),
            (0x40842A14u, "SCC_StarCmd_DispatchTable (data)",        "Phase5"),
            (0x40842AA0u, "SCC_SerialMonitor_StateMachine",          "Phase5"),
            (0x40842AA4u, "SCC_SerialMonitor_StateMachine+4 stall",  "Phase5"),
            (0x40842ABAu, "SCC_AfterTimerTick",                      "Phase5"),
            (0x40842ACAu, "SCC_AfterBannerPrint",                    "Phase5"),
            (0x40842AE4u, "Diagnostic jump-table",                   "Phase5"),
            (0x40842AFAu, "SCC_AfterPromptStar",                     "Phase5"),
            (0x40842E48u, "SCC_LoadChipPointers_FromUSP",            "Phase5"),
            (0x40842E76u, "SCC_Init_FromRegisterPairTable",          "Phase5"),
            (0x40842ED6u, "SCC_ChA_TxByte_D0b",                      "Phase5"),
            (0x40842EF2u, "SCC_ChA_TxString_A1",                     "Phase5"),
            (0x40842F0Cu, "SCC banner string",                       "Phase5"),
            (0x40842F3Eu, "VIA1_T2_DelayTickAndDecrement",           "Phase5"),
            (0x40842F6Au, "SCC_Poll_ChA_RR0_RxByte",                 "Phase5"),
            (0x40842FB8u, "SCC_StarCmd_ParseHexArgs",                "Phase5"),
        };

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_CompositeBootProgressLandmarks()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            int n = BootProgressLandmarks.Length;
            bool[] visited = new bool[n];
            long[] firstSeenStep = new long[n];
            for (int i = 0; i < n; i++)
            {
                firstSeenStep[i] = -1L;
            }

            // Exact stall PC — once we settle here for many consecutive steps
            // we know boot has reached the documented hang and further stepping
            // is a waste.
            const uint StallPc = 0x40842AA4u;
            const int StallSettleSteps = 200_000;
            int stallStreak = 0;

            const long maxSteps = 200_000_000L;
            long step = 0;

            // Hot-PC histogram for the LAST window of steps — shows where the
            // boot is actually cycling at end of run. Page-granular (PC & ~0xFF)
            // so loop bodies cluster together.
            const long HistogramWindow = 200_000L;
            System.Collections.Generic.Dictionary<uint, long> hotPcs =
                new System.Collections.Generic.Dictionary<uint, long>(1024);
            long histogramStartStep = -1;

            while (step < maxSteps)
            {
                long executed = machine.Run(1);
                if (executed == 0) break;
                step++;

                uint pc = machine.Cpu68030.State.PC;

                for (int i = 0; i < n; i++)
                {
                    if (!visited[i] && BootProgressLandmarks[i].Pc == pc)
                    {
                        visited[i] = true;
                        firstSeenStep[i] = step;
                        TestContext.Out.WriteLine(
                            $"[OK ] step={step,10:N0}  0x{pc:X8}  {BootProgressLandmarks[i].Phase}.{BootProgressLandmarks[i].Name}");
                    }
                }

                // Track hot PCs in the last HistogramWindow steps.
                if (step > maxSteps - HistogramWindow)
                {
                    if (histogramStartStep < 0) histogramStartStep = step;
                    uint page = pc & 0xFFFFFF00u; // 256-byte bucket
                    if (hotPcs.TryGetValue(page, out long count))
                    {
                        hotPcs[page] = count + 1;
                    }
                    else
                    {
                        hotPcs[page] = 1;
                    }
                }

                if (pc == StallPc)
                {
                    stallStreak++;
                    if (stallStreak >= StallSettleSteps) break;
                }
                else
                {
                    stallStreak = 0;
                }
            }

            // Print the progress table.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"Boot-progress landmarks after {step:N0} instructions:");
            TestContext.Out.WriteLine("");
            int reachedCount = 0;
            for (int i = 0; i < n; i++)
            {
                if (visited[i])
                {
                    reachedCount++;
                    TestContext.Out.WriteLine(
                        $"[OK ] step={firstSeenStep[i],10:N0}  0x{BootProgressLandmarks[i].Pc:X8}  {BootProgressLandmarks[i].Phase}.{BootProgressLandmarks[i].Name}");
                }
                else
                {
                    TestContext.Out.WriteLine(
                        $"[..] not reached       0x{BootProgressLandmarks[i].Pc:X8}  {BootProgressLandmarks[i].Phase}.{BootProgressLandmarks[i].Name}");
                }
            }
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"Reached {reachedCount} / {n} landmarks.");

            // Hot-PC histogram — top 20 most-visited 256-byte pages in the
            // final HistogramWindow steps. Shows where boot is cycling at end.
            if (hotPcs.Count > 0)
            {
                TestContext.Out.WriteLine("");
                TestContext.Out.WriteLine(
                    $"Hot-PC histogram (top 20 pages, last {step - histogramStartStep + 1:N0} steps):");
                uint[] keys = new uint[hotPcs.Count];
                long[] counts = new long[hotPcs.Count];
                int kc = 0;
                foreach (System.Collections.Generic.KeyValuePair<uint, long> kvp in hotPcs)
                {
                    keys[kc] = kvp.Key;
                    counts[kc] = kvp.Value;
                    kc++;
                }
                // Simple selection sort for top 20 (no LINQ).
                int top = kc < 20 ? kc : 20;
                for (int i = 0; i < top; i++)
                {
                    int maxIdx = i;
                    for (int j = i + 1; j < kc; j++)
                    {
                        if (counts[j] > counts[maxIdx]) maxIdx = j;
                    }
                    if (maxIdx != i)
                    {
                        long ct = counts[i]; counts[i] = counts[maxIdx]; counts[maxIdx] = ct;
                        uint pk = keys[i]; keys[i] = keys[maxIdx]; keys[maxIdx] = pk;
                    }
                    uint romOff = keys[i] & 0x7FFFFu;
                    TestContext.Out.WriteLine(
                        $"  0x{keys[i]:X8}  (ROM+0x{romOff:X5})  count={counts[i],10:N0}");
                }
            }
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"Final PC at step {step:N0}: 0x{machine.Cpu68030.State.PC:X8}");

            // Assert: must reach at least the Phase 2 / Phase 2.5 baseline.
            // (Phases 3-5 will become required as the upstream VIA1 bug is fixed.)
            int idxPostMain = FindLandmarkIndex(0x40802E00u);
            int idxPostDispatch = FindLandmarkIndex(0x40802F18u);
            int idxTest01Probe = FindLandmarkIndex(0x40803064u);
            int idxTest01Classifier = FindLandmarkIndex(0x4080321Au);

            Assert.That(visited[idxPostMain], Is.True, "Phase 1 POST_Main must be reached.");
            Assert.That(visited[idxPostDispatch], Is.True, "Phase 2 POST_DispatchTests must be reached.");
            Assert.That(visited[idxTest01Probe], Is.True, "Phase 2.5 POST_Test01_VIA1_DecodeAliasProbe must be reached.");
            Assert.That(visited[idxTest01Classifier], Is.True, "Phase 2.5 POST_Test01_Classifier_VIARegisterRMW must be reached.");
        }

        // Probe what our bus actually returns at the JMP target 0x40844690
        // (upper-mirror form of ROM offset 0x44690 — the chip-init dispatcher).
        // The boot's JMP at ROM+0x411F8 is `4E FA 34 96` = jmp (d16,PC)
        // d16=0x3496, so target = 0x408411FA + 0x3496 = 0x40844690.
        [Test]
        public void RealRom_ProbeBus_ChipInitDispatcherAddress()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            RetroCore.Abstractions.ISystemBus bus = machine.Cpu68030.State.Bus;

            // 1. Read at low-ROM address (overlay): 0x00044690 should mirror ROM
            //    while overlay is active.
            // 2. Read at upper-mirror form 0x40844690 (after overlay deactivated).
            // 3. Read raw ROM at 0x40044690.
            uint atLow = bus.ReadMemory32(0x00044690u);
            uint atRomBase = bus.ReadMemory32(0x40044690u);
            uint atMirror4 = bus.ReadMemory32(0x40444690u);
            uint atMirror8 = bus.ReadMemory32(0x40844690u);
            uint atMirrorC = bus.ReadMemory32(0x40C44690u);

            TestContext.Out.WriteLine($"Bus probes for chip-init dispatcher (expected: same value at every alias):");
            TestContext.Out.WriteLine($"  0x00044690 (low/overlay) = 0x{atLow:X8}");
            TestContext.Out.WriteLine($"  0x40044690 (ROM base)    = 0x{atRomBase:X8}");
            TestContext.Out.WriteLine($"  0x40444690 (mirror+0x4)  = 0x{atMirror4:X8}");
            TestContext.Out.WriteLine($"  0x40844690 (mirror+0x8)  = 0x{atMirror8:X8}  <-- JMP target");
            TestContext.Out.WriteLine($"  0x40C44690 (mirror+0xC)  = 0x{atMirrorC:X8}");
        }

        private static int FindLandmarkIndex(uint pc)
        {
            for (int i = 0; i < BootProgressLandmarks.Length; i++)
            {
                if (BootProgressLandmarks[i].Pc == pc) return i;
            }
            return -1;
        }

        // ------------------------------------------------------------------
        // Stop the boot the moment PC leaves the ROM mirror window
        // (0x40000000..0x4FFFFFFF). Print the ring buffer of recent PCs
        // and the register state — this tells us exactly which ROM
        // instruction launched the bad jump.
        //
        // After the VIA1 PA-strap fix (commit eda7c60fe) the composite
        // landmark test shows the CPU ping-ponging between 0x002C2700
        // (low RAM) and 0xAAAA2700 (uninitialised RAM read as garbage)
        // at end of run. This test finds the FIRST departure from the
        // ROM window.
        // ------------------------------------------------------------------
        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_FindFirstNonRomPc()
        {
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const int RingSize = 64;
            uint[] ring = new uint[RingSize];
            int ringIdx = 0;
            long step = 0;
            const long maxSteps = 200_000_000L;

            // ROM mirror window covers 0x40000000..0x4FFFFFFF (16 MB of
            // 512 KB ROM mirrored). Anything outside is RAM / I/O / bad.
            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;

            uint firstNonRomPc = 0u;
            long firstNonRomStep = -1L;
            uint priorPc = 0u;

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                ring[ringIdx] = pc;
                ringIdx = (ringIdx + 1) % RingSize;

                if (pc < RomMirrorStart || pc > RomMirrorEnd)
                {
                    firstNonRomPc = pc;
                    firstNonRomStep = step;
                    break;
                }

                priorPc = pc;
                long executed = machine.Run(1);
                if (executed == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"First non-ROM PC: 0x{firstNonRomPc:X8} at step {firstNonRomStep:N0}");
            TestContext.Out.WriteLine($"Last ROM PC before departure: 0x{priorPc:X8}");
            TestContext.Out.WriteLine($"  D0=0x{machine.Cpu68030.State.D0:X8} D1=0x{machine.Cpu68030.State.D1:X8} D2=0x{machine.Cpu68030.State.D2:X8} D3=0x{machine.Cpu68030.State.D3:X8}");
            TestContext.Out.WriteLine($"  D4=0x{machine.Cpu68030.State.D4:X8} D5=0x{machine.Cpu68030.State.D5:X8} D6=0x{machine.Cpu68030.State.D6:X8} D7=0x{machine.Cpu68030.State.D7:X8}");
            TestContext.Out.WriteLine($"  A0=0x{machine.Cpu68030.State.A0:X8} A1=0x{machine.Cpu68030.State.A1:X8} A2=0x{machine.Cpu68030.State.A2:X8} A3=0x{machine.Cpu68030.State.A3:X8}");
            TestContext.Out.WriteLine($"  A4=0x{machine.Cpu68030.State.A4:X8} A5=0x{machine.Cpu68030.State.A5:X8} A6=0x{machine.Cpu68030.State.A6:X8}");
            TestContext.Out.WriteLine($"  USP=0x{machine.Cpu68030.State.USP:X8}  SSP=0x{machine.Cpu68030.State.SSP:X8}");
            TestContext.Out.WriteLine($"");
            TestContext.Out.WriteLine($"Last {RingSize} PCs leading up to the departure (oldest first):");
            for (int i = 0; i < RingSize; i++)
            {
                int idx = (ringIdx + i) % RingSize;
                uint p = ring[idx];
                string note = (p >= RomMirrorStart && p <= RomMirrorEnd)
                    ? $"ROM+0x{p & 0x7FFFFu:X5}"
                    : "OUT OF ROM";
                TestContext.Out.WriteLine($"  [{i,3}] 0x{p:X8}  {note}");
            }
        }

        // ---- Helpers for RealRom_CaptureSlotManagerCall_AtSExecTrap ----
        // 68030 is big-endian; the ROM stores SpBlock longs/words MSB-first.

        private static uint ReadLongBE(MacIIciMachine m, uint a)
            => ((uint)m.Bus.ReadMemory(a) << 24)
             | ((uint)m.Bus.ReadMemory(a + 1u) << 16)
             | ((uint)m.Bus.ReadMemory(a + 2u) << 8)
             | m.Bus.ReadMemory(a + 3u);

        private static ushort ReadWordBE(MacIIciMachine m, uint a)
            => (ushort)((m.Bus.ReadMemory(a) << 8) | m.Bus.ReadMemory(a + 1u));

        private static string HexDump(MacIIciMachine m, uint a, int count)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(count * 3);
            for (int i = 0; i < count; i++)
            {
                sb.Append(m.Bus.ReadMemory(a + (uint)i).ToString("X2"));
                sb.Append(' ');
            }
            return sb.ToString();
        }

        // Low-memory globals live at LOGICAL 0..1MB, which the IIci ROM page table
        // maps to physical Bank B (0x04000000). Read them there (physical 0 is the
        // built-in-video framebuffer, not the system globals).
        private const uint BankBBase = 0x04000000u;

        private static uint ReadLowMemL(MacIIciMachine m, uint logicalOffset)
            => ReadLongBE(m, BankBBase + logicalOffset);

        private static ushort ReadLowMemW(MacIIciMachine m, uint logicalOffset)
            => ReadWordBE(m, BankBBase + logicalOffset);

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_TraceFirstProbe()
        {
            // The POST classifier's table-selection probe (ROM 0x40003124) does a
            // read/write/read-back test of a VIA IER. Capture EVERY I/O access (read
            // AND write, with value) during the first ~80 instructions, plus the PC
            // and SR (Z flag) at the probe's return (0x4000307A), to see the probe's
            // exact sequence and whether our VIA round-trips as the ROM expects.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            long curStep = 0;
            System.Collections.Generic.List<string> log = new System.Collections.Generic.List<string>();
            RetroCore.Abstractions.Bus.MemoryAccessedHandler hook =
                (addr, space, val, isWrite, dev, type) =>
                {
                    if (addr >= 0x50000000u && addr < 0x51000000u && curStep <= 90)
                        log.Add($"  step {curStep,3}: {(isWrite ? "WRITE" : "read ")} 0x{addr:X8} = 0x{val:X2}");
                };
            machine.Bus.MemoryAccessed += hook;

            for (curStep = 0; curStep < 90; curStep++)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == 0x4000307Au || pc == 0x4080307Au)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    log.Add($"  step {curStep,3}: PROBE RETURN @0x{pc:X8} Z={(s.NotZFlag == 0 ? 1 : 0)} D1=0x{s.D1:X8} D2=0x{s.D2:X8} A0=0x{s.A0:X8} A2=0x{s.A2:X8}");
                }
                if (machine.Run(1) == 0) break;
            }
            machine.Bus.MemoryAccessed -= hook;
            for (int i = 0; i < log.Count; i++) TestContext.Out.WriteLine(log[i]);
            Assert.Pass("first-probe trace done.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_TraceClassifierIoReads()
        {
            // The POST machine classifier (steps ~39-262) reads hardware registers to
            // build a signature, then matches a class-4 (normal) or class-5 (diagnostic)
            // descriptor. Capture every I/O read (0x50xxxxxx) during the classifier so we
            // can see which register our emulator returns a value for that flips the
            // classification to class 5 (diagnostic).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            System.Collections.Generic.List<(uint addr, byte val, long step)> ioReads = new System.Collections.Generic.List<(uint, byte, long)>();
            long curStep = 0;
            RetroCore.Abstractions.Bus.MemoryAccessedHandler hook =
                (addr, space, val, isWrite, dev, type) =>
                {
                    if (!isWrite && addr >= 0x50000000u && addr < 0x51000000u)
                        ioReads.Add((addr, val, curStep));
                };
            machine.Bus.MemoryAccessed += hook;

            // Run until POST_RouteResult (the classifier is done by then).
            for (curStep = 0; curStep < 1500; curStep++)
            {
                if (machine.Cpu68030.State.PC == 0x400008E0u || machine.Cpu68030.State.PC == 0x408008E0u) break;
                if (machine.Run(1) == 0) break;
            }
            machine.Bus.MemoryAccessed -= hook;

            TestContext.Out.WriteLine($"Classifier I/O reads up to POST_RouteResult (step {curStep}): {ioReads.Count} total.");
            // Print them in order (distinct consecutive addr collapsed) so we see the probe sequence.
            uint lastAddr = 0xFFFFFFFFu;
            for (int i = 0; i < ioReads.Count; i++)
            {
                if (ioReads[i].addr != lastAddr)
                {
                    TestContext.Out.WriteLine($"  step {ioReads[i].step,4}: read 0x{ioReads[i].addr:X8} = 0x{ioReads[i].val:X2}");
                    lastAddr = ioReads[i].addr;
                }
            }
            Assert.Pass("classifier I/O reads captured.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_TraceD2EarlyWrites()
        {
            // POST_RouteResult (0x008E0) is reached at ~step 309 with D2=0xDC000505
            // (class 5 -> diagnostic). A correct boot has D2=0 there. Single-step from
            // reset and log every instruction (PPC) that changes D2, to find exactly
            // what writes the class-5 value.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            uint prevD2 = machine.Cpu68030.State.D2;
            for (long step = 0; step < 2000; step++)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == 0x400008E0u || pc == 0x408008E0u)
                {
                    TestContext.Out.WriteLine($"[reached POST_RouteResult @0x{pc:X8} at step {step:N0}] D2=0x{machine.Cpu68030.State.D2:X8}");
                    break;
                }
                if (machine.Run(1) == 0) break;
                uint d2 = machine.Cpu68030.State.D2;
                if (d2 != prevD2)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"  step {step:N0}: D2 0x{prevD2:X8} -> 0x{d2:X8}  by instr @PPC=0x{s.PPC:X8}  (now PC=0x{s.PC:X8}, D0=0x{s.D0:X8} D1=0x{s.D1:X8} A0=0x{s.A0:X8} A1=0x{s.A1:X8})");
                    prevD2 = d2;
                }
            }
            Assert.Pass("D2 early-write trace done.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_CaptureD2AtBothRoutingPoints()
        {
            // The diagnostic routing mask 0x3900 is tested at TWO points:
            //   early POST_RouteResult @ROM 0x008E0 (doc: D2=0 -> normal boot)
            //   later gate @ROM 0x42930 (we saw D2.high=5 -> SCC diagnostic).
            // Capture D2 at each to bound where fault class 5 first appears.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            long step = 0; bool early = false, late = false;
            while (step < 45_000_000L && !(early && late))
            {
                uint pc = machine.Cpu68030.State.PC;
                if (!early && (pc == 0x400008E0u || pc == 0x408008E0u))
                {
                    early = true;
                    uint d2 = machine.Cpu68030.State.D2;
                    TestContext.Out.WriteLine($"EARLY POST_RouteResult @0x{pc:X8} step {step:N0}: D2=0x{d2:X8} class(D2>>8&FF)=0x{(d2 >> 8) & 0xFF:X2} -> {(((d2 >> 8) & 0xFF) == 0 ? "NORMAL BOOT" : "DIAGNOSTIC")}");
                }
                if (!late && (pc == 0x40042930u || pc == 0x40842930u))
                {
                    late = true;
                    uint d2 = machine.Cpu68030.State.D2;
                    TestContext.Out.WriteLine($"LATE gate @0x{pc:X8} step {step:N0}: D2(entry)=0x{d2:X8} (note: gate then moveq #0,D2 and calls GETHARDWAREINFO which returns the class)");
                }
                if (machine.Run(1) == 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"early hit={early} late hit={late}");
            Assert.Pass("routing points sampled.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_ClassifierIsNotDiagnostic_Regression()
        {
            // The POST machine-classifier (ROM GETHARDWAREINFO) returns a machine-
            // class byte in D2 bits 8-15. The diagnostic gate (ROM 0x40042930)
            // routes into the SCC serial test-manager iff bit (class+3) of the
            // mask at ROM 0x40000908 (= 0x3900) is SET — i.e. classes 5/8/9/10.
            // A correctly address-decoded IIci classifies as class 2 (bit 5 clear)
            // and boots normally; class != 0 is NOT by itself diagnostic.
            //
            // This regression guards the VIA1 decode aliases (Via1Paired2000Start /
            // Via1Mirror20000Start): the classifier's address-decode self-test
            // (ROM 0x40003124 walking-bit probe + 0x4000321A signature builder)
            // reads VIA1 back through the 0x50F02000 and 0x50F21C00 aliases. Drop
            // them and the machine falls through to class 5 -> diagnostic.
            // See DOCS/POST_MachineClassifier_Investigation.md.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint DiagnosticMask = 0x3900u; // ROM 0x40000908
            bool hit = false; uint cls = 0xFFu;
            long step = 0;
            while (step < 45_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == 0x400008E0u || pc == 0x408008E0u)
                {
                    cls = (machine.Cpu68030.State.D2 >> 8) & 0xFFu;
                    hit = true;
                    break;
                }
                if (machine.Run(1) == 0) break;
                step++;
            }

            Assert.That(hit, Is.True, "early POST route result (ROM 0x008E0) never reached");
            int bitIndex = (int)((cls + 3u) & 31u);
            bool isDiagnostic = ((DiagnosticMask >> bitIndex) & 1u) != 0u;
            TestContext.Out.WriteLine($"machine-class=0x{cls:X2} bit(class+3)={bitIndex} mask=0x{DiagnosticMask:X4} -> {(isDiagnostic ? "DIAGNOSTIC" : "NORMAL")}");
            Assert.That(isDiagnostic, Is.False, $"boot classified as diagnostic (class 0x{cls:X2}); VIA1 decode aliases regressed");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_TrajectoryAfterClassifier()
        {
            // After the classifier fix the boot proceeds into normal POST. Sample
            // the PC across the run to see whether it advances or gets pinned in a
            // tight loop (e.g. the list-copy loop at ROM 0x40004508-0x40004536 that
            // terminates only on a 0xFFFFFFFF sentinel).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            uint minPc = 0xFFFFFFFFu, maxPc = 0u;
            uint prevPc = 0u; int samples = 0; int confinedRuns = 0;
            for (int chunk = 0; chunk < 90; chunk++)
            {
                long ran = machine.Run(500_000);
                uint pc = machine.Cpu68030.State.PC;
                // Track confinement: same low ROM region across consecutive samples.
                bool nearPrev = prevPc != 0u && (pc > prevPc ? pc - prevPc : prevPc - pc) < 0x100u;
                confinedRuns = nearPrev ? confinedRuns + 1 : 0;
                if (pc < minPc) minPc = pc;
                if (pc > maxPc) maxPc = pc;
                if (chunk % 10 == 0 || ran == 0)
                    TestContext.Out.WriteLine($"chunk {chunk,2} (~{(chunk + 1) * 500_000L:N0} steps): PC=0x{pc:X8}  D0=0x{machine.Cpu68030.State.D0:X8} A0=0x{machine.Cpu68030.State.A0:X8} A1=0x{machine.Cpu68030.State.A1:X8}");
                prevPc = pc; samples++;
                if (ran == 0) { TestContext.Out.WriteLine($"CPU halted at chunk {chunk}"); break; }
            }
            TestContext.Out.WriteLine($"PC window over run: 0x{minPc:X8}..0x{maxPc:X8}  confinedRuns(tail)={confinedRuns}");
            Assert.Pass("trajectory sampled.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_TraceRamMapDescriptorList()
        {
            // The boot stalls in the RAM-map copy loop at ROM 0x40004508 (called
            // from 0x40004796 with A0 = A5-0x58, A1 = A4-0x50). The loop copies
            // (addr,size) descriptor pairs until D2 == 0xFFFFFFFF; ours never finds
            // the terminator and A0 runs off the end of RAM. Capture the first
            // descriptor pairs the loop reads to see if the list is garbage or just
            // missing its terminator. Loop body: 0x40804520 reads D2, 0x40804522
            // reads D3; sample right after both are loaded (PC == 0x40804524).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // 1) Single-step to the FIRST copy-loop entry (prologue 0x40804508),
            //    where A0 = A5-0x58 (the true list start, before any (A0)+).
            bool reached = false;
            long guard0 = 0;
            while (guard0 < 60_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == 0x40804508u || pc == 0x40004508u)
                {
                    reached = true;
                    uint a0src = machine.Cpu68030.State.A0;
                    TestContext.Out.WriteLine($"copy-loop ENTRY @step {guard0:N0} PC=0x{pc:X8}: A5=0x{machine.Cpu68030.State.A5:X8} A0(src)=0x{a0src:X8} A1(dst)=0x{machine.Cpu68030.State.A1:X8}");
                    TestContext.Out.WriteLine($"  MMU: enabled={machine.Cpu68030.State.MmuEnabled} TC=0x{machine.Cpu68030.State.TC:X8} CRP=0x{machine.Cpu68030.State.CRP:X8} CRPLimit=0x{machine.Cpu68030.State.CRPLimit:X8}");
                    // A0=0x7FFFE4 is logical ramTop-0x1C. In our banked layout phys
                    // 0x7FFFE4 is the GAP (Bank A ends 0x400000, Bank B @ 0x04000000).
                    // If the list physically lives at the top of Bank B, it is at
                    // 0x04000000 + (0x7FFFE4 - 0x400000) = 0x043FFFE4. Dump both.
                    TestContext.Out.WriteLine("  phys read via bus (physical, MMU-bypassed):");
                    for (uint off = 0; off < 0x20u; off += 4u)
                    {
                        uint gapAddr = 0x007FFFE4u + off;
                        uint bankBAddr = 0x043FFFE4u + off;
                        uint gapVal = (uint)((machine.Bus.ReadMemory(gapAddr) << 24) | (machine.Bus.ReadMemory(gapAddr + 1) << 16) | (machine.Bus.ReadMemory(gapAddr + 2) << 8) | machine.Bus.ReadMemory(gapAddr + 3));
                        uint bbVal = (uint)((machine.Bus.ReadMemory(bankBAddr) << 24) | (machine.Bus.ReadMemory(bankBAddr + 1) << 16) | (machine.Bus.ReadMemory(bankBAddr + 2) << 8) | machine.Bus.ReadMemory(bankBAddr + 3));
                        TestContext.Out.WriteLine($"    gap[0x{gapAddr:X8}]=0x{gapVal:X8}   bankB[0x{bankBAddr:X8}]=0x{bbVal:X8}");
                    }
                    break;
                }
                if (machine.Run(1) == 0) break;
                guard0++;
            }
            Assert.That(reached, Is.True, "copy-loop entry (0x40804508) never reached");

            // 2) Single-step, sampling each (D2,D3) pair as it is read.
            int pairs = 0;
            long guard = 0;
            while (pairs < 24 && guard < 2_000_000L)
            {
                if (machine.Run(1) == 0) break;
                guard++;
                if (machine.Cpu68030.State.PC == 0x40804524u || machine.Cpu68030.State.PC == 0x40004524u)
                {
                    uint d2 = machine.Cpu68030.State.D2;
                    uint d3 = machine.Cpu68030.State.D3;
                    uint a0 = machine.Cpu68030.State.A0;
                    TestContext.Out.WriteLine($"  pair {pairs,2}: src~0x{(a0 - 8u):X8}  addr(D2)=0x{d2:X8} size(D3)=0x{d3:X8}{(d2 == 0xFFFFFFFFu ? "  <= TERMINATOR" : "")}");
                    pairs++;
                    if (d2 == 0xFFFFFFFFu) break;
                }
            }
            Assert.Pass("RAM-map descriptor list sampled.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_TraceSignatureBuilder()
        {
            // Capture the 4-byte machine-signature the POST classifier builds at
            // ROM 0x4000321A. The routine reads VIA1 (0x50F00000) + the paired chip
            // (0x50F02000), masks DDRA/DDRB through descriptor bytes, re-reads RA/ORB
            // to sample straps, and folds s1..s4 into D1 = (s1<<24|s2<<16|s3<<8|s4).
            // The match key is D1's low word [s3][s4]; NORMAL needs 0x0004.
            // Landmarks (ROM mirrored at 0x40800000):
            //   0x40803222 entry: log live DDRA/DDRB + RA/ORB on both chips
            //   0x40803266 swap D1: D1 high word = [s1][s2] (VIA1 samples)
            //   0x408032B2 jmp:    D1 = full [s1][s2][s3][s4]
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            long step = 0; bool gotEntry = false, gotVia1 = false, gotEnd = false;
            while (step < 45_000_000L && !gotEnd)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (!gotEntry && pc == 0x40803222u)
                {
                    gotEntry = true;
                    // DDR registers are side-effect-free to read. reg3=DDRA(0x600),
                    // reg2=DDRB(0x400), reg15=RA_ALT(0x1E00 no-handshake), reg0=ORB(0x0).
                    byte v1ddra = machine.Bus.ReadMemory(0x50F00600u);
                    byte v1ddrb = machine.Bus.ReadMemory(0x50F00400u);
                    byte v1ra = machine.Bus.ReadMemory(0x50F01E00u);
                    byte v1orb = machine.Bus.ReadMemory(0x50F00000u);
                    byte p2ddra = machine.Bus.ReadMemory(0x50F02600u);
                    byte p2ra = machine.Bus.ReadMemory(0x50F03E00u);
                    byte p2orb = machine.Bus.ReadMemory(0x50F02000u);
                    TestContext.Out.WriteLine($"ENTRY @{pc:X8} step {step:N0} A0=0x{machine.Cpu68030.State.A0:X8}");
                    TestContext.Out.WriteLine($"  VIA1(0x50F00000): DDRA=0x{v1ddra:X2} DDRB=0x{v1ddrb:X2} RA=0x{v1ra:X2} ORB=0x{v1orb:X2}");
                    TestContext.Out.WriteLine($"  PAIR(0x50F02000): DDRA=0x{p2ddra:X2} RA=0x{p2ra:X2} ORB=0x{p2orb:X2}");
                }
                if (!gotVia1 && pc == 0x40803266u)
                {
                    gotVia1 = true;
                    uint d1 = machine.Cpu68030.State.D1;
                    TestContext.Out.WriteLine($"AFTER-VIA1 @{pc:X8}: D1=0x{d1:X8}  s1(RA)=0x{(d1 >> 8) & 0xFF:X2} s2(ORB)=0x{d1 & 0xFF:X2}");
                }
                if (!gotEnd && pc == 0x408032B2u)
                {
                    gotEnd = true;
                    uint d1 = machine.Cpu68030.State.D1;
                    TestContext.Out.WriteLine($"END @{pc:X8}: D1=0x{d1:X8}  s1=0x{(d1 >> 24) & 0xFF:X2} s2=0x{(d1 >> 16) & 0xFF:X2} s3=0x{(d1 >> 8) & 0xFF:X2} s4=0x{d1 & 0xFF:X2}  key[s3s4]=0x{d1 & 0xFFFF:X4} (NORMAL needs 0x0004)");
                }
                if (machine.Run(1) == 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"entry={gotEntry} via1={gotVia1} end={gotEnd}");
            Assert.Pass("signature builder sampled.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_SelectorVsMonitorType()
        {
            // The diagnostic-vs-normal gate (ROM 0x40042930) tests bit (selector>>8)+3
            // of ROM mask 0x3900; our boot yields selector 5 -> bit 8 SET -> diagnostic.
            // The selector derives from the video config (D0=0x773F). Probe whether the
            // RBV monitor-sense (MacIIciMachineConfig.MonitorType) is the lever: for each
            // monitor type, run to the gate and capture D2(bitIndex)/D3(mask)/outcome.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            // Raw sense bytes (incl. 3, an unsupported value, to exercise the fallback).
            byte[] monitors = new byte[] { 1, 2, 3, 6 };
            for (int mi = 0; mi < monitors.Length; mi++)
            {
                MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig { MonitorType = (MacMonitorType)monitors[mi] });
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
                machine.Reset();

                long step = 0; bool hit = false;
                while (step < 40_000_000L)
                {
                    uint pc = machine.Cpu68030.State.PC;
                    if (pc == 0x4004294Cu || pc == 0x4084294Cu)
                    {
                        ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                        int bit = (int)(s.D2 & 31);
                        bool set = ((s.D3 >> bit) & 1) != 0;
                        TestContext.Out.WriteLine($"MonitorType={monitors[mi]}: gate D2=0x{s.D2:X8} (bit {bit}) D3(mask)=0x{s.D3:X8} D0=0x{s.D0:X8} -> {(set ? "DIAGNOSTIC" : "NORMAL BOOT")}");
                        hit = true;
                        break;
                    }
                    if (machine.Run(1) == 0) break;
                    step++;
                }
                if (!hit) TestContext.Out.WriteLine($"MonitorType={monitors[mi]}: gate not reached in 40M steps (final PC=0x{machine.Cpu68030.State.PC:X8})");
            }
            Assert.Pass("selector vs monitor-type sampled.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_MemoryProgressLandmarks()
        {
            // Track how far the IIci boot progresses by sampling the classic Mac OS
            // low-memory globals (read from Bank B; see ReadLowMemL). Each global is
            // written at a known boot stage, so their populated/zero state is a
            // memory-based progress gauge that complements the PC landmark test.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            machine.Run(45_000_000);

            TestContext.Out.WriteLine($"Final PC=0x{machine.Cpu68030.State.PC:X8}  (Bank B base 0x{BankBBase:X8})");
            TestContext.Out.WriteLine("Low-memory globals (logical offset -> value), with boot-stage meaning:");

            // (offset, width(4=long,2=word), name, meaning)
            (uint off, int w, string name, string meaning)[] g = new (uint, int, string, string)[]
            {
                (0x031A, 4, "Lo3Bytes",  "const 0x00FFFFFF — earliest globals init"),
                (0x0A02, 4, "OneOne",    "const 0x00010001 — early globals init"),
                (0x0A06, 4, "MinusOne",  "const 0xFFFFFFFF — early globals init"),
                (0x02AE, 4, "ROMBase",   "ROM base (expect 0x40000000) — ROM ident done"),
                (0x028E, 2, "ROM85",     "ROM rev word — ROM ident"),
                (0x0108, 4, "MemTop",    "top of RAM — RAM sizing complete (POST phase 2)"),
                (0x010C, 4, "BufPtr",    "top of usable RAM below screen/sound buffers"),
                (0x0114, 4, "HeapEnd",   "end of application heap"),
                (0x0130, 4, "ApplLimit", "application heap limit"),
                (0x0118, 4, "TheZone",   "current heap zone — Memory Manager initialised"),
                (0x02A6, 4, "SysZone",   "system heap zone base — Mem Mgr / system heap up"),
                (0x02AA, 4, "ApplZone",  "application heap zone base"),
                (0x0220, 2, "MemErr",    "Memory Manager error code (expect 0)"),
                (0x0DD0, 2, "HWCfgFlags","hardware config flags — machine identified"),
                (0x0DD2, 2, "ConfigW",   "config/video-mode flags (seen 0x773F)"),
                (0x0DD8, 4, "SlotInfoP", "Slot Manager info pointer"),
                (0x0DDC, 4, "ConfigBaseP","HW config base pointer"),
                (0x0824, 4, "ScrnBase",  "screen base — QuickDraw/video globals (high RAM)"),
                (0x08FC, 4, "JVBLTask",  "VBL task queue head — Vertical Retrace Mgr"),
                (0x016A, 4, "Ticks",     "tick counter — Time Manager / 60Hz running"),
                (0x0B22, 2, "MMUFlags",  "MMU / 32-bit mode flags"),
            };

            int populated = 0;
            for (int i = 0; i < g.Length; i++)
            {
                uint v = g[i].w == 4 ? ReadLowMemL(machine, g[i].off) : ReadLowMemW(machine, g[i].off);
                if (g[i].name != "MemErr" && v != 0u) populated++;
                string val = g[i].w == 4 ? $"0x{v:X8}" : $"0x{(ushort)v:X4}";
                TestContext.Out.WriteLine($"  0x{g[i].off:04X} {g[i].name,-11} = {val,-10}  {g[i].meaning}");
            }
            TestContext.Out.WriteLine($"Populated globals: {populated}/{g.Length - 1}.");
            Assert.Pass("memory progress sampled.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_CaptureSlotManagerCall_AtSExecTrap()
        {
            // Slot_FindAndExecSExecBlock (ROM+0x05C3A, named in Ghidra) calls
            // the _SlotManager A-line trap (A06E) with D0=5 at ROM+0x05C44,
            // then treats the returned spResult as an sExecBlock: it validates
            // a 2-byte header (rev==2, cpuType<=2) via Slot_ValidateAndAdvance-
            // SExecBlock (ROM+0x05C12) and JSRs into it at ROM+0x05C58. Boot
            // dies there because spResult resolves to 0x000040A4 (uninitialised
            // low RAM), so JSR (A2) jumps into garbage.
            //
            // This test captures, on every pass through that function:
            //   - the Slot Parameter Block (SpBlock) at A0 on entry to the trap
            //     (which slot / sResource the search targets), and
            //   - the spResult the ROM Slot Manager wrote back, plus the bytes
            //     it points at.
            // The last pass before the CPU leaves ROM is the fatal one. Raw
            // byte dumps are emitted alongside the decoded fields so the
            // SpBlock layout interpretation is independently verifiable.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Mask = 0x4007FFFFu;       // collapse runtime mirror to Ghidra base
            const uint TrapSitePc = 0x40005C44u; // _SlotManager A06E (D0=5)
            const uint JsrSitePc = 0x40005C58u;  // jsr (A2) into the sExecBlock
            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;

            const long maxSteps = 200_000_000L;
            long step = 0;
            int passes = 0;
            const int maxPasses = 64;
            uint pendingSpBlock = 0u;
            bool sawTrap = false;

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint pcLow = pc & Mask;

                if (pcLow == TrapSitePc)
                {
                    sawTrap = true;
                    uint a0 = machine.Cpu68030.State.A0;
                    pendingSpBlock = a0;
                    if (passes < maxPasses)
                    {
                        TestContext.Out.WriteLine($"--- _SlotManager call #{passes} at step {step:N0} (ROM+0x5C44) ---");
                        TestContext.Out.WriteLine($"  D0(selector)=0x{machine.Cpu68030.State.D0:X8}  SpBlock A0=0x{a0:X8}");
                        TestContext.Out.WriteLine($"  SpBlock raw   : {HexDump(machine, a0, 0x38)}");
                        TestContext.Out.WriteLine($"  spResult=0x{ReadLongBE(machine, a0):X8} spsPointer=0x{ReadLongBE(machine, a0 + 0x04u):X8} spsExecPBlk=0x{ReadLongBE(machine, a0 + 0x14u):X8} spParamData=0x{ReadLongBE(machine, a0 + 0x18u):X8}");
                        TestContext.Out.WriteLine($"  spCategory=0x{ReadWordBE(machine, a0 + 0x28u):X4} spCType=0x{ReadWordBE(machine, a0 + 0x2Au):X4} spDrvrSW=0x{ReadWordBE(machine, a0 + 0x2Cu):X4} spDrvrHW=0x{ReadWordBE(machine, a0 + 0x2Eu):X4}");
                        TestContext.Out.WriteLine($"  spTBMask=0x{machine.Bus.ReadMemory(a0 + 0x30u):X2} spSlot=0x{machine.Bus.ReadMemory(a0 + 0x31u):X2} spID=0x{machine.Bus.ReadMemory(a0 + 0x32u):X2} spExtDev=0x{machine.Bus.ReadMemory(a0 + 0x33u):X2} spByteLanes=0x{machine.Bus.ReadMemory(a0 + 0x35u):X2} spFlags=0x{machine.Bus.ReadMemory(a0 + 0x36u):X2}");
                    }
                }
                else if (pcLow == JsrSitePc)
                {
                    uint a2 = machine.Cpu68030.State.A2;
                    uint a0 = machine.Cpu68030.State.A0;
                    uint spResult = pendingSpBlock != 0u ? ReadLongBE(machine, pendingSpBlock) : 0u;
                    if (passes < maxPasses)
                    {
                        bool a2InRom = a2 >= RomMirrorStart && a2 <= RomMirrorEnd;
                        TestContext.Out.WriteLine($"  >>> JSR (A2): A2(sExecBlock)=0x{a2:X8}  A0=0x{a0:X8}  spResult=0x{spResult:X8}");
                        TestContext.Out.WriteLine($"      bytes @A2 : {HexDump(machine, a2, 0x18)}");
                        TestContext.Out.WriteLine($"      A2 region : {(a2InRom ? "ROM (plausible sExec code)" : "NOT ROM — bogus master pointer")}");
                    }
                    passes++;
                }

                // The fatal departure: PC leaves the ROM mirror entirely.
                if (pc < RomMirrorStart || pc > RomMirrorEnd)
                {
                    TestContext.Out.WriteLine($"=== CPU left ROM at step {step:N0}: PC=0x{pc:X8} (this is the boot death) ===");
                    break;
                }

                if (machine.Run(1) == 0) break;
                step++;
            }

            Assert.That(sawTrap, Is.True, "Never reached the _SlotManager sExec trap at ROM+0x5C44.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TraceForwardFrom_SExecEntry_40A4()
        {
            // RealRom_CaptureSlotManagerCall_AtSExecTrap proved the JSR (A2)
            // lands on COHERENT 68K code at 0x000040A4 (a slot-0 sExec init
            // routine), not garbage. This test answers the decisive question:
            // does that RAM-resident routine run coherently and RETURN to ROM
            // (boot is fine, the "first non-ROM PC" was a false alarm), or does
            // it crash / spin (0x40A4 really is the stall)?
            //
            // It runs boot to the first non-ROM PC, then single-steps forward,
            // recording the PC trail, whether/where execution re-enters ROM,
            // and whether it settles into a tight loop.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;
            const long maxSteps = 200_000_000L;

            long step = 0;
            uint entryPc = 0u;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc < RomMirrorStart || pc > RomMirrorEnd)
                {
                    entryPc = pc;
                    break;
                }
                if (machine.Run(1) == 0) break;
                step++;
            }

            if (entryPc == 0u)
            {
                Assert.Inconclusive("Boot never left ROM within the step budget.");
                return;
            }

            TestContext.Out.WriteLine($"Entered non-ROM code at PC=0x{entryPc:X8} (step {step:N0}). Tracing forward to first WILD pc:");

            // Valid execution regions: 8 MB RAM [0, 0x800000) and the ROM
            // mirror [0x40000000, 0x4FFFFFFF]. Anything else (I/O space, the
            // 0xAAAAAAAA RAM-test poison pattern, etc.) is a crash target — the
            // real boot death, as opposed to the legitimate jump into the
            // RAM-resident slot-0 sExec routine at 0x40A4.
            const uint RamTop = 0x00800000u;
            const int traceBudget = 2_000_000;
            const int RingSize = 48;
            uint[] ring = new uint[RingSize];
            int ringIdx = 0;
            int inRomCount = 0;
            int inRamCount = 0;
            long firstReturnToRomStep = -1L;
            uint firstReturnToRomPc = 0u;
            uint priorPc = entryPc;
            uint wildPc = 0u;
            long wildStep = -1L;

            for (int t = 0; t < traceBudget; t++)
            {
                uint pc = machine.Cpu68030.State.PC;

                bool inRom = pc >= RomMirrorStart && pc <= RomMirrorEnd;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam)
                {
                    wildPc = pc;
                    wildStep = t;
                    break;
                }

                ring[ringIdx] = pc;
                ringIdx = (ringIdx + 1) % RingSize;
                if (inRom)
                {
                    inRomCount++;
                    if (firstReturnToRomStep < 0L) { firstReturnToRomStep = t; firstReturnToRomPc = pc; }
                }
                else
                {
                    inRamCount++;
                }

                priorPc = pc;
                if (machine.Run(1) == 0) break;
            }

            TestContext.Out.WriteLine($"  Up to the wild jump: {inRomCount:N0} steps in ROM, {inRamCount:N0} in RAM.");
            if (firstReturnToRomStep >= 0L)
                TestContext.Out.WriteLine($"  sExec at 0x40A4 returned to ROM at trace step {firstReturnToRomStep:N0} (PC=0x{firstReturnToRomPc:X8}) — 0x40A4 was NOT the stall.");

            if (wildStep >= 0L)
            {
                TestContext.Out.WriteLine($"  WILD pc reached at trace step {wildStep:N0}: PC=0x{wildPc:X8}");
                TestContext.Out.WriteLine($"  Culprit jump from prior PC=0x{priorPc:X8} ({((priorPc >= RomMirrorStart && priorPc <= RomMirrorEnd) ? $"ROM+0x{priorPc & 0x7FFFFu:X5}" : "RAM")}).");
                TestContext.Out.WriteLine($"  Registers at the wild jump:");
                TestContext.Out.WriteLine($"    D0=0x{machine.Cpu68030.State.D0:X8} D1=0x{machine.Cpu68030.State.D1:X8} D2=0x{machine.Cpu68030.State.D2:X8} D3=0x{machine.Cpu68030.State.D3:X8} D4=0x{machine.Cpu68030.State.D4:X8} D5=0x{machine.Cpu68030.State.D5:X8} D6=0x{machine.Cpu68030.State.D6:X8} D7=0x{machine.Cpu68030.State.D7:X8}");
                TestContext.Out.WriteLine($"    A0=0x{machine.Cpu68030.State.A0:X8} A1=0x{machine.Cpu68030.State.A1:X8} A2=0x{machine.Cpu68030.State.A2:X8} A3=0x{machine.Cpu68030.State.A3:X8} A4=0x{machine.Cpu68030.State.A4:X8} A5=0x{machine.Cpu68030.State.A5:X8} A6=0x{machine.Cpu68030.State.A6:X8}");
                TestContext.Out.WriteLine($"    USP=0x{machine.Cpu68030.State.USP:X8} SSP=0x{machine.Cpu68030.State.SSP:X8}");
                TestContext.Out.WriteLine($"  Last {RingSize} valid PCs before the wild jump (oldest first):");
                for (int i = 0; i < RingSize; i++)
                {
                    int idx = (ringIdx + i) % RingSize;
                    uint p = ring[idx];
                    string note = (p >= RomMirrorStart && p <= RomMirrorEnd) ? $"ROM+0x{p & 0x7FFFFu:X5}" : "RAM";
                    TestContext.Out.WriteLine($"    [{i,3}] 0x{p:X8}  {note}");
                }
            }
            else
            {
                TestContext.Out.WriteLine($"  No wild pc within {traceBudget:N0} steps — boot still executing coherently. Final PC=0x{machine.Cpu68030.State.PC:X8}.");
            }
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_DisassembleRamStallRoutine_At_4200()
        {
            // The boot spins in a RAM-resident routine near 0x4250 then jumps
            // to 0xAAAAAAAA (RAM-test poison). This test runs to that wild jump,
            // then disassembles the RAM-resident code (live off the bus, since
            // it was copied into RAM at runtime and is NOT in the ROM image) so
            // we can see the spin loop and the instruction that dereferences the
            // uninitialised 0xAAAAAAAA pointer.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;
            const uint RamTop = 0x00800000u;
            const long maxSteps = 200_000_000L;

            long step = 0;
            bool wild = false;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= RomMirrorStart && pc <= RomMirrorEnd;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam) { wild = true; break; }
                if (machine.Run(1) == 0) break;
                step++;
            }

            if (!wild)
            {
                Assert.Inconclusive("Did not reach the wild jump within the step budget.");
                return;
            }

            TestContext.Out.WriteLine($"Reached wild PC=0x{machine.Cpu68030.State.PC:X8} at step {step:N0}. RAM code is intact; disassembling:");

            MC68KDisassembler disasm = new MC68KDisassembler(machine.Bus, CpuLevel.M68030);

            // Single linear sweep from the confirmed sExec entry boundary
            // (0x40A4 = the JSR (A2) target) so every instruction aligns,
            // including the delay loop and the escape to the poison pointer.
            uint[][] ranges = new uint[][]
            {
                new uint[] { 0x000040A4u, 0x000042A0u },
            };
            for (int r = 0; r < ranges.Length; r++)
            {
                uint start = ranges[r][0];
                uint end = ranges[r][1];
                TestContext.Out.WriteLine($"--- RAM 0x{start:X8}..0x{end:X8} ---");
                System.Collections.Generic.Dictionary<uint, string> lines = disasm.Disassemble(start, end);
                System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(lines.Keys);
                keys.Sort();
                for (int i = 0; i < keys.Count; i++)
                    TestContext.Out.WriteLine($"  0x{keys[i]:X8}: {lines[keys[i]]}");
            }

            TestContext.Out.WriteLine($"--- raw bytes 0x4240..0x4262 ---");
            TestContext.Out.WriteLine($"  {HexDump(machine, 0x00004240u, 0x24)}");

            Assert.That(wild, Is.True);
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TraceWriterOf_424E()
        {
            // Decisive disambiguator: which PC writes the 0xAA walking-bit
            // pattern over the loop body at 0x424E (the DBF branch target)?
            // If the writer PC is the routine itself (RAM ~0x4254), the routine
            // is testing/filling a range that overlaps its own code. If it is a
            // different routine, something else is clobbering it. Either way it
            // pins the producer, not the SlotVInstall consumer.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Watch = 0x0000424Eu;
            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;
            const uint RamTop = 0x00800000u;
            const long maxSteps = 200_000_000L;

            long step = 0;
            bool primed = false;
            byte prev = 0;
            int changes = 0;

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= RomMirrorStart && pc <= RomMirrorEnd;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam)
                {
                    TestContext.Out.WriteLine($"=== WILD PC=0x{pc:X8} at step {step:N0} (after {changes} writes to 0x424E). ===");
                    break;
                }

                if (machine.Run(1) == 0) break;
                step++;

                byte cur = machine.Bus.ReadMemory(Watch);
                if (!primed) { prev = cur; primed = true; }
                else if (cur != prev)
                {
                    string region = (pc >= RomMirrorStart && pc <= RomMirrorEnd) ? $"ROM+0x{pc & 0x7FFFFu:X5}" : "RAM";
                    TestContext.Out.WriteLine($"  mem[0x424E] 0x{prev:X2}->0x{cur:X2} written by the instruction at PC=0x{pc:X8} ({region}), step {step:N0}");
                    TestContext.Out.WriteLine($"      regs: D3=0x{machine.Cpu68030.State.D3:X8} D5=0x{machine.Cpu68030.State.D5:X8} A0=0x{machine.Cpu68030.State.A0:X8} A1=0x{machine.Cpu68030.State.A1:X8} A5=0x{machine.Cpu68030.State.A5:X8}");
                    prev = cur;
                    changes++;
                    if (changes >= 24) { TestContext.Out.WriteLine("  (24 writes logged — stopping trace.)"); break; }
                }
            }

            Assert.That(changes, Is.GreaterThan(0), "0x424E was never overwritten — revisit the corruption hypothesis.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_DiagnoseNuBusMmuTranslation()
        {
            // The NuBus bus-error fix (flat-path SetUnmappedAccessHandler) sees
            // POST-MMU physical addresses. If the 68030 PMMU is on and maps the
            // slot-0xB virtual range (0xFBxxxxxx) into low RAM instead of
            // transparently translating it to the bus, the fill writes never
            // reach NuBus space and never bus-error. This test hooks the bus
            // MemoryAccessed event to capture the virtual(A0)->physical mapping
            // of the 0xAA/0x55 fill writes, and dumps the MMU/TT state at the
            // fill, to confirm or refute the mistranslation hypothesis.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;
            const uint RamTop = 0x00800000u;
            const uint NuBusLo = 0x60000000u;
            const uint NuBusHi = 0xFEFFFFFFu;
            const long maxSteps = 200_000_000L;

            System.Collections.Generic.List<string> fillWrites = new System.Collections.Generic.List<string>();
            machine.Bus.MemoryAccessed += (physAddr, space, value, isWrite, dev, at) =>
            {
                if (!isWrite || fillWrites.Count >= 24) return;
                if (value != 0xAA && value != 0x55) return;
                uint a0 = machine.Cpu68030.State.A0;
                // Only the slot fill: virtual A0 points into NuBus space.
                if (a0 >= NuBusLo && a0 <= NuBusHi)
                    fillWrites.Add($"value=0x{value:X2} -> PHYS 0x{physAddr:X8} (dev={dev})  virtual A0=0x{a0:X8}  PC=0x{machine.Cpu68030.State.PC:X8}");
            };

            long step = 0;
            bool dumped = false;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint a0 = machine.Cpu68030.State.A0;

                if (!dumped && pc >= 0x00004000u && pc < 0x00004300u && a0 >= NuBusLo && a0 <= NuBusHi)
                {
                    dumped = true;
                    TestContext.Out.WriteLine($"At routine PC=0x{pc:X8}, A0=0x{a0:X8} (NuBus slot 0xB). 68030 MMU state:");
                    TestContext.Out.WriteLine($"  MmuEnabled={machine.Cpu68030.State.MmuEnabled}  TC=0x{machine.Cpu68030.State.TC:X8}");
                    TestContext.Out.WriteLine($"  ITT0=0x{machine.Cpu68030.State.ITT0:X8} ITT1=0x{machine.Cpu68030.State.ITT1:X8} DTT0=0x{machine.Cpu68030.State.DTT0:X8} DTT1=0x{machine.Cpu68030.State.DTT1:X8}");
                    TestContext.Out.WriteLine($"  CRP=0x{machine.Cpu68030.State.CRP:X8} SRP=0x{machine.Cpu68030.State.SRP:X8}");
                }

                bool inRange = pc < RamTop || (pc >= RomMirrorStart && pc <= RomMirrorEnd);
                if (!inRange)
                {
                    TestContext.Out.WriteLine($"Wild PC=0x{pc:X8} at step {step:N0}.");
                    break;
                }
                if (machine.Run(1) == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"NuBus fill writes (virtual A0 -> physical) captured: {fillWrites.Count}");
            for (int i = 0; i < fillWrites.Count; i++)
                TestContext.Out.WriteLine($"  {fillWrites[i]}");

            Assert.Pass("Diagnostic complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_DumpPageTableWalk_For_NuBusSlotB()
        {
            // Decisive: dump the RAW 68030 page-table descriptors the ROM set up
            // for virtual 0xFBB08000 (NuBus slot 0xB), read via the PHYSICAL bus
            // (page tables live at physical addresses), so we can decode them by
            // hand and tell whether our walker is buggy or the tables genuinely
            // resolve NuBus to physical frame 0 (which would implicate an earlier
            // corruption of the page tables themselves).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint NuBusLo = 0x60000000u;
            const uint NuBusHi = 0xFEFFFFFFu;
            const long maxSteps = 200_000_000L;

            long step = 0;
            bool atFill = false;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint a0 = machine.Cpu68030.State.A0;
                if (pc >= 0x00004000u && pc < 0x00004300u && a0 >= NuBusLo && a0 <= NuBusHi) { atFill = true; break; }
                if (machine.Run(1) == 0) break;
                step++;
            }

            if (!atFill)
            {
                Assert.Inconclusive("Never reached the NuBus fill with MMU on.");
                return;
            }

            uint tc = machine.Cpu68030.State.TC;
            uint crp = machine.Cpu68030.State.CRP;
            uint crpLimit = machine.Cpu68030.State.CRPLimit;
            TestContext.Out.WriteLine($"At fill: TC=0x{tc:X8} CRP=0x{crp:X8} CRPLimit=0x{crpLimit:X8} MmuEnabled={machine.Cpu68030.State.MmuEnabled}");
            TestContext.Out.WriteLine($"  SRP=0x{machine.Cpu68030.State.SRP:X8} SRPLimit=0x{machine.Cpu68030.State.SRPLimit:X8}  ITT0=0x{machine.Cpu68030.State.ITT0:X8} ITT1=0x{machine.Cpu68030.State.ITT1:X8}  (SRPLimit holding an enabled-TT-like value => PMOVE TT0 was mis-decoded)");
            TestContext.Out.WriteLine($"  TC fields: IS={(tc >> 16) & 0xF} TIA={(tc >> 12) & 0xF} TIB={(tc >> 8) & 0xF} TIC={(tc >> 4) & 0xF} TID={tc & 0xF} PS={(tc >> 20) & 0xF}");

            // Hand-walk for virtual 0xFBB08000. TC=0x80F05750 => TIA=5,TIB=7,TIC=5,TID=0,PS=15.
            const uint V = 0xFBB08000u;
            int rootDT = (int)(crpLimit & 3);
            int descSize = (rootDT == 3) ? 8 : 4;
            TestContext.Out.WriteLine($"  rootDT={rootDT} -> descSize={descSize}");

            uint tableBase = crp & 0xFFFFFFFCu;
            int idxA = (int)((V >> 27) & 0x1F);
            uint dAaddr = tableBase + (uint)(idxA * descSize);
            uint dA0 = ReadLongBE(machine, dAaddr);
            uint dA1 = descSize == 8 ? ReadLongBE(machine, dAaddr + 4) : 0u;
            TestContext.Out.WriteLine($"  [A] idx={idxA} descAddr=0x{dAaddr:X8} desc=0x{dA0:X8}{(descSize == 8 ? $",0x{dA1:X8}" : "")} dt={dA0 & 3}");

            uint tableB = (descSize == 8 ? dA1 : dA0) & 0xFFFFFFF0u;
            int descSizeB = ((dA0 & 3) == 3) ? 8 : 4;
            int idxB = (int)((V >> 20) & 0x7F);
            uint dBaddr = tableB + (uint)(idxB * descSizeB);
            uint dB0 = ReadLongBE(machine, dBaddr);
            uint dB1 = descSizeB == 8 ? ReadLongBE(machine, dBaddr + 4) : 0u;
            TestContext.Out.WriteLine($"  [B] idx={idxB} tableB=0x{tableB:X8} descAddr=0x{dBaddr:X8} desc=0x{dB0:X8}{(descSizeB == 8 ? $",0x{dB1:X8}" : "")} dt={dB0 & 3}");

            uint tableC = (descSizeB == 8 ? dB1 : dB0) & 0xFFFFFFF0u;
            int descSizeC = ((dB0 & 3) == 3) ? 8 : 4;
            int idxC = (int)((V >> 15) & 0x1F);
            uint dCaddr = tableC + (uint)(idxC * descSizeC);
            uint dC0 = ReadLongBE(machine, dCaddr);
            uint dC1 = descSizeC == 8 ? ReadLongBE(machine, dCaddr + 4) : 0u;
            TestContext.Out.WriteLine($"  [C] idx={idxC} tableC=0x{tableC:X8} descAddr=0x{dCaddr:X8} desc=0x{dC0:X8}{(descSizeC == 8 ? $",0x{dC1:X8}" : "")} dt={dC0 & 3}");
            TestContext.Out.WriteLine($"  => final page descriptor base bits (desc & 0xFFFF8000) = 0x{((descSizeC == 8 ? dC1 : dC0) & 0xFFFF8000u):X8}");

            Assert.Pass("Page-table dump complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_ComparePageTableWalk_CodeVsFramebuffer()
        {
            // A2b PMMU decider. MAME ground-truth: the framebuffer maps to phys 0
            // (writes phys 0x4250) AND MAME survives -> MAME's executing code at
            // logical 0x4250 maps to a NON-overlapping physical. Our crash proves
            // OUR code at logical ~0x424E is at phys ~0x424E (the fill via
            // 0xFBB0C250->phys 0x4250 overwrites it). This walks the live 68030
            // page table for BOTH the code address (0x00004250) and the framebuffer
            // (0xFBB08000) and prints each final physical address, so we can see the
            // collision: if BOTH resolve into the phys-0 region, our low-virtual
            // mapping is wrong (should map the code high, like MAME).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint NuBusLo = 0x60000000u;
            const uint NuBusHi = 0xFEFFFFFFu;
            const long maxSteps = 200_000_000L;

            long step = 0;
            bool atFill = false;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint a0 = machine.Cpu68030.State.A0;
                if (pc >= 0x00004000u && pc < 0x00004300u && a0 >= NuBusLo && a0 <= NuBusHi) { atFill = true; break; }
                if (machine.Run(1) == 0) break;
                step++;
            }

            if (!atFill)
            {
                Assert.Inconclusive("Never reached the NuBus fill with MMU on.");
                return;
            }

            uint tc = machine.Cpu68030.State.TC;
            uint crp = machine.Cpu68030.State.CRP;
            uint crpLimit = machine.Cpu68030.State.CRPLimit;
            int rootDT = (int)(crpLimit & 3);
            int descSize = (rootDT == 3) ? 8 : 4;
            TestContext.Out.WriteLine($"At fill (step {step:N0}): TC=0x{tc:X8} CRP=0x{crp:X8} CRPLimit=0x{crpLimit:X8} rootDT={rootDT} descSize={descSize}");
            TestContext.Out.WriteLine($"  PC=0x{machine.Cpu68030.State.PC:X8} A0=0x{machine.Cpu68030.State.A0:X8}");

            // Use the ACTUAL 68030 PMMU walker (Mc68030Pmmu is lifted verbatim from
            // the legacy MmuTranslator the MacIIci runtime uses) so early-termination
            // page descriptors are decoded correctly.
            RetroCore.CPU.MC68K.Mc68030Pmmu pmmu =
                new RetroCore.CPU.MC68K.Mc68030Pmmu(machine.Cpu68030);

            uint[] addrs = new uint[] { 0x00000000u, 0x00004250u, 0x0000424Eu, 0xFBB08000u, 0xFBB0C250u };
            string[] labels = new string[] { "low vec/RAM", "CODE (fill loop body)", "CODE 0x424E (clobbered instr)", "framebuffer base (slot 0xB)", "framebuffer+0x4250 (fill target that hits code)" };
            for (int i = 0; i < addrs.Length; i++)
            {
                uint v = addrs[i];
                bool ok = pmmu.Translate(v, RetroCore.Abstractions.Cpu.AccessKind.Read, 5,
                    out uint phys, out int sp, out RetroCore.Abstractions.Cpu.TranslationFault flt);
                TestContext.Out.WriteLine($"  V=0x{v:X8} ({labels[i]}): ok={ok} fault={flt} -> PHYS=0x{phys:X8}");
            }
            TestContext.Out.WriteLine("  COLLISION if CODE phys and framebuffer-fill phys are equal (both land in the same physical cell).");

            // Dump the raw A[0] and B[0] descriptors (the low-virtual 0-1MB mapping)
            // so we can see the exact page-frame the ROM wrote (identity -> frame 0)
            // and the physical address of the B[0] descriptor (to trace its writer).
            uint tBaseA = crp & 0xFFFFFFFCu;
            uint a0lo = ReadLongBE(machine, tBaseA);
            uint a0hi = ReadLongBE(machine, tBaseA + 4);
            uint tableBphys = a0hi & 0xFFFFFFF0u;
            uint b0lo = ReadLongBE(machine, tableBphys);
            uint b0hi = ReadLongBE(machine, tableBphys + 4);
            TestContext.Out.WriteLine($"  A[0] @0x{tBaseA:X8} = 0x{a0lo:X8},0x{a0hi:X8} dt={a0lo & 3} -> tableB phys=0x{tableBphys:X8}");
            TestContext.Out.WriteLine($"  B[0] @0x{tableBphys:X8} = 0x{b0lo:X8},0x{b0hi:X8} dt={b0lo & 3} (this maps virtual 0-1MB; frame addr in the high long)");

            Assert.Pass("Code-vs-framebuffer page-table comparison complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TraceLowVirtualDescriptorWriter()
        {
            // A2b producer of the collision. RealRom_ComparePageTableWalk shows
            // the low-virtual (0-1MB) page-table descriptor B[0] at phys 0x007FFC80
            // = 0x7FFFFC19,0x00050000 (dt=1, 1MB early-termination page, frame
            // 0x50000 -> masked to phys 0 -> identity -> collides with the phys-0
            // framebuffer). The frame value 0x50000 == the framebuffer size, so the
            // ROM likely intends the system at phys 0x50000+ but builds too coarse a
            // page. This rings every write to that 8-byte descriptor with the
            // producing PC so we can find the build code and the machine-state input
            // that makes it coarse/identity here vs high on MAME.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Lo = 0x007FFC80u;
            const uint Hi = 0x007FFC87u;
            const uint RamTop = 0x00800000u;
            const long maxSteps = 200_000_000L;

            long step = 0;
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, at) =>
            {
                if (!isWrite || addr < Lo || addr > Hi) return;
                uint pc = machine.Cpu68030.State.PC;
                ring.Add($"step {step,12:N0}  PC=0x{pc:X8}  [0x{addr:X8}] = 0x{value:X2}");
                if (ring.Count > 60) ring.RemoveAt(0);
            };

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= 0x40000000u && pc <= 0x4FFFFFFFu;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam) break;
                if (machine.Run(1) == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"Last {ring.Count} writes to low-virtual descriptor B[0] (0x{Lo:X8}..0x{Hi:X8}):");
            for (int i = 0; i < ring.Count; i++)
                TestContext.Out.WriteLine($"  {ring[i]}");

            Assert.Pass("Low-virtual descriptor writer trace complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_CaptureSystemDescriptorBuild()
        {
            // A2b producer. The system descriptor B[0] (phys 0x007FFC80) is written
            // by the builder at ROM+0x4AF8/0x4AFA (8-byte path: move.l D1,(A1)+ ;
            // move.l D0,(A1)+). D0 = the source frame-list entry (the frame =
            // 0x50000), D1 = the computed status long. This stops at the system
            // descriptor write (A1 in the system table range 0x7FFC80..0x7FFD00) and
            // dumps D0/D1/D2 + the source frame-list pointer (A4-0x10) and the entry
            // it just consumed, so we can see where the 0x50000 frame + 1MB-page
            // shape come from (the region base / page-granularity input).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Mask = 0x4007FFFFu;
            const uint WriteHiPc = 0x40004AFAu; // move.l D0,(A1)+  (writes the frame hi long)
            const long maxSteps = 200_000_000L;
            long step = 0;
            bool captured = false;

            while (step < maxSteps)
            {
                uint pcLow = machine.Cpu68030.State.PC & Mask;
                uint a1 = machine.Cpu68030.State.A1;
                if (pcLow == WriteHiPc && a1 >= 0x007FFC80u && a1 <= 0x007FFD00u)
                {
                    captured = true;
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"=== system descriptor write (ROM+0x4AFA) at step {step:N0} ===");
                    TestContext.Out.WriteLine($"  D0(frame)=0x{s.D0:X8} D1(statuslong)=0x{s.D1:X8} D2(mode)=0x{s.D2:X8} D3=0x{s.D3:X8}");
                    TestContext.Out.WriteLine($"  A0=0x{s.A0:X8} A1(tableptr)=0x{s.A1:X8} A4=0x{s.A4:X8} A5=0x{s.A5:X8}");
                    uint srcPtr = ReadLongBE(machine, s.A4 - 0x10u);
                    TestContext.Out.WriteLine($"  source frame-list ptr *(A4-0x10)=0x{srcPtr:X8}  prev entry @ (ptr-4)=0x{ReadLongBE(machine, srcPtr - 4u):X8}");
                    TestContext.Out.WriteLine($"  frame-list around (ptr-0x20..+0x10): {HexDump(machine, srcPtr - 0x20u, 0x30)}");
                    TestContext.Out.WriteLine($"  A4 alloc frame: (-0x54,A4)=0x{ReadLongBE(machine, s.A4 - 0x54u):X8} (-0x58,A4)=0x{ReadLongBE(machine, s.A4 - 0x58u):X8} (-0x50,A4)=0x{ReadLongBE(machine, s.A4 - 0x50u):X8} (-0x4,A4)=0x{ReadLongBE(machine, s.A4 - 0x4u):X8}");
                    TestContext.Out.WriteLine($"  A5 video cfg: (-0x68,A5)=0x{ReadLongBE(machine, s.A5 - 0x68u):X8} (-0x64,A5)=0x{ReadLongBE(machine, s.A5 - 0x64u):X8} (-0x60,A5)=0x{ReadLongBE(machine, s.A5 - 0x60u):X8} (-0x54,A5)=0x{ReadLongBE(machine, s.A5 - 0x54u):X8} (-0x58,A5)=0x{ReadLongBE(machine, s.A5 - 0x58u):X8}");
                    break;
                }
                if (machine.Run(1) == 0) break;
                step++;
            }

            Assert.That(captured, Is.True, "Never reached the system descriptor write (ROM+0x4AFA, A1 in 0x7FFC80..0x7FFD00).");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_CountIoAliasReads()
        {
            // Decide whether the I/O-alias mirror matters: MAME maps I/O chips at
            // 0x50000000 with mirror 0x00F00000 (all 16 aliases 0x500..0x50F); we
            // map only 0x50F. This counts CPU READS in the non-0x50F I/O aliases
            // (0x50000000..0x50EFFFFF) vs the used 0x50F alias up to MMU init, so we
            // know if the ROM ever touches a non-0x50F alias (where we return 0xFF).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RamTop = 0x00800000u;
            const long maxSteps = 200_000_000L;
            long nonF = 0, usedF = 0;
            System.Collections.Generic.List<string> sample = new System.Collections.Generic.List<string>();
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, at) =>
            {
                if (isWrite) return;
                if (addr >= 0x50000000u && addr < 0x50F00000u)
                {
                    nonF++;
                    if (sample.Count < 12) sample.Add($"PC=0x{machine.Cpu68030.State.PC:X8} rd [0x{addr:X8}]=0x{value:X2}");
                }
                else if (addr >= 0x50F00000u && addr < 0x51000000u) usedF++;
            };

            long step = 0;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= 0x40000000u && pc <= 0x4FFFFFFFu;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam) break;
                if (machine.Run(1) == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"I/O reads up to step {step:N0}: non-0x50F aliases = {nonF:N0}, 0x50F (used) = {usedF:N0}");
            for (int i = 0; i < sample.Count; i++) TestContext.Out.WriteLine($"  non-0x50F sample: {sample[i]}");
            Assert.Pass("I/O alias read count complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_SurvivesSlotBRamTest()
        {
            // Verifies the 68030-instruction-cache fix: the slot-0xB built-in-video
            // RAM test (which overwrites RAM that also holds the running loop) used to
            // crash to PC=0xAAAAAAAA at ~step 18.16M because we re-fetched the poisoned
            // RAM. With the EI-gated logical I-cache, the cached loop survives (matching
            // MAME). This runs well past the old crash point and asserts PC never lands
            // on the walking-bit pattern; reports how far boot now progresses.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long maxSteps = 60_000_000L;
            long step = 0;
            long crashStep = -1;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == 0xAAAAAAAAu || pc == 0xAAAAAAACu) { crashStep = step; break; }
                if (machine.Run(1) == 0) break;
                step++;
            }
            uint finalPc = machine.Cpu68030.State.PC;
            TestContext.Out.WriteLine($"Ran {step:N0} steps. final PC=0x{finalPc:X8}. crashStep={crashStep}");
            Assert.That(crashStep, Is.EqualTo(-1L),
                $"Boot still crashed to the walking-bit pattern at step {crashStep} (I-cache fix did not hold).");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_WhereStuckAfterIcacheFix()
        {
            // Characterise the new landing point after the I-cache fix: run well past
            // the old crash, then ring-buffer the recent distinct PCs (collapsing
            // repeats) + dump register state, to see whether boot is looping in a new
            // stall and where.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long warmSteps = 40_000_000L;
            long step = 0;
            while (step < warmSteps) { if (machine.Run(1) == 0) break; step++; }

            // Now ring-buffer distinct PCs over a window.
            System.Collections.Generic.List<uint> ring = new System.Collections.Generic.List<uint>();
            uint prev = 0xFFFFFFFFu;
            for (int i = 0; i < 2_000_000; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != prev) { ring.Add(pc); prev = pc; if (ring.Count > 200) ring.RemoveAt(0); }
                if (machine.Run(1) == 0) break;
                step++;
            }
            ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
            TestContext.Out.WriteLine($"After {step:N0} steps: PC=0x{s.PC:X8} SR? D0=0x{s.D0:X8} D1=0x{s.D1:X8} D2=0x{s.D2:X8} D3=0x{s.D3:X8}");
            TestContext.Out.WriteLine($"  A0=0x{s.A0:X8} A1=0x{s.A1:X8} A2=0x{s.A2:X8} A3=0x{s.A3:X8} A4=0x{s.A4:X8} A5=0x{s.A5:X8} A6=0x{s.A6:X8} SSP=0x{s.SSP:X8}");
            System.Collections.Generic.HashSet<uint> distinct = new System.Collections.Generic.HashSet<uint>(ring);
            TestContext.Out.WriteLine($"  distinct PCs in last window = {distinct.Count}");
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ring.Count; i++) sb.Append($"0x{ring[i]:X8} ");
            TestContext.Out.WriteLine($"  recent PC trail: {sb}");
            Assert.Pass("characterised.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_TransitionIntoLowMemoryLoop()
        {
            // Find what jumps into the low-memory vector region (PC<0x100) after the
            // slot-0xB RAM test. Ring-buffers PCs; on the first drop below 0x100 after
            // step 18M, dumps the lead-up trail + PPC + registers so we can see whether
            // it's an exception (corrupted vector) or a branch, and what value it used.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long maxSteps = 60_000_000L;
            long step = 0;
            System.Collections.Generic.List<uint> ring = new System.Collections.Generic.List<uint>();
            uint prev = 0xFFFFFFFFu;
            bool captured = false;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != prev) { ring.Add(pc); prev = pc; if (ring.Count > 50) ring.RemoveAt(0); }
                if (step > 18_000_000L && pc < 0x100u && !captured)
                {
                    captured = true;
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"First PC<0x100 at step {step:N0}: PC=0x{s.PC:X8} PPC=0x{s.PPC:X8}");
                    TestContext.Out.WriteLine($"  D0=0x{s.D0:X8} D1=0x{s.D1:X8} D2=0x{s.D2:X8} D3=0x{s.D3:X8} A0=0x{s.A0:X8} A1=0x{s.A1:X8} A7/SSP=0x{s.SSP:X8}");
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    for (int i = 0; i < ring.Count; i++) sb.Append($"0x{ring[i]:X8} ");
                    TestContext.Out.WriteLine($"  lead-up PC trail: {sb}");
                    // dump bytes at low memory + at PPC region
                    TestContext.Out.WriteLine($"  bytes @0x00000000: {HexDump(machine, 0x00000000u, 0x40)}");
                    TestContext.Out.WriteLine($"  bytes @0x00004100 (the stuck routine, in fill region <0x4B000): {HexDump(machine, 0x00004100u, 0x20)}");
                    TestContext.Out.WriteLine($"  bytes @0x00004200 (slot-0xB fill loop): {HexDump(machine, 0x00004200u, 0x20)}");
                    break;
                }
                if (machine.Run(1) == 0) break;
                step++;
            }
            // REGRESSION GUARD (banked-RAM fix, 2026-06-07): the boot must NOT drop
            // into the low-memory vector loop any more. Before the fix the slot-0xB
            // video-RAM clear (framebuffer @ phys 0) destroyed the system that our
            // flat RAM had placed at phys 0; with Bank A @ 0x0 + Bank B @ 0x04000000
            // the system maps into Bank B and survives. captured==true here means the
            // collision is back.
            Assert.That(captured, Is.False, "REGRESSED: boot dropped into the low-memory vector loop (PC<0x100) — the banked-RAM layout (Bank B @ 0x04000000) is broken, the system is colliding with the phys-0 framebuffer again.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_CaptureVramClearParams()
        {
            // Decode the failure: at the built-in-video clear routine (RAM ~0x4200,
            // ROM BuiltinVideo_sExec_ClearVramInitSlot), capture the fill base A0,
            // the selected count (D2 inner / D3 outer), the slot-type D4, and the
            // supervisor stack SSP + the return address it will RTS through. If the
            // fill (A0..A0+count*4 -> phys 0..) overlaps the stack/return-address, the
            // RTS reads garbage.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Capture every transition where PC FIRST enters the low-RAM sExec copy
            // ([0x1000,0x10000)) coming from ROM (PPC in the ROM range). That is the
            // JSR into the copied sExec — record SSP (the return-address location) and
            // PPC (the caller). If SSP sits inside the framebuffer-clear region (phys
            // 0..~0xE000) the RTS will return through cleared 0x55555555 garbage.
            const long maxSteps = 60_000_000L;
            long step = 0;
            int hits = 0;
            uint prevPc = 0xFFFFFFFFu;
            while (step < maxSteps)
            {
                ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                uint pc = s.PC;
                bool prevWasHigh = prevPc >= 0x10000u;
                if (step > 16_000_000L && pc >= 0x1000u && pc < 0x10000u && prevWasHigh)
                {
                    uint ssp = s.SSP;
                    uint ret = ReadLongBE(machine, ssp);
                    if (hits == 0)
                    {
                        // Heap-zone low-mem globals — classic Mac OS Memory Manager.
                        TestContext.Out.WriteLine($"HEAP GLOBALS: MemTop(0x108)=0x{ReadLongBE(machine, 0x0108u):X8} BufPtr(0x10C)=0x{ReadLongBE(machine, 0x010Cu):X8} HeapEnd(0x114)=0x{ReadLongBE(machine, 0x0114u):X8} TheZone(0x118)=0x{ReadLongBE(machine, 0x0118u):X8}");
                        TestContext.Out.WriteLine($"             SysZone(0x2A6)=0x{ReadLongBE(machine, 0x02A6u):X8} ApplZone(0x2AA)=0x{ReadLongBE(machine, 0x02AAu):X8} ApplLimit(0x130)=0x{ReadLongBE(machine, 0x0130u):X8} MemErr(0x220)=0x{(ushort)ReadWordBE(machine, 0x0220u):X4}");
                        uint masterPtr = ReadLongBE(machine, s.A0); // handle -> master pointer
                        TestContext.Out.WriteLine($"             handle A0=0x{s.A0:X8} -> masterPtr=0x{masterPtr:X8} (block being executed)");
                        // sExec fill base chain: A1 = **(0x0DDC). Compare to BufPtr (top of RAM).
                        uint g0DDC = ReadLongBE(machine, 0x0DDCu);
                        uint g0DD8 = ReadLongBE(machine, 0x0DD8u);
                        uint deref1 = g0DDC >= 0x10u && g0DDC < 0x800000u ? ReadLongBE(machine, g0DDC) : 0xDEADu;
                        uint deref2 = deref1 >= 0x10u && deref1 < 0x800000u ? ReadLongBE(machine, deref1) : 0xDEADu;
                        TestContext.Out.WriteLine($"             *(0x0DDC)=0x{g0DDC:X8} -> *=0x{deref1:X8} -> *=0x{deref2:X8}   *(0x0DD8)=0x{g0DD8:X8}");
                        byte cfg0DD2 = machine.Bus.ReadMemory(0x0DD2u);
                        byte cfg0DD3 = machine.Bus.ReadMemory(0x0DD3u);
                        TestContext.Out.WriteLine($"             (0x0DD2)=0x{cfg0DD2:X2} bit5(set=>destructive-clear path taken)={(cfg0DD2 & 0x20) != 0}   (0x0DD3)=0x{cfg0DD3:X2}");
                        // ScrnBase low-mem globals: where does the OS THINK the framebuffer is?
                        // If high (near RAM top 0x800000) it contradicts the MMU fill -> phys 0.
                        uint scrnBase32 = ReadLongBE(machine, 0x0824u); // 32-bit ScrnBase (CrsrBase region)
                        uint scrnBase24 = ReadLongBE(machine, 0x02F4u); // 24-bit ScrnBase (legacy)
                        uint mainScrn = ReadLongBE(machine, 0x0824u);
                        TestContext.Out.WriteLine($"             ScrnBase(0x0824)=0x{scrnBase32:X8}  ScrnBase24(0x02F4)=0x{scrnBase24:X8}  (high≈top-of-RAM would contradict fill→phys0)");
                        TestContext.Out.WriteLine($"             (fill base should be video framebuffer near top-of-RAM, cf BufPtr=0x{ReadLongBE(machine, 0x010Cu):X8})");
                    }
                    TestContext.Out.WriteLine($"enter low-RAM code #{hits} @step {step:N0}: PC=0x{pc:X8} from PPC=0x{s.PPC:X8}");
                    TestContext.Out.WriteLine($"    SSP=0x{ssp:X8}  ret@[SSP]=0x{ret:X8}  A0=0x{s.A0:X8} A1=0x{s.A1:X8} A2=0x{s.A2:X8} D2=0x{s.D2:X8} D3=0x{s.D3:X8}");
                    TestContext.Out.WriteLine($"    code @PC: {HexDump(machine, pc, 0x10)}");
                    hits++;
                    if (hits >= 12) break;
                }
                prevPc = pc;
                if (machine.Run(1) == 0) break;
                step++;
            }
            Assert.That(hits, Is.GreaterThan(0), "Never entered low-RAM code.");
            Assert.Pass("captured.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_HowEntersSerialDiagMonitor()
        {
            // After the banked-RAM fix the boot reaches the ROM serial diagnostic
            // monitor (the "*APPLE*"/"*ERROR*" star protocol, SCC ch.B @0x50F04000).
            // It is entered via the D0-keyed dispatcher at ROM 0x40043A60 (mirror
            // 0x40843A60); D0=3 selects the serial monitor. This captures the FIRST
            // entry to that dispatcher: D0 (selector), PPC (caller), and the lead-up
            // PC trail — to tell whether we DROPPED IN via an exception/fault vector
            // (POST/boot fault) or were CALLED deliberately.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const long maxSteps = 60_000_000L;
            long step = 0;
            System.Collections.Generic.List<uint> ring = new System.Collections.Generic.List<uint>();
            uint prev = 0xFFFFFFFFu;
            bool captured = false;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != prev) { ring.Add(pc); prev = pc; if (ring.Count > 40) ring.RemoveAt(0); }
                if ((pc == 0x4004294Cu || pc == 0x4084294Cu) && !captured)
                {
                    // At the diagnostic-vs-normal decision: btst D2,D3.
                    // D2 = bit index = (subroutineResult>>8)+3; D3 = mask table value.
                    captured = true;
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    int bit = (int)(s.D2 & 31);
                    bool set = ((s.D3 >> bit) & 1) != 0;
                    TestContext.Out.WriteLine($"DECISION btst D2,D3 @0x{pc:X8} step {step:N0}: D2(bitIndex)=0x{s.D2:X8} (bit {bit}) D3(mask)=0x{s.D3:X8} -> bit {(set ? "SET => DIAGNOSTIC" : "CLEAR => NORMAL BOOT")}");
                    TestContext.Out.WriteLine($"  rawStatus>>8 = D2-3 = 0x{(s.D2 - 3) & 0xFF:X2}; D0=0x{s.D0:X8} D1=0x{s.D1:X8} A0=0x{s.A0:X8}");
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    for (int i = 0; i < ring.Count; i++) sb.Append($"0x{ring[i]:X8} ");
                    TestContext.Out.WriteLine($"  lead-up PC trail: {sb}");
                    break;
                }
                if (machine.Run(1) == 0) break;
                step++;
            }
            Assert.That(captured, Is.True, "Never reached the diagnostic-vs-normal decision (0x4004294C).");
            Assert.Pass("captured.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_CaptureSccDiagnosticSerialOutput()
        {
            // Read the ROM's OWN diagnostic report. The boot reaches the SCC serial
            // "star" monitor (*APPLE* / *ERROR* protocol). Capture every byte the ROM
            // transmits on SCC channels A and B during boot; the bytes ARE the ROM's
            // POST/diagnostic output, telling us what it is reporting and where it
            // stops. (This is the emulator-side equivalent of plugging a serial
            // terminal into the printer/modem port.)
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            System.Collections.Generic.List<byte> chA = new System.Collections.Generic.List<byte>();
            System.Collections.Generic.List<byte> chB = new System.Collections.Generic.List<byte>();
            machine.Scc.OnChannelATransmit += b => chA.Add(b);
            machine.Scc.OnChannelBTransmit += b => chB.Add(b);

            const long maxSteps = 50_000_000L;
            long step = 0;
            while (step < maxSteps)
            {
                if (machine.Run(1) == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"After {step:N0} steps: SCC ch.A TX={chA.Count} bytes, ch.B TX={chB.Count} bytes.");
            DumpSerial("Channel A (modem/0x50F00000)", chA);
            DumpSerial("Channel B (printer/0x50F04000 — diag monitor)", chB);
            Assert.Pass("captured serial output.");
        }

        private static void DumpSerial(string label, System.Collections.Generic.List<byte> data)
        {
            TestContext.Out.WriteLine($"--- {label}: {data.Count} bytes ---");
            if (data.Count == 0) { TestContext.Out.WriteLine("  (no output)"); return; }
            System.Text.StringBuilder ascii = new System.Text.StringBuilder();
            for (int i = 0; i < data.Count; i++)
            {
                byte b = data[i];
                ascii.Append(b >= 0x20 && b < 0x7F ? (char)b : (b == 0x0D ? '¶' : (b == 0x0A ? '¤' : '.')));
            }
            TestContext.Out.WriteLine($"  ASCII: {ascii}");
            System.Text.StringBuilder hex = new System.Text.StringBuilder();
            int limit = data.Count < 256 ? data.Count : 256;
            for (int i = 0; i < limit; i++) hex.Append(data[i].ToString("X2")).Append(' ');
            TestContext.Out.WriteLine($"  HEX[0..{limit}]: {hex}");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_QueryMonitorFault()
        {
            // Now that the serial monitor is drivable (channel A, *A=ASCII mode),
            // ask the ROM what's wrong: *V (version — confirms it talks) and *R
            // (retrieve D6/D7 = last test status + error code, per MacTest
            // PROTOCOL.md §5.1/5.2). Response format: text rows / "XXXXXXXXYYYY*R".
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            System.Collections.Generic.List<byte> rx = new System.Collections.Generic.List<byte>();
            machine.Scc.OnChannelATransmit += b => rx.Add(b);

            // Reach the steady poll loop (post SCC-reset).
            long step = 0; int pollHits = 0;
            while (step < 45_000_000L)
            {
                if (machine.Cpu68030.State.PC == 0x40843DCEu) { if (++pollHits >= 3) break; }
                if (machine.Run(1) == 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"At poll loop, step {step:N0}, PC=0x{machine.Cpu68030.State.PC:X8}, baseline ch.A TX={rx.Count}");

            void SendCmd(string ascii)
            {
                int before = rx.Count;
                for (int i = 0; i < ascii.Length; i++)
                {
                    machine.Scc.QueueReceiveData(true, (byte)ascii[i]);
                    for (int k = 0; k < 150_000; k++) { if (machine.Run(1) == 0) break; }
                }
                // settle (responses can be multi-byte)
                for (int k = 0; k < 600_000; k++) { if (machine.Run(1) == 0) break; }
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = before; i < rx.Count; i++)
                {
                    byte b = rx[i];
                    sb.Append(b >= 0x20 && b < 0x7F ? (char)b : (b == 0x0D ? "<CR>" : (b == 0x0A ? "<LF>" : $"<{b:X2}>")));
                }
                TestContext.Out.WriteLine($"  CMD \"{ascii}\" -> reply ({rx.Count - before} bytes): {sb}");
            }

            SendCmd("*A"); // ASCII mode
            // *5 = StartBootMsg: the ROM streams "*APPLE*<status-digits>*<machineID>*"
            // continuously; the digits encode the POST/Sad-Mac status. Capture a long
            // window of it.
            int bannerBefore = rx.Count;
            for (int i = 0; i < 2; i++) machine.Scc.QueueReceiveData(true, (byte)"*5"[i]);
            for (int k = 0; k < 8_000_000; k++) { if (machine.Run(1) == 0) break; }
            System.Text.StringBuilder banner = new System.Text.StringBuilder();
            for (int i = bannerBefore; i < rx.Count && banner.Length < 200; i++)
            {
                byte b = rx[i];
                banner.Append(b >= 0x20 && b < 0x7F ? ((char)b).ToString() : (b == 0x0D ? "<CR>" : (b == 0x0A ? "<LF>" : $"<{b:X2}>")));
            }
            TestContext.Out.WriteLine($"  *5 banner ({rx.Count - bannerBefore} bytes): {banner}");
            SendCmd("*R"); // status word D6/D7 (last test result + error code)
            Assert.Pass("queried.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_AnalyzeDisplayContent()
        {
            // "Do we have something on the display?" Boot to the serial monitor,
            // then inspect: ScrnBase low-mem globals, the RBV framebuffer offset,
            // the raw framebuffer bytes in Bank A (phys 0..0x50000), and the RBV
            // ARGB display buffer (non-black pixel count). Tells us whether the ROM
            // drew anything (Happy Mac / diag screen) or the screen is blank/pattern.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            machine.Run(45_000_000);

            uint scrn32 = ReadLongBE(machine, 0x0824u);
            uint scrn24 = ReadLongBE(machine, 0x02F4u);
            TestContext.Out.WriteLine($"ScrnBase(0x0824)=0x{scrn32:X8}  ScrnBase24(0x02F4)=0x{scrn24:X8}  RBV.FramebufferOffset=0x{machine.Rbv.FramebufferOffset:X}");

            // Raw framebuffer bytes (Bank A, phys 0..0x50000 = 320KB).
            const uint fbLen = 0x50000u;
            long nonZero = 0; long pattern = 0;
            byte first = machine.Bus.ReadMemory(0u);
            bool allSame = true;
            for (uint a = 0; a < fbLen; a += 4u)
            {
                uint w = ReadLongBE(machine, a);
                if (w != 0u) nonZero++;
                if (w == 0xAAAAAAAAu || w == 0x55555555u) pattern++;
                if (machine.Bus.ReadMemory(a) != first) allSame = false;
            }
            TestContext.Out.WriteLine($"Framebuffer phys 0..0x50000: {nonZero} non-zero longs, {pattern} are 0xAAAA/0x5555 test-pattern longs, firstByte=0x{first:X2} allSame={allSame}");
            TestContext.Out.WriteLine($"  sample @0x0000: {HexDump(machine, 0x0000u, 0x20)}");
            TestContext.Out.WriteLine($"  sample @0x8000: {HexDump(machine, 0x8000u, 0x20)}");

            // RBV ARGB display buffer — count non-black pixels. The scanout base is
            // fixed at main-RAM offset 0 (MAME-aligned); no ScrnBase chase needed.
            uint[]? disp = machine.Rbv.GetDisplayBuffer();
            if (disp == null) { TestContext.Out.WriteLine("RBV.GetDisplayBuffer() == null"); }
            else
            {
                long nonBlack = 0; long distinct = 0;
                System.Collections.Generic.HashSet<uint> colors = new System.Collections.Generic.HashSet<uint>();
                for (int i = 0; i < disp.Length; i++)
                {
                    if ((disp[i] & 0x00FFFFFFu) != 0u) nonBlack++;
                    if (colors.Count < 32) colors.Add(disp[i]);
                }
                distinct = colors.Count;
                TestContext.Out.WriteLine($"RBV display buffer: {disp.Length} pixels, {nonBlack} non-black, {distinct}{(distinct >= 32 ? "+" : "")} distinct colors. First px=0x{disp[0]:X8}");
            }
            Assert.Pass("display analyzed.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Boot_DriveSerialMonitor_StarI()
        {
            // Drive the ROM Test Manager serial monitor: once boot is idling in the
            // `*`-command poll loop, inject "*I" (continue-normal-boot, per MacTest
            // Docs/SCC_DIAGNOSTIC_MONITOR.md) into the SCC receiver, then watch
            // whether the PC LEAVES the monitor region (boot progressed) and capture
            // any TX reply. Tries channel B (the monitor reads SCC @0x50F04000).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            System.Collections.Generic.List<byte> txA = new System.Collections.Generic.List<byte>();
            System.Collections.Generic.List<byte> txB = new System.Collections.Generic.List<byte>();
            machine.Scc.OnChannelATransmit += b => txA.Add(b);
            machine.Scc.OnChannelBTransmit += b => txB.Add(b);

            // Run until idling in the monitor POLL LOOP (0x40843DCE, AFTER the SCC
            // software reset during init — injecting earlier gets flushed by WR9=0xC0).
            // Require we've passed init by waiting for several poll-loop iterations.
            long step = 0;
            bool inMonitor = false;
            int pollHits = 0;
            while (step < 45_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == 0x40843DCEu) { pollHits++; if (pollHits >= 3) { inMonitor = true; break; } }
                if (machine.Run(1) == 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"Reached monitor region={inMonitor} at step {step:N0}, PC=0x{machine.Cpu68030.State.PC:X8}");

            // Per MacTest PROTOCOL.md: the monitor boots in HEX (binary) arg mode;
            // `*A` switches to ASCII mode, THEN `*I` = continue-normal-boot. Feed
            // bytes ONE at a time (Z8530 RX FIFO is ~3 deep) on BOTH channels, with
            // a run-gap so the poll loop consumes each. Capture the per-byte TX echo.
            void Send(byte b, string label)
            {
                int a0 = txA.Count, b0 = txB.Count;
                machine.Scc.QueueReceiveData(true, b);
                machine.Scc.QueueReceiveData(false, b);
                for (int k = 0; k < 200_000; k++) { if (machine.Run(1) == 0) break; }
                TestContext.Out.WriteLine($"  sent {label} (0x{b:X2}): PC=0x{machine.Cpu68030.State.PC:X8}  TX echo ch.A +{txA.Count - a0} ch.B +{txB.Count - b0}");
            }
            Send(0x2A, "'*'"); Send(0x41, "'A' (ASCII mode)");
            Send(0x2A, "'*'"); Send(0x49, "'I' (continue boot)");
            Send(0x0D, "CR");

            // Run more and see if the PC leaves the monitor poll band permanently.
            long after = 0; uint minPc = 0xFFFFFFFFu, maxPc = 0; bool leftMonitor = false; uint leftPc = 0; long outCount = 0;
            while (after < 20_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc < minPc) minPc = pc;
                if (pc > maxPc) maxPc = pc;
                if (pc < 0x40843D00u || pc > 0x40844400u)
                {
                    outCount++;
                    if (!leftMonitor) { leftMonitor = true; leftPc = pc; }
                }
                if (machine.Run(1) == 0) break;
                after++;
            }
            TestContext.Out.WriteLine($"After *A *I CR ({after:N0} more steps): finalPC=0x{machine.Cpu68030.State.PC:X8} leftMonitorBand={leftMonitor} firstOutPC=0x{leftPc:X8} outOfBandSamples={outCount:N0} (PC range 0x{minPc:X8}..0x{maxPc:X8})");
            DumpSerial("ch.A all", txA);
            DumpSerial("ch.B all", txB);
            Assert.Pass("monitor driven.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TracePageTableBuild_For_NuBusSlotB()
        {
            // "What does the ROM actually write to the page table?" The final
            // page descriptor for virtual 0xFBB08000 lives at 0x007FF9A4 (Table C
            // base 0x007FF9A0, index 1) and reads 0x00000019 (frame 0) at the
            // crash. This hooks the bus and keeps the LAST writes to Table C
            // (0x007FF9A0..0x007FF9BF), so we can see whether the ROM's page-table
            // builder writes that descriptor on purpose (and from what PC), or
            // whether it is leftover RAM-test residue the walk reaches because the
            // builder never initialised that entry.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;
            const uint RamTop = 0x00800000u;
            const uint TableCLo = 0x007FF9A0u;
            const uint TableCHi = 0x007FF9BFu;
            const uint FinalDesc = 0x007FF9A4u;
            const long maxSteps = 200_000_000L;

            long step = 0;
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, at) =>
            {
                if (!isWrite || addr < TableCLo || addr > TableCHi) return;
                uint pc = machine.Cpu68030.State.PC;
                string flag = (addr >= FinalDesc && addr <= FinalDesc + 3u) ? "  <== final page desc (maps 0xFBB08000)" : "";
                ring.Add($"step {step,12:N0}  PC=0x{pc:X8}  [0x{addr:X8}] = 0x{value:X2}{flag}");
                if (ring.Count > 80) ring.RemoveAt(0);
            };

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= RomMirrorStart && pc <= RomMirrorEnd;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam) break; // wild pc — the crash
                if (machine.Run(1) == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"Last {ring.Count} writes to Table C (0x{TableCLo:X8}..0x{TableCHi:X8}):");
            for (int i = 0; i < ring.Count; i++)
                TestContext.Out.WriteLine($"  {ring[i]}");

            // Final state of the descriptor (read via the physical bus).
            uint descVal = ReadLongBE(machine, FinalDesc);
            TestContext.Out.WriteLine($"Final descriptor at 0x{FinalDesc:X8} = 0x{descVal:X8} (dt={descVal & 3}, frame bits & 0xFFFF8000 = 0x{descVal & 0xFFFF8000u:X8})");
            TestContext.Out.WriteLine($"Table C raw 0x{TableCLo:X8}..+0x20: {HexDump(machine, TableCLo, 0x20)}");

            Assert.Pass("Page-table build trace complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_CaptureFramebufferBase_AtPageTableBuild()
        {
            // The page-table builder emits framebuffer page descriptors with base
            // physical 0. The base is carried from A5-relative video config
            // ((-0x68,A5)/(-0x64,A5)) into the builder frame ((-0x58,A4)/(-0x54,A4)),
            // then the generator at ROM+0x04AD4 writes descriptors via ROM+0x04AF0.
            // This stops at the first descriptor write of the build and dumps the
            // registers + those config slots + the source frame-list, to find
            // where the base-0 comes from.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Mask = 0x4007FFFFu;
            const uint WriterPc = 0x40004AF0u; // 'move.l D1,(A1)+' descriptor writer
            const long maxSteps = 200_000_000L;
            long step = 0;
            bool captured = false;

            while (step < maxSteps)
            {
                uint pcLow = machine.Cpu68030.State.PC & Mask;
                uint a1now = machine.Cpu68030.State.A1;
                // Capture the slot-0xB Table C build specifically (output near 0x7FF9A0).
                if (pcLow == WriterPc && a1now >= 0x007FF9A0u && a1now <= 0x007FF9A8u)
                {
                    captured = true;
                    uint a4 = machine.Cpu68030.State.A4;
                    uint a5 = machine.Cpu68030.State.A5;
                    TestContext.Out.WriteLine($"At slot-0xB Table C descriptor write (step {step:N0}, PC=ROM+0x4AF0, A1=0x{a1now:X8}):");
                    TestContext.Out.WriteLine($"  D0=0x{machine.Cpu68030.State.D0:X8} (frame) D1=0x{machine.Cpu68030.State.D1:X8} (descriptor)");
                    TestContext.Out.WriteLine($"  A0=0x{machine.Cpu68030.State.A0:X8} A1=0x{machine.Cpu68030.State.A1:X8} (page-table out) A2=0x{machine.Cpu68030.State.A2:X8} A3=0x{machine.Cpu68030.State.A3:X8}");
                    TestContext.Out.WriteLine($"  A4=0x{a4:X8} A5=0x{a5:X8} A6=0x{machine.Cpu68030.State.A6:X8}");
                    TestContext.Out.WriteLine($"  Video config in A5 frame: (-0x68,A5)=0x{ReadLongBE(machine, a5 - 0x68u):X8}  (-0x64,A5)=0x{ReadLongBE(machine, a5 - 0x64u):X8}  (-0x60,A5)=0x{ReadLongBE(machine, a5 - 0x60u):X8}");
                    TestContext.Out.WriteLine($"  Builder frame: (-0x58,A4)=0x{ReadLongBE(machine, a4 - 0x58u):X8}  (-0x54,A4)=0x{ReadLongBE(machine, a4 - 0x54u):X8}  (-0x50,A4)=0x{ReadLongBE(machine, a4 - 0x50u):X8}  (-0x4C,A4)=0x{ReadLongBE(machine, a4 - 0x4Cu):X8}");
                    TestContext.Out.WriteLine($"  Source frame-list head (A4-0x2058): {HexDump(machine, a4 - 0x2058u, 0x20)}");
                    uint srcPtr = ReadLongBE(machine, a4 - 0x10u);
                    uint inputStruct = ReadLongBE(machine, a4 - 0x04u);
                    TestContext.Out.WriteLine($"  Live source ptr *(A4-0x10) = 0x{srcPtr:X8}  (D0 read from src-4)");
                    TestContext.Out.WriteLine($"    bytes around src (srcPtr-0x10 .. +0x30): {HexDump(machine, srcPtr - 0x10u, 0x40)}");
                    TestContext.Out.WriteLine($"  Input struct *(A4-0x4) = 0x{inputStruct:X8}");
                    TestContext.Out.WriteLine($"    bytes (inputStruct .. +0x30): {HexDump(machine, inputStruct, 0x30)}");
                    break;
                }
                if (machine.Run(1) == 0) break;
                step++;
            }

            Assert.That(captured, Is.True, "Never reached the page-table descriptor writer (ROM+0x4AF0) after step 17M.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TraceFramebufferFrameListWriter()
        {
            // The slot-0xB framebuffer frame-list (at ~0x3FE104) holds frames
            // 0,0x8000,0x10000,... (base 0). This finds the routine that writes
            // those base-0 entries — the place where the framebuffer physical
            // base is computed (and comes out 0). Ring-buffers the last writes to
            // the frame-list region so the build writes (not the early RAM test)
            // survive.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;
            const uint RamTop = 0x00800000u;
            const uint Lo = 0x003FE0F0u;
            const uint Hi = 0x003FE140u;
            const long maxSteps = 200_000_000L;

            long step = 0;
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, at) =>
            {
                if (!isWrite || addr < Lo || addr > Hi) return;
                uint pc = machine.Cpu68030.State.PC;
                ring.Add($"step {step,12:N0}  PC=0x{pc:X8}  [0x{addr:X8}] = 0x{value:X2}");
                if (ring.Count > 60) ring.RemoveAt(0);
            };

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= RomMirrorStart && pc <= RomMirrorEnd;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam) break;
                if (machine.Run(1) == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"Last {ring.Count} writes to frame-list region 0x{Lo:X8}..0x{Hi:X8}:");
            for (int i = 0; i < ring.Count; i++)
                TestContext.Out.WriteLine($"  {ring[i]}");

            Assert.Pass("Frame-list writer trace complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TraceVideoConfigBaseWriter()
        {
            // A2b producer hunt. RealRom_CaptureFramebufferBase_AtPageTableBuild
            // proved the framebuffer page descriptors are built from a 3-long
            // video-config block in the A5 frame (A5=0x3FFFF8 at the build):
            //   (A5-0x68)=0x3FFF90 = size   = 0x00050000
            //   (A5-0x64)=0x3FFF94 = base   = 0x00000000  <-- WRONG (should be ramTop-size = 0x7B0000)
            //   (A5-0x60)=0x3FFF98 = ramTop = 0x00800000
            // The base of 0 is what maps the built-in-video framebuffer over
            // physical 0 and corrupts the running ROM-copied code. This trace
            // ring-buffers every write to that 3-long block (0x3FFF90..0x3FFF9B)
            // with the producing PC, so we can see whether the base slot is ever
            // written (and by what) or left at its zeroed-RAM default.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;
            const uint RamTop = 0x00800000u;
            const uint Lo = 0x003FFF90u;   // (A5-0x68) size
            const uint Hi = 0x003FFF9Bu;   // (A5-0x60)+3 ramTop end
            const long maxSteps = 200_000_000L;

            long step = 0;
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, at) =>
            {
                if (!isWrite || addr < Lo || addr > Hi) return;
                uint pc = machine.Cpu68030.State.PC;
                uint a5 = machine.Cpu68030.State.A5;
                string slot = addr < 0x003FFF94u ? "size  " : (addr < 0x003FFF98u ? "BASE  " : "ramTop");
                ring.Add($"step {step,12:N0}  PC=0x{pc:X8}  A5=0x{a5:X8}  {slot} [0x{addr:X8}] = 0x{value:X2}");
                if (ring.Count > 120) ring.RemoveAt(0);
            };

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= RomMirrorStart && pc <= RomMirrorEnd;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam) break;
                if (machine.Run(1) == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"Last {ring.Count} writes to video-config block 0x{Lo:X8}..0x{Hi:X8} (size/BASE/ramTop):");
            for (int i = 0; i < ring.Count; i++)
                TestContext.Out.WriteLine($"  {ring[i]}");

            Assert.Pass("Video-config base writer trace complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TraceVideoModeFlagsWriter()
        {
            // A2b producer-of-producer. The base-0 clr at ROM+0x45AC is gated by
            // `btst #13,D6 / beq 0x40004620`. D6 is loaded at ROM+0x4546 from the
            // A5 frame: `move.l (A5-0x18),D6` (A5=0x3FFFF8 -> phys 0x3FFFE0), and
            // the per-video-mode dispatch at ROM+0x4550 keys on byte (A5-0xd)
            // (phys 0x3FFFEB). This trace rings every write to that flag long and
            // the dispatch byte with the producing PC, so we can find where the
            // video-mode flags (and bit 13) are computed from monitor-sense /
            // the built-in-video sResource.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RomMirrorStart = 0x40000000u;
            const uint RomMirrorEnd = 0x4FFFFFFFu;
            const uint RamTop = 0x00800000u;
            const uint FlagsLo = 0x003FFFE0u;   // (A5-0x18) D6 source long
            const uint FlagsHi = 0x003FFFE3u;
            const uint DispByte = 0x003FFFEBu;  // (A5-0xd) dispatch selector
            const long maxSteps = 200_000_000L;

            long step = 0;
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, at) =>
            {
                if (!isWrite) return;
                bool inFlags = addr >= FlagsLo && addr <= FlagsHi;
                bool inDisp = addr == DispByte;
                if (!inFlags && !inDisp) return;
                uint pc = machine.Cpu68030.State.PC;
                uint a5 = machine.Cpu68030.State.A5;
                string what = inDisp ? "DISP " : "FLAGS";
                ring.Add($"step {step,12:N0}  PC=0x{pc:X8}  A5=0x{a5:X8}  {what} [0x{addr:X8}] = 0x{value:X2}");
                if (ring.Count > 120) ring.RemoveAt(0);
            };

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= RomMirrorStart && pc <= RomMirrorEnd;
                bool inRam = pc < RamTop;
                if (!inRom && !inRam) break;
                if (machine.Run(1) == 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"Last {ring.Count} writes to video-mode flags (0x{FlagsLo:X8}) + dispatch byte (0x{DispByte:X8}):");
            for (int i = 0; i < ring.Count; i++)
                TestContext.Out.WriteLine($"  {ring[i]}");

            Assert.Pass("Video-mode flags writer trace complete.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_TraceVideoModeSelectorOrigin()
        {
            // A2b root-input hunt. The base-0 handler is reached by selector D2=5
            // (table @0x40004558 idx5 -> 0x45A6). D2 is live at MMU_Init entry
            // (ROM+0x4302, `link A5` then `bsr 0x4392`), having survived from the
            // Phase-13 POST_InitSlotMgr call (ROM+0x106). So the instruction that
            // last set D2 before ROM+0x4302 is the selector producer. This rings
            // every D2 change with its producing PC and dumps the tail + full
            // register/stack state the FIRST time ROM+0x4302 is reached after the
            // boot has progressed (step > 17,000,000 = the late video build, not
            // any earlier transient).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Mask = 0x4007FFFFu;
            const uint EntryPc = 0x40004302u;   // MMU_Init: bsr 0x4392 (stores selector/flags)
            const long maxSteps = 200_000_000L;
            const long minStep = 17_000_000L;

            long step = 0;
            uint prevD2 = machine.Cpu68030.State.D2;
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint pcLow = pc & Mask;

                if (pcLow == EntryPc && step > minStep)
                {
                    ref RetroCore.CPU.MC68K.CpuState s = ref machine.Cpu68030.State;
                    TestContext.Out.WriteLine($"=== MMU_Init entry (ROM+0x4302) at step {step:N0} ===");
                    TestContext.Out.WriteLine($"  selector D2=0x{s.D2:X8} (low byte = {(s.D2 & 0xFF)})  flags D0=0x{s.D0:X8}  D1=0x{s.D1:X8}");
                    TestContext.Out.WriteLine($"  D3=0x{s.D3:X8} D4=0x{s.D4:X8} D5=0x{s.D5:X8} D6=0x{s.D6:X8} D7=0x{s.D7:X8}");
                    TestContext.Out.WriteLine($"  A0=0x{s.A0:X8} A1=0x{s.A1:X8} A2=0x{s.A2:X8} A3=0x{s.A3:X8} A4=0x{s.A4:X8} A5=0x{s.A5:X8} A6=0x{s.A6:X8}");
                    uint sp = s.SSP;
                    TestContext.Out.WriteLine($"  SSP=0x{sp:X8}  stack: {HexDump(machine, sp, 0x20)}");
                    TestContext.Out.WriteLine($"  Last {ring.Count} D2 changes leading here:");
                    for (int i = 0; i < ring.Count; i++)
                        TestContext.Out.WriteLine($"    {ring[i]}");
                    Assert.Pass("Selector-origin capture complete.");
                    return;
                }

                if (machine.Run(1) == 0) break;
                step++;

                uint d2 = machine.Cpu68030.State.D2;
                if (d2 != prevD2)
                {
                    ring.Add($"step {step,12:N0}  PC(after)=0x{machine.Cpu68030.State.PC:X8}  prevPC=0x{pc:X8}  D2 0x{prevD2:X8} -> 0x{d2:X8}");
                    if (ring.Count > 200) ring.RemoveAt(0);
                    prevD2 = d2;
                }
            }

            Assert.Fail($"Never reached ROM+0x4302 after step {minStep:N0} (stopped at step {step:N0}).");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_ConfirmNuBusProbe_DrivesCorruptPointer()
        {
            // CONFIRMATION TRACE for the NuBus-slot hypothesis. The agents
            // established statically that our bus returns 0xFF for unmapped
            // NuBus slot space (MemoryMapper.cs:76) whereas MAME returns 0x00,
            // and the slot probe's byte-lanes pattern is never 0x00/0xFF. This
            // test confirms at runtime that the RAM-resident routine at ~0x4200
            // actually touches NuBus space (where our bus hands back 0xFF) and
            // builds the corrupt pointer A0=0xFBB0C250 that precedes the crash.
            //
            // It runs to the FIRST entry into the 0x4200 routine (code still
            // intact, before the self-overwrite), disassembles it, then single-
            // steps logging every time an address register points into NuBus
            // space and what our bus returns for that address.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint RoutineLo = 0x00004200u;
            const uint RoutineHi = 0x00004300u;
            const uint NuBusLo = 0x60000000u;   // super-slot + standard-slot space
            const uint NuBusHi = 0xFEFFFFFFu;
            const long maxSteps = 200_000_000L;

            long step = 0;
            uint entryPc = 0u;
            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc >= RoutineLo && pc < RoutineHi) { entryPc = pc; break; }
                if (machine.Run(1) == 0) break;
                step++;
            }

            if (entryPc == 0u)
            {
                Assert.Inconclusive("Never entered the 0x4200 routine within the step budget.");
                return;
            }

            TestContext.Out.WriteLine($"First entry into 0x4200 routine: PC=0x{entryPc:X8} at step {step:N0}.");
            TestContext.Out.WriteLine($"  D3=0x{machine.Cpu68030.State.D3:X8} D5=0x{machine.Cpu68030.State.D5:X8} A0=0x{machine.Cpu68030.State.A0:X8} A1=0x{machine.Cpu68030.State.A1:X8} A2=0x{machine.Cpu68030.State.A2:X8} A3=0x{machine.Cpu68030.State.A3:X8}");

            // Disassemble the routine while it is still intact.
            MC68KDisassembler disasm = new MC68KDisassembler(machine.Bus, CpuLevel.M68030);
            TestContext.Out.WriteLine($"--- intact disassembly 0x{entryPc:X8}..0x000042C0 ---");
            System.Collections.Generic.Dictionary<uint, string> lines = disasm.Disassemble(entryPc, 0x000042C0u);
            System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(lines.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
                TestContext.Out.WriteLine($"  0x{keys[i]:X8}: {lines[keys[i]]}");

            // Step forward logging NuBus-space register usage + what our bus
            // returns for the touched slot address.
            TestContext.Out.WriteLine($"--- NuBus-space touches while executing the routine ---");
            const int budget = 60_000;
            int nubusLogs = 0;
            uint priorPc = entryPc;
            for (int t = 0; t < budget; t++)
            {
                if (machine.Run(1) == 0) break;
                uint pc = machine.Cpu68030.State.PC;

                if (pc < 0x40000000u && pc >= 0x00800000u || pc == 0xAAAAAAAAu)
                {
                    TestContext.Out.WriteLine($"  Routine left coherent execution: PC=0x{pc:X8} (prior 0x{priorPc:X8}) after {t} steps.");
                    break;
                }

                uint[] aregs = new uint[]
                {
                    machine.Cpu68030.State.A0, machine.Cpu68030.State.A1, machine.Cpu68030.State.A2,
                    machine.Cpu68030.State.A3, machine.Cpu68030.State.A4, machine.Cpu68030.State.A5,
                    machine.Cpu68030.State.A6,
                };
                for (int r = 0; r < aregs.Length; r++)
                {
                    uint v = aregs[r];
                    if (v >= NuBusLo && v <= NuBusHi)
                    {
                        byte busByte = machine.Bus.ReadMemory(v);
                        uint slot = 0x9u + ((v - 0xF9000000u) >> 24);
                        TestContext.Out.WriteLine($"  step+{t}: PC=0x{pc:X8} A{r}=0x{v:X8} (NuBus slot ~0x{slot:X}) bus.ReadMemory=0x{busByte:X2}");
                        nubusLogs++;
                        break;
                    }
                }
                if (nubusLogs >= 40) { TestContext.Out.WriteLine("  (40 NuBus touches logged — stopping.)"); break; }
                priorPc = pc;
            }

            TestContext.Out.WriteLine($"Total NuBus-space register touches logged: {nubusLogs}.");
            Assert.That(entryPc, Is.GreaterThanOrEqualTo(RoutineLo));
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_DiagPOST_CheckpointTrace_ReportsExecutedTests()
        {
            // ── What this test answers ────────────────────────────────────────
            // The Mac IIci straps VIA1 PA0 into the factory diagnostic Test
            // Manager, so a raw boot (boot patches are disabled per
            // feedback_no_rom_bypass_hacks) runs the sequential DiagPOST
            // gauntlet and ends in the SCC serial-poll loop ("serial port debug
            // mode") as soon as one self-test fails on unimplemented/incorrect
            // hardware.
            //
            // This test single-steps the real ROM, marks every DiagPOST
            // checkpoint as it is reached, and at the first terminal marker
            // captures D7.w (= the failing test number; 0 = all passed) and D6.
            // The report then names exactly which tests RAN, which test FAILED,
            // and — implicitly — which tests NEVER executed.
            //
            // Source of truth for every address/number below:
            //   DOCS/MacIIci_POST_Checkpoints.md  (kept in sync with the Ghidra
            //   plate comment on DiagMonitor_Entry).
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // DiagPOST gauntlet checkpoints — ROM offsets of the "test starting"
            // (move.w #N,D7w / jmp handler) instruction, the test number, and a
            // human label. Parallel arrays (no LINQ / no allocations per step).
            uint[] cpOffset = new uint[]
            {
                0x435AAu, 0x435E0u, 0x43614u, 0x43662u, 0x436D4u, 0x436E0u,
                0x43716u, 0x43720u, 0x43740u, 0x43756u, 0x4376Cu, 0x43782u,
                0x43798u, 0x437AEu, 0x437C4u, 0x437DAu, 0x437F0u, 0x43806u,
                0x4381Cu,
            };
            int[] cpTestNum = new int[]
            {
                0x01, 0x11, 0x02, 0x03, 0x11, 0x04,
                0x13, 0x05, 0x84, 0x86, 0x85, 0x87,
                0x88, 0x89, 0x8A, 0x8B, 0x8C, 0x8D,
                0x8E,
            };
            string[] cpName = new string[]
            {
                "ROM checksum", "RAM byte-lane self-test", "NuBus/RAM write probe",
                "RAM sizing walk", "RAM self-test (overlay)", "copy vectors to RAM",
                "data-bus write/verify", "RAM address-line test", "SCC register R/W",
                "SCC timer interrupt", "SCC loopback", "VIA1 timer",
                "VIA2/RBV port A/B", "VIA2 shift register", "CUDA all-address scan",
                "RBV register R/W", "SCSI NCR5380 register", "FPU 68882",
                "NuBus probe",
            };
            bool[] entered = new bool[cpOffset.Length];

            // ── Bail-out / exit sites ─────────────────────────────────────────
            // Every ROM offset where the boot can LEAVE the normal POST path
            // (or branch into a failure sink) "because it didn't like
            // something". Each entry is the SOURCE address of the branch — when
            // the CPU executes it we record it, plus whether it was TAKEN (next
            // PC == the sink), so the report shows the LAST exit we reached and
            // which one actually fired. Source: xrefs to every sink + the two
            // computed-jump routers (POST_RouteResult / SadMac_EarlyPostCrash).
            // Full table in DOCS/MacIIci_POST_Checkpoints.md §7.
            uint[] exOffset = new uint[]
            {
                // routing + Sad Mac
                0x008EEu, 0x008F6u, 0x042FAu, 0x0122Eu, 0x00026u, 0x4294Eu, 0x42956u,
                // early DiagPOST result checks -> DiagMon_FailureEntry (0x4391A)
                0x435B8u, 0x435EEu, 0x4373Cu, 0x43912u,
                // gauntlet result checks -> DiagTest_FailureHandler (0x439E8)
                0x43752u, 0x43768u, 0x4377Eu, 0x43794u, 0x437AAu, 0x437C0u,
                0x437D6u, 0x437ECu, 0x43802u, 0x43818u, 0x43834u,
                // completion -> DiagMon_Enter (0x43D98)
                0x4393Au, 0x4396Eu, 0x4399Cu,
                // terminal spin loops (where you END UP stuck)
                0x42AA4u, 0x43DCEu, 0x07A5Au,
            };
            string[] exName = new string[]
            {
                "POST_RouteResult btst D3,0x3900 (diag-vs-normal decision)",
                "POST_RouteResult -> DiagMonitor_Entry (DIAGNOSTIC ROUTING)",
                "pre-MMU-init check -> Sad Mac (jmp 0x26)",
                "Phase40 NuBus video fail -> Sad Mac (D7=0x1F, bra 0x26)",
                "Sad Mac vector -> Trap_CrashHandler (0x2310)",
                "SadMac_EarlyPostCrash btst routing table",
                "SadMac_EarlyPostCrash -> computed jmp (re-dispatch)",
                "test 0x01 ROM checksum FAILED -> DiagMon_FailureEntry",
                "test 0x11 RAM self-test FAILED -> DiagMon_FailureEntry",
                "test 0x13/0x05 block FAILED -> DiagMon_FailureEntry",
                "completion tst.w D7w!=0 -> DiagMon_FailureEntry",
                "test 0x84 SCC reg FAILED -> DiagTest_FailureHandler",
                "test 0x86 SCC timer FAILED -> DiagTest_FailureHandler",
                "test 0x85 SCC loopback FAILED -> DiagTest_FailureHandler",
                "test 0x87 VIA timer FAILED -> DiagTest_FailureHandler",
                "test 0x88 VIA2 portAB FAILED -> DiagTest_FailureHandler",
                "test 0x89 VIA2 shiftreg FAILED -> DiagTest_FailureHandler",
                "test 0x8A CUDA FAILED -> DiagTest_FailureHandler",
                "test 0x8B RBV reg FAILED -> DiagTest_FailureHandler",
                "test 0x8C SCSI FAILED -> DiagTest_FailureHandler",
                "test 0x8D FPU FAILED -> DiagTest_FailureHandler",
                "test 0x8E NuBus FAILED -> DiagTest_FailureHandler",
                "completion -> DiagMon_Enter (no-display path)",
                "DiagMon_FailureEntry SCC -> DiagMon_Enter",
                "DiagMon VIA path -> DiagMon_Enter",
                "TERMINAL: Test-Manager SCC monitor loop",
                "TERMINAL: DiagMon poll loop (waits D7 bit16)",
                "TERMINAL: DiagMon SCC serial wait (infinite dbra)",
            };
            bool[] exSeen = new bool[exOffset.Length];
            int lastExitIndex = -1;
            uint lastExitFromPc = 0;
            int exitTrailCount = 0;

            // Terminal markers (ROM offsets).
            const uint DiagEntryOff = 0x434E4u; // DiagMonitor_Entry — gauntlet start
            const uint AllPassOff = 0x43914u;   // move.l #0x87654321,D6
            const uint FailEntryOff = 0x4391Au;  // DiagMon_FailureEntry (D7.w = failing test)
            const uint DiagEnterOff = 0x43D98u;  // DiagMon_Enter (permanent monitor)
            const uint PollLoopOff = 0x43DCEu;   // DiagMon poll loop (forever spin)
            const uint MonitorLoopOff = 0x42AA4u; // Test-Manager SCC monitor (failed-boot loop)
            const uint SerialWaitOff = 0x07A5Au;  // DiagMon SCC serial wait (infinite dbra)

            bool diagEntryReached = false;
            bool terminalReached = false;
            uint terminalOff = 0;
            uint failingTestNum = 0;
            uint d7AtTerminal = 0;
            uint d6AtTerminal = 0;
            int lastEnteredIndex = -1;
            bool diverged = false;
            uint divergePc = 0;
            uint divergeFromPc = 0;
            uint lastRomPc = 0; // last PC that was genuinely inside the ROM window

            uint prevPc = machine.Cpu68030.State.PC;
            const long budget = 120_000_000L; // generous; we break at the terminal
            for (long i = 0; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;

                // Only addresses inside the 16 MB ROM mirror window are real ROM
                // PCs. Masking blindly produced false checkpoint hits when the
                // CPU ran off into RAM/garbage, so gate on the window first.
                bool inRom = pc >= MacIIciMachine.RomStart && pc < 0x50000000u;
                // Valid execution = low RAM (trap handlers / vectors) or ROM.
                // Anything else (e.g. 0x22EC391A) means the boot ran off the
                // rails — capture it and stop; that IS the failure to report.
                bool validExec = pc < 0x00800000u || inRom;
                if (!validExec)
                {
                    diverged = true;
                    divergePc = pc;
                    divergeFromPc = prevPc;
                    break;
                }

                if (inRom)
                {
                    lastRomPc = pc;
                    uint off = (pc - MacIIciMachine.RomStart) & 0x7FFFFu;

                    if (off == DiagEntryOff) diagEntryReached = true;

                    for (int j = 0; j < cpOffset.Length; j++)
                    {
                        if (!entered[j] && off == cpOffset[j])
                        {
                            entered[j] = true;
                            lastEnteredIndex = j > lastEnteredIndex ? j : lastEnteredIndex;
                            TestContext.Out.WriteLine(
                                $"[{i,12:N0}] reached test 0x{cpTestNum[j]:X2} ({cpName[j]}) @ ROM+0x{off:X5}  D7w=0x{(machine.Cpu68030.State.D7 & 0xFFFFu):X4} D6=0x{machine.Cpu68030.State.D6:X8}");
                        }
                    }

                    // Record every bail-out / exit site the CPU reaches, in
                    // order, so the report shows the LAST one we saw before the
                    // boot got stuck or diverged.
                    for (int j = 0; j < exOffset.Length; j++)
                    {
                        if (off == exOffset[j])
                        {
                            lastExitIndex = j;
                            lastExitFromPc = pc;
                            if (!exSeen[j])
                            {
                                exSeen[j] = true;
                                exitTrailCount++;
                                TestContext.Out.WriteLine(
                                    $"[{i,12:N0}] EXIT-SITE ROM+0x{off:X5}: {exName[j]}  (D7w=0x{(machine.Cpu68030.State.D7 & 0xFFFFu):X4} D6=0x{machine.Cpu68030.State.D6:X8})");
                            }
                        }
                    }

                    if (off == AllPassOff || off == FailEntryOff || off == DiagEnterOff || off == PollLoopOff
                        || off == MonitorLoopOff || off == SerialWaitOff)
                    {
                        terminalReached = true;
                        terminalOff = off;
                        d7AtTerminal = machine.Cpu68030.State.D7;
                        d6AtTerminal = machine.Cpu68030.State.D6;
                        failingTestNum = d7AtTerminal & 0xFFFFu;
                        break;
                    }
                }

                prevPc = pc;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            // ── Report ────────────────────────────────────────────────────────
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== Mac IIci DiagPOST checkpoint report ===");
            TestContext.Out.WriteLine($"DiagMonitor_Entry reached: {diagEntryReached}");
            TestContext.Out.WriteLine($"Terminal reached: {terminalReached}" +
                (terminalReached ? $" @ ROM+0x{terminalOff:X5}" : ""));
            if (diverged)
            {
                TestContext.Out.WriteLine($"DIVERGED to invalid PC=0x{divergePc:X8} from PC=0x{divergeFromPc:X8} — boot ran off the rails (likely a bus/address error vectoring through a null exception vector).");
                if (lastRomPc != 0)
                    TestContext.Out.WriteLine($"  Last valid ROM PC before the descent: 0x{lastRomPc:X8} (ROM+0x{(lastRomPc - MacIIciMachine.RomStart) & 0x7FFFFu:X5}).");
            }
            TestContext.Out.WriteLine($"Final PC: 0x{machine.Cpu68030.State.PC:X8}  D7=0x{machine.Cpu68030.State.D7:X8}  D6=0x{machine.Cpu68030.State.D6:X8}");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("Per-test execution map (in gauntlet order):");
            for (int j = 0; j < cpOffset.Length; j++)
            {
                TestContext.Out.WriteLine(
                    $"  [{(entered[j] ? "X" : " ")}] test 0x{cpTestNum[j]:X2}  {cpName[j]}");
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"Bail-out / exit sites reached: {exitTrailCount} of {exOffset.Length}");
            if (lastExitIndex >= 0)
            {
                uint lastExitOff = (lastExitFromPc - MacIIciMachine.RomStart) & 0x7FFFFu;
                TestContext.Out.WriteLine(
                    $"  LAST exit site seen: ROM+0x{lastExitOff:X5} — {exName[lastExitIndex]}");
            }
            else
            {
                TestContext.Out.WriteLine("  (no exit site reached — boot left the path before any known bail-out, e.g. a bus/address-error fault.)");
            }

            TestContext.Out.WriteLine("");
            bool endedInSpinLoop = terminalReached &&
                (terminalOff == MonitorLoopOff || terminalOff == PollLoopOff || terminalOff == SerialWaitOff);
            if (endedInSpinLoop)
            {
                string loopName =
                    terminalOff == MonitorLoopOff ? "Test-Manager SCC monitor loop (ROM+0x42AA4)" :
                    terminalOff == PollLoopOff ? "DiagMon poll loop (ROM+0x43DCE)" :
                    "DiagMon SCC serial wait (ROM+0x07A5A)";
                TestContext.Out.WriteLine(
                    $"RESULT: boot ENDED in the serial-port debug monitor — {loopName}.");
                TestContext.Out.WriteLine(
                    $"        D7=0x{d7AtTerminal:X8}  D6=0x{d6AtTerminal:X8}. See the LAST exit site above for how it got here.");
            }
            else if (terminalReached && terminalOff == AllPassOff && failingTestNum == 0)
            {
                TestContext.Out.WriteLine("RESULT: ALL DiagPOST TESTS PASSED (D6 all-pass marker = 0x87654321).");
            }
            else if (terminalReached && terminalOff == FailEntryOff && failingTestNum != 0)
            {
                // Name the failing test from the checkpoint table.
                string failName = "(unknown)";
                for (int j = 0; j < cpTestNum.Length; j++)
                    if ((uint)cpTestNum[j] == failingTestNum) { failName = cpName[j]; break; }
                TestContext.Out.WriteLine(
                    $"RESULT: DiagPOST STOPPED at test 0x{failingTestNum:X2} ({failName}).");
                TestContext.Out.WriteLine(
                    $"        D7.w=0x{failingTestNum:X4}  D6=0x{d6AtTerminal:X8} (non-zero = failure code).");
                TestContext.Out.WriteLine(
                    "        Every test listed AFTER this one above never executed — fix that chip next.");
            }
            else if (diverged)
            {
                TestContext.Out.WriteLine(
                    $"RESULT: boot DIVERGED (ran off the rails) — see the divergence line above. Last valid ROM PC 0x{lastRomPc:X8}.");
            }
            else
            {
                TestContext.Out.WriteLine(
                    "RESULT: did not reach a recognised terminal within the instruction budget " +
                    $"(last test entered: index {lastEnteredIndex}).");
            }

            // Assertion: the run must reach a recognised conclusion — either a
            // diagnostic terminal in ROM, the DiagMonitor gauntlet, or a
            // captured divergence to an invalid PC. The diagnostic payload is
            // the [X]/[ ] map + RESULT line printed above; this assert only
            // guarantees the trace ran to a definite end (not a silent timeout).
            Assert.That(diagEntryReached || terminalReached || diverged, Is.True,
                "Boot trace must end at a diagnostic terminal, the DiagMonitor gauntlet, or a captured divergence.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_Pa0Gate_And_RomChecksumResult()
        {
            // Settles the kernel-team "PA0 = monitor" question with live values.
            //   0x408411B0: btst #0,(0x1E00,A2)  — reads VIA1 Port A (0x50F01E00)
            //   0x408411B6: bne 0x411E0          — PA0 SET -> cache+ROM-checksum path
            //   0x408411FC: tst.l D6 ; bne 0x422FA — ROM checksum result (0=pass)
            // MAME maps 0x50F01E00 to VIA1 Port A too (via_in_a=0xC7, PA0=1) and
            // still boots, so PA0=1 -> 0x411E0 is the NORMAL path. The real
            // divergence value is D6 at 0x411FC: if our ROM checksum FAILS
            // (D6!=0) the boot branches to 0x422FA toward the monitor.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            const uint Pa0GatePc = 0x408411B0u;
            const uint ChecksumResultPc = 0x408411FCu;

            bool pa0GateSeen = false, checksumResultSeen = false;
            byte pa0PortA = 0, pa0Ddra = 0;
            uint checksumD6 = 0xDEADBEEFu;

            const long budget = 60_000_000L;
            for (long i = 0; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (!pa0GateSeen && pc == Pa0GatePc)
                {
                    pa0GateSeen = true;
                    pa0PortA = machine.Bus.ReadMemory(0x50F01E00u);   // VIA1 Port A no-handshake
                    pa0Ddra = machine.Bus.ReadMemory(0x50F00600u);    // VIA1 DDRA (reg 3, +0x600)
                    TestContext.Out.WriteLine(
                        $"[{i,12:N0}] PA0 gate @0x411B0: 0x50F01E00 = 0x{pa0PortA:X2} (PA0={pa0PortA & 1}), DDRA = 0x{pa0Ddra:X2}. " +
                        $"PA0={(((pa0PortA & 1) != 0) ? "1 -> bne 0x411E0 (cache+ROM-checksum path)" : "0 -> 0x411B8 (display path)")}");
                }
                if (!checksumResultSeen && pc == ChecksumResultPc)
                {
                    checksumResultSeen = true;
                    checksumD6 = machine.Cpu68030.State.D6;
                    TestContext.Out.WriteLine(
                        $"[{i,12:N0}] ROM checksum result @0x411FC: D6 = 0x{checksumD6:X8} -> " +
                        (checksumD6 == 0 ? "PASS (continue normally at 0x41202)" : "FAIL (bne 0x422FA toward monitor)"));
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"PA0 gate reached: {pa0GateSeen}; ROM checksum result reached: {checksumResultSeen}");
            if (checksumResultSeen)
            {
                TestContext.Out.WriteLine(checksumD6 == 0
                    ? "RESULT: ROM checksum PASSES — PA0 is NOT the divergence; the monitor is reached further downstream."
                    : "RESULT: ROM checksum FAILS in our emulator (D6!=0) — THIS is the divergence (ROM image/mirror sum mismatch), downstream of PA0.");
            }
            else
            {
                TestContext.Out.WriteLine("RESULT: boot did not reach the ROM-checksum result within budget (took a different/earlier divergence).");
            }

            Assert.That(pa0GateSeen || checksumResultSeen, Is.True,
                "Boot should reach the PA0 gate or the ROM-checksum result.");
        }

        [Test]
        [Timeout(600_000)]
        public void RealRom_Capture_FirstEntryIntoTestManagerDispatcher()
        {
            // MAME oracle (see DOCS/MAME_TestManager_Divergence_Investigation.md) proved
            // MAME NEVER executes the ROM Test-Manager dispatcher at ROM+0x41040..0x41260,
            // yet OUR boot reaches ROM+0x411B0 by instruction ~578. So our boot routes
            // into the Test-Manager very early and MAME does not — the divergence is
            // upstream of the first dispatcher entry.
            //
            // This test finds the FIRST instruction whose PC lands in the dispatcher
            // window, then prints the preceding PC ring so we can see HOW we got there:
            // a normal jmp/rts from the boot flow, or an exception vectoring through the
            // 0x41040 stub table (each stub does ori.w #$XX00,D7). Pure diagnostic — no
            // asserts on a specific cause; the captured trail IS the finding.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            // Dispatcher window (live high-mirror addresses): the exception-stub table
            // at ROM+0x41040, the dispatcher entry at ROM+0x41118, through the USP
            // sub-dispatch that ends at ROM+0x41260.
            const uint DispLow = 0x40841040u;
            const uint DispHigh = 0x40841260u;

            // Ring buffer of the last RingSize PCs (fixed, zero-alloc per step).
            const int RingSize = 96;
            uint[] ring = new uint[RingSize];
            int ringPos = 0;
            long ringCount = 0;

            bool found = false;
            long foundAt = -1;
            uint foundPc = 0;
            uint prevPc = machine.Cpu68030.State.PC;
            uint d7AtEntry = 0, sspAtEntry = 0, uspAtEntry = 0, mspAtEntry = 0;

            // The diag-vs-normal gate: ROM+0x008EC is `btst D3,D4` (D4=[ROM+0x908]=0x3900).
            // 0x008EE beq -> 0x8FA (normal -> jmp 0x41118); not-taken -> 0x8F6 (real boot).
            // MAME takes 0x8F6 (bit SET); we reach 0x41118 (bit CLEAR). Capture D3/D4 here
            // to decide: upstream data difference (D3) vs a btst flag bug (same D3, wrong Z).
            const uint GatePc = 0x408008ECu;
            bool gateSeen = false;
            uint gateD3 = 0, gateD4 = 0;

            // Upstream seeds (leading hypothesis: 68030 CACR/PMMU or descriptor-walker D0).
            //   ROM+0x0A0: tst.l D0 after `movec #$2000,CACR ; movec CACR,D0` — D0 = CACR readback.
            //   ROM+0x2E2A: btst #0,D0 — D0 = descriptor-table walker status word.
            const uint CacrTstPc = 0x408000A0u;
            const uint WalkerPc = 0x40802E2Au;
            bool cacrSeen = false, walkerSeen = false;
            uint cacrD0 = 0, walkerD0 = 0;

            // VIA-signature machine-ID probe (root mechanism, doc §10). The walker reads
            // VIA1 (base [A0+8]) and VIA2/RBV (base [A0+0x2C]) ports, builds a signature
            // in D1, and matches it against a ROM descriptor table. MAME walker D0=0x773F,
            // ours=0x1F3F -> a different descriptor matched -> different VIA signature.
            //   0x4080322A: after `move.b ($1E00,A1),D2` for VIA1 -> D2.b = VIA1 Port A
            //   0x40803276: after `move.b ($1E00,A1),D2` for VIA2 -> D2.b = VIA2 Port A; A1 = VIA2 base
            //   0x40802F8A: `move.l D1,D0` -> D1 = full assembled signature
            const uint Via1PaReadPc = 0x4080322Au;
            const uint Via2PaReadPc = 0x40803276u;
            const uint SigPc = 0x40802F8Au;
            bool via1PaSeen = false, via2PaSeen = false, sigSeen = false;
            uint via1Pa = 0, via2Pa = 0, via2Base = 0, sigD1 = 0;

            const long budget = 5_000_000L; // dispatcher entry happens ~inst 578; generous margin
            for (long i = 0; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;

                if (!cacrSeen && pc == CacrTstPc)
                {
                    cacrSeen = true;
                    cacrD0 = machine.Cpu68030.State.D0;
                    TestContext.Out.WriteLine(
                        $"[{i,8:N0}] CACR readback @ROM+0x0A0: D0=0x{cacrD0:X8} -> {(cacrD0 != 0 ? "non-zero -> pmove TC (MMU init)" : "ZERO -> skip pmove (beq 0xAC)")}");
                }
                if (!walkerSeen && pc == WalkerPc)
                {
                    walkerSeen = true;
                    walkerD0 = machine.Cpu68030.State.D0;
                    TestContext.Out.WriteLine(
                        $"[{i,8:N0}] descriptor-walker status @ROM+0x2E2A: D0=0x{walkerD0:X8} (MAME=0x0000773F)");
                }
                if (!via1PaSeen && pc == Via1PaReadPc)
                {
                    via1PaSeen = true;
                    via1Pa = machine.Cpu68030.State.D2 & 0xFFu;
                    TestContext.Out.WriteLine($"[{i,8:N0}] VIA1 Port A read (sig) @ROM+0x322A: 0x{via1Pa:X2}");
                }
                if (!via2PaSeen && pc == Via2PaReadPc)
                {
                    via2PaSeen = true;
                    via2Pa = machine.Cpu68030.State.D2 & 0xFFu;
                    via2Base = machine.Cpu68030.State.A1;
                    TestContext.Out.WriteLine($"[{i,8:N0}] VIA2 Port A read (sig) @ROM+0x3276: 0x{via2Pa:X2} (VIA2 base A1=0x{via2Base:X8})");
                }
                if (!sigSeen && pc == SigPc)
                {
                    sigSeen = true;
                    sigD1 = machine.Cpu68030.State.D1;
                    TestContext.Out.WriteLine($"[{i,8:N0}] assembled VIA signature @ROM+0x2F8A: D1=0x{sigD1:X8} (MAME paired RA must be 0x00)");
                }
                if (pc == 0x4080324Au)
                {
                    // move.b (A1),D2 — reg0 (ORB/IRB) of the chip under probe.
                    // First hit = VIA1 (A1=0x50F00000); MAME reads 0xE7 here.
                    TestContext.Out.WriteLine($"[{i,8:N0}] reg0/ORB read @ROM+0x324A: D2.b=0x{machine.Cpu68030.State.D2 & 0xFF:X2} (A1=0x{machine.Cpu68030.State.A1:X8})  [MAME VIA1=0xE7]");
                }
                if (pc == 0x4080325Cu)
                {
                    // s2 sample: move.b (A1),D1 with DDRB just forced. The signature
                    // byte s2 = this read. MAME D1=0xC7480000 (s2=0x48), ours s2=0x08
                    // -> PB6 (0x40) differs. Capture descriptor A0 + the forced DDRB.
                    byte ddrb = machine.Bus.ReadMemory(0x50F00400u);
                    byte orb = machine.Bus.ReadMemory(0x50F00000u);
                    TestContext.Out.WriteLine($"[{i,8:N0}] s2 sample @ROM+0x325C: A0(descriptor)=0x{machine.Cpu68030.State.A0:X8} forcedDDRB=0x{ddrb:X2} ORB=0x{orb:X2}  [MAME s2=0x48 ours s2=0x08, PB6 differs]");
                }
                if (!gateSeen && pc == GatePc)
                {
                    gateSeen = true;
                    gateD3 = machine.Cpu68030.State.D3;
                    gateD4 = machine.Cpu68030.State.D4;
                    int bitIndex = (int)(gateD3 & 31);
                    bool bitSet = ((gateD4 >> bitIndex) & 1u) != 0u;
                    TestContext.Out.WriteLine(
                        $"[{i,8:N0}] GATE ROM+0x008EC btst D3,D4: D3=0x{gateD3:X8} (bit#={bitIndex}) D4=0x{gateD4:X8} -> bit {(bitSet ? "SET -> 0x8F6 (real boot)" : "CLEAR -> beq 0x8FA -> 0x41118 (Test-Manager)")}");
                }

                if (pc >= DispLow && pc < DispHigh)
                {
                    found = true;
                    foundAt = i;
                    foundPc = pc;
                    d7AtEntry = machine.Cpu68030.State.D7;
                    sspAtEntry = machine.Cpu68030.State.SSP;
                    uspAtEntry = machine.Cpu68030.State.USP;
                    mspAtEntry = machine.Cpu68030.State.MSP;
                    break;
                }

                ring[ringPos] = pc;
                ringPos = (ringPos + 1) % RingSize;
                ringCount++;

                prevPc = pc;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            TestContext.Out.WriteLine("=== First entry into the ROM Test-Manager dispatcher (ROM+0x41040..0x41260) ===");
            if (!found)
            {
                TestContext.Out.WriteLine($"NOT reached within {budget:N0} instructions — our boot did NOT enter the dispatcher window. Re-check the hypothesis.");
                Assert.Pass("Dispatcher window not entered; see log.");
                return;
            }

            uint foundOff = (foundPc - MacIIciMachine.RomStart) & 0x7FFFFu;
            TestContext.Out.WriteLine(
                $"FIRST dispatcher PC: {LabelPc(foundPc, sp)} (ROM+0x{foundOff:X5}) at instruction {foundAt:N0}");
            TestContext.Out.WriteLine(
                $"  entered FROM: {LabelPc(prevPc, sp)} (ROM+0x{(prevPc - MacIIciMachine.RomStart) & 0x7FFFFu:X5})");
            TestContext.Out.WriteLine(
                $"  D7=0x{d7AtEntry:X8}  SSP=0x{sspAtEntry:X8}  USP=0x{uspAtEntry:X8}  MSP=0x{mspAtEntry:X8}");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"Preceding PC ring (oldest -> newest, last {RingSize} before entry):");

            // Walk the ring oldest -> newest. If we wrapped, oldest is at ringPos.
            int start = ringCount >= RingSize ? ringPos : 0;
            int count = ringCount >= RingSize ? RingSize : (int)ringCount;
            for (int k = 0; k < count; k++)
            {
                int idx = (start + k) % RingSize;
                uint p = ring[idx];
                uint o = (p - MacIIciMachine.RomStart) & 0x7FFFFu;
                TestContext.Out.WriteLine($"  [{ringCount - count + k,8:N0}] {LabelPc(p, sp)} (ROM+0x{o:X5})");
            }

            Assert.That(found, Is.True, "Expected our boot to enter the dispatcher window (MAME never does).");
        }

        [Test]
        [Timeout(900_000)]
        public void RealRom_Boot_ProgressPastPOST()
        {
            // After the machine-ID classifier fix the boot no longer dead-ends in the
            // SCC Test-Manager — it runs the normal POST gauntlet (which MAME also runs).
            // The DiagPOST checkpoint test STOPS at ROM+0x07A5A, but that is a nested
            // `DBF D0 / DBF D1` DELAY loop both MAME and we pass through, NOT a terminal.
            // This test runs WITHOUT treating 0x07A5A as terminal and reports how far the
            // boot actually gets: the furthest ROM offset and which landmarks it reaches
            // (POST all-pass, Boot_AttemptBoot, the permanent DiagMon monitor). It also
            // captures D0 at the first 0x07A5A hit so we know the delay magnitude.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            // Landmarks (live 0x40800000-mirror addresses). offset = ROM offset.
            const uint BootAttemptBoot = 0x408002FCu; // Boot_AttemptBoot (normal OS boot)
            const uint PostAllPass = 0x40843914u;     // move.l #0x87654321,D6 (all POST tests passed)
            const uint DiagMonEnter = 0x40843D98u;    // DiagMon_Enter (permanent diagnostic monitor)
            const uint DelayLoop = 0x40807A5Au;       // nested-DBF delay loop (NOT terminal)

            bool sawAllPass = false, sawBootAttempt = false, sawDiagMonEnter = false;
            long allPassAt = -1, bootAttemptAt = -1, diagMonEnterAt = -1;
            bool sawDelay = false; uint delayD0 = 0, delayD1 = 0; long delayAt = -1; long delayHits = 0;
            uint maxOff = 0; uint maxOffPc = 0; long maxOffAt = 0;

            const long budget = 120_000_000L;
            long i = 0;
            for (; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= MacIIciMachine.RomStart && pc < 0x50000000u;
                if (inRom)
                {
                    uint off = (pc - MacIIciMachine.RomStart) & 0x7FFFFu;
                    if (off > maxOff) { maxOff = off; maxOffPc = pc; maxOffAt = i; }
                }

                if (pc == DelayLoop)
                {
                    delayHits++;
                    if (!sawDelay)
                    {
                        sawDelay = true; delayAt = i;
                        delayD0 = machine.Cpu68030.State.D0;
                        delayD1 = machine.Cpu68030.State.D1;
                        TestContext.Out.WriteLine($"[{i,12:N0}] delay loop ROM+0x07A5A first hit: D0=0x{delayD0:X8} D1=0x{delayD1:X8} (nested DBF delay, ~D0*D1 iters)");
                    }
                }
                if (!sawAllPass && pc == PostAllPass)
                {
                    sawAllPass = true; allPassAt = i;
                    TestContext.Out.WriteLine($"[{i,12:N0}] *** POST ALL-PASS (ROM+0x43914, D6=0x87654321 marker) ***");
                }
                if (!sawBootAttempt && pc == BootAttemptBoot)
                {
                    sawBootAttempt = true; bootAttemptAt = i;
                    TestContext.Out.WriteLine($"[{i,12:N0}] *** Boot_AttemptBoot reached (ROM+0x002FC) — normal OS boot ***");
                    break; // reaching the OS boot is success; stop here
                }
                if (!sawDiagMonEnter && pc == DiagMonEnter)
                {
                    sawDiagMonEnter = true; diagMonEnterAt = i;
                    TestContext.Out.WriteLine($"[{i,12:N0}] DiagMon_Enter (ROM+0x43D98) — permanent diagnostic monitor (a real stall)");
                    break;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== Mac IIci boot-progress report (POST onward) ===");
            TestContext.Out.WriteLine($"Instructions executed: {i:N0} (budget {budget:N0})");
            TestContext.Out.WriteLine($"Furthest ROM PC: {LabelPc(maxOffPc, sp)} (ROM+0x{maxOff:X5}) at instruction {maxOffAt:N0}");
            TestContext.Out.WriteLine($"Final PC: {LabelPc(machine.Cpu68030.State.PC, sp)}");
            TestContext.Out.WriteLine($"POST all-pass (0x43914): {(sawAllPass ? $"YES @ {allPassAt:N0}" : "no")}");
            TestContext.Out.WriteLine($"Boot_AttemptBoot (0x002FC): {(sawBootAttempt ? $"YES @ {bootAttemptAt:N0}" : "no")}");
            TestContext.Out.WriteLine($"DiagMon_Enter monitor (0x43D98): {(sawDiagMonEnter ? $"YES @ {diagMonEnterAt:N0}" : "no")}");
            TestContext.Out.WriteLine($"Delay loop 0x07A5A: {(sawDelay ? $"hit {delayHits:N0}x, first @ {delayAt:N0}, D0=0x{delayD0:X8} D1=0x{delayD1:X8}" : "not hit")}");
            if (sawBootAttempt)
                TestContext.Out.WriteLine("RESULT: boot reached the normal OS boot path (Boot_AttemptBoot) — POST cleared.");
            else if (sawDiagMonEnter)
                TestContext.Out.WriteLine("RESULT: boot fell into the permanent DiagMon monitor — a POST test failed hard.");
            else
                TestContext.Out.WriteLine($"RESULT: did not reach Boot_AttemptBoot within budget; furthest ROM+0x{maxOff:X5}.");

            // Diagnostic only — always passes; the payload is the report above.
            Assert.Pass("Boot-progress trace complete; see report.");
        }

        [Test]
        [Timeout(1_200_000)]
        public void RealRom_Boot_ReachesOsBoot_2MB()
        {
            // Fast bounded-vs-stuck check: boot with 2 MB RAM (MAME's default) so the POST
            // 8-MB RAM walk is ~4x shorter, and see if the boot reaches the normal OS boot
            // (Boot_AttemptBoot, ROM+0x002FC) — i.e. POST clears and a Happy Mac is in reach.
            // If it reaches Boot_AttemptBoot the boot is functionally correct and the only
            // remaining issue is emulation throughput on larger RAM. If it never advances
            // past the POST memory loops, the heap/NuBus probe is a real stall.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig { RamBytes = 2u * 1024u * 1024u });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            const uint BootAttemptBoot = 0x408002FCu;
            const uint PostAllPass = 0x40843914u;
            const uint DiagMonEnter = 0x40843D98u;

            bool sawAllPass = false, sawBootAttempt = false, sawDiagMonEnter = false;
            long allPassAt = -1, bootAttemptAt = -1;
            uint maxOff = 0; uint maxOffPc = 0; long maxOffAt = 0;

            const long budget = 400_000_000L;
            long i = 0;
            for (; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= MacIIciMachine.RomStart && pc < 0x50000000u;
                if (inRom)
                {
                    uint off = (pc - MacIIciMachine.RomStart) & 0x7FFFFu;
                    if (off > maxOff) { maxOff = off; maxOffPc = pc; maxOffAt = i; }
                }
                if (!sawAllPass && pc == PostAllPass)
                {
                    sawAllPass = true; allPassAt = i;
                    TestContext.Out.WriteLine($"[{i,12:N0}] *** POST ALL-PASS (ROM+0x43914) ***");
                }
                if (!sawBootAttempt && pc == BootAttemptBoot)
                {
                    sawBootAttempt = true; bootAttemptAt = i;
                    TestContext.Out.WriteLine($"[{i,12:N0}] *** Boot_AttemptBoot reached (ROM+0x002FC) — normal OS boot, POST cleared ***");
                    break;
                }
                if (!sawDiagMonEnter && pc == DiagMonEnter)
                {
                    sawDiagMonEnter = true;
                    TestContext.Out.WriteLine($"[{i,12:N0}] DiagMon_Enter — POST failed hard into the monitor");
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== Mac IIci 2 MB boot-to-OS check ===");
            TestContext.Out.WriteLine($"Instructions executed: {i:N0} (budget {budget:N0})");
            TestContext.Out.WriteLine($"Furthest ROM PC: {LabelPc(maxOffPc, sp)} (ROM+0x{maxOff:X5}) @ {maxOffAt:N0}");
            TestContext.Out.WriteLine($"Final PC: {LabelPc(machine.Cpu68030.State.PC, sp)}");
            TestContext.Out.WriteLine($"POST all-pass: {(sawAllPass ? $"YES @ {allPassAt:N0}" : "no")}");
            TestContext.Out.WriteLine($"Boot_AttemptBoot: {(sawBootAttempt ? $"YES @ {bootAttemptAt:N0}" : "no")}");
            if (sawBootAttempt)
                TestContext.Out.WriteLine("RESULT: POST CLEARED on 2 MB — boot reached the OS path. Happy Mac is in reach; remaining work is throughput on larger RAM.");
            else if (sawDiagMonEnter)
                TestContext.Out.WriteLine("RESULT: POST failed hard into DiagMon — a real failure, investigate the failing test.");
            else
                TestContext.Out.WriteLine($"RESULT: did not reach Boot_AttemptBoot on 2 MB within {budget:N0} — furthest ROM+0x{maxOff:X5} (likely a real stall in the heap/NuBus probe).");

            Assert.Pass("2 MB boot-to-OS check complete; see report.");
        }

        [Test]
        [Timeout(900_000)]
        public void RealRom_Boot_CaptureBusErrorProbeAddresses()
        {
            // MAME never executes ROM+0xDB50 (the bus-error handler); our boot hits it ~1.15M
            // times. So our emulator faults where MAME maps. The Memory-Manager heap walk
            // dereferences A6 at ROM+0x0DC1A (move.l (0x38,A6),D0). Capture A6 (and the
            // faulting address A6+0x38) for the first hits + the handler's fault address, so
            // we can see WHICH region we bus-error on that MAME does not.
            if (!RomAvailable())
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            // Match by ROM OFFSET (mirror-agnostic — runs at 0x40000000 and 0x40800000).
            const uint ProbeReadOff = 0xDC1Au;
            const uint BusErrOff = 0xDB50u;

            int probeShown = 0; long probeHits = 0; long handlerHits = 0;
            System.Collections.Generic.HashSet<uint> distinctA6 = new System.Collections.Generic.HashSet<uint>();
            bool gotHandler = false;

            const long budget = 250_000_000L;
            long i = 0;
            for (; i < budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRom = pc >= MacIIciMachine.RomStart && pc < 0x50000000u;
                uint off = inRom ? ((pc - MacIIciMachine.RomStart) & 0x7FFFFu) : 0xFFFFFFFFu;
                if (off == ProbeReadOff)
                {
                    probeHits++;
                    uint a6 = machine.Cpu68030.State.A6;
                    distinctA6.Add(a6);
                    if (probeShown < 40)
                    {
                        probeShown++;
                        TestContext.Out.WriteLine($"[{i,12:N0}] probe @0x{pc:X8}: A6=0x{a6:X8} -> reads (0x38,A6)=0x{(uint)(a6 + 0x38u):X8}");
                    }
                }
                if (off == BusErrOff)
                {
                    handlerHits++;
                    if (!gotHandler)
                    {
                        gotHandler = true;
                        TestContext.Out.WriteLine($"[{i,12:N0}] FIRST bus-error handler hit @0x{pc:X8}, SSP=0x{machine.Cpu68030.State.SSP:X8}");
                        // Low-mem globals (per Ghidra agent): MemTop(0x108), BufPtr(0x10C),
                        // TheZone(0x0DD0), descriptor base(0x0DDC). Tells us the DETECTED RAM
                        // size + the system-heap zone header (its +0x38/+0x3C next link should
                        // be the self-pointer = TheZone, not the RAM-test pattern).
                        uint memTop = ReadLongBE(machine, 0x0108u);
                        uint bufPtr = ReadLongBE(machine, 0x010Cu);
                        uint theZone = ReadLongBE(machine, 0x0DD0u);
                        uint descBase = ReadLongBE(machine, 0x0DDCu);
                        TestContext.Out.WriteLine($"   MemTop(0x108)=0x{memTop:X8}  BufPtr(0x10C)=0x{bufPtr:X8}  TheZone(0xDD0)=0x{theZone:X8}  descBase(0xDDC)=0x{descBase:X8}");
                        if (theZone != 0 && theZone < 0x00800000u)
                        {
                            uint link38 = ReadLongBE(machine, theZone + 0x38u);
                            uint link3c = ReadLongBE(machine, theZone + 0x3Cu);
                            TestContext.Out.WriteLine($"   [TheZone+0x38]=0x{link38:X8}  [TheZone+0x3C]=0x{link3c:X8}  (should be self=0x{theZone:X8})");
                        }
                    }
                    if (handlerHits >= 300) break; // enough to characterise the loop
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== Bus-error probe capture ===");
            TestContext.Out.WriteLine($"Instructions: {i:N0}");
            TestContext.Out.WriteLine($"0xDC1A probe-read hits: {probeHits:N0} ({distinctA6.Count} distinct A6 values)");
            TestContext.Out.WriteLine($"0xDB50 bus-error-handler hits: {handlerHits:N0}");
            int k = 0;
            foreach (uint a6 in distinctA6)
            {
                if (k++ >= 24) break;
                TestContext.Out.WriteLine($"   distinct A6 = 0x{a6:X8} (deref 0x{(uint)(a6 + 0x38u):X8})");
            }
            Assert.Pass("Bus-error probe capture complete; see report.");
        }
    }
}
