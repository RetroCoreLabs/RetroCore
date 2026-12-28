//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// Handler tests for the RetroCore-custom <c>setCpuTracing</c> / <c>getCpuTraceRing</c>
    /// commands — covering the two bugs this work fixed: the response must echo the
    /// applied <c>pcFilter</c> (was hard-coded null), and ring entries must carry the
    /// bare-mnemonic <c>opCodeName</c> (was never populated).
    /// </summary>
    [TestFixture]
    public class CpuTracingHandlerTests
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

        [Test]
        public void SetCpuTracing_EchoesAppliedPcFilter_AndRingState()
        {
            var resp = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true, RingCapacity = 16, PcFilter = 0x1234 });
            Assert.That(resp.Success, Is.True);

            SetCpuTracingResponseBody body = DapClient.DeserializeBody<SetCpuTracingResponseBody>(resp);
            Assert.That(body.Enabled, Is.True);
            Assert.That(body.RingEnabled, Is.True);
            Assert.That(body.RingCapacity, Is.EqualTo(16));
            Assert.That(body.PcFilter, Is.EqualTo(0x1234u), "pcFilter must echo the value actually applied, not null.");
            Assert.That(_machine.MockCpu.TracePcFilter, Is.EqualTo(0x1234u));
        }

        [Test]
        public void SetCpuTracing_OmittedPcFilter_ClearsTheFilter()
        {
            _machine.MockCpu.TracePcFilter = 0x4000;

            var resp = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true });
            Assert.That(resp.Success, Is.True);

            SetCpuTracingResponseBody body = DapClient.DeserializeBody<SetCpuTracingResponseBody>(resp);
            Assert.That(body.PcFilter, Is.Null);
            Assert.That(_machine.MockCpu.TracePcFilter, Is.Null);
        }

        [Test]
        public void GetCpuTraceRing_ReturnsEntriesWithMnemonic()
        {
            _machine.MockCpu.SetDisassembler(new StubDisassembler());
            _machine.MockCpu.Tracer = new LineTracer();

            var enable = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true, RingCapacity = 16 });
            Assert.That(enable.Success, Is.True);

            _machine.MockCpu.PulseTrace(0x1000, 0x3E);
            _machine.MockCpu.PulseTrace(0x1002, 0xC9);

            var resp = _client.SendRequest(DapCommands.GetCpuTraceRing,
                new GetCpuTraceRingRequest { MaxEntries = 0 });
            Assert.That(resp.Success, Is.True);

            GetCpuTraceRingResponseBody body = DapClient.DeserializeBody<GetCpuTraceRingResponseBody>(resp);
            Assert.That(body.RingCapacity, Is.EqualTo(16));
            Assert.That(body.Entries, Has.Count.EqualTo(2));
            // Oldest-first ordering.
            Assert.That(body.Entries[0].Pc, Is.EqualTo(0x1000u));
            Assert.That(body.Entries[0].OpCodeName, Is.EqualTo("STUB"), "opCodeName must carry the bare mnemonic from the disassembler.");
            Assert.That(body.Entries[1].Pc, Is.EqualTo(0x1002u));
            Assert.That(body.Entries[1].OpCodeName, Is.EqualTo("STUB"));
        }

        [Test]
        public void SetCpuTracing_Enable_BindsTracer_SoRingRecords_WithoutManualTracer()
        {
            // Regression for the trace-ring bug: enabling tracing through the DAP
            // handler must BIND a production tracer on its own. Previously the handler
            // allocated the ring but never set Cpu.Tracer, so TraceActive stayed false
            // and the ring never recorded — even while the CPU executed. Note we do NOT
            // assign Cpu.Tracer here; the handler must do it.
            _machine.MockCpu.SetDisassembler(new StubDisassembler());

            var enable = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true, RingCapacity = 16 });
            Assert.That(enable.Success, Is.True);
            Assert.That(_machine.MockCpu.Tracer, Is.Not.Null,
                "Enabling tracing must bind a production tracer so the ring records.");

            _machine.MockCpu.PulseTrace(0x1000, 0x3E);
            _machine.MockCpu.PulseTrace(0x1002, 0xC9);

            var resp = _client.SendRequest(DapCommands.GetCpuTraceRing,
                new GetCpuTraceRingRequest { MaxEntries = 0 });
            Assert.That(resp.Success, Is.True);

            GetCpuTraceRingResponseBody body = DapClient.DeserializeBody<GetCpuTraceRingResponseBody>(resp);
            Assert.That(body.Entries, Is.Not.Empty,
                "Ring must record after tracing is enabled via setCpuTracing (no manual tracer wiring).");
            Assert.That(body.Entries[0].Pc, Is.EqualTo(0x1000u));
            Assert.That(body.Entries[0].Text, Is.Not.Empty, "Each entry must carry a formatted trace line.");
        }

        [Test]
        public void SetCpuTracing_Disable_ClearsTracer_ForZeroCostHotPath()
        {
            _machine.MockCpu.SetDisassembler(new StubDisassembler());

            _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true, RingCapacity = 8 });
            Assert.That(_machine.MockCpu.Tracer, Is.Not.Null);

            var disable = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = false });
            Assert.That(disable.Success, Is.True);
            Assert.That(_machine.MockCpu.Tracer, Is.Null,
                "Disabling tracing must clear the tracer so the execute-loop hot path stays free.");
        }

        // ── setCpuTraceFile: the file the CPU writes its trace lines to ──

        [Test]
        public void SetCpuTraceFile_WithAPath_OpensTheFile_AndTraceLinesGoIntoIt()
        {
            string path = NewTraceFilePath();
            try
            {
                _machine.MockCpu.SetDisassembler(new StubDisassembler());
                _machine.MockCpu.Tracer = new LineTracer();
                _client.SendRequest(DapCommands.SetCpuTracing, new SetCpuTracingRequest { Enabled = true });

                var open = _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Path = path });

                Assert.That(open.Success, Is.True, open.Message);
                SetCpuTraceFileResponseBody body = DapClient.DeserializeBody<SetCpuTraceFileResponseBody>(open);
                Assert.That(body.Enabled, Is.True);
                Assert.That(body.Path, Is.EqualTo(path));
                Assert.That(_machine.MockCpu.TraceFileEnabled, Is.True);

                _machine.MockCpu.PulseTrace(0x1000, 0x3E);
                _machine.MockCpu.PulseTrace(0x1002, 0xC9);
                var close = _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Close = true });

                Assert.That(close.Success, Is.True, close.Message);
                string text = ReadWhenFree(path);
                Assert.That(text, Does.Contain("PC=1000").And.Contain("PC=1002"));
            }
            finally { CloseAndDelete(path); }
        }

        [Test]
        public void SetCpuTraceFile_Close_ClosesTheFile_AndSaysNoneIsOpen()
        {
            string path = NewTraceFilePath();
            try
            {
                _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Path = path });

                var close = _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Close = true });

                SetCpuTraceFileResponseBody body = DapClient.DeserializeBody<SetCpuTraceFileResponseBody>(close);
                Assert.That(body.Enabled, Is.False);
                Assert.That(body.Path, Is.Null);
                Assert.That(_machine.MockCpu.TraceFileEnabled, Is.False);
            }
            finally { CloseAndDelete(path); }
        }

        [Test]
        public void SetCpuTraceFile_WithNeitherPathNorClose_OnlyTellsHowThingsStand()
        {
            string path = NewTraceFilePath();
            try
            {
                var before = _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest());
                Assert.That(DapClient.DeserializeBody<SetCpuTraceFileResponseBody>(before).Enabled, Is.False);

                _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Path = path });
                var after = _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest());

                SetCpuTraceFileResponseBody body = DapClient.DeserializeBody<SetCpuTraceFileResponseBody>(after);
                Assert.That(body.Enabled, Is.True);
                Assert.That(body.Path, Is.EqualTo(path));
                Assert.That(_machine.MockCpu.TraceFileEnabled, Is.True, "asking must not close the file");
            }
            finally { CloseAndDelete(path); }
        }

        [TestCase(true, "kept\r\n")]
        [TestCase(false, "")]
        public void SetCpuTraceFile_Append_KeepsWhatTheFileHeld_AndWithoutItTheFileIsEmptiedFirst(bool append, string expectedStart)
        {
            string path = NewTraceFilePath();
            try
            {
                System.IO.File.WriteAllText(path, "kept\r\n");

                var open = _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Path = path, Append = append });
                Assert.That(open.Success, Is.True, open.Message);
                _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Close = true });

                Assert.That(ReadWhenFree(path), Is.EqualTo(expectedStart));
            }
            finally { CloseAndDelete(path); }
        }

        [Test]
        public void SetCpuTraceFile_WithAPathThatCannotBeOpened_Fails_NamesThePath_AndOpensNothing()
        {
            // A folder cannot be opened as a file.
            string folder = System.IO.Path.GetTempPath();

            var open = _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Path = folder });

            Assert.That(open.Success, Is.False);
            Assert.That(open.Message, Does.StartWith("setCpuTraceFile: cannot open '" + folder + "': "));
            Assert.That(_machine.MockCpu.TraceFileEnabled, Is.False);
        }

        [Test]
        public void SetCpuTraceFile_WithBothAPathAndClose_Fails_AndChangesNothing()
        {
            string path = NewTraceFilePath();
            try
            {
                var both = _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Path = path, Close = true });

                Assert.That(both.Success, Is.False);
                Assert.That(both.Message, Is.EqualTo("setCpuTraceFile: give a path or close, not both"));
                Assert.That(_machine.MockCpu.TraceFileEnabled, Is.False);
                Assert.That(System.IO.File.Exists(path), Is.False);
            }
            finally { CloseAndDelete(path); }
        }

        [Test]
        public void SetCpuTraceFile_LeavesTheTraceFilterAlone()
        {
            string path = NewTraceFilePath();
            try
            {
                _machine.MockCpu.TracePcFilter = 0x4000;

                _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Path = path });
                _client.SendRequest(DapCommands.SetCpuTraceFile, new SetCpuTraceFileRequest { Close = true });

                Assert.That(_machine.MockCpu.TracePcFilter, Is.EqualTo(0x4000u));
            }
            finally { CloseAndDelete(path); }
        }

        [Test]
        public void SetCpuTraceFile_WithNoMachine_Fails()
        {
            using DapDebugSession bare = new DapDebugSession();

            DapResponse resp = bare.SendRequest(new DapRequest { Command = DapCommands.SetCpuTraceFile, Arguments = new SetCpuTraceFileRequest() });

            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Is.EqualTo("No machine attached."));
        }

        /// <summary>
        /// Closes the CPU's trace file, if the test left one open, and removes the test's file.
        /// A test that fails half way then leaves nothing in the temporary folder.
        /// </summary>
        private void CloseAndDelete(string path)
        {
            _machine.MockCpu.DisableTraceFile();
            System.IO.File.Delete(path);
        }

        /// <summary>A file name of this test's own in the temporary folder; the file is not made.</summary>
        private static string NewTraceFilePath()
        {
            return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rc-tracefile-" + System.Guid.NewGuid().ToString("N") + ".txt");
        }

        /// <summary>
        /// Reads a file that was closed a moment ago. A virus scanner may hold a new file for a
        /// short while, so a sharing or lock violation is tried again for up to two seconds;
        /// any other error, and the last one, goes on unchanged.
        /// </summary>
        private static string ReadWhenFree(string path)
        {
            System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return System.IO.File.ReadAllText(path);
                }
                catch (System.IO.IOException ex) when (((ex.HResult & 0xFFFF) == 32 || (ex.HResult & 0xFFFF) == 33) && waited.ElapsedMilliseconds < 2000)
                {
                    System.Threading.Thread.Sleep(20);
                }
            }
        }

        // ── Test doubles ────────────────────────────────────────────────────

        /// <summary>Disassembler double — returns a fixed mnemonic for any address.</summary>
        private sealed class StubDisassembler : DisassemblerBase
        {
            public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress) => new Dictionary<uint, string>();
            public override string DisassembleSingleInstruction(uint address) => "STUB operand";
            public override string GetMnemonicOnly(uint address) => "STUB";
        }

        /// <summary>Tracer double — emits a non-empty line on the After stage so EmitTraceLine runs.</summary>
        private sealed class LineTracer : ICpuTracer
        {
            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                if (stage == CpuTraceStage.AfterExecution)
                {
                    output.Append("PC=").Append(evt.Pc.ToString("X4"));
                }
            }
        }
    }
}
