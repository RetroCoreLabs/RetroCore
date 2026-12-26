//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The binary floating-point group (<see cref="S370Facility.BinaryFloatingPoint"/>): the BFP
    /// instructions of SA22-7832-13 chapter 19 and the floating-point-support instructions of
    /// chapter 9 that work on the floating-point-control (FPC) register or convert between BFP
    /// and HFP. The arithmetic lives in <see cref="S370BinaryFloat"/>; this file fetches the
    /// operands, checks register and modifier fields, stores results, sets the condition code
    /// and reports the IEEE flags and traps.
    /// </summary>
    /// <remarks>
    /// <para><b>Field layouts</b> (SA22-7832-13 chapter 5 and each instruction's figure): RRE
    /// has R1 in bits 24-27, R2 in 28-31; RRF-e has M3 in bits 16-19 and M4 in 20-23; RRF-b
    /// (DIEBR, DIDBR) has R3 in 16-19 and M4 in 20-23; RRD (MAEBR and the rest) has R1 in
    /// 16-19, R3 in 24-27, R2 in 28-31; RXE has R1 in bits 8-11; RXF has R3 in 8-11 and R1 in
    /// 32-35; S has B2 D2 in bits 16-31.</para>
    /// <para><b>Choices this core makes for System/370</b> (IBM defines no System/370 mode for
    /// these instructions): the CPU acts as if the AFP-register-control bit (control register 0
    /// bit 45) were one whenever this group is installed, so the 16 floating-point registers
    /// exist and DXC 2 (BFP instruction) never happens (see S370Cpu.DataException.cs). The
    /// floating-point extension facility counts as installed (M3/M4 fields, rounding method 7,
    /// CONVERT FROM/TO LOGICAL); the DFP facility does not, so the DFP rounding-mode bits of
    /// the FPC are unsupported and must be zero in a loaded value. Storage operands need no
    /// alignment, as for the other extension instructions.</para>
    /// <para><b>Order of checks:</b> register-pair and register-difference fields, then the M3
    /// or M4 modifier, then the storage operand; all are specification or access exceptions
    /// that come before any IEEE exception.</para>
    /// <para><b>Trap endings</b> (figure 19-11): invalid operation (DXC 80) and division by
    /// zero (DXC 40) suppress, so nothing is stored; inexact, underflow and overflow traps
    /// complete: the result, condition code and any non-trap flags are stored first, then the
    /// program interruption for the data exception is taken.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        // ------------------------------------------------------------------ FPC register (chapter 9)

        /// <summary>EFPC R1 (B38C): FPC into bits 32-63 of general register R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void EFPC(S370Cpu cpu, ulong i) => cpu.Registers.SetGeneral(S370Fields.RreR1(i), cpu.Registers.State.FPC);

        /// <summary>SFPC R1 (B384): general register R1 bits 32-63 into the FPC; invalid bits are a specification exception.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SFPC(S370Cpu cpu, ulong i)
        {
            uint v = cpu.Registers.GetGeneral(S370Fields.RreR1(i));
            if (!S370BinaryFloat.FpcValid(v))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            cpu.Registers.State.FPC = v;
        }

        /// <summary>LFPC D2(B2) (B29D): a storage word into the FPC.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LFPC(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            uint v = cpu.Read32(a);
            if (!S370BinaryFloat.FpcValid(v))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            cpu.Registers.State.FPC = v;
        }

        /// <summary>STFPC D2(B2) (B29C): the FPC stored as a word.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void STFPC(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 4, 1, true)) return;
            cpu.Write32(a, cpu.Registers.State.FPC);
        }

        /// <summary>
        /// SRNM D2(B2) (B299): FPC bits 30-31 from address bits 62-63; FPC bit 29 made zero
        /// (floating-point extension facility installed). The address is not used for storage.
        /// </summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SRNM(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            cpu.Registers.State.FPC = (cpu.Registers.State.FPC & ~7u) | (a & 3);
        }

        /// <summary>
        /// SRNMB D2(B2) (B2B8): FPC bits 29-31 from address bits 61-63; address bits 56-60 must be
        /// zero and the mode valid, else a specification exception.
        /// </summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SRNMB(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            uint mode = a & 7;
            if ((a & 0xF8) != 0 || (mode > 3 && mode != 7))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            cpu.Registers.State.FPC = (cpu.Registers.State.FPC & ~7u) | mode;
        }

        /// <summary>
        /// LFAS D2(B2) (B2BD): load the FPC and signal. The flags of FPC byte 1 before the load
        /// are the signaling flags ("flags of byte 1", page 9-32, bits 0-5 with the quantum flag).
        /// </summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LFAS(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            LoadAndSignal(cpu, cpu.Read32(a), 0xFC);
        }

        /// <summary>
        /// SFASR R1 (B385): set the FPC and signal; the signaling flags are bits 0-4 of FPC byte
        /// 1 before the operation (page 9-48 names bits 0-4 here, where LFAS says the whole byte).
        /// </summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SFASR(S370Cpu cpu, ulong i) => LoadAndSignal(cpu, cpu.Registers.GetGeneral(S370Fields.RreR1(i)), 0xF8);

        // ------------------------------------------------------------------ BFP <-> HFP (chapter 9)

        /// <summary>THDER (B358): short BFP R2 to long HFP R1, exact.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void THDER(S370Cpu cpu, ulong i) => BfpToHex(cpu, i, S370BfpFormat.Short);

        /// <summary>THDR (B359): long BFP R2 to long HFP R1, exact.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void THDR(S370Cpu cpu, ulong i) => BfpToHex(cpu, i, S370BfpFormat.Long);

        /// <summary>TBEDR (B350): long HFP R2 to short BFP R1, rounded by M3.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void TBEDR(S370Cpu cpu, ulong i) => HexToBfp(cpu, i, S370BfpFormat.Short);

        /// <summary>TBDR (B351): long HFP R2 to long BFP R1, rounded by M3.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void TBDR(S370Cpu cpu, ulong i) => HexToBfp(cpu, i, S370BfpFormat.Long);

        // ------------------------------------------------------------------ sign loads

        /// <summary>LPEBR (B300).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LPEBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Short, BfpSignOp.Positive);

        /// <summary>LNEBR (B301).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LNEBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Short, BfpSignOp.Negative);

        /// <summary>LTEBR (B302).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LTEBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Short, BfpSignOp.Test);

        /// <summary>LCEBR (B303).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LCEBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Short, BfpSignOp.Complement);

        /// <summary>LPDBR (B310).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LPDBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Long, BfpSignOp.Positive);

        /// <summary>LNDBR (B311).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LNDBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Long, BfpSignOp.Negative);

        /// <summary>LTDBR (B312).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LTDBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Long, BfpSignOp.Test);

        /// <summary>LCDBR (B313).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LCDBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Long, BfpSignOp.Complement);

        /// <summary>LPXBR (B340).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LPXBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Extended, BfpSignOp.Positive);

        /// <summary>LNXBR (B341).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LNXBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Extended, BfpSignOp.Negative);

        /// <summary>LTXBR (B342).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LTXBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Extended, BfpSignOp.Test);

        /// <summary>LCXBR (B343).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LCXBR(S370Cpu cpu, ulong i) => BfpSign(cpu, i, S370BfpFormat.Extended, BfpSignOp.Complement);

        // ------------------------------------------------------------------ lengthen and round

        /// <summary>LDEBR (B304): short to long.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LDEBR(S370Cpu cpu, ulong i) => BfpLengthen(cpu, i, false, S370BfpFormat.Short, S370BfpFormat.Long);

        /// <summary>LXDBR (B305): long to extended.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXDBR(S370Cpu cpu, ulong i) => BfpLengthen(cpu, i, false, S370BfpFormat.Long, S370BfpFormat.Extended);

        /// <summary>LXEBR (B306): short to extended.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXEBR(S370Cpu cpu, ulong i) => BfpLengthen(cpu, i, false, S370BfpFormat.Short, S370BfpFormat.Extended);

        /// <summary>LDEB (ED04): short storage operand to long.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LDEB(S370Cpu cpu, ulong i) => BfpLengthen(cpu, i, true, S370BfpFormat.Short, S370BfpFormat.Long);

        /// <summary>LXDB (ED05): long storage operand to extended.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXDB(S370Cpu cpu, ulong i) => BfpLengthen(cpu, i, true, S370BfpFormat.Long, S370BfpFormat.Extended);

        /// <summary>LXEB (ED06): short storage operand to extended.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXEB(S370Cpu cpu, ulong i) => BfpLengthen(cpu, i, true, S370BfpFormat.Short, S370BfpFormat.Extended);

        /// <summary>LEDBR (B344): long to short, M3 rounding, M4 XxC.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LEDBR(S370Cpu cpu, ulong i) => BfpRound(cpu, i, S370BfpFormat.Long, S370BfpFormat.Short);

        /// <summary>LDXBR (B345): extended to long.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LDXBR(S370Cpu cpu, ulong i) => BfpRound(cpu, i, S370BfpFormat.Extended, S370BfpFormat.Long);

        /// <summary>LEXBR (B346): extended to short.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LEXBR(S370Cpu cpu, ulong i) => BfpRound(cpu, i, S370BfpFormat.Extended, S370BfpFormat.Short);

        // ------------------------------------------------------------------ compare

        /// <summary>CEBR (B309).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CEBR(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, false, S370BfpFormat.Short, false);

        /// <summary>CDBR (B319).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CDBR(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, false, S370BfpFormat.Long, false);

        /// <summary>CXBR (B349).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CXBR(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, false, S370BfpFormat.Extended, false);

        /// <summary>CEB (ED09).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CEB(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, true, S370BfpFormat.Short, false);

        /// <summary>CDB (ED19).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CDB(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, true, S370BfpFormat.Long, false);

        /// <summary>KEBR (B308).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void KEBR(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, false, S370BfpFormat.Short, true);

        /// <summary>KDBR (B318).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void KDBR(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, false, S370BfpFormat.Long, true);

        /// <summary>KXBR (B348).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void KXBR(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, false, S370BfpFormat.Extended, true);

        /// <summary>KEB (ED08).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void KEB(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, true, S370BfpFormat.Short, true);

        /// <summary>KDB (ED18).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void KDB(S370Cpu cpu, ulong i) => BfpCompare(cpu, i, true, S370BfpFormat.Long, true);

        // ------------------------------------------------------------------ add, subtract

        /// <summary>AEBR (B30A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AEBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Short, BfpOp.Add);

        /// <summary>ADBR (B31A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void ADBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Long, BfpOp.Add);

        /// <summary>AXBR (B34A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AXBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Extended, BfpOp.Add);

        /// <summary>AEB (ED0A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AEB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Short, BfpOp.Add);

        /// <summary>ADB (ED1A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void ADB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Long, BfpOp.Add);

        /// <summary>SEBR (B30B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SEBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Short, BfpOp.Subtract);

        /// <summary>SDBR (B31B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SDBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Long, BfpOp.Subtract);

        /// <summary>SXBR (B34B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SXBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Extended, BfpOp.Subtract);

        /// <summary>SEB (ED0B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SEB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Short, BfpOp.Subtract);

        /// <summary>SDB (ED1B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SDB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Long, BfpOp.Subtract);

        // ------------------------------------------------------------------ multiply, divide

        /// <summary>MEEBR (B317).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MEEBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Short, BfpOp.Multiply);

        /// <summary>MDBR (B31C).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MDBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Long, BfpOp.Multiply);

        /// <summary>MXBR (B34C).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MXBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Extended, BfpOp.Multiply);

        /// <summary>MEEB (ED17).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MEEB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Short, BfpOp.Multiply);

        /// <summary>MDB (ED1C).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MDB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Long, BfpOp.Multiply);

        /// <summary>DEBR (B30D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DEBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Short, BfpOp.Divide);

        /// <summary>DDBR (B31D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DDBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Long, BfpOp.Divide);

        /// <summary>DXBR (B34D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DXBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Extended, BfpOp.Divide);

        /// <summary>DEB (ED0D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DEB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Short, BfpOp.Divide);

        /// <summary>DDB (ED1D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DDB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Long, BfpOp.Divide);

        /// <summary>MDEBR (B30C): short x short, exact long product.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MDEBR(S370Cpu cpu, ulong i) => BfpMultiplyLonger(cpu, i, false, S370BfpFormat.Short, S370BfpFormat.Long);

        /// <summary>MXDBR (B307): long x long, exact extended product into the pair R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MXDBR(S370Cpu cpu, ulong i) => BfpMultiplyLonger(cpu, i, false, S370BfpFormat.Long, S370BfpFormat.Extended);

        /// <summary>MDEB (ED0C).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MDEB(S370Cpu cpu, ulong i) => BfpMultiplyLonger(cpu, i, true, S370BfpFormat.Short, S370BfpFormat.Long);

        /// <summary>MXDB (ED07).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MXDB(S370Cpu cpu, ulong i) => BfpMultiplyLonger(cpu, i, true, S370BfpFormat.Long, S370BfpFormat.Extended);

        // ------------------------------------------------------------------ multiply and add / subtract

        /// <summary>MAEBR (B30E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAEBR(S370Cpu cpu, ulong i) => BfpMultiplyAdd(cpu, i, false, S370BfpFormat.Short, false);

        /// <summary>MSEBR (B30F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MSEBR(S370Cpu cpu, ulong i) => BfpMultiplyAdd(cpu, i, false, S370BfpFormat.Short, true);

        /// <summary>MADBR (B31E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MADBR(S370Cpu cpu, ulong i) => BfpMultiplyAdd(cpu, i, false, S370BfpFormat.Long, false);

        /// <summary>MSDBR (B31F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MSDBR(S370Cpu cpu, ulong i) => BfpMultiplyAdd(cpu, i, false, S370BfpFormat.Long, true);

        /// <summary>MAEB (ED0E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAEB(S370Cpu cpu, ulong i) => BfpMultiplyAdd(cpu, i, true, S370BfpFormat.Short, false);

        /// <summary>MSEB (ED0F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MSEB(S370Cpu cpu, ulong i) => BfpMultiplyAdd(cpu, i, true, S370BfpFormat.Short, true);

        /// <summary>MADB (ED1E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MADB(S370Cpu cpu, ulong i) => BfpMultiplyAdd(cpu, i, true, S370BfpFormat.Long, false);

        /// <summary>MSDB (ED1F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MSDB(S370Cpu cpu, ulong i) => BfpMultiplyAdd(cpu, i, true, S370BfpFormat.Long, true);

        // ------------------------------------------------------------------ square root

        /// <summary>SQEBR (B314).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQEBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Short, BfpOp.SquareRoot);

        /// <summary>SQDBR (B315).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQDBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Long, BfpOp.SquareRoot);

        /// <summary>SQXBR (B316).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQXBR(S370Cpu cpu, ulong i) => BfpArith(cpu, i, false, S370BfpFormat.Extended, BfpOp.SquareRoot);

        /// <summary>SQEB (ED14).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQEB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Short, BfpOp.SquareRoot);

        /// <summary>SQDB (ED15).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQDB(S370Cpu cpu, ulong i) => BfpArith(cpu, i, true, S370BfpFormat.Long, BfpOp.SquareRoot);

        // ------------------------------------------------------------------ load FP integer, divide to integer

        /// <summary>FIEBR (B357).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void FIEBR(S370Cpu cpu, ulong i) => BfpLoadInteger(cpu, i, S370BfpFormat.Short);

        /// <summary>FIDBR (B35F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void FIDBR(S370Cpu cpu, ulong i) => BfpLoadInteger(cpu, i, S370BfpFormat.Long);

        /// <summary>FIXBR (B347).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void FIXBR(S370Cpu cpu, ulong i) => BfpLoadInteger(cpu, i, S370BfpFormat.Extended);

        /// <summary>DIEBR R1,R3,R2,M4 (B353).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DIEBR(S370Cpu cpu, ulong i) => BfpDivideToInteger(cpu, i, S370BfpFormat.Short);

        /// <summary>DIDBR R1,R3,R2,M4 (B35B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DIDBR(S370Cpu cpu, ulong i) => BfpDivideToInteger(cpu, i, S370BfpFormat.Long);

        // ------------------------------------------------------------------ fixed-point conversions

        /// <summary>CEFBR (B394): signed 32-bit integer to short.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CEFBR(S370Cpu cpu, ulong i) => BfpFromFixed(cpu, i, S370BfpFormat.Short, false);

        /// <summary>CDFBR (B395).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CDFBR(S370Cpu cpu, ulong i) => BfpFromFixed(cpu, i, S370BfpFormat.Long, false);

        /// <summary>CXFBR (B396).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CXFBR(S370Cpu cpu, ulong i) => BfpFromFixed(cpu, i, S370BfpFormat.Extended, false);

        /// <summary>CELFBR (B390): unsigned 32-bit integer to short.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CELFBR(S370Cpu cpu, ulong i) => BfpFromFixed(cpu, i, S370BfpFormat.Short, true);

        /// <summary>CDLFBR (B391).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CDLFBR(S370Cpu cpu, ulong i) => BfpFromFixed(cpu, i, S370BfpFormat.Long, true);

        /// <summary>CXLFBR (B392).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CXLFBR(S370Cpu cpu, ulong i) => BfpFromFixed(cpu, i, S370BfpFormat.Extended, true);

        /// <summary>CFEBR (B398): short to signed 32-bit integer.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CFEBR(S370Cpu cpu, ulong i) => BfpToFixed(cpu, i, S370BfpFormat.Short, false);

        /// <summary>CFDBR (B399).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CFDBR(S370Cpu cpu, ulong i) => BfpToFixed(cpu, i, S370BfpFormat.Long, false);

        /// <summary>CFXBR (B39A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CFXBR(S370Cpu cpu, ulong i) => BfpToFixed(cpu, i, S370BfpFormat.Extended, false);

        /// <summary>CLFEBR (B39C): short to unsigned 32-bit integer.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CLFEBR(S370Cpu cpu, ulong i) => BfpToFixed(cpu, i, S370BfpFormat.Short, true);

        /// <summary>CLFDBR (B39D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CLFDBR(S370Cpu cpu, ulong i) => BfpToFixed(cpu, i, S370BfpFormat.Long, true);

        /// <summary>CLFXBR (B39E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CLFXBR(S370Cpu cpu, ulong i) => BfpToFixed(cpu, i, S370BfpFormat.Extended, true);

        // ------------------------------------------------------------------ test data class

        /// <summary>TCEB (ED10).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void TCEB(S370Cpu cpu, ulong i) => BfpTestDataClass(cpu, i, S370BfpFormat.Short);

        /// <summary>TCDB (ED11).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void TCDB(S370Cpu cpu, ulong i) => BfpTestDataClass(cpu, i, S370BfpFormat.Long);

        /// <summary>TCXB (ED12).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void TCXB(S370Cpu cpu, ulong i) => BfpTestDataClass(cpu, i, S370BfpFormat.Extended);

        // ================================================================== shared code

        /// <summary>
        /// LFAS and SFASR (figures 9-21 and 9-22): keep the signaling flags, load the source,
        /// OR the signaling flags into the new flags, and take a simulated-IEEE-exception trap
        /// when a signaling flag meets a source mask bit.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="source">The new FPC contents.</param>
        /// <param name="signalingBits">Which bits of FPC byte 1 count as signaling flags.</param>
        private static void LoadAndSignal(S370Cpu cpu, uint source, uint signalingBits)
        {
            if (!S370BinaryFloat.FpcValid(source))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            uint signaling = (cpu.Registers.State.FPC >> 16) & signalingBits;
            uint fpc = source | (signaling << 16);
            cpu.Registers.State.FPC = fpc;
            uint enabled = signaling & (source >> 24);
            if (enabled == 0) return;

            // DXC for the simulated trap: the first enabled exception, with bits 6-7 one; for
            // overflow and underflow bit 4 (w) copies the signaling inexact flag.
            byte w = (byte)(signaling & 0x08);
            byte dxc;
            if ((enabled & 0x80) != 0) dxc = 0x83;
            else if ((enabled & 0x40) != 0) dxc = 0x43;
            else if ((enabled & 0x20) != 0) dxc = (byte)(0x23 | w);
            else if ((enabled & 0x10) != 0) dxc = (byte)(0x13 | w);
            else if ((enabled & 0x08) != 0) dxc = 0x0B;
            else dxc = 0x07;
            cpu.DataException(dxc);
        }

        /// <summary>What a BFP sign load does to the sign.</summary>
        private enum BfpSignOp
        {
            /// <summary>LOAD AND TEST: unchanged; an SNaN is invalid.</summary>
            Test,

            /// <summary>LOAD COMPLEMENT: inverted.</summary>
            Complement,

            /// <summary>LOAD NEGATIVE: made one.</summary>
            Negative,

            /// <summary>LOAD POSITIVE: made zero.</summary>
            Positive,
        }

        /// <summary>The two-operand BFP operations with one shared register form.</summary>
        private enum BfpOp
        {
            /// <summary>ADD.</summary>
            Add,

            /// <summary>SUBTRACT.</summary>
            Subtract,

            /// <summary>MULTIPLY (same format).</summary>
            Multiply,

            /// <summary>DIVIDE.</summary>
            Divide,

            /// <summary>SQUARE ROOT (second operand only).</summary>
            SquareRoot,
        }

        /// <summary>
        /// LPxBR, LNxBR, LTxBR, LCxBR (page 19-31 to 19-35). The condition code follows the result.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Format.</param>
        /// <param name="op">The sign operation.</param>
        private static void BfpSign(S370Cpu cpu, ulong i, S370BfpFormat f, BfpSignOp op)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (f == S370BfpFormat.Extended && (!BfpPair(cpu, r1) || !BfpPair(cpu, r2))) return;
            UInt128 v = BfpGet(cpu, r2, f);
            UInt128 sign = S370BinaryFloat.SignBit(f);
            S370BfpStatus st = default;
            switch (op)
            {
                case BfpSignOp.Complement: v ^= sign; break;
                case BfpSignOp.Negative: v |= sign; break;
                case BfpSignOp.Positive: v &= ~sign; break;
                default:
                    v = S370BinaryFloat.LoadAndTest(v, f, cpu.Registers.State.FPC, ref st);
                    if (BfpSuppressed(cpu, st)) return;
                    break;
            }

            BfpSet(cpu, r1, f, v);
            cpu.Registers.ConditionCode = S370BinaryFloat.ResultCode(v, f);
            BfpFinish(cpu, st);
        }

        /// <summary>LOAD LENGTHENED, register or storage source (CC unchanged).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="rx">RXE form.</param>
        /// <param name="from">Source format.</param>
        /// <param name="to">Target format.</param>
        private static void BfpLengthen(S370Cpu cpu, ulong i, bool rx, S370BfpFormat from, S370BfpFormat to)
        {
            int r1 = rx ? S370Fields.R1(i) : S370Fields.RreR1(i);
            if (to == S370BfpFormat.Extended && !BfpPair(cpu, r1)) return;
            if (!BfpSecond(cpu, i, rx, from, out UInt128 b)) return;
            S370BfpStatus st = default;
            UInt128 v = S370BinaryFloat.Lengthen(b, from, to, cpu.Registers.State.FPC, ref st);
            if (BfpSuppressed(cpu, st)) return;
            BfpSet(cpu, r1, to, v);
            BfpFinish(cpu, st);
        }

        /// <summary>LOAD ROUNDED (RRF-e, M3 rounding, M4 bit 1 = XxC; CC unchanged).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="from">Source format.</param>
        /// <param name="to">Target format.</param>
        private static void BfpRound(S370Cpu cpu, ulong i, S370BfpFormat from, S370BfpFormat to)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (from == S370BfpFormat.Extended && (!BfpPair(cpu, r1) || !BfpPair(cpu, r2))) return;
            uint fpc = cpu.Registers.State.FPC;
            if (!BfpModifier(cpu, S370Fields.RrfR3(i), fpc, out S370BfpRounding mode)) return;
            S370BfpStatus st = default;
            UInt128 v = S370BinaryFloat.Round(BfpGet(cpu, r2, from), from, to, mode, Xxc(i), fpc, ref st);
            if (BfpSuppressed(cpu, st)) return;
            BfpSet(cpu, r1, st.ScaledInSourceFormat ? from : to, v);
            BfpFinish(cpu, st);
        }

        /// <summary>COMPARE and COMPARE AND SIGNAL, register or storage second operand.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="rx">RXE form.</param>
        /// <param name="f">Format.</param>
        /// <param name="signal">COMPARE AND SIGNAL.</param>
        private static void BfpCompare(S370Cpu cpu, ulong i, bool rx, S370BfpFormat f, bool signal)
        {
            int r1 = rx ? S370Fields.R1(i) : S370Fields.RreR1(i);
            if (f == S370BfpFormat.Extended && (!BfpPair(cpu, r1) || !BfpPair(cpu, S370Fields.RreR2(i)))) return;
            if (!BfpSecond(cpu, i, rx, f, out UInt128 b)) return;
            S370BfpStatus st = default;
            int cc = S370BinaryFloat.Compare(BfpGet(cpu, r1, f), b, f, signal, cpu.Registers.State.FPC, ref st);
            if (BfpSuppressed(cpu, st)) return;
            cpu.Registers.ConditionCode = cc;
            BfpFinish(cpu, st);
        }

        /// <summary>
        /// ADD, SUBTRACT (CC from the result), MULTIPLY, DIVIDE, SQUARE ROOT (CC unchanged),
        /// register or storage second operand, result into R1 in the same format.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="rx">RXE form.</param>
        /// <param name="f">Format.</param>
        /// <param name="op">The operation.</param>
        private static void BfpArith(S370Cpu cpu, ulong i, bool rx, S370BfpFormat f, BfpOp op)
        {
            int r1 = rx ? S370Fields.R1(i) : S370Fields.RreR1(i);
            if (f == S370BfpFormat.Extended && (!BfpPair(cpu, r1) || !BfpPair(cpu, S370Fields.RreR2(i)))) return;
            if (!BfpSecond(cpu, i, rx, f, out UInt128 b)) return;
            uint fpc = cpu.Registers.State.FPC;
            S370BfpStatus st = default;
            UInt128 v;
            switch (op)
            {
                case BfpOp.Add: v = S370BinaryFloat.Add(BfpGet(cpu, r1, f), b, f, false, fpc, ref st); break;
                case BfpOp.Subtract: v = S370BinaryFloat.Add(BfpGet(cpu, r1, f), b, f, true, fpc, ref st); break;
                case BfpOp.Multiply: v = S370BinaryFloat.Multiply(BfpGet(cpu, r1, f), b, f, f, fpc, ref st); break;
                case BfpOp.Divide: v = S370BinaryFloat.Divide(BfpGet(cpu, r1, f), b, f, fpc, ref st); break;
                default: v = S370BinaryFloat.SquareRoot(b, f, fpc, ref st); break;
            }

            if (BfpSuppressed(cpu, st)) return;
            BfpSet(cpu, r1, f, v);
            if (op == BfpOp.Add || op == BfpOp.Subtract) cpu.Registers.ConditionCode = S370BinaryFloat.ResultCode(v, f);
            BfpFinish(cpu, st);
        }

        /// <summary>MDEB(R), MXDB(R): the product in the next longer format, exact.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="rx">RXE form.</param>
        /// <param name="f">Operand format.</param>
        /// <param name="target">Product format.</param>
        private static void BfpMultiplyLonger(S370Cpu cpu, ulong i, bool rx, S370BfpFormat f, S370BfpFormat target)
        {
            int r1 = rx ? S370Fields.R1(i) : S370Fields.RreR1(i);
            if (target == S370BfpFormat.Extended && !BfpPair(cpu, r1)) return;
            if (!BfpSecond(cpu, i, rx, f, out UInt128 b)) return;
            S370BfpStatus st = default;
            UInt128 v = S370BinaryFloat.Multiply(BfpGet(cpu, r1, f), b, f, target, cpu.Registers.State.FPC, ref st);
            if (BfpSuppressed(cpu, st)) return;
            BfpSet(cpu, r1, target, v);
            BfpFinish(cpu, st);
        }

        /// <summary>MULTIPLY AND ADD / SUBTRACT (RRD or RXF): op1 = op3 x op2 +/- op1.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="rx">RXF form.</param>
        /// <param name="f">Format.</param>
        /// <param name="subtract">MULTIPLY AND SUBTRACT.</param>
        private static void BfpMultiplyAdd(S370Cpu cpu, ulong i, bool rx, S370BfpFormat f, bool subtract)
        {
            int r1 = rx ? S370Fields.Bits32To35(i) : S370Fields.RrfR3(i);
            int r3 = rx ? S370Fields.R1(i) : S370Fields.RreR1(i);
            UInt128 b;
            if (rx)
            {
                if (!BfpFetch(cpu, i, f, out b)) return;
            }
            else
            {
                b = BfpGet(cpu, S370Fields.RreR2(i), f);
            }

            S370BfpStatus st = default;
            UInt128 v = S370BinaryFloat.MultiplyAdd(BfpGet(cpu, r1, f), BfpGet(cpu, r3, f), b, f, subtract, cpu.Registers.State.FPC, ref st);
            if (BfpSuppressed(cpu, st)) return;
            BfpSet(cpu, r1, f, v);
            BfpFinish(cpu, st);
        }

        /// <summary>LOAD FP INTEGER (RRF-e, M3 rounding, M4 XxC; CC unchanged).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Format.</param>
        private static void BfpLoadInteger(S370Cpu cpu, ulong i, S370BfpFormat f)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (f == S370BfpFormat.Extended && (!BfpPair(cpu, r1) || !BfpPair(cpu, r2))) return;
            uint fpc = cpu.Registers.State.FPC;
            if (!BfpModifier(cpu, S370Fields.RrfR3(i), fpc, out S370BfpRounding mode)) return;
            S370BfpStatus st = default;
            UInt128 v = S370BinaryFloat.LoadInteger(BfpGet(cpu, r2, f), f, mode, Xxc(i), fpc, ref st);
            if (BfpSuppressed(cpu, st)) return;
            BfpSet(cpu, r1, f, v);
            BfpFinish(cpu, st);
        }

        /// <summary>
        /// DIVIDE TO INTEGER (RRF-b): R1 dividend and remainder, R2 divisor, R3 quotient; the
        /// three must differ, else a specification exception. M4 is the final-quotient rounding.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Format.</param>
        private static void BfpDivideToInteger(S370Cpu cpu, ulong i, S370BfpFormat f)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            int r3 = S370Fields.RrfR3(i);
            if (r1 == r2 || r1 == r3 || r2 == r3)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            uint fpc = cpu.Registers.State.FPC;
            if (!BfpModifier(cpu, (int)(i >> 24) & 0xF, fpc, out S370BfpRounding mode)) return;
            S370BfpStatus st = default;
            int cc = S370BinaryFloat.DivideToInteger(BfpGet(cpu, r1, f), BfpGet(cpu, r2, f), f, mode, fpc, ref st, out UInt128 rem, out UInt128 quo);
            if (BfpSuppressed(cpu, st)) return;
            BfpSet(cpu, r1, f, rem);
            BfpSet(cpu, r3, f, quo);
            cpu.Registers.ConditionCode = cc;
            BfpFinish(cpu, st);
        }

        /// <summary>CONVERT FROM FIXED / FROM LOGICAL: general register R2 bits 32-63 to BFP R1.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Target format.</param>
        /// <param name="logical">Unsigned source.</param>
        private static void BfpFromFixed(S370Cpu cpu, ulong i, S370BfpFormat f, bool logical)
        {
            int r1 = S370Fields.RreR1(i);
            if (f == S370BfpFormat.Extended && !BfpPair(cpu, r1)) return;
            uint fpc = cpu.Registers.State.FPC;
            if (!BfpModifier(cpu, S370Fields.RrfR3(i), fpc, out S370BfpRounding mode)) return;
            uint g = cpu.Registers.GetGeneral(S370Fields.RreR2(i));
            bool negative = !logical && (int)g < 0;
            ulong magnitude = negative ? (ulong)(-(long)(int)g) : g;
            S370BfpStatus st = default;
            UInt128 v = S370BinaryFloat.FromInteger(magnitude, negative, f, mode, Xxc(i), fpc, ref st);
            BfpSet(cpu, r1, f, v);
            BfpFinish(cpu, st);
        }

        /// <summary>CONVERT TO FIXED / TO LOGICAL: BFP R2 to bits 32-63 of general register R1.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Source format.</param>
        /// <param name="logical">Unsigned result.</param>
        private static void BfpToFixed(S370Cpu cpu, ulong i, S370BfpFormat f, bool logical)
        {
            int r2 = S370Fields.RreR2(i);
            if (f == S370BfpFormat.Extended && !BfpPair(cpu, r2)) return;
            uint fpc = cpu.Registers.State.FPC;
            if (!BfpModifier(cpu, S370Fields.RrfR3(i), fpc, out S370BfpRounding mode)) return;
            S370BfpStatus st = default;
            int cc = S370BinaryFloat.ToFixed(BfpGet(cpu, r2, f), f, 32, logical, mode, Xxc(i), fpc, ref st, out ulong value);
            if (BfpSuppressed(cpu, st)) return;
            cpu.Registers.SetGeneral(S370Fields.RreR1(i), (uint)value);
            cpu.Registers.ConditionCode = cc;
            BfpFinish(cpu, st);
        }

        /// <summary>TEST DATA CLASS (RXE): the operand address selects the class bits.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Format.</param>
        private static void BfpTestDataClass(S370Cpu cpu, ulong i, S370BfpFormat f)
        {
            int r1 = S370Fields.R1(i);
            if (f == S370BfpFormat.Extended && !BfpPair(cpu, r1)) return;
            cpu.Registers.ConditionCode = S370BinaryFloat.TestDataClass(BfpGet(cpu, r1, f), f, cpu.AddressRX(i));
        }

        /// <summary>THDER, THDR: BFP R2 to long HFP R1.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Source format.</param>
        private static void BfpToHex(S370Cpu cpu, ulong i, S370BfpFormat f)
        {
            int cc = S370BinaryFloat.ToHex(BfpGet(cpu, S370Fields.RreR2(i), f), f, out ulong hfp);
            cpu.Registers.SetFloating(S370Fields.RreR1(i), hfp);
            cpu.Registers.ConditionCode = cc;
        }

        /// <summary>
        /// TBEDR, TBDR: long HFP R2 to BFP R1. M3: 0 and 5 toward 0, 1 nearest with ties away,
        /// 3 prepare for shorter precision, 4 nearest with ties to even, 6 toward plus, 7 toward
        /// minus; 2 and 8-15 are a specification exception (page 9-28).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Target format.</param>
        private static void HexToBfp(S370Cpu cpu, ulong i, S370BfpFormat f)
        {
            int m3 = S370Fields.RrfR3(i);
            if (!S370BinaryFloat.ModifierRounding(m3 == 0 ? 5 : m3, 0, out S370BfpRounding mode))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            int cc = S370BinaryFloat.FromHex(cpu.Registers.GetFloating(S370Fields.RreR2(i)), f, mode, out UInt128 v);
            BfpSet(cpu, S370Fields.RreR1(i), f, v);
            cpu.Registers.ConditionCode = cc;
        }

        /// <summary>The XxC bit: bit 1 of the M4 field (instruction bit 21).</summary>
        /// <param name="i">The instruction.</param>
        /// <returns>True when IEEE inexact is suppressed.</returns>
        private static bool Xxc(ulong i) => ((i >> 24) & 0x4) != 0;

        /// <summary>A rounding modifier (M3 or M4); an invalid one is a specification exception.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="m">The modifier.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="mode">The method.</param>
        /// <returns>False after the exception.</returns>
        private static bool BfpModifier(S370Cpu cpu, int m, uint fpc, out S370BfpRounding mode)
        {
            if (S370BinaryFloat.ModifierRounding(m, fpc, out mode)) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }

        /// <summary>An extended operand must name a register pair (0, 1, 4, 5, 8, 9, 12, 13), else a specification exception.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r">The register number.</param>
        /// <returns>True when valid.</returns>
        private static bool BfpPair(S370Cpu cpu, int r)
        {
            if ((r & 2) == 0) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }

        /// <summary>The second operand: register R2 (RRE) or storage (RXE), short or long.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="rx">RXE form.</param>
        /// <param name="f">Format.</param>
        /// <param name="value">The operand.</param>
        /// <returns>False after an access exception.</returns>
        private static bool BfpSecond(S370Cpu cpu, ulong i, bool rx, S370BfpFormat f, out UInt128 value)
        {
            if (!rx)
            {
                value = BfpGet(cpu, S370Fields.RreR2(i), f);
                return true;
            }

            return BfpFetch(cpu, i, f, out value);
        }

        /// <summary>A short or long BFP storage operand at the RXE/RXF address, any alignment.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="f">Short or long.</param>
        /// <param name="value">The operand.</param>
        /// <returns>False after an access exception.</returns>
        private static bool BfpFetch(S370Cpu cpu, ulong i, S370BfpFormat f, out UInt128 value)
        {
            if (f == S370BfpFormat.Short)
            {
                bool ok = FetchAnyShort(cpu, i, out uint w);
                value = w;
                return ok;
            }

            bool okLong = FetchAnyLong(cpu, i, out ulong d);
            value = d;
            return okLong;
        }

        /// <summary>A BFP operand from floating-point register <paramref name="r"/> (and r + 2 for extended).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r">Register number.</param>
        /// <param name="f">Format: short is the left half of the register.</param>
        /// <returns>The raw operand, right-aligned.</returns>
        private static UInt128 BfpGet(S370Cpu cpu, int r, S370BfpFormat f)
        {
            S370Registers regs = cpu.Registers;
            if (f == S370BfpFormat.Short) return (uint)(regs.GetFloating(r) >> 32);
            if (f == S370BfpFormat.Long) return regs.GetFloating(r);
            return ((UInt128)regs.GetFloating(r) << 64) | regs.GetFloating(r + 2);
        }

        /// <summary>Store a BFP result; a short result keeps the right half of the register.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r">Register number.</param>
        /// <param name="f">Format.</param>
        /// <param name="v">The raw result.</param>
        private static void BfpSet(S370Cpu cpu, int r, S370BfpFormat f, UInt128 v)
        {
            S370Registers regs = cpu.Registers;
            if (f == S370BfpFormat.Short)
            {
                regs.SetFloating(r, ((ulong)(uint)v << 32) | (regs.GetFloating(r) & 0xFFFFFFFFul));
                return;
            }

            if (f == S370BfpFormat.Long)
            {
                regs.SetFloating(r, (ulong)v);
                return;
            }

            regs.SetFloating(r, (ulong)(v >> 64));
            regs.SetFloating(r + 2, (ulong)v);
        }

        /// <summary>A suppressing IEEE trap (invalid, division by zero): take the data exception.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="st">The status.</param>
        /// <returns>True when the instruction is suppressed.</returns>
        private static bool BfpSuppressed(S370Cpu cpu, in S370BfpStatus st)
        {
            if (!st.Suppress) return false;
            cpu.DataException(st.Dxc);
            return true;
        }

        /// <summary>After the result is stored: set the non-trap flags, then take a completing trap.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="st">The status.</param>
        private static void BfpFinish(S370Cpu cpu, in S370BfpStatus st)
        {
            if (st.Flags != 0) cpu.Registers.State.FPC |= (uint)st.Flags << 16;
            if (st.Dxc != 0) cpu.DataException(st.Dxc);
        }
    }
}
