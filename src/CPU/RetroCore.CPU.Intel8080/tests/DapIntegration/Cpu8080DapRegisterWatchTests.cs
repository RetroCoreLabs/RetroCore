//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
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
using RetroCore.Machines.Generic8080;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Canonical register-watch coverage on the Intel 8080: a value-match watch and a
    /// single-bit watch on an 8-bit register (the accumulator <c>A</c>).
    /// </summary>
    /// <remarks>
    /// Mirrors the MC68K register-watch fixture on the reference 8080 CPU per the DAP-validation
    /// skill. Proves the engine works for byte-width registers and small bit indices, not just
    /// the 32-bit 68K case.
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapRegisterWatchTests
    {
        private const int SafetyCap = 50;

        // ── Pipeline + helpers (same shape as the other 8080 DAP fixtures) ──

        private static (Generic8080Machine machine, DapDebugSession session, DapClient client) BuildPipeline()
        {
            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return (machine, session, client);
        }

        private static void Load(Generic8080Machine m, byte[] program)
        {
            for (int i = 0; i < program.Length; i++) m.Ram.Memory[i] = program[i];
        }

        /// <summary>
        /// Arm a register watch via dataBreakpointInfo + setDataBreakpoints and return the
        /// verified breakpoint (for its assigned id).
        /// </summary>
        private static Breakpoint ArmRegisterWatch(DapClient client, string register, string? condition)
        {
            DapResponse infoRaw = client.SendRequest(DapCommands.DataBreakpointInfo,
                new DataBreakpointInfoRequest { Name = register });
            DataBreakpointInfoResponseBody info =
                DapClient.DeserializeBody<DataBreakpointInfoResponseBody>(infoRaw);
            Assert.That(info.DataId, Is.EqualTo("reg:" + register));

            DapResponse setRaw = client.SendRequest(DapCommands.SetDataBreakpoints,
                new SetDataBreakpointsRequest
                {
                    Breakpoints = new List<DataBreakpoint>
                    {
                        new DataBreakpoint
                        {
                            DataId = info.DataId,
                            AccessType = DapDataAccessType.Write,
                            Condition = condition,
                        }
                    }
                });
            SetBreakpointsResponseBody setBody =
                DapClient.DeserializeBody<SetBreakpointsResponseBody>(setRaw);
            Assert.That(setBody.Breakpoints, Has.Count.EqualTo(1));
            return setBody.Breakpoints[0];
        }

        private static int RunUntilStopped(Generic8080Machine machine)
        {
            machine.Cpu.ClearStopMode();
            int executed = 0;
            for (int i = 0; i < SafetyCap; i++)
            {
                machine.Intel8080.ExecuteOne();
                executed++;
                if (machine.Cpu.StopMode != StopMode.NONE) break;
            }
            return executed;
        }

        // ── Tests ───────────────────────────────────────────────────────────

        /// <summary>
        /// <c>reg:A == 0x42</c> stops once the accumulator reaches the target value.
        /// Program: <c>MVI A,0x42</c> ; <c>HLT</c>.
        /// </summary>
        [Test]
        public void RegisterWatch_ValueMatch_StopsOnAccumulator()
        {
            (Generic8080Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            Load(machine, new byte[] { 0x3E, 0x42, 0x76 }); // MVI A,0x42 ; HLT

            StoppedEventBody? captured = null;
            client.Stopped += body => { captured ??= body; };

            Breakpoint armed = ArmRegisterWatch(client, "A", "== 0x42");
            Assert.That(armed.Verified, Is.True);

            int executed = RunUntilStopped(machine);

            Assert.That(executed, Is.LessThan(SafetyCap), "Value-match watch did not fire.");
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.HitBreakpointIds, Does.Contain(armed.Id));
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x42));

            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// <c>reg:A bit 3 -> 1</c> stops only on the bit-3 0→1 edge, not when bit 0 moves.
        /// Program: <c>MVI A,0x01</c> ; <c>MVI A,0x09</c> ; <c>HLT</c>.
        /// </summary>
        [Test]
        public void RegisterWatch_Bit3SetToOne_IgnoresOtherBits()
        {
            (Generic8080Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            Load(machine, new byte[] { 0x3E, 0x01, 0x3E, 0x09, 0x76 }); // MVI A,1 ; MVI A,9 ; HLT

            StoppedEventBody? captured = null;
            client.Stopped += body => { captured ??= body; };

            Breakpoint armed = ArmRegisterWatch(client, "A", "bit 3 -> 1");
            Assert.That(armed.Verified, Is.True);

            int executed = RunUntilStopped(machine);

            // Boundaries: before MVI A,1 (no fire), before MVI A,9 (A=1, bit3=0, no fire),
            // before HLT (A=9, bit3=1, FIRE). Two MVIs execute; the fire is detected on the
            // third ExecuteOne call, so the executed counter reads 3. Crucially it did NOT
            // stop at 2 (when bit 0 changed) — proving the mask isolates bit 3.
            Assert.That(executed, Is.EqualTo(3));
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.HitBreakpointIds, Does.Contain(armed.Id));
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x09));

            session.Detach();
            client.Dispose();
        }
    }
}
