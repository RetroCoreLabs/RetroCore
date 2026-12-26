// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    [Timeout(5000)]
    public class ExceptionHandlingTests
    {
        private MockSystemBus _bus = null!;
        private CpuState _state;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _state = default;
            _state.Bus = _bus;
            _state.AddressMask = 0x00FFFFFF;
            _state.SupervisorFlag = 1;
            _state.SSP = 0x10000; // Stack at 64K
            RegisterAccess.WriteA(ref _state, 7, _state.SSP);
            _state.PC = 0x1000;
        }

        [Test]
        public void ProcessException_PushesStackFrame()
        {
            // Set up handler vector for IllegalInstruction (vector 4)
            _bus.WriteLong(0x10, 0x00002000); // Vector 4 handler at 0x2000

            // Illegal-instruction is an INSTRUCTION-FAULT vector: the 68K stacks the
            // address of the FAULTING instruction (PPC), not the next one (PC).
            // ExecuteOne would set PPC=PC before dispatch; here we call ProcessException
            // directly, so seed PPC explicitly to the faulting-instruction address.
            _state.PPC = 0x1000;

            // Set some flags to verify SR is saved
            _state.NFlag = 0x80; // N set
            _state.NotZFlag = 0; // Z set

            ExceptionHandling.ProcessException(ref _state, TrapVector.IllegalInstruction);

            // PC should be loaded from vector
            Assert.That(_state.PC, Is.EqualTo(0x2000u));

            // Stack should have been decremented by 6 (4 for PC + 2 for SR)
            uint newSP = RegisterAccess.ReadA(ref _state, 7);
            Assert.That(newSP, Is.EqualTo(0x10000u - 6));

            // Verify stacked PC (at SP+2, after the SR word)
            uint stackedPC = _bus.ReadMemory32(newSP + 2);
            Assert.That(stackedPC, Is.EqualTo(0x1000u));

            // Trace should be cleared
            Assert.That(_state.TraceFlag, Is.EqualTo(0));
        }

        [Test]
        public void ProcessException_EntersSupervisorMode()
        {
            // Start in user mode
            _state.SupervisorFlag = 0;
            _state.USP = 0x8000;
            _state.SSP = 0x10000;

            // Set up handler vector
            _bus.WriteLong(0x10, 0x00002000); // Vector 4

            ExceptionHandling.ProcessException(ref _state, TrapVector.IllegalInstruction);

            Assert.That(_state.SupervisorFlag, Is.Not.EqualTo(0), "Should be in supervisor mode");
        }

        [Test]
        public void ProcessInterrupt_SetsNewInterruptMask()
        {
            _state.InterruptMask = 0;

            // Set up autovector handler (level 3 = vector 27)
            _bus.WriteLong(27 * 4, 0x00003000);

            ExceptionHandling.ProcessInterrupt(ref _state, 3, 27);

            Assert.That(_state.InterruptMask, Is.EqualTo(3));
            Assert.That(_state.PC, Is.EqualTo(0x3000u));
        }

        [Test]
        public void ProcessInterrupt_ClearsStopFlag()
        {
            _state.StopFlag = 1;
            _bus.WriteLong(25 * 4, 0x00004000); // Level 1 vector

            ExceptionHandling.ProcessInterrupt(ref _state, 1, 25);

            Assert.That(_state.StopFlag, Is.EqualTo(0));
        }

        [Test]
        public void ProcessTrap_UsesCorrectVector()
        {
            // TRAP #0 = vector 32
            _bus.WriteLong(32 * 4, 0x00005000);

            ExceptionHandling.ProcessTrap(ref _state, 0);

            Assert.That(_state.PC, Is.EqualTo(0x5000u));
        }

        [Test]
        public void ProcessTrap_15_UsesVector47()
        {
            // TRAP #15 = vector 47
            _bus.WriteLong(47 * 4, 0x00006000);

            ExceptionHandling.ProcessTrap(ref _state, 15);

            Assert.That(_state.PC, Is.EqualTo(0x6000u));
        }

        [Test]
        public void ExecuteOneSafe_HandlesIllegalOpcode()
        {
            // Set up vectors
            _bus.WriteLong(0, 0x00010000); // SSP
            _bus.WriteLong(4, 0x00001000); // PC
            _bus.WriteLong(0x10, 0x00002000); // Illegal instruction handler

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();

            // Write illegal opcode
            _bus.WriteWord(0x1000, 0x4AFC);

            // Should not throw — exception is caught and processed
            int cycles = cpu.ExecuteOneSafe();
            Assert.That(cycles, Is.GreaterThan(0));
            Assert.That(cpu.State.PC, Is.EqualTo(0x2000u));
        }

        // ── ExceptionEntered observer hook ────────────────────────────────

        [Test]
        public void ExceptionEntered_FiresOnGroup1Exception_WithCorrectPcVectorAndZeroFaultAddress()
        {
            _bus.WriteLong(0x10, 0x00002000); // Vector 4 (Illegal) handler at 0x2000

            uint observedPcAtEntry = 0xDEADBEEF;
            uint observedHandlerPc = 0xDEADBEEF;
            byte observedVector = 0xFF;
            uint observedFault = 0xDEADBEEF;
            int callCount = 0;

            _state.ExceptionEntered = (pc, handler, vec, fault) =>
            {
                callCount++;
                observedPcAtEntry = pc;
                observedHandlerPc = handler;
                observedVector = vec;
                observedFault = fault;
            };

            _state.PPC = 0x1234; // fake the PC of the faulting instruction

            ExceptionHandling.ProcessException(ref _state, TrapVector.IllegalInstruction);

            Assert.That(callCount, Is.EqualTo(1), "Observer must fire exactly once per exception entry");
            Assert.That(observedPcAtEntry, Is.EqualTo(0x1234u), "pcAtEntry must equal PPC for group 1/2 exceptions");
            Assert.That(observedHandlerPc, Is.EqualTo(0x2000u), "handlerPc must equal the loaded vector value");
            Assert.That(observedVector, Is.EqualTo((byte)TrapVector.IllegalInstruction));
            Assert.That(observedFault, Is.EqualTo(0u), "faultAddress must be 0 for non bus/address errors");
        }

        [Test]
        public void ExceptionEntered_FiresOnBusError_WithFaultAddressPopulated()
        {
            _bus.WriteLong(2 * 4, 0x00003000); // Vector 2 (Bus Error) handler at 0x3000

            uint observedHandlerPc = 0;
            byte observedVector = 0;
            uint observedFault = 0;
            int callCount = 0;

            _state.ExceptionEntered = (pc, handler, vec, fault) =>
            {
                callCount++;
                observedHandlerPc = handler;
                observedVector = vec;
                observedFault = fault;
            };

            _state.PPC = 0x4000;
            ExceptionHandling.ProcessBusAddressError(
                ref _state, TrapVector.BusError, accessAddress: 0xCAFEF00D,
                isRead: true, instructionRegister: 0x4E71);

            Assert.That(callCount, Is.EqualTo(1));
            Assert.That(observedHandlerPc, Is.EqualTo(0x3000u));
            Assert.That(observedVector, Is.EqualTo((byte)TrapVector.BusError));
            Assert.That(observedFault, Is.EqualTo(0xCAFEF00Du), "Bus error must report the faulting access address");
        }

        [Test]
        public void ExceptionEntered_FiresOnInterrupt_WithPushedPcAndZeroFaultAddress()
        {
            _bus.WriteLong(27 * 4, 0x00005000); // Level 3 autovector handler at 0x5000
            _state.PC = 0x7700;

            uint observedPcAtEntry = 0;
            uint observedHandlerPc = 0;
            byte observedVector = 0;
            uint observedFault = 0xDEADBEEF;
            int callCount = 0;

            _state.ExceptionEntered = (pc, handler, vec, fault) =>
            {
                callCount++;
                observedPcAtEntry = pc;
                observedHandlerPc = handler;
                observedVector = vec;
                observedFault = fault;
            };

            ExceptionHandling.ProcessInterrupt(ref _state, level: 3, vector: 27);

            Assert.That(callCount, Is.EqualTo(1));
            Assert.That(observedPcAtEntry, Is.EqualTo(0x7700u), "pcAtEntry must be the PC pushed onto the frame");
            Assert.That(observedHandlerPc, Is.EqualTo(0x5000u));
            Assert.That(observedVector, Is.EqualTo((byte)27));
            Assert.That(observedFault, Is.EqualTo(0u), "Interrupts must report faultAddress = 0");
        }

        [Test]
        public void ExceptionEntered_NullSubscriberHasNoEffect()
        {
            _bus.WriteLong(0x10, 0x00002000);
            _state.ExceptionEntered = null;

            // Should simply complete without throwing.
            Assert.DoesNotThrow(() =>
                ExceptionHandling.ProcessException(ref _state, TrapVector.IllegalInstruction));
            Assert.That(_state.PC, Is.EqualTo(0x2000u));
        }

        [Test]
        public void ExceptionEntered_MC68KCpuEventForwardsToStateDelegate()
        {
            // End-to-end via the public event surface on MC68KCpu.
            _bus.WriteLong(4, 0x00001000); // Reset SSP→PC bootstrap
            _bus.WriteLong(0, 0x00010000);
            _bus.WriteLong(0x10, 0x00002000); // Illegal handler
            _bus.WriteWord(0x1000, 0x4AFC);    // Illegal opcode at the reset PC

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();

            int callCount = 0;
            byte observedVector = 0xFF;
            cpu.ExceptionEntered += (pc, handler, vec, fault) =>
            {
                callCount++;
                observedVector = vec;
            };

            cpu.ExecuteOneSafe();

            Assert.That(callCount, Is.EqualTo(1));
            Assert.That(observedVector, Is.EqualTo((byte)TrapVector.IllegalInstruction));
        }
    }
}
