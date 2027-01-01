//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Devices;
using RetroCore.Machines.Sun3.Mmu;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests.Devices
{
    /// <summary>
    /// The memory error registers as the Sun-3 Architecture Manual 2.0 tells them, section 5.5, pages 23
    /// to 25, and the retrace request of the interrupt register, page 27.
    /// </summary>
    [TestFixture]
    public class Sun3MemoryErrorManualTests
    {
        private const uint Control = Sun3MemoryErrorRegister.OBIO_BASE;
        private const uint Address = Control + 4;
        private const byte Check = 0x10;
        private const byte Test = 0x20;
        private const byte Interrupt = 0x40;
        private const byte Active = 0x80;

        private Sun3MemoryErrorRegister _register = null!;
        private bool _line;

        [SetUp]
        public void SetUp()
        {
            _register = new Sun3MemoryErrorRegister();
            _line = false;
            _register.OnInterruptChanged += asserted => _line = asserted;
        }

        /// <summary>
        /// Bits 3 to 0 name the byte: bit 3 for D31 to D24, which is byte 0 of the word. The address
        /// register holds the bus cycle.
        /// </summary>
        [TestCase(0u, 0x08)]
        [TestCase(1u, 0x04)]
        [TestCase(2u, 0x02)]
        [TestCase(3u, 0x01)]
        public void WrongByte_IsNamed_WithItsAddress(uint lane, int bit)
        {
            WriteWrong(0x1000 + lane);
            _register.WriteByte(Control, Check | Interrupt);
            _register.TriggerParityError(0x5ABC_DE00 + lane, 0x1000 + lane);
            Assert.That(_register.ReadByte(Control), Is.EqualTo((byte)(Active | Interrupt | Check | bit)));
            Assert.That(ReadAddress(), Is.EqualTo(0x5ABC_DE00 + lane));
            Assert.That(_line, Is.True);
        }

        /// <summary>
        /// The first error stays, with its address, whatever follows.
        /// </summary>
        [Test]
        public void SecondError_ChangesNothing()
        {
            WriteWrong(0x1000);
            WriteWrong(0x2003);
            _register.WriteByte(Control, Check);
            _register.TriggerParityError(0x1000, 0x1000);
            _register.TriggerParityError(0x2003, 0x2003);
            Assert.That(_register.Csr & 0x0F, Is.EqualTo(0x08));
            Assert.That(ReadAddress(), Is.EqualTo(0x1000u));

            _register.WriteByte(Address, 0);
            _register.TriggerParityError(0x2003, 0x2003);
            Assert.That(_register.Csr & 0x0F, Is.EqualTo(0x01), "after the clear the next one is taken");
            Assert.That(ReadAddress(), Is.EqualTo(0x2003u));
        }

        /// <summary>
        /// Only a write to bits 31 to 24 of the address register clears the error; the enables stay.
        /// </summary>
        [Test]
        public void OnlyTheHighAddressByte_ClearsTheError()
        {
            MakeError();
            for (uint i = 1; i < 4; i++) _register.WriteByte(Address + i, 0xFF);
            _register.WriteByte(Control, Check | Interrupt);
            Assert.That(_register.Csr & 0x8F, Is.EqualTo(0x88));
            _register.WriteByte(Address, 0xFF);
            Assert.That(_register.Csr, Is.EqualTo((byte)(Check | Interrupt)));
            Assert.That(ReadAddress(), Is.Zero);
            Assert.That(_line, Is.False);
        }

        /// <summary>
        /// The parity check turned off clears the error too.
        /// </summary>
        [Test]
        public void CheckOff_ClearsTheError()
        {
            MakeError();
            _register.WriteByte(Control, Interrupt);
            Assert.That(_register.Csr, Is.EqualTo(Interrupt));
            Assert.That(_line, Is.False);
            _register.WriteByte(Control, Interrupt | Check);
            Assert.That(_register.Csr, Is.EqualTo((byte)(Interrupt | Check)));
        }

        /// <summary>
        /// Without the interrupt enable the error is stored but bit 7 and the line stay off; they come
        /// when it is enabled.
        /// </summary>
        [Test]
        public void InterruptEnable_GatesTheInterrupt()
        {
            WriteWrong(0x1000);
            _register.WriteByte(Control, Check);
            _register.TriggerParityError(0x1000, 0x1000);
            Assert.That(_register.Csr, Is.EqualTo((byte)(Check | 0x08)));
            Assert.That(_line, Is.False);
            _register.WriteByte(Control, Check | Interrupt);
            Assert.That(_line, Is.True);
            Assert.That(_register.Csr & Active, Is.EqualTo(Active));
        }

        /// <summary>
        /// A read is an error only when the check is on and the byte is a wrong one; a write with the
        /// test bit off puts it right.
        /// </summary>
        [Test]
        public void WrongParity_BelongsToItsByte()
        {
            WriteWrong(0x1000);
            _register.WriteByte(Control, 0);
            _register.TriggerParityError(0x1000, 0x1000);
            _register.WriteByte(Control, Check);
            _register.TriggerParityError(0x1001, 0x1001);
            Assert.That(_register.Csr, Is.EqualTo(Check));
            _register.NotifyObmemRamWrite(0x1000);
            _register.TriggerParityError(0x1000, 0x1000);
            Assert.That(_register.Csr, Is.EqualTo(Check));
        }

        /// <summary>
        /// The translator asks for the two fields on every access; on a running system both are false.
        /// </summary>
        [Test]
        public void Gates_AreOpenOnlyWhileThereIsSomethingToDo()
        {
            _register.WriteByte(Control, Check | Interrupt);
            Assert.That((_register.ParityTestArmed, _register.ParityCheckArmed), Is.EqualTo((false, false)), "a running system");
            _register.WriteByte(Control, Test);
            Assert.That((_register.ParityTestArmed, _register.ParityCheckArmed), Is.EqualTo((true, false)));
            _register.NotifyObmemRamWrite(0x1000);
            _register.WriteByte(Control, Check);
            Assert.That((_register.ParityTestArmed, _register.ParityCheckArmed), Is.EqualTo((true, true)), "a wrong byte is left");
            _register.NotifyObmemRamWrite(0x1000);
            Assert.That((_register.ParityTestArmed, _register.ParityCheckArmed), Is.EqualTo((false, false)), "and put right");
        }

        /// <summary>
        /// A reset clears the control register and the error.
        /// </summary>
        [Test]
        public void Reset_ClearsEverything()
        {
            MakeError();
            _register.Reset();
            Assert.That(_register.Csr, Is.Zero);
            Assert.That(ReadAddress(), Is.Zero);
            Assert.That(_line, Is.False);
            Assert.That((_register.ParityTestArmed, _register.ParityCheckArmed), Is.EqualTo((false, false)));
        }

        /// <summary>
        /// Through the address translator: the error register gets the context in bits 30 to 28 and the
        /// virtual address, and another physical page with the same virtual address is no error.
        /// </summary>
        [TestCase(AccessKind.Read)]
        [TestCase(AccessKind.InstructionFetch)]
        public void Translator_StoresContextAndVirtualAddress(AccessKind kind)
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            Sun3MMU mmu = machine.MmuChip;
            mmu.Context = 5;
            Sun3BootTranslator translator = machine.Translator;
            uint virtualAddress = 0x0000_4002;
            Map(mmu, virtualAddress, 0x1_2000);
            Assert.That(translator.Translate(virtualAddress, AccessKind.Write, 5, out uint physical, out _, out _), Is.True);
            Assert.That(physical, Is.EqualTo(0x1_2002u));

            machine.MemoryError.WriteByte(Control, Test);
            translator.Translate(virtualAddress, AccessKind.Write, 5, out _, out _, out _);
            machine.MemoryError.WriteByte(Control, Check);
            translator.Translate(virtualAddress + 1, kind, 5, out _, out _, out _);
            Assert.That(machine.MemoryError.Csr, Is.EqualTo(Check));
            translator.Translate(virtualAddress, kind, 5, out _, out _, out _);
            Assert.That(machine.MemoryError.Csr, Is.EqualTo((byte)(Check | 0x02)));
            Assert.That(machine.MemoryError.FaultVAddr, Is.EqualTo(0x5000_4002u));
        }

        /// <summary>
        /// Page 27: the start of the vertical retrace sets the video request while EN.INT4 is 1; turning
        /// EN.INT4 off clears it, and it does not come back by itself.
        /// </summary>
        [Test]
        public void RetraceRequest_StaysUntilEnInt4IsTurnedOff()
        {
            const byte Master = Sun3InterruptRegister.IREG_INTS_ENAB;
            const byte Video = Sun3InterruptRegister.IREG_VIDEO_ENAB;
            Sun3InterruptRegister register = new Sun3InterruptRegister();
            int level = 0;
            register.OnIplChanged += now => level = now;

            register.SetVideoRetrace(true);
            register.WriteByte(Sun3InterruptRegister.OBIO_BASE, Master | Video);
            Assert.That(level, Is.Zero, "the retrace before does not count");
            register.SetVideoRetrace(true);
            Assert.That(level, Is.EqualTo(4));
            register.NotifyCpuAcknowledged(4);
            Assert.That(level, Is.EqualTo(4), "the processor's answer clears nothing");
            register.WriteByte(Sun3InterruptRegister.OBIO_BASE, Master);
            Assert.That(level, Is.Zero);
            register.WriteByte(Sun3InterruptRegister.OBIO_BASE, Master | Video);
            Assert.That(level, Is.Zero, "cleared, not hidden");
        }

        /// <summary>
        /// The screen on the board gives that request at its refresh rate, in emulated time, and is dark
        /// after a reset because the VIDEO bit of the enable register is 0.
        /// </summary>
        [Test]
        public void BuiltInScreen_InterruptsAtLevel4_66TimesASecond()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            Assert.That(machine.Screens.BuiltIn.VideoEnabled, Is.False);
            int count = 0;
            byte on = Sun3InterruptRegister.IREG_INTS_ENAB | Sun3InterruptRegister.IREG_VIDEO_ENAB;
            machine.InterruptRegister.WriteByte(Sun3InterruptRegister.OBIO_BASE, on);
            for (long i = 0; i < machine.Config.CpuClockHz; i++)
            {
                machine.DeviceScheduler!.ProcessTick();
                if (machine.InterruptRegister.LastIplDriven != 4) continue;
                count++;
                machine.InterruptRegister.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
                machine.InterruptRegister.WriteByte(Sun3InterruptRegister.OBIO_BASE, on);
            }

            Assert.That(count, Is.InRange(65, 66));
        }

        private static void Map(Sun3MMU mmu, uint virtualAddress, uint physicalAddress)
        {
            // One segment of 16 pages of 8 KB; the entry is valid, writable and points to main memory.
            mmu.WriteSegmap(virtualAddress, 3);
            mmu.WritePte(virtualAddress, 0xC000_0000u | physicalAddress >> 13);
        }

        private void WriteWrong(uint physicalAddress)
        {
            _register.WriteByte(Control, Test);
            _register.NotifyObmemRamWrite(physicalAddress);
        }

        private void MakeError()
        {
            WriteWrong(0x1000);
            _register.WriteByte(Control, Check | Interrupt);
            _register.TriggerParityError(0x0123_4567, 0x1000);
            Assert.That(_line, Is.True);
        }

        private uint ReadAddress()
        {
            uint value = 0;
            for (uint i = 0; i < 4; i++) value = value << 8 | _register.ReadByte(Address + i);
            return value;
        }
    }
}
