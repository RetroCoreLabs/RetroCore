// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    [Timeout(5000)]
    public class EATests
    {
        private MockSystemBus _bus = null!;
        private CpuState _state;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _state = default;
            _state.Bus = _bus;
            _state.AddressMask = 0x00FFFFFF;
            _state.SupervisorFlag = 1;
        }

        // === EADecoder tests ===

        [Test]
        public void EADecoder_GetMode_ExtractsCorrectly()
        {
            // Opcode 0xD040: bits 5:3 = 000 = DataRegDirect
            Assert.That(EADecoder.GetMode(0xD040), Is.EqualTo(AddressingMode.DataRegDirect));

            // Mode 010 = AddrRegIndirect at bits 5:3
            Assert.That(EADecoder.GetMode(0xD050), Is.EqualTo(AddressingMode.AddrRegIndirect));

            // Mode 111 = Extended
            Assert.That(EADecoder.GetMode(0xD078), Is.EqualTo(AddressingMode.Extended));
        }

        [Test]
        public void EADecoder_GetRegister_ExtractsCorrectly()
        {
            // bits 2:0 = 3
            Assert.That(EADecoder.GetRegister(0xD043), Is.EqualTo(3));

            // bits 2:0 = 7
            Assert.That(EADecoder.GetRegister(0xD047), Is.EqualTo(7));
        }

        [Test]
        public void EADecoder_IsRegisterDirect_TrueForDnAndAn()
        {
            Assert.That(EADecoder.IsRegisterDirect(AddressingMode.DataRegDirect), Is.True);
            Assert.That(EADecoder.IsRegisterDirect(AddressingMode.AddrRegDirect), Is.True);
            Assert.That(EADecoder.IsRegisterDirect(AddressingMode.AddrRegIndirect), Is.False);
        }

        [Test]
        public void EADecoder_IsMemory_CorrectForAllModes()
        {
            Assert.That(EADecoder.IsMemory(AddressingMode.DataRegDirect, 0), Is.False);
            Assert.That(EADecoder.IsMemory(AddressingMode.AddrRegDirect, 0), Is.False);
            Assert.That(EADecoder.IsMemory(AddressingMode.AddrRegIndirect, 0), Is.True);
            Assert.That(EADecoder.IsMemory(AddressingMode.PostIncrement, 0), Is.True);
            Assert.That(EADecoder.IsMemory(AddressingMode.PreDecrement, 0), Is.True);
            Assert.That(EADecoder.IsMemory(AddressingMode.Extended, (int)ExtendedMode.Immediate), Is.False);
            Assert.That(EADecoder.IsMemory(AddressingMode.Extended, (int)ExtendedMode.AbsoluteShort), Is.True);
        }

        // === CalcEA tests ===

        [Test]
        public void CalcEA_AddrRegIndirect_ReturnsRegisterValue()
        {
            RegisterAccess.WriteA(ref _state, 0, 0x1000);
            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.AddrRegIndirect, 0, OperationSize.Word);
            Assert.That(addr, Is.EqualTo(0x1000u));
        }

        [Test]
        public void CalcEA_PostIncrement_ReturnsAddressThenIncrements()
        {
            RegisterAccess.WriteA(ref _state, 2, 0x2000);
            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.PostIncrement, 2, OperationSize.Word);
            Assert.That(addr, Is.EqualTo(0x2000u));
            Assert.That(RegisterAccess.ReadA(ref _state, 2), Is.EqualTo(0x2002u)); // Word = +2
        }

        [Test]
        public void CalcEA_PostIncrement_Byte_IncrementsBy1()
        {
            RegisterAccess.WriteA(ref _state, 3, 0x3000);
            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.PostIncrement, 3, OperationSize.Byte);
            Assert.That(addr, Is.EqualTo(0x3000u));
            Assert.That(RegisterAccess.ReadA(ref _state, 3), Is.EqualTo(0x3001u));
        }

        [Test]
        public void CalcEA_PostIncrement_A7Byte_IncrementsBy2()
        {
            _state.SSP = 0x4000;
            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.PostIncrement, 7, OperationSize.Byte);
            Assert.That(addr, Is.EqualTo(0x4000u));
            Assert.That(_state.SSP, Is.EqualTo(0x4002u)); // A7 byte always +2
        }

        [Test]
        public void CalcEA_PreDecrement_DecrementsFirst()
        {
            RegisterAccess.WriteA(ref _state, 1, 0x5002);
            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.PreDecrement, 1, OperationSize.Word);
            Assert.That(RegisterAccess.ReadA(ref _state, 1), Is.EqualTo(0x5000u));
            Assert.That(addr, Is.EqualTo(0x5000u));
        }

        [Test]
        public void CalcEA_PreDecrement_Long_DecrementsBy4()
        {
            RegisterAccess.WriteA(ref _state, 4, 0x6004);
            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.PreDecrement, 4, OperationSize.Long);
            Assert.That(addr, Is.EqualTo(0x6000u));
            Assert.That(RegisterAccess.ReadA(ref _state, 4), Is.EqualTo(0x6000u));
        }

        [Test]
        public void CalcEA_Displacement_AddsSignedOffset()
        {
            RegisterAccess.WriteA(ref _state, 0, 0x1000);
            _state.PC = 0x100;
            // Write displacement word at PC: +$0010
            _bus.WriteWord(0x100, 0x0010);

            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.Displacement, 0, OperationSize.Word);
            Assert.That(addr, Is.EqualTo(0x1010u));
            Assert.That(_state.PC, Is.EqualTo(0x102u)); // PC advanced by 2
        }

        [Test]
        public void CalcEA_Displacement_NegativeOffset()
        {
            RegisterAccess.WriteA(ref _state, 0, 0x1000);
            _state.PC = 0x200;
            // Write negative displacement: -$0010 = 0xFFF0
            _bus.WriteWord(0x200, 0xFFF0);

            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.Displacement, 0, OperationSize.Word);
            Assert.That(addr, Is.EqualTo(0x0FF0u));
        }

        [Test]
        public void CalcEA_AbsoluteShort_SignExtends()
        {
            _state.PC = 0x300;
            // Write absolute short address: 0x8000 sign extends to 0xFFFF8000
            _bus.WriteWord(0x300, 0x8000);

            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.Extended, (int)ExtendedMode.AbsoluteShort, OperationSize.Word);
            // CalcEA returns the raw sign-extended 32-bit value; 24-bit masking is applied at the MemoryAccess layer
            Assert.That(addr, Is.EqualTo(0xFFFF8000u));
        }

        [Test]
        public void CalcEA_AbsoluteLong_Uses32BitAddress()
        {
            _state.PC = 0x400;
            _bus.WriteLong(0x400, 0x00012345);

            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.Extended, (int)ExtendedMode.AbsoluteLong, OperationSize.Word);
            Assert.That(addr, Is.EqualTo(0x00012345u));
            Assert.That(_state.PC, Is.EqualTo(0x404u)); // PC advanced by 4
        }

        [Test]
        public void CalcEA_PCDisplacement_UsesOldPC()
        {
            _state.PC = 0x500;
            _bus.WriteWord(0x500, 0x000A); // displacement = +10

            uint addr = EADecoder.CalcEA(ref _state, AddressingMode.Extended, (int)ExtendedMode.PCDisplacement, OperationSize.Word);
            Assert.That(addr, Is.EqualTo(0x50Au)); // 0x500 + 10 = 0x50A
        }

        // === EAExecute tests ===

        [Test]
        public void EAExecute_ReadEA_DataRegDirect_Byte()
        {
            RegisterAccess.WriteD(ref _state, 3, 0x12345678, OperationSize.Long);
            uint val = EAExecute.ReadEA(ref _state, AddressingMode.DataRegDirect, 3, OperationSize.Byte);
            Assert.That(val, Is.EqualTo(0x78u)); // Low byte
        }

        [Test]
        public void EAExecute_ReadEA_DataRegDirect_Word()
        {
            RegisterAccess.WriteD(ref _state, 5, 0xABCD1234, OperationSize.Long);
            uint val = EAExecute.ReadEA(ref _state, AddressingMode.DataRegDirect, 5, OperationSize.Word);
            Assert.That(val, Is.EqualTo(0x1234u));
        }

        [Test]
        public void EAExecute_ReadEA_AddrRegIndirect()
        {
            RegisterAccess.WriteA(ref _state, 0, 0x1000);
            _bus.WriteWord(0x1000, 0xBEEF);
            uint val = EAExecute.ReadEA(ref _state, AddressingMode.AddrRegIndirect, 0, OperationSize.Word);
            Assert.That(val, Is.EqualTo(0xBEEFu));
        }

        [Test]
        public void EAExecute_ReadEA_Immediate_Word()
        {
            _state.PC = 0x600;
            _bus.WriteWord(0x600, 0x1234);
            uint val = EAExecute.ReadEA(ref _state, AddressingMode.Extended, (int)ExtendedMode.Immediate, OperationSize.Word);
            Assert.That(val, Is.EqualTo(0x1234u));
            Assert.That(_state.PC, Is.EqualTo(0x602u));
        }

        [Test]
        public void EAExecute_WriteEA_DataRegDirect_Byte()
        {
            RegisterAccess.WriteD(ref _state, 0, 0xFFFFFFFF, OperationSize.Long);
            EAExecute.WriteEA(ref _state, AddressingMode.DataRegDirect, 0, OperationSize.Byte, 0x42);
            Assert.That(RegisterAccess.ReadD(ref _state, 0), Is.EqualTo(0xFFFFFF42u));
        }

        [Test]
        public void EAExecute_WriteEA_AddrRegIndirect()
        {
            RegisterAccess.WriteA(ref _state, 1, 0x2000);
            EAExecute.WriteEA(ref _state, AddressingMode.AddrRegIndirect, 1, OperationSize.Word, 0xCAFE);
            Assert.That(_bus.ReadMemory16(0x2000), Is.EqualTo((ushort)0xCAFE));
        }

        [Test]
        public void EAExecute_WriteEA_Immediate_Throws()
        {
            _state.PC = 0x700;
            Assert.Throws<Cpu68KTrapException>(() =>
                EAExecute.WriteEA(ref _state, AddressingMode.Extended, (int)ExtendedMode.Immediate, OperationSize.Word, 0x1234));
        }

        [Test]
        public void EAExecute_ReadEAWithAddress_MemoryMode()
        {
            RegisterAccess.WriteA(ref _state, 2, 0x3000);
            _bus.WriteWord(0x3000, 0xDEAD);

            uint val = EAExecute.ReadEAWithAddress(ref _state, AddressingMode.AddrRegIndirect, 2, OperationSize.Word, out uint addr);
            Assert.That(val, Is.EqualTo(0xDEADu));
            Assert.That(addr, Is.EqualTo(0x3000u));
        }
    }
}
