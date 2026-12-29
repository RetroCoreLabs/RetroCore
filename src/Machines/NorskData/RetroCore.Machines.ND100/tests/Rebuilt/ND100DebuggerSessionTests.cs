//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100 machine run through a debugger session: break points with a condition and
    /// with a hit count, step over a subroutine call, step out of a subroutine.
    /// </summary>
    /// <remarks>
    /// The program counts in the A register and calls a subroutine once per round:
    /// <code>
    /// 0600  SAA 0      A := 0                    octal 170400
    /// 0601  AAA 1      A := A + 1   (loop head)  octal 172401
    /// 0602  JPL *+3    call 0605                 octal 134003
    /// 0603  JMP *-2    back to 0601              octal 124376
    /// 0605  AAA 0      (the subroutine's body)   octal 172400
    /// 0606  EXIT       COPY SL DP                octal 146142
    /// </code>
    /// The instruction codes are the ones in the CPU's own instruction table.
    /// </remarks>
    [TestFixture]
    public class ND100DebuggerSessionTests
    {
        private const ushort Start = 0x0600;
        private const ushort LoopHead = 0x0601;
        private const ushort CallAddress = 0x0602;
        private const ushort AfterCall = 0x0603;
        private const ushort Subroutine = 0x0605;
        private const ushort DataWord = 0x0700;

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;
        private long _instructionsAtStart;
        private readonly System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Events.StoppedEventBody> _stops = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Events.StoppedEventBody>();

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _regs = (Registers)_cpu.CpuRegisters;

            Put(0x0600, 0xF100);
            Put(0x0601, 0xF501);
            Put(0x0602, 0xB803);
            Put(0x0603, 0xA8FE);
            Put(0x0605, 0xF500);
            Put(0x0606, 0xCC62);
            _regs.currentRegisters.P = Start;
            _regs.runState = Registers.STATE.RUN;

            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _instructionsAtStart = _cpu.TotalInstructionsExecuted;
            _stops.Clear();
            _client.Stopped += body => { lock (_stops) _stops.Add(body); };
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        private void Put(ushort address, ushort word)
        {
            _cpu.WriteVirtualMemory(address, word, CpuND100.PageTable.StandardPageTable);
        }

        private Breakpoint SetBreakPoint(ushort address, string? condition = null, string? hitCondition = null)
        {
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(new InstructionBreakpoint
            {
                InstructionReference = "0x" + address.ToString("X"),
                Condition = condition,
                HitCondition = hitCondition,
            });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            return body.Breakpoints[0];
        }

        /// <summary>Runs until the CPU stops, at most <paramref name="instructions"/> instructions.</summary>
        private bool RunUntilStopped(int instructions)
        {
            _machine.Run(instructions);
            return _cpu.StopMode != StopMode.NONE;
        }

        [Test]
        public void TheProgramItself_CountsAndCalls()
        {
            // No break point: after 1 + 5 * 5 instructions the loop has gone round five times.
            _machine.Run(26);

            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(5));
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(LoopHead));
        }

        [Test]
        public void JoiningARunningMachine_ThenContinue_ThenLeaving_NeverStopsIt()
        {
            _machine.Run(26);

            _client.Attach(stop: false);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), "after attach");
            _machine.Run(25);
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(10), "five more rounds");

            _client.Continue();
            _machine.Run(25);
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(15), "continue changes nothing");

            _client.Disconnect();
            _machine.Run(25);
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(20), "nor does leaving");
            Assert.That(_regs.runState, Is.EqualTo(Registers.STATE.RUN));
        }

        [Test]
        public void ABreakPointWithACondition_StopsOnlyWhenTheConditionHolds()
        {
            Assert.That(SetBreakPoint(LoopHead, "A == 3").Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(LoopHead));
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(3));
        }

        [Test]
        public void AConditionThatNeverHolds_NeverStops()
        {
            Assert.That(SetBreakPoint(LoopHead, "A == 3 && A == 4").Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.False);
        }

        [Test]
        public void ABreakPointWithAHitCount_StopsOnThatArrival()
        {
            // The loop head is reached with A = 0, 1, 2, 3, ...: the fourth arrival has A = 3.
            Assert.That(SetBreakPoint(LoopHead, null, "==4").Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(LoopHead));
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(3));
        }

        [Test]
        public void AfterContinue_AConditionOnEveryRound_StopsOnTheNextRound()
        {
            Assert.That(SetBreakPoint(LoopHead, "A >= 2").Verified, Is.True);
            Assert.That(RunUntilStopped(1000), Is.True);
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(2));

            _client.Continue();
            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(LoopHead));
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(3));
        }

        [Test]
        public void SquareBrackets_GiveTheWhole16BitWordAtTheAddress()
        {
            Put(DataWord, 0x1234);
            Assert.That(SetBreakPoint(LoopHead, "[0x700] == 0x1234 && A >= 2").Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.True);
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(2));
        }

        [Test]
        public void SquareBrackets_AWordThatDiffersInItsUpperHalf_IsAnotherValue()
        {
            Put(DataWord, 0x5634);
            Assert.That(SetBreakPoint(LoopHead, "[0x700] == 0x1234 || [0x700] == 0x34").Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.False);
        }

        [Test]
        public void TheMachinesMemoryCell_IsTheWord_AndRefusesAnAddressAbove16Bits()
        {
            Put(DataWord, 0xBEEF);

            Assert.That(_machine.TryReadDebugMemoryCell(DataWord, out ulong word), Is.True);
            Assert.That(word, Is.EqualTo(0xBEEFul));
            Assert.That(_machine.TryReadDebugMemoryCell(0x10000 + DataWord, out _), Is.False);
        }

        /// <summary>
        /// A second program, which stores A into the word at 0700 once per round:
        /// <code>
        /// 0680  SAA 0        A := 0                 octal 170400
        /// 0681  AAA 1        A := A + 1             octal 172401
        /// 0682  STA *+176    store A in word 0700   octal 004176
        /// 0683  JMP *-2      back to 0681           octal 124376
        /// </code>
        /// </summary>
        private void PutTheStoringProgramAndGoThere()
        {
            Put(0x0680, 0xF100);
            Put(0x0681, 0xF501);
            Put(0x0682, 0x087E);
            Put(0x0683, 0xA8FE);
            _regs.currentRegisters.P = 0x0680;
        }

        private Breakpoint WatchWritesToTheDataWord(string? condition, string? hitCondition)
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(new DataBreakpoint
            {
                DataId = "0x700",
                AccessType = RetroCore.Debugger.Dap.Protocol.Enums.DapDataAccessType.Write,
                Condition = condition,
                HitCondition = hitCondition,
            });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            return body.Breakpoints[0];
        }

        [Test]
        public void TheStoringProgramItself_StoresTheCount()
        {
            PutTheStoringProgramAndGoThere();

            _machine.Run(1 + 3 * 5);

            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_machine.TryReadDebugMemoryCell(DataWord, out ulong word), Is.True);
            Assert.That(word, Is.EqualTo(5ul));
        }

        [Test]
        public void ABreakPointOnMemory_WithoutCondition_StopsOnTheFirstWrite()
        {
            PutTheStoringProgramAndGoThere();
            Assert.That(WatchWritesToTheDataWord(null, null).Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.A, Is.EqualTo(1));
        }

        [Test]
        public void ABreakPointOnMemory_WithACondition_StopsOnTheWriteMadeWhileItHolds()
        {
            PutTheStoringProgramAndGoThere();
            Assert.That(WatchWritesToTheDataWord("A == 3", null).Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.A, Is.EqualTo(3));
        }

        [Test]
        public void ABreakPointOnMemory_WithAHitCount_StopsOnThatWrite()
        {
            PutTheStoringProgramAndGoThere();
            Assert.That(WatchWritesToTheDataWord(null, "==4").Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.A, Is.EqualTo(4));
        }

        private string LastStopDescription()
        {
            lock (_stops)
            {
                Assert.That(_stops, Is.Not.Empty, "no stop message came");
                return _stops[_stops.Count - 1].Description ?? "";
            }
        }

        [Test]
        public void TheStopMessageOfAWrite_ShowsTheWholeWordBeingWritten()
        {
            PutTheStoringProgramAndGoThere();
            WatchWritesToTheDataWord(null, "==3");

            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(LastStopDescription(), Is.EqualTo("Watchpoint at 0x700: write 0x0003"));
        }

        [Test]
        public void AConditionOnTheValueWritten_StopsOnTheWriteOfThatValue()
        {
            PutTheStoringProgramAndGoThere();
            Assert.That(WatchWritesToTheDataWord("VALUE == 5 && ADDRESS == 0x700", null).Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.A, Is.EqualTo(5));
            // The question is asked before the write, but the instruction is run to its end, as
            // the old ND-100 debugger did: the machine stands after the store, with the word written.
            Assert.That(_machine.TryReadDebugMemoryCell(DataWord, out ulong word), Is.True);
            Assert.That(word, Is.EqualTo(5ul));
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(0x0683));
        }

        /// <summary>
        /// "Stop when the value changes": a write break point whose condition holds the value
        /// being written against what stands there. The program stores 7 twice over a word that
        /// holds 7 already, then 9:
        /// <code>
        /// 0680  SAA 7        octal 170407
        /// 0681  STA *+177    word 0700   octal 004177
        /// 0682  STA *+176    word 0700   octal 004176
        /// 0683  SAA 11       A := 9      octal 170411
        /// 0684  STA *+174    word 0700   octal 004174
        /// </code>
        /// </summary>
        [Test]
        public void AConditionHoldingTheNewValueAgainstTheOld_StopsOnlyOnTheWriteThatChangesTheWord()
        {
            Put(DataWord, 7);
            Put(0x0680, 0xF107);
            Put(0x0681, 0x087F);
            Put(0x0682, 0x087E);
            Put(0x0683, 0xF109);
            Put(0x0684, 0x087C);
            _regs.currentRegisters.P = 0x0680;
            Assert.That(WatchWritesToTheDataWord("VALUE != [ADDRESS]", null).Verified, Is.True);

            Assert.That(RunUntilStopped(5), Is.True);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(0x0685), "the two stores of the same value did not stop");
            Assert.That(LastStopDescription(), Is.EqualTo("Watchpoint at 0x700: write 0x0009"));
            lock (_stops) Assert.That(_stops, Has.Count.EqualTo(1));
        }

        [Test]
        public void AWriteOfTheUpperHalf_IsReportedAsTheWholeWordItLeaves()
        {
            Put(DataWord, 0x1234);
            WatchWritesToTheDataWord(null, null);

            _cpu.WriteVirtualMemory(DataWord, 0x00AB, CpuND100.PageTable.StandardPageTable, CpuND100.WriteMode.MSB);

            Assert.That(LastStopDescription(), Is.EqualTo("Watchpoint at 0x700: write 0xAB34"));
            Assert.That(_machine.TryReadDebugMemoryCell(DataWord, out ulong word), Is.True);
            Assert.That(word, Is.EqualTo(0xAB34ul), "the stop message and the memory after the write agree");
        }

        [Test]
        public void AWriteOfTheLowerHalf_IsReportedAsTheWholeWordItLeaves()
        {
            Put(DataWord, 0x1234);
            WatchWritesToTheDataWord(null, null);

            _cpu.WriteVirtualMemory(DataWord, 0x00CD, CpuND100.PageTable.StandardPageTable, CpuND100.WriteMode.LSB);

            Assert.That(LastStopDescription(), Is.EqualTo("Watchpoint at 0x700: write 0x12CD"));
            Assert.That(_machine.TryReadDebugMemoryCell(DataWord, out ulong word), Is.True);
            Assert.That(word, Is.EqualTo(0x12CDul), "the stop message and the memory after the write agree");
        }

        [Test]
        public void ABreakPointWithALogMessage_WritesALineEachRound_AndTheProgramRunsOn()
        {
            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            _client.Output += body => { lock (lines) lines.Add(body.Output ?? ""); };
            SetBreakpointsResponseBody body = _client.SetInstructionBreakpoints(new InstructionBreakpoint
            {
                InstructionReference = "0x" + CallAddress.ToString("X"),
                LogMessage = "round {A} at {PC}, level {PIL}",
            });
            Assert.That(body.Breakpoints[0].Verified, Is.True, body.Breakpoints[0].Message);

            // SAA 0, then three rounds of AAA 1 / JPL / AAA 0 / EXIT / JMP.
            Assert.That(RunUntilStopped(1 + 3 * 5), Is.False, "a log message does not stop the machine");

            lock (lines)
            {
                Assert.That(lines, Is.EqualTo(new[]
                {
                    "round 0x1 at 0x602, level 0x0\n",
                    "round 0x2 at 0x602, level 0x0\n",
                    "round 0x3 at 0x602, level 0x0\n",
                }));
            }
        }

        /// <summary>
        /// A program that writes the letter A to the console terminal's output data port
        /// (305 octal = 0xC5), again and again:
        /// <code>
        /// 0680  SAA 101      A := 0x41              octal 170501
        /// 0681  IOX 305      write A to port 305    octal 164305
        /// 0682  JMP *-1      back to 0681           octal 124377
        /// </code>
        /// </summary>
        private void PutTheProgramThatWritesToAPortAndGoThere()
        {
            Put(0x0680, 0xF141);
            Put(0x0681, 0xE8C5);
            Put(0x0682, 0xA8FF);
            _regs.currentRegisters.P = 0x0680;
        }

        private Breakpoint WatchThePort(RetroCore.Debugger.Dap.Protocol.Enums.DapDataAccessType access, string? hitCondition = null)
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(new DataBreakpoint
            {
                DataId = "io:0xC5",
                AccessType = access,
                HitCondition = hitCondition,
            });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            return body.Breakpoints[0];
        }

        [Test]
        public void TheProgramThatWritesToAPort_RunsWithoutAStop_WhenNothingIsWatched()
        {
            PutTheProgramThatWritesToAPortAndGoThere();

            Assert.That(RunUntilStopped(1 + 2 * 4), Is.False);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(0x0681), "four rounds of the loop were run");
        }

        [Test]
        public void ABreakPointOnAnIoPort_StopsOnTheIoxThatWritesIt_WithTheWordWritten()
        {
            PutTheProgramThatWritesToAPortAndGoThere();
            Breakpoint answer = WatchThePort(RetroCore.Debugger.Dap.Protocol.Enums.DapDataAccessType.Write);
            Assert.That(answer.Verified, Is.True, answer.Message);

            Assert.That(RunUntilStopped(100), Is.True);

            Assert.That(LastStopDescription(), Is.EqualTo("I/O port 0xC5: write 0x0041"));
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(0x0682), "the IOX was run to its end");
        }

        [Test]
        public void ABreakPointOnAnIoPort_WithAHitCount_StopsOnThatWrite()
        {
            PutTheProgramThatWritesToAPortAndGoThere();
            WatchThePort(RetroCore.Debugger.Dap.Protocol.Enums.DapDataAccessType.Write, "==3");

            Assert.That(RunUntilStopped(100), Is.True);

            // SAA, then IOX and JMP twice, then the third IOX.
            Assert.That(_cpu.TotalInstructionsExecuted - _instructionsAtStart, Is.EqualTo(1 + 2 * 2 + 1));
        }

        [Test]
        public void AReadBreakPointOnAnIoPort_DoesNotStopOnAWrite()
        {
            PutTheProgramThatWritesToAPortAndGoThere();
            WatchThePort(RetroCore.Debugger.Dap.Protocol.Enums.DapDataAccessType.Read);

            Assert.That(RunUntilStopped(100), Is.False);
        }

        [Test]
        public void LaunchWithAProgramFile_PutsItsBytesInMemoryFromAddressZero_AndTheProgramCounterThere()
        {
            // SAA 101, then JMP * (stay): the two words 0xF141 and 0xA800, high byte first.
            byte[] content = { 0xF1, 0x41, 0xA8, 0x00 };
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nd100-launch-" + System.Guid.NewGuid().ToString("N") + ".raw");
            System.IO.File.WriteAllBytes(file, content);
            try
            {
                RetroCore.Debugger.Dap.Protocol.Messages.DapResponse answer = _client.SendRequest(
                    RetroCore.Debugger.Dap.Protocol.Constants.DapCommands.Launch,
                    new RetroCore.Debugger.Dap.Protocol.Requests.LaunchRequest { Program = file, StopOnEntry = true });

                Assert.That(answer.Success, Is.True, answer.Message);
                for (uint i = 0; i < content.Length; i++)
                {
                    Assert.That(_machine.Bus.ReadMemory(i), Is.EqualTo(content[i]), "byte " + i);
                }
                Assert.That(_regs.currentRegisters.P, Is.EqualTo(0));
                Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped at entry");

                // The loaded program runs: one instruction puts 0x41 into A.
                _cpu.ClearStopMode();
                _machine.Run(1);
                Assert.That(_regs.currentRegisters.A, Is.EqualTo(0x41));
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }

        [Test]
        public void LaunchWithAProgramFileThatIsNotThere_IsRefused_AndChangesNothing()
        {
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nd100-launch-" + System.Guid.NewGuid().ToString("N") + ".raw");

            RetroCore.Debugger.Dap.Protocol.Messages.DapResponse answer = _client.SendRequest(
                RetroCore.Debugger.Dap.Protocol.Constants.DapCommands.Launch,
                new RetroCore.Debugger.Dap.Protocol.Requests.LaunchRequest { Program = file });

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Is.EqualTo("Failed to load program: " + file));
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(Start));
        }

        private RetroCore.Debugger.Dap.Protocol.Types.Breakpoint InstructionBreakPointLine(int id)
        {
            RetroCore.Debugger.Dap.Protocol.Messages.DapResponse resp = _client.SendRequest(
                RetroCore.Debugger.Dap.Protocol.Constants.DapCommands.ListInstructionBreakpoints, new { });
            ListInstructionBreakpointsResponseBody list = DapClient.DeserializeBody<ListInstructionBreakpointsResponseBody>(resp);
            for (int i = 0; i < list.Breakpoints.Count; i++)
            {
                if (list.Breakpoints[i].Id == id) return list.Breakpoints[i];
            }
            Assert.Fail("no break point with number " + id);
            return null!;
        }

        [Test]
        public void TheMemoryView_ShowsTheSizeOfTheMachinesMemory()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            int reference = 0;
            for (int i = 0; i < scopes.Scopes.Count; i++)
            {
                if (scopes.Scopes[i].Name == "Memory") reference = scopes.Scopes[i].VariablesReference;
            }
            Assert.That(reference, Is.GreaterThan(0), "no Memory view");

            VariablesResponseBody vars = _client.Variables(reference);

            Assert.That(vars.Variables.Count, Is.EqualTo(1));
            // The machine starts with 2 MB of memory (2 * 1024 * 1024 bytes).
            Assert.That(vars.Variables[0].Name, Is.EqualTo("Memory"));
            Assert.That(vars.Variables[0].Value, Is.EqualTo("Size: 2097152 bytes"));
        }

        [Test]
        public void ABreakPoint_CountsEachTimeTheLoopComesToIt_AndCanBeSwitchedOffAndOn()
        {
            int id = SetBreakPoint(LoopHead, "A == 3").Id!.Value;

            // The loop comes to its head with A = 0, 1, 2 and 3: four times, the fourth stops.
            Assert.That(RunUntilStopped(1000), Is.True);
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(3));
            Assert.That(InstructionBreakPointLine(id).HitCount, Is.EqualTo(4));

            // Switched off: 40 rounds of the loop (5 instructions each) without a stop or a count.
            Assert.That(_client.SetBreakpointEnabled(id, enabled: false).Success, Is.True);
            _cpu.ClearStopMode();
            Assert.That(RunUntilStopped(200), Is.False);
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(LoopHead));
            Assert.That(InstructionBreakPointLine(id).HitCount, Is.EqualTo(4));
            Assert.That(InstructionBreakPointLine(id).Enabled, Is.False);

            // Switched on again: five more rounds are five more times at the head (A is past 3,
            // so none of them stops).
            Assert.That(_client.SetBreakpointEnabled(id, enabled: true).Success, Is.True);
            Assert.That(RunUntilStopped(25), Is.False);
            Assert.That(InstructionBreakPointLine(id).HitCount, Is.EqualTo(9));
            Assert.That(InstructionBreakPointLine(id).LastHitTime, Is.Not.Null);
        }

        [Test]
        public void AConditionOnTheValue_OnABreakPointOnAnInstruction_IsRefused()
        {
            Breakpoint answer = SetBreakPoint(LoopHead, "VALUE == 5");

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.Contain("VALUE"));
        }

        [Test]
        public void ABreakPointOnMemory_WithAConditionThatNeverHolds_NeverStops()
        {
            PutTheStoringProgramAndGoThere();
            Assert.That(WatchWritesToTheDataWord("A == 3 && A == 4", null).Verified, Is.True);

            Assert.That(RunUntilStopped(1000), Is.False);
        }

        [Test]
        public void AConditionNamingARegisterTheNd100DoesNotHave_IsRefused()
        {
            Breakpoint answer = SetBreakPoint(LoopHead, "NOSUCH == 1");

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.Contain("NOSUCH"));
        }

        [TestCase("A")]
        [TestCase("B")]
        [TestCase("D")]
        [TestCase("T")]
        [TestCase("X")]
        [TestCase("L")]
        [TestCase("P")]
        [TestCase("STS")]
        [TestCase("PIL")]
        public void TheNd100RegisterNames_AreKnownInAConditions(string register)
        {
            Breakpoint answer = SetBreakPoint(LoopHead, register + " == " + register);

            Assert.That(answer.Verified, Is.True, answer.Message);
        }

        [Test]
        public void StepOver_OnTheCall_RunsTheSubroutine_AndStopsAtTheWordAfterTheCall()
        {
            SetBreakPoint(CallAddress);
            Assert.That(RunUntilStopped(1000), Is.True);
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(CallAddress));

            _client.Next(threadId: 1);
            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(AfterCall));
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(1), "still the first round");
        }

        [Test]
        public void StepOver_UnderItsOldName_RunsTheSubroutineToo()
        {
            SetBreakPoint(CallAddress);
            Assert.That(RunUntilStopped(1000), Is.True);

            RetroCore.Debugger.Dap.Protocol.Messages.DapResponse answer = _client.SendRequest(
                RetroCore.Debugger.Dap.Protocol.Constants.DapCommands.StepOverOld,
                new RetroCore.Debugger.Dap.Protocol.Requests.NextRequest { ThreadId = 1 });
            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(answer.Command, Is.EqualTo("stepOver"), "the answer carries the name that was sent");
            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(AfterCall));
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(1), "still the first round");
        }

        [Test]
        public void StepOver_LeavesNoBreakPointBehind()
        {
            SetBreakPoint(CallAddress);
            RunUntilStopped(1000);
            _client.Next(threadId: 1);
            RunUntilStopped(1000);
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(AfterCall));

            _client.SetInstructionBreakpoints();
            _client.Continue();

            Assert.That(RunUntilStopped(1000), Is.False, "the one-time stop after the call is used up");
        }

        [Test]
        public void StepOut_InsideTheSubroutine_StopsAtTheWordAfterTheCall()
        {
            SetBreakPoint(Subroutine);
            Assert.That(RunUntilStopped(1000), Is.True);
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(Subroutine));

            _client.StepOut(threadId: 1);
            Assert.That(RunUntilStopped(1000), Is.True);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(AfterCall));
            Assert.That(_regs.currentRegisters.A, Is.EqualTo(1), "still the first round");
        }

        [Test]
        public void AfterStepOut_TheCallStackIsEmptyAgain()
        {
            SetBreakPoint(Subroutine);
            RunUntilStopped(1000);
            Assert.That(_cpu.CallStack!.GetStepOutTarget(), Is.EqualTo((uint)AfterCall));

            _client.StepOut(threadId: 1);
            RunUntilStopped(1000);

            Assert.That(_cpu.CallStack!.GetStepOutTarget(), Is.Null);
        }
    }
}
