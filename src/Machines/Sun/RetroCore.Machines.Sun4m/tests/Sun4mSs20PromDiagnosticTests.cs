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

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Diagnostic dumps of the real SPARCstation 10 / 20 PROMs (OBP 2.25): a static disassembly
    /// of a PROM range, and a capped run that prints every PC the first time it is reached and
    /// every alternate-space access. Run by name only.
    /// </summary>
    [TestFixture]
    public class Sun4mSs20PromDiagnosticTests
    {
        private const uint PromBase = 0xFFD0_0000u;

        /// <summary>
        /// Prints the disassembly of <paramref name="first"/> to <paramref name="last"/> of a PROM.
        /// </summary>
        /// <param name="prom">The PROM file name in the Sun4m Roms folder.</param>
        /// <param name="first">The first address, as the PROM is linked (0xFFD00000 = offset 0).</param>
        /// <param name="last">The last address.</param>
        [Explicit("Prints a disassembly of part of the real SS10 / SS20 PROM")]
        [TestCase("ss20_v2.25_rom", 0xFFD2_6C00u, 0xFFD2_6E00u)]
        [TestCase("ss20_v2.25_rom", 0xFFD2_6220u, 0xFFD2_6400u)]
        [TestCase("ss20_v2.25_rom", 0xFFD2_6400u, 0xFFD2_6700u)]
        [TestCase("ss10_v2.25_rom", 0xFFD2_6220u, 0xFFD2_6400u)]
        [TestCase("ss20_v2.25_rom", 0xFFD3_D200u, 0xFFD3_D500u)]
        [TestCase("ss20_v2.25_rom", 0xFFD5_5C00u, 0xFFD5_6000u)]
        [TestCase("ss20_v2.25_rom", 0xFFD5_5D00u, 0xFFD5_6600u)]
        [TestCase("ss20_v2.25_rom", 0xFFD0_0000u, 0xFFD0_0400u)]
        [TestCase("ss20_v2.25_rom", 0xFFD0_4800u, 0xFFD0_4C00u)]
        [TestCase("ss20_v2.25_rom", 0xFFD0_5EE0u, 0xFFD0_5F60u)]
        [TestCase("ss20_v2.25_rom", 0xFFD5_3F00u, 0xFFD5_4300u)]
        [TestCase("ss20_v2.25_rom", 0xFFD4_3600u, 0xFFD4_3800u)]
        [TestCase("ss20_v2.25_rom", 0xFFD3_E600u, 0xFFD3_F600u)]
        [TestCase("ss20_v2.25_rom", 0xFFD3_F400u, 0xFFD3_F700u)]
        [TestCase("ss10_v2.25_rom", 0xFFD3_F400u, 0xFFD3_F700u)]
        public void Prom_Disassemble(string prom, uint first, uint last)
        {
            byte[] image = LoadProm(prom);
            for (uint pc = first; pc <= last; pc += 4)
            {
                int offset = (int)(pc - PromBase);
                uint word = (uint)((image[offset] << 24) | (image[offset + 1] << 16) | (image[offset + 2] << 8) | image[offset + 3]);
                TestContext.Out.WriteLine($"{pc:X8} {word:X8} {InstructionFormatter.Disassemble(pc, word)}");
            }
        }

        /// <summary>
        /// Runs the PROM for <paramref name="steps"/> instructions and prints every PC the first
        /// time it is reached and the first alternate-space accesses of each (PC, ASI, address).
        /// </summary>
        /// <param name="config">The Sun4m config id.</param>
        /// <param name="prom">The PROM file name.</param>
        /// <param name="steps">How many instructions to run at most.</param>
        [Explicit("Runs the real SS10 / SS20 PROM and prints where it goes")]
        [TestCase("ss20", "ss20_v2.25_rom", 2_000_000)]
        [TestCase("ss10", "ss10_v2.25_rom", 2_000_000)]
        public void Prom_TraceFirstVisits(string config, string prom, int steps)
        {
            Sun4mMachine machine = new Sun4mMachine(config, LoadProm(prom));
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append((char)b);
            machine.Reset();

            SPARCCpu cpu = machine.Sparc;
            ref CpuState s = ref cpu.State;
            Dictionary<ulong, int> asiSeen = new Dictionary<ulong, int>();
            CpuState.AsiReadDelegate innerRead = s.AsiRead!;
            CpuState.AsiWriteDelegate innerWrite = s.AsiWrite!;
            s.AsiRead = (uint addr, int asi, int size) =>
            {
                uint v = innerRead(addr, asi, size);
                LogAsi(asiSeen, cpu.State.PC, addr, asi, size, "R", v);
                return v;
            };
            s.AsiWrite = (uint addr, int asi, int size, uint value) =>
            {
                LogAsi(asiSeen, cpu.State.PC, addr, asi, size, "W", value);
                innerWrite(addr, asi, size, value);
            };

            HashSet<uint> seen = new HashSet<uint>();
            uint lastTbr = s.TBR;
            for (int i = 0; i < steps && s.HaltedFlag == 0; i++)
            {
                uint pc = s.PC;
                bool first = seen.Count < 20000 && seen.Add(pc);
                machine.Step();
                bool trapped = s.TBR != lastTbr;
                lastTbr = s.TBR;
                if (first || trapped)
                {
                    TestContext.Out.WriteLine($"{i,8} {pc:X8} -> {s.PC:X8} PSR {s.PSR:X8} TBR {s.TBR:X8}" + (trapped ? " TRAP" : ""));
                }
            }
            TestContext.Out.WriteLine($"halted {s.HaltedFlag} PC {s.PC:X8}; ttya ({ttya.Length}): {ttya}");
        }

        /// <summary>
        /// Runs the PROM until the CPU first reaches <paramref name="pc"/> (as the PROM is
        /// linked, 0xFFD00000 = offset 0) and prints the 32 integer registers, PSR, TBR and WIM.
        /// </summary>
        /// <param name="config">The Sun4m config id.</param>
        /// <param name="prom">The PROM file name.</param>
        /// <param name="pc">The PC to stop at. In boot mode the PROM runs at its offset, so
        /// both the offset and the linked address are accepted.</param>
        /// <param name="steps">How many instructions to run at most.</param>
        [Explicit("Runs the real SS10 / SS20 PROM to a PC and prints the registers")]
        [TestCase("ss20", "ss20_v2.25_rom", 0xFFD5_5E84u, 600_000_000)]
        [TestCase("ss10", "ss10_v2.25_rom", 0xFFD5_5E84u, 600_000_000)]
        [TestCase("ss20", "ss20_v2.25_rom", 0xFFFF_FFFCu, 600_000_000)]
        [TestCase("ss10", "ss10_v2.25_rom", 0xFFFF_FFFCu, 600_000_000)]
        public void Prom_RunToPcAndDumpRegisters(string config, string prom, uint pc, int steps)
        {
            Sun4mMachine machine = new Sun4mMachine(config, LoadProm(prom));
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append((char)b);
            machine.Reset();

            SPARCCpu cpu = machine.Sparc;

            // The last alternate-space accesses, printed when the run stops.
            const int RingSize = 64;
            string[] ring = new string[RingSize];
            int ringNext = 0;
            CpuState.AsiReadDelegate innerRead = cpu.State.AsiRead!;
            CpuState.AsiWriteDelegate innerWrite = cpu.State.AsiWrite!;
            cpu.State.AsiRead = (uint addr, int asi, int size) =>
            {
                uint v = innerRead(addr, asi, size);
                ring[ringNext++ % RingSize] = $"R pc {cpu.State.PC:X8} asi {asi:X2} addr {addr:X8} size {size} value {v:X8}";
                return v;
            };
            cpu.State.AsiWrite = (uint addr, int asi, int size, uint value) =>
            {
                ring[ringNext++ % RingSize] = $"W pc {cpu.State.PC:X8} asi {asi:X2} addr {addr:X8} size {size} value {value:X8}";
                innerWrite(addr, asi, size, value);
            };

            uint offset = pc - PromBase;
            int i = 0;
            for (; i < steps && cpu.State.HaltedFlag == 0; i++)
            {
                uint now = cpu.State.PC;
                if (now == pc || now == offset)
                {
                    break;
                }
                try
                {
                    machine.Step();
                }
                catch (NotSupportedException e)
                {
                    // Something not built: show where, with the registers as they were.
                    TestContext.Out.WriteLine($"stopped at PC {now:X8}: {e.Message}");
                    break;
                }
            }

            TestContext.Out.WriteLine($"after {i} instructions: PC {cpu.State.PC:X8} nPC {cpu.State.NPC:X8} PSR {cpu.State.PSR:X8} TBR {cpu.State.TBR:X8} WIM {cpu.State.WIM:X8} halted {cpu.State.HaltedFlag}");
            string[] names = { "g", "o", "l", "i" };
            for (int bank = 0; bank < 4; bank++)
            {
                StringBuilder line = new StringBuilder();
                for (int r = 0; r < 8; r++)
                {
                    line.Append($"%{names[bank]}{r} {cpu.ReadIntegerRegister(bank * 8 + r):X8}  ");
                }
                TestContext.Out.WriteLine(line.ToString());
            }
            int first = ringNext > RingSize ? ringNext - RingSize : 0;
            for (int n = first; n < ringNext; n++)
            {
                TestContext.Out.WriteLine("   ASI " + ring[n % RingSize]);
            }
            TestContext.Out.WriteLine($"ttya ({ttya.Length}): {ttya}");

            // The memory around %g5 (the Forth instruction pointer in these PROMs), read through
            // the MMU tables without side effects and from memory, not the caches.
            uint ip = cpu.ReadIntegerRegister(5);
            for (uint va = (ip & ~0xFu) - 0x100u; va < (ip & ~0xFu) + 0x40u; va += 16)
            {
                StringBuilder line = new StringBuilder($"{va:X8}:");
                StringBuilder text = new StringBuilder();
                for (uint w = 0; w < 16; w += 4)
                {
                    if (machine.Mmu.TestAddress(va + w, RetroCore.Abstractions.Cpu.AccessKind.Read, 0x0B, out uint pa, out int space, out _))
                    {
                        uint word = ((SystemBus.SystemBus)machine.Bus).ReadPhysical32(pa, space);
                        line.Append($" {word:X8}");
                        for (int k = 24; k >= 0; k -= 8)
                        {
                            char c = (char)((word >> k) & 0xFF);
                            text.Append(c >= ' ' && c < 0x7F ? c : '.');
                        }
                    }
                    else
                    {
                        line.Append(" --------");
                        text.Append("....");
                    }
                }
                TestContext.Out.WriteLine(line + "  " + text);
            }
        }

        /// <summary>
        /// Runs the PROM until it stops (or the budget), prints ttya and every NVRAM byte that
        /// changed, then resets the machine (the NVRAM keeps its contents, as the battery-backed
        /// MK48T08 does) and runs it again, to see whether the PROM accepts what it wrote.
        /// </summary>
        /// <param name="config">The Sun4m config id.</param>
        /// <param name="prom">The PROM file name.</param>
        /// <param name="steps">How many instructions to run at most per boot.</param>
        [Explicit("Runs the real SS10 / SS20 PROM twice and prints what it writes to the NVRAM")]
        [TestCase("ss20", "ss20_v2.25_rom", 300_000_000)]
        [TestCase("ss10", "ss10_v2.25_rom", 300_000_000)]
        public void Prom_NvramAcrossTwoBoots(string config, string prom, int steps)
        {
            Sun4mMachine machine = new Sun4mMachine(config, LoadProm(prom));
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append((char)b);
            for (int boot = 1; boot <= 2; boot++)
            {
                machine.Reset();
                byte[] before = (byte[])machine.Nvram.NvramData.Clone();
                ttya.Clear();
                int i = 0;
                for (; i < steps && machine.Sparc.State.HaltedFlag == 0; i++)
                {
                    try
                    {
                        machine.Step();
                    }
                    catch (NotSupportedException e)
                    {
                        TestContext.Out.WriteLine($"boot {boot}: stopped at PC {machine.Sparc.State.PC:X8}: {e.Message}");
                        break;
                    }
                }
                TestContext.Out.WriteLine($"boot {boot}: {i} instructions; ttya ({ttya.Length}): {ttya}");
                byte[] after = machine.Nvram.NvramData;
                StringBuilder changed = new StringBuilder();
                for (int a = 0; a < after.Length; a++)
                {
                    if (after[a] != before[a])
                    {
                        changed.Append($" {a:X4}:{before[a]:X2}>{after[a]:X2}");
                    }
                }
                TestContext.Out.WriteLine($"boot {boot}: NVRAM bytes changed:{changed}");
            }
        }

        /// <summary>
        /// Runs the PROM for <paramref name="skip"/> instructions, then counts the PCs of the
        /// next <paramref name="sample"/> instructions and prints the 40 most frequent, with the
        /// distinct alternate-space accesses made in that window.
        /// </summary>
        /// <param name="config">The Sun4m config id.</param>
        /// <param name="prom">The PROM file name.</param>
        /// <param name="skip">Instructions to run before counting.</param>
        /// <param name="sample">Instructions to count.</param>
        [Explicit("Runs the real SS10 / SS20 PROM and prints where it spends its time")]
        [TestCase("ss20", "ss20_v2.25_rom", 500_000_000, 20_000_000)]
        [TestCase("ss10", "ss10_v2.25_rom", 500_000_000, 20_000_000)]
        public void Prom_PcHistogram(string config, string prom, int skip, int sample)
        {
            Sun4mMachine machine = new Sun4mMachine(config, LoadProm(prom));
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append((char)b);
            machine.Reset();
            SPARCCpu cpu = machine.Sparc;
            for (int i = 0; i < skip && cpu.State.HaltedFlag == 0; i++)
            {
                machine.Step();
            }

            Dictionary<string, int> asiSeen = new Dictionary<string, int>();
            CpuState.AsiReadDelegate innerRead = cpu.State.AsiRead!;
            CpuState.AsiWriteDelegate innerWrite = cpu.State.AsiWrite!;
            cpu.State.AsiRead = (uint addr, int asi, int size) =>
            {
                uint v = innerRead(addr, asi, size);
                string key = $"R pc {cpu.State.PC:X8} asi {asi:X2} addr {addr:X8} size {size}";
                asiSeen.TryGetValue(key, out int n);
                asiSeen[key] = n + 1;
                return v;
            };
            cpu.State.AsiWrite = (uint addr, int asi, int size, uint value) =>
            {
                string key = $"W pc {cpu.State.PC:X8} asi {asi:X2} addr {addr:X8} size {size}";
                asiSeen.TryGetValue(key, out int n);
                asiSeen[key] = n + 1;
                innerWrite(addr, asi, size, value);
            };

            // Per PC: how often it ran, and %g4 and %l0 the last time (in the OBP Forth kernel
            // %g4 holds the top of the data stack).
            Dictionary<uint, int> counts = new Dictionary<uint, int>();
            Dictionary<uint, string> lastRegs = new Dictionary<uint, string>();
            Dictionary<uint, uint> lastG4 = new Dictionary<uint, uint>();
            for (int i = 0; i < sample && cpu.State.HaltedFlag == 0; i++)
            {
                uint pc = cpu.State.PC;
                counts.TryGetValue(pc, out int n);
                counts[pc] = n + 1;
                lastRegs[pc] = $"%g4 {cpu.ReadIntegerRegister(4):X8} %l0 {cpu.ReadIntegerRegister(16):X8}";
                lastG4[pc] = cpu.ReadIntegerRegister(4);
                machine.Step();
            }

            List<KeyValuePair<uint, int>> sorted = new List<KeyValuePair<uint, int>>(counts);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (int i = 0; i < sorted.Count && i < 40; i++)
            {
                TestContext.Out.WriteLine($"{sorted[i].Key:X8} {sorted[i].Value} last {lastRegs[sorted[i].Key]}");
            }
            // The SRMMU entry of every top-of-stack value that looks like a kernel address, from
            // an ASI 3 "entire" probe (address | 0x400): the PTE, or 0 when it is not mapped.
            cpu.State.AsiRead = innerRead;
            HashSet<uint> probed = new HashSet<uint>();
            for (int i = 0; i < sorted.Count && i < 40; i++)
            {
                uint va = lastG4[sorted[i].Key];
                if (va >= 0xF000_0000u && probed.Add(va & ~0xFFFu))
                {
                    uint pte = innerRead((va & ~0xFFFu) | 0x400u, 3, 4);
                    TestContext.Out.WriteLine($"   probe VA {va:X8}: PTE {pte:X8} (PA 0x{pte >> 28:X}_{(pte & 0x0FFF_FF00u) << 4:X8} + offset)");
                }
            }
            List<KeyValuePair<string, int>> asis = new List<KeyValuePair<string, int>>(asiSeen);
            for (int i = 0; i < asis.Count && i < 60; i++)
            {
                TestContext.Out.WriteLine($"   ASI {asis[i].Key} x{asis[i].Value}");
            }
            TestContext.Out.WriteLine($"PC {cpu.State.PC:X8} PSR {cpu.State.PSR:X8} pending level {cpu.PendingInterruptLevel} halted {cpu.State.HaltedFlag}; ttya ({ttya.Length}): {ttya}");
        }

        // Prints the first 4 accesses of each (PC, ASI, address).
        private static void LogAsi(Dictionary<ulong, int> seen, uint pc, uint addr, int asi, int size, string dir, uint value)
        {
            ulong key = ((ulong)pc << 32) ^ addr ^ ((ulong)asi << 24);
            seen.TryGetValue(key, out int n);
            seen[key] = n + 1;
            if (n < 4)
            {
                TestContext.Out.WriteLine($"   ASI {dir} pc {pc:X8} asi {asi:X2} addr {addr:X8} size {size} value {value:X8}");
            }
        }

        private static byte[] LoadProm(string name)
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun4m", "Roms", name);
            Assert.That(File.Exists(path), Is.True, $"PROM not at {path}");
            return File.ReadAllBytes(path);
        }
    }
}
