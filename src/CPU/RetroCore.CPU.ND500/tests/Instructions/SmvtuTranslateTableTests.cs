//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// LOCK for the STRING translate-table operand fix (2026-07-28).
    ///
    /// SMVTU / SMVTR / SCOTR take a "&lt;trans table/aa/BY&gt;" operand: an ADDRESS operand whose
    /// EFFECTIVE ADDRESS is the translation-table base. The functional CpuND500 previously read the
    /// table base with ReadOperandValue (the WORD stored AT that address) instead of the effective
    /// address, so it dereferenced a bogus pointer and every translate returned 0. For SMVTU - whose
    /// move is gated on "translated != 0" - that meant the destination index I2 never advanced
    /// (golden I2=0 while the ND-5000 microword and nd500x, which both use operand.effective_address,
    /// produced I2=10). This test uses a NON-identity table (every byte -&gt; 'A') so it fails hard
    /// with the old contents-as-address bug and passes only when the table base is the operand EA.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class SmvtuTranslateTableTests
    {
        [Test]
        public void Smvtu_UsesOperandEffectiveAddress_AsTranslateTableBase()
        {
            var mem = new GenericMachineMemory(16 * 1024 * 1024);
            var systemBus = new SystemBusAdapter(mem);
            var cpu = new CpuND500(new Registers(), systemBus);
            var regs = cpu.regs;

            const uint B = 0x2000;
            const uint srcData = 0x4000;
            const uint dstData = 0x5000;
            const byte MAPPED = 0x41; // 'A' - what every source byte translates to

            regs.B = B;
            regs.I1 = 0;
            regs.I2 = 0;
            regs.PC = 0x1000;

            // BY SMVTU B.100, B.200, B.300  (opcode 0xFD75; operand bytes identical to the corpus).
            byte[] code = { 0xFD, 0x75, 0x59, 0x72, 0xC2, 0x01, 0x2C };
            for (uint i = 0; i < code.Length; i++) mem.WriteMemory(0x1000 + i, code[i]);

            // Source descriptor @ B+100 {count=10, base=srcData}; dest descriptor @ B+200 {count=10}.
            WriteDescriptor(mem, B + 100, 10, srcData);
            WriteDescriptor(mem, B + 200, 10, dstData);

            // NON-identity translate table @ B+300: EVERY byte maps to 'A'. If the core instead used
            // the WORD stored at B+300 (0x41414141...) as the table base it would read unrelated
            // memory -> translated 0 -> nothing moved. Full 256 entries so any source byte is valid.
            for (uint k = 0; k < 256; k++) mem.WriteMemory(B + 300 + k, MAPPED);

            // Source string = 1..10 (all non-zero, none translating to the ESCAPE char).
            for (uint k = 0; k < 10; k++) mem.WriteMemory(srcData + k, (byte)(k + 1));
            for (uint k = 0; k < 10; k++) mem.WriteMemory(dstData + k, 0);

            long guard = 0;
            do { cpu.ExecuteOneClockCycle(false); guard++; }
            while (regs.Cycles > 0 && guard < 10000);

            Assert.Multiple(() =>
            {
                // All 10 source bytes translate to 'A' (non-zero) so all 10 move: I1=I2=10.
                Assert.That(regs.I1, Is.EqualTo(10u), "source index advanced through the whole string");
                Assert.That(regs.I2, Is.EqualTo(10u), "dest index advanced - translated bytes were actually moved");
                for (uint k = 0; k < 10; k++)
                    Assert.That(mem.ReadMemory(dstData + k), Is.EqualTo(MAPPED),
                        $"dest[{k}] holds the translated byte from the table at the operand EA");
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
