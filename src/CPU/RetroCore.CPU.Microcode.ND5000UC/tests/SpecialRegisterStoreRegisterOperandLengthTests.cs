//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// A special-register STORE with a REGISTER operand (`tha=: r3`, `tos=: r3`, `ote1=: r3`,
    /// `l=: r3` ...) retires after its own three bytes even when the bytes that follow it look
    /// like a memory operand - the STORE tail must not decode the next instruction as its
    /// operand.
    /// </summary>
    /// <remarks>
    /// B31 cause 5 (ND5000UC BUGS.md, 2026-09-27). State trace of CPU-STAT's heap helper on the
    /// ND-5000 harness, second pass through 0x08004149..: `tha=: r3` (FD CB D2 at 0x08004153)
    /// retires through READ_RFEND -> 000220 STORE; that STORE word formed EA0 = r3 + 0x6C from the
    /// NEXT instruction's bytes (`23 F6 6C  w4 =: r3.(0x6C)` at 0x08004156), NPC came out
    /// 0x0800415A, and both that store and the `ret` at 0x08004159 were skipped - execution fell
    /// into the trap handler's `entt` at 0x0800415A with no trap. In isolation the store's own
    /// length is right (RegisterRelativeDisplacementLengthTests), so the fixture is the PAIR:
    /// the special-register store first, then exactly the bytes that followed it live.
    /// </remarks>
    [TestFixture]
    public class SpecialRegisterStoreRegisterOperandLengthTests
    {
        private const uint Program = 0x5000;

        private static CpuND5000UC CreateRunner()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(256 * 1024);
            cpu.Regs.P = Program;
            cpu.State.Mpc = 130;   // 0o202 NOOP
            cpu.StopOnTrapIdle = true;
            return cpu;
        }

        [TestCase(0xCB, TestName = "tha_store_r3_then_w4_store_r3_disp")]   // THA=: 0FDCBH
        [TestCase(0xC9, TestName = "tos_store_r3_then_w4_store_r3_disp")]   // TOS=: 0FDC9H
        [TestCase(0xC5, TestName = "ote1_store_r3_then_w4_store_r3_disp")]  // OTE1=: 0FDC5H
        [TestCase(0x3C, TestName = "l_store_r3_then_w4_store_r3_disp")]     // L=:   0FD3CH
        public void SpecialRegisterStore_RegisterOperand_DoesNotEatTheNextInstruction(int secondOpcodeByte)
        {
            CpuND5000UC cpu = CreateRunner();
            // FD xx D2  <special>=: r3 ; 23 F6 6C  w4 =: r3.(0x6C) ; 80 ret ; BC ...  (CPU-STAT 0x08004153..)
            byte[] code = { 0xFD, (byte)secondOpcodeByte, 0xD2, 0x23, 0xF6, 0x6C, 0x80, 0x03 };
            for (int i = 0; i < code.Length; i++) cpu.Memory!.Write(Program + (uint)i, 1, code[i]);
            cpu.Regs.Wrf[2] = 0x3200;   // r3 -> RAM, so the following store has a real target

            cpu.StepOneMacroInstruction();               // the NOOP the CPU is parked on
            int ticks = cpu.StepOneMacroInstruction();   // the special-register store
            TestContext.Out.WriteLine($"0xFD{secondOpcodeByte:X2} D2: retired after {ticks} ticks, P=0x{cpu.Regs.P:X8} Npc=0x{cpu.Regs.Npc:X8} EA0=0x{cpu.Regs.Ea[0]:X8}");

            // Npc is the start of the NEXT instruction; the store is 3 bytes, so the next
            // instruction starts at Program+3. (P at the boundary trails by the prefetch.)
            Assert.That(cpu.Regs.Npc, Is.EqualTo(Program + 3u),
                $"the store must hand over at Program+3 (the `w4 =: r3.(0x6C)`); Npc=0x{cpu.Regs.Npc:X8} means bytes of the next instruction were consumed as an operand");
        }

        /// <summary>
        /// The live prefix: `tos:= $mem` (LOATOS, memory operand) then `tha=: r3` then the store
        /// and the `ret` - each hand-over checked. CPU-STAT 0x0800414C..0x08004159 with the
        /// absolute address moved into this bed's RAM.
        /// </summary>
        [Test]
        public void TosLoadFromMemory_ThenThaStoreToRegister_ThenStore_ThenRet_HandOverAtEachBoundary()
        {
            CpuND5000UC cpu = CreateRunner();
            byte[] code =
            {
                0xFD, 0xBD, 0xC4, 0x00, 0x00, 0x60, 0x00,   // tos:= $0x6000        (7)  -> +7
                0xFD, 0xCB, 0xD2,                           // tha=: r3             (3)  -> +10
                0x23, 0xF6, 0x6C,                           // w4 =: r3.(0x6C)      (3)  -> +13
                0x80,                                       // ret                  (1)  -> +14
                0xBC, 0xCE, 0x00, 0xDC, 0xCE, 0x03, 0x00,   // entt $0xDC,$0x300 (never reached here)
                0x03,
            };
            for (int i = 0; i < code.Length; i++) cpu.Memory!.Write(Program + (uint)i, 1, code[i]);
            cpu.Memory!.Write(0x6000, 4, 0x00001A28);
            cpu.Regs.Wrf[2] = 0x3200;   // r3 -> RAM
            cpu.Regs.B = 0x2000;        // a real frame for the ret: PREVB at B+0, RETA at B+4
            cpu.Memory!.Write(0x2000 + 0, 4, 0x00001000);
            cpu.Memory!.Write(0x2000 + 4, 4, 0x00007000);
            cpu.Memory!.Write(0x7000, 1, 0x03);

            cpu.StepOneMacroInstruction();   // parked NOOP
            // Word-by-word state trace of the three instructions (observational, for the fix).
            string tracePath = Path.Combine(System.Environment.GetEnvironmentVariable("TEMP") ?? ".", "tha-store-seq-trace.log");
            MicroStateTrace seqTrace = MicroStateTrace.ToFile(tracePath, System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd5000Microcode"), "MICRO-5800-B30.LABE"));
            cpu.StateTrace = seqTrace;
            // After the third instruction the store's G,OOPS dispatches the ret, which transfers to RETA.
            uint[] expectNpc = { Program + 7, Program + 10, 0x7000 };
            string[] names = { "tos:= $0x6000", "tha=: r3", "w4 =: r3.(0x6C)" };
            for (int k = 0; k < 3; k++)
            {
                int ticks = cpu.StepOneMacroInstruction();
                TestContext.Out.WriteLine($"{names[k]}: {ticks} ticks, Npc=0x{cpu.Regs.Npc:X8} P=0x{cpu.Regs.P:X8} EA0=0x{cpu.Regs.Ea[0]:X8} X3=0x{cpu.Regs.Wrf[2]:X8}");
                if (cpu.Regs.Npc != expectNpc[k])
                {
                    cpu.StateTrace = null; seqTrace.Flush(); seqTrace.Dispose();
                    Assert.Fail($"after `{names[k]}` the next instruction must start at 0x{expectNpc[k]:X8}, Npc=0x{cpu.Regs.Npc:X8} - trace in {tracePath}");
                }
            }
            cpu.StateTrace = null; seqTrace.Flush(); seqTrace.Dispose();
        }

        /// <summary>
        /// Which state carries the extra byte: the special-register store right before, or the
        /// store instruction itself? Three prefixes, same `23 F6 6C 80 BC` after.
        /// </summary>
        [TestCase(new byte[] { 0xFD, 0xCB, 0xD2 }, 3, TestName = "prefix_tha_store_r3")]
        [TestCase(new byte[] { 0xFD, 0xCB, 0xD2, 0x03 }, 4, TestName = "prefix_tha_store_r3_then_noop")]
        [TestCase(new byte[] { 0x0E, 0xD2 }, 2, TestName = "prefix_w3_load_r3")]
        [TestCase(new byte[] { 0xFD, 0xC9, 0xD2 }, 3, TestName = "prefix_tos_store_r3")]
        public void StoreAfterPrefix_HandsOverAtThreeBytes(byte[] prefix, int prefixLen)
        {
            CpuND5000UC cpu = CreateRunner();
            byte[] tail = { 0x23, 0xF6, 0x6C, 0x80, 0xBC, 0xCE, 0x00, 0xDC, 0xCE, 0x03, 0x00, 0x03 };
            for (int i = 0; i < prefix.Length; i++) cpu.Memory!.Write(Program + (uint)i, 1, prefix[i]);
            for (int i = 0; i < tail.Length; i++) cpu.Memory!.Write(Program + (uint)prefix.Length + (uint)i, 1, tail[i]);
            cpu.Regs.Wrf[2] = 0x3200;
            // A real frame under B (PREVB and RETA non-zero) with a NOOP to land on: the `ret`
            // after the store is dispatched by the store's own G,OOPS and its stand-in transfers
            // there. With PREVB = 0 the stand-in takes the underflow arm and the RET is a no-op -
            // that is what the live run showed, because the frame's page had faulted under ENTS.
            cpu.Regs.B = 0x2000;
            cpu.Memory!.Write(0x2000 + 0, 4, 0x00001000);
            cpu.Memory!.Write(0x2000 + 4, 4, 0x00007000);
            cpu.Memory!.Write(0x7000, 1, 0x03);

            cpu.StepOneMacroInstruction();   // parked NOOP
            int steps = prefixLen == 4 ? 2 : 1;   // prefix instructions
            for (int k = 0; k < steps; k++) cpu.StepOneMacroInstruction();
            uint storeStart = Program + (uint)prefixLen;
            Assert.That(cpu.Regs.Npc, Is.EqualTo(storeStart), "the prefix must hand over exactly at the store");
            int ticks = cpu.StepOneMacroInstruction();   // the store, whose G,OOPS dispatches the ret
            TestContext.Out.WriteLine($"prefix {BitConverter.ToString(prefix)}: store took {ticks} ticks, Npc=0x{cpu.Regs.Npc:X8} B=0x{cpu.Regs.B:X8} EA0=0x{cpu.Regs.Ea[0]:X8}");
            Assert.That(cpu.Regs.Npc, Is.EqualTo(0x7000u), $"the store hands over to the ret, which must transfer to RETA; Npc=0x{cpu.Regs.Npc:X8}");
            Assert.That(cpu.Regs.B, Is.EqualTo(0x1000u), "the ret restores PREVB");
        }

        /// <summary>Does the byte AFTER the store matter? Same store, no prefix, four followers.</summary>
        [TestCase(new byte[] { 0x03, 0x03 }, TestName = "store_then_noop")]
        [TestCase(new byte[] { 0x80, 0x03 }, TestName = "store_then_ret")]
        [TestCase(new byte[] { 0xBC, 0xCE, 0x00, 0xDC, 0xCE, 0x03, 0x00 }, TestName = "store_then_entt")]
        [TestCase(new byte[] { 0x0C, 0xD2, 0x03 }, TestName = "store_then_w1_load")]
        public void Store_HandsOverAtThreeBytes_WhateverFollows(byte[] follower)
        {
            CpuND5000UC cpu = CreateRunner();
            byte[] store = { 0x23, 0xF6, 0x6C };
            for (int i = 0; i < store.Length; i++) cpu.Memory!.Write(Program + (uint)i, 1, store[i]);
            for (int i = 0; i < follower.Length; i++) cpu.Memory!.Write(Program + 3u + (uint)i, 1, follower[i]);
            cpu.Regs.Wrf[2] = 0x3200;
            // A real frame under B: PREVB and RETA both non-zero, so a RET follower must TRANSFER
            // (the stand-in's PREVB==0 arm is the stack-underflow sentinel, not a return).
            cpu.Regs.B = 0x2000;
            cpu.Memory!.Write(0x2000 + 0, 4, 0x00001000);
            cpu.Memory!.Write(0x2000 + 4, 4, 0x00007000);
            cpu.Memory!.Write(0x7000, 1, 0x03);   // a NOOP to land on after the RET
            cpu.StepOneMacroInstruction();   // parked NOOP
            int ticks = cpu.StepOneMacroInstruction();   // the store
            TestContext.Out.WriteLine($"follower {BitConverter.ToString(follower)}: store took {ticks} ticks, Npc=0x{cpu.Regs.Npc:X8} P=0x{cpu.Regs.P:X8} B=0x{cpu.Regs.B:X8} EA0=0x{cpu.Regs.Ea[0]:X8}");
            if (follower[0] == 0x80)
            {
                // The store hands over to the RET, whose stand-in runs at that same dispatch and
                // returns to RETA: the next dispatched instruction is at 0x7000 with B = PREVB.
                Assert.That(cpu.Regs.Npc, Is.EqualTo(0x7000u), $"RET after the store must transfer to RETA; Npc=0x{cpu.Regs.Npc:X8}");
                Assert.That(cpu.Regs.B, Is.EqualTo(0x1000u), "RET restores PREVB");
            }
            else
            {
                Assert.That(cpu.Regs.Npc, Is.EqualTo(Program + 3u), $"Npc=0x{cpu.Regs.Npc:X8}");
            }
        }
    }
}
