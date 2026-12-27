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
    /// MILESTONE 3b part A: MEMORY OPERANDS through the REAL microcode of
    /// CONT-STORE-10611, plus the MEMRQ memory-channel microword group.
    /// </summary>
    /// <remarks>
    /// <para>Real-microcode coverage (hand-computed expectations):</para>
    /// <list type="bullet">
    /// <item>W load from memory: `Wn := &lt;mem&gt;` through entry 000002B - the
    ///   prefetch resolves the operand's effective address and ORB delivers the
    ///   memory value (the real 5018 fetched it ahead; the entry's W,PMEM waited).</item>
    /// <item>W store to memory: `Wn =: &lt;mem&gt;` through entry 000011B
    ///   (`ALU,BDIR ORB ORD ORT MEM,WR JMPMAP PRF,EOP SLOW2 W,MEM ST,SAVA` -
    ///   MEM,WR = ORMEM+MEMRQ+MEMWR, Appendix A row 658): the register value
    ///   passes BDIR onto the result bus, the ORMEM request writes it at the
    ///   operand EA with the OR'ed type's width.</item>
    /// <item>Memory-operand ADD: `Wn + &lt;mem&gt;` through the same entry 000047B
    ///   as the register/constant forms - only the ORB delivery differs.</item>
    /// <item>Store to a REGISTER destination: `W1 =: W2` - the ORMEM request is
    ///   redirected to the operand register (manual ch.10.4: "same effect as a
    ///   load destination register").</item>
    /// </list>
    /// <para>Synthetic-word coverage (field encodings straight from Appendix A;
    /// the executed real paths do not use the PLAIN memory channel yet, so the
    /// guide ch.12 idiom is pinned with composed words): MEM,RD4/MEM,WR4 at the
    /// address-arithmetic output (AA+AB / PASSAA, AA,EA1 + AB,DPARG), the A,DATA
    /// consume word, EA1INH/EA2INH latch gating, the DPARG DP1-&gt;DP2 push and
    /// C,MEM conditional-request gating (guide §9.4).</para>
    /// <para><b>3b simplification (documented):</b> address translation is
    /// PHYSICAL - the logical byte address goes straight to the IMicroMemory
    /// seam. No MMU, no APT/PTI (ALTMOD is counted only), no cache.</para>
    /// </remarks>
    [TestFixture]
    public class MemoryOperandMilestoneTests
    {
        private const int IdleLow = 0x120C;             // 011014B
        private const int IdleHigh = 0x1211;            // 011021B
        private const int DispatchEntry = 0x12FF;       // 011377B
        private const int EntryLoadW = 0x002;           // 000002B - Wn :=
        private const int EntryStore = 0x009;           // 000011B - BYn/Hn/Wn =:
        private const int EntryAddW = 0x027;            // 000047B - Wn +
        private const int IllegalEntry = 0x12B;         // 000453B

        private const uint ProgramBase = 0x100;         // byte address of the staged program
        private const uint DataBase = 0x200;            // B register / data area for the memory operands

        /// <summary>
        /// Boots the real init path to IDLE, stages a macro program + data memory,
        /// sets P/B and parks the microprogram counter on the real dispatch
        /// sequence 011377-011401 (same pattern as the 3a milestone tests).
        /// </summary>
        private static CpuND500UC DispatchReady(byte[] program, out ArrayMicroMemory memory)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            memory = new ArrayMicroMemory(4096);
            for (int i = 0; i < program.Length; i++)
            {
                memory.Bytes[ProgramBase + i] = program[i];
            }
            cpu.Memory = memory;
            cpu.Regs.P = ProgramBase;
            cpu.Regs.B = DataBase;
            cpu.State.Mpc = DispatchEntry;
            return cpu;
        }

        /// <summary>Runs the 3 dispatch words and asserts the first entry.</summary>
        private static void RunDispatch(CpuND500UC cpu, int expectedFirstEntry)
        {
            cpu.Tick();                                 // 011377: DP := P
            cpu.Tick();                                 // 011400: PRF,START
            cpu.Tick();                                 // 011401: JMPMAP PRF,PCONT
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(expectedFirstEntry),
                $"JMPMAP must dispatch to CS {Convert.ToString(expectedFirstEntry, 8)}B, went to {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// THE MILESTONE: W load from memory through the real entry 000002B.
        /// `W2 := B.4:B` (opcode 015B, address code 0xC1 local byte-displacement,
        /// d=4): ea = B + 4, the ORB path delivers the 32-bit memory value.
        /// </summary>
        [Test]
        public void WLoad_FromMemory_LocalByteDisplacement()
        {
            byte[] program =
            {
                0x0D, 0xC1, 0x04,   // W2 := B.4:B
                0x00,               // unmapped terminator -> 000453B
            };
            CpuND500UC cpu = DispatchReady(program, out ArrayMicroMemory mem);
            mem.Write(DataBase + 4, 4, 0xCAFE1234);
            cpu.Regs.X[1] = 0;

            RunDispatch(cpu, EntryLoadW);
            cpu.Tick();                                 // 000002: the whole load, one microword

            Assert.That(cpu.Regs.X[1], Is.EqualTo(0xCAFE1234u), "W2 := mem[B+4]");
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry), "terminator dispatched");
            // BDIR logic + ST,SAVA: S from bit 31, Z/C/O clear.
            Assert.That(cpu.Regs.S1 & Registers.S1Sign, Is.Not.Zero, "S set (0xCAFE1234 bit 31)");
            Assert.That(cpu.Regs.S1 & Registers.S1Zero, Is.Zero, "Z clear");
            // The prefetch left the operand EA in EA1 (the INFERRED prefetch latch).
            Assert.That(cpu.Regs.Ea1, Is.EqualTo(DataBase + 4), "EA1 = operand effective address");
        }

        /// <summary>
        /// W store to memory through the real entry 000011B: `W1 =: B.8:B` writes
        /// the register to mem[B+8] (4 bytes, big-endian) and saves Z/S via ST,SAVA.
        /// </summary>
        [Test]
        public void WStore_ToMemory_Through_Entry11()
        {
            byte[] program =
            {
                0x20, 0xC1, 0x08,   // W1 =: B.8:B  (opcode 040B)
                0x00,               // terminator
            };
            CpuND500UC cpu = DispatchReady(program, out ArrayMicroMemory mem);
            cpu.Regs.X[0] = 0x8899AABB;

            RunDispatch(cpu, EntryStore);
            long writesBefore = cpu.Regs.MemoryWrites;
            cpu.Tick();                                 // 000011: the whole store, one microword

            Assert.That(mem.Read(DataBase + 8, 4), Is.EqualTo(0x8899AABBu), "mem[B+8] := W1");
            Assert.That(cpu.Regs.MemoryWrites - writesBefore, Is.EqualTo(1), "exactly one memory write");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x8899AABBu), "source register unaffected");
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry), "terminator dispatched");
            // ST,SAVA on the BDIR pass: S set (bit 31 of the stored value), Z clear,
            // C/O cleared (logic function).
            Assert.That(cpu.Regs.S1 & Registers.S1Sign, Is.Not.Zero, "S set");
            Assert.That(cpu.Regs.S1 & Registers.S1Zero, Is.Zero, "Z clear");
            Assert.That(cpu.Regs.S1 & Registers.S1Carry, Is.Zero, "C clear");
        }

        /// <summary>
        /// Store of ZERO sets Z (the ND-05.009.4 ch.10.4 data-status contract via
        /// the entry's ST,SAVA), and the bytes really land big-endian.
        /// </summary>
        [Test]
        public void WStore_Zero_Sets_Z_And_Is_BigEndian()
        {
            byte[] program =
            {
                0x23, 0x42,         // W4 =: B.2 (local SHORT, d=2 words -> ea = B + 8)
                0x00,
            };
            CpuND500UC cpu = DispatchReady(program, out ArrayMicroMemory mem);
            cpu.Regs.X[3] = 0;
            mem.Write(DataBase + 8, 4, 0xFFFFFFFF);     // pre-fill, must be overwritten

            RunDispatch(cpu, EntryStore);
            cpu.Tick();

            Assert.That(mem.Read(DataBase + 8, 4), Is.EqualTo(0u), "mem[B+2*4] := 0 (local short scales by 4)");
            Assert.That(cpu.Regs.S1 & Registers.S1Zero, Is.Not.Zero, "Z set");
            Assert.That(cpu.Regs.S1 & Registers.S1Sign, Is.Zero, "S clear");
        }

        /// <summary>
        /// Memory-operand ADD through the same entry 000047B the register form
        /// uses: `W1 + B.4:B` - hand-computed result and flags.
        /// </summary>
        [Test]
        public void WAdd_MemoryOperand_Through_Entry47()
        {
            byte[] program =
            {
                0x54, 0xC1, 0x04,   // W1 + B.4:B
                0x00,
            };
            CpuND500UC cpu = DispatchReady(program, out ArrayMicroMemory mem);
            cpu.Regs.X[0] = 0x00000005;
            mem.Write(DataBase + 4, 4, 0xFFFFFFFB);     // -5

            RunDispatch(cpu, EntryAddW);
            cpu.Tick();                                 // 000047: the whole add

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0u), "5 + (-5) = 0");
            Assert.That(cpu.Regs.S1 & Registers.S1Zero, Is.Not.Zero, "Z set");
            Assert.That(cpu.Regs.S1 & Registers.S1Carry, Is.Not.Zero, "C set (carry out)");
            Assert.That(cpu.Regs.S1 & Registers.S1Overflow, Is.Zero, "O clear");
            Assert.That(mem.Read(DataBase + 4, 4), Is.EqualTo(0xFFFFFFFBu), "memory operand unchanged (read only)");
        }

        /// <summary>
        /// Store to a REGISTER destination (`W1 =: W2`): the ORMEM request is
        /// redirected to the operand register - no memory access happens (manual
        /// ch.10.4: "If the destination is a register, the instruction has the
        /// same effect as a load destination register").
        /// </summary>
        [Test]
        public void WStore_ToRegisterOperand_Redirects()
        {
            byte[] program =
            {
                0x20, 0xD1,         // W1 =: W2 (register-mode operand R2)
                0x00,
            };
            CpuND500UC cpu = DispatchReady(program, out _);
            cpu.Regs.X[0] = 0x13572468;
            cpu.Regs.X[1] = 0;

            RunDispatch(cpu, EntryStore);
            long writesBefore = cpu.Regs.MemoryWrites;
            cpu.Tick();

            Assert.That(cpu.Regs.X[1], Is.EqualTo(0x13572468u), "W2 := W1 via the register redirect");
            Assert.That(cpu.Regs.MemoryWrites, Is.EqualTo(writesBefore), "NO memory write for a register destination");
            Assert.That(cpu.Regs.OrMemRegisterRedirects, Is.EqualTo(1), "redirect counted");
        }

        /// <summary>
        /// The addressing-mode spread against hand-computed effective addresses:
        /// record short / record :H / absolute / pre-indexed / local post-indexed /
        /// local indirect all load the right cell through entry 000002B.
        /// </summary>
        [Test]
        public void WLoad_AddressingMode_Spread()
        {
            // One load per mode, each terminated and run in its own engine (the
            // dispatch preamble is 3 ticks + 1 tick per load).
            AssertLoad(new byte[] { 0x0C, 0x81 },                   // W1 := R.1 (record short, d=1 word)
                setup: cpu => cpu.Regs.R = 0x300,
                cell: 0x304);
            AssertLoad(new byte[] { 0x0C, 0xCA, 0x01, 0x10 },       // W1 := R.0x110:H (record halfword displ)
                setup: cpu => cpu.Regs.R = 0x300,
                cell: 0x410);
            AssertLoad(new byte[] { 0x0C, 0xC4, 0x00, 0x00, 0x06, 0x20 },   // W1 := absolute 0x620
                setup: null,
                cell: 0x620);
            AssertLoad(new byte[] { 0x0C, 0xF5, 0x08 },             // W1 := R2.8:B (pre-indexed)
                setup: cpu => cpu.Regs.X[1] = 0x500,
                cell: 0x508);
            AssertLoad(new byte[] { 0x0C, 0xD6, 0x04 },             // W1 := B.4:B(R3) (local post-indexed, W scale 4)
                setup: cpu => cpu.Regs.X[2] = 3,
                cell: DataBase + 4 + 12);
            AssertLoad(new byte[] { 0x0C, 0xC5, 0x10 },             // W1 := IND(B.0x10:B) (local indirect)
                setup: null,
                cell: 0x700,
                pointerCell: DataBase + 0x10);
        }

        private static void AssertLoad(byte[] load, Action<CpuND500UC>? setup, uint cell, uint pointerCell = 0)
        {
            byte[] program = new byte[load.Length + 1];
            Array.Copy(load, program, load.Length);
            program[load.Length] = 0x00;                // terminator

            CpuND500UC cpu = DispatchReady(program, out ArrayMicroMemory mem);
            setup?.Invoke(cpu);
            if (pointerCell != 0)
            {
                mem.Write(pointerCell, 4, cell);        // the indirect pointer
            }
            mem.Write(cell, 4, 0x0BADCAFE);

            RunDispatch(cpu, EntryLoadW);
            cpu.Tick();
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x0BADCAFEu),
                $"load {BitConverter.ToString(load)} must read cell 0x{cell:X}");
        }

        // -------------------------------------------------------------------
        // The PLAIN memory channel (MEMRQ without ORMEM) + address arithmetic:
        // no executed real path uses it yet, so the guide ch.12 idiom is pinned
        // with synthetic words composed from the Appendix A field encodings.
        // -------------------------------------------------------------------

        private const int ScratchCs = 0x1F00;           // unused CS area for composed words

        /// <summary>Composes a microword from (field, value) pairs and writes it.</summary>
        private static void Compose(ControlStore cs, int address, params (MicroField Field, ulong Value)[] fields)
        {
            ulong hi = 0;
            ulong mid = 0;
            ushort arg = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                Bits144.Insert(ref hi, ref mid, ref arg, fields[i].Field.HighBit, fields[i].Field.LowBit, fields[i].Value);
            }
            cs.WriteWord(address, hi, mid, arg);
        }

        private static CpuND500UC ScratchCpu(out ArrayMicroMemory mem)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            mem = new ArrayMicroMemory(4096);
            cpu.Memory = mem;
            cpu.State.Mpc = ScratchCs;
            return cpu;
        }

        /// <summary>
        /// The guide ch.12 read idiom, verbatim field encodings:
        /// `AA+AB AA,EA1 AB,DPARG 4 MEM,RD4 W,MEM NEXT` then
        /// `ALU,ADIR A,DATA D,AM#20 W,PMEM NEXT` - reads 4 bytes at EA1+4 into
        /// AM#20, latches EA1/EA2 with the new address, and pushes the DPARG
        /// argument onto the DP stack.
        /// </summary>
        [Test]
        public void PlainChannel_Read_AaPlusAb_Dparg_AData()
        {
            CpuND500UC cpu = ScratchCpu(out ArrayMicroMemory mem);
            Compose(cpu.Cs, ScratchCs,
                (MicroFields.AaCtl, 6),                 // AA+AB
                (MicroFields.Aa, 1),                    // AA,EA1
                (MicroFields.Ab, 8),                    // AB,DPARG
                (MicroFields.ShortArgument, 4),         // the displacement
                (MicroFields.MemRq, 1),                 // MEM,RD4 = MEMRQ + MEMNBY 3
                (MicroFields.MemNby, 3),
                (MicroFields.Wait, 6),                  // W,MEM
                (MicroFields.SeqTrue, (ulong)Sequencer.CodeNext));
            Compose(cpu.Cs, ScratchCs + 1,
                (MicroFields.AluTrue, 0x1F),            // ALU,ADIR
                (MicroFields.ASel, 0x80),               // A,DATA
                (MicroFields.DSel, 0x190),              // D,AM#20 (600B + 20B)
                (MicroFields.Wait, 4),                  // W,PMEM
                (MicroFields.SeqTrue, (ulong)Sequencer.CodeNext));

            cpu.Regs.Ea1 = 0x300;
            cpu.Regs.Dp = 0x77;                         // must be pushed to DP2 by DPARG
            mem.Write(0x304, 4, 0xDEADBEEF);

            cpu.Tick();                                 // issue the read at EA1+4
            Assert.That(cpu.Regs.MemData, Is.EqualTo(0xDEADBEEFu), "DATA register latched the read");
            Assert.That(cpu.Regs.Ea1, Is.EqualTo(0x304u), "EA1 latched the address-arithmetic output");
            Assert.That(cpu.Regs.Ea2, Is.EqualTo(0x304u), "EA2 latched too (no inhibit)");
            Assert.That(cpu.Regs.Dp, Is.EqualTo(4u), "DPARG: DP1 := argument");
            Assert.That(cpu.Regs.Dp2, Is.EqualTo(0x77u), "DPARG: DP1 pushed to DP2");

            cpu.Tick();                                 // consume via A,DATA
            Assert.That(cpu.Regs.Am[16], Is.EqualTo(0xDEADBEEFu), "AM#20 := memory data");
        }

        /// <summary>
        /// EA1INH keeps EA1 while EA2 still latches (guide ch.12: the inhibits gate
        /// the register clocks independently; word 000021B uses exactly this to
        /// keep the operand address across a scratch calculation).
        /// </summary>
        [Test]
        public void AddressArithmetic_Ea1Inh_Gates_The_Latch()
        {
            CpuND500UC cpu = ScratchCpu(out _);
            Compose(cpu.Cs, ScratchCs,
                (MicroFields.AaCtl, 6),                 // AA+AB
                (MicroFields.Aa, 1),                    // AA,EA1
                (MicroFields.Ab, 8),                    // AB,DPARG
                (MicroFields.ShortArgument, 8),
                (MicroFields.Ea1Inh, 1),                // EA1 clock inhibit
                (MicroFields.SeqTrue, (ulong)Sequencer.CodeNext));

            cpu.Regs.Ea1 = 0x1000;
            cpu.Tick();

            Assert.That(cpu.Regs.Ea1, Is.EqualTo(0x1000u), "EA1 held (inhibited)");
            Assert.That(cpu.Regs.Ea2, Is.EqualTo(0x1008u), "EA2 latched the output");
        }

        /// <summary>
        /// PASSAA + MEM,WR4: writes the ALU result (a register passed through
        /// ALU,ADIR) to the EA1 address - the shared instruction-exit shape of
        /// 001076-001110B ("write ALU result to memory operand (PASSAA AA,EA1)").
        /// </summary>
        [Test]
        public void PlainChannel_Write_PassAa()
        {
            CpuND500UC cpu = ScratchCpu(out ArrayMicroMemory mem);
            Compose(cpu.Cs, ScratchCs,
                (MicroFields.AluTrue, 0x1F),            // ALU,ADIR
                (MicroFields.ASel, 0x300),              // A,X#0
                (MicroFields.AaCtl, 4),                 // PASSAA
                (MicroFields.Aa, 1),                    // AA,EA1
                (MicroFields.MemRq, 1),                 // MEM,WR4
                (MicroFields.MemWr, 1),
                (MicroFields.MemNby, 3),
                (MicroFields.Wait, 6),                  // W,MEM
                (MicroFields.SeqTrue, (ulong)Sequencer.CodeNext));

            cpu.Regs.Ea1 = 0x400;
            cpu.Regs.X[0] = 0x11223344;
            cpu.Tick();

            Assert.That(mem.Read(0x400, 4), Is.EqualTo(0x11223344u), "mem[EA1] := X#0");
            Assert.That(cpu.Regs.MemoryWrites, Is.EqualTo(1));
        }

        /// <summary>
        /// C,MEM conditional memory reference (guide §9.4): the request only fires
        /// when the selected condition - evaluated against the PREVIOUS word's
        /// result - is true. False: skipped and counted; true: executed.
        /// </summary>
        [Test]
        public void PlainChannel_CMem_Gates_The_Request()
        {
            CpuND500UC cpu = ScratchCpu(out ArrayMicroMemory mem);
            // Word: C,MEM MEM,WR4 PASSAA AA,EA1 with ALU,ADIR A,X#0.
            Compose(cpu.Cs, ScratchCs,
                (MicroFields.AluTrue, 0x1F),
                (MicroFields.ASel, 0x300),
                (MicroFields.AaCtl, 4),
                (MicroFields.Aa, 1),
                (MicroFields.CMem, 1),                  // C,MEM
                (MicroFields.MemRq, 1),
                (MicroFields.MemWr, 1),
                (MicroFields.MemNby, 3),
                (MicroFields.SeqTrue, (ulong)Sequencer.CodeNext));

            cpu.Regs.Ea1 = 0x400;
            cpu.Regs.X[0] = 0x55667788;

            // Selected condition MZRO with MZro FALSE -> request skipped.
            cpu.State.CondSelected = Conditions.CondMZro;
            cpu.State.MZro = false;
            cpu.Tick();
            Assert.That(cpu.Regs.MemoryWrites, Is.Zero, "condition false: no request");
            Assert.That(cpu.Regs.MemoryRequestsSkipped, Is.EqualTo(1), "skip counted");
            Assert.That(mem.Read(0x400, 4), Is.Zero);

            // Same word with MZro TRUE -> request fires.
            cpu.State.Mpc = ScratchCs;
            cpu.State.MZro = true;
            cpu.Tick();
            Assert.That(cpu.Regs.MemoryWrites, Is.EqualTo(1), "condition true: request executed");
            Assert.That(mem.Read(0x400, 4), Is.EqualTo(0x55667788u));
        }

        /// <summary>
        /// The store map rows carry their evidence: BY/W/H `=:` all route to entry
        /// 000011B (semantic-verified). Fn/Dn `=:` were unmapped until 2026-09-04,
        /// when the opcode-map fill (G1-REGMOVE) read them off the words: no F or D
        /// word exists in the store block 000011B-000014B, so `Fn =:` shares the
        /// integer entry through ORT, and `Dn =:` takes the twins 000012B/000013B.
        /// Both now route, and the assertion below records that.
        /// </summary>
        [Test]
        public void DispatchMap_Store_Rows()
        {
            Assert.That(DispatchMap500.Lookup(0x20).Entry, Is.EqualTo((ushort)EntryStore), "Wn =: -> 011B");
            Assert.That(DispatchMap500.Lookup(0x20).StoreShape, Is.True);
            Assert.That(DispatchMap500.Lookup(0x1C).Entry, Is.EqualTo((ushort)EntryStore), "BYn =: -> 011B");
            Assert.That(DispatchMap500.Lookup(0xFC10).Entry, Is.EqualTo((ushort)EntryStore), "Hn =: -> 011B");
            Assert.That(DispatchMap500.Lookup(0x20).Grade, Is.EqualTo(MapGrade.SemanticVerified));
            Assert.That(DispatchMap500.Lookup(0x24).Entry, Is.EqualTo((ushort)EntryStore), "Fn =: -> 011B via ORT (mapped 2026-09-04)");
            Assert.That(DispatchMap500.Lookup(0x24).StoreShape, Is.True, "Fn =: is a store");
            Assert.That(DispatchMap500.Lookup(0x28).Entry, Is.EqualTo((ushort)0x00A), "Dn =: -> 012B (mapped 2026-09-04)");
        }
    }
}
