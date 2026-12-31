//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Server.Breakpoints;

namespace RetroCore.Debugger.Dap.Server
{
    // One break point switched off and on by its number, and the count and last time of each.
    //
    // A break point that is switched off stays in its list, is not counted and never stops the
    // machine. The count says how many times the machine came to the break point while it was
    // on - whether it stopped there or not. Both lists show the three values
    // (listInstructionBreakpoints, listDataBreakpoints). A client that sets its list anew keeps
    // the number, the count and the switch of every break point that is in the new list
    // unchanged; one that differs in address, condition, hit count or message is a new one.
    //
    // Break points on instructions and break points on data are numbered apart, so the request
    // says which list its number is from. Of the data break points, those on memory and on an
    // I/O port can be switched; one on a register or on a change of level is kept by the CPU or
    // the machine and can only be taken out of the list.
    public sealed partial class DapDebugSession
    {
        // On or off, count and last time of the break points on memory and on I/O ports, by
        // break point number. Made the first time one is needed.
        private readonly Dictionary<int, DapBreakpointUse> _watchpointUses = new Dictionary<int, DapBreakpointUse>();

        // The machine came to a break point on memory or on an I/O port. False when it is
        // switched off; otherwise the arrival is counted (two accesses inside one instruction
        // are one arrival) and the answer is true.
        private bool NoteDataBreakpointReached(int id)
        {
            if (!_watchpointUses.TryGetValue(id, out DapBreakpointUse? use))
            {
                use = new DapBreakpointUse();
                _watchpointUses[id] = use;
            }
            if (!use.Enabled) return false;
            use.NoteReached(DebugCpu!.TotalInstructionsExecuted);
            return true;
        }

        // Writes on or off, count and last time into one line of a break point list. A break
        // point that has not been reached or switched has no record yet: on, and zero times.
        private static void FillBreakpointUse(Protocol.Types.Breakpoint line, DapBreakpointUse? use)
        {
            line.Enabled = use == null || use.Enabled;
            line.HitCount = use == null ? 0 : use.Reached;
            line.LastHitTime = use?.LastReachedText();
        }

        private void HandleSetBreakpointEnabled(DapRequest req, DapResponse resp)
        {
            SetBreakpointEnabledRequest? args = DeserialiseArgs<SetBreakpointEnabledRequest>(req.Arguments);
            if (args == null)
            {
                resp.Success = false;
                resp.Message = "Missing setBreakpointEnabled arguments.";
                return;
            }

            string kind = string.IsNullOrEmpty(args.Kind) ? SetBreakpointEnabledRequest.InstructionKind : args.Kind;
            if (kind == SetBreakpointEnabledRequest.InstructionKind)
            {
                if (!_breakpoints.TryGetPlace(args.BreakpointId, out BreakpointPlace place))
                {
                    resp.Success = false;
                    resp.Message = "No instruction break point with number " + args.BreakpointId;
                    return;
                }
                (_breakpoints.FindUse(place) ?? _breakpoints.UseAt(place.Address)).Enabled = args.Enabled;
                resp.Success = true;
                return;
            }

            if (kind == SetBreakpointEnabledRequest.DataKind)
            {
                if (!_watchpoints.ContainsKey(args.BreakpointId) && !_ioBreakpoints.ContainsKey(args.BreakpointId))
                {
                    resp.Success = false;
                    resp.Message = "No break point on memory or on an I/O port with number " + args.BreakpointId
                        + " (one on a register or on a change of level cannot be switched off; take it out of the list)";
                    return;
                }
                if (!_watchpointUses.TryGetValue(args.BreakpointId, out DapBreakpointUse? use))
                {
                    use = new DapBreakpointUse();
                    _watchpointUses[args.BreakpointId] = use;
                }
                use.Enabled = args.Enabled;
                resp.Success = true;
                return;
            }

            resp.Success = false;
            resp.Message = "Bad kind: " + kind + ". Expected " + SetBreakpointEnabledRequest.InstructionKind + " or " + SetBreakpointEnabledRequest.DataKind;
        }
    }
}
