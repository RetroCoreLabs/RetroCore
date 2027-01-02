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
using RetroCore.Abstractions.Cpu;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Investigation tools used to find the Sun-2 SunOS boot and reset faults. Not regression
    /// checks; the regression tests are Sun2SunosDiskBootTests and Sun2_120BootTests.
    /// </summary>
    /// <remarks>
    /// Settings come from environment variables: SUN2_DISK (disk image, mounted read-only on
    /// SCSI target 0), SUN2_OUT (output folder), SUN2_BUDGET / SUN2_AFTER (instruction window),
    /// SUN2_STOP_PC / SUN2_HIT / SUN2_RING (stop point and PC history) and SUN2_DIS (ranges to
    /// disassemble from the dumps).
    /// </remarks>
    [TestFixture]
    [Explicit("Investigation tools: they write logs and dumps to SUN2_OUT and need a SunOS disk image in SUN2_DISK.")]
    public class Sun2DiskBootDiagTests
    {
        private static string OutDir => Environment.GetEnvironmentVariable("SUN2_OUT") ?? Path.GetTempPath();

        [Test]
        public void TraceDiskBoot()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "400000000");

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: true), Is.True);

            StringBuilder log = new StringBuilder();
            const int Ring = 4096;
            uint[] pcs = new uint[Ring];
            long ringPos = 0;
            bool leftProm = false;
            long executed = 0;
            int exceptionsLogged = 0;
            HashSet<uint> seen = new HashSet<uint>();

            machine.Cpu68010.ExceptionEntered += (pcAtEntry, handlerPc, vec, fault) =>
            {
                if (!leftProm) return;
                if (vec == 31) return;
                if (exceptionsLogged++ < 2000)
                {
                    log.AppendLine($"[{executed}] EXC vec={vec} pc={pcAtEntry:X6} handler={handlerPc:X6} fault={fault:X6} ctxS={machine.Mmu.ContextSystem} ctxU={machine.Mmu.ContextUser}");
                }
            };

            while (executed < budget)
            {
                uint pc = machine.Cpu68010.State.PC & 0xFFFFFF;
                pcs[ringPos++ % Ring] = pc;
                bool inProm = pc >= 0xEF0000 && pc < 0xF00000;
                if (!inProm && !leftProm && !machine.SystemEnable.BootState && executed > 25_000_000)
                {
                    // first time code runs outside the PROM after POST: the loaded boot program
                    leftProm = true;
                    log.AppendLine($"[{executed}] left PROM at pc={pc:X6}");
                }
                machine.Run(1);
                executed++;
                uint npc = machine.Cpu68010.State.PC & 0xFFFFFF;
                bool nInProm = npc >= 0xEF0000 && npc < 0xF00000;
                if (leftProm && !inProm && nInProm && seen.Add(pc) && seen.Count < 300)
                {
                    log.AppendLine($"[{executed}] into PROM {pc:X6} -> {npc:X6} ctxS={machine.Mmu.ContextSystem} boot={machine.SystemEnable.BootState}");
                }
                if (executed % 250_000_000 == 0)
                {
                    DumpFramebuffer(machine, Path.Combine(OutDir, $"sun2-fb-{executed / 1_000_000}M.raw"));
                }
            }

            log.AppendLine("Last PCs:");
            for (long i = ringPos - 400; i < ringPos; i++)
            {
                if (i < 0) continue;
                log.AppendLine($"  {pcs[i % Ring]:X6}");
            }

            File.WriteAllText(Path.Combine(OutDir, "sun2-diskboot.log"), log.ToString());
            DumpFramebuffer(machine, Path.Combine(OutDir, "sun2-fb.raw"));
        }

        /// <summary>
        /// Run to the first time PC equals SUN2_STOP_PC after SUN2_AFTER instructions, then dump
        /// the last SUN2_RING PCs (with D0/D1/A0/SP), the registers and virtual memory.
        /// </summary>
        [Test]
        public void StopAtPc()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            uint stopPc = Convert.ToUInt32(Environment.GetEnvironmentVariable("SUN2_STOP_PC") ?? "EFAA64", 16);
            long after = long.Parse(Environment.GetEnvironmentVariable("SUN2_AFTER") ?? "539000000");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "800000000");
            int ring = int.Parse(Environment.GetEnvironmentVariable("SUN2_RING") ?? "20000");
            int hit = int.Parse(Environment.GetEnvironmentVariable("SUN2_HIT") ?? "1");

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: true), Is.True);

            uint[] pcs = new uint[ring];
            uint[] d0 = new uint[ring];
            uint[] a0 = new uint[ring];
            uint[] sp = new uint[ring];
            long pos = 0;
            long executed = 0;
            int hits = 0;
            while (executed < budget)
            {
                ref var st = ref machine.Cpu68010.State;
                uint pc = st.PC & 0xFFFFFF;
                if (executed >= after)
                {
                    int i = (int)(pos % ring);
                    pcs[i] = pc; d0[i] = st.D0; a0[i] = st.A0; sp[i] = st.SSP;
                    pos++;
                    if (pc == stopPc && ++hits >= hit) break;
                }
                machine.Run(1);
                executed++;
            }

            StringBuilder log = new StringBuilder();
            log.AppendLine($"stopped at {executed}, pc={machine.Cpu68010.State.PC:X6} hits={hits}");
            ref var s = ref machine.Cpu68010.State;
            log.AppendLine($"D0-7={s.D0:X8} {s.D1:X8} {s.D2:X8} {s.D3:X8} {s.D4:X8} {s.D5:X8} {s.D6:X8} {s.D7:X8}");
            log.AppendLine($"A0-6={s.A0:X8} {s.A1:X8} {s.A2:X8} {s.A3:X8} {s.A4:X8} {s.A5:X8} {s.A6:X8} SSP={s.SSP:X8} USP={s.USP:X8}");
            log.AppendLine($"ctxS={machine.Mmu.ContextSystem} ctxU={machine.Mmu.ContextUser}");
            for (long i = Math.Max(0, pos - ring); i < pos; i++)
            {
                int k = (int)(i % ring);
                log.AppendLine($"{pcs[k]:X6} d0={d0[k]:X8} a0={a0[k]:X8} sp={sp[k]:X8}");
            }
            File.WriteAllText(Path.Combine(OutDir, "sun2-stop.log"), log.ToString());

            // Virtual memory 0..0x100000 (kernel) and the PROM at 0xEF0000, through the MMU.
            DumpVirtual(machine, 0, 0x100000, Path.Combine(OutDir, "sun2-va-000000.bin"));
            DumpVirtual(machine, 0xEF0000, 0x10000, Path.Combine(OutDir, "sun2-va-EF0000.bin"));
            DumpFramebuffer(machine, Path.Combine(OutDir, "sun2-fb-stop.raw"));
        }

        /// <summary>Log every crossing between kernel code and PROM code from SUN2_AFTER to SUN2_BUDGET.</summary>
        [Test]
        public void PromCrossings()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long after = long.Parse(Environment.GetEnvironmentVariable("SUN2_AFTER") ?? "539000000");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "600000000");

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: true), Is.True);
            StringBuilder log = new StringBuilder();
            long executed = 0;
            machine.Cpu68010.ExceptionEntered += (pcAtEntry, handlerPc, vec, fault) =>
            {
                if (executed >= after && vec == 32) { var s = machine.Cpu68010.State; log.AppendLine($"[{executed}] SYSCALL d0={s.D0} pc={pcAtEntry:X6} a0={s.A0:X8} usp={s.USP:X6} args=[{ReadLong(machine, s.USP + 4):X8} {ReadLong(machine, s.USP + 8):X8} {ReadLong(machine, s.USP + 12):X8}]"); return; }
                if (executed >= after && vec != 31 && vec != 30)
                    log.AppendLine($"[{executed}] EXC vec={vec} pc={pcAtEntry:X6} handler={handlerPc:X6} fault={fault:X6}");
            };
            StringBuilder serA = new StringBuilder(); StringBuilder serB = new StringBuilder(); StringBuilder kbd = new StringBuilder(); int serIrq = 0, kbdIrq = 0;
            machine.SccSerial.OnChannelATransmit += b => { if (executed >= after) serA.Append((char)b); };
            machine.SccSerial.OnChannelBTransmit += b => { if (executed >= after) serB.Append((char)b); };
            machine.SccKeyboardMouse.OnChannelATransmit += b => { if (executed >= after) kbd.Append(((int)b).ToString("X2")).Append(" "); };
            machine.SccSerial.OnInterruptChanged += s => { if (s && executed >= after) serIrq++; };
            machine.SccKeyboardMouse.OnInterruptChanged += s => { if (s && executed >= after) kbdIrq++; };
            while (executed < budget)
            {
                ref var st = ref machine.Cpu68010.State;
                uint pc = st.PC & 0xFFFFFF;
                machine.Run(1);
                executed++;
                if (executed < after) continue;
                uint npc = st.PC & 0xFFFFFF;
                bool a = pc >= 0xEF0000 && pc < 0xF00000;
                bool b = npc >= 0xEF0000 && npc < 0xF00000;
                if (a != b && pc != 0x0043FC && npc != 0x0043D0)
                {
                    uint s0 = ReadLong(machine, st.SSP), s1 = ReadLong(machine, st.SSP + 4), s2 = ReadLong(machine, st.SSP + 8);
                    log.AppendLine($"[{executed}] {pc:X6} -> {npc:X6} d0={st.D0:X8} d1={st.D1:X8} a0={st.A0:X8} a1={st.A1:X8} ssp={st.SSP:X6} [{s0:X8} {s1:X8} {s2:X8}]");
                }
            }
            for (uint va = 0xEC0000; va < 0xEE0000; va += 0x2000) { bool ok = machine.Mmu.TestAddress(va, AccessKind.Write, 5, out uint pa, out int sp, out _); log.AppendLine($"MAP {va:X6} ok={ok} space={sp} pa={pa:X6}"); }
            log.AppendLine($"BW2 CSR={machine.BwTwo.ReadByte(machine.BwTwo.StartAddress):X2}{machine.BwTwo.ReadByte(machine.BwTwo.StartAddress + 1):X2} at {machine.BwTwo.StartAddress:X6}");
            log.AppendLine($"serA=[{serA}] serB=[{serB}] kbdTx=[{kbd}] serIrq={serIrq} kbdIrq={kbdIrq}");
            File.WriteAllText(Path.Combine(OutDir, "sun2-cross.log"), log.ToString());
            DumpVirtual(machine, 0, 0x100000, Path.Combine(OutDir, "sun2-va-000000.bin"));
            DumpVirtual(machine, 0xEF0000, 0x10000, Path.Combine(OutDir, "sun2-va-EF0000.bin"));
        }

        private sealed class BusLog : RetroCore.Buses.SCSI.IScsiBusMonitor
        {
            public readonly StringBuilder Text = new StringBuilder();
            public Func<long> Now = () => 0;
            public Func<string> Where = () => "";
            public bool On;
            private uint _phase = 99;
            private int _count;
            private readonly StringBuilder _bytes = new StringBuilder();

            public void OnBusEdge(RetroCore.Buses.SCSI.SCSIControl previous, RetroCore.Buses.SCSI.SCSIControl current, byte data)
            {
                if (!On) return;
                var c = current; var p = previous;
                if ((c & RetroCore.Buses.SCSI.SCSIControl.Select) != 0 && (p & RetroCore.Buses.SCSI.SCSIControl.Select) == 0)
                {
                    Flush();
                    Text.AppendLine($"[{Now()}] SEL data={data:X2} ctl={(int)c:X3} {Where()}");
                }
                if ((c & RetroCore.Buses.SCSI.SCSIControl.Reset) != 0 && (p & RetroCore.Buses.SCSI.SCSIControl.Reset) == 0)
                {
                    Flush();
                    Text.AppendLine($"[{Now()}] RST {Where()}");
                }
                if ((c & RetroCore.Buses.SCSI.SCSIControl.Busy) == 0 && (p & RetroCore.Buses.SCSI.SCSIControl.Busy) != 0)
                {
                    Flush();
                    Text.AppendLine($"[{Now()}] BUS FREE");
                }
                uint ph = (uint)c & 7u;
                bool bsy = (c & RetroCore.Buses.SCSI.SCSIControl.Busy) != 0;
                if (bsy && ph != _phase) { Flush(); _phase = ph; }
                bool ackRise = (c & RetroCore.Buses.SCSI.SCSIControl.Acknowledge) != 0 && (p & RetroCore.Buses.SCSI.SCSIControl.Acknowledge) == 0;
                if (bsy && ackRise)
                {
                    _count++;
                    if (_bytes.Length < 3 * 24) _bytes.Append(data.ToString("X2")).Append(' ');
                }
            }

            public void Flush()
            {
                if (_count > 0)
                {
                    string[] names = { "DATA OUT", "DATA IN", "COMMAND", "STATUS", "?4", "?5", "MSG OUT", "MSG IN" };
                    Text.AppendLine($"   {names[_phase & 7]} n={_count}: {_bytes}");
                }
                _count = 0; _bytes.Clear(); _phase = 99;
            }
        }

        /// <summary>SCSI bus summary from SUN2_AFTER to SUN2_BUDGET.</summary>
        [Test]
        public void ScsiTrace()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long after = long.Parse(Environment.GetEnvironmentVariable("SUN2_AFTER") ?? "539000000");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "560000000");
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: true), Is.True);
            long executed = 0;
            BusLog bl = new BusLog { Now = () => executed, Where = () => $"ppc={machine.Cpu68010.State.PPC:X6} pc={machine.Cpu68010.State.PC:X6}" };
            machine.Scsi!.Bus.AttachMonitor(bl);
            machine.Scsi.OnInterrupt += a => { if (bl.On) bl.Text.AppendLine($"[{executed}] SCSI IRQ {a} pend={machine.Cpu68010.PendingInterruptLevel}"); };
            machine.Stc.OnInterruptTimer += (s, id) => { if (bl.On && executed > 549000000) bl.Text.AppendLine($"[{executed}] STC timer{id} {s} ppc={machine.Cpu68010.State.PPC:X6}"); };
            machine.Cpu68010.ExceptionEntered += (p, h, v, f) => { if (bl.On && executed > 549000000) bl.Text.AppendLine($"[{executed}] EXC {v} pc={p:X6} h={h:X6}"); };
            object regs = typeof(RetroCore.Chips.Sun.SCSI.Sun2SCSIBoard)
                .GetField("_regs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(machine.Scsi)!;
            System.Reflection.MemberInfo[] icrM = regs.GetType().GetMember("icr", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Func<string> readIcr = () =>
            {
                object? v = icrM[0] is System.Reflection.FieldInfo fi ? fi.GetValue(regs) : ((System.Reflection.PropertyInfo)icrM[0]).GetValue(regs);
                return Convert.ToInt32(v).ToString("X4");
            };
            string lastIcr = "";
            while (executed < budget)
            {
                if (executed >= after)
                {
                    string icr = readIcr();
                    if (icr != lastIcr)
                    {
                        bl.Text.AppendLine($"[{executed}] icr={icr} ppc={machine.Cpu68010.State.PPC:X6}");
                        lastIcr = icr;
                    }
                }
                bl.On = executed >= after;
                int step = executed >= after ? 1 : 1000;
                machine.Run(step);
                executed += step;
            }
            bl.Flush();
            File.WriteAllText(Path.Combine(OutDir, "sun2-scsi.log"), bl.Text.ToString());
        }

        private static uint ReadLong(Sun2Machine machine, uint va)
        {
            uint v = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 5, out uint pa, out int space, out _)) return 0xDEADDEAD;
                try { v = (v << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space); }
                catch (Exception) { return 0xDEADDEAD; }
            }
            return v;
        }

        /// <summary>Boot to banner, Reset(), and report where the PROM goes.</summary>
        [Test]
        public void ResetDiag()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            for (int i = 0; i < 400; i++) machine.Run(100_000);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"before reset: boot={machine.SystemEnable.BootState} vram={machine.BwTwo.CountNonZeroVramBytes()} pc={machine.Cpu68010.State.PC:X6}");
            machine.Reset();
            sb.AppendLine($"after reset: boot={machine.SystemEnable.BootState} pc={machine.Cpu68010.State.PC:X6} ssp={machine.Cpu68010.State.SSP:X6}");
            machine.Cpu68010.ExceptionEntered += (p, h, v, f) => { if (v != 31 && sb.Length < 20000) sb.AppendLine($"EXC {v} pc={p:X6} h={h:X6} f={f:X6}"); };
            Dictionary<uint, long> hist = new Dictionary<uint, long>();
            for (int i = 0; i < 40_000_000; i++)
            {
                uint page = machine.Cpu68010.State.PC & 0xFFFF00;
                hist.TryGetValue(page, out long n);
                hist[page] = n + 1;
                machine.Run(1);
                if (i % 5_000_000 == 0) sb.AppendLine($"[{i}] boot={machine.SystemEnable.BootState} vram={machine.BwTwo.CountNonZeroVramBytes()} pc={machine.Cpu68010.State.PC:X6} diag={machine.DiagRegister}");
            }
            List<uint> keys = new List<uint>(hist.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++) if (hist[keys[i]] > 100000) sb.AppendLine($"{keys[i]:X6} {hist[keys[i]]}");
            File.WriteAllText(Path.Combine(OutDir, "sun2-reset.log"), sb.ToString());
            DumpFramebuffer(machine, Path.Combine(OutDir, "sun2-fb-reset.raw"));
        }

        /// <summary>Step a cold-reset machine and a warm-reset machine side by side; report the first PC divergence.</summary>
        [Test]
        public void ResetDivergence()
        {
            Sun2Machine a = Sun2TestFixtureFactory.Create("120");
            Sun2Machine b = Sun2TestFixtureFactory.Create("120");
            a.Reset(); b.Reset();
            for (int i = 0; i < 400; i++) { a.Run(100_000); b.Run(100_000); }
            a.ColdReset();
            b.Reset();
            StringBuilder sb = new StringBuilder();
            uint[] ring = new uint[64];
            for (long i = 0; i < 40_000_000; i++)
            {
                uint pa = a.Cpu68010.State.PC, pb = b.Cpu68010.State.PC;
                ring[i % 64] = pa;
                if (pa != pb)
                {
                    sb.AppendLine($"diverge at {i}: cold pc={pa:X6} warm pc={pb:X6}");
                    ref var sa = ref a.Cpu68010.State; ref var sbb = ref b.Cpu68010.State;
                    sb.AppendLine($"cold D0-3={sa.D0:X8} {sa.D1:X8} {sa.D2:X8} {sa.D3:X8} A0-1={sa.A0:X8} {sa.A1:X8} SSP={sa.SSP:X8}");
                    sb.AppendLine($"warm D0-3={sbb.D0:X8} {sbb.D1:X8} {sbb.D2:X8} {sbb.D3:X8} A0-1={sbb.A0:X8} {sbb.A1:X8} SSP={sbb.SSP:X8}");
                    for (long k = Math.Max(0, i - 63); k <= i; k++) sb.AppendLine($"  {ring[k % 64]:X6}");
                    b.Cpu68010.ExceptionEntered += (p, h, v, f) => sb.AppendLine($"  EXC {v} pc={p:X6} h={h:X6} f={f:X6} busErr={b.BusErrorRegister.Value:X2}");
                    for (int k = 0; k < 400; k++) { bool okT = b.Mmu.TestAddress(0x17C0, RetroCore.Abstractions.Cpu.AccessKind.Read, 5, out uint tpa, out int tsp, out _); sb.AppendLine($"  warm {b.Cpu68010.State.PC:X6} halt={b.Cpu68010.State.HaltedFlag} map17C0={okT}/{tsp}/{tpa:X6} ctx={b.Mmu.ContextSystem} boot={b.SystemEnable.BootState} d0={b.Cpu68010.State.D0:X8} a7={b.Cpu68010.State.SSP:X6}"); b.Run(1); }
                    break;
                }
                a.Run(1); b.Run(1);
            }
            File.WriteAllText(Path.Combine(OutDir, "sun2-diverge.log"), sb.ToString());
        }

        /// <summary>PC histogram (by 256-byte page) from SUN2_AFTER to SUN2_BUDGET.</summary>
        [Test]
        public void PcHistogram()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long after = long.Parse(Environment.GetEnvironmentVariable("SUN2_AFTER") ?? "870000000");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "1000000000");
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: true), Is.True);
            Dictionary<uint, long> hist = new Dictionary<uint, long>();
            long executed = 0;
            while (executed < after) { machine.Run(10000); executed += 10000; }
            while (executed < budget)
            {
                uint page = (machine.Cpu68010.State.PC & 0xFFFFFF) & ~0xFFu;
                hist.TryGetValue(page, out long n);
                hist[page] = n + 1;
                machine.Run(1);
                executed++;
            }
            StringBuilder sb = new StringBuilder();
            List<uint> keys = new List<uint>(hist.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++) sb.AppendLine($"{keys[i]:X6} {hist[keys[i]]}");
            File.WriteAllText(Path.Combine(OutDir, "sun2-hist.log"), sb.ToString());
            DumpFramebuffer(machine, Path.Combine(OutDir, "sun2-fb.raw"));
        }

        /// <summary>Disassemble SUN2_DIS ranges ("start-end,start-end") from the dumps in SUN2_OUT.</summary>
        [Test]
        public void Disassemble()
        {
            string? spec = Environment.GetEnvironmentVariable("SUN2_DIS");
            if (string.IsNullOrEmpty(spec)) Assert.Ignore("SUN2_DIS not set");
            byte[] low = File.ReadAllBytes(Path.Combine(OutDir, "sun2-va-000000.bin"));
            byte[] prom = File.ReadAllBytes(Path.Combine(OutDir, "sun2-va-EF0000.bin"));
            RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.MachineBuilder()
                .WithCpuType(RetroCore.SystemBus.CpuArchitecture.MC68000)
                .Memory()
                    .Ram(0, (uint)low.Length - 1, low, "low")
                    .Ram(0xEF0000, 0xEF0000 + (uint)prom.Length - 1, prom, "prom")
                .Build();
            RetroCore.CPU.MC68K.MC68KDisassembler dis =
                new RetroCore.CPU.MC68K.MC68KDisassembler(new RetroCore.CPU.MC68K.MC68KCpu(bus, RetroCore.CPU.MC68K.CpuLevel.M68010), RetroCore.CPU.MC68K.CpuLevel.M68010);
            StringBuilder sb = new StringBuilder();
            string[] ranges = spec!.Split(',');
            for (int r = 0; r < ranges.Length; r++)
            {
                string[] se = ranges[r].Split('-');
                uint start = Convert.ToUInt32(se[0], 16);
                uint end = Convert.ToUInt32(se[1], 16);
                Dictionary<uint, string> d = dis.Disassemble(start, end);
                List<uint> keys = new List<uint>(d.Keys);
                keys.Sort();
                for (int i = 0; i < keys.Count; i++) sb.AppendLine($"{keys[i]:X6}: {d[keys[i]]}");
                sb.AppendLine();
            }
            File.WriteAllText(Path.Combine(OutDir, "sun2-dis.txt"), sb.ToString());
        }

        private static void DumpVirtual(Sun2Machine machine, uint start, int length, string path)
        {
            byte[] buf = new byte[length];
            for (int i = 0; i < length; i++)
            {
                uint va = start + (uint)i;
                bool ok = machine.Mmu.TestAddress(va, AccessKind.Read, 5, out uint pa, out int space, out _);
                if (va >= 0xEF0000)
                {
                    // boot state is off; the PROM is reached through the OBIO alias the translator applies
                    ok = machine.Cpu68010.State.Translator!.TestAddress(va, AccessKind.Read, 6, out pa, out space, out _);
                }
                try { buf[i] = ok ? machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space) : (byte)0xEE; }
                catch (Exception) { buf[i] = 0xEE; }
            }
            File.WriteAllBytes(path, buf);
        }

        private static void DumpFramebuffer(Sun2Machine machine, string path)
        {
            byte[] fb = new byte[144 * 900];
            for (uint i = 0; i < fb.Length; i++) fb[i] = machine.BwTwo.ReadVramDirect(i);
            File.WriteAllBytes(path, fb);
        }
    }
}
