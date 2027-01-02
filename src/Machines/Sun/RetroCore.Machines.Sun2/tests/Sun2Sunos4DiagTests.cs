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
    /// Investigation tool for the SunOS 4.0.3 boot: console text, system-enable register changes,
    /// exception counts and a PC histogram of the last part of the run.
    /// </summary>
    [TestFixture]
    [Explicit("Investigation tool: needs a SunOS disk image in SUN2_DISK and writes to SUN2_OUT.")]
    public class Sun2Sunos4DiagTests
    {
        private static string OutDir => Environment.GetEnvironmentVariable("SUN2_OUT") ?? Path.GetTempPath();

        [Test]
        public void Overview()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "1500000000");
            long histFrom = long.Parse(Environment.GetEnvironmentVariable("SUN2_AFTER") ?? (budget - 20_000_000).ToString());

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: Environment.GetEnvironmentVariable("SUN2_RW") != "1"), Is.True);

            StringBuilder log = new StringBuilder();
            StringBuilder console = new StringBuilder();
            long executed = 0;
            uint putchar = 0;
            long[] vectors = new long[256];
            long userSyscalls = 0;
            machine.Cpu68010.ExceptionEntered += (pcAtEntry, handlerPc, vec, fault) =>
            {
                vectors[vec]++;
                if (vec == 2 && vectors[2] < 200)
                {
                    log.AppendLine($"[{executed}] BUSERR pc={pcAtEntry:X6} fault={fault:X6} h={handlerPc:X6} berr={machine.BusErrorRegister.Value:X2}");
                }
                if (vec == 32) userSyscalls++;
            };

            ushort lastEnable = machine.SystemEnable.Value;
            int enableChanges = 0;
            Dictionary<uint, long> hist = new Dictionary<uint, long>();
            while (executed < budget)
            {
                ref var st = ref machine.Cpu68010.State;
                uint pc = st.PC & 0xFFFFFF;
                if (putchar == 0 && !machine.SystemEnable.BootState) putchar = ReadPromVector(machine, 0x18);
                if (pc == putchar && putchar != 0) console.Append((char)(ReadLong(machine, st.SSP + 4) & 0x7F));
                if (executed >= histFrom)
                {
                    hist.TryGetValue(pc & ~0xFu, out long n);
                    hist[pc & ~0xFu] = n + 1;
                }

                machine.Run(1);
                executed++;

                ushort en = machine.SystemEnable.Value;
                if (en != lastEnable)
                {
                    if (enableChanges++ < 400)
                    {
                        log.AppendLine($"[{executed}] SYSENABLE {lastEnable:X4} -> {en:X4} ppc={machine.Cpu68010.State.PPC:X6} mask={machine.Cpu68010.State.InterruptMask}");
                    }
                    lastEnable = en;
                }
            }

            log.AppendLine($"enable changes={enableChanges} syscalls={userSyscalls} pendingIPL={machine.Cpu68010.PendingInterruptLevel}");
            for (int v = 0; v < 256; v++)
            {
                if (vectors[v] != 0) log.AppendLine($"vector {v}: {vectors[v]}");
            }
            List<uint> keys = new List<uint>(hist.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                if (hist[keys[i]] > 1000) log.AppendLine($"PC {keys[i]:X6} {hist[keys[i]]}");
            }
            log.AppendLine("CONSOLE:");
            log.AppendLine(console.ToString());
            File.WriteAllText(Path.Combine(OutDir, "sun2-sunos4.log"), log.ToString());
            WriteFramebufferBmp(machine, Path.Combine(OutDir, "sun2-fb.bmp"));
        }

        /// <summary>Write the 1152 x 900 frame buffer as a 1-bit BMP (set bits drawn black).</summary>
        internal static void WriteFramebufferBmp(Sun2Machine machine, string path)
        {
            const int W = 1152, H = 900, Row = W / 8;
            int pixelBytes = Row * H;
            byte[] file = new byte[62 + pixelBytes];
            file[0] = (byte)'B'; file[1] = (byte)'M';
            BitConverter.GetBytes(file.Length).CopyTo(file, 2);
            BitConverter.GetBytes(62).CopyTo(file, 10);
            BitConverter.GetBytes(40).CopyTo(file, 14);
            BitConverter.GetBytes(W).CopyTo(file, 18);
            BitConverter.GetBytes(H).CopyTo(file, 22);
            BitConverter.GetBytes((short)1).CopyTo(file, 26);
            BitConverter.GetBytes((short)1).CopyTo(file, 28);
            BitConverter.GetBytes(pixelBytes).CopyTo(file, 34);
            // palette: index 0 white, index 1 black
            file[54] = 0xFF; file[55] = 0xFF; file[56] = 0xFF;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < Row; x++)
                {
                    file[62 + (H - 1 - y) * Row + x] = machine.BwTwo.ReadVramDirect((uint)(y * Row + x));
                }
            }

            File.WriteAllBytes(path, file);
        }

        /// <summary>Log every user system call after SUN2_AFTER: number, arguments, path strings, and what came back.</summary>
        [Test]
        public void Syscalls()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "1200000000");
            long after = long.Parse(Environment.GetEnvironmentVariable("SUN2_AFTER") ?? "900000000");

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: Environment.GetEnvironmentVariable("SUN2_RW") != "1"), Is.True);

            StringBuilder log = new StringBuilder();
            long executed = 0;
            bool inSyscall = false;
            uint returnPc = 0;
            int ctx = 0;
            machine.Cpu68010.ExceptionEntered += (pcAtEntry, handlerPc, vec, fault) =>
            {
                if (executed < after) return;
                ref var s = ref machine.Cpu68010.State;
                if (vec == 32)
                {
                    uint usp = s.USP;
                    // SunOS/68k: the library pushes the call number, then calls TRAP #0 from a stub,
                    // so the user stack holds the number, the stub's return address, then the arguments.
                    uint number = ReadUser(machine, usp);
                    uint a0 = ReadUser(machine, usp + 8), a1 = ReadUser(machine, usp + 12), a2 = ReadUser(machine, usp + 16);
                    string str = number == 4 ? "W:" + HexUser(machine, a1, a2) : ReadUserString(machine, a0);
                    log.Append($"[{executed}] ctx={machine.Mmu.ContextUser} SYS {number} d0={s.D0} pc={pcAtEntry:X6} args={a0:X8} {a1:X8} {a2:X8} \"{str}\"");
                    inSyscall = true;
                    returnPc = pcAtEntry;
                    ctx = machine.Mmu.ContextUser;
                }
                else if (vec != 29 && vec != 31 && vec != 25 && vec != 26 && vec != 27)
                {
                    log.AppendLine($"[{executed}] EXC {vec} pc={pcAtEntry:X6} fault={fault:X6} ctxU={machine.Mmu.ContextUser}");
                }
            };

            while (executed < budget)
            {
                machine.Run(1);
                executed++;
                if (inSyscall)
                {
                    ref var s = ref machine.Cpu68010.State;
                    // back in user mode: the call has returned, or another process runs
                    if (s.SupervisorFlag == 0)
                    {
                        log.AppendLine($" -> d0={s.D0:X8} d1={s.D1:X8} C={(s.CFlag >> 8) & 1} ctx={machine.Mmu.ContextUser}{(machine.Mmu.ContextUser != ctx ? " SWITCHED" : "")} pc={s.PC:X6}");
                        inSyscall = false;
                    }
                }
            }

            File.WriteAllText(Path.Combine(OutDir, "sun2-syscalls.log"), log.ToString());
        }

        /// <summary>
        /// Stop the first time the CPU is in user mode at a PC inside the kernel text (SUN2_KLO..SUN2_KHI)
        /// after SUN2_AFTER, and log the last instructions with their status register and disassembly.
        /// </summary>
        [Test]
        public void UserModeInKernel()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "60000000");
            long after = long.Parse(Environment.GetEnvironmentVariable("SUN2_AFTER") ?? "40000000");
            uint klo = Convert.ToUInt32(Environment.GetEnvironmentVariable("SUN2_KLO") ?? "4000", 16);
            uint khi = Convert.ToUInt32(Environment.GetEnvironmentVariable("SUN2_KHI") ?? "A0000", 16);

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: Environment.GetEnvironmentVariable("SUN2_RW") != "1"), Is.True);
            RetroCore.CPU.MC68K.MC68KDisassembler dis =
                new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Cpu68010, RetroCore.CPU.MC68K.CpuLevel.M68010);

            const int Ring = 200;
            string[] ring = new string[Ring];
            long pos = 0;
            StringBuilder log = new StringBuilder();
            long executed = 0;
            machine.Cpu68010.ExceptionEntered += (pcAtEntry, handlerPc, vec, fault) =>
            {
                if (executed >= after) ring[pos++ % Ring] = $"   EXC vec={vec} pc={pcAtEntry:X6} handler={handlerPc:X6} fault={fault:X6}";
            };
            while (executed < after) { machine.Run(1000); executed += 1000; }
            while (executed < budget)
            {
                ref var s = ref machine.Cpu68010.State;
                uint pc = s.PC & 0xFFFFFF;
                if (s.SupervisorFlag == 0 && pc >= klo && pc < khi && machine.Mmu.ContextUser == 0)
                {
                    log.AppendLine($"[{executed}] USER MODE at kernel pc={pc:X6} A6={s.A6:X8} SSP={s.SSP:X8} USP={s.USP:X8} ctxS={machine.Mmu.ContextSystem} ctxU={machine.Mmu.ContextUser}");
                    uint[] probe = { 0x37F8, 0x37FA, 0x37FC, 0x37FE, 0x3800, 0x3802, s.A6 - 4, s.A6 - 2 };
                    for (int k = 0; k < probe.Length; k++)
                    {
                        bool ok = machine.Mmu.TestAddress(probe[k], AccessKind.Read, 5, out uint pa, out int space, out _);
                        string w = ok ? ((machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space) << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa + 1, space)).ToString("X4") : "----";
                        log.AppendLine($"   va {probe[k]:X6} -> ok={ok} space={space} pa={pa:X6} word={w}");
                    }
                    break;
                }

                string text = string.Empty;
                if (s.SupervisorFlag != 0)
                {
                    Dictionary<uint, string> d = dis.Disassemble(pc, pc + 1);
                    if (d.TryGetValue(pc, out string? t)) text = t;
                }

                ring[pos++ % Ring] = $"[{executed}] {pc:X6} S={(s.SupervisorFlag != 0 ? 1 : 0)} I={s.InterruptMask} d0={s.D0:X8} a7={(s.SupervisorFlag != 0 ? s.SSP : s.USP):X6} {text}";
                machine.Run(1);
                executed++;
            }

            for (long i = Math.Max(0, pos - Ring); i < pos; i++) log.AppendLine(ring[i % Ring]);
            File.WriteAllText(Path.Combine(OutDir, "sun2-usermode.log"), log.ToString());
        }

        /// <summary>Run to SUN2_AT, then step SUN2_STEPS instructions, dumping the words at SUN2_WATCH (comma list) after each.</summary>
        [Test]
        public void StepAndWatch()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long at = long.Parse(Environment.GetEnvironmentVariable("SUN2_AT") ?? "46996280");
            int steps = int.Parse(Environment.GetEnvironmentVariable("SUN2_STEPS") ?? "8");
            string[] watchText = (Environment.GetEnvironmentVariable("SUN2_WATCH") ?? "37FE,3800").Split(',');

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: Environment.GetEnvironmentVariable("SUN2_RW") != "1"), Is.True);
            RetroCore.CPU.MC68K.MC68KDisassembler dis =
                new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Cpu68010, RetroCore.CPU.MC68K.CpuLevel.M68010);
            long executed = 0;
            while (executed < at) { machine.Run(1); executed++; }
            StringBuilder log = new StringBuilder();
            for (int i = 0; i <= steps; i++)
            {
                ref var s = ref machine.Cpu68010.State;
                uint pc = s.PC & 0xFFFFFF;
                Dictionary<uint, string> d = dis.Disassemble(pc, pc + 1);
                d.TryGetValue(pc, out string? text);
                StringBuilder w = new StringBuilder();
                for (int k = 0; k < watchText.Length; k++)
                {
                    uint va = Convert.ToUInt32(watchText[k], 16);
                    bool ok = machine.Mmu.TestAddress(va, AccessKind.Read, 5, out uint pa, out int space, out _);
                    w.Append($" [{va:X6}->{pa:X6}:{(ok ? ((machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space) << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa + 1, space)).ToString("X4") : "----")}]");
                }

                log.AppendLine($"[{executed}] {pc:X6} S={s.SupervisorFlag} I={s.InterruptMask} a7={s.SSP:X6} {text}{w}");
                machine.Run(1);
                executed++;
            }

            File.WriteAllText(Path.Combine(OutDir, "sun2-step.log"), log.ToString());
        }

        /// <summary>Log every OBIO access that no device claims up to SUN2_BUDGET, with the PC.</summary>
        [Test]
        public void ObioAccesses()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "40000000");

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: Environment.GetEnvironmentVariable("SUN2_RW") != "1"), Is.True);
            StringBuilder log = new StringBuilder();
            long executed = 0;
            int logged = 0;
            machine.Cpu68010.State.PhysicalBus!.SetSpaceUnmappedAccessHandler(Sun2Machine.SpaceObio, (pa, space, isRead) =>
            {
                if (!machine.SystemEnable.BootState && (pa & 0xFF00) != 0x1800 && logged++ < 300)
                {
                    log.AppendLine($"[{executed}] unmapped OBIO {(isRead ? "read" : "write")} pa={pa:X6} ppc={machine.Cpu68010.State.PPC:X6}");
                }
            }, 0xFF);

            while (executed < budget)
            {
                machine.Run(1);
                executed++;
            }

            File.WriteAllText(Path.Combine(OutDir, "sun2-obio.log"), log.ToString());
        }

        /// <summary>
        /// Instructions per second for the PROM phase (reset until SUN2_KSTART instructions, where
        /// the kernel starts) and the kernel phase (the next SUN2_KLEN instructions).
        /// </summary>
        [Test]
        public void Speed()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long kernelStart = long.Parse(Environment.GetEnvironmentVariable("SUN2_KSTART") ?? "35000000");
            long kernelLength = long.Parse(Environment.GetEnvironmentVariable("SUN2_KLEN") ?? "180000000");

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: Environment.GetEnvironmentVariable("SUN2_RW") != "1"), Is.True);

            const int Batch = 100_000;
            long executed = 0;
            System.Diagnostics.Stopwatch prom = System.Diagnostics.Stopwatch.StartNew();
            while (executed < kernelStart) { machine.Run(Batch); executed += Batch; }
            prom.Stop();
            System.Diagnostics.Stopwatch kernel = System.Diagnostics.Stopwatch.StartNew();
            while (executed < kernelStart + kernelLength) { machine.Run(Batch); executed += Batch; }
            kernel.Stop();
            machine.Unmount("scsi", 0);

            string text = $"PROM   {kernelStart} instructions in {prom.Elapsed.TotalSeconds:F2} s = {kernelStart / prom.Elapsed.TotalSeconds / 1e6:F2} M/s\n"
                + $"kernel {kernelLength} instructions in {kernel.Elapsed.TotalSeconds:F2} s = {kernelLength / kernel.Elapsed.TotalSeconds / 1e6:F2} M/s\n";
            TestContext.Out.WriteLine(text);
            File.WriteAllText(Path.Combine(OutDir, "sun2-speed.txt"), text);
        }

        /// <summary>Pass-through for the RTC that logs every access with the PC.</summary>
        private sealed class LoggingRtc : RetroCore.Abstractions.Chips.IMemoryDevice
        {
            private readonly RetroCore.Abstractions.Chips.IMemoryDevice _inner;
            private readonly Func<string> _where;
            public readonly StringBuilder Log = new StringBuilder();
            public int Count;

            public LoggingRtc(RetroCore.Abstractions.Chips.IMemoryDevice inner, Func<string> where)
            {
                _inner = inner;
                _where = where;
            }

            public string Name => "logging rtc";
            public string ChipType => _inner.ChipType;
            public bool IsEnabled { get => _inner.IsEnabled; set => _inner.IsEnabled = value; }
            public void Reset() => _inner.Reset();
            public uint StartAddress => _inner.StartAddress;
            public uint EndAddress => _inner.EndAddress;
            public uint Size => _inner.Size;
            public ushort MemoryType { get => _inner.MemoryType; set => _inner.MemoryType = value; }
            public bool IsMappedAddress(uint address) => _inner.IsMappedAddress(address);

            public byte ReadByte(uint address)
            {
                byte v = _inner.ReadByte(address);
                if (Count++ < 400) Log.AppendLine($"{_where()} R {address:X6} -> {v:X2}");
                return v;
            }

            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                if (Count++ < 400) Log.AppendLine($"{_where()} W {address:X6} <- {value:X2}");
                _inner.WriteByte(address, value);
            }
        }

        /// <summary>Log every access the CPU makes to the MM58167B up to SUN2_BUDGET instructions.</summary>
        [Test]
        public void RtcAccesses()
        {
            string? image = Environment.GetEnvironmentVariable("SUN2_DISK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image)) Assert.Ignore("SUN2_DISK not set");
            long budget = long.Parse(Environment.GetEnvironmentVariable("SUN2_BUDGET") ?? "45000000");

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image!, readOnly: true), Is.True);
            long executed = 0;
            LoggingRtc wrapper = new LoggingRtc(machine.Rtc, () => $"[{executed}] ppc={machine.Cpu68010.State.PPC:X6}");
            RetroCore.SystemBus.MemoryMapper obio = machine.Cpu68010.State.PhysicalBus!.GetSpaceMapper(Sun2Machine.SpaceObio);
            obio.RemoveDevice("RTC MM58167B (OBIO)");
            obio.InstallDevice(wrapper, "logging rtc");

            while (executed < budget)
            {
                machine.Run(1);
                executed++;
            }

            File.WriteAllText(Path.Combine(OutDir, "sun2-rtc.log"), wrapper.Log.ToString());
        }

        private static string HexUser(Sun2Machine machine, uint va, uint n)
        {
            StringBuilder sb = new StringBuilder();
            if (n > 24) n = 24;
            for (uint i = 0; i < n; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 1, out uint pa, out int space, out TranslationFault f)) { sb.Append("[unmapped " + f + "]"); break; }
                sb.Append(machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space).ToString("X2"));
            }

            return sb.ToString();
        }

        private static uint ReadUser(Sun2Machine machine, uint va)
        {
            uint v = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 1, out uint pa, out int space, out _)) return 0xEEEEEEEE;
                v = (v << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space);
            }

            return v;
        }

        private static string ReadUserString(Sun2Machine machine, uint va)
        {
            StringBuilder sb = new StringBuilder();
            for (uint i = 0; i < 48; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 1, out uint pa, out int space, out _)) break;
                byte b = machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space);
                if (b == 0) break;
                if (b < 32 || b > 126) return string.Empty;
                sb.Append((char)b);
            }

            return sb.ToString();
        }

        private static uint ReadPromVector(Sun2Machine machine, uint offset)
        {
            uint value = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!machine.Cpu68010.State.Translator!.TestAddress(0xEF0000 + offset + i, AccessKind.Read, 6, out uint pa, out int space, out _)) return 0;
                value = (value << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space);
            }

            return (value & 0xFF0000) == 0xEF0000 ? value & 0xFFFFFF : 0;
        }

        private static uint ReadLong(Sun2Machine machine, uint va)
        {
            uint v = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 5, out uint pa, out int space, out _)) return 0;
                v = (v << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space);
            }

            return v;
        }
    }
}
