//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Protocol.Transport
{
    /// <summary>
    /// In-process facade over the server — the seam that lets the client's
    /// <c>InProcessTransport</c> call the server's request dispatcher directly
    /// without going through JSON serialisation or a socket.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The Server package's <c>DapDebugSession</c> implements this. The Client
    /// package's <c>InProcessTransport</c> takes an <see cref="IDapRequestSink"/>
    /// in its constructor. Because this interface lives in the Protocol package
    /// (not Server), the Client package has no reference to Server — consumers
    /// can publish a client-only assembly that doesn't drag in the full server.
    /// </para>
    /// <para>
    /// <see cref="SendRequest"/> dispatches synchronously on the caller's thread.
    /// Events are pushed via <see cref="EventEmitted"/> whenever the server
    /// decides to emit one — from any thread inside the server.
    /// </para>
    /// </remarks>
    public interface IDapRequestSink
    {
        /// <summary>Dispatch <paramref name="request"/> synchronously and return the response.</summary>
        DapResponse SendRequest(DapRequest request);

        /// <summary>Fired when the server emits an event (stopped, output, breakpoint, ...).</summary>
        event DapEventEmittedHandler? EventEmitted;

        /// <summary>
        /// Fired when the server issues a reverse request to the client
        /// (<c>runInTerminal</c>, <c>startDebugging</c>). The in-proc transport
        /// uses this to deliver the request to the client; the client replies
        /// via <see cref="DeliverReverseResponse"/>.
        /// </summary>
        event DapReverseRequestEmittedHandler? ReverseRequestEmitted;

        /// <summary>
        /// In-proc client calls this to return the reply for a reverse request
        /// it previously received through <see cref="ReverseRequestEmitted"/>.
        /// </summary>
        /// <param name="response">Response to a previously-received reverse request.</param>
        void DeliverReverseResponse(DapResponse response);
    }

    /// <summary>
    /// Named delegate for <see cref="IDapRequestSink.ReverseRequestEmitted"/>.
    /// </summary>
    /// <param name="request">The reverse request the server is issuing.</param>
    public delegate void DapReverseRequestEmittedHandler(DapRequest request);
}
