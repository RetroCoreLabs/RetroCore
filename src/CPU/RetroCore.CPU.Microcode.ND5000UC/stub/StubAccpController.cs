//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Microcode.ND5000UC.Accp;

namespace RetroCore.CPU.Microcode.ND5000UC.OctobusStub
{
    /// <summary>
    /// Development-time stand-in for the ACCP (MC68000 access processor): observes and
    /// logs everything the microprogram does on the AIB/AOB/AFLAG seam and plays back
    /// scripted replies - no octobus, no fabric.
    /// </summary>
    /// <remarks>
    /// The real ACCP consumes AIB words (resetting AIBF via RAIBF) and delivers messages
    /// through AOB (setting AOBF, optionally ATRAP). This stub:
    ///  - logs every AIB write the microcode makes (<see cref="Log"/>),
    ///  - auto-consumes AIB immediately when <see cref="AutoConsumeAib"/> is set (so
    ///    ACCP_WRITE never blocks), and
    ///  - delivers queued replies (<see cref="EnqueueAobReply"/>) one per AIB write, or
    ///    immediately via <see cref="DeliverNow"/>.
    /// Replaced by the RetroCore OctobusND5000Station-derived controller at phase P4b.
    /// </remarks>
    public sealed class StubAccpController
    {
        private readonly AccessModule _access;
        private readonly Queue<uint> _replies = new Queue<uint>();
        private readonly Queue<bool> _replyTraps = new Queue<bool>();

        /// <summary>
        /// Every observed transfer, in order.
        /// </summary>
        public readonly List<AccpTrafficEntry> Log = new List<AccpTrafficEntry>();

        /// <summary>
        /// When set (default), each AIB write is consumed immediately so the microcode's
        /// ACCP_WRITE handshake never blocks on a busy buffer.
        /// </summary>
        public bool AutoConsumeAib = true;

        /// <summary>
        /// Attaches the stub to an Access Module seam.
        /// </summary>
        /// <param name="access">
        /// The Access Module to observe and drive.
        /// </param>
        public StubAccpController(AccessModule access)
        {
            _access = access;
            access.OnAibWritten += HandleAibWritten;
            access.OnAobRead += HandleAobRead;
        }

        /// <summary>
        /// Queues a reply word delivered into AOB after the NEXT AIB write (the
        /// command-response shape of the ACCP library).
        /// </summary>
        /// <param name="value">
        /// The reply word.
        /// </param>
        /// <param name="trap">
        /// True to assert ATRAP with the delivery.
        /// </param>
        public void EnqueueAobReply(uint value, bool trap)
        {
            _replies.Enqueue(value);
            _replyTraps.Enqueue(trap);
        }

        /// <summary>
        /// Delivers a word into AOB immediately (asynchronous ACCP message, e.g. an
        /// octobus kick forwarded to the microprogram).
        /// </summary>
        /// <param name="value">
        /// The message word.
        /// </param>
        /// <param name="trap">
        /// True to assert ATRAP.
        /// </param>
        public void DeliverNow(uint value, bool trap)
        {
            Log.Add(new AccpTrafficEntry(AccpDirection.ToCpu, value));
            _access.DeliverAob(value, trap);
        }

        private void HandleAibWritten(uint value)
        {
            Log.Add(new AccpTrafficEntry(AccpDirection.ToAccp, value));
            if (AutoConsumeAib)
            {
                _access.TryTakeAib(out _);
            }
            DeliverPending();
        }

        private void HandleAobRead(uint value)
        {
            // The microprogram freed AOB - top up with the next scripted word so
            // multi-word replies (e.g. the two-word boot ASTS_BADAP exchange) flow
            // without an intervening command, exactly like the real ACCP refilling
            // the buffer whenever AOBF is clear.
            DeliverPending();
        }

        private void DeliverPending()
        {
            // Never clobber an unread AOB word - the ACCP may only write when AOBF
            // is clear.
            if (_replies.Count == 0 || _access.AobFull != 0)
            {
                return;
            }
            uint reply = _replies.Dequeue();
            bool trap = _replyTraps.Dequeue();
            Log.Add(new AccpTrafficEntry(AccpDirection.ToCpu, reply));
            _access.DeliverAob(reply, trap);
        }
    }
}
