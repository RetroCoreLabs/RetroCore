//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    [TestFixture]
    public sealed class DebugCommandModuleTests
    {
        private static (CommandDispatcher, RecordingContext, FakeDapSink) Setup()
        {
            FakeDapSink sink = new FakeDapSink();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new DebugCommandModule(sink));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx, sink);
        }

        // ── Execution control ────────────────────────────────────────────

        [Test]
        public void Step_SendsStepInRequest_WithThreadId1()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("cpu.step", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.StepIn);
            Assert.That(req, Is.Not.Null);
            StepInRequest args = (StepInRequest)req!.Arguments!;
            Assert.That(args.ThreadId, Is.EqualTo(1));
        }

        [Test]
        public void Continue_SendsContinueRequest()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("cpu.continue", ctx);

            Assert.That(sink.CountFor(DapCommands.Continue), Is.EqualTo(1));
        }

        [Test]
        public void Pause_SendsPauseRequest()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("cpu.pause", ctx);

            Assert.That(sink.CountFor(DapCommands.Pause), Is.EqualTo(1));
        }

        [Test]
        public void Next_SendsNextRequest()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("cpu.next", ctx);

            Assert.That(sink.CountFor(DapCommands.Next), Is.EqualTo(1));
        }

        [Test]
        public void StepOut_SendsStepOutRequest()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("cpu.stepout", ctx);

            Assert.That(sink.CountFor(DapCommands.StepOut), Is.EqualTo(1));
        }

        [Test]
        public void Reset_SendsRestartRequest()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("cpu.reset", ctx);

            Assert.That(sink.CountFor(DapCommands.Restart), Is.EqualTo(1));
        }

        [Test]
        public void Stack_SendsStackTraceRequest_RendersFramesTable()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.StackTrace] = _ => new DapResponse
            {
                Success = true,
                Body = new StackTraceResponseBody
                {
                    StackFrames = new List<StackFrame>
                    {
                        new StackFrame { Id = 0, Name = "0x1000", InstructionPointerReference = "0x1000" },
                        new StackFrame { Id = 1, Name = "0x0FF0", InstructionPointerReference = "0x0FF0" },
                    },
                }
            };
            d.InvokeText("cpu.stack", ctx);

            Assert.That(sink.CountFor(DapCommands.StackTrace), Is.EqualTo(1));
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
        }

        // ── Aliases ──────────────────────────────────────────────────────

        [Test]
        public void Alias_s_RoutesToStepIn()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("s", ctx);
            Assert.That(sink.CountFor(DapCommands.StepIn), Is.EqualTo(1));
        }

        [Test]
        public void Alias_c_RoutesToContinue()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("c", ctx);
            Assert.That(sink.CountFor(DapCommands.Continue), Is.EqualTo(1));
        }

        [Test]
        public void Alias_regs_RoutesToCpuRegs()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.Scopes] = _ => new DapResponse
            {
                Success = true,
                Body = new ScopesResponseBody
                {
                    Scopes = new List<Scope> { new Scope { Name = "Registers", VariablesReference = 1 } }
                }
            };
            sink.Handlers[DapCommands.Variables] = _ => new DapResponse
            {
                Success = true,
                Body = new VariablesResponseBody { Variables = new List<Variable> { new Variable { Name = "PC", Value = "0x1234" } } }
            };
            d.InvokeText("regs", ctx);
            Assert.That(sink.CountFor(DapCommands.Scopes), Is.EqualTo(1));
            Assert.That(sink.CountFor(DapCommands.Variables), Is.EqualTo(1));
        }

        // ── Registers ────────────────────────────────────────────────────

        [Test]
        public void Regs_SendsScopesThenVariables_ForRegistersScope()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.Scopes] = _ => new DapResponse
            {
                Success = true,
                Body = new ScopesResponseBody
                {
                    Scopes = new List<Scope>
                    {
                        new Scope { Name = "Registers", VariablesReference = 42 }
                    }
                }
            };
            sink.Handlers[DapCommands.Variables] = _ => new DapResponse
            {
                Success = true,
                Body = new VariablesResponseBody
                {
                    Variables = new List<Variable>
                    {
                        new Variable { Name = "PC", Value = "0x1234", Type = "16-bit" },
                        new Variable { Name = "A",  Value = "0xAA",   Type = "8-bit" },
                    }
                }
            };

            d.InvokeText("cpu.regs", ctx);

            Assert.That(sink.CountFor(DapCommands.Scopes), Is.EqualTo(1));
            DapRequest? varReq = sink.FirstFor(DapCommands.Variables);
            Assert.That(varReq, Is.Not.Null);
            VariablesRequest args = (VariablesRequest)varReq!.Arguments!;
            Assert.That(args.VariablesReference, Is.EqualTo(42), "Must use the ref the server reported.");
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
        }

        [Test]
        public void RegSet_SendsSetVariable_WithParsedName()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.Scopes] = _ => new DapResponse
            {
                Success = true,
                Body = new ScopesResponseBody { Scopes = new List<Scope> { new Scope { Name = "Registers", VariablesReference = 1 } } }
            };
            sink.Handlers[DapCommands.SetVariable] = _ => new DapResponse
            {
                Success = true,
                Body = new SetVariableResponseBody { Value = "0xAA" }
            };

            d.InvokeText("cpu.reg.set A 0xAA", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetVariable);
            Assert.That(req, Is.Not.Null);
            SetVariableRequest args = (SetVariableRequest)req!.Arguments!;
            Assert.That(args.Name, Is.EqualTo("A"));
            Assert.That(args.Value, Is.EqualTo("0xAA"));
            Assert.That(args.VariablesReference, Is.EqualTo(1));
        }

        [Test]
        public void Reg_SendsEvaluate_WithRegisterName()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.Evaluate] = _ => new DapResponse
            {
                Success = true,
                Body = new EvaluateResponseBody { Result = "0x1234", Type = "16-bit" }
            };
            d.InvokeText("cpu.reg PC", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.Evaluate);
            Assert.That(req, Is.Not.Null);
            EvaluateRequest args = (EvaluateRequest)req!.Arguments!;
            Assert.That(args.Expression, Is.EqualTo("PC"));
        }

        // ── Memory ───────────────────────────────────────────────────────

        [Test]
        public void MemRead_SendsReadMemoryRequest_WithParsedAddress()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ReadMemory] = _ => new DapResponse
            {
                Success = true,
                Body = new ReadMemoryResponseBody
                {
                    Address = "0x8000",
                    Data = Convert.ToBase64String(new byte[] { 0x01, 0x02, 0x03 })
                }
            };

            d.InvokeText("mem.read 0x8000 --count=3", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.ReadMemory);
            Assert.That(req, Is.Not.Null);
            ReadMemoryRequest args = (ReadMemoryRequest)req!.Arguments!;
            Assert.That(args.MemoryReference, Is.EqualTo("0x8000"));
            Assert.That(args.Count, Is.EqualTo(3));
        }

        /// <summary>
        /// <c>phys:</c> in front of the address goes on to the debugger, for both commands.
        /// </summary>
        /// <param name="command">The command.</param>
        [TestCase("mem.read")]
        [TestCase("mem.dump")]
        public void MemLook_PhysicalPrefix_IsPassedOn(string command)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ReadMemory] = _ => new DapResponse
            {
                Success = true,
                Body = new ReadMemoryResponseBody { Address = "0x8000", Data = "" }
            };

            d.InvokeText(command + " phys:0x8000 --count=3", ctx);

            ReadMemoryRequest args = (ReadMemoryRequest)sink.FirstFor(DapCommands.ReadMemory)!.Arguments!;
            Assert.That(args.MemoryReference, Is.EqualTo("phys:0x8000"));
        }

        [Test]
        public void MemDump_FormatsResponseAsHexAndAscii()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            byte[] payload = new byte[] { 0x48, 0x69, 0x21, 0x00 }; // "Hi!."
            sink.Handlers[DapCommands.ReadMemory] = _ => new DapResponse
            {
                Success = true,
                Body = new ReadMemoryResponseBody { Address = "0x0", Data = Convert.ToBase64String(payload) }
            };

            d.InvokeText("mem.dump 0x0 --count=4", ctx);

            string joined = string.Join("\n", ctx.Sink.Lines);
            Assert.That(joined, Does.Contain("48 69 21 00"));
            Assert.That(joined, Does.Contain("Hi!."));
        }

        [Test]
        public void MemWrite_SendsWriteMemoryRequest_WithBase64Payload()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.WriteMemory] = _ => new DapResponse
            {
                Success = true,
                Body = new WriteMemoryResponseBody { BytesWritten = 3 }
            };

            d.InvokeText("mem.write 0x1000 0AFF01", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.WriteMemory);
            Assert.That(req, Is.Not.Null);
            WriteMemoryRequest args = (WriteMemoryRequest)req!.Arguments!;
            Assert.That(args.MemoryReference, Is.EqualTo("0x1000"));
            byte[] decoded = Convert.FromBase64String(args.Data ?? "");
            Assert.That(decoded, Is.EqualTo(new byte[] { 0x0A, 0xFF, 0x01 }));
        }

        // ── Disassembly ──────────────────────────────────────────────────

        [Test]
        public void Disasm_SendsDisassembleRequest_WithAddrAndCount()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.Disassemble] = _ => new DapResponse
            {
                Success = true,
                Body = new DisassembleResponseBody
                {
                    Instructions = new List<DisassembledInstruction>
                    {
                        new DisassembledInstruction { Address = "0x8000", InstructionBytes = "A9 01", Instruction = "LDA #$01" }
                    }
                }
            };

            d.InvokeText("cpu.disasm --addr=0x8000 --count=1", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.Disassemble);
            Assert.That(req, Is.Not.Null);
            DisassembleRequest args = (DisassembleRequest)req!.Arguments!;
            Assert.That(args.MemoryReference, Is.EqualTo("0x8000"));
            Assert.That(args.InstructionCount, Is.EqualTo(1));
        }

        // ── Breakpoints ──────────────────────────────────────────────────

        [Test]
        public void BreakSet_SendsSetInstructionBreakpoints_WithAccumulatedList()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            // First break.set: list extension returns empty → setInstructionBreakpoints with one bp.
            sink.Handlers[DapCommands.ListInstructionBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListInstructionBreakpointsResponseBody()
            };
            sink.Handlers[DapCommands.SetInstructionBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("break.set 0xA000", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetInstructionBreakpoints);
            Assert.That(req, Is.Not.Null);
            SetInstructionBreakpointsRequest args = (SetInstructionBreakpointsRequest)req!.Arguments!;
            Assert.That(args.Breakpoints, Is.Not.Null);
            Assert.That(args.Breakpoints!, Has.Count.EqualTo(1));
            Assert.That(args.Breakpoints![0].InstructionReference, Is.EqualTo("0xA000"));
        }

        [Test]
        public void BreakClear_WithAddr_RemovesOnlyMatching()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ListInstructionBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListInstructionBreakpointsResponseBody
                {
                    Breakpoints = new List<Breakpoint>
                    {
                        new Breakpoint { Id = 1, InstructionReference = "0xA000", Verified = true },
                        new Breakpoint { Id = 2, InstructionReference = "0xB000", Verified = true },
                    }
                }
            };
            sink.Handlers[DapCommands.SetInstructionBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("break.clear --addr=0xA000", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetInstructionBreakpoints);
            Assert.That(req, Is.Not.Null);
            SetInstructionBreakpointsRequest args = (SetInstructionBreakpointsRequest)req!.Arguments!;
            Assert.That(args.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(args.Breakpoints![0].InstructionReference, Is.EqualTo("0xB000"));
        }

        [Test]
        public void BreakClear_WithoutAddr_SendsEmptyList()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ListInstructionBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListInstructionBreakpointsResponseBody
                {
                    Breakpoints = new List<Breakpoint> { new Breakpoint { InstructionReference = "0xA000", Verified = true } }
                }
            };
            sink.Handlers[DapCommands.SetInstructionBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("break.clear", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetInstructionBreakpoints);
            Assert.That(req, Is.Not.Null);
            SetInstructionBreakpointsRequest args = (SetInstructionBreakpointsRequest)req!.Arguments!;
            Assert.That(args.Breakpoints, Is.Not.Null);
            Assert.That(args.Breakpoints!, Has.Count.EqualTo(0));
        }

        [Test]
        public void BreakList_ReturnsClientSideMirror()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ListInstructionBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListInstructionBreakpointsResponseBody
                {
                    Breakpoints = new List<Breakpoint>
                    {
                        new Breakpoint { Id = 1, InstructionReference = "0xA000", Verified = true }
                    }
                }
            };
            d.InvokeText("break.list", ctx);

            Assert.That(sink.CountFor(DapCommands.ListInstructionBreakpoints), Is.EqualTo(1));
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
        }

        // ── Watchpoints ──────────────────────────────────────────────────

        [Test]
        public void WatchSet_SendsSetDataBreakpoints_WithDefaultReadWrite()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ListDataBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListDataBreakpointsResponseBody()
            };
            sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("watch.set 0xC000", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetDataBreakpoints);
            Assert.That(req, Is.Not.Null);
            SetDataBreakpointsRequest args = (SetDataBreakpointsRequest)req!.Arguments!;
            Assert.That(args.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(args.Breakpoints![0].DataId, Is.EqualTo("0xC000"));
            Assert.That(args.Breakpoints![0].AccessType, Is.EqualTo(RetroCore.Debugger.Dap.Protocol.Enums.DapDataAccessType.ReadWrite));
        }

        /// <summary>
        /// A watchpoint the debugger refuses is an error with its reason, and not "Watch set".
        /// </summary>
        [Test]
        public void WatchSet_ThatIsRefused_IsAnError()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ListDataBreakpoints] = _ => new DapResponse { Success = true, Body = new ListDataBreakpointsResponseBody() };
            sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new SetBreakpointsResponseBody
                {
                    Breakpoints = new List<Breakpoint> { new Breakpoint { Verified = false, Message = "the reason" } },
                },
            };

            d.InvokeText("watch.set 0xC000", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("the reason"));
            Assert.That(ctx.Sink.Lines, Has.None.Contains("Watch set"));
        }

        [Test]
        public void WatchClear_SendsEmptyList()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("watch.clear", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetDataBreakpoints);
            Assert.That(req, Is.Not.Null);
            SetDataBreakpointsRequest args = (SetDataBreakpointsRequest)req!.Arguments!;
            Assert.That(args.Breakpoints, Has.Count.EqualTo(0));
        }

        // ── Evaluate / inspection ────────────────────────────────────────

        [Test]
        public void Eval_SendsEvaluateRequest_EchoesResult()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.Evaluate] = _ => new DapResponse
            {
                Success = true,
                Body = new EvaluateResponseBody { Result = "42" }
            };

            d.InvokeText("eval 0x2A", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.Evaluate);
            Assert.That(req, Is.Not.Null);
            EvaluateRequest args = (EvaluateRequest)req!.Arguments!;
            Assert.That(args.Expression, Is.EqualTo("0x2A"));
        }

        // ── Tracing ──────────────────────────────────────────────────────

        [Test]
        public void TraceOn_SendsSetCpuTracing_WithEnabledTrue()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTracing] = _ => new DapResponse
            {
                Success = true,
                Body = new SetCpuTracingResponseBody { Enabled = true, RingEnabled = true, RingCapacity = 1024 }
            };

            d.InvokeText("trace.on --ring=1024", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetCpuTracing);
            Assert.That(req, Is.Not.Null);
            SetCpuTracingRequest args = (SetCpuTracingRequest)req!.Arguments!;
            Assert.That(args.Enabled, Is.True);
            Assert.That(args.RingCapacity, Is.EqualTo(1024));
        }

        [Test]
        public void TraceOn_WithPc_SetsPcFilter()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTracing] = _ => new DapResponse
            {
                Success = true,
                Body = new SetCpuTracingResponseBody { Enabled = true, RingEnabled = true, RingCapacity = 1024, PcFilter = 0x1234 }
            };

            d.InvokeText("trace.on --ring=1024 --pc=0x1234", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetCpuTracing);
            Assert.That(req, Is.Not.Null);
            SetCpuTracingRequest args = (SetCpuTracingRequest)req!.Arguments!;
            Assert.That(args.Enabled, Is.True);
            Assert.That(args.PcFilter, Is.EqualTo(0x1234u));
        }

        [Test]
        public void TraceFilter_WithAddr_SetsPcFilter_LeavesEnabledAndRingUntouched()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTracing] = _ => new DapResponse
            {
                Success = true,
                Body = new SetCpuTracingResponseBody { PcFilter = 0x2000 }
            };

            d.InvokeText("trace.filter 0x2000", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetCpuTracing);
            Assert.That(req, Is.Not.Null);
            SetCpuTracingRequest args = (SetCpuTracingRequest)req!.Arguments!;
            Assert.That(args.PcFilter, Is.EqualTo(0x2000u));
            Assert.That(args.Enabled, Is.Null, "trace.filter must not change the enabled state");
            Assert.That(args.RingCapacity, Is.Null, "trace.filter must not resize the ring");
        }

        [Test]
        public void TraceFilter_NoArg_ClearsPcFilter()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTracing] = _ => new DapResponse
            {
                Success = true,
                Body = new SetCpuTracingResponseBody { PcFilter = null }
            };

            d.InvokeText("trace.filter", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetCpuTracing);
            Assert.That(req, Is.Not.Null);
            SetCpuTracingRequest args = (SetCpuTracingRequest)req!.Arguments!;
            Assert.That(args.PcFilter, Is.Null);
        }

        [Test]
        public void TraceOff_SendsSetCpuTracing_WithEnabledFalse()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("trace.off", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetCpuTracing);
            Assert.That(req, Is.Not.Null);
            SetCpuTracingRequest args = (SetCpuTracingRequest)req!.Arguments!;
            Assert.That(args.Enabled, Is.False);
        }

        [Test]
        public void Trace_SendsGetCpuTraceRing_RendersEntries()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.GetCpuTraceRing] = _ => new DapResponse
            {
                Success = true,
                Body = new GetCpuTraceRingResponseBody
                {
                    RingCapacity = 16,
                    Entries = new List<TraceRingEntry>
                    {
                        new TraceRingEntry { Pc = 0x1000, Text = "0x1000 LDA #$01" }
                    }
                }
            };

            d.InvokeText("trace", ctx);

            Assert.That(sink.CountFor(DapCommands.GetCpuTraceRing), Is.EqualTo(1));
            string joined = string.Join("\n", ctx.Sink.Lines);
            Assert.That(joined, Does.Contain("LDA #$01"));
        }

        // ── Local commands ───────────────────────────────────────────────

        [Test]
        public void Radix_Hex_SetsNumericPresentation_DoesNotCallDap()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            var original = RetroCore.Common.Numeric.currentNumericPresentation;
            try
            {
                d.InvokeText("radix dec", ctx);
                Assert.That(RetroCore.Common.Numeric.currentNumericPresentation,
                    Is.EqualTo(RetroCore.Common.Numeric.NumericPresentation.Decimal));

                d.InvokeText("radix hex", ctx);
                Assert.That(RetroCore.Common.Numeric.currentNumericPresentation,
                    Is.EqualTo(RetroCore.Common.Numeric.NumericPresentation.Hex));

                Assert.That(sink.Requests, Is.Empty, "radix is host-local — must not call DAP.");
            }
            finally
            {
                RetroCore.Common.Numeric.currentNumericPresentation = original;
            }
        }

        [Test]
        public void Radix_BareHexAlias_ChangesPresentation()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            var original = RetroCore.Common.Numeric.currentNumericPresentation;
            try
            {
                RetroCore.Common.Numeric.currentNumericPresentation =
                    RetroCore.Common.Numeric.NumericPresentation.Decimal;

                d.InvokeText("hex", ctx);

                Assert.That(RetroCore.Common.Numeric.currentNumericPresentation,
                    Is.EqualTo(RetroCore.Common.Numeric.NumericPresentation.Hex));
                Assert.That(sink.Requests, Is.Empty);
            }
            finally
            {
                RetroCore.Common.Numeric.currentNumericPresentation = original;
            }
        }

        // ── Error / unsupported paths ────────────────────────────────────

        [Test]
        public void DapFailure_IsWrittenAsError_NoException()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Default = new DapResponse { Success = false, Message = "no machine" };

            d.InvokeText("cpu.step", ctx);

            Assert.That(ctx.Sink.Errors, Is.Not.Empty);
            Assert.That(string.Join("\n", ctx.Sink.Errors), Does.Contain("no machine"));
        }

        [Test]
        public void UnsupportedCommand_WritesClearError_DoesNotFallback()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.GetCpuTraceRing] = _ => new DapResponse
            {
                Success = false,
                Message = "Command not supported: getCpuTraceRing"
            };

            d.InvokeText("trace", ctx);

            Assert.That(ctx.Sink.Errors, Is.Not.Empty);
            string allErrors = string.Join("\n", ctx.Sink.Errors);
            Assert.That(allErrors, Does.Contain("Command not supported"));
        }

        [Test]
        public void MemRead_ParsesDollarPrefixHex()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ReadMemory] = _ => new DapResponse
            {
                Success = true,
                Body = new ReadMemoryResponseBody { Address = "0xC000", Data = "" }
            };

            d.InvokeText("mem.read $C000 --count=1", ctx);

            DapRequest? req = sink.FirstFor(DapCommands.ReadMemory);
            Assert.That(req, Is.Not.Null);
            ReadMemoryRequest args = (ReadMemoryRequest)req!.Arguments!;
            Assert.That(args.MemoryReference, Is.EqualTo("0xC000"));
        }
    }
}
