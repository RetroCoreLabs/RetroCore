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
    /// MILESTONE 10 (part 1): SINTRAN's swapper LOAD RHYTHM through the real
    /// CONT-STORE-10611 mailbox handlers - 14B RESIWR image chunks, 12B
    /// CacheControl (parameter 147717B), 17B 3DEPR deposits, 21B 3WREG register
    /// block, the 22B no-handler error answer, and the cold-start MICFU=0
    /// message. Everything executes the REAL microcode; the tests pin the
    /// carved handler semantics (carve 2026-08-11, MICFU dispatch 007615-007720).
    /// </summary>
    /// <remarks>
    /// <para><b>The carved dispatch</b>: header fetch 007615-007631 (link,
    /// N5STA, SENDE, X5CPU -&gt; AM#22 + ND-100 word 0, X5ACT, MICFU), AL#25
    /// (the answer status) preloaded 3 at 007630, CAR := MICFU (007632), range
    /// check MICFU &gt; 50B -&gt; answer 4 (007633/007634), JMPREL to the table
    /// 007636+fn (007635 also increments AM#22 := X5CPU + 1). Table rows:
    /// fn 0 = `NEXT` falls into fn 1 (3RMICV) - <b>an all-zero-MICFU message is
    /// answered benignly with the microcode version</b>; 12B -&gt; 010307; 14B
    /// -&gt; 010063; 17B -&gt; 011533; 21B -&gt; 011561; 22B -&gt; the error stub
    /// 007740 (<b>no 22B handler exists in this image</b> - N5STA := 4).
    /// All answering handlers exit through the shared answer block 011405
    /// (N5STA := AL#25, finished, link walk, queue-empty exit).</para>
    /// <para><b>14B RESIWR message layout (carved 010041-010057)</b>: HW 7-10B
    /// = 32-bit ND-500 destination BYTE address (into DP, biased -4 for the
    /// AA+AB/DPARG/4 auto-increment); HW 11B-12B = 32-bit ND-100 buffer
    /// address (into MAR - an ND-100 WORD address, the MAR's native unit);
    /// HW 13B = BYTE count (words looped 32 bits per DMA pair, count&amp;2
    /// halfword tail).</para>
    /// <para><b>17B 3DEPR (carved 011533-011544)</b>: HW 7 = register-block
    /// index, HW 10B-11B = 32-bit value; cell address = LARG(007773) +
    /// ((X5CPU+1) &lt;&lt; 8) + index*4 (AM#22 was incremented at dispatch;
    /// LARG = 0 in this image). The live SINTRAN deposit triple: index 0 (P)
    /// := 0x08000004, 16 (ST1 = the S1 slot) := 2, 33 (the ctx 204B TE cell)
    /// := 0x08000000.</para>
    /// <para><b>21B 3WREG (carved 011561-011574)</b>: HW 7 = first register
    /// index, HW 10B = count, HW 11B-12B = 32-bit ND-100 buffer address; the
    /// loop DMA-reads one 32-bit value at a time into consecutive context
    /// cells through the same 011542 store sub.</para>
    /// </remarks>
    [TestFixture]
    public class SwapperLoadRhythmTests
    {
        private const int IdleLow = 0x120C;             // 011014B
        private const int IdleHigh = 0x1211;            // 011021B
        private const uint MsgBase = 0x40;              // message block at ND-100 word 100B
        private const ushort X5Cpu = 0;                 // the live LOAD-SWAPPER value
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;    // 011542: LARG(0) + (X5CPU+1)<<8

        /// <summary>Boots the real init path to IDLE with a fresh 3022 model
        /// and (optionally) ND-500 memory attached.</summary>
        private static CpuND500UC BootToIdle(out Nd3022Model nd3022, out ArrayMicroMemory mem)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model(memoryWords: 0x10000);
            cpu.IoSink = nd3022;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);
            mem = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = mem;
            return cpu;
        }

        /// <summary>
        /// Stages one end-of-chain message (offsets pinned by the carved header
        /// fetch 007615-007631), activates, and runs the mailbox cycle back to
        /// IDLE.
        /// </summary>
        private static void SendMessage(CpuND500UC cpu, Nd3022Model nd3022, ushort micfu,
            ushort[]? paramWords = null, long budget = 20000)
        {
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;                    // link = -1 (end of chain)
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;                         // N5STA = 1 (MSGN500)
            m[MsgBase + 3] = 0;                         // SENDE
            m[MsgBase + 4] = X5Cpu;                     // X5CPU
            m[MsgBase + 5] = 0;                         // X5ACT
            m[MsgBase + 6] = micfu;                     // MICFU
            for (uint i = 7; i < 32; i++)
            {
                m[MsgBase + i] = 0;
            }
            if (paramWords != null)
            {
                for (uint i = 0; i < paramWords.Length; i++)
                {
                    m[MsgBase + 7 + i] = paramWords[i];
                }
            }
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 |= 1u << 5;                     // the activate trap bit (NEC-01 §3.17.3)

            const int ActivateEntry = 0xF78;            // 007570B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, budget), Is.True,
                $"MICFU {Convert.ToString(micfu, 8)}B cycle must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// MICFU = 0 (the cold-start / not-yet-written message): the carved fn-0
        /// table slot (007636) is a bare `NEXT` that FALLS INTO the 3RMICV
        /// handler - the message is answered benignly (N5STA = 3) with the
        /// microcode version 24563B (= 10611) at HW 7. The engine must never
        /// park on it.
        /// </summary>
        [Test]
        public void Micfu0_ZeroFunction_AnswersBenignly_WithMicrocodeVersion()
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out _);
            SendMessage(cpu, nd3022, micfu: 0);

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 (ANSWER) - benign, never parked");
            Assert.That(m[MsgBase + 7], Is.EqualTo((ushort)0x2973),
                "HW 7 = 24563B = 10611 - the fn-0 slot falls through into 3RMICV (carve 007636 `NEXT`)");
            Assert.That(nd3022.Status & Nd3022Model.StatusFinished, Is.Not.Zero, "finished up");
            Assert.That(nd3022.Status & Nd3022Model.StatusBusy, Is.Zero, "busy down at the queue-empty exit");

            // And IDLE is stable afterwards.
            for (int i = 0; i < 50; i++)
            {
                cpu.Tick();
                Assert.That((int)cpu.State.Mpc, Is.InRange(IdleLow, IdleHigh), "must stay in IDLE");
            }
        }

        /// <summary>
        /// MICFU = 12B CacheControl with the live parameter 147717B: the carved
        /// handler (010307 -&gt; sub 010312) consumes the parameter as 4-bit
        /// fields into the cache-clear/config strobes (ICLCACH/DCLCACH/
        /// DCON0/ICON0 - no-op destinations in a cache-less engine), polls
        /// DSTS1/ISTS1 &amp; 17B == 0 (both read 0 here - the clears are
        /// instantaneous), and ANSWERS 3. Rejecting this message is the
        /// documented way to loop SINTRAN's "Loading Swapper" forever.
        /// </summary>
        [Test]
        public void Micfu12_CacheControl_147717_IsAnswered()
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out _);
            SendMessage(cpu, nd3022, micfu: 0x0A, paramWords: new ushort[] { 0xCFCF });   // 12B, param 147717B

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 - the 12B handler ANSWERS (never error 4)");
            Assert.That(cpu.ExecCount[0x10C7], Is.GreaterThan(0), "010307B: the carved 12B handler head executed");
            Assert.That(cpu.ExecCount[0x10CA], Is.GreaterThan(0), "010312B: the cache-control subroutine executed");
            Assert.That(nd3022.Status & Nd3022Model.StatusFinished, Is.Not.Zero, "finished up");
        }

        /// <summary>
        /// MICFU = 14B RESIWR: the carved DMA loop (010041-010057) copies an
        /// ND-100 buffer into ND-500 memory - 32 bits per DMA pair at the
        /// auto-incrementing DP, plus the halfword tail. Byte-exact delivery
        /// asserted, including an odd chunk size (count &amp; 2 tail).
        /// </summary>
        [Test]
        public void Micfu14_Resiwr_DeliversBytesToNd500Memory()
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out ArrayMicroMemory mem);

            // Source: 38 bytes of pattern at ND-100 word 0x200; dest 0x8000.
            const uint SrcWord = 0x200;
            const uint DestByte = 0x8000;
            const int CountBytes = 38;                  // 9 words + halfword tail
            ushort[] src = nd3022.Nd100Memory;
            for (int i = 0; i < CountBytes / 2; i++)
            {
                src[SrcWord + (uint)i] = (ushort)(0xA100 + i);
            }

            SendMessage(cpu, nd3022, micfu: 0x0C, paramWords: new ushort[]
            {
                (ushort)(DestByte >> 16), (ushort)(DestByte & 0xFFFF),     // HW 7-10B: ND-500 dest byte address
                (ushort)(SrcWord >> 16), (ushort)(SrcWord & 0xFFFF),       // HW 11B-12B: ND-100 WORD address -> MAR
                CountBytes,                                                // HW 13B: byte count
            });

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 - RESIWR answered");
            Assert.That(cpu.ExecCount[0x1021], Is.GreaterThan(0), "010041B: the carved RESIWR body head executed");
            for (int i = 0; i < CountBytes / 2; i++)
            {
                uint at = DestByte + (uint)(i * 2);
                uint got = mem.Read(at, 2);
                Assert.That(got, Is.EqualTo(0xA100u + (uint)i),
                    $"ND-500 halfword at 0x{at:X} - big-endian byte-exact delivery");
            }
            Assert.That(mem.Read(DestByte + CountBytes, 2), Is.Zero, "nothing written past the count");
        }

        /// <summary>
        /// MICFU = 17B 3DEPR: the live SINTRAN deposit triple lands in the
        /// process-0 context block cells at (X5CPU+1)*400B + index*4 - the
        /// carved 011542 store sub (AM#22 &lt;&lt; 8 + LARG 0 + index*4).
        /// </summary>
        [Test]
        public void Micfu17_Deposits_WriteContextCells()
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out ArrayMicroMemory mem);

            // The live triple (mailbox catalog / servicer trace 2026-07-27).
            SendMessage(cpu, nd3022, micfu: 0x0F, paramWords: new ushort[] { 0, 0x0800, 0x0004 });     // index 0 (P) := 0x08000004
            Assert.That(nd3022.Nd100Memory[MsgBase + 2], Is.EqualTo((ushort)3), "deposit 1 answered");
            SendMessage(cpu, nd3022, micfu: 0x0F, paramWords: new ushort[] { 16, 0x0000, 0x0002 });    // index 16 (ST1/S1 slot) := 2
            SendMessage(cpu, nd3022, micfu: 0x0F, paramWords: new ushort[] { 33, 0x0800, 0x0000 });    // index 33 (ctx 204B TE cell) := 0x08000000

            Assert.That(mem.Read(CtxBase + 0, 4), Is.EqualTo(0x08000004u), "ctx slot 0 = P := the swapper entry");
            Assert.That(mem.Read(CtxBase + 16 * 4, 4), Is.EqualTo(2u), "ctx cell 100B = the S1 slot := 2");
            Assert.That(mem.Read(CtxBase + 33 * 4, 4), Is.EqualTo(0x08000000u), "ctx cell 204B (TE) := 0x08000000");
            Assert.That(cpu.ExecCount[0x135B], Is.GreaterThan(0), "011533B: the carved 17B handler executed");
        }

        /// <summary>
        /// MICFU = 21B 3WREG: a register image (first register, count, ND-100
        /// buffer) is copied into consecutive context cells through the same
        /// carved store sub - SINTRAN's bulk register delivery.
        /// </summary>
        [Test]
        public void Micfu21_Wreg_CopiesRegisterImageIntoContext()
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out ArrayMicroMemory mem);

            const uint BufWord = 0x300;                 // ND-100 word address of the image
            ushort[] src = nd3022.Nd100Memory;
            // Three 32-bit values, high halfword first (the DMA pair order).
            uint[] values = { 0x08000004u, 0x11223344u, 0xCAFEBABEu };
            for (int i = 0; i < values.Length; i++)
            {
                src[BufWord + (uint)(i * 2)] = (ushort)(values[i] >> 16);
                src[BufWord + (uint)(i * 2) + 1] = (ushort)(values[i] & 0xFFFF);
            }

            SendMessage(cpu, nd3022, micfu: 0x11, paramWords: new ushort[]
            {
                0,                                      // HW 7: first register index
                3,                                      // HW 10B: count
                (ushort)(BufWord >> 16), (ushort)(BufWord & 0xFFFF),   // HW 11B-12B: ND-100 buffer
            });

            Assert.That(nd3022.Nd100Memory[MsgBase + 2], Is.EqualTo((ushort)3), "3WREG answered");
            Assert.That(mem.Read(CtxBase + 0, 4), Is.EqualTo(values[0]), "ctx slot 0 (P)");
            Assert.That(mem.Read(CtxBase + 4, 4), Is.EqualTo(values[1]), "ctx slot 1 (L)");
            Assert.That(mem.Read(CtxBase + 8, 4), Is.EqualTo(values[2]), "ctx slot 2 (B)");
            Assert.That(cpu.ExecCount[0x1371], Is.GreaterThan(0), "011561B: the carved 21B handler executed");
        }

        /// <summary>
        /// MICFU = 22B: NO handler exists in this image (table slot 007660 is
        /// the error stub) - the message is answered N5STA = 4 (5ERANSWER),
        /// never executed, never parked. Matches the live observation that
        /// 22B StartProcessZero is SINTRAN's watchdog bookkeeping, not a start.
        /// </summary>
        [Test]
        public void Micfu22_NoHandler_AnswersError4()
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out _);
            SendMessage(cpu, nd3022, micfu: 0x12);      // 22B

            Assert.That(nd3022.Nd100Memory[MsgBase + 2], Is.EqualTo((ushort)4),
                "N5STA = 4 (5ERANSWER) - the carved error stub 007740 (AL#25 := 4)");
            Assert.That(nd3022.Status & Nd3022Model.StatusFinished, Is.Not.Zero, "finished up - clean answer, no park");
        }

        /// <summary>
        /// Function 16B, register examine: the word of the register block with the number in link.07 comes back in link.10 and link.11
        /// (guide ND-05.012.01, 13.10; microprogram 011520B to 011532B).
        /// </summary>
        [Test]
        public void Micfu16_Examine_ReturnsTheRegister()
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(CtxBase + i * 4, 4, 0xA0B0C000u + i);
            }

            SendMessage(cpu, nd3022, micfu: 0x0E, paramWords: new ushort[] { 2, 0x5555, 0x5555, 0x5555 });
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            Assert.That(m[MsgBase + 7], Is.EqualTo((ushort)2), "the register number stays");
            Assert.That(m[MsgBase + 8], Is.EqualTo((ushort)0xA0B0), "link.10, the high half");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)0xC002), "link.11, the low half");
            Assert.That(m[MsgBase + 10], Is.EqualTo((ushort)0x5555), "the word after the answer");
            Assert.That(cpu.ExecCount[0x1350], Is.GreaterThan(0), "011520B");
        }

        /// <summary>
        /// Function 20B, register read: the number of registers in link.10, from the one in link.07, go to the ND-100 memory at the address
        /// in link.11 and link.12, high half first (guide ND-05.012.01, 13.12; microprogram 011545B to 011560B).
        /// </summary>
        [Test]
        public void Micfu20_Rreg_CopiesRegistersToTheNd100()
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(CtxBase + i * 4, 4, 0xA0B0C000u + i);
            }

            const uint BufWord = 0x300;
            ushort[] m = nd3022.Nd100Memory;
            m[BufWord + 6] = 0x5555;
            SendMessage(cpu, nd3022, micfu: 0x10, paramWords: new ushort[] { 2, 3, (ushort)(BufWord >> 16), (ushort)(BufWord & 0xFFFF) });
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            for (uint i = 0; i < 3; i++)
            {
                Assert.That(m[BufWord + i * 2], Is.EqualTo((ushort)0xA0B0), $"register {2 + i}, the high half");
                Assert.That(m[BufWord + i * 2 + 1], Is.EqualTo((ushort)(0xC002 + i)), $"register {2 + i}, the low half");
            }

            Assert.That(m[BufWord + 6], Is.EqualTo((ushort)0x5555), "the word after the last register");
            Assert.That(cpu.ExecCount[0x1365], Is.GreaterThan(0), "011545B");
        }

        /// <summary>
        /// A function value that has no function gets status 4, "error return from ND-500" (guide ND-05.012.01, 13.1), and the rest of
        /// the block stays as it was. The table of the microprogram (007636B on) sends the values it does not know to 007740B, and a
        /// value above 50B is turned away before the table (007633B and 007634B).
        /// </summary>
        /// <param name="function">
        /// The function value.
        /// </param>
        [TestCase((ushort)0x02)]
        [TestCase((ushort)0x1F)]
        [TestCase((ushort)0x28)]
        [TestCase((ushort)0x29)]
        public void FunctionWithoutAMeaning_IsAnErrorReturn(ushort function)
        {
            CpuND500UC cpu = BootToIdle(out Nd3022Model nd3022, out _);
            SendMessage(cpu, nd3022, micfu: function, paramWords: new ushort[] { 2, 3, 0, 0x300 });
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)4), "status");
            Assert.That(m[MsgBase + 6], Is.EqualTo(function));
            Assert.That(m[MsgBase + 7], Is.EqualTo((ushort)2));
            Assert.That(m[MsgBase + 8], Is.EqualTo((ushort)3));
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)0));
            Assert.That(m[MsgBase + 10], Is.EqualTo((ushort)0x300));
            Assert.That(nd3022.Status & Nd3022Model.StatusFinished, Is.Not.Zero, "finished");
        }
    }
}
