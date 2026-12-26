//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Times a single <c>Run</c> slice for each compact Macintosh model.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a slice timing test exists at all</b></para>
    /// Reported 2026-09-05: the Macintosh SE shows a white screen, and afterwards RetroCore can
    /// no longer power the machine off, start a different machine, or quit.
    ///
    /// <para>That second half is a HOST-level fault and it has one likely mechanism.
    /// <c>EmulationEngine.TickOnce</c> takes the engine state lock and calls
    /// <c>machine.Run(budget)</c> INSIDE it. Power off, machine switch and quit all go through
    /// <c>EmulationEngine.Invoke</c>, which waits on that same lock. So the application stays
    /// responsive only for as long as one Run slice is short. A model whose slice takes seconds
    /// freezes everything, and no amount of clicking will get through.</para>
    ///
    /// <para>This measures the slice directly, with no host and no threads, so the answer cannot
    /// be blamed on test scaffolding.</para>
    /// </remarks>
    [TestFixture]
    public class MacSeRunSliceTimingTests
    {
        /// <summary>The per-frame budget the engine hands a 7.8336 MHz compact Mac at 60 fps.</summary>
        private const int FrameBudget = 7_833_600 / 60;

        /// <summary>
        /// Reports how long one Run slice takes for each model, and whether Run throws.
        /// </summary>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Timing report; run by name.")]
        public void Report_RunSliceDuration_PerModel()
        {
            string[] models = { "SE", "Plus" };

            for (int m = 0; m < models.Length; m++)
            {
                string model = models[m];
                try
                {
                    MacClassicMachine machine = new MacClassicMachine(model, MacFloppyMode.PatchedRom);

                    // Load the model's REAL ROM, which is what the host does and what the
                    // standalone runs so far have not. The SE retires zero instructions through
                    // the host while running fine here without a ROM, so the ROM is the suspect.
                    string romsDir = RetroCore.Abstractions.Paths.RetroCorePaths
                        .GetMachineRomsRoot("Macintosh");
                    uint want = MacRomLoader.GetExpectedChecksum(model);
                    bool romOk = MacRomLoader.TryLoadRomByChecksum(romsDir, want, out byte[] rom)
                                 && machine.LoadRom(rom);
                    TestContext.Out.WriteLine(model + ": romLoaded=" + romOk
                        + " (checksum 0x" + want.ToString("X8") + ")");

                    machine.Reset();

                    long worst = 0;
                    long total = 0;
                    int slices = 0;
                    string fault = "none";

                    // 1200 slices is twenty seconds of guest time at 60 fps: long
                    // enough to reach the hang the host sees at about 5 to 8 s.
                    for (int i = 0; i < 300; i++)
                    {
                        Stopwatch sw = Stopwatch.StartNew();
                        try
                        {
                            machine.Run(FrameBudget);
                        }
                        catch (Exception ex)
                        {
                            fault = ex.GetType().Name + ": " + ex.Message;
                            sw.Stop();
                            total += sw.ElapsedMilliseconds;
                            slices++;
                            break;
                        }
                        sw.Stop();
                        long ms = sw.ElapsedMilliseconds;
                        if (ms >= 2000)
                        {
                            TestContext.Out.WriteLine(model + ": SLICE " + i + " TOOK " + ms
                                + " ms — this is the hang, reproduced with no host and no threads.");
                            worst = ms;
                            slices++;
                            break;
                        }
                        if (ms > worst) worst = ms;
                        total += ms;
                        slices++;
                    }

                    TestContext.Out.WriteLine(model.PadRight(6)
                        + " slices=" + slices
                        + " totalMs=" + total
                        + " worstSliceMs=" + worst
                        + " avgMs=" + (slices > 0 ? total / slices : 0)
                        + " totalCycles=" + machine.Cpu.TotalCycles
                        + " totalInstr=" + machine.Cpu.TotalInstructionsExecuted
                        + " runState=" + machine.RunState
                        + " fault=" + fault);
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(model.PadRight(6) + " CONSTRUCTION/RESET THREW "
                        + ex.GetType().Name + ": " + ex.Message);
                    TestContext.Out.WriteLine(ex.StackTrace ?? string.Empty);
                }
            }

            Assert.Pass("Reported.");
        }
    }
}
