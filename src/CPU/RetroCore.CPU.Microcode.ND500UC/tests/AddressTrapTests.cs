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
        private void Run(byte[] code, uint enable, uint low, uint high, bool outside = false, int instructions = 2, uint limit = 0)
        {
            _trapped = false;
            _status = 0;
            _cyclesDisabled = 0;
            byte[] all = new byte[Math.Max(0x20, code.Length + 8)];
            for (int i = 0; i < all.Length; i += 2)
            {
                all[i] = 0x0E;                              // W3 := 5
                all[i + 1] = 0x05;
            }

            code.CopyTo(all, 0);
            try
            {
                OracleRunner.RunMicroOnly(all, new OracleState { B = Local }, [new OracleRunner.MemCell(Data, 4, 7), new OracleRunner.MemCell(Data + 4, 4, limit), new OracleRunner.MemCell(0, 4, 0x0C070C07)], null, out _,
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
        /// W1 =: B.8 into the area, then ST1 =: B.16 outside it. The stored status still has the bit of the first store. The write of ST1 =: is the
        /// first request after the end of that instruction and takes it away (ACLR, 5109 sheet 4; "set/reset at the end of each instruction with
        /// data memory reference", ND-05.009.4, 6.5.3).
        /// </summary>
        [Test]
        public void StoreOutsideTheArea_ClearsTheBitOfTheStoreBefore()
        {
            uint after = Write;
            OracleRunner.RunMicroOnly([0x20, 0x42, 0xFD, 0xC3, 0x44], new OracleState { B = Local }, null, [new OracleRunner.MemCell(Local + 16, 4, 0)],
                out uint[] cells, microCompletions: 2,
                microSetup: cpu =>
                {
                    cpu.Regs.Ll = Data - 1;
                    cpu.Regs.Hl = Data;
                },
                microInspect: cpu => after = cpu.Regs.S1);
            Assert.That((cells[0] & Bits, after & Bits), Is.EqualTo((Write, 0u)));
        }

        /// <summary>
        /// The edges of the area: LL is not in it and HL is ("greater than the LL register and less than or equal to the HL register", ND-05.009.4, 6.5.3). With HL
        /// under LL it is everything above LL and everything up to HL, and with HL = LL nothing. The last ten are the addresses that Norsk Data's test program
        /// DESMODUR, module TRAP-1, reads with LL = 6439H and HL = 643DH, and with LL = 6443H and HL = 643CH.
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
        [TestCase(Data, Data + 4, false, false)]
        [TestCase(Data - 1, Data + 4, false, true)]
        [TestCase(Data - 4, Data - 1, false, false)]
        [TestCase(Data - 4, Data, false, true)]
        [TestCase(Data, Data, false, false)]
        [TestCase(Data + 16, Data, true, true)]
        [TestCase(Data + 16, Data - 1, true, false)]
        [TestCase(Data, 0u, true, false)]
        [TestCase(Data - 1, 0u, true, true)]
        [TestCase(Data + 1, Data + 5, false, false, Description = "6438H")]
        [TestCase(Data - 5, Data - 1, false, false, Description = "643EH")]
        [TestCase(Data - 6, Data - 2, false, false, Description = "643FH")]
        [TestCase(Data - 1, Data + 3, false, true, Description = "643AH, the first that traps")]
        [TestCase(Data + 5, Data - 2, true, false, Description = "643EH of the second area")]
        [TestCase(Data + 1, Data - 6, true, false, Description = "6442H")]
        [TestCase(Data + 6, Data - 1, true, false, Description = "643DH")]
        [TestCase(Data, Data - 7, true, false, Description = "6443H")]
        [TestCase(Data + 7, Data, true, true, Description = "643CH, the first that traps")]
        [TestCase(Data - 1, Data - 8, true, true, Description = "6444H")]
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
            Run([0x20, 0x42], Write, Data - 1, Data);                                          // W1 =: B.8
            Assert.That((_trapped, _p, _status & Bits), Is.EqualTo((true, Program + 2, Write)));
        }

        /// <summary>
        /// The board compares the address that an access starts with. An area of one byte inside a string gives a trap only where one of the accesses begins: string and block moves of bytes take four bytes
        /// at a time, block moves of halfwords two.
        /// </summary>
        /// <param name="code">
        /// The move, from 2100H to 2200H.
        /// </param>
        /// <param name="step">
        /// The number of bytes from one access to the next.
        /// </param>
        /// <param name="length">
        /// The number of bytes that are moved.
        /// </param>
        [TestCase(new byte[] { 0xFD, 0x67, 0x42, 0x44 }, 4u, 13u, TestName = "AreaOfOneByteInAMove_BY_SMOVE")]
        [TestCase(new byte[] { 0xFD, 0x20, 0xC4, 0, 0, 0x21, 0, 0xC4, 0, 0, 0x22, 0, 9 }, 4u, 9u, TestName = "AreaOfOneByteInAMove_BY_BMOVE")]
        [TestCase(new byte[] { 0xFE, 0x78, 0xC4, 0, 0, 0x21, 0, 0xC4, 0, 0, 0x22, 0, 5 }, 2u, 10u, TestName = "AreaOfOneByteInAMove_H_BMOVE")]
        [TestCase(new byte[] { 0xFE, 0x79, 0xC4, 0, 0, 0x21, 0, 0xC4, 0, 0, 0x22, 0, 3 }, 4u, 12u, TestName = "AreaOfOneByteInAMove_W_BMOVE")]
        public void AreaOfOneByteInAMove(byte[] code, uint step, uint length)
        {
            byte[] all = new byte[code.Length + 4];
            code.CopyTo(all, 0);
            all[code.Length] = 0x0F;                        // W4 := 5
            all[code.Length + 1] = 0x05;
            all[code.Length + 2] = 0xC0;                    // GO to itself
            for (int write = 0; write < 2; write++)
            {
                uint number = write == 0 ? 22u : 23u;
                uint start = write == 0 ? 0x2100u : 0x2200u;
                OracleRunner.MemCell[] memory =
                [
                    new(0x74, 4, 1u << (int)number), new(0x3000 + number * 4, 4, 0x3400), new(0x3400, 4, 0xBC10200C), new(0x3404, 4, 0x1AC00000),   // ENTT 10,20 ; W1 := 26 ; GO to itself
                    new(0x2008, 4, 13), new(0x200C, 4, 0x2100), new(0x2010, 4, 13), new(0x2014, 4, 0x2200),
                ];
                for (uint i = 0; i < length + 3; i++)
                {
                    uint low = start + i - 1;
                    OracleState after = OracleRunner.RunMicroOnly(all, new OracleState { B = 0x2000, Tos = 0x7000, Tha = 0x3000 }, memory, null, out _, microCompletions: 100, budgetOverride: 4000, microSetup: cpu =>
                    {
                        cpu.Regs.Te = 1u << (int)number;
                        cpu.Regs.Ll = low;
                        cpu.Regs.Hl = low + 1;
                    });
                    Assert.That(after.X[0] == 26, Is.EqualTo(i < length && i % step == 0), $"trap {number}, byte {i}");
                }
            }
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
            Run([0x0C, first, 0x0D, 0x42], Read, Data - 1, Data + 3, instructions: 3);
            Assert.That((_trapped, _p, _status & Bits), Is.EqualTo((true, Program + 4, Read)));
        }

        /// <summary>
        /// The next instruction reads too, outside the area. Its request waits (XADWT), so it does not take the bit away.
        /// </summary>
        [Test]
        public void TheNextRequestWaits()
        {
            Run([0x0C, 0x42, 0x0D, 0x44], Read, Data - 1, Data + 3, instructions: 3);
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
            Run([0x0C, 0x42, 0x0D, next], 0, Data - 1, Data + 3);
            Assert.That((_trapped, _status & Bits), Is.EqualTo((false, bits)));
        }

        /// <summary>
        /// While the fetch trap is enabled, reads and writes in the area give nothing.
        /// </summary>
        [Test]
        public void FetchGoesBeforeData()
        {
            Run([0x0C, 0x42, 0x20, 0x42], Fetch | Read | Write, Data - 1, Data + 3);
            Assert.That((_trapped, _status & Bits), Is.EqualTo((false, 0u)));
        }

        /// <summary>
        /// An area that holds only the last byte of W1 ADD2 B.8,1 gives no fetch trap: the address of an instruction is that of its first byte.
        /// </summary>
        [Test]
        public void FetchTrap_NotForAnOperand()
        {
            Run([0x0C, 0x07, 0x0D, 0x05, 0x53, 0x42, 0x01], Fetch, Program + 5, Program + 6, instructions: 3);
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
        [TestCase(Program - 1, Program + 4, Program + 2)]
        [TestCase(Program + 1, Program + 2, Program + 4)]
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
        /// With the trap not enabled, the bit for address zero stays on until the next instruction that asks for data somewhere else: the first request after the
        /// end of an instruction clears the data half of the bit (ACLR, 5109 sheet 4). An instruction that asks for no data leaves it.
        /// </summary>
        /// <remarks>
        /// The reference manual: "The AZ bit is set/reset for each instruction with memory access" (ND-05.009.4, 6.5.3.1).
        /// </remarks>
        /// <param name="next">
        /// What follows W1 := the word at address zero.
        /// </param>
        /// <param name="instructions">
        /// How many instructions run.
        /// </param>
        /// <param name="left">
        /// The bit afterwards.
        /// </param>
        [TestCase(new byte[0], 1, Zero, Description = "nothing more")]
        [TestCase(new byte[] { 0x0D, 0x42 }, 2, 0u, Description = "W2 := B.8, a read")]
        [TestCase(new byte[] { 0x21, 0x42 }, 2, 0u, Description = "W2 =: B.8, a write")]
        [TestCase(new byte[] { 0x0D, 0x07 }, 2, Zero, Description = "W2 := 7, no data")]
        [TestCase(new byte[] { 0x0D, 0x07, 0x0E, 0x42 }, 3, 0u, Description = "W2 := 7 and then W3 := B.8")]
        public void DataAtZero_UntilTheNextAccess(byte[] next, int instructions, uint left)
        {
            byte[] code = new byte[6 + next.Length];
            code[0] = 0x0C;
            code[1] = 0xC4;
            next.CopyTo(code, 6);
            Run(code, 0, 0, 0, instructions: instructions);
            Assert.That((_trapped, _status & Zero), Is.EqualTo((false, left)));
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
        /// SOLO and then NOOP, one microword each: the time-out comes in NOOP number 255 (Norsk Data's test program DESMODUR, TRAP-N-1: SOLO at 2743H, trapping P 2843H).
        /// </summary>
        [Test]
        public void TimeOut_IsInTheNoop255()
        {
            byte[] code = new byte[300];
            Array.Fill(code, (byte)0x03);
            code[0] = 0xFE;
            code[1] = 0x00;
            Run(code, 0, 0, 0, instructions: 290);
            Assert.That((_trapped, _status & (TimeOut | SwitchError), _p), Is.EqualTo((true, TimeOut, Program + 0x101)));
        }

        /// <summary>
        /// SOLO and then a loop instruction that jumps to itself, counting from 7 to 40H: the time-out comes while it still loops, and the program counter
        /// for the restart is the loop instruction (Norsk Data's test program DESMODUR, TRAP-N-1: SOLO at 2654H, the loop at 2656H with the limit 40H for the
        /// first ND-500, trapping P and restart P both 2656H).
        /// </summary>
        [Test]
        public void TimeOut_IsInTheLoop()
        {
            Run([0xFE, 0x00, 0xBF, 0x42, 0x43, 0x00, 0x00, 0x00], 0, 0, 0, instructions: 200, limit: 0x40);
            Assert.That((_trapped, _status & (TimeOut | SwitchError), _p), Is.EqualTo((true, TimeOut, Program + 2)));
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
        /// SOLO, a number of W1 := 7, and TUTTI. The time-out is set when the last bit of the counter AND the disable bit goes off (11H and 29G, 5019
        /// sheet 6; 20D and 20E, 5109 sheet 6). So a TUTTI from cycle 128 on gives it too, and one before that does not.
        /// </summary>
        /// <param name="moves">
        /// The number of moves.
        /// </param>
        /// <param name="traps">
        /// The time-out comes.
        /// </param>
        [TestCase(20, false)]
        [TestCase(110, false)]
        [TestCase(140, true)]
        [TestCase(230, true)]
        public void EnableAfterManyCycles(int moves, bool traps)
        {
            byte[] code = new byte[2 * moves + 4];
            code[0] = 0xFE;                                 // SOLO
            for (int i = 1; i <= moves; i++)
            {
                code[2 * i] = 0x0C;
                code[2 * i + 1] = 0x07;
            }

            code[^2] = 0xFE;
            code[^1] = 0x01;                                // TUTTI
            Run(code, 0, 0, 0, instructions: moves + 3);
            Assert.That(_cyclesDisabled >= 128, Is.EqualTo(traps), "the cycles of this program: " + _cyclesDisabled);
            Assert.That((_trapped, _status & (TimeOut | SwitchError | Disabled)), Is.EqualTo((traps, traps ? TimeOut : 0u)));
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
