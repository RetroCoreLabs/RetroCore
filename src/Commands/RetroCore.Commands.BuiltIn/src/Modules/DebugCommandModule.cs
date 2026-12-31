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
    /// <see cref="NumberText.TryParseTyped"/> (supports <c>0x</c>, <c>$</c>,
    /// leading-<c>0</c>, <c>o</c>, <c>d</c> prefixes); every numeric
    /// output runs through <see cref="Numeric.Num2Str(uint, byte, bool)"/>
    /// which honours the current <see cref="Numeric.currentNumericPresentation"/>
    /// set by the <c>radix</c> command. Concrete machines can set a
    /// machine-appropriate default (PDP-11 → octal, Commodore → CmbHex,
    /// modern 8-bit → Hex).
    /// </para>
    /// </remarks>
    [CommandModule(Name = "debug", Category = CommandCategories.Debugger, Description = "Unified debugger — step/continue, disassembly, memory, breakpoints, watchpoints, registers, tracing. DAP-routed.")]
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
        public void CpuStep(
            [Arg(Name = "count", Description = "How many instructions to step, ten-based (default 1).", Required = false)] string count,
            ICommandContext ctx)
        {
            uint steps = 1;
            if (!string.IsNullOrWhiteSpace(count) && (!uint.TryParse(count, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out steps) || steps == 0))
            {
                ctx.Output.WriteError("cpu.step: not a number of instructions: " + count);
                return;
            }
            for (uint i = 0; i < steps; i++)
            {
                if (!SendOk(ctx, DapCommands.StepIn, new StepInRequest { ThreadId = MainThreadId, Granularity = SteppingGranularity.Instruction }, "stepIn")) return;
            }
            ctx.Output.WriteLine(steps == 1 ? "Stepped (in)." : "Stepped (in) " + steps + " instructions.");
        }

        /// <summary>Step one instruction, stepping over calls (DAP <c>next</c>).</summary>
        [Command("cpu.next", Description = "Step over — execute the current instruction without descending into calls (DAP next).", Aliases = new[] { "n" }, RequiresMachineThread = true)]
        public void CpuNext(ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.Next, new NextRequest { ThreadId = MainThreadId, Granularity = SteppingGranularity.Instruction }, "next")) return;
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
        public void CpuReset(
            [Opt(Name = "run", Description = "Run on from the reset address, as the older debugger's ResetRun did.")] bool run,
            ICommandContext ctx)
        {
            if (!SendOk(ctx, DapCommands.Restart, new RestartRequest(), "restart")) return;
            if (run && !SendOk(ctx, DapCommands.Continue, new ContinueRequest { ThreadId = MainThreadId }, "continue")) return;
            ctx.Output.WriteLine(run ? "Reset and running." : "Reset.");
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
            TableModel table = new TableModel("Name", "Value", "Type", "What it is");
            for (int i = 0; i < body.Variables.Count; i++)
            {
                Variable v = body.Variables[i];
                table.AddRow(v.Name ?? "", v.Value ?? "", v.Type ?? "", v.Description ?? "");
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
            if (!TryParseMemoryAddr(addr, out uint start, out bool physical)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            int n = ClampCount(TryParseIntOr(count, 64), min: 1, max: 65536);
            if (!SendOk<ReadMemoryResponseBody>(ctx, DapCommands.ReadMemory, MakeReadMemory(start, n, physical), "readMemory", out ReadMemoryResponseBody? body)) return;
            if (body == null) { ctx.Output.WriteLine("(no data)"); return; }
            byte[] data = DecodeBase64(body.Data);
            ctx.Output.WriteLine("address=" + (body.Address ?? "") + "  bytes=" + data.Length + "  base64=" + (body.Data ?? ""));
        }

        /// <summary>Write raw memory (DAP <c>writeMemory</c>). Input is a hex byte stream — spaces and 0x prefixes ignored.</summary>
        /// <remarks>
        /// With <c>--words</c> the values are 16-bit words in the number base that is set, one after
        /// the other, laid down in the machine's own byte order.
        /// </remarks>
        [Command("mem.write", Description = "Write raw bytes to memory (DAP writeMemory). <bytes> is hex — '0AFF01' or '0A FF 01'. With --words: 16-bit words in the current number base. Options go before the values.", RequiresMachineThread = true)]
        public void MemWrite(
            [Arg(Name = "addr", Description = "Start address — any Numeric-parseable form; 'phys:' in front writes past the address translation.")] string addr,
            [Arg(Name = "bytes", Description = "Hex byte stream — '0AFF01', '0A,FF,01' or '0A FF 01'; with --words the words, e.g. '044004 134004'.", Rest = true)] string bytes,
            [Opt(Name = "physical", Description = "Write physical memory, past the address translation (as 'phys:' in front of the address).")] bool physical,
            [Opt(Name = "words", Description = "The values are 16-bit words in the current number base, not hex bytes.")] bool words,
            ICommandContext ctx)
        {
            if (!TryParseMemoryAddr(addr, out uint start, out bool physicalPrefix)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            if (string.IsNullOrWhiteSpace(bytes)) { ctx.Output.WriteError(words ? "mem.write --words requires one or more words." : "mem.write requires a hex byte stream."); return; }
            // The values are the rest of the line as it was typed, the quotes too.
            bytes = bytes.Trim().Trim('"', '\'');
            string place = (physical || physicalPrefix ? PhysicalPrefix : "") + FormatAddr(start);
            byte[] payload;
            if (words)
            {
                // The machine says which byte of a word comes first.
                if (!SendOk<ReadMemoryResponseBody>(ctx, DapCommands.ReadMemory, new ReadMemoryRequest { MemoryReference = place, Count = 2 }, "readMemory", out ReadMemoryResponseBody? there)) return;
                if (!TryParseWords(bytes, there?.BigEndian ?? false, out payload, out string badWord)) { ctx.Output.WriteError("Not a 16-bit word: " + badWord); return; }
            }
            else if (!TryParseHexBytes(bytes, out payload)) { ctx.Output.WriteError("Cannot parse hex stream: " + bytes); return; }
            WriteMemoryRequest req = new WriteMemoryRequest
            {
                MemoryReference = place,
                Data = Convert.ToBase64String(payload),
            };
            if (!SendOk<WriteMemoryResponseBody>(ctx, DapCommands.WriteMemory, req, "writeMemory", out WriteMemoryResponseBody? body)) return;
            ctx.Output.WriteLine("Wrote " + (body?.BytesWritten ?? payload.Length) + " byte(s) at " + Numeric.Num2Str(start, 4, false));
        }

        /// <summary>Dump memory as hex + ASCII (DAP <c>readMemory</c> + client-side formatter).</summary>
        /// <remarks>
        /// The address at the start of a line counts as the machine does: on a machine whose
        /// addresses are words (the ND-100) 16 bytes are 8 addresses.
        /// </remarks>
        [Command("mem.dump", Description = "Dump bytes of memory — hex + ASCII side-by-side. --words shows 16-bit words, --as write prints mem.write lines to run again.", Aliases = new[] { "m", "dm" }, RequiresMachineThread = true)]
        public void MemDump(
            [Arg(Name = "addr", Description = "Start address — any Numeric-parseable form; 'phys:' in front reads past the address translation.")] string addr,
            [Opt(Name = "count", Description = "Byte count, or with --words the word count (default 64).")] string count,
            [Opt(Name = "physical", Description = "Read physical memory, past the address translation (as 'phys:' in front of the address).")] bool physicalOption,
            [Opt(Name = "words", Description = "Show 16-bit words in the current number base, eight a line.")] bool words,
            [Opt(Name = "as", Description = "write: print mem.write lines that can be run again, not a dump.")] string form,
            ICommandContext ctx)
        {
            if (!TryParseMemoryAddr(addr, out uint start, out bool physical)) { ctx.Output.WriteError("Cannot parse address: " + addr); return; }
            physical |= physicalOption;
            bool asWrite = string.Equals(form, "write", StringComparison.OrdinalIgnoreCase);
            if (!asWrite && !string.IsNullOrWhiteSpace(form)) { ctx.Output.WriteError("mem.dump --as takes 'write', not '" + form + "'."); return; }
            int n = ClampCount(TryParseIntOr(count, 64), min: 1, max: 4096);
            if (words) n *= 2;
            if (!SendOk<ReadMemoryResponseBody>(ctx, DapCommands.ReadMemory, MakeReadMemory(start, n, physical), "readMemory", out ReadMemoryResponseBody? body)) return;
            byte[] data = DecodeBase64(body?.Data);
            int bytesPerAddress = body?.BytesPerAddress ?? 1;
            bool bigEndian = body?.BigEndian ?? false;
            // Bytes the machine could not read (a page that is not there) come as zeros. They are not
            // what is in memory, so say it, and make no lines that would write them.
            int unreadable = body?.UnreadableBytes ?? 0;
            if (unreadable > 0)
            {
                string told = unreadable.ToString(System.Globalization.CultureInfo.InvariantCulture) + " of " + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes could not be read";
                if (asWrite) { ctx.Output.WriteError("mem.dump --as write: " + told + ", so no lines were made."); return; }
                ctx.Output.WriteLine(told + "; they are shown as 0.");
            }
            if (asWrite) RenderWriteLines(ctx, start, data, bytesPerAddress, bigEndian, physical, words);
            else if (words) RenderWordDump(ctx, start, data, bytesPerAddress, bigEndian);
            else RenderHexDump(ctx, start, data, bytesPerAddress);
        }

        // ── Disassembly ──────────────────────────────────────────────────

        /// <summary>Disassemble instructions (DAP <c>disassemble</c>).</summary>
        [Command("cpu.disasm", Description = "Disassemble instructions at --addr (default: PC) for --count instructions.", Aliases = new[] { "d", "u", "disasm" }, RequiresMachineThread = true)]
        public void CpuDisasm(
            [Opt(Name = "addr", Description = "Start address — Numeric-parseable. Default: PC (via DAP Evaluate).")] string addr,
            [Opt(Name = "count", Description = "Instruction count (default 10).")] string count,
            [Opt(Name = "file", Description = "Write the lines to this file and not to the screen. A file that is there is replaced.")] string file,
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
            // The screen gets 256 at most; a file can take a whole 64 K address space.
            int n = ClampCount(TryParseIntOr(count, 10), min: 1, max: string.IsNullOrWhiteSpace(file) ? 256 : 65536);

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
            if (!string.IsNullOrWhiteSpace(file))
            {
                WriteDisassembly(ctx, file.Trim(), db.Instructions);
                return;
            }
            TableModel table = new TableModel("Addr", "Bytes", "Instruction");
            for (int i = 0; i < db.Instructions.Count; i++)
            {
                DisassembledInstruction ins = db.Instructions[i];
                table.AddRow(ShownAddress(ins.Address), ins.InstructionBytes ?? "", ins.Instruction ?? "");
            }
            ctx.Output.WriteTable(table);
        }

        // One line per instruction: address, bytes, instruction.
        private static void WriteDisassembly(ICommandContext ctx, string file, List<DisassembledInstruction> instructions)
        {
            try
            {
                using System.IO.StreamWriter output = new System.IO.StreamWriter(file, false);
                for (int i = 0; i < instructions.Count; i++)
                {
                    DisassembledInstruction ins = instructions[i];
                    output.WriteLine(ShownAddress(ins.Address).PadRight(12) + (ins.InstructionBytes ?? "").PadRight(24) + (ins.Instruction ?? ""));
                }
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                ctx.Output.WriteError("cpu.disasm: cannot write '" + file + "': " + ex.Message);
                return;
            }
            ctx.Output.WriteLine("Wrote " + instructions.Count + " instruction(s) to " + System.IO.Path.GetFullPath(file));
        }

        // ── Breakpoints ──────────────────────────────────────────────────

        /// <summary>Set an instruction breakpoint (DAP <c>setInstructionBreakpoints</c>, merge with current list).</summary>
        [Command("break.set", Description = "Set an instruction breakpoint. Re-sends the full list to DAP (replace-semantics).", Aliases = new[] { "b", "bp" }, RequiresMachineThread = true)]
        public void BreakSet(
            [Arg(Name = "addr", Description = "Break address: a number, with more around it when wanted: [processor/][space:]address[@level]. phys: is the address on the bus; the processor names are in cpu.list, the programs in cpu.info.")] string addr,
            [Opt(Name = "if", Description = "Stop only when this holds, for example \"A == 5\".")] string condition,
            [Opt(Name = "hits", Description = "Stop by the count of arrivals: 3 (from the third), ==3, >3, %3 (every third).")] string hits,
            [Opt(Name = "processor", Description = "The processor it is for, by its name in cpu.list.")] string processor,
            [Opt(Name = "program", Description = "Stop only in this program: a number, or its kind and a number as cpu.info shows it (context:3).")] string program,
            ICommandContext ctx)
        {
            if (!BreakpointText.TryRead(addr, processor, program, out BreakpointText asked, out string problem)) { ctx.Output.WriteError(problem); return; }
            List<Breakpoint> lines = ListInstructionBreakpointLines();
            List<InstructionBreakpoint> current = new List<InstructionBreakpoint>(lines.Count + 1);
            InstructionBreakpoint wanted = new InstructionBreakpoint
            {
                InstructionReference = asked.ToReference(),
                Condition = NullWhenEmpty(condition),
                HitCondition = NullWhenEmpty(hits),
            };
            for (int i = 0; i < lines.Count; i++)
            {
                InstructionBreakpoint? there = AsSent(lines[i]);
                if (there == null) continue;
                if (BreakpointText.TryRead(there.InstructionReference, out BreakpointText place) && asked.IsAt(in place, lines[i].Processor))
                {
                    // Another condition or count at the same place takes the place of the old one.
                    if ((wanted.Condition != null || wanted.HitCondition != null)
                        && (NullWhenEmpty(there.Condition) != wanted.Condition || NullWhenEmpty(there.HitCondition) != wanted.HitCondition))
                    {
                        continue;
                    }
                    ctx.Output.WriteLine("Breakpoint already set at " + asked.Show());
                    return;
                }
                current.Add(there);
            }
            current.Add(wanted);
            if (!SendOk<SetBreakpointsResponseBody>(ctx, DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest { Breakpoints = current }, "setInstructionBreakpoints", out SetBreakpointsResponseBody? answer)) return;
            if (!LastWasTaken(ctx, answer)) return;
            ctx.Output.WriteLine("Breakpoint set at " + asked.Show() + DescribeRules(wanted.Condition, wanted.HitCondition));
        }

        /// <summary>Clear one or all instruction breakpoints (DAP <c>setInstructionBreakpoints</c> with filtered list).</summary>
        [Command("break.clear", Description = "Clear one (--addr X) or all instruction breakpoints.", Aliases = new[] { "bc" }, RequiresMachineThread = true)]
        public void BreakClear(
            [Opt(Name = "addr", Description = "Address to remove, as break.set takes it: every breakpoint there goes, or with phys:, @level or --program only that one. Omit to clear all.")] string addr,
            [Opt(Name = "processor", Description = "Only the one of this processor, by its name in cpu.list.")] string processor,
            [Opt(Name = "program", Description = "Only the one of this program, as the list shows it.")] string program,
            ICommandContext ctx)
        {
            List<Breakpoint> lines = ListInstructionBreakpointLines();
            if (string.IsNullOrWhiteSpace(addr))
            {
                if (IsBoundWithoutAddress(ctx, processor, program)) return;
                if (!SendOk(ctx, DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest { Breakpoints = new List<InstructionBreakpoint>() }, "setInstructionBreakpoints")) return;
                // Those an editor set on lines of its source are in lists of their own, one for each file.
                List<Breakpoint> onLines = ListBreakpointsOnSourceLines();
                for (int i = 0; i < onLines.Count; i++)
                {
                    if (!SendOk(ctx, DapCommands.SetBreakpoints, new SetBreakpointsRequest { Source = onLines[i].Source!, Breakpoints = new List<SourceBreakpoint>() }, "setBreakpoints")) return;
                }
                ctx.Output.WriteLine("Cleared " + lines.Count + " breakpoint(s).");
                return;
            }
            if (!BreakpointText.TryRead(addr, processor, program, out BreakpointText asked, out string problem)) { ctx.Output.WriteError(problem); return; }
            List<InstructionBreakpoint> filtered = new List<InstructionBreakpoint>(lines.Count);
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                InstructionBreakpoint? there = AsSent(lines[i]);
                if (there == null) continue;
                if (BreakpointText.TryRead(there.InstructionReference, out BreakpointText place) && asked.Means(in place, lines[i].Processor)) { found = true; continue; }
                filtered.Add(there);
            }
            if (!found)
            {
                ctx.Output.WriteLine("No breakpoint at " + asked.Show());
                return;
            }
            if (!SendOk(ctx, DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest { Breakpoints = filtered }, "setInstructionBreakpoints")) return;
            List<Breakpoint> left = ListBreakpointsOnSourceLines();
            for (int i = 0; i < left.Count; i++)
            {
                if (!BreakpointText.TryRead(left[i].InstructionReference ?? "", out BreakpointText line) || !asked.Means(in line, left[i].Processor)) continue;
                ctx.Output.WriteError("The breakpoint at " + asked.Show() + " is on a line of " + left[i].Source!.Name
                    + " and was set in an editor. Remove it there, or remove all with break.clear.");
                return;
            }
            ctx.Output.WriteLine("Cleared breakpoint at " + asked.Show());
        }

        // The breakpoints that an editor set on lines of its source files.
        private List<Breakpoint> ListBreakpointsOnSourceLines()
        {
            List<Breakpoint> onLines = new List<Breakpoint>();
            DapResponse r = _dap.SendRequest(new DapRequest { Command = DapCommands.ListInstructionBreakpoints, Arguments = new ListInstructionBreakpointsRequest() });
            List<Breakpoint>? all = r.Success ? (r.Body as ListInstructionBreakpointsResponseBody)?.Breakpoints : null;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                if (all[i].Source != null) onLines.Add(all[i]);
            }
            return onLines;
        }

        /// <summary>List current instruction breakpoints (DAP <c>listInstructionBreakpoints</c>, RetroCore extension).</summary>
        [Command("break.list", Description = "List currently-installed instruction breakpoints (authoritative DAP query).", Aliases = new[] { "bl" }, RequiresMachineThread = true)]
        public void BreakList(ICommandContext ctx)
        {
            if (!SendOk<ListInstructionBreakpointsResponseBody>(ctx, DapCommands.ListInstructionBreakpoints, new ListInstructionBreakpointsRequest(), "listInstructionBreakpoints", out ListInstructionBreakpointsResponseBody? body)) return;
            RenderBreakpointTable(ctx, body?.Breakpoints);
        }

        /// <summary>Switch one instruction breakpoint off; it stays in the list (DAP <c>setBreakpointEnabled</c>).</summary>
        [Command("break.off", Description = "Switch one instruction breakpoint off by its number in break.list. It stays in the list and keeps its count.", RequiresMachineThread = true)]
        public void BreakOff(
            [Arg(Name = "number", Description = "The number break.list shows.")] string number,
            ICommandContext ctx) => SwitchBreakpoint(ctx, "break.off", number, data: false, enabled: false);

        /// <summary>Switch one instruction breakpoint on again (DAP <c>setBreakpointEnabled</c>).</summary>
        [Command("break.on", Description = "Switch one instruction breakpoint on again by its number in break.list.", RequiresMachineThread = true)]
        public void BreakOn(
            [Arg(Name = "number", Description = "The number break.list shows.")] string number,
            ICommandContext ctx) => SwitchBreakpoint(ctx, "break.on", number, data: false, enabled: true);

        // Switches one break point off or on by its number.
        private void SwitchBreakpoint(ICommandContext ctx, string command, string number, bool data, bool enabled)
        {
            if (!int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id))
            {
                ctx.Output.WriteError(command + ": not a breakpoint number: " + number);
                return;
            }
            SetBreakpointEnabledRequest request = new SetBreakpointEnabledRequest
            {
                Kind = data ? SetBreakpointEnabledRequest.DataKind : SetBreakpointEnabledRequest.InstructionKind,
                BreakpointId = id,
                Enabled = enabled,
            };
            if (!SendOk(ctx, DapCommands.SetBreakpointEnabled, request, "setBreakpointEnabled")) return;
            ctx.Output.WriteLine((data ? "Watch " : "Breakpoint ") + number + (enabled ? " is on." : " is off."));
        }

        // ── Watchpoints (data breakpoints) ───────────────────────────────

        /// <summary>Set a data breakpoint / watchpoint (DAP <c>setDataBreakpoints</c>, merge with current list).</summary>
        [Command("watch.set", Description = "Set a data breakpoint (watchpoint). --mode read|write|readwrite (default: readwrite).", Aliases = new[] { "w", "wp" }, RequiresMachineThread = true)]
        public void WatchSet(
            [Arg(Name = "addr", Description = "Watch address — any Numeric-parseable form; 'phys:' in front watches the address on the bus, 'io:' an I/O port. More can stand around it: [processor/][space:]address[@level].")] string addr,
            [Opt(Name = "mode", Description = "read | write | readwrite (default: readwrite).")] string mode,
            [Opt(Name = "if", Description = "Stop only when this holds, for example \"VALUE == 5\".")] string condition,
            [Opt(Name = "hits", Description = "Stop by the count of accesses: 3 (from the third), ==3, >3, %3 (every third).")] string hits,
            [Opt(Name = "processor", Description = "The processor it is for, by its name in cpu.list.")] string processor,
            [Opt(Name = "program", Description = "Stop only in this program: a number, or its kind and a number as cpu.info shows it (context:3).")] string program,
            ICommandContext ctx)
        {
            if (!BreakpointText.TryRead(addr, processor, program, out BreakpointText asked, out string problem)) { ctx.Output.WriteError(problem); return; }
            if (!TryParseAccessMode(mode, out DapDataAccessType at, out string modeText))
            {
                ctx.Output.WriteError("Unknown mode: " + mode + "  (use read | write | readwrite)");
                return;
            }

            List<DataBreakpoint> existing = ListDataBreakpointsOrEmpty();
            existing.Add(new DataBreakpoint
            {
                DataId = asked.ToReference(),
                AccessType = at,
                Condition = NullWhenEmpty(condition),
                HitCondition = NullWhenEmpty(hits),
            });
            if (!SendOk<SetBreakpointsResponseBody>(ctx, DapCommands.SetDataBreakpoints, new SetDataBreakpointsRequest { Breakpoints = existing }, "setDataBreakpoints", out SetBreakpointsResponseBody? answer)) return;
            if (!LastWasTaken(ctx, answer, "No watch at " + asked.Show() + ": ")) return;
            ctx.Output.WriteLine("Watch set at " + asked.Show() + " (" + modeText + ")" + DescribeRules(condition, hits));
        }

        /// <summary>Clear all watchpoints (DAP <c>setDataBreakpoints</c> with empty list), or those at one address (with <c>phys:</c> in front only the physical one, with <c>io:</c> the one on that I/O port).</summary>
        [Command("watch.clear", Description = "Clear one (--addr X) or every data breakpoint (watchpoint).", Aliases = new[] { "wc" }, RequiresMachineThread = true)]
        public void WatchClear(
            [Opt(Name = "addr", Description = "Address to remove. Omit to clear all.")] string addr,
            [Opt(Name = "processor", Description = "Only the one of this processor, by its name in cpu.list.")] string processor,
            [Opt(Name = "program", Description = "Only the one of this program, as the list shows it.")] string program,
            ICommandContext ctx)
        {
            if (!string.IsNullOrWhiteSpace(addr))
            {
                if (!BreakpointText.TryRead(addr, processor, program, out BreakpointText asked, out string problem)) { ctx.Output.WriteError(problem); return; }
                List<Breakpoint> lines = ListDataBreakpointLines();
                List<DataBreakpoint> kept = new List<DataBreakpoint>(lines.Count);
                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    int before = kept.Count;
                    AddAsSent(kept, lines[i]);
                    // Memory and I/O ports have the same numbers: a watch on one is not one on the other.
                    if (kept.Count == before || !BreakpointText.TryRead(kept[before], out BreakpointText place) || !asked.Means(in place, lines[i].Processor)) continue;
                    kept.RemoveAt(before);
                    found = true;
                }
                if (!found)
                {
                    ctx.Output.WriteLine("No watch at " + asked.Show());
                    return;
                }
                if (!SendOk(ctx, DapCommands.SetDataBreakpoints, new SetDataBreakpointsRequest { Breakpoints = kept }, "setDataBreakpoints")) return;
                ctx.Output.WriteLine("Cleared watch at " + asked.Show());
                return;
            }
            if (IsBoundWithoutAddress(ctx, processor, program)) return;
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
            TableModel table = new TableModel("Id", "Address", "Mode", "Bound to", "On", "Reached", "Condition");
            for (int i = 0; i < bps.Count; i++)
            {
                Breakpoint bp = bps[i];
                table.AddRow(
                    bp.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
                    ShownAddress(bp.InstructionReference),
                    bp.Message ?? "",
                    BoundText(bp),
                    OnText(bp),
                    ReachedText(bp),
                    RulesText(bp.DataBreakpoint?.Condition, bp.DataBreakpoint?.HitCondition));
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Switch one watchpoint off; it stays in the list (DAP <c>setBreakpointEnabled</c>).</summary>
        [Command("watch.off", Description = "Switch one watchpoint on memory or on an I/O port off by its number in watch.list. It stays in the list and keeps its count.", RequiresMachineThread = true)]
        public void WatchOff(
            [Arg(Name = "number", Description = "The number watch.list shows.")] string number,
            ICommandContext ctx) => SwitchBreakpoint(ctx, "watch.off", number, data: true, enabled: false);

        /// <summary>Switch one watchpoint on again (DAP <c>setBreakpointEnabled</c>).</summary>
        [Command("watch.on", Description = "Switch one watchpoint on again by its number in watch.list.", RequiresMachineThread = true)]
        public void WatchOn(
            [Arg(Name = "number", Description = "The number watch.list shows.")] string number,
            ICommandContext ctx) => SwitchBreakpoint(ctx, "watch.on", number, data: true, enabled: true);

        // ── Stops on a CPU register (data breakpoints whose id is reg:NAME) ──

        /// <summary>Stop when a CPU register changes or comes to meet a condition (DAP <c>setDataBreakpoints</c>).</summary>
        [Command("watch.reg.set", Description = "Stop when a CPU register changes, comes to meet a condition, or is used: 'watch.reg.set A', 'watch.reg.set A > 100', 'watch.reg.set A bitset 0x40', 'watch.reg.set A read'.", RequiresMachineThread = true)]
        public void WatchRegSet(
            [Arg(Name = "register", Description = "The register's name.")] string register,
            [Arg(Name = "condition", Description = "change (the default), ==, !=, <, >, <=, >=, bitset (one of the mask's bits is 1), bitclear (all of them are 0), read, write (also of the same value) or readwrite. A processor that does not tell what an instruction uses refuses read and takes the last two as change.", Required = false)] string condition,
            [Arg(Name = "value", Description = "The value or mask, in the radix numbers are typed in.", Required = false)] string value,
            ICommandContext ctx)
        {
            if (!TryMakeRegisterCondition(condition, value, out string? rule, out DapDataAccessType access, out string error))
            {
                ctx.Output.WriteError("watch.reg.set: " + error);
                return;
            }
            string name = register.Trim().ToUpperInvariant();
            List<DataBreakpoint> list = ListDataBreakpointsOrEmpty();
            list.Add(new DataBreakpoint { DataId = DataBreakpoint.RegisterPrefix + name, AccessType = access, Condition = rule });
            if (!SendOk<SetBreakpointsResponseBody>(ctx, DapCommands.SetDataBreakpoints, new SetDataBreakpointsRequest { Breakpoints = list }, "setDataBreakpoints", out SetBreakpointsResponseBody? answer)) return;
            if (!LastWasTaken(ctx, answer)) return;
            Breakpoint last = answer!.Breakpoints[answer.Breakpoints.Count - 1];
            string when = !string.IsNullOrEmpty(last.Message) ? "changes. " + last.Message
                : access == DapDataAccessType.Read ? "is read"
                : access == DapDataAccessType.ReadWrite ? "is read or written"
                : rule == WrittenRule ? "is written" : rule ?? "changes";
            ctx.Output.WriteLine("Register stop " + RegisterStopNumber(last).ToString(System.Globalization.CultureInfo.InvariantCulture) + ": " + name + " " + when);
        }

        /// <summary>List the stops on CPU registers (DAP <c>listDataBreakpoints</c>).</summary>
        [Command("watch.reg.list", Description = "List the stops on CPU registers.", RequiresMachineThread = true)]
        public void WatchRegList(ICommandContext ctx)
        {
            if (!SendOk<ListDataBreakpointsResponseBody>(ctx, DapCommands.ListDataBreakpoints, new ListDataBreakpointsRequest(), "listDataBreakpoints", out ListDataBreakpointsResponseBody? body)) return;
            TableModel table = new TableModel("Id", "Register", "Stops when");
            int shown = 0;
            int count = body?.Breakpoints == null ? 0 : body.Breakpoints.Count;
            for (int i = 0; i < count; i++)
            {
                Breakpoint bp = body!.Breakpoints[i];
                if (!IsRegisterStop(bp)) continue;
                shown++;
                table.AddRow(
                    RegisterStopNumber(bp).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    bp.InstructionReference!.Substring(DataBreakpoint.RegisterPrefix.Length),
                    RegisterStopText(bp));
            }
            if (shown == 0)
            {
                ctx.Output.WriteLine("(no register stops)");
                return;
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Take away the stops on one register, one stop by its number, or all of them (DAP <c>setDataBreakpoints</c> with the rest of the list).</summary>
        [Command("watch.reg.clear", Description = "Take away the stops on one register, one stop by its number (--id), or all register stops. Watchpoints on memory stay.", RequiresMachineThread = true)]
        public void WatchRegClear(
            [Arg(Name = "register", Description = "The register whose stops go; all registers when left out.", Required = false)] string register,
            [Opt(Name = "id", Description = "The number watch.reg.list shows: only that stop goes.")] string id,
            ICommandContext ctx)
        {
            int number = 0;
            if (!string.IsNullOrWhiteSpace(id) && !int.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number))
            {
                ctx.Output.WriteError("watch.reg.clear: not a number: " + id);
                return;
            }
            if (!SendOk<ListDataBreakpointsResponseBody>(ctx, DapCommands.ListDataBreakpoints, new ListDataBreakpointsRequest(), "listDataBreakpoints", out ListDataBreakpointsResponseBody? body)) return;

            List<DataBreakpoint> rest = new List<DataBreakpoint>();
            int cleared = 0;
            int count = body?.Breakpoints == null ? 0 : body.Breakpoints.Count;
            for (int i = 0; i < count; i++)
            {
                Breakpoint bp = body!.Breakpoints[i];
                if (IsRegisterStop(bp)
                    && (string.IsNullOrWhiteSpace(register) || string.Equals(bp.InstructionReference!.Substring(DataBreakpoint.RegisterPrefix.Length), register.Trim(), StringComparison.OrdinalIgnoreCase))
                    && (string.IsNullOrWhiteSpace(id) || RegisterStopNumber(bp) == number))
                {
                    cleared++;
                    continue;
                }
                AddAsSent(rest, bp);
            }
            if (cleared == 0)
            {
                ctx.Output.WriteLine("No such register stop.");
                return;
            }
            if (!SendOk(ctx, DapCommands.SetDataBreakpoints, new SetDataBreakpointsRequest { Breakpoints = rest }, "setDataBreakpoints")) return;
            ctx.Output.WriteLine("Cleared " + cleared.ToString(System.Globalization.CultureInfo.InvariantCulture) + " register stop(s).");
        }

        // The server's own text says what the stop really waits for: "Register A is read".
        private static string RegisterStopText(Breakpoint bp)
        {
            int use = bp.Message == null ? -1 : bp.Message.IndexOf(" is ", StringComparison.Ordinal);
            if (use >= 0) return "it" + bp.Message!.Substring(use);
            if (bp.DataBreakpoint == null) return bp.Message ?? "";
            string? rule = NullWhenEmpty(bp.DataBreakpoint.Condition);
            return rule == null || rule == WrittenRule ? "it changes" : rule;
        }

        private static bool IsRegisterStop(Breakpoint bp)
        {
            return bp.InstructionReference != null && bp.InstructionReference.StartsWith(DataBreakpoint.RegisterPrefix, StringComparison.OrdinalIgnoreCase);
        }

        // The number to show and type: the debugger server's own number is this one plus a large
        // constant that keeps it apart from the numbers of the other break points.
        private static int RegisterStopNumber(Breakpoint bp)
        {
            int id = bp.Id ?? 0;
            return id > DataBreakpoint.RegisterNumberBase ? id - DataBreakpoint.RegisterNumberBase : id;
        }

        // The condition that asks the debugger server for every write, also of the same value.
        private const string WrittenRule = "written";

        // Turns the typed condition into the debugger server's text. The value is read here, in
        // the radix numbers are typed in, and sent as hex.
        private static bool TryMakeRegisterCondition(string? word, string? value, out string? rule, out DapDataAccessType access, out string error)
        {
            rule = null;
            access = DapDataAccessType.Write;
            error = "";
            string condition = string.IsNullOrWhiteSpace(word) ? "CHANGE" : word.Trim().ToUpperInvariant();
            string before;
            string after = "";
            switch (condition)
            {
                case "CHANGE":
                case "WRITE":
                case "READ":
                case "READWRITE":
                case "RW":
                    if (condition == "WRITE") rule = WrittenRule;
                    else if (condition == "READ") access = DapDataAccessType.Read;
                    else if (condition != "CHANGE") access = DapDataAccessType.ReadWrite;
                    if (string.IsNullOrWhiteSpace(value)) return true;
                    error = "'" + word + "' takes no value: " + value;
                    return false;
                case "=":
                case "==":
                case "VALUE": before = "== "; break;
                case "!=":
                case "<>": before = "!= "; break;
                case "<": before = "< "; break;
                case ">": before = "> "; break;
                case "<=": before = "<= "; break;
                case ">=": before = ">= "; break;
                case "BITSET": before = "& "; after = " != 0x0"; break;
                case "BITCLEAR": before = "& "; after = " == 0x0"; break;
                default:
                    error = "unknown condition '" + word + "': use change, read, write, readwrite, ==, !=, <, >, <=, >=, bitset or bitclear.";
                    return false;
            }
            if (string.IsNullOrWhiteSpace(value))
            {
                error = "'" + word + "' needs a value.";
                return false;
            }
            if (!TryParseAddr(value, out uint number))
            {
                error = "cannot read the value: " + value;
                return false;
            }
            rule = before + "0x" + number.ToString("X", System.Globalization.CultureInfo.InvariantCulture) + after;
            return true;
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
            // Hex, whatever way of showing numbers the debugger is switched to: the answer is read back here.
            EvaluateRequest ask = MakeEvaluate("PC");
            ask.Format = new ValueFormat { Hex = true };
            if (!SendOk<EvaluateResponseBody>(ctx, DapCommands.Evaluate, ask, "evaluate", out EvaluateResponseBody? body)) return false;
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
        private List<Breakpoint> ListInstructionBreakpointLines()
        {
            DapResponse r = _dap.SendRequest(new DapRequest { Command = DapCommands.ListInstructionBreakpoints, Arguments = new ListInstructionBreakpointsRequest() });
            return (r.Success ? (r.Body as ListInstructionBreakpointsResponseBody)?.Breakpoints : null) ?? new List<Breakpoint>();
        }

        // One line of the list the way it has to be sent again to stay, or null when it has no address.
        private static InstructionBreakpoint? AsSent(Breakpoint line)
        {
            if (line.InstructionBreakpoint != null) return line.InstructionBreakpoint;
            return TryParseAddr(line.InstructionReference ?? "", out uint addr) ? MakeInstructionBreakpoint(addr) : null;
        }

        // Adds one line of the data breakpoint list the way it has to be sent again to stay. An
        // adapter that does not say how gives an address and a mode only.
        private static void AddAsSent(List<DataBreakpoint> list, Breakpoint bp)
        {
            if (bp.DataBreakpoint != null)
            {
                list.Add(bp.DataBreakpoint);
                return;
            }
            if (!TryParseAddr(bp.InstructionReference ?? "", out uint exAddr)) return;
            list.Add(new DataBreakpoint
            {
                DataId = FormatAddr(exAddr),
                AccessType = ParseAccessFromMessage(bp.Message ?? ""),
            });
        }

        // The new breakpoint is the last one sent. The server refuses one it cannot set (an
        // unknown register, a condition it cannot read) and says why; the others are set.
        private static bool LastWasTaken(ICommandContext ctx, SetBreakpointsResponseBody? answer, string what = "Not set: ")
        {
            if (answer?.Breakpoints == null || answer.Breakpoints.Count == 0) return true;
            Breakpoint last = answer.Breakpoints[answer.Breakpoints.Count - 1];
            if (last.Verified) return true;
            ctx.Output.WriteError(what + (string.IsNullOrEmpty(last.Message) ? "the debugger server refused it" : last.Message));
            return false;
        }

        private static string? NullWhenEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        // Condition and hit count for a list, and for the line that says what was set.
        private static string RulesText(string? condition, string? hits)
        {
            string text = NullWhenEmpty(condition) ?? "";
            string? count = NullWhenEmpty(hits);
            if (count == null) return text;
            return text.Length == 0 ? "hits " + count : text + ", hits " + count;
        }

        private static string DescribeRules(string? condition, string? hits)
        {
            string text = RulesText(condition, hits);
            return text.Length == 0 ? "" : " when " + text;
        }

        // Without an address everything would go, which is not what a processor or a program asks for.
        private static bool IsBoundWithoutAddress(ICommandContext ctx, string processor, string program)
        {
            if (NullWhenEmpty(processor) == null && NullWhenEmpty(program) == null) return false;
            ctx.Output.WriteError("--processor and --program need --addr as well");
            return true;
        }

        // What a breakpoint is bound to besides its address, in words.
        private static string BoundText(Breakpoint bp)
        {
            string text = bp.AddressSpace switch
            {
                DapDataAddressSpace.Physical => "physical",
                DapDataAddressSpace.ISpace => "instruction space",
                DapDataAddressSpace.DSpace => "data space",
                DapDataAddressSpace.Virtual => "virtual",
                _ => "",
            };
            if (bp.Processor != null) text += (text.Length == 0 ? "" : ", ") + bp.Processor;
            if (bp.Pil >= 0) text += ", level " + bp.Pil.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (bp.Program != null) text += ", " + bp.Program;
            return text;
        }

        private static string OnText(Breakpoint bp) => bp.Enabled.HasValue ? (bp.Enabled.Value ? "on" : "off") : "";

        private static string ReachedText(Breakpoint bp) => bp.HitCount.HasValue ? bp.HitCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

        /// <summary>
        /// Fetch the authoritative data-breakpoint list via the RetroCore
        /// DAP extension — best-effort same as
        /// <see cref="ListInstructionBreakpointLines"/>.
        /// </summary>
        private List<DataBreakpoint> ListDataBreakpointsOrEmpty()
        {
            List<Breakpoint> lines = ListDataBreakpointLines();
            List<DataBreakpoint> list = new List<DataBreakpoint>(lines.Count);
            for (int i = 0; i < lines.Count; i++) AddAsSent(list, lines[i]);
            return list;
        }

        private List<Breakpoint> ListDataBreakpointLines()
        {
            DapResponse r = _dap.SendRequest(new DapRequest { Command = DapCommands.ListDataBreakpoints, Arguments = new ListDataBreakpointsRequest() });
            return (r.Success ? (r.Body as ListDataBreakpointsResponseBody)?.Breakpoints : null) ?? new List<Breakpoint>();
        }

        /// <summary>Pretty-print a breakpoint list.</summary>
        private static void RenderBreakpointTable(ICommandContext ctx, List<Breakpoint>? bps)
        {
            if (bps == null || bps.Count == 0)
            {
                ctx.Output.WriteLine("(no breakpoints)");
                return;
            }
            TableModel table = new TableModel("Id", "Address", "Bound to", "Verified", "On", "Reached", "Condition");
            for (int i = 0; i < bps.Count; i++)
            {
                Breakpoint bp = bps[i];
                table.AddRow(
                    bp.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
                    ShownAddress(bp.InstructionReference),
                    BoundText(bp),
                    bp.Verified ? "yes" : "no",
                    OnText(bp),
                    ReachedText(bp),
                    RulesText(bp.InstructionBreakpoint?.Condition, bp.InstructionBreakpoint?.HitCondition));
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Render a classic 16-bytes-per-line hex dump with ASCII side column.</summary>
        private static void RenderHexDump(ICommandContext ctx, uint startAddr, byte[] data, int bytesPerAddress)
        {
            StringBuilder line = new StringBuilder(96);
            StringBuilder ascii = new StringBuilder(16);
            for (int i = 0; i < data.Length; i += 16)
            {
                line.Clear();
                ascii.Clear();
                line.Append(Numeric.Num2Str((uint)(startAddr + (i / bytesPerAddress)), 4, false)).Append("  ");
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

        // Sixteen-bit words, eight a line, with their characters in memory order.
        private static void RenderWordDump(ICommandContext ctx, uint startAddr, byte[] data, int bytesPerAddress, bool bigEndian)
        {
            StringBuilder line = new StringBuilder(96);
            StringBuilder ascii = new StringBuilder(16);
            int width = Numeric.Num2Str((ushort)0xFFFF, 2, false).Length;
            for (int i = 0; i < data.Length; i += 16)
            {
                line.Clear();
                ascii.Clear();
                line.Append(Numeric.Num2Str((uint)(startAddr + (i / bytesPerAddress)), 4, false)).Append("  ");
                for (int at = i; at < i + 16; at += 2)
                {
                    if (at + 1 >= data.Length)
                    {
                        line.Append(' ', width + 1);
                        continue;
                    }
                    line.Append(Numeric.Num2Str(WordAt(data, at, bigEndian), 2, false).PadLeft(width)).Append(' ');
                    ascii.Append(Printable(data[at])).Append(Printable(data[at + 1]));
                }
                ctx.Output.WriteLine(line.Append(' ').Append(ascii).ToString());
            }
        }

        // mem.write lines that put back what was read.
        private static void RenderWriteLines(ICommandContext ctx, uint startAddr, byte[] data, int bytesPerAddress, bool bigEndian, bool physical, bool words)
        {
            StringBuilder line = new StringBuilder(128);
            for (int i = 0; i < data.Length; i += 16)
            {
                line.Clear();
                line.Append("mem.write ");
                if (physical) line.Append("--physical ");
                if (words) line.Append("--words ");
                line.Append(FormatAddr((uint)(startAddr + (i / bytesPerAddress))));
                for (int at = i; at < i + 16 && at < data.Length; at += words ? 2 : 1)
                {
                    // Marked as hex, so the line means the same whatever number base is set when it is run.
                    line.Append(' ').Append(words
                        ? "0x" + WordAt(data, at, bigEndian).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)
                        : data[at].ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
                }
                ctx.Output.WriteLine(line.ToString());
            }
        }

        private static ushort WordAt(byte[] data, int at, bool bigEndian)
            => bigEndian ? (ushort)((data[at] << 8) | data[at + 1]) : (ushort)((data[at + 1] << 8) | data[at]);

        private static char Printable(byte b) => b >= 0x20 && b < 0x7F ? (char)b : '.';

        // Words with blanks or commas between them, in the number base that is set.
        private static bool TryParseWords(string text, bool bigEndian, out byte[] bytes, out string bad)
        {
            string[] parts = text.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            bytes = new byte[parts.Length * 2];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!TryParseAddr(parts[i], out uint value) || value > 0xFFFF)
                {
                    bad = parts[i];
                    return false;
                }
                bytes[i * 2] = (byte)(bigEndian ? value >> 8 : value);
                bytes[(i * 2) + 1] = (byte)(bigEndian ? value : value >> 8);
            }
            bad = "";
            return parts.Length > 0;
        }

        // ── Parsing / formatting helpers ─────────────────────────────────

        /// <summary>
        /// Parse an address or numeric literal. A bare number follows <c>radix</c>, and a zero in
        /// front makes it eight-based; see <see cref="NumberText.TryParseTyped"/> for the marks.
        /// </summary>
        private static bool TryParseAddr(string s, out uint value)
        {
            value = 0;
            if (!NumberText.TryParseTyped(s, out ulong typed) || typed > uint.MaxValue) return false;
            value = (uint)typed;
            return true;
        }

        /// <summary>
        /// What stands in front of a physical address in a DAP memory reference (see
        /// <see cref="ReadMemoryRequest.MemoryReference"/>), and in <c>mem.read</c>, <c>mem.dump</c>
        /// and <c>watch.set</c>.
        /// </summary>
        private const string PhysicalPrefix = BreakpointText.PhysicalSpace;

        /// <summary>
        /// Parses the address of a memory look or a watch: as the program sees it, or physical with <c>phys:</c> in front.
        /// </summary>
        /// <param name="s">The text typed.</param>
        /// <param name="value">The address.</param>
        /// <param name="physical">True when it is a physical address.</param>
        /// <returns>True when the text is an address.</returns>
        private static bool TryParseMemoryAddr(string s, out uint value, out bool physical)
        {
            physical = s.StartsWith(PhysicalPrefix, StringComparison.OrdinalIgnoreCase);
            return TryParseAddr(physical ? s.Substring(PhysicalPrefix.Length) : s, out value);
        }

        /// <summary>Canonical wire-format for a DAP address reference.</summary>
        private static string FormatAddr(uint addr) => "0x" + addr.ToString("X", System.Globalization.CultureInfo.InvariantCulture);

        // An address the debugger sent ("0x41", "phys:0x41", always in hex) in the number base the
        // user has chosen, so that it can be typed back in. Anything else is shown as it came.
        private static string ShownAddress(string? reference)
        {
            if (reference == null) return "";
            if (Numeric.currentNumericPresentation == Numeric.NumericPresentation.Hex) return reference;
            BreakpointText.FindAddress(reference, out int start, out int end);
            if (end - start < 2 || string.CompareOrdinal(reference, start, "0x", 0, 2) != 0
                || !uint.TryParse(reference.AsSpan(start + 2, end - start - 2), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out uint address))
            {
                return reference;
            }
            return string.Concat(reference.AsSpan(0, start), Numeric.Num2Str(address, 4, true), reference.AsSpan(end));
        }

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
