//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.NDBus;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// RTC commands - health of the ND-100 real-time clock: <c>nd100.rtc.status</c> and <c>nd100.rtc.reset</c>.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        // What "nd100.rtc.reset" last zeroed, so "nd100.rtc.status" can say where the count starts. A later
        // clock restart by SINTRAN zeroes the counters again and takes over that line.
        private NDBusRTC? _rtcResetDevice;
        private long _rtcResetAtRestartCount;
        private DateTime _rtcResetTime;

        /// <summary>Finds the real-time clock on the current ND-100 machine, or null.</summary>
        private static NDBusRTC? FindNd100Rtc(ICommandContext ctx)
        {
            ND100Machine? machine = ctx.Host as ND100Machine;
            IReadOnlyList<IIODevice16>? devs = machine?.mem?.GetIODevices16();
            if (devs == null) return null;
            for (int i = 0; i < devs.Count; i++)
                if (devs[i] is NDBusRTC rtc) return rtc;
            return null;
        }

        /// <summary>
        /// The lines "nd100.rtc.status" prints for one clock device. Kept apart from the command so
        /// the text can be checked without a console.
        /// </summary>
        /// <param name="rtc">The clock device.</param>
        /// <param name="resetNote">Text for the "counted since" line when "nd100.rtc.reset" was the
        /// last thing to zero the counters, otherwise null.</param>
        public static string[] FormatRtcStatus(NDBusRTC rtc, string? resetNote)
        {
            if (!rtc.WallClockPacing)
            {
                return new[]
                {
                    "RTC: CPU ticks, one pulse per fixed number of clock ticks (Config rtc ticks). "
                    + "The pulse counters only run on the wall clock (nd100.config.set rtc wall)."
                };
            }

            long due = System.Threading.Interlocked.Read(ref rtc.PulsesDue);
            long raised = System.Threading.Interlocked.Read(ref rtc.PulsesRaised);
            long lostPending = System.Threading.Interlocked.Read(ref rtc.PulsesLostWhilePending);
            long whileOff = System.Threading.Interlocked.Read(ref rtc.PulsesWhileInterruptOff);
            long dropped = System.Threading.Interlocked.Read(ref rtc.PulsesDroppedByCatchupLimit);
            long late = System.Threading.Interlocked.Read(ref rtc.PulsesLate);
            long maxLag = System.Threading.Interlocked.Read(ref rtc.MaxLagMs);
            long restarts = System.Threading.Interlocked.Read(ref rtc.ClockRestarts);

            string since =
                resetNote != null ? resetNote
                : restarts > 0 ? "counted since SINTRAN restarted the clock (restart no. " + restarts + ")"
                : "counted since wall-clock pacing was selected (SINTRAN has not restarted the clock)";

            // Numbers are right-aligned in one column, five wide or as wide as the largest needs.
            int width = Math.Max(5, due.ToString().Length + 1);

            // The last line names two different things and keeps them apart.
            //   lost  the ND-100 never got the pulse: it came due while the previous one was
            //         still pending, or it was thrown away after a stall of more than 200 ms.
            //   late  the ND-100 did get the pulse, but more than 20 ms after it was due - the
            //         clock was not looked at for a while and then caught up in a burst.
            // A late pulse is not a lost one (SINTRAN's clock keeps the right time), but a clock
            // that should go off every 20 ms and does not is still worth seeing in the verdict.
            long lost = lostPending + dropped;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string lateText = late == 0
                ? "0 delivered late"
                : late + " delivered late (" + (late * 100.0 / due).ToString("0.0", inv) + " %), worst " + maxLag + " ms";
            string verdict;
            if (due == 0)
                verdict = "  -> no pulse has come due yet";
            else if (lost == 0 && late == 0)
                verdict = "  -> no pulse lost, none late (" + due + " due)";
            else if (lost == 0)
                verdict = "  -> 0 lost, " + lateText;
            else
                verdict = "  -> " + lost + " of " + due + " pulses lost ("
                    + (lost * 100.0 / due).ToString("0.0", inv) + " %), " + lateText;

            return new[]
            {
                "RTC: wall clock, 50 pulses per second (nd100.config.set rtc wall)",
                "  " + since,
                "  " + "due".PadRight(19) + due.ToString().PadLeft(width),
                "  " + "raised".PadRight(19) + raised.ToString().PadLeft(width),
                "  " + "lost while pending".PadRight(19) + lostPending.ToString().PadLeft(width)
                     + "   <- previous pulse not identified within 20 ms",
                "  " + "while interrupt off".PadRight(19) + whileOff.ToString().PadLeft(width),
                "  " + "dropped after stall".PadRight(19) + dropped.ToString().PadLeft(width)
                     + (dropped > 0 ? "   <- the clock was not looked at for over 1 s" : ""),
                "  " + "late (over 20 ms)".PadRight(19) + late.ToString().PadLeft(width)
                     + "   max lag " + maxLag + " ms",
                verdict
            };
        }

        /// <summary>The "counted since" text after an "nd100.rtc.reset", or null when it no longer applies.</summary>
        private string? RtcResetNote(NDBusRTC rtc)
        {
            if (!ReferenceEquals(rtc, _rtcResetDevice)) return null;
            if (System.Threading.Interlocked.Read(ref rtc.ClockRestarts) != _rtcResetAtRestartCount) return null;
            return "counted since 'nd100.rtc.reset' at " + _rtcResetTime.ToString("HH:mm:ss");
        }

        /// <summary>
        /// Show the health of the ND-100 real-time clock. Command: nd100.rtc.status
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.rtc.status", Description = "Show real-time clock health (pulses due, raised, lost)")]
        public void RtcStatus(ICommandContext ctx)
        {
            NDBusRTC? rtc = FindNd100Rtc(ctx);
            if (rtc == null)
            {
                ctx.Output.WriteError("nd100.rtc.status: the current machine has no ND-100 real-time clock.");
                return;
            }

            // Selecting wall-clock pacing zeroes the counters too, so an "nd100.rtc.reset" made before
            // the clock was last seen on CPU ticks no longer marks where the count starts.
            if (!rtc.WallClockPacing)
                _rtcResetDevice = null;

            string[] lines = FormatRtcStatus(rtc, RtcResetNote(rtc));
            for (int i = 0; i < lines.Length; i++)
                ctx.Output.WriteLine(lines[i]);
        }

        /// <summary>
        /// Set the clock's pulse counters to zero. Command: nd100.rtc.reset
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.rtc.reset", Description = "Set the real-time clock pulse counters to zero")]
        public void RtcReset(ICommandContext ctx)
        {
            NDBusRTC? rtc = FindNd100Rtc(ctx);
            if (rtc == null)
            {
                ctx.Output.WriteError("nd100.rtc.reset: the current machine has no ND-100 real-time clock.");
                return;
            }

            if (!rtc.WallClockPacing)
            {
                ctx.Output.WriteLine("nd100.rtc.reset: nothing to reset. The pulse counters only run on the wall clock (nd100.config.set rtc wall).");
                return;
            }

            rtc.ResetPacingCounters();
            _rtcResetDevice = rtc;
            _rtcResetAtRestartCount = System.Threading.Interlocked.Read(ref rtc.ClockRestarts);
            _rtcResetTime = DateTime.Now;
            ctx.Output.WriteLine("RTC pulse counters set to zero. Pulses are counted from now.");
        }
    }
}
