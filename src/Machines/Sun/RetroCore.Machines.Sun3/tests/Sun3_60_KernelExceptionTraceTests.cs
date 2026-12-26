//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Subscribes to <c>MC68KCpu.ExceptionEntered</c> and reports the first
    /// kernel-side exception during the SunOS 4.1.1 boot. The SCSI-byte
    /// verification test proved the kernel executes correct vmunix bytes;
    /// this fixture answers WHICH exception class causes the kernel to bounce
    /// into the PROM trap handler and ultimately double-fault.
    /// </summary>
    /// <remarks>
    /// <para>The trace filter is: vector entry with the faulting PC in the
    /// kernel-virtual range (<c>0x0E000000..0x0E1FFFFF</c>). Everything else
    /// (PROM POST exceptions, autoboot internals, repeated trap re-entries)
    /// is buffered for context but not the headline.</para>
    ///
    /// <para>Common 68020 vector numbers we expect to see:</para>
    /// <list type="bullet">
    ///   <item><description><b>2</b> bus error -- MMU translation fault or unmapped PA</description></item>
    ///   <item><description><b>3</b> address error -- odd PC / misaligned word access</description></item>
    ///   <item><description><b>4</b> illegal instruction</description></item>
    ///   <item><description><b>8</b> privilege violation -- supervisor-only opcode in user mode</description></item>
    ///   <item><description><b>10 / 11</b> line 1010 / line 1111 emulator (unimplemented opcode)</description></item>
    ///   <item><description><b>13</b> coprocessor protocol violation</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public sealed class Sun3_60_KernelExceptionTraceTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        private const long MaxInstructions = 1_500_000_000L;
        private const int BatchSize = 4096;
        private const uint KernelVirtualLow = 0x0E000000u;
        private const uint KernelVirtualHigh = 0x0E200000u;
        private const uint PromLow = 0x0FEF0000u;
        private const uint PromHigh = 0x0FF00000u;

        /// <summary>Capacity for the full exception event log. Each entry is small (24 bytes).</summary>
        private const int LogCapacity = 1024;

        private readonly struct ExceptionEvent
        {
            public readonly long Instr;
            public readonly uint PcAtEntry;
            public readonly uint HandlerPc;
            public readonly byte Vector;
            public readonly uint FaultAddress;

            public ExceptionEvent(long instr, uint pc, uint handler, byte vec, uint fault)
            {
                Instr = instr;
                PcAtEntry = pc;
                HandlerPc = handler;
                Vector = vec;
                FaultAddress = fault;
            }
        }

        [Test]
        public void Sun3_60_KernelExceptionTrace_ReportsFirstKernelException()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);

            // Exception capture state -- shared between subscriber and main loop.
            long retired = 0;
            var allExceptions = new List<ExceptionEvent>(LogCapacity);
            int firstKernelExceptionIndex = -1;
            int[] vectorCounts = new int[256];

            RetroCore.CPU.MC68K.Mc68KExceptionEnteredHandler probe =
                (pcAtEntry, handlerPc, vector, faultAddress) =>
                {
                    vectorCounts[vector]++;
                    if (allExceptions.Count < LogCapacity)
                    {
                        allExceptions.Add(new ExceptionEvent(retired, pcAtEntry, handlerPc, vector, faultAddress));
                    }
                    if (firstKernelExceptionIndex < 0
                        && pcAtEntry >= KernelVirtualLow && pcAtEntry < KernelVirtualHigh)
                    {
                        firstKernelExceptionIndex = allExceptions.Count - 1;
                    }
                };

            machine.M68K.ExceptionEntered += probe;

            try
            {
                machine.Reset();

                while (retired < MaxInstructions)
                {
                    int remaining = (int)(MaxInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;

                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }
            }
            finally
            {
                machine.M68K.ExceptionEntered -= probe;
            }

            // ── Build report ──────────────────────────────────────────────
            StringBuilder sb = new StringBuilder(8192);
            sb.AppendLine();
            sb.AppendLine("================================================================");
            sb.AppendLine(" Sun-3/60 + SunOS 4.1.1 kernel exception trace");
            sb.AppendLine("================================================================");
            sb.AppendLine("  retired instructions   : " + retired.ToString("N0"));
            sb.AppendLine("  total exceptions       : " + allExceptions.Count
                          + (allExceptions.Count >= LogCapacity ? " (log capped)" : ""));
            sb.AppendLine("  HaltedFlag             : " + machine.M68K.State.HaltedFlag);
            sb.AppendLine("  final PC               : 0x" + machine.M68K.State.PC.ToString("X8"));

            sb.AppendLine();
            sb.AppendLine("---- Exception counts by vector ----");
            for (int v = 0; v < 256; v++)
            {
                if (vectorCounts[v] == 0) continue;
                string name = VectorName((byte)v);
                sb.AppendLine("  vec " + v.ToString().PadLeft(3) + " (" + name + ")"
                              + " : " + vectorCounts[v].ToString("N0"));
            }

            sb.AppendLine();
            if (firstKernelExceptionIndex >= 0)
            {
                sb.AppendLine("---- FIRST KERNEL-SIDE EXCEPTION (the smoking gun) ----");
                ExceptionEvent first = allExceptions[firstKernelExceptionIndex];
                sb.AppendLine("  index in event log     : " + firstKernelExceptionIndex);
                sb.AppendLine("  retired @ entry        : " + first.Instr.ToString("N0"));
                sb.AppendLine("  vector                 : " + first.Vector + " (" + VectorName(first.Vector) + ")");
                sb.AppendLine("  faulting PC            : 0x" + first.PcAtEntry.ToString("X8"));
                sb.AppendLine("  handler PC             : 0x" + first.HandlerPc.ToString("X8"));
                sb.AppendLine("  fault address          : 0x" + first.FaultAddress.ToString("X8")
                              + (first.Vector == 2 || first.Vector == 3 || first.Vector == 56 ? "" : " (unused for this vector)"));
            }
            else
            {
                sb.AppendLine("---- NO kernel-side exception observed ----");
                sb.AppendLine("  No exception fired with faulting PC in 0x"
                              + KernelVirtualLow.ToString("X8") + "..0x"
                              + KernelVirtualHigh.ToString("X8") + ".");
                sb.AppendLine("  Either the kernel never crashed within the budget, or the");
                sb.AppendLine("  crash happened via a non-exception mechanism (explicit halt,");
                sb.AppendLine("  CPU branch to address 0, etc.).");
            }

            sb.AppendLine();
            sb.AppendLine("---- LAST 16 exceptions (most recent at bottom) ----");
            int start = allExceptions.Count > 16 ? allExceptions.Count - 16 : 0;
            for (int i = start; i < allExceptions.Count; i++)
            {
                ExceptionEvent e = allExceptions[i];
                string mark = (i == firstKernelExceptionIndex) ? " <-- FIRST KERNEL" : "";
                sb.AppendLine("  #" + i.ToString().PadLeft(4)
                              + " @" + e.Instr.ToString("N0").PadLeft(15)
                              + "  vec=" + e.Vector.ToString().PadLeft(3)
                              + "  pc=0x" + e.PcAtEntry.ToString("X8")
                              + "  handler=0x" + e.HandlerPc.ToString("X8")
                              + "  fault=0x" + e.FaultAddress.ToString("X8")
                              + mark);
            }

            sb.AppendLine("================================================================");

            string report = sb.ToString();
            TestContext.Out.WriteLine(report);
            string reportPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "Sun3_KernelExceptionTrace.txt");
            try { File.WriteAllText(reportPath, report); } catch { /* best effort */ }
            TestContext.Out.WriteLine("Report saved to: " + reportPath);

            Assert.Pass("Diagnostic complete. See report above.");
        }

        private static string VectorName(byte v)
        {
            return v switch
            {
                0 => "Reset SP",
                1 => "Reset PC",
                2 => "BUS ERROR",
                3 => "ADDR ERROR",
                4 => "ILLEGAL",
                5 => "DIV BY ZERO",
                6 => "CHK",
                7 => "TRAPV",
                8 => "PRIVILEGE",
                9 => "TRACE",
                10 => "LINE 1010",
                11 => "LINE 1111",
                13 => "COPROC PROTOCOL",
                14 => "FORMAT ERROR",
                15 => "UNINIT INT",
                24 => "SPURIOUS",
                25 => "AUTOVEC IRQ1",
                26 => "AUTOVEC IRQ2",
                27 => "AUTOVEC IRQ3",
                28 => "AUTOVEC IRQ4",
                29 => "AUTOVEC IRQ5",
                30 => "AUTOVEC IRQ6",
                31 => "AUTOVEC IRQ7/NMI",
                56 => "PMMU CONFIG",
                _ when v >= 32 && v <= 47 => "TRAP #" + (v - 32),
                _ when v >= 64 && v <= 255 => "USER " + v,
                _ => "?",
            };
        }
    }
}
