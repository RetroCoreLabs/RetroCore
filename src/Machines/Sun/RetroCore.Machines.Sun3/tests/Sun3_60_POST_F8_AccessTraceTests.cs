//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Diagnostic: captures every memory access via <see cref="IMemoryStreamer"/>
    /// into a ringbuffer + every DiagLED transition. Always dumps to files so
    /// the trace survives whether the boot reaches POST 0xF8 failure or not.
    /// </summary>
    [TestFixture]
    public class Sun3_60_POST_F8_AccessTraceTests
    {
        private sealed class RingStreamer : IMemoryStreamer
        {
            public bool IsEnabled => true;

            public const int Capacity = 1 << 22; // 4M entries (~96MB) -- enough to span from before LED 0x0D to crash
            public readonly uint[] Addresses = new uint[Capacity];
            public readonly uint[] Values = new uint[Capacity];
            public readonly MemoryAccessType[] Types = new MemoryAccessType[Capacity];
            public long TotalCount;

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
            {
                int slot = (int)(TotalCount & (Capacity - 1));
                Addresses[slot] = address;
                Values[slot] = value;
                Types[slot] = accessType;
                TotalCount++;
            }

            // The Sun-3 reaches OBMEM / OBIO / VME through the bus's memory spaces. This dump is
            // read by address and kind only, as it was before the space was passed, so the space
            // is not kept.
            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
            {
                RecordMemoryAccess(address, value, accessType);
            }
        }

        [Test, Explicit]
        public void DumpAccessTrace_DuringBoot()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            RingStreamer streamer = new RingStreamer();
            machine.Bus.MemoryStreamer = streamer;

            const int batch = 4096;
            const long budget = 200_000_000;
            byte lastLed = 0;
            long retired = 0;

            string outDir = TestContext.CurrentContext.TestDirectory;
            string ledPath = Path.Combine(outDir, "POST_LedTrace.tsv");
            string accessPath = Path.Combine(outDir, "POST_AccessTrace.tsv");

            using (StreamWriter ledFile = new StreamWriter(ledPath))
            {
                ledFile.WriteLine("instr_retired\tled_or_vbr\tdetail");
                uint lastVbr = 0xFFFFFFFFu;
                while (retired < budget)
                {
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;

                    byte led = machine.DiagLed.Register;
                    if (led != lastLed)
                    {
                        ledFile.WriteLine($"{retired}\tLED\t0x{led:X2}");
                        lastLed = led;
                    }
                    uint vbr = machine.M68K.State.VBR;
                    if (vbr != lastVbr)
                    {
                        ledFile.WriteLine($"{retired}\tVBR\t0x{vbr:X8}");
                        lastVbr = vbr;
                    }
                }
            }

            using (StreamWriter accessFile = new StreamWriter(accessPath))
            {
                accessFile.WriteLine("seq\taddress\tvalue\ttype");
                long startSeq = streamer.TotalCount - RingStreamer.Capacity;
                if (startSeq < 0) startSeq = 0;
                for (long seq = startSeq; seq < streamer.TotalCount; seq++)
                {
                    int slot = (int)(seq & (RingStreamer.Capacity - 1));
                    accessFile.WriteLine($"{seq}\t0x{streamer.Addresses[slot]:X8}\t0x{streamer.Values[slot]:X8}\t{streamer.Types[slot]}");
                }
            }

            TestContext.Out.WriteLine($"LED trace:    {ledPath}");
            TestContext.Out.WriteLine($"Access trace: {accessPath}");
            TestContext.Out.WriteLine($"Total accesses: {streamer.TotalCount:N0}");
            TestContext.Out.WriteLine($"Final LED: 0x{lastLed:X2}");
            TestContext.Out.WriteLine($"Final PC:  0x{machine.M68K.State.PC:X8}");
            TestContext.Out.WriteLine($"Final VBR: 0x{machine.M68K.State.VBR:X8}");
            TestContext.Out.WriteLine($"Instr retired: {retired:N0}");
            TestContext.Out.WriteLine($"BWTWO video enabled: {machine.Screens.BuiltIn.VideoEnabled}");
            TestContext.Out.WriteLine($"BWTWO fb write count: {machine.Screens.BuiltIn.FbWriteCount:N0}");
            TestContext.Out.WriteLine($"BWTWO non-zero VRAM bytes: {machine.Screens.BuiltIn.CountNonZeroVramBytes():N0}");
            TestContext.Out.WriteLine($"BWTWO non-FF VRAM bytes: {machine.Screens.BuiltIn.CountNonFFVramBytes():N0}");

            // Dump vector table at PA = VBR. With VBR=0 throughout POST,
            // reads at PA 0x00..0xFF land on RAM (8MB Sun-3 fits in low PA),
            // so any vector the PROM installs early should be visible here.
            uint vbrBase = machine.M68K.State.VBR;
            TestContext.Out.WriteLine($"---- Vector table @ PA=0x{vbrBase:X8} (VBR) ----");
            RetroCore.SystemBus.SystemBus typedBus =
                (RetroCore.SystemBus.SystemBus)machine.Bus;
            for (uint v = 0; v < 8; v++)
            {
                uint pa = vbrBase + v * 4;
                byte b0 = typedBus.ReadPhysical(pa + 0, 0);
                byte b1 = typedBus.ReadPhysical(pa + 1, 0);
                byte b2 = typedBus.ReadPhysical(pa + 2, 0);
                byte b3 = typedBus.ReadPhysical(pa + 3, 0);
                uint val = ((uint)b0 << 24) | ((uint)b1 << 16) | ((uint)b2 << 8) | b3;
                TestContext.Out.WriteLine($"  vec{v,2}  PA=0x{pa:X8} = 0x{val:X8}");
            }

            // Dump segmap entries for the segments the BSS-clear loop touches.
            // Segment 0 (VA 0..0x1FFFF) is the critical one -- if it points
            // to a PMEG that maps to PA 0, the BSS-clear loop zeroes vectors.
            TestContext.Out.WriteLine($"---- Sun-3 MMU context = {machine.MmuChip.Context}, key segmap entries ----");
            ushort[] segsToDump = { 0x000, 0x001, 0x002, 0x7F1, 0x7F7, 0x7FE, 0x7FF };
            foreach (ushort seg in segsToDump)
            {
                uint vaForSeg = (uint)seg << 17;
                byte pmeg = machine.MmuChip.ReadSegmap(vaForSeg);
                TestContext.Out.WriteLine($"  segmap[ctx={machine.MmuChip.Context}, seg=0x{seg:X3}]  VA=0x{vaForSeg:X8}  -> PMEG 0x{pmeg:X2}");
            }

            // Dump PTEs for low VA pages -- these decide where the CPU reads
            // the exception vector table. If pgframe=0, VA 0..0x1FFF maps to
            // physical RAM PA 0..0x1FFF (vectors get clobbered by BSS-clear).
            // If pgframe = PROM-base >> 13 = 0x7F78, VA 0..0x1FFF maps to PROM
            // bytes 0..0x1FFF (where the real vector table lives).
            TestContext.Out.WriteLine($"---- Low-VA PTEs (vector-table region) ----");
            uint[] vasToProbe = { 0x00000000, 0x00002000, 0x00004000, 0x0FEF0000 };
            foreach (uint va in vasToProbe)
            {
                uint pte = machine.MmuChip.ReadPte(va);
                bool valid = (pte & 0x80000000u) != 0;
                uint pgframe = pte & 0x0007_FFFFu;
                uint pgtype = (pte >> 26) & 3;
                uint pa = (pgframe << 13) | (va & 0x1FFFu);
                TestContext.Out.WriteLine($"  VA=0x{va:X8}  PTE=0x{pte:X8}  valid={valid}  pgtype={pgtype}  pgframe=0x{pgframe:X5}  -> PA=0x{pa:X8}");
            }
        }
    }
}
