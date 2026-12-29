//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500UCSwapperPageFaultTraceTests.cs
// PURPOSE: DIAGNOSTIC (opt-in, not a gate). Answer the one open UNKNOWN left by
//          CARVE-ANSWER-REAL-SINTRAN-VS-HARNESS-REPLIES-2026-08-18 section 6
//          item 1: after SINTRAN's MICFU 24B resume the real swapper runs on
//          and takes a trap-46B page fault on DATA segment 1 : 0x7679C, ending
//          at P = 0x08007B14. Is that fault legitimate (SINTRAN never gave the
//          swapper that page) or is it an engine/MMS defect (the page WAS
//          mapped and our translation failed)?
//
// METHOD - no engine-package edits. CpuND500UC.Memory is a public settable
// IMicroMemory field, and Prefetch500 re-reads it from the engine on every PRF
// command, so wrapping it here puts a recorder on EVERY memory access the
// engine makes: macro instruction fetches (IMM), operand reads/writes (DMM),
// AND the microcode page-table walker's physical table reads (which run with
// paging OFF - the walker writes DPROCC := 0 at 012074, listing sub
// 007604-007606). Every entry also carries the engine's logical context at
// that moment: Regs.P, State.Mpc (so walker words 012000B-012377B are
// identifiable), Prefetch.InstructionStart/Opcode, and BOTH channels' latched
// LADDR (which the MMS latches on every unlocked presentation - milestone 8).
//
// From that trace the walk can be re-done by hand off the physical table reads
// and compared with the tables as they stand in MPM, which is what decides
// (a) legitimate versus (b) engine defect.
//
// Opt-in exactly like Nd500UCSintranBootTests: ND500UC_BOOT=1 plus a pack.
// ============================================================================

using System.Text;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;   // MachineEnvironment
using RetroCore.CPU.ND500;     // CpuND500UCAdapter
using RetroCore.Buses.NDBus;     // NDBusND500IF, NDBusRTC
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;                 // Numeric, Logger
using RetroCore.Machines.ND100;   // ND100Machine
using RetroCore.CPU.Microcode.ND500UC;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [NonParallelizable]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Microword")]
    public class Nd500UCSwapperPageFaultTraceTests
    {
        /// <summary>Opt-in switch for the long boot run: set ND500UC_BOOT=1.</summary>
        private static bool OptedIn =>
            Environment.GetEnvironmentVariable("ND500UC_BOOT") == "1";

        private static readonly string ImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L") ?? @"D:\BIGDISK0-L.IMG";

        private const char ESC = (char)0x1B;

        private ND100Machine _machine = null!;
        private NDBusND500IF _nd500if = null!;
        private CpuND500UCAdapter _adapter = null!;
        private AccessRecorder _rec = null!;

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private int _bootAddress;
        private bool _pumpedOnce;
        private int _batchCycles;

        // ═══════════════════════════════════════════════════════════════════
        // The recorder. Parallel arrays, ring buffer, no allocation per access,
        // no LINQ, no foreach - the house rules apply to test code too and this
        // sits on the engine's hottest seam.
        // ═══════════════════════════════════════════════════════════════════

        private sealed class AccessRecorder : IMicroMemory
        {
            /// <summary>Ring capacity. A full swapper run is ~357,000 engine ticks;
            /// measured memory accesses are far fewer, but the ring keeps the TAIL
            /// regardless of how long the machine ran before the fault.</summary>
            public const int Capacity = 400_000;

            private readonly IMicroMemory _inner;
            private readonly CpuND500UC _cpu;

            /// <summary>Physical byte address handed to the memory seam.</summary>
            public readonly uint[] Addr = new uint[Capacity];
            /// <summary>Value read or written.</summary>
            public readonly uint[] Value = new uint[Capacity];
            /// <summary>Engine P (macro program counter) at the access.</summary>
            public readonly uint[] P = new uint[Capacity];
            /// <summary>Prefetch.InstructionStart - the logical address of the
            /// instruction being decoded/executed.</summary>
            public readonly uint[] InstrStart = new uint[Capacity];
            /// <summary>DMM latched logical address (latched on every unlocked
            /// presentation - milestone 8), so a physical data access can be tied
            /// back to the logical address that produced it.</summary>
            public readonly uint[] DLa = new uint[Capacity];
            /// <summary>IMM latched logical address - same for instruction fetches.</summary>
            public readonly uint[] ILa = new uint[Capacity];
            /// <summary>Microcode address (State.Mpc). 012000B-012377B = the page
            /// table walkers, so walker table reads are identifiable.</summary>
            public readonly ushort[] Mpc = new ushort[Capacity];
            /// <summary>Macro opcode currently decoded.</summary>
            public readonly ushort[] Opcode = new ushort[Capacity];
            /// <summary>bit 7 = write, bits 0-3 = width in bytes,
            /// bit 6 = DMM locked at the time (i.e. this is a walker table read).</summary>
            public readonly byte[] Meta = new byte[Capacity];

            /// <summary>Total accesses seen (may exceed Capacity - the ring wrapped).</summary>
            public long Total;

            /// <summary>Recording gate: off during boot, on once the swapper matters.</summary>
            public bool Enabled;

            // ── lock episodes: one per MMS fault (TSB miss / protect violation).
            // The walker runs while the channel is LOCKED, so the last episode is
            // the fatal one. Ring of the last 32.
            public const int Episodes = 32;
            public readonly uint[] EpLa = new uint[Episodes];
            public readonly uint[] EpSts = new uint[Episodes];
            public readonly uint[] EpProcc = new uint[Episodes];
            public readonly uint[] EpDomr = new uint[Episodes];
            public readonly uint[] EpAdom = new uint[Episodes];
            public readonly uint[] EpCseg = new uint[Episodes];
            public readonly uint[] EpP = new uint[Episodes];
            public readonly long[] EpAt = new long[Episodes];      // Total index when latched
            public long EpCount;
            private bool _wasLocked;

            public AccessRecorder(IMicroMemory inner, CpuND500UC cpu)
            {
                _inner = inner;
                _cpu = cpu;
            }

            private void Record(uint addr, int width, uint value, bool isWrite)
            {
                // Lock-episode edge detection. The DMM channel latches MWTR on a
                // fault and clears it on the D,DTSB write (Mms.TsbWrite -> Unlock),
                // so a rising edge here is exactly one page-table walk.
                bool locked = _cpu.Regs.Dmm.Locked;
                if (locked && !_wasLocked)
                {
                    int slot = (int)(EpCount % Episodes);
                    EpLa[slot] = _cpu.Regs.Dmm.LAddr;
                    EpSts[slot] = _cpu.Regs.Dmm.Sts;
                    EpProcc[slot] = _cpu.Regs.Dmm.Procc;
                    EpDomr[slot] = _cpu.Regs.Dmm.Domr;
                    EpAdom[slot] = _cpu.Regs.Dmm.Adom;
                    EpCseg[slot] = _cpu.Regs.Dmm.Cseg;
                    EpP[slot] = _cpu.Regs.P;
                    EpAt[slot] = Total;
                    EpCount++;
                }
                _wasLocked = locked;

                int i = (int)(Total % Capacity);
                Addr[i] = addr;
                Value[i] = value;
                P[i] = _cpu.Regs.P;
                InstrStart[i] = _cpu.Prefetch.InstructionStart;
                DLa[i] = _cpu.Regs.Dmm.LAddr;
                ILa[i] = _cpu.Regs.Imm.LAddr;
                Mpc[i] = (ushort)_cpu.State.Mpc;
                Opcode[i] = (ushort)_cpu.Prefetch.Opcode;
                Meta[i] = (byte)((isWrite ? 0x80 : 0) | (locked ? 0x40 : 0) | (width & 0x0F));
                Total++;
            }

            /// <inheritdoc/>
            public uint Read(uint byteAddress, int byteWidth)
            {
                uint v = _inner.Read(byteAddress, byteWidth);
                if (Enabled) Record(byteAddress, byteWidth, v, false);
                return v;
            }

            /// <inheritdoc/>
            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                if (Enabled) Record(byteAddress, byteWidth, value, true);
                _inner.Write(byteAddress, byteWidth, value);
            }

            /// <summary>Untraced read, for post-run table dumps.</summary>
            public uint Peek(uint byteAddress, int byteWidth) => _inner.Read(byteAddress, byteWidth);

            /// <summary>Ring index of the oldest retained entry.</summary>
            public long FirstRetained => Total > Capacity ? Total - Capacity : 0;
        }

        [SetUp]
        public void Setup()
        {
            if (!OptedIn)
                Assert.Ignore("Long-running SINTRAN boot diagnostic - set ND500UC_BOOT=1 and RETROCORE_BIGDISK0L.");
            if (!File.Exists(ImagePath))
                Assert.Ignore($"SINTRAN SMD image not found at '{ImagePath}'. Skipping.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            _machine = new ND100Machine(MachineEnvironment.Test);
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);
            _nd500if = (NDBusND500IF)_machine.CreateAndRegisterDevice("ND500", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("TERM", 7);

            ControlStore bootCs = new ControlStore();
            bootCs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "CONT-STORE-10611.DATA"));
            _adapter = _nd500if.AttachMicrowordCpu(new CpuND500UC(bootCs));

            // THE HOOK: wrap the adapter's MpmMicroMemory. Prefetch500 picks the
            // wrapper up automatically (CpuND500UC assigns Prefetch.Memory = Memory
            // on every PRF command), so instruction fetches are traced too.
            _rec = new AccessRecorder(_adapter.Cpu.Memory!, _adapter.Cpu);
            _adapter.Cpu.Memory = _rec;

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            byte[] data = File.ReadAllBytes(ImagePath);
            bool mounted = _machine.AttachDeviceFile("BD0", ImagePath, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount BIGDISK0-L on bd0: {_machine.LastAttachError}");
            _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "SMD raw block-0 boot did not load");

            _batchCycles = 2_000_000;
            var devs = _machine.systemBus?.GetIODevices16();
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                    if (devs[i] is NDBusRTC rtc) rtc.WallClockPacing = true;
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
            {
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
                try { _machine.StopCpu("test teardown"); }
                catch (Exception ex) { TestContext.Out.WriteLine($"TearDown StopCpu threw: {ex.Message}"); }
            }
            _machine = null!;
            _nd500if = null!;
            _adapter = null!;
            _rec = null!;
            _pumpedOnce = false;
            lock (_consoleLock) _console.Clear();
        }

        private void OnConsoleChar(int deviceId, char c) { lock (_consoleLock) _console.Append(c); }
        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }
        private int ConsoleLength() { lock (_consoleLock) return _console.Length; }

        private void Pump()
        {
            uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            _pumpedOnce = true;
            _machine.Run(pc, _batchCycles);
        }

        private bool RunUntil(string marker, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                if (ConsoleText().Contains(marker)) return true;
                Thread.Yield();
            }
            return false;
        }

        private int RunUntilAny(int fromOffset, int timeoutMs, params string[] markers)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                string tail = ConsoleText();
                if (tail.Length > fromOffset)
                {
                    string window = tail.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i])) return i;
                }
                Thread.Yield();
            }
            return -1;
        }

        private void RunFor(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { Pump(); Thread.Yield(); }
        }

        private void Type(string text)
        {
            for (int i = 0; i < text.Length; i++) _machine.SerialDataOutput(text[i]);
            _machine.SerialDataOutput('\r');
        }

        private int TypeThenExpect(string text, int timeoutMs, params string[] markers)
        {
            int at = ConsoleLength();
            Type(text);
            return RunUntilAny(at, timeoutMs, markers);
        }

        private void BootAndLogin()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt after ESC");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");
            int atAvail = ConsoleLength();
            Type("set-avail");
            Assert.That(RunUntilAny(atAvail, 60_000, "@"), Is.GreaterThanOrEqualTo(0), "set-avail -> @");
        }

        // ═══════════════════════════════════════════════════════════════════
        // THE DIAGNOSTIC
        // ═══════════════════════════════════════════════════════════════════
        [Test]
        public void SwapperPageFault_InstructionAndWalkTrace()
        {
            BootAndLogin();
            Assert.That(TypeThenExpect("nd-500", 240_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");

            // Arm the recorder BEFORE `status` - the CS load AND the swapper
            // auto-load both happen inside the first ND-500 command (measured
            // 2026-08-18, CARVE-ANSWER ... section 4 row 1).
            _rec.Enabled = true;

            int atStatus = ConsoleLength();
            Type("status");
            RunUntilAny(atStatus, 240_000, "N500:");

            int atLoad = ConsoleLength();
            Type("load-swapper SWAPPER");
            RunUntilAny(atLoad, 240_000, "N500:");

            int atStart = ConsoleLength();
            Type("start-swapper");
            RunUntilAny(atStart, 240_000, "N500:");
            RunFor(10_000);
            _rec.Enabled = false;

            TestContext.Out.WriteLine("----- console -----");
            TestContext.Out.WriteLine(ConsoleText());

            DumpEngine();
            DumpLockEpisodes();
            DumpTail(1200);
            DumpDataSegmentTables();

            // Diagnostic only: it must have produced a trace, nothing more.
            Assert.That(_rec.Total, Is.GreaterThan(0), "the recorder must have seen engine memory accesses");
        }

        private void DumpEngine()
        {
            var cpu = _adapter.Cpu;
            TestContext.Out.WriteLine(
                $"[engine] Mpc={Convert.ToString(cpu.State.Mpc, 8)}B ticks={cpu.TickCount} " +
                $"P=0x{cpu.Regs.P:X8} S2=0x{cpu.Regs.S2:X} accesses={_rec.Total}");
            TestContext.Out.WriteLine(
                $"[DMM] Procc=0x{cpu.Regs.Dmm.Procc:X2} Domr=0x{cpu.Regs.Dmm.Domr:X2} Adom=0x{cpu.Regs.Dmm.Adom:X2} " +
                $"Cseg=0x{cpu.Regs.Dmm.Cseg:X2} Sts=0x{cpu.Regs.Dmm.Sts:X} LAddr=0x{cpu.Regs.Dmm.LAddr:X8} " +
                $"RAddr=0x{cpu.Regs.Dmm.RAddr:X6} hits={cpu.Regs.Dmm.TsbHits} misses={cpu.Regs.Dmm.TsbMisses} " +
                $"protect={cpu.Regs.Dmm.ProtectFaults}");
            TestContext.Out.WriteLine(
                $"[IMM] Procc=0x{cpu.Regs.Imm.Procc:X2} Domr=0x{cpu.Regs.Imm.Domr:X2} Cseg=0x{cpu.Regs.Imm.Cseg:X2} " +
                $"Sts=0x{cpu.Regs.Imm.Sts:X} LAddr=0x{cpu.Regs.Imm.LAddr:X8} hits={cpu.Regs.Imm.TsbHits} " +
                $"misses={cpu.Regs.Imm.TsbMisses}");
            var sb = new StringBuilder("[DMM scratch] ");
            for (int i = 0; i < 16; i++) sb.Append($"{i}:{cpu.Regs.Dmm.Scrf[i]:X4} ");
            TestContext.Out.WriteLine(sb.ToString());
        }

        private void DumpLockEpisodes()
        {
            TestContext.Out.WriteLine($"----- DMM lock episodes (page-table walks), total {_rec.EpCount} -----");
            long first = _rec.EpCount > AccessRecorder.Episodes ? _rec.EpCount - AccessRecorder.Episodes : 0;
            for (long n = first; n < _rec.EpCount; n++)
            {
                int s = (int)(n % AccessRecorder.Episodes);
                uint la = _rec.EpLa[s];
                TestContext.Out.WriteLine(
                    $"  #{n} @access {_rec.EpAt[s]}: LA=0x{la:X8} (seg {la >> 27}, off 0x{la & 0x07FFFFFF:X}, " +
                    $"page {(la & 0x07FFFFFF) >> 11}) P=0x{_rec.EpP[s]:X8} Sts=0x{_rec.EpSts[s]:X} " +
                    $"Procc=0x{_rec.EpProcc[s]:X2} Domr=0x{_rec.EpDomr[s]:X2} Adom=0x{_rec.EpAdom[s]:X2} Cseg=0x{_rec.EpCseg[s]:X2}");
            }
        }

        private void DumpTail(int count)
        {
            long first = _rec.Total > count ? _rec.Total - count : _rec.FirstRetained;
            TestContext.Out.WriteLine($"----- last {_rec.Total - first} engine memory accesses (of {_rec.Total}) -----");
            for (long n = first; n < _rec.Total; n++)
            {
                int i = (int)(n % AccessRecorder.Capacity);
                byte m = _rec.Meta[i];
                string dir = (m & 0x80) != 0 ? "WR" : "RD";
                string lockedMark = (m & 0x40) != 0 ? " [WALK]" : "";
                TestContext.Out.WriteLine(
                    $"{n,8} {dir}{(m & 0x0F)} phys=0x{_rec.Addr[i]:X6} val=0x{_rec.Value[i]:X8} " +
                    $"uc={Convert.ToString(_rec.Mpc[i], 8)}B P=0x{_rec.P[i]:X8} instr=0x{_rec.InstrStart[i]:X8} " +
                    $"op={Convert.ToString(_rec.Opcode[i], 8)}B DLA=0x{_rec.DLa[i]:X8} ILA=0x{_rec.ILa[i]:X8}{lockedMark}");
            }
        }

        /// <summary>Re-walk the swapper's DATA segment tables straight out of MPM,
        /// the way the microcode walker does (012067-012207), and print the whole
        /// mapping. PSTBASE = the LARG of microword 007771 (TICK-MODEL milestone 6
        /// fact 2), which SINTRAN patches at CS load - so read it back from the
        /// engine's LOADED control store rather than assuming the file's zero.</summary>
        private void DumpDataSegmentTables()
        {
            var cs = _adapter.Cpu.Cs;
            uint Larg(int word) => (uint)(((cs.Mid[word] & 0xFFFF) << 16) | cs.Arg[word]);
            uint pstBase = Larg(0x0FF9);      // 007771B
            uint ctxBase = Larg(0x0FFB);      // 007773B
            TestContext.Out.WriteLine(
                $"----- loader-patched microword constants: 7750B=0x{Larg(0x0FE8):X8} 7751B=0x{Larg(0x0FE9):X8} " +
                $"7763B=0x{Larg(0x0FF3):X8} 7771B(PSTBASE)=0x{pstBase:X8} 7772B=0x{Larg(0x0FFA):X8} " +
                $"7773B(CTXBASE)=0x{ctxBase:X8} -----");

            // The process segment number PS lives in context cell AL#17 (bits 15-0);
            // the walker's sub 012025 reads PST[PS] to find the DIT. Dump the whole
            // context block for process 0 so PS/DOM can be read off it.
            uint ctx0 = ctxBase + 0x100;
            var sb = new StringBuilder($"[ctx block proc0 @0x{ctx0:X6}] ");
            for (int c = 0; c < 64; c++)
            {
                if ((c & 7) == 0) { TestContext.Out.WriteLine(sb.ToString()); sb.Clear(); sb.Append($"  cell {c,2}: "); }
                sb.Append($"{_rec.Peek(ctx0 + (uint)c * 4, 4):X8} ");
            }
            TestContext.Out.WriteLine(sb.ToString());

            // Dump the first 64 PST halfword entries - the walker reads
            // PSTBASE + PSN*2 (16-bit entries, mode in bits 15-14, page in 13-0).
            sb.Clear();
            sb.Append($"[PST @0x{pstBase:X6}] ");
            for (int e = 0; e < 64; e++)
            {
                if ((e & 15) == 0) { TestContext.Out.WriteLine(sb.ToString()); sb.Clear(); sb.Append($"  psn {e,3}: "); }
                sb.Append($"{_rec.Peek(pstBase + (uint)e * 2, 2):X4} ");
            }
            TestContext.Out.WriteLine(sb.ToString());

            // Re-do the failing walk from the last lock episode's LA, printing every
            // level, so the engine's decision can be checked by hand against MPM.
            if (_rec.EpCount == 0) return;
            int slot = (int)((_rec.EpCount - 1) % AccessRecorder.Episodes);
            uint la = _rec.EpLa[slot];
            uint seg = la >> 27;
            uint dom = _rec.EpDomr[slot] & 0xFF;
            TestContext.Out.WriteLine($"----- hand walk of the LAST fault LA 0x{la:X8} (seg {seg}, dom {dom}) -----");
            // The DIT is located through the PST entry of the PROCESS segment (sub
            // 012025). PS is context cell AL#17 bits 15-0; AL#17 = cell index 17
            // in this dump's numbering is NOT guaranteed - print the candidates
            // instead of guessing, and walk from the DIT the walker actually used
            // (recoverable from the trace's [WALK] reads).
            TestContext.Out.WriteLine(
                "  (the walker's own table reads are the [WALK]-marked lines in the tail dump above;" +
                " match them against these tables)");
        }
    }
}
