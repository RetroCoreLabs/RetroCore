//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Smoke tests proving the PIC16C5x CPU sits correctly on the
    /// <see cref="CpuBase"/> / <see cref="RegistersBase"/> hierarchy: base fields are
    /// populated, the typed accessors avoid casts, registers reflect their attribute
    /// metadata, and a reset returns the machine to the documented clean state.
    /// </summary>
    [TestFixture]
    public class Pic16C5xInheritanceTests
    {
        private static Pic16C5xCpu NewCpu(Pic16C5xVariant variant = Pic16C5xVariant.Pic1654S)
        {
            return new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus(), variant);
        }

        [Test]
        public void Cpu_Is_CpuBase()
        {
            Pic16C5xCpu cpu = NewCpu();
            Assert.That(cpu, Is.InstanceOf<CpuBase>());
        }

        [Test]
        public void Bus_MatchesConstructorArgument()
        {
            Pic16C5xTestFixture.NullBus bus = new Pic16C5xTestFixture.NullBus();
            Pic16C5xCpu cpu = new Pic16C5xCpu(bus);
            Assert.That(cpu.Bus, Is.SameAs(bus));
        }

        [Test]
        public void CpuRegisters_IsConcreteType_ViaImplicitUpcast()
        {
            Pic16C5xCpu cpu = NewCpu();
            Assert.That(cpu.CpuRegisters, Is.InstanceOf<Pic16C5xRegisters>());
            Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
        }

        [Test]
        public void Registers_ExposesConcreteType_WithoutCast()
        {
            Pic16C5xCpu cpu = NewCpu();
            cpu.Registers.W = 0xAB;
            Assert.That(cpu.Registers.W, Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void Variant_DefaultsToPic1654S()
        {
            Pic16C5xCpu cpu = new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus());
            Assert.That(cpu.Variant, Is.EqualTo(Pic16C5xVariant.Pic1654S));
        }

        [Test]
        public void Endian_IsLittleEndian()
        {
            Pic16C5xCpu cpu = NewCpu();
            Assert.That(cpu.Endian, Is.EqualTo(Endian.LittleEndian));
        }

        [Test]
        public void Pic1654S_ClockDivider_Is8()
        {
            // PIC1654S override: this part divides the oscillator by 8, not 4.
            Pic16C5xCpu cpu = NewCpu(Pic16C5xVariant.Pic1654S);
            Assert.That(cpu.ClockDivider, Is.EqualTo(8));
        }

        [Test]
        public void Pic16C54_ClockDivider_Is4()
        {
            Pic16C5xCpu cpu = NewCpu(Pic16C5xVariant.Pic16C54);
            Assert.That(cpu.ClockDivider, Is.EqualTo(4));
        }

        [Test]
        public void AddressMask_MatchesProgramWidth()
        {
            // PIC1654S: 9-bit program counter → 0x1FF.
            Assert.That(NewCpu(Pic16C5xVariant.Pic1654S).AddressMask, Is.EqualTo(0x1FFu));
            // PIC16C56: 10-bit → 0x3FF; PIC16C57: 11-bit → 0x7FF.
            Assert.That(NewCpu(Pic16C5xVariant.Pic16C56).AddressMask, Is.EqualTo(0x3FFu));
            Assert.That(NewCpu(Pic16C5xVariant.Pic16C57).AddressMask, Is.EqualTo(0x7FFu));
        }

        [Test]
        public void GetRegisterInfo_FindsAttributedRegisters()
        {
            Pic16C5xCpu cpu = NewCpu();
            RegisterInfo info = cpu.Registers.GetRegisterInfo();
            // After power-on TO and PD are 1 (DS30453D, Table 5-1, page 19) and Z, DC and C are 0 here: a
            // small letter for a 0, in the order C, DC, Z, PD, TO.
            Assert.That(info.Flags, Is.EqualTo("cdzPT"));
            // The PIC1654S has ports A and B only (DS33013A, page 4-37).
            Assert.That(string.Join(" ", info.Registers.Keys),
                Is.EqualTo("PC STATUS W FSR OPTION TMR0 STK1 STK0 PORTA PORTB TRISA TRISB Flags"));
        }

        /// <summary>
        /// The debugger is shown port C, port D and TRISC on the devices that have them, and on no other.
        /// </summary>
        /// <remarks>
        /// Port C: PIC16C55 and PIC16C57 (DS30453D, 7.3, page 35), PIC1650A and PIC1655A (General Instrument
        /// "PIC Series Microcomputer Data Manual", April 1983, page 34). Port D: PIC1650A (the same page).
        /// TRISC: PIC16C55 and PIC16C57 (DS30453D, 7.4, page 35); the NMOS parts have no TRIS.
        /// </remarks>
        /// <param name="variant">
        /// The device.
        /// </param>
        /// <param name="stackAndPorts">
        /// The names in the group "Control", in the order shown.
        /// </param>
        [TestCase(Pic16C5xVariant.Pic16C54, "STK1 STK0 PORTA PORTB TRISA TRISB")]
        [TestCase(Pic16C5xVariant.Pic16C55, "STK1 STK0 PORTA PORTB PORTC TRISA TRISB TRISC")]
        [TestCase(Pic16C5xVariant.Pic16C56, "STK1 STK0 PORTA PORTB TRISA TRISB")]
        [TestCase(Pic16C5xVariant.Pic16C57, "STK1 STK0 PORTA PORTB PORTC TRISA TRISB TRISC")]
        [TestCase(Pic16C5xVariant.Pic16C58, "STK1 STK0 PORTA PORTB TRISA TRISB")]
        [TestCase(Pic16C5xVariant.Pic1650, "STK1 STK0 PORTA PORTB PORTC PORTD TRISA TRISB")]
        [TestCase(Pic16C5xVariant.Pic1654S, "STK1 STK0 PORTA PORTB TRISA TRISB")]
        [TestCase(Pic16C5xVariant.Pic1655, "STK1 STK0 PORTA PORTB PORTC TRISA TRISB")]
        public void RegisterList_HasThePortsOfTheDevice(Pic16C5xVariant variant, string stackAndPorts)
        {
            Pic16C5xCpu cpu = NewCpu(variant);

            RegisterLayout layout = cpu.Registers.GetRegisterLayout();
            List<string> shown = new List<string>();
            for (int i = 0; i < layout.Groups[2].Registers.Count; i++) shown.Add(layout.Groups[2].Registers[i].Metadata!.Name!);
            Assert.That(layout.Groups[2].GroupName, Is.EqualTo("Control"));
            Assert.That(string.Join(" ", shown), Is.EqualTo(stackAndPorts));

            // The flat list has the same registers, numbered without a hole.
            RegisterInfo info = cpu.Registers.GetRegisterInfo();
            Assert.That(string.Join(" ", info.Registers.Keys),
                Is.EqualTo("PC STATUS W FSR OPTION TMR0 " + stackAndPorts + " Flags"));
            int number = 0;
            foreach (RegisterDetail detail in info.Registers.Values)
            {
                if (detail.registerName == "Flags") continue;   // text, it has no number
                Assert.That(detail.GdbIndex, Is.EqualTo(number), detail.registerName);
                number++;
            }
        }

        /// <summary>
        /// The new registers show the latches and the direction the program wrote.
        /// </summary>
        [Test]
        public void RegisterList_ShowsWhatTheProgramWroteToPortCAndD()
        {
            // PIC1650A: MOVLW 5Ah, MOVWF 7 (port C), MOVLW 3Ch, MOVWF 8 (port D).
            Pic16C5xCpu nmos = NewCpu(Pic16C5xVariant.Pic1650);
            nmos.LoadProgram(new ushort[] { 0xC5A, 0x027, 0xC3C, 0x028 });
            nmos.Registers.PC = 0;
            for (int i = 0; i < 4; i++) nmos.ExecuteOne();
            RegisterInfo info = nmos.Registers.GetRegisterInfo();
            Assert.That(info.Registers["PORTC"].registerValue, Is.EqualTo(0x5Aul));
            Assert.That(info.Registers["PORTD"].registerValue, Is.EqualTo(0x3Cul));

            // PIC16C55: MOVLW 0Fh, TRIS 7 (port C), MOVLW A5h, MOVWF 7.
            Pic16C5xCpu cmos = NewCpu(Pic16C5xVariant.Pic16C55);
            cmos.LoadProgram(new ushort[] { 0xC0F, 0x007, 0xCA5, 0x027 });
            cmos.Registers.PC = 0;
            for (int i = 0; i < 4; i++) cmos.ExecuteOne();
            info = cmos.Registers.GetRegisterInfo();
            Assert.That(info.Registers["TRISC"].registerValue, Is.EqualTo(0x0Ful));
            Assert.That(info.Registers["PORTC"].registerValue, Is.EqualTo(0xA5ul));
        }

        [Test]
        public void GetRegisterLayout_OrdersGroups_Core_Main_Control()
        {
            Pic16C5xCpu cpu = NewCpu();
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();
            Assert.That(layout.Groups, Has.Count.EqualTo(3));
            Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
            Assert.That(layout.Groups[1].GroupName, Is.EqualTo("Main"));
            Assert.That(layout.Groups[2].GroupName, Is.EqualTo("Control"));
        }

        [Test]
        public void Flags_RoundTripViaString()
        {
            Pic16C5xCpu cpu = NewCpu();
            cpu.Registers.CF = true;
            cpu.Registers.DC = false;
            cpu.Registers.ZF = true;
            cpu.Registers.PD = false;
            cpu.Registers.TO = true;

            string rendered = cpu.Registers.GetFlagsAsString();
            Assert.That(rendered, Is.EqualTo("CdZpT"));

            Pic16C5xRegisters rebuilt = new Pic16C5xRegisters(Pic16C5xVariantProfile.Resolve(Pic16C5xVariant.Pic1654S));
            rebuilt.SetFlagsFromString(rendered);
            Assert.That(rebuilt.CF, Is.True);
            Assert.That(rebuilt.DC, Is.False);
            Assert.That(rebuilt.ZF, Is.True);
            Assert.That(rebuilt.PD, Is.False);
            Assert.That(rebuilt.TO, Is.True);
        }

        [Test]
        public void Reset_ClearsBaseCounters_And_SetsResetVector()
        {
            Pic16C5xCpu cpu = NewCpu();
            cpu.ExecuteOne();
            cpu.Reset();

            // PIC resets to the TOP of program memory (program_mask = 0x1FF for the 1654S).
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x1FFu));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0));
            Assert.That(cpu.TotalCycles, Is.EqualTo(0));
        }
    }
}
