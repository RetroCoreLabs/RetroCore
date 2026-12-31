//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using RetroCore.Debugger.Symbols;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>Per-handler tests for the breakpoint commands.</summary>
    [TestFixture]
    public class BreakpointHandlerTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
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

        // ── setInstructionBreakpoints ────────────────────────────────────
        [Test]
        public void SetInstructionBreakpoints_SingleAddress_Verified()
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "0x100" });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(body.Breakpoints[0].Verified, Is.True);
            Assert.That(_session.Breakpoints.Contains(0x100), Is.True);
        }

        [Test]
        public void SetInstructionBreakpoints_MultipleAddresses_AllVerified()
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "0x100" },
                new InstructionBreakpoint { InstructionReference = "0x200" },
                new InstructionBreakpoint { InstructionReference = "0x300" });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(3));
            Assert.That(_session.Breakpoints.Contains(0x100), Is.True);
            Assert.That(_session.Breakpoints.Contains(0x200), Is.True);
            Assert.That(_session.Breakpoints.Contains(0x300), Is.True);
        }

        [Test]
        public void SetInstructionBreakpoints_ReplacesExistingSet_NotAdditive()
        {
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x100" });
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x200" });
            Assert.That(_session.Breakpoints.Contains(0x100), Is.False);
            Assert.That(_session.Breakpoints.Contains(0x200), Is.True);
        }

        [Test]
        public void SetInstructionBreakpoints_MalformedReference_ReturnsUnverified()
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "not-a-hex-number" });
            Assert.That(body.Breakpoints[0].Verified, Is.False);
            Assert.That(body.Breakpoints[0].Message, Does.Contain("Unparseable"));
        }

        [Test]
        public void SetInstructionBreakpoints_EmptyList_ClearsAll()
        {
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x100" });
            _client.SetInstructionBreakpoints();
            Assert.That(_session.Breakpoints.HasAny, Is.False);
        }

        [Test]
        public void SetInstructionBreakpoints_WithOffset_AppliedToFinalAddress()
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "0x100", Offset = 0x10 });
            Assert.That(body.Breakpoints[0].Verified, Is.True);
            Assert.That(_session.Breakpoints.Contains(0x110), Is.True);
        }

        [Test]
        public void SetInstructionBreakpoints_AssignsUniqueIds()
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "0x100" },
                new InstructionBreakpoint { InstructionReference = "0x200" });
            Assert.That(body.Breakpoints[0].Id, Is.Not.EqualTo(body.Breakpoints[1].Id));
            Assert.That(body.Breakpoints[0].Id, Is.Not.Null);
        }

        // ── setBreakpoints / setFunctionBreakpoints / setExceptionBreakpoints ──
        [Test]
        public void SetBreakpoints_EmptyInBaseImpl_ReturnsSuccess()
        {
            var resp = _client.SendRequest(DapCommands.SetBreakpoints, new SetBreakpointsRequest
            {
                Source = new Source { Name = "main.c", Path = "/tmp/main.c" }
            });
            Assert.That(resp.Success, Is.True);
        }

        [Test]
        public void SetFunctionBreakpoints_EmptyInBaseImpl_ReturnsSuccess()
        {
            var resp = _client.SendRequest(DapCommands.SetFunctionBreakpoints, new SetFunctionBreakpointsRequest
            {
                Breakpoints = new List<FunctionBreakpoint> { new FunctionBreakpoint { Name = "main" } }
            });
            Assert.That(resp.Success, Is.True);
        }

        // ── setFunctionBreakpoints (symbol-resolved) ─────────────────────

        /// <summary>With no symbol provider on the CPU, every requested
        /// function breakpoint returns <c>verified=false</c> but the
        /// request itself succeeds.</summary>
        [Test]
        public void SetFunctionBreakpoints_NoSymbolProvider_AllUnverified()
        {
            SetBreakpointsResponseBody body = _client.SetFunctionBreakpoints(
                new FunctionBreakpoint { Name = "_trap" });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(body.Breakpoints[0].Verified, Is.False);
            Assert.That(body.Breakpoints[0].Message, Does.Contain("_trap"));
            Assert.That(_session.Breakpoints.HasAny, Is.False);
        }

        /// <summary>A provider with no symbols (empty mutable provider) is
        /// treated as no-symbols and returns unverified entries.</summary>
        [Test]
        public void SetFunctionBreakpoints_ProviderHasNoSymbols_AllUnverified()
        {
            _machine.MockCpu.SymbolProvider = new MutableSymbolProvider();
            SetBreakpointsResponseBody body = _client.SetFunctionBreakpoints(
                new FunctionBreakpoint { Name = "_trap" });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(body.Breakpoints[0].Verified, Is.False);
            Assert.That(_session.Breakpoints.HasAny, Is.False);
        }

        /// <summary>A known function name resolves to the symbol's address
        /// and registers a verified instruction breakpoint at that PC.</summary>
        [Test]
        public void SetFunctionBreakpoints_KnownSymbol_ResolvesAndInstallsBreakpoint()
        {
            MutableSymbolProvider sp = new MutableSymbolProvider();
            sp.Add(0x1234, "_trap");
            _machine.MockCpu.SymbolProvider = sp;

            SetBreakpointsResponseBody body = _client.SetFunctionBreakpoints(
                new FunctionBreakpoint { Name = "_trap" });

            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(body.Breakpoints[0].Verified, Is.True);
            Assert.That(body.Breakpoints[0].InstructionReference, Is.EqualTo("0x1234"));
            Assert.That(body.Breakpoints[0].Id, Is.Not.Null);
            Assert.That(_session.Breakpoints.Contains(0x1234), Is.True);
        }

        /// <summary>Unknown function names are reported unverified with a
        /// human-readable message; known names alongside still resolve.</summary>
        [Test]
        public void SetFunctionBreakpoints_UnknownSymbol_Unverified()
        {
            MutableSymbolProvider sp = new MutableSymbolProvider();
            sp.Add(0x2000, "known");
            _machine.MockCpu.SymbolProvider = sp;

            SetBreakpointsResponseBody body = _client.SetFunctionBreakpoints(
                new FunctionBreakpoint { Name = "known" },
                new FunctionBreakpoint { Name = "missing" });

            Assert.That(body.Breakpoints, Has.Count.EqualTo(2));
            Assert.That(body.Breakpoints[0].Verified, Is.True);
            Assert.That(body.Breakpoints[1].Verified, Is.False);
            Assert.That(body.Breakpoints[1].Message, Does.Contain("missing"));
            Assert.That(_session.Breakpoints.Contains(0x2000), Is.True);
        }

        /// <summary>Re-issuing setFunctionBreakpoints with a different list
        /// replaces the prior function-derived BPs — the wire contract says
        /// each call is the complete new state of its kind.</summary>
        [Test]
        public void SetFunctionBreakpoints_ReplacesPriorFunctionBreakpoints()
        {
            MutableSymbolProvider sp = new MutableSymbolProvider();
            sp.Add(0x1000, "alpha");
            sp.Add(0x2000, "beta");
            _machine.MockCpu.SymbolProvider = sp;

            _client.SetFunctionBreakpoints(new FunctionBreakpoint { Name = "alpha" });
            Assert.That(_session.Breakpoints.Contains(0x1000), Is.True);

            _client.SetFunctionBreakpoints(new FunctionBreakpoint { Name = "beta" });
            Assert.That(_session.Breakpoints.Contains(0x1000), Is.False);
            Assert.That(_session.Breakpoints.Contains(0x2000), Is.True);
        }

        /// <summary>setFunctionBreakpoints does NOT disturb instruction-set
        /// breakpoints — the two surfaces co-exist on the same table and
        /// are managed per-kind.</summary>
        [Test]
        public void SetFunctionBreakpoints_DoesNotDisturbInstructionBreakpoints()
        {
            MutableSymbolProvider sp = new MutableSymbolProvider();
            sp.Add(0x3000, "gamma");
            _machine.MockCpu.SymbolProvider = sp;

            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0xABCD" });
            _client.SetFunctionBreakpoints(new FunctionBreakpoint { Name = "gamma" });
            Assert.That(_session.Breakpoints.Contains(0xABCD), Is.True, "instruction BP must survive function-BP refresh");
            Assert.That(_session.Breakpoints.Contains(0x3000), Is.True);

            // And clearing function BPs leaves the instruction BP intact.
            _client.SetFunctionBreakpoints();
            Assert.That(_session.Breakpoints.Contains(0xABCD), Is.True);
            Assert.That(_session.Breakpoints.Contains(0x3000), Is.False);
        }

        [Test]
        public void SetExceptionBreakpoints_EmptyInBaseImpl_ReturnsSuccess()
        {
            var resp = _client.SendRequest(DapCommands.SetExceptionBreakpoints, new SetExceptionBreakpointsRequest
            {
                Filters = new List<string> { "all" }
            });
            Assert.That(resp.Success, Is.True);
        }

        // ── setDataBreakpoints ───────────────────────────────────────────
        [Test]
        public void SetDataBreakpoints_VirtualWrite_Verified()
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(
                new DataBreakpoint
                {
                    DataId = "0x2000",
                    AccessType = DapDataAccessType.Write,
                    AddressSpace = DapDataAddressSpace.Virtual,
                });
            Assert.That(body.Breakpoints[0].Verified, Is.True);
        }

        [Test]
        public void SetDataBreakpoints_PhysicalRead_Verified()
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(
                new DataBreakpoint
                {
                    DataId = "0x3000",
                    AccessType = DapDataAccessType.Read,
                    AddressSpace = DapDataAddressSpace.Physical,
                });
            Assert.That(body.Breakpoints[0].Verified, Is.True);
        }

        [Test]
        public void SetDataBreakpoints_BadDataId_Unverified()
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "garbage", AccessType = DapDataAccessType.Write });
            Assert.That(body.Breakpoints[0].Verified, Is.False);
        }

        /// <summary>
        /// A CPU that cannot report the program's data accesses would never stop at a data breakpoint on the program's
        /// address, so it is refused, with a text that names a way that works, and is not kept. One on the bus works.
        /// </summary>
        [Test]
        public void SetDataBreakpoints_OnACpuThatCannotReport_IsRefused()
        {
            ((MockCpu)_machine.Cpu).ReportsLogicalAccesses = false;

            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "0x2000", AccessType = DapDataAccessType.Write },
                new DataBreakpoint { DataId = "phys:0x3000", AccessType = DapDataAccessType.Write });

            Assert.That(body.Breakpoints[0].Verified, Is.False);
            Assert.That(body.Breakpoints[0].Message, Does.Contain("phys:"));
            Assert.That(body.Breakpoints[1].Verified, Is.True);
            DapResponse listed = _client.SendRequest(DapCommands.ListDataBreakpoints, new ListDataBreakpointsRequest());
            Assert.That(((ListDataBreakpointsResponseBody)listed.Body!).Breakpoints, Has.Count.EqualTo(1), "the refused one is not kept");
        }

        /// <summary>
        /// What the list gives can be sent back and sets the same breakpoints again: address space, range,
        /// kind of access, and the condition of a register.
        /// </summary>
        [Test]
        public void ListDataBreakpoints_CanBeSentBack()
        {
            SetBreakpointsResponseBody set = _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "phys:0x3000", AccessType = DapDataAccessType.Write },
                new DataBreakpoint { DataId = "phys:0x2000..0x20FF", AccessType = DapDataAccessType.Read },
                new DataBreakpoint { DataId = "0x4000..0x4001", AccessType = DapDataAccessType.ReadWrite },
                new DataBreakpoint { DataId = "dspace:0x5000", AccessType = DapDataAccessType.Read },
                new DataBreakpoint { DataId = "reg:PC" },
                new DataBreakpoint { DataId = "reg:PC", Condition = "!= 0x42" },
                new DataBreakpoint { DataId = "reg:PC", Condition = "& 0xFF >= 7" },
                new DataBreakpoint { DataId = "reg:PC", Condition = "bit 3 -> 1" },
                new DataBreakpoint { DataId = "reg:PC", Condition = "bit 3 changed" });
            for (int i = 0; i < set.Breakpoints.Count; i++)
            {
                Assert.That(set.Breakpoints[i].Verified, Is.True, "breakpoint " + i + ": " + set.Breakpoints[i].Message);
            }
            ListDataBreakpointsResponseBody first = List();
            Assert.That(first.Breakpoints, Has.Count.EqualTo(9));
            Assert.That(first.Breakpoints[0].Message, Is.EqualTo("Write physical"));
            Assert.That(first.Breakpoints[1].InstructionReference, Is.EqualTo("0x2000..0x20FF"));
            Assert.That(first.Breakpoints[1].Message, Is.EqualTo("Read physical"));
            Assert.That(first.Breakpoints[2].Message, Is.EqualTo("Read+Write virtual"));
            Assert.That(first.Breakpoints[3].DataBreakpoint!.DataId, Is.EqualTo("dspace:0x5000"));
            Assert.That(first.Breakpoints[6].Message, Is.EqualTo("Register PC & 0xFF >= 0x7"));
            Assert.That(first.Breakpoints[8].Message, Is.EqualTo("Register PC bits 0x8 changed"));

            DataBreakpoint[] again = new DataBreakpoint[first.Breakpoints.Count];
            for (int i = 0; i < again.Length; i++)
            {
                again[i] = first.Breakpoints[i].DataBreakpoint!;
            }
            _client.SetDataBreakpoints(again);

            ListDataBreakpointsResponseBody second = List();
            Assert.That(second.Breakpoints, Has.Count.EqualTo(9));
            for (int i = 0; i < 9; i++)
            {
                Assert.That(second.Breakpoints[i].InstructionReference, Is.EqualTo(first.Breakpoints[i].InstructionReference));
                Assert.That(second.Breakpoints[i].Message, Is.EqualTo(first.Breakpoints[i].Message));
                Assert.That(second.Breakpoints[i].DataBreakpoint!.DataId, Is.EqualTo(again[i].DataId));
            }
        }

        /// <summary>
        /// A range is one prefix, two addresses in order, and the interrupt level at the end.
        /// </summary>
        /// <param name="dataId">
        /// A data id that is none.
        /// </param>
        [TestCase("0x20FF..0x2000")]
        [TestCase("0x2000..")]
        [TestCase("..0x2000")]
        [TestCase("0x2000..phys:0x20FF")]
        [TestCase("0x2000@3..0x20FF")]
        public void SetDataBreakpoints_ABadRange_IsRefused(string dataId)
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(new DataBreakpoint { DataId = dataId });

            Assert.That(body.Breakpoints[0].Verified, Is.False);
            Assert.That(body.Breakpoints[0].Message, Does.Contain(dataId));
        }

        private ListDataBreakpointsResponseBody List()
            => (ListDataBreakpointsResponseBody)_client.SendRequest(DapCommands.ListDataBreakpoints, new ListDataBreakpointsRequest()).Body!;

        /// <summary>
        /// Only data accesses are reported, so a data breakpoint in the instruction space would never stop.
        /// </summary>
        [Test]
        public void SetDataBreakpoints_InTheInstructionSpace_IsRefused()
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "ispace:0x2000", AccessType = DapDataAccessType.Read });

            Assert.That(body.Breakpoints[0].Verified, Is.False);
            Assert.That(body.Breakpoints[0].Message, Does.Contain("instruction breakpoint"));
        }

        // ── dataBreakpointInfo ───────────────────────────────────────────
        [Test]
        public void DataBreakpointInfo_EchoesNameAndExposesAccessTypes()
        {
            DataBreakpointInfoResponseBody body = _client.DataBreakpointInfo("0x4000");
            Assert.That(body.DataId, Is.EqualTo("0x4000"));
            Assert.That(body.Description, Does.Contain("0x4000"));
            Assert.That(body.AccessTypes, Contains.Item(DapDataAccessType.Read));
            Assert.That(body.AccessTypes, Contains.Item(DapDataAccessType.Write));
            Assert.That(body.AccessTypes, Contains.Item(DapDataAccessType.ReadWrite));
        }

        /// <summary>
        /// A name that is nothing here gets no data id, and the reason (Debug Adapter Protocol,
        /// dataBreakpointInfo: a null id means that no data break point is possible).
        /// </summary>
        [TestCase("no_such_thing")]
        [TestCase("0x4000..0x3000")]
        [TestCase("")]
        public void DataBreakpointInfo_OnANameThatIsNothing_GivesNoId(string name)
        {
            DataBreakpointInfoResponseBody body = _client.DataBreakpointInfo(name);

            Assert.That(body.DataId, Is.Null);
            Assert.That(body.Description, Does.Contain("no register"));
        }

        /// <summary>
        /// Every form that setDataBreakpoints takes is offered.
        /// </summary>
        [TestCase("0x4000..0x4010")]
        [TestCase("phys:0x4000")]
        [TestCase("io:0x20")]
        public void DataBreakpointInfo_OnTheOtherForms_GivesAnId(string name)
        {
            Assert.That(_client.DataBreakpointInfo(name).DataId, Is.EqualTo(name));
        }

        // ── stops on the use of a register ───────────────────────────────
        /// <summary>
        /// Read is offered only where the CPU can tell that a register was read.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DataBreakpointInfo_OnARegister_OffersReadOnlyWhenTheCpuTells(bool tells)
        {
            _machine.MockCpu.ReportsUseOfA = tells;

            DataBreakpointInfoResponseBody a = _client.DataBreakpointInfo("A");
            DataBreakpointInfoResponseBody b = _client.DataBreakpointInfo("B");

            Assert.That(a.DataId, Is.EqualTo("reg:A"));
            Assert.That(a.AccessTypes!.Contains(DapDataAccessType.Read), Is.EqualTo(tells));
            Assert.That(a.AccessTypes, Contains.Item(DapDataAccessType.Write));
            Assert.That(b.AccessTypes!.Contains(DapDataAccessType.Read), Is.False, "it never tells about B");
        }

        /// <summary>
        /// Each access type, on a CPU that tells: what the list says it waits for.
        /// </summary>
        [TestCase(DapDataAccessType.Read, null, "Register A is read")]
        [TestCase(DapDataAccessType.ReadWrite, null, "Register A is read or written")]
        [TestCase(DapDataAccessType.Write, null, "Register A any change")]
        [TestCase(DapDataAccessType.Write, "written", "Register A is written")]
        [TestCase(DapDataAccessType.ReadWrite, "== 5", "Register A == 0x5")]
        public void ARegisterStop_WaitsForWhatWasAsked(DapDataAccessType access, string? condition, string says)
        {
            _machine.MockCpu.ReportsUseOfA = true;

            SetBreakpointsResponseBody set = _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "reg:A", AccessType = access, Condition = condition });

            Assert.That(set.Breakpoints[0].Verified, Is.True, set.Breakpoints[0].Message);
            Assert.That(set.Breakpoints[0].Message, Is.Null);
            Assert.That(List().Breakpoints[0].Message, Is.EqualTo(says));
        }

        /// <summary>
        /// A client that leaves the access type out gets what it always got: a stop on a new value.
        /// </summary>
        [Test]
        public void ARegisterStop_WithoutAnAccessType_WaitsForANewValue()
        {
            _machine.MockCpu.ReportsUseOfA = true;

            SetBreakpointsResponseBody set = _client.SetDataBreakpoints(new DataBreakpoint { DataId = "reg:A" });

            Assert.That(set.Breakpoints[0].Verified, Is.True, set.Breakpoints[0].Message);
            Assert.That(List().Breakpoints[0].Message, Is.EqualTo("Register A any change"));
        }

        [Test]
        public void AReadStop_OnACpuThatCannotTell_IsRefused()
        {
            SetBreakpointsResponseBody set = _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "reg:A", AccessType = DapDataAccessType.Read });

            Assert.That(set.Breakpoints[0].Verified, Is.False);
            Assert.That(set.Breakpoints[0].Message, Is.EqualTo("This processor does not tell when register A is read."));
            Assert.That(_machine.MockCpu.GetArmedRegisterWatches(), Is.Empty);
        }

        /// <summary>
        /// The stop is set for a new value, and the answer says so.
        /// </summary>
        [TestCase(DapDataAccessType.ReadWrite, null)]
        [TestCase(DapDataAccessType.Write, "written")]
        public void AWriteStop_OnACpuThatCannotTell_WaitsForANewValueAndSaysSo(DapDataAccessType access, string? condition)
        {
            SetBreakpointsResponseBody set = _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "reg:A", AccessType = access, Condition = condition });

            Assert.That(set.Breakpoints[0].Verified, Is.True);
            Assert.That(set.Breakpoints[0].Message, Does.Contain("it stops when the value changes"));
            Assert.That(List().Breakpoints[0].Message, Is.EqualTo("Register A any change"));
        }

        [Test]
        public void AReadStop_WithACondition_IsRefused()
        {
            _machine.MockCpu.ReportsUseOfA = true;

            SetBreakpointsResponseBody set = _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "reg:A", AccessType = DapDataAccessType.Read, Condition = "== 5" });

            Assert.That(set.Breakpoints[0].Verified, Is.False);
            Assert.That(_machine.MockCpu.GetArmedRegisterWatches(), Is.Empty);
        }
    }
}
