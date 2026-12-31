//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Common;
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

        /// <summary>The name a condition on a memory break point uses for the address of the access.</summary>
        public const string AccessAddressName = "ADDRESS";

        /// <summary>
        /// The name a condition on a memory break point uses for the value of the access: what
        /// is written or was read, as far as the machine reports it. A machine that reports an
        /// access before it happens and without a value (a read on the ND-100) has none; a
        /// condition that names it then stops and says so.
        /// </summary>
        public const string AccessValueName = "VALUE";

        // The access a memory break point's condition is being worked out for. Set and cleared
        // on the CPU's thread around the question.
        private bool _accessActive;
        private uint _accessAddress;
        private ulong _accessValue;
        private bool _accessHasValue;

        /// <summary>
        /// How many lines of break point messages go out in one second. A message in a loop makes
        /// millions; a client shows none of them in time and the machine would crawl.
        /// </summary>
        internal const int MaxLogLinesPerSecond = 100;

        private long _logSecondStart;
        private int _logLinesThisSecond;
        private long _logLinesLeftOut;

        // Whether one more line may go out now, from whichever processor. Tells of the lines left out when a new second begins.
        private bool MayLogLine()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_logLinesThisSecond == 0 || now - _logSecondStart >= System.Diagnostics.Stopwatch.Frequency)
            {
                TellLeftOutLogLines();
                _logSecondStart = now;
                _logLinesThisSecond = 0;
            }
            if (_logLinesThisSecond >= MaxLogLinesPerSecond)
            {
                _logLinesLeftOut++;
                return false;
            }
            _logLinesThisSecond++;
            return true;
        }

        private void TellLeftOutLogLines()
        {
            long leftOut = _logLinesLeftOut;
            if (leftOut == 0) return;
            _logLinesLeftOut = 0;
            EmitLogText("(" + leftOut + " more log lines left out: at most " + MaxLogLinesPerSecond + " a second are sent)");
        }

        // A break point with a log message was reached: the line goes to the clients and the
        // machine runs on.
        private void EmitBreakpointLog(DapLogMessage message)
        {
            if (Front.MayLogLine()) EmitLogText(message.Format(this, ShownBase));
        }

        private void EmitLogText(string text)
        {
            EmitEvent(new Protocol.Messages.DapEvent
            {
                Event = Protocol.Constants.DapEventNames.Output,
                Body = new Protocol.Events.OutputEventBody
                {
                    Category = Protocol.Enums.DapOutputCategory.Console,
                    Output = text + "\n",
                }
            });
        }

        /// <summary>
        /// Reads the condition and hit count rule a client sent with a break point, and makes
        /// sure every register the condition names exists on this CPU.
        /// </summary>
        /// <param name="condition">The condition text, or null.</param>
        /// <param name="hitCondition">The hit count rule text, or null.</param>
        /// <param name="check">Receives the check; null when the break point stops every time.</param>
        /// <param name="error">Receives what is wrong, for the answer to the client.</param>
        /// <param name="onMemory">True for a break point on memory, whose condition may name the access (<c>ADDRESS</c>, <c>VALUE</c>).</param>
        /// <param name="logMessage">The line to write instead of stopping, or null for a break point that stops.</param>
        /// <returns><see langword="false"/> when the break point must be refused.</returns>
        private bool TryReadBreakpointCheck(string? condition, string? hitCondition, out DapBreakpointCheck? check, out string error, bool onMemory = false, string? logMessage = null)
        {
            if (!DapBreakpointCheck.TryCreate(condition, hitCondition, logMessage, this, out check, out error))
            {
                return false;
            }

            if (check != null && (check.Condition != null || check.LogMessage != null))
            {
                List<string> names = new List<string>();
                check.Condition?.AddRegisterNames(names);
                int conditionNames = names.Count;
                check.LogMessage?.AddRegisterNames(names);
                for (int i = 0; i < names.Count; i++)
                {
                    if (onMemory && (IsAccessName(names[i], AccessAddressName) || IsAccessName(names[i], AccessValueName)))
                    {
                        continue;
                    }
                    if (!((IConditionValues)this).TryGetRegister(names[i], out _))
                    {
                        error = (i < conditionNames ? "Bad condition" : "Bad log message") + ": this CPU has no register named '" + names[i] + "'.";
                        check = null;
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool IsAccessName(string name, string accessName)
        {
            return string.Equals(name, accessName, System.StringComparison.OrdinalIgnoreCase);
        }

        /// <inheritdoc/>
        bool IConditionValues.TryGetRegister(string name, out long value)
        {
            value = 0;
            // In a condition on a memory break point the two names of the access come first.
            if (_accessActive)
            {
                if (IsAccessName(name, AccessAddressName))
                {
                    value = _accessAddress;
                    return true;
                }
                if (IsAccessName(name, AccessValueName))
                {
                    value = (long)_accessValue;
                    return _accessHasValue;
                }
            }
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
