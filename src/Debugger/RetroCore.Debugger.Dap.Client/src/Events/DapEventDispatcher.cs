//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Client.Events
{
    /// <summary>
    /// Central routing point for every <see cref="DapEvent"/> the client
    /// receives. Deserialises the event body into the concrete type and fires
    /// the matching named delegate.
    /// </summary>
    /// <remarks>
    /// The dispatcher does NOT swallow exceptions thrown by subscribers — a
    /// misbehaving subscriber will surface via the client's message loop
    /// (which routes it into the transport's error path). Prefer defensive
    /// subscriber code over silencing errors at the dispatcher layer.
    /// </remarks>
    public sealed class DapEventDispatcher
    {
        /// <summary>Raised on <c>stopped</c>.</summary>
        public event DapStoppedEventHandler? Stopped;

        /// <summary>Raised on <c>continued</c>.</summary>
        public event DapContinuedEventHandler? Continued;

        /// <summary>Raised on <c>output</c>.</summary>
        public event DapOutputEventHandler? Output;

        /// <summary>Raised on <c>terminated</c>.</summary>
        public event DapTerminatedEventHandler? Terminated;

        /// <summary>Raised on <c>initialized</c>.</summary>
        public event DapInitializedEventHandler? Initialized;

        /// <summary>Raised on <c>breakpoint</c>.</summary>
        public event DapBreakpointEventHandler? BreakpointChanged;

        /// <summary>Raised on <c>module</c>.</summary>
        public event DapModuleEventHandler? ModuleChanged;

        /// <summary>Raised on <c>thread</c>.</summary>
        public event DapThreadEventHandler? ThreadChanged;

        /// <summary>Raised on <c>exited</c>.</summary>
        public event DapExitedEventHandler? Exited;

        /// <summary>Raised on <c>process</c>.</summary>
        public event DapProcessEventHandler? ProcessStarted;

        /// <summary>Raised on <c>capabilities</c>.</summary>
        public event DapCapabilitiesEventHandler? CapabilitiesChanged;

        /// <summary>Raised on <c>progressStart</c>.</summary>
        public event DapProgressStartEventHandler? ProgressStart;

        /// <summary>Raised on <c>progressUpdate</c>.</summary>
        public event DapProgressUpdateEventHandler? ProgressUpdate;

        /// <summary>Raised on <c>progressEnd</c>.</summary>
        public event DapProgressEndEventHandler? ProgressEnd;

        /// <summary>Raised on <c>invalidated</c>.</summary>
        public event DapInvalidatedEventHandler? Invalidated;

        /// <summary>Raised on <c>loadedSource</c>.</summary>
        public event DapLoadedSourceEventHandler? LoadedSource;

        /// <summary>Raised on <c>memory</c>.</summary>
        public event DapMemoryEventHandler? MemoryChanged;

        /// <summary>Route <paramref name="evt"/> to the matching typed event handler.</summary>
        public void Dispatch(DapEvent evt)
        {
            switch (evt.Event)
            {
                case DapEventNames.Initialized:
                    Initialized?.Invoke();
                    return;
                case DapEventNames.Stopped:
                    Stopped?.Invoke(Deserialize<StoppedEventBody>(evt.Body));
                    return;
                case DapEventNames.Continued:
                    Continued?.Invoke(Deserialize<ContinuedEventBody>(evt.Body));
                    return;
                case DapEventNames.Output:
                    Output?.Invoke(Deserialize<OutputEventBody>(evt.Body));
                    return;
                case DapEventNames.Terminated:
                    Terminated?.Invoke(TryDeserialize<TerminatedEventBody>(evt.Body));
                    return;
                case DapEventNames.Exited:
                    Exited?.Invoke(Deserialize<ExitedEventBody>(evt.Body));
                    return;
                case DapEventNames.Thread:
                    ThreadChanged?.Invoke(Deserialize<ThreadEventBody>(evt.Body));
                    return;
                case DapEventNames.Module:
                    ModuleChanged?.Invoke(Deserialize<ModuleEventBody>(evt.Body));
                    return;
                case DapEventNames.Breakpoint:
                    BreakpointChanged?.Invoke(Deserialize<BreakpointEventBody>(evt.Body));
                    return;
                case DapEventNames.Process:
                    ProcessStarted?.Invoke(Deserialize<ProcessEventBody>(evt.Body));
                    return;
                case DapEventNames.Capabilities:
                    CapabilitiesChanged?.Invoke(Deserialize<CapabilitiesEventBody>(evt.Body));
                    return;
                case DapEventNames.ProgressStart:
                    ProgressStart?.Invoke(Deserialize<ProgressStartEventBody>(evt.Body));
                    return;
                case DapEventNames.ProgressUpdate:
                    ProgressUpdate?.Invoke(Deserialize<ProgressUpdateEventBody>(evt.Body));
                    return;
                case DapEventNames.ProgressEnd:
                    ProgressEnd?.Invoke(Deserialize<ProgressEndEventBody>(evt.Body));
                    return;
                case DapEventNames.Invalidated:
                    Invalidated?.Invoke(Deserialize<InvalidatedEventBody>(evt.Body));
                    return;
                case DapEventNames.LoadedSource:
                    LoadedSource?.Invoke(Deserialize<LoadedSourceEventBody>(evt.Body));
                    return;
                case DapEventNames.Memory:
                    MemoryChanged?.Invoke(Deserialize<MemoryEventBody>(evt.Body));
                    return;
            }
            // Unknown events are intentionally ignored — forward-compatibility with newer
            // DAP spec revisions or adapter-specific custom events the client doesn't know.
        }

        private static T Deserialize<T>(object? body)
        {
            if (body is T direct) return direct;
            if (body is JsonElement json)
            {
                T? result = json.Deserialize<T>(DapJsonOptions.Default);
                if (result == null) throw new JsonException("DAP event body deserialized to null.");
                return result;
            }
            if (body is null) throw new JsonException("DAP event body is null when one was expected.");
            // Fallback: round-trip through JSON.
            byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(body, DapJsonOptions.Default);
            T? roundTrip = JsonSerializer.Deserialize<T>(utf8, DapJsonOptions.Default);
            if (roundTrip == null) throw new JsonException("DAP event body round-trip deserialized to null.");
            return roundTrip;
        }

        private static T? TryDeserialize<T>(object? body)
            where T : class
        {
            if (body is null) return null;
            if (body is T direct) return direct;
            if (body is JsonElement json) return json.Deserialize<T>(DapJsonOptions.Default);
            byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(body, DapJsonOptions.Default);
            return JsonSerializer.Deserialize<T>(utf8, DapJsonOptions.Default);
        }
    }
}
