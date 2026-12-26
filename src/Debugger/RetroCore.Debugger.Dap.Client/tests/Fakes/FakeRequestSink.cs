//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Client.Tests.Fakes
{
    /// <summary>
    /// Stub <see cref="IDapRequestSink"/> used for client-side unit tests.
    /// Records every received request and returns caller-configured responses.
    /// </summary>
    public sealed class FakeRequestSink : IDapRequestSink
    {
        /// <summary>Every request that's been dispatched to this sink.</summary>
        public List<DapRequest> Received { get; } = new List<DapRequest>();

        /// <summary>Responder invoked for each incoming request; override to control the response shape.</summary>
        public Func<DapRequest, DapResponse> Responder { get; set; } = r => new DapResponse
        {
            Seq = 1000,
            RequestSeq = r.Seq,
            Command = r.Command,
            Success = true,
        };

        /// <inheritdoc/>
        public DapResponse SendRequest(DapRequest request)
        {
            Received.Add(request);
            return Responder(request);
        }

        /// <inheritdoc/>
        public event DapEventEmittedHandler? EventEmitted;

        /// <inheritdoc/>
        public event DapReverseRequestEmittedHandler? ReverseRequestEmitted;

        /// <summary>Captures every reverse-response the client hands back via <see cref="DeliverReverseResponse"/>.</summary>
        public List<DapResponse> ReverseResponses { get; } = new List<DapResponse>();

        /// <inheritdoc/>
        public void DeliverReverseResponse(DapResponse response)
        {
            ReverseResponses.Add(response);
        }

        /// <summary>Test helper — raise an event through the sink.</summary>
        public void RaiseEvent(DapEvent evt)
        {
            EventEmitted?.Invoke(evt);
        }

        /// <summary>Test helper — raise a reverse request through the sink.</summary>
        public void RaiseReverseRequest(DapRequest request)
        {
            ReverseRequestEmitted?.Invoke(request);
        }
    }
}
