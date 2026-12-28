// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Runtime.ExceptionServices;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    [Timeout(5000)]
    public class MC68KCpuTests
    {
        private MockSystemBus _bus = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
        }

        [Test]
        public void MC68KCpu_CanBeInstantiated_WithBus()
        {
            MC68KCpu cpu = new MC68KCpu(_bus);
            Assert.That(cpu, Is.Not.Null);
            Assert.That(cpu.Level, Is.EqualTo(CpuLevel.M68000));
        }

        [Test]
        public void MC68KCpu_CanBeInstantiated_WithoutBus()
        {
            MC68KCpu cpu = new MC68KCpu();
            Assert.That(cpu, Is.Not.Null);
        }

        [Test]
        public void MC68KCpu_Reset_ReadsVectorsFromBus()
        {
            // Set up reset vectors: SSP at address 0, PC at address 4
            _bus.WriteLong(0x000000, 0x00010000); // Initial SSP
            _bus.WriteLong(0x000004, 0x00001000); // Initial PC

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();

            Assert.That(cpu.State.SSP, Is.EqualTo(0x00010000u), "SSP should be loaded from vector 0");
            Assert.That(cpu.State.PC, Is.EqualTo(0x00001000u), "PC should be loaded from vector 4");
            Assert.That(cpu.State.SupervisorFlag, Is.Not.EqualTo(0), "Should be in supervisor mode after reset");
            Assert.That(cpu.State.InterruptMask, Is.EqualTo(7), "Interrupt mask should be 7 after reset");
            Assert.That(cpu.State.TraceFlag, Is.EqualTo(0), "Trace should be off after reset");
        }

        [Test]
        public void MC68KCpu_AddressMask_68000_Is24Bit()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68000);
            Assert.That(cpu.State.AddressMask, Is.EqualTo(0x00FFFFFFu));
        }

        [Test]
        public void MC68KCpu_AddressMask_68020_Is32Bit()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68020);
            Assert.That(cpu.State.AddressMask, Is.EqualTo(0xFFFFFFFFu));
        }

        /// <summary>
        /// Every trap an instruction can end in is entered by <see cref="MC68KCpu.ExecuteOne"/> itself,
        /// without a .NET exception: the program counter and the status word are stacked and the
        /// handler's address comes from the vector table.
        /// </summary>
        /// <param name="opcode">First word of the instruction.</param>
        /// <param name="next">Second word, or a NOP.</param>
        /// <param name="vector">Number of the expected vector.</param>
        /// <param name="stacksItself">
        /// <see langword="true"/> when the stacked address is that of the instruction, otherwise it is that of the next one.
        /// </param>
        /// <param name="user">Run it in user mode.</param>
        /// <param name="clocks">
        /// Table 8-14, "Exception Processing Execution Times", M68000 User's Manual, ninth edition.
        /// </param>
        [TestCase(0x80FC, 0x0000, 5, false, false, 42, TestName = "Trap_DIVU_ByZero_WithItsOperand")]
        [TestCase(0x4E40, 0x4E71, 32, false, true, 34, TestName = "Trap_TRAP0")]
        [TestCase(0x4E4D, 0x4E71, 45, false, false, 34, TestName = "Trap_TRAP13")]
        [TestCase(0x4E76, 0x4E71, 7, false, false, 34, TestName = "Trap_TRAPV")]
        [TestCase(0x4AFC, 0x4E71, 4, true, false, 34, TestName = "Trap_ILLEGAL")]
        [TestCase(0xA123, 0x4E71, 10, true, false, 34, TestName = "Trap_LineA")]
        [TestCase(0xF123, 0x4E71, 11, true, false, 34, TestName = "Trap_LineF")]
        [TestCase(0x80C1, 0x4E71, 5, false, false, 38, TestName = "Trap_DIVU_ByZero")]
        [TestCase(0x81C1, 0x4E71, 5, false, false, 38, TestName = "Trap_DIVS_ByZero")]
        [TestCase(0x4181, 0x4E71, 6, false, false, 40, TestName = "Trap_CHK")]
        [TestCase(0x4E73, 0x4E71, 8, true, true, 34, TestName = "Trap_RTE_UserMode")]
        public void ExecuteOne_EntersATrap_WithoutADotNetException(int opcode, int next, int vector, bool stacksItself, bool user, int clocks)
        {
            for (uint v = 2; v < 48; v++) _bus.WriteLong(v * 4, 0x2000 + v * 16);
            _bus.WriteLong(0x000000, 0x00008000); // SSP
            _bus.WriteLong(0x000004, 0x00001000); // PC
            _bus.WriteWord(0x001000, (ushort)opcode);
            _bus.WriteWord(0x001002, (ushort)next);
            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();
            cpu.State.D0 = 5;                     // above the bound in D1, for CHK
            cpu.State.D1 = 0;                     // the divisor
            cpu.State.VFlag = 0x80;
            if (user) cpu.State.SupervisorFlag = 0;
            int hooked = 0;
            cpu.OnException += (number, pc, address, isRead) => hooked = number;

            int thrown = 0;
            int thread = Environment.CurrentManagedThreadId;
            void Count(object? sender, FirstChanceExceptionEventArgs e)
            {
                if (Environment.CurrentManagedThreadId == thread) thrown++;
            }
            AppDomain.CurrentDomain.FirstChanceException += Count;
            int cycles = cpu.ExecuteOne();
            AppDomain.CurrentDomain.FirstChanceException -= Count;

            Assert.That(thrown, Is.Zero, ".NET exceptions");
            Assert.That(hooked, Is.EqualTo(vector));
            Assert.That(cpu.State.PC, Is.EqualTo(0x2000u + (uint)vector * 16));
            Assert.That(cpu.State.SupervisorFlag, Is.Not.Zero);
            Assert.That(_bus.ReadMemory32(0x8000 - 4), Is.EqualTo(stacksItself ? 0x1000u : opcode == 0x80FC ? 0x1004u : 0x1002u), "stacked address");
            if (MC68KCpu.CountsCycles) Assert.That(cycles, Is.EqualTo(clocks));
            Assert.That(cpu.TotalInstructionsExecuted, Is.Zero, "a trap is no finished instruction");
        }

        [Test]
        public void MC68KCpu_DefaultState_SupervisorMode()
        {
            MC68KCpu cpu = new MC68KCpu(_bus);
            Assert.That(cpu.State.SupervisorFlag, Is.Not.EqualTo(0), "Default state should be supervisor mode");
        }

        [Test]
        public void GeneratedDispatch_GetTable_ReturnsNonNullForM68000()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68000);
            Assert.That(table, Is.Not.Null);
            Assert.That(table.Length, Is.EqualTo(65536));
        }

        [Test]
        public void GeneratedDispatch_AllEntries_AreNotNull()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68000);
            for (int i = 0; i < 65536; i++)
            {
                Assert.That(table[i], Is.Not.Null, $"Entry 0x{i:X4} should not be null");
            }
        }

        [Test]
        public void GeneratedDispatch_UndefinedOpcodes_AskForATrap()
        {
            // Opcodes that are not mapped to any instruction end in a trap
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68000);
            CpuState state = new CpuState();
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.PC = 0x1000;
            state.PPC = 0x1000;

            // Test a sampling of opcodes known to be truly undefined (not valid 68K instructions)
            ushort[] undefinedOpcodes = { 0x4AFC, 0xA000, 0xF000 };
            TrapVector[] vectors = { TrapVector.IllegalInstruction, TrapVector.LineA, TrapVector.LineF };
            for (int i = 0; i < undefinedOpcodes.Length; i++)
            {
                CpuState testState = state;
                table[undefinedOpcodes[i]](ref testState, undefinedOpcodes[i]);
                Assert.That(testState.PendingTrap, Is.EqualTo(vectors[i]), $"opcode 0x{undefinedOpcodes[i]:X4}");
            }
        }

        [Test]
        public void GeneratedDispatch_NOP_DoesNotThrow()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68000);
            CpuState state = new CpuState();
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.SSP = 0x10000;
            state.PC = 0x1000;
            state.PPC = 0x1000;

            // NOP (0x4E71) should execute without throwing
            Assert.DoesNotThrow(() => table[0x4E71](ref state, 0x4E71));
#if CYCLE_ACCURATE
            Assert.That(state.Cycles, Is.EqualTo(4));
#endif
        }

        [Test]
        public void OnInterruptAcknowledged_FiresAfterInterruptProcessed_WithLevelAndVector()
        {
            // Build a minimal CPU configured to accept an IPL 5 autovectored interrupt.
            // The interrupt's autovector is 24+5 = 29, located at PA 0x74.
            // Wire vector 29 -> handler at 0x2000 and a NOP at the post-handler PC
            // so ExecuteOne can process the interrupt and produce the auto-clear +
            // OnInterruptAcknowledged invocation.
            _bus.WriteLong(0x000000, 0x00010000);     // SSP
            _bus.WriteLong(0x000004, 0x00001000);     // initial PC
            _bus.WriteLong(29 * 4, 0x00002000);       // vector 29 = autovector for IPL 5
            // Put a NOP at PC 0x1000 (will never run -- interrupt fires first)
            _bus.WriteWord(0x1000, 0x4E71);
            // Put a NOP at the handler entry so the interrupt processing path runs cleanly.
            _bus.WriteWord(0x2000, 0x4E71);

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();
            // Drop the SR interrupt mask so IPL 5 can be accepted.
            cpu.State.InterruptMask = 0;

            int observedLevel = -1;
            int observedVector = -1;
            int callCount = 0;
            cpu.OnInterruptAcknowledged += (level, vector) =>
            {
                observedLevel = level;
                observedVector = vector;
                callCount++;
            };

            // Request an IPL 5 autovectored interrupt.
            cpu.PendingInterruptLevel = 5;
            cpu.PendingInterruptVector = 0; // autovector -> 24+5 = 29

            cpu.ExecuteOne();

            Assert.That(callCount, Is.EqualTo(1), "Event should fire exactly once per IACK.");
            Assert.That(observedLevel, Is.EqualTo(5), "Event must report the acknowledged IPL.");
            Assert.That(observedVector, Is.EqualTo(29), "Event must report the autovector number used (24+level).");
            Assert.That(cpu.PendingInterruptLevel, Is.EqualTo(0), "Pending level must be auto-cleared.");
            Assert.That(cpu.PendingInterruptVector, Is.EqualTo(0), "Pending vector must be auto-cleared.");
        }

        [Test]
        public void InterruptVectorRequest_IsAskedOnceWhenTheInterruptIsTaken_AndItsVectorIsUsed()
        {
            _bus.WriteLong(0x000000, 0x00010000);     // SSP
            _bus.WriteLong(0x000004, 0x00001000);     // initial PC
            _bus.WriteLong(29 * 4, 0x00002000);       // vector 29 = autovector for IPL 5
            _bus.WriteLong(0x48 * 4, 0x00003000);     // vector 0x48 = the one the device answers with
            _bus.WriteWord(0x1000, 0x4E71);
            _bus.WriteWord(0x2000, 0x4E71);
            _bus.WriteWord(0x3000, 0x4E71);

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();
            cpu.State.InterruptMask = 0;

            int asked = 0;
            int askedLevel = -1;
            int acknowledgedVector = -1;
            cpu.InterruptVectorRequest = level =>
            {
                asked++;
                askedLevel = level;
                return 0x48;
            };
            cpu.OnInterruptAcknowledged += (level, vector) => acknowledgedVector = vector;

            cpu.PendingInterruptLevel = 5;
            cpu.PendingInterruptVector = 0;

            Assert.That(asked, Is.EqualTo(0), "Nobody is asked when the request is raised.");

            cpu.ExecuteOne();

            Assert.That(asked, Is.EqualTo(1), "Asked exactly once, when the interrupt is taken.");
            Assert.That(askedLevel, Is.EqualTo(5));
            Assert.That(cpu.State.PC, Is.EqualTo(0x00003000u), "The CPU must enter through the answered vector.");
            Assert.That(acknowledgedVector, Is.EqualTo(0x48));
        }

        [Test]
        public void InterruptVectorRequest_AnswerZero_LeavesTheAutovector()
        {
            _bus.WriteLong(0x000000, 0x00010000);
            _bus.WriteLong(0x000004, 0x00001000);
            _bus.WriteLong(29 * 4, 0x00002000);       // vector 29 = autovector for IPL 5
            _bus.WriteWord(0x1000, 0x4E71);
            _bus.WriteWord(0x2000, 0x4E71);

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();
            cpu.State.InterruptMask = 0;
            cpu.InterruptVectorRequest = level => 0;

            cpu.PendingInterruptLevel = 5;
            cpu.ExecuteOne();

            Assert.That(cpu.State.PC, Is.EqualTo(0x00002000u));
        }

        [Test]
        public void InterruptVectorRequest_IsNotAsked_WhenTheMaskHoldsTheInterruptBack()
        {
            _bus.WriteLong(0x000000, 0x00010000);
            _bus.WriteLong(0x000004, 0x00001000);
            _bus.WriteWord(0x1000, 0x4E71);

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();                              // mask is 7 after reset

            int asked = 0;
            cpu.InterruptVectorRequest = level => { asked++; return 0x48; };

            cpu.PendingInterruptLevel = 5;
            cpu.ExecuteOne();

            Assert.That(asked, Is.EqualTo(0));
            Assert.That(cpu.State.PC, Is.EqualTo(0x00001002u), "The NOP ran instead.");
        }

        [Test]
        public void OnInterruptAcknowledged_DoesNotFire_WhenNoPendingInterrupt()
        {
            _bus.WriteLong(0x000000, 0x00010000);
            _bus.WriteLong(0x000004, 0x00001000);
            _bus.WriteWord(0x1000, 0x4E71); // NOP

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();
            cpu.State.InterruptMask = 0;

            int callCount = 0;
            cpu.OnInterruptAcknowledged += (level, vector) => callCount++;

            // No PendingInterruptLevel -- regular instruction executes.
            cpu.ExecuteOne();

            Assert.That(callCount, Is.EqualTo(0), "Event must not fire when no interrupt is pending.");
        }

        [Test]
        public void OnInterruptAcknowledged_ReportsVectoredVector_WhenPendingVectorSet()
        {
            _bus.WriteLong(0x000000, 0x00010000);
            _bus.WriteLong(0x000004, 0x00001000);
            // Use a non-autovector vector number (e.g. 64 -- user-defined).
            _bus.WriteLong(64 * 4, 0x00002000);
            _bus.WriteWord(0x1000, 0x4E71);
            _bus.WriteWord(0x2000, 0x4E71);

            MC68KCpu cpu = new MC68KCpu(_bus);
            cpu.Reset();
            cpu.State.InterruptMask = 0;

            int observedVector = -1;
            cpu.OnInterruptAcknowledged += (level, vector) => observedVector = vector;

            cpu.PendingInterruptLevel = 4;
            cpu.PendingInterruptVector = 64;

            cpu.ExecuteOne();

            Assert.That(observedVector, Is.EqualTo(64), "Event must report the vectored vector number when supplied.");
        }
    }
}
