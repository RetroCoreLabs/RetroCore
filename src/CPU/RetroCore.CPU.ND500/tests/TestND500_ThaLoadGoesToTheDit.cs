//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// THA:= writes the trap handler address into the current domain's information table as well.
    /// </summary>
    /// <remarks>
    /// ND-05.009.4 section 16.27: "Registers residing in the domain information table are modified
    /// whenever they are changed. These registers are loaded from the domain information table before
    /// execution is started." Table 6 (page 47): trap handler address at 266B of the domain's
    /// 256-byte table. Found on nd500x's octobus lane (nd500x 443a20b): a program that set its own
    /// THA (LED-NEW:DOM) had it replaced by the table's old value at the next activation.
    /// </remarks>
    [TestFixture]
    public class TestND500_ThaLoadGoesToTheDit : ND500InstructionTestBase
    {
        private const uint DitBase = 0x4000;
        private const byte Domain = 2;
        private const uint ThaAddress = DitBase + Domain * 256u + 182u;   // 266B

        [Test]
        public void ThaLoad_WritesTheDomainTable()
        {
            Setup();
            cpu.DeclareDitBase(DitBase);
            regs.CED = Domain;
            WriteWord(ThaAddress, 0x0806011C);          // the value a :DOM header put there
            regs.B = TEST_DATA_ADDRESS;
            WriteWord(TEST_DATA_ADDRESS, 0x08123450);
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFD, 0xCA, 0x40 });   // THA:= B.0

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.That(regs.THA, Is.EqualTo(0x08123450u), "live THA");
            Assert.That(ReadWord(ThaAddress), Is.EqualTo(0x08123450u), "THA at 266B of the domain's table");
            Assert.That(ReadWord(DitBase + 1u * 256u + 182u), Is.EqualTo(0u), "another domain's table is untouched");
        }

        [Test]
        public void ThaLoad_WithNoTable_WritesTheRegisterOnly()
        {
            Setup();
            regs.CED = Domain;
            WriteWord(ThaAddress, 0x11111111);
            regs.B = TEST_DATA_ADDRESS;
            WriteWord(TEST_DATA_ADDRESS, 0x08000400);
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFD, 0xCA, 0x40 });

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.That(regs.THA, Is.EqualTo(0x08000400u), "live THA");
            Assert.That(ReadWord(ThaAddress), Is.EqualTo(0x11111111u), "memory untouched with no table declared");
        }
    }
}
