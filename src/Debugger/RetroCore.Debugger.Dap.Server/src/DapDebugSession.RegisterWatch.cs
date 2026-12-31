//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.CPU.Base;
using RetroCore.Common;

namespace RetroCore.Debugger.Dap.Server
{
    /// <summary>
    /// Register-watch surface of the DAP session: translating <c>reg:NAME</c> data
    /// breakpoints (with an optional condition) into armed <see cref="RegisterWatch"/>
    /// entries on the CPU, and rendering the firing back onto the DAP wire.
    /// </summary>
    /// <remarks>
    /// A register watch reaches the wire through the standard <c>dataBreakpointInfo</c> /
    /// <c>setDataBreakpoints</c> requests: registers ARE DAP variables (in the "Registers"
    /// scope), so <c>dataBreakpointInfo</c> on a register variable is the spec-correct entry
    /// point. We fabricate the dataId <c>reg:NAME</c> there; <c>setDataBreakpoints</c> then
    /// recognises that prefix and arms a CPU register watch instead of a memory watchpoint.
    /// All condition parsing lives here (the single source of truth) — the CLI and GUI clients
    /// merely build the condition string and pass it through verbatim.
    /// </remarks>
    public sealed partial class DapDebugSession
    {
        /// <summary>Prefix that marks a data breakpoint's dataId as a CPU register watch.</summary>
        private const string RegisterWatchDataIdPrefix = Protocol.Types.DataBreakpoint.RegisterPrefix;

        /// <summary>
        /// Wire-id offset applied to register-watch ids so they never collide with memory
        /// watchpoint ids or PC-breakpoint ids in the same <c>setDataBreakpoints</c> response
        /// or <c>stopped</c> event. The raw arm id (1, 2, …) lives in the low bits.
        /// </summary>
        private int RegisterWatchWireIdBase => Protocol.Types.DataBreakpoint.RegisterNumberBase + FirstBreakpointNumber - 1;

        /// <summary>
        /// True when the given dataId names a CPU register watch (<c>reg:NAME</c>) rather than
        /// a memory address.
        /// </summary>
        /// <param name="dataId">The data breakpoint's dataId.</param>
        /// <returns><see langword="true"/> for a <c>reg:</c>-prefixed dataId.</returns>
        private static bool IsRegisterWatchDataId(string? dataId)
        {
            return dataId != null && dataId.StartsWith(RegisterWatchDataIdPrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Resolve a register name to a <c>reg:NAME</c> dataId, if the attached CPU exposes a
        /// watchable register by that name.
        /// </summary>
        /// <param name="name">Register name from the <c>dataBreakpointInfo</c> request.</param>
        /// <param name="dataId">On success, the fabricated <c>reg:NAME</c> dataId.</param>
        /// <returns><see langword="true"/> when the register exists and can be watched.</returns>
        private bool TryResolveRegisterDataId(string? name, out string dataId)
        {
            dataId = "";
            if (string.IsNullOrEmpty(name)) return false;
            RegistersBase? regs = DebugCpu?.CpuRegisters;
            if (regs == null) return false;
            if (!regs.TryBuildLiveAccessor(name, out _, out _)) return false;
            dataId = RegisterWatchDataIdPrefix + name;
            return true;
        }

        /// <summary>
        /// Arm a CPU register watch from a <c>reg:NAME</c> data breakpoint and produce the DAP
        /// <see cref="Protocol.Types.Breakpoint"/> describing the result. Never throws — parse
        /// or resolution failures come back as <c>Verified = false</c> with a message.
        /// </summary>
        /// <param name="bp">The incoming data breakpoint (dataId already known to be <c>reg:</c>).</param>
        /// <returns>The verified (or rejected) breakpoint to echo back to the IDE.</returns>
        private Protocol.Types.Breakpoint ArmRegisterWatchFromDataBreakpoint(Protocol.Types.DataBreakpoint bp)
        {
            RegistersBase? regs = DebugCpu?.CpuRegisters;
            if (regs == null)
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = "No CPU attached for register watch." };
            }

            string name = bp.DataId.Substring(RegisterWatchDataIdPrefix.Length);
            if (!regs.TryBuildLiveAccessor(name, out RegisterReadAccessor read, out int bitWidth))
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = "Unknown register: " + name };
            }

            if (!TryReadRegisterAccess(bp, name, out RegisterWatchAccess access, out string? note, out string accessError))
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = accessError };
            }

            string? condition = IsWrittenCondition(bp.Condition) ? null : bp.Condition;
            if (!TryParseRegisterCondition(condition, bitWidth,
                    out RegisterWatchMode mode, out RegisterWatchOp op, out ulong mask, out ulong target, out string error))
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = error };
            }

            RegisterWatch watch = new RegisterWatch
            {
                Read = read,
                RegisterName = name,
                Mode = mode,
                Op = op,
                Target = target,
                Mask = mask,
                Access = access,
            };
            int armId = DebugCpu!.ArmRegisterWatch(in watch);
            if (armId < 0)
            {
                // Unreachable while TryBuildLiveAccessor above guarantees a non-null accessor, but
                // ArmRegisterWatch owns that contract now -- report the refusal instead of handing
                // the IDE a breakpoint id derived from -1.
                return new Protocol.Types.Breakpoint { Verified = false, Message = "Register watch rejected: " + name };
            }

            return new Protocol.Types.Breakpoint { Id = RegisterWatchWireIdBase + armId, Verified = true, Message = note };
        }

        // "written" as the condition: every write, also of the value that is there. The standard's
        // access type "write" alone is what editors call "break on value change", and stays that.
        private const string WrittenCondition = "written";

        private static bool IsWrittenCondition(string? condition)
        {
            return condition != null && condition.AsSpan().Trim().Equals(WrittenCondition, StringComparison.OrdinalIgnoreCase);
        }

        // What a break point on a register waits for: a use of the register, or its value (None).
        // A CPU that does not report the use can still stop when the value changes; a read alone
        // it cannot do at all, and that is refused.
        private bool TryReadRegisterAccess(Protocol.Types.DataBreakpoint bp, string name, out RegisterWatchAccess access, out string? note, out string error)
        {
            access = RegisterWatchAccess.None;
            note = null;
            error = "";
            bool written = IsWrittenCondition(bp.Condition);
            if (written)
            {
                access = RegisterWatchAccess.Write;
            }
            else if (!bp.HasAccessType || bp.AccessType == Protocol.Enums.DapDataAccessType.Write)
            {
                return true;
            }
            else if (!string.IsNullOrWhiteSpace(bp.Condition))
            {
                if (bp.AccessType == Protocol.Enums.DapDataAccessType.ReadWrite) return true;
                error = "A stop on a register being read takes no condition: " + bp.Condition;
                return false;
            }
            else
            {
                access = bp.AccessType == Protocol.Enums.DapDataAccessType.Read ? RegisterWatchAccess.Read : RegisterWatchAccess.Read | RegisterWatchAccess.Write;
            }

            if (DebugCpu!.RegisterUseBit(name) != 0) return true;
            if (access == RegisterWatchAccess.Read)
            {
                error = "This processor does not tell when register " + name + " is read.";
                return false;
            }

            access = RegisterWatchAccess.None;
            note = "This processor does not tell when register " + name + " is used: it stops when the value changes.";
            return true;
        }

        /// <summary>
        /// Append the currently-armed register watches to a <c>dataBreakpointInfo</c> /
        /// list response.
        /// </summary>
        /// <param name="list">The list being built by <c>HandleListDataBreakpoints</c>.</param>
        private void AppendArmedRegisterWatches(List<Protocol.Types.Breakpoint> list)
        {
            if (_machine == null) return;
            RegisterWatch[] watches = DebugCpu!.GetArmedRegisterWatches();
            for (int i = 0; i < watches.Length; i++)
            {
                RegisterWatch w = watches[i];
                list.Add(new Protocol.Types.Breakpoint
                {
                    Id = RegisterWatchWireIdBase + w.Id,
                    Verified = true,
                    InstructionReference = RegisterWatchDataIdPrefix + w.RegisterName,
                    Message = DescribeRegisterWatch(in w),
                    DataBreakpoint = DataBreakpointAsSent(RegisterWatchWireIdBase + w.Id) ?? new Protocol.Types.DataBreakpoint
                    {
                        // Armed on the CPU by somebody else, not by a client: written as a client would send it.
                        DataId = RegisterWatchDataIdPrefix + w.RegisterName,
                        AccessType = w.Access == RegisterWatchAccess.Read ? Protocol.Enums.DapDataAccessType.Read
                            : w.Access == (RegisterWatchAccess.Read | RegisterWatchAccess.Write) ? Protocol.Enums.DapDataAccessType.ReadWrite
                            : Protocol.Enums.DapDataAccessType.Write,
                        Condition = w.Access == RegisterWatchAccess.Write ? WrittenCondition : RegisterWatchCondition(in w),
                    },
                });
            }
        }

        /// <summary>
        /// Build the <c>stopped</c>-event hit-id list for the most recent register-watch firing,
        /// translating raw arm ids into wire ids.
        /// </summary>
        /// <returns>The wire hit ids, or null when no register watch fired.</returns>
        private List<int>? BuildRegisterWatchHitIds()
        {
            if (_machine == null) return null;
            IReadOnlyList<int> raw = DebugCpu!.LastRegisterWatchHits;
            if (raw.Count == 0) return null;
            List<int> ids = new List<int>(raw.Count);
            for (int i = 0; i < raw.Count; i++)
            {
                ids.Add(RegisterWatchWireIdBase + raw[i]);
            }
            return ids;
        }

        /// <summary>Render a one-line human-readable description of an armed register watch.</summary>
        private static string DescribeRegisterWatch(in RegisterWatch w)
        {
            switch (w.Access)
            {
                case RegisterWatchAccess.Read: return "Register " + w.RegisterName + " is read";
                case RegisterWatchAccess.Write: return "Register " + w.RegisterName + " is written";
                case RegisterWatchAccess.Read | RegisterWatchAccess.Write: return "Register " + w.RegisterName + " is read or written";
            }

            if (w.Mode == RegisterWatchMode.AnyChange)
            {
                if (w.Mask == ulong.MaxValue) return "Register " + w.RegisterName + " any change";
                return "Register " + w.RegisterName + " bits 0x" + w.Mask.ToString("X") + " changed";
            }

            string condition = RegisterWatchCondition(in w)!;
            return "Register " + w.RegisterName + " " + condition;
        }

        /// <summary>
        /// Writes the condition of an armed register watch in the grammar below, the opposite of
        /// <see cref="TryParseRegisterCondition"/>.
        /// </summary>
        /// <param name="w">
        /// The watch.
        /// </param>
        /// <returns>
        /// The condition, or null for any change of the whole register.
        /// </returns>
        private static string? RegisterWatchCondition(in RegisterWatch w)
        {
            if (w.Mode == RegisterWatchMode.AnyChange)
            {
                // The grammar has one form with a mask for a change, and it names one bit.
                return w.Mask == ulong.MaxValue ? null : "bit " + System.Numerics.BitOperations.TrailingZeroCount(w.Mask) + " changed";
            }

            string opText;
            switch (w.Op)
            {
                case RegisterWatchOp.Eq: opText = "=="; break;
                case RegisterWatchOp.Ne: opText = "!="; break;
                case RegisterWatchOp.Lt: opText = "<"; break;
                case RegisterWatchOp.Gt: opText = ">"; break;
                case RegisterWatchOp.Le: opText = "<="; break;
                case RegisterWatchOp.Ge: opText = ">="; break;
                default: opText = "?"; break;
            }
            string maskText = w.Mask == ulong.MaxValue ? "" : ("& 0x" + w.Mask.ToString("X") + " ");
            return maskText + opText + " 0x" + w.Target.ToString("X");
        }

        // ── Condition grammar (single source of truth) ──────────────────────
        //
        //  (empty)            → AnyChange, mask=all-ones
        //  == 0x50000204      → ValueMatch Eq,  mask=all-ones, target=0x50000204
        //  != N / < N / >= N  → ValueMatch op,  mask=all-ones, target=N
        //  & 0xFF == 0x42     → ValueMatch Eq,  mask=0xFF,     target=0x42
        //  bit 27 -> 1 / set  → ValueMatch Eq,  mask=1<<27,    target=1<<27
        //  bit 27 -> 0 / clear→ ValueMatch Eq,  mask=1<<27,    target=0
        //  bit 27 changed/bit → AnyChange,      mask=1<<27
        //
        // ValueMatch fires on the EDGE into the matching state (CpuBase tracks WasMatched).
        // AnyChange fires when (value & Mask) differs from the previous masked value.

        /// <summary>
        /// Parse a register-watch condition string into mode / operator / mask / target.
        /// </summary>
        /// <param name="condition">Condition text (may be null or empty for any-change).</param>
        /// <param name="bitWidth">Register bit width, used to validate bit indices.</param>
        /// <param name="mode">Resulting watch mode.</param>
        /// <param name="op">Resulting comparison operator (value-match only).</param>
        /// <param name="mask">Resulting mask (all-ones unless a bit/masked form was used).</param>
        /// <param name="target">Resulting target value (value-match only).</param>
        /// <param name="error">On failure, a human-readable reason.</param>
        /// <returns><see langword="true"/> when the condition parsed successfully.</returns>
        private bool TryParseRegisterCondition(string? condition, int bitWidth,
            out RegisterWatchMode mode, out RegisterWatchOp op, out ulong mask, out ulong target, out string error)
        {
            mode = RegisterWatchMode.AnyChange;
            op = RegisterWatchOp.Eq;
            mask = ulong.MaxValue;
            target = 0;
            error = "";

            string c = condition == null ? "" : condition.Trim();
            if (c.Length == 0)
            {
                // No condition → break on any change to the whole register.
                mode = RegisterWatchMode.AnyChange;
                mask = ulong.MaxValue;
                return true;
            }

            int maxBit = (bitWidth > 0 && bitWidth <= 64) ? bitWidth : 64;

            // ── bit watches: "bit N ..." ────────────────────────────────────
            if (c.StartsWith("bit", StringComparison.OrdinalIgnoreCase))
            {
                string rest = c.Substring(3).Trim();
                int sp = 0;
                while (sp < rest.Length && !char.IsWhiteSpace(rest[sp])) sp++;
                string idxTok = rest.Substring(0, sp);
                string tail = rest.Substring(sp).Trim();

                if (!TryParseNumericLiteralU64(idxTok, out ulong bitIdx) || bitIdx >= (ulong)maxBit)
                {
                    error = "Bad bit index in condition '" + condition + "' (register is " + maxBit + "-bit).";
                    return false;
                }
                ulong bitMask = 1UL << (int)bitIdx;

                // Normalise the tail: drop arrow / equals / spaces so "-> 1", "=1", "1" all map alike.
                string norm = tail.Replace("->", "").Replace("=", "").Replace(" ", "").ToLowerInvariant();
                if (norm.Length == 0 || norm == "changed")
                {
                    mode = RegisterWatchMode.AnyChange;
                    mask = bitMask;
                    return true;
                }
                if (norm == "1" || norm == "set" || norm == "high" || norm == "true")
                {
                    mode = RegisterWatchMode.ValueMatch;
                    op = RegisterWatchOp.Eq;
                    mask = bitMask;
                    target = bitMask;
                    return true;
                }
                if (norm == "0" || norm == "clear" || norm == "low" || norm == "false")
                {
                    mode = RegisterWatchMode.ValueMatch;
                    op = RegisterWatchOp.Eq;
                    mask = bitMask;
                    target = 0;
                    return true;
                }
                error = "Bad bit condition '" + condition + "'. Use: bit N -> 1 | bit N -> 0 | bit N changed.";
                return false;
            }

            // ── masked value: "& MASK OP VAL" ───────────────────────────────
            if (c.StartsWith("&"))
            {
                string rest = c.Substring(1).Trim();
                int sp = 0;
                while (sp < rest.Length && !char.IsWhiteSpace(rest[sp]) && !IsOpChar(rest[sp])) sp++;
                string maskTok = rest.Substring(0, sp);
                if (!TryParseNumericLiteralU64(maskTok, out ulong m))
                {
                    error = "Bad mask in condition '" + condition + "'.";
                    return false;
                }
                mask = m;
                string opPart = rest.Substring(sp).Trim();
                if (!TryParseOpAndValue(opPart, out op, out target, out error)) return false;
                mode = RegisterWatchMode.ValueMatch;
                return true;
            }

            // ── plain value match: "OP VAL" ─────────────────────────────────
            if (TryParseOpAndValue(c, out op, out target, out error))
            {
                mode = RegisterWatchMode.ValueMatch;
                mask = ulong.MaxValue;
                return true;
            }
            if (error.Length == 0) error = "Unrecognised condition: '" + condition + "'.";
            return false;
        }

        /// <summary>True for a character that can start a comparison operator.</summary>
        private static bool IsOpChar(char ch)
        {
            return ch == '=' || ch == '!' || ch == '<' || ch == '>';
        }

        /// <summary>
        /// Parse a leading comparison operator and trailing numeric value (e.g. <c>"== 0x42"</c>).
        /// </summary>
        private bool TryParseOpAndValue(string s, out RegisterWatchOp op, out ulong value, out string error)
        {
            op = RegisterWatchOp.Eq;
            value = 0;
            error = "";

            string t = s.Trim();
            if (t.Length == 0)
            {
                error = "Missing comparison operator and value.";
                return false;
            }

            string rest;
            if (t.StartsWith("==")) { op = RegisterWatchOp.Eq; rest = t.Substring(2); }
            else if (t.StartsWith("!=")) { op = RegisterWatchOp.Ne; rest = t.Substring(2); }
            else if (t.StartsWith("<=")) { op = RegisterWatchOp.Le; rest = t.Substring(2); }
            else if (t.StartsWith(">=")) { op = RegisterWatchOp.Ge; rest = t.Substring(2); }
            else if (t.StartsWith("<")) { op = RegisterWatchOp.Lt; rest = t.Substring(1); }
            else if (t.StartsWith(">")) { op = RegisterWatchOp.Gt; rest = t.Substring(1); }
            else if (t.StartsWith("=")) { op = RegisterWatchOp.Eq; rest = t.Substring(1); }
            else
            {
                error = "Condition must start with a comparison operator (==, !=, <, >, <=, >=): '" + s + "'.";
                return false;
            }

            if (!TryParseNumericLiteralU64(rest, out value))
            {
                error = "Bad value in condition: '" + s + "'.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Parse a numeric literal, in any of the forms of <see cref="NumberText"/>, into a 64-bit unsigned value.
        /// The 64-bit sibling of <c>TryParseNumericLiteral</c> so conditions can target
        /// full-width registers and high bit indices.
        /// </summary>
        private bool TryParseNumericLiteralU64(string? s, out ulong value)
        {
            return NumberText.TryParse(s.AsSpan(), out value);
        }
    }
}
