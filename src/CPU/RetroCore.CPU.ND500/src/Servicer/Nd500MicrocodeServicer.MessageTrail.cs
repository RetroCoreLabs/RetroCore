//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>The lines written about the messages, newest last, and why the last one was declined.</summary>
        private sealed class MessageTrail
        {
            /// <summary>
            /// One line per accepted mailbox message, in arrival order, capped at 128. Fields match
            /// the microword load log's EV ACTIVATE lines so the two lanes can be diffed directly.
            /// </summary>
            public readonly System.Collections.Generic.List<string> MessageLog =
                new System.Collections.Generic.List<string>();

            /// <summary>
            /// The most recent "... DECLINED ..." line, captured in <see cref="NoteMessage"/> and
            /// quoted in the storm report so it names the bug rather than the MICFU number.
            /// </summary>
            public string LastDeclineReason { get; private set; }

            /// <summary>Cap on <see cref="MessageLog"/>, kept as a RING - see <see cref="NoteMessage"/>.</summary>
            private const int MessageLogMax = 400;

            /// <summary>
            /// Appends one line to <see cref="MessageLog"/>, dropping the OLDEST when full.
            /// </summary>
            /// <remarks>
            /// A RING, not a first-N cap. A `Count &lt; N` guard fills during the swapper's image
            /// delivery - dozens of 13B/14B copies before anything interesting - and then records
            /// nothing at all for PLACE-DOMAIN, which is where the failure is. Measured: the first
            /// version of this log held 128 entries and contained no PHYSWR answer whatsoever.
            /// Same trap as the diagnostic rings note: keep the MOST RECENT, because the event of
            /// interest is late.
            /// </remarks>
            /// <param name="line">The line to record.</param>
            public void NoteMessage(string line)
            {
                MessageLog.Add(line);
                if (MessageLog.Count > MessageLogMax)
                {
                    MessageLog.RemoveAt(0);
                }

                // REMEMBER THE LAST DECLINE REASON, for the decline-storm report below.
                //
                // WHY THE REASON AND NOT JUST THE MICFU: both livelocks this week were MICFU 0o10.
                // Only the reason separates them - "unimplemented on ND500" from "bytes=0" - so a
                // report naming the number alone identifies the road and not the bug. Capturing it
                // here rather than at each decline site means the eight existing DECLINED messages
                // feed the storm report without being touched, and any new one does too for free.
                if (line != null && line.IndexOf("DECLINED", System.StringComparison.Ordinal) >= 0)
                    LastDeclineReason = line.Trim();
            }
        }
    }
}
