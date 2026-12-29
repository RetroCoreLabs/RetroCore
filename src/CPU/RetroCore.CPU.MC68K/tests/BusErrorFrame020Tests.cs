// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Comprehensive tests for 68020/030 bus error exception stack frame generation.
    /// Validates Format $B (Long Bus Cycle Fault) with SSW bit correctness per
    /// MC68020 User's Manual Table 8-3 and SunOS m68k/excframe.h (struct bei_longb).
    ///
    /// SSW layout (68020/030):
    ///   Bit  15: FC  — fault on stage C of instruction pipe
    ///   Bit  14: FB  — fault on stage B of instruction pipe
    ///   Bit  13: RC  — rerun flag, stage C
    ///   Bit  12: RB  — rerun flag, stage B
    ///   Bits 11:9: reserved
    ///   Bit   8: DF  — fault/rerun on data cycle
    ///   Bit   7: RM  — read-modify-write
    ///   Bit   6: RW  — 1=read, 0=write
    ///   Bits 5:4: SZ  — size code (00=long, 01=byte, 10=word)
    ///   Bit   3: reserved
    ///   Bits 2:0: FC  — function code of faulting access
    ///
    /// Stack frame Format $B layout (SP ascending):
    ///   SP+$00: SR (word)
    ///   SP+$02: PC (long)
    ///   SP+$06: Format/Vector word (format $B in bits 15:12)
    ///   SP+$08: Internal register (word)
    ///   SP+$0A: SSW (word)
    ///   SP+$0C: Instruction pipe stage C (word)
    ///   SP+$0E: Instruction pipe stage B (word)
    ///   SP+$10: Data cycle fault address (long)
    ///   SP+$14..SP+$5B: Internal state (Format $B extra words)
    ///
    /// Reference: MC68020 User's Manual (Motorola, 1984)
    ///   http://bitsavers.org/components/motorola/68000/MC68020_Users_Manual_1984.pdf
    ///   Table 8-3, Section 8.4
    ///
    /// SunOS source: sys/m68k/excframe.h, sys/sun3/trap.c
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class BusErrorFrame020Tests
    {
        private const uint INITIAL_SSP = 0x10000;
        private const uint HANDLER_ADDR = 0x2000;

        private static MC68KCpu Create020(MockSystemBus bus)
        {
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);         // Reset PC
            bus.WriteLong(0x08, HANDLER_ADDR);   // Bus error handler (vector 2)
            bus.WriteLong(0x0C, HANDLER_ADDR);   // Address error handler (vector 3)

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68020);
            cpu.Reset();
            return cpu;
        }

        private static MC68KCpu Create030(MockSystemBus bus)
        {
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, HANDLER_ADDR);
            bus.WriteLong(0x0C, HANDLER_ADDR);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68030);
            cpu.Reset();
            return cpu;
        }

        /// <summary>
        /// Trigger ProcessBusAddressError on a 68020 CPU with specified FC and direction.
        /// Returns the SP after the exception frame is pushed.
        /// </summary>
        private static uint TriggerBusError020(MockSystemBus bus, MC68KCpu cpu,
            int functionCode, bool isRead, uint accessAddress = 0xDEAD0000,
            ushort instructionRegister = 0x4E71)
        {
            cpu.State.FunctionCode = functionCode;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                accessAddress, isRead, instructionRegister);

            return RegisterAccess.ReadA(ref cpu.State, 7);
        }

        private static ushort ReadWord(MockSystemBus bus, uint addr) => bus.ReadMemory16(addr);
        private static uint ReadLong(MockSystemBus bus, uint addr) => bus.ReadMemory32(addr);

        // ================================================================
        // Format $B Frame Size and Format Word
        // ================================================================

        [Test]
        public void FormatB_FrameSize_Is92Bytes()
        {
            // Format $B = 46 words = 92 bytes per MC68020 UM Section 8.4
            // Extra (bei_longb beyond bei_medium): 60 bytes (30 words)
            //   bei_stageb(4) + internal(4) + bei_dib(4) + internal(44+4) — per MC68020 User's Manual Table 8-1
            // Common (bei_medium + header): 32 bytes (16 words)
            //   SR(2) + PC(4) + FV(2) + bei_internal(2) + SSW(2) + ipsc(2) + ipsb(2) +
            //   fault(4) + internal2(4) + dob(4) + internal3(4)
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.FunctionCode = 5; // Supervisor data
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0xDEAD0000, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 92), "Format $B frame = 92 bytes (46 words)");
        }

        [Test]
        public void FormatB_FormatVectorWord_HasFormatB()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true);

            ushort fvWord = ReadWord(bus, sp + 6);
            Assert.That(fvWord & 0xF000, Is.EqualTo(0xB000), "Format nibble should be $B");
            Assert.That(fvWord & 0x0FFF, Is.EqualTo(2 * 4),
                "Vector offset should be 8 (bus error vector 2 * 4)");
        }

        // ================================================================
        // Format $B Frame Layout — SR, PC, Fault Address
        // ================================================================

        [Test]
        public void FormatB_SR_SavedCorrectly()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            // Set known SR state
            cpu.State.SupervisorFlag = 1;
            cpu.State.InterruptMask = 3;
            ushort expectedSR = SRHelpers.GetSR(ref cpu.State);

            uint sp = TriggerBusError020(bus, cpu, 5, true);

            ushort frameSR = ReadWord(bus, sp);
            Assert.That(frameSR, Is.EqualTo(expectedSR), "SR at SP+$00 should match pre-exception SR");
        }

        [Test]
        public void FormatB_PC_IsPPC_ForBusError()
        {
            // Bus error uses PPC (start of faulting instruction) for restartability
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1234;
            cpu.State.PC = 0x1238;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0xDEAD0000, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x1234u), "PC in frame should be PPC for bus error");
        }

        [Test]
        public void FormatB_FaultAddress_AtOffset0x10()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true, 0x00CAFE00);

            uint faultAddr = ReadLong(bus, sp + 0x10);
            Assert.That(faultAddr, Is.EqualTo(0x00CAFE00u),
                "Data cycle fault address at SP+$10");
        }

        [Test]
        public void FormatB_InstructionPipeStageC_AtOffset0x0C()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true, 0xDEAD0000, 0x203C);

            ushort pipeC = ReadWord(bus, sp + 0x0C);
            Assert.That(pipeC, Is.EqualTo((ushort)0x203C),
                "Instruction pipe stage C at SP+$0C should be the IR");
        }

        [Test]
        public void FormatB_InstructionPipeStageB_AtOffset0x0E()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true);

            ushort pipeB = ReadWord(bus, sp + 0x0E);
            Assert.That(pipeB, Is.EqualTo((ushort)0),
                "Instruction pipe stage B at SP+$0E should be 0 (not captured)");
        }

        // ================================================================
        // SSW — Data Fault (DF bit 8)
        // ================================================================

        [Test]
        public void SSW_DataRead_FC1_UserData()
        {
            // FC=1 (user data), read → DF=1, RW=1, fcode=1, FC/FB/RC/RB=0
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            // Must be in user mode for FC=1 to not get corrected
            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 1;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00123456, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(1), "SSW fcode bits should be 1 (user data)");
            Assert.That(ssw & 0x0040, Is.EqualTo(0x0040), "SSW RW bit 6 should be set (read)");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW DF bit 8 should be set (data fault)");
            Assert.That(ssw & 0x8000, Is.EqualTo(0), "SSW FC bit 15 should be clear (not insn fault)");
            Assert.That(ssw & 0x4000, Is.EqualTo(0), "SSW FB bit 14 should be clear");
            Assert.That(ssw & 0x2000, Is.EqualTo(0), "SSW RC bit 13 should be clear");
            Assert.That(ssw & 0x1000, Is.EqualTo(0), "SSW RB bit 12 should be clear");
        }

        [Test]
        public void SSW_DataRead_FC5_SupervisorData()
        {
            // FC=5 (supervisor data), read → DF=1, RW=1, fcode=5
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true);

            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(5), "SSW fcode=5 (supervisor data)");
            Assert.That(ssw & 0x0040, Is.EqualTo(0x0040), "SSW RW=1 (read)");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW DF=1 (data fault)");
            Assert.That(ssw & 0xA000, Is.EqualTo(0), "SSW FC/RC bits should be clear");
        }

        [Test]
        public void SSW_DataWrite_FC1_UserData()
        {
            // FC=1 (user data), write → DF=1, RW=0, fcode=1
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 1;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00123456, false, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(1), "SSW fcode=1 (user data)");
            Assert.That(ssw & 0x0040, Is.EqualTo(0), "SSW RW=0 (write)");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW DF=1 (data fault)");
        }

        [Test]
        public void SSW_DataWrite_FC5_SupervisorData()
        {
            // FC=5 (supervisor data), write → DF=1, RW=0, fcode=5
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, false);

            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(5), "SSW fcode=5 (supervisor data)");
            Assert.That(ssw & 0x0040, Is.EqualTo(0), "SSW RW=0 (write)");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW DF=1");
        }

        // ================================================================
        // SSW — Instruction Fetch Fault (FC/RC bits 15/13)
        // ================================================================

        [Test]
        public void SSW_InsnFetch_FC2_UserProgram()
        {
            // FC=2 (user program), read → FC=1 (bit 15), RC=1 (bit 13), DF=0, fcode=2
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 2;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00001000, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(2), "SSW fcode=2 (user program)");
            Assert.That(ssw & 0x8000, Is.EqualTo(0x8000), "SSW FC bit 15 = faultc must be set");
            Assert.That(ssw & 0x2000, Is.EqualTo(0x2000), "SSW RC bit 13 = rerunc must be set");
            Assert.That(ssw & 0x0100, Is.EqualTo(0), "SSW DF bit 8 must be clear (not data fault)");
            Assert.That(ssw & 0x4000, Is.EqualTo(0), "SSW FB bit 14 should be clear");
            Assert.That(ssw & 0x1000, Is.EqualTo(0), "SSW RB bit 12 should be clear");
        }

        [Test]
        public void SSW_InsnFetch_FC6_SupervisorProgram()
        {
            // FC=6 (supervisor program), read → FC=1 (bit 15), RC=1 (bit 13), fcode=6
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 6, true);

            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(6), "SSW fcode=6 (supervisor program)");
            Assert.That(ssw & 0x8000, Is.EqualTo(0x8000), "SSW FC bit 15 = faultc must be set");
            Assert.That(ssw & 0x2000, Is.EqualTo(0x2000), "SSW RC bit 13 = rerunc must be set");
            Assert.That(ssw & 0x0100, Is.EqualTo(0), "SSW DF bit 8 must be clear");
        }

        [Test]
        public void SSW_InsnFault_FaultcAndReruncAlwaysPaired()
        {
            // Per MC68020 UM: for instruction fetch faults, both faultc and rerunc
            // must be set together (the rerun bit tells the processor to rerun stage C)
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 6, true);

            ushort ssw = ReadWord(bus, sp + 0x0A);

            bool faultc = (ssw & 0x8000) != 0;
            bool rerunc = (ssw & 0x2000) != 0;
            Assert.That(faultc, Is.True, "faultc must be set for instruction fault");
            Assert.That(rerunc, Is.True, "rerunc must be set with faultc");
        }

        // ================================================================
        // SSW — SunOS Trap Handler Compatibility
        // Per SunOS sun3/trap.c: reads SSW from SP+$0A and dispatches
        // based on bei_dfault (bit 8) and bei_faultc/bei_faultb (bits 15/14)
        // ================================================================

        [Test]
        public void SunOS_DataFault_DFaultSet_FaultAddressValid()
        {
            // SunOS trap.c checks: if (bei_dfault) pagefault(bei_fault, ...);
            // bei_fault is the data cycle fault address at SP+$10
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true, 0x00DEAD00);

            ushort ssw = ReadWord(bus, sp + 0x0A);
            bool dfault = (ssw & 0x0100) != 0;
            Assert.That(dfault, Is.True, "bei_dfault must be set for data fault");

            uint faultAddr = ReadLong(bus, sp + 0x10);
            Assert.That(faultAddr, Is.EqualTo(0x00DEAD00u),
                "bei_fault (data cycle fault address) must match the faulting address");
        }

        [Test]
        public void SunOS_InsnFault_FaultcSet_DFaultClear()
        {
            // SunOS trap.c checks: if (bei_faultc) pagefault(be->be_pc + 2, S_EXEC);
            // This means: instruction fetch faults use PC from frame, NOT the fault address
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 6, true, 0x00001000);

            ushort ssw = ReadWord(bus, sp + 0x0A);
            bool dfault = (ssw & 0x0100) != 0;
            bool faultc = (ssw & 0x8000) != 0;

            Assert.That(faultc, Is.True, "bei_faultc must be set for instruction fetch fault");
            Assert.That(dfault, Is.False,
                "bei_dfault must be clear for instruction fetch fault (SunOS would call " +
                "pagefault twice otherwise)");
        }

        [Test]
        public void SunOS_AtLeastOneFaultBitSet()
        {
            // SunOS trap.c: if neither dfault, faultc, nor faultb is set,
            // the process gets SIGBUS instead of a proper pagefault call.
            // This must never happen for legitimate bus errors.

            // Test data fault
            MockSystemBus bus1 = new MockSystemBus();
            MC68KCpu cpu1 = Create020(bus1);
            uint sp1 = TriggerBusError020(bus1, cpu1, 5, true);
            ushort ssw1 = ReadWord(bus1, sp1 + 0x0A);
            bool anyFault1 = (ssw1 & 0xC100) != 0; // bits 15, 14, 8
            Assert.That(anyFault1, Is.True, "Data fault: at least one of dfault/faultc/faultb must be set");

            // Test instruction fault
            MockSystemBus bus2 = new MockSystemBus();
            MC68KCpu cpu2 = Create020(bus2);
            uint sp2 = TriggerBusError020(bus2, cpu2, 6, true);
            ushort ssw2 = ReadWord(bus2, sp2 + 0x0A);
            bool anyFault2 = (ssw2 & 0xC100) != 0;
            Assert.That(anyFault2, Is.True, "Insn fault: at least one of dfault/faultc/faultb must be set");
        }

        [Test]
        public void SunOS_RerunToFault_CopyPattern()
        {
            // SunOS trap.c copies rerun bits to fault bits:
            //   bei_faultc = bei_rerunc; bei_faultb = bei_rerunb;
            // This means in our SSW: if faultc is set, rerunc must also be set.
            // If faultb is set, rerunb must also be set.
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 6, true);

            ushort ssw = ReadWord(bus, sp + 0x0A);

            bool faultc = (ssw & 0x8000) != 0;
            bool rerunc = (ssw & 0x2000) != 0;
            bool faultb = (ssw & 0x4000) != 0;
            bool rerunb = (ssw & 0x1000) != 0;

            // faultc implies rerunc (the processor must rerun what faulted)
            if (faultc)
                Assert.That(rerunc, Is.True, "faultc set → rerunc must also be set");
            if (faultb)
                Assert.That(rerunb, Is.True, "faultb set → rerunb must also be set");
        }

        // ================================================================
        // SSW — Reserved Bits Must Be Zero
        // ================================================================

        [Test]
        public void SSW_ReservedBits_AreZero()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true);

            ushort ssw = ReadWord(bus, sp + 0x0A);

            // Reserved bits: 11:9 and bit 3
            ushort reservedMask = 0x0E08; // bits 11, 10, 9, 3
            Assert.That(ssw & reservedMask, Is.EqualTo(0),
                "SSW reserved bits (11:9, 3) must be zero");
        }

        [Test]
        public void SSW_RMBit_IsZero()
        {
            // Bit 7 (RM = read-modify-write) — we don't emulate RMW cycles
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true);

            ushort ssw = ReadWord(bus, sp + 0x0A);
            Assert.That(ssw & 0x0080, Is.EqualTo(0), "SSW RM bit 7 should be 0 (no RMW emulation)");
        }

        // ================================================================
        // SSW — FC Correction (stale FC handling)
        // ================================================================

        [Test]
        public void SSW_StaleFC5_InUserMode_CorrectedToFC1()
        {
            // If CPU is in user mode but FC shows supervisor space (stale from exception processing),
            // the code should correct to user data space (FC=1).
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 5; // Stale supervisor data
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00123456, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(1),
                "SSW FC should be corrected from stale 5 to 1 in user mode");
            // FC=1 is data space, so DF should be set
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "DF should be set after FC correction to 1");
        }

        [Test]
        public void SSW_StaleFC6_InUserMode_CorrectedToFC1()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 6; // Stale supervisor program
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00123456, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(1),
                "SSW FC should be corrected from stale 6 to 1 in user mode");
        }

        [Test]
        public void SSW_FC0_DerivedFromSupervisorMode()
        {
            // FC=0 should be derived: supervisor → FC=5, user → FC=1
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.FunctionCode = 0;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00123456, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(5),
                "SSW FC=0 in supervisor mode should derive to 5");
        }

        // ================================================================
        // Format $B — Complete Frame Layout Verification
        // ================================================================

        [Test]
        public void FormatB_CompleteLayout_SupervisorDataRead()
        {
            // Verify every field at the correct offset
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.SupervisorFlag = 1;
            cpu.State.InterruptMask = 7;
            ushort expectedSR = SRHelpers.GetSR(ref cpu.State);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1234;
            cpu.State.PC = 0x1238;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00BEEF00, true, 0x303C);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);

            // SP+$00: SR
            Assert.That(ReadWord(bus, sp + 0x00), Is.EqualTo(expectedSR), "SP+$00: SR");

            // SP+$02: PC (PPC for bus error)
            Assert.That(ReadLong(bus, sp + 0x02), Is.EqualTo(0x1234u), "SP+$02: PC = PPC");

            // SP+$06: Format/Vector word
            ushort fvWord = ReadWord(bus, sp + 0x06);
            Assert.That(fvWord & 0xF000, Is.EqualTo(0xB000), "SP+$06: Format = $B");
            Assert.That(fvWord & 0x0FFF, Is.EqualTo(8), "SP+$06: Vector offset = 8 (bus error)");

            // SP+$08: Internal register (word)
            // (implementation-specific, just verify it's there)

            // SP+$0A: SSW
            ushort ssw = ReadWord(bus, sp + 0x0A);
            Assert.That(ssw & 0x0007, Is.EqualTo(5), "SP+$0A: SSW fcode=5");
            Assert.That(ssw & 0x0040, Is.EqualTo(0x0040), "SP+$0A: SSW RW=1 (read)");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SP+$0A: SSW DF=1 (data fault)");

            // SP+$0C: Instruction pipe stage C
            Assert.That(ReadWord(bus, sp + 0x0C), Is.EqualTo((ushort)0x303C), "SP+$0C: pipe stage C = IR");

            // SP+$0E: Instruction pipe stage B
            Assert.That(ReadWord(bus, sp + 0x0E), Is.EqualTo((ushort)0), "SP+$0E: pipe stage B = 0");

            // SP+$10: Data cycle fault address
            Assert.That(ReadLong(bus, sp + 0x10), Is.EqualTo(0x00BEEF00u), "SP+$10: fault address");
        }

        // ================================================================
        // Format $B — bei_stageb (Stage B Address) at SP+$20
        // SunOS trap.c uses bei_stageb - 2 to compute stage C fault address.
        // This MUST be framePC + 2 (next prefetch), NOT zero.
        // ================================================================

        [Test]
        public void FormatB_StageBAddress_DataFault_UsesInstructionPC()
        {
            // For DATA faults (FC=1/5), bei_stageb must reference the instruction pipeline
            // (PPC + 2), NOT the data access address. The 68020 RTE uses bei_stageb to
            // refetch the instruction pipeline. If it points to a data address, the CPU
            // would try to execute data as code → crash.
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.FunctionCode = 5; // supervisor data fault
            cpu.State.PPC = 0x4000;
            cpu.State.PC = 0x4004;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00DEAD00, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            uint stageb = ReadLong(bus, sp + 0x24);

            // Data fault: bei_stageb = PPC + 2 (instruction pipeline state)
            Assert.That(stageb, Is.EqualTo(0x4002u),
                "Data fault bei_stageb must be PPC+2 (instruction pipeline), not data address");

            // The data fault address is in the separate field at SP+$10
            uint dataFaultAddr = ReadLong(bus, sp + 0x10);
            Assert.That(dataFaultAddr, Is.EqualTo(0x00DEAD00u),
                "Data cycle fault address at SP+$10 has the actual faulting data address");
        }

        /// <summary>
        /// CRITICAL: Instruction fetch crossing a page boundary.
        /// PC=0x0DC4BFFE (end of page), fault at 0x0DC4C000 (start of next unmapped page).
        /// bei_stageb must point to the UNMAPPED page, not the instruction page.
        /// This was the root cause of SunView's infinite fault loop on Sun-3/60.
        /// </summary>
        [Test]
        public void FormatB_StageBAddress_PageBoundaryCrossing()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            // Instruction at end of one page, bus fault on the NEXT unmapped page
            uint instrPC = 0x0DC4BFFE;   // last 2 bytes of valid page
            uint faultAddr = 0x0DC4C000; // first byte of next page (unmapped)

            cpu.State.FunctionCode = 2; // FC=2: user program fetch
            cpu.State.PPC = instrPC;
            cpu.State.PC = instrPC;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                faultAddr, true, 0x4EB9);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            uint stageb = ReadLong(bus, sp + 0x24);

            // bei_stageb MUST be faultAddr + 2 (0x0DC4C002), NOT instrPC + 2 (0x0DC4C000)
            Assert.That(stageb, Is.EqualTo(faultAddr + 2),
                "bei_stageb must use fault address (unmapped page), not instruction PC");

            // Kernel computes: fault_addr = bei_stageb - 2 = 0x0DC4C000 (the unmapped page)
            uint kernelFaultAddr = stageb - 2;
            Assert.That(kernelFaultAddr, Is.EqualTo(faultAddr),
                "Kernel must derive the unmapped page address for pagefault()");

            // The kernel must NOT get the instruction page (already mapped)
            Assert.That(kernelFaultAddr, Is.Not.EqualTo(instrPC),
                "Kernel must NOT map the instruction page — it's already valid");

            // Frame PC should still be PPC for instruction restart after page-in
            uint framePC = ReadLong(bus, sp + 0x02);
            Assert.That(framePC, Is.EqualTo(instrPC),
                "Frame PC must be PPC (instruction start) so kernel can restart it");
        }

        [Test]
        public void FormatB_StageBAddress_InsnFetchSamePage()
        {
            // Simple case: instruction and fault in the same page
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.FunctionCode = 6; // supervisor program fetch
            cpu.State.PPC = 0xFEFE0000;
            cpu.State.PC = 0xFEFE0000;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0xFEFE0000, true, 0xF010);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            uint stageb = ReadLong(bus, sp + 0x24);

            Assert.That(stageb, Is.EqualTo(0xFEFE0002u),
                "bei_stageb = accessAddress+2 even when PC == accessAddress");
        }

        // ================================================================
        // 68030 Uses Same Format $B as 68020
        // ================================================================

        [Test]
        public void FormatB_68030_SameAs68020_DataFault()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create030(bus);
            uint sp = TriggerBusError020(bus, cpu, 5, true, 0x00CAFE00);

            // Verify it's Format $B
            ushort fvWord = ReadWord(bus, sp + 0x06);
            Assert.That(fvWord & 0xF000, Is.EqualTo(0xB000), "68030 should use Format $B");

            // Verify SSW
            ushort ssw = ReadWord(bus, sp + 0x0A);
            Assert.That(ssw & 0x0007, Is.EqualTo(5), "SSW fcode=5");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW DF=1");
            Assert.That(ssw & 0x0040, Is.EqualTo(0x0040), "SSW RW=1");

            // Verify fault address
            Assert.That(ReadLong(bus, sp + 0x10), Is.EqualTo(0x00CAFE00u), "Fault address");
        }

        [Test]
        public void FormatB_68030_InsnFault_SameSSW()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create030(bus);
            uint sp = TriggerBusError020(bus, cpu, 6, true);

            ushort ssw = ReadWord(bus, sp + 0x0A);
            Assert.That(ssw & 0x8000, Is.EqualTo(0x8000), "68030 SSW faultc=1 for insn fetch");
            Assert.That(ssw & 0x2000, Is.EqualTo(0x2000), "68030 SSW rerunc=1 for insn fetch");
            Assert.That(ssw & 0x0100, Is.EqualTo(0), "68030 SSW DF=0 for insn fetch");
        }

        // ================================================================
        // Cross-CPU: 68000 Has NO SSW (Different Frame)
        // ================================================================

        [Test]
        public void Format68000_NoSSW_14ByteFrame()
        {
            // 68000 uses a 14-byte frame with access info word, not SSW
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, HANDLER_ADDR);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            cpu.Reset();

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00DEAD00, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);

            // 68000 frame = 14 bytes
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 14), "68000 bus error frame = 14 bytes");

            // SP+0: Access info word (NOT SSW)
            ushort accessInfo = ReadWord(bus, sp);
            Assert.That(accessInfo & 0x0007, Is.EqualTo(5), "68000 access info FC=5");
            Assert.That(accessInfo & 0x0010, Is.EqualTo(0x0010), "68000 access info R/W=1 (read)");
            Assert.That(accessInfo & 0x0008, Is.EqualTo(0x0008),
                "68000 access info I/N=1 (data access, not instruction)");

            // SP+2: Access address (long)
            Assert.That(ReadLong(bus, sp + 2), Is.EqualTo(0x00DEAD00u), "68000 access address");

            // SP+6: IR
            Assert.That(ReadWord(bus, sp + 6), Is.EqualTo((ushort)0x4E71), "68000 IR");

            // SP+10: PC, 2-10 bytes past the instruction (M68000UM, section 6.3.9.1)
            Assert.That(ReadLong(bus, sp + 10), Is.EqualTo(0x1002u), "68000 PC = the address reached");
        }

        [Test]
        public void Format68000_InsnFetch_INBitClear()
        {
            // For instruction fetch (FC=2/6), the I/N bit should be 0
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, HANDLER_ADDR);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            cpu.Reset();

            cpu.State.FunctionCode = 6;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00001000, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort accessInfo = ReadWord(bus, sp);
            Assert.That(accessInfo & 0x0008, Is.EqualTo(0),
                "68000 I/N=0 for instruction fetch (FC=6)");
        }

        // ================================================================
        // Cross-CPU: 68010 Format $8 (Different SSW Layout)
        // ================================================================

        [Test]
        public void Format8_68010_DifferentSSWLayout()
        {
            // 68010 has a different SSW layout than 68020/030:
            //   Bit 15: RR (rerun), Bit 13: IF, Bit 12: DF, Bit 8: RW
            // Verify the 68010-specific bits
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, HANDLER_ADDR);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            cpu.Reset();

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00DEAD00, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);

            // 68010 frame = 58 bytes (Format $8)
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 58), "68010 Format $8 = 58 bytes");

            // Format word at SP+$06
            ushort fvWord = ReadWord(bus, sp + 6);
            Assert.That(fvWord & 0xF000, Is.EqualTo(0x8000), "68010 Format $8");

            // SSW at SP+$08 (different offset than 68020!)
            ushort ssw = ReadWord(bus, sp + 8);
            Assert.That(ssw & 0x0007, Is.EqualTo(5), "68010 SSW FC=5");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "68010 SSW RW=1 (read)");
            Assert.That(ssw & 0x1000, Is.EqualTo(0x1000), "68010 SSW DF=1 (data fetch)");
            Assert.That(ssw & 0x2000, Is.EqualTo(0), "68010 SSW IF=0 (not instruction)");
        }

        [Test]
        public void Format8_68010_InsnFetch_IFSet()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, HANDLER_ADDR);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            cpu.Reset();

            cpu.State.FunctionCode = 6;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00001000, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x2000, Is.EqualTo(0x2000), "68010 SSW IF=1 for insn fetch");
            Assert.That(ssw & 0x1000, Is.EqualTo(0), "68010 SSW DF=0 for insn fetch");
        }

        // ================================================================
        // Address Error (vector 3) — Same Format $B But Different PC
        // ================================================================

        [Test]
        public void FormatB_AddressError_PC_IsCurrentPC()
        {
            // Address error uses current PC, not PPC
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006; // PC has advanced

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.AddressError,
                0x00001001, true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x1006u),
                "Address error should use current PC (not PPC)");

            ushort fvWord = ReadWord(bus, sp + 6);
            Assert.That(fvWord & 0x0FFF, Is.EqualTo(3 * 4),
                "Vector offset for address error = 12");
        }

        // ================================================================
        // Supervisor Mode Entry During Bus Error
        // ================================================================

        [Test]
        public void FormatB_UserMode_SwitchesToSupervisor()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 1;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00123456, true, 0x4E71);

            Assert.That(cpu.State.SupervisorFlag, Is.EqualTo(1),
                "Should be in supervisor mode after bus error");
            Assert.That(cpu.State.USP, Is.EqualTo(0x8000u),
                "USP should be saved");
        }

        [Test]
        public void FormatB_VectorsToHandler()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);
            TriggerBusError020(bus, cpu, 5, true);

            Assert.That(cpu.State.PC, Is.EqualTo(HANDLER_ADDR),
                "PC should be loaded from bus error vector");
        }

        // ================================================================
        // All FC Values — Comprehensive SSW Encoding
        // ================================================================

        [TestCase(1, true, 1, 0x0100, 0x0000, TestName = "SSW_FC1_Read_DF")]
        [TestCase(1, false, 1, 0x0100, 0x0000, TestName = "SSW_FC1_Write_DF")]
        [TestCase(2, true, 2, 0x0000, 0xA000, TestName = "SSW_FC2_Read_InsnFault")]
        [TestCase(5, true, 5, 0x0100, 0x0000, TestName = "SSW_FC5_Read_DF")]
        [TestCase(5, false, 5, 0x0100, 0x0000, TestName = "SSW_FC5_Write_DF")]
        [TestCase(6, true, 6, 0x0000, 0xA000, TestName = "SSW_FC6_Read_InsnFault")]
        public void SSW_AllFCValues(int inputFC, bool isRead, int expectedFcode,
            int expectedDF, int expectedInsnBits)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create020(bus);

            // For user-space FCs, set up user mode
            if (inputFC <= 3)
            {
                cpu.State.SupervisorFlag = 0;
                cpu.State.USP = 0x8000;
            }

            cpu.State.FunctionCode = inputFC;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError,
                0x00DEAD00, isRead, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 0x0A);

            Assert.That(ssw & 0x0007, Is.EqualTo(expectedFcode),
                $"SSW fcode should be {expectedFcode}");
            Assert.That(ssw & 0x0100, Is.EqualTo(expectedDF),
                $"SSW DF bit for FC={inputFC}");
            Assert.That(ssw & 0xA000, Is.EqualTo(expectedInsnBits),
                $"SSW insn fault bits for FC={inputFC}");

            if (isRead)
                Assert.That(ssw & 0x0040, Is.EqualTo(0x0040), "SSW RW=1 for read");
            else
                Assert.That(ssw & 0x0040, Is.EqualTo(0), "SSW RW=0 for write");
        }
    }
}
