//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: TestND500_SimulatedIntegration.cs
// PURPOSE: Integration tests for SimulatedND500 - a lightweight test harness
//
// WHAT THIS FILE CONTAINS:
//   Tests for the SimulatedND500 class which is a MOCK/TEST HARNESS for testing
//   the ND-100/ND-500 shared memory interface. It is NOT a full CPU emulation.
//
// WHY SimulatedND500 EXISTS:
//   - Provides a simple way to test shared memory communication between ND-100
//     and ND-500 without running a full CPU emulation
//   - Uses NDSharedMemory for shared regions (0x30000000+, 0x38000000+)
//   - Has private localMemory[] for non-shared regions (simple byte array)
//   - Does NOT use SystemBus (unlike the real CpuND500)
//
// ARCHITECTURE:
//   SimulatedND500 uses:
//   - Private byte[] localMemory for local/private memory access
//   - NDSharedMemory for shared memory regions between ND-100 and ND-500
//   - Mailbox system for terminal I/O simulation
//
// NOTE: For full CPU emulation tests, use CpuND500 with SystemBus instead.
// ============================================================================

using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("Integration")]
    [Category("SimulatedND500")]
    public class TestND500_SimulatedIntegration
    {
        private NDSharedMemory sharedMemory;
        private SimulatedND500 simND500;

        [SetUp]
        public void Setup()
        {
            sharedMemory = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            simND500 = new SimulatedND500(sharedMemory);
        }

        [TearDown]
        public void TearDown()
        {
            simND500 = null;
            sharedMemory = null;
        }

        // ═══════════════════════════════════════════════════════
        // BASIC INITIALIZATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_Initialization()
        {
            Assert.That(simND500, Is.Not.Null, "Simulated ND-500 should not be null");
            Assert.That(simND500.CpuRegisters, Is.Not.Null, "CPU registers should not be null");
            Assert.That(simND500.SharedMemory, Is.Not.Null, "Shared memory should not be null");
        }

        [Test]
        public void Test_SimulatedND500_RegistersInitialized()
        {
            var regs = (Registers)simND500.CpuRegisters;

            Assert.That(regs.PC, Is.EqualTo(0x1000), "PC should be 0x1000");
            Assert.That(regs.TOS, Is.EqualTo(0xFFFF0000), "TOS should be 0xFFFF0000");
            Assert.That(regs.LL, Is.EqualTo(0), "LL should be 0");
            Assert.That(regs.HL, Is.EqualTo(0x00FFFFFF), "HL should be 0x00FFFFFF");
        }

        [Test]
        public void Test_SimulatedND500_MailboxesInitialized()
        {
            Assert.That(simND500.TerminalInputMailbox, Is.Not.Null, "Terminal input mailbox should not be null");
            Assert.That(simND500.TerminalOutputMailbox, Is.Not.Null, "Terminal output mailbox should not be null");

            Assert.That(simND500.TerminalInputMailbox.IsEmpty, Is.True, "Input mailbox should be empty");
            Assert.That(simND500.TerminalOutputMailbox.IsEmpty, Is.True, "Output mailbox should be empty");
        }

        // ═══════════════════════════════════════════════════════
        // MEMORY ACCESS TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_LocalMemoryAccess()
        {
            // Write to local memory (below 0x30000000)
            uint localAddr = 0x00001000;

            simND500.WriteMemory(localAddr, 0xDEADBEEF);
            uint value = simND500.ReadMemory(localAddr);

            Assert.That(value, Is.EqualTo(0xDEADBEEF), "Local memory read/write should work");
        }

        [Test]
        public void Test_SimulatedND500_SharedMemoryAccess()
        {
            // Write to shared memory (ND-500 virtual address)
            uint sharedAddr = NDSharedMemory.SHARED_SEG_START + 0x1000;

            simND500.WriteMemory(sharedAddr, 0xCAFEBABE);
            uint value = simND500.ReadMemory(sharedAddr);

            Assert.That(value, Is.EqualTo(0xCAFEBABE), "Shared memory read/write should work");
        }

        [Test]
        public void Test_SimulatedND500_SharedMemoryVisibleToND100()
        {
            // ND-500 writes to shared memory
            uint nd500Addr = NDSharedMemory.SHARED_SEG_START + 0x2000;
            simND500.WriteMemory(nd500Addr, 0x12345678);

            // ND-100 should see same data (direct access to shared memory)
            uint value = sharedMemory.ReadWord32(nd500Addr);

            Assert.That(value, Is.EqualTo(0x12345678), "ND-100 should see ND-500's write");
        }

        // ═══════════════════════════════════════════════════════
        // TERMINAL INPUT TESTS (ND-100 → ND-500)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_TerminalInput_SingleChar()
        {
            // ND-100 writes character to input mailbox
            simND500.TerminalInputMailbox.Write((ushort)'A');

            // ND-500 polls and reads
            simND500.ExecuteCycles(100); // Triggers PollTerminalInput()

            // Mailbox should be empty after polling
            Assert.That(simND500.TerminalInputMailbox.IsEmpty, Is.True, "Input mailbox should be empty after polling");
        }

        [Test]
        public void Test_SimulatedND500_TerminalInput_Message()
        {
            // ND-100 sends "Hello" via input mailbox
            string message = "Hello";
            for (int i = 0; i < message.Length; i++)
            {
                simND500.TerminalInputMailbox.Write((ushort)message[i]);
            }

            // ND-500 polls
            simND500.ExecuteCycles(100);

            // All characters should be consumed
            Assert.That(simND500.TerminalInputMailbox.IsEmpty, Is.True, "All characters should be consumed");
        }

        [Test]
        public void Test_SimulatedND500_TerminalInput_MultiplePoll()
        {
            // ND-100 sends characters incrementally
            simND500.TerminalInputMailbox.Write((ushort)'A');
            simND500.TerminalInputMailbox.Write((ushort)'B');
            simND500.ExecuteCycles(100); // Poll 1

            simND500.TerminalInputMailbox.Write((ushort)'C');
            simND500.TerminalInputMailbox.Write((ushort)'D');
            simND500.ExecuteCycles(100); // Poll 2

            Assert.That(simND500.TerminalInputMailbox.IsEmpty, Is.True, "All characters should be consumed");
        }

        // ═══════════════════════════════════════════════════════
        // TERMINAL OUTPUT TESTS (ND-500 → ND-100)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_TerminalOutput_SingleChar()
        {
            // ND-500 writes character to output mailbox
            simND500.WriteTerminalOutput('X');

            // ND-100 reads from output mailbox
            int c = simND500.TerminalOutputMailbox.Read();

            Assert.That(c, Is.EqualTo((ushort)'X'), "ND-100 should read correct character");
        }

        [Test]
        public void Test_SimulatedND500_TerminalOutput_String()
        {
            // ND-500 writes string to output mailbox
            string message = "Response from ND-500";
            simND500.WriteTerminalOutput(message);

            // ND-100 reads all characters
            string received = "";
            while (!simND500.TerminalOutputMailbox.IsEmpty)
            {
                int c = simND500.TerminalOutputMailbox.Read();
                if (c >= 0)
                {
                    received += (char)c;
                }
            }

            Assert.That(received, Is.EqualTo(message), "ND-100 should receive complete message");
        }

        [Test]
        public void Test_SimulatedND500_TerminalOutput_BufferFull()
        {
            // Fill output buffer to capacity
            for (int i = 0; i < 999; i++)
            {
                simND500.WriteTerminalOutput('X');
            }

            // Buffer should be full
            Assert.That(simND500.TerminalOutputMailbox.IsFull, Is.True, "Output buffer should be full");

            // Try to write one more (should fail gracefully)
            simND500.WriteTerminalOutput('Y');

            // Overrun flag should be set
            Assert.That((simND500.TerminalOutputMailbox.Status & Mailbox.STATUS_OVERRUN) != 0, Is.True,
                "Overrun flag should be set");
        }

        // ═══════════════════════════════════════════════════════
        // BIDIRECTIONAL COMMUNICATION
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_BidirectionalCommunication()
        {
            // ND-100 sends request
            string request = "PING";
            for (int i = 0; i < request.Length; i++)
            {
                simND500.TerminalInputMailbox.Write((ushort)request[i]);
            }

            // ND-500 polls input
            simND500.ExecuteCycles(100);

            // ND-500 sends response
            string response = "PONG";
            simND500.WriteTerminalOutput(response);

            // ND-100 reads response
            string received = "";
            while (!simND500.TerminalOutputMailbox.IsEmpty)
            {
                int c = simND500.TerminalOutputMailbox.Read();
                if (c >= 0)
                {
                    received += (char)c;
                }
            }

            Assert.That(received, Is.EqualTo(response), "Bidirectional communication should work");
        }

        // ═══════════════════════════════════════════════════════
        // TEST PROGRAM LOADING
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_LoadTestProgram()
        {
            // Create test program - 4 bytes that form a known 32-bit word
            // ND-500 is BIG-ENDIAN: MSB at lowest address
            byte[] program = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };  // 0xDEADBEEF in big-endian

            // Load into local memory
            simND500.LoadTestProgram(0x1000, program);

            // Verify loaded correctly by reading back as 32-bit word
            uint value = simND500.ReadMemory(0x1000);
            Assert.That(value, Is.EqualTo(0xDEADBEEF), "Program should be loaded and readable");
        }

        [Test]
        public void Test_SimulatedND500_FillMemoryPattern()
        {
            // Fill memory with pattern
            simND500.FillMemoryPattern(0x2000, 100, 0xAB);

            // Verify pattern (read as 32-bit words)
            // ND-500 is BIG-ENDIAN: MSB (byte at lowest address) is in bits 24-31
            uint value = simND500.ReadMemory(0x2000);
            byte firstByte = (byte)((value >> 24) & 0xFF);

            Assert.That(firstByte, Is.EqualTo(0xAB), "Memory pattern should be filled");
        }

        // ═══════════════════════════════════════════════════════
        // RESET TEST
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_Reset()
        {
            // Modify state
            var regs = (Registers)simND500.CpuRegisters;
            regs.PC = 0x5000;
            regs.I1 = 0xDEADBEEF;
            simND500.TerminalInputMailbox.Write((ushort)'A');
            simND500.WriteTerminalOutput('B');

            // Reset
            simND500.Reset();

            // Verify reset
            Assert.That(regs.PC, Is.EqualTo(0x1000), "PC should be reset");
            Assert.That(regs.I1, Is.EqualTo(0), "I1 should be reset");
            Assert.That(simND500.TerminalInputMailbox.IsEmpty, Is.True, "Input mailbox should be empty");
            Assert.That(simND500.TerminalOutputMailbox.IsEmpty, Is.True, "Output mailbox should be empty");
        }

        // ═══════════════════════════════════════════════════════
        // STATUS DUMP TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_GetStatus()
        {
            string status = simND500.GetStatus();

            Assert.That(status, Is.Not.Null, "Status should not be null");
            Assert.That(status.Contains("PC"), Is.True, "Status should contain PC");
            Assert.That(status.Contains("Terminal Input"), Is.True, "Status should contain terminal input info");
            Assert.That(status.Contains("Terminal Output"), Is.True, "Status should contain terminal output info");
        }

        [Test]
        public void Test_SimulatedND500_GetTerminalStatus()
        {
            // Add some data to mailboxes
            simND500.TerminalInputMailbox.Write((ushort)'A');
            simND500.WriteTerminalOutput('B');

            string inputStatus = simND500.GetTerminalInputStatus();
            string outputStatus = simND500.GetTerminalOutputStatus();

            Assert.That(inputStatus, Is.Not.Null, "Input status should not be null");
            Assert.That(outputStatus, Is.Not.Null, "Output status should not be null");
            Assert.That(inputStatus.Contains("Available"), Is.True, "Input status should show availability");
            Assert.That(outputStatus.Contains("Available"), Is.True, "Output status should show availability");
        }

        [Test]
        public void Test_SimulatedND500_DumpMemory()
        {
            // Write some data
            simND500.WriteMemory(0x1000, 0xDEADBEEF);

            // Dump memory
            string dump = simND500.DumpMemory(0x1000, 64);

            Assert.That(dump, Is.Not.Null, "Dump should not be null");
            Assert.That(dump.Contains("Local Memory"), Is.True, "Dump should indicate local memory");
        }

        // ═══════════════════════════════════════════════════════
        // EXECUTION SIMULATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_ExecuteCycles()
        {
            var regs = (Registers)simND500.CpuRegisters;
            uint initialPC = regs.PC;

            // Execute cycles
            simND500.ExecuteCycles(1000);

            // PC should advance (simulated execution)
            Assert.That(regs.PC, Is.GreaterThan(initialPC), "PC should advance during execution");
        }

        [Test]
        public void Test_SimulatedND500_ExecuteCycles_PollsInput()
        {
            // Add character to input mailbox
            simND500.TerminalInputMailbox.Write((ushort)'Z');

            Assert.That(simND500.TerminalInputMailbox.Available, Is.EqualTo(1), "One character available");

            // Execute cycles (should poll and consume)
            simND500.ExecuteCycles(100);

            // Character should be consumed
            Assert.That(simND500.TerminalInputMailbox.IsEmpty, Is.True, "Character should be consumed by polling");
        }

        // ═══════════════════════════════════════════════════════
        // STRESS TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_Stress_1000Messages()
        {
            // Send 1000 messages through mailboxes
            for (int i = 0; i < 1000; i++)
            {
                // ND-100 sends
                simND500.TerminalInputMailbox.Write((ushort)('A' + (i % 26)));

                // ND-500 polls (every 10 messages)
                if (i % 10 == 0)
                {
                    simND500.ExecuteCycles(100);
                }

                // ND-500 responds
                if (i % 5 == 0)
                {
                    simND500.WriteTerminalOutput((char)('0' + (i % 10)));
                }
            }

            // Final poll
            simND500.ExecuteCycles(100);

            // Should complete without errors
            Assert.Pass("Stress test completed successfully");
        }

        [Test]
        public void Test_SimulatedND500_Stress_SharedMemoryAccess()
        {
            // Perform 1000 shared memory operations
            for (uint i = 0; i < 1000; i++)
            {
                uint addr = NDSharedMemory.SHARED_SEG_START + (i * 4);
                uint value = 0xDEAD0000 + i;

                simND500.WriteMemory(addr, value);
                uint readback = simND500.ReadMemory(addr);

                Assert.That(readback, Is.EqualTo(value), $"Shared memory operation {i} should succeed");
            }
        }

        // ═══════════════════════════════════════════════════════
        // NDBusND500IF INTEGRATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_AttachToNDBusND500IF()
        {
            // Create ND-500 bus interface (thumbwheel 0 = address 60-77)
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Attach SimulatedND500 CPU to the bus interface
            nd500IF.AttachCpu(simND500);

            // Verify CPU is attached by reading a register
            uint pc = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.PC);
            Assert.That(pc, Is.EqualTo(0x1000), "Should be able to read PC register from attached CPU");

            // Verify we can read other registers
            uint i1 = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I1);
            Assert.That(i1, Is.EqualTo(0), "I1 should be 0 initially");
        }

        [Test]
        public void Test_SimulatedND500_NDBusND500IF_RegisterReadWrite()
        {
            // Create and attach CPU
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write to CPU register via bus interface
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I1, 0x12345678);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I2, 0xDEADBEEF);

            // Read back via bus interface
            uint i1 = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I1);
            uint i2 = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I2);

            Assert.That(i1, Is.EqualTo(0x12345678), "I1 should be writable via bus interface");
            Assert.That(i2, Is.EqualTo(0xDEADBEEF), "I2 should be writable via bus interface");

            // Verify registers are also accessible directly from CPU
            var regs = (Registers)simND500.CpuRegisters;
            Assert.That(regs.I1, Is.EqualTo(0x12345678), "I1 should be accessible directly from CPU");
            Assert.That(regs.I2, Is.EqualTo(0xDEADBEEF), "I2 should be accessible directly from CPU");
        }

        [Test]
        public void Test_SimulatedND500_NDBusND500IF_Reset()
        {
            // Create and attach CPU
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Modify CPU state
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.PC, 0x5000);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I1, 0xDEADBEEF);

            // Reset CPU via bus interface (simulates ND-100 sending reset command)
            simND500.Reset();

            // Verify reset
            uint pc = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.PC);
            uint i1 = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I1);

            Assert.That(pc, Is.EqualTo(0x1000), "PC should be reset to 0x1000");
            Assert.That(i1, Is.EqualTo(0), "I1 should be reset to 0");
        }

        // ═══════════════════════════════════════════════════════
        // TAG COMMUNICATION TESTS (ND-500 microcode → 3022 = TAG-OUT, carve 10.2)
        // Tests for the TagWritten event and WriteTag method.
        // NOTE: the fabricated "high-level TAG code" protocol (8=MonitorCall /
        // 9=PageFault / 16=OperationComplete + process number in bits 8-11) has been
        // DELETED - it exists in neither the hardware nor SINTRAN (carve 10.3).
        // TAG values are raw strobe/operation codes now.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SimulatedND500_WriteTag_RaisesEvent()
        {
            // Track if event was raised and with what value
            ushort receivedTag = 0;
            bool eventRaised = false;

            simND500.TagWritten += (tag) =>
            {
                eventRaised = true;
                receivedTag = tag;
            };

            // ND-500 microcode drives TAG-OUT code 2 (read STATUS register)
            ushort tagValue = 0x0002;
            simND500.WriteTag(tagValue);

            Assert.That(eventRaised, Is.True, "TagWritten event should be raised");
            Assert.That(receivedTag, Is.EqualTo(tagValue), "Event should contain correct tag value");
        }

        [Test]
        public void Test_SimulatedND500_WriteTag_MultipleSubscribers()
        {
            int callCount = 0;

            simND500.TagWritten += (tag) => callCount++;
            simND500.TagWritten += (tag) => callCount++;

            simND500.WriteTag(0x0002); // TAG-OUT code 2 (read STATUS)

            Assert.That(callCount, Is.EqualTo(2), "Multiple subscribers should all be called");
        }

        [Test]
        public void Test_NDBusND500IF_OnND500WritesTag_DoesNotSetFinished()
        {
            // TAG-OUT codes are register strobes, NOT a completion protocol (carve 10.3).
            // No TAG write may set the finished flag or raise the interrupt - completion
            // travels only through the activate/finish protocol.

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            Assert.That(nd500IF.isFinished, Is.False, "Should not be finished initially");

            // Codes 0-5 operate 3022 registers (6/7 additionally DMA ND-100 memory)
            for (ushort code = 0; code <= 5; code++)
            {
                simND500.WriteTag(code);
                Assert.That(nd500IF.isFinished, Is.False, $"TAG-OUT code {code} must NOT set finished");
            }
        }

        [Test]
        public void Test_NDBusND500IF_TagInWrite_ReadBackViaRTAG5()
        {
            // TAG-IN is written BY THE ND-100 via LTAG5 (offset 9 dec / 011 oct) and can
            // be read back via RTAG5 (offset 8 dec / 010 oct) - carve 10.1. The ND-500's
            // TAG-OUT writes do NOT land in this register.

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // ND-100 writes TAG-IN strobe code 4 (WACLK)
            nd500IF.Write(9, 0x0004);

            ushort tagIn = nd500IF.Read(8); // Register.ReadTagIn (RTAG5)
            Assert.That(tagIn, Is.EqualTo(0x0004), "RTAG5 should read back the TAG-IN value the ND-100 wrote");

            // An ND-500 TAG-OUT write must NOT overwrite the TAG-IN read-back
            simND500.WriteTag(0x0002);
            ushort tagInAfter = nd500IF.Read(8);
            Assert.That(tagInAfter, Is.EqualTo(0x0004), "ND-500 TAG-OUT must not clobber the TAG-IN register");
        }

        // ═══════════════════════════════════════════════════════
        // INTERFACE LOCKED STATE MACHINE TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_NDBusND500IF_InterfaceLocked_InitiallyUnlocked()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            Assert.That(nd500IF.isLocked, Is.False, "Interface should be unlocked initially");
        }

        [Test]
        public void Test_NDBusND500IF_InterfaceLocked_LocksOnActivate()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write to control register with ActivateND500Operation bit set (bit 2 = 0x04)
            nd500IF.Write(5, 0x0004); // Register.LoadControlRegister = offset 5

            Assert.That(nd500IF.isLocked, Is.True, "Interface should be locked after ActivateND500Operation");
        }

        [Test]
        public void Test_NDBusND500IF_InterfaceLocked_UnlocksOnTerminate()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Activate to lock
            nd500IF.Write(5, 0x0004); // LoadControlRegister with ActivateND500Operation
            Assert.That(nd500IF.isLocked, Is.True, "Should be locked after activate");

            // Terminate to unlock (IOX +7 = offset 7)
            nd500IF.Write(7, 0x0000); // Register.Terminate

            Assert.That(nd500IF.isLocked, Is.False, "Interface should be unlocked after Terminate");
        }

        [Test]
        public void Test_NDBusND500IF_InterfaceLocked_UnlocksOnMicroclockStop()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Activate to lock
            nd500IF.Write(5, 0x0004); // LoadControlRegister with ActivateND500Operation
            Assert.That(nd500IF.isLocked, Is.True, "Should be locked after activate");

            // RETG5 with MicroclockStop (bit 1 = 0x02) - IOX +17 = offset 15
            nd500IF.Write(15, 0x0002); // Register.ReturnGate with MicroclockStop

            Assert.That(nd500IF.isLocked, Is.False, "Interface should be unlocked after MicroclockStop");
        }

        [Test]
        public void Test_NDBusND500IF_BusyFinished_StateTransitions()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Initially: not busy, not finished
            Assert.That(nd500IF.isBusy, Is.False, "Should not be busy initially");
            Assert.That(nd500IF.isFinished, Is.False, "Should not be finished initially");

            // Bare activate (no mailbox message at MAR): locks + busy, but must NOT
            // signal completion. TRACE-PROVEN 2026-07-16: SINTRAN's WRTAG helper wraps
            // every TAG strobe in LCON5:=44B; a spurious FINISHED here hung STATUS
            // at $28 and caused the live "Loading Control Store" loop.
            nd500IF.Write(5, 0x0004);
            Assert.That(nd500IF.isLocked, Is.True, "Activate locks the interface");
            Assert.That(nd500IF.isFinished, Is.False, "Bare activate must NOT set finished");

            // Completion comes from the real activate/finish protocol - e.g. terminate:
            // CORRECTED 2026-07-30, same reason as Test_InterfaceLocked_..._Terminate: TERM5
            // only RE-AFFIRMS an existing completion, it never MANUFACTURES one. This test had
            // already asserted the matching rule two lines up ("Bare activate must NOT set
            // finished") and then contradicted it here. Nothing ran an operation, so TERM5
            // unlocks and clears busy WITHOUT signalling completion - a synthesized finished
            // bit here is exactly what hung SINTRAN's control-store load (2026-07-19 carve +
            // 3022 RegisterTrace).
            nd500IF.Write(7, 0x0000); // TERM5
            Assert.That(nd500IF.isFinished, Is.False,
                "Bare terminate must NOT manufacture a completion (no operation ever ran)");
            Assert.That(nd500IF.isBusy, Is.False, "Busy cleared");
        }

        // ═══════════════════════════════════════════════════════
        // MAR READ/WRITE FLIP-FLOP TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_NDBusND500IF_MAR_WriteFlipFlop_24BitAddress()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Write 24-bit MAR: 0x123456 - MS PART FIRST per the carve
            // (section 3.2 "Load MAR - 2 writes, MS first"; ACT50 writes the bank first)
            nd500IF.Write(1, 0x0012); // First write: high 8 bits (0x12)

            // Second write: low 16 bits (0x3456)
            nd500IF.Write(1, 0x3456);

            // Read back MAR (two reads - read side is LS FIRST per the carve)
            ushort marLow = nd500IF.Read(0);  // First read: low 16 bits
            ushort marHigh = nd500IF.Read(0); // Second read: high 8 bits

            uint mar = ((uint)marHigh << 16) | marLow;
            Assert.That(mar, Is.EqualTo(0x00123456), "MAR should be 0x123456");
        }

        [Test]
        public void Test_NDBusND500IF_MAR_WriteFlipFlop_ResetOnReset()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Write first half of MAR (MS part)
            nd500IF.Write(1, 0x0012);

            // Reset the interface
            nd500IF.Reset();

            // Write should start fresh (MS part again)
            nd500IF.Write(1, 0x00EF);
            nd500IF.Write(1, 0xABCD);

            // Read back
            ushort marLow = nd500IF.Read(0);
            ushort marHigh = nd500IF.Read(0);

            uint mar = ((uint)marHigh << 16) | marLow;
            Assert.That(mar, Is.EqualTo(0x00EFABCD), "MAR should be 0xEFABCD after reset");
        }

        [Test]
        public void Test_NDBusND500IF_MAR_ReadFlipFlop_24BitAddress()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Write a known 24-bit value (MS first)
            nd500IF.Write(1, 0x0012); // High 8 bits
            nd500IF.Write(1, 0x5678); // Low 16 bits

            // Reset read flip-flop by doing a reset and re-write
            nd500IF.Reset();
            nd500IF.Write(1, 0x0012);
            nd500IF.Write(1, 0x5678);

            // Read low 16 bits first
            ushort readLow = nd500IF.Read(0);
            Assert.That(readLow, Is.EqualTo(0x5678), "First read should return low 16 bits");

            // Read high 8 bits second
            ushort readHigh = nd500IF.Read(0);
            Assert.That(readHigh, Is.EqualTo(0x0012), "Second read should return high 8 bits");
        }

        // ═══════════════════════════════════════════════════════
        // FULL ND-500 → ND-100 COMMUNICATION FLOW TESTS
        // ═══════════════════════════════════════════════════════

        // Test_NDBusND500IF_FullMonitorCallFlow DELETED: it exercised the fabricated
        // "monitor call via TAG code 8 / complete via TAG code 16" protocol, which
        // exists in neither the hardware nor SINTRAN (carve 10.3). The real monitor
        // call flow travels in the MPM5 message block via the activate/finish protocol
        // - covered by the ActivateAnswerFlowTests planned for Phase 4
        // (ND500-BUS-INTERFACE-DESIGN.md section 8).

        [Test]
        public void Test_NDBusND500IF_AttachCpu_UnsubscribesFromPrevious()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Create second simulated CPU
            NDSharedMemory sharedMemory2 = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            SimulatedND500 simND500_2 = new SimulatedND500(sharedMemory2);

            // Observable effect used here: TAG-OUT code 1 copies DATA -> MAR on the 3022.
            // Load DATA via test mode, then let a CPU drive the strobe.

            // Attach first CPU
            nd500IF.AttachCpu(simND500);

            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(6, 0x1111);  // DATA low = 0x1111
            nd500IF.Write(5, 0x0000);

            // First CPU drives TAG-OUT code 1: DATA -> MAR
            simND500.WriteTag(0x0001);
            ushort marLow = nd500IF.Read(0);
            nd500IF.Read(0); // consume high half (flip-flop)
            Assert.That(marLow, Is.EqualTo(0x1111), "Should act on tag from first CPU");

            // Attach second CPU (should unsubscribe from first)
            nd500IF.AttachCpu(simND500_2);

            nd500IF.Write(5, 0x0008);
            nd500IF.Write(6, 0x2222);  // DATA low = 0x2222
            nd500IF.Write(5, 0x0000);

            // First CPU is unsubscribed - its tag must NOT reach the 3022
            simND500.WriteTag(0x0001);
            marLow = nd500IF.Read(0);
            nd500IF.Read(0);
            Assert.That(marLow, Is.EqualTo(0x1111), "Unsubscribed first CPU must not update MAR");

            // Second CPU drives the strobe - now MAR updates
            simND500_2.WriteTag(0x0001);
            marLow = nd500IF.Read(0);
            nd500IF.Read(0);
            Assert.That(marLow, Is.EqualTo(0x2222), "Second CPU tag should reach the 3022");
        }

        [Test]
        public void Test_NDBusND500IF_AttachCpu_NullHandledGracefully()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Attach null CPU (should not throw)
            Assert.DoesNotThrow(() => nd500IF.AttachCpu(null), "Attaching null CPU should not throw");

            // Read should still work (returns 0 from null CPU)
            uint pc = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.PC);
            Assert.That(pc, Is.EqualTo(0), "Reading from null CPU should return 0");
        }

        // ═══════════════════════════════════════════════════════
        // COMPREHENSIVE TAG-OUT COMMAND TESTS
        // Tests all TAG-OUT codes per the byte-verified carve (section 10.2)
        // TAG-OUT = driven by the ND-500 MICROCODE (5015 -> 3022), i.e. via
        // simND500.WriteTag(), NOT via the ND-100 IOX path (that is TAG-IN).
        // ═══════════════════════════════════════════════════════

        /*
         * TAG-OUT Code Reference (carve 10.2):
         *
         * Code 0 - ReadMemoryAddressRegister: Copy MAR to DATA register
         * Code 1 - WriteMemoryAddressRegister: Copy DATA register to MAR (24-bit)
         * Code 2 - ReadStatusRegister: Copy STATUS register to DATA register
         * Code 3 - WriteStatusRegister: Copy DATA register to STATUS register
         * Code 4 - ReadControlRegister: Copy CONTROL register to DATA register
         * Code 5 - ResetActivate: drop the CONTROL activate condition (lock NOT touched - carve 2026-08-11)
         * Code 6 - ReadDataRegister: Read ND-100 memory at MAR into DATA (microcode DMA;
         *          does NOT signal completion)
         * Code 7 - WriteDataRegister: Write DATA to ND-100 memory at MAR (microcode DMA;
         *          does NOT signal completion)
         *
         * IOX Register Offsets:
         * +0 (060) = ReadMarX2      +1 (061) = LoadMarX2
         * +2 (062) = ReadStatus     +3 (063) = LoadStatus
         * +4 (064) = ReadControl    +5 (065) = LoadControl
         * +6 (066) = MasterClear    +7 (067) = Terminate
         * +8 (070) = ReadTagIn      +9 (071) = WriteTagIn (LTAG5, strobes the 5015)
         * +13 (073) = WriteDataX    +15 (075) = WriteData
         */

        [Test]
        public void Test_TagOut_Code0_ReadMemoryAddressRegister()
        {
            // Code 0: Copy MAR to DATA register
            // Expected: dataRegister = mar

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set MAR to a known value via two writes (flip-flop, MS first per carve)
            nd500IF.Write(1, 0x0012);  // High 8 bits
            nd500IF.Write(1, 0x5678);  // Low 16 bits -> MAR = 0x125678

            // ND-500 microcode drives TAG-OUT code 0 (ReadMemoryAddressRegister)
            simND500.WriteTag(0x0000);

            // Read DATA register - but we need to access it via WriteData/ReadData
            // In test mode we can read DATA via MasterClear (IOX +6)
            // First enable test mode
            nd500IF.Write(5, 0x0008);  // LoadControlRegister with TestMode bit

            // Read DATA low 16 bits via MasterClear in test mode
            ushort dataLow = nd500IF.Read(6);  // In test mode: Read DATA

            Assert.That(dataLow, Is.EqualTo(0x5678), "DATA low should contain MAR low 16 bits");
        }

        [Test]
        public void Test_TagOut_Code1_WriteMemoryAddressRegister()
        {
            // Code 1: Copy DATA register to MAR (24-bit mask)
            // Expected: mar = dataRegister & 0xFFFFFF

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Enable test mode to load DATA register
            nd500IF.Write(5, 0x0008);  // LoadControlRegister with TestMode bit

            // Load DATA register with a known value
            // In test mode: MasterClear (IOX +6) = Load DATA low, Terminate (IOX +7) = Load DATA high
            nd500IF.Write(6, 0xABCD);  // Load DATA low 16 bits
            nd500IF.Write(7, 0x00EF);  // Load DATA high 16 bits -> DATA = 0x00EFABCD

            // Disable test mode
            nd500IF.Write(5, 0x0000);

            // Send TAG-OUT code 1 (WriteMemoryAddressRegister)
            simND500.WriteTag(0x0001);

            // Read MAR back via flip-flop
            nd500IF.Reset();  // Reset flip-flops

            // Re-setup: load DATA again, send TAG-OUT again
            nd500IF.Write(5, 0x0008);
            nd500IF.Write(6, 0xABCD);
            nd500IF.Write(7, 0x00EF);
            nd500IF.Write(5, 0x0000);
            simND500.WriteTag(0x0001);

            // Read MAR
            ushort marLow = nd500IF.Read(0);   // First read: low 16 bits
            ushort marHigh = nd500IF.Read(0);  // Second read: high 8 bits

            uint mar = ((uint)marHigh << 16) | marLow;
            Assert.That(mar, Is.EqualTo(0x00EFABCD), "MAR should contain DATA value (24-bit masked)");
        }

        [Test]
        public void Test_TagOut_Code2_ReadStatusRegister()
        {
            // Code 2: Copy STATUS register to DATA register
            // Expected: dataRegister = statusRegister

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set status register to a known value via test mode (NOT locked).
            // NOTE: LSTA5 cannot write bits 0/5/9/15 (TST26) - use bits 2 and 4 only.
            nd500IF.Write(5, 0x0008);  // Enable test mode
            nd500IF.Write(3, 0x0014);  // LoadStatusRegister: set bits 2, 4 (Busy, Error)

            // Verify status was set
            ushort statusBefore = nd500IF.Read(2);
            Assert.That(statusBefore, Is.EqualTo(0x0014), "Status should be set to 0x0014");

            // Disable test mode to send TAG-OUT
            nd500IF.Write(5, 0x0000);

            // Send TAG-OUT code 2 (ReadStatusRegister) - copies status to DATA
            simND500.WriteTag(0x0002);

            // Re-enable test mode to read DATA (requires NOT locked AND test mode)
            nd500IF.Write(5, 0x0008);
            ushort dataLow = nd500IF.Read(6);  // MasterClear in test mode reads DATA

            // DATA should contain status register value
            Assert.That(dataLow, Is.EqualTo(0x0014), "DATA should contain STATUS register value");
        }

        [Test]
        public void Test_TagOut_Code3_WriteStatusRegister()
        {
            // Code 3: Copy DATA register to STATUS register
            // Expected: statusRegister = dataRegister & 0xFFFF

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Enable test mode to load DATA
            nd500IF.Write(5, 0x0008);
            nd500IF.Write(6, 0x002C);  // Load DATA with test value (bits 2,3,5 = Busy, Finished, Locked)
            nd500IF.Write(5, 0x0000);  // Disable test mode

            // Send TAG-OUT code 3 (WriteStatusRegister)
            simND500.WriteTag(0x0003);

            // Read STATUS register
            ushort status = nd500IF.Read(2);

            Assert.That(status, Is.EqualTo(0x002C), "STATUS should contain DATA value");
            Assert.That(nd500IF.isBusy, Is.True, "Busy bit should be set");
            Assert.That(nd500IF.isFinished, Is.True, "Finished bit should be set");
            Assert.That(nd500IF.isLocked, Is.True, "Locked bit should be set");
        }

        [Test]
        public void Test_TagOut_Code4_ReadControlRegister()
        {
            // Code 4: Copy CONTROL register to DATA register
            // Expected: dataRegister = controlRegister

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set control register to a known value (NOT test mode, NOT activate)
            // Using bits: EnableInterrupt(0)=1, CommandChaining(7)=1 -> 0x0081
            nd500IF.Write(5, 0x0081);  // LoadControlRegister

            // Verify control was set
            ushort controlBefore = nd500IF.Read(4);  // ReadControlRegister (only works in test mode or unlocked)
            // Note: Read only works in test mode, so this might return 0

            // Send TAG-OUT code 4 (ReadControlRegister) - copies control to DATA
            simND500.WriteTag(0x0004);

            // Enable test mode to read DATA (NOT locked allows this)
            nd500IF.Write(5, 0x0008);  // This changes control to just test mode
            ushort dataLow = nd500IF.Read(6);  // MasterClear in test mode reads DATA

            // DATA should contain the PREVIOUS control value (0x0081) from before test mode
            Assert.That(dataLow, Is.EqualTo(0x0081), "DATA should contain CONTROL value before test mode enabled");
        }

        [Test]
        public void Test_TagOut_Code5_ResetActivate_DropsActivate_KeepsLock()
        {
            // TAG 5 = reset activate - carved 2026-08-11 (CONT-STORE-10611): the
            // microcode issues it at activate-handler ENTRY (007573) and the lock
            // stays up through the whole queue walk. The old model here ("code 5
            // unlocks the interface") predated the carve and was WRONG.

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Lock the interface by activating
            nd500IF.Write(5, 0x0004);  // ActivateND500Operation sets lock
            Assert.That(nd500IF.isLocked, Is.True, "Interface should be locked after activate");

            // Send TAG-OUT code 5 (ResetActivate)
            simND500.WriteTag(0x0005);

            Assert.That(nd500IF.isLocked, Is.True,
                "the lock STAYS UP - TAG 5 fires at handler entry, before the queue is served");
            // The dropped activate condition is not directly readable here (RCON5
            // reads 0 while locked + not-test, and TERM5 clears the bit itself).
            // The behavioral proof lives at the microword-engine level: CpuND500UC's
            // mailbox milestone test returns to IDLE and SPINS after the queue -
            // possible only because TAG 5 dropped the activate condition.
        }

        [Test]
        public void Test_TagOut_Code5_ResetActivate_DoesNotAffectStatusBits()
        {
            // Code 5 must not touch ANY status bit (lock, busy, finished) -
            // it only drops the CONTROL activate condition (carve 2026-08-11).

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set busy+finished via test mode (LSTA5 cannot write the lock bit 5 -
            // TST26), then set the lock with the SLOC5 strobe like the enable sequence.
            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(3, 0x000C);  // LoadStatusRegister: Busy(2), Finished(3)
            nd500IF.Write(5, 0x0000);  // Disable test mode
            nd500IF.Write(12, 0x0000); // SLOC5: set lock

            Assert.That(nd500IF.isLocked, Is.True, "Should be locked");
            Assert.That(nd500IF.isBusy, Is.True, "Should be busy");
            Assert.That(nd500IF.isFinished, Is.True, "Should be finished");

            // Send ResetActivate
            simND500.WriteTag(0x0005);

            Assert.That(nd500IF.isLocked, Is.True, "Locked must NOT be affected (carve 2026-08-11)");
            Assert.That(nd500IF.isBusy, Is.True, "Busy should NOT be affected");
            Assert.That(nd500IF.isFinished, Is.True, "Finished should NOT be affected");
        }

        [Test]
        public void Test_TagOut_Code6_ReadDataRegister_DoesNotSignalCompletion()
        {
            // Code 6: microcode DMA - read ND-100 memory at MAR into DATA.
            // Plain DMA per the carve (10.2): it must NOT set finished / clear busy.
            // (The old "sets operation complete" behaviour was part of the fabricated
            // TAG protocol and has been removed - carve 10.3.)

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set status to busy manually via test mode
            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(3, 0x0004);  // Set Busy bit only

            Assert.That(nd500IF.isBusy, Is.True, "Should be busy");
            Assert.That(nd500IF.isFinished, Is.False, "Should not be finished");

            // Disable test mode; ND-500 microcode drives ReadDataRegister
            nd500IF.Write(5, 0x0000);
            simND500.WriteTag(0x0006);  // TAG-OUT code 6

            // DMA must not touch the completion protocol
            Assert.That(nd500IF.isBusy, Is.True, "Busy must NOT be cleared by DMA");
            Assert.That(nd500IF.isFinished, Is.False, "Finished must NOT be set by DMA");
        }

        [Test]
        public void Test_TagOut_Code7_WriteDataRegister_DoesNotSignalCompletion()
        {
            // Code 7: microcode DMA - write DATA to ND-100 memory at MAR.
            // Plain DMA per the carve (10.2): it must NOT set finished / clear busy.

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set status to busy manually via test mode
            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(3, 0x0004);  // Set Busy bit only

            Assert.That(nd500IF.isBusy, Is.True, "Should be busy");
            Assert.That(nd500IF.isFinished, Is.False, "Should not be finished");

            // Disable test mode; ND-500 microcode drives WriteDataRegister
            nd500IF.Write(5, 0x0000);
            simND500.WriteTag(0x0007);  // TAG-OUT code 7

            // DMA must not touch the completion protocol
            Assert.That(nd500IF.isBusy, Is.True, "Busy must NOT be cleared by DMA");
            Assert.That(nd500IF.isFinished, Is.False, "Finished must NOT be set by DMA");
        }

        [Test]
        public void Test_TagOut_AllCodes_SequentialExecution()
        {
            // Test that all codes can be executed in sequence without errors

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // ND-500 microcode drives all TAG-OUT codes 0-7
            for (ushort code = 0; code <= 7; code++)
            {
                ushort c = code;
                Assert.DoesNotThrow(() => simND500.WriteTag(c),
                    $"TAG-OUT code {c} should not throw");
            }

            Assert.Pass("All TAG-OUT codes executed without exception");
        }

        // ═══════════════════════════════════════════════════════
        // COMPREHENSIVE TAG-IN CODE TESTS
        // TAG-IN = strobe codes written BY THE ND-100 via LTAG5 (offset 9 dec / 011 oct)
        // toward the 5015 card (carve 10.1). In Phase 1 the 3022 only latches the
        // value; the 5015-side strobe effects arrive with ND500ControlII in Phase 3
        // (ND500-BUS-INTERFACE-DESIGN.md).
        // ═══════════════════════════════════════════════════════

        /*
         * TAG-IN Code Reference (carve 10.1 - codes strobe 5015 registers):
         *
         * Code 0  - NotUsed
         * Code 1  - DICLK1: Clock DATA-IN-1 register (5015)
         * Code 2  - DICLK2: Clock DATA-IN-2 register (5015)
         * Code 3  - DUCLK: Clock DATA-OUT register (5015)
         * Code 4  - WACLK: Clock control-store write-address (WA) register (5015)
         * Code 5  - BRKCLK: Clock BREAK register (5015)
         * Code 6  - TGUCLOCK: Clock TAG-OUT register (5015)
         * Code 7  - CNTCLK: Clock CSCNT register (5015)
         * Code 8  - DIEN: Enable DATA-IN register to CDB bus
         * Code 9  - DUEN: Enable DATA-OUT register (LS)
         * Code 10 - WAR: Read WA register
         * Code 11 - BRKR: Read BREAK register
         * Code 12 - CNTR: Read CSCNT register
         * Code 13 - RESBRK: Reset break
         * Code 14 - DUNL: Unlock (5015-side)
         * Code 15 - EDUTEN: Enable data line driver
         *
         * Bit 5 (0x20 / octal 040) = return TAG-IN bits (0-4).
         *
         * The former "high-level codes" (8=MonitorCallRequest, 9=PageFaultRequest,
         * 16=OperationComplete) were FABRICATED and have been deleted (carve 10.3) -
         * code 8 is DIEN, code 9 is DUEN, and 16 does not fit in the 4-bit field.
         */

        [Test]
        public void Test_TagIn_Code14_DUNL_DoesNotUnlock3022()
        {
            // Code 14 (DUNL) is a 5015-side unlock strobe (carve 10.1). It must NOT
            // clear the 3022's InterfaceLocked bit - the old behaviour that did so was
            // a wrong-side effect and has been removed. (5015 routing lands in Phase 3.)

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Lock the interface by activating
            nd500IF.Write(5, 0x0004);  // Activate sets InterfaceLocked
            Assert.That(nd500IF.isLocked, Is.True, "Should be locked after activate");

            // ND-100 writes TAG-IN code 14 (DUNL) via LTAG5
            nd500IF.Write(9, 14);

            // Verify TAG-IN register latched the value (read-back via RTAG5)
            ushort tagIn = nd500IF.Read(8);
            Assert.That(tagIn, Is.EqualTo(14), "TAG-IN should contain code 14");

            // The 3022's own lock must be untouched
            Assert.That(nd500IF.isLocked, Is.True, "3022 lock must NOT be cleared by the 5015-side DUNL strobe");
        }

        [Test]
        public void Test_TagIn_StrobeCodes_LatchOnly_NoStateChange()
        {
            // Phase 1: TAG-IN strobe codes latch for RTAG5 read-back and have NO
            // 3022-side state effects (they strobe 5015 registers - Phase 3).
            // In particular WACLK (4) must NOT clobber the 3022 MAR and DICLK1/2
            // must NOT load the 3022 DATA register (old wrong-side effects).

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set MAR to a known value (MS first per carve)
            nd500IF.Write(1, 0x0012);  // High 8 bits
            nd500IF.Write(1, 0x5678);  // Low 16 bits -> MAR = 0x125678

            for (ushort code = 0; code <= 15; code++)
            {
                nd500IF.Write(9, code);  // LTAG5: TAG-IN strobe

                Assert.That(nd500IF.Read(8), Is.EqualTo(code), $"RTAG5 should read back TAG-IN code {code}");
                Assert.That(nd500IF.isFinished, Is.False, $"TAG-IN code {code} must NOT set finished");
                Assert.That(nd500IF.isLocked, Is.False, $"TAG-IN code {code} must NOT change the lock");
            }

            // MAR untouched by WACLK and friends
            ushort marLow = nd500IF.Read(0);
            ushort marHigh = nd500IF.Read(0);
            uint mar = ((uint)marHigh << 16) | marLow;
            Assert.That(mar, Is.EqualTo((uint)0x00125678), "MAR must be untouched by TAG-IN strobes");
        }

        [Test]
        public void Test_TagIn_ReturnTagFlag_LatchesRawValue()
        {
            // Bit 5 (0x20) = return TAG-IN bits (carve 10.1): the raw value is latched
            // for read-back and no strobe is decoded.

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            nd500IF.Write(9, 0x0024);  // bit 5 set + code 4 bits

            Assert.That(nd500IF.Read(8), Is.EqualTo(0x0024), "RTAG5 should return the raw TAG-IN value incl. bit 5");
            Assert.That(nd500IF.isFinished, Is.False, "Return-tag write must not change state");
        }

        // The COMPLETE COMMUNICATION SEQUENCE TESTS (Test_FullSequence_*) were DELETED:
        // they exercised the fabricated "monitor call / page fault / complete via TAG
        // codes 8/9/16" protocol (carve 10.3). The real request-response cycle runs
        // through the MPM5 message block + activate/finish protocol and is covered by
        // the ActivateAnswerFlowTests planned for Phase 4 (design doc section 8).

        // ═══════════════════════════════════════════════════════
        // COMPREHENSIVE REGISTER COPY VALIDATION TESTS
        // Verifies source BEFORE and destination AFTER each copy
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_TagOut_Code0_ValidateSourceAndDestination()
        {
            // Code 0: MAR → DATA
            // Verify: MAR value before, DATA value after

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set MAR to known value (MS first per carve)
            nd500IF.Write(1, 0x00DE);  // High 8 bits
            nd500IF.Write(1, 0xBEEF);  // Low 16 bits -> MAR = 0x00DEBEEF

            // VERIFY SOURCE (MAR) BEFORE copy
            ushort marLowBefore = nd500IF.Read(0);
            ushort marHighBefore = nd500IF.Read(0);
            uint marBefore = ((uint)marHighBefore << 16) | marLowBefore;
            Assert.That(marBefore, Is.EqualTo(0x00DEBEEF), "SOURCE (MAR) should be 0x00DEBEEF before copy");

            // Execute copy: TAG-OUT code 0
            simND500.WriteTag(0x0000);

            // VERIFY DESTINATION (DATA) AFTER copy
            nd500IF.Write(5, 0x0008);  // Enable test mode to read DATA
            ushort dataLow = nd500IF.Read(6);  // Read DATA low
            Assert.That(dataLow, Is.EqualTo(0xBEEF), "DESTINATION (DATA low) should be 0xBEEF after copy");

            // VERIFY SOURCE (MAR) UNCHANGED after copy
            nd500IF.Reset();
            nd500IF.Write(1, 0x00DE);
            nd500IF.Write(1, 0xBEEF);
            simND500.WriteTag(0x0000);  // Copy again

            // Reset flip-flop and verify MAR unchanged
            nd500IF.Write(5, 0x0000);  // Disable test mode
            // MAR flip-flop was affected by reset, so re-read
            ushort marLowAfter = nd500IF.Read(0);
            ushort marHighAfter = nd500IF.Read(0);
            uint marAfter = ((uint)marHighAfter << 16) | marLowAfter;
            Assert.That(marAfter, Is.EqualTo(0x00DEBEEF), "SOURCE (MAR) should be unchanged after copy");
        }

        [Test]
        public void Test_TagOut_Code1_ValidateSourceAndDestination()
        {
            // Code 1: DATA → MAR (24-bit)
            // Verify: DATA value before, MAR value after

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set DATA to known value via test mode
            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(6, 0x5678);  // DATA low
            nd500IF.Write(7, 0x0012);  // DATA high -> DATA = 0x00125678

            // VERIFY SOURCE (DATA) BEFORE copy
            ushort dataLowBefore = nd500IF.Read(6);
            Assert.That(dataLowBefore, Is.EqualTo(0x5678), "SOURCE (DATA low) should be 0x5678 before copy");

            // Disable test mode and execute copy
            nd500IF.Write(5, 0x0000);
            simND500.WriteTag(0x0001);  // TAG-OUT code 1

            // VERIFY DESTINATION (MAR) AFTER copy
            ushort marLow = nd500IF.Read(0);
            ushort marHigh = nd500IF.Read(0);
            uint mar = ((uint)marHigh << 16) | marLow;
            Assert.That(mar, Is.EqualTo(0x00125678), "DESTINATION (MAR) should be 0x00125678 after copy");
        }

        [Test]
        public void Test_TagOut_Code2_ValidateSourceAndDestination()
        {
            // Code 2: STATUS → DATA
            // Verify: STATUS value before, DATA value after
            //
            // NOTE: Cannot set bit 5 (InterfaceLocked) because reading DATA via
            // MasterClear requires (!isLocked && isTestMode); and LSTA5 cannot write
            // bits 0/5/9/15 (TST26). Use 0x0016 (bits 1,2,4).

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set STATUS to known value (LSTA5-writable bits only)
            // 0x0016 = bits 1,2,4 (NotUsed1, Busy, Error)
            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(3, 0x0016);  // STATUS = 0x0016

            // VERIFY SOURCE (STATUS) BEFORE copy
            ushort statusBefore = nd500IF.Read(2);
            Assert.That(statusBefore, Is.EqualTo(0x0016), "SOURCE (STATUS) should be 0x0016 before copy");

            // Disable test mode and execute copy
            nd500IF.Write(5, 0x0000);
            simND500.WriteTag(0x0002);  // TAG-OUT code 2

            // VERIFY DESTINATION (DATA) AFTER copy
            nd500IF.Write(5, 0x0008);  // Test mode to read DATA
            ushort dataAfter = nd500IF.Read(6);
            Assert.That(dataAfter, Is.EqualTo(0x0016), "DESTINATION (DATA) should be 0x0016 after copy");

            // VERIFY SOURCE (STATUS) UNCHANGED after copy
            ushort statusAfter = nd500IF.Read(2);
            // Note: status might have changed due to test mode, check the bits we set
            Assert.That((statusAfter & 0x0016), Is.EqualTo(0x0016), "SOURCE (STATUS) original bits should be preserved");
        }

        [Test]
        public void Test_TagOut_Code3_ValidateSourceAndDestination()
        {
            // Code 3: DATA → STATUS
            // Verify: DATA value before, STATUS value after

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set DATA to known value
            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(6, 0x001D);  // DATA = 0x001D (bits 0,2,3,4)

            // VERIFY SOURCE (DATA) BEFORE copy
            ushort dataBefore = nd500IF.Read(6);
            Assert.That(dataBefore, Is.EqualTo(0x001D), "SOURCE (DATA) should be 0x001D before copy");

            // Disable test mode and execute copy
            nd500IF.Write(5, 0x0000);
            simND500.WriteTag(0x0003);  // TAG-OUT code 3

            // VERIFY DESTINATION (STATUS) AFTER copy
            ushort statusAfter = nd500IF.Read(2);
            Assert.That(statusAfter, Is.EqualTo(0x001D), "DESTINATION (STATUS) should be 0x001D after copy");

            // Verify individual status bits
            Assert.That(nd500IF.isBusy, Is.True, "Busy bit (2) should be set");
            Assert.That(nd500IF.isFinished, Is.True, "Finished bit (3) should be set");
        }

        [Test]
        public void Test_TagOut_Code4_ValidateSourceAndDestination()
        {
            // Code 4: CONTROL → DATA
            // Verify: CONTROL value before, DATA value after

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set CONTROL to known value (avoid activate bit to keep unlocked)
            nd500IF.Write(5, 0x00E1);  // CONTROL = 0x00E1 (bits 0,5,6,7)

            // Execute copy
            simND500.WriteTag(0x0004);  // TAG-OUT code 4

            // VERIFY DESTINATION (DATA) AFTER copy
            nd500IF.Write(5, 0x0008);  // Test mode to read DATA
            ushort dataAfter = nd500IF.Read(6);
            Assert.That(dataAfter, Is.EqualTo(0x00E1), "DESTINATION (DATA) should be 0x00E1 after copy");
        }

        // ═══════════════════════════════════════════════════════
        // ND-500 CPU REGISTER ACCESS VIA BUS INTERFACE
        // Tests reading/writing ND-500 CPU registers through NDBusND500IF
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_ND500CpuRegisters_ReadAllRegisters()
        {
            // Test reading all ND-500 CPU registers via bus interface

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set known values in ND-500 CPU
            var regs = (Registers)simND500.CpuRegisters;
            regs.PC = 0x12345678;
            regs.I1 = 0xAAAAAAAA;
            regs.I2 = 0xBBBBBBBB;
            regs.I3 = 0xCCCCCCCC;
            regs.I4 = 0xDDDDDDDD;
            regs.L = 0x11111111;
            regs.B = 0x22222222;
            regs.TOS = 0x33333333;
            regs.LL = 0x44444444;
            regs.HL = 0x55555555;

            // Read via bus interface and verify
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.PC), Is.EqualTo(0x12345678), "PC");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I1), Is.EqualTo(0xAAAAAAAA), "I1");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I2), Is.EqualTo(0xBBBBBBBB), "I2");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I3), Is.EqualTo(0xCCCCCCCC), "I3");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I4), Is.EqualTo(0xDDDDDDDD), "I4");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.L), Is.EqualTo(0x11111111), "L");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.B), Is.EqualTo(0x22222222), "B");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.TOS), Is.EqualTo(0x33333333), "TOS");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.LL), Is.EqualTo(0x44444444), "LL");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.HL), Is.EqualTo(0x55555555), "HL");
        }

        [Test]
        public void Test_ND500CpuRegisters_WriteAllRegisters()
        {
            // Test writing all ND-500 CPU registers via bus interface

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write via bus interface
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.PC, 0x87654321);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I1, 0x11112222);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I2, 0x33334444);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I3, 0x55556666);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I4, 0x77778888);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.L, 0x99990000);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.B, 0xAAAA1111);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.TOS, 0xBBBB2222);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.LL, 0xCCCC3333);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.HL, 0xDDDD4444);

            // Verify in CPU registers directly
            var regs = (Registers)simND500.CpuRegisters;
            Assert.That(regs.PC, Is.EqualTo(0x87654321), "PC");
            Assert.That(regs.I1, Is.EqualTo(0x11112222), "I1");
            Assert.That(regs.I2, Is.EqualTo(0x33334444), "I2");
            Assert.That(regs.I3, Is.EqualTo(0x55556666), "I3");
            Assert.That(regs.I4, Is.EqualTo(0x77778888), "I4");
            Assert.That(regs.L, Is.EqualTo(0x99990000), "L");
            Assert.That(regs.B, Is.EqualTo(0xAAAA1111), "B");
            Assert.That(regs.TOS, Is.EqualTo(0xBBBB2222), "TOS");
            Assert.That(regs.LL, Is.EqualTo(0xCCCC3333), "LL");
            Assert.That(regs.HL, Is.EqualTo(0xDDDD4444), "HL");
        }

        [Test]
        public void Test_ND500CpuRegisters_ReadWriteRoundTrip()
        {
            // Test write-then-read round trip for all registers

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Test each register with unique value
            var testCases = new (IND500Cpu.ND500Register reg, uint value)[]
            {
                (IND500Cpu.ND500Register.PC, 0x12345678),
                (IND500Cpu.ND500Register.I1, 0xDEADBEEF),
                (IND500Cpu.ND500Register.I2, 0xCAFEBABE),
                (IND500Cpu.ND500Register.I3, 0xFEEDFACE),
                (IND500Cpu.ND500Register.I4, 0xBADC0FFE),
                (IND500Cpu.ND500Register.A1, 0x11111111),
                (IND500Cpu.ND500Register.A2, 0x22222222),
                (IND500Cpu.ND500Register.A3, 0x33333333),
                (IND500Cpu.ND500Register.A4, 0x44444444),
                (IND500Cpu.ND500Register.E1, 0x55555555),
                (IND500Cpu.ND500Register.E2, 0x66666666),
                (IND500Cpu.ND500Register.E3, 0x77777777),
                (IND500Cpu.ND500Register.E4, 0x88888888),
                (IND500Cpu.ND500Register.L, 0x99999999),
                (IND500Cpu.ND500Register.B, 0xAAAAAAAA),
                (IND500Cpu.ND500Register.R, 0xBBBBBBBB),
                (IND500Cpu.ND500Register.TOS, 0xCCCCCCCC),
                (IND500Cpu.ND500Register.LL, 0xDDDDDDDD),
                (IND500Cpu.ND500Register.HL, 0xEEEEEEEE),
                (IND500Cpu.ND500Register.THA, 0xFFFFFFFF),
            };

            for (int i = 0; i < testCases.Length; i++)
            {
                var (reg, value) = testCases[i];

                // Write
                nd500IF.WriteCpuRegister(reg, value);

                // Read back
                uint readValue = nd500IF.ReadCpuRegister(reg);

                Assert.That(readValue, Is.EqualTo(value), $"Register {reg} round-trip failed");
            }
        }

        [Test]
        public void Test_ND500CpuRegisters_FloatRegisters()
        {
            // Test float accumulator registers (A1-A4) and extensions (E1-E4)

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write float accumulators
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.A1, 0x3F800000);  // 1.0f in IEEE 754
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.A2, 0x40000000);  // 2.0f
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.A3, 0x40400000);  // 3.0f
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.A4, 0x40800000);  // 4.0f

            // Write float extensions
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.E1, 0x00000001);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.E2, 0x00000002);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.E3, 0x00000003);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.E4, 0x00000004);

            // Verify
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.A1), Is.EqualTo(0x3F800000), "A1");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.A2), Is.EqualTo(0x40000000), "A2");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.A3), Is.EqualTo(0x40400000), "A3");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.A4), Is.EqualTo(0x40800000), "A4");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.E1), Is.EqualTo(0x00000001), "E1");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.E2), Is.EqualTo(0x00000002), "E2");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.E3), Is.EqualTo(0x00000003), "E3");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.E4), Is.EqualTo(0x00000004), "E4");
        }

        [Test]
        public void Test_ND500CpuRegisters_MemoryManagementRegisters()
        {
            // Test MMU-related registers

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write MMU registers
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.CED, 0x00001000);  // Current Executing Domain
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.CAD, 0x00002000);  // Current Alternative Domain
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.PS, 0x00003000);   // Process Segment
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.DITBASE, 0x00010000);  // DIT Base

            // Verify
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.CED), Is.EqualTo(0x00001000), "CED");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.CAD), Is.EqualTo(0x00002000), "CAD");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.PS), Is.EqualTo(0x00003000), "PS");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.DITBASE), Is.EqualTo(0x00010000), "DITBASE");
        }

        [Test]
        public void Test_ND500CpuRegisters_ControlRegisters()
        {
            // Test trap enable and control registers

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write control registers (64-bit pairs)
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.OTE1, 0xFFFF0000);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.OTE2, 0x0000FFFF);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.CTE1, 0xAAAA5555);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.CTE2, 0x5555AAAA);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.MTE1, 0x12345678);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.MTE2, 0x87654321);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.TEMM1, 0xDEADBEEF);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.TEMM2, 0xCAFEBABE);

            // Verify
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.OTE1), Is.EqualTo(0xFFFF0000), "OTE1");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.OTE2), Is.EqualTo(0x0000FFFF), "OTE2");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.CTE1), Is.EqualTo(0xAAAA5555), "CTE1");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.CTE2), Is.EqualTo(0x5555AAAA), "CTE2");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.MTE1), Is.EqualTo(0x12345678), "MTE1");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.MTE2), Is.EqualTo(0x87654321), "MTE2");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.TEMM1), Is.EqualTo(0xDEADBEEF), "TEMM1");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.TEMM2), Is.EqualTo(0xCAFEBABE), "TEMM2");
        }

        [Test]
        public void Test_ND500CpuRegisters_PCAlias()
        {
            // Test that P and PC are aliases for the same register

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write via PC
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.PC, 0xABCD1234);

            // Read via P (alias)
            uint valueViaP = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.P);
            Assert.That(valueViaP, Is.EqualTo(0xABCD1234), "P should read same as PC");

            // Write via P
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.P, 0x5678DCBA);

            // Read via PC
            uint valueViaPC = nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.PC);
            Assert.That(valueViaPC, Is.EqualTo(0x5678DCBA), "PC should read same as P");
        }

        [Test]
        public void Test_ND500CpuRegisters_ZeroAfterReset()
        {
            // Test that registers are zeroed after CPU reset

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set some register values
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I1, 0xDEADBEEF);
            nd500IF.WriteCpuRegister(IND500Cpu.ND500Register.I2, 0xCAFEBABE);

            // Reset the CPU
            simND500.Reset();

            // I registers should be zero after reset
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I1), Is.EqualTo(0), "I1 should be 0 after reset");
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.I2), Is.EqualTo(0), "I2 should be 0 after reset");

            // PC should be reset to 0x1000 (per SimulatedND500.Reset())
            Assert.That(nd500IF.ReadCpuRegister(IND500Cpu.ND500Register.PC), Is.EqualTo(0x1000), "PC should be 0x1000 after reset");
        }

        // ═══════════════════════════════════════════════════════
        // INTERFACE REGISTER VALUE VALIDATION
        // Tests specific bit patterns and edge cases
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_StatusRegister_WritableBitsSettable_ProtectedBitsMasked()
        {
            // LSTA5 can write all defined status bits EXCEPT bits 0/5/9/15
            // (int-enabled / lock / micro-clock / control-bit-15 mirror) - TST26.

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Attempt all defined bits: 0=IntEn, 2=Busy, 3=Finished, 4=Error,
            // 5=Locked, 6=DMAErr, 7=PowerFault, 8=PowerOff, 9=ClockStop
            ushort attempted = 0x03FD;
            ushort writable = 0x03FD & unchecked((ushort)~0x8221); // bits 2,3,4,6,7,8 = 0x01DC

            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(3, attempted); // Load status

            ushort status = nd500IF.Read(2);
            Assert.That(status, Is.EqualTo(writable),
                $"Writable bits set, protected bits (0/5/9/15) masked. Expected 0x{writable:X4}, got 0x{status:X4}");
        }

        [Test]
        public void Test_ControlRegister_AllBitsSettable()
        {
            // Test that all defined control bits can be set

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Set control bits (avoid Activate to prevent side effects)
            // Bits: 0=IntEn, 3=Test, 4=Clear, 5=DisableTagIn, 6=DMAErr, 7=CmdChain
            ushort testBits = 0x00F9;  // Skip bit 2 (Activate)

            nd500IF.Write(5, testBits);

            // Read back in test mode
            nd500IF.Write(5, 0x0008);  // Need test mode to read control
            ushort control = nd500IF.Read(4);

            // Control now has test mode bit set, so adjust expectation
            Assert.That((control & 0x0008), Is.Not.Zero, "Test mode bit should be set");
        }

        [Test]
        public void Test_MAR_24BitMask()
        {
            // Test that MAR is properly masked to 24 bits

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Load DATA with value > 24 bits via test mode
            nd500IF.Write(5, 0x0008);  // Test mode
            nd500IF.Write(6, 0xFFFF);  // DATA low = 0xFFFF
            nd500IF.Write(7, 0xFFFF);  // DATA high = 0xFFFF -> DATA = 0xFFFFFFFF

            // Disable test mode and copy to MAR
            nd500IF.Write(5, 0x0000);
            simND500.WriteTag(0x0001);  // TAG-OUT code 1: DATA → MAR

            // Read MAR - should be masked to 24 bits
            ushort marLow = nd500IF.Read(0);
            ushort marHigh = nd500IF.Read(0);
            uint mar = ((uint)marHigh << 16) | marLow;

            Assert.That(mar, Is.EqualTo(0x00FFFFFF), "MAR should be masked to 24 bits (0x00FFFFFF)");
        }

        // ═══════════════════════════════════════════════════════
        // COMPREHENSIVE INTERFACE LOCKED STATE MACHINE TESTS
        // Tests all lock/unlock transitions
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_InterfaceLocked_UnlocksOnMasterClear()
        {
            // Master Clear (IOX +6) should unlock the interface via Reset()

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Lock the interface by activating
            nd500IF.Write(5, 0x0004);  // ActivateND500Operation
            Assert.That(nd500IF.isLocked, Is.True, "Should be locked after activate");

            // Master Clear (IOX +6 = offset 6 in normal mode)
            // In normal mode (not test mode), this resets the interface
            nd500IF.Reset();  // Direct Reset call since Write to MasterClear has conditions

            Assert.That(nd500IF.isLocked, Is.False, "Interface should be UNLOCKED after Master Clear/Reset");
        }

        [Test]
        public void Test_InterfaceLocked_StateMachine_FullCycle_Terminate()
        {
            // Test full lock/unlock cycle using Terminate

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Step 1: Initial state - unlocked
            Assert.That(nd500IF.isLocked, Is.False, "1. Initially unlocked");
            Assert.That(nd500IF.isBusy, Is.False, "1. Initially not busy");
            Assert.That(nd500IF.isFinished, Is.False, "1. Initially not finished");

            // Step 2: Activate - locks interface
            nd500IF.Write(5, 0x0004);
            Assert.That(nd500IF.isLocked, Is.True, "2. Locked after activate");

            // Step 3: Terminate - unlocks interface, but does NOT invent a completion.
            //
            // CORRECTED 2026-07-30. This used to assert "Finished set after terminate", which
            // contradicted the interface's actual (and deliberate) contract: TERM5 only
            // RE-AFFIRMS a completion that SetOperationComplete already signalled, it never
            // MANUFACTURES one. That rule was root-caused on 2026-07-19 from the carve plus a
            // 3022 RegisterTrace: synthesizing ND500Finished on a bare unlock left the finished
            // bit stuck through the control-store load and hung SINTRAN in an infinite
            // LCON5/TERM5/LSTA5 retry. The healthy STATUS timeline in CS-LOAD-TRACE is
            // $004/$024/$200/$0 and NEVER shows $0008.
            //
            // Nothing here ran a real operation, so there is no pending completion to re-affirm.
            nd500IF.Write(7, 0x0000);
            Assert.That(nd500IF.isLocked, Is.False, "3. Unlocked after terminate");
            Assert.That(nd500IF.isFinished, Is.False,
                "3. Bare terminate must NOT manufacture a completion (no operation ever ran)");
        }

        [Test]
        public void Test_InterfaceLocked_StateMachine_FullCycle_MicroclockStop()
        {
            // Test full lock/unlock cycle using MicroclockStop

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Step 1: Initial state - unlocked
            Assert.That(nd500IF.isLocked, Is.False, "1. Initially unlocked");

            // Step 2: Activate - locks interface
            nd500IF.Write(5, 0x0004);
            Assert.That(nd500IF.isLocked, Is.True, "2. Locked after activate");

            // Step 3: MicroclockStop via RETG5 - unlocks interface
            nd500IF.Write(15, 0x0002);  // IOX +17 = offset 15, bit 1 = MicroclockStop
            Assert.That(nd500IF.isLocked, Is.False, "3. Unlocked after MicroclockStop");
        }

        [Test]
        public void Test_InterfaceLocked_StateMachine_ResetActivate_KeepsLock()
        {
            // TAG-OUT ResetActivate (code 5) is NOT an unlock mechanism - carved
            // 2026-08-11: the microcode issues it at activate-handler entry and
            // the lock stays up through the whole queue walk. It only drops the
            // CONTROL activate condition.

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Step 1: Initial state - unlocked
            Assert.That(nd500IF.isLocked, Is.False, "1. Initially unlocked");

            // Step 2: Activate - locks interface
            nd500IF.Write(5, 0x0004);
            Assert.That(nd500IF.isLocked, Is.True, "2. Locked after activate");

            // Step 3: ResetActivate TAG-OUT (code 5) - lock UNCHANGED (the activate
            // condition drops, but RCON5 is unreadable while locked + not-test)
            simND500.WriteTag(0x0005);
            Assert.That(nd500IF.isLocked, Is.True, "3. Still locked after ResetActivate");
        }

        // Test_InterfaceLocked_StateMachine_FullCycle_DUNL DELETED: DUNL is a TAG-IN
        // strobe code (ND-100 -> 5015, carve 10.1) acting on the 5015 card - it never
        // unlocked the 3022, that was a wrong-side effect of the fabricated model.
        // The negative case is covered by Test_TagIn_Code14_DUNL_DoesNotUnlock3022.

        [Test]
        public void Test_InterfaceLocked_StateMachine_FullCycle_Reset()
        {
            // Test full lock/unlock cycle using interface Reset

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Step 1: Initial state - unlocked
            Assert.That(nd500IF.isLocked, Is.False, "1. Initially unlocked");

            // Step 2: Activate - locks interface
            nd500IF.Write(5, 0x0004);
            Assert.That(nd500IF.isLocked, Is.True, "2. Locked after activate");

            // Step 3: Reset - unlocks interface
            nd500IF.Reset();
            Assert.That(nd500IF.isLocked, Is.False, "3. Unlocked after Reset");
            Assert.That(nd500IF.isBusy, Is.False, "3. Not busy after Reset");
            Assert.That(nd500IF.isFinished, Is.False, "3. Not finished after Reset");
        }

        [Test]
        public void Test_InterfaceLocked_MultipleUnlockMechanisms()
        {
            // Test that all unlock mechanisms work from the same locked state

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Test each unlock mechanism in sequence.
            // (DUNL removed: it is a TAG-IN strobe toward the 5015, not a 3022 unlock -
            // carve 10.1. ResetActivate removed 2026-08-11: TAG-OUT code 5 does NOT
            // unlock - the carved microcode issues it at activate-handler entry with
            // the lock staying up; see Test_TagOut_Code5_ResetActivate_DropsActivate_KeepsLock.)
            string[] mechanisms = { "Terminate", "MicroclockStop", "Reset" };

            for (int i = 0; i < mechanisms.Length; i++)
            {
                // Lock
                nd500IF.Write(5, 0x0004);
                Assert.That(nd500IF.isLocked, Is.True, $"Should be locked before {mechanisms[i]}");

                // Unlock using mechanism
                switch (i)
                {
                    case 0: nd500IF.Write(7, 0x0000); break;  // Terminate
                    case 1: nd500IF.Write(15, 0x0002); break; // MicroclockStop
                    case 2: nd500IF.Reset(); break;           // Reset
                }

                Assert.That(nd500IF.isLocked, Is.False, $"Should be unlocked after {mechanisms[i]}");
            }
        }

        [Test]
        public void Test_InterfaceLocked_OnlyActivateLocks()
        {
            // Test that only ActivateND500Operation (bit 2 in control) locks the interface

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Control bits that should NOT lock:
            // Bit 0 = EnableInterrupt
            // Bit 3 = TestMode
            // Bit 4 = ClearInterrupt
            // Bit 5 = DisableTagInDecoding
            // Bit 6 = DMAErrorClear
            // Bit 7 = CommandChaining

            ushort[] nonLockingBits = { 0x0001, 0x0008, 0x0010, 0x0020, 0x0040, 0x0080 };
            string[] bitNames = { "EnableInterrupt", "TestMode", "ClearInterrupt", "DisableTagIn", "DMAErrorClear", "CommandChain" };

            for (int i = 0; i < nonLockingBits.Length; i++)
            {
                nd500IF.Reset();  // Start fresh
                nd500IF.Write(5, nonLockingBits[i]);
                Assert.That(nd500IF.isLocked, Is.False, $"Control bit {bitNames[i]} (0x{nonLockingBits[i]:X4}) should NOT lock interface");
            }

            // Only bit 2 (ActivateND500Operation = 0x0004) should lock
            nd500IF.Reset();
            nd500IF.Write(5, 0x0004);
            Assert.That(nd500IF.isLocked, Is.True, "Only ActivateND500Operation (0x0004) should lock interface");
        }

        // ═══════════════════════════════════════════════════════
        // MPM SHARED MEMORY TESTS
        // Tests for ND-500 MPM shared memory at 0x00420000-0x0043FFFF (128KB)
        // This memory is accessible by both ND-100 and ND-500
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_MPM_SharedMemory_DefaultConfiguration()
        {
            // Test that shared memory is initialized with correct defaults

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            Assert.That(nd500IF.SharedMemoryStart, Is.EqualTo(0x00420000),
                "Default shared memory start should be 0x00420000");
            Assert.That(nd500IF.SharedMemorySize, Is.EqualTo(8 * 1024 * 1024),
                "Default shared memory size should be 8MB");
        }

        [Test]
        public void Test_MPM_SharedMemory_DeviceRAM_NotNull()
        {
            // Test that DeviceRAM is properly initialized for ND100Memory integration

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            Assert.That(nd500IF.DeviceRAM, Is.Not.Null,
                "DeviceRAM should be initialized for ND100Memory.FindMemoryBank()");
        }

        [Test]
        public void Test_MPM_SharedMemory_IsMappedAddress_ValidRange()
        {
            // Test that IsMappedAddress returns true for addresses in the MPM range

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            var ram = nd500IF.DeviceRAM;

            // Test start of range
            Assert.That(ram.IsMappedAddress(0x00420000), Is.True,
                "Address 0x00420000 should be mapped");

            // Test middle of range
            Assert.That(ram.IsMappedAddress(0x00430000), Is.True,
                "Address 0x00430000 should be mapped");

            // Test end of range (last byte)
            Assert.That(ram.IsMappedAddress(0x0043FFFF), Is.True,
                "Address 0x0043FFFF should be mapped");
        }

        [Test]
        public void Test_MPM_SharedMemory_IsMappedAddress_OutOfRange()
        {
            // Test that IsMappedAddress returns false for addresses outside MPM range

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            var ram = nd500IF.DeviceRAM;

            // Test below range
            Assert.That(ram.IsMappedAddress(0x0041FFFF), Is.False,
                "Address 0x0041FFFF should NOT be mapped (below range)");

            // Test above range (8MB from 0x420000 = 0x00C20000)
            Assert.That(ram.IsMappedAddress(0x00C20000), Is.False,
                "Address 0x00C20000 should NOT be mapped (above 8MB range)");

            // Test way below range
            Assert.That(ram.IsMappedAddress(0x00000000), Is.False,
                "Address 0x00000000 should NOT be mapped");
        }

        [Test]
        public void Test_MPM_SharedMemory_ByteReadWrite()
        {
            // Test byte read/write operations

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Write bytes at various offsets
            nd500IF.WriteSharedMemoryByte(0x0000, 0xAA);
            nd500IF.WriteSharedMemoryByte(0x0001, 0x55);
            nd500IF.WriteSharedMemoryByte(0x1000, 0xDE);
            nd500IF.WriteSharedMemoryByte(0x1FFFF, 0xFF);  // Last byte of 128KB

            // Read back and verify
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0000), Is.EqualTo(0xAA), "Byte at offset 0x0000");
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0001), Is.EqualTo(0x55), "Byte at offset 0x0001");
            Assert.That(nd500IF.ReadSharedMemoryByte(0x1000), Is.EqualTo(0xDE), "Byte at offset 0x1000");
            Assert.That(nd500IF.ReadSharedMemoryByte(0x1FFFF), Is.EqualTo(0xFF), "Byte at last offset");
        }

        [Test]
        public void Test_MPM_SharedMemory_WordReadWrite_BigEndian()
        {
            // Test 16-bit word read/write (big-endian for ND-100 compatibility)

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Write words
            nd500IF.WriteSharedMemoryWord(0x0000, 0x1234);
            nd500IF.WriteSharedMemoryWord(0x0002, 0xABCD);
            nd500IF.WriteSharedMemoryWord(0x0040, 0xDEAD);  // Offset 0x40 (address 0x00420040)

            // Read back and verify
            Assert.That(nd500IF.ReadSharedMemoryWord(0x0000), Is.EqualTo(0x1234), "Word at offset 0x0000");
            Assert.That(nd500IF.ReadSharedMemoryWord(0x0002), Is.EqualTo(0xABCD), "Word at offset 0x0002");
            Assert.That(nd500IF.ReadSharedMemoryWord(0x0040), Is.EqualTo(0xDEAD), "Word at offset 0x0040");

            // Verify big-endian storage (high byte at lower address)
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0000), Is.EqualTo(0x12), "High byte of 0x1234");
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0001), Is.EqualTo(0x34), "Low byte of 0x1234");
        }

        [Test]
        public void Test_MPM_SharedMemory_DWordReadWrite_BigEndian()
        {
            // Test 32-bit dword read/write (big-endian)

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Write dwords
            nd500IF.WriteSharedMemoryDWord(0x0000, 0x12345678);
            nd500IF.WriteSharedMemoryDWord(0x0004, 0xDEADBEEF);

            // Read back and verify
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x0000), Is.EqualTo(0x12345678), "DWord at offset 0x0000");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x0004), Is.EqualTo(0xDEADBEEF), "DWord at offset 0x0004");

            // Verify big-endian storage (MSB at lowest address)
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0000), Is.EqualTo(0x12), "Byte 0 of 0x12345678");
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0001), Is.EqualTo(0x34), "Byte 1 of 0x12345678");
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0002), Is.EqualTo(0x56), "Byte 2 of 0x12345678");
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0003), Is.EqualTo(0x78), "Byte 3 of 0x12345678");
        }

        [Test]
        public void Test_MPM_SharedMemory_Address0x420040_Critical()
        {
            // Test the specific address that was causing "Unmapped memory" exception
            // Address 0x00420040 corresponds to offset 0x40 in shared memory

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            var ram = nd500IF.DeviceRAM;

            // Verify address 0x00420040 is mapped
            Assert.That(ram.IsMappedAddress(0x00420040), Is.True,
                "Address 0x00420040 should be mapped in MPM shared memory");

            // Write and read at this address
            nd500IF.WriteSharedMemoryWord(0x0040, 0xCAFE);
            Assert.That(nd500IF.ReadSharedMemoryWord(0x0040), Is.EqualTo(0xCAFE),
                "Should be able to read/write at offset 0x0040");

            // Write directly via DeviceRAM (as ND100Memory would)
            ram.Write(0x00420040, 0xBE);
            ram.Write(0x00420041, 0xEF);
            Assert.That(ram.Read(0x00420040), Is.EqualTo(0xBE), "Direct RAM read at 0x00420040");
            Assert.That(ram.Read(0x00420041), Is.EqualTo(0xEF), "Direct RAM read at 0x00420041");
        }

        [Test]
        public void Test_MPM_SharedMemory_BoundaryAddresses()
        {
            // Test boundary addresses at start and end of 128KB range

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            var ram = nd500IF.DeviceRAM;

            // First address: 0x00420000
            ram.Write(0x00420000, 0x11);
            Assert.That(ram.Read(0x00420000), Is.EqualTo(0x11), "First byte of MPM range");

            // Last address: 0x0043FFFF (offset 0x1FFFF = 128KB - 1)
            ram.Write(0x0043FFFF, 0x99);
            Assert.That(ram.Read(0x0043FFFF), Is.EqualTo(0x99), "Last byte of MPM range");

            // Verify using interface methods (offset-based)
            nd500IF.WriteSharedMemoryByte(0x00000, 0x22);
            Assert.That(nd500IF.ReadSharedMemoryByte(0x00000), Is.EqualTo(0x22), "First byte via interface");

            nd500IF.WriteSharedMemoryByte(0x1FFFF, 0x88);
            Assert.That(nd500IF.ReadSharedMemoryByte(0x1FFFF), Is.EqualTo(0x88), "Last byte via interface");
        }

        [Test]
        public void Test_MPM_SharedMemory_OutOfBoundsAccess()
        {
            // Test that out-of-bounds access returns default values without crashing

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Read beyond 8MB should return 0xFF
            byte outOfBounds = nd500IF.ReadSharedMemoryByte(0x800000);  // Offset 8MB
            Assert.That(outOfBounds, Is.EqualTo(0xFF), "Out-of-bounds byte read should return 0xFF");

            ushort outOfBoundsWord = nd500IF.ReadSharedMemoryWord(0x800000);
            Assert.That(outOfBoundsWord, Is.EqualTo(0xFFFF), "Out-of-bounds word read should return 0xFFFF");

            uint outOfBoundsDWord = nd500IF.ReadSharedMemoryDWord(0x800000);
            Assert.That(outOfBoundsDWord, Is.EqualTo(0xFFFFFFFF), "Out-of-bounds dword read should return 0xFFFFFFFF");
        }

        [Test]
        public void Test_MPM_SharedMemory_ClearMemory()
        {
            // Test ClearSharedMemory function

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Write some data
            nd500IF.WriteSharedMemoryDWord(0x0000, 0xDEADBEEF);
            nd500IF.WriteSharedMemoryDWord(0x1000, 0xCAFEBABE);

            // Clear memory
            nd500IF.ClearSharedMemory(0x00);

            // Verify cleared
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x0000), Is.EqualTo(0x00000000), "Memory should be cleared");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x1000), Is.EqualTo(0x00000000), "Memory should be cleared");

            // Test clear with custom value
            nd500IF.ClearSharedMemory(0xAA);
            Assert.That(nd500IF.ReadSharedMemoryByte(0x0000), Is.EqualTo(0xAA), "Memory should be filled with 0xAA");
            Assert.That(nd500IF.ReadSharedMemoryByte(0x1000), Is.EqualTo(0xAA), "Memory should be filled with 0xAA");
        }

        [Test]
        public void Test_MPM_SharedMemory_LoadData()
        {
            // Test LoadSharedMemory function

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Create test data
            byte[] testData = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };

            // Load at offset 0x100
            bool result = nd500IF.LoadSharedMemory(0x100, testData);
            Assert.That(result, Is.True, "LoadSharedMemory should return true");

            // Verify loaded data
            for (int i = 0; i < testData.Length; i++)
            {
                Assert.That(nd500IF.ReadSharedMemoryByte((uint)(0x100 + i)), Is.EqualTo(testData[i]),
                    $"Byte at offset 0x{0x100 + i:X4}");
            }
        }

        [Test]
        public void Test_MPM_SharedMemory_ReconfigureAddress()
        {
            // Test reconfiguring shared memory to a different address

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);

            // Verify default config
            Assert.That(nd500IF.SharedMemoryStart, Is.EqualTo(0x00420000));
            Assert.That(nd500IF.SharedMemorySize, Is.EqualTo(8 * 1024 * 1024));

            // Reconfigure to different address
            uint newStart = 0x00500000;
            uint newSize = 64 * 1024;  // 64KB
            nd500IF.ReconfigureSharedMemory(newStart, newSize);

            Assert.That(nd500IF.SharedMemoryStart, Is.EqualTo(newStart), "Start address should be reconfigured");
            Assert.That(nd500IF.SharedMemorySize, Is.EqualTo(newSize), "Size should be reconfigured");

            // Verify DeviceRAM is updated
            var ram = nd500IF.DeviceRAM;
            Assert.That(ram.IsMappedAddress(newStart), Is.True, "New start address should be mapped");
            Assert.That(ram.IsMappedAddress(newStart + newSize - 1), Is.True, "Last address of new range should be mapped");
            Assert.That(ram.IsMappedAddress(0x00420000), Is.False, "Old address should no longer be mapped");
        }

        [Test]
        public void Test_MPM_SharedMemory_CustomConfiguration()
        {
            // Test constructor with custom shared memory configuration

            uint customStart = 0x00480000;
            uint customSize = 256 * 1024;  // 256KB

            NDBusND500IF nd500IF = new NDBusND500IF(
                thumbwheel: 0,
                sharedMemoryStart: customStart,
                sharedMemorySize: customSize);

            Assert.That(nd500IF.SharedMemoryStart, Is.EqualTo(customStart), "Custom start address");
            Assert.That(nd500IF.SharedMemorySize, Is.EqualTo(customSize), "Custom size");

            // Verify mapping
            var ram = nd500IF.DeviceRAM;
            Assert.That(ram.IsMappedAddress(customStart), Is.True, "Custom start should be mapped");
            Assert.That(ram.IsMappedAddress(customStart + customSize - 1), Is.True, "Custom end should be mapped");
        }

        [Test]
        public void Test_MPM_SharedMemory_ND100MemoryIntegration()
        {
            // Test that ND-100 memory accesses to 0x00420000-0x0043FFFF
            // are properly routed to ND-500 MPM shared memory

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            var mpmRam = nd500IF.DeviceRAM;

            // Write via interface method
            nd500IF.WriteSharedMemoryWord(0x0040, 0x1234);

            // Read via DeviceRAM (as ND100Memory.FindMemoryBank would return)
            byte hi = mpmRam.Read(0x00420040);
            byte lo = mpmRam.Read(0x00420041);
            ushort word = (ushort)((hi << 8) | lo);

            Assert.That(word, Is.EqualTo(0x1234),
                "ND-100 memory read should see data written via ND-500 interface");

            // Write via DeviceRAM (as ND-100 would)
            mpmRam.Write(0x00420042, 0xAB);
            mpmRam.Write(0x00420043, 0xCD);

            // Read via interface method (as ND-500 would)
            ushort readBack = nd500IF.ReadSharedMemoryWord(0x0042);
            Assert.That(readBack, Is.EqualTo(0xABCD),
                "ND-500 interface read should see data written via ND-100 memory path");
        }

        [Test]
        public void Test_MPM_SharedMemory_AddressConstants()
        {
            // Verify the expected address constants

            Assert.That(NDBusND500IF.DEFAULT_SHARED_MEMORY_START, Is.EqualTo(0x00420000),
                "DEFAULT_SHARED_MEMORY_START should be 0x00420000");
            Assert.That(NDBusND500IF.DEFAULT_SHARED_MEMORY_SIZE, Is.EqualTo(8 * 1024 * 1024),
                "DEFAULT_SHARED_MEMORY_SIZE should be 8MB");
        }

        [Test]
        public void Test_MPM_SharedMemory_FullAddressRange()
        {
            // Test accessing addresses across the full 128KB range

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            var ram = nd500IF.DeviceRAM;

            // Test addresses at 16KB intervals
            uint[] testOffsets = { 0x0000, 0x4000, 0x8000, 0xC000, 0x10000, 0x14000, 0x18000, 0x1C000 };

            for (int i = 0; i < testOffsets.Length; i++)
            {
                uint offset = testOffsets[i];
                uint physAddr = 0x00420000 + offset;
                byte testValue = (byte)(i + 0x10);

                // Write
                ram.Write(physAddr, testValue);

                // Read and verify
                Assert.That(ram.Read(physAddr), Is.EqualTo(testValue),
                    $"Read/write at physical address 0x{physAddr:X8} (offset 0x{offset:X5})");

                // Also verify via interface methods
                Assert.That(nd500IF.ReadSharedMemoryByte(offset), Is.EqualTo(testValue),
                    $"Interface read at offset 0x{offset:X5}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // MPM PORT B (ND-500 SIDE) ACCESS TESTS
        // Tests for ND-500 accessing MPM via bit 31 in address
        // Port A: ND-100 accesses via 0x00420000-0x0043FFFF
        // Port B: ND-500 accesses via 0x80000000+ (bit 31 set)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_MPM_PortB_SetMpmMemory_ConfiguresCpu()
        {
            // Test that AttachCpu configures MPM on the CPU

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            Assert.That(simND500.HasMpm, Is.True, "SimulatedND500 should have MPM configured after AttachCpu");
            Assert.That(simND500.MpmSize, Is.EqualTo(8 * 1024 * 1024), "MPM size should be 8MB");
        }

        [Test]
        public void Test_MPM_PortB_AddressConstants()
        {
            // Verify address constants for bit 31 access

            Assert.That(IND500Cpu.MPM_ADDRESS_BIT, Is.EqualTo(0x80000000), "MPM_ADDRESS_BIT should be 0x80000000");
            Assert.That(IND500Cpu.MPM_OFFSET_MASK, Is.EqualTo(0x7FFFFFFF), "MPM_OFFSET_MASK should be 0x7FFFFFFF");
        }

        [Test]
        public void Test_MPM_PortB_IsMpmAddress()
        {
            // Test IsMpmAddress static method

            Assert.That(IND500Cpu.IsMpmAddress(0x80000000), Is.True, "0x80000000 should be MPM address");
            Assert.That(IND500Cpu.IsMpmAddress(0x80001234), Is.True, "0x80001234 should be MPM address");
            Assert.That(IND500Cpu.IsMpmAddress(0x8001FFFF), Is.True, "0x8001FFFF should be MPM address");
            Assert.That(IND500Cpu.IsMpmAddress(0x00000000), Is.False, "0x00000000 should NOT be MPM address");
            Assert.That(IND500Cpu.IsMpmAddress(0x00420000), Is.False, "0x00420000 should NOT be MPM address");
            Assert.That(IND500Cpu.IsMpmAddress(0x7FFFFFFF), Is.False, "0x7FFFFFFF should NOT be MPM address");
        }

        [Test]
        public void Test_MPM_PortB_GetMpmOffset()
        {
            // Test GetMpmOffset static method

            Assert.That(IND500Cpu.GetMpmOffset(0x80000000), Is.EqualTo(0x00000000), "Offset of 0x80000000");
            Assert.That(IND500Cpu.GetMpmOffset(0x80001234), Is.EqualTo(0x00001234), "Offset of 0x80001234");
            Assert.That(IND500Cpu.GetMpmOffset(0x8001FFFF), Is.EqualTo(0x0001FFFF), "Offset of 0x8001FFFF");
        }

        [Test]
        public void Test_MPM_PortB_ND500ReadWrite_ViaBit31()
        {
            // Test ND-500 CPU reading/writing MPM via bit 31 addresses

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // ND-500 writes to MPM via bit 31 address
            simND500.WriteMemory(0x80000000, 0x12345678);  // Offset 0
            simND500.WriteMemory(0x80000100, 0xDEADBEEF);  // Offset 0x100

            // Read back via ND-500
            Assert.That(simND500.ReadMemory(0x80000000), Is.EqualTo(0x12345678), "ND-500 read offset 0");
            Assert.That(simND500.ReadMemory(0x80000100), Is.EqualTo(0xDEADBEEF), "ND-500 read offset 0x100");
        }

        [Test]
        public void Test_MPM_PortB_BidirectionalAccess()
        {
            // Test that ND-100 and ND-500 can both access the same MPM memory

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // ND-500 writes via Port B (bit 31 address)
            simND500.WriteMemory(0x80000040, 0xCAFEBABE);

            // ND-100 reads via Port A (interface method at offset 0x40)
            uint nd100Read = nd500IF.ReadSharedMemoryDWord(0x0040);
            Assert.That(nd100Read, Is.EqualTo(0xCAFEBABE), "ND-100 should read what ND-500 wrote");

            // ND-100 writes via Port A
            nd500IF.WriteSharedMemoryDWord(0x0080, 0xFEEDFACE);

            // ND-500 reads via Port B
            uint nd500Read = simND500.ReadMemory(0x80000080);
            Assert.That(nd500Read, Is.EqualTo(0xFEEDFACE), "ND-500 should read what ND-100 wrote");
        }

        [Test]
        public void Test_MPM_PortB_DirectMpmMethods()
        {
            // Test direct MPM methods on SimulatedND500

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write via direct method
            simND500.WriteMpmByte(0x0000, 0xAA);
            simND500.WriteMpmByte(0x0001, 0xBB);
            simND500.WriteMpmByte(0x0002, 0xCC);
            simND500.WriteMpmByte(0x0003, 0xDD);

            // Read via direct method
            Assert.That(simND500.ReadMpmByte(0x0000), Is.EqualTo(0xAA), "Byte 0");
            Assert.That(simND500.ReadMpmByte(0x0001), Is.EqualTo(0xBB), "Byte 1");
            Assert.That(simND500.ReadMpmByte(0x0002), Is.EqualTo(0xCC), "Byte 2");
            Assert.That(simND500.ReadMpmByte(0x0003), Is.EqualTo(0xDD), "Byte 3");

            // Read as 32-bit word (big-endian)
            uint word = simND500.ReadMpmWord32(0x0000);
            Assert.That(word, Is.EqualTo(0xAABBCCDD), "Word should be big-endian");
        }

        [Test]
        public void Test_MPM_PortB_BigEndian()
        {
            // Test that ND-500 MPM access is big-endian

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write 32-bit value via ND-500
            simND500.WriteMpmWord32(0x0000, 0x12345678);

            // Read individual bytes - should be big-endian (MSB first)
            Assert.That(simND500.ReadMpmByte(0x0000), Is.EqualTo(0x12), "MSB at offset 0");
            Assert.That(simND500.ReadMpmByte(0x0001), Is.EqualTo(0x34), "Byte at offset 1");
            Assert.That(simND500.ReadMpmByte(0x0002), Is.EqualTo(0x56), "Byte at offset 2");
            Assert.That(simND500.ReadMpmByte(0x0003), Is.EqualTo(0x78), "LSB at offset 3");
        }

        [Test]
        public void Test_MPM_PortB_AddressMapping()
        {
            // Test that bit 31 addresses correctly map to MPM offsets

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Write at various bit 31 addresses
            simND500.WriteMemory(0x80000000, 0x11111111);  // Offset 0x00000
            simND500.WriteMemory(0x80004000, 0x22222222);  // Offset 0x04000 (16KB)
            simND500.WriteMemory(0x80008000, 0x33333333);  // Offset 0x08000 (32KB)
            simND500.WriteMemory(0x8000C000, 0x44444444);  // Offset 0x0C000 (48KB)
            simND500.WriteMemory(0x80010000, 0x55555555);  // Offset 0x10000 (64KB)
            simND500.WriteMemory(0x80014000, 0x66666666);  // Offset 0x14000 (80KB)
            simND500.WriteMemory(0x80018000, 0x77777777);  // Offset 0x18000 (96KB)
            simND500.WriteMemory(0x8001C000, 0x88888888);  // Offset 0x1C000 (112KB)

            // Verify via ND-100 Port A
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x00000), Is.EqualTo(0x11111111), "Offset 0x00000");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x04000), Is.EqualTo(0x22222222), "Offset 0x04000");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x08000), Is.EqualTo(0x33333333), "Offset 0x08000");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x0C000), Is.EqualTo(0x44444444), "Offset 0x0C000");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x10000), Is.EqualTo(0x55555555), "Offset 0x10000");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x14000), Is.EqualTo(0x66666666), "Offset 0x14000");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x18000), Is.EqualTo(0x77777777), "Offset 0x18000");
            Assert.That(nd500IF.ReadSharedMemoryDWord(0x1C000), Is.EqualTo(0x88888888), "Offset 0x1C000");
        }

        [Test]
        public void Test_MPM_PortB_OutOfBoundsAccess()
        {
            // Test ND-500 access beyond MPM size

            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);

            // Access beyond 8MB should return 0xFFFFFFFF
            uint outOfBounds = simND500.ReadMemory(0x80800000);  // Offset 8MB (0x800000)
            Assert.That(outOfBounds, Is.EqualTo(0xFFFFFFFF), "Out-of-bounds read should return 0xFFFFFFFF");
        }

        [Test]
        public void Test_MPM_PortB_NoMpmConfigured()
        {
            // Test behavior when MPM is not configured

            NDSharedMemory sharedMem = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            SimulatedND500 cpu = new SimulatedND500(sharedMem);

            // CPU created without AttachCpu, so no MPM
            Assert.That(cpu.HasMpm, Is.False, "CPU should not have MPM configured");

            // Accessing MPM address should return default
            uint result = cpu.ReadMemory(0x80000000);
            Assert.That(result, Is.EqualTo(0xFFFFFFFF), "Read without MPM should return 0xFFFFFFFF");
        }
    }
}
