// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Comprehensive tests for exception frame generation and RTE handling.
    ///
    /// Validates:
    ///   - 68010 Format $8 bus error frame: SSW encoding, FC bits, IF/DF, R/W, fault address, PPC
    ///   - 68010 Format 0 normal exception frame: SR, PC, format/vector word
    ///   - 68000 Group 0 frame (14 bytes): access info, FC, I/N, R/W
    ///   - RTE: restores SR/PC from Format 0, Format $8, and verifies SP adjustment
    ///   - Interrupt frame: Format 0 with correct vector encoding
    ///   - FC capture: verifies faultFC is captured before overwrite
    ///   - Supervisor mode entry: verifies USP→SSP switch during exception
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class ExceptionFrameTests
    {
        // Standard memory layout for tests
        private const uint INITIAL_SSP = 0x10000;
        private const uint PROGRAM_START = 0x1000;
        private const uint HANDLER_ADDR = 0x2000;
        private const uint BUS_ERROR_VECTOR = 2;
        private const uint ADDRESS_ERROR_VECTOR = 3;

        #region Helper Methods

        /// <summary>
        /// Create a 68010 CPU with standard vector table and supervisor mode.
        /// </summary>
        private static MC68KCpu Create68010(MockSystemBus bus)
        {
            // Vector table
            bus.WriteLong(0x00, INITIAL_SSP);          // SSP
            bus.WriteLong(0x04, PROGRAM_START);         // Reset PC
            bus.WriteLong(0x08, HANDLER_ADDR);          // Bus error handler
            bus.WriteLong(0x0C, HANDLER_ADDR);          // Address error handler

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            cpu.Reset();
            return cpu;
        }

        /// <summary>
        /// Create a 68000 CPU with standard vector table and supervisor mode.
        /// </summary>
        private static MC68KCpu Create68000(MockSystemBus bus)
        {
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, PROGRAM_START);
            bus.WriteLong(0x08, HANDLER_ADDR);
            bus.WriteLong(0x0C, HANDLER_ADDR);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            cpu.Reset();
            return cpu;
        }

        /// <summary>
        /// Read a 16-bit word from the bus at the given address.
        /// </summary>
        private static ushort ReadWord(MockSystemBus bus, uint addr)
        {
            return bus.ReadMemory16(addr);
        }

        /// <summary>
        /// Read a 32-bit long from the bus at the given address.
        /// </summary>
        private static uint ReadLong(MockSystemBus bus, uint addr)
        {
            return bus.ReadMemory32(addr);
        }

        #endregion

        // =====================================================================
        // 68010 Format $8 Bus Error Frame — SSW Encoding
        // =====================================================================

        #region SSW Tests

        [Test]
        public void Format8_SSW_SupervisorDataRead_HasFC5_DFSet_RWSet()
        {
            // Supervisor data read: FC=5, DF=1 (bit 12), R/W=1 (bit 8)
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 5; // Supervisor data space
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;
            cpu.State.IR = 0x1039; // MOVE.B (xxx).L, D0

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            ushort ssw = ReadWord(bus, sp + 8);

            // FC bits [2:0] = 5
            Assert.That(ssw & 0x07, Is.EqualTo(5), "SSW FC bits should be 5 (supervisor data)");
            // R/W bit 8 = 1 (read)
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW R/W bit should be set for read");
            // DF bit 12 = 1 (data fetch)
            Assert.That(ssw & 0x1000, Is.EqualTo(0x1000), "SSW DF bit should be set for data space");
            // IF bit 13 = 0 (not instruction fetch)
            Assert.That(ssw & 0x2000, Is.EqualTo(0), "SSW IF bit should be clear for data space");
            // Full SSW value
            Assert.That(ssw, Is.EqualTo((ushort)0x1105), "SSW for supervisor data read = 0x1105");
        }

        [Test]
        public void Format8_SSW_SupervisorDataWrite_HasFC5_DFSet_RWClear()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: false, 0x13C0);

            uint sp = cpu.State.SSP;
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(5), "SSW FC bits should be 5");
            Assert.That(ssw & 0x0100, Is.EqualTo(0), "SSW R/W bit should be clear for write");
            Assert.That(ssw & 0x1000, Is.EqualTo(0x1000), "SSW DF bit should be set");
            Assert.That(ssw, Is.EqualTo((ushort)0x1005), "SSW for supervisor data write = 0x1005");
        }

        [Test]
        public void Format8_SSW_SupervisorProgramRead_HasFC6_IFSet()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 6; // Supervisor program space
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x1000, isRead: true, 0x4E71);

            uint sp = cpu.State.SSP;
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(6), "SSW FC bits should be 6 (supervisor program)");
            Assert.That(ssw & 0x2000, Is.EqualTo(0x2000), "SSW IF bit should be set for program space");
            Assert.That(ssw & 0x1000, Is.EqualTo(0), "SSW DF bit should be clear for program space");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW R/W should be set (read)");
            Assert.That(ssw, Is.EqualTo((ushort)0x2106), "SSW for supervisor program read = 0x2106");
        }

        [Test]
        public void Format8_SSW_UserDataRead_HasFC1_DFSet()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Simulate user mode fault — set SupervisorFlag=0 before calling
            // (ProcessBusAddressError will switch to supervisor mode internally)
            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 1; // User data space
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00050000, isRead: true, 0x1039);

            // After exception: now in supervisor mode, SP is SSP
            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(1), "SSW FC bits should be 1 (user data)");
            Assert.That(ssw & 0x1000, Is.EqualTo(0x1000), "SSW DF bit should be set for data space");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW R/W should be set (read)");
            Assert.That(ssw, Is.EqualTo((ushort)0x1101), "SSW for user data read = 0x1101");
        }

        [Test]
        public void Format8_SSW_UserProgramRead_HasFC2_IFSet()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 2; // User program space
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x1000, isRead: true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(2), "SSW FC bits should be 2 (user program)");
            Assert.That(ssw & 0x2000, Is.EqualTo(0x2000), "SSW IF bit should be set for program space");
            Assert.That(ssw & 0x1000, Is.EqualTo(0), "SSW DF bit should be clear");
            Assert.That(ssw, Is.EqualTo((ushort)0x2102), "SSW for user program read = 0x2102");
        }

        [Test]
        public void Format8_SSW_UserDataWrite_HasFC1_RWClear()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 1;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00050000, isRead: false, 0x13C0);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(1), "SSW FC bits should be 1");
            Assert.That(ssw & 0x0100, Is.EqualTo(0), "SSW R/W should be clear for write");
            Assert.That(ssw, Is.EqualTo((ushort)0x1001), "SSW for user data write = 0x1001");
        }

        [Test]
        public void Format8_SSW_MovesFC3_HasFC3_NeitherIFNorDF()
        {
            // MOVES with FC=3 (Sun2 IO/MMU space) — neither program nor data
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 3; // FC3 (IO space on Sun2)
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1004;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00060000, isRead: true, 0x0E00);

            uint sp = cpu.State.SSP;
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(3), "SSW FC bits should be 3");
            Assert.That(ssw & 0x2000, Is.EqualTo(0), "SSW IF bit should be clear (FC3 is neither)");
            Assert.That(ssw & 0x1000, Is.EqualTo(0), "SSW DF bit should be clear (FC3 is neither)");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW R/W should be set (read)");
            Assert.That(ssw, Is.EqualTo((ushort)0x0103), "SSW for FC3 read = 0x0103");
        }

        [Test]
        public void Format8_SSW_StaleFC_UserMode_CorrectedToFC1()
        {
            // FC is stale (FC=5 from last exception processing) but CPU is in user mode.
            // Should be corrected to FC=1 (user data).
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 5; // STALE — should be corrected to 1
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00050000, isRead: true, 0x1039);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(1),
                "SSW FC should be corrected from stale 5 to 1 in user mode");
        }

        [Test]
        public void Format8_SSW_StaleFC6_UserMode_CorrectedToFC1()
        {
            // FC=6 (supervisor program, stale from reset) but CPU is in user mode.
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 6; // STALE
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x1000, isRead: true, 0x4E71);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(1),
                "SSW FC should be corrected from stale 6 to 1 in user mode");
        }

        [Test]
        public void Format8_SSW_FC0_DerivedFromSupervisorFlag()
        {
            // FC=0 (never explicitly set) — should derive from supervisor flag
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 0; // Never set
            cpu.State.SupervisorFlag = 1;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x07, Is.EqualTo(5),
                "SSW FC should be derived as 5 (supervisor data) when FC=0 and supervisor mode");
        }

        [Test]
        public void Format8_SSW_UpperBitsReserved_AllZero()
        {
            // RR (15), reserved (14), RM (11), HB (10), BY (9), reserved (7-3) should all be 0
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            ushort ssw = ReadWord(bus, sp + 8);

            // Mask out the bits we set (FC 2:0, R/W 8, IF 13, DF 12)
            ushort reservedMask = 0xC6F8; // bits 15,14,11,10,9,7,6,5,4,3
            Assert.That(ssw & reservedMask, Is.EqualTo(0),
                "Reserved SSW bits (RR, RM, HB, BY, 7-3) should all be zero");
        }

        #endregion

        // =====================================================================
        // 68010 Format $8 Bus Error Frame — Full Layout
        // =====================================================================

        #region Format $8 Frame Layout

        [Test]
        public void Format8_FrameLayout_AllFieldsCorrect()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Set up known state
            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;         // Start of faulting instruction
            cpu.State.PC = 0x1006;          // PC has advanced past it
            cpu.State.IR = 0x1039;          // MOVE.B (xxx).L, D0
            cpu.State.NFlag = 0x80;         // Set N flag
            cpu.State.NotZFlag = 1;         // Clear Z flag (NotZ=1 means Z=0)
            cpu.State.InterruptMask = 3;

            ushort expectedSR = SRHelpers.GetSR(ref cpu.State);

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;

            // SP+$00: SR
            ushort frameSR = ReadWord(bus, sp);
            Assert.That(frameSR, Is.EqualTo(expectedSR), "Frame SR should match pre-exception SR");

            // SP+$02: PC (should be PPC for bus error)
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x1000u), "Frame PC should be PPC (0x1000) for bus error");

            // SP+$06: Format/Vector word
            ushort formatVector = ReadWord(bus, sp + 6);
            Assert.That(formatVector & 0xF000, Is.EqualTo(0x8000), "Format nibble should be $8");
            Assert.That(formatVector & 0x0FFF, Is.EqualTo(BUS_ERROR_VECTOR * 4),
                "Vector offset should be bus error vector * 4 = 8");
            Assert.That(formatVector, Is.EqualTo((ushort)0x8008), "Format/vector = 0x8008 for bus error");

            // SP+$08: SSW
            ushort ssw = ReadWord(bus, sp + 8);
            Assert.That(ssw, Is.EqualTo((ushort)0x1105), "SSW = 0x1105 for supervisor data read");

            // SP+$0A: Fault address
            uint faultAddr = ReadLong(bus, sp + 0x0A);
            Assert.That(faultAddr, Is.EqualTo(0x00080000u), "Fault address should be 0x00080000");

            // SP+$0E to SP+$39: Internal state (22 words)
            // Most are zeroed in emulation, except word 5 (SP+$18) which is the
            // Instruction Input Buffer — contains the IR value from the faulting instruction.
            for (int i = 0; i < 22; i++)
            {
                ushort internalWord = ReadWord(bus, sp + 0x0Eu + (uint)(i * 2));
                if (i == 5)
                {
                    // Word 5 = Instruction Input Buffer (IR)
                    Assert.That(internalWord, Is.EqualTo((ushort)0x1039),
                        $"Internal state word {i} at SP+${0x0E + i * 2:X2} should be IR (0x1039)");
                }
                else
                {
                    Assert.That(internalWord, Is.EqualTo((ushort)0),
                        $"Internal state word {i} at SP+${0x0E + i * 2:X2} should be zero");
                }
            }

            // Total frame size: 58 bytes = SP should be INITIAL_SSP - 58
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 58), "SP should be decremented by 58 bytes");
        }

        [Test]
        public void Format8_BusError_PC_IsPPC()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x2000; // Instruction that faulted
            cpu.State.PC = 0x2008; // PC advanced past it

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00090000, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x2000u),
                "Bus error frame PC should be PPC (instruction start)");
        }

        [Test]
        public void Format8_AddressError_PC_IsCurrentPC()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x2000;
            cpu.State.PC = 0x2008; // PC advanced

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.AddressError, 0x00090001, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x2008u),
                "Address error frame PC should be current PC (not PPC)");
        }

        [Test]
        public void Format8_AddressError_FormatVector_Is800C()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x2000;
            cpu.State.PC = 0x2004;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.AddressError, 0x00090001, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            ushort formatVector = ReadWord(bus, sp + 6);
            Assert.That(formatVector, Is.EqualTo((ushort)0x800C),
                "Format/vector for address error = 0x800C (format $8, vector 3*4=12)");
        }

        [Test]
        public void Format8_FaultAddress_PreservedExactly()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            uint faultAddress = 0x00ABCDEF;
            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, faultAddress, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            uint frameFaultAddr = ReadLong(bus, sp + 0x0A);
            Assert.That(frameFaultAddr, Is.EqualTo(faultAddress),
                "Fault address in frame should match exactly");
        }

        [Test]
        public void Format8_SR_SavedBeforeSupervisorSwitch()
        {
            // CPU is in user mode — SR should show user mode (S=0) in the saved frame
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.InterruptMask = 0;
            cpu.State.NFlag = 0;
            cpu.State.NotZFlag = 0; // Z=1
            cpu.State.FunctionCode = 1;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ushort expectedSR = SRHelpers.GetSR(ref cpu.State); // Should have S=0

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00050000, isRead: true, 0x1039);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort frameSR = ReadWord(bus, sp);

            Assert.That(frameSR & 0x2000, Is.EqualTo(0),
                "Saved SR should show user mode (S bit = 0)");
            Assert.That(frameSR, Is.EqualTo(expectedSR),
                "Saved SR should be the pre-exception value");
        }

        [Test]
        public void Format8_AfterException_InSupervisorMode()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.FunctionCode = 1;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00050000, isRead: true, 0x1039);

            Assert.That(cpu.State.SupervisorFlag, Is.Not.EqualTo(0),
                "CPU should be in supervisor mode after exception");
            Assert.That(cpu.State.TraceFlag, Is.EqualTo(0),
                "Trace flag should be cleared after exception");
        }

        [Test]
        public void Format8_VBR_OffsetsVectorRead()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Set VBR to a non-zero value
            cpu.State.VBR = 0x4000;
            // Write bus error handler address at VBR + 8
            bus.WriteLong(0x4008, 0x3000);
            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            Assert.That(cpu.State.PC, Is.EqualTo(0x3000u),
                "PC should be loaded from VBR + vector offset (0x4000 + 8 = 0x4008)");
        }

        #endregion

        // =====================================================================
        // 68000 Group 0 Frame (14 bytes)
        // =====================================================================

        #region 68000 Group 0 Frame

        [Test]
        public void Frame68000_Layout_AllFieldsCorrect()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68000(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;
            cpu.State.IR = 0x1039;
            cpu.State.InterruptMask = 7;

            ushort expectedSR = SRHelpers.GetSR(ref cpu.State);

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;

            // SP+0: Access Info — R/W (bit 4) | I/N (bit 3) | FC (bits 2:0)
            ushort accessInfo = ReadWord(bus, sp);
            Assert.That(accessInfo & 0x07, Is.EqualTo(5), "Access info FC bits should be 5");
            Assert.That(accessInfo & 0x10, Is.EqualTo(0x10), "Access info R/W bit should be set (read)");
            Assert.That(accessInfo & 0x08, Is.EqualTo(0x08), "Access info I/N should be 1 (data, not instruction)");

            // SP+2: Access Address
            uint accessAddr = ReadLong(bus, sp + 2);
            Assert.That(accessAddr, Is.EqualTo(0x00080000u), "Access address should be 0x00080000");

            // SP+6: Instruction Register
            ushort ir = ReadWord(bus, sp + 6);
            Assert.That(ir, Is.EqualTo((ushort)0x1039), "IR should be 0x1039");

            // SP+8: Status Register
            ushort frameSR = ReadWord(bus, sp + 8);
            Assert.That(frameSR, Is.EqualTo(expectedSR), "SR should match pre-exception value");

            // SP+10: Program Counter, 2-10 bytes past the instruction (M68000UM, section 6.3.9.1)
            uint framePC = ReadLong(bus, sp + 10);
            Assert.That(framePC, Is.EqualTo(0x1006u), "PC should be the address reached (0x1006) for bus error");

            // Total frame: 14 bytes
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 14), "SP should be decremented by 14 bytes");
        }

        [Test]
        public void Frame68000_AccessInfo_Read_SupervisorData()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68000(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            ushort accessInfo = ReadWord(bus, sp);

            // R/W=1 (read), I/N=1 (not instruction), FC=5
            Assert.That(accessInfo, Is.EqualTo((ushort)0x001D),
                "Access info for supervisor data read = 0x001D (R/W=1, I/N=1, FC=5)");
        }

        [Test]
        public void Frame68000_AccessInfo_Write_SupervisorData()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68000(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: false, 0x13C0);

            uint sp = cpu.State.SSP;
            ushort accessInfo = ReadWord(bus, sp);

            // R/W=0 (write), I/N=1 (not instruction), FC=5
            Assert.That(accessInfo, Is.EqualTo((ushort)0x000D),
                "Access info for supervisor data write = 0x000D (R/W=0, I/N=1, FC=5)");
        }

        [Test]
        public void Frame68000_AccessInfo_InstructionFetch_SupervisorProgram()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68000(bus);

            cpu.State.FunctionCode = 6; // Supervisor program space
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1002;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x1000, isRead: true, 0x4E71);

            uint sp = cpu.State.SSP;
            ushort accessInfo = ReadWord(bus, sp);

            // R/W=1 (read), I/N=0 (instruction fetch), FC=6
            Assert.That(accessInfo & 0x07, Is.EqualTo(6), "FC should be 6");
            Assert.That(accessInfo & 0x10, Is.EqualTo(0x10), "R/W should be set (read)");
            Assert.That(accessInfo & 0x08, Is.EqualTo(0), "I/N should be 0 (instruction fetch)");
            Assert.That(accessInfo, Is.EqualTo((ushort)0x0016),
                "Access info for supervisor program read = 0x0016 (R/W=1, I/N=0, FC=6)");
        }

        [Test]
        public void Frame68000_BusError_PC_IsPastTheInstruction()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68000(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x2000;
            cpu.State.PC = 0x2008;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            uint framePC = ReadLong(bus, sp + 10);
            // M68000UM, section 6.3.9.1: 2-10 bytes past the first word of the instruction.
            Assert.That(framePC, Is.EqualTo(0x2008u), "68000 bus error frame PC should be the address reached");
        }

        [Test]
        public void Frame68000_AddressError_PC_IsCurrentPC()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68000(bus);

            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x2000;
            cpu.State.PC = 0x2008;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.AddressError, 0x00090001, isRead: true, 0x1039);

            uint sp = cpu.State.SSP;
            uint framePC = ReadLong(bus, sp + 10);
            Assert.That(framePC, Is.EqualTo(0x2008u), "68000 address error frame PC should be current PC");
        }

        #endregion

        // =====================================================================
        // 68010 Format 0 Normal Exception Frame
        // =====================================================================

        #region Format 0 Frame

        [Test]
        public void Format0_Layout_AllFieldsCorrect()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Set up vectors for privilege violation (vector 8)
            bus.WriteLong(0x20, 0x3000); // Vector 8 = privilege violation

            cpu.State.InterruptMask = 4;
            cpu.State.NFlag = 0x80;
            cpu.State.PC = 0x1234;
            // Privilege violation is an INSTRUCTION-FAULT vector: the frame PC is the
            // faulting-instruction address (PPC), not the next instruction (PC). Calling
            // ProcessException directly bypasses ExecuteOne's PPC=PC seeding, so set it here.
            cpu.State.PPC = 0x1234;

            ushort expectedSR = SRHelpers.GetSR(ref cpu.State);

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.PrivilegeViolation);

            uint sp = cpu.State.SSP;

            // SP+$00: SR
            ushort frameSR = ReadWord(bus, sp);
            Assert.That(frameSR, Is.EqualTo(expectedSR), "Frame SR should match pre-exception SR");

            // SP+$02: PC
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x1234u), "Frame PC should be pre-exception PC");

            // SP+$06: Format/Vector word (Format 0, vector 8)
            ushort formatVector = ReadWord(bus, sp + 6);
            Assert.That(formatVector & 0xF000, Is.EqualTo(0), "Format should be 0");
            Assert.That(formatVector & 0x0FFF, Is.EqualTo(8 * 4),
                "Vector offset should be 8 * 4 = 32 = 0x20");
            Assert.That(formatVector, Is.EqualTo((ushort)0x0020),
                "Format/vector for privilege violation = 0x0020");

            // Total frame: 8 bytes
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 8), "Format 0 frame is 8 bytes");
        }

        [Test]
        public void Format0_Trap_VectorEncoding()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Set up TRAP #0 vector (vector 32)
            bus.WriteLong(0x80, 0x5000); // Vector 32 = TRAP #0

            cpu.State.PC = 0x1000;

            ExceptionHandling.ProcessTrap(ref cpu.State, 0);

            uint sp = cpu.State.SSP;
            ushort formatVector = ReadWord(bus, sp + 6);

            Assert.That(formatVector, Is.EqualTo((ushort)0x0080),
                "Format/vector for TRAP #0 = 0x0080 (format 0, vector 32*4=128=0x80)");
            Assert.That(cpu.State.PC, Is.EqualTo(0x5000u),
                "PC should be loaded from TRAP #0 vector");
        }

        [Test]
        public void Format0_Trap15_VectorEncoding()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Set up TRAP #15 vector (vector 47)
            bus.WriteLong(47 * 4, 0x6000);

            cpu.State.PC = 0x1000;

            ExceptionHandling.ProcessTrap(ref cpu.State, 15);

            uint sp = cpu.State.SSP;
            ushort formatVector = ReadWord(bus, sp + 6);

            Assert.That(formatVector, Is.EqualTo((ushort)(47 * 4)),
                "Format/vector for TRAP #15 = vector 47 * 4");
        }

        [Test]
        public void Format0_TraceCleared_AfterException()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            bus.WriteLong(0x20, 0x3000);

            cpu.State.TraceFlag = 1;
            cpu.State.TraceFlagT0 = 1;
            cpu.State.PC = 0x1234;

            ushort savedSR = SRHelpers.GetSR(ref cpu.State);
            Assert.That(savedSR & 0x8000, Is.Not.EqualTo(0), "Pre-exception SR should have T1 set");

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.PrivilegeViolation);

            Assert.That(cpu.State.TraceFlag, Is.EqualTo(0), "T1 should be cleared after exception");
            Assert.That(cpu.State.TraceFlagT0, Is.EqualTo(0), "T0 should be cleared after exception");

            // But saved SR should still have trace bits
            uint sp = cpu.State.SSP;
            ushort frameSR = ReadWord(bus, sp);
            Assert.That(frameSR & 0x8000, Is.Not.EqualTo(0),
                "Saved SR in frame should still have T1 set");
        }

        [Test]
        public void Format0_68000_NoFormatWord()
        {
            // 68000 normal exceptions push only SR + PC (6 bytes, no format/vector word)
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68000(bus);

            bus.WriteLong(0x20, 0x3000);

            cpu.State.PC = 0x1234;
            // Privilege violation is an INSTRUCTION-FAULT vector: the frame PC is the
            // faulting-instruction address (PPC), not the next instruction (PC). Calling
            // ProcessException directly bypasses ExecuteOne's PPC=PC seeding, so set it here.
            cpu.State.PPC = 0x1234;

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.PrivilegeViolation);

            uint sp = cpu.State.SSP;

            // SP+$00: SR
            // SP+$02: PC
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x1234u), "68000 frame PC");

            // Total: 6 bytes
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 6), "68000 normal exception frame is 6 bytes");
        }

        #endregion

        // =====================================================================
        // Interrupt Frame
        // =====================================================================

        #region Interrupt Frame

        [Test]
        public void Interrupt_Format0_VectorCorrect()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Autovector for level 5: vector 29 (24 + 5)
            bus.WriteLong(29 * 4, 0x4000);

            cpu.State.PC = 0x1234;
            cpu.State.InterruptMask = 0;

            ExceptionHandling.ProcessInterrupt(ref cpu.State, 5, 29);

            uint sp = cpu.State.SSP;

            // Format/vector word
            ushort formatVector = ReadWord(bus, sp + 6);
            Assert.That(formatVector, Is.EqualTo((ushort)(29 * 4)),
                "Interrupt format/vector = vector 29 * 4");

            // PC preserved
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x1234u), "Interrupt frame PC should be current PC");

            // Interrupt mask updated
            Assert.That(cpu.State.InterruptMask, Is.EqualTo(5),
                "Interrupt mask should be set to interrupt level");

            // Frame size
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 8), "Interrupt frame is 8 bytes (Format 0)");
        }

        [Test]
        public void Interrupt_StopFlagCleared()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            bus.WriteLong(25 * 4, 0x4000); // Autovector level 1

            cpu.State.StopFlag = 1;
            cpu.State.PC = 0x1234;

            ExceptionHandling.ProcessInterrupt(ref cpu.State, 1, 25);

            Assert.That(cpu.State.StopFlag, Is.EqualTo(0), "Stop flag should be cleared by interrupt");
        }

        [Test]
        public void Interrupt_SR_SavedWithOldMask()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            bus.WriteLong(29 * 4, 0x4000);

            cpu.State.InterruptMask = 2;
            cpu.State.PC = 0x1234;

            ushort expectedSR = SRHelpers.GetSR(ref cpu.State);

            ExceptionHandling.ProcessInterrupt(ref cpu.State, 5, 29);

            uint sp = cpu.State.SSP;
            ushort frameSR = ReadWord(bus, sp);

            // Saved SR should have old interrupt mask (2), not new mask (5)
            Assert.That((frameSR >> 8) & 0x07, Is.EqualTo(2),
                "Saved SR should have old interrupt mask (2)");
            Assert.That(frameSR, Is.EqualTo(expectedSR), "Full saved SR should match pre-interrupt value");
        }

        [Test]
        public void Interrupt_UserToSupervisor_USPSaved()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            bus.WriteLong(25 * 4, 0x4000);

            cpu.State.SupervisorFlag = 0;
            cpu.State.USP = 0x8000;
            cpu.State.PC = 0x1234;
            cpu.State.InterruptMask = 0;

            ExceptionHandling.ProcessInterrupt(ref cpu.State, 1, 25);

            Assert.That(cpu.State.SupervisorFlag, Is.Not.EqualTo(0),
                "Should be in supervisor mode after interrupt");
            Assert.That(cpu.State.USP, Is.EqualTo(0x8000u),
                "USP should be preserved during mode switch");
        }

        #endregion

        // =====================================================================
        // RTE — Return from Exception
        // =====================================================================

        #region RTE Format 0

        [Test]
        public void RTE_Format0_RestoresSR_PC_SP()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Build a Format 0 frame on the stack manually
            uint sp = INITIAL_SSP - 8;

            // SR: supervisor mode, interrupt mask 3, N flag set
            ushort savedSR = 0x2300 | 0x08; // S=1, IPL=3, N=1
            bus.WriteWord(sp, savedSR);           // SR
            bus.WriteLong(sp + 2, 0x5678);        // PC
            bus.WriteWord(sp + 6, 0x0020);        // Format 0, vector 8 (privvio) * 4

            cpu.State.SSP = sp;
            RegisterAccess.WriteA(ref cpu.State, 7, sp);
            cpu.State.PC = 0x2000; // RTE instruction location

            // Write RTE opcode at PC
            bus.WriteWord(0x2000, 0x4E73); // RTE

            cpu.ExecuteOneSafe(); // Execute RTE

            Assert.That(cpu.State.PC, Is.EqualTo(0x5678u), "PC should be restored from frame");
            Assert.That(cpu.State.SupervisorFlag, Is.Not.EqualTo(0),
                "S flag should be restored (was set in saved SR)");
            Assert.That(cpu.State.InterruptMask, Is.EqualTo(3),
                "Interrupt mask should be restored to 3");
            Assert.That(RegisterAccess.ReadA(ref cpu.State, 7), Is.EqualTo(INITIAL_SSP),
                "SP should be restored (frame popped: +8 bytes)");
        }

        [Test]
        public void RTE_Format0_RestoresUserMode()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Build a Format 0 frame that returns to user mode
            uint sp = INITIAL_SSP - 8;

            ushort savedSR = 0x0000; // S=0 (user mode), IPL=0
            bus.WriteWord(sp, savedSR);
            bus.WriteLong(sp + 2, 0x5678);
            bus.WriteWord(sp + 6, 0x0020);

            // Set USP so it can be restored when switching to user mode
            cpu.State.USP = 0x8000;
            cpu.State.SSP = sp;
            RegisterAccess.WriteA(ref cpu.State, 7, sp);
            cpu.State.PC = 0x2000;

            bus.WriteWord(0x2000, 0x4E73); // RTE

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.SupervisorFlag, Is.EqualTo(0),
                "S flag should be restored to 0 (user mode)");
            Assert.That(cpu.State.PC, Is.EqualTo(0x5678u), "PC should be restored");
        }

        #endregion

        #region RTE Format 8

        [Test]
        public void RTE_Format8_PopsEntire58ByteFrame()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Build a Format $8 frame on the stack
            uint frameBase = INITIAL_SSP - 58;

            // SP+$00: SR (supervisor mode)
            bus.WriteWord(frameBase, 0x2700); // S=1, IPL=7
            // SP+$02: PC
            bus.WriteLong(frameBase + 2, 0xABCD);
            // SP+$06: Format/Vector (Format $8, bus error vector)
            bus.WriteWord(frameBase + 6, 0x8008);
            // SP+$08: SSW
            bus.WriteWord(frameBase + 8, 0x1105);
            // SP+$0A: Fault address
            bus.WriteLong(frameBase + 0x0A, 0x00080000);
            // SP+$0E..$39: Internal state (22 words = 44 bytes) — zeros
            for (int i = 0; i < 22; i++)
            {
                bus.WriteWord(frameBase + 0x0Eu + (uint)(i * 2), 0);
            }

            cpu.State.SSP = frameBase;
            RegisterAccess.WriteA(ref cpu.State, 7, frameBase);
            cpu.State.PC = 0x2000;

            bus.WriteWord(0x2000, 0x4E73); // RTE

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0xABCDu), "PC should be restored from frame");
            Assert.That(cpu.State.InterruptMask, Is.EqualTo(7), "IPL should be restored to 7");
            Assert.That(cpu.State.SupervisorFlag, Is.Not.EqualTo(0), "S flag should be restored");
            Assert.That(RegisterAccess.ReadA(ref cpu.State, 7), Is.EqualTo(INITIAL_SSP),
                "SP should be INITIAL_SSP after popping entire 58-byte frame");
        }

        [Test]
        public void RTE_Format8_RestoresCorrectPC_NotFaultAddress()
        {
            // Verify RTE restores the PC from the frame (SP+$02), NOT the fault address (SP+$0A)
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            uint frameBase = INITIAL_SSP - 58;

            bus.WriteWord(frameBase, 0x2700);
            bus.WriteLong(frameBase + 2, 0x1000);       // PC to restore
            bus.WriteWord(frameBase + 6, 0x8008);
            bus.WriteWord(frameBase + 8, 0x1105);
            bus.WriteLong(frameBase + 0x0A, 0x00080000); // Fault address (different!)
            for (int i = 0; i < 22; i++)
            {
                bus.WriteWord(frameBase + 0x0Eu + (uint)(i * 2), 0);
            }

            cpu.State.SSP = frameBase;
            RegisterAccess.WriteA(ref cpu.State, 7, frameBase);
            cpu.State.PC = 0x2000;
            bus.WriteWord(0x2000, 0x4E73);

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x1000u),
                "RTE should restore PC from frame (0x1000), not fault address (0x80000)");
        }

        #endregion

        // =====================================================================
        // Integration: Real Instruction → Bus Error → Handler → RTE
        // =====================================================================

        #region Integration Tests

        [Test]
        public void Integration_BusErrorRead_FrameCorrect_RTERestartsInstruction()
        {
            // Full integration: execute instruction that triggers bus error,
            // verify frame, then handler skips instruction and RTE continues
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, PROGRAM_START);
            bus.WriteLong(0x08, HANDLER_ADDR);

            // Program: MOVE.B ($80000).L, D0 → triggers bus error
            bus.WriteWord(PROGRAM_START, 0x1039);
            bus.WriteLong(PROGRAM_START + 2, 0x00080000);
            // After bus error handler skips: STOP
            bus.WriteWord(PROGRAM_START + 6, 0x4E72);
            bus.WriteWord(PROGRAM_START + 8, 0x2700);

            // Handler: skip past 6-byte instruction + RTE
            // ADDI.L #6, 2(SP) then RTE
            uint h = HANDLER_ADDR;
            bus.WriteWord(h, 0x06AF); h += 2;          // ADDI.L d16(A7)
            bus.WriteLong(h, 0x00000006); h += 4;       // #6
            bus.WriteWord(h, 0x0002); h += 2;           // d16=2
            bus.WriteWord(h, 0x4E73);                   // RTE

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            cpu.Reset();

            // Execute MOVE.B → bus error → pushes frame
            cpu.ExecuteOneSafe();

            // Verify we're at handler
            Assert.That(cpu.State.PC, Is.EqualTo(HANDLER_ADDR),
                "PC should be at bus error handler");

            // Read frame from stack before handler modifies it
            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);

            // Verify Format $8 frame
            ushort formatVector = ReadWord(bus, sp + 6);
            Assert.That(formatVector, Is.EqualTo((ushort)0x8008), "Should be Format $8 bus error");

            ushort ssw = ReadWord(bus, sp + 8);
            Assert.That(ssw & 0x07, Is.EqualTo(5), "SSW FC should be 5 (supervisor data)");
            Assert.That(ssw & 0x0100, Is.EqualTo(0x0100), "SSW R/W should indicate read");

            uint faultAddr = ReadLong(bus, sp + 0x0A);
            Assert.That(faultAddr, Is.EqualTo(0x00080000u), "Fault address should be 0x80000");

            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(PROGRAM_START),
                "Frame PC should be PPC = start of MOVE.B instruction");

            // Execute handler: ADDI.L #6, 2(SP) + RTE
            cpu.ExecuteOneSafe(); // ADDI.L
            cpu.ExecuteOneSafe(); // RTE

            // After RTE: should be at PROGRAM_START + 6 (STOP instruction)
            Assert.That(cpu.State.PC, Is.EqualTo(PROGRAM_START + 6),
                "After RTE with PC+6, should be at STOP instruction");

            cpu.ExecuteOneSafe(); // STOP
            Assert.That(cpu.State.StopFlag, Is.Not.EqualTo(0), "CPU should be stopped");
        }

        [Test]
        public void Integration_BusErrorWrite_FrameHasRWClear()
        {
            // Write to unmapped → bus error → verify SSW R/W = 0 (write)
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, PROGRAM_START);
            bus.WriteLong(0x08, HANDLER_ADDR);

            // CLR.L D0, then MOVE.B D0, ($80000).L → write bus error
            bus.WriteWord(PROGRAM_START, 0x4280);        // CLR.L D0
            bus.WriteWord(PROGRAM_START + 2, 0x13C0);   // MOVE.B D0, (xxx).L
            bus.WriteLong(PROGRAM_START + 4, 0x00080000);

            // Handler: STOP
            bus.WriteWord(HANDLER_ADDR, 0x4E72);
            bus.WriteWord(HANDLER_ADDR + 2, 0x2700);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            cpu.Reset();

            cpu.ExecuteOneSafe(); // CLR.L D0
            cpu.ExecuteOneSafe(); // MOVE.B → bus error

            Assert.That(cpu.State.PC, Is.EqualTo(HANDLER_ADDR), "Should be at handler");

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 8);

            Assert.That(ssw & 0x0100, Is.EqualTo(0), "SSW R/W should be 0 for write bus error");
            Assert.That(ssw & 0x07, Is.EqualTo(5), "SSW FC should be 5 (supervisor data)");
        }

        [Test]
        public void Integration_68000_BusError_FrameIs14Bytes()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, PROGRAM_START);
            bus.WriteLong(0x08, HANDLER_ADDR);

            // MOVE.B ($80000).L, D0 → bus error
            bus.WriteWord(PROGRAM_START, 0x1039);
            bus.WriteLong(PROGRAM_START + 2, 0x00080000);

            bus.WriteWord(HANDLER_ADDR, 0x4E72); // STOP
            bus.WriteWord(HANDLER_ADDR + 2, 0x2700);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            cpu.Reset();

            cpu.ExecuteOneSafe(); // MOVE.B → bus error

            uint sp = cpu.State.SSP;

            // 68000: 14-byte frame
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 14), "68000 bus error frame is 14 bytes");

            // Verify access info
            ushort accessInfo = ReadWord(bus, sp);
            Assert.That(accessInfo & 0x07, Is.EqualTo(5), "FC should be 5");
            Assert.That(accessInfo & 0x10, Is.EqualTo(0x10), "R/W should be 1 (read)");
            Assert.That(accessInfo & 0x08, Is.EqualTo(0x08), "I/N should be 1 (data)");

            // Verify fault address
            uint faultAddr = ReadLong(bus, sp + 2);
            Assert.That(faultAddr, Is.EqualTo(0x00080000u), "Fault address");

            // Verify PC: 2-10 bytes past the instruction (M68000UM, section 6.3.9.1)
            uint framePC = ReadLong(bus, sp + 10);
            Assert.That(framePC, Is.InRange(PROGRAM_START + 2, PROGRAM_START + 10), "PC should be past the instruction's first word");
        }

        [Test]
        public void Integration_NormalException_ThenBusError_SeparateFrames()
        {
            // Two exceptions in sequence: privilege violation (Format 0) then bus error (Format 8)
            // Verifies each frame type is built correctly and doesn't corrupt the other
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            // Set up separate handler addresses
            bus.WriteLong(0x08, 0x3000);  // Bus error handler
            bus.WriteLong(0x20, 0x4000);  // Privilege violation handler

            // First: trigger privilege violation
            cpu.State.PC = 0x1234;
            cpu.State.InterruptMask = 2;

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.PrivilegeViolation);

            uint sp1 = RegisterAccess.ReadA(ref cpu.State, 7);
            Assert.That(sp1, Is.EqualTo(INITIAL_SSP - 8), "First exception: Format 0 = 8 bytes");

            ushort fv1 = ReadWord(bus, sp1 + 6);
            Assert.That(fv1, Is.EqualTo((ushort)0x0020), "First frame: privilege violation vector");

            // Second: trigger bus error from the handler
            cpu.State.FunctionCode = 5;
            cpu.State.PPC = 0x4000;
            cpu.State.PC = 0x4006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead: true, 0x1039);

            uint sp2 = RegisterAccess.ReadA(ref cpu.State, 7);
            Assert.That(sp2, Is.EqualTo(sp1 - 58), "Second exception: Format 8 = 58 bytes stacked on top");

            ushort fv2 = ReadWord(bus, sp2 + 6);
            Assert.That(fv2, Is.EqualTo((ushort)0x8008), "Second frame: bus error Format $8");

            // First frame should still be intact underneath
            ushort fv1_check = ReadWord(bus, sp1 + 6);
            Assert.That(fv1_check, Is.EqualTo((ushort)0x0020),
                "First frame should still be intact under second frame");
        }

        #endregion

        // =====================================================================
        // All FC Values (0-7) — SSW encoding coverage
        // =====================================================================

        #region FC Sweep

        [TestCase(0, 5, true, ExpectedResult = (ushort)0x1105,
            Description = "FC=0 in supervisor mode → derived as FC=5, DF+R/W")]
        [TestCase(1, 1, true, ExpectedResult = (ushort)0x1101,
            Description = "FC=1 user data read → DF+R/W+FC1")]
        [TestCase(2, 2, true, ExpectedResult = (ushort)0x2102,
            Description = "FC=2 user program read → IF+R/W+FC2")]
        [TestCase(3, 3, true, ExpectedResult = (ushort)0x0103,
            Description = "FC=3 IO space read → R/W+FC3 (no IF/DF)")]
        [TestCase(4, 4, true, ExpectedResult = (ushort)0x0104,
            Description = "FC=4 reserved read → R/W+FC4 (no IF/DF)")]
        [TestCase(5, 5, true, ExpectedResult = (ushort)0x1105,
            Description = "FC=5 supervisor data read → DF+R/W+FC5")]
        [TestCase(6, 6, true, ExpectedResult = (ushort)0x2106,
            Description = "FC=6 supervisor program read → IF+R/W+FC6")]
        [TestCase(7, 7, true, ExpectedResult = (ushort)0x0107,
            Description = "FC=7 CPU space read → R/W+FC7 (no IF/DF)")]
        [TestCase(5, 5, false, ExpectedResult = (ushort)0x1005,
            Description = "FC=5 supervisor data write → DF+FC5 (no R/W)")]
        [TestCase(1, 1, false, ExpectedResult = (ushort)0x1001,
            Description = "FC=1 user data write → DF+FC1 (no R/W)")]
        public ushort Format8_SSW_AllFCValues(int inputFC, int expectedFC, bool isRead)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = Create68010(bus);

            cpu.State.FunctionCode = inputFC;
            // For FC 1-2: set user mode so the stale-FC correction doesn't override
            if (inputFC >= 1 && inputFC <= 2)
            {
                cpu.State.SupervisorFlag = 0;
                cpu.State.USP = 0x8000;
            }
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1006;

            ExceptionHandling.ProcessBusAddressError(
                ref cpu.State, TrapVector.BusError, 0x00080000, isRead, 0x1039);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort ssw = ReadWord(bus, sp + 8);

            // Verify FC bits are as expected
            Assert.That(ssw & 0x07, Is.EqualTo(expectedFC),
                $"SSW FC bits should be {expectedFC}");

            return ssw;
        }

        #endregion
    }
}
