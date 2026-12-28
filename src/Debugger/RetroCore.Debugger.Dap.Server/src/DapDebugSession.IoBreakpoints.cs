//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Server.Breakpoints;

namespace RetroCore.Debugger.Dap.Server
{
    // Break points on I/O ports.
    //
    // A client sets one as a data break point whose id is "io:" and the port number
    // (io:0x1C0, io:448): on a read of the port, a write to it, or both. It can carry a
    // condition, a hit count and a log message like any other; in those, ADDRESS is the port
    // and VALUE what is written or was read.
    //
    // Where the accesses come from: the shared bus tells about every I/O access that goes
    // through it, and the session listens while it holds an I/O break point - to the byte-wide
    // ports (ISystemBus.IOAccessed) and, on a bus that has them, to the 16-bit word ports
    // (IWordIoAccessSource.IOWordAccessed, the ND-100's IOX instruction).
    public sealed partial class DapDebugSession
    {
        /// <summary>The start of a data break point id that means "an I/O port": <c>io:0x1C0</c>.</summary>
        internal const string IoDataIdPrefix = "io:";

        private struct IoBreakpointEntry
        {
            public uint Port;
            public bool OnRead;
            public bool OnWrite;
        }

        // The break points on I/O ports, by break point number. The numbers come from the same
        // counter as those of the break points on memory, and a condition, hit count or log
        // message is kept in the same list (_watchpointChecks). They are taken away together with
        // the break points on memory (IWatchpointManager.Clear), which is what a client's
        // complete new list starts with.
        private readonly Dictionary<int, IoBreakpointEntry> _ioBreakpoints = new Dictionary<int, IoBreakpointEntry>();

        // The bus the session listens to for I/O accesses, or null while it holds no I/O break point.
        private ISystemBus? _ioWatchedBus;
        private IOAccessedHandler? _ioBusHandler;
        private IOWordAccessedHandler? _ioWordBusHandler;

        // Sets one break point on an I/O port from a data break point with the id io:PORT.
        private Protocol.Types.Breakpoint AddIoBreakpoint(Protocol.Types.DataBreakpoint bp)
        {
            ReadOnlySpan<char> text = bp.DataId.AsSpan(IoDataIdPrefix.Length).Trim();
            bool read;
            uint port;
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                read = uint.TryParse(text.Slice(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out port);
            }
            else
            {
                read = uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port);
            }
            if (!read)
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = "Bad dataId: " + bp.DataId + ". Expected io:PORT, the port as a number (io:448) or with 0x in front (io:0x1C0)" };
            }
            if (port > 0xFFFF)
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = "Bad dataId: " + bp.DataId + ". An I/O port number is 16 bits at most" };
            }

            if (!TryReadBreakpointCheck(bp.Condition, bp.HitCondition, out DapBreakpointCheck? check, out string checkError, onMemory: true, logMessage: bp.LogMessage))
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = checkError };
            }

            IoBreakpointEntry entry = default;
            entry.Port = port;
            entry.OnRead = bp.AccessType != DapDataAccessType.Write;
            entry.OnWrite = bp.AccessType != DapDataAccessType.Read;

            int id = _nextWatchpointId++;
            _ioBreakpoints[id] = entry;
            if (check != null) _watchpointChecks[id] = check;
            RefreshIoWatch();
            return new Protocol.Types.Breakpoint { Id = id, Verified = true };
        }

        // Adds the break points on I/O ports to the list a client asks for.
        private void AddIoBreakpointsToList(List<Protocol.Types.Breakpoint> list)
        {
            foreach (KeyValuePair<int, IoBreakpointEntry> kv in _ioBreakpoints)
            {
                IoBreakpointEntry entry = kv.Value;
                list.Add(new Protocol.Types.Breakpoint
                {
                    Id = kv.Key,
                    Verified = true,
                    InstructionReference = IoDataIdPrefix + "0x" + entry.Port.ToString("X"),
                    Message = (entry.OnRead && entry.OnWrite ? "Read+Write" : entry.OnRead ? "Read" : "Write") + " I/O port",
                });
                _watchpointUses.TryGetValue(kv.Key, out DapBreakpointUse? use);
                FillBreakpointUse(list[list.Count - 1], use);
                list[list.Count - 1].DataBreakpoint = DataBreakpointAsSent(kv.Key);
            }
        }

        // Listens to the I/O side of the bus while there is an I/O break point, and not otherwise.
        private void RefreshIoWatch()
        {
            ISystemBus? target = null;
            if (_machine != null && _debugCpu != null && _ioBreakpoints.Count != 0)
            {
                target = _secondaryCpu ? _debugCpu.Bus : _machine.Bus;
            }
            if (ReferenceEquals(target, _ioWatchedBus)) return;
            StopWatchingIo();
            if (target == null) return;
            IOAccessedHandler handler = OnBusIoAccessed;
            target.IOAccessed += handler;
            _ioWatchedBus = target;
            _ioBusHandler = handler;
            if (target is IWordIoAccessSource words)
            {
                IOWordAccessedHandler wordHandler = OnBusIoWordAccessed;
                words.IOWordAccessed += wordHandler;
                _ioWordBusHandler = wordHandler;
            }
        }

        // Removes the bus subscription for I/O, if there is one.
        private void StopWatchingIo()
        {
            if (_ioWatchedBus != null && _ioBusHandler != null)
            {
                _ioWatchedBus.IOAccessed -= _ioBusHandler;
            }
            if (_ioWatchedBus is IWordIoAccessSource words && _ioWordBusHandler != null)
            {
                words.IOWordAccessed -= _ioWordBusHandler;
            }
            _ioWatchedBus = null;
            _ioBusHandler = null;
            _ioWordBusHandler = null;
        }

        // One I/O access on the shared bus: a byte.
        private void OnBusIoAccessed(ushort port, byte value, bool isWrite, string deviceName)
        {
            CheckIoAccess(port, isWrite, value, 8);
        }

        // One I/O access of a 16-bit word on the shared bus.
        private void OnBusIoWordAccessed(uint port, ushort value, bool isWrite)
        {
            CheckIoAccess(port, isWrite, value, 16);
        }

        // Holds one I/O port access against the break points on I/O ports. On a hit the CPU is
        // paused and the clients are told. Says whether a break point was hit.
        private bool CheckIoAccess(uint port, bool isWrite, ulong value, int valueBits)
        {
            if (_ioBreakpoints.Count == 0 || _machine == null) return false;

            List<int>? hits = null;
            string conditionProblem = "";
            foreach (KeyValuePair<int, IoBreakpointEntry> kv in _ioBreakpoints)
            {
                IoBreakpointEntry entry = kv.Value;
                if (entry.Port != port) continue;
                if (isWrite ? !entry.OnWrite : !entry.OnRead) continue;
                // Switched off: not counted, not asked. Otherwise the arrival is counted.
                if (!NoteDataBreakpointReached(kv.Key)) continue;

                // A break point with a condition, a hit count or a log message is asked; the others stop.
                if (_watchpointChecks.Count != 0 && _watchpointChecks.TryGetValue(kv.Key, out DapBreakpointCheck? check))
                {
                    // While the condition is worked out it can name the access itself.
                    _accessActive = true;
                    _accessAddress = port;
                    _accessValue = value;
                    _accessHasValue = true;
                    bool stop = check.ShouldStop(this, DebugCpu!.TotalInstructionsExecuted);
                    if (stop && check.LogMessage != null && check.LastProblem.Length == 0)
                    {
                        // A line instead of a stop, once per instruction.
                        if (!check.LastAnswerWasRepeated) EmitBreakpointLog(check.LogMessage);
                        stop = false;
                    }
                    _accessActive = false;
                    if (!stop) continue;
                    if (check.LastProblem.Length != 0) conditionProblem = check.LastProblem;
                }
                if (hits == null) hits = new List<int>();
                hits.Add(kv.Key);
            }
            if (hits == null) return false;

            // One stop is told once (a 16-bit access on the bus is two byte accesses).
            if (DebugCpu!.StopMode == StopMode.PAUSED && DebugCpu.LastStopReason == "data breakpoint") return true;

            // The stop handler knows this reason text and leaves the stop message to this method.
            DebugCpu!.EnterStopMode(StopMode.PAUSED, "data breakpoint");
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Stopped,
                Body = new StoppedEventBody
                {
                    Reason = DapStopReason.DataBreakpoint,
                    ThreadId = 1,
                    AllThreadsStopped = true,
                    HitBreakpointIds = hits,
                    Description = "I/O port 0x" + port.ToString("X") + (isWrite ? ": write 0x" : ": read 0x") + value.ToString(valueBits > 8 ? "X4" : "X2"),
                    // Says so when the stop is there because a condition could not be worked out.
                    Text = conditionProblem.Length != 0 ? conditionProblem : null,
                }
            });
            PauseRequested?.Invoke();
            return true;
        }
    }
}
