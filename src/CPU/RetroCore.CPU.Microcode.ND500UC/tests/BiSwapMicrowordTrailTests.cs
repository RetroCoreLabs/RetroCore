//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// DIAGNOSTIC, not a pin: the per-microword trail of BI SWAP's body so the divergence in
    /// <see cref="BiSwapOracleTests"/> can be READ instead of reasoned about.
    ///
    /// <para>Why it exists. Two rounds of reading the listing produced a hypothesis (CSAVE
    /// samples the wrong word) that the engine refutes outright - the condition sample runs
    /// BEFORE the ALU and the SET is applied AFTER, so a CSAVE already stores the prior word's
    /// result. Reading was the wrong tool; this prints what actually happens.</para>
    ///
    /// <para>What to compare it against, straight out of the labelled CFG:</para>
    /// <code>
    /// 000240B  ALU,BDIR D,AM#20 ORB TYP,BY JMP 001775          ; AM#20 := operand 1's byte
    /// 001775B  ALU,AND A,AM#20 B,BMR SET COND,MZRO ST,SAVA     ; operand 1's BIT
    /// 001776B  ALU,ADIR A,XD,BMR D,AM#30 CSAVE PRF,PCONT       ; SAVC1 := "op1 bit is zero";
    ///                                                          ; AM#30 := op1's bit NUMBER;
    ///                                                          ; presenting op2 clobbers BMR
    /// 001777B  ... D,AM#21 ORB TYP,BY                          ; AM#21 := operand 2's byte
    /// 002000B  ALU,AND A,AM#21 B,BMR                           ; operand 2's BIT (new BMR)
    /// 002001B  ALU,BDIR B,EA2 D,AM#22 CSAVE                    ; SAVC2 := old SAVC1 (op1);
    ///                                                          ; SAVC1 := "op2 bit is zero";
    ///                                                          ; AM#22 := EA2, for the alias test
    /// 002002B  ALU,A-1 SET COND,DATOP                          ; arm DATOP for 002003B
    /// 002003B  SET COND,SAVC2 C,SEQ T,JMP F,NEXT 002005 PRF,PCONT
    ///                                                          ; op2 in memory -> 002005B,
    ///                                                          ; op2 a register -> 002004B
    /// 002005B  C,ALU T,ANDCB F,OR A,AM#21 B,BMR D,AM#21        ; SAVC2 picks clear-or-set of op2
    /// 002006B  ... MEM,WR1 AA,EA2 SET COND,DATOP PRF,PCONT     ; write op2's byte back
    /// 002007B  ALU,A-B-1 CRY,ONE A,AM#22 B,EA1 SET COND,MZRO C,SEQ T,NEXT F,JMP 002011
    ///                                                          ; SAME BYTE? (aliasing)
    /// 002010B  C,ALU T,ADIR F,BDIR A,AM#21 B,AM#20 D,AM#20     ; if so keep the updated byte
    /// 002011B  ALU,BDIR B,AM#30 D,BMR SET COND,DATOP           ; RESTORE operand 1's BMR
    /// 002012B  ALU,A-1 SET COND,SAVC1 C,SEQ T,JMP F,NEXT 002014
    /// 002014B  C,ALU T,ANDCB F,OR A,AM#20 B,BMR ... MEM,WR1 AA,EA1   ; write op1 back
    /// </code>
    ///
    /// <para>The trail prints one line per microword inside 000240B and 001775B-002014B, with
    /// the state the conditional arms actually consume: BMR, AM#20/21/22/30, the latched
    /// condition selection, and SAVC1/SAVC2. The first row whose values contradict the listing
    /// above names the defect.</para>
    ///
    /// <para><b>[Explicit]</b> - it prints, it does not assert. Run it by name.</para>
    /// </summary>
    [TestFixture]
    [Explicit("Diagnostic trail for the BI SWAP divergence - prints, asserts nothing.")]
    public sealed class BiSwapMicrowordTrailTests
    {
        private const uint BaseB = 0x6000;
        private const uint BaseR = 0x6800;

        // 000240B = 0xA0, and the body runs 001775B (0x3FD) .. 002014B (0x40C).
        private const int EntryBiSwap = 0x0A0;
        private const int BodyLow = 0x3FD;
        private const int BodyHigh = 0x40C;

        /// <summary>Case 1 of the oracle: op1's bit 4 SET, op2's bit 0 CLEAR.</summary>
        [Test]
        public void Trail_BiSwap_Op1Set_Op2Clear()
        {
            RunTrail("op1 bit4=1 <-> op2 bit0=0", 0x10, 0x00);
        }

        /// <summary>Case 3 of the oracle: both bits already 1, so the swap must be a no-op.</summary>
        [Test]
        public void Trail_BiSwap_BothBitsSet()
        {
            RunTrail("both bits already 1 (no-op)", 0x10, 0x01);
        }

        private static void RunTrail(string title, uint srcByte, uint dstByte)
        {
            OracleState seed = new OracleState { B = BaseB, R = BaseR };
            seed.X[2] = 0x103;                                   // R3 = 403B -> bit 4

            // bi swap B.BITA(R3):H , <absolute 060A0H>  - operand 1 post-indexed (bit 4),
            // operand 2 absolute (not post-indexed, so bit 0). Same bytes as the oracle.
            byte[] code = { 0xFC, 0xBD, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
            OracleRunner.MemCell[] seedMem =
            {
                new OracleRunner.MemCell(0x6098, 1, srcByte),
                new OracleRunner.MemCell(0x60A0, 1, dstByte),
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(0x6098, 1, 0),
                new OracleRunner.MemCell(0x60A0, 1, 0),
            };

            TestContext.Out.WriteLine($"=== BI SWAP trail: {title} "
                + $"(mem[6098]={srcByte:X2} mem[60A0]={dstByte:X2}) ===");
            TestContext.Out.WriteLine("  CS     BMR      AM#20    AM#21    AM#22    AM#30    "
                + "EA1      EA2      sel MZro SAVC1 SAVC2 wr");

            // The hook runs BEFORE each tick, so every line shows the state the word at that CS
            // address is about to CONSUME - which is the side the conditional arms read.
            OracleState final = OracleRunner.RunMicroOnly(code, seed, seedMem, check,
                out uint[] memVals, 1, false, null, null, 0, cpu =>
                {
                    int cs = cpu.State.Mpc;
                    if (cs != EntryBiSwap && (cs < BodyLow || cs > BodyHigh))
                    {
                        return;
                    }
                    TestContext.Out.WriteLine(
                        $"  {System.Convert.ToString(cs, 8),-6} "
                        + $"{cpu.Regs.Bmr:X8} {cpu.Regs.Am[0x10]:X8} {cpu.Regs.Am[0x11]:X8} "
                        + $"{cpu.Regs.Am[0x12]:X8} {cpu.Regs.Am[0x18]:X8} "
                        + $"{cpu.Regs.Ea1:X8} {cpu.Regs.Ea2:X8} "
                        + $"{System.Convert.ToString(cpu.State.CondSelected, 8),-3} "
                        + $"{(cpu.State.MZro ? 1 : 0),-4} {(cpu.State.SavC1 ? 1 : 0),-5} "
                        + $"{(cpu.State.SavC2 ? 1 : 0),-5} {cpu.Regs.MemoryWrites,-3} "
                        // The write ROUTING fields: which arm of the store path this word
                        // takes is decided by AaSel/AaCtl/AbSel plus OperandDest, and for a
                        // SWAP both operands are destinations - so a destination-operand
                        // redirect cannot pick between them. See CpuND500UC's store arms.
                        + $"aaSel={cpu.Cache.Words[cs].AaSel} aaCtl={cpu.Cache.Words[cs].AaCtl} "
                        + $"abSel={cpu.Cache.Words[cs].AbSel:X} memWr={cpu.Cache.Words[cs].MemWr} "
                        + $"orMem={cpu.Cache.Words[cs].OrMem} orD={cpu.Cache.Words[cs].OrD} "
                        + $"dest={(cpu.Regs.Prefetch != null && cpu.Regs.Prefetch.OperandDest ? 1 : 0)}");
                });

            TestContext.Out.WriteLine($"  -> mem[6098]={memVals[0]:X8} mem[60A0]={memVals[1]:X8}");
            TestContext.Out.WriteLine($"  -> final P=0x{final.P:X8}");
        }
    }
}
