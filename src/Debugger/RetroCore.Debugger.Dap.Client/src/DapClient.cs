//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text.Json;
using System.Threading;
using RetroCore.Debugger.Dap.Client.Correlation;
using RetroCore.Debugger.Dap.Client.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Client
{
    /// <summary>
    /// Transport-agnostic DAP client. Send requests, await typed responses,
    /// subscribe to events. The transport is injected — pick any implementation
    /// that matches the deployment (in-process, TCP, Unix socket, named pipe,
    /// stdio) without changing a line of consumer code.
    /// </summary>
    public sealed class DapClient : IDisposable
    {
        private readonly IDapTransport _transport;
        private readonly PendingRequestRegistry _pending = new PendingRequestRegistry();
        private readonly DapEventDispatcher _events = new DapEventDispatcher();
        private readonly int _defaultTimeoutMs;
        private int _nextSeq;
        private bool _disposed;

        /// <summary>Event dispatcher — exposed for advanced scenarios (diagnostics, logging).</summary>
        public DapEventDispatcher EventDispatcher => _events;

        /// <summary>Number of currently-pending requests (useful for assertions in tests).</summary>
        public int PendingCount => _pending.Count;

        /// <summary>Create a client backed by <paramref name="transport"/>.</summary>
        public DapClient(IDapTransport transport, DapClientOptions? options = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            DapClientOptions opts = options ?? new DapClientOptions();
            _defaultTimeoutMs = opts.DefaultRequestTimeoutMs;
            _nextSeq = opts.InitialSeq;

            _transport.MessageReceived += OnMessageReceived;
            _transport.Closed += OnTransportClosed;
        }

        /// <summary>Open the underlying transport.</summary>
        public void Open()
        {
            _transport.Open();
        }

        /// <summary>Send a request and block until the response arrives (or the timeout elapses).</summary>
        /// <typeparam name="TArgs">Argument DTO type.</typeparam>
        /// <param name="command">DAP command name (use <c>DapCommands.*</c> constants).</param>
        /// <param name="arguments">Command arguments.</param>
        /// <param name="timeoutMs">Override the default timeout.</param>
        /// <returns>The raw response — caller inspects <c>Success</c> and deserialises <c>Body</c> if needed.</returns>
        public DapResponse SendRequest<TArgs>(string command, TArgs? arguments, int? timeoutMs = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapClient));
            int seq = Interlocked.Increment(ref _nextSeq);
            DapRequest req = new DapRequest
            {
                Seq = seq,
                Command = command,
                Arguments = arguments,
            };

            PendingRequestSlot slot = _pending.Register(seq);
            _transport.Send(req);

            int wait = timeoutMs ?? _defaultTimeoutMs;
            if (!slot.Wait(wait))
            {
                throw new TimeoutException("DAP request timed out after " + wait + " ms: " + command);
            }
            if (slot.Error != null) throw new InvalidOperationException("DAP request failed: " + command, slot.Error);
            DapResponse? resp = slot.Response;
            if (resp == null) throw new InvalidOperationException("DAP request completed without response: " + command);
            return resp;
        }

        /// <summary>Deserialise <c>body</c> of a response into the typed body type.</summary>
        public static T DeserializeBody<T>(DapResponse response)
        {
            if (response == null) throw new ArgumentNullException(nameof(response));
            if (response.Body is T direct) return direct;
            if (response.Body is JsonElement el)
            {
                T? parsed = el.Deserialize<T>(DapJsonOptions.Default);
                if (parsed == null) throw new JsonException("Response body deserialised to null.");
                return parsed;
            }
            if (response.Body is null) throw new JsonException("Response body was null.");
            byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(response.Body, DapJsonOptions.Default);
            T? roundTrip = JsonSerializer.Deserialize<T>(utf8, DapJsonOptions.Default);
            if (roundTrip == null) throw new JsonException("Response body round-trip deserialised to null.");
            return roundTrip;
        }

        // ── Event pass-through — let callers subscribe directly on DapClient ──

        /// <summary>Fires when the server pushes a <c>stopped</c> event.</summary>
        public event DapStoppedEventHandler? Stopped
        {
            add => _events.Stopped += value;
            remove => _events.Stopped -= value;
        }

        /// <summary>Fires when the server pushes a <c>continued</c> event.</summary>
        public event DapContinuedEventHandler? Continued
        {
            add => _events.Continued += value;
            remove => _events.Continued -= value;
        }

        /// <summary>Fires on <c>output</c>.</summary>
        public event DapOutputEventHandler? Output
        {
            add => _events.Output += value;
            remove => _events.Output -= value;
        }

        /// <summary>Fires on <c>terminated</c>.</summary>
        public event DapTerminatedEventHandler? Terminated
        {
            add => _events.Terminated += value;
            remove => _events.Terminated -= value;
        }

        /// <summary>Fires on <c>initialized</c>.</summary>
        public event DapInitializedEventHandler? Initialized
        {
            add => _events.Initialized += value;
            remove => _events.Initialized -= value;
        }

        /// <summary>Fires on <c>breakpoint</c>.</summary>
        public event DapBreakpointEventHandler? BreakpointChanged
        {
            add => _events.BreakpointChanged += value;
            remove => _events.BreakpointChanged -= value;
        }

        /// <summary>Fires on <c>module</c>.</summary>
        public event DapModuleEventHandler? ModuleChanged
        {
            add => _events.ModuleChanged += value;
            remove => _events.ModuleChanged -= value;
        }

        /// <summary>Fires on <c>thread</c>.</summary>
        public event DapThreadEventHandler? ThreadChanged
        {
            add => _events.ThreadChanged += value;
            remove => _events.ThreadChanged -= value;
        }

        /// <summary>Fires on <c>exited</c>.</summary>
        public event DapExitedEventHandler? Exited
        {
            add => _events.Exited += value;
            remove => _events.Exited -= value;
        }

        /// <summary>Fires on <c>process</c>.</summary>
        public event DapProcessEventHandler? ProcessStarted
        {
            add => _events.ProcessStarted += value;
            remove => _events.ProcessStarted -= value;
        }

        /// <summary>Fires on <c>capabilities</c>.</summary>
        public event DapCapabilitiesEventHandler? CapabilitiesChanged
        {
            add => _events.CapabilitiesChanged += value;
            remove => _events.CapabilitiesChanged -= value;
        }

        /// <summary>Fires on <c>progressStart</c>.</summary>
        public event DapProgressStartEventHandler? ProgressStart
        {
            add => _events.ProgressStart += value;
            remove => _events.ProgressStart -= value;
        }

        /// <summary>Fires on <c>progressUpdate</c>.</summary>
        public event DapProgressUpdateEventHandler? ProgressUpdate
        {
            add => _events.ProgressUpdate += value;
            remove => _events.ProgressUpdate -= value;
        }

        /// <summary>Fires on <c>progressEnd</c>.</summary>
        public event DapProgressEndEventHandler? ProgressEnd
        {
            add => _events.ProgressEnd += value;
            remove => _events.ProgressEnd -= value;
        }

        /// <summary>Fires on <c>invalidated</c>.</summary>
        public event DapInvalidatedEventHandler? Invalidated
        {
            add => _events.Invalidated += value;
            remove => _events.Invalidated -= value;
        }

        /// <summary>Fires on <c>loadedSource</c>.</summary>
        public event DapLoadedSourceEventHandler? LoadedSource
        {
            add => _events.LoadedSource += value;
            remove => _events.LoadedSource -= value;
        }

        /// <summary>Fires on <c>memory</c>.</summary>
        public event DapMemoryEventHandler? MemoryChanged
        {
            add => _events.MemoryChanged += value;
            remove => _events.MemoryChanged -= value;
        }

        // ── Reverse requests (server → client) ────────────────────────

        /// <summary>
        /// Named delegate raised by <see cref="ReverseRequestReceived"/> when
        /// the server issues a reverse request (<c>runInTerminal</c>,
        /// <c>startDebugging</c>). Handlers reply via
        /// <see cref="RespondToReverseRequest"/>.
        /// </summary>
        /// <param name="request">The incoming reverse request.</param>
        public delegate void DapReverseRequestReceivedHandler(DapRequest request);

        /// <summary>
        /// Fires when the server sends a reverse request. Handlers reply via
        /// <see cref="RespondToReverseRequest"/>.
        /// </summary>
        public event DapReverseRequestReceivedHandler? ReverseRequestReceived;

        /// <summary>Reply to a reverse request previously received via <see cref="ReverseRequestReceived"/>.</summary>
        /// <param name="response">The response to deliver back to the server.</param>
        public void RespondToReverseRequest(DapResponse response)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapClient));
            if (response == null) throw new ArgumentNullException(nameof(response));
            _transport.Send(response);
        }

        // ── Internals ─────────────────────────────────────────────────

        private void OnMessageReceived(DapMessage message)
        {
            switch (message)
            {
                case DapResponse resp:
                    _pending.Complete(resp.RequestSeq, resp);
                    return;
                case DapEvent evt:
                    _events.Dispatch(evt);
                    return;
                case DapRequest reverseReq:
                    ReverseRequestReceived?.Invoke(reverseReq);
                    return;
            }
        }

        private void OnTransportClosed(string reason)
        {
            _pending.FailAll(new IOException("DAP transport closed: " + reason));
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _transport.MessageReceived -= OnMessageReceived;
            _transport.Closed -= OnTransportClosed;
            _transport.Dispose();
        }
    }
}
