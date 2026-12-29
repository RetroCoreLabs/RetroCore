//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Unit tests for ND-100 stack handling instructions: INIT, ENTR, LEAVE, ELEAV.
    ///
    /// Stack frame layout (offsets from B register):
    ///   LINK     = B - 0x80 (200₈)  - Return address
    ///   PREVB    = B - 0x7F (177₈)  - Previous B value
    ///   STP      = B - 0x7E (176₈)  - Stack top pointer (next frame address)
    ///   SMAX     = B - 0x7D (175₈)  - Stack maximum limit
    ///   ERRCODE  = B - 0x7B (173₈)  - Error code storage (ELEAV)
    /// </summary>
    public class ND100_StackHandlingTests
    {
        // Stack frame header offsets (octal values converted to hex)
        private const int SF_LINK = 0x80;      // 200₈
        private const int SF_PREVB = 0x7F;     // 177₈
        private const int SF_STP = 0x7E;       // 176₈
        private const int SF_SMAX = 0x7D;      // 175₈
        private const int SF_ERRCODE = 0x7B;   // 173₈

        // Frame header size in words (6 words: LINK, PREVB, STP, SMAX, reserved, ERRORCODE)
        private const int SF_FRAME_SIZE = 6;

        // Offset from stack start to B register (200 octal = 0x80)
        private const int SF_B_OFFSET = 0x80;

        // Opcodes (octal)
        private const ushort OP_INIT = 0xC05C;   // 0140134 octal = 0xC05C
        private const ushort OP_ENTR = 0xC05D;   // 0140135 octal = 0xC05D
        private const ushort OP_LEAVE = 0xC05E;  // 0140136 octal = 0xC05E
        private const ushort OP_ELEAV = 0xC05F;  // 0140137 octal = 0xC05F

        private ND100Memory mem;
        private CpuND100 cpu;
        private Registers regs;

        private readonly CpuND100.CpuType cputype = CpuND100.CpuType.ND100CX;
        private readonly CpuND100.MMSType mmstype = CpuND100.MMSType.MMS1;

        [SetUp]
        public void Setup()
        {
            mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test);
            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype, mmstype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
        }

        #region Helper Methods

        private uint OctalToUint(string oct)
        {
            return (uint)Numeric.ParseIntValue(oct);
        }

        private ushort OctalToUshort(string oct)
        {
            return (ushort)Numeric.ParseIntValue(oct);
        }

        private void ClearMemoryRange(uint start, uint count)
        {
            for (uint i = 0; i < count; i++)
            {
                cpu.WriteVirtualMemory(start + i, 0, CpuND100.PageTable.StandardPageTable);
            }
        }

        private void WriteOpcode(uint address, ushort opcode)
        {
            cpu.WriteVirtualMemory(address, opcode, CpuND100.PageTable.StandardPageTable);
        }

        private ushort ReadMemory(uint address)
        {
            return (ushort)cpu.ReadVirtualMemory(address, CpuND100.PageTable.StandardPageTable);
        }

        private void WriteMemory(uint address, ushort value)
        {
            cpu.WriteVirtualMemory(address, value, CpuND100.PageTable.StandardPageTable);
        }

        private void FetchAndExecute(uint address)
        {
            regs.PC = (ushort)address;
            var di = cpu.FetchInstruction(address);
            regs.fetchedInstructionRef = di;
            regs.PC++;  // Increment PC to point past the opcode before execution
            regs.ExecuteFetchedInstruction();
        }

        /// <summary>
        /// Read stack frame field value at given B register value
        /// </summary>
        private ushort ReadFrameField(ushort b, int offset)
        {
            return ReadMemory((uint)(b - offset));
        }

        /// <summary>
        /// Write stack frame field value at given B register value
        /// </summary>
        private void WriteFrameField(ushort b, int offset, ushort value)
        {
            WriteMemory((uint)(b - offset), value);
        }

        #endregion

        #region INIT Tests

        [Test]
        public void INIT_BasicInitialization()
        {
            // Arrange
            uint codeAddr = 0x1000;
            ushort stackStart = 0x2000;
            ushort stackDemand = 0x10;     // 16 words for local variables
            ushort maxStackSize = 0x100;   // 256 words max
            ushort originalB = 0x0500;

            ClearMemoryRange(codeAddr, 20);
            ClearMemoryRange(stackStart, maxStackSize);

            // Write INIT opcode at codeAddr
            WriteOpcode(codeAddr, OP_INIT);

            // INIT parameters follow the opcode:
            // +0: stack_demand
            // +1: stack_start
            // +2: max_stack_size
            // +3: flag (bit 0 = use alternative page table)
            // +4: (empty)
            // +5: error_return
            // +6: normal_return
            WriteMemory(codeAddr + 1, stackDemand);
            WriteMemory(codeAddr + 2, stackStart);
            WriteMemory(codeAddr + 3, maxStackSize);
            WriteMemory(codeAddr + 4, 0x0000);  // flag = 0 (use standard page table)

            regs.currentRegisters.B = originalB;
            regs.currentRegisters.L = (ushort)(codeAddr - 1);  // L+1 will be used as return address in LINK
            regs.currentRegisters.STS.PTM = false;  // Standard page table

            // Act
            FetchAndExecute(codeAddr);

            // Assert
            // B should be stack_start + 0x80
            ushort expectedB = (ushort)(stackStart + SF_B_OFFSET);
            Assert.That(regs.currentRegisters.B, Is.EqualTo(expectedB), "B should be stack_start + 0x80");

            // STP should be stack_start + demand + 6 (frame header size)
            ushort expectedSTP = (ushort)(stackStart + stackDemand + SF_FRAME_SIZE);
            ushort actualSTP = ReadFrameField(regs.currentRegisters.B, SF_STP);
            Assert.That(actualSTP, Is.EqualTo(expectedSTP), "STP should be stack_start + demand + 6");

            // SMAX should be stack_start + max_stack_size
            ushort expectedSMAX = (ushort)(stackStart + maxStackSize);
            ushort actualSMAX = ReadFrameField(regs.currentRegisters.B, SF_SMAX);
            Assert.That(actualSMAX, Is.EqualTo(expectedSMAX), "SMAX should be stack_start + max_stack_size");

            // LINK should be L+1
            ushort expectedLINK = (ushort)(regs.currentRegisters.L + 1);
            ushort actualLINK = ReadFrameField(regs.currentRegisters.B, SF_LINK);
            Assert.That(actualLINK, Is.EqualTo(codeAddr), "LINK should be L+1 (original value before INIT)");

            // PREVB should be the original B value
            ushort actualPREVB = ReadFrameField(regs.currentRegisters.B, SF_PREVB);
            Assert.That(actualPREVB, Is.EqualTo(originalB), "PREVB should contain original B value");

            // P should be at normal return (codeAddr + 1 + 6 = codeAddr + 7)
            Assert.That(regs.currentRegisters.P, Is.EqualTo(codeAddr + 7), "P should point to normal return address");
        }

        [Test]
        public void INIT_StackOverflow_ReturnsToErrorAddress()
        {
            // Arrange
            uint codeAddr = 0x1000;
            ushort stackStart = 0x2000;
            ushort stackDemand = 0x200;    // 512 words - more than max!
            ushort maxStackSize = 0x100;   // 256 words max

            ClearMemoryRange(codeAddr, 20);
            ClearMemoryRange(stackStart, 0x300);

            WriteOpcode(codeAddr, OP_INIT);
            WriteMemory(codeAddr + 1, stackDemand);
            WriteMemory(codeAddr + 2, stackStart);
            WriteMemory(codeAddr + 3, maxStackSize);
            WriteMemory(codeAddr + 4, 0x0000);  // flag = 0

            regs.currentRegisters.B = 0x0500;
            regs.currentRegisters.L = (ushort)(codeAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            // Act
            FetchAndExecute(codeAddr);

            // Assert
            // P should be at error return (codeAddr + 1 + 5 = codeAddr + 6)
            Assert.That(regs.currentRegisters.P, Is.EqualTo(codeAddr + 6), "P should point to error return on overflow");
        }

        #endregion

        #region ENTR Tests

        [Test]
        public void ENTR_CreatesNewFrameAtSTP()
        {
            // Arrange - First initialize a stack with INIT
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;
            ushort stackDemand = 0x10;
            ushort maxStackSize = 0x200;

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, maxStackSize);

            // Setup INIT
            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, stackDemand);
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, maxStackSize);
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            // Execute INIT
            FetchAndExecute(initAddr);

            // Save state after INIT
            ushort B_after_init = regs.currentRegisters.B;
            ushort STP_after_init = ReadFrameField(B_after_init, SF_STP);
            ushort SMAX_after_init = ReadFrameField(B_after_init, SF_SMAX);

            // Now setup ENTR at a new code location
            uint entrAddr = 0x1100;
            ushort entrDemand = 0x08;  // 8 words for new function

            ClearMemoryRange(entrAddr, 10);
            WriteOpcode(entrAddr, OP_ENTR);
            // ENTR parameters:
            // +0: stack_demand
            // +1: error_return
            // +2: normal_return
            WriteMemory(entrAddr + 1, entrDemand);

            regs.currentRegisters.L = (ushort)(entrAddr - 1);

            // Act
            FetchAndExecute(entrAddr);

            // Assert
            // New B = parent frame's STP + 200₈ — the new frame starts at the parent's STP
            // (nd100x C reference ndfunc_entr: gB = stp + 128)
            ushort expectedNewB = (ushort)(STP_after_init + SF_B_OFFSET);
            Assert.That(regs.currentRegisters.B, Is.EqualTo(expectedNewB), "New B should be parent STP + 200₈");

            // New STP should be old_STP + 6 + demand
            ushort expectedNewSTP = (ushort)(STP_after_init + SF_FRAME_SIZE + entrDemand);
            ushort actualNewSTP = ReadFrameField(regs.currentRegisters.B, SF_STP);
            Assert.That(actualNewSTP, Is.EqualTo(expectedNewSTP), "New STP should be old_STP + 6 + demand");

            // PREVB should point back to previous frame
            ushort actualPREVB = ReadFrameField(regs.currentRegisters.B, SF_PREVB);
            Assert.That(actualPREVB, Is.EqualTo(B_after_init), "PREVB should point to previous B");

            // SMAX should be copied from parent
            ushort actualSMAX = ReadFrameField(regs.currentRegisters.B, SF_SMAX);
            Assert.That(actualSMAX, Is.EqualTo(SMAX_after_init), "SMAX should be copied from parent");

            // P should be at normal return (entrAddr + 1 + 2 = entrAddr + 3)
            Assert.That(regs.currentRegisters.P, Is.EqualTo(entrAddr + 3), "P should point to normal return");
        }

        [Test]
        public void ENTR_NestedCalls_ThreeLevels()
        {
            // Arrange - Initialize stack
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;
            ushort stackDemand = 0x10;
            ushort maxStackSize = 0x400;  // Large enough for 3 frames

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, maxStackSize);

            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, stackDemand);
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, maxStackSize);
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            FetchAndExecute(initAddr);

            ushort B_level0 = regs.currentRegisters.B;
            ushort STP_level0 = ReadFrameField(B_level0, SF_STP);

            // First ENTR
            uint entr1Addr = 0x1100;
            ushort demand1 = 0x10;
            WriteOpcode(entr1Addr, OP_ENTR);
            WriteMemory(entr1Addr + 1, demand1);
            regs.currentRegisters.L = (ushort)(entr1Addr - 1);

            FetchAndExecute(entr1Addr);

            ushort B_level1 = regs.currentRegisters.B;
            ushort STP_level1 = ReadFrameField(B_level1, SF_STP);

            // Verify level 1: B_level1 = STP_level0 + 200₈ (new frame starts at parent's STP)
            Assert.That(B_level1, Is.EqualTo((ushort)(STP_level0 + SF_B_OFFSET)), "Level 1 B = STP0 + 200₈");
            Assert.That(ReadFrameField(B_level1, SF_PREVB), Is.EqualTo(B_level0), "Level 1 PREVB = B0");

            // Second ENTR
            uint entr2Addr = 0x1200;
            ushort demand2 = 0x08;
            WriteOpcode(entr2Addr, OP_ENTR);
            WriteMemory(entr2Addr + 1, demand2);
            regs.currentRegisters.L = (ushort)(entr2Addr - 1);

            FetchAndExecute(entr2Addr);

            ushort B_level2 = regs.currentRegisters.B;

            // Verify level 2: B_level2 = STP_level1 + 200₈ (new frame starts at parent's STP)
            Assert.That(B_level2, Is.EqualTo((ushort)(STP_level1 + SF_B_OFFSET)), "Level 2 B = STP1 + 200₈");
            Assert.That(ReadFrameField(B_level2, SF_PREVB), Is.EqualTo(B_level1), "Level 2 PREVB = B1");

            // Verify chain is intact
            ushort prevB = ReadFrameField(B_level2, SF_PREVB);
            Assert.That(prevB, Is.EqualTo(B_level1), "Chain: B2 -> B1");

            prevB = ReadFrameField(B_level1, SF_PREVB);
            Assert.That(prevB, Is.EqualTo(B_level0), "Chain: B1 -> B0");
        }

        [Test]
        public void ENTR_StackOverflow_ReturnsToErrorAddress()
        {
            // Arrange - Initialize with small stack
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;
            ushort stackDemand = 0x10;
            ushort maxStackSize = 0x90;  // Just enough for one frame + a bit

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, 0x100);

            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, stackDemand);
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, maxStackSize);
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            FetchAndExecute(initAddr);

            // Now try ENTR with demand that would overflow
            uint entrAddr = 0x1100;
            ushort entrDemand = 0x100;  // Way too much

            WriteOpcode(entrAddr, OP_ENTR);
            WriteMemory(entrAddr + 1, entrDemand);
            regs.currentRegisters.L = (ushort)(entrAddr - 1);

            // Act
            FetchAndExecute(entrAddr);

            // Assert - P should be at error return (entrAddr + 1 + 1 = entrAddr + 2)
            Assert.That(regs.currentRegisters.P, Is.EqualTo(entrAddr + 2), "P should point to error return on overflow");
        }

        #endregion

        #region LEAVE Tests

        [Test]
        public void LEAVE_ReturnsToCallerFrame()
        {
            // Arrange - Setup stack with INIT and ENTR
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, 0x200);

            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, 0x10);     // demand
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, 0x200);    // max
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            FetchAndExecute(initAddr);

            ushort B_caller = regs.currentRegisters.B;

            // Do ENTR
            uint entrAddr = 0x1100;
            WriteOpcode(entrAddr, OP_ENTR);
            WriteMemory(entrAddr + 1, 0x08);
            regs.currentRegisters.L = (ushort)(entrAddr - 1);

            FetchAndExecute(entrAddr);

            ushort B_callee = regs.currentRegisters.B;
            ushort expectedReturnAddr = ReadFrameField(B_callee, SF_LINK);

            // Now execute LEAVE
            uint leaveAddr = 0x1200;
            WriteOpcode(leaveAddr, OP_LEAVE);

            // Act
            FetchAndExecute(leaveAddr);

            // Assert
            Assert.That(regs.currentRegisters.B, Is.EqualTo(B_caller), "B should be restored to caller's B");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(expectedReturnAddr), "P should be set to LINK (return address)");
        }

        [Test]
        public void LEAVE_ChainedCalls_ReturnsCorrectly()
        {
            // Arrange - Setup 3 levels and return through them
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, 0x400);

            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, 0x10);
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, 0x400);
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            FetchAndExecute(initAddr);
            ushort B0 = regs.currentRegisters.B;

            // First ENTR
            uint entr1Addr = 0x1100;
            WriteOpcode(entr1Addr, OP_ENTR);
            WriteMemory(entr1Addr + 1, 0x10);
            regs.currentRegisters.L = (ushort)(entr1Addr - 1);
            FetchAndExecute(entr1Addr);
            ushort B1 = regs.currentRegisters.B;
            ushort link1 = ReadFrameField(B1, SF_LINK);

            // Second ENTR
            uint entr2Addr = 0x1200;
            WriteOpcode(entr2Addr, OP_ENTR);
            WriteMemory(entr2Addr + 1, 0x08);
            regs.currentRegisters.L = (ushort)(entr2Addr - 1);
            FetchAndExecute(entr2Addr);
            ushort B2 = regs.currentRegisters.B;
            ushort link2 = ReadFrameField(B2, SF_LINK);

            // First LEAVE (from level 2)
            uint leave1Addr = 0x1300;
            WriteOpcode(leave1Addr, OP_LEAVE);
            FetchAndExecute(leave1Addr);

            Assert.That(regs.currentRegisters.B, Is.EqualTo(B1), "After first LEAVE, B should be B1");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(link2), "After first LEAVE, P should be link2");

            // Second LEAVE (from level 1)
            uint leave2Addr = 0x1400;
            WriteOpcode(leave2Addr, OP_LEAVE);
            FetchAndExecute(leave2Addr);

            Assert.That(regs.currentRegisters.B, Is.EqualTo(B0), "After second LEAVE, B should be B0");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(link1), "After second LEAVE, P should be link1");
        }

        #endregion

        #region ELEAV Tests

        [Test]
        public void ELEAV_ReturnsToErrorAddressWithCode()
        {
            // Arrange - Setup stack with INIT and ENTR
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, 0x200);

            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, 0x10);
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, 0x200);
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            FetchAndExecute(initAddr);

            ushort B_caller = regs.currentRegisters.B;

            // Do ENTR
            uint entrAddr = 0x1100;
            WriteOpcode(entrAddr, OP_ENTR);
            WriteMemory(entrAddr + 1, 0x08);
            regs.currentRegisters.L = (ushort)(entrAddr - 1);

            FetchAndExecute(entrAddr);

            ushort B_callee = regs.currentRegisters.B;
            ushort originalLink = ReadFrameField(B_callee, SF_LINK);
            ushort expectedReturnAddr = (ushort)(originalLink - 1);  // ELEAV decrements LINK

            // Set error code in A register
            ushort errorCode = 0x1234;
            regs.currentRegisters.A = errorCode;

            // Execute ELEAV
            uint eleavAddr = 0x1200;
            WriteOpcode(eleavAddr, OP_ELEAV);

            // Act
            FetchAndExecute(eleavAddr);

            // Assert
            Assert.That(regs.currentRegisters.B, Is.EqualTo(B_caller), "B should be restored to caller's B");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(expectedReturnAddr), "P should be LINK-1 (error return)");

            // Error code must be saved in the LEAVING frame's ERRCODE field (B - 173₈ BEFORE
            // B is restored) — aligned with the nd100x C reference (ndfunc_eleav writes
            // A to gB-123 while gB is still the leaving frame's base).
            ushort savedErrorCode = ReadFrameField(B_callee, SF_ERRCODE);
            Assert.That(savedErrorCode, Is.EqualTo(errorCode), "Error code should be saved in the LEAVING frame's ERRCODE");

            // The caller's frame ERRCODE word must NOT be touched (the old behaviour
            // clobbered a live word in the caller's frame — see BUG_SINTRAN_M_ErrorText_Garbled.md)
            ushort callerErrWord = ReadFrameField(B_caller, SF_ERRCODE);
            Assert.That(callerErrWord, Is.EqualTo(0), "ELEAV must not write into the caller's frame");
        }

        [Test]
        public void ELEAV_WritesDecrementedLINK()
        {
            // Arrange - This test verifies the fix for the bug where ELEAV was writing to PREVB instead of LINK
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, 0x200);

            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, 0x10);
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, 0x200);
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            FetchAndExecute(initAddr);

            // Do ENTR
            uint entrAddr = 0x1100;
            WriteOpcode(entrAddr, OP_ENTR);
            WriteMemory(entrAddr + 1, 0x08);
            regs.currentRegisters.L = (ushort)(entrAddr - 1);

            FetchAndExecute(entrAddr);

            ushort B_callee = regs.currentRegisters.B;
            ushort originalLink = ReadFrameField(B_callee, SF_LINK);
            ushort originalPrevB = ReadFrameField(B_callee, SF_PREVB);

            // Execute ELEAV
            uint eleavAddr = 0x1200;
            WriteOpcode(eleavAddr, OP_ELEAV);
            regs.currentRegisters.A = 0x5678;

            FetchAndExecute(eleavAddr);

            // The LINK location should now contain the decremented value
            ushort linkAfterEleav = ReadFrameField(B_callee, SF_LINK);
            Assert.That(linkAfterEleav, Is.EqualTo((ushort)(originalLink - 1)), "LINK should be decremented");

            // The PREVB location should NOT have been modified (this was the bug)
            ushort prevBAfterEleav = ReadFrameField(B_callee, SF_PREVB);
            Assert.That(prevBAfterEleav, Is.EqualTo(originalPrevB), "PREVB should NOT be modified by ELEAV");
        }

        #endregion

        #region Integration Tests

        [Test]
        public void FullCallSequence_INIT_ENTR_LEAVE()
        {
            // Test a complete call sequence simulating a function call and return

            // Setup stack
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, 0x300);

            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, 0x20);      // demand for main
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, 0x300);     // max
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            // Execute INIT (enter main)
            FetchAndExecute(initAddr);

            ushort mainB = regs.currentRegisters.B;
            ushort expectedMainB = (ushort)(stackStart + SF_B_OFFSET);
            Assert.That(mainB, Is.EqualTo(expectedMainB), "Main frame B correct");

            // Call subroutine (ENTR)
            uint subAddr = 0x1100;
            WriteOpcode(subAddr, OP_ENTR);
            WriteMemory(subAddr + 1, 0x10);  // subroutine needs 16 words
            regs.currentRegisters.L = (ushort)(subAddr - 1);

            FetchAndExecute(subAddr);

            ushort subB = regs.currentRegisters.B;
            // Sub B = main frame's STP + 200₈ — the new frame starts at the parent's STP
            // (main STP = stackStart + 6 + 0x20 main-demand; nd100x: gB = stp + 128)
            ushort expectedSubB = (ushort)(ReadFrameField(mainB, SF_STP) + SF_B_OFFSET);
            Assert.That(subB, Is.EqualTo(expectedSubB), "Subroutine frame B correct");
            Assert.That(ReadFrameField(subB, SF_PREVB), Is.EqualTo(mainB), "Subroutine PREVB points to main");

            // Return from subroutine (LEAVE)
            uint retAddr = 0x1200;
            WriteOpcode(retAddr, OP_LEAVE);

            FetchAndExecute(retAddr);

            Assert.That(regs.currentRegisters.B, Is.EqualTo(mainB), "After LEAVE, B restored to main");
            // P should be the saved return address (subAddr)
            Assert.That(regs.currentRegisters.P, Is.EqualTo(subAddr), "After LEAVE, P is return address");
        }

        [Test]
        public void FullErrorSequence_INIT_ENTR_ELEAV()
        {
            // Test error return sequence

            // Setup stack
            uint initAddr = 0x1000;
            ushort stackStart = 0x2000;

            ClearMemoryRange(initAddr, 20);
            ClearMemoryRange(stackStart, 0x300);

            WriteOpcode(initAddr, OP_INIT);
            WriteMemory(initAddr + 1, 0x20);
            WriteMemory(initAddr + 2, stackStart);
            WriteMemory(initAddr + 3, 0x300);
            WriteMemory(initAddr + 4, 0x0000);

            regs.currentRegisters.B = 0;
            regs.currentRegisters.L = (ushort)(initAddr - 1);
            regs.currentRegisters.STS.PTM = false;

            FetchAndExecute(initAddr);
            ushort mainB = regs.currentRegisters.B;

            // Call subroutine
            uint subAddr = 0x1100;
            WriteOpcode(subAddr, OP_ENTR);
            WriteMemory(subAddr + 1, 0x10);
            regs.currentRegisters.L = (ushort)(subAddr - 1);

            FetchAndExecute(subAddr);
            ushort subB = regs.currentRegisters.B;

            // Error return with error code
            uint eleavAddr = 0x1200;
            WriteOpcode(eleavAddr, OP_ELEAV);
            ushort errorCode = 0xDEAD;
            regs.currentRegisters.A = errorCode;

            FetchAndExecute(eleavAddr);

            // Verify error return
            Assert.That(regs.currentRegisters.B, Is.EqualTo(mainB), "After ELEAV, B restored to main");
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(subAddr - 1)), "After ELEAV, P is error return (LINK-1)");

            // Verify error code was saved in the LEAVING frame (subB - 173₈), NOT the caller's —
            // aligned with the nd100x C reference (ndfunc_eleav writes A to gB-123 before B restore)
            ushort savedError = ReadFrameField(subB, SF_ERRCODE);
            Assert.That(savedError, Is.EqualTo(errorCode), "Error code saved in the LEAVING frame");

            // Caller's ERRCODE word must be untouched
            ushort callerErrWord = ReadFrameField(mainB, SF_ERRCODE);
            Assert.That(callerErrWord, Is.EqualTo(0), "ELEAV must not write into the caller's frame");
        }

        #endregion
    }
}
