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
using RetroCore.Common;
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

        [TestCase("cpu.step 5", 5)]
        [TestCase("s 10", 10)]
        [TestCase("cpu.step 0", 0)]
        [TestCase("cpu.step many", 0)]
        public void Step_WithACount_StepsThatManyInstructions(string line, int steps)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText(line, ctx);

            Assert.That(sink.CountFor(DapCommands.StepIn), Is.EqualTo(steps));
        }

        [TestCase("cpu.reset", 0)]
        [TestCase("cpu.reset --run", 1)]
        public void Reset_RunsOnOnlyWhenAsked(string line, int continues)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText(line, ctx);

            Assert.That(sink.CountFor(DapCommands.Restart), Is.EqualTo(1));
            Assert.That(sink.CountFor(DapCommands.Continue), Is.EqualTo(continues));
        }

        [Test]
        public void Continue_SendsContinueRequest()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            d.InvokeText("cpu.continue", ctx);

            Assert.That(sink.CountFor(DapCommands.Continue), Is.EqualTo(1));
        }

        // "Run <address>" of the older debugger starts at that address. The address used to be
        // dropped, and the machine went on from where it stood.
        [TestCase("run 0x1000")]
        [TestCase("RUN 0x1000")]
        [TestCase("cpu.continue 0x1000")]
        [TestCase("g 0x1000")]
        public void Continue_WithAnAddress_MovesTheProgramCounterThere_ThenContinues(string line)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();

            d.InvokeText(line, ctx);

            Assert.That(sink.Requests, Has.Count.EqualTo(2));
            Assert.That(sink.Requests[0].Command, Is.EqualTo(DapCommands.Goto));
            GotoRequest go = (GotoRequest)sink.Requests[0].Arguments!;
            Assert.That(go.TargetId, Is.EqualTo(0x1000));
            Assert.That(go.ThreadId, Is.EqualTo(1));
            Assert.That(sink.Requests[1].Command, Is.EqualTo(DapCommands.Continue));
        }

        [Test]
        public void Continue_WithoutAnAddress_SendsNoGoto()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();

            d.InvokeText("run", ctx);

            Assert.That(sink.CountFor(DapCommands.Goto), Is.EqualTo(0));
            Assert.That(sink.CountFor(DapCommands.Continue), Is.EqualTo(1));
        }

        [Test]
        public void Continue_WithAnAddressThatIsNoNumber_IsAnError_AndSendsNothing()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();

            d.InvokeText("run somewhere", ctx);

            Assert.That(sink.Requests, Is.Empty);
            Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { "Cannot parse address: somewhere" }));
        }

        [Test]
        public void Continue_WhenTheProgramCounterCannotBeMoved_DoesNotContinue()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.Goto] = _ => new DapResponse { Success = false, Message = "no such address" };

            d.InvokeText("run 0x1000", ctx);

            Assert.That(sink.CountFor(DapCommands.Continue), Is.EqualTo(0));
            Assert.That(string.Join("\n", ctx.Sink.Errors), Does.Contain("no such address"));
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
                        new Variable { Name = "PC", Value = "0x1234", Type = "16-bit", Description = "Program Counter" },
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
            Assert.That(ctx.Sink.Tables[0].Cell(0, 3), Is.EqualTo("Program Counter"));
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

        // On a machine whose addresses are words, 16 bytes are 8 addresses.
        [TestCase(null, "00001010")]
        [TestCase(2, "00001008")]
        public void MemDump_TheSecondLine_HasTheAddressOfItsFirstByte(int? bytesPerAddress, string second)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            AnswerRead(sink, new byte[32], bytesPerAddress, bigEndian: true);

            d.InvokeText("mem.dump 0x1000 --count=32", ctx);

            Assert.That(ctx.Sink.Lines[1].Replace("0x", ""), Does.StartWith(second));
        }

        [TestCase(true, "1234 5678 ")]
        [TestCase(false, "3412 7856 ")]
        public void MemDump_Words_ReadsTheBytesInTheMachinesOrder(bool bigEndian, string shown)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            AnswerRead(sink, new byte[] { 0x12, 0x34, 0x56, 0x78 }, null, bigEndian);

            d.InvokeText("mem.dump 0x1000 --words --count=2 --physical", ctx);

            Assert.That(ctx.Sink.Lines[0].Replace("0x", ""), Does.Contain(shown).And.EndsWith(".4Vx"));
            ReadMemoryRequest args = (ReadMemoryRequest)sink.FirstFor(DapCommands.ReadMemory)!.Arguments!;
            Assert.That(args.Count, Is.EqualTo(4), "two words");
            Assert.That(args.MemoryReference, Is.EqualTo("phys:0x1000"));
        }

        // A bare number follows radix; a zero in front is eight-based on every machine.
        [TestCase("hex", "100", "0x100")]
        [TestCase("hex", "100000", "0x100000")]
        [TestCase("hex", "0400", "0x100")]
        [TestCase("dec", "0400", "0x100")]
        [TestCase("oct", "400", "0x100")]
        public void MemDump_ReadsABareNumberInTheBaseOfRadix(string radix, string typed, string asked)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            AnswerRead(sink, new byte[] { 1, 2, 3, 4 }, null, false);
            Numeric.NumericPresentation before = Numeric.currentNumericPresentation;
            try
            {
                d.InvokeText("radix " + radix, ctx);
                d.InvokeText("mem.dump " + typed + " --count=4", ctx);
            }
            finally
            {
                Numeric.currentNumericPresentation = before;
            }

            ReadMemoryRequest args = (ReadMemoryRequest)sink.FirstFor(DapCommands.ReadMemory)!.Arguments!;
            Assert.That(args.MemoryReference, Is.EqualTo(asked));
        }

        [Test]
        public void MemDump_BytesThatCannotBeRead_AreTold_AndNeverMadeIntoWriteLines()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ReadMemory] = _ => new DapResponse
            {
                Success = true,
                Body = new ReadMemoryResponseBody { Address = "0x1000", Data = Convert.ToBase64String(new byte[16]), UnreadableBytes = 6 }
            };

            d.InvokeText("mem.dump 0x1000 --count=16", ctx);

            Assert.That(ctx.Sink.Lines[0], Is.EqualTo("6 of 16 bytes could not be read; they are shown as 0."));
            Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(2));

            d.InvokeText("mem.dump 0x1000 --count=16 --as write", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(2), "no mem.write line");
        }

        [Test]
        public void MemDump_AsAnotherForm_IsAnError()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();

            d.InvokeText("mem.dump 0x1000 --as deposit", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(sink.FirstFor(DapCommands.ReadMemory), Is.Null);
        }

        [TestCase("mem.write 0x1000 0A FF 01")]
        [TestCase("mem.write 0x1000 \"0A FF 01\"")]
        public void MemWrite_BytesWithBlanks_NeedNoQuotes(string line)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.WriteMemory] = _ => new DapResponse { Success = true, Body = new WriteMemoryResponseBody { BytesWritten = 3 } };

            d.InvokeText(line, ctx);

            WriteMemoryRequest args = (WriteMemoryRequest)sink.FirstFor(DapCommands.WriteMemory)!.Arguments!;
            Assert.That(Convert.FromBase64String(args.Data ?? ""), Is.EqualTo(new byte[] { 0x0A, 0xFF, 0x01 }));
        }

        [Test]
        public void MemWrite_AWordThatIsTooLarge_IsAnError_AndNothingIsWritten()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            AnswerRead(sink, new byte[2], null, bigEndian: false);

            d.InvokeText("mem.write --words 0x1000 0x1234 0x12345", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("0x12345"));
            Assert.That(sink.FirstFor(DapCommands.WriteMemory), Is.Null);
        }

        private static void AnswerRead(FakeDapSink sink, byte[] data, int? bytesPerAddress, bool bigEndian)
            => sink.Handlers[DapCommands.ReadMemory] = _ => new DapResponse
            {
                Success = true,
                Body = new ReadMemoryResponseBody { Address = "0x1000", Data = Convert.ToBase64String(data), BytesPerAddress = bytesPerAddress, BigEndian = bigEndian }
            };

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
        public void Disasm_WithAFile_WritesTheLinesThereAndNotToTheScreen()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.Disassemble] = _ => new DapResponse
            {
                Success = true,
                Body = new DisassembleResponseBody
                {
                    Instructions = new List<DisassembledInstruction>
                    {
                        new DisassembledInstruction { Address = "0x8000", InstructionBytes = "A9 01", Instruction = "LDA #$01" },
                        new DisassembledInstruction { Address = "0x8002", InstructionBytes = "60", Instruction = "RTS" }
                    }
                }
            };
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "disasm-" + System.Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                d.InvokeText("cpu.disasm --addr=0x8000 --count=1000 --file=" + file, ctx);

                string[] lines = System.IO.File.ReadAllLines(file);
                Assert.That(lines, Has.Length.EqualTo(2));
                Assert.That(lines[1], Does.StartWith("0x8002").And.Contain("60").And.EndWith("RTS"));
                Assert.That(ctx.Sink.Tables, Is.Empty);
                DisassembleRequest args = (DisassembleRequest)sink.FirstFor(DapCommands.Disassemble)!.Arguments!;
                Assert.That(args.InstructionCount, Is.EqualTo(1000), "a file is not held to the screen's 256");
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }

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

        // A breakpoint on a source line is the editor's: it is in the list of its file, not in the list of
        // addresses. Clearing all empties that list too; clearing one address says where it was set.
        [TestCase("break.clear", 1, "Cleared 1 breakpoint(s).")]
        [TestCase("break.clear --addr=0xA000", 0, "is on a line of border.s and was set in an editor")]
        public void BreakClear_OfABreakpointOnASourceLine(string line, int listsEmptied, string says)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            bool emptied = false;
            sink.Handlers[DapCommands.ListInstructionBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListInstructionBreakpointsResponseBody
                {
                    Breakpoints = emptied ? new List<Breakpoint>() : new List<Breakpoint>
                    {
                        new Breakpoint { Id = 1, InstructionReference = "0xA000", Verified = true, Source = new Source { Name = "border.s", Path = "/p/border.s" } },
                    }
                }
            };
            sink.Handlers[DapCommands.SetInstructionBreakpoints] = _ => new DapResponse { Success = true };
            sink.Handlers[DapCommands.SetBreakpoints] = _ => { emptied = true; return new DapResponse { Success = true }; };

            d.InvokeText(line, ctx);

            Assert.That(emptied ? 1 : 0, Is.EqualTo(listsEmptied));
            Assert.That(string.Join("\n", ctx.Sink.Lines) + string.Join("\n", ctx.Sink.Errors), Does.Contain(says));
        }

        // The older debugger's "BP <address> CLEAR" and "BP <address> <description>" are not the
        // layout of this command (Ronny, 2026-12-28): the line is refused, and no break point is set.
        [TestCase("bp 0xA000 CLEAR", "'break.set' takes 1 word; 'CLEAR' is one too many")]
        [TestCase("break.set 0xA000 startup", "'break.set' takes 1 word; 'startup' is one too many")]
        public void BreakSet_WithASecondWord_IsRefused(string line, string message)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetInstructionBreakpoints] = _ => new DapResponse { Success = true };

            ICommandResult result = d.InvokeText(line, ctx);

            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain(message));
            Assert.That(sink.CountFor(DapCommands.SetInstructionBreakpoints), Is.EqualTo(0));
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

        // The lists show an address in the number base the user has chosen.
        [TestCase("oct", "0x41", "101")]
        [TestCase("oct", "phys:0x41", "phys:101")]
        [TestCase("dec", "0x41", "65")]
        [TestCase("hex", "0x41", "0x41")]
        [TestCase("oct", "reg:A", "reg:A")]
        public void BreakList_ShowsTheAddressInTheChosenBase(string radix, string sent, string shown)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ListInstructionBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListInstructionBreakpointsResponseBody
                {
                    Breakpoints = new List<Breakpoint> { new Breakpoint { Id = 1, InstructionReference = sent, Verified = true } }
                }
            };
            Numeric.NumericPresentation before = Numeric.currentNumericPresentation;
            try
            {
                d.InvokeText("radix " + radix, ctx);
                d.InvokeText("break.list", ctx);

                Assert.That(ctx.Sink.Tables[0].Cell(0, 1), Is.EqualTo(shown));
            }
            finally
            {
                Numeric.currentNumericPresentation = before;
            }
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

        // A B at the end means eight-based, but where a bare number is hex the B is a digit.
        [TestCase("oct", "1234B", "0x29C")]
        [TestCase("dec", "1234b", "0x29C")]
        [TestCase("oct", "0x1B", "0x1B")]
        [TestCase("hex", "12B", "0x12B")]
        public void AnAddress_EndingInB_IsEightBased(string radix, string typed, string sent)
        {
            Numeric.NumericPresentation before = Numeric.currentNumericPresentation;
            try
            {
                (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
                sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse { Success = true };
                d.InvokeText(radix, ctx);
                d.InvokeText("watch.set " + typed, ctx);

                SetDataBreakpointsRequest args = (SetDataBreakpointsRequest)sink.FirstFor(DapCommands.SetDataBreakpoints)!.Arguments!;
                Assert.That(args.Breakpoints![0].DataId, Is.EqualTo(sent));
            }
            finally
            {
                Numeric.currentNumericPresentation = before;
            }
        }

        /// <summary>
        /// <c>phys:</c> in front of the address goes on to the debugger: a breakpoint on the address on the bus.
        /// </summary>
        [Test]
        public void WatchSet_PhysicalPrefix_IsPassedOn()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ListDataBreakpoints] = _ => new DapResponse { Success = true, Body = new ListDataBreakpointsResponseBody() };
            sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("watch.set phys:0xC000 --mode=write", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            SetDataBreakpointsRequest args = (SetDataBreakpointsRequest)sink.FirstFor(DapCommands.SetDataBreakpoints)!.Arguments!;
            Assert.That(args.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(args.Breakpoints![0].DataId, Is.EqualTo("phys:0xC000"));
            Assert.That(ctx.Sink.Lines, Has.Some.Contains("phys:"));
        }

        /// <summary>
        /// A watch on memory and one on the I/O port with the same number are two different ones.
        /// </summary>
        [TestCase("io:0x1C0", "0x1C0")]
        [TestCase("0x1C0", "io:0x1C0")]
        public void WatchClear_TakesTheOneOnTheIoPort_OrTheOneInMemory(string cleared, string stays)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.ListDataBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListDataBreakpointsResponseBody
                {
                    Breakpoints =
                    {
                        new Breakpoint { DataBreakpoint = new DataBreakpoint { DataId = "0x1C0" } },
                        new Breakpoint { DataBreakpoint = new DataBreakpoint { DataId = "io:0x1C0" } },
                    },
                },
            };
            sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("watch.clear --addr " + cleared, ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            SetDataBreakpointsRequest args = (SetDataBreakpointsRequest)sink.FirstFor(DapCommands.SetDataBreakpoints)!.Arguments!;
            Assert.That(args.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(args.Breakpoints![0].DataId, Is.EqualTo(stays));
        }

        /// <summary>
        /// The request replaces the whole list, so the earlier ones go with it exactly as the debugger gave them.
        /// </summary>
        [Test]
        public void WatchSet_SendsTheEarlierOnesUnchanged()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            DataBreakpoint physical = new DataBreakpoint
            {
                DataId = "0x2000..0x20FF",
                AccessType = RetroCore.Debugger.Dap.Protocol.Enums.DapDataAccessType.Read,
                AddressSpace = RetroCore.Debugger.Dap.Protocol.Enums.DapDataAddressSpace.Physical,
            };
            DataBreakpoint register = new DataBreakpoint { DataId = "reg:A", Condition = "== 0x42" };
            sink.Handlers[DapCommands.ListDataBreakpoints] = _ => new DapResponse
            {
                Success = true,
                Body = new ListDataBreakpointsResponseBody
                {
                    Breakpoints = { new Breakpoint { DataBreakpoint = physical }, new Breakpoint { DataBreakpoint = register } },
                },
            };
            sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("watch.set 0xC000", ctx);

            SetDataBreakpointsRequest args = (SetDataBreakpointsRequest)sink.FirstFor(DapCommands.SetDataBreakpoints)!.Arguments!;
            Assert.That(args.Breakpoints, Has.Count.EqualTo(3));
            Assert.That(args.Breakpoints![0], Is.SameAs(physical));
            Assert.That(args.Breakpoints[1], Is.SameAs(register));
            Assert.That(args.Breakpoints[2].DataId, Is.EqualTo("0xC000"));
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

        [TestCase("0xC000", "0xD000")]
        [TestCase("0xD000", "0xC000")]
        [TestCase("0xE000", null)]
        public void WatchClear_WithAnAddress_KeepsTheOthers(string address, string? left)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            ListDataBreakpointsResponseBody watches = new ListDataBreakpointsResponseBody();
            watches.Breakpoints.Add(new Breakpoint { Id = 1, InstructionReference = "0xC000" });
            watches.Breakpoints.Add(new Breakpoint { Id = 2, InstructionReference = "0xD000" });
            sink.Handlers[DapCommands.ListDataBreakpoints] = _ => new DapResponse { Success = true, Body = watches };
            sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("watch.clear --addr " + address, ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetDataBreakpoints);
            if (left == null) { Assert.That(req, Is.Null); return; }
            SetDataBreakpointsRequest args = (SetDataBreakpointsRequest)req!.Arguments!;
            Assert.That(args.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(args.Breakpoints![0].DataId, Is.EqualTo(left));
        }

        /// <summary>
        /// A watch on a physical address goes away with its number alone too; with <c>phys:</c> in front
        /// only the physical one goes.
        /// </summary>
        [TestCase("0xC000", new[] { "0xD000" })]
        [TestCase("phys:0xC000", new[] { "0xC000", "0xD000" })]
        public void WatchClear_APhysicalAddress(string address, string[] left)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            ListDataBreakpointsResponseBody watches = new ListDataBreakpointsResponseBody();
            watches.Breakpoints.Add(new Breakpoint { Id = 1, DataBreakpoint = new DataBreakpoint { DataId = "0xC000" } });
            watches.Breakpoints.Add(new Breakpoint { Id = 2, DataBreakpoint = new DataBreakpoint { DataId = "phys:0xC000" } });
            watches.Breakpoints.Add(new Breakpoint { Id = 3, DataBreakpoint = new DataBreakpoint { DataId = "0xD000" } });
            sink.Handlers[DapCommands.ListDataBreakpoints] = _ => new DapResponse { Success = true, Body = watches };
            sink.Handlers[DapCommands.SetDataBreakpoints] = _ => new DapResponse { Success = true };

            d.InvokeText("watch.clear --addr " + address, ctx);

            SetDataBreakpointsRequest args = (SetDataBreakpointsRequest)sink.FirstFor(DapCommands.SetDataBreakpoints)!.Arguments!;
            Assert.That(args.Breakpoints, Has.Count.EqualTo(left.Length));
            for (int i = 0; i < left.Length; i++)
            {
                Assert.That(args.Breakpoints![i].DataId, Is.EqualTo(left[i]));
            }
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

        // ── dap.history / dap.stats ────────────────────────────────────────

        private static GetServerHistoryResponseBody TwoHistoryLines()
        {
            GetServerHistoryResponseBody body = new GetServerHistoryResponseBody
            {
                TotalEntries = 6, MatchingEntries = 4, RequestCount = 3, ResponseCount = 3, EventCount = 0,
                SuccessfulResponses = 2, FailedResponses = 1, AverageResponseTimeMs = 1.26,
            };
            body.Entries.Add(new ServerHistoryLine { Timestamp = "2026-12-28T01:02:03.0040000Z", Kind = "request", Command = "goto", RequestSeq = 9 });
            body.Entries.Add(new ServerHistoryLine { Timestamp = "2026-12-28T01:02:03.0050000Z", Kind = "response", Command = "goto", RequestSeq = 9, Success = false, Message = "no such line", DurationMs = 1.26 });
            return body;
        }

        [Test]
        public void DapHistory_AsksForTheLast20Lines_AndShowsThemWithTheSums()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.GetServerHistory] = _ => new DapResponse { Success = true, Body = TwoHistoryLines() };

            d.InvokeText("dap.history", ctx);

            GetServerHistoryRequest args = (GetServerHistoryRequest)sink.FirstFor(DapCommands.GetServerHistory)!.Arguments!;
            Assert.That(args.MaxEntries, Is.EqualTo(20));
            Assert.That(args.Filter, Is.Null);
            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(ctx.Sink.Lines[0], Is.EqualTo("Total: 6 | Req: 3 | Resp: 3 | Events: 0"));
            Assert.That(ctx.Sink.Lines[1], Is.EqualTo("Success: 2 | Failed: 1 | Avg Response: 1.3ms"));
            Assert.That(ctx.Sink.Lines[2], Is.EqualTo("Showing 2 of 4 (held: 6)"));
            Assert.That(ctx.Sink.Tables.Count, Is.EqualTo(1));
            Assert.That(ctx.Sink.Tables[0].RowCount, Is.EqualTo(2));
            Assert.That(ctx.Sink.Tables[0].Cell(1, 2), Is.EqualTo("goto"));
            Assert.That(ctx.Sink.Tables[0].Cell(1, 3), Is.EqualTo("FAIL"));
            Assert.That(ctx.Sink.Tables[0].Cell(1, 4), Is.EqualTo("1.3"));
            Assert.That(ctx.Sink.Tables[0].Cell(1, 5), Is.EqualTo("no such line"));
            Assert.That(ctx.Sink.Tables[0].Cell(0, 3), Is.EqualTo(""), "a request has no status");
        }

        [Test]
        public void DapHistory_PassesTheCountAndTheFilterOn()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.GetServerHistory] = _ => new DapResponse { Success = true, Body = TwoHistoryLines() };

            d.InvokeText("dap.history --count=50 --filter=goto", ctx);

            GetServerHistoryRequest args = (GetServerHistoryRequest)sink.FirstFor(DapCommands.GetServerHistory)!.Arguments!;
            Assert.That(args.MaxEntries, Is.EqualTo(50));
            Assert.That(args.Filter, Is.EqualTo("goto"));
        }

        [Test]
        public void DapHistory_UnderItsOldName_IsTheSameCommand()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.GetServerHistory] = _ => new DapResponse { Success = true, Body = TwoHistoryLines() };

            d.InvokeText("daplist", ctx);

            Assert.That(sink.CountFor(DapCommands.GetServerHistory), Is.EqualTo(1));
        }

        [Test]
        public void DapHistory_WithNothingHeld_SaysSo()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.GetServerHistory] = _ => new DapResponse { Success = true, Body = new GetServerHistoryResponseBody() };

            d.InvokeText("dap.history", ctx);

            Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { "(no requests yet)" }));
            Assert.That(ctx.Sink.Tables, Is.Empty);
        }

        [Test]
        public void DapStats_ShowsThePort_TheClients_AndTheLastMessages()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            GetServerStatisticsResponseBody body = new GetServerStatisticsResponseBody
            {
                ServerPort = 4712, ServerStartedAt = "2026-12-28T01:00:00.0000000Z",
                TotalConnections = 2, ActiveConnections = 1, TotalBytesReceived = 300, TotalBytesSent = 900,
            };
            body.Connections.Add(new ServerConnectionLine
            {
                ClientAddress = "127.0.0.1", ClientPort = 50123, ConnectedAt = "2026-12-28T01:00:05.0000000Z",
                BytesReceived = 300, BytesSent = 900, RequestsReceived = 4, ResponsesSent = 4, EventsSent = 2,
            });
            body.RecentMessages.Add(new ServerMessageLine { Timestamp = "2026-12-28T01:00:06.0000000Z", Direction = "sent", Kind = "response", Command = "goto", Bytes = 77, Success = false });
            sink.Handlers[DapCommands.GetServerStatistics] = _ => new DapResponse { Success = true, Body = body };

            d.InvokeText("dap.stats", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(ctx.Sink.Lines[0], Is.EqualTo("Listening on:      Port 4712"));
            Assert.That(ctx.Sink.Lines[2], Is.EqualTo("Total connections: 2 (1 now)"));
            Assert.That(ctx.Sink.Lines[3], Is.EqualTo("Bytes received:    300"));
            Assert.That(ctx.Sink.Lines[4], Is.EqualTo("Bytes sent:        900"));
            Assert.That(ctx.Sink.Tables.Count, Is.EqualTo(2));
            Assert.That(ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("127.0.0.1:50123"));
            Assert.That(ctx.Sink.Tables[0].Cell(0, 3), Is.EqualTo("300"));
            Assert.That(ctx.Sink.Tables[0].Cell(0, 4), Is.EqualTo("900"));
            Assert.That(ctx.Sink.Tables[0].Cell(0, 7), Is.EqualTo("2"));
            Assert.That(ctx.Sink.Tables[1].Cell(0, 3), Is.EqualTo("goto"));
            Assert.That(ctx.Sink.Tables[1].Cell(0, 4), Is.EqualTo("77"));
            Assert.That(ctx.Sink.Tables[1].Cell(0, 5), Is.EqualTo("ERROR"));
        }

        // "DapStat" is the older debugger's name for the same list.
        [TestCase("dap.stats")]
        [TestCase("DapStat")]
        public void DapStats_WithoutATcpPort_SaysSo(string line)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.GetServerStatistics] = _ => new DapResponse { Success = true, Body = new GetServerStatisticsResponseBody() };

            d.InvokeText(line, ctx);

            Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { "The debugger server has no TCP port open." }));
        }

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

        // The older set-up files write the size of the trace ring as a plain word: "trace on d100"
        // (d = a ten-based number). A word the command did not take used to be dropped, so the
        // ring came out as 1024.
        [TestCase("trace on d100", 100)]
        [TestCase("trace.on 4096", 4096)]
        [TestCase("trace.on --ring=0x100", 256)]
        [TestCase("trace on 0x20", 32)]
        [TestCase("trace.on d50", 50)]
        [TestCase("trace on", 1024)]
        [TestCase("trace on d100 --ring=64", 64)]
        public void TraceOn_TakesTheRingSizeAsAPlainWord(string line, int expectedRing)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTracing] = _ => new DapResponse
            {
                Success = true,
                Body = new SetCpuTracingResponseBody { Enabled = true, RingEnabled = true, RingCapacity = expectedRing }
            };

            d.InvokeText(line, ctx);

            DapRequest? req = sink.FirstFor(DapCommands.SetCpuTracing);
            Assert.That(req, Is.Not.Null);
            SetCpuTracingRequest args = (SetCpuTracingRequest)req!.Arguments!;
            Assert.That(args.Enabled, Is.True);
            Assert.That(args.RingCapacity, Is.EqualTo(expectedRing));
        }

        [Test]
        public void TraceOn_WithARingSizeThatIsNoNumber_IsAnError_AndSendsNothing()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();

            d.InvokeText("trace on many", ctx);

            Assert.That(sink.CountFor(DapCommands.SetCpuTracing), Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { "Cannot parse the trace ring size: many" }));
        }

        // A count that could not be read used to be taken as the default, without a word.
        [TestCase("trace.on --ring=many", "Cannot parse --ring: many")]
        [TestCase("trace --count=many", "Cannot parse --count: many")]
        [TestCase("mem.read 0x100 --count=many", "Cannot parse --count: many")]
        [TestCase("mem.dump 0x100 --count=many", "Cannot parse --count: many")]
        [TestCase("disasm --addr=0x100 --count=many", "Cannot parse --count: many")]
        [TestCase("dap.history --count=many", "Cannot parse --count: many")]
        public void ACountThatIsNoNumber_IsAnError_AndSendsNothing(string line, string expected)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();

            d.InvokeText(line, ctx);

            Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { expected }));
            Assert.That(sink.Requests, Is.Empty);
        }

        // "trace file <name> [append]" / "trace file off" / "trace file" of the older debugger:
        // the file the CPU writes every trace line to.
        [TestCase("trace file out.txt", "out.txt", false, "Enabled trace file output to: out.txt")]
        [TestCase("trace.file out.txt", "out.txt", false, "Enabled trace file output to: out.txt")]
        [TestCase("trace file out.txt append", "out.txt", true, "Enabled trace file output to: out.txt (append)")]
        [TestCase("TRACE FILE out.txt APPEND", "out.txt", true, "Enabled trace file output to: out.txt (append)")]
        [TestCase("trace file \"my trace.txt\"", "my trace.txt", false, "Enabled trace file output to: my trace.txt")]
        public void TraceFile_WithAName_AsksForThatFile(string line, string expectedPath, bool expectedAppend, string expectedText)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTraceFile] = r => new DapResponse
            {
                Success = true,
                Body = new SetCpuTraceFileResponseBody { Enabled = true, Path = ((SetCpuTraceFileRequest)r.Arguments!).Path }
            };

            d.InvokeText(line, ctx);

            Assert.That(sink.CountFor(DapCommands.SetCpuTraceFile), Is.EqualTo(1));
            SetCpuTraceFileRequest args = (SetCpuTraceFileRequest)sink.FirstFor(DapCommands.SetCpuTraceFile)!.Arguments!;
            Assert.That(args.Path, Is.EqualTo(expectedPath));
            Assert.That(args.Append == true, Is.EqualTo(expectedAppend));
            Assert.That(args.Close == true, Is.False);
            Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { expectedText }));
        }

        [TestCase("trace file off")]
        [TestCase("trace file OFF")]
        public void TraceFile_Off_AsksToCloseTheFile(string line)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTraceFile] = _ => new DapResponse { Success = true, Body = new SetCpuTraceFileResponseBody() };

            d.InvokeText(line, ctx);

            SetCpuTraceFileRequest args = (SetCpuTraceFileRequest)sink.FirstFor(DapCommands.SetCpuTraceFile)!.Arguments!;
            Assert.That(args.Close, Is.True);
            Assert.That(args.Path, Is.Null);
            Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { "Disabled trace file output" }));
        }

        [TestCase(true, "run.trc", "Trace file: enabled (run.trc)")]
        [TestCase(false, null, "Trace file: disabled")]
        public void TraceFile_WithNoWord_OnlyTellsHowThingsStand(bool enabled, string? path, string expected)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTraceFile] = _ => new DapResponse
            {
                Success = true,
                Body = new SetCpuTraceFileResponseBody { Enabled = enabled, Path = path }
            };

            d.InvokeText("trace file", ctx);

            SetCpuTraceFileRequest args = (SetCpuTraceFileRequest)sink.FirstFor(DapCommands.SetCpuTraceFile)!.Arguments!;
            Assert.That(args.Path, Is.Null);
            Assert.That(args.Close == true, Is.False);
            Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { expected }));
        }

        [Test]
        public void TraceFile_WithAWordAfterTheNameThatIsNotAppend_IsAnError_AndSendsNothing()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();

            d.InvokeText("trace file out.txt sideways", ctx);

            Assert.That(sink.CountFor(DapCommands.SetCpuTraceFile), Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { "trace.file: the word after the file name can only be 'append', not 'sideways'" }));
        }

        [Test]
        public void TraceFile_WhenTheFileCannotBeOpened_ShowsTheServersReason_AndDoesNotSayEnabled()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.SetCpuTraceFile] = _ => new DapResponse { Success = false, Message = "setCpuTraceFile: cannot open 'x:\\no\\out.txt': no such folder" };

            d.InvokeText("trace file x:\\no\\out.txt", ctx);

            Assert.That(string.Join("\n", ctx.Sink.Errors), Does.Contain("no such folder"));
            Assert.That(ctx.Sink.Lines, Is.Empty);
        }

        // "trace 20" of the older debugger lists the last 20 instructions.
        [TestCase("trace d20", 20)]
        [TestCase("trace 20", 20)]
        [TestCase("trace 0x10", 16)]
        [TestCase("trace", 0)]
        [TestCase("trace d20 --count=5", 5)]
        public void Trace_TakesTheNumberOfLinesAsAPlainWord(string line, int expectedCount)
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();
            sink.Handlers[DapCommands.GetCpuTraceRing] = _ => new DapResponse
            {
                Success = true,
                Body = new GetCpuTraceRingResponseBody { RingCapacity = 16, Entries = new List<TraceRingEntry>() }
            };

            d.InvokeText(line, ctx);

            DapRequest? req = sink.FirstFor(DapCommands.GetCpuTraceRing);
            Assert.That(req, Is.Not.Null);
            Assert.That(((GetCpuTraceRingRequest)req!.Arguments!).MaxEntries, Is.EqualTo(expectedCount));
        }

        [Test]
        public void Trace_WithANumberOfLinesThatIsNoNumber_IsAnError_AndSendsNothing()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeDapSink sink) = Setup();

            d.InvokeText("trace many", ctx);

            Assert.That(sink.CountFor(DapCommands.GetCpuTraceRing), Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { "Cannot parse the number of trace lines: many" }));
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
