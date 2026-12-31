//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The area that the limit registers LL and HL mark, the address traps, and the time-out and the error of a disabled process switch
    /// (NEC-01, 3.17.6; ND-05.009.4, 6.5.3 and 6.5.5; ND-30.013.02, TST17 to TST23; 5108 sheet 4, 5109 sheets 4 and 6).
    /// </summary>
    [TestFixture]
    public sealed class AddressTrapTests
    {
        private const uint Program = OracleRunner.Program;
        private const uint Local = 0x2000;
        private const uint Data = Local + 8;                // B.8
        private const int TrapEntry = 0x197;                // 000627B
        private const uint Fetch = (uint)S1Status.AddressTrapFetch;
        private const uint Read = (uint)S1Status.AddressTrapRead;
        private const uint Write = (uint)S1Status.AddressTrapWrite;
        private const uint Zero = (uint)S1Status.AddressZeroAccess;
        private const uint TimeOut = (uint)S1Status.DisableProcessSwitchTimeout;
        private const uint SwitchError = (uint)S1Status.DisableProcessSwitchError;
        private const uint Disabled = (uint)S1Status.ProcessSwitchDisable;
        private const uint Bits = Fetch | Read | Write | Zero;

        private bool _trapped;
        private uint _p;
        private uint _status;
        private int _cyclesDisabled;

        // Runs the code until the first trap or the end, with the limits set by hand.
        private void Run(byte[] code, uint enable, uint low, uint high, bool outside = false, int instructions = 2)
        {
            _trapped = false;
            _status = 0;
            _cyclesDisabled = 0;
            byte[] all = new byte[0x20];
            for (int i = 0; i < all.Length; i += 2)
            {
                all[i] = 0x0E;                              // W3 := 5
                all[i + 1] = 0x05;
            }

            code.CopyTo(all, 0);
            try
            {
                OracleRunner.RunMicroOnly(all, new OracleState { B = Local }, [new OracleRunner.MemCell(Data, 4, 7), new OracleRunner.MemCell(0, 4, 0x0C070C07)], null, out _,
                    microCompletions: instructions, budgetOverride: 4000,
                    microSetup: cpu =>
                    {
                        cpu.Regs.Te = enable;
                        cpu.Regs.Ll = low;
                        cpu.Regs.Hl = high;
                        cpu.Regs.WatchesOutsideLimits = outside;
                    },
                    microInspect: cpu => _status = cpu.Regs.S1,
                    microPerTick: cpu =>
                    {
                        if (_trapped)
                        {
                            return;
                        }

                        if (cpu.ExecCount[TrapEntry] != 0)
                        {
                            _trapped = true;
                            _p = cpu.Regs.P;
                            _status = cpu.Regs.S1;
                        }
                        else if ((cpu.Regs.S1 & Disabled) != 0)
                        {
                            _cyclesDisabled++;
                        }
                    });
            }
            catch (Exception) when (_trapped)
            {
                // The trap has no handler here: the trap routine reports to the ND-100, which is not there.
            }
        }

        /// <summary>
        /// The edges of the area: LL is inside and HL is not. With HL under LL it is everything else, and with HL = LL nothing.
        /// </summary>
        /// <param name="low">
        /// LL.
        /// </param>
        /// <param name="high">
        /// HL.
        /// </param>
        /// <param name="outside">
        /// D,SETLIM.
        /// </param>
        /// <param name="inside">
        /// The address B.8 is in the area.
        /// </param>
        [TestCase(Data, Data + 4, false, true)]
        [TestCase(Data - 4, Data + 1, false, true)]
        [TestCase(Data + 1, Data + 4, false, false)]
        [TestCase(Data - 4, Data, false, false)]
        [TestCase(Data, Data, false, false)]
        [TestCase(Data + 16, Data, true, false)]
        [TestCase(Data + 16, Data + 1, true, true)]
        [TestCase(Data, 0u, true, true)]
        [TestCase(Data + 1, 0u, true, false)]
        public void Edges(uint low, uint high, bool outside, bool inside)
        {
            Run([0x0C, 0x42], Read, low, high, outside);                                       // W1 := B.8
            Assert.That((_trapped, _status & Bits), Is.EqualTo((inside, inside ? Read : 0u)));
        }

        /// <summary>
        /// A store traps after the instruction, with its own bit.
        /// </summary>
        [Test]
        public void Store()
        {
            Run([0x20, 0x42], Write, Data, Data + 4);                                          // W1 =: B.8
            Assert.That((_trapped, _p, _status & Bits), Is.EqualTo((true, Program + 2, Write)));
        }

        /// <summary>
        /// The operand of the next instruction is fetched in the last word of this one. The trap belongs to the next one.
        /// </summary>
        /// <param name="first">
        /// The instruction before it: W1 := 7, or W1 := B.16, which clears the bits of the instruction before it.
        /// </param>
        [TestCase((byte)0x07)]
        [TestCase((byte)0x44)]
        public void OperandOfTheNextInstruction(byte first)
        {
            Run([0x0C, first, 0x0D, 0x42], Read, Data, Data + 4, instructions: 3);
            Assert.That((_trapped, _p, _status & Bits), Is.EqualTo((true, Program + 4, Read)));
        }

        /// <summary>
        /// The next instruction reads too, outside the area. Its request waits (XADWT), so it does not take the bit away.
        /// </summary>
        [Test]
        public void TheNextRequestWaits()
        {
            Run([0x0C, 0x42, 0x0D, 0x44], Read, Data, Data + 4, instructions: 3);
            Assert.That((_trapped, _p, _status & Bits), Is.EqualTo((true, Program + 2, Read)));
        }

        /// <summary>
        /// Without its enable bit the status bit comes, and the next request takes it away.
        /// </summary>
        /// <param name="next">
        /// The operand of the next instruction: 7, or B.16.
        /// </param>
        /// <param name="bits">
        /// The status bits after it.
        /// </param>
        [TestCase((byte)0x07, Read)]
        [TestCase((byte)0x44, 0u)]
        public void NotEnabled(byte next, uint bits)
        {
            Run([0x0C, 0x42, 0x0D, next], 0, Data, Data + 4);
            Assert.That((_trapped, _status & Bits), Is.EqualTo((false, bits)));
        }

        /// <summary>
        /// While the fetch trap is enabled, reads and writes in the area give nothing.
        /// </summary>
        [Test]
        public void FetchGoesBeforeData()
        {
            Run([0x0C, 0x42, 0x20, 0x42], Fetch | Read | Write, Data, Data + 4);
            Assert.That((_trapped, _status & Bits), Is.EqualTo((false, 0u)));
        }

        /// <summary>
        /// The fetch trap comes after the instruction that is in the area.
        /// </summary>
        /// <param name="low">
        /// LL.
        /// </param>
        /// <param name="high">
        /// HL.
        /// </param>
        /// <param name="next">
        /// P after the instruction that traps.
        /// </param>
        [TestCase(Program, Program + 4, Program + 2, Description = "as TST17")]
        [TestCase(Program + 2, Program + 3, Program + 4)]
        [TestCase(Program + 6, Program + 7, Program + 7, Description = "the second operand of ADD2 B.8,1")]
        public void FetchTrap(uint low, uint high, uint next)
        {
            Run([0x0C, 0x07, 0x0D, 0x05, 0x53, 0x42, 0x01], Fetch, low, high, instructions: 4);
            Assert.That((_trapped, _p, _status & Bits), Is.EqualTo((true, next, Fetch)));
        }

        /// <summary>
        /// Data at address zero.
        /// </summary>
        [Test]
        public void DataAtZero()
        {
            Run([0x0C, 0xC4, 0, 0, 0, 0], Zero, 0, 0);
            Assert.That((_trapped, _p, _status & Bits), Is.EqualTo((true, Program + 6, Zero)));
        }

        /// <summary>
        /// A jump to address zero: the trap comes after the first instruction there, W1 := 7, as in TST20.
        /// </summary>
        [Test]
        public void ProgramAtZero()
        {
            Run([0xB4, 0xCF, 0, 0, 0, 0], Zero, 0, 0, instructions: 3);
            Assert.That((_trapped, _p, _status & Bits), Is.EqualTo((true, 2u, Zero)));
        }

        /// <summary>
        /// SOLO and then a GO to itself: the trap comes after 256 microcycles. TST22 allows 250 to 264.
        /// </summary>
        [Test]
        public void TimeOutOfADisabledProcessSwitch()
        {
            Run([0xFE, 0x00, 0xC0, 0x00], 0, 0, 0, instructions: 2000);
            Assert.That((_trapped, _status & (TimeOut | SwitchError)), Is.EqualTo((true, TimeOut)));
            Assert.That(_cyclesDisabled, Is.InRange(250, 264));
        }

        /// <summary>
        /// SOLO, a few instructions and TUTTI: no trap, also when it is done many times.
        /// </summary>
        [Test]
        public void ShortDisable()
        {
            Run([0xFE, 0x00, 0x0C, 0x07, 0xFE, 0x01, 0xC0, 0xFA], 0, 0, 0, instructions: 800);
            Assert.That((_trapped, _cyclesDisabled > 256), Is.EqualTo((false, true)));
        }

        /// <summary>
        /// A trap that cannot be switched off, here an illegal instruction code, while the process switch is disabled (TST23).
        /// </summary>
        [Test]
        public void ErrorOfADisabledProcessSwitch()
        {
            Run([0xFE, 0x00, 0x02], 0, 0, 0);
            Assert.That((_trapped, _status & (TimeOut | SwitchError)), Is.EqualTo((true, SwitchError)));
        }

        /// <summary>
        /// SOLO when the process switch is disabled already. The microprogram turns on bit 31, the error (002670B). The manual (16.1) calls it a time-out, bit 30.
        /// </summary>
        [Test]
        public void RepeatedDisable()
        {
            Run([0xFE, 0x00, 0xFE, 0x00], 0, 0, 0);
            Assert.That((_trapped, _status & (TimeOut | SwitchError | Disabled), _cyclesDisabled < 16), Is.EqualTo((true, SwitchError | Disabled, true)));
        }

        /// <summary>
        /// 012556B and 012557B compare the limits and set the mode: outside when HL is under LL.
        /// </summary>
        /// <param name="low">
        /// LL.
        /// </param>
        /// <param name="high">
        /// HL.
        /// </param>
        /// <param name="outside">
        /// The mode.
        /// </param>
        [TestCase(0x100u, 0x200u, false)]
        [TestCase(0x200u, 0x200u, false)]
        [TestCase(0x200u, 0x100u, true)]
        [TestCase(0x90000000u, 0x100u, true)]
        public void TheMode(uint low, uint high, bool outside)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            cpu.Regs.WatchesOutsideLimits = !outside;
            cpu.Regs.Hl = high;
            cpu.Regs.Am[19] = low;                          // AM#23
            cpu.State.Mpc = 0x156E;                         // 012556B
            cpu.Tick();
            cpu.Tick();
            Assert.That(cpu.Regs.WatchesOutsideLimits, Is.EqualTo(outside));
        }
    }
}
