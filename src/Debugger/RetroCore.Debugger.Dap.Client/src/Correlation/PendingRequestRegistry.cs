//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Client.Correlation
{
    /// <summary>
    /// Thread-safe map from request <c>Seq</c> → <see cref="PendingRequestSlot"/>.
    /// <see cref="DapClient"/> uses this to match incoming responses back to
    /// outgoing requests.
    /// </summary>
    public sealed class PendingRequestRegistry
    {
        private readonly ConcurrentDictionary<int, PendingRequestSlot> _pending = new ConcurrentDictionary<int, PendingRequestSlot>();

        /// <summary>Register a new pending request and return its wait slot.</summary>
        public PendingRequestSlot Register(int seq)
        {
            PendingRequestSlot slot = new PendingRequestSlot(seq);
            if (!_pending.TryAdd(seq, slot))
            {
                throw new InvalidOperationException("A pending request with seq " + seq + " already exists.");
            }
            return slot;
        }

        /// <summary>Deliver a response to the matching pending slot, if one exists.</summary>
        /// <returns>True if a slot was completed; false if the response was unexpected.</returns>
        public bool Complete(int requestSeq, DapResponse response)
        {
            if (_pending.TryRemove(requestSeq, out PendingRequestSlot? slot))
            {
                slot.Complete(response);
                return true;
            }
            return false;
        }

        /// <summary>Fail every currently-pending slot (typically on transport disconnect).</summary>
        public void FailAll(Exception error)
        {
            // Snapshot keys to avoid mutating during enumeration; avoid LINQ + foreach per coding standards.
            int count = _pending.Count;
            if (count == 0) return;
            int[] seqs = new int[count];
            ICollection<int> keys = _pending.Keys;
            // Can't index a concurrent dictionary's keys; copy via CopyTo.
            keys.CopyTo(seqs, 0);
            for (int i = 0; i < seqs.Length; i++)
            {
                if (_pending.TryRemove(seqs[i], out PendingRequestSlot? slot))
                {
                    slot.Fail(error);
                }
            }
        }

        /// <summary>Number of currently-pending requests.</summary>
        public int Count => _pending.Count;
    }
}
