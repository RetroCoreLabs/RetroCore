//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Buffers.Binary;
using NUnit.Framework;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The operand unit of the prefetch board, against the addressing rules and worked
    /// examples of ND-05.009.4 chapter 8.
    /// </summary>
    [TestFixture]
    public sealed class PrefetchOperandUnitTests
    {
        private const uint At = 0x100;

        private sealed class Ports : IOperandPorts
        {
            public readonly byte[] Code = new byte[0x200];
            public readonly byte[] Data = new byte[0x4000];
            public readonly uint[] X = new uint[4];
            public bool FailInstruction;
            public bool FailData;
            public int DataReads;

            public uint B { get; set; }

            public uint R { get; set; }

            public uint Index(int number)
            {
                return X[number];
            }

            public void InstructionBegins(uint address)
            {
            }

            public bool ReadInstruction(uint address, int bytes, out uint value)
            {
                value = 0;
                if (FailInstruction)
                {
                    return false;
                }

                for (int i = 0; i < bytes; i++)
                {
                    value = (value << 8) | Code[address + i];
                }

                return true;
            }

            public bool ReadAddressWord(uint address, out uint value)
            {
                value = 0;
                if (FailData)
                {
                    return false;
                }

                DataReads++;
                value = BinaryPrimitives.ReadUInt32BigEndian(System.MemoryExtensions.AsSpan(Data, (int)address, 4));
                return true;
            }

            public void Word(uint address, uint value)
            {
                BinaryPrimitives.WriteUInt32BigEndian(System.MemoryExtensions.AsSpan(Data, (int)address, 4), value);
            }
        }

        private Ports _p = null!;
        private OperandUnit _u = null!;

        [SetUp]
        public void SetUp()
        {
            _p = new Ports();
            _u = new OperandUnit(_p);
        }

        private void Run(OperandType type, params byte[] specifier)
        {
            specifier.CopyTo(_p.Code, (int)At);
            _u.Start(At, type);
            for (int i = 0; i < 10 && _u.Next < OperandStep.Done; i++)
            {
                Assert.That(_u.Step(), Is.True);
            }
        }

        /// <summary>The worked example of 8.7: IND(B.60B)(R4), halfword, gives 2320B.</summary>
        [Test]
        public void ManualExample_LocalIndirectPostIndexed()
        {
            _p.B = 0b110_000_000;                 // 600B
            _p.X[3] = 0x68;                       // 150B
            _p.Word(0x1B0, 0x400);                // 660B holds 2000B
            Run(OperandType.Halfword, 0xE7, 0x30);  // 347B 060B
            Assert.That(_u.Next, Is.EqualTo(OperandStep.Done));
            Assert.That(_u.Address, Is.EqualTo(0x4D0u), "2320B");
            Assert.That(_u.NextByte, Is.EqualTo(At + 2));
        }

        /// <summary>
        /// The example of 8.15, DESC(B.100B)(R3) with B = 400B: the board stops at the
        /// descriptor, 500B, and names R3. The microprogram does the rest.
        /// </summary>
        [Test]
        public void ManualExample_DescriptorEndsAtTheDescriptor()
        {
            _p.B = 0x100;
            Run(OperandType.Halfword, 0xF2, 0xC1, 0x40);
            Assert.That(_u.Descriptor, Is.True);
            Assert.That(_u.DescriptorRegister, Is.EqualTo(2));
            Assert.That(_u.Address, Is.EqualTo(0x140u));
            Assert.That(_p.DataReads, Is.Zero);
        }

        [TestCase((byte)0x7F, 0x1000u + 252, TestName = "LOCAL :S counts words")]
        [TestCase((byte)0x81, 0x2000u + 4, TestName = "RECORD :S counts words")]
        public void ShortDisplacement(byte code, uint expected)
        {
            _p.B = 0x1000;
            _p.R = 0x2000;
            Run(OperandType.Byte, code);
            Assert.That(_u.Address, Is.EqualTo(expected));
        }

        [Test]
        public void Displacements_AreUnsigned()
        {
            _p.B = 0x1000;
            Run(OperandType.Word, 0xC1, 0xFF);
            Assert.That(_u.Address, Is.EqualTo(0x10FFu));
            Run(OperandType.Word, 0xC2, 0xFF, 0xFE);
            Assert.That(_u.Address, Is.EqualTo(0x10FFEu));
        }

        [Test]
        public void PreIndexed_IsNotScaled()
        {
            _p.X[1] = 0x300;
            Run(OperandType.Double, 0xF5, 0x10);
            Assert.That(_u.Address, Is.EqualTo(0x310u));
        }

        /// <summary>The factors of 8.2.2, with a negative index: the index is signed.</summary>
        [TestCase(OperandType.Byte, 1)]
        [TestCase(OperandType.Halfword, 2)]
        [TestCase(OperandType.Word, 4)]
        [TestCase(OperandType.Float, 4)]
        [TestCase(OperandType.Double, 8)]
        public void PostIndex_ScalesByType(OperandType type, int factor)
        {
            _p.X[0] = unchecked((uint)-3);
            Run(type, 0xE0, 0, 0, 0x10, 0);
            Assert.That(_u.Address, Is.EqualTo((uint)(0x1000 - (3 * factor))));
            Assert.That(_u.IndexScalingError, Is.False);
        }

        /// <summary>
        /// The bit number is 7 - REM(index/8): remainder 3 gives bit 4, as in the example that opens chapter 10.
        /// </summary>
        [TestCase(19, 0x1002u, 4)]
        [TestCase(-1, 0x0FFFu, 0)]
        public void PostIndex_BitIsOneEighth(int index, uint address, int bit)
        {
            _p.X[0] = (uint)index;
            Run(OperandType.Bit, 0xE0, 0, 0, 0x10, 0);
            Assert.That(_u.Address, Is.EqualTo(address));
            Assert.That(_u.BitNumber, Is.EqualTo(bit));
        }

        /// <summary>An array of descriptors is always scaled by 8 (8.15).</summary>
        [TestCase(OperandType.Byte)]
        [TestCase(OperandType.Bit)]
        public void PostIndex_InsideDescriptor_IsEight(OperandType type)
        {
            _p.X[1] = 2;
            Run(type, 0xF0, 0xE1, 0, 0, 0x10, 0);
            Assert.That(_u.Address, Is.EqualTo(0x1010u));
        }

        /// <summary>
        /// The scaled index must fit in 32 bits with its sign. The PROM that says so (5109 sheet 6, 19B) has bits 28 to 31 of the index and the
        /// type as inputs. Times 8 only pushes out bits 29 to 31, so bit 28 is there for the sign.
        /// </summary>
        /// <param name="type">The type of the operand.</param>
        /// <param name="index">The index register.</param>
        /// <param name="error">The scaling error.</param>
        [TestCase(OperandType.Word, 0x1FFFFFFFu, false)]
        [TestCase(OperandType.Word, 0x20000000u, true)]
        [TestCase(OperandType.Word, 0xE0000000u, false)]
        [TestCase(OperandType.Word, 0xDFFFFFFFu, true)]
        [TestCase(OperandType.Float, 0x20000000u, true)]
        [TestCase(OperandType.Halfword, 0x3FFFFFFFu, false)]
        [TestCase(OperandType.Halfword, 0x40000000u, true)]
        [TestCase(OperandType.Halfword, 0xC0000000u, false)]
        [TestCase(OperandType.Halfword, 0xBFFFFFFFu, true)]
        [TestCase(OperandType.Double, 0x0FFFFFFFu, false)]
        [TestCase(OperandType.Double, 0x10000000u, true)]
        [TestCase(OperandType.Double, 0xF0000000u, false)]
        [TestCase(OperandType.Double, 0xEFFFFFFFu, true)]
        [TestCase(OperandType.Byte, 0x7FFFFFFFu, false)]
        [TestCase(OperandType.Bit, 0x80000000u, false)]
        public void PostIndex_ThatDoesNotFit_IsAScalingError(OperandType type, uint index, bool error)
        {
            _p.X[0] = index;
            Run(type, 0xE0, 0, 0, 0, 0);
            Assert.That(_u.IndexScalingError, Is.EqualTo(error));
        }

        [Test]
        public void Constants_AreSignExtended_AndDoubleComesInTwoWords()
        {
            Run(OperandType.Word, 0x3F);
            Assert.That(_u.Data, Is.EqualTo(0xFFFFFFFFu));
            Run(OperandType.Word, 0xCD, 0x80);
            Assert.That(_u.Data, Is.EqualTo(0xFFFFFF80u));
            Run(OperandType.Word, 0xCE, 0x80, 0x01);
            Assert.That(_u.Data, Is.EqualTo(0xFFFF8001u));

            Run(OperandType.Double, 0xCC, 1, 2, 3, 4, 5, 6, 7, 8);
            Assert.That(_u.Data, Is.EqualTo(0x01020304u));
            Assert.That(_u.DataLeast, Is.EqualTo(0x05060708u));
            Assert.That(_u.NextByte, Is.EqualTo(At + 9));
        }

        /// <summary>A constant too wide for the type keeps its length and is reported.</summary>
        [Test]
        public void ConstantTooWide_IsReported()
        {
            Run(OperandType.Byte, 0xCE, 1, 2);
            Assert.That(_u.Treatment, Is.EqualTo(ConstantTreatment.IllegalOperand));
            Assert.That(_u.NextByte, Is.EqualTo(At + 3));
        }

        [Test]
        public void Register_NeedsNoAddress()
        {
            Run(OperandType.Word, 0xD2);
            Assert.That(_u.RegisterOperand, Is.True);
            Assert.That(_u.RegisterNumber, Is.EqualTo(2));
        }

        [Test]
        public void AlternativeOfDescriptor_IsLegal()
        {
            _p.B = 0x40;
            Run(OperandType.Word, 0xC8, 0xF1, 0x41);
            Assert.That(_u.Next, Is.EqualTo(OperandStep.Done));
            Assert.That(_u.Alternative && _u.Descriptor, Is.True);
        }

        [TestCase(new byte[] { 0xC8, 0xC8 }, TestName = "ALT(ALT")]
        [TestCase(new byte[] { 0xF0, 0xC8 }, TestName = "DESC(ALT")]
        [TestCase(new byte[] { 0xF0, 0xF0 }, TestName = "DESC(DESC")]
        [TestCase(new byte[] { 0xC8, 0xD0 }, TestName = "ALT(register)")]
        [TestCase(new byte[] { 0xC8, 0x01 }, TestName = "ALT(constant)")]
        [TestCase(new byte[] { 0xF0, 0xD0 }, TestName = "DESC(register)")]
        [TestCase(new byte[] { 0xF0, 0xCD }, TestName = "DESC(constant)")]
        [TestCase(new byte[] { 0xC0 }, TestName = "300B not used")]
        public void IllegalSpecifiers(byte[] specifier)
        {
            Run(OperandType.Word, specifier);
            Assert.That(_u.Next, Is.EqualTo(OperandStep.IllegalOperand));
        }

        /// <summary>The registers are read in the step that uses them, not at the start.</summary>
        [Test]
        public void Registers_AreReadWhenUsed()
        {
            _p.Code[At] = 0xD4;
            _p.Code[At + 1] = 0x10;
            _u.Start(At, OperandType.Word);
            _u.Step();
            _u.Step();
            _p.B = 0x500;
            Assert.That(_u.Next, Is.EqualTo(OperandStep.AddBase));
            _u.Step();
            _p.X[0] = 2;
            _u.Step();
            Assert.That(_u.Address, Is.EqualTo(0x518u));
        }

        /// <summary>A faulted read leaves the unit as it was; the step can run again.</summary>
        [Test]
        public void FaultedStep_ChangesNothing_AndRunsAgain()
        {
            _p.B = 0x20;
            _p.Word(0x24, 0x1234);
            _p.Code[At] = 0xC5;
            _p.Code[At + 1] = 4;
            _u.Start(At, OperandType.Word);
            _p.FailInstruction = true;
            Assert.That(_u.Step(), Is.False);
            Assert.That(_u.NextByte, Is.EqualTo(At));
            _p.FailInstruction = false;
            _u.Step();
            _u.Step();
            _u.Step();
            _p.FailData = true;
            Assert.That(_u.Step(), Is.False);
            Assert.That(_u.Next, Is.EqualTo(OperandStep.ReadAddressWord));
            Assert.That(_u.Address, Is.EqualTo(0x24u));
            _p.FailData = false;
            Assert.That(_u.Step(), Is.True);
            Assert.That(_u.Address, Is.EqualTo(0x1234u));
        }
    }
}
