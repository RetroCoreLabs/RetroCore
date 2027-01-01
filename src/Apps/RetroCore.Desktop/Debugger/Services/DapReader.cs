//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using RetroCore.Common;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;

using RetroCore.Desktop.Debugger.Models;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>Sends one request of the debug protocol and waits for the answer.</summary>
    /// <param name="command">The request, one of <see cref="DapCommands"/>.</param>
    /// <param name="arguments">Its arguments, or null.</param>
    /// <returns>The answer.</returns>
    internal delegate DapResponse DapAsk(string command, object? arguments);

    /// <summary>
    /// Reads lists for the panels with requests of the debug protocol, from the machine in this program and from one
    /// in another program alike.
    /// </summary>
    internal static class DapReader
    {
        private const int TraceLinesShown = 200;
        private const int StackFramesShown = 256;

        /// <summary>Sends a request and takes the answer's contents.</summary>
        /// <typeparam name="T">What the answer holds.</typeparam>
        /// <param name="ask">Sends it.</param>
        /// <param name="command">The request.</param>
        /// <param name="arguments">Its arguments.</param>
        /// <returns>The contents, or null when the request was refused.</returns>
        internal static T? Body<T>(DapAsk ask, string command, object? arguments)
            where T : class
        {
            DapResponse answer = ask(command, arguments);
            return answer.Success && answer.Body != null ? DapClient.DeserializeBody<T>(answer) : null;
        }

        /// <summary>Reads the breakpoints on instructions.</summary>
        /// <param name="ask">Sends the request.</param>
        /// <returns>The list, without the ones a step sets for itself.</returns>
        internal static List<BreakpointItem>? Breakpoints(DapAsk ask)
        {
            List<Breakpoint>? listed = Body<ListInstructionBreakpointsResponseBody>(ask, DapCommands.ListInstructionBreakpoints, new ListInstructionBreakpointsRequest())?.Breakpoints;
            if (listed == null) return null;
            List<BreakpointItem> list = new List<BreakpointItem>(listed.Count);
            for (int i = 0; i < listed.Count; i++)
            {
                Breakpoint bp = listed[i];
                if (bp.InstructionBreakpoint == null) continue;
                string reference = bp.InstructionReference ?? string.Empty;
                BreakpointItem item = new BreakpointItem
                {
                    Location = PadAddress(reference),
                    BoundTo = DescribeBinding(bp),
                    Condition = bp.InstructionBreakpoint.Condition ?? string.Empty,
                    HitCondition = bp.InstructionBreakpoint.HitCondition ?? string.Empty,
                    LogMessage = bp.InstructionBreakpoint.LogMessage ?? string.Empty,
                    Address = TryAddress(reference, out uint address) ? address : null,
                };
                if (bp.Source?.Path != null)
                {
                    item.SourcePath = bp.Source.Path;
                    item.Line = bp.Line ?? 0;
                }
                FillCommon(item, bp);
                list.Add(item);
            }
            return list;
        }

        /// <summary>Reads the breakpoints on memory, I/O ports and registers.</summary>
        /// <param name="ask">Sends the request.</param>
        /// <returns>The list.</returns>
        internal static List<BreakpointItem>? Watchpoints(DapAsk ask)
        {
            List<Breakpoint>? listed = Body<ListDataBreakpointsResponseBody>(ask, DapCommands.ListDataBreakpoints, new ListDataBreakpointsRequest())?.Breakpoints;
            if (listed == null) return null;
            List<BreakpointItem> list = new List<BreakpointItem>(listed.Count);
            for (int i = 0; i < listed.Count; i++)
            {
                Breakpoint bp = listed[i];
                DataBreakpoint? sent = bp.DataBreakpoint;
                string place = sent?.DataId ?? bp.InstructionReference ?? string.Empty;
                bool register = place.StartsWith(DataBreakpoint.RegisterPrefix, StringComparison.Ordinal);
                BreakpointItem item = new BreakpointItem
                {
                    Location = register ? "register " + place.Substring(DataBreakpoint.RegisterPrefix.Length) : PadAddress(place),
                    BoundTo = register ? string.Empty : DescribeBinding(bp),
                    Condition = sent?.Condition ?? string.Empty,
                    HitCondition = sent?.HitCondition ?? string.Empty,
                    LogMessage = sent?.LogMessage ?? string.Empty,
                    Access = sent == null ? bp.Message ?? string.Empty
                        : register && sent.AccessType == DapDataAccessType.Write ? (sent.Condition == null ? "changes" : string.Empty) : AccessWords(sent.AccessType),
                    // One on a register or on a level has no switch in the debugger, only its place in the list.
                    CanSwitch = bp.Enabled.HasValue,
                };
                FillCommon(item, bp);
                list.Add(item);
            }
            return list;
        }

        /// <summary>Says an access in words.</summary>
        /// <param name="access">The access.</param>
        /// <returns>The words.</returns>
        internal static string AccessWords(DapDataAccessType access)
        {
            return access == DapDataAccessType.Read ? "read" : access == DapDataAccessType.Write ? "write" : "read or write";
        }

        /// <summary>Reads the call stack into the picture, and the source line of its first line.</summary>
        /// <param name="ask">Sends the request.</param>
        /// <param name="picture">Receives them.</param>
        internal static void Stack(DapAsk ask, DebugPicture picture)
        {
            List<StackFrame>? frames = Body<StackTraceResponseBody>(ask, DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1, Levels = StackFramesShown })?.StackFrames;
            if (frames == null) return;
            List<StackFrameItem> list = new List<StackFrameItem>(frames.Count);
            for (int i = 0; i < frames.Count; i++)
            {
                StackFrame frame = frames[i];
                string address = PadAddress(frame.InstructionPointerReference ?? string.Empty);
                // A frame without a name is given its address as the name, in the number base of the debugger.
                bool named = frame.Name.Length != 0 && !(NumberText.TryParse(frame.Name, out ulong number) && TryAddress(address, out uint at) && number == at);
                list.Add(new StackFrameItem
                {
                    Index = i,
                    Function = named ? frame.Name : i == 0 ? "(current)" : "(" + address + ")",
                    Address = address,
                    Location = frame.Source?.Name == null ? string.Empty : frame.Source.Name + (frame.Line > 0 ? ":" + Number(frame.Line) : string.Empty),
                });
            }
            picture.Stack = list;
            if (frames.Count != 0 && frames[0].Line > 0)
            {
                picture.SourcePath = frames[0].Source?.Path;
                picture.SourceLine = frames[0].Line;
            }
        }

        /// <summary>Reads the last instructions of the trace.</summary>
        /// <param name="ask">Sends the request.</param>
        /// <param name="picture">Receives them and the state of the trace.</param>
        internal static void Trace(DapAsk ask, DebugPicture picture)
        {
            GetCpuTraceRingResponseBody? ring = Body<GetCpuTraceRingResponseBody>(ask, DapCommands.GetCpuTraceRing, new GetCpuTraceRingRequest { MaxEntries = TraceLinesShown });
            if (ring == null) return;
            picture.Tracing = ring.RingCapacity > 0;
            picture.TraceStatus = TraceWords(picture.Tracing, picture.Running, ring.RingCapacity, (long)ring.TotalInstructionsExecuted);
            if (!picture.Tracing || picture.Running) return;
            List<TraceItem> list = new List<TraceItem>(ring.Entries.Count);
            for (int i = 0; i < ring.Entries.Count; i++)
            {
                TraceRingEntry entry = ring.Entries[i];
                list.Add(new TraceItem
                {
                    Pc = "0x" + entry.Pc.ToString("X4", CultureInfo.InvariantCulture),
                    OpCode = "0x" + entry.OpCode.ToString("X", CultureInfo.InvariantCulture),
                    Mnemonic = entry.OpCodeName ?? string.Empty,
                    Text = entry.Text ?? string.Empty,
                });
            }
            picture.Trace = list;
        }

        /// <summary>Says the state of the trace.</summary>
        /// <param name="on">Whether it is on.</param>
        /// <param name="running">Whether the machine runs.</param>
        /// <param name="capacity">How many instructions are kept.</param>
        /// <param name="executed">How many instructions the processor has finished.</param>
        /// <returns>The words.</returns>
        internal static string TraceWords(bool on, bool running, int capacity, long executed)
        {
            if (!on) return "Trace is off.";
            return "Trace is on: the last " + Number(capacity) + " instructions are kept. "
                + (running ? "They are shown when the machine stops." : Number(executed) + " instructions have run.");
        }

        /// <summary>Reads the processors of the machine, or its threads from a debugger that knows no processors.</summary>
        /// <param name="ask">Sends the request.</param>
        /// <returns>The list.</returns>
        internal static List<ThreadItem>? Threads(DapAsk ask)
        {
            List<ThreadItem> list = new List<ThreadItem>();
            List<ProcessorInfo>? processors = Body<ListProcessorsResponseBody>(ask, DapCommands.ListProcessors, new ListProcessorsRequest())?.Processors;
            if (processors != null && processors.Count != 0)
            {
                for (int i = 0; i < processors.Count; i++)
                {
                    ProcessorInfo cpu = processors[i];
                    string name = cpu.Type.Length == 0 || string.Equals(cpu.Name, cpu.Type, StringComparison.OrdinalIgnoreCase) ? cpu.Name : cpu.Name + " (" + cpu.Type + ")";
                    list.Add(new ThreadItem { Id = cpu.ThreadId ?? i + 1, Name = name, IsCurrent = cpu.Primary });
                }
                return list;
            }
            List<RetroCore.Debugger.Dap.Protocol.Types.Thread>? threads = Body<ThreadsResponseBody>(ask, DapCommands.Threads, new ThreadsRequest())?.Threads;
            for (int i = 0; threads != null && i < threads.Count; i++) list.Add(new ThreadItem { Id = threads[i].Id, Name = threads[i].Name, IsCurrent = i == 0 });
            return threads == null ? null : list;
        }

        /// <summary>Works out a watched expression.</summary>
        /// <param name="ask">Sends the request.</param>
        /// <param name="expression">The expression; <c>*0xADDR</c> is the memory at an address.</param>
        /// <returns>The value, or why there is none, in brackets.</returns>
        internal static string Evaluate(DapAsk ask, string expression)
        {
            string sent = expression.StartsWith('*') ? "[0x" + HexDigits(expression.Substring(1)) + "]" : expression;
            DapResponse answer = ask(DapCommands.Evaluate, new EvaluateRequest { Expression = sent, Context = DapEvaluationContext.Watch });
            if (!answer.Success) return "(no value)";
            return answer.Body == null ? string.Empty : DapClient.DeserializeBody<EvaluateResponseBody>(answer).Result;
        }

        /// <summary>Takes the digits of a hexadecimal number with or without <c>0x</c> or <c>$</c> in front.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The digits.</returns>
        internal static string HexDigits(string text)
        {
            string digits = text.Trim();
            if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return digits.Substring(2);
            return digits.StartsWith('$') ? digits.Substring(1) : digits;
        }

        /// <summary>Reads an address the debugger wrote, without a processor or an address space in front.</summary>
        /// <param name="reference">The text.</param>
        /// <param name="address">Receives the address.</param>
        /// <returns>False when it is something else.</returns>
        internal static bool TryAddress(string reference, out uint address)
        {
            address = 0;
            return reference.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && uint.TryParse(reference.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
        }

        /// <summary>Writes an address the way the other panels do, with at least four digits.</summary>
        /// <param name="reference">The address, with whatever stands around it.</param>
        /// <returns>The address.</returns>
        internal static string PadAddress(string reference)
        {
            return TryAddress(reference, out uint address) ? AddressText(address) : reference;
        }

        /// <summary>Writes an address.</summary>
        /// <param name="address">The address.</param>
        /// <returns>Four digits, or eight for one that needs more.</returns>
        internal static string AddressText(uint address)
        {
            return "0x" + address.ToString(address > 0xFFFF ? "X8" : "X4", CultureInfo.InvariantCulture);
        }

        /// <summary>Writes a number.</summary>
        /// <param name="value">The number.</param>
        /// <returns>Its digits.</returns>
        internal static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

        private static void FillCommon(BreakpointItem item, Breakpoint bp)
        {
            item.Id = bp.Id ?? 0;
            item.Verified = bp.Verified;
            item.Enabled = bp.Enabled ?? true;
            item.Hits = bp.HitCount is > 0 ? Number(bp.HitCount.Value) + (bp.HitCount.Value == 1 ? " hit" : " hits") : string.Empty;
            item.Status = !bp.Verified ? "not set" : item.Enabled ? "on" : "off";
            item.Listed = bp;
        }

        // The address space, the processor of a machine with several, and the level or program.
        private static string DescribeBinding(Breakpoint bp)
        {
            StringBuilder text = new StringBuilder(bp.AddressSpace == DapDataAddressSpace.Physical ? "physical"
                : bp.AddressSpace == DapDataAddressSpace.ISpace ? "instruction space"
                : bp.AddressSpace == DapDataAddressSpace.DSpace ? "data space" : "virtual");
            if (bp.Processor != null) text.Append(", ").Append(bp.Processor);
            if (bp.Pil.HasValue) text.Append(", level ").Append(Number(bp.Pil.Value));
            if (bp.Program != null) text.Append(", ").Append(bp.Program);
            // The address as the processor itself uses it is the usual case: alone it says nothing.
            return text.ToString() == "virtual" ? string.Empty : text.ToString();
        }
    }
}
