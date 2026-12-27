//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// WEXT, REXT, CLINIT and CLREAD - the '87 extensions a second ND-5000 CPU needs.
    /// <para>
    /// ND-05.009.4 sections 16.28 (REXT), 16.29 (WEXT), 15.17 (CLINIT) and 15.18 (CLREAD).
    /// MEASURED 11-OCT-2026 in nd100x/nd500x: the swapper of SINTRAN III VSX/500 L executes
    /// WEXT and CLREAD as soon as a process is placed on a second ND-5000 CPU.
    /// </para>
    /// <para>
    /// The bytes are written out, not assembled: FF EC+n-1 40 is "Wn WEXT b.0" and
    /// FF E8+n-1 40 is "Wn REXT b.0", where operand byte 40 is b.0 - the device number is the
    /// word at B+0. FF 1E is CLINIT and FF 1F is CLREAD. The same bytes are what
    /// nd500x/test/test_wext_clock.c executes.
    /// </para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    public class TestND500_WextRextClock : ND500InstructionTestBase
    {
        private const uint DATA_B = TEST_DATA_ADDRESS;

        private readonly List<ushort> written = new List<ushort>();

        private void Run(byte[] code, uint device, bool privileged)
        {
            WriteInstruction(TEST_CODE_ADDRESS, code);
            WriteWord(DATA_B, device);
            regs.B = DATA_B;
            regs.ST.PIA = privileged;
            ExecuteInstruction(TEST_CODE_ADDRESS);
        }

        /// <summary>An ND-5000 with something listening on the ACCP input buffer.</summary>
        private void AttachAccp()
        {
            written.Clear();
            cpu.Generation = Nd500Generation.ND5000;
            cpu.TagWritten += value => written.Add(value);
        }

        private uint ReadRegister(int n)
        {
            switch (n)
            {
                case 1: return regs.I1;
                case 2: return regs.I2;
                case 3: return regs.I3;
                default: return regs.I4;
            }
        }

        private void WriteRegister(int n, uint value)
        {
            switch (n)
            {
                case 1: regs.I1 = value; break;
                case 2: regs.I2 = value; break;
                case 3: regs.I3 = value; break;
                default: regs.I4 = value; break;
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void Wext_Device0_HandsTheRegisterToTheAccp_AndClearsK(int register)
        {
            AttachAccp();
            for (int k = 1; k <= 4; k++)
                WriteRegister(k, 0xEEEE0000u + (uint)k);
            uint frame = 0x00003900u + (uint)register;      // destination 071B in bits 13-8
            WriteRegister(register, frame);
            regs.ST.K = true;

            Run(new byte[] { 0xFF, (byte)(0xEC + register - 1), 0x40 }, 0, true);

            Assert.Multiple(() =>
            {
                Assert.That(written, Is.EqualTo(new[] { (ushort)frame }),
                    "WEXT must hand the low 16 bits of register n to the ACCP input buffer, once.");
                Assert.That(regs.ST.K, Is.False, "K = 0 when the word was taken.");
                Assert.That(regs.PC, Is.EqualTo(TEST_CODE_ADDRESS + 3), "WEXT with a b.0 operand is three bytes.");
            });
        }

        [TestCase(1u)]
        [TestCase(8u)]
        public void Wext_AnyOtherDevice_SetsK_AndWritesNothing(uint device)
        {
            AttachAccp();
            regs.I1 = 0x00003901u;
            regs.ST.K = false;

            Run(new byte[] { 0xFF, 0xEC, 0x40 }, device, true);

            Assert.Multiple(() =>
            {
                Assert.That(written, Is.Empty, "Only device 0 exists.");
                Assert.That(regs.ST.K, Is.True, "K = 1: unable to write.");
            });
        }

        [Test]
        public void Wext_WithNothingAttached_SetsK()
        {
            cpu.Generation = Nd500Generation.ND5000;
            regs.I1 = 0x00003901u;
            regs.ST.K = false;

            Run(new byte[] { 0xFF, 0xEC, 0x40 }, 0, true);

            Assert.That(regs.ST.K, Is.True, "No ACCP to take the word: K = 1, and no trap.");
        }

        [Test]
        public void Wext_OnTheNd500Generation_SetsK_AndDoesNotWriteTheTagRegister()
        {
            written.Clear();
            cpu.Generation = Nd500Generation.ND500;
            cpu.TagWritten += value => written.Add(value);
            regs.I1 = 0x00003901u;
            regs.ST.K = false;

            Run(new byte[] { 0xFF, 0xEC, 0x40 }, 0, true);

            Assert.Multiple(() =>
            {
                Assert.That(written, Is.Empty,
                    "On the 3022/5015 generation TagWritten is the TAG register, not an ACCP.");
                Assert.That(regs.ST.K, Is.True);
            });
        }

        [Test]
        public void Wext_WithoutPrivilege_TrapsAndWritesNothing()
        {
            AttachAccp();
            regs.I1 = 0x00003901u;

            Assert.Catch<CPUException>(() => Run(new byte[] { 0xFF, 0xEC, 0x40 }, 0, false),
                "An unprivileged WEXT must raise a trap.");
            Assert.That(written, Is.Empty, "An unprivileged WEXT must not send anything.");
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void Rext_ReadsNothing_GivesZero_AndSetsK(int register)
        {
            AttachAccp();
            for (int k = 1; k <= 4; k++)
                WriteRegister(k, 0xEEEE0000u + (uint)k);
            regs.ST.K = false;

            Run(new byte[] { 0xFF, (byte)(0xE8 + register - 1), 0x40 }, 0, true);

            Assert.Multiple(() =>
            {
                Assert.That(ReadRegister(register), Is.EqualTo(0u), "Nothing read: the register gets 0.");
                Assert.That(regs.ST.K, Is.True, "Nothing read: K = 1.");
                for (int k = 1; k <= 4; k++)
                {
                    if (k != register)
                        Assert.That(ReadRegister(k), Is.EqualTo(0xEEEE0000u + (uint)k),
                            $"REXT into register {register} must leave register {k} alone.");
                }
            });
        }

        [Test]
        public void Rext_WithoutPrivilege_TrapsAndLeavesTheRegister()
        {
            regs.I1 = 0xDEADBEEFu;

            Assert.Catch<CPUException>(() => Run(new byte[] { 0xFF, 0xE8, 0x40 }, 0, false),
                "An unprivileged REXT must raise a trap.");
            Assert.That(regs.I1, Is.EqualTo(0xDEADBEEFu));
        }

        [Test]
        public void Clinit_WithoutPrivilege_Traps()
        {
            Assert.Catch<CPUException>(() => Run(new byte[] { 0xFF, 0x1E }, 0, false),
                "An unprivileged CLINIT must raise a trap.");
        }

        [Test]
        public void Clread_GivesMicrosecondsSinceClinit_InW1()
        {
            Run(new byte[] { 0xFF, 0x1E }, 0, true);
            Assert.That(regs.PC, Is.EqualTo(TEST_CODE_ADDRESS + 2), "CLINIT is two bytes.");

            Thread.Sleep(20);
            regs.I1 = 0xDEADBEEFu;
            regs.I2 = 0xEEEE0002u;
            Run(new byte[] { 0xFF, 0x1F }, 0, false);     // CLREAD is not privileged
            uint first = regs.I1;

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.GreaterThanOrEqualTo(20000u).And.LessThan(5000000u),
                    "20 ms were slept after CLINIT, so W1 holds at least 20000 microseconds.");
                Assert.That(regs.I2, Is.EqualTo(0xEEEE0002u), "CLREAD writes W1 only.");
                Assert.That(regs.ST.Z, Is.False, "A non-zero clock clears Z.");
                Assert.That(regs.ST.S, Is.False, "A clock below 2**31 clears S.");
            });

            Thread.Sleep(5);
            Run(new byte[] { 0xFF, 0x1F }, 0, false);
            uint second = regs.I1;
            Assert.That(second, Is.GreaterThanOrEqualTo(first + 5000u), "The clock keeps counting.");

            Run(new byte[] { 0xFF, 0x1E }, 0, true);
            Run(new byte[] { 0xFF, 0x1F }, 0, false);
            Assert.That(regs.I1, Is.LessThan(second), "A second CLINIT starts the clock from zero again.");
        }
    }
}
