//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// PSHS, PSHU, PULS and PULU with every postbyte: the registers, their order, the bytes in memory and the cycles.
    /// Source: Motorola, MC6809-MC6809E Microprocessor Programming Manual, M6809PM(AD), 1981, pages A-53 to A-56, and
    /// page D-4 note 4 for the cycles.
    /// </summary>
    [TestFixture]
    public sealed class MC6809PushPullTests : CpuMC6809TestFixture
    {
        private const ushort Program = 0x0400;

        // Not at Program, so that the pulled PC and the next instruction differ.
        private const ushort PullProgram = 0x0500;

        private const ushort StackTop = 0x3000;
        private const byte Flags = 0xA5;

        // The bytes of a full frame from the lowest address up, and the postbyte bit each belongs to.
        private static readonly byte[] _frame = { Flags, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0x04, 0x02 };
        private static readonly int[] _bitOfFrameByte = { 0, 1, 2, 3, 4, 4, 5, 5, 6, 6, 7, 7 };

        private void SetRegisters(bool user)
        {
            cpu.Registers.CC = (CCFlags)Flags;
            cpu.Registers.A = 0x11;
            cpu.Registers.B = 0x22;
            cpu.Registers.DP = 0x33;
            cpu.Registers.X = 0x4455;
            cpu.Registers.Y = 0x6677;
            cpu.Registers.S = user ? (ushort)0x8899 : StackTop;
            cpu.Registers.U = user ? StackTop : (ushort)0x8899;
        }

        // The bytes of the named registers, lowest address first.
        private static List<byte> NamedBytes(int postByte)
        {
            List<byte> bytes = new List<byte>();
            for (int i = 0; i < _frame.Length; i++)
            {
                if ((postByte >> _bitOfFrameByte[i]) % 2 == 1) bytes.Add(_frame[i]);
            }
            return bytes;
        }

        /// <summary>
        /// A push writes from the high address down, one byte at a time. The pushed PC is that of the next instruction.
        /// </summary>
        [Test]
        public void Push_EveryPostByte([Values(false, true)] bool user)
        {
            LogicalAccessNotes notes = new LogicalAccessNotes();
            cpu.WatchLogicalAccesses(notes.Note);
            for (int postByte = 0; postByte < 0x100; postByte++)
            {
                SetRegisters(user);
                int cycles = LoadAndExecuteAt(Program, (byte)(user ? 0x36 : 0x34), (byte)postByte);

                List<byte> bytes = NamedBytes(postByte);
                int bottom = StackTop - bytes.Count;
                string expected = "";
                for (int i = bytes.Count - 1; i >= 0; i--) expected += $" W{bottom + i:X4}={bytes[i]:X2}";
                Assert.That(notes.Take(), Is.EqualTo(expected.Trim()), $"postbyte {postByte:X2}");
                Assert.That(user ? cpu.Registers.U : cpu.Registers.S, Is.EqualTo((ushort)bottom));
                Assert.That(user ? cpu.Registers.S : cpu.Registers.U, Is.EqualTo((ushort)0x8899));
                Assert.That(cpu.Registers.CC, Is.EqualTo((CCFlags)Flags), "a push does not touch the flags");
                Assert.That(cycles, Is.EqualTo(5 + bytes.Count));
            }
        }

        /// <summary>
        /// A pull reads from the low address up and changes only the named registers.
        /// </summary>
        [Test]
        public void Pull_EveryPostByte([Values(false, true)] bool user)
        {
            LogicalAccessNotes notes = new LogicalAccessNotes();
            cpu.WatchLogicalAccesses(notes.Note);
            for (int postByte = 0; postByte < 0x100; postByte++)
            {
                List<byte> bytes = NamedBytes(postByte);
                string expected = "";
                for (int i = 0; i < bytes.Count; i++)
                {
                    bus.Memory[StackTop + i] = bytes[i];
                    expected += $" R{StackTop + i:X4}={bytes[i]:X2}";
                }
                cpu.Registers.CC = CCFlags.None;
                cpu.Registers.D = 0;
                cpu.Registers.DP = 0;
                cpu.Registers.X = 0;
                cpu.Registers.Y = 0;
                cpu.Registers.S = user ? (ushort)0 : StackTop;
                cpu.Registers.U = user ? StackTop : (ushort)0;

                int cycles = LoadAndExecuteAt(PullProgram, (byte)(user ? 0x37 : 0x35), (byte)postByte);

                string what = $"postbyte {postByte:X2}";
                Assert.That(notes.Take(), Is.EqualTo(expected.Trim()), what);
                Assert.That((byte)cpu.Registers.CC, Is.EqualTo(Named(postByte, 0, Flags)), what);
                Assert.That(cpu.Registers.A, Is.EqualTo(Named(postByte, 1, 0x11)), what);
                Assert.That(cpu.Registers.B, Is.EqualTo(Named(postByte, 2, 0x22)), what);
                Assert.That(cpu.Registers.DP, Is.EqualTo(Named(postByte, 3, 0x33)), what);
                Assert.That(cpu.Registers.X, Is.EqualTo(Named(postByte, 4, 0x4455)), what);
                Assert.That(cpu.Registers.Y, Is.EqualTo(Named(postByte, 5, 0x6677)), what);
                Assert.That(user ? cpu.Registers.S : cpu.Registers.U, Is.EqualTo(Named(postByte, 6, 0x8899)), what);
                Assert.That(cpu.Registers.PC, Is.EqualTo(postByte >= 0x80 ? Program + 2 : PullProgram + 2), what);
                Assert.That(user ? cpu.Registers.U : cpu.Registers.S, Is.EqualTo((ushort)(StackTop + bytes.Count)), what);
                Assert.That(cycles, Is.EqualTo(5 + bytes.Count), what);
            }
        }

        private static int Named(int postByte, int bit, int value) => (postByte >> bit) % 2 == 1 ? value : 0;

        /// <summary>
        /// The names for a listing. Bit 6 is U on the hardware stack and S on the user stack (Figure 2-1, page 2-2).
        /// </summary>
        [TestCase(MC6809Instructionset.Stack.SystemStack, 0xFF, "CC A B DP X Y U PC")]
        [TestCase(MC6809Instructionset.Stack.UserStack, 0xFF, "CC A B DP X Y S PC")]
        [TestCase(MC6809Instructionset.Stack.SystemStack, 0x22, "A Y")]
        [TestCase(MC6809Instructionset.Stack.UserStack, 0x00, "")]
        public void PostByteNames(MC6809Instructionset.Stack stack, int postByte, string names)
        {
            Assert.That(MC6809Instructionset.DecodePullPushPostByte(stack, (byte)postByte), Is.EqualTo(names));
        }
    }
}
