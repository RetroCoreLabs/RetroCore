//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Debugger.Dap.Client.Events;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;

using RetroCore.Desktop.Debugger.Models;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// Why the machine stands still, and what changed since it stood still the time before.
    /// </summary>
    public partial class DapSession
    {
        private readonly DapEventDispatcher _localEvents = new DapEventDispatcher();
        private readonly StopNotes _localStops = new StopNotes();

        // The session in this program whose messages are heard now.
        private DapDebugSession? _heard;

        // The stop on the screen: where, after how many instructions, and how many stops had been told.
        private bool _standing;
        private uint _stopPc;
        private long _stopInstructions;
        private int _stopNumber;

        // The values of the registers and watches at the stop before this one, and at this one.
        private Dictionary<string, string> _before = new Dictionary<string, string>();
        private Dictionary<string, string> _atStop = new Dictionary<string, string>();

        private StopNotes Stops => _remote?.Stops ?? _localStops;

        private void ListenToEvents()
        {
            _localStops.Hear(_localEvents);
            _localEvents.Output += OnOutput;
        }

        // A debugger that has nobody left to serve is thrown away, and the next one is another object.
        private void Listen()
        {
            DapDebugSession? session = _engine?.Debug.Session;
            if (ReferenceEquals(session, _heard)) return;
            StopListening();
            if (session == null) return;
            session.EventEmitted += OnLocalEvent;
            session.ReverseRequestEmitted += OnLocalReverseRequest;
            _heard = session;
        }

        // A listener counts as a client, and the processors keep more for a client. So nobody listens when the
        // window is closed or looks at a machine in another program.
        private void StopListening()
        {
            if (_heard == null) return;
            _heard.EventEmitted -= OnLocalEvent;
            _heard.ReverseRequestEmitted -= OnLocalReverseRequest;
            _heard = null;
        }

        private void OnLocalEvent(DapEvent message)
        {
            if (message == null) return;
            // While a trace is on, each instruction is told in a message of its own. The panel reads the list the
            // processor keeps instead.
            if (message.Body is OutputEventBody output && output.Category == DapOutputCategory.Stdout) return;
            AppendProtocolLine("event: " + message.Event);
            _localEvents.Dispatch(message);
        }

        private void OnLocalReverseRequest(DapRequest request)
        {
            if (request != null) AppendProtocolLine("reverse request: " + request.Command);
        }

        private void OnOutput(OutputEventBody body)
        {
            if (body.Category == DapOutputCategory.Stdout || body.Category == DapOutputCategory.Telemetry) return;
            string text = body.Output.TrimEnd('\r', '\n');
            Avalonia.Threading.Dispatcher.UIThread.Post(() => AppendLine(ConsoleLog, text, body.Category == DapOutputCategory.Stderr ? "error" : "info"));
        }

        /// <summary>
        /// Finds out whether this is a new stop, and marks what differs from the stop before it.
        /// </summary>
        /// <remarks>
        /// The marks stay until the next stop or step, however often the picture is drawn. While the machine runs
        /// nothing is marked: the values change all the time and a mark on every line says nothing.
        /// </remarks>
        /// <param name="picture">What was read.</param>
        private void NoteStop(DebugPicture picture)
        {
            if (!picture.HasMachine)
            {
                _standing = false;
                _before.Clear();
                _atStop.Clear();
                return;
            }

            if (picture.Running)
            {
                _standing = false;
                // Set running by somebody who did not tell: what was said about the last stop is over.
                Stops.Forget(picture.StopsTold);
                return;
            }

            bool same = _standing && picture.Pc == _stopPc && picture.Instructions == _stopInstructions
                && (_remote == null || picture.StopsTold == _stopNumber);
            if (!same)
            {
                Dictionary<string, string> free = _before;
                _before = _atStop;
                _atStop = free;
                _atStop.Clear();
                _standing = true;
                _stopPc = picture.Pc;
                _stopInstructions = picture.Instructions;
                _stopNumber = picture.StopsTold;
                SayStop(picture);
            }

            for (int i = 0; picture.Registers != null && i < picture.Registers.Count; i++)
            {
                RegisterItem register = picture.Registers[i];
                register.Changed = Differs(register.Name, register.Value);
                _atStop[register.Name] = register.Value;
            }

            for (int i = 0; picture.WatchNames != null && picture.WatchValues != null && i < picture.WatchNames.Count; i++)
            {
                _atStop[WatchKey(picture.WatchNames[i])] = picture.WatchValues[i];
            }
        }

        private bool WatchChanged(DebugPicture picture, int index)
        {
            return !picture.Running && Differs(WatchKey(picture.WatchNames![index]), picture.WatchValues![index]);
        }

        // A watch may have the name of a register and another way to write its value.
        private static string WatchKey(string expression) => "watch " + expression;

        private bool Differs(string name, string value)
        {
            return _before.TryGetValue(name, out string? was) && was != value;
        }

        // A line in the console for each stop but that of a step, which the user has just asked for.
        private void SayStop(DebugPicture picture)
        {
            StoppedEventBody? stop = picture.Stop;
            if (stop == null || stop.Reason == DapStopReason.Step) return;
            AppendLine(ConsoleLog, "Stopped at " + DapReader.AddressText(picture.Pc) + ": " + DescribeStop(picture), "info");
        }

        /// <summary>Says why the machine stands still.</summary>
        /// <param name="picture">What was read.</param>
        /// <returns>The reason in words.</returns>
        private string DescribeStop(DebugPicture picture)
        {
            StoppedEventBody? stop = picture.Stop;
            if (stop == null)
            {
                // Nobody told: it stood still before the window was opened, or the program that shows the
                // machine paused it.
                return picture.ProcessorStopReason.Length == 0 ? "paused" : Words(picture.ProcessorStopReason);
            }

            string text;
            switch (stop.Reason)
            {
                case DapStopReason.Breakpoint:
                case DapStopReason.InstructionBreakpoint:
                case DapStopReason.FunctionBreakpoint:
                    text = DescribeBreakpoint(stop, picture);
                    break;
                case DapStopReason.DataBreakpoint:
                    text = DescribeWatchpoint(stop, picture);
                    break;
                case DapStopReason.Step:
                    text = "step";
                    break;
                case DapStopReason.Entry:
                    text = "stopped at entry";
                    break;
                case DapStopReason.Exception:
                    text = "fault: " + (string.IsNullOrEmpty(stop.Description) ? "the processor cannot go on" : stop.Description);
                    break;
                default:
                    text = string.IsNullOrEmpty(stop.Description) ? "paused" : Words(stop.Description);
                    break;
            }
            return string.IsNullOrEmpty(stop.Text) ? text : text + " - " + stop.Text;
        }

        // The session's own words for a pause the user asked for.
        private static string Words(string reason)
        {
            return reason == "user pause" ? "paused" : reason;
        }

        private static string DescribeBreakpoint(StoppedEventBody stop, DebugPicture picture)
        {
            BreakpointItem? hit = FindHit(stop, picture.Breakpoints);
            if (hit == null) return string.IsNullOrEmpty(stop.Description) ? "breakpoint" : stop.Description;
            string text = "breakpoint " + DapReader.Number(hit.Id) + " at " + hit.Location;
            return hit.Condition.Length == 0 ? text : text + ", when " + hit.Condition;
        }

        private static string DescribeWatchpoint(StoppedEventBody stop, DebugPicture picture)
        {
            BreakpointItem? hit = FindHit(stop, picture.Watchpoints);
            if (hit != null && hit.Id >= DataBreakpoint.RegisterNumberBase)
            {
                string name = hit.Location.Substring(hit.Location.IndexOf(' ') + 1);
                string value = string.Empty;
                for (int i = 0; picture.Registers != null && i < picture.Registers.Count; i++)
                {
                    if (string.Equals(picture.Registers[i].Name, name, StringComparison.OrdinalIgnoreCase)) value = " is " + picture.Registers[i].Value;
                }
                return hit.Location + value + (hit.Condition.Length == 0 ? ": it changed" : ", when " + hit.Condition);
            }
            if (string.IsNullOrEmpty(stop.Description)) return hit == null ? "watchpoint" : "watchpoint " + DapReader.Number(hit.Id) + " at " + hit.Location;
            // The access itself, as the debugger says it: "Watchpoint at 0x400: write 0x41".
            return char.ToLowerInvariant(stop.Description[0]) + stop.Description.Substring(1);
        }

        private static BreakpointItem? FindHit(StoppedEventBody stop, List<BreakpointItem>? list)
        {
            if (stop.HitBreakpointIds == null || stop.HitBreakpointIds.Count == 0 || list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Id == stop.HitBreakpointIds[0]) return list[i];
            }
            return null;
        }
    }
}
