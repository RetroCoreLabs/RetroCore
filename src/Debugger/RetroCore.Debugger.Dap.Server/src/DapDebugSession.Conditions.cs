//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Server.Breakpoints;

namespace RetroCore.Debugger.Dap.Server
{
    /// <summary>
    /// Break point conditions and hit counts: reading them when a break point is set, and
    /// giving a condition the registers and memory it asks for.
    /// </summary>
    public sealed partial class DapDebugSession : IConditionValues
    {
        /// <summary>
        /// Why the last break point stop happened although its condition could not be worked
        /// out; empty otherwise. Set on the CPU's thread in <see cref="ShouldBreak"/>, read
        /// when the stop is reported.
        /// </summary>
        private volatile string _conditionProblem = "";

        /// <summary>
        /// Reads the condition and hit count rule a client sent with a break point, and makes
        /// sure every register the condition names exists on this CPU.
        /// </summary>
        /// <param name="condition">The condition text, or null.</param>
        /// <param name="hitCondition">The hit count rule text, or null.</param>
        /// <param name="check">Receives the check; null when the break point stops every time.</param>
        /// <param name="error">Receives what is wrong, for the answer to the client.</param>
        /// <returns><see langword="false"/> when the break point must be refused.</returns>
        private bool TryReadBreakpointCheck(string? condition, string? hitCondition, out DapBreakpointCheck? check, out string error)
        {
            if (!DapBreakpointCheck.TryCreate(condition, hitCondition, out check, out error))
            {
                return false;
            }

            if (check?.Condition != null)
            {
                List<string> names = new List<string>();
                check.Condition.AddRegisterNames(names);
                for (int i = 0; i < names.Count; i++)
                {
                    if (!((IConditionValues)this).TryGetRegister(names[i], out _))
                    {
                        error = "Bad condition: this CPU has no register named '" + names[i] + "'.";
                        check = null;
                        return false;
                    }
                }
            }
            return true;
        }

        /// <inheritdoc/>
        bool IConditionValues.TryGetRegister(string name, out long value)
        {
            value = 0;
            RegistersBase? regs = DebugCpu?.CpuRegisters;
            if (regs == null || !regs.TryBuildLiveAccessor(name, out RegisterReadAccessor read, out _))
            {
                return false;
            }
            value = (long)read(regs);
            return true;
        }

        /// <inheritdoc/>
        bool IConditionValues.TryReadMemory(long address, out long value)
        {
            value = 0;
            if (address < 0 || address > uint.MaxValue || DebugCpu == null)
            {
                return false;
            }

            // A machine that is not addressed byte by byte gives its own unit (the ND-100: a word).
            if (_machine is IMachineDebugMemoryCell cellReader)
            {
                if (!cellReader.TryReadDebugMemoryCell((uint)address, out ulong cell))
                {
                    return false;
                }
                value = (long)cell;
                return true;
            }

            value = DebugCpu.ReadByteForDebugger((uint)address);
            return true;
        }
    }
}
