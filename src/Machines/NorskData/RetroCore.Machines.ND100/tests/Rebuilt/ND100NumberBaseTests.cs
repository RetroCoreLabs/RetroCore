//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;
using RetroCore.Common;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100.Sintran;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100 counts in octal. That must not change with the number base the program shows
    /// numbers in.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // changes a setting of the whole program
    public sealed class ND100NumberBaseTests
    {
        private readonly StringBuilder _console = new StringBuilder();
        private Numeric.NumericPresentation _before;
        private ND100Machine _machine = null!;

        [SetUp]
        public void SetUp()
        {
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _before = Numeric.currentNumericPresentation;
            _console.Clear();
            _machine = new ND100Machine(MachineEnvironment.Test);
            _machine.ConnectionManager.OnActiveConsoleOutput += (int device, char c) => _console.Append((char)(c & 0x7F));
            _machine.Dbg_Cpu.regs.runState = Registers.STATE.STOP;
            _machine.Run(0u, 10_000); // the operator console comes up
        }

        [TearDown]
        public void TearDown()
        {
            Numeric.currentNumericPresentation = _before;
        }

        /// <summary>
        /// "RB/" at the operator console shows the B register of level 0: B is a name there, not the
        /// number 11 it would be in hex. ("RD" is a command of its own, the register dump.)
        /// </summary>
        [TestCase(Numeric.NumericPresentation.Octal)]
        [TestCase(Numeric.NumericPresentation.Hex)]
        [TestCase(Numeric.NumericPresentation.Decimal)]
        public void OperatorConsole_ShowsARegisterByName(Numeric.NumericPresentation numberBase)
        {
            _console.Clear();
            _machine.Dbg_Cpu.regs.generalRegisters[0].B = 0x5A35; // 055065 octal
            Numeric.currentNumericPresentation = numberBase;

            Type("RB/");

            Assert.That(_console.ToString(), Does.Contain("055065"));
        }

        /// <summary>Monitor call 11 octal gives the time, in every number base.</summary>
        [TestCase(Numeric.NumericPresentation.Hex)]
        [TestCase(Numeric.NumericPresentation.Decimal)]
        public void MonitorCalls_AreNumberedInOctal(Numeric.NumericPresentation numberBase)
        {
            Numeric.currentNumericPresentation = numberBase;

            SintranLayer layer = new SintranLayer(_machine.Dbg_Cpu, _machine.Dbg_Cpu.regs, _machine.Dbg_Cpu.Bus);

            Assert.That(layer._MontorDictionary[9].Name, Is.EqualTo("TIME"), "call 11 octal");
            Assert.That(layer._MontorDictionary[17].Name, Is.EqualTo("M8INB"), "call 21 octal");
        }

        private void Type(string keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                _machine.SerialDataOutput(keys[i]);
                _machine.Run(0u, 10_000);
            }
        }
    }
}
