//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The operand specifier decoder of the prefetch board against the tables of
    /// ND-05.009.4: 8.3 / appendix A (address codes) and Table 13 (constants).
    /// </summary>
    [TestFixture]
    public sealed class PrefetchOperandSpecifierTests
    {
        private const OperandClass M = OperandClass.Memory;
        private const OperandClass C = OperandClass.Constant;

        /// <summary>One line per row of the manual's hexadecimal table (first code of each row).</summary>
        [TestCase(0x40, M, OperandBase.B, 0, false, false, TestName = "LOCAL :S")]
        [TestCase(0xC1, M, OperandBase.B, 1, false, false, TestName = "LOCAL :B")]
        [TestCase(0xC2, M, OperandBase.B, 2, false, false, TestName = "LOCAL :H")]
        [TestCase(0xC3, M, OperandBase.B, 4, false, false, TestName = "LOCAL :W")]
        [TestCase(0xD4, M, OperandBase.B, 1, false, true, TestName = "LOCAL P.I. :B")]
        [TestCase(0xD8, M, OperandBase.B, 2, false, true, TestName = "LOCAL P.I. :H")]
        [TestCase(0xDC, M, OperandBase.B, 4, false, true, TestName = "LOCAL P.I. :W")]
        [TestCase(0xC5, M, OperandBase.B, 1, true, false, TestName = "LOCAL INDIRECT :B")]
        [TestCase(0xC6, M, OperandBase.B, 2, true, false, TestName = "LOCAL INDIRECT :H")]
        [TestCase(0xC7, M, OperandBase.B, 4, true, false, TestName = "LOCAL INDIRECT :W")]
        [TestCase(0xE4, M, OperandBase.B, 1, true, true, TestName = "LOCAL INDIRECT P.I. :B")]
        [TestCase(0xE8, M, OperandBase.B, 2, true, true, TestName = "LOCAL INDIRECT P.I. :H")]
        [TestCase(0xEC, M, OperandBase.B, 4, true, true, TestName = "LOCAL INDIRECT P.I. :W")]
        [TestCase(0x80, M, OperandBase.R, 0, false, false, TestName = "RECORD :S")]
        [TestCase(0xC9, M, OperandBase.R, 1, false, false, TestName = "RECORD :B")]
        [TestCase(0xCA, M, OperandBase.R, 2, false, false, TestName = "RECORD :H")]
        [TestCase(0xCB, M, OperandBase.R, 4, false, false, TestName = "RECORD :W")]
        [TestCase(0xF4, M, OperandBase.Index, 1, false, false, TestName = "PRE-INDEXED :B")]
        [TestCase(0xF8, M, OperandBase.Index, 2, false, false, TestName = "PRE-INDEXED :H")]
        [TestCase(0xFC, M, OperandBase.Index, 4, false, false, TestName = "PRE-INDEXED :W")]
        [TestCase(0xC4, M, OperandBase.None, 4, false, false, TestName = "ABSOLUTE")]
        [TestCase(0xE0, M, OperandBase.None, 4, false, true, TestName = "ABSOLUTE P.I.")]
        [TestCase(0x00, C, OperandBase.None, 0, false, false, TestName = "CONSTANT :S")]
        [TestCase(0xCD, C, OperandBase.None, 1, false, false, TestName = "CONSTANT :B")]
        [TestCase(0xCE, C, OperandBase.None, 2, false, false, TestName = "CONSTANT :H")]
        [TestCase(0xCF, C, OperandBase.None, 4, false, false, TestName = "CONSTANT :W and :F")]
        [TestCase(0xCC, C, OperandBase.None, 8, false, false, TestName = "CONSTANT :D")]
        [TestCase(0xD0, OperandClass.Register, OperandBase.None, 0, false, false, TestName = "REGISTER")]
        [TestCase(0xF0, OperandClass.DescriptorPrefix, OperandBase.None, 0, false, false, TestName = "DESCRIPTOR")]
        [TestCase(0xC8, OperandClass.AlternativePrefix, OperandBase.None, 0, false, false, TestName = "ALTERNATIVE")]
        [TestCase(0xC0, OperandClass.Illegal, OperandBase.None, 0, false, false, TestName = "Not used")]
        public void AddressCodeTable(int code, OperandClass cls, OperandBase from, int dataBytes, bool indirect,
            bool postIndexed)
        {
            OperandSpecifier s = OperandSpecifier.Decode((byte)code);
            Assert.That(s.Class, Is.EqualTo(cls), "class");
            Assert.That(s.Base, Is.EqualTo(from), "base");
            Assert.That(s.DataBytes, Is.EqualTo(dataBytes), "data bytes");
            Assert.That(s.Indirect, Is.EqualTo(indirect), "indirect");
            Assert.That(s.PostIndexed, Is.EqualTo(postIndexed), "post-indexed");
        }

        /// <summary>
        /// Rows written "+y" in the manual cover four codes, one per register, and
        /// rows written "+xx" cover 64. Together the rows must cover all 256 codes, with
        /// 300B the only unused one.
        /// </summary>
        [Test]
        public void EveryCodeOfARow_HasTheSignalsOfTheRow()
        {
            int[] withRegister = { 0xD0, 0xD4, 0xD8, 0xDC, 0xE0, 0xE4, 0xE8, 0xEC, 0xF0, 0xF4, 0xF8, 0xFC };
            int covered = 0;
            for (int i = 0; i < withRegister.Length; i++)
            {
                for (int y = 0; y < 4; y++)
                {
                    SameRow(withRegister[i], withRegister[i] + y);
                    Assert.That(OperandSpecifier.Decode((byte)(withRegister[i] + y)).RegisterIndex, Is.EqualTo(y));
                    covered++;
                }
            }

            for (int start = 0; start < 0xC0; start += 0x40)
            {
                for (int x = 0; x < 64; x++)
                {
                    SameRow(start, start + x);
                    Assert.That(OperandSpecifier.Decode((byte)(start + x)).Short, Is.EqualTo(x));
                    covered++;
                }
            }

            for (int code = 0xC0; code < 0xD0; code++)
            {
                bool illegal = OperandSpecifier.Decode((byte)code).Class == OperandClass.Illegal;
                Assert.That(illegal, Is.EqualTo(code == 0xC0), $"code {code:X2}");
                covered++;
            }

            Assert.That(covered, Is.EqualTo(256));
        }

        /// <summary>
        /// Table 13, typed in row by row. Columns: :S :B :H :W :F :D. :W and :F have
        /// one address code, so their columns must agree.
        /// </summary>
        [TestCase(OperandType.Bit, "BZ IOS IOS IOS IOS IOS")]
        [TestCase(OperandType.Byte, "SX NC IOS IOS IOS IOS")]
        [TestCase(OperandType.Halfword, "SX SX NC IOS IOS IOS")]
        [TestCase(OperandType.Word, "SX SX SX NC NC IOS")]
        [TestCase(OperandType.Float, "CF CF CF NC NC IOS")]
        [TestCase(OperandType.Double, "CDF CDF CDF 32LZ 32LZ NC")]
        public void Table13_TreatmentOfConstants(OperandType type, string row)
        {
            int[] columnBytes = { 0, 1, 2, 4, 4, 8 };
            string[] cells = row.Split(' ');
            for (int i = 0; i < cells.Length; i++)
            {
                Assert.That(OperandSpecifier.TreatConstant(type, columnBytes[i]), Is.EqualTo(FromManual(cells[i])),
                    $"{type}, column {i}");
            }
        }

        private static void SameRow(int first, int code)
        {
            OperandSpecifier a = OperandSpecifier.Decode((byte)first);
            OperandSpecifier b = OperandSpecifier.Decode((byte)code);
            Assert.That(b.Class, Is.EqualTo(a.Class), $"code {code:X2}");
            Assert.That(b.Base, Is.EqualTo(a.Base), $"code {code:X2}");
            Assert.That(b.DataBytes, Is.EqualTo(a.DataBytes), $"code {code:X2}");
            Assert.That(b.Indirect, Is.EqualTo(a.Indirect), $"code {code:X2}");
            Assert.That(b.PostIndexed, Is.EqualTo(a.PostIndexed), $"code {code:X2}");
        }

        private static ConstantTreatment FromManual(string cell)
        {
            return cell switch
            {
                "IOS" => ConstantTreatment.IllegalOperand,
                "NC" => ConstantTreatment.None,
                "BZ" => ConstantTreatment.BitZero,
                "SX" => ConstantTreatment.SignExtend,
                "CF" => ConstantTreatment.ConvertToFloat,
                "CDF" => ConstantTreatment.ConvertToDouble,
                "32LZ" => ConstantTreatment.LeastHalfZero,
                _ => throw new System.ArgumentException(cell),
            };
        }
    }
}
