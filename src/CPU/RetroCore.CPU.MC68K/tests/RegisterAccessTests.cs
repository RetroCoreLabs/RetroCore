// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    [Timeout(5000)]
    public class RegisterAccessTests
    {
        private CpuState _cpu;

        [SetUp]
        public void SetUp()
        {
            _cpu = default;
            _cpu.AddressMask = 0x00FFFFFF;
            _cpu.SupervisorFlag = 1;
        }

        // ===== Data Register Tests =====

        [Test]
        public void ReadD_ReturnsCorrectRegister()
        {
            _cpu.D0 = 0x11111111;
            _cpu.D1 = 0x22222222;
            _cpu.D2 = 0x33333333;
            _cpu.D3 = 0x44444444;
            _cpu.D4 = 0x55555555;
            _cpu.D5 = 0x66666666;
            _cpu.D6 = 0x77777777;
            _cpu.D7 = 0x88888888;

            Assert.That(RegisterAccess.ReadD(ref _cpu, 0), Is.EqualTo(0x11111111u));
            Assert.That(RegisterAccess.ReadD(ref _cpu, 1), Is.EqualTo(0x22222222u));
            Assert.That(RegisterAccess.ReadD(ref _cpu, 2), Is.EqualTo(0x33333333u));
            Assert.That(RegisterAccess.ReadD(ref _cpu, 3), Is.EqualTo(0x44444444u));
            Assert.That(RegisterAccess.ReadD(ref _cpu, 4), Is.EqualTo(0x55555555u));
            Assert.That(RegisterAccess.ReadD(ref _cpu, 5), Is.EqualTo(0x66666666u));
            Assert.That(RegisterAccess.ReadD(ref _cpu, 6), Is.EqualTo(0x77777777u));
            Assert.That(RegisterAccess.ReadD(ref _cpu, 7), Is.EqualTo(0x88888888u));
        }

        [Test]
        public void WriteD_Byte_PreservesHighBits()
        {
            _cpu.D0 = 0xFFFFFFFF;
            RegisterAccess.WriteD(ref _cpu, 0, 0x42, OperationSize.Byte);
            Assert.That(_cpu.D0, Is.EqualTo(0xFFFFFF42u));
        }

        [Test]
        public void WriteD_Word_PreservesHighWord()
        {
            _cpu.D0 = 0xFFFFFFFF;
            RegisterAccess.WriteD(ref _cpu, 0, 0x1234, OperationSize.Word);
            Assert.That(_cpu.D0, Is.EqualTo(0xFFFF1234u));
        }

        [Test]
        public void WriteD_Long_ReplacesAll()
        {
            _cpu.D0 = 0xFFFFFFFF;
            RegisterAccess.WriteD(ref _cpu, 0, 0x12345678, OperationSize.Long);
            Assert.That(_cpu.D0, Is.EqualTo(0x12345678u));
        }

        // ===== Address Register Tests =====

        [Test]
        public void ReadA_ReturnsCorrectRegister()
        {
            _cpu.A0 = 0x10000;
            _cpu.A1 = 0x20000;
            _cpu.A2 = 0x30000;
            _cpu.A3 = 0x40000;
            _cpu.A4 = 0x50000;
            _cpu.A5 = 0x60000;
            _cpu.A6 = 0x70000;

            Assert.That(RegisterAccess.ReadA(ref _cpu, 0), Is.EqualTo(0x10000u));
            Assert.That(RegisterAccess.ReadA(ref _cpu, 1), Is.EqualTo(0x20000u));
            Assert.That(RegisterAccess.ReadA(ref _cpu, 2), Is.EqualTo(0x30000u));
            Assert.That(RegisterAccess.ReadA(ref _cpu, 3), Is.EqualTo(0x40000u));
            Assert.That(RegisterAccess.ReadA(ref _cpu, 4), Is.EqualTo(0x50000u));
            Assert.That(RegisterAccess.ReadA(ref _cpu, 5), Is.EqualTo(0x60000u));
            Assert.That(RegisterAccess.ReadA(ref _cpu, 6), Is.EqualTo(0x70000u));
        }

        [Test]
        public void ReadA7_Supervisor_ReturnsSSP()
        {
            _cpu.SupervisorFlag = 1;
            _cpu.SSP = 0xAAAA;
            _cpu.USP = 0xBBBB;

            Assert.That(RegisterAccess.ReadA(ref _cpu, 7), Is.EqualTo(0xAAAAu));
        }

        [Test]
        public void ReadA7_User_ReturnsUSP()
        {
            _cpu.SupervisorFlag = 0;
            _cpu.SSP = 0xAAAA;
            _cpu.USP = 0xBBBB;

            Assert.That(RegisterAccess.ReadA(ref _cpu, 7), Is.EqualTo(0xBBBBu));
        }

        [Test]
        public void WriteA7_Supervisor_WritesSSP()
        {
            _cpu.SupervisorFlag = 1;
            RegisterAccess.WriteA(ref _cpu, 7, 0x12345678);
            Assert.That(_cpu.SSP, Is.EqualTo(0x12345678u));
        }

        [Test]
        public void WriteA7_User_WritesUSP()
        {
            _cpu.SupervisorFlag = 0;
            RegisterAccess.WriteA(ref _cpu, 7, 0x12345678);
            Assert.That(_cpu.USP, Is.EqualTo(0x12345678u));
        }

        // ===== Increment/Decrement Tests =====

        [Test]
        public void IncA_Byte_IncrementsBy1()
        {
            _cpu.A0 = 0x1000;
            RegisterAccess.IncA(ref _cpu, 0, OperationSize.Byte);
            Assert.That(_cpu.A0, Is.EqualTo(0x1001u));
        }

        [Test]
        public void IncA_Word_IncrementsBy2()
        {
            _cpu.A0 = 0x1000;
            RegisterAccess.IncA(ref _cpu, 0, OperationSize.Word);
            Assert.That(_cpu.A0, Is.EqualTo(0x1002u));
        }

        [Test]
        public void IncA_Long_IncrementsBy4()
        {
            _cpu.A0 = 0x1000;
            RegisterAccess.IncA(ref _cpu, 0, OperationSize.Long);
            Assert.That(_cpu.A0, Is.EqualTo(0x1004u));
        }

        [Test]
        public void IncA7_Byte_IncrementsBy2_ForAlignment()
        {
            _cpu.SupervisorFlag = 1;
            _cpu.SSP = 0x1000;
            RegisterAccess.IncA(ref _cpu, 7, OperationSize.Byte);
            Assert.That(_cpu.SSP, Is.EqualTo(0x1002u), "A7 byte increment should be 2 for word alignment");
        }

        [Test]
        public void DecA_Byte_DecrementsBy1()
        {
            _cpu.A0 = 0x1000;
            RegisterAccess.DecA(ref _cpu, 0, OperationSize.Byte);
            Assert.That(_cpu.A0, Is.EqualTo(0x0FFFu));
        }

        [Test]
        public void DecA_Word_DecrementsBy2()
        {
            _cpu.A0 = 0x1000;
            RegisterAccess.DecA(ref _cpu, 0, OperationSize.Word);
            Assert.That(_cpu.A0, Is.EqualTo(0x0FFEu));
        }

        [Test]
        public void DecA_Long_DecrementsBy4()
        {
            _cpu.A0 = 0x1000;
            RegisterAccess.DecA(ref _cpu, 0, OperationSize.Long);
            Assert.That(_cpu.A0, Is.EqualTo(0x0FFCu));
        }

        [Test]
        public void DecA7_Byte_DecrementsBy2_ForAlignment()
        {
            _cpu.SupervisorFlag = 0;
            _cpu.USP = 0x1000;
            RegisterAccess.DecA(ref _cpu, 7, OperationSize.Byte);
            Assert.That(_cpu.USP, Is.EqualTo(0x0FFEu), "A7 byte decrement should be 2 for word alignment");
        }
    }
}
