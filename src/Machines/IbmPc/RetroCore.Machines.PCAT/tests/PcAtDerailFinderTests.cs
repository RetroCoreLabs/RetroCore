//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Diagnostic (Explicit): single-steps the 386 from reset and dumps the CS:IP path
    /// at the moment execution first leaves the BIOS F-segment (CS != 0xF000), to
    /// pinpoint where POST derails into RAM. Run on demand:
    /// <c>dotnet test --filter FullyQualifiedName~PcAtDerailFinder</c>.
    /// </summary>
    [TestFixture]
    public class PcAtDerailFinderTests
    {
        private const string ScratchDir =
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\72b53099-9b94-4e66-b8d8-0aad392ee7b8\scratchpad";

        [Test, Explicit]
        public void Find_where_POST_leaves_the_BIOS_segment()
        {
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            byte resetOp = machine.Bus.ReadMemory(0xFFFF0);
            if (resetOp != 0xEA)
                Assert.Ignore("No system BIOS installed — derail finder skipped.");

            machine.Reset();

            const int ringSize = 64;
            ushort[] csRing = new ushort[ringSize];
            ushort[] ipRing = new ushort[ringSize];
            int ringPos = 0;
            int steps = 0;
            const int maxSteps = 8_000_000;
            bool leftBios = false;

            // Log every write to the INT 19h vector bytes (physical 0x64-0x67) together
            // with the CS:IP doing it. The last write that puts 0x79 into 0x67 (the
            // segment high byte) is the faulty IVT-setup instruction.
            System.Collections.Generic.List<string> ivtWrites = new System.Collections.Generic.List<string>();
            machine.Bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string dev, MemoryAccessType at) =>
            {
                if (isWrite && address >= 0x64 && address <= 0x67)
                {
                    ushort wcs = machine.Cpu80x86.Registers.State.CS;
                    ushort wip = machine.Cpu80x86.Registers.State.IP;
                    ivtWrites.Add($"  write 0x{address:X2} = 0x{value:X2}  by CS:IP≈{wcs:X4}:{wip:X4}");
                    if (ivtWrites.Count > 80) ivtWrites.RemoveAt(0);
                }
            };

            for (; steps < maxSteps; steps++)
            {
                ushort cs = machine.Cpu80x86.Registers.State.CS;
                ushort ip = machine.Cpu80x86.Registers.State.IP;
                csRing[ringPos] = cs;
                ipRing[ringPos] = ip;
                ringPos = (ringPos + 1) % ringSize;

                // Stop at the derail — execution leaving the BIOS F-segment.
                if (cs != 0xF000 && steps > 50)
                {
                    leftBios = true;
                    break;
                }
                machine.Run(1);
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== PC/AT derail finder ===");
            sb.AppendLine($"steps={steps} leftBios={leftBios}");
            sb.AppendLine($"INT 19h vector writes ({ivtWrites.Count}):");
            foreach (string w in ivtWrites) sb.AppendLine(w);
            sb.AppendLine($"final CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4} " +
                          $"linear=0x{machine.Cpu80x86.LinearPC:X6} A20={machine.A20Enabled}");
            sb.AppendLine($"BIOS debug log: {machine.BiosDebugLog.Replace("\n", " | ")}");
            // Dump the relocation destination (segment 0x7989 → 0x79890) — is it the
            // copied BIOS handlers, or empty RAM (copy never populated it)?
            StringBuilder dst = new StringBuilder();
            int nonZero = 0;
            for (uint a = 0x79890; a < 0x79890 + 64; a++)
            {
                byte b = machine.Bus.ReadMemory(a);
                if (b != 0) nonZero++;
                dst.Append(b.ToString("X2")).Append(' ');
            }
            sb.AppendLine($"Relocation dest 0x79890 (nonZero={nonZero}/64): {dst}");
            // Dump the interrupt-vector table entries the BIOS should have installed.
            sb.AppendLine("IVT vectors (CS:IP from physical n*4):");
            int[] vecs = { 0x08, 0x09, 0x10, 0x13, 0x16, 0x19, 0x1C };
            for (int vi = 0; vi < vecs.Length; vi++)
            {
                uint baseAddr = (uint)(vecs[vi] * 4);
                ushort vip = (ushort)(machine.Bus.ReadMemory(baseAddr) | (machine.Bus.ReadMemory(baseAddr + 1) << 8));
                ushort vcs = (ushort)(machine.Bus.ReadMemory(baseAddr + 2) | (machine.Bus.ReadMemory(baseAddr + 3) << 8));
                sb.AppendLine($"  INT {vecs[vi]:X2}h @0x{baseAddr:X3} → {vcs:X4}:{vip:X4}");
            }
            sb.AppendLine("Last CS:IP samples (oldest→newest):");
            for (int i = 0; i < ringSize; i++)
            {
                int idx = (ringPos + i) % ringSize;
                uint lin = ((uint)csRing[idx] << 4) + ipRing[idx];
                sb.AppendLine($"  {csRing[idx]:X4}:{ipRing[idx]:X4}  linear=0x{lin:X6}");
            }

            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-derail.txt"), sb.ToString());
            }
            catch (IOException) { }
            TestContext.Progress.WriteLine(sb.ToString());

            Assert.That(leftBios, Is.True, "execution never left the BIOS segment within the step budget.");
        }
        /// <summary>
        /// Diagnostic (Explicit): the pcat386 Bochs rombios stops at CS:IP 0010:FFD3 in
        /// protected mode right after the build-date banner. Trace every instruction from reset
        /// into a ring buffer (last 400 lines, per-IP loop collapse), stop once the CPU has
        /// reached linear 0xFFD3, and dump: the ring, the code bytes around the
        /// stop, the 32-bit register file, CR0, GDTR/IDTR, the segment bases, and a histogram
        /// of every exception/interrupt vector raised. Writes pcat-386-stall.txt to the scratch
        /// dir. No assertion beyond running.
        /// </summary>
        [Test, Explicit]
        public void Diag_386_where_rombios_stalls()
        {
            DiagWhereBiosStalls(PcAtTestBios.New386(PcAtTestBios.Dtk386), "386");
        }

        /// <summary>
        /// Same diagnostic on the 486 variant — the machine the Bochs rombios (CPUID) belongs to.
        /// </summary>
        [Test, Explicit]
        public void Diag_486_where_rombios_stalls()
        {
            DiagWhereBiosStalls(PcAtTestBios.New486(PcAtTestBios.Bochs), "486");
        }

        /// <summary>Shared body of the stall diagnostics (see <see cref="Diag_386_where_rombios_stalls"/>).</summary>
        private static void DiagWhereBiosStalls(PcAtMachineBase machine, string variant)
        {
            byte resetOp = machine.Bus.ReadMemory(0xFFFF0);
            if (resetOp != 0xEA)
                Assert.Ignore($"No system BIOS installed — {variant} stall diagnostic skipped.");

            int[] vectorHist = new int[256];
            System.Collections.Generic.List<string> vectorLog = new System.Collections.Generic.List<string>();
            RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = (byte v) =>
            {
                vectorHist[v]++;
                if (vectorLog.Count < 64)
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 vs = ref machine.Cpu80x86.Registers.State;
                    vectorLog.Add($"  vector 0x{v:X2} at CS:EIP={vs.CS:X4}:{vs.EIP:X8} (start IP {vs.InstructionStartIp:X4}) CR0={vs.CR0:X8}");
                }
            };

            Ring386Tracer tracer = new Ring386Tracer(machine, ringSize: 400);
            machine.Cpu80x86.Tracer = tracer;
            machine.Cpu80x86.TracingEnabled = true;
            machine.Reset();

            long total = 0;
            // Stop on the first zero-byte fetch in protected mode (derail), on HALT, or when
            // the CPU is stuck: the same linear PC sampled 500 times in a row. The sample
            // stride is a PRIME (1,999) so a short counted loop cannot line up with it — with a
            // stride of 2,000 a 4-instruction `in/cmp/loopne` keyboard-reset wait in the DTK
            // 386 BIOS was sampled at the same instruction every time and reported as a stall
            // 260 k instructions before it exited on its own (2026-09-06). 500 samples at a
            // prime stride is ~1 M instructions at one PC: a fault storm or a jmp-to-self.
            // Budget: 100 M instructions (a real BIOS at 4 M instr/s spends tens of millions
            // in its RAM tests before it reaches anything interesting).
            uint lastPc = 0xFFFFFFFFu;
            int samePc = 0;
            for (int c = 0; c < 50_000; c++)
            {
                total += machine.Run(1_999);
                if (tracer.Derailed) break;
                if (machine.RunState == MachineRunState.Halted) break;
                uint pc = machine.Cpu80x86.LinearPC;
                samePc = pc == lastPc ? samePc + 1 : 0;
                lastPc = pc;
                if (samePc >= 500) break;
            }
            machine.Cpu80x86.TracingEnabled = false;
            machine.Cpu80x86.Tracer = null;
            RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = null;

            ref RetroCore.CPU.Intelx86.CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== pcat{variant} rombios stall diagnostic ===");
            sb.AppendLine($"instr={total} state={machine.RunState} linearPC=0x{machine.Cpu80x86.LinearPC:X8}");
            // The text page tells a "waiting for a key" BIOS apart from a stuck one.
            sb.AppendLine("screen: " + ReadText(machine).Replace('\n', '|'));
            sb.AppendLine($"CS:EIP={s.CS:X4}:{s.EIP:X8} CsBase=0x{s.CsBase:X8} CsLimit=0x{s.CsLimit:X8}");
            sb.AppendLine($"EAX={s.EAX:X8} EBX={s.EBX:X8} ECX={s.ECX:X8} EDX={s.EDX:X8}");
            sb.AppendLine($"ESI={s.ESI:X8} EDI={s.EDI:X8} EBP={s.EBP:X8} ESP={s.ESP:X8}");
            sb.AppendLine($"DS={s.DS:X4}(base {s.DsBase:X8}) ES={s.ES:X4}(base {s.EsBase:X8}) SS={s.SS:X4}(base {s.SsBase:X8}) FS={s.FS:X4} GS={s.GS:X4}");
            sb.AppendLine($"CR0={s.CR0:X8} CR3={s.CR3:X8} Vm={s.Vm} Iopl={s.Iopl} IF={s.IF}");
            sb.AppendLine($"GDTR base=0x{s.GdtrBase:X8} limit=0x{s.GdtrLimit:X4}   IDTR base=0x{s.IdtrBase:X8} limit=0x{s.IdtrLimit:X4}");
            sb.AppendLine($"A20={machine.A20Enabled}");

            // GDT entries (raw 8 bytes each) so a wrong descriptor is visible.
            sb.AppendLine("GDT (raw):");
            for (uint gi = 0; gi <= s.GdtrLimit && gi < 8 * 16; gi += 8)
            {
                StringBuilder e = new StringBuilder();
                for (uint b = 0; b < 8; b++) e.Append(machine.Bus.ReadMemory(s.GdtrBase + gi + b).ToString("X2")).Append(' ');
                sb.AppendLine($"  sel 0x{gi:X4}: {e}");
            }

            // Code bytes around the stall (64 before, 64 after).
            uint lin = s.CsBase + s.EIP;
            sb.AppendLine($"code bytes 0x{lin - 64:X8} .. 0x{lin + 64:X8} (CsBase+EIP is at +64; note LinearPC reports 0x{machine.Cpu80x86.LinearPC:X8}):");
            for (uint row = lin - 64; row < lin + 64; row += 16)
            {
                StringBuilder hex = new StringBuilder();
                for (uint b = 0; b < 16; b++) hex.Append(machine.Bus.ReadMemory(row + b).ToString("X2")).Append(' ');
                sb.AppendLine($"  {row:X8}: {hex}");
            }

            sb.AppendLine("vector histogram (non-zero):");
            for (int v = 0; v < 256; v++)
                if (vectorHist[v] != 0) sb.AppendLine($"  0x{v:X2}: {vectorHist[v]}");
            sb.AppendLine("first vectors raised:");
            for (int i = 0; i < vectorLog.Count; i++) sb.AppendLine(vectorLog[i]);

            sb.AppendLine("BIOS debug log:");
            sb.AppendLine(machine.BiosDebugLog);

            sb.AppendLine("last traced instructions (oldest -> newest, hot loops collapsed):");
            System.Collections.Generic.List<string> lines = tracer.Snapshot();
            for (int i = 0; i < lines.Count; i++) sb.AppendLine(lines[i]);

            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, $"pcat-{variant}-stall.txt"), sb.ToString());
            }
            catch (IOException) { }
            TestContext.Progress.WriteLine(sb.ToString());
        }

        /// <summary>
        /// Diagnostic (Explicit): the pcat486 Bochs rombios reaches its banner and then sits in
        /// a HLT tick-wait at F000:0869 (reads 0040:006C, HLT, loops) with IF=1. Sample every
        /// 1 M instructions: the BIOS tick count at 0040:006C, the CPU Halted/IF flags, the
        /// master PIC debug state, PIT counter-0 mode/reload/value, port-0x21 (IMR) writes and
        /// EOI writes seen on the bus, and the IVT entry for INT 8. Writes pcat-486-hltwait.txt.
        /// </summary>
        /// <summary>
        /// Diagnostic (Explicit): trace the Bochs rombios ATA probe on the 486 with a hard
        /// disk mounted, to find why it logs "int13_harddisk: function 08, unmapped device
        /// for ELDL=80" (it never registered our IDE disk).
        /// </summary>
        /// <remarks>
        /// The probe is exact (bochs/bios/rombios.c ata_detect, github master 2026-09-06):
        /// write the device/head register 0x1F6, then write the scratch pattern
        /// 0x55/0xAA/0xAA/0x55/0x55/0xAA across sector-count 0x1F2 and sector-number 0x1F3,
        /// read both back and require 0x55 / 0xAA. Only then does it reset the channel and
        /// require the ATA signature: sector-count 0x01, sector-number 0x01, cylinder-low
        /// 0x00, cylinder-high 0x00 and a NON-ZERO status at 0x1F7. Any one of those reads
        /// coming back wrong makes the BIOS conclude there is no drive. This dump shows
        /// exactly which read diverges.
        /// </remarks>
        [Test, Explicit]
        public void Diag_486_ata_probe()
        {
            string hardDisks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
            string hdd = Path.Combine(hardDisks, "unittest-hd10.img");
            Assert.That(File.Exists(hdd), Is.True, "The PC-DOS hard disk image unittest-hd10.img must be in the folder " + hardDisks);

            PcAt486Machine machine = PcAtTestBios.New486(PcAtTestBios.Bochs);
            if (machine.Bus.ReadMemory(0xFFFF0) != 0xEA)
                Assert.Ignore("No system BIOS installed — 486 ATA probe diagnostic skipped.");
            Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "failed to mount unittest-hd10.img on IDE unit 0");

            StringBuilder io = new StringBuilder();
            int lines = 0;
            int repeats = 0;
            int dataReads = 0;
            bool verbatim = false;
            string last = string.Empty;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                // Command block 0x1F0-0x1F7 plus the control block at 0x3F6 (alt status /
                // device control). 0x3F7 belongs to the floppy, so it is deliberately out.
                // The 16-bit data port carries 256 words per sector and would swamp the
                // budget, so it is summarised rather than logged line by line.
                // Once the READ SECTORS command (0x20) has been issued, log EVERY access
                // verbatim including the data port — that window is the whole question.
                if (isWrite && port == 0x1F7 && value == 0x20) verbatim = true;
                if (verbatim)
                {
                    if (lines >= 800) return;
                    lines++;
                    io.AppendLine($"{(isWrite ? "W" : "R")} 0x{port:X3} = 0x{value:X2}  {AtaRegisterName(port, isWrite)}");
                    return;
                }

                // The data port is counted, not logged: one sector is 256 words and would
                // swamp the budget. The COUNT is the diagnostic — a host that transfers the
                // wrong number of words leaves DRQ set and the command looks like it failed.
                if (port == 0x1F0) { dataReads++; return; }
                bool ata = (port >= 0x1F0 && port <= 0x1F7) || port == 0x3F6;
                if (!ata || lines >= 800) return;
                if (dataReads > 0)
                {
                    io.AppendLine($"    ... {dataReads} data-port byte accesses at 0x1F0");
                    dataReads = 0;
                    last = string.Empty;
                }
                string line = $"{(isWrite ? "W" : "R")} 0x{port:X3} = 0x{value:X2}  {AtaRegisterName(port, isWrite)}";
                if (line == last) { repeats++; return; }
                if (repeats > 0) { io.AppendLine($"    (x{repeats + 1})"); repeats = 0; }
                last = line;
                lines++;
                io.AppendLine(line);
            };

            machine.Reset();
            long total = 0;
            for (int c = 0; c < 100; c++)
            {
                total += machine.Run(4_000_000);
                if (machine.RunState == MachineRunState.Halted) break;
                if (machine.BiosDebugLog.Contains("Booting from")) break;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== pcat486 ATA probe diagnostic ===");
            sb.AppendLine($"instr={total} state={machine.RunState} atatraced={lines}");
            sb.AppendLine("screen: " + ReadText(machine).Replace('\n', '|'));
            sb.AppendLine("--- BIOS debug log ---");
            sb.AppendLine(machine.BiosDebugLog);
            sb.AppendLine("--- IDE port trace (first 400 accesses) ---");
            sb.Append(io);
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-486-ata-probe.txt"), sb.ToString()); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(sb.ToString());
        }

        /// <summary>Name an IDE command/control-block port, for the probe trace.</summary>
        /// <param name="port">The I/O port.</param>
        /// <param name="isWrite">True for a write cycle (0x1F7 and 0x3F6 differ by direction).</param>
        /// <returns>A short register name.</returns>
        private static string AtaRegisterName(ushort port, bool isWrite)
        {
            switch (port)
            {
                case 0x1F0: return "data";
                case 0x1F1: return isWrite ? "features" : "error";
                case 0x1F2: return "sector-count";
                case 0x1F3: return "sector-number";
                case 0x1F4: return "cylinder-low";
                case 0x1F5: return "cylinder-high";
                case 0x1F6: return "device/head";
                case 0x1F7: return isWrite ? "command" : "status";
                case 0x3F6: return isWrite ? "device-control" : "alt-status";
                default: return "?";
            }
        }

        [Test, Explicit]
        public void Diag_486_hlt_tick_wait()
        {
            PcAt486Machine machine = PcAtTestBios.New486(PcAtTestBios.Bochs);
            byte resetOp = machine.Bus.ReadMemory(0xFFFF0);
            if (resetOp != 0xEA)
                Assert.Ignore("No system BIOS installed — skipped.");

            int imrWrites = 0, eoiWrites = 0, pitCtl = 0;
            byte lastImr = 0xFF;
            System.Collections.Generic.List<string> picLog = new System.Collections.Generic.List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (!isWrite) return;
                if (port == 0x21) { imrWrites++; lastImr = value; if (picLog.Count < 60) picLog.Add($"  OUT 21 <= {value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.EIP:X8}"); }
                else if (port == 0x20) { eoiWrites++; if (picLog.Count < 60) picLog.Add($"  OUT 20 <= {value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.EIP:X8}"); }
                else if (port == 0x43) { pitCtl++; if (picLog.Count < 60) picLog.Add($"  OUT 43 <= {value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.EIP:X8}"); }
            };
            int[] vectorHist = new int[256];
            RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = (byte v) => { vectorHist[v]++; };

            machine.Reset();
            StringBuilder sb = new StringBuilder("=== pcat486 HLT tick-wait diagnostic ===\n");
            long total = 0;
            for (int c = 0; c < 12; c++)
            {
                total += machine.Run(1_000_000);
                ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                uint tick = (uint)(machine.Bus.ReadMemory(0x46C) | (machine.Bus.ReadMemory(0x46D) << 8) | (machine.Bus.ReadMemory(0x46E) << 16) | (machine.Bus.ReadMemory(0x46F) << 24));
                ushort ivt8Ip = (ushort)(machine.Bus.ReadMemory(0x20) | (machine.Bus.ReadMemory(0x21) << 8));
                ushort ivt8Cs = (ushort)(machine.Bus.ReadMemory(0x22) | (machine.Bus.ReadMemory(0x23) << 8));
                sb.AppendLine($"@{total,9}: CS:EIP={st.CS:X4}:{st.EIP:X8} halted={st.Halted} IF={st.IF} state={machine.RunState} tick40:6C={tick} IVT8={ivt8Cs:X4}:{ivt8Ip:X4} IMR(last out21)={lastImr:X2} imrW={imrWrites} eoiW={eoiWrites} pitCtlW={pitCtl} " +
                              $"pit0 mode={machine.Pit.GetCounterModeNumber(0)} reload={machine.Pit.GetCounterReload(0)} value={machine.Pit.GetCounterValue(0)} A20={machine.A20Enabled}");
                sb.AppendLine("  masterPIC: " + machine.MasterPic.GetDebugState().Replace("\n", " | "));
            }
            RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = null;
            sb.AppendLine("vector histogram (non-zero):");
            for (int v = 0; v < 256; v++) if (vectorHist[v] != 0) sb.AppendLine($"  0x{v:X2}: {vectorHist[v]}");
            sb.AppendLine("PIC/PIT control writes (first 60):");
            for (int i = 0; i < picLog.Count; i++) sb.AppendLine(picLog[i]);
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-486-hltwait.txt"), sb.ToString()); } catch (IOException) { }
            TestContext.Progress.WriteLine(sb.ToString());
        }

        /// <summary>
        /// Ring-buffer instruction tracer for <see cref="Diag_386_where_rombios_stalls"/>.
        /// Records mode, CS:EIP, CPL, the first 8 code bytes and the 32-bit registers on
        /// the BeforeExecution edge; caps how often one CS:EIP is logged so hot loops do
        /// not flood the ring.
        /// </summary>
        internal sealed class Ring386Tracer : RetroCore.CPU.Base.ICpuTracer
        {
            private readonly PcAtMachineBase _machine;
            private readonly string[] _ring;
            private int _pos;
            private int _count;
            private readonly System.Collections.Generic.Dictionary<uint, int> _ipVisits = new System.Collections.Generic.Dictionary<uint, int>();
            private const int PerIpCap = 8;

            /// <summary>True once an instruction fetched as all-zero bytes was seen (execution ran off into empty memory).</summary>
            public bool Derailed { get; private set; }

            public Ring386Tracer(PcAtMachineBase machine, int ringSize)
            {
                _machine = machine;
                _ring = new string[ringSize];
            }

            /// <summary>Copy of the ring in oldest-to-newest order.</summary>
            public System.Collections.Generic.List<string> Snapshot()
            {
                System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>(_count);
                int n = _count < _ring.Length ? _count : _ring.Length;
                int start = _count < _ring.Length ? 0 : _pos;
                for (int i = 0; i < n; i++) list.Add(_ring[(start + i) % _ring.Length]);
                return list;
            }

            public void Trace(in RetroCore.CPU.Base.CpuTraceEvent evt, RetroCore.CPU.Base.CpuTraceStage stage, StringBuilder output)
            {
                if (stage != RetroCore.CPU.Base.CpuTraceStage.BeforeExecution) return;
                if (Derailed) return;
                ref RetroCore.CPU.Intelx86.CpuState8086 s = ref _machine.Cpu80x86.Registers.State;
                bool pe = (s.CR0 & 1u) != 0;
                string mode = s.Vm ? "V86 " : (pe ? "PROT" : "REAL");
                // The trace fires after the opcode fetch; InstructionStartIp holds the real
                // start offset (16-bit; the upper EIP half is taken from EIP).
                uint startEip = (s.EIP & 0xFFFF0000u) | s.InstructionStartIp;
                uint key = ((uint)s.CS << 16) ^ startEip;
                _ipVisits.TryGetValue(key, out int seen);
                _ipVisits[key] = seen + 1;
                if (seen >= PerIpCap) return;

                uint lin = s.CsBase + startEip;
                StringBuilder bytes = new StringBuilder();
                uint zeroSum = 0;
                for (uint b = 0; b < 8; b++) { byte cb = _machine.Bus.ReadMemory(lin + b); zeroSum += cb; bytes.Append(cb.ToString("X2")).Append(' '); }
                // Eight zero bytes are never real BIOS code in any mode (a BIOS does not run
                // `add [bx+si],al` chains); the first such fetch marks the derail.
                if (zeroSum == 0) Derailed = true;   // keep this line, then stop
                string line = $"{mode} {s.CS:X4}:{startEip:X8} lin={lin:X8} CPL{s.CS & 3} [{bytes}] EAX={s.EAX:X8} EBX={s.EBX:X8} ECX={s.ECX:X8} EDX={s.EDX:X8} ESI={s.ESI:X8} EDI={s.EDI:X8} EBP={s.EBP:X8} ESP={s.ESP:X8} DS={s.DS:X4} ES={s.ES:X4} SS={s.SS:X4} CR0={s.CR0:X8}{(s.IF ? " IF" : "")}";
                _ring[_pos] = line;
                _pos = (_pos + 1) % _ring.Length;
                _count++;
            }
        }
        /// <summary>
        /// Diagnostic (Explicit): sweep the real 64 KB 386 BIOS images from the 86Box ROM
        /// library on pcat386 with the PC-DOS 3.30 floppy in A:, and report how far each one
        /// gets — run state, CS:EIP, last POST code (port 0x80), whether the boot sector landed
        /// at 0x7C00, and the first visible screen text. Same shape as the 286 sweep. Writes
        /// pcat-386-bios-sweep.txt to the scratch dir. No assertion beyond running.
        /// </summary>
        [Test, Explicit]
        public void Sweep_386_real_bioses()
        {
            string[] floppyCandidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\Media\Disks\pcdos330.img",
            };
            string? img = null;
            for (int i = 0; i < floppyCandidates.Length; i++)
                if (File.Exists(floppyCandidates[i])) { img = floppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");
            byte[] floppy = File.ReadAllBytes(img!);

            string lib = @"C:\Utils\86Box-Windows-64\roms\machines";
            string[][] candidates =
            {
                new[] { "Bochs-rombios",   @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\BIOS-bochs-latest.rom" },
                new[] { "ACC386",          lib + @"\acc386\acc386.BIN" },
                new[] { "ASUS-ISA-386C",   lib + @"\asus386\ASUS_ISA-386C_BIOS.bin" },
                new[] { "DTK386",          lib + @"\dtk386\3cto001.bin" },
                new[] { "Award386SX-OPTi", lib + @"\awardsx\Unknown 386SX OPTi291 - Award (original).BIN" },
            };

            StringBuilder report = new StringBuilder("=== pcat386 real-BIOS boot sweep (PC-DOS 3.30 floppy) ===\n");
            for (int b = 0; b < candidates.Length; b++)
            {
                string name = candidates[b][0], rom = candidates[b][1];
                if (!File.Exists(rom)) { report.AppendLine($"{name,-16}: ROM missing ({rom})"); continue; }

                PcAt386Machine machine;
                try { machine = PcAtTestBios.New386(rom); }
                catch (System.Exception ex) { report.AppendLine($"{name,-16}: ctor threw {ex.GetType().Name}: {ex.Message}"); continue; }

                byte lastPost = 0; int postWrites = 0; bool dosFlag = false;
                machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
                { if (port == 0x0080 && isWrite) { lastPost = value; postWrites++; } };

                machine.MountFloppy(0, floppy, "pcdos330.img");
                machine.Reset();
                string screen = string.Empty;
                long total = 0;
                for (int c = 0; c < 40; c++)   // up to 80M instructions
                {
                    total += machine.Run(2_000_000);
                    screen = ReadText(machine);
                    if (screen.Contains("Current date") || screen.Contains("Enter new date") ||
                        screen.Contains("COMMAND") || screen.Contains("A>") || screen.Contains("A:\\"))
                    { dosFlag = true; break; }
                    if (machine.RunState == MachineRunState.Halted) break;
                }
                ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                byte jmp = machine.Bus.ReadMemory(0x7C00);
                string flat = screen.Replace("\n", " ");
                while (flat.Contains("  ")) flat = flat.Replace("  ", " ");
                string visible = flat.Trim();
                if (visible.Length > 160) visible = visible.Substring(0, 160);
                report.AppendLine($"{name,-16}: {(dosFlag ? "*** DOS ***" : machine.RunState.ToString()),-12} instr={total} CS:EIP={st.CS:X4}:{st.EIP:X8} CR0={st.CR0:X8} lastPOST=0x{lastPost:X2}({postWrites}) bootsig@7C00={jmp:X2} log=\"{machine.BiosDebugLog.Replace("\n", " ").Trim()}\" screen=\"{visible}\"");
            }

            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-386-bios-sweep.txt"), report.ToString()); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(report.ToString());
        }

        /// <summary>
        /// Diagnostic (Explicit): run the real DTK 386 BIOS (86Box <c>dtk386\3cto001.bin</c>) on
        /// pcat386 and log EVERY access to the PIT (0x40-0x43), port 0x61 (speaker/refresh) and
        /// the CMOS pair 0x70/0x71 — direction, value, CS:IP, instruction number — together with
        /// the live PIT state after each access (counter value, mode number, reload). Runs until
        /// the CPU halts ("8254 ERROR" halt) or 2 M instructions. Writes pcat-386-dtk-pit.txt to
        /// the scratch dir. The roms.override.json is deleted right after construction so a
        /// parallel run of the default BIOS never picks it up. No assertion beyond running.
        /// </summary>
        [Test, Explicit]
        public void Trace_386_dtk_pit_accesses()
        {
            string rom = @"C:\Utils\86Box-Windows-64\roms\machines\dtk386\3cto001.bin";
            if (!File.Exists(rom)) Assert.Ignore("DTK386 ROM missing: " + rom);

            string[] floppyCandidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\Media\Disks\pcdos330.img",
            };
            byte[]? floppy = null;
            for (int i = 0; i < floppyCandidates.Length; i++)
                if (File.Exists(floppyCandidates[i])) { floppy = File.ReadAllBytes(floppyCandidates[i]); break; }

            PcAt386Machine machine = PcAtTestBios.New386(rom);

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== DTK386 PIT / port-61 / CMOS access trace (pcat386) ===");
            log.AppendLine("instr      dir port val  CS:IP      | c0=val/mode/reload c1=... c2=... | POST");
            long instr = 0;
            byte lastPost = 0;
            int lines = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port == 0x0080 && isWrite) { lastPost = value; return; }
                bool interesting = (port >= 0x40 && port <= 0x43) || port == 0x61 || port == 0x70 || port == 0x71;
                if (!interesting) return;
                if (lines++ > 20000) return;
                ref RetroCore.CPU.Intelx86.CpuState8086 s = ref machine.Cpu80x86.Registers.State;
                RetroCore.Chips.Intel.PIT.I8253 pit = machine.Pit;
                log.Append($"{instr,-10} {(isWrite ? "OUT" : "IN "),-3} {port:X2}   {value:X2}   {s.CS:X4}:{s.IP:X4}  | ");
                for (int c = 0; c < 3; c++)
                    log.Append($"c{c}={pit.GetCounterValue(c):X4}/m{pit.GetCounterModeNumber(c)}/r{pit.GetCounterReload(c):X}  ");
                log.AppendLine($"| POST={lastPost:X2}");
            };

            if (floppy != null) machine.MountFloppy(0, floppy, "pcdos330.img");
            machine.Reset();
            const long maxInstr = 2_000_000;
            while (instr < maxInstr)
            {
                machine.Run(1);
                instr++;
                if (machine.RunState == MachineRunState.Halted) break;
            }

            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            string screen = ReadText(machine).Replace("\n", " ");
            while (screen.Contains("  ")) screen = screen.Replace("  ", " ");
            log.AppendLine($"END: state={machine.RunState} instr={instr} CS:EIP={st.CS:X4}:{st.EIP:X8} CR0={st.CR0:X8} EAX={st.EAX:X8} EBX={st.EBX:X8} ECX={st.ECX:X8} EDX={st.EDX:X8} lastPOST={lastPost:X2} screen=\"{screen.Trim()}\"");

            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-386-dtk-pit.txt"), log.ToString()); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(log.ToString());
        }

        /// <summary>Read the 80x25 text page at 0xB8000 as plain text.</summary>
        private static string ReadText(PcAtMachineBase machine)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
