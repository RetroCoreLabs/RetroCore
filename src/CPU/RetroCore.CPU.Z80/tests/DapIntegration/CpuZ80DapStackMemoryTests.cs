//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 silicon-level stack-memory validation. Z80 CALL / RET semantics
    /// are byte-for-byte identical to the 8080's — same little-endian PCL /
    /// PCH push order — so this fixture mirrors the 8080's test exactly to
    /// prove the Z80 dispatch path didn't accidentally diverge.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapStackMemoryTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void StackMemory_CallPushesReturnAddress_RetPopsIt()
        {
            DapTestReporter.BeginTest(Fixture, "Stack memory — CALL push / RET pop validation",
                "Z80 CALL/RET silicon contract — byte-identical to the 8080. Probes SP delta, the " +
                "pushed PCL/PCH bytes (little-endian), and SP recovery on RET.");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = StackProbeProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            // Attach a tracker so depth is asserted in lockstep with silicon
            // stack — see Cpu8080DapStackMemoryTests for rationale.
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0x0000] = "MAIN",
                [0x0010] = "SUB",
            };
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            Dictionary<uint, string>.Enumerator entries = syms.GetEnumerator();
            while (entries.MoveNext()) symbols.Add(entries.Current.Key, entries.Current.Value);
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordProgram(Fixture, prog, syms);

            // LD SP, $FFFF
            machine.Z80.ExecuteOne();
            ushort spBeforeCall = machine.Z80.Registers.SP;
            Assert.That(spBeforeCall, Is.EqualTo((ushort)0xFFFF));
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-CALL: tracker holds no frames.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `LD SP, $FFFF` — SP = $" + spBeforeCall.ToString("X4") + ", tracker depth = " + tracker.Depth);

            // CALL $0010
            machine.Z80.ExecuteOne();
            ushort spAfterCall = machine.Z80.Registers.SP;
            Assert.That(spAfterCall, Is.EqualTo((ushort)0xFFFD));
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0010));

            byte pushedLow = machine.Bus.ReadMemory(spAfterCall);
            byte pushedHigh = machine.Bus.ReadMemory((uint)(spAfterCall + 1));
            ushort pushedReturnPc = (ushort)(pushedLow | (pushedHigh << 8));
            Assert.That(pushedLow, Is.EqualTo((byte)0x06));
            Assert.That(pushedHigh, Is.EqualTo((byte)0x00));
            Assert.That(pushedReturnPc, Is.EqualTo((ushort)0x0006));

            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Inside SUB after CALL: tracker depth = 1, matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `CALL $0010` — SP = $" + spAfterCall.ToString("X4")
                + ", memory[$" + spAfterCall.ToString("X4") + "..$" + (spAfterCall + 1).ToString("X4")
                + "] = $" + pushedLow.ToString("X2") + " $" + pushedHigh.ToString("X2")
                + " (little-endian return-PC $" + pushedReturnPc.ToString("X4") + "), tracker depth = " + tracker.Depth);

            // LD A, $42 inside SUB — SP unchanged
            machine.Z80.ExecuteOne();
            Assert.That(machine.Z80.Registers.SP, Is.EqualTo(spAfterCall));

            // RET
            machine.Z80.ExecuteOne();
            ushort spAfterRet = machine.Z80.Registers.SP;
            Assert.That(spAfterRet, Is.EqualTo(spBeforeCall));
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0006));

            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After RET: tracker drains to zero, matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `RET` — SP = $" + spAfterRet.ToString("X4")
                + ", PC = $" + machine.Z80.Registers.PC.ToString("X4") + ", tracker depth = " + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "Tracker + silicon stack agreement: depth 0 → 1 → 0 ✅, SP delta CALL = -2 ✅, pushed = $06 $00 (LE) ✅, SP delta RET = +2 ✅, PC = $0006 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        //   $0000  31 FF FF        LD SP, $FFFF
        //   $0003  CD 10 00        CALL $0010
        //   $0006  00              NOP   (return-landing PC)
        //   $0007  76              HALT
        //   $0010  3E 42           LD A, $42
        //   $0012  C9              RET
        private static byte[] StackProbeProgram()
        {
            byte[] p = new byte[0x14];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x00;
            p[0x07] = 0x76;
            p[0x10] = 0x3E; p[0x11] = 0x42;
            p[0x12] = 0xC9;
            return p;
        }
    }
}
