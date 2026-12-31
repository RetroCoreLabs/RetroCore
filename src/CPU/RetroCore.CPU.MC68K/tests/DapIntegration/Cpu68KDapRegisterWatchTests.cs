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
using RetroCore.Machines.Generic68K;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Register-watch integration coverage for the MC68000 DAP surface: arming a
    /// <c>reg:NAME</c> data breakpoint (optionally with a condition) and confirming the CPU
    /// stops with a <c>data breakpoint</c> reason carrying the right hit id.
    /// </summary>
    /// <remarks>
    /// Unlike memory watchpoints (which depend on the bus raising <c>MemoryAccessed</c> —
    /// see <see cref="Cpu68KDapDataBreakpointTests"/>), register watches are sampled at the
    /// instruction boundary inside <c>CpuBase.CheckBreakpointAndHaltIfHit</c>, so they fire
    /// on a flat-RAM 68K machine with no extra framework wiring. The watched register here is
    /// <c>D0</c> (trivially settable via <c>MOVE.L #imm,D0</c>); the mechanism is identical for
    /// the user's original <c>USP</c> request.
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapRegisterWatchTests
    {
        private const uint Origin = Generic68KMachine.ProgramOrigin; // $00001000
        private const int SafetyCap = 50;

        // ── Hand-encoded programs ───────────────────────────────────────────

        /// <summary>
        /// <c>MOVE.L #$50000204, D0</c> then <c>BRA *</c>. Drives D0 from 0 to a single
        /// target value, then idles.
        /// </summary>
        /// <remarks>
        /// MOVE.L immediate → D0 is opcode $203C (size=long, dest mode=Dn reg=0,
        /// src mode=111/reg=100 = immediate) followed by the 32-bit big-endian immediate.
        /// </remarks>
        private static byte[] MoveValueProgram(uint value)
        {
            byte[] p = new byte[0x10];
            p[0x00] = 0x20; p[0x01] = 0x3C; // MOVE.L #imm, D0
            p[0x02] = (byte)(value >> 24);
            p[0x03] = (byte)(value >> 16);
            p[0x04] = (byte)(value >> 8);
            p[0x05] = (byte)value;
            p[0x06] = 0x60; p[0x07] = 0xFE; // BRA *
            return p;
        }

        /// <summary>
        /// <c>MOVE.L #$00000001, D0</c> ; <c>MOVE.L #$08000001, D0</c> ; <c>BRA *</c>.
        /// First move flips bit 0 only (bit 27 stays clear); second move sets bit 27.
        /// Used to prove a bit-27 watch ignores the bit-0 move and fires on the bit-27 edge.
        /// </summary>
        private static byte[] TwoMoveBitProgram()
        {
            byte[] p = new byte[0x10];
            // MOVE.L #$00000001, D0
            p[0x00] = 0x20; p[0x01] = 0x3C;
            p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x00; p[0x05] = 0x01;
            // MOVE.L #$08000001, D0   (bit 27 = 0x08000000 set, bit 0 still set)
            p[0x06] = 0x20; p[0x07] = 0x3C;
            p[0x08] = 0x08; p[0x09] = 0x00; p[0x0A] = 0x00; p[0x0B] = 0x01;
            // BRA *
            p[0x0C] = 0x60; p[0x0D] = 0xFE;
            return p;
        }

        // ── Pipeline helpers ────────────────────────────────────────────────

        private static (Generic68KMachine machine, DapDebugSession session, DapClient client) BuildPipeline()
        {
            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return (machine, session, client);
        }

        /// <summary>
        /// Issue dataBreakpointInfo + setDataBreakpoints for a register watch and return the
        /// verified breakpoint echoed back (so callers can read its assigned id).
        /// </summary>
        private static Breakpoint ArmRegisterWatch(DapClient client, string register, string? condition)
        {
            // Step 1: dataBreakpointInfo — the IDE asks this first. For a register it must
            // come back with a reg:NAME dataId.
            DapResponse infoRaw = client.SendRequest(DapCommands.DataBreakpointInfo,
                new DataBreakpointInfoRequest { Name = register });
            DataBreakpointInfoResponseBody info =
                DapClient.DeserializeBody<DataBreakpointInfoResponseBody>(infoRaw);
            Assert.That(info.DataId, Is.EqualTo("reg:" + register),
                "dataBreakpointInfo on a register must fabricate a reg:NAME dataId.");

            // Step 2: setDataBreakpoints with that dataId + the (optional) condition.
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

        /// <summary>
        /// Run the CPU up to <see cref="SafetyCap"/> instructions, stopping as soon as the
        /// CPU leaves the running state (a watch fired). Returns the number of instructions
        /// executed before the stop (== SafetyCap when no stop occurred).
        /// </summary>
        private static int RunUntilStopped(Generic68KMachine machine)
        {
            machine.Cpu.ClearStopMode();
            int executed = 0;
            for (int i = 0; i < SafetyCap; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                executed++;
                if (machine.Cpu.StopMode != CPU.Base.StopMode.NONE) break;
            }
            return executed;
        }

        // ── Tests ───────────────────────────────────────────────────────────

        /// <summary>
        /// (a) <c>reg:D0 == 0x50000204</c> stops with reason DataBreakpoint and the hit id
        /// equals the id assigned by setDataBreakpoints.
        /// </summary>
        [Test]
        public void RegisterWatch_ValueMatch_StopsWithCorrectHitId()
        {
            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            machine.MountProgram(MoveValueProgram(0x50000204));

            StoppedEventBody? captured = null;
            client.Stopped += body => { captured ??= body; };

            Breakpoint armed = ArmRegisterWatch(client, "D0", "== 0x50000204");
            Assert.That(armed.Verified, Is.True, "reg:D0 == 0x50000204 must verify.");

            int executed = RunUntilStopped(machine);

            Assert.That(executed, Is.LessThan(SafetyCap), "Value-match watch did not fire.");
            Assert.That(captured, Is.Not.Null, "A stopped event must be emitted on the watch hit.");
            string reason = captured!.Reason.ToString().ToLowerInvariant();
            Assert.That(reason.Contains("data") || reason.Contains("watchpoint"),
                "Stopped reason '" + captured.Reason + "' should indicate a data breakpoint.");
            Assert.That(captured.HitBreakpointIds, Is.Not.Null);
            Assert.That(captured.HitBreakpointIds, Does.Contain(armed.Id),
                "The stopped event's hit id must match the armed register watch id.");
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x50000204u),
                "D0 must hold the matched value at the stop.");

            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// (b) An any-change watch (empty condition) stops as soon as the register changes.
        /// </summary>
        [Test]
        public void RegisterWatch_AnyChange_StopsOnFirstChange()
        {
            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            machine.MountProgram(MoveValueProgram(0x50000204));

            StoppedEventBody? captured = null;
            client.Stopped += body => { captured ??= body; };

            Breakpoint armed = ArmRegisterWatch(client, "D0", null);
            Assert.That(armed.Verified, Is.True);

            int executed = RunUntilStopped(machine);

            Assert.That(executed, Is.LessThan(SafetyCap), "Any-change watch did not fire.");
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.HitBreakpointIds, Does.Contain(armed.Id));

            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// (c) A value-match that never matches lets the program run to the safety cap with
        /// the CPU still in the running state.
        /// </summary>
        [Test]
        public void RegisterWatch_NonMatchingValue_RunsToCompletion()
        {
            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            machine.MountProgram(MoveValueProgram(0x50000204));

            Breakpoint armed = ArmRegisterWatch(client, "D0", "== 0xDEADBEEF");
            Assert.That(armed.Verified, Is.True);

            int executed = RunUntilStopped(machine);

            Assert.That(executed, Is.EqualTo(SafetyCap),
                "A never-matching value watch must not stop the CPU.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(CPU.Base.StopMode.NONE));

            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// (d) <c>reg:D0 bit 27 -> 1</c> stops ONLY on the 0→1 edge of bit 27, and NOT when an
        /// unrelated bit (bit 0) changes. The two-move program flips bit 0 first (no stop),
        /// then sets bit 27 (stop), so the fire lands after exactly the second move.
        /// </summary>
        [Test]
        public void RegisterWatch_Bit27SetToOne_StopsOnlyOnBit27Edge()
        {
            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            machine.MountProgram(TwoMoveBitProgram());

            StoppedEventBody? captured = null;
            client.Stopped += body => { captured ??= body; };

            Breakpoint armed = ArmRegisterWatch(client, "D0", "bit 27 -> 1");
            Assert.That(armed.Verified, Is.True);

            int executed = RunUntilStopped(machine);

            // Boundary checks: before move1 (no fire), before move2 (D0=1, bit27=0, no fire),
            // before BRA (D0=$08000001, bit27=1, FIRE). So exactly 3 instructions execute and
            // the watch did NOT fire on the bit-0 move (which would have stopped at 2).
            Assert.That(executed, Is.EqualTo(3),
                "Bit-27 watch must ignore the bit-0 move and fire only on the bit-27 0->1 edge.");
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.HitBreakpointIds, Does.Contain(armed.Id));
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x08000001u));

            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// (e) <c>reg:D0 bit 27 changed</c> fires on a bit-27 transition only — the bit-0 move
        /// is masked out, so the fire again lands after the second move.
        /// </summary>
        [Test]
        public void RegisterWatch_Bit27Changed_IgnoresOtherBits()
        {
            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            machine.MountProgram(TwoMoveBitProgram());

            StoppedEventBody? captured = null;
            client.Stopped += body => { captured ??= body; };

            Breakpoint armed = ArmRegisterWatch(client, "D0", "bit 27 changed");
            Assert.That(armed.Verified, Is.True);

            int executed = RunUntilStopped(machine);

            Assert.That(executed, Is.EqualTo(3),
                "bit 27 changed must ignore the bit-0 move and fire on the bit-27 edge.");
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.HitBreakpointIds, Does.Contain(armed.Id));

            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// An unknown register name is rejected (verified=false) rather than silently armed.
        /// </summary>
        [Test]
        public void RegisterWatch_UnknownRegister_IsRejected()
        {
            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            machine.MountProgram(MoveValueProgram(0x1));

            // dataBreakpointInfo on a non-register name must NOT fabricate a reg: dataId;
            // it is no address either, so there is no data id and the answer says why.
            DapResponse infoRaw = client.SendRequest(DapCommands.DataBreakpointInfo,
                new DataBreakpointInfoRequest { Name = "NOPE" });
            DataBreakpointInfoResponseBody info =
                DapClient.DeserializeBody<DataBreakpointInfoResponseBody>(infoRaw);
            Assert.That(info.DataId, Is.Null,
                "Unknown register name must not be turned into a reg: dataId.");
            Assert.That(info.Description, Does.Contain("no register"));

            // Force a reg: dataId for a non-existent register and confirm it is rejected.
            DapResponse setRaw = client.SendRequest(DapCommands.SetDataBreakpoints,
                new SetDataBreakpointsRequest
                {
                    Breakpoints = new List<DataBreakpoint>
                    {
                        new DataBreakpoint { DataId = "reg:NOPE", AccessType = DapDataAccessType.Write }
                    }
                });
            SetBreakpointsResponseBody setBody =
                DapClient.DeserializeBody<SetBreakpointsResponseBody>(setRaw);
            Assert.That(setBody.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(setBody.Breakpoints[0].Verified, Is.False,
                "A watch on an unknown register must be rejected.");

            session.Detach();
            client.Dispose();
        }
    }
}
