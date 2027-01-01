//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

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
    /// <summary>Which of the three lists of breakpoints is meant.</summary>
    public enum BreakpointKind
    {
        /// <summary>At an instruction.</summary>
        Instruction,

        /// <summary>On a line of a source file.</summary>
        Line,

        /// <summary>On memory, an I/O port or a register.</summary>
        Data,
    }

    /// <summary>A breakpoint as the user wants it.</summary>
    public sealed class BreakpointWish
    {
        /// <summary>Gets or sets the list it belongs to.</summary>
        public BreakpointKind Kind { get; set; }

        /// <summary>Gets or sets the address, the register (<c>reg:A</c>), or the file and line (<c>boot.s:12</c>).</summary>
        public string Place { get; set; } = string.Empty;

        /// <summary>Gets or sets the condition; empty for none.</summary>
        public string Condition { get; set; } = string.Empty;

        /// <summary>Gets or sets at which count it stops; empty for every time.</summary>
        public string HitCondition { get; set; } = string.Empty;

        /// <summary>Gets or sets the text it writes instead of stopping; empty to stop.</summary>
        public string LogMessage { get; set; } = string.Empty;

        /// <summary>Gets or sets on which access one on memory stops.</summary>
        public DapDataAccessType Access { get; set; } = DapDataAccessType.Write;

        /// <summary>Gets or sets the breakpoint this one takes the place of, or null for a new one.</summary>
        public BreakpointItem? Replaces { get; set; }
    }

    /// <summary>Is told how a change of the breakpoints went.</summary>
    /// <param name="problem">Why it was not made; empty when it was.</param>
    public delegate void BreakpointChanged(string problem);

    /// <summary>
    /// The breakpoints. They are kept by the debugger, in the one list its clients and the commands use as well;
    /// the window shows that list and sends changes to it.
    /// </summary>
    public partial class DapSession
    {
        private delegate void BreakpointsListed(List<Breakpoint> list);

        /// <summary>Why the last change of a breakpoint was not made. Empty when it was.</summary>
        [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
        private string _breakpointMessage = string.Empty;

        /// <summary>
        /// Toggles an instruction breakpoint at <paramref name="addr"/> (clicked in the disassembly).
        /// </summary>
        /// <param name="addr">
        /// The instruction address.
        /// </param>
        public void ToggleBreakpoint(uint addr)
        {
            BreakpointItem? there = BreakpointAt(addr);
            if (there != null)
            {
                RemoveBreakpoint(there);
                return;
            }
            SetBreakpoint(new BreakpointWish { Place = DapReader.AddressText(addr) }, NoteBreakpointProblem);
        }

        /// <summary>Finds the breakpoint at an address of the code that is shown.</summary>
        /// <param name="addr">The address.</param>
        /// <returns>The breakpoint, or null.</returns>
        public BreakpointItem? BreakpointAt(uint addr)
        {
            for (int i = 0; i < SourceBreakpoints.Count; i++)
            {
                if (SourceBreakpoints[i].Address == addr) return SourceBreakpoints[i];
            }
            return null;
        }

        /// <summary>Sets a breakpoint, or changes one.</summary>
        /// <param name="wish">What is wanted.</param>
        /// <param name="done">Is told how it went, on the UI thread.</param>
        public void SetBreakpoint(BreakpointWish wish, BreakpointChanged done)
        {
            if (string.IsNullOrWhiteSpace(wish.Place))
            {
                done("Say where it has to stop.");
                return;
            }
            switch (wish.Kind)
            {
                case BreakpointKind.Line:
                    SetLineBreakpoint(wish, done);
                    break;
                case BreakpointKind.Data:
                    SetDataBreakpoint(wish, done);
                    break;
                default:
                    SetInstructionBreakpoint(wish, done);
                    break;
            }
        }

        /// <summary>Removes a breakpoint.</summary>
        /// <param name="item">Its row.</param>
        public void RemoveBreakpoint(BreakpointItem item)
        {
            if (item.SourcePath != null)
            {
                SendLines(item.SourcePath, LinesOf(item.SourcePath, item), NoteBreakpointProblem);
                return;
            }
            if (Watchpoints.Contains(item))
            {
                ListData(listed => SendData(DataBut(listed, item), null, NoteBreakpointProblem));
                return;
            }
            ListInstructions(listed => SendInstructions(InstructionsBut(listed, item), null, NoteBreakpointProblem));
        }

        /// <summary>Removes all breakpoints of a list.</summary>
        /// <param name="kind">The list.</param>
        public void RemoveAllBreakpoints(BreakpointKind kind)
        {
            if (kind == BreakpointKind.Data)
            {
                SendData(new List<DataBreakpoint>(), null, NoteBreakpointProblem);
                return;
            }
            // The list of instruction breakpoints shows the ones on source lines too.
            List<string> files = new List<string>();
            for (int i = 0; i < LineBreakpoints.Count; i++)
            {
                string file = LineBreakpoints[i].SourcePath!;
                if (!files.Contains(file)) files.Add(file);
            }
            for (int i = 0; i < files.Count; i++) SendLines(files[i], new List<SourceBreakpoint>(), NoteBreakpointProblem);
            if (kind == BreakpointKind.Instruction) SendInstructions(new List<InstructionBreakpoint>(), null, NoteBreakpointProblem);
        }

        /// <summary>Switches a breakpoint on or off. It keeps its place, its condition and its count.</summary>
        /// <param name="item">Its row.</param>
        /// <param name="on">Whether it has to stop the machine.</param>
        public void SwitchBreakpoint(BreakpointItem item, bool on)
        {
            SetBreakpointEnabledRequest request = new SetBreakpointEnabledRequest
            {
                Kind = Watchpoints.Contains(item) ? SetBreakpointEnabledRequest.DataKind : SetBreakpointEnabledRequest.InstructionKind,
                BreakpointId = item.Id,
                Enabled = on,
            };
            Ask(DapCommands.SetBreakpointEnabled, request, answer =>
            {
                NoteBreakpointProblem(answer.Success ? string.Empty : Reason(answer));
                // The switch on the screen has moved already: put it where the debugger has it.
                if (!answer.Success) item.Enabled = !on;
            });
        }

        /// <summary>Asks whether the processor can stop on a change of a register.</summary>
        /// <param name="register">The register's name.</param>
        /// <param name="done">Is told why not; empty when it can.</param>
        public void CanWatchRegister(string register, BreakpointChanged done)
        {
            Ask(DapCommands.DataBreakpointInfo, new DataBreakpointInfoRequest { Name = register }, answer =>
            {
                if (!answer.Success || answer.Body == null)
                {
                    done(Reason(answer));
                    return;
                }
                DataBreakpointInfoResponseBody info = DapClient.DeserializeBody<DataBreakpointInfoResponseBody>(answer);
                done(info.DataId != null ? string.Empty : info.Description.Length != 0 ? info.Description : "This processor cannot stop on the register " + register + ".");
            });
        }

        private void SetInstructionBreakpoint(BreakpointWish wish, BreakpointChanged done)
        {
            InstructionBreakpoint wanted = new InstructionBreakpoint
            {
                InstructionReference = Place(wish.Place),
                Condition = OrNull(wish.Condition),
                HitCondition = OrNull(wish.HitCondition),
                LogMessage = OrNull(wish.LogMessage),
            };
            ListInstructions(listed =>
            {
                List<InstructionBreakpoint> list = InstructionsBut(listed, wish.Replaces);
                // Refused: what was there is set again.
                List<InstructionBreakpoint>? back = wish.Replaces == null ? null : InstructionsBut(listed, null);
                list.Add(wanted);
                SendInstructions(list, back, done);
            });
        }

        private void SetDataBreakpoint(BreakpointWish wish, BreakpointChanged done)
        {
            bool register = wish.Place.StartsWith(DataBreakpoint.RegisterPrefix, StringComparison.OrdinalIgnoreCase);
            DataBreakpoint wanted = new DataBreakpoint
            {
                DataId = register ? wish.Place.Trim() : Place(wish.Place),
                AccessType = wish.Access,
                Condition = OrNull(wish.Condition),
                HitCondition = OrNull(wish.HitCondition),
                LogMessage = OrNull(wish.LogMessage),
            };
            ListData(listed =>
            {
                List<DataBreakpoint> list = DataBut(listed, wish.Replaces);
                List<DataBreakpoint>? back = wish.Replaces == null ? null : DataBut(listed, null);
                list.Add(wanted);
                SendData(list, back, done);
            });
        }

        private void SetLineBreakpoint(BreakpointWish wish, BreakpointChanged done)
        {
            int colon = wish.Place.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(wish.Place.AsSpan(colon + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int line) || line < 1)
            {
                done("Write the file and the line, for example boot.s:12.");
                return;
            }
            string file = wish.Place.Substring(0, colon).Trim();
            if (wish.Replaces?.SourcePath != null && wish.Replaces.SourcePath != file)
            {
                SendLines(wish.Replaces.SourcePath, LinesOf(wish.Replaces.SourcePath, wish.Replaces), NoteBreakpointProblem);
            }
            List<SourceBreakpoint> list = LinesOf(file, wish.Replaces);
            list.Add(new SourceBreakpoint
            {
                Line = line,
                Condition = OrNull(wish.Condition),
                HitCondition = OrNull(wish.HitCondition),
                LogMessage = OrNull(wish.LogMessage),
            });
            SendLines(file, list, done);
        }

        // The breakpoints of a file as they are sent again, without one of them.
        private List<SourceBreakpoint> LinesOf(string file, BreakpointItem? without)
        {
            List<SourceBreakpoint> list = new List<SourceBreakpoint>();
            for (int i = 0; i < LineBreakpoints.Count; i++)
            {
                BreakpointItem item = LineBreakpoints[i];
                if (item.SourcePath != file || ReferenceEquals(item, without)) continue;
                list.Add(new SourceBreakpoint
                {
                    Line = item.Line,
                    Condition = OrNull(item.Condition),
                    HitCondition = OrNull(item.HitCondition),
                    LogMessage = OrNull(item.LogMessage),
                });
            }
            return list;
        }

        // The list as it is sent again, without one of them. Those on source lines are kept in a list of their own.
        private static List<InstructionBreakpoint> InstructionsBut(List<Breakpoint> listed, BreakpointItem? without)
        {
            List<InstructionBreakpoint> list = new List<InstructionBreakpoint>();
            for (int i = 0; i < listed.Count; i++)
            {
                if (listed[i].InstructionBreakpoint == null || listed[i].Source != null) continue;
                if (without != null && listed[i].Id == without.Id) continue;
                list.Add(listed[i].InstructionBreakpoint!);
            }
            return list;
        }

        private static List<DataBreakpoint> DataBut(List<Breakpoint> listed, BreakpointItem? without)
        {
            List<DataBreakpoint> list = new List<DataBreakpoint>();
            for (int i = 0; i < listed.Count; i++)
            {
                if (listed[i].DataBreakpoint == null || (without != null && listed[i].Id == without.Id)) continue;
                list.Add(listed[i].DataBreakpoint!);
            }
            return list;
        }

        private void ListInstructions(BreakpointsListed then)
        {
            Ask(DapCommands.ListInstructionBreakpoints, new ListInstructionBreakpointsRequest(), answer =>
            {
                if (!answer.Success) NoteBreakpointProblem(Reason(answer));
                else then(DapClient.DeserializeBody<ListInstructionBreakpointsResponseBody>(answer).Breakpoints);
            });
        }

        private void ListData(BreakpointsListed then)
        {
            Ask(DapCommands.ListDataBreakpoints, new ListDataBreakpointsRequest(), answer =>
            {
                if (!answer.Success) NoteBreakpointProblem(Reason(answer));
                else then(DapClient.DeserializeBody<ListDataBreakpointsResponseBody>(answer).Breakpoints);
            });
        }

        private void SendInstructions(List<InstructionBreakpoint> list, List<InstructionBreakpoint>? back, BreakpointChanged done)
        {
            Ask(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest { Breakpoints = list }, answer =>
            {
                string problem = ProblemWithLast(answer, list.Count);
                if (problem.Length != 0 && back != null) SendInstructions(back, null, NoteBreakpointProblem);
                Finish(problem, done);
            });
        }

        private void SendData(List<DataBreakpoint> list, List<DataBreakpoint>? back, BreakpointChanged done)
        {
            Ask(DapCommands.SetDataBreakpoints, new SetDataBreakpointsRequest { Breakpoints = list }, answer =>
            {
                string problem = ProblemWithLast(answer, list.Count);
                if (problem.Length != 0 && back != null) SendData(back, null, NoteBreakpointProblem);
                Finish(problem, done);
            });
        }

        private void SendLines(string file, List<SourceBreakpoint> list, BreakpointChanged done)
        {
            SetBreakpointsRequest request = new SetBreakpointsRequest
            {
                Source = new Source { Name = System.IO.Path.GetFileName(file), Path = file },
                Breakpoints = list,
            };
            Ask(DapCommands.SetBreakpoints, request, answer => Finish(ProblemWithLast(answer, list.Count), done));
        }

        // The one that was added is the last of the list.
        private static string ProblemWithLast(DapResponse answer, int sent)
        {
            if (!answer.Success) return Reason(answer);
            if (sent == 0 || answer.Body == null) return string.Empty;
            List<Breakpoint> set = DapClient.DeserializeBody<SetBreakpointsResponseBody>(answer).Breakpoints;
            if (set.Count == 0 || set[set.Count - 1].Verified) return string.Empty;
            string? message = set[set.Count - 1].Message;
            return string.IsNullOrEmpty(message) ? "The debugger could not set it." : message;
        }

        private void Finish(string problem, BreakpointChanged done)
        {
            BreakpointMessage = string.Empty;
            done(problem);
            RefreshNow();
        }

        private void NoteBreakpointProblem(string problem)
        {
            BreakpointMessage = problem;
        }

        // An address without a mark is hexadecimal, as in the other panels of this window. What stands around it
        // (a processor, an address space, a level, a program) and a name stay as they are.
        private static string Place(string typed)
        {
            string text = typed.Trim();
            int start = text.LastIndexOfAny(s_beforeAddress) + 1;
            int end = text.IndexOfAny(s_afterAddress, start);
            if (end < 0) end = text.Length;
            if (end == start) return text;
            if (text[start] == '$') return text.Substring(0, start) + "0x" + text.Substring(start + 1);
            for (int i = start; i < end; i++)
            {
                if (!char.IsAsciiHexDigit(text[i])) return text;
            }
            return text.Substring(0, start) + "0x" + text.Substring(start);
        }

        private static readonly char[] s_beforeAddress = { ':', '/' };
        private static readonly char[] s_afterAddress = { '@', '#', '.', '-' };

        private static string? OrNull(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        // ── On the screen ───────────────────────────────────────────────────────────────

        private void ShowBreakpoints(List<BreakpointItem> newer)
        {
            Merge(SourceBreakpoints, newer);
            List<BreakpointItem> lines = new List<BreakpointItem>();
            for (int i = 0; i < SourceBreakpoints.Count; i++)
            {
                if (SourceBreakpoints[i].SourcePath != null) lines.Add(SourceBreakpoints[i]);
            }
            bool same = lines.Count == LineBreakpoints.Count;
            for (int i = 0; same && i < lines.Count; i++) same = ReferenceEquals(lines[i], LineBreakpoints[i]);
            if (!same) LineBreakpoints.ReplaceAll(lines);
        }

        // Rows that are still there stay, with what is new in them: a row that is thrown away under the mouse
        // loses the click.
        private static void Merge(BatchObservableCollection<BreakpointItem> shown, List<BreakpointItem> newer)
        {
            bool same = shown.Count == newer.Count;
            List<BreakpointItem> rows = new List<BreakpointItem>(newer.Count);
            for (int i = 0; i < newer.Count; i++)
            {
                BreakpointItem? old = null;
                for (int j = 0; j < shown.Count && old == null; j++)
                {
                    if (shown[j].Id == newer[i].Id) old = shown[j];
                }
                old?.Take(newer[i]);
                rows.Add(old ?? newer[i]);
                same &= old != null && ReferenceEquals(shown[i], old);
            }
            if (!same) shown.ReplaceAll(rows);
        }

        // Changes when the marks in the disassembly have to change.
        private static long MarksOf(List<BreakpointItem>? breakpoints)
        {
            long marks = 17;
            for (int i = 0; breakpoints != null && i < breakpoints.Count; i++)
            {
                marks = unchecked(marks * 31 + breakpoints[i].Id * 2 + (breakpoints[i].Enabled ? 1 : 0));
            }
            return marks;
        }
    }
}
