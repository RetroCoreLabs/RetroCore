// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    [Timeout(5000)]
    public class MemoryAccessTests
    {
        private CpuState _cpu;
        private MockSystemBus _bus = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _cpu = default;
            _cpu.Bus = _bus;
            _cpu.AddressMask = 0x00FFFFFF;
        }

        // ===== FetchWord Tests =====

        [Test]
        public void FetchWord_ReadsFromPC_AdvancesBy2()
        {
            _bus.WriteWord(0x1000, 0x4E71); // NOP
            _cpu.PC = 0x1000;

            ushort word = MemoryAccess.FetchWord(ref _cpu);

            Assert.That(word, Is.EqualTo(0x4E71));
            Assert.That(_cpu.PC, Is.EqualTo(0x1002u), "PC should advance by 2");
        }

        [Test]
        public void FetchLong_ReadsFromPC_AdvancesBy4()
        {
            _bus.WriteLong(0x1000, 0x12345678);
            _cpu.PC = 0x1000;

            uint value = MemoryAccess.FetchLong(ref _cpu);

            Assert.That(value, Is.EqualTo(0x12345678u));
            Assert.That(_cpu.PC, Is.EqualTo(0x1004u), "PC should advance by 4");
        }

        // ===== Read Tests =====

        [Test]
        public void ReadByte_ReadsCorrectValue()
        {
            _bus.Memory[0x1000] = 0x42;

            byte value = MemoryAccess.ReadByte(ref _cpu, 0x1000);
            Assert.That(value, Is.EqualTo(0x42));
        }

        [Test]
        public void ReadWord_EvenAddress_Succeeds()
        {
            _bus.WriteWord(0x1000, 0xABCD);

            ushort value = MemoryAccess.ReadWord(ref _cpu, 0x1000);
            Assert.That(value, Is.EqualTo(0xABCD));
        }

        [Test]
        public void ReadWord_OddAddress_ThrowsAddressError()
        {
            Cpu68KTrapException? ex = Assert.Throws<Cpu68KTrapException>(
                () => MemoryAccess.ReadWord(ref _cpu, 0x1001));

            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.Vector, Is.EqualTo(TrapVector.AddressError));
            Assert.That(ex.IsRead, Is.True);
        }

        [Test]
        public void ReadLong_EvenAddress_Succeeds()
        {
            _bus.WriteLong(0x1000, 0xDEADBEEF);

            uint value = MemoryAccess.ReadLong(ref _cpu, 0x1000);
            Assert.That(value, Is.EqualTo(0xDEADBEEFu));
        }

        [Test]
        public void ReadLong_OddAddress_ThrowsAddressError()
        {
            Assert.Throws<Cpu68KTrapException>(
                () => MemoryAccess.ReadLong(ref _cpu, 0x1001));
        }

        // ===== Write Tests =====

        [Test]
        public void WriteByte_WritesCorrectValue()
        {
            MemoryAccess.WriteByte(ref _cpu, 0x1000, 0x42);
            Assert.That(_bus.Memory[0x1000], Is.EqualTo(0x42));
        }

        [Test]
        public void WriteWord_EvenAddress_Succeeds()
        {
            MemoryAccess.WriteWord(ref _cpu, 0x1000, 0xABCD);

            ushort readBack = _bus.ReadMemory16(0x1000);
            Assert.That(readBack, Is.EqualTo(0xABCD));
        }

        [Test]
        public void WriteWord_OddAddress_ThrowsAddressError()
        {
            Cpu68KTrapException? ex = Assert.Throws<Cpu68KTrapException>(
                () => MemoryAccess.WriteWord(ref _cpu, 0x1001, 0x1234));

            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.Vector, Is.EqualTo(TrapVector.AddressError));
            Assert.That(ex.IsRead, Is.False);
        }

        [Test]
        public void WriteLong_EvenAddress_Succeeds()
        {
            MemoryAccess.WriteLong(ref _cpu, 0x1000, 0xDEADBEEF);

            uint readBack = _bus.ReadMemory32(0x1000);
            Assert.That(readBack, Is.EqualTo(0xDEADBEEFu));
        }

        [Test]
        public void WriteLong_OddAddress_ThrowsAddressError()
        {
            Assert.Throws<Cpu68KTrapException>(
                () => MemoryAccess.WriteLong(ref _cpu, 0x1001, 0x12345678));
        }

        // ===== ReadSized / WriteSized =====

        [Test]
        public void ReadSized_Byte_ReadsOneByte()
        {
            _bus.Memory[0x1000] = 0xAB;
            uint value = MemoryAccess.ReadSized(ref _cpu, 0x1000, OperationSize.Byte);
            Assert.That(value, Is.EqualTo(0xABu));
        }

        [Test]
        public void ReadSized_Word_ReadsTwoBytes()
        {
            _bus.WriteWord(0x1000, 0xABCD);
            uint value = MemoryAccess.ReadSized(ref _cpu, 0x1000, OperationSize.Word);
            Assert.That(value, Is.EqualTo(0xABCDu));
        }

        [Test]
        public void ReadSized_Long_ReadsFourBytes()
        {
            _bus.WriteLong(0x1000, 0xDEADBEEF);
            uint value = MemoryAccess.ReadSized(ref _cpu, 0x1000, OperationSize.Long);
            Assert.That(value, Is.EqualTo(0xDEADBEEFu));
        }

        // ===== FetchImmediate =====

        [Test]
        public void FetchImmediate_Byte_ReadsLowByteOfWord()
        {
            _bus.WriteWord(0x1000, 0x00FF); // Byte immediate is low byte of word
            _cpu.PC = 0x1000;

            uint value = MemoryAccess.FetchImmediate(ref _cpu, OperationSize.Byte);
            Assert.That(value, Is.EqualTo(0xFFu));
            Assert.That(_cpu.PC, Is.EqualTo(0x1002u), "PC should advance by 2 even for byte immediate");
        }

        [Test]
        public void FetchImmediate_Word_ReadsOneWord()
        {
            _bus.WriteWord(0x1000, 0x1234);
            _cpu.PC = 0x1000;

            uint value = MemoryAccess.FetchImmediate(ref _cpu, OperationSize.Word);
            Assert.That(value, Is.EqualTo(0x1234u));
            Assert.That(_cpu.PC, Is.EqualTo(0x1002u));
        }

        [Test]
        public void FetchImmediate_Long_ReadsTwoWords()
        {
            _bus.WriteLong(0x1000, 0x12345678);
            _cpu.PC = 0x1000;

            uint value = MemoryAccess.FetchImmediate(ref _cpu, OperationSize.Long);
            Assert.That(value, Is.EqualTo(0x12345678u));
            Assert.That(_cpu.PC, Is.EqualTo(0x1004u));
        }

        // ===== Address Masking =====

        [Test]
        public void ReadByte_AppliesAddressMask()
        {
            _bus.Memory[0x1000] = 0x42;
            _cpu.AddressMask = 0x00FFFFFF;

            // Address with high byte set should be masked
            byte value = MemoryAccess.ReadByte(ref _cpu, 0xFF001000);
            Assert.That(value, Is.EqualTo(0x42));
        }

        // ===== SizeMask =====

        [Test]
        public void SizeMask_ReturnsCorrectMasks()
        {
            Assert.That(MemoryAccess.SizeMask(OperationSize.Byte), Is.EqualTo(0xFFu));
            Assert.That(MemoryAccess.SizeMask(OperationSize.Word), Is.EqualTo(0xFFFFu));
            Assert.That(MemoryAccess.SizeMask(OperationSize.Long), Is.EqualTo(0xFFFFFFFFu));
        }
    }
}
