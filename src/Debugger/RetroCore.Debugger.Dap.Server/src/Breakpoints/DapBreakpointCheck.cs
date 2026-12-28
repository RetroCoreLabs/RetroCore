//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Debugger.Dap.Server.Breakpoints
{
    /// <summary>
    /// The extra questions a break point may carry besides its address: a condition that must
    /// hold, and how many times it must have been reached before it stops.
    /// </summary>
    /// <remarks>
    /// <para>Order, each time the address is reached: the condition first; a time when the
    /// condition does not hold is not counted. Then the count goes up by one and the hit count
    /// rule is asked.</para>
    /// <para>The hit count rule is a number with an optional comparison in front:
    /// <c>5</c> or <c>&gt;=5</c> stops from the fifth time on (the meaning the old ND-100
    /// debugger gave a bare number), <c>==5</c> the fifth time only, <c>&gt;5</c> from the
    /// sixth, <c>&lt;5</c> and <c>&lt;=5</c> the first times only, <c>%5</c> every fifth
    /// time.</para>
    /// <para>A break point on memory gives the number of instructions the CPU has run with each
    /// question. Two questions during the same instruction are one arrival: a 16-bit access
    /// reaches the debugger as two byte accesses, and it must count once. So a block move that
    /// touches a watched range many times inside one instruction also counts once.</para>
    /// <para>A condition that cannot be worked out (memory that cannot be read, a division by
    /// zero) stops the machine and says why: a break point that silently never fires looks the
    /// same as a program that never gets there.</para>
    /// </remarks>
    public sealed class DapBreakpointCheck
    {
        private enum HitRule : byte
        {
            None,
            AtLeast,
            Exactly,
            MoreThan,
            LessThan,
            AtMost,
            Every,
        }

        private readonly DapConditionExpression? _condition;
        private readonly HitRule _hitRule;
        private readonly long _hitTarget;

        // The instruction number of the last question, and the answer given then.
        private long _lastInstruction = -1;
        private bool _lastAnswer;

        private DapBreakpointCheck(DapConditionExpression? condition, HitRule hitRule, long hitTarget, DapLogMessage? logMessage)
        {
            _condition = condition;
            _hitRule = hitRule;
            _hitTarget = hitTarget;
            LogMessage = logMessage;
        }

        /// <summary>
        /// The line to write instead of stopping, or null for a break point that stops. The
        /// condition and the hit count decide when, as for a stop.
        /// </summary>
        public DapLogMessage? LogMessage { get; }

        /// <summary>
        /// True when the last answer to a break point on memory was the answer already given
        /// for the same instruction, so that a line written for it is not written twice.
        /// </summary>
        public bool LastAnswerWasRepeated { get; private set; }

        /// <summary>The condition, or null when the break point has none.</summary>
        public DapConditionExpression? Condition => _condition;

        /// <summary>How many times the address was reached with the condition holding.</summary>
        public long HitCount { get; private set; }

        /// <summary>
        /// Why the last stop happened although the condition could not be worked out; empty
        /// when the last answer was an ordinary one.
        /// </summary>
        public string LastProblem { get; private set; } = "";

        /// <summary>Reads the condition and the hit count rule of one break point.</summary>
        /// <param name="condition">The condition text, or null or empty for none.</param>
        /// <param name="hitCondition">The hit count rule text, or null or empty for none.</param>
        /// <param name="check">Receives the check; null when the break point has neither.</param>
        /// <param name="error">Receives what is wrong with one of the texts.</param>
        /// <returns><see langword="false"/> when a text cannot be read.</returns>
        public static bool TryCreate(string? condition, string? hitCondition, out DapBreakpointCheck? check, out string error)
        {
            return TryCreate(condition, hitCondition, null, true, null, out check, out error);
        }

        /// <summary>Reads the condition, the hit count rule and the log message of one break point.</summary>
        /// <param name="condition">The condition text, or null or empty for none.</param>
        /// <param name="hitCondition">The hit count rule text, or null or empty for none.</param>
        /// <param name="logMessage">The line to write instead of stopping, or null or empty for a break point that stops.</param>
        /// <param name="countsInEights">True on a machine where a zero in front makes a number eight-based.</param>
        /// <param name="registers">Knows the register names, or null; see <see cref="DapConditionExpression.TryParse(string?, bool, IConditionValues?, out DapConditionExpression?, out string)"/>.</param>
        /// <param name="check">Receives the check; null when the break point has none of the three.</param>
        /// <param name="error">Receives what is wrong with one of the texts.</param>
        /// <returns><see langword="false"/> when a text cannot be read.</returns>
        public static bool TryCreate(string? condition, string? hitCondition, string? logMessage, bool countsInEights, IConditionValues? registers, out DapBreakpointCheck? check, out string error)
        {
            check = null;
            error = "";

            DapLogMessage? message = null;
            if (!string.IsNullOrEmpty(logMessage))
            {
                if (!DapLogMessage.TryParse(logMessage, countsInEights, registers, out message, out error))
                {
                    error = "Bad log message: " + error;
                    return false;
                }
            }

            DapConditionExpression? expression = null;
            if (!string.IsNullOrWhiteSpace(condition))
            {
                if (!DapConditionExpression.TryParse(condition, countsInEights, registers, out expression, out error))
                {
                    error = "Bad condition: " + error;
                    return false;
                }
            }

            HitRule rule = HitRule.None;
            long target = 0;
            if (!string.IsNullOrWhiteSpace(hitCondition))
            {
                if (!TryParseHitRule(hitCondition, out rule, out target))
                {
                    error = "Bad hit count '" + hitCondition + "': write a whole number of 1 or more, with ==, >=, >, <, <= or % in front if wanted.";
                    return false;
                }
            }

            if (expression != null || rule != HitRule.None || message != null)
            {
                check = new DapBreakpointCheck(expression, rule, target, message);
            }
            return true;
        }

        /// <summary>
        /// Asks whether a break point on memory stops the machine for this access. A second
        /// question during the same instruction gets the first one's answer and is not counted.
        /// </summary>
        /// <param name="values">Where the condition reads registers and memory.</param>
        /// <param name="instruction">How many instructions the CPU has run.</param>
        /// <returns><see langword="true"/> to stop.</returns>
        public bool ShouldStop(IConditionValues values, long instruction)
        {
            if (instruction == _lastInstruction)
            {
                LastAnswerWasRepeated = true;
                return _lastAnswer;
            }
            LastAnswerWasRepeated = false;
            _lastInstruction = instruction;
            _lastAnswer = ShouldStop(values);
            return _lastAnswer;
        }

        /// <summary>Asks whether the break point stops the machine this time.</summary>
        /// <param name="values">Where the condition reads registers and memory.</param>
        /// <returns><see langword="true"/> to stop.</returns>
        public bool ShouldStop(IConditionValues values)
        {
            LastProblem = "";
            if (_condition != null)
            {
                if (!_condition.TryEvaluate(values, out long value, out string problem))
                {
                    LastProblem = "The condition '" + _condition.Text + "' could not be worked out: " + problem;
                    return true;
                }
                if (value == 0)
                {
                    return false;
                }
            }

            HitCount++;
            switch (_hitRule)
            {
                case HitRule.AtLeast: return HitCount >= _hitTarget;
                case HitRule.Exactly: return HitCount == _hitTarget;
                case HitRule.MoreThan: return HitCount > _hitTarget;
                case HitRule.LessThan: return HitCount < _hitTarget;
                case HitRule.AtMost: return HitCount <= _hitTarget;
                case HitRule.Every: return HitCount % _hitTarget == 0;
                default: return true;
            }
        }

        private static bool TryParseHitRule(string text, out HitRule rule, out long target)
        {
            rule = HitRule.None;
            target = 0;
            ReadOnlySpan<char> t = text.AsSpan().Trim();

            if (t.StartsWith("==")) { rule = HitRule.Exactly; t = t.Slice(2); }
            else if (t.StartsWith(">=")) { rule = HitRule.AtLeast; t = t.Slice(2); }
            else if (t.StartsWith("<=")) { rule = HitRule.AtMost; t = t.Slice(2); }
            else if (t.StartsWith(">")) { rule = HitRule.MoreThan; t = t.Slice(1); }
            else if (t.StartsWith("<")) { rule = HitRule.LessThan; t = t.Slice(1); }
            else if (t.StartsWith("%")) { rule = HitRule.Every; t = t.Slice(1); }
            else if (t.StartsWith("=")) { rule = HitRule.Exactly; t = t.Slice(1); }
            else { rule = HitRule.AtLeast; }

            if (!long.TryParse(t.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out target) || target < 1)
            {
                rule = HitRule.None;
                return false;
            }
            return true;
        }
    }
}
