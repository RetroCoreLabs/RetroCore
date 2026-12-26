// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Comprehensive tests for MOVES instruction — Move Address Space.
    ///
    /// ALL tests work by laying out real instruction sequences in memory
    /// and executing them sequentially through the CPU — no PC resets,
    /// no direct SFC/DFC writes. The pattern is always:
    ///
    ///   1. MOVEC to set SFC/DFC (via real CPU execution)
    ///   2. Real memory read/write instructions (NOP, MOVE, ADD, etc.)
    ///   3. MOVES — verify it uses the correct FC value
    ///
    /// Uses FunctionCodeTrackingBus to verify the EXACT FC value seen during MOVES access.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class MovesComprehensiveTests
    {
        private FunctionCodeTrackingBus _bus = null!;
        private MC68KCpu _cpu = null!;

        // Memory layout:
        // 0x000000-0x0003FF: Exception vectors
        // 0x001000-0x001FFF: Code area (instruction streams)
        // 0x002000-0x002FFF: Data area (for memory read/write between MOVEC and MOVES)
        // 0x008000-0x008FFF: MOVES target area (data read by MOVES)
        // 0x009000-0x009FFF: MOVES target area (data written by MOVES)
        // 0x00F000-0x00FFFC: Stack area

        private const uint CODE_BASE = 0x00001000;
        private const uint DATA_AREA = 0x00002000;
        private const uint MOVES_READ_AREA = 0x00008000;
        private const uint MOVES_WRITE_AREA = 0x00009000;
        private const uint STACK_TOP = 0x00010000;

        private const uint PrivViolationVector = 0x00003000;

        [SetUp]
        public void SetUp()
        {
            _bus = new FunctionCodeTrackingBus();

            // Reset vectors
            _bus.WriteLong(0x000000, STACK_TOP);    // Initial SSP
            _bus.WriteLong(0x000004, CODE_BASE);    // Initial PC

            // Exception vectors
            _bus.WriteLong(0x000010, 0x00004000);       // Vector 4: Illegal Instruction
            _bus.WriteLong(0x000020, PrivViolationVector); // Vector 8: Privilege Violation

            _cpu = new MC68KCpu(_bus, CpuLevel.M68010);
            _cpu.Reset();

            // Give the bus access to CpuState for FC tracking
            _bus.CpuRef = _cpu;
        }

        /// <summary>
        /// Write a word into the instruction stream at the given offset from CODE_BASE.
        /// Returns the next offset (for chaining).
        /// </summary>
        private uint Emit(uint offset, ushort word)
        {
            _bus.WriteWord(CODE_BASE + offset, word);
            return offset + 2;
        }

        /// <summary>
        /// Emit a 2-word instruction (opcode + extension).
        /// </summary>
        private uint Emit(uint offset, ushort opcode, ushort ext1)
        {
            offset = Emit(offset, opcode);
            offset = Emit(offset, ext1);
            return offset;
        }

        /// <summary>
        /// Emit a 3-word instruction (opcode + ext1 + ext2).
        /// </summary>
        private uint Emit(uint offset, ushort opcode, ushort ext1, ushort ext2)
        {
            offset = Emit(offset, opcode);
            offset = Emit(offset, ext1);
            offset = Emit(offset, ext2);
            return offset;
        }

        /// <summary>
        /// Execute the next instruction at the current PC.
        /// </summary>
        private int Step()
        {
            return _cpu.ExecuteOneSafe();
        }

        /// <summary>
        /// Execute N instructions sequentially.
        /// </summary>
        private void StepN(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _cpu.ExecuteOneSafe();
            }
        }

        /// <summary>
        /// MOVEC extension word: register << 12 | control register code
        /// </summary>
        private static ushort MovecExt(int regNum, int crCode, bool isAddrReg = false)
        {
            int adBit = isAddrReg ? 0x8000 : 0;
            return (ushort)(adBit | (regNum << 12) | (crCode & 0xFFF));
        }

        /// <summary>
        /// MOVES extension word: A/D bit 15, reg bits 14:12, direction bit 11
        /// direction: 0 = ea→Rn (read), 1 = Rn→ea (write)
        /// </summary>
        private static ushort MovesExt(int regNum, bool isAddrReg, bool toEA)
        {
            int adBit = isAddrReg ? 0x8000 : 0;
            int dirBit = toEA ? 0x0800 : 0;
            return (ushort)(adBit | (regNum << 12) | dirBit);
        }

        // ================================================================
        // Emit helpers for common instruction patterns
        // ================================================================

        /// <summary>Emit: MOVEQ #imm,Dn — load immediate byte into Dn (sign-extended to 32)</summary>
        private uint EmitMOVEQ(uint off, int dn, byte imm)
        {
            // MOVEQ: 0111 Dn00 dddddddd
            ushort opcode = (ushort)(0x7000 | (dn << 9) | imm);
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVEC Dn,SFC (CR code 0x000)</summary>
        private uint EmitMOVEC_Dn_SFC(uint off, int dn)
        {
            return Emit(off, 0x4E7B, MovecExt(dn, 0x000));
        }

        /// <summary>Emit: MOVEC Dn,DFC (CR code 0x001)</summary>
        private uint EmitMOVEC_Dn_DFC(uint off, int dn)
        {
            return Emit(off, 0x4E7B, MovecExt(dn, 0x001));
        }

        /// <summary>Emit: NOP (0x4E71)</summary>
        private uint EmitNOP(uint off)
        {
            return Emit(off, 0x4E71);
        }

        /// <summary>Emit: MOVE.L Ds,Dd</summary>
        private uint EmitMOVE_L_Dn_Dn(uint off, int src, int dst)
        {
            // MOVE.L Ds,Dd: 0010 Dd00 0000 0Sss
            ushort opcode = (ushort)(0x2000 | (dst << 9) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: ADD.L Ds,Dd (Dd = Dd + Ds)</summary>
        private uint EmitADD_L_Dn_Dn(uint off, int src, int dst)
        {
            // ADD.L Ds,Dd: 1101 Dd01 0000 0Sss
            ushort opcode = (ushort)(0xD080 | (dst << 9) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: SUB.L Ds,Dd (Dd = Dd - Ds)</summary>
        private uint EmitSUB_L_Dn_Dn(uint off, int src, int dst)
        {
            // SUB.L Ds,Dd: 1001 Dd01 0000 0Sss
            ushort opcode = (ushort)(0x9080 | (dst << 9) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: AND.L Ds,Dd</summary>
        private uint EmitAND_L_Dn_Dn(uint off, int src, int dst)
        {
            // AND.L Ds,Dd: 1100 Dd01 0000 0Sss
            ushort opcode = (ushort)(0xC080 | (dst << 9) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: OR.L Ds,Dd</summary>
        private uint EmitOR_L_Dn_Dn(uint off, int src, int dst)
        {
            // OR.L Ds,Dd: 1000 Dd01 0000 0Sss
            ushort opcode = (ushort)(0x8080 | (dst << 9) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: CLR.L Dn</summary>
        private uint EmitCLR_L_Dn(uint off, int dn)
        {
            // CLR.L Dn: 0100 0010 1000 0Rrr
            return Emit(off, (ushort)(0x4280 | dn));
        }

        /// <summary>Emit: TST.L Dn</summary>
        private uint EmitTST_L_Dn(uint off, int dn)
        {
            // TST.L Dn: 0100 1010 1000 0Rrr
            return Emit(off, (ushort)(0x4A80 | dn));
        }

        /// <summary>Emit: NEG.L Dn</summary>
        private uint EmitNEG_L_Dn(uint off, int dn)
        {
            return Emit(off, (ushort)(0x4480 | dn));
        }

        /// <summary>Emit: NOT.L Dn</summary>
        private uint EmitNOT_L_Dn(uint off, int dn)
        {
            return Emit(off, (ushort)(0x4680 | dn));
        }

        /// <summary>Emit: SWAP Dn</summary>
        private uint EmitSWAP(uint off, int dn)
        {
            return Emit(off, (ushort)(0x4840 | dn));
        }

        /// <summary>Emit: MOVE.W Ds,(An) — word write to memory via An</summary>
        private uint EmitMOVE_W_Dn_AnInd(uint off, int src, int an)
        {
            // MOVE.W Ds,(An): 0011 An01 0000 0Sss
            ushort opcode = (ushort)(0x3080 | (an << 9) | 0x0000 | src);
            // Actually: MOVE.W is 0011, dest mode=010 (indirect), dest reg=An
            // 0011 DDD MMM sss rrr — dest DD=An, MM=010(indirect)
            opcode = (ushort)(0x3000 | (an << 9) | (2 << 6) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVE.W (An),Dd — word read from memory via An</summary>
        private uint EmitMOVE_W_AnInd_Dn(uint off, int an, int dst)
        {
            // MOVE.W (An),Dd: 0011 Dd00 0001 0Rrr — src mode=010(indirect) reg=An
            ushort opcode = (ushort)(0x3000 | (dst << 9) | (an << 0) | (2 << 3));
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVE.L Ds,(An) — long write to memory via An</summary>
        private uint EmitMOVE_L_Dn_AnInd(uint off, int src, int an)
        {
            // MOVE.L Ds,(An): 0010 An01 0000 0Sss — dest mode=010(indirect)
            ushort opcode = (ushort)(0x2000 | (an << 9) | (2 << 6) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVE.L (An),Dd — long read from memory via An</summary>
        private uint EmitMOVE_L_AnInd_Dn(uint off, int an, int dst)
        {
            // MOVE.L (An),Dd: 0010 Dd00 0001 0Rrr — src mode=010(indirect) reg=An
            ushort opcode = (ushort)(0x2000 | (dst << 9) | (an << 0) | (2 << 3));
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVE.B Ds,(An) — byte write to memory via An</summary>
        private uint EmitMOVE_B_Dn_AnInd(uint off, int src, int an)
        {
            // MOVE.B Ds,(An): 0001 An01 0000 0Sss — dest mode=010(indirect)
            ushort opcode = (ushort)(0x1000 | (an << 9) | (2 << 6) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVE.B (An),Dd — byte read from memory via An</summary>
        private uint EmitMOVE_B_AnInd_Dn(uint off, int an, int dst)
        {
            ushort opcode = (ushort)(0x1000 | (dst << 9) | (an << 0) | (2 << 3));
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVE.W (d16,An),Dd — displacement read</summary>
        private uint EmitMOVE_W_d16An_Dn(uint off, int an, int dst, short disp)
        {
            // MOVE.W (d16,An),Dd — src mode=101(disp), reg=An
            ushort opcode = (ushort)(0x3000 | (dst << 9) | (an << 0) | (5 << 3));
            return Emit(off, opcode, (ushort)disp);
        }

        /// <summary>Emit: MOVE.W Ds,(An)+ — post-increment write</summary>
        private uint EmitMOVE_W_Dn_AnPostInc(uint off, int src, int an)
        {
            // MOVE.W Ds,(An)+: dest mode=011(postinc), reg=An
            ushort opcode = (ushort)(0x3000 | (an << 9) | (3 << 6) | src);
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVE.W -(An),Dd — pre-decrement read</summary>
        private uint EmitMOVE_W_PreDecAn_Dn(uint off, int an, int dst)
        {
            // MOVE.W -(An),Dd — src mode=100(predec), reg=An
            ushort opcode = (ushort)(0x3000 | (dst << 9) | (an << 0) | (4 << 3));
            return Emit(off, opcode);
        }

        /// <summary>Emit: LSL.L #count,Dn</summary>
        private uint EmitLSL_L_Imm(uint off, int count, int dn)
        {
            // LSL.L #count,Dn: 1110 ccc1 1000 1Rrr
            ushort opcode = (ushort)(0xE188 | ((count & 7) << 9) | dn);
            return Emit(off, opcode);
        }

        /// <summary>Emit: LSR.L #count,Dn</summary>
        private uint EmitLSR_L_Imm(uint off, int count, int dn)
        {
            // LSR.L #count,Dn: 1110 ccc0 1000 1Rrr
            ushort opcode = (ushort)(0xE088 | ((count & 7) << 9) | dn);
            return Emit(off, opcode);
        }

        /// <summary>Emit: MOVES.W (An),Dd — MOVES word read (ea→Rn)</summary>
        private uint EmitMOVES_W_Read_AnInd_Dn(uint off, int an, int dn)
        {
            // MOVES.W: opcode 0x0E40 + EA(mode=010, reg=An)
            ushort opcode = (ushort)(0x0E40 | (2 << 3) | an);
            ushort ext = MovesExt(dn, false, false); // Dn, read direction
            return Emit(off, opcode, ext);
        }

        /// <summary>Emit: MOVES.W Ds,(An) — MOVES word write (Rn→ea)</summary>
        private uint EmitMOVES_W_Write_Dn_AnInd(uint off, int dn, int an)
        {
            ushort opcode = (ushort)(0x0E40 | (2 << 3) | an);
            ushort ext = MovesExt(dn, false, true); // Dn, write direction
            return Emit(off, opcode, ext);
        }

        /// <summary>Emit: MOVES.B (An),Dd — MOVES byte read</summary>
        private uint EmitMOVES_B_Read_AnInd_Dn(uint off, int an, int dn)
        {
            ushort opcode = (ushort)(0x0E00 | (2 << 3) | an);
            ushort ext = MovesExt(dn, false, false);
            return Emit(off, opcode, ext);
        }

        /// <summary>Emit: MOVES.B Ds,(An) — MOVES byte write</summary>
        private uint EmitMOVES_B_Write_Dn_AnInd(uint off, int dn, int an)
        {
            ushort opcode = (ushort)(0x0E00 | (2 << 3) | an);
            ushort ext = MovesExt(dn, false, true);
            return Emit(off, opcode, ext);
        }

        /// <summary>Emit: MOVES.L (An),Dd — MOVES long read</summary>
        private uint EmitMOVES_L_Read_AnInd_Dn(uint off, int an, int dn)
        {
            ushort opcode = (ushort)(0x0E80 | (2 << 3) | an);
            ushort ext = MovesExt(dn, false, false);
            return Emit(off, opcode, ext);
        }

        /// <summary>Emit: MOVES.L Ds,(An) — MOVES long write</summary>
        private uint EmitMOVES_L_Write_Dn_AnInd(uint off, int dn, int an)
        {
            ushort opcode = (ushort)(0x0E80 | (2 << 3) | an);
            ushort ext = MovesExt(dn, false, true);
            return Emit(off, opcode, ext);
        }

        // ================================================================
        // CORE: MOVEC → memory read/write → MOVES sequences
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVES_Read_After_MOVEC_SFC_And_NOPs()
        {
            // Program: MOVEQ #5,D0 / MOVEC D0,SFC / NOP / NOP / NOP / MOVES.W (A0),D1
            _bus.WriteWord(MOVES_READ_AREA, 0x1234);
            _cpu.State.A0 = MOVES_READ_AREA;

            uint off = 0;
            off = EmitMOVEQ(off, 0, 5);             // MOVEQ #5,D0
            off = EmitMOVEC_Dn_SFC(off, 0);         // MOVEC D0,SFC
            off = EmitNOP(off);                      // NOP
            off = EmitNOP(off);                      // NOP
            off = EmitNOP(off);                      // NOP
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 1); // MOVES.W (A0),D1

            _cpu.State.PC = CODE_BASE;
            StepN(5); // MOVEQ, MOVEC, NOP, NOP, NOP

            _bus.ClearTracking();
            Step(); // MOVES

            Assert.That(_cpu.State.D1 & 0xFFFF, Is.EqualTo(0x1234u));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(5),
                "MOVES read must use SFC=5 set by MOVEC after 3 NOPs");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Write_After_MOVEC_DFC_And_NOPs()
        {
            _cpu.State.A1 = MOVES_WRITE_AREA;

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);             // MOVEQ #3,D0
            off = EmitMOVEC_Dn_DFC(off, 0);         // MOVEC D0,DFC
            off = EmitNOP(off);
            off = EmitNOP(off);
            off = EmitMOVEQ(off, 2, 0xAB);          // MOVEQ #$AB,D2 (= 0xFFFFFFAB sign-ext)
            off = EmitMOVES_B_Write_Dn_AnInd(off, 2, 1); // MOVES.B D2,(A1)

            _cpu.State.PC = CODE_BASE;
            StepN(4); // MOVEQ, MOVEC, NOP, NOP

            _bus.ClearTracking();
            StepN(2); // MOVEQ, MOVES

            Assert.That(_bus.Memory[MOVES_WRITE_AREA], Is.EqualTo(0xAB));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3),
                "MOVES write must use DFC=3 set by MOVEC after NOPs");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Read_After_MOVEC_And_Memory_ReadWrite()
        {
            // Pattern: MOVEC sets SFC=3, then real memory reads and writes happen,
            // then MOVES must still see SFC=3.

            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A2 = DATA_AREA;         // for memory read/write
            _cpu.State.A3 = DATA_AREA + 0x100; // another data address
            _bus.WriteWord(MOVES_READ_AREA, 0xCAFE);
            _bus.WriteWord(DATA_AREA + 0x100, 0xBEEF);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);                  // MOVEQ #3,D0
            off = EmitMOVEC_Dn_SFC(off, 0);              // MOVEC D0,SFC — SFC=3
            off = EmitMOVEQ(off, 1, 0x42);               // MOVEQ #$42,D1 — data to write
            off = EmitMOVE_W_Dn_AnInd(off, 1, 2);        // MOVE.W D1,(A2) — memory WRITE
            off = EmitMOVE_W_AnInd_Dn(off, 3, 2);        // MOVE.W (A3),D2 — memory READ
            off = EmitADD_L_Dn_Dn(off, 1, 2);            // ADD.L D1,D2
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 3);  // MOVES.W (A0),D3

            _cpu.State.PC = CODE_BASE;
            StepN(5); // MOVEQ, MOVEC, MOVEQ, MOVE write, MOVE read

            _bus.ClearTracking();
            Step(); // ADD
            Step(); // MOVES

            Assert.That(_cpu.State.D3 & 0xFFFF, Is.EqualTo(0xCAFEu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3),
                "MOVES read must use SFC=3 after intervening memory read/write");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Write_After_MOVEC_And_Memory_ReadWrite()
        {
            _cpu.State.A1 = MOVES_WRITE_AREA;
            _cpu.State.A2 = DATA_AREA;
            _cpu.State.A3 = DATA_AREA + 0x100;
            _bus.WriteLong(DATA_AREA + 0x100, 0xDEADBEEF);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 5);                   // MOVEQ #5,D0
            off = EmitMOVEC_Dn_DFC(off, 0);               // MOVEC D0,DFC — DFC=5
            off = EmitMOVEQ(off, 4, 0x77);                 // MOVEQ #$77,D4
            off = EmitMOVE_L_Dn_AnInd(off, 4, 2);         // MOVE.L D4,(A2) — long write
            off = EmitMOVE_L_AnInd_Dn(off, 3, 5);         // MOVE.L (A3),D5 — long read
            off = EmitSUB_L_Dn_Dn(off, 4, 5);             // SUB.L D4,D5
            off = EmitMOVEQ(off, 6, 0xFE);                // MOVEQ #$FE,D6 (=0xFFFFFFFE)
            off = EmitMOVES_W_Write_Dn_AnInd(off, 6, 1);  // MOVES.W D6,(A1)

            _cpu.State.PC = CODE_BASE;
            StepN(6); // MOVEQ, MOVEC, MOVEQ, MOVE.L write, MOVE.L read, SUB

            _bus.ClearTracking();
            StepN(2); // MOVEQ (load D6), MOVES

            Assert.That(_bus.ReadMemory16(MOVES_WRITE_AREA), Is.EqualTo((ushort)0xFFFE));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(5),
                "MOVES write must use DFC=5 after long memory read/write operations");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_SFC_And_DFC_Set_Independently_Via_MOVEC()
        {
            // Set SFC=5 and DFC=3 using two separate MOVEC instructions,
            // then do memory activity, then verify MOVES read uses SFC and write uses DFC.
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A1 = MOVES_WRITE_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0xAAAA);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 5);                     // MOVEQ #5,D0
            off = EmitMOVEC_Dn_SFC(off, 0);                 // MOVEC D0,SFC — SFC=5
            off = EmitMOVEQ(off, 0, 3);                     // MOVEQ #3,D0
            off = EmitMOVEC_Dn_DFC(off, 0);                 // MOVEC D0,DFC — DFC=3
            off = EmitNOP(off);                              // NOP
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 1);     // MOVES.W (A0),D1 — read via SFC
            off = EmitMOVES_W_Write_Dn_AnInd(off, 1, 1);    // MOVES.W D1,(A1) — write via DFC

            _cpu.State.PC = CODE_BASE;
            StepN(4); // MOVEQ, MOVEC SFC, MOVEQ, MOVEC DFC
            Step(); // NOP

            _bus.ClearTracking();
            Step(); // MOVES read

            Assert.That(_cpu.State.D1 & 0xFFFF, Is.EqualTo(0xAAAAu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(5),
                "MOVES read must use SFC=5 (not DFC=3)");

            _bus.ClearTracking();
            Step(); // MOVES write

            Assert.That(_bus.ReadMemory16(MOVES_WRITE_AREA), Is.EqualTo((ushort)0xAAAA));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3),
                "MOVES write must use DFC=3 (not SFC=5)");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_After_MOVEC_With_ByteWordLong_Memory_ReadWrite()
        {
            // MOVEC sets SFC=7, then byte write, word write, long write,
            // byte read, word read, long read, then MOVES.
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A2 = DATA_AREA;
            _cpu.State.A3 = DATA_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0xFACE);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 7);                  // MOVEQ #7,D0
            off = EmitMOVEC_Dn_SFC(off, 0);              // MOVEC D0,SFC
            off = EmitMOVEQ(off, 1, 0x55);               // MOVEQ #$55,D1
            off = EmitMOVE_B_Dn_AnInd(off, 1, 2);        // MOVE.B D1,(A2) — byte write
            off = EmitMOVE_W_Dn_AnInd(off, 1, 2);        // MOVE.W D1,(A2) — word write
            off = EmitMOVE_L_Dn_AnInd(off, 1, 2);        // MOVE.L D1,(A2) — long write
            off = EmitMOVE_B_AnInd_Dn(off, 3, 4);        // MOVE.B (A3),D4 — byte read
            off = EmitMOVE_W_AnInd_Dn(off, 3, 4);        // MOVE.W (A3),D4 — word read
            off = EmitMOVE_L_AnInd_Dn(off, 3, 4);        // MOVE.L (A3),D4 — long read
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 5);  // MOVES.W (A0),D5

            _cpu.State.PC = CODE_BASE;
            StepN(9); // All up to MOVES

            _bus.ClearTracking();
            Step(); // MOVES

            Assert.That(_cpu.State.D5 & 0xFFFF, Is.EqualTo(0xFACEu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(7),
                "MOVES read must use SFC=7 after byte/word/long memory read/write");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_After_MOVEC_With_ALU_Operations()
        {
            // MOVEC sets DFC=3, then ADD, SUB, AND, OR, NEG, NOT, then MOVES write.
            _cpu.State.A1 = MOVES_WRITE_AREA;

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);                   // MOVEQ #3,D0
            off = EmitMOVEC_Dn_DFC(off, 0);               // MOVEC D0,DFC
            off = EmitMOVEQ(off, 3, 10);                   // MOVEQ #10,D3
            off = EmitMOVEQ(off, 4, 20);                   // MOVEQ #20,D4
            off = EmitADD_L_Dn_Dn(off, 3, 4);             // ADD.L D3,D4
            off = EmitSUB_L_Dn_Dn(off, 3, 4);             // SUB.L D3,D4
            off = EmitAND_L_Dn_Dn(off, 3, 4);             // AND.L D3,D4
            off = EmitOR_L_Dn_Dn(off, 3, 4);              // OR.L D3,D4
            off = EmitNEG_L_Dn(off, 7);                   // NEG.L D7
            off = EmitNOT_L_Dn(off, 7);                   // NOT.L D7
            off = EmitMOVEQ(off, 6, 0xBB);                // MOVEQ #$BB,D6 (=0xFFFFFFBB)
            off = EmitMOVES_W_Write_Dn_AnInd(off, 6, 1);  // MOVES.W D6,(A1)

            _cpu.State.PC = CODE_BASE;
            StepN(10); // MOVEQ, MOVEC, MOVEQ, MOVEQ, ADD, SUB, AND, OR, NEG, NOT

            _bus.ClearTracking();
            StepN(2); // MOVEQ (load D6), MOVES

            Assert.That(_bus.ReadMemory16(MOVES_WRITE_AREA), Is.EqualTo((ushort)0xFFBB));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3),
                "MOVES write must use DFC=3 after ALU operations");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_After_MOVEC_With_Shifts()
        {
            _cpu.State.A0 = MOVES_READ_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0x7777);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 1);                   // MOVEQ #1,D0
            off = EmitMOVEC_Dn_SFC(off, 0);               // MOVEC D0,SFC — SFC=1
            off = EmitMOVEQ(off, 7, 0x0F);                // MOVEQ #$0F,D7
            off = EmitLSL_L_Imm(off, 2, 7);               // LSL.L #2,D7
            off = EmitLSR_L_Imm(off, 1, 7);               // LSR.L #1,D7
            off = EmitSWAP(off, 7);                        // SWAP D7
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 1);   // MOVES.W (A0),D1

            _cpu.State.PC = CODE_BASE;
            StepN(6); // MOVEQ, MOVEC, MOVEQ, LSL, LSR, SWAP

            _bus.ClearTracking();
            Step(); // MOVES

            Assert.That(_cpu.State.D1 & 0xFFFF, Is.EqualTo(0x7777u));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(1),
                "MOVES read must use SFC=1 after shift/swap operations");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_After_MOVEC_With_PostInc_PreDec()
        {
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A4 = DATA_AREA;
            _cpu.State.A5 = DATA_AREA + 0x200;
            _bus.WriteWord(MOVES_READ_AREA, 0xDEAD);
            _bus.WriteWord(DATA_AREA + 0x200 - 2, 0x5678); // for pre-dec read

            uint off = 0;
            off = EmitMOVEQ(off, 0, 5);                    // MOVEQ #5,D0
            off = EmitMOVEC_Dn_SFC(off, 0);                // MOVEC D0,SFC
            off = EmitMOVEQ(off, 1, 0x42);                 // MOVEQ #$42,D1
            off = EmitMOVE_W_Dn_AnPostInc(off, 1, 4);      // MOVE.W D1,(A4)+ — post-inc write
            off = EmitMOVE_W_PreDecAn_Dn(off, 5, 2);       // MOVE.W -(A5),D2 — pre-dec read
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 3);    // MOVES.W (A0),D3

            _cpu.State.PC = CODE_BASE;
            StepN(5); // MOVEQ, MOVEC, MOVEQ, post-inc write, pre-dec read

            _bus.ClearTracking();
            Step(); // MOVES

            Assert.That(_cpu.State.D3 & 0xFFFF, Is.EqualTo(0xDEADu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(5),
                "MOVES read must use SFC=5 after post-inc/pre-dec memory ops");
            Assert.That(_cpu.State.A4, Is.EqualTo(DATA_AREA + 2), "A4 should have post-incremented");
            Assert.That(_cpu.State.A5, Is.EqualTo(DATA_AREA + 0x200 - 2), "A5 should have pre-decremented");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_After_MOVEC_With_Displacement_Read()
        {
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A3 = DATA_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0xBEEF);
            _bus.WriteWord(DATA_AREA + 0x10, 0x9999); // at displacement 0x10

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);                      // MOVEQ #3,D0
            off = EmitMOVEC_Dn_SFC(off, 0);                  // MOVEC D0,SFC
            off = EmitMOVE_W_d16An_Dn(off, 3, 2, 0x0010);    // MOVE.W (0x10,A3),D2 — displacement read
            off = EmitNOP(off);
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 4);      // MOVES.W (A0),D4

            _cpu.State.PC = CODE_BASE;
            StepN(3); // MOVEQ, MOVEC, displacement read

            Assert.That(_cpu.State.D2 & 0xFFFF, Is.EqualTo(0x9999u), "Displacement read should work");

            Step(); // NOP

            _bus.ClearTracking();
            Step(); // MOVES

            Assert.That(_cpu.State.D4 & 0xFFFF, Is.EqualTo(0xBEEFu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3),
                "MOVES read must use SFC=3 after displacement memory read");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_FC0_Edge_Case_After_MOVEC_And_MemoryOps()
        {
            // FC=0 was the previously-buggy edge case.
            // Set SFC=0 via MOVEC, do memory ops, then MOVES must use FC=0.
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A2 = DATA_AREA;
            _cpu.State.A3 = DATA_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0x3333);
            _bus.WriteWord(DATA_AREA, 0xAAAA);

            uint off = 0;
            off = EmitCLR_L_Dn(off, 0);                  // CLR.L D0 (= 0)
            off = EmitMOVEC_Dn_SFC(off, 0);              // MOVEC D0,SFC — SFC=0
            off = EmitMOVEQ(off, 1, 0x55);               // MOVEQ #$55,D1
            off = EmitMOVE_W_Dn_AnInd(off, 1, 2);        // MOVE.W D1,(A2) — memory write
            off = EmitMOVE_W_AnInd_Dn(off, 3, 4);        // MOVE.W (A3),D4 — memory read
            off = EmitNOP(off);
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 5);  // MOVES.W (A0),D5

            _cpu.State.PC = CODE_BASE;
            StepN(6); // CLR, MOVEC, MOVEQ, write, read, NOP

            _bus.ClearTracking();
            Step(); // MOVES

            Assert.That(_cpu.State.D5 & 0xFFFF, Is.EqualTo(0x3333u));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(0),
                "MOVES read must use SFC=0 (FC=0 edge case after memory ops)");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_DFC0_Write_After_MOVEC_And_MemoryOps()
        {
            _cpu.State.A1 = MOVES_WRITE_AREA;
            _cpu.State.A2 = DATA_AREA;
            _bus.WriteLong(DATA_AREA, 0xAAAAAAAA);

            uint off = 0;
            off = EmitCLR_L_Dn(off, 0);                   // CLR.L D0 (= 0)
            off = EmitMOVEC_Dn_DFC(off, 0);               // MOVEC D0,DFC — DFC=0
            off = EmitMOVE_L_AnInd_Dn(off, 2, 3);         // MOVE.L (A2),D3 — long read
            off = EmitMOVE_L_Dn_AnInd(off, 3, 2);         // MOVE.L D3,(A2) — long write
            off = EmitMOVEQ(off, 6, 0x44);                 // MOVEQ #$44,D6
            off = EmitMOVES_W_Write_Dn_AnInd(off, 6, 1);  // MOVES.W D6,(A1)

            _cpu.State.PC = CODE_BASE;
            StepN(4); // CLR, MOVEC, long read, long write

            _bus.ClearTracking();
            StepN(2); // MOVEQ, MOVES

            Assert.That(_bus.ReadMemory16(MOVES_WRITE_AREA), Is.EqualTo((ushort)0x0044));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(0),
                "MOVES write must use DFC=0 (FC=0 edge case after long memory ops)");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_AllFCValues_Via_MOVEC_With_MemoryOps([Range(0, 7)] int fc)
        {
            // Parameterized: for each FC value 0-7, set via MOVEC, do memory ops, MOVES.
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A1 = MOVES_WRITE_AREA;
            _cpu.State.A2 = DATA_AREA;
            _cpu.State.A3 = DATA_AREA;
            _bus.WriteWord(MOVES_READ_AREA, (ushort)(0xA000 + fc));
            _bus.WriteWord(DATA_AREA, 0x5555);

            uint off = 0;
            off = EmitMOVEQ(off, 0, (byte)(fc & 0xFF));   // MOVEQ #fc,D0
            off = EmitMOVEC_Dn_SFC(off, 0);               // MOVEC D0,SFC
            off = EmitMOVEC_Dn_DFC(off, 0);               // MOVEC D0,DFC
            off = EmitMOVEQ(off, 1, 0x77);                // MOVEQ #$77,D1
            off = EmitMOVE_W_Dn_AnInd(off, 1, 2);        // MOVE.W D1,(A2) — write
            off = EmitMOVE_W_AnInd_Dn(off, 3, 4);        // MOVE.W (A3),D4 — read
            off = EmitADD_L_Dn_Dn(off, 1, 4);            // ADD.L D1,D4
            off = EmitNOP(off);
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 5);  // MOVES.W (A0),D5 — read via SFC
            off = EmitMOVES_W_Write_Dn_AnInd(off, 5, 1); // MOVES.W D5,(A1) — write via DFC

            _cpu.State.PC = CODE_BASE;
            StepN(8); // MOVEQ, MOVEC SFC, MOVEC DFC, MOVEQ, write, read, ADD, NOP

            _bus.ClearTracking();
            Step(); // MOVES read

            Assert.That(_cpu.State.D5 & 0xFFFF, Is.EqualTo((uint)(0xA000 + fc)));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(fc),
                $"MOVES read must use SFC={fc} after memory ops");

            _bus.ClearTracking();
            Step(); // MOVES write

            Assert.That(_bus.ReadMemory16(MOVES_WRITE_AREA), Is.EqualTo((ushort)(0xA000 + fc)));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(fc),
                $"MOVES write must use DFC={fc} after memory ops");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_BSD_MMU_Pattern_Via_MOVEC()
        {
            // Realistic BSD pattern: set DFC=3 for I/O space access,
            // some register setup and memory read/write, then MOVES write,
            // more code, then another MOVES write.
            _cpu.State.A0 = 0x00000010; // "MMU register" address
            _cpu.State.A1 = 0x00000020; // another "MMU register"
            _cpu.State.A2 = DATA_AREA;
            _cpu.State.A3 = DATA_AREA;
            _bus.WriteWord(DATA_AREA, 0x1234);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);                    // MOVEQ #3,D0
            off = EmitMOVEC_Dn_DFC(off, 0);                // MOVEC D0,DFC — DFC=3 (IODataSpace)
            off = EmitMOVEQ(off, 3, 0x42);                 // MOVEQ #$42,D3 — setup register
            off = EmitMOVE_L_Dn_Dn(off, 3, 4);             // MOVE.L D3,D4 — register move
            off = EmitMOVE_W_AnInd_Dn(off, 3, 5);          // MOVE.W (A3),D5 — memory read
            off = EmitMOVE_W_Dn_AnInd(off, 5, 2);          // MOVE.W D5,(A2) — memory write
            off = EmitMOVEQ(off, 6, 0xAA);                 // MOVEQ #$AA,D6
            off = EmitMOVES_B_Write_Dn_AnInd(off, 6, 0);   // MOVES.B D6,(A0) — write to "MMU reg"
            off = EmitNOP(off);
            off = EmitADD_L_Dn_Dn(off, 3, 4);              // ADD.L D3,D4
            off = EmitMOVE_W_Dn_AnInd(off, 4, 2);          // MOVE.W D4,(A2) — another write
            off = EmitMOVEQ(off, 6, 0xBB);                 // MOVEQ #$BB,D6
            off = EmitMOVES_B_Write_Dn_AnInd(off, 6, 1);   // MOVES.B D6,(A1) — write to another "MMU reg"

            _cpu.State.PC = CODE_BASE;
            StepN(7); // MOVEQ, MOVEC, MOVEQ, MOVE.L, MOVE.W read, MOVE.W write, MOVEQ

            _bus.ClearTracking();
            Step(); // First MOVES write

            Assert.That(_bus.Memory[0x00000010], Is.EqualTo(0xAA));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3),
                "First MOVES write must use DFC=3 for MMU register access");

            // Execute more code between MOVES
            StepN(4); // NOP, ADD, MOVE.W write, MOVEQ

            _bus.ClearTracking();
            Step(); // Second MOVES write

            Assert.That(_bus.Memory[0x00000020], Is.EqualTo(0xBB));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3),
                "Second MOVES write must still use DFC=3 after more code executed");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Kernel_CopyIn_Pattern_Via_MOVEC()
        {
            // BSD kernel copyin: read user data via MOVES with SFC=1.
            // Set SFC=1, then do some kernel memory ops, then MOVES read user data.
            _cpu.State.A0 = 0x00050000; // "user space" address
            _cpu.State.A2 = DATA_AREA;  // kernel data area
            _cpu.State.A3 = DATA_AREA;
            _bus.WriteLong(0x00050000, 0xDEADBEEF); // user data
            _bus.WriteWord(DATA_AREA, 0x1111);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 1);                     // MOVEQ #1,D0
            off = EmitMOVEC_Dn_SFC(off, 0);                 // MOVEC D0,SFC — SFC=1 (UserDataSpace)
            off = EmitMOVE_W_AnInd_Dn(off, 3, 1);           // MOVE.W (A3),D1 — kernel memory read
            off = EmitMOVEQ(off, 2, 0x22);                  // MOVEQ #$22,D2
            off = EmitMOVE_W_Dn_AnInd(off, 2, 2);           // MOVE.W D2,(A2) — kernel memory write
            off = EmitADD_L_Dn_Dn(off, 1, 2);               // ADD.L D1,D2
            off = EmitMOVES_L_Read_AnInd_Dn(off, 0, 3);     // MOVES.L (A0),D3 — read user data

            _cpu.State.PC = CODE_BASE;
            StepN(6); // MOVEQ, MOVEC, MOVE read, MOVEQ, MOVE write, ADD

            _bus.ClearTracking();
            Step(); // MOVES long read

            Assert.That(_cpu.State.D3, Is.EqualTo(0xDEADBEEFu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(1),
                "MOVES read must use SFC=1 (UserDataSpace) for copyin pattern");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Long_Mixed_Sequence_20_Instructions_Via_MOVEC()
        {
            // 20+ instructions between MOVEC and MOVES.
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A1 = MOVES_WRITE_AREA;
            _cpu.State.A2 = DATA_AREA;
            _cpu.State.A3 = DATA_AREA + 0x100;
            _bus.WriteWord(MOVES_READ_AREA, 0xAAAA);
            _bus.WriteWord(DATA_AREA + 0x100, 0x5555);

            uint off = 0;
            // Set SFC=2 and DFC=6 via MOVEC
            off = EmitMOVEQ(off, 0, 2);              // 1. MOVEQ #2,D0
            off = EmitMOVEC_Dn_SFC(off, 0);          // 2. MOVEC D0,SFC
            off = EmitMOVEQ(off, 0, 6);              // 3. MOVEQ #6,D0
            off = EmitMOVEC_Dn_DFC(off, 0);          // 4. MOVEC D0,DFC

            // 20 intervening instructions with memory read/write
            off = EmitMOVEQ(off, 1, 0x11);           // 5. MOVEQ
            off = EmitMOVEQ(off, 2, 0x22);           // 6. MOVEQ
            off = EmitMOVEQ(off, 3, 0x33);           // 7. MOVEQ
            off = EmitADD_L_Dn_Dn(off, 1, 2);       // 8. ADD.L D1,D2
            off = EmitSUB_L_Dn_Dn(off, 3, 2);       // 9. SUB.L D3,D2
            off = EmitMOVE_W_Dn_AnInd(off, 1, 2);   // 10. MOVE.W D1,(A2) — write
            off = EmitMOVE_W_AnInd_Dn(off, 3, 4);   // 11. MOVE.W (A3),D4 — read
            off = EmitAND_L_Dn_Dn(off, 1, 4);       // 12. AND.L D1,D4
            off = EmitOR_L_Dn_Dn(off, 2, 4);        // 13. OR.L D2,D4
            off = EmitNOP(off);                      // 14. NOP
            off = EmitMOVE_L_Dn_AnInd(off, 4, 2);   // 15. MOVE.L D4,(A2) — long write
            off = EmitMOVE_L_AnInd_Dn(off, 3, 5);   // 16. MOVE.L (A3),D5 — long read
            off = EmitNEG_L_Dn(off, 5);             // 17. NEG.L D5
            off = EmitNOT_L_Dn(off, 5);             // 18. NOT.L D5
            off = EmitSWAP(off, 5);                  // 19. SWAP D5
            off = EmitMOVE_B_Dn_AnInd(off, 1, 2);   // 20. MOVE.B D1,(A2) — byte write
            off = EmitMOVE_B_AnInd_Dn(off, 3, 6);   // 21. MOVE.B (A3),D6 — byte read
            off = EmitTST_L_Dn(off, 6);             // 22. TST.L D6
            off = EmitCLR_L_Dn(off, 7);             // 23. CLR.L D7
            off = EmitNOP(off);                      // 24. NOP

            // Finally MOVES
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 7);  // 25. MOVES.W (A0),D7 — read via SFC
            off = EmitMOVES_W_Write_Dn_AnInd(off, 7, 1); // 26. MOVES.W D7,(A1) — write via DFC

            _cpu.State.PC = CODE_BASE;
            StepN(24); // Instructions 1-24

            _bus.ClearTracking();
            Step(); // MOVES read (#25)

            Assert.That(_cpu.State.D7 & 0xFFFF, Is.EqualTo(0xAAAAu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(2),
                "MOVES read must use SFC=2 after 20 intervening instructions");

            _bus.ClearTracking();
            Step(); // MOVES write (#26)

            Assert.That(_bus.ReadMemory16(MOVES_WRITE_AREA), Is.EqualTo((ushort)0xAAAA));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(6),
                "MOVES write must use DFC=6 after 20 intervening instructions");
        }

        [Test]
        [Category("Quick")]
        public void MOVES_HasFunctionCodeOverride_Zero_After_Each_Instruction()
        {
            // Execute a program and check HasFunctionCodeOverride after every step.
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A1 = MOVES_WRITE_AREA;
            _cpu.State.A2 = DATA_AREA;
            _cpu.State.A3 = DATA_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0x1111);
            _bus.WriteWord(DATA_AREA, 0x5555);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 5);                   // 1. MOVEQ #5,D0
            off = EmitMOVEC_Dn_SFC(off, 0);               // 2. MOVEC D0,SFC
            off = EmitMOVEQ(off, 0, 3);                   // 3. MOVEQ #3,D0
            off = EmitMOVEC_Dn_DFC(off, 0);               // 4. MOVEC D0,DFC
            off = EmitNOP(off);                            // 5. NOP
            off = EmitMOVE_W_Dn_AnInd(off, 0, 2);        // 6. MOVE.W D0,(A2) — write
            off = EmitMOVE_W_AnInd_Dn(off, 3, 4);        // 7. MOVE.W (A3),D4 — read
            off = EmitADD_L_Dn_Dn(off, 0, 4);            // 8. ADD.L D0,D4
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 5);  // 9. MOVES.W (A0),D5
            off = EmitNOP(off);                            // 10. NOP
            off = EmitMOVES_W_Write_Dn_AnInd(off, 5, 1); // 11. MOVES.W D5,(A1)

            _cpu.State.PC = CODE_BASE;

            string[] names = {
                "MOVEQ #5", "MOVEC SFC", "MOVEQ #3", "MOVEC DFC",
                "NOP", "MOVE.W write", "MOVE.W read", "ADD.L",
                "MOVES read", "NOP", "MOVES write"
            };

            for (int i = 0; i < 11; i++)
            {
                Step();
                Assert.That(_cpu.State.HasFunctionCodeOverride, Is.EqualTo(0),
                    $"HasFunctionCodeOverride must be 0 after instruction #{i + 1}: {names[i]}");
            }

            Assert.That(_cpu.State.D5 & 0xFFFF, Is.EqualTo(0x1111u));
            Assert.That(_bus.ReadMemory16(MOVES_WRITE_AREA), Is.EqualTo((ushort)0x1111));
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Multiple_ReadWrite_With_MemoryOps_Between()
        {
            // Two MOVES reads and two MOVES writes with real memory ops between each.
            _cpu.State.A0 = MOVES_READ_AREA;
            _cpu.State.A1 = MOVES_WRITE_AREA;
            _cpu.State.A2 = DATA_AREA;
            _cpu.State.A3 = DATA_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0xAAAA);
            _bus.WriteWord(MOVES_READ_AREA + 4, 0xBBBB);
            _bus.WriteWord(DATA_AREA, 0x1234);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);                      // MOVEQ #3,D0
            off = EmitMOVEC_Dn_SFC(off, 0);                  // MOVEC D0,SFC
            off = EmitMOVEC_Dn_DFC(off, 0);                  // MOVEC D0,DFC (both=3)
            // First MOVES read
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 1);      // MOVES.W (A0),D1
            // Memory ops between
            off = EmitMOVE_W_AnInd_Dn(off, 3, 4);            // MOVE.W (A3),D4 — normal read
            off = EmitMOVE_W_Dn_AnInd(off, 4, 2);            // MOVE.W D4,(A2) — normal write
            off = EmitADD_L_Dn_Dn(off, 1, 4);                // ADD.L D1,D4
            // First MOVES write
            off = EmitMOVES_W_Write_Dn_AnInd(off, 1, 1);     // MOVES.W D1,(A1)
            // More memory ops
            off = EmitMOVE_L_Dn_AnInd(off, 4, 2);            // MOVE.L D4,(A2) — long write
            off = EmitMOVE_L_AnInd_Dn(off, 3, 5);            // MOVE.L (A3),D5 — long read
            off = EmitNOP(off);
            // Update A0 to read from a different address
            // Use MOVEQ + ADD to advance A0 conceptually — but simpler: just use a new An
            _cpu.State.A4 = MOVES_READ_AREA + 4;
            // Second MOVES read (from A4)
            off = EmitMOVES_W_Read_AnInd_Dn(off, 4, 6);      // MOVES.W (A4),D6
            // Memory op
            off = EmitNEG_L_Dn(off, 6);                      // NEG.L D6
            // Second MOVES write
            // Write area + 4
            _cpu.State.A5 = MOVES_WRITE_AREA + 4;
            off = EmitMOVES_W_Write_Dn_AnInd(off, 6, 5);     // MOVES.W D6,(A5)

            _cpu.State.PC = CODE_BASE;
            StepN(3); // MOVEQ, MOVEC SFC, MOVEC DFC

            // First MOVES read
            _bus.ClearTracking();
            Step();
            Assert.That(_cpu.State.D1 & 0xFFFF, Is.EqualTo(0xAAAAu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3), "1st MOVES read: FC=3");

            StepN(3); // MOVE read, MOVE write, ADD

            // First MOVES write
            _bus.ClearTracking();
            Step();
            Assert.That(_bus.ReadMemory16(MOVES_WRITE_AREA), Is.EqualTo((ushort)0xAAAA));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3), "1st MOVES write: FC=3");

            StepN(3); // MOVE.L write, MOVE.L read, NOP

            // Second MOVES read
            _bus.ClearTracking();
            Step();
            Assert.That(_cpu.State.D6 & 0xFFFF, Is.EqualTo(0xBBBBu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3), "2nd MOVES read: FC=3");

            Step(); // NEG

            // Second MOVES write
            _bus.ClearTracking();
            Step();
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3), "2nd MOVES write: FC=3");
        }

        // ================================================================
        // SIZE VARIANTS: Byte, Word, Long via MOVEC+MOVES
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVES_Byte_Read_Via_MOVEC_SFC()
        {
            _cpu.State.A0 = MOVES_READ_AREA;
            _bus.Memory[MOVES_READ_AREA] = 0xAB;

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);
            off = EmitMOVEC_Dn_SFC(off, 0);
            off = EmitNOP(off);
            off = EmitMOVES_B_Read_AnInd_Dn(off, 0, 1);

            _cpu.State.PC = CODE_BASE;
            StepN(3);

            _bus.ClearTracking();
            Step();

            Assert.That(_cpu.State.D1 & 0xFF, Is.EqualTo(0xABu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3));
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Long_Read_Via_MOVEC_SFC()
        {
            _cpu.State.A0 = MOVES_READ_AREA;
            _bus.WriteLong(MOVES_READ_AREA, 0xDEADBEEF);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 7);
            off = EmitMOVEC_Dn_SFC(off, 0);
            off = EmitNOP(off);
            off = EmitMOVES_L_Read_AnInd_Dn(off, 0, 1);

            _cpu.State.PC = CODE_BASE;
            StepN(3);

            _bus.ClearTracking();
            Step();

            Assert.That(_cpu.State.D1, Is.EqualTo(0xDEADBEEFu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(7));
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Byte_Write_Via_MOVEC_DFC()
        {
            _cpu.State.A1 = MOVES_WRITE_AREA;

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);
            off = EmitMOVEC_Dn_DFC(off, 0);
            off = EmitMOVEQ(off, 2, 0xFE);
            off = EmitMOVES_B_Write_Dn_AnInd(off, 2, 1);

            _cpu.State.PC = CODE_BASE;
            StepN(3);

            _bus.ClearTracking();
            Step();

            Assert.That(_bus.Memory[MOVES_WRITE_AREA], Is.EqualTo(0xFE));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3));
        }

        [Test]
        [Category("Quick")]
        public void MOVES_Long_Write_Via_MOVEC_DFC()
        {
            _cpu.State.A1 = MOVES_WRITE_AREA;

            uint off = 0;
            off = EmitMOVEQ(off, 0, 7);
            off = EmitMOVEC_Dn_DFC(off, 0);
            // Load a long value into D2: MOVEQ + shift trick
            off = EmitMOVEQ(off, 2, 0xFA);               // D2 = 0xFFFFFFFA
            off = EmitMOVES_L_Write_Dn_AnInd(off, 2, 1); // MOVES.L D2,(A1)

            _cpu.State.PC = CODE_BASE;
            StepN(3);

            _bus.ClearTracking();
            Step();

            Assert.That(_bus.ReadMemory32(MOVES_WRITE_AREA), Is.EqualTo(0xFFFFFFFAu));
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(7));
        }

        // ================================================================
        // EXTENSION WORD FETCH: Must use program space FC, NOT SFC/DFC
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVES_ExtensionWordFetch_UsesProgramSpaceFC_Via_MOVEC()
        {
            _cpu.State.A0 = MOVES_READ_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0x5555);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 3);
            off = EmitMOVEC_Dn_SFC(off, 0);
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 1);

            _cpu.State.PC = CODE_BASE;
            StepN(2); // MOVEQ, MOVEC

            _bus.ClearTracking();
            _bus.TrackAllAccesses = true;
            Step(); // MOVES

            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(3), "Data access must use SFC=3");

            // Verify instruction fetches used FC=6 (supervisor program space)
            bool foundProgramSpaceFC = false;
            for (int i = 0; i < _bus.AccessCount; i++)
            {
                uint addr = _bus.AccessAddresses[i];
                // Instruction stream accesses are in the CODE_BASE area
                if (addr >= CODE_BASE && addr < CODE_BASE + 0x100)
                {
                    Assert.That(_bus.AccessFCs[i], Is.EqualTo(6),
                        $"Instruction fetch at 0x{addr:X8} must use FC=6, got FC={_bus.AccessFCs[i]}");
                    foundProgramSpaceFC = true;
                }
            }
            Assert.That(foundProgramSpaceFC, Is.True);
            _bus.TrackAllAccesses = false;
        }

        // ================================================================
        // SIGN EXTENSION: Address register destinations via real program
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVES_Word_ToAddrReg_SignExtends_Via_MOVEC()
        {
            _cpu.State.A0 = MOVES_READ_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0x8000); // negative word

            uint off = 0;
            off = EmitMOVEQ(off, 0, 5);
            off = EmitMOVEC_Dn_SFC(off, 0);
            // MOVES.W (A0),A1 — read to address register
            ushort movesOp = (ushort)(0x0E40 | (2 << 3) | 0); // EA = (A0)
            ushort movesExt = MovesExt(1, true, false);        // A1, read
            off = Emit(off, movesOp, movesExt);

            _cpu.State.PC = CODE_BASE;
            StepN(2);

            _bus.ClearTracking();
            Step();

            Assert.That(_cpu.State.A1, Is.EqualTo(0xFFFF8000u),
                "Word read to An via MOVES must sign-extend to 32 bits");
            Assert.That(_bus.LastDataAccessFC, Is.EqualTo(5));
        }

        // ================================================================
        // PRIVILEGE: MOVES in user mode must trap
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVES_UserMode_Traps()
        {
            // Switch to user mode via SetSR
            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            SRHelpers.SetSR(ref _cpu.State, (ushort)(sr & ~0x2000));

            _cpu.State.A0 = MOVES_READ_AREA;

            uint off = 0;
            // MOVES.W (A0),D1 in user mode
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 1);

            _cpu.State.PC = CODE_BASE;
            Step();

            Assert.That(_cpu.State.PC, Is.EqualTo(PrivViolationVector),
                "MOVES in user mode must trap to privilege violation");
        }

        // ================================================================
        // NO CONDITION CODE CHANGES from MOVES
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVES_DoesNotAffectFlags_Via_MOVEC()
        {
            _cpu.State.A0 = MOVES_READ_AREA;
            _bus.WriteWord(MOVES_READ_AREA, 0x0000);

            uint off = 0;
            off = EmitMOVEQ(off, 0, 5);
            off = EmitMOVEC_Dn_SFC(off, 0);
            off = EmitMOVES_W_Read_AnInd_Dn(off, 0, 1);

            _cpu.State.PC = CODE_BASE;
            StepN(2);

            // Set all flags before MOVES
            _cpu.State.CFlag = 0x100;
            _cpu.State.VFlag = 0x80;
            _cpu.State.NFlag = 0x80;
            _cpu.State.NotZFlag = 0; // Z=1
            _cpu.State.XFlag = 0x100;

            Step(); // MOVES

            Assert.That(_cpu.State.CFlag & 0x100, Is.Not.Zero, "C flag must be preserved");
            Assert.That(_cpu.State.VFlag & 0x80, Is.Not.Zero, "V flag must be preserved");
            Assert.That(_cpu.State.NFlag & 0x80, Is.Not.Zero, "N flag must be preserved");
            Assert.That(_cpu.State.NotZFlag, Is.Zero, "Z flag must be preserved");
            Assert.That(_cpu.State.XFlag & 0x100, Is.Not.Zero, "X flag must be preserved");
        }
    }

    // ================================================================
    // CUSTOM BUS: Tracks FunctionCode during memory accesses
    // ================================================================

    /// <summary>
    /// MockSystemBus subclass that records the CpuState.FunctionCode
    /// value during memory read/write operations. Used to verify that
    /// MOVES correctly sets FunctionCode to SFC/DFC.
    /// </summary>
    public class FunctionCodeTrackingBus : MockSystemBus
    {
        public MC68KCpu? CpuRef { get; set; }

        /// <summary>
        /// The FunctionCode value observed during the last non-instruction data access.
        /// Instruction fetches (at PC) are excluded.
        /// </summary>
        public int LastDataAccessFC { get; private set; }

        /// <summary>
        /// When true, records ALL accesses (instruction fetches + data).
        /// </summary>
        public bool TrackAllAccesses { get; set; }

        // Storage for detailed tracking (when TrackAllAccesses=true)
        public uint[] AccessAddresses { get; } = new uint[256];
        public int[] AccessFCs { get; } = new int[256];
        public bool[] AccessIsWrite { get; } = new bool[256];
        public int AccessCount { get; private set; }

        public void ClearTracking()
        {
            LastDataAccessFC = -1;
            AccessCount = 0;
        }

        private void RecordAccess(uint address, bool isWrite)
        {
            if (CpuRef == null) return;

            int fc = CpuRef.State.FunctionCode;

            if (TrackAllAccesses && AccessCount < 256)
            {
                AccessAddresses[AccessCount] = address;
                AccessFCs[AccessCount] = fc;
                AccessIsWrite[AccessCount] = isWrite;
                AccessCount++;
            }

            // Detect MOVES data accesses: HasFunctionCodeOverride != 0 means MOVES override active.
            // This correctly handles FC=2 (UserProgram) and FC=6 (SupervisorProgram)
            // which would otherwise be confused with instruction fetches.
            if (CpuRef.State.HasFunctionCodeOverride != 0)
            {
                LastDataAccessFC = fc;
            }
            // Normal data accesses: FC is 1,3,5 (data space)
            // Instruction fetches: FC is 2,6 (program space) — skip these
            else if (fc != 2 && fc != 6)
            {
                LastDataAccessFC = fc;
            }
        }

        public override byte ReadMemory(uint address)
        {
            RecordAccess(address, false);
            return base.ReadMemory(address);
        }

        public override void WriteMemory(uint address, byte value)
        {
            RecordAccess(address, true);
            base.WriteMemory(address, value);
        }

        public override ushort ReadMemory16(uint address)
        {
            RecordAccess(address, false);
            return base.ReadMemory16(address);
        }

        public override void WriteMemory16(uint address, ushort value)
        {
            RecordAccess(address, true);
            base.WriteMemory16(address, value);
        }

        public override uint ReadMemory32(uint address)
        {
            RecordAccess(address, false);
            return base.ReadMemory32(address);
        }

        public override void WriteMemory32(uint address, uint value)
        {
            RecordAccess(address, true);
            base.WriteMemory32(address, value);
        }
    }
}
