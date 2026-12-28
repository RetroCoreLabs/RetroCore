//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Common;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Transport;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Unified debugger command module — routes every CPU / memory /
    /// breakpoint / watchpoint / register / disassembly / trace command
    /// through the <see cref="IDapRequestSink"/> facade. No direct
    /// <c>CpuBase</c> / <c>MachineBase</c> / <c>Bus</c> access: every
    /// operation is a typed DAP request, which means the CLI, any future
    /// Avalonia debugger window, VS Code over TCP, and automated scripts
    /// all drive the running emulator through the same protocol.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Race conditions.</b> Every command is marked
    /// <c>RequiresMachineThread = true</c>. The CLI dispatcher
    /// (<c>GuardedHandler</c>) marshals the invocation onto the host's
    /// designated machine thread via
    /// <see cref="ICommandContext.InvokeOnMachineThread"/> before calling
    /// the handler, so CPU state is known-quiescent by the time
    /// <see cref="IDapRequestSink.SendRequest"/> runs. TCP clients hitting
    /// the same DAP session concurrently still need a server-level lock —
    /// tracked in <c>DOCS/DAP_Extensions_Needed.md</c>.
    /// </para>
    /// <para>
    /// <b>Host-local commands.</b> <c>radix</c> (+ <c>hex</c> / <c>dec</c>
    /// / <c>oct</c> aliases) and <c>log.*</c> don't go through DAP — they
    /// configure the CLI's own number-display and the global
    /// <c>Logger</c> destination, neither of which is a CPU concern.
    /// </para>
    /// <para>
    /// <b>Parsing and formatting.</b> Every numeric input runs through
    /// <see cref="Numeric.TryParseUInt32"/> (supports <c>0x</c>, <c>$</c>,
    /// leading-<c>0</c>, <c>o</c>, <c>d</c> prefixes); every numeric
    /// output runs through <see cref="Numeric.Num2Str(uint, byte, bool)"/>
    /// which honours the current <see cref="Numeric.currentNumericPresentation"/>
    /// set by the <c>radix</c> command. Concrete machines can set a
    /// machine-appropriate default (PDP-11 → octal, Commodore → CmbHex,
    /// modern 8-bit → Hex).
    /// </para>
    /// </remarks>
    [CommandModule(Name = "debug", Description = "Unified debugger — step/continue, disassembly, memory, breakpoints, watchpoints, registers, tracing. DAP-routed.")]
    public sealed class DebugCommandModule
    {
        private const int MainThreadId = 1;

        private readonly IDapRequestSink _dap;

        /// <summary>Construct the module with the DAP facade the host registered in the service container.</summary>
        /// <param name="dap">Synchronous DAP request sink — typically a <c>DapDebugSession</c> registered as <see cref="IDapRequestSink"/>.</param>
        public DebugCommandModule(IDapRequestSink dap)
        {
            _dap = dap ?? throw new ArgumentNullException(nameof(dap));
        }

        // ── CPU execution control ────────────────────────────────────────

        /// <summary>Resume execution (DAP <c>continue</c>).</summary>
        [Command("cpu.continue", Description = "Resume CPU execution (DAP continue).", Aliases = new[] { "c", "g", "run", "cont" }, RequiresMachineThread = true)]
        public void CpuContinue(
            [Arg(Name = "addr", Description = "Address to start at, the way the older debugger took it: 'run 1000'. Omit to go on from where the CPU stands.", Required = false)] string addr,
            ICommandContext ctx)
        {
            // "Run <address>" of the older debugger: the program counter is moved there first
            // (DAP goto, whose target id is the address), then the CPU goes on. If it cannot be
            // moved, the CPU is left standing.
            if (!string.IsNullOrWhiteSpace(addr))
            {
                if (!TryParseAddr(addr, out uint start) || start > int.MaxValue) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
                if (!SendOk(ctx, DapCommands.Goto, new GotoRequest { ThreadId = MainThreadId, TargetId = (int)start }, "goto")) return;
            }
            if (!SendOk(ctx, DapCommands.Continue, new ContinueRequest { ThreadId = MainThreadId }, "continue")) return;
            ctx.Output.WriteLine("Continuing.");
        }

        /// <summary>Pause execution (DAP <c>pause</c>).</summary>
        [Command("cpu.pause", Description = "Pause CPU execution (DAP pause).", Aliases = new[] { "p" }, RequiresMachineThread = true)]
        public void CpuPause(ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.Pause, new PauseRequest { ThreadId = MainThreadId }, "pause")) return;
            ctx.Output.WriteLine("Paused.");
        }

        /// <summary>Step one instruction, stepping into calls (DAP <c>stepIn</c>).</summary>
        [Command("cpu.step", Description = "Step one instruction, descending into calls (DAP stepIn).", Aliases = new[] { "s", "stepi", "si" }, RequiresMachineThread = true)]
        public void CpuStep(ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.StepIn, new StepInRequest { ThreadId = MainThreadId }, "stepIn")) return;
            ctx.Output.WriteLine("Stepped (in).");
        }

        /// <summary>Step one instruction, stepping over calls (DAP <c>next</c>).</summary>
        [Command("cpu.next", Description = "Step over — execute the current instruction without descending into calls (DAP next).", Aliases = new[] { "n" }, RequiresMachineThread = true)]
        public void CpuNext(ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.Next, new NextRequest { ThreadId = MainThreadId }, "next")) return;
            ctx.Output.WriteLine("Stepped (over).");
        }

        /// <summary>Run until the current frame returns (DAP <c>stepOut</c>).</summary>
        [Command("cpu.stepout", Description = "Run until the current stack frame returns (DAP stepOut).", Aliases = new[] { "so" }, RequiresMachineThread = true)]
        public void CpuStepOut(ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.StepOut, new StepOutRequest { ThreadId = MainThreadId }, "stepOut")) return;
            ctx.Output.WriteLine("Stepped (out).");
        }

        /// <summary>Reset the attached machine (DAP <c>restart</c>).</summary>
        [Command("cpu.reset", Description = "Reset the attached machine (DAP restart — clears breakpoints and call stack).", RequiresMachineThread = true)]
        public void CpuReset(ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.Restart, new RestartRequest(), "restart")) return;
            ctx.Output.WriteLine("Reset.");
        }

        /// <summary>Show the call stack (DAP <c>stackTrace</c>).</summary>
        [Command("cpu.stack", Description = "Show the current call stack (DAP stackTrace).", Aliases = new[] { "bt", "where" }, RequiresMachineThread = true)]
        public void CpuStack(ICommandContext ctx)
        {
            if (!SendOk<StackTraceResponseBody>(ctx, DapCommands.StackTrace, new StackTraceRequest { ThreadId = MainThreadId }, "stackTrace", out StackTraceResponseBody? body)) return;
            if (body == null || body.StackFrames == null || body.StackFrames.Count == 0)
            {
                ctx.Output.WriteLine("(empty call stack)");
                return;
            }
            TableModel table = new TableModel("#", "Address", "Name");
            for (int i = 0; i < body.StackFrames.Count; i++)
            {
                StackFrame f = body.StackFrames[i];
                table.AddRow(
                    i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    f.InstructionPointerReference ?? "",
                    f.Name ?? "");
            }
            ctx.Output.WriteTable(table);
        }

        // ── Registers ────────────────────────────────────────────────────

        /// <summary>List every CPU register with its current value (DAP <c>scopes</c> + <c>variables</c>).</summary>
        [Command("cpu.regs", Description = "List every CPU register with its current value.", Aliases = new[] { "regs", "r" }, RequiresMachineThread = true)]
        public void CpuRegs(ICommandContext ctx)
        {
            int varRef = GetRegisterScopeRef(ctx);
            if (varRef == 0) return;
            if (!SendOk<VariablesResponseBody>(ctx, DapCommands.Variables, new VariablesRequest { VariablesReference = varRef }, "variables", out VariablesResponseBody? body)) return;
            if (body == null || body.Variables == null || body.Variables.Count == 0)
            {
                ctx.Output.WriteLine("(no registers reported)");
                return;
            }
            TableModel table = new TableModel("Name", "Value", "Type");
            for (int i = 0; i < body.Variables.Count; i++)
            {
                Variable v = body.Variables[i];
                table.AddRow(v.Name ?? "", v.Value ?? "", v.Type ?? "");
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Show a single register (DAP <c>evaluate</c> with the register name as expression).</summary>
        [Command("cpu.reg", Description = "Show a single register's value (by name).", RequiresMachineThread = true)]
        public void CpuReg(
            [Arg(Name = "name", Description = "Register name (e.g. PC, A, X, SP).")] string name,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(name)) { ctx.Output.WriteError("cpu.reg requires a register name."); return; }
            if (!SendOk<EvaluateResponseBody>(ctx, DapCommands.Evaluate, MakeEvaluate(name.Trim()), "evaluate", out EvaluateResponseBody? body)) return;
            if (body == null) { ctx.Output.WriteLine("(no result)"); return; }
            ctx.Output.WriteLine(name + " = " + (body.Result ?? "") + (string.IsNullOrEmpty(body.Type) ? "" : "   (" + body.Type + ")"));
        }

        /// <summary>Write a value to a single register (DAP <c>setVariable</c>).</summary>
        [Command("cpu.reg.set", Description = "Write a value to a register. Value accepts 0x / $ / leading-0 / o / d prefixes via Numeric.", Aliases = new[] { "set" }, RequiresMachineThread = true)]
        public void CpuRegSet(
            [Arg(Name = "name", Description = "Register name (e.g. PC, A, SP).")] string name,
            [Arg(Name = "value", Description = "New value — hex/dec/oct per Numeric parser.")] string value,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value))
            {
                ctx.Output.WriteError("cpu.reg.set requires <name> <value>.");
                return;
            }
            int varRef = GetRegisterScopeRef(ctx);
            if (varRef == 0) return;
            SetVariableRequest req = new SetVariableRequest
            {
                VariablesReference = varRef,
                Name = name.Trim(),
                Value = value.Trim(),
            };
            if (!SendOk<SetVariableResponseBody>(ctx, DapCommands.SetVariable, req, "setVariable", out SetVariableResponseBody? body)) return;
            ctx.Output.WriteLine(name + " = " + (body?.Value ?? value));
        }

        /// <summary>Show PC — convenience wrapper on <c>cpu.reg PC</c>.</summary>
        [Command("cpu.pc", Description = "Show the current Program Counter.", Aliases = new[] { "pc" }, RequiresMachineThread = true)]
        public void CpuPc(ICommandContext ctx)
        {
            if (!SendOk<EvaluateResponseBody>(ctx, DapCommands.Evaluate, MakeEvaluate("PC"), "evaluate", out EvaluateResponseBody? body)) return;
            ctx.Output.WriteLine("PC = " + (body?.Result ?? "(unknown)"));
        }

        // ── Memory ───────────────────────────────────────────────────────

        /// <summary>Read raw memory (DAP <c>readMemory</c>) — returns base64 and decoded length.</summary>
        [Command("mem.read", Description = "Read raw bytes from memory (DAP readMemory). Output is the raw base64 wire payload plus length.", RequiresMachineThread = true)]
        public void MemRead(
            [Arg(Name = "addr", Description = "Start address — any Numeric-parseable form; 'phys:' in front reads past the address translation.")] string addr,
            [Opt(Name = "count", Description = "Byte count (default 64).")] string count,
            ICommandContext ctx)
        {
            if (!TryParseReadAddr(addr, out uint start, out bool physical)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            int n = ClampCount(TryParseIntOr(count, 64), min: 1, max: 65536);
            if (!SendOk<ReadMemoryResponseBody>(ctx, DapCommands.ReadMemory, MakeReadMemory(start, n, physical), "readMemory", out ReadMemoryResponseBody? body)) return;
            if (body == null) { ctx.Output.WriteLine("(no data)"); return; }
            byte[] data = DecodeBase64(body.Data);
            ctx.Output.WriteLine("address=" + (body.Address ?? "") + "  bytes=" + data.Length + "  base64=" + (body.Data ?? ""));
        }

        /// <summary>Write raw memory (DAP <c>writeMemory</c>). Input is a hex byte stream — spaces and 0x prefixes ignored.</summary>
        [Command("mem.write", Description = "Write raw bytes to memory (DAP writeMemory). <bytes> is hex — '0AFF01' or '0A,FF,01' (quote it if spaces).", RequiresMachineThread = true)]
        public void MemWrite(
            [Arg(Name = "addr", Description = "Start address — any Numeric-parseable form.")] string addr,
            [Arg(Name = "bytes", Description = "Hex byte stream — '0AFF01' or '0A,FF,01' (quote if using spaces).")] string bytes,
            ICommandContext ctx)
        {
            if (!TryParseAddr(addr, out uint start)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            if (string.IsNullOrWhiteSpace(bytes)) { ctx.Output.WriteError("mem.write requires a hex byte stream."); return; }
            if (!TryParseHexBytes(bytes, out byte[] payload)) { ctx.Output.WriteError("Cannot parse hex stream: " + bytes); return; }
            WriteMemoryRequest req = new WriteMemoryRequest
            {
                MemoryReference = FormatAddr(start),
                Data = Convert.ToBase64String(payload),
            };
            if (!SendOk<WriteMemoryResponseBody>(ctx, DapCommands.WriteMemory, req, "writeMemory", out WriteMemoryResponseBody? body)) return;
            ctx.Output.WriteLine("Wrote " + (body?.BytesWritten ?? payload.Length) + " byte(s) at " + Numeric.Num2Str(start, 4, false));
        }

        /// <summary>Dump memory as hex + ASCII (DAP <c>readMemory</c> + client-side formatter).</summary>
        [Command("mem.dump", Description = "Dump bytes of memory — hex + ASCII side-by-side.", Aliases = new[] { "m", "dm" }, RequiresMachineThread = true)]
        public void MemDump(
            [Arg(Name = "addr", Description = "Start address — any Numeric-parseable form; 'phys:' in front reads past the address translation.")] string addr,
            [Opt(Name = "count", Description = "Byte count (default 64).")] string count,
            ICommandContext ctx)
        {
            if (!TryParseReadAddr(addr, out uint start, out bool physical)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            int n = ClampCount(TryParseIntOr(count, 64), min: 1, max: 4096);
            if (!SendOk<ReadMemoryResponseBody>(ctx, DapCommands.ReadMemory, MakeReadMemory(start, n, physical), "readMemory", out ReadMemoryResponseBody? body)) return;
            byte[] data = DecodeBase64(body?.Data);
            RenderHexDump(ctx, start, data);
        }

        // ── Disassembly ──────────────────────────────────────────────────

        /// <summary>Disassemble instructions (DAP <c>disassemble</c>).</summary>
        [Command("cpu.disasm", Description = "Disassemble instructions at --addr (default: PC) for --count instructions.", Aliases = new[] { "d", "u", "disasm" }, RequiresMachineThread = true)]
        public void CpuDisasm(
            [Opt(Name = "addr", Description = "Start address — Numeric-parseable. Default: PC (via DAP Evaluate).")] string addr,
            [Opt(Name = "count", Description = "Instruction count (default 10).")] string count,
            ICommandContext ctx)
        {
            uint start;
            if (string.IsNullOrWhiteSpace(addr))
            {
                if (!TryGetPc(ctx, out start)) return;
            }
            else if (!TryParseAddr(addr, out start))
            {
                ctx.Output.WriteError("Cannot parse address: " + addr);
                return;
            }
            int n = ClampCount(TryParseIntOr(count, 10), min: 1, max: 256);

            DisassembleRequest req = new DisassembleRequest
            {
                MemoryReference = FormatAddr(start),
                InstructionCount = n,
                ResolveSymbols = false,
            };
            if (!SendOk<DisassembleResponseBody>(ctx, DapCommands.Disassemble, req, "disassemble", out DisassembleResponseBody? db)) return;
            if (db == null || db.Instructions == null || db.Instructions.Count == 0)
            {
                ctx.Output.WriteLine("(nothing disassembled)");
                return;
            }
            TableModel table = new TableModel("Addr", "Bytes", "Instruction");
            for (int i = 0; i < db.Instructions.Count; i++)
            {
                DisassembledInstruction ins = db.Instructions[i];
                table.AddRow(ins.Address ?? "", ins.InstructionBytes ?? "", ins.Instruction ?? "");
            }
            ctx.Output.WriteTable(table);
        }

        // ── Breakpoints ──────────────────────────────────────────────────

        /// <summary>Set an instruction breakpoint (DAP <c>setInstructionBreakpoints</c>, merge with current list).</summary>
        [Command("break.set", Description = "Set an instruction breakpoint. Re-sends the full list to DAP (replace-semantics).", Aliases = new[] { "b", "bp" }, RequiresMachineThread = true)]
        public void BreakSet(
            [Arg(Name = "addr", Description = "Break address — any Numeric-parseable form.")] string addr,
            [Arg(Name = "word", Description = "CLEAR takes the break point at that address away, the way the older debugger's 'BP <address> CLEAR' did.", Required = false)] string word,
            ICommandContext ctx)
        {
            if (!TryParseAddr(addr, out uint a)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            // "BP <address> CLEAR" of the older debugger: take the break point away.
            if (string.Equals(word, "CLEAR", StringComparison.OrdinalIgnoreCase))
            {
                BreakClear(addr, ctx);
                return;
            }
            List<InstructionBreakpoint> current = ListInstructionBreakpointsOrEmpty();
            for (int i = 0; i < current.Count; i++)
            {
                if (TryParseAddr(current[i].InstructionReference ?? "", out uint existing) && existing == a)
                {
                    ctx.Output.WriteLine("Breakpoint already set at " + Numeric.Num2Str(a, 4, false));
                    return;
                }
            }
            current.Add(MakeInstructionBreakpoint(a));
            if (!SendOk(ctx, DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest { Breakpoints = current }, "setInstructionBreakpoints")) return;
            ctx.Output.WriteLine("Breakpoint set at " + Numeric.Num2Str(a, 4, false));
            // The older debugger took a second word that is not CLEAR as a description. The
            // debugger server keeps none, and a word must not vanish without a word.
            if (!string.IsNullOrWhiteSpace(word))
            {
                ctx.Output.WriteLine("The description '" + word + "' is not kept: the debugger server has no place for it.");
            }
        }

        /// <summary>Clear one or all instruction breakpoints (DAP <c>setInstructionBreakpoints</c> with filtered list).</summary>
        [Command("break.clear", Description = "Clear one (--addr X) or all instruction breakpoints.", Aliases = new[] { "bc" }, RequiresMachineThread = true)]
        public void BreakClear(
            [Opt(Name = "addr", Description = "Address to remove. Omit to clear all.")] string addr,
            ICommandContext ctx)
        {
            List<InstructionBreakpoint> current = ListInstructionBreakpointsOrEmpty();
            if (string.IsNullOrWhiteSpace(addr))
            {
                if (!SendOk(ctx, DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest { Breakpoints = new List<InstructionBreakpoint>() }, "setInstructionBreakpoints")) return;
                ctx.Output.WriteLine("Cleared " + current.Count + " breakpoint(s).");
                return;
            }
            if (!TryParseAddr(addr, out uint a)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            List<InstructionBreakpoint> filtered = new List<InstructionBreakpoint>(current.Count);
            bool found = false;
            for (int i = 0; i < current.Count; i++)
            {
                if (TryParseAddr(current[i].InstructionReference ?? "", out uint existing) && existing == a) { found = true; continue; }
                filtered.Add(current[i]);
            }
            if (!found)
            {
                ctx.Output.WriteLine("No breakpoint at " + Numeric.Num2Str(a, 4, false));
                return;
            }
            if (!SendOk(ctx, DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest { Breakpoints = filtered }, "setInstructionBreakpoints")) return;
            ctx.Output.WriteLine("Cleared breakpoint at " + Numeric.Num2Str(a, 4, false));
        }

        /// <summary>List current instruction breakpoints (DAP <c>listInstructionBreakpoints</c>, RetroCore extension).</summary>
        [Command("break.list", Description = "List currently-installed instruction breakpoints (authoritative DAP query).", Aliases = new[] { "bl" }, RequiresMachineThread = true)]
        public void BreakList(ICommandContext ctx)
        {
            if (!SendOk<ListInstructionBreakpointsResponseBody>(ctx, DapCommands.ListInstructionBreakpoints, new ListInstructionBreakpointsRequest(), "listInstructionBreakpoints", out ListInstructionBreakpointsResponseBody? body)) return;
            RenderBreakpointTable(ctx, body?.Breakpoints);
        }

        // ── Watchpoints (data breakpoints) ───────────────────────────────

        /// <summary>Set a data breakpoint / watchpoint (DAP <c>setDataBreakpoints</c>, merge with current list).</summary>
        [Command("watch.set", Description = "Set a data breakpoint (watchpoint). --mode read|write|readwrite (default: readwrite).", Aliases = new[] { "w", "wp" }, RequiresMachineThread = true)]
        public void WatchSet(
            [Arg(Name = "addr", Description = "Watch address — any Numeric-parseable form.")] string addr,
            [Opt(Name = "mode", Description = "read | write | readwrite (default: readwrite).")] string mode,
            ICommandContext ctx)
        {
            if (!TryParseAddr(addr, out uint a)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            if (!TryParseAccessMode(mode, out DapDataAccessType at, out string modeText))
            {
                ctx.Output.WriteError("Unknown mode: " + mode + "  (use read | write | readwrite)");
                return;
            }

            List<DataBreakpoint> existing = ListDataBreakpointsOrEmpty();
            existing.Add(new DataBreakpoint
            {
                DataId = FormatAddr(a),
                AccessType = at,
            });
            if (!SendOk(ctx, DapCommands.SetDataBreakpoints, new SetDataBreakpointsRequest { Breakpoints = existing }, "setDataBreakpoints")) return;
            ctx.Output.WriteLine("Watch set at " + Numeric.Num2Str(a, 4, false) + " (" + modeText + ")");
        }

        /// <summary>Clear all watchpoints (DAP <c>setDataBreakpoints</c> with empty list).</summary>
        [Command("watch.clear", Description = "Clear every data breakpoint (watchpoint).", Aliases = new[] { "wc" }, RequiresMachineThread = true)]
        public void WatchClear(ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.SetDataBreakpoints, new SetDataBreakpointsRequest { Breakpoints = new List<DataBreakpoint>() }, "setDataBreakpoints")) return;
            ctx.Output.WriteLine("Cleared all watchpoints.");
        }

        /// <summary>List current watchpoints (DAP <c>listDataBreakpoints</c>, RetroCore extension).</summary>
        [Command("watch.list", Description = "List currently-installed data breakpoints (watchpoints).", Aliases = new[] { "wl" }, RequiresMachineThread = true)]
        public void WatchList(ICommandContext ctx)
        {
            if (!SendOk<ListDataBreakpointsResponseBody>(ctx, DapCommands.ListDataBreakpoints, new ListDataBreakpointsRequest(), "listDataBreakpoints", out ListDataBreakpointsResponseBody? body)) return;
            List<Breakpoint>? bps = body?.Breakpoints;
            if (bps == null || bps.Count == 0)
            {
                ctx.Output.WriteLine("(no watchpoints)");
                return;
            }
            TableModel table = new TableModel("Id", "Address", "Mode");
            for (int i = 0; i < bps.Count; i++)
            {
                Breakpoint bp = bps[i];
                table.AddRow(
                    bp.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
                    bp.InstructionReference ?? "",
                    bp.Message ?? "");
            }
            ctx.Output.WriteTable(table);
        }

        // ── Evaluate / inspection ────────────────────────────────────────

        /// <summary>Evaluate an expression (DAP <c>evaluate</c>).</summary>
        [Command("eval", Description = "Evaluate an expression via DAP (register names, numeric literals).", Aliases = new[] { "?", "print" }, RequiresMachineThread = true)]
        public void Eval(
            [Arg(Name = "expr", Description = "Expression to evaluate.")] string expr,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(expr)) { ctx.Output.WriteError("eval requires an expression."); return; }
            if (!SendOk<EvaluateResponseBody>(ctx, DapCommands.Evaluate, MakeEvaluate(expr.Trim()), "evaluate", out EvaluateResponseBody? body)) return;
            ctx.Output.WriteLine(expr + " = " + (body?.Result ?? "(no result)"));
        }

        /// <summary>List loaded modules / devices (DAP <c>modules</c>).</summary>
        [Command("modules", Description = "List loaded hardware modules / devices attached to the running emulator (DAP modules).", RequiresMachineThread = true)]
        public void Modules(ICommandContext ctx)
        {
            if (!SendOk<ModulesResponseBody>(ctx, DapCommands.Modules, new ModulesRequest(), "modules", out ModulesResponseBody? body)) return;
            List<Module>? modules = body?.Modules;
            if (modules == null || modules.Count == 0)
            {
                ctx.Output.WriteLine("(no modules reported — adapter may not implement modules yet)");
                return;
            }
            TableModel table = new TableModel("Id", "Name", "Path", "Version");
            for (int i = 0; i < modules.Count; i++)
            {
                Module m = modules[i];
                table.AddRow(m.Id ?? "", m.Name ?? "", m.Path ?? "", m.Version ?? "");
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>List loaded sources (DAP <c>loadedSources</c>).</summary>
        [Command("sources", Description = "List loaded source files (DAP loadedSources).", RequiresMachineThread = true)]
        public void Sources(ICommandContext ctx)
        {
            if (!SendOk<LoadedSourcesResponseBody>(ctx, DapCommands.LoadedSources, new LoadedSourcesRequest(), "loadedSources", out LoadedSourcesResponseBody? body)) return;
            List<Source>? sources = body?.Sources;
            if (sources == null || sources.Count == 0)
            {
                ctx.Output.WriteLine("(no sources reported)");
                return;
            }
            TableModel table = new TableModel("Name", "Path");
            for (int i = 0; i < sources.Count; i++)
            {
                Source s = sources[i];
                table.AddRow(s.Name ?? "", s.Path ?? "");
            }
            ctx.Output.WriteTable(table);
        }

        // ── CPU tracing (DAP extensions) ─────────────────────────────────

        /// <summary>Turn CPU execution tracing on; optionally resize the ring buffer and set a single-PC filter (DAP <c>setCpuTracing</c>, RetroCore extension).</summary>
        [Command("trace.on", Description = "Enable CPU execution tracing. --ring N to (re-)allocate the ring buffer (default 1024). --pc ADDR to trace only that PC; omit --pc to clear the filter.", RequiresMachineThread = true)]
        public void TraceOn(
            [Arg(Name = "size", Description = "Ring-buffer capacity as a plain word, the way older set-up files write it: 'trace on d100' (Numeric-parseable). --ring wins when both are given.", Required = false)] string size,
            [Opt(Name = "ring", Description = "Ring-buffer capacity to allocate. 0 disables the ring.")] string ring,
            [Opt(Name = "pc", Description = "Trace only the instruction fetched at this PC (Numeric-parseable). Omit to clear the filter.")] string pc,
            ICommandContext ctx)
        {
            int cap = TryParseIntOr(ring, 1024);
            // "trace on d100" of the older set-up files: the size as a plain word. It is read the
            // way an address is (d = ten-based, 0x = sixteen-based, else the machine's own number
            // base), as the older debugger read it.
            if (string.IsNullOrWhiteSpace(ring) && !string.IsNullOrWhiteSpace(size))
            {
                if (!TryParseAddr(size, out uint sizeValue) || sizeValue > int.MaxValue)
                {
                    ctx.Output.WriteError("Cannot parse the trace ring size: " + size);
                    return;
                }
                cap = (int)sizeValue;
            }
            SetCpuTracingRequest req = new SetCpuTracingRequest { Enabled = true, RingCapacity = cap };
            if (!string.IsNullOrWhiteSpace(pc))
            {
                if (!TryParseAddr(pc, out uint pcValue)) { ctx.Output.WriteError("Cannot parse --pc address: " + pc); return; }
                req.PcFilter = pcValue;
            }
            if (!SendOk<SetCpuTracingResponseBody>(ctx, DapCommands.SetCpuTracing, req, "setCpuTracing", out SetCpuTracingResponseBody? body)) return;
            ctx.Output.WriteLine("Tracing: " + (body?.Enabled == true ? "on" : "off")
                + ", ring=" + (body?.RingEnabled == true ? body.RingCapacity + " entries" : "disabled")
                + ", filter=" + (body?.PcFilter.HasValue == true ? Numeric.Num2Str(body.PcFilter.Value, 4, false) : "off"));
        }

        /// <summary>Set or clear the single-PC trace filter without touching the enabled state or ring (DAP <c>setCpuTracing</c>, RetroCore extension).</summary>
        [Command("trace.filter", Description = "Set the single-PC trace filter to ADDR (trace only that PC). Omit ADDR to clear it. Leaves tracing-enabled and the ring untouched.", RequiresMachineThread = true)]
        public void TraceFilter(
            [Arg(Name = "addr", Description = "PC to trace exclusively (Numeric-parseable). Omit to clear the filter.", Required = false)] string addr,
            ICommandContext ctx)
        {
            SetCpuTracingRequest req = new SetCpuTracingRequest();
            if (!string.IsNullOrWhiteSpace(addr))
            {
                if (!TryParseAddr(addr, out uint a)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
                req.PcFilter = a;
            }
            // Leaving PcFilter null tells the server to clear the filter (omit = clear).
            if (!SendOk<SetCpuTracingResponseBody>(ctx, DapCommands.SetCpuTracing, req, "setCpuTracing", out SetCpuTracingResponseBody? body)) return;
            if (body?.PcFilter.HasValue == true)
                ctx.Output.WriteLine("Trace filter set: PC=" + Numeric.Num2Str(body.PcFilter.Value, 4, false));
            else
                ctx.Output.WriteLine("Trace filter cleared (tracing all instructions).");
        }

        /// <summary>
        /// Open or close the file the CPU writes every trace line to, or tell whether one is open
        /// (DAP <c>setCpuTraceFile</c>, RetroCore extension). The older debugger's
        /// <c>trace file &lt;name&gt; [append]</c>, <c>trace file off</c> and <c>trace file</c>.
        /// </summary>
        [Command("trace.file", Description = "Write every CPU trace line to a file: 'trace.file <name> [append]'. 'trace.file off' closes it; no word tells whether one is open. Lines are written while tracing is on (trace.on).", RequiresMachineThread = true)]
        public void TraceFile(
            [Arg(Name = "name", Description = "File to write to, or 'off' to close the open one. Omit to ask how things stand.", Required = false)] string name,
            [Arg(Name = "mode", Description = "'append' adds to the end of the file; without it the file is emptied first.", Required = false)] string mode,
            ICommandContext ctx)
        {
            SetCpuTraceFileRequest req = new SetCpuTraceFileRequest();
            bool closing = false;
            bool append = false;
            if (!string.IsNullOrWhiteSpace(name))
            {
                if (name.Equals("OFF", StringComparison.OrdinalIgnoreCase))
                {
                    closing = true;
                    req.Close = true;
                }
                else
                {
                    // trace file <filename> [append] - default is overwrite
                    if (!string.IsNullOrWhiteSpace(mode))
                    {
                        if (!mode.Equals("APPEND", StringComparison.OrdinalIgnoreCase))
                        {
                            ctx.Output.WriteError("trace.file: the word after the file name can only be 'append', not '" + mode + "'");
                            return;
                        }
                        append = true;
                        req.Append = true;
                    }
                    req.Path = name;
                }
            }

            if (!SendOk<SetCpuTraceFileResponseBody>(ctx, DapCommands.SetCpuTraceFile, req, "setCpuTraceFile", out SetCpuTraceFileResponseBody? body)) return;

            if (closing)
            {
                ctx.Output.WriteLine("Disabled trace file output");
            }
            else if (req.Path != null)
            {
                ctx.Output.WriteLine("Enabled trace file output to: " + req.Path + (append ? " (append)" : ""));
            }
            else if (body?.Enabled == true)
            {
                ctx.Output.WriteLine("Trace file: enabled (" + (body.Path ?? "") + ")");
            }
            else
            {
                ctx.Output.WriteLine("Trace file: disabled");
            }
        }

        /// <summary>Turn CPU execution tracing off (DAP <c>setCpuTracing</c> with enabled=false).</summary>
        [Command("trace.off", Description = "Disable CPU execution tracing.", RequiresMachineThread = true)]
        public void TraceOff(ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.SetCpuTracing, new SetCpuTracingRequest { Enabled = false }, "setCpuTracing")) return;
            ctx.Output.WriteLine("Tracing: off.");
        }

        /// <summary>Dump the CPU trace ring (DAP <c>getCpuTraceRing</c>, RetroCore extension).</summary>
        [Command("trace", Description = "Dump the CPU trace ring buffer.  --count N to limit.", RequiresMachineThread = true)]
        public void Trace(
            [Arg(Name = "lines", Description = "Max entries to show as a plain word, the way the older debugger took it: 'trace d20' (Numeric-parseable). --count wins when both are given.", Required = false)] string lines,
            [Opt(Name = "count", Description = "Max entries to show (default: all).")] string count,
            ICommandContext ctx)
        {
            int n = TryParseIntOr(count, 0);
            // "trace 20" of the older debugger: the number of lines as a plain word, read the way
            // an address is.
            if (string.IsNullOrWhiteSpace(count) && !string.IsNullOrWhiteSpace(lines))
            {
                if (!TryParseAddr(lines, out uint linesValue) || linesValue > int.MaxValue)
                {
                    ctx.Output.WriteError("Cannot parse the number of trace lines: " + lines);
                    return;
                }
                n = (int)linesValue;
            }
            if (!SendOk<GetCpuTraceRingResponseBody>(ctx, DapCommands.GetCpuTraceRing, new GetCpuTraceRingRequest { MaxEntries = n }, "getCpuTraceRing", out GetCpuTraceRingResponseBody? body)) return;
            if (body == null || body.Entries == null || body.Entries.Count == 0)
            {
                ctx.Output.WriteLine("(no trace entries — enable with 'trace.on' first)");
                return;
            }
            ctx.Output.WriteLine("Ring: cap=" + body.RingCapacity + "  entries=" + body.Entries.Count
                + "  totalExecuted=" + body.TotalInstructionsExecuted);
            if (!string.IsNullOrEmpty(body.Header)) ctx.Output.WriteLine(body.Header);
            for (int i = 0; i < body.Entries.Count; i++) ctx.Output.WriteLine(body.Entries[i].Text);
        }

        // ── The debugger server itself: its last requests, its clients ──

        /// <summary>List the last requests, answers and events of the debugger server (DAP <c>getServerHistory</c>, RetroCore extension).</summary>
        [Command("dap.history", Description = "List the debugger server's last requests, answers and events. --count N (default 20), --filter TEXT to show only lines whose name or error message holds TEXT.", Aliases = new[] { "daplist" })]
        public void DapHistory(
            [Opt(Name = "count", Description = "How many of the newest lines to show (default 20).")] string count,
            [Opt(Name = "filter", Description = "Show only lines whose name or error message holds this text.")] string filter,
            ICommandContext ctx)
        {
            int n = TryParseIntOr(count, 20);
            GetServerHistoryRequest request = new GetServerHistoryRequest { MaxEntries = n, Filter = string.IsNullOrWhiteSpace(filter) ? null : filter };
            if (!SendOk<GetServerHistoryResponseBody>(ctx, DapCommands.GetServerHistory, request, "getServerHistory", out GetServerHistoryResponseBody? body)) return;
            if (body == null || body.TotalEntries == 0)
            {
                ctx.Output.WriteLine("(no requests yet)");
                return;
            }
            ctx.Output.WriteLine("Total: " + body.TotalEntries + " | Req: " + body.RequestCount + " | Resp: " + body.ResponseCount + " | Events: " + body.EventCount);
            ctx.Output.WriteLine("Success: " + body.SuccessfulResponses + " | Failed: " + body.FailedResponses
                + " | Avg Response: " + body.AverageResponseTimeMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "ms");
            if (body.Entries.Count == 0)
            {
                ctx.Output.WriteLine("No lines hold '" + filter + "'.");
                return;
            }
            TableModel table = new TableModel("Time", "Kind", "Name", "Status", "ms", "Message");
            for (int i = 0; i < body.Entries.Count; i++)
            {
                ServerHistoryLine line = body.Entries[i];
                string time = line.Timestamp;
                if (DateTime.TryParse(line.Timestamp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime when))
                {
                    time = when.ToLocalTime().ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
                }
                string status = line.Success.HasValue ? (line.Success.Value ? "OK" : "FAIL") : "";
                string ms = line.DurationMs.HasValue ? line.DurationMs.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "";
                table.AddRow(time, line.Kind, line.Command, status, ms, line.Message ?? "");
            }
            ctx.Output.WriteTable(table);
            ctx.Output.WriteLine("Showing " + body.Entries.Count + " of " + body.MatchingEntries + " (held: " + body.TotalEntries + ")");
        }

        /// <summary>Show the debugger server's TCP port, its clients and what went each way (DAP <c>getServerStatistics</c>, RetroCore extension).</summary>
        [Command("dap.stats", Description = "Show the debugger server's TCP port, its client connections with bytes and message counts, and the last 20 messages with their size.", Aliases = new[] { "dapstat" })]
        public void DapStats(ICommandContext ctx)
        {
            if (!SendOk<GetServerStatisticsResponseBody>(ctx, DapCommands.GetServerStatistics, new GetServerStatisticsRequest(), "getServerStatistics", out GetServerStatisticsResponseBody? body)) return;
            if (body == null) return;
            if (body.ServerPort == 0)
            {
                ctx.Output.WriteLine("The debugger server has no TCP port open.");
                return;
            }
            ctx.Output.WriteLine("Listening on:      Port " + body.ServerPort);
            ctx.Output.WriteLine("Server started:    " + (body.ServerStartedAt ?? ""));
            ctx.Output.WriteLine("Total connections: " + body.TotalConnections + " (" + body.ActiveConnections + " now)");
            ctx.Output.WriteLine("Bytes received:    " + body.TotalBytesReceived);
            ctx.Output.WriteLine("Bytes sent:        " + body.TotalBytesSent);
            if (body.Connections.Count > 0)
            {
                TableModel clients = new TableModel("Client", "Connected", "Gone", "Bytes in", "Bytes out", "Requests", "Answers", "Events");
                for (int i = 0; i < body.Connections.Count; i++)
                {
                    ServerConnectionLine c = body.Connections[i];
                    clients.AddRow(c.ClientAddress + ":" + c.ClientPort, c.ConnectedAt, c.DisconnectedAt ?? "",
                        c.BytesReceived.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        c.BytesSent.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        c.RequestsReceived.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        c.ResponsesSent.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        c.EventsSent.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                ctx.Output.WriteTable(clients);
            }
            if (body.RecentMessages.Count > 0)
            {
                TableModel recent = new TableModel("Time", "Dir", "Kind", "Name", "Bytes", "Status");
                for (int i = 0; i < body.RecentMessages.Count; i++)
                {
                    ServerMessageLine m = body.RecentMessages[i];
                    recent.AddRow(m.Timestamp, m.Direction, m.Kind, m.Command,
                        m.Bytes.ToString(System.Globalization.CultureInfo.InvariantCulture), m.Success ? "OK" : "ERROR");
                }
                ctx.Output.WriteTable(recent);
            }
        }

        // ── Local: radix (host-local, does NOT touch DAP) ────────────────

        /// <summary>Set or show the CLI's number-display radix (host-local — does not go through DAP).</summary>
        [Command("radix", Description = "Set or show the CLI number-display radix. Values: hex | dec | oct | cmbhex.")]
        public void Radix(
            [Arg(Name = "value", Description = "hex | dec | oct | cmbhex. Omit to show the current setting.", Required = false)] string value,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                ctx.Output.WriteLine("Current radix: " + Numeric.currentNumericPresentation);
                return;
            }
            if (!TryApplyRadix(value))
            {
                ctx.Output.WriteError("Unknown radix: " + value + "  (use hex | dec | oct | cmbhex)");
                return;
            }
            ctx.Output.WriteLine("Radix: " + Numeric.currentNumericPresentation);
        }

        /// <summary>Legacy shorthand — <c>hex</c> sets the radix to hex.</summary>
        [Command("hex", Description = "Shorthand: set radix to hex.")]
        public void RadixHex(ICommandContext ctx) { TryApplyRadix("hex"); ctx.Output.WriteLine("Radix: Hex"); }

        /// <summary>Legacy shorthand — <c>dec</c> sets the radix to decimal.</summary>
        [Command("dec", Description = "Shorthand: set radix to decimal.")]
        public void RadixDec(ICommandContext ctx) { TryApplyRadix("dec"); ctx.Output.WriteLine("Radix: Decimal"); }

        /// <summary>Legacy shorthand — <c>oct</c> sets the radix to octal.</summary>
        [Command("oct", Description = "Shorthand: set radix to octal.")]
        public void RadixOct(ICommandContext ctx) { TryApplyRadix("oct"); ctx.Output.WriteLine("Radix: Octal"); }

        // ── DAP dispatch helpers ─────────────────────────────────────────

        /// <summary>
        /// Dispatch a DAP request; write an error to <paramref name="ctx"/>
        /// and return <see langword="false"/> when the server reports
        /// <c>success=false</c>. Fire-and-forget variant for commands that
        /// only care whether the request succeeded.
        /// </summary>
        private bool SendOk(ICommandContext ctx, string command, object arguments, string label)
        {
            DapResponse r = _dap.SendRequest(new DapRequest { Command = command, Arguments = arguments });
            return ReportOk(ctx, r, label);
        }

        /// <summary>
        /// Dispatch a DAP request, write an error on failure, and on
        /// success cast the typed response body to <typeparamref name="TBody"/>.
        /// Collapses the three-line <c>Send → Ok → As</c> pattern into a
        /// single guarded call. When the adapter returns an untyped body
        /// (or the wrong type), <paramref name="body"/> is left null and
        /// the caller can treat it as "no content".
        /// </summary>
        /// <typeparam name="TBody">Expected typed response body.</typeparam>
        private bool SendOk<TBody>(ICommandContext ctx, string command, object arguments, string label, out TBody? body)
            where TBody : class
        {
            DapResponse r = _dap.SendRequest(new DapRequest { Command = command, Arguments = arguments });
            if (!ReportOk(ctx, r, label)) { body = null; return false; }
            body = r.Body as TBody;
            return true;
        }

        /// <summary>Write the DAP error (if any) to <paramref name="ctx"/> and return <see langword="false"/> on failure.</summary>
        private static bool ReportOk(ICommandContext ctx, DapResponse r, string requestName)
        {
            if (r == null)
            {
                ctx.Output.WriteError("DAP " + requestName + " returned no response.");
                return false;
            }
            if (r.Success) return true;
            string msg = string.IsNullOrEmpty(r.Message) ? "(no detail)" : r.Message;
            ctx.Output.WriteError("DAP " + requestName + " failed: " + msg);
            return false;
        }

        // ── Request / typed-DTO factories (eliminate repeated shape) ─────

        private static EvaluateRequest MakeEvaluate(string expression) => new EvaluateRequest
        {
            Expression = expression,
            Context = DapEvaluationContext.Repl,
        };

        private static ReadMemoryRequest MakeReadMemory(uint start, int count, bool physical) => new ReadMemoryRequest
        {
            MemoryReference = (physical ? PhysicalPrefix : "") + FormatAddr(start),
            Count = count,
        };

        private static InstructionBreakpoint MakeInstructionBreakpoint(uint addr) => new InstructionBreakpoint
        {
            InstructionReference = FormatAddr(addr),
            Offset = 0,
        };

        // ── Scopes / breakpoint-list helpers ─────────────────────────────

        /// <summary>Resolve the Registers scope's <c>variablesReference</c> via DAP <c>scopes</c>.</summary>
        private int GetRegisterScopeRef(ICommandContext ctx)
        {
            if (!SendOk<ScopesResponseBody>(ctx, DapCommands.Scopes, new ScopesRequest { FrameId = 0 }, "scopes", out ScopesResponseBody? body)) return 0;
            List<Scope>? scopes = body?.Scopes;
            if (scopes == null || scopes.Count == 0)
            {
                ctx.Output.WriteError("DAP scopes returned no scopes.");
                return 0;
            }
            for (int i = 0; i < scopes.Count; i++)
            {
                Scope s = scopes[i];
                if (string.Equals(s.Name, "Registers", StringComparison.OrdinalIgnoreCase)) return s.VariablesReference;
            }
            // Fall back to the first scope the adapter reports.
            return scopes[0].VariablesReference;
        }

        /// <summary>
        /// Resolve the current PC via DAP <c>evaluate</c> — shared between
        /// <c>cpu.pc</c> (direct show) and <c>cpu.disasm</c> (default start
        /// address). Writes an error to <paramref name="ctx"/> and returns
        /// <see langword="false"/> when the adapter can't parse its own
        /// response.
        /// </summary>
        private bool TryGetPc(ICommandContext ctx, out uint pc)
        {
            pc = 0;
            if (!SendOk<EvaluateResponseBody>(ctx, DapCommands.Evaluate, MakeEvaluate("PC"), "evaluate", out EvaluateResponseBody? body)) return false;
            if (body == null || !TryParseAddr(body.Result ?? "", out pc))
            {
                ctx.Output.WriteError("Could not resolve PC from DAP evaluate.");
                return false;
            }
            return true;
        }

        /// <summary>
        /// Fetch the authoritative instruction-breakpoint list via the
        /// RetroCore DAP extension. Returns an empty list when the adapter
        /// predates the extension so <c>break.set</c> / <c>break.clear</c>
        /// remain usable. Caller-mutates the returned list then re-sends
        /// to DAP.
        /// </summary>
        private List<InstructionBreakpoint> ListInstructionBreakpointsOrEmpty()
        {
            DapResponse r = _dap.SendRequest(new DapRequest { Command = DapCommands.ListInstructionBreakpoints, Arguments = new ListInstructionBreakpointsRequest() });
            List<InstructionBreakpoint> list = new List<InstructionBreakpoint>();
            if (!r.Success) return list;
            ListInstructionBreakpointsResponseBody? body = r.Body as ListInstructionBreakpointsResponseBody;
            if (body?.Breakpoints == null) return list;
            for (int i = 0; i < body.Breakpoints.Count; i++)
            {
                Breakpoint bp = body.Breakpoints[i];
                if (!TryParseAddr(bp.InstructionReference ?? "", out uint addr)) continue;
                list.Add(MakeInstructionBreakpoint(addr));
            }
            return list;
        }

        /// <summary>
        /// Fetch the authoritative data-breakpoint list via the RetroCore
        /// DAP extension — best-effort same as
        /// <see cref="ListInstructionBreakpointsOrEmpty"/>.
        /// </summary>
        private List<DataBreakpoint> ListDataBreakpointsOrEmpty()
        {
            DapResponse r = _dap.SendRequest(new DapRequest { Command = DapCommands.ListDataBreakpoints, Arguments = new ListDataBreakpointsRequest() });
            List<DataBreakpoint> list = new List<DataBreakpoint>();
            if (!r.Success) return list;
            ListDataBreakpointsResponseBody? body = r.Body as ListDataBreakpointsResponseBody;
            if (body?.Breakpoints == null) return list;
            for (int i = 0; i < body.Breakpoints.Count; i++)
            {
                Breakpoint bp = body.Breakpoints[i];
                if (!TryParseAddr(bp.InstructionReference ?? "", out uint exAddr)) continue;
                list.Add(new DataBreakpoint
                {
                    DataId = FormatAddr(exAddr),
                    AccessType = ParseAccessFromMessage(bp.Message ?? ""),
                });
            }
            return list;
        }

        /// <summary>Pretty-print a breakpoint list.</summary>
        private static void RenderBreakpointTable(ICommandContext ctx, List<Breakpoint>? bps)
        {
            if (bps == null || bps.Count == 0)
            {
                ctx.Output.WriteLine("(no breakpoints)");
                return;
            }
            TableModel table = new TableModel("Id", "Address", "Verified");
            for (int i = 0; i < bps.Count; i++)
            {
                Breakpoint bp = bps[i];
                table.AddRow(
                    bp.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
                    bp.InstructionReference ?? "",
                    bp.Verified ? "yes" : "no");
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Render a classic 16-bytes-per-line hex dump with ASCII side column.</summary>
        private static void RenderHexDump(ICommandContext ctx, uint startAddr, byte[] data)
        {
            StringBuilder line = new StringBuilder(96);
            StringBuilder ascii = new StringBuilder(16);
            for (int i = 0; i < data.Length; i += 16)
            {
                line.Clear();
                ascii.Clear();
                line.Append(Numeric.Num2Str((uint)(startAddr + i), 4, false)).Append("  ");
                for (int j = 0; j < 16; j++)
                {
                    int idx = i + j;
                    if (idx < data.Length)
                    {
                        byte b = data[idx];
                        line.Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
                        ascii.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
                    }
                    else
                    {
                        line.Append("   ");
                    }
                    if (j == 7) line.Append(' ');
                }
                line.Append(' ').Append(ascii);
                ctx.Output.WriteLine(line.ToString());
            }
        }

        // ── Parsing / formatting helpers ─────────────────────────────────

        /// <summary>Parse an address or numeric literal via the shared <see cref="Numeric"/> parser.</summary>
        private static bool TryParseAddr(string s, out uint value) => Numeric.TryParseUInt32(s, out value);

        /// <summary>
        /// What stands in front of a physical address in a DAP memory reference (see
        /// <see cref="ReadMemoryRequest.MemoryReference"/>), and in <c>mem.read</c> and <c>mem.dump</c>.
        /// </summary>
        private const string PhysicalPrefix = "phys:";

        /// <summary>
        /// Parses the address of a memory look: as the program sees it, or physical with <c>phys:</c> in front.
        /// </summary>
        /// <param name="s">The text typed.</param>
        /// <param name="value">The address.</param>
        /// <param name="physical">True when it is a physical address.</param>
        /// <returns>True when the text is an address.</returns>
        private static bool TryParseReadAddr(string s, out uint value, out bool physical)
        {
            physical = s.StartsWith(PhysicalPrefix, StringComparison.OrdinalIgnoreCase);
            return TryParseAddr(physical ? s.Substring(PhysicalPrefix.Length) : s, out value);
        }

        /// <summary>Canonical wire-format for a DAP address reference.</summary>
        private static string FormatAddr(uint addr) => "0x" + addr.ToString("X", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Clamp an integer count into <c>[min, max]</c>.</summary>
        private static int ClampCount(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>
        /// Parse a count / size option. Always strict-decimal so that
        /// <c>--count=64</c> and <c>--ring=1024</c> mean what the user
        /// typed regardless of the current <c>radix</c> setting. Addresses
        /// and register values go through <see cref="TryParseAddr"/> which
        /// DOES respect radix / the <c>0x</c> / <c>$</c> prefix overrides.
        /// </summary>
        private static int TryParseIntOr(string s, int fallback)
        {
            if (string.IsNullOrWhiteSpace(s)) return fallback;
            if (int.TryParse(s.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int v)) return v;
            return fallback;
        }

        /// <summary>Strict-decimal integer parser — see <see cref="TryParseIntOr"/>.</summary>
        private static bool TryParseInt(string s, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            return int.TryParse(s.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Decode a base64 string to bytes, returning an empty array on null/empty.</summary>
        private static byte[] DecodeBase64(string? data)
        {
            if (string.IsNullOrEmpty(data)) return Array.Empty<byte>();
            return Convert.FromBase64String(data);
        }

        /// <summary>
        /// Parse a comma / whitespace-separated hex byte stream. Accepts
        /// <c>"0AFF01"</c>, <c>"0A,FF,01"</c>, <c>"0x0A 0xFF 0x01"</c>, and
        /// mixed forms. <c>0x</c> and <c>$</c> prefixes are stripped.
        /// </summary>
        private static bool TryParseHexBytes(string s, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(s)) return false;
            StringBuilder sb = new StringBuilder(s.Length);
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
                if (c == '0' && i + 1 < s.Length && (s[i + 1] == 'x' || s[i + 1] == 'X')) { i += 2; continue; }
                if (c == '$') { i++; continue; }
                if (!IsHex(c)) return false;
                sb.Append(c);
                i++;
            }
            if ((sb.Length & 1) != 0) return false;
            byte[] buf = new byte[sb.Length / 2];
            for (int k = 0; k < buf.Length; k++)
            {
                if (!byte.TryParse(sb.ToString(k * 2, 2), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out buf[k])) return false;
            }
            bytes = buf;
            return true;
        }

        private static bool IsHex(char c)
            => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');

        /// <summary>Translate a user string (r / read / rw / readwrite / w / write) to <see cref="DapDataAccessType"/>.</summary>
        private static bool TryParseAccessMode(string? mode, out DapDataAccessType access, out string canonicalText)
        {
            string m = string.IsNullOrWhiteSpace(mode) ? "readwrite" : mode!.Trim().ToLowerInvariant();
            switch (m)
            {
                case "r":
                case "read":
                    access = DapDataAccessType.Read; canonicalText = "read"; return true;
                case "w":
                case "write":
                    access = DapDataAccessType.Write; canonicalText = "write"; return true;
                case "rw":
                case "readwrite":
                    access = DapDataAccessType.ReadWrite; canonicalText = "readwrite"; return true;
                default:
                    access = DapDataAccessType.ReadWrite; canonicalText = ""; return false;
            }
        }

        /// <summary>Recover an access-type from the server's <c>listDataBreakpoints</c> Message string.</summary>
        private static DapDataAccessType ParseAccessFromMessage(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return DapDataAccessType.ReadWrite;
            if (msg.StartsWith("Read+Write", StringComparison.OrdinalIgnoreCase)) return DapDataAccessType.ReadWrite;
            if (msg.StartsWith("Read", StringComparison.OrdinalIgnoreCase)) return DapDataAccessType.Read;
            if (msg.StartsWith("Write", StringComparison.OrdinalIgnoreCase)) return DapDataAccessType.Write;
            return DapDataAccessType.ReadWrite;
        }

        /// <summary>
        /// Apply a radix token (hex / dec / decimal / oct / octal / cmbhex)
        /// to <see cref="Numeric.currentNumericPresentation"/>. Shared by
        /// <c>radix</c> and the bare <c>hex</c> / <c>dec</c> / <c>oct</c>
        /// shorthand commands.
        /// </summary>
        private static bool TryApplyRadix(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            switch (value.Trim().ToLowerInvariant())
            {
                case "hex":
                    Numeric.currentNumericPresentation = Numeric.NumericPresentation.Hex; return true;
                case "cmbhex":
                    Numeric.currentNumericPresentation = Numeric.NumericPresentation.CmbHex; return true;
                case "dec":
                case "decimal":
                    Numeric.currentNumericPresentation = Numeric.NumericPresentation.Decimal; return true;
                case "oct":
                case "octal":
                    Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal; return true;
                default:
                    return false;
            }
        }
    }
}
