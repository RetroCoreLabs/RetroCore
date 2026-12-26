//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Client.Correlation
{
    /// <summary>
    /// Single pending-request record kept in the registry. Blocks the caller
    /// via a <see cref="ManualResetEventSlim"/> until the matching response
    /// (or a timeout / disconnect) arrives.
    /// </summary>
    /// <remarks>
    /// One allocation per in-flight request. Acceptable: debug sessions send
    /// O(tens) of requests per second, so the allocator is never the hot path.
    /// </remarks>
    public sealed class PendingRequestSlot
    {
        private readonly ManualResetEventSlim _gate = new ManualResetEventSlim(initialState: false);

        /// <summary>Sequence number of the request being waited on.</summary>
        public int Seq { get; }

        /// <summary>The response once received; null until <see cref="Complete"/> is called.</summary>
        public DapResponse? Response { get; private set; }

        /// <summary>Error, when the slot completed via disconnect / exception instead of a real response.</summary>
        public System.Exception? Error { get; private set; }

        /// <summary>Create a pending slot for <paramref name="seq"/>.</summary>
        public PendingRequestSlot(int seq)
        {
            Seq = seq;
        }

        /// <summary>Block until the response arrives or the timeout elapses.</summary>
        /// <returns>True if the response arrived; false on timeout.</returns>
        public bool Wait(int timeoutMs)
        {
            return _gate.Wait(timeoutMs);
        }

        /// <summary>Unblock <see cref="Wait"/> with a response.</summary>
        public void Complete(DapResponse response)
        {
            Response = response;
            _gate.Set();
        }

        /// <summary>Unblock <see cref="Wait"/> with a failure.</summary>
        public void Fail(System.Exception error)
        {
            Error = error;
            _gate.Set();
        }
    }
}
