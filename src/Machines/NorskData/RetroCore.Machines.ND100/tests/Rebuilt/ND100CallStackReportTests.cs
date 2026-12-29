//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// What the ND-100 CPU tells the debugger's call stack: a JPL that saves the link is a call,
    /// and putting the L register back into P (EXIT, or a jump to the address in L) is the return.
    /// The debugger's stack view and "step out" are built on these reports.
    /// </summary>
    [TestFixture]
    public class ND100CallStackReportTests
    {
        /// <summary>JPL *+10 : octal 134010.</summary>
        private const ushort JplRelative = 0xB808;

        /// <summary>EXIT = COPY SL DP : octal 146142, the L register into P.</summary>
        private const ushort Exit = 0xCC62;

        /// <summary>COPY SL DA : octal 146145, the L register into A. No return.</summary>
        private const ushort CopyLinkToA = 0xCC65;

        /// <summary>COPY SA DP : octal 146152, the A register into P. A jump, no return through the link.</summary>
        private const ushort CopyAToP = 0xCC6A;

        private const ushort ProgramAddress = 0x0600;
        private const ushort SubroutineAddress = 0x0608;

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;
        private RecordingCallStack _calls = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _regs = (Registers)_cpu.CpuRegisters;
            _calls = new RecordingCallStack();
            _cpu.CallStack = _calls;
        }

        private void Put(ushort address, ushort word)
        {
            _cpu.WriteVirtualMemory(address, word, CpuND100.PageTable.StandardPageTable);
        }

        private void RunFrom(ushort address, int instructions)
        {
            _regs.currentRegisters.P = address;
            _regs.runState = Registers.STATE.RUN;
            _machine.Run(instructions);
        }

        [Test]
        public void Jpl_IsReportedAsACall_WithTheAddressItComesBackTo()
        {
            Put(ProgramAddress, JplRelative);

            RunFrom(ProgramAddress, 1);

            Assert.That(_calls.Events, Is.EqualTo(new[] { "call from 0600 back to 0601" }));
        }

        [Test]
        public void Exit_IsReportedAsTheReturn()
        {
            Put(ProgramAddress, JplRelative);
            Put(SubroutineAddress, Exit);

            RunFrom(ProgramAddress, 2);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(ProgramAddress + 1), "EXIT came back to the word after the JPL");
            Assert.That(_calls.Events, Is.EqualTo(new[] { "call from 0600 back to 0601", "return to 0601" }));
        }

        [Test]
        public void CopyOfTheLinkIntoAnotherRegister_IsNoReturn()
        {
            Put(ProgramAddress, CopyLinkToA);

            RunFrom(ProgramAddress, 1);

            Assert.That(_calls.Events, Is.Empty);
        }

        [Test]
        public void CopyOfAnotherRegisterIntoP_IsNoReturn()
        {
            Put(ProgramAddress, CopyAToP);
            _regs.currentRegisters.A = 0x0700;

            RunFrom(ProgramAddress, 1);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(0x0700), "the copy into P is a jump");
            Assert.That(_calls.Events, Is.Empty);
        }

        /// <summary>Writes down every call and return the CPU reports.</summary>
        private sealed class RecordingCallStack : ICallStackTracker
        {
            public readonly List<string> Events = new List<string>();

            private readonly List<uint> _frames = new List<uint>();

            public int Depth => _frames.Count;

            public void OnCall(uint callerPc, uint targetPc, uint returnPc)
            {
                _frames.Add(callerPc);
                Events.Add("call from " + callerPc.ToString("X4") + " back to " + returnPc.ToString("X4"));
            }

            public void OnCallOnStack(uint callerPc, uint targetPc, uint returnPc, uint returnSlot)
            {
                OnCall(callerPc, targetPc, returnPc);
            }

            public void OnReturn(uint toPc)
            {
                if (_frames.Count > 0) _frames.RemoveAt(_frames.Count - 1);
                Events.Add("return to " + toPc.ToString("X4"));
            }

            public void OnReturnFromStack(uint toPc, uint stackPointer)
            {
                OnReturn(toPc);
            }

            public void Clear()
            {
                _frames.Clear();
            }

            public IReadOnlyList<uint> GetFrames() => _frames;

            public uint? GetStepOutTarget() => null;
        }
    }
}
