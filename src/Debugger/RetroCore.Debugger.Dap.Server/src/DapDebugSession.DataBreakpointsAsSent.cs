//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Breakpoints;

namespace RetroCore.Debugger.Dap.Server
{
    // The break points on data as the client sent them. A request is always the complete list, so
    // a client that adds one break point sends all the others back. With this the list answer can
    // say how to send each one again, and a break point that comes back unchanged stays as it is:
    // the same number, count and switch, and a register stop that still knows the last value.
    public sealed partial class DapDebugSession
    {
        // By the number the client was given: memory, I/O port, register and change of level.
        private readonly Dictionary<int, DataBreakpoint> _dataBreakpointsAsSent = new Dictionary<int, DataBreakpoint>();

        // Null for a break point that was not set by setDataBreakpoints (a register stop armed on
        // the CPU by somebody else, a watch point set through the interface).
        private DataBreakpoint? DataBreakpointAsSent(int id)
        {
            return _dataBreakpointsAsSent.TryGetValue(id, out DataBreakpoint? sent) ? sent : null;
        }

        // For each wanted break point the number of the one that is there already and is the
        // same, or 0. One that is there is matched once: a list that names it twice sets it twice.
        private int[] FindSameDataBreakpoints(List<DataBreakpoint>? wanted)
        {
            if (wanted == null || wanted.Count == 0) return Array.Empty<int>();
            int[] same = new int[wanted.Count];
            for (int i = 0; i < same.Length; i++)
            {
                // The machine keeps the break points on a change of level and is always told anew.
                if (IsLevelChange(wanted[i])) continue;
                Dictionary<int, DataBreakpoint>.Enumerator e = _dataBreakpointsAsSent.GetEnumerator();
                while (e.MoveNext())
                {
                    int id = e.Current.Key;
                    if (!SameDataBreakpoint(e.Current.Value, wanted[i]) || !DataBreakpointIsThere(id, wanted[i])) continue;
                    if (Array.IndexOf(same, id, 0, i) >= 0) continue;
                    same[i] = id;
                    break;
                }
            }
            return same;
        }

        private static bool IsLevelChange(DataBreakpoint bp)
        {
            _ = BreakpointReference.TakeProcessor(bp.DataId, out string rest);
            return rest.StartsWith(LevelChangeDataIdPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool SameDataBreakpoint(DataBreakpoint a, DataBreakpoint b)
        {
            return string.Equals(a.DataId, b.DataId, StringComparison.OrdinalIgnoreCase)
                && a.AccessType == b.AccessType
                && a.AddressSpace == b.AddressSpace
                && a.Pil == b.Pil
                && DapBreakpointTable.SameText(a.Processor, b.Processor)
                && DapBreakpointTable.SameText(a.Program, b.Program)
                && DapBreakpointTable.SameText(a.Condition, b.Condition)
                && DapBreakpointTable.SameText(a.HitCondition, b.HitCondition)
                && DapBreakpointTable.SameText(a.LogMessage, b.LogMessage);
        }

        // A register stop lives in the CPU, where others can take it away, and a machine can make
        // itself a new CPU: so the number alone is not enough, the register must be the same too.
        private bool DataBreakpointIsThere(int id, DataBreakpoint sent)
        {
            if (_watchpoints.ContainsKey(id) || _ioBreakpoints.ContainsKey(id)) return true;
            _ = BreakpointReference.TakeProcessor(sent.DataId, out string dataId);
            if (!IsRegisterWatchDataId(dataId) || DebugCpu == null) return false;
            RegisterWatch[] armed = DebugCpu.GetArmedRegisterWatches();
            for (int i = 0; i < armed.Length; i++)
            {
                if (RegisterWatchWireIdBase + armed[i].Id == id)
                {
                    return dataId.AsSpan(RegisterWatchDataIdPrefix.Length).Equals(armed[i].RegisterName, StringComparison.OrdinalIgnoreCase);
                }
            }
            return false;
        }

        // Takes away every break point on data but the ones whose numbers are given.
        private void RemoveDataBreakpointsExcept(int[] keep)
        {
            List<int> old = new List<int>(_watchpoints.Keys);
            old.AddRange(_ioBreakpoints.Keys);
            for (int i = 0; i < old.Count; i++)
            {
                if (Array.IndexOf(keep, old[i]) < 0) ((RetroCore.Debugger.Abstractions.IWatchpointManager)this).Remove(old[i]);
            }

            if (DebugCpu != null)
            {
                RegisterWatch[] armed = DebugCpu.GetArmedRegisterWatches();
                for (int i = 0; i < armed.Length; i++)
                {
                    if (Array.IndexOf(keep, RegisterWatchWireIdBase + armed[i].Id) < 0) DebugCpu.RemoveRegisterWatch(armed[i].Id);
                }
            }

            old.Clear();
            old.AddRange(_dataBreakpointsAsSent.Keys);
            for (int i = 0; i < old.Count; i++)
            {
                if (Array.IndexOf(keep, old[i]) < 0) _dataBreakpointsAsSent.Remove(old[i]);
            }
        }

        // The machine keeps the break points on a change of level and has no list of them, so the
        // list shows what was sent.
        private void AddLevelBreakpointsToList(List<Breakpoint> list)
        {
            Dictionary<int, DataBreakpoint>.Enumerator e = _dataBreakpointsAsSent.GetEnumerator();
            while (e.MoveNext())
            {
                if (!IsLevelChange(e.Current.Value)) continue;
                list.Add(new Breakpoint
                {
                    Id = e.Current.Key,
                    Verified = true,
                    InstructionReference = e.Current.Value.DataId,
                    Message = "Change of program level",
                    DataBreakpoint = e.Current.Value,
                });
            }
        }
    }
}
