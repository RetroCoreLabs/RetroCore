//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic68K;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Data-breakpoint (watchpoint) integration coverage for the MC68000 DAP
    /// surface. Mirrors §5.5 of <c>DOCS/DAP_Manual_Test_Plan_MC68K.md</c>.
    ///
    /// <para><b>Current status (2026-05-29):</b> the test is intentionally
    /// marked <c>[Ignore]</c>. The DAP <c>DapDebugSession</c> server side is
    /// complete — <c>dataBreakpointInfo</c>, <c>setDataBreakpoints</c>,
    /// <c>supportsDataBreakpoints</c> capability bit, watchpoint registration
    /// via <c>IWatchpointManager</c>, and a <c>stopped/data breakpoint</c>
    /// event from <c>MatchAndFire</c> are all wired and unit-tested at the
    /// server level (see <c>WaitForClientAndPhaseBTests.cs</c>:
    /// <c>OnPhysicalMemoryAccessed_MatchingWrite_EmitsDataBreakpointStop</c>).</para>
    ///
    /// <para><b>What's missing in the framework:</b> the canonical
    /// <c>RetroCore.SystemBus.SystemBus</c> never invokes
    /// <c>RaiseMemoryAccessed</c> from <c>WriteMemory</c> /
    /// <c>WriteMemory16</c> / <c>WriteMemory32</c>. The header comment on
    /// <c>SystemBus.cs:638-645</c> states explicitly:
    /// <i>"the basic bus doesn't raise MemoryAccessed / IOAccessed on every
    /// access (the streamer is the preferred hook for that) — subscribers get
    /// events only when an overlay / fast-path / device path explicitly
    /// raises them via RaiseMemoryAccessed / RaiseIOAccessed."</i></para>
    ///
    /// <para>Consequently, <c>MachineBase.AttachDebugger</c> subscribes
    /// <c>IWatchpointManager.OnPhysicalMemoryAccessed</c> to <c>Bus.MemoryAccessed</c>
    /// (see <c>MachineBase.cs:702-707</c>), but that event is never fired
    /// during a real <c>MOVE.L #imm, ($addr).L</c> by the MC68000. Until the
    /// framework wiring is extended — either by having <c>WriteMemory</c>
    /// raise the event when at least one subscriber is attached, or by
    /// introducing an explicit watchpoint-aware write path — this end-to-end
    /// test cannot pass.</para>
    ///
    /// <para>The test body below documents the intended flow; un-ignore it
    /// once the framework gap is closed.</para>
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapDataBreakpointTests
    {
        private const uint Origin = Generic68KMachine.ProgramOrigin; // $00001000
        private const uint WatchAddress = 0x00002000;

        // Hand-encoded program:
        //   $1000  23 FC DE AD BE EF 00 00 20 00   MOVE.L #$DEADBEEF, ($00002000).L
        //   $100A  60 FE                            BRA  *   ; idle
        //
        // MOVE.L immediate -> abs.L is opcode $23FC (move long, abs long dest,
        // immediate src), followed by the 32-bit BE immediate then the 32-bit
        // BE absolute destination address. Total length: 10 bytes.
        private static byte[] WriteProbeProgram()
        {
            byte[] p = new byte[0x10];
            // MOVE.L #$DEADBEEF, ($00002000).L
            p[0x00] = 0x23; p[0x01] = 0xFC;
            p[0x02] = 0xDE; p[0x03] = 0xAD; p[0x04] = 0xBE; p[0x05] = 0xEF;
            p[0x06] = 0x00; p[0x07] = 0x00; p[0x08] = 0x20; p[0x09] = 0x00;
            // BRA  *
            p[0x0A] = 0x60; p[0x0B] = 0xFE;
            return p;
        }

        /// <summary>
        /// End-to-end MC68K data-breakpoint coverage: set a write watchpoint
        /// at $2000, run a <c>MOVE.L #$DEADBEEF, ($2000).L</c>, expect a
        /// <c>stopped</c> event whose reason indicates a data breakpoint /
        /// watchpoint and confirm the bytes landed big-endian at $2000.
        /// Currently ignored — see class XML comment for the framework
        /// wiring gap that blocks the bus event.
        /// </summary>
        [Test]
        public void DataBreakpoint_WriteToWatchedAddress_EmitsStoppedEvent()
        {
            // Build the pipeline the same way every other MC68K DAP fixture
            // does: real machine + DAP session + in-process transport + client.
            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Symbols + call-stack tracker — same as the canonical 8080/68K
            // pattern so stack-frame names render in any failure dump.
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = WriteProbeProgram();
            machine.MountProgram(prog);
            machine.Cpu.ClearStopMode();

            // Capture stopped events so we can assert one fires for the
            // watchpoint hit. The InProcessTransport surfaces server events
            // through DapClient — we subscribe before issuing the run so the
            // race window is closed.
            StoppedEventBody? captured = null;
            client.Stopped += body => { captured ??= body; };

            // Step 1: dataBreakpointInfo — the IDE always asks this first.
            // Response must echo dataId + advertise read/write/readWrite.
            DapResponse infoRaw = client.SendRequest(DapCommands.DataBreakpointInfo,
                new DataBreakpointInfoRequest { Name = "0x" + WatchAddress.ToString("X") });
            DataBreakpointInfoResponseBody info =
                DapClient.DeserializeBody<DataBreakpointInfoResponseBody>(infoRaw);
            Assert.That(info.DataId, Is.EqualTo("0x" + WatchAddress.ToString("X")));
            Assert.That(info.AccessTypes, Does.Contain(DapDataAccessType.Write));

            // Step 2: setDataBreakpoints — write watchpoint on $2000 as
            // physical address. Server registers via IWatchpointManager.
            DapResponse setRaw = client.SendRequest(DapCommands.SetDataBreakpoints,
                new SetDataBreakpointsRequest
                {
                    Breakpoints = new List<DataBreakpoint>
                    {
                        new DataBreakpoint
                        {
                            DataId = "phys:0x" + WatchAddress.ToString("X"),
                            AccessType = DapDataAccessType.Write,
                        }
                    }
                });
            SetBreakpointsResponseBody setBody =
                DapClient.DeserializeBody<SetBreakpointsResponseBody>(setRaw);
            Assert.That(setBody.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(setBody.Breakpoints[0].Verified, Is.True,
                "Data breakpoint at $2000 must verify on a flat-RAM 68K machine.");

            // Step 3: drive the program until the watchpoint fires or a
            // safety cap is reached. Two stop conditions:
            //   (a) StopMode != NONE — the watchpoint handler EnterStopMode'd
            //   (b) safety cap (50 instructions) — fail if reached
            const int SafetyCap = 50;
            int executed = 0;
            for (int i = 0; i < SafetyCap; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                executed++;
                if (machine.Cpu.StopMode != CPU.Base.StopMode.NONE) break;
            }

            Assert.That(executed, Is.LessThan(SafetyCap),
                "Watchpoint did not fire within " + SafetyCap + " instructions.");

            // Step 4: assert the stopped event arrived and names it as a
            // data breakpoint. DapStopReason.DataBreakpoint serialises to
            // "data breakpoint" on the wire — we check both forms.
            Assert.That(captured, Is.Not.Null,
                "Server should have emitted a stopped event when the watchpoint fired.");
            string reason = captured!.Reason.ToString().ToLowerInvariant();
            Assert.That(reason.Contains("data") || reason.Contains("watchpoint"),
                "Stopped reason '" + captured.Reason + "' should indicate a data breakpoint.");

            // Step 5: assert the MOVE.L actually committed the BE longword at
            // $2000 before the stop. 68K is big-endian: high byte first.
            byte b0 = machine.Bus.ReadMemory(WatchAddress + 0u);
            byte b1 = machine.Bus.ReadMemory(WatchAddress + 1u);
            byte b2 = machine.Bus.ReadMemory(WatchAddress + 2u);
            byte b3 = machine.Bus.ReadMemory(WatchAddress + 3u);
            Assert.That(b0, Is.EqualTo((byte)0xDE), "Byte 0 of $DEADBEEF at $2000 (big-endian).");
            Assert.That(b1, Is.EqualTo((byte)0xAD), "Byte 1 of $DEADBEEF at $2001.");
            Assert.That(b2, Is.EqualTo((byte)0xBE), "Byte 2 of $DEADBEEF at $2002.");
            Assert.That(b3, Is.EqualTo((byte)0xEF), "Byte 3 of $DEADBEEF at $2003.");

            session.Detach();
            client.Dispose();
        }
    }
}
