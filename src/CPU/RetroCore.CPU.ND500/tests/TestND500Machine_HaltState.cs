//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Machines.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND500Machine HALT state behavior.
    /// Verifies that the machine starts halted and only executes after a DOM file is loaded.
    ///
    /// Reference: E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\ND\ND500\ND500Machine.cs
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Machine")]
    [Category("HaltState")]
    public class TestND500Machine_HaltState
    {
        // Test file path
        private const string TEST_DOM_FILE = @"D:\ND\500\FraTor\nc\nc-a06.dom";

        [Test]
        public void Test_NewMachine_StartsInHaltState()
        {
            // Create a new ND500 machine
            var machine = new ND500Machine(MachineEnvironment.Console);

            TestContext.WriteLine("Created ND500Machine");
            TestContext.WriteLine($"stopMode: 0x{(int)machine.cpu.CpuRegisters.stopMode:X8}");

            // Verify it starts in HALT state
            bool isHalted = (machine.cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
            Assert.That(isHalted, Is.True, "ND500Machine should start in HALT state");

            TestContext.WriteLine("HALT flag is set - machine will not execute until DOM is loaded");
        }

        [Test]
        public void Test_NewMachine_DomNotLoaded()
        {
            // Create a new ND500 machine
            var machine = new ND500Machine(MachineEnvironment.Console);

            // Verify IsDomLoaded is false
            Assert.That(machine.IsDomLoaded, Is.False, "IsDomLoaded should be false on new machine");

            TestContext.WriteLine("IsDomLoaded = false on new machine");
        }

        [Test]
        public void Test_Reset_KeepsHaltIfNoDomLoaded()
        {
            // Create a new ND500 machine
            var machine = new ND500Machine(MachineEnvironment.Console);

            // Verify initial HALT state
            bool isHaltedBefore = (machine.cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
            Assert.That(isHaltedBefore, Is.True, "Machine should start halted");

            TestContext.WriteLine("Before Reset: HALT is set");

            // Call Reset
            machine.Reset();

            // Verify HALT is still set
            bool isHaltedAfter = (machine.cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
            Assert.That(isHaltedAfter, Is.True, "Reset should keep HALT if no DOM loaded");

            TestContext.WriteLine("After Reset: HALT is still set (no DOM loaded)");
        }

        [Test]
        public void Test_LoadDOMFile_ClearsHaltState()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
                return;
            }

            // Create a new ND500 machine
            var machine = new ND500Machine(MachineEnvironment.Console);

            // Verify initial HALT state
            bool isHaltedBefore = (machine.cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
            Assert.That(isHaltedBefore, Is.True, "Machine should start halted");

            TestContext.WriteLine($"Before LoadDOMFile: stopMode = 0x{(int)machine.cpu.CpuRegisters.stopMode:X8}");
            TestContext.WriteLine($"Before LoadDOMFile: HALT = {isHaltedBefore}");

            // Load DOM file
            string result = machine.LoadDOMFile(TEST_DOM_FILE);
            TestContext.WriteLine($"LoadDOMFile result: {result}");

            // Verify HALT is cleared
            bool isHaltedAfter = (machine.cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
            Assert.That(isHaltedAfter, Is.False, "LoadDOMFile should clear HALT state");

            TestContext.WriteLine($"After LoadDOMFile: stopMode = 0x{(int)machine.cpu.CpuRegisters.stopMode:X8}");
            TestContext.WriteLine($"After LoadDOMFile: HALT = {isHaltedAfter}");
        }

        [Test]
        public void Test_LoadDOMFile_SetsDomLoadedFlag()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
                return;
            }

            // Create a new ND500 machine
            var machine = new ND500Machine(MachineEnvironment.Console);

            // Verify initial state
            Assert.That(machine.IsDomLoaded, Is.False, "IsDomLoaded should be false before load");

            // Load DOM file
            machine.LoadDOMFile(TEST_DOM_FILE);

            // Verify IsDomLoaded is now true
            Assert.That(machine.IsDomLoaded, Is.True, "IsDomLoaded should be true after load");

            TestContext.WriteLine("IsDomLoaded = true after LoadDOMFile");
        }

        [Test]
        public void Test_Reset_DoesNotHaltAfterDomLoaded()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
                return;
            }

            // Create a new ND500 machine
            var machine = new ND500Machine(MachineEnvironment.Console);

            // Load DOM file (this clears HALT)
            machine.LoadDOMFile(TEST_DOM_FILE);
            Assert.That(machine.IsDomLoaded, Is.True, "IsDomLoaded should be true");

            bool isHaltedAfterLoad = (machine.cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
            Assert.That(isHaltedAfterLoad, Is.False, "HALT should be cleared after DOM load");

            TestContext.WriteLine("After LoadDOMFile: HALT is cleared");

            // Call Reset
            machine.Reset();

            // Verify HALT is NOT set (because DOM was loaded)
            bool isHaltedAfterReset = (machine.cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
            Assert.That(isHaltedAfterReset, Is.False, "Reset should NOT set HALT if DOM was already loaded");

            TestContext.WriteLine("After Reset (with DOM loaded): HALT is NOT set");
        }

        [Test]
        public void Test_LoadDOMFile_SetsPCToEntryPoint()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
                return;
            }

            // Create a new ND500 machine
            var machine = new ND500Machine(MachineEnvironment.Console);

            // Get initial PC (should be 0 or some default)
            uint pcBefore = machine.cpu.CpuRegisters.PC;
            TestContext.WriteLine($"Before LoadDOMFile: PC = 0x{pcBefore:X8}");

            // Load DOM file
            machine.LoadDOMFile(TEST_DOM_FILE);

            // Verify PC was set to entry point (should be non-zero)
            uint pcAfter = machine.cpu.CpuRegisters.PC;
            Assert.That(pcAfter, Is.Not.EqualTo(0), "PC should be set to non-zero entry point");

            TestContext.WriteLine($"After LoadDOMFile: PC = 0x{pcAfter:X8} (entry point)");
        }

        [Test]
        public void Test_CpuCanExecuteAfterDomLoad()
        {
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
                return;
            }

            // Create a new ND500 machine
            var machine = new ND500Machine(MachineEnvironment.Console);

            // Verify cannot execute (HALT is set)
            bool isHaltedBefore = (machine.cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
            Assert.That(isHaltedBefore, Is.True, "Should be halted before DOM load");

            // Load DOM file
            machine.LoadDOMFile(TEST_DOM_FILE);

            // Verify stopMode allows execution
            // Check that HALT, STOP, and CRASHED are all clear
            bool canExecute = (machine.cpu.CpuRegisters.stopMode & (StopMode.HALT | StopMode.STOP | StopMode.CRASHED)) == 0;
            Assert.That(canExecute, Is.True, "CPU should be able to execute after DOM load (no HALT/STOP/CRASHED)");

            TestContext.WriteLine($"stopMode after DOM load: 0x{(int)machine.cpu.CpuRegisters.stopMode:X8}");
            TestContext.WriteLine("CPU can execute: no blocking flags set");
        }
    }
}
