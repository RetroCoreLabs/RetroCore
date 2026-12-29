//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// Reading and changing registers from the operator console of a stopped ND-100. The forms are
    /// those of the operator manual; how the digits are split into level and register is from the
    /// ND-110 microcode listing (labels OCDIG, RXX, REGXX, IRWRD).
    /// </summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100OperatorRegisterTests
    {
        private ND100Machine _machine = null!;
        private Registers _regs = null!;
        private StringBuilder _console = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _console = new StringBuilder();
            _machine.ConnectionManager.OnActiveConsoleOutput += (int device, char c) => _console.Append((char)(c & 0x7F));
            _regs = _machine.Dbg_Cpu.regs;
            _regs.runState = Registers.STATE.STOP;
            _machine.Run(0u, 10_000); // the operator console comes up

            // Every register its own value, so that a wrong level or a wrong register shows.
            for (int level = 0; level < 16; level++)
            {
                _regs.generalRegisters[level].D = (ushort)(0x1000 + level);
                _regs.generalRegisters[level].P = (ushort)(0x2000 + level);
                _regs.generalRegisters[level].X = (ushort)(0x7000 + level);
            }
        }

        private string Type(string text)
        {
            _console.Clear();
            for (int i = 0; i < text.Length; i++)
            {
                _machine.SerialDataOutput(text[i]);
                _machine.Run(0u, 10_000);
            }

            return _console.ToString();
        }

        [TestCase("7R2/", "020007", TestName = "Examine_ByNumber_LevelAndRegister")]
        [TestCase("R1/", "010000", TestName = "Examine_ByNumber_WithoutALevel_IsLevel0")]
        [TestCase("17R7/", "070017", TestName = "Examine_ByNumber_TheHighestLevelAndRegister")]
        [TestCase("7P/", "020007", TestName = "Examine_ByName_OnALevel")]
        [TestCase("77P/", "020017", TestName = "Examine_ByName_TheLevelHasFourBits")]
        [TestCase("77R2/", "020017", TestName = "Examine_ByNumber_TheLevelHasFourBits")]
        public void Examine_ShowsTheRegister(string typed, string shown)
        {
            Assert.That(Type(typed), Does.Contain(shown));
        }

        [Test]
        public void ANewValue_AfterTheNumberForm_GoesIntoThatRegisterOnly()
        {
            Type("7R2/");
            Type("1234\r");

            Assert.That((ushort)_regs.generalRegisters[7].P, Is.EqualTo(0x029C)); // 1234 octal
            Assert.That((ushort)_regs.generalRegisters[0].P, Is.EqualTo(0x2000));
            Assert.That((ushort)_regs.generalRegisters[7].D, Is.EqualTo(0x1007));
        }
    }
}
