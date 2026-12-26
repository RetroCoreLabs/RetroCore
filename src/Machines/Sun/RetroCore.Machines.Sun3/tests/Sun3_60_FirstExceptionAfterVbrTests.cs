//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Diagnostic: subscribes to <see cref="MC68KCpu.ExceptionEntered"/>, filters
    /// out the early-POST exceptions (everything fired while <c>VBR == 0</c>), and
    /// dumps the first <see cref="MaxRecorded"/> exception entries to a TSV file.
    /// This is the canonical "find the first faulting instruction in startmon"
    /// probe for the Sun-3/60 boot investigation (post-mmu_init_segments crash).
    /// </summary>
    [TestFixture]
    public class Sun3_60_FirstExceptionAfterVbrTests
    {
        private const int MaxRecorded = 1024;

        private struct ExcRecord
        {
            public long InstrIndex;
            public uint PcAtEntry;
            public uint HandlerPc;
            public uint FaultAddress;
            public uint VbrAtCapture;
            public byte Vector;
        }

        [Test, Explicit]
        public void DumpFirstExceptionsAfterVbrMove()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            ExcRecord[] records = new ExcRecord[MaxRecorded];
            int recordCount = 0;
            long instrCounter = 0;

            machine.M68K.ExceptionEntered += (pcAtEntry, handlerPc, vector, faultAddress) =>
            {
                if (machine.M68K.State.VBR == 0) return;
                if (recordCount >= MaxRecorded) return;

                records[recordCount].InstrIndex = instrCounter;
                records[recordCount].PcAtEntry = pcAtEntry;
                records[recordCount].HandlerPc = handlerPc;
                records[recordCount].FaultAddress = faultAddress;
                records[recordCount].VbrAtCapture = machine.M68K.State.VBR;
                records[recordCount].Vector = vector;
                recordCount++;
            };

            const int batch = 4096;
            const long budget = 200_000_000;
            string stopReason = "budget";
            while (instrCounter < budget)
            {
                long thisBatch = machine.Run(batch);
                instrCounter += thisBatch;
                if (thisBatch == 0) { stopReason = "Run returned 0"; break; }
                if (machine.M68K.State.HaltedFlag != 0) { stopReason = $"HaltedFlag set (DBE), final PC=0x{machine.M68K.State.PC:X8}"; break; }
                if (recordCount >= MaxRecorded) { stopReason = "ringbuffer full"; break; }
            }

            string outDir = TestContext.CurrentContext.TestDirectory;
            string path = Path.Combine(outDir, "POST_FirstExceptions.tsv");
            using (StreamWriter w = new StreamWriter(path))
            {
                w.WriteLine("idx\tinstr\tvector\tpc_at_entry\thandler_pc\tfault_address\tvbr");
                for (int i = 0; i < recordCount; i++)
                {
                    w.WriteLine(
                        $"{i}\t{records[i].InstrIndex}\t{records[i].Vector}\t"
                        + $"0x{records[i].PcAtEntry:X8}\t0x{records[i].HandlerPc:X8}\t"
                        + $"0x{records[i].FaultAddress:X8}\t0x{records[i].VbrAtCapture:X8}");
                }
            }

            TestContext.Out.WriteLine($"Captured {recordCount} exceptions (VBR != 0)");
            TestContext.Out.WriteLine($"Dump: {path}");
            TestContext.Out.WriteLine($"Stop reason: {stopReason}");
            TestContext.Out.WriteLine($"Instructions retired: {instrCounter:N0}");
            TestContext.Out.WriteLine($"Final VBR: 0x{machine.M68K.State.VBR:X8}");
            TestContext.Out.WriteLine($"Final PC:  0x{machine.M68K.State.PC:X8}");
            TestContext.Out.WriteLine($"Final SR/HaltedFlag: 0x{machine.M68K.State.HaltedFlag:X8}");
            TestContext.Out.WriteLine();
            TestContext.Out.WriteLine("First 10 exceptions:");
            int n = recordCount < 10 ? recordCount : 10;
            for (int i = 0; i < n; i++)
            {
                TestContext.Out.WriteLine(
                    $"  [{i,2}] instr={records[i].InstrIndex,12:N0}  vec={records[i].Vector,3}  "
                    + $"pc=0x{records[i].PcAtEntry:X8}  handler=0x{records[i].HandlerPc:X8}  "
                    + $"fault=0x{records[i].FaultAddress:X8}  vbr=0x{records[i].VbrAtCapture:X8}");
            }
        }
    }
}
