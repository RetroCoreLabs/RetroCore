//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// DIAGNOSTIC (temporary): where does the FUNCTIONAL CpuND500 read the SCOTR source
    /// descriptor from? The STRING corpus assembles "BY SCOTR B.100, B.200, B.300" (bytes
    /// FD AD 59 72 C2 01 2C) but SetupStringInitialState places the descriptors at B+0/B+8.
    /// The ND-5000 microword (instrumented) resolves operand-0 to B+100 (OcaEa=0x2064).
    /// This test places the descriptor ONLY at B+100 (the operand location) and reports the
    /// functional operand-0 EffectiveAddress + the resulting I1. If the functional advances
    /// I1 from data at B+100, both cores agree on the decode and the fix is generator-only.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Diagnostic")]
    public class ScotrOperandEaDiagnosticTests
    {
        [Test]
        public void Scotr_Functional_OperandEa_And_I1()
        {
            var mem = new GenericMachineMemory(16 * 1024 * 1024);
            var systemBus = new SystemBusAdapter(mem);
            var cpu = new CpuND500(new Registers(), systemBus);
            var regs = cpu.regs;

            const uint B = 0x2000;
            regs.B = B;
            regs.I1 = 0;
            regs.I2 = 0;
            regs.PC = 0x1000;

            // Instruction: BY SCOTR B.100, B.200, B.300
            byte[] code = { 0xFD, 0xAD, 0x59, 0x72, 0xC2, 0x01, 0x2C };
            for (uint i = 0; i < code.Length; i++) mem.WriteMemory(0x1000 + i, code[i]);

            // Descriptors placed at the OPERAND locations (B+100 / B+200 / B+300), 8 bytes each:
            // {count(4 BE), base(4 BE)}. Source-1 data at 0x4000 = [0,1,2,..9]; source-2 data at
            // 0x5000 = all zero; translate table at B+300 doubles as the identity table region.
            WriteDescriptor(mem, B + 100, 10, 0x4000);   // source-1 descriptor  (B.100)
            WriteDescriptor(mem, B + 200, 10, 0x5000);   // source-2 descriptor  (B.200)
            // Identity-ish translate table at B+300 (B.300): tr[k] = k for the first 16 entries.
            for (uint k = 0; k < 16; k++) mem.WriteMemory(B + 300 + k, (byte)k);
            // Both source strings 0,1,2,..,9 - they must be EQUAL for SCOTR to walk all 10 bytes.
            //
            // CORRECTED 2026-07-30: source-2 used to be written as all ZEROS while the comment
            // below the assertions claimed "both strings equal". With 0,1,2..9 against 0,0,0..0
            // the two match only at index 0, so SCOTR correctly stopped after one byte and left
            // I1 = 1 - the emulator was right and the test data contradicted its own stated
            // intent. Writing the same bytes into both strings is what the test always meant.
            // (With the identity translate table tr[k] = k, the compare is tr[src1[k]] vs
            // src2[k], so src2 must be 0..9 to match.)
            for (uint k = 0; k < 10; k++) mem.WriteMemory(0x4000 + k, (byte)k);
            for (uint k = 0; k < 10; k++) mem.WriteMemory(0x5000 + k, (byte)k);

            long guard = 0;
            do { cpu.ExecuteOneClockCycle(false); guard++; }
            while (regs.Cycles > 0 && guard < 10000);

            uint ea0 = regs.fetchedInstruction?.Operands != null && regs.fetchedInstruction.Operands.Length > 0
                ? regs.fetchedInstruction.Operands[0].EffectiveAddress : 0xFFFFFFFF;

            TestContext.Out.WriteLine($"[SCOTR-DIAG] functional operand0 EA = 0x{ea0:X8} (B+100 = 0x{B + 100:X8})");
            TestContext.Out.WriteLine($"[SCOTR-DIAG] functional I1 = {regs.I1}  I2 = {regs.I2}");

            // LOCK the cross-core invariant the STRING corpus placement fix depends on: a B-relative
            // "B.100" string operand resolves to B+100 on the FUNCTIONAL core, IDENTICALLY to the
            // ND-5000 microword (Sweep_TraceOneVector shows OcaEa=0x2064). If either core ever changes
            // its B-relative decode, the STRING corpus (descriptors placed at B+100/B+200/B+300 by
            // SetupStringInitialState) would silently test the wrong addresses again.
            Assert.Multiple(() =>
            {
                Assert.That(ea0, Is.EqualTo(B + 100), "functional decodes B.100 to B+100 (matches the microword)");
                // With the descriptor at B+100 and both strings equal, SCOTR walks the whole 10-byte
                // string -> I1=I2=10 (proves the functional actually READ the descriptor at B+100).
                Assert.That(regs.I1, Is.EqualTo(10u), "functional advanced I1 through the whole string read at B+100");
                Assert.That(regs.I2, Is.EqualTo(10u), "functional advanced I2 through the whole string read at B+100");
            });
        }

        private static void WriteDescriptor(GenericMachineMemory mem, uint addr, uint count, uint baseAddr)
        {
            mem.WriteMemory(addr + 0, (byte)((count >> 24) & 0xFF));
            mem.WriteMemory(addr + 1, (byte)((count >> 16) & 0xFF));
            mem.WriteMemory(addr + 2, (byte)((count >> 8) & 0xFF));
            mem.WriteMemory(addr + 3, (byte)(count & 0xFF));
            mem.WriteMemory(addr + 4, (byte)((baseAddr >> 24) & 0xFF));
            mem.WriteMemory(addr + 5, (byte)((baseAddr >> 16) & 0xFF));
            mem.WriteMemory(addr + 6, (byte)((baseAddr >> 8) & 0xFF));
            mem.WriteMemory(addr + 7, (byte)(baseAddr & 0xFF));
        }
    }
}
