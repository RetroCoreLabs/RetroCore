//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;

using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;

using RetroCore.Desktop.Debugger.Models;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// What the smaller panels do: the console, the terminal, the trace, the symbols, the modules and the source.
    /// </summary>
    public partial class DapSession
    {
        private const int TraceInstructionsKept = 4096;
        private const int TerminalCharactersKept = 65536;
        private const int MaxSourceBytes = 4 * 1024 * 1024;
        private const string NoSourceText = "No source file is known for this place. The Disassembly tab shows the code.";

        private readonly List<SymbolItem> _allSymbols = new List<SymbolItem>();
        private string _sourcePath = string.Empty;

        /// <summary>Why the trace could not be switched. Empty when it could.</summary>
        [ObservableProperty]
        private string _traceProblem = string.Empty;

        /// <summary>Whether the window reads what the machine writes on its console.</summary>
        [ObservableProperty]
        private bool _terminalCapture;

        /// <summary>What the machine wrote on its console.</summary>
        [ObservableProperty]
        private string _terminalText = string.Empty;

        /// <summary>The state of the Terminal I/O panel, in words.</summary>
        [ObservableProperty]
        private string _terminalStatus = "Start reads the machine's serial console.";

        /// <summary>The filter of the Symbols panel.</summary>
        [ObservableProperty]
        private string _symbolFilter = string.Empty;

        /// <summary>The state of the Symbols panel, in words.</summary>
        [ObservableProperty]
        private string _symbolStatus = "Read lists the names of the loaded symbols and what they stand for.";

        /// <summary>The state of the Modules panel, in words.</summary>
        [ObservableProperty]
        private string _moduleStatus = "Read asks which programs and ROMs are loaded.";

        /// <summary>The symbols that fit the filter.</summary>
        public BatchObservableCollection<SymbolItem> Symbols { get; } = new BatchObservableCollection<SymbolItem>();

        /// <summary>The loaded programs and ROMs.</summary>
        public ObservableCollection<ModuleItem> Modules { get; } = new ObservableCollection<ModuleItem>();

        /// <summary>What Step Back can do here.</summary>
        public string StepBackTip => SupportsStepBack ? "One instruction back (F9)" : "This debugger cannot run backwards";

        // ── Trace ───────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Lets the processor keep its last instructions. Does all that is needed for it, as the command
        /// <c>trace.on</c> does.
        /// </summary>
        public void EnableTrace()
        {
            SetTrace(new SetCpuTracingRequest { Enabled = true, RingCapacity = TraceInstructionsKept });
        }

        /// <summary>Stops keeping the last instructions and forgets them.</summary>
        public void DisableTrace()
        {
            SetTrace(new SetCpuTracingRequest { Enabled = false, RingCapacity = 0 });
        }

        private void SetTrace(SetCpuTracingRequest request)
        {
            if (_engine == null && _remote == null) return;
            Ask(DapCommands.SetCpuTracing, request, answer =>
            {
                TraceProblem = answer.Success ? string.Empty : Reason(answer);
                RefreshNow();
            });
        }

        // ── Console ─────────────────────────────────────────────────────────────────────

        /// <summary>Works out an expression and writes it and its value in the console.</summary>
        /// <param name="expression">A register, a number, memory as <c>[0x400]</c>, or a sum of them.</param>
        public void EvaluateInConsole(string expression)
        {
            string text = expression.Trim();
            if (text.Length == 0) return;
            AppendLine(ConsoleLog, "> " + text, "user");
            EvaluateRequest request = new EvaluateRequest { Expression = text, Context = DapEvaluationContext.Repl };
            Ask(DapCommands.Evaluate, request, answer =>
            {
                if (answer.Success && answer.Body != null) AppendLine(ConsoleLog, DapClient.DeserializeBody<EvaluateResponseBody>(answer).Result, "info");
                else AppendLine(ConsoleLog, Reason(answer), "error");
            });
        }

        // ── Terminal ────────────────────────────────────────────────────────────────────

        /// <summary>Starts or stops reading what the machine writes on its console.</summary>
        /// <param name="on">Whether to read it.</param>
        public void SetTerminalCapture(bool on)
        {
            Ask(DapCommands.ConsoleEnable, new ConsoleEnableRequest { Enable = on }, answer =>
            {
                TerminalCapture = answer.Success && on;
                TerminalStatus = !answer.Success ? Reason(answer) + "." : on ? "Reading the machine's serial console." : "Stopped.";
            });
        }

        /// <summary>Sends text to the machine's console.</summary>
        /// <param name="text">The text; <c>\r</c>, <c>\n</c>, <c>\t</c> and <c>\u001B</c> stand for the keys they name.</param>
        /// <param name="carriageReturn">Whether Return follows it.</param>
        public void SendToTerminal(string text, bool carriageReturn)
        {
            string input = carriageReturn ? text + "\\r" : text;
            if (input.Length == 0) return;
            Ask(DapCommands.ConsoleWrite, new ConsoleWriteRequest { Input = input }, answer =>
            {
                if (!answer.Success) TerminalStatus = Reason(answer) + ".";
                else if (!TerminalCapture) TerminalStatus = "Sent. Start shows what the machine answers.";
            });
        }

        private void AppendTerminal(string output)
        {
            if (output.Length == 0) return;
            StringBuilder text = new StringBuilder(TerminalText);
            for (int i = 0; i < output.Length; i++)
            {
                char c = output[i];
                // A line ends with Return and Line Feed; a Return alone is no new line.
                if (c == '\n' || c == '\t' || (c >= ' ' && c != '\u007F')) text.Append(c);
                else if (c == '\b' && text.Length != 0) text.Length--;
            }
            if (text.Length > TerminalCharactersKept) text.Remove(0, text.Length - TerminalCharactersKept);
            TerminalText = text.ToString();
        }

        // ── Symbols and modules ─────────────────────────────────────────────────────────

        /// <summary>Reads the names the processor's code and data are known by.</summary>
        public void ReadSymbols()
        {
            Ask(DapCommands.SymbolList, new SymbolListRequest(), answer =>
            {
                _allSymbols.Clear();
                if (answer.Success && answer.Body != null)
                {
                    List<DapSymbol> read = DapClient.DeserializeBody<SymbolListResponseBody>(answer).Symbols;
                    for (int i = 0; i < read.Count; i++)
                    {
                        DapSymbol symbol = read[i];
                        string source = symbol.SourcePath == null ? string.Empty : Path.GetFileName(symbol.SourcePath) + (symbol.Line > 0 ? ":" + DapReader.Number(symbol.Line.Value) : string.Empty);
                        _allSymbols.Add(new SymbolItem(symbol.Name, DapReader.PadAddress(symbol.Address), symbol.Type ?? string.Empty, source));
                    }
                }
                ShowSymbols();
                if (!answer.Success) SymbolStatus = Reason(answer);
            });
        }

        /// <summary>The list follows the filter as it is typed.</summary>
        /// <param name="value">The filter.</param>
        partial void OnSymbolFilterChanged(string value)
        {
            if (_allSymbols.Count != 0) ShowSymbols();
        }

        private void ShowSymbols()
        {
            string filter = SymbolFilter.Trim();
            List<SymbolItem> shown = new List<SymbolItem>();
            for (int i = 0; i < _allSymbols.Count; i++)
            {
                SymbolItem symbol = _allSymbols[i];
                if (filter.Length == 0 || symbol.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || symbol.Address.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || symbol.Type.StartsWith(filter, StringComparison.OrdinalIgnoreCase))
                {
                    shown.Add(symbol);
                }
            }
            Symbols.ReplaceAll(shown);
            SymbolStatus = _allSymbols.Count == 0
                ? "No names are known for this machine. The commands symbol.add and symbol.load give it some."
                : DapReader.Number(shown.Count) + " of " + DapReader.Number(_allSymbols.Count) + " names";
        }

        /// <summary>Asks which programs and ROMs are loaded.</summary>
        public void ReadModules()
        {
            Ask(DapCommands.Modules, new ModulesRequest(), answer =>
            {
                Modules.Clear();
                if (!answer.Success)
                {
                    ModuleStatus = Reason(answer);
                    return;
                }
                List<RetroCore.Debugger.Dap.Protocol.Types.Module>? read = answer.Body == null ? null : DapClient.DeserializeBody<ModulesResponseBody>(answer).Modules;
                for (int i = 0; read != null && i < read.Count; i++)
                {
                    RetroCore.Debugger.Dap.Protocol.Types.Module module = read[i];
                    string details = module.Path ?? string.Empty;
                    if (!string.IsNullOrEmpty(module.SymbolStatus)) details += (details.Length == 0 ? string.Empty : ", ") + module.SymbolStatus;
                    Modules.Add(new ModuleItem(module.Name, module.AddressRange ?? string.Empty, details));
                }
                ModuleStatus = Modules.Count == 0 ? "The debugger names no loaded programs or ROMs for this machine." : DapReader.Number(Modules.Count) + " loaded";
            });
        }

        // ── Processors, source, state ───────────────────────────────────────────────────

        private void ShowThreads(List<ThreadItem>? newer)
        {
            if (newer == null) return;
            bool same = newer.Count == Threads.Count;
            for (int i = 0; same && i < newer.Count; i++)
            {
                same = newer[i].Id == Threads[i].Id && newer[i].Name == Threads[i].Name && newer[i].IsCurrent == Threads[i].IsCurrent;
            }
            if (same) return;
            Threads.Clear();
            for (int i = 0; i < newer.Count; i++) Threads.Add(newer[i]);
        }

        // Shows the source file of the current instruction, when the symbols name one that can be read.
        private void ShowSource(DebugPicture picture)
        {
            string path = picture.SourcePath ?? string.Empty;
            if (path != _sourcePath || SourceLines.Count == 0)
            {
                _sourcePath = path;
                LoadSource(path);
            }
            if (path.Length == 0) return;
            for (int i = 0; i < SourceLines.Count; i++)
            {
                SourceLineItem line = SourceLines[i];
                line.IsCurrent = !picture.Running && line.LineNumber == picture.SourceLine;
                bool breakpoint = false;
                for (int j = 0; j < LineBreakpoints.Count && !breakpoint; j++)
                {
                    breakpoint = LineBreakpoints[j].Line == line.LineNumber && LineBreakpoints[j].SourcePath == path;
                }
                line.HasBreakpoint = breakpoint;
            }
        }

        private void LoadSource(string path)
        {
            SourceLines.Clear();
            SourceTitle = path.Length == 0 ? "Source" : Path.GetFileName(path);
            if (path.Length == 0)
            {
                SourceLines.Add(new SourceLineItem { LineNumber = 0, Text = NoSourceText });
                return;
            }
            try
            {
                FileInfo file = new FileInfo(path);
                if (!file.Exists || file.Length > MaxSourceBytes)
                {
                    SourceLines.Add(new SourceLineItem { LineNumber = 0, Text = (file.Exists ? "Too long to show: " : "Not on this computer: ") + path });
                    return;
                }
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++) SourceLines.Add(new SourceLineItem { LineNumber = i + 1, Text = lines[i] });
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                SourceLines.Add(new SourceLineItem { LineNumber = 0, Text = path + ": " + problem.Message });
            }
        }

        /// <summary>Sets a breakpoint on a line of the source file that is shown, or removes the one there.</summary>
        /// <param name="line">The line.</param>
        public void ToggleSourceBreakpoint(int line)
        {
            if (_sourcePath.Length == 0 || line < 1) return;
            for (int i = 0; i < LineBreakpoints.Count; i++)
            {
                if (LineBreakpoints[i].Line != line || LineBreakpoints[i].SourcePath != _sourcePath) continue;
                RemoveBreakpoint(LineBreakpoints[i]);
                return;
            }
            SetBreakpoint(new BreakpointWish { Kind = BreakpointKind.Line, Place = _sourcePath + ":" + DapReader.Number(line) }, NoteBreakpointProblem);
        }

        private string BuildStatusReport(DebugPicture picture)
        {
            if (!picture.HasMachine)
            {
                return "No machine.";
            }

            StringBuilder text = new StringBuilder();
            Line(text, "Connection", _remote == null ? "the machine in this program" : _remote.Place);
            Line(text, "Machine", picture.Process);
            Line(text, "State", picture.Running ? "running" : "stopped: " + StopReason);
            Line(text, "Program counter", DapReader.AddressText(picture.Pc));
            if (_remote == null) Line(text, "Instructions", DapReader.Number(picture.Instructions));
            Line(text, "Breakpoints", DapReader.Number(SourceBreakpoints.Count));
            Line(text, "Watchpoints", DapReader.Number(Watchpoints.Count));
            Line(text, "Trace", picture.Tracing ? "on" : "off");
            Line(text, "Processors", DapReader.Number(Threads.Count));
            Line(text, "Can stop on memory", SupportsDataBreakpoints ? "yes" : "no");
            Line(text, "Can step back", SupportsStepBack ? "yes" : "no");
            return text.ToString().TrimEnd();
        }

        private static void Line(StringBuilder text, string name, string value)
        {
            text.Append((name + ":").PadRight(20)).Append(value).Append('\n');
        }

        // Why a request was refused.
        private static string Reason(DapResponse answer)
        {
            return string.IsNullOrEmpty(answer.Message) ? "The debugger refused " + answer.Command : answer.Message.TrimEnd('.');
        }

        private void ShowRefusal(DapResponse answer)
        {
            StepMessage = answer.Success ? string.Empty : Reason(answer);
            RefreshNow();
        }
    }
}
