// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for bus error and address error detection and exception processing.
    ///
    /// Bus error: Triggered by ISystemBus throwing Cpu68KTrapException(BusError) for unmapped/invalid memory.
    /// Address error: Triggered by MemoryAccess on odd-address word/long access.
    ///
    /// 68000 stack frame (14 bytes): access info, access address, IR, SR, PC
    /// 68010 stack frame (58 bytes): Format $8 — SR, PC, format/vector, SSW, fault address, internal state
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class BusErrorTests
    {
        private MockSystemBus _bus = null!;

        /// <summary>
        /// Helper to create a CPU at a given level, with SSP, PC, and exception vectors configured.
        /// </summary>
        private MC68KCpu CreateCpu(CpuLevel level = CpuLevel.M68000, uint ssp = 0x10000, uint pc = 0x1000)
        {
            _bus = new MockSystemBus();

            // Set up reset vectors
            _bus.WriteLong(0x00, ssp);  // Vector 0: initial SSP
            _bus.WriteLong(0x04, pc);   // Vector 1: initial PC

            MC68KCpu cpu = new MC68KCpu(_bus, level);
            cpu.Reset();

            Assert.That(cpu.State.SSP, Is.EqualTo(ssp), "SSP after reset");
            Assert.That(cpu.State.PC, Is.EqualTo(pc), "PC after reset");

            return cpu;
        }

        #region Address Error — Odd Address Detection

        [Test]
        public void AddressError_OddWordRead_ThrowsTrapException()
        {
            // MemoryAccess.ReadWord on odd address should throw AddressError
            MockSystemBus bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = bus;
            state.AddressMask = 0x00FFFFFF;
            state.PC = 0x1000;
            state.PPC = 0x0FFE;

            Cpu68KTrapException ex = Assert.Throws<Cpu68KTrapException>(() =>
            {
                MemoryAccess.ReadWord(ref state, 0x1001); // Odd address
            });

            Assert.That(ex.Vector, Is.EqualTo(TrapVector.AddressError));
            Assert.That(ex.AccessAddress, Is.EqualTo(0x1001u));
            Assert.That(ex.IsRead, Is.True);
        }

        [Test]
        public void AddressError_OddWordWrite_ThrowsTrapException()
        {
            MockSystemBus bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = bus;
            state.AddressMask = 0x00FFFFFF;
            state.PC = 0x1000;

            Cpu68KTrapException ex = Assert.Throws<Cpu68KTrapException>(() =>
            {
                MemoryAccess.WriteWord(ref state, 0x2003, 0x1234); // Odd address
            });

            Assert.That(ex.Vector, Is.EqualTo(TrapVector.AddressError));
            Assert.That(ex.AccessAddress, Is.EqualTo(0x2003u));
            Assert.That(ex.IsRead, Is.False);
        }

        [Test]
        public void AddressError_OddLongRead_ThrowsTrapException()
        {
            MockSystemBus bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = bus;
            state.AddressMask = 0x00FFFFFF;
            state.PC = 0x1000;

            Cpu68KTrapException ex = Assert.Throws<Cpu68KTrapException>(() =>
            {
                MemoryAccess.ReadLong(ref state, 0x3001); // Odd address
            });

            Assert.That(ex.Vector, Is.EqualTo(TrapVector.AddressError));
            Assert.That(ex.AccessAddress, Is.EqualTo(0x3001u));
            Assert.That(ex.IsRead, Is.True);
        }

        [Test]
        public void AddressError_OddLongWrite_ThrowsTrapException()
        {
            MockSystemBus bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = bus;
            state.AddressMask = 0x00FFFFFF;
            state.PC = 0x1000;

            Cpu68KTrapException ex = Assert.Throws<Cpu68KTrapException>(() =>
            {
                MemoryAccess.WriteLong(ref state, 0x4005, 0x12345678); // Odd address
            });

            Assert.That(ex.Vector, Is.EqualTo(TrapVector.AddressError));
            Assert.That(ex.AccessAddress, Is.EqualTo(0x4005u));
            Assert.That(ex.IsRead, Is.False);
        }

        [Test]
        public void AddressError_EvenAddress_NoException()
        {
            MockSystemBus bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = bus;
            state.AddressMask = 0x00FFFFFF;
            state.PC = 0x1000;

            // Even addresses should NOT throw
            Assert.DoesNotThrow(() => MemoryAccess.ReadWord(ref state, 0x1000));
            Assert.DoesNotThrow(() => MemoryAccess.ReadWord(ref state, 0x2002));
            Assert.DoesNotThrow(() => MemoryAccess.ReadLong(ref state, 0x3000));
            Assert.DoesNotThrow(() => MemoryAccess.WriteLong(ref state, 0x4000, 0));
        }

        [Test]
        public void AddressError_ByteAccess_NeverThrows()
        {
            // Byte access to odd addresses is VALID on 68000
            MockSystemBus bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = bus;
            state.AddressMask = 0x00FFFFFF;
            state.PC = 0x1000;

            Assert.DoesNotThrow(() => MemoryAccess.ReadByte(ref state, 0x1001));
            Assert.DoesNotThrow(() => MemoryAccess.ReadByte(ref state, 0x2003));
            Assert.DoesNotThrow(() => MemoryAccess.WriteByte(ref state, 0x3005, 0xFF));
        }

        #endregion

        #region Address Error via Instruction Execution

        [Test]
        public void AddressError_MoveWordFromOdd_VectorsToHandler_68000()
        {
            MC68KCpu cpu = CreateCpu(CpuLevel.M68000, ssp: 0x10000, pc: 0x1000);

            // Set up address error handler (vector 3 = address 0x0C)
            _bus.WriteLong(0x0C, 0x00004000); // Handler at 0x4000

            // MOVE.W (A0),D0 — where A0 points to odd address
            // Opcode: 0x3010 = MOVE.W (A0),D0
            _bus.WriteWord(0x1000, 0x3010);
            cpu.State.A0 = 0x2001; // Odd address — will trigger address error

            int cycles = cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x4000u), "PC should vector to address error handler");
            Assert.That(cycles, Is.GreaterThan(0), "Should consume cycles for exception processing");
        }

        [Test]
        public void AddressError_JmpToOddAddress_VectorsToHandler_68000()
        {
            MC68KCpu cpu = CreateCpu(CpuLevel.M68000, ssp: 0x10000, pc: 0x1000);

            // Set up address error handler (vector 3 = address 0x0C)
            _bus.WriteLong(0x0C, 0x00005000); // Handler at 0x5000

            // JMP (xxx).L = 0x4EF9
            _bus.WriteWord(0x1000, 0x4EF9);
            _bus.WriteLong(0x1002, 0x00002001); // Odd target address

            // First call: JMP executes, sets PC to 0x2001
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x2001u), "JMP should set PC to target address");

            // Second call: FetchWord from odd PC triggers address error
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x5000u), "PC should vector to address error handler on next fetch from odd PC");
        }

        #endregion

        #region Bus Error via ISystemBus Throwing

        [Test]
        public void BusError_BusThrowsCpu68KTrap_VectorsToHandler_68000()
        {
            // Create a bus that throws BusError on specific addresses
            BusErrorMockBus bus = new BusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF); // Unmapped region

            bus.WriteLong(0x00, 0x10000);    // Reset SSP
            bus.WriteLong(0x04, 0x1000);     // Reset PC
            bus.WriteLong(0x08, 0x3000);     // Bus error handler

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // MOVE.B ($80000),D0 — read from unmapped address triggers bus error
            // MOVE.B (xxx).L,D0 = 0x1039
            bus.WriteWord(0x1000, 0x1039);
            bus.WriteLong(0x1002, 0x00080000); // Address in unmapped range

            int cycles = cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x3000u), "PC should vector to bus error handler");
        }

        [Test]
        public void BusError_BusThrowsOnWrite_VectorsToHandler_68000()
        {
            BusErrorMockBus bus = new BusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF); // Unmapped region

            bus.WriteLong(0x00, 0x10000);    // Reset SSP
            bus.WriteLong(0x04, 0x1000);     // Reset PC
            bus.WriteLong(0x08, 0x3000);     // Bus error handler

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // MOVE.B D0,($80000) — write to unmapped address triggers bus error
            // MOVE.B D0,(xxx).L = 0x13C0
            bus.WriteWord(0x1000, 0x13C0);
            bus.WriteLong(0x1002, 0x00080000); // Address in unmapped range

            int cycles = cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x3000u), "PC should vector to bus error handler");
        }

        #endregion

        #region 68000 Bus/Address Error Stack Frame (14 bytes)

        [Test]
        public void AddressError_68000_StackFrame_14Bytes()
        {
            // Directly test ProcessBusAddressError for 68000 stack frame layout
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.SSP = 0x10000;
            RegisterAccess.WriteA(ref state, 7, state.SSP);
            state.PC = 0x1000;
            state.IR = 0x3010; // MOVE.W (A0),D0

            // Set up bus error handler
            _bus.WriteLong(0x0C, 0x00004000); // Address error handler

            // Set known SR: supervisor, no trace, IPL=0
            state.NFlag = 0x80; // N=1
            state.CFlag = 0x100; // C=1
            ushort expectedSR = SRHelpers.GetSR(ref state);

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.AddressError,
                accessAddress: 0x2001, isRead: true, instructionRegister: 0x3010);

            // Verify PC vectors to handler
            Assert.That(state.PC, Is.EqualTo(0x4000u), "PC should be loaded from vector");

            // Verify stack decremented by 14 bytes
            uint newSP = RegisterAccess.ReadA(ref state, 7);
            Assert.That(newSP, Is.EqualTo(0x10000u - 14), "SP should decrement by 14 bytes for 68000 bus/address error");

            // 68000 bus/address error stack frame layout (14 bytes, per Motorola PRM):
            // Push order: PC first (highest addr), access info last (TOS).
            // SP+0:  Access Info/R/W (word, 2 bytes)
            // SP+2:  Access Address (long, 4 bytes)
            // SP+6:  Instruction Register (word, 2 bytes)
            // SP+8:  Status Register (word, 2 bytes)
            // SP+10: Program Counter (long, 4 bytes)
            uint frameSP = newSP;

            // SP+0: Access info (R/W bit)
            ushort stackedInfo = _bus.ReadMemory16(frameSP);
            Assert.That(stackedInfo & 0x0010, Is.Not.EqualTo(0), "R/W bit should be set for read access");

            // SP+2: Access Address (long)
            uint stackedAddr = _bus.ReadMemory32(frameSP + 2);
            Assert.That(stackedAddr, Is.EqualTo(0x2001u), "Stacked access address");

            // SP+6: Instruction Register (word)
            ushort stackedIR = _bus.ReadMemory16(frameSP + 6);
            Assert.That(stackedIR, Is.EqualTo((ushort)0x3010), "Stacked IR");

            // SP+8: SR (word)
            ushort stackedSR = _bus.ReadMemory16(frameSP + 8);
            Assert.That(stackedSR, Is.EqualTo(expectedSR), "Stacked SR");

            // SP+10: PC (long)
            uint stackedPC = _bus.ReadMemory32(frameSP + 10);
            Assert.That(stackedPC, Is.EqualTo(0x1000u), "Stacked PC");
        }

        [Test]
        public void BusError_68000_StackFrame_WriteAccess()
        {
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.SSP = 0x10000;
            RegisterAccess.WriteA(ref state, 7, state.SSP);
            state.PC = 0x2000;
            state.IR = 0x13C0;

            _bus.WriteLong(0x08, 0x00005000); // Bus error handler

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.BusError,
                accessAddress: 0x80000, isRead: false, instructionRegister: 0x13C0);

            Assert.That(state.PC, Is.EqualTo(0x5000u), "PC should vector to bus error handler");

            uint newSP = RegisterAccess.ReadA(ref state, 7);
            Assert.That(newSP, Is.EqualTo(0x10000u - 14), "SP should decrement by 14 bytes");

            // Check R/W bit is 0 for write
            ushort stackedInfo = _bus.ReadMemory16(newSP + 12);
            Assert.That(stackedInfo & 0x0010, Is.EqualTo(0), "R/W bit should be clear for write access");
        }

        [Test]
        public void BusError_68000_VectorAddress_Is_0x08()
        {
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.SSP = 0x10000;
            RegisterAccess.WriteA(ref state, 7, state.SSP);
            state.PC = 0x1000;

            // Bus error = vector 2 → address 0x08
            _bus.WriteLong(0x08, 0x00006000);

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.BusError,
                accessAddress: 0x80000, isRead: true, instructionRegister: 0);

            Assert.That(state.PC, Is.EqualTo(0x6000u), "Bus error vectors through address 0x08");
        }

        [Test]
        public void AddressError_68000_VectorAddress_Is_0x0C()
        {
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.SSP = 0x10000;
            RegisterAccess.WriteA(ref state, 7, state.SSP);
            state.PC = 0x1000;

            // Address error = vector 3 → address 0x0C
            _bus.WriteLong(0x0C, 0x00007000);

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.AddressError,
                accessAddress: 0x2001, isRead: true, instructionRegister: 0);

            Assert.That(state.PC, Is.EqualTo(0x7000u), "Address error vectors through address 0x0C");
        }

        #endregion

        #region 68010 Bus/Address Error Stack Frame (Format $8, 58 bytes)

        [Test]
        public void AddressError_68010_StackFrame_Format8()
        {
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.Is010Plus = 1;
            state.SSP = 0x10000;
            RegisterAccess.WriteA(ref state, 7, state.SSP);
            state.PC = 0x1000;
            state.IR = 0x3010;

            // Set up address error handler
            _bus.WriteLong(0x0C, 0x00004000);

            ushort expectedSR = SRHelpers.GetSR(ref state);

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.AddressError,
                accessAddress: 0x2001, isRead: true, instructionRegister: 0x3010);

            Assert.That(state.PC, Is.EqualTo(0x4000u), "PC should vector to handler");

            // 68010 Format $8 frame = 58 bytes (29 words)
            uint newSP = RegisterAccess.ReadA(ref state, 7);
            Assert.That(newSP, Is.EqualTo(0x10000u - 58), "SP should decrement by 58 bytes for 68010 bus/address error");

            // Stack frame layout (from SP, ascending):
            // SP+$00: SR (word)
            ushort stackedSR = _bus.ReadMemory16(newSP);
            Assert.That(stackedSR, Is.EqualTo(expectedSR), "Stacked SR at SP+$00");

            // SP+$02: PC (long)
            uint stackedPC = _bus.ReadMemory32(newSP + 2);
            Assert.That(stackedPC, Is.EqualTo(0x1000u), "Stacked PC at SP+$02");

            // SP+$06: Format/vector word — format $8, vector for address error (3*4=0x0C)
            ushort formatVector = _bus.ReadMemory16(newSP + 6);
            Assert.That(formatVector & 0xF000, Is.EqualTo(0x8000), "Format nibble should be $8");
            Assert.That(formatVector & 0x0FFF, Is.EqualTo(0x000C), "Vector offset should be 3*4=0x0C");

            // SP+$08: SSW (Special Status Word)
            ushort ssw = _bus.ReadMemory16(newSP + 8);
            Assert.That(ssw & 0x0100, Is.Not.EqualTo(0), "SSW R/W bit should be set for read");

            // SP+$0A: Fault address (long)
            uint faultAddr = _bus.ReadMemory32(newSP + 0x0A);
            Assert.That(faultAddr, Is.EqualTo(0x2001u), "Fault address at SP+$0A");
        }

        [Test]
        public void BusError_68010_StackFrame_WriteAccess()
        {
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.Is010Plus = 1;
            state.SSP = 0x10000;
            RegisterAccess.WriteA(ref state, 7, state.SSP);
            state.PC = 0x2000;

            _bus.WriteLong(0x08, 0x00005000); // Bus error handler

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.BusError,
                accessAddress: 0x80000, isRead: false, instructionRegister: 0);

            uint newSP = RegisterAccess.ReadA(ref state, 7);

            // SSW R/W bit should be clear for write
            ushort ssw = _bus.ReadMemory16(newSP + 8);
            Assert.That(ssw & 0x0100, Is.EqualTo(0), "SSW R/W bit should be clear for write");

            // Format/vector word for bus error (vector 2*4=0x08)
            ushort formatVector = _bus.ReadMemory16(newSP + 6);
            Assert.That(formatVector & 0xF000, Is.EqualTo(0x8000), "Format nibble should be $8");
            Assert.That(formatVector & 0x0FFF, Is.EqualTo(0x0008), "Vector offset should be 2*4=0x08");
        }

        [Test]
        public void BusError_68010_UsesVBR_ForVectorLookup()
        {
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.Is010Plus = 1;
            state.SSP = 0x10000;
            RegisterAccess.WriteA(ref state, 7, state.SSP);
            state.PC = 0x1000;

            // Set VBR to relocated vector table at 0x20000
            state.VBR = 0x20000;

            // Bus error handler at VBR + 0x08 = 0x20008
            _bus.WriteLong(0x20008, 0x00009000);

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.BusError,
                accessAddress: 0x80000, isRead: true, instructionRegister: 0);

            Assert.That(state.PC, Is.EqualTo(0x9000u), "Should use VBR+offset for vector lookup on 68010");
        }

        #endregion

        #region Supervisor Mode Transition on Exception

        [Test]
        public void BusError_FromUserMode_EntersSupervisor()
        {
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 0; // User mode
            state.USP = 0x8000;
            state.SSP = 0x10000;
            state.PC = 0x1000;

            _bus.WriteLong(0x08, 0x00004000); // Bus error handler

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.BusError,
                accessAddress: 0x80000, isRead: true, instructionRegister: 0);

            Assert.That(state.SupervisorFlag, Is.Not.EqualTo(0), "Should enter supervisor mode");
            Assert.That(state.USP, Is.EqualTo(0x8000u), "USP should be saved (not modified)");

            // Stack frame should be on SSP, not USP
            uint sp = RegisterAccess.ReadA(ref state, 7);
            Assert.That(sp, Is.LessThan(0x10000u), "A7 should be SSP (decremented from 0x10000)");
            Assert.That(sp, Is.GreaterThan(0x8000u), "A7 should be using SSP area, not USP area");
        }

        [Test]
        public void AddressError_ClearsTraceFlag()
        {
            _bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = _bus;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.TraceFlag = 1; // Trace active
            state.SSP = 0x10000;
            RegisterAccess.WriteA(ref state, 7, state.SSP);
            state.PC = 0x1000;

            _bus.WriteLong(0x0C, 0x00004000);

            ExceptionHandling.ProcessBusAddressError(
                ref state, TrapVector.AddressError,
                accessAddress: 0x2001, isRead: true, instructionRegister: 0);

            Assert.That(state.TraceFlag, Is.EqualTo(0), "Trace flag should be cleared on exception");
            Assert.That(state.TraceFlagT0, Is.EqualTo(0), "T0 trace flag should be cleared on exception");
        }

        #endregion

        #region ExecuteOneSafe Integration

        [Test]
        public void ExecuteOneSafe_AddressError_RecoversGracefully()
        {
            MC68KCpu cpu = CreateCpu(CpuLevel.M68000, ssp: 0x10000, pc: 0x1000);

            // Set up address error handler
            _bus.WriteLong(0x0C, 0x00004000);

            // Write NOP at handler address so next execute works
            _bus.WriteWord(0x4000, 0x4E71); // NOP

            // MOVE.W (A0),D0 where A0 is odd
            _bus.WriteWord(0x1000, 0x3010);
            cpu.State.A0 = 0x2001;

            // First execute: triggers address error, vectors to handler
            int cycles1 = cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x4000u), "Should be at handler after address error");
            Assert.That(cycles1, Is.GreaterThan(0));

            // Second execute: executes NOP at handler — CPU continues normally
            int cycles2 = cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x4002u), "Should advance past NOP");
        }

        /// <summary>
        /// MC68000UM, section 6.3.9.1 (bus error): "The value saved for the program counter is advanced
        /// 2-10 bytes beyond the address of the first word of the instruction that made the reference
        /// causing the bus error." The 68010 and later save the instruction's own address here, so
        /// that an operating system can run it again.
        /// </summary>
        [TestCase(CpuLevel.M68000, true)]
        [TestCase(CpuLevel.M68010, false)]
        public void BusError_SavedProgramCounter_IsPastTheInstructionOnThe68000Only(CpuLevel level, bool advanced)
        {
            BusErrorMockBus bus = new BusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);
            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, 0x3000);
            bus.WriteWord(0x1000, 0x3080); // MOVE.W D0,(A0)

            MC68KCpu cpu = new MC68KCpu(bus, level);
            cpu.Reset();
            cpu.State.A0 = 0x80000;
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x3000u), "in the bus error routine");
            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            uint saved = bus.ReadMemory32(level == CpuLevel.M68000 ? sp + 10 : sp + 2);
            if (advanced)
                Assert.That(saved, Is.InRange(0x1002u, 0x100Au), "68000: 2 to 10 bytes past the first word");
            else
                Assert.That(saved, Is.EqualTo(0x1000u), "68010: the instruction itself");
        }

        [Test]
        public void ExecuteOneSafe_BusError_FromBus_RecoversGracefully()
        {
            BusErrorMockBus bus = new BusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, 0x10000);    // Reset SSP
            bus.WriteLong(0x04, 0x1000);     // Reset PC
            bus.WriteLong(0x08, 0x3000);     // Bus error handler
            bus.WriteWord(0x3000, 0x4E71);   // NOP at handler

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // MOVE.B ($80000),D0 — read from bus error range
            bus.WriteWord(0x1000, 0x1039);
            bus.WriteLong(0x1002, 0x00080000);

            // First: triggers bus error
            int cycles1 = cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x3000u), "Should be at bus error handler");

            // Second: executes NOP — CPU continues
            int cycles2 = cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x3002u), "Should advance past NOP normally");
        }

        [Test]
        public void ExecuteOneSafe_AddressError_68010_Format8Frame()
        {
            BusErrorMockBus bus = new BusErrorMockBus();

            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x0C, 0x4000); // Address error handler

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            cpu.Reset();

            // MOVE.W (A0),D0 where A0 is odd
            bus.WriteWord(0x1000, 0x3010);
            cpu.State.A0 = 0x2001;

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x4000u), "68010 should vector to address error handler");

            // Verify Format $8 frame on stack
            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            Assert.That(sp, Is.EqualTo(0x10000u - 58), "68010 Format $8 frame should be 58 bytes");

            ushort formatVector = bus.ReadMemory16(sp + 6);
            Assert.That(formatVector & 0xF000, Is.EqualTo(0x8000), "Format nibble should be $8 on 68010");
        }

        #endregion

        #region Address Masking

        [Test]
        public void AddressError_AddressMaskApplied()
        {
            // Verify that address mask is applied BEFORE odd-check
            MockSystemBus bus = new MockSystemBus();
            CpuState state = default;
            state.Bus = bus;
            state.AddressMask = 0x00FFFFFF; // 24-bit mask
            state.PC = 0x1000;

            // Address 0xFF002001 — after masking becomes 0x002001 (odd)
            Cpu68KTrapException ex = Assert.Throws<Cpu68KTrapException>(() =>
            {
                MemoryAccess.ReadWord(ref state, 0xFF002001);
            });

            // The masked address (0x002001) should be in the exception
            Assert.That(ex.AccessAddress, Is.EqualTo(0x002001u));
        }

        #endregion

        #region Generic BusErrorException (from memory subsystem)

        [Test]
        public void ExecuteOneSafe_GenericBusError_Read_VectorsToHandler()
        {
            // Tests that a generic BusErrorException from the memory subsystem
            // (not Cpu68KTrapException) is caught and converted to a 68K bus error.
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, 0x10000);    // Reset SSP
            bus.WriteLong(0x04, 0x1000);     // Reset PC
            bus.WriteLong(0x08, 0x3000);     // Bus error handler
            bus.WriteWord(0x3000, 0x4E71);   // NOP at handler

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // MOVE.B ($80000),D0 — read from unmapped range throws BusErrorException
            bus.WriteWord(0x1000, 0x1039);
            bus.WriteLong(0x1002, 0x00080000);

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x3000u), "Should vector to bus error handler");
        }

        [Test]
        public void ExecuteOneSafe_GenericBusError_Write_VectorsToHandler()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, 0x3000);
            bus.WriteWord(0x3000, 0x4E71);

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // MOVE.B D0,($80000) — write to unmapped range
            bus.WriteWord(0x1000, 0x13C0);
            bus.WriteLong(0x1002, 0x00080000);

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x3000u), "Should vector to bus error handler on write");
        }

        [Test]
        public void ExecuteOneSafe_GenericBusError_68010_Format8Frame()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, 0x5000); // Bus error handler

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            cpu.Reset();

            // MOVE.B ($80000),D0
            bus.WriteWord(0x1000, 0x1039);
            bus.WriteLong(0x1002, 0x00080000);

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x5000u), "Should vector to bus error handler");

            // Verify 68010 Format $8 frame (58 bytes)
            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            Assert.That(sp, Is.EqualTo(0x10000u - 58), "68010 Format $8 frame should be 58 bytes");

            ushort formatVector = bus.ReadMemory16(sp + 6);
            Assert.That(formatVector & 0xF000, Is.EqualTo(0x8000), "Format nibble should be $8");
            Assert.That(formatVector & 0x0FFF, Is.EqualTo(0x0008), "Vector offset for bus error = 2*4=0x08");
        }

        [Test]
        public void ExecuteOneSafe_GenericBusError_RecoverAndContinue()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, 0x3000);
            bus.WriteWord(0x3000, 0x4E71); // NOP at handler
            bus.WriteWord(0x3002, 0x4E71); // NOP

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // MOVE.B ($80000),D0 — triggers bus error
            bus.WriteWord(0x1000, 0x1039);
            bus.WriteLong(0x1002, 0x00080000);

            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x3000u), "At bus error handler");

            // NOP — CPU recovers and continues
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x3002u), "Advances past first NOP");

            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x3004u), "Advances past second NOP");
        }

        #endregion
    }

    /// <summary>
    /// Mock system bus that throws Cpu68KTrapException(BusError) for configurable address ranges.
    /// Used to simulate unmapped memory regions that trigger bus errors on real hardware.
    /// </summary>
    public class BusErrorMockBus : MockSystemBus
    {
        private readonly System.Collections.Generic.List<(uint Start, uint End)> _busErrorRanges
            = new System.Collections.Generic.List<(uint Start, uint End)>();

        public BusErrorMockBus(int size = 0x100000) : base(size)
        {
        }

        /// <summary>
        /// Add an address range that will trigger bus errors on read/write.
        /// </summary>
        public void AddBusErrorRange(uint start, uint end)
        {
            _busErrorRanges.Add((start, end));
        }

        private void CheckBusError(uint address, bool isRead)
        {
            for (int i = 0; i < _busErrorRanges.Count; i++)
            {
                if (address >= _busErrorRanges[i].Start && address <= _busErrorRanges[i].End)
                {
                    throw new Cpu68KTrapException(TrapVector.BusError, 0, 0, address, isRead);
                }
            }
        }

        public override byte ReadMemory(uint address)
        {
            CheckBusError(address, isRead: true);
            return base.ReadMemory(address);
        }

        public override void WriteMemory(uint address, byte value)
        {
            CheckBusError(address, isRead: false);
            base.WriteMemory(address, value);
        }

        public override ushort ReadMemory16(uint address)
        {
            CheckBusError(address, isRead: true);
            return base.ReadMemory16(address);
        }

        public override void WriteMemory16(uint address, ushort value)
        {
            CheckBusError(address, isRead: false);
            base.WriteMemory16(address, value);
        }

        public override uint ReadMemory32(uint address)
        {
            CheckBusError(address, isRead: true);
            return base.ReadMemory32(address);
        }

        public override void WriteMemory32(uint address, uint value)
        {
            CheckBusError(address, isRead: false);
            base.WriteMemory32(address, value);
        }
    }

    /// <summary>
    /// Mock system bus that throws the generic BusErrorException (not Cpu68KTrapException)
    /// for configurable address ranges. This simulates the behavior of real machine memory
    /// subsystems (e.g., MachineMac128Memory) that use the CPU-agnostic BusErrorException.
    /// </summary>
    public class GenericBusErrorMockBus : MockSystemBus
    {
        private readonly System.Collections.Generic.List<(uint Start, uint End)> _busErrorRanges
            = new System.Collections.Generic.List<(uint Start, uint End)>();

        public GenericBusErrorMockBus(int size = 0x100000) : base(size)
        {
        }

        public void AddBusErrorRange(uint start, uint end)
        {
            _busErrorRanges.Add((start, end));
        }

        private void CheckBusError(uint address, bool isRead)
        {
            for (int i = 0; i < _busErrorRanges.Count; i++)
            {
                if (address >= _busErrorRanges[i].Start && address <= _busErrorRanges[i].End)
                {
                    throw new BusErrorException(address, isRead);
                }
            }
        }

        public override byte ReadMemory(uint address)
        {
            CheckBusError(address, isRead: true);
            return base.ReadMemory(address);
        }

        public override void WriteMemory(uint address, byte value)
        {
            CheckBusError(address, isRead: false);
            base.WriteMemory(address, value);
        }

        public override ushort ReadMemory16(uint address)
        {
            CheckBusError(address, isRead: true);
            return base.ReadMemory16(address);
        }

        public override void WriteMemory16(uint address, ushort value)
        {
            CheckBusError(address, isRead: false);
            base.WriteMemory16(address, value);
        }

        public override uint ReadMemory32(uint address)
        {
            CheckBusError(address, isRead: true);
            return base.ReadMemory32(address);
        }

        public override void WriteMemory32(uint address, uint value)
        {
            CheckBusError(address, isRead: false);
            base.WriteMemory32(address, value);
        }
    }
}
