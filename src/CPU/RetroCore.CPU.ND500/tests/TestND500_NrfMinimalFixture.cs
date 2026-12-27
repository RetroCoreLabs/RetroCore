//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Validates the minimal synthetic :NRF fixture documented in
    /// NDInsight: SINTRAN\ND500\NRF-MINIMAL-SYNTHETIC-TEST-FILE.md.
    ///
    /// The fixture is a 14-byte NRF file (ND-60.136.04A chapter 12) whose
    /// payload is a single instruction:
    ///
    ///     CALL 0xF8000000, 0        ; segment 37B offset 0 = MON 0 (LEAVE)
    ///
    /// These tests validate the PAYLOAD against the emulator's own
    /// decoder/disassembler (validation checklist item 2 of the doc).
    /// The NRF WRAPPER bytes (BEG/MSA/LDI/END/EOF) cannot be validated here -
    /// NLL is real ND-500 software, not part of the emulator - so the wrapper
    /// test only pins the builder output to the documented byte stream.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Disassembly")]
    public class TestND500_NrfMinimalFixture
    {
        private GenericMachineMemory mem;
        private SystemBusAdapter systemBus;
        private CpuND500 cpu;
        private Registers regs;

        private const uint TEST_CODE_ADDRESS = 0x1000;

        // The 6-byte payload: CALL (0xC3) + direct 4-byte big-endian address
        // 0xF8000000 (segment 31 = 37B, offset 0 = MON 0) + arg count 0
        // (address code 0x00 = CONSTANT_SHORT value 0).
        private static readonly byte[] PayloadCallMon0 =
            new byte[] { 0xC3, 0xF8, 0x00, 0x00, 0x00, 0x00 };

        [SetUp]
        public void Setup()
        {
            mem = new GenericMachineMemory(16 * 1024 * 1024);
            systemBus = new SystemBusAdapter(mem);
            regs = new Registers();
            cpu = new CpuND500(regs, systemBus);
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            regs = null;
        }

        /// <summary>
        /// Builds the complete 14-byte minimal NRF file. MUST stay in sync with
        /// NRF-MINIMAL-SYNTHETIC-TEST-FILE.md (the doc is the spec).
        /// Control byte packing: (control number &lt;&lt; 3) | numeric length.
        /// </summary>
        public static byte[] BuildMinimalNrf()
        {
            byte[] nrf = new byte[14];
            int i = 0;
            nrf[i++] = (1 << 3) | 3;   // BEG, NL=3
            nrf[i++] = 0;              //   priority 0
            nrf[i++] = 0;              //   language 0 = assembly
            nrf[i++] = 4;              //   ADL = 4 (32-bit addresses)
            nrf[i++] = (3 << 3) | 0;   // MSA, NL=0: start address = current PP = 0
            nrf[i++] = (17 << 3) | 6;  // LDI, NL=6: six immediate program bytes follow
            for (int p = 0; p < PayloadCallMon0.Length; p++)
            {
                nrf[i++] = PayloadCallMon0[p];
            }
            nrf[i++] = (2 << 3) | 0;   // END, NL=0: no checksum test performed
            nrf[i++] = (22 << 3) | 0;  // EOF
            return nrf;
        }

        private void WriteBytes(uint address, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                mem.WriteMemory(address + (uint)i, bytes[i]);
            }
        }

        [Test]
        public void Test_Payload_DecodesAsCall_Length6_TwoOperands()
        {
            WriteBytes(TEST_CODE_ADDRESS, PayloadCallMon0);

            var fi = cpu.FetchInstruction(TEST_CODE_ADDRESS);

            Assert.That(fi, Is.Not.Null, "FetchInstruction returned null");
            Assert.That(fi.OpCode, Is.EqualTo(0x00C3), "Opcode must decode as CALL (0x00C3)");
            Assert.That(fi.Mnemonic, Is.EqualTo("call").IgnoreCase, "Mnemonic must be CALL");
            Assert.That((int)fi.TotalLength, Is.EqualTo(6),
                "CALL + 4-byte direct address + 1-byte arg count = 6 bytes total");
            Assert.That((int)fi.OperandCount, Is.EqualTo(2),
                "Zero arguments: only the two fixed operands (address, count)");
        }

        [Test]
        public void Test_Payload_TargetIsSegment31_Offset0_MonZero()
        {
            WriteBytes(TEST_CODE_ADDRESS, PayloadCallMon0);

            var fi = cpu.FetchInstruction(TEST_CODE_ADDRESS);

            Assert.That(fi.Operands[0], Is.Not.Null, "Operand 0 (subroutine address) missing");
            Assert.That((uint)fi.Operands[0].ConstantValue, Is.EqualTo(0xF8000000u),
                "Direct address operand must read big-endian 0xF8000000");

            // Segment = bits 31:27, offset = bits 26:0. Segment 31 (37B) is the
            // SINTRAN monitor segment; the offset IS the MON number (EQU 37B9+n).
            uint target = (uint)fi.Operands[0].ConstantValue;
            uint segment = (target >> 27) & 0x1F;
            uint monNumber = target & 0x07FFFFFF;
            Assert.That(segment, Is.EqualTo(31u), "Target must be indirect segment 37B (31)");
            Assert.That(monNumber, Is.EqualTo(0u), "Offset 0 = MON 0 (LEAVE / exit program)");

            Assert.That(fi.Operands[1], Is.Not.Null, "Operand 1 (arg count) missing");
            Assert.That((int)fi.Operands[1].ConstantValue, Is.EqualTo(0),
                "Arg count byte 0x00 must decode as CONSTANT_SHORT value 0");
        }

        [Test]
        public void Test_Payload_DisassemblyText_ShowsCall()
        {
            WriteBytes(TEST_CODE_ADDRESS, PayloadCallMon0);

            var disasm = cpu.Disassemble(TEST_CODE_ADDRESS, TEST_CODE_ADDRESS + 6);

            Assert.That(disasm.ContainsKey(TEST_CODE_ADDRESS), Is.True,
                "Disassembler produced no line at the payload address");
            string line = disasm[TEST_CODE_ADDRESS];
            TestContext.WriteLine($"Disassembly: {line}");
            Assert.That(line, Does.Contain("CALL").IgnoreCase,
                $"Disassembly must render the CALL mnemonic. Got: {line}");
        }

        [Test]
        public void Test_NrfFile_MatchesDocumentedByteStream()
        {
            // Pin the builder to the byte stream documented in
            // NRF-MINIMAL-SYNTHETIC-TEST-FILE.md section 3:
            //   0B 00 00 04 18 8E C3 F8 00 00 00 00 10 B0
            byte[] expected = new byte[]
            {
                0x0B, 0x00, 0x00, 0x04,             // BEG NL=3: prio 0, lang 0, ADL 4
                0x18,                               // MSA NL=0
                0x8E,                               // LDI NL=6
                0xC3, 0xF8, 0x00, 0x00, 0x00, 0x00, // CALL 0xF8000000, 0
                0x10,                               // END NL=0 (no checksum)
                0xB0                                // EOF
            };

            byte[] actual = BuildMinimalNrf();

            Assert.That(actual.Length, Is.EqualTo(expected.Length), "NRF file must be 14 bytes");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(actual[i], Is.EqualTo(expected[i]),
                    $"NRF byte at offset {i} differs from the documented stream");
            }
        }
    }
}
