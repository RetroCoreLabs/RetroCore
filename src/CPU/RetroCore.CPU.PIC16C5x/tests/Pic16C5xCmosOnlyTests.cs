//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Tests for the system instructions OPTION / SLEEP / CLRWDT / TRIS, which exist
    /// only on the CMOS parts (here the PIC16C54). On the GI parts those encodings
    /// decode as NOP — verified separately in <see cref="Pic16C5xGiDecodesAsNopTests"/>.
    /// </summary>
    [TestFixture]
    public class Pic16C5xCmosOnlyTests : Pic16C5xTestFixture
    {
        /// <summary>
        /// Use a CMOS part so the system-opcode table is consulted.
        /// </summary>
        protected override Pic16C5xVariant Variant => Pic16C5xVariant.Pic16C54;

        [Test]
        public void OPTION_LoadsOptionRegisterFromW()
        {
            W = 0xFF;
            LoadProg((ushort)OPTION);
            Step();
            // Only the defined bits T0CS|T0SE|PSA|PS (0x3F) load from W.
            Assert.That(cpu.Registers.OPTION, Is.EqualTo((byte)0x3F));
        }

        [Test]
        public void TRISB_LoadsDirectionRegisterFromW()
        {
            W = 0xAA;
            LoadProg((ushort)TRIS_B);
            Step();
            Assert.That(cpu.Registers.TRISB, Is.EqualTo((byte)0xAA));
        }

        [Test]
        public void TRISA_ForcesHighNibbleToInput()
        {
            // Port A is a 4-bit port; TRIS A always keeps the high nibble as input (1).
            W = 0x0A;
            LoadProg((ushort)TRIS_A);
            Step();
            Assert.That(cpu.Registers.TRISA, Is.EqualTo((byte)0xFA)); // 0x0A | 0xF0
        }

        [Test]
        public void TRIS_FiresTrisChangeEvent()
        {
            Pic16C5xPort firedPort = (Pic16C5xPort)(-1);
            byte firedMask = 0;
            cpu.OnTrisChange += (port, mask) => { firedPort = port; firedMask = mask; };
            W = 0x3C;
            LoadProg((ushort)TRIS_B);
            Step();
            Assert.That(firedPort, Is.EqualTo(Pic16C5xPort.PortB));
            Assert.That(firedMask, Is.EqualTo((byte)0x3C));
        }

        [Test]
        public void SLEEP_ClearsPowerDown_SetsTimeOut()
        {
            LoadProg((ushort)SLEEP);
            Step();
            Assert.That(cpu.Registers.PD, Is.False); // power-down entered
            Assert.That(cpu.Registers.TO, Is.True);
        }

        [Test]
        public void SLEEP_ThenIdles_PcDoesNotAdvance()
        {
            LoadProg((ushort)SLEEP, (ushort)MOVLW); // a 2nd instr that must NOT run
            Step();                                  // execute SLEEP; PC → 1
            uint pcAfterSleep = PC;
            Step();                                  // asleep: idle, no fetch
            Assert.That(PC, Is.EqualTo(pcAfterSleep)); // PC frozen while asleep
        }

        [Test]
        public void CLRWDT_SetsTimeOutAndPowerDown()
        {
            // Pre-clear TO (simulating a prior timeout). PD must stay set — clearing it
            // would put the core to sleep and CLRWDT would never run.
            cpu.Registers.TO = false;
            LoadProg((ushort)CLRWDT);
            Step();
            Assert.That(cpu.Registers.TO, Is.True);
            Assert.That(cpu.Registers.PD, Is.True);
        }

        [Test]
        public void TRISC_OnTwoPortPart_IsIllegalNoOp()
        {
            // The PIC16C54 has no port C, so TRIS C is illegal (logged, no effect).
            byte before = cpu.Registers.TRISB;
            W = 0x55;
            LoadProg((ushort)TRIS_C);
            Assert.That(() => Step(), Throws.Nothing);
            Assert.That(cpu.Registers.TRISB, Is.EqualTo(before)); // nothing changed
        }
    }

    /// <summary>
    /// Verifies that on the GI PIC1654S the system-opcode encodings (OPTION / SLEEP /
    /// CLRWDT / TRIS) decode as NOP — the GI parts never consult the CMOS system-opcode
    /// table. This is a deliberate, faithful divergence between the GI and CMOS decode.
    /// </summary>
    [TestFixture]
    public class Pic16C5xGiDecodesAsNopTests : Pic16C5xTestFixture
    {
        // Default fixture variant is the GI PIC1654S.

        [Test]
        public void OPTION_Encoding_IsNop_OnGiPart()
        {
            // OPTION would load W (=0) into OPTION; as a NOP, OPTION keeps its reset 0x3F.
            W = 0x00;
            LoadProg((ushort)OPTION);
            Step();
            Assert.That(cpu.Registers.OPTION, Is.EqualTo((byte)0x3F)); // unchanged → NOP
        }

        [Test]
        public void SLEEP_Encoding_IsNop_OnGiPart()
        {
            // SLEEP would clear PD; as a NOP, PD stays set (its reset value).
            LoadProg((ushort)SLEEP);
            Step();
            Assert.That(cpu.Registers.PD, Is.True); // not cleared → NOP
        }

        [Test]
        public void TRIS_Encoding_IsNop_OnGiPart()
        {
            // TRIS A would load TRISA; as a NOP, TRISA stays at its reset 0xFF.
            W = 0x00;
            LoadProg((ushort)TRIS_A);
            Step();
            Assert.That(cpu.Registers.TRISA, Is.EqualTo((byte)0xFF)); // unchanged → NOP
        }
    }
}
