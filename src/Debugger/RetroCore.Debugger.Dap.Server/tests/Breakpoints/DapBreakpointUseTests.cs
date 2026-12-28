//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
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
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Breakpoints
{
    /// <summary>
    /// One break point switched off and on by its number (<c>setBreakpointEnabled</c>), and the
    /// count and last time each break point shows in its list.
    /// </summary>
    [TestFixture]
    public class DapBreakpointUseTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        private int SetInstruction(string address, string? condition = null)
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "0x100" },
                new InstructionBreakpoint { InstructionReference = address, Condition = condition });
            Assert.That(body.Breakpoints[1].Verified, Is.True, body.Breakpoints[1].Message);
            return body.Breakpoints[1].Id!.Value;
        }

        /// <summary>The machine runs one instruction and comes to the address. Says whether the session wants a stop.</summary>
        private bool ComeTo(uint address)
        {
            _machine.MockCpu.TriggerAccount(4);
            return _session.ShouldBreak(address);
        }

        private Breakpoint InstructionLine(int id)
        {
            DapResponse resp = _client.SendRequest(DapCommands.ListInstructionBreakpoints, new { });
            ListInstructionBreakpointsResponseBody list = DapClient.DeserializeBody<ListInstructionBreakpointsResponseBody>(resp);
            for (int i = 0; i < list.Breakpoints.Count; i++)
            {
                if (list.Breakpoints[i].Id == id) return list.Breakpoints[i];
            }
            Assert.Fail("no line with number " + id);
            return null!;
        }

        private Breakpoint DataLine(int id)
        {
            DapResponse resp = _client.SendRequest(DapCommands.ListDataBreakpoints, new { });
            ListDataBreakpointsResponseBody list = DapClient.DeserializeBody<ListDataBreakpointsResponseBody>(resp);
            for (int i = 0; i < list.Breakpoints.Count; i++)
            {
                if (list.Breakpoints[i].Id == id) return list.Breakpoints[i];
            }
            Assert.Fail("no line with number " + id);
            return null!;
        }

        [Test]
        public void ANewBreakPoint_IsOn_AndHasNotBeenReached()
        {
            int id = SetInstruction("0x200");

            Breakpoint line = InstructionLine(id);

            Assert.That(line.Enabled, Is.True);
            Assert.That(line.HitCount, Is.EqualTo(0));
            Assert.That(line.LastHitTime, Is.Null);
        }

        [Test]
        public void EachArrival_IsCounted_AndTheTimeIsKept()
        {
            int id = SetInstruction("0x200");
            DateTime before = DateTime.UtcNow;

            Assert.That(ComeTo(0x200), Is.True);
            Assert.That(ComeTo(0x200), Is.True);
            Assert.That(ComeTo(0x200), Is.True);

            Breakpoint line = InstructionLine(id);
            Assert.That(line.HitCount, Is.EqualTo(3));
            DateTime last = DateTime.Parse(line.LastHitTime!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            Assert.That(last.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(last, Is.GreaterThanOrEqualTo(before).And.LessThanOrEqualTo(DateTime.UtcNow));
        }

        [Test]
        public void AnArrivalWhereTheConditionDoesNotHold_IsCountedToo()
        {
            int id = SetInstruction("0x200", condition: "0");

            Assert.That(ComeTo(0x200), Is.False);
            Assert.That(ComeTo(0x200), Is.False);

            Assert.That(InstructionLine(id).HitCount, Is.EqualTo(2));
        }

        [Test]
        public void ASecondQuestionInsideTheSameInstruction_IsOneArrival()
        {
            int id = SetInstruction("0x200");

            Assert.That(ComeTo(0x200), Is.True);
            Assert.That(_session.ShouldBreak(0x200), Is.True);

            Assert.That(InstructionLine(id).HitCount, Is.EqualTo(1));
        }

        [Test]
        public void TheOtherBreakPoint_IsNotCounted()
        {
            int id = SetInstruction("0x200");
            int other = id - 1;

            ComeTo(0x200);

            Assert.That(InstructionLine(other).HitCount, Is.EqualTo(0));
        }

        [Test]
        public void SwitchedOff_ItDoesNotStop_IsNotCounted_AndStaysInTheList()
        {
            int id = SetInstruction("0x200");

            DapResponse answer = _client.SetBreakpointEnabled(id, enabled: false);

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(ComeTo(0x200), Is.False);
            Breakpoint line = InstructionLine(id);
            Assert.That(line.Enabled, Is.False);
            Assert.That(line.HitCount, Is.EqualTo(0));
            Assert.That(ComeTo(0x100), Is.True, "the other break point is untouched");
        }

        [Test]
        public void SwitchedOnAgain_ItStopsAgain_AndKeepsItsCount()
        {
            int id = SetInstruction("0x200");
            ComeTo(0x200);
            _client.SetBreakpointEnabled(id, enabled: false);
            ComeTo(0x200);

            _client.SetBreakpointEnabled(id, enabled: true);

            Assert.That(ComeTo(0x200), Is.True);
            Breakpoint line = InstructionLine(id);
            Assert.That(line.Enabled, Is.True);
            Assert.That(line.HitCount, Is.EqualTo(2));
        }

        [Test]
        public void ANumberThatIsNotThere_IsRefused()
        {
            SetInstruction("0x200");

            DapResponse answer = _client.SetBreakpointEnabled(99, enabled: false);

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Is.EqualTo("No instruction break point with number 99"));
        }

        [Test]
        public void AKindThatIsNotKnown_IsRefused()
        {
            int id = SetInstruction("0x200");

            DapResponse answer = _client.SendRequest(DapCommands.SetBreakpointEnabled,
                new SetBreakpointEnabledRequest { Kind = "source", BreakpointId = id, Enabled = false });

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Does.StartWith("Bad kind: source"));
        }

        [Test]
        public void WithoutAKind_TheNumberIsAnInstructionBreakPoint()
        {
            int id = SetInstruction("0x200");

            DapResponse answer = _client.SendRequest(DapCommands.SetBreakpointEnabled,
                new SetBreakpointEnabledRequest { BreakpointId = id, Enabled = false });

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(ComeTo(0x200), Is.False);
        }

        [Test]
        public void SettingTheListAnew_KeepsAnUnchangedBreakPoint_WithItsNumberCountAndSwitch()
        {
            int id = SetInstruction("0x200");
            ComeTo(0x200);
            _client.SetBreakpointEnabled(id, enabled: false);

            int again = SetInstruction("0x200");

            Assert.That(again, Is.EqualTo(id));
            Breakpoint line = InstructionLine(again);
            Assert.That(line.Enabled, Is.False);
            Assert.That(line.HitCount, Is.EqualTo(1));
            Assert.That(ComeTo(0x200), Is.False);
        }

        [Test]
        public void SettingTheListAnew_WithAnotherCondition_MakesANewBreakPoint_OnAndNotReached()
        {
            int id = SetInstruction("0x200");
            ComeTo(0x200);
            _client.SetBreakpointEnabled(id, enabled: false);

            int again = SetInstruction("0x200", condition: "1");

            Assert.That(again, Is.Not.EqualTo(id));
            Breakpoint line = InstructionLine(again);
            Assert.That(line.Enabled, Is.True);
            Assert.That(line.HitCount, Is.EqualTo(0));
            Assert.That(ComeTo(0x200), Is.True);
        }

        [Test]
        public void ABreakPointLeftOutOfTheNewList_IsGone_AndStartsAnewWhenItComesBack()
        {
            int id = SetInstruction("0x200");
            ComeTo(0x200);
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x100" });
            Assert.That(ComeTo(0x200), Is.False);

            int again = SetInstruction("0x200");

            Assert.That(again, Is.Not.EqualTo(id));
            Assert.That(InstructionLine(again).HitCount, Is.EqualTo(0));
        }

        [Test]
        public void TheList_SaysHowToSendEachBreakPointAgain()
        {
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x200", Condition = "PC == 0x200", HitCondition = ">2", LogMessage = "here" });
            int id = DapClient.DeserializeBody<ListInstructionBreakpointsResponseBody>(_client.SendRequest(DapCommands.ListInstructionBreakpoints, new { })).Breakpoints[0].Id!.Value;

            InstructionBreakpoint sent = InstructionLine(id).InstructionBreakpoint!;
            Assert.That(sent.InstructionReference, Is.EqualTo("0x200"));
            Assert.That(sent.Condition, Is.EqualTo("PC == 0x200"));
            Assert.That(sent.HitCondition, Is.EqualTo(">2"));
            Assert.That(sent.LogMessage, Is.EqualTo("here"));
        }

        /// <summary>One of each kind, and then the list as the list answer gives it, with one more.</summary>
        [Test]
        public void ADataListSentBackWithOneMore_KeepsTheOthers()
        {
            _client.SetDataBreakpoints(
                new DataBreakpoint { DataId = "io:0x1C", AccessType = DapDataAccessType.Write },
                new DataBreakpoint { DataId = "phys:0x40", AccessType = DapDataAccessType.Write, Condition = "VALUE == 7" },
                new DataBreakpoint { DataId = "reg:PC", Condition = "== 0x1234" });
            List<Breakpoint> before = DataList();
            Assert.That(before, Has.Count.EqualTo(3));
            Assert.That(WriteTheCell(), Is.True);
            Assert.That(WriteThePort(), Is.True);

            DataBreakpoint[] again = new DataBreakpoint[4];
            for (int i = 0; i < 3; i++) again[i] = before[i].DataBreakpoint!;
            again[3] = new DataBreakpoint { DataId = "phys:0x50", AccessType = DapDataAccessType.Read };
            SetBreakpointsResponseBody answer = _client.SetDataBreakpoints(again);

            for (int i = 0; i < 3; i++) Assert.That(answer.Breakpoints[i].Id, Is.EqualTo(before[i].Id), before[i].InstructionReference);
            Assert.That(answer.Breakpoints[3].Verified, Is.True);
            List<Breakpoint> after = DataList();
            Assert.That(after, Has.Count.EqualTo(4));
            int counted = 0;
            for (int i = 0; i < after.Count; i++) if (after[i].HitCount == 1) counted++;
            Assert.That(counted, Is.EqualTo(2), "the port and the cell were each reached once");
            Assert.That(_machine.MockCpu.GetArmedRegisterWatches(), Has.Length.EqualTo(1));

            _client.SetDataBreakpoints(after[0].DataBreakpoint!);
            Assert.That(DataList(), Has.Count.EqualTo(1));
            Assert.That(_machine.MockCpu.GetArmedRegisterWatches(), Is.Empty);
        }

        /// <summary>A register stop somebody else took off the CPU is set again, not taken as still there.</summary>
        [Test]
        public void ARegisterStopThatIsNoLongerOnTheCpu_IsSetAgain()
        {
            DataBreakpoint stop = new DataBreakpoint { DataId = "reg:PC" };
            _client.SetDataBreakpoints(stop);
            _machine.MockCpu.ClearRegisterWatches();

            _client.SetDataBreakpoints(stop);

            Assert.That(_machine.MockCpu.GetArmedRegisterWatches(), Has.Length.EqualTo(1));
        }

        private List<Breakpoint> DataList()
        {
            return DapClient.DeserializeBody<ListDataBreakpointsResponseBody>(_client.SendRequest(DapCommands.ListDataBreakpoints, new { })).Breakpoints;
        }

        // ── break points on data ────────────────────────────────────────────

        private int SetIo()
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(new DataBreakpoint { DataId = "io:0x1C", AccessType = DapDataAccessType.Write });
            Assert.That(body.Breakpoints[0].Verified, Is.True, body.Breakpoints[0].Message);
            return body.Breakpoints[0].Id!.Value;
        }

        /// <summary>One instruction that writes the port. Says whether the machine was stopped, and lets it run on.</summary>
        private bool WriteThePort()
        {
            _machine.MockCpu.TriggerAccount(4);
            _machine.Bus.WriteIO(0x1C, 1);
            bool stopped = _machine.MockCpu.StopMode != RetroCore.CPU.Base.StopMode.NONE;
            if (stopped) _machine.MockCpu.TriggerResume();
            return stopped;
        }

        [Test]
        public void ABreakPointOnAnIoPort_IsCounted_AndCanBeSwitchedOffAndOn()
        {
            int id = SetIo();

            Assert.That(WriteThePort(), Is.True);
            Assert.That(DataLine(id).HitCount, Is.EqualTo(1));
            Assert.That(DataLine(id).Enabled, Is.True);

            DapResponse answer = _client.SetBreakpointEnabled(id, enabled: false, data: true);
            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(WriteThePort(), Is.False);
            Assert.That(DataLine(id).HitCount, Is.EqualTo(1));
            Assert.That(DataLine(id).Enabled, Is.False);

            _client.SetBreakpointEnabled(id, enabled: true, data: true);
            Assert.That(WriteThePort(), Is.True);
            Assert.That(DataLine(id).HitCount, Is.EqualTo(2));
        }

        [Test]
        public void ABreakPointOnMemory_IsCounted_AndCanBeSwitchedOffAndOn()
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(new DataBreakpoint { DataId = "phys:0x40", AccessType = DapDataAccessType.Write });
            Assert.That(body.Breakpoints[0].Verified, Is.True, body.Breakpoints[0].Message);
            int id = body.Breakpoints[0].Id!.Value;

            Assert.That(WriteTheCell(), Is.True);
            Assert.That(DataLine(id).HitCount, Is.EqualTo(1));

            _client.SetBreakpointEnabled(id, enabled: false, data: true);
            Assert.That(WriteTheCell(), Is.False);
            Assert.That(DataLine(id).HitCount, Is.EqualTo(1));
            Assert.That(DataLine(id).Enabled, Is.False);

            _client.SetBreakpointEnabled(id, enabled: true, data: true);
            Assert.That(WriteTheCell(), Is.True);
            Assert.That(DataLine(id).HitCount, Is.EqualTo(2));
            Assert.That(DataLine(id).LastHitTime, Is.Not.Null);
        }

        private bool WriteTheCell()
        {
            _machine.MockCpu.TriggerAccount(4);
            _machine.Bus.WriteMemory(0x40, 7);
            bool stopped = _machine.MockCpu.StopMode != RetroCore.CPU.Base.StopMode.NONE;
            if (stopped) _machine.MockCpu.TriggerResume();
            return stopped;
        }

        [Test]
        public void ADataNumberThatIsNotThere_IsRefused_AndAnInstructionNumberIsNotTakenForIt()
        {
            int instruction = SetInstruction("0x200");

            DapResponse answer = _client.SetBreakpointEnabled(instruction, enabled: false, data: true);

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Does.StartWith("No break point on memory or on an I/O port with number " + instruction));
            Assert.That(ComeTo(0x200), Is.True, "the instruction break point with the same number is still on");
        }
    }
}
