//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>Per-handler tests for inspection commands (threads, stackTrace, scopes, variables, setVariable, evaluate, exceptionInfo).</summary>
    [TestFixture]
    public class InspectionHandlerTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
            _machine.MockCpu.CpuRegisters.A = 0x42;
            _machine.MockCpu.CpuRegisters.B = 0x80;
            _machine.MockCpu.CpuRegisters.C = 0xFF;
            _machine.MockCpu.CpuRegisters.SP = 0xFFFE;
            _machine.MockCpu.CpuRegisters.PC = 0x1234;

            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        // ── threads ──────────────────────────────────────────────────────
        [Test]
        public void Threads_ReturnsExactlyOneThreadWithId1()
        {
            ThreadsResponseBody body = _client.Threads();
            Assert.That(body.Threads, Has.Count.EqualTo(1));
            Assert.That(body.Threads[0].Id, Is.EqualTo(1));
            Assert.That(body.Threads[0].Name, Is.Not.Empty);
        }

        // ── stackTrace ───────────────────────────────────────────────────
        [Test]
        public void StackTrace_EmptyCallStack_ReturnsCurrentPcOnly()
        {
            StackTraceResponseBody body = _client.StackTrace();
            Assert.That(body.StackFrames, Has.Count.EqualTo(1));
            Assert.That(body.StackFrames[0].Id, Is.EqualTo(0));
        }

        [Test]
        public void StackTrace_WithCallStack_ReturnsCurrentPlusTrackedFrames()
        {
            ((ICallStackTracker)_session).OnCall(0x100, 0x200, 0x103);
            ((ICallStackTracker)_session).OnCall(0x200, 0x300, 0x203);
            ((ICallStackTracker)_session).OnCall(0x300, 0x400, 0x303);

            StackTraceResponseBody body = _client.StackTrace();
            Assert.That(body.StackFrames, Has.Count.EqualTo(4));
            Assert.That(body.TotalFrames, Is.EqualTo(4));
        }

        [Test]
        public void StackTrace_SymbolOffsetBeyond64KB_RendersRawHex()
        {
            // RenderFrameName caps the rendered symbol offset at 64 KB.
            // Beyond that, the "nearest preceding" lookup is misleading
            // (e.g. a PROM PC resolving to "_Syslimit+huge_offset") so we
            // fall through to raw hex. Validate by populating a small
            // symbol table with one symbol at 0x1000 and asking for a PC
            // 128 KB above it.
            RetroCore.Debugger.Symbols.MutableSymbolProvider mp =
                new RetroCore.Debugger.Symbols.MutableSymbolProvider();
            mp.Add(0x1000u, "near_symbol");
            _machine.MockCpu.SymbolProvider = mp;

            // PC = 0x21000 (128 KB above near_symbol) — should NOT annotate.
            _machine.MockCpu.CpuRegisters.PC = 0x21000;
            StackTraceResponseBody body = _client.StackTrace();
            Assert.That(body.StackFrames, Has.Count.EqualTo(1));
            Assert.That(body.StackFrames[0].Name, Does.Not.Contain("near_symbol"),
                "PC 128 KB beyond nearest symbol should fall through to raw hex.");
            Assert.That(body.StackFrames[0].Name, Does.Contain("0x21000"));

            // PC = 0x1008 (8 bytes inside near_symbol) — SHOULD annotate.
            _machine.MockCpu.CpuRegisters.PC = 0x1008;
            body = _client.StackTrace();
            Assert.That(body.StackFrames[0].Name, Does.Contain("near_symbol+0x8"));
        }

        [Test]
        public void Disassemble_AnAddressWithTwoNames_ShowsBoth_AndOneNamePastIt()
        {
            RetroCore.Debugger.Symbols.MutableSymbolProvider mp =
                new RetroCore.Debugger.Symbols.MutableSymbolProvider();
            mp.Add(0x0200u, "ALIAS");
            mp.Add(0x0200u, "MAIN");
            _machine.MockCpu.SymbolProvider = mp;

            DisassembleResponseBody body = _client.Disassemble("0x200", instructionCount: 2);
            Assert.That(body.Instructions[0].Symbol, Is.EqualTo("MAIN, ALIAS"));
            Assert.That(body.Instructions[1].Symbol, Is.EqualTo("MAIN+0x1"));
        }

        // ── scopes ───────────────────────────────────────────────────────
        [Test]
        public void Scopes_ReturnsRegistersScope()
        {
            ScopesResponseBody body = _client.Scopes(frameId: 0);
            Assert.That(body.Scopes, Has.Count.GreaterThan(0));
            Assert.That(body.Scopes[0].Name, Is.EqualTo("Registers"));
            Assert.That(body.Scopes[0].VariablesReference, Is.GreaterThan(0));
        }

        // ── variables ────────────────────────────────────────────────────
        [Test]
        public void Variables_RegistersScope_ReturnsPopulatedRegisterList()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            VariablesResponseBody vars = _client.Variables(scopes.Scopes[0].VariablesReference);

            Assert.That(vars.Variables.Count, Is.GreaterThanOrEqualTo(4));
            // We set A=0x42 above — look for it in the returned list.
            bool foundA = false;
            for (int i = 0; i < vars.Variables.Count; i++)
            {
                if (vars.Variables[i].Name == "A")
                {
                    foundA = true;
                    Assert.That(vars.Variables[i].Value, Is.EqualTo("0x42"));
                }
            }
            Assert.That(foundA, Is.True, "Register 'A' not present in variables response");
        }

        // ── memory-spaces scope (Sun-3 / MMU machines) ───────────────────
        [Test]
        public void Scopes_OmitsMemorySpacesScope_OnFlatMachine()
        {
            // MockMachine's bus has MemorySpaces == null by default.
            ScopesResponseBody body = _client.Scopes(frameId: 0);
            for (int i = 0; i < body.Scopes.Count; i++)
            {
                Assert.That(body.Scopes[i].Name, Is.Not.EqualTo("Memory Spaces"),
                    "Flat machines must not expose a Memory Spaces scope.");
            }
        }

        [Test]
        public void Scopes_IncludesMemorySpacesScope_WhenBusHasSpaces()
        {
            // Wire a stub: two named spaces, one with a single device.
            RetroCore.Abstractions.IMemorySpace[] spaces = new[]
            {
                (RetroCore.Abstractions.IMemorySpace)new FakeMemorySpace(0, "Control", System.Array.Empty<RetroCore.Abstractions.Chips.IMemoryDevice>()),
                new FakeMemorySpace(1, "OBIO", new RetroCore.Abstractions.Chips.IMemoryDevice[] { new FakeMemoryDevice("NCR5380", 0xFE0000, 0xFE0007) }),
            };
            _machine.Bus.MemorySpacesStub = spaces;

            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            int memorySpacesRef = 0;
            for (int i = 0; i < scopes.Scopes.Count; i++)
            {
                if (scopes.Scopes[i].Name == "Memory Spaces") memorySpacesRef = scopes.Scopes[i].VariablesReference;
            }
            Assert.That(memorySpacesRef, Is.GreaterThan(0), "MMU machines must expose a Memory Spaces scope.");

            VariablesResponseBody spaceVars = _client.Variables(memorySpacesRef);
            Assert.That(spaceVars.Variables.Count, Is.EqualTo(2));
            Assert.That(spaceVars.Variables[0].Name, Is.EqualTo("Control"));
            Assert.That(spaceVars.Variables[1].Name, Is.EqualTo("OBIO"));

            // Expand OBIO → its single device.
            int obioRef = spaceVars.Variables[1].VariablesReference;
            Assert.That(obioRef, Is.GreaterThan(0));
            VariablesResponseBody deviceVars = _client.Variables(obioRef);
            Assert.That(deviceVars.Variables.Count, Is.EqualTo(1));
            Assert.That(deviceVars.Variables[0].Name, Is.EqualTo("NCR5380"));
            Assert.That(deviceVars.Variables[0].Value, Does.Contain("0xFE0000"));
        }

        // ── the "Memory" view ───────────────────────────────────────────────
        private static RetroCore.Abstractions.MemoryRegionInfo Region(string name, uint start, uint end, string? space = null)
        {
            return new RetroCore.Abstractions.MemoryRegionInfo(name, start, end, RetroCore.Abstractions.MemoryRegionKind.Ram,
                isReadOnly: false, isEnabled: true, backingBytes: (long)end - start + 1, spaceName: space);
        }

        private int MemoryViewReference()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            for (int i = 0; i < scopes.Scopes.Count; i++)
            {
                if (scopes.Scopes[i].Name == "Memory") return scopes.Scopes[i].VariablesReference;
            }
            return 0;
        }

        [Test]
        public void TheMemoryView_ShowsTheSize_UpToTheHighestAddressWithMemory()
        {
            // 32 KB of RAM at the bottom and 8 KB of ROM at the top of 64 KB, a hole between.
            _machine.Bus.MemoryRegionsStub.Add(Region("ROM", 0xE000, 0xFFFF));
            _machine.Bus.MemoryRegionsStub.Add(Region("RAM", 0x0000, 0x7FFF));

            int reference = MemoryViewReference();
            Assert.That(reference, Is.GreaterThan(0), "no Memory view");
            VariablesResponseBody vars = _client.Variables(reference);

            Assert.That(vars.Variables.Count, Is.EqualTo(1));
            Assert.That(vars.Variables[0].Name, Is.EqualTo("Memory"));
            Assert.That(vars.Variables[0].Value, Is.EqualTo("Size: 65536 bytes"));
            Assert.That(vars.Variables[0].Type, Is.EqualTo("memory"));
            Assert.That(vars.Variables[0].VariablesReference, Is.EqualTo(0));
        }

        [Test]
        public void TheMemoryView_CountsARegionThatEndsAtTheLastAddressOf32Bits()
        {
            _machine.Bus.MemoryRegionsStub.Add(Region("ROM", 0xFFFF0000, 0xFFFFFFFF));

            VariablesResponseBody vars = _client.Variables(MemoryViewReference());

            Assert.That(vars.Variables[0].Value, Is.EqualTo("Size: 4294967296 bytes"));
        }

        [Test]
        public void TheMemoryView_DoesNotCountMemoryInsideANamedSpace()
        {
            _machine.Bus.MemoryRegionsStub.Add(Region("RAM", 0x0000, 0x0FFF));
            _machine.Bus.MemoryRegionsStub.Add(Region("Card", 0xFE0000, 0xFE0007, space: "OBIO"));

            VariablesResponseBody vars = _client.Variables(MemoryViewReference());

            Assert.That(vars.Variables[0].Value, Is.EqualTo("Size: 4096 bytes"));
        }

        [Test]
        public void ThereIsNoMemoryView_WhenTheBusItselfHoldsNoMemory()
        {
            _machine.Bus.MemoryRegionsStub.Add(Region("Card", 0xFE0000, 0xFE0007, space: "OBIO"));

            Assert.That(MemoryViewReference(), Is.EqualTo(0));
        }

        private sealed class FakeMemorySpace : RetroCore.Abstractions.IMemorySpace
        {
            private readonly RetroCore.Abstractions.Chips.IMemoryDevice[] _devices;
            public FakeMemorySpace(int index, string name, RetroCore.Abstractions.Chips.IMemoryDevice[] devices)
            {
                Index = index; Name = name; _devices = devices;
            }
            public int Index { get; }
            public string Name { get; }
            public System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Chips.IMemoryDevice> GetDevices() => _devices;
            public bool IsAddressMapped(uint address) => false;
        }

        private sealed class FakeMemoryDevice : RetroCore.Abstractions.Chips.IMemoryDevice
        {
            public FakeMemoryDevice(string name, uint start, uint end)
            {
                Name = name; StartAddress = start; EndAddress = end;
            }
            public string Name { get; }
            public string ChipType => "Fake";
            public uint StartAddress { get; }
            public uint EndAddress { get; }
            public uint Size => EndAddress - StartAddress + 1;
            public ushort MemoryType { get => 0; set { } }
            public bool IsEnabled { get => true; set { } }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address) => 0;

            public byte PeekByte(uint address) => ReadByte(address);
            public void WriteByte(uint address, byte value) { }
            public void Reset() { }
        }

        [Test]
        public void Variables_UnknownReference_ReturnsEmptyList()
        {
            VariablesResponseBody vars = _client.Variables(variablesReference: 99999);
            Assert.That(vars.Variables, Is.Empty);
        }

        // ── setVariable ──────────────────────────────────────────────────
        [Test]
        public void SetVariable_HexLiteral_WritesRegister()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            int vref = scopes.Scopes[0].VariablesReference;
            _client.SetVariable(vref, "A", "0xAB");
            Assert.That(_machine.MockCpu.CpuRegisters.A, Is.EqualTo(0xAB));
        }

        /// <summary>
        /// The list shows the register as X1, so that is the name a client sends back.
        /// </summary>
        [Test]
        public void SetVariable_ByTheShownName_WritesTheRegisterBehindIt()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            int vref = scopes.Scopes[0].VariablesReference;
            _client.SetVariable(vref, "X1", "0x1234");
            Assert.That(_machine.MockCpu.CpuRegisters.FirstIndex, Is.EqualTo(0x1234));
        }

        [Test]
        public void SetVariable_DecimalLiteral_WritesRegister()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            int vref = scopes.Scopes[0].VariablesReference;
            _client.SetVariable(vref, "B", "255");
            Assert.That(_machine.MockCpu.CpuRegisters.B, Is.EqualTo(255));
        }

        [Test]
        public void SetVariable_UnknownRegister_Fails()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            int vref = scopes.Scopes[0].VariablesReference;
            var resp = _client.SendRequest(Protocol.Constants.DapCommands.SetVariable, new Protocol.Requests.SetVariableRequest
            {
                VariablesReference = vref,
                Name = "NOPE",
                Value = "0x00",
            });
            Assert.That(resp.Success, Is.False);
        }

        [Test]
        public void SetVariable_BadValue_Fails()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            int vref = scopes.Scopes[0].VariablesReference;
            var resp = _client.SendRequest(Protocol.Constants.DapCommands.SetVariable, new Protocol.Requests.SetVariableRequest
            {
                VariablesReference = vref,
                Name = "A",
                Value = "not-a-number",
            });
            Assert.That(resp.Success, Is.False);
        }

        // ── evaluate ─────────────────────────────────────────────────────
        [Test]
        public void Evaluate_RegisterName_ReturnsFormattedValue()
        {
            EvaluateResponseBody body = _client.Evaluate("A");
            Assert.That(body.Result, Is.EqualTo("0x42"));
        }

        [Test]
        public void Evaluate_HexLiteral_ReturnsSameValue()
        {
            EvaluateResponseBody body = _client.Evaluate("0x1234");
            Assert.That(body.Result, Is.EqualTo("0x1234"));
        }

        [Test]
        public void Evaluate_InWatchContext_Succeeds()
        {
            EvaluateResponseBody body = _client.Evaluate("A", context: DapEvaluationContext.Watch);
            Assert.That(body.Result, Is.EqualTo("0x42"));
        }

        [Test]
        public void Evaluate_UnknownExpression_Fails()
        {
            var resp = _client.SendRequest(Protocol.Constants.DapCommands.Evaluate, new Protocol.Requests.EvaluateRequest
            {
                Expression = "NotARegister",
                Context = DapEvaluationContext.Repl,
            });
            Assert.That(resp.Success, Is.False);
        }

        [Test]
        public void Evaluate_MemoryInSquareBrackets_GivesWhatStandsThere()
        {
            _machine.Bus.WriteMemory(0x2000, 0x5A);

            EvaluateResponseBody body = _client.Evaluate("[0x2000]");

            Assert.That(body.Result, Is.EqualTo("0x5A"));
        }

        [Test]
        public void Evaluate_ASum_IsWorkedOut()
        {
            // A is 0x42 in this fixture.
            Assert.That(_client.Evaluate("A + 1").Result, Is.EqualTo("0x43"));
            Assert.That(_client.Evaluate("(A & 0xF0) == 0x40").Result, Is.EqualTo("0x1"));
            Assert.That(_client.Evaluate("1 - 2").Result, Is.EqualTo("-1"));
        }

        [Test]
        public void Evaluate_AnExpressionThatCannotBeWorkedOut_FailsAndSaysWhy()
        {
            var resp = _client.SendRequest(Protocol.Constants.DapCommands.Evaluate, new Protocol.Requests.EvaluateRequest
            {
                Expression = "A / 0",
                Context = DapEvaluationContext.Repl,
            });

            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("Division by zero"));
        }

        // ── exceptionInfo ────────────────────────────────────────────────
        [Test]
        public void ExceptionInfo_ReportsLastStopReason()
        {
            _machine.MockCpu.TriggerStop(RetroCore.CPU.Base.StopMode.CRASHED, "illegal opcode");
            ExceptionInfoResponseBody body = _client.ExceptionInfo();
            Assert.That(body.Description, Does.Contain("illegal opcode"));
            Assert.That(body.BreakMode, Is.EqualTo(ExceptionBreakMode.Always));
        }
    }
}

