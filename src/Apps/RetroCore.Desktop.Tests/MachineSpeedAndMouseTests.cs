//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Are machines actually running at the speed they claim, and does the mouse reach the guest?
    /// </summary>
    /// <remarks>
    /// <para><b>Both of these are measurable, not matters of opinion.</b></para>
    /// Speed: the engine already samples the CPU's cumulative cycle counter against the wall clock
    /// (MeasuredClockHz) and knows what the machine advertises (RatedClockHz). The ratio is the
    /// fraction of real time the machine is achieving. Anything far below 100 percent is a machine
    /// that feels sluggish, which is exactly the reported symptom.
    ///
    /// <para>Mouse: pointer movement is injected through IPointerInputMachine — the same call the
    /// UI makes — and the result is read back from the GUEST's own memory, so a pass means the
    /// operating system moved its cursor, not merely that the emulator accepted the event.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class MachineSpeedAndMouseTests
    {
        /// <summary>How long each machine runs before its speed is sampled.</summary>
        /// <remarks>
        /// The engine's own metric window is 500 ms, so a few seconds gives several windows and
        /// leaves the figure past any start-up transient.
        /// </remarks>
        private const int SpeedSampleMs = 6000;

        /// <summary>
        /// Reports declared versus achieved CPU clock for every machine with a display.
        /// </summary>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Speed survey across machines; run by name.")]
        public void Report_DeclaredVersusAchievedClock()
        {
            string[] ids =
            {
                "c128", "c64", "macse", "macclassic",
            };

            List<string> slow = new List<string>();

            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                RetroCoreHost.SuppressBackgroundServices = true;
                RetroCoreHost host = new RetroCoreHost();
                try
                {
                    System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
                    void Cap(string line, bool isError) => lines.Add((isError ? "ERR " : "") + line);
                    host.Output.LineEmitted += Cap;
                    host.RunCommand("machine.start " + id);
                    host.Output.LineEmitted -= Cap;
                    TestContext.Out.WriteLine("   start output: " + string.Join(" | ", lines));
                    TestContext.Out.WriteLine("   engine.IsRunning=" + host.Engine.IsRunning);

                    Stopwatch clock = Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < SpeedSampleMs)
                    {
                        // Drain frames so the exchange never back-pressures the engine and makes
                        // the machine look slower than it is.
                        while (host.Engine.Frames.TryConsume(out _, out _, out _)) { }
                        Thread.Sleep(10);
                    }

                    string state = "?";
                    long cycles = 0;
                    long instr = 0;
                    host.Engine.TryInvoke(() =>
                    {
                        RetroCore.Machines.Base.MachineBase? m = host.Engine.CurrentMachine;
                        if (m != null)
                        {
                            state = m.RunState.ToString() + (m.Cpu == null ? "/CPU-NULL" : "/cpu=" + m.Cpu.GetType().Name);
                            if (m.Cpu != null)
                            {
                                cycles = m.Cpu.TotalCycles;
                                instr = m.Cpu.TotalInstructionsExecuted;
                            }
                        }
                    }, 500);

                    double rated = host.Engine.RatedClockHz;
                    double measured = host.Engine.MeasuredClockHz;
                    double pct = rated > 0.0 ? (measured / rated) * 100.0 : 0.0;

                    string line = id.PadRight(12)
                        + " rated=" + FormatHz(rated)
                        + "  measured=" + FormatHz(measured)
                        + (rated > 0.0 ? ("  = " + pct.ToString("F0") + "% of real time") : "  (no clock declared)")
                        + "  state=" + state + " cycles=" + cycles + " instr=" + instr
                        + "  watchdogTripped=" + host.Engine.WatchdogTripped + "  notice=" + host.Engine.HasNotice
                        + (host.Engine.HasNotice ? (" :: " + host.Engine.NoticeText.Replace(Environment.NewLine, " | ")) : "");

                    if (rated > 0.0 && pct < 90.0) { line += "   <-- SLOW"; slow.Add(id + " " + pct.ToString("F0") + "%"); }
                    TestContext.Out.WriteLine(line);
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(id + " THREW " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    host.Shutdown();
                }
            }

            TestContext.Out.WriteLine(string.Empty);
            TestContext.Out.WriteLine("BELOW 90% OF REAL TIME (" + slow.Count + "): " + string.Join(", ", slow));
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Does pointer movement injected through the host actually move the Mac's cursor?
        /// </summary>
        /// <remarks>
        /// Read from the guest's own low memory, which is where the Mac OS keeps the cursor:
        ///  - $0828 MouseTemp, the raw position the ADB/VIA path writes.
        ///  - $0830 Mouse, the position the OS has accepted.
        /// Checking the guest's memory rather than the emulator's internal state is the difference
        /// between "the mouse works" and "the emulator accepted a mouse event".
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Mouse reach check for the Macs; run by name.")]
        public void Report_MouseReachesTheGuest()
        {
            string[] ids = { "macclassic", "mac512", "mac128", "macse", "macIIci" };

            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                RetroCoreHost.SuppressBackgroundServices = true;
                RetroCoreHost host = new RetroCoreHost();
                try
                {
                    host.RunCommand("machine.start " + id);

                    // Let the ROM get far enough to be running its cursor code.
                    Thread.Sleep(8000);

                    RetroCore.Machines.Base.IPointerInputMachine? pointer = null;
                    host.Engine.Invoke(() =>
                    {
                        pointer = host.Engine.CurrentMachine
                            as RetroCore.Machines.Base.IPointerInputMachine;
                    });

                    if (pointer == null)
                    {
                        TestContext.Out.WriteLine(id.PadRight(12) + " does NOT implement IPointerInputMachine "
                            + "- the host has no way to deliver mouse movement to it at all.");
                        continue;
                    }

                    uint before = ReadGuestMouse(host);

                    // Move it a long way, in many small steps, the way a real hand does. A single
                    // huge delta is not representative: quadrature encoders emit pulses.
                    for (int step = 0; step < 200; step++)
                    {
                        host.Engine.Invoke(() => pointer!.MovePointer(3, 2, false, false));
                        Thread.Sleep(5);
                    }
                    Thread.Sleep(2000);

                    uint after = ReadGuestMouse(host);

                    TestContext.Out.WriteLine(id.PadRight(12)
                        + " guestMouse before=" + Describe(before) + " after=" + Describe(after)
                        + "  moved=" + (before != after));
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(id + " THREW " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    host.Shutdown();
                }
            }

            Assert.Pass("Reported.");
        }

        /// <summary>Reads the Mac OS cursor position out of guest low memory ($0830, Mouse).</summary>
        /// <param name="host">The running host.</param>
        /// <returns>The packed point, or 0 when it could not be read.</returns>
        private static uint ReadGuestMouse(RetroCoreHost host)
        {
            uint value = 0;
            host.Engine.Invoke(() =>
            {
                RetroCore.Machines.Base.MachineBase? machine = host.Engine.CurrentMachine;
                if (machine == null) return;

                // Mouse is a Point: vertical word then horizontal word, big-endian.
                uint v = 0;
                for (int b = 0; b < 4; b++)
                {
                    v = (v << 8) | machine.Bus.ReadMemory((uint)(0x0830 + b));
                }
                value = v;
            });
            return value;
        }

        /// <summary>Renders a packed Mac Point as "v,h".</summary>
        /// <param name="packed">The packed point.</param>
        /// <returns>Readable coordinates.</returns>
        private static string Describe(uint packed)
        {
            int v = (int)(short)((packed >> 16) & 0xFFFF);
            int h = (int)(short)(packed & 0xFFFF);
            return "(" + v + "," + h + ")";
        }

        /// <summary>Formats a frequency in kHz or MHz.</summary>
        /// <param name="hz">Frequency in hertz.</param>
        /// <returns>Readable frequency.</returns>
        private static string FormatHz(double hz)
        {
            if (hz <= 0.0) return "0";
            if (hz >= 1_000_000.0) return (hz / 1_000_000.0).ToString("F2") + " MHz";
            return (hz / 1000.0).ToString("F1") + " kHz";
        }
    }
}
