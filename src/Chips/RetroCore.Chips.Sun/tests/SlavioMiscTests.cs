//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Tests for the SLAVIO misc chip. Covers register round-trips, the
    /// power-fail IRQ gating logic, and SYSCTRL clear-on-read semantics.
    /// </summary>
    [TestFixture]
    public class SlavioMiscTests
    {
        [Test]
        public void Reset_DefaultLedPattern_NoIrq()
        {
            SlavioMisc m = new SlavioMisc();
            Assert.That(m.Led, Is.EqualTo((ushort)0x7F),
                "LED defaults to 0x7F (all lit) at bring-up");
            Assert.That(m.Cfg, Is.EqualTo((byte)0));
        }

        [Test]
        public void RegisterRoundTrips()
        {
            SlavioMisc m = new SlavioMisc();
            m.WriteApc(0xAB);
            Assert.That(m.ReadApc(), Is.EqualTo((byte)0xAB));

            m.WriteDiag(0x55);
            Assert.That(m.ReadDiag(), Is.EqualTo((byte)0x55));

            m.WriteMdm(0x99);
            Assert.That(m.ReadMdm(), Is.EqualTo((byte)0x99));

            m.WriteLed(0x1234);
            Assert.That(m.ReadLed(), Is.EqualTo((ushort)0x1234));
        }

        [Test]
        public void WriteAux1_StoresLedMonitorMuxAndLinkTest_NotTcOrDensity()
        {
            // NCR89C105 manual page 6-47, Figure 6-21: L (bit 0), M (bit 2) and E (bit 3) are
            // kept; T (bit 1) is a pulse that reads 0; D (bit 5) is an input; bits 7, 6 and 4 read 0.
            SlavioMisc m = new SlavioMisc();
            m.OnTerminalCountPulse += () => { };
            m.WriteAux1(0xFF);
            Assert.That(m.ReadAux1(), Is.EqualTo((byte)0x0D));
        }

        [Test]
        public void WriteAux1_TcBit_PulsesTheFloppyTerminalCountAndReadsBackZero()
        {
            SlavioMisc m = new SlavioMisc();
            int pulses = 0;
            m.OnTerminalCountPulse += () => pulses++;
            m.WriteAux1(0x02);
            Assert.That(pulses, Is.EqualTo(1));
            Assert.That(m.ReadAux1(), Is.EqualTo((byte)0x00));
            m.WriteAux1(0x01);
            Assert.That(pulses, Is.EqualTo(1), "T = 0 raises no pulse");
        }

        [Test]
        public void ReadAux1_DensityBit_FollowsThePinAndIgnoresWrites()
        {
            SlavioMisc m = new SlavioMisc();
            m.WriteAux1(0x20);
            Assert.That(m.ReadAux1(), Is.EqualTo((byte)0x00), "D is read only");
            m.HighDensitySense = true;
            Assert.That(m.ReadAux1(), Is.EqualTo((byte)0x20));
        }

        [Test]
        public void Reset_ClearsAux1LedMonitorMuxAndLinkTest()
        {
            SlavioMisc m = new SlavioMisc();
            m.WriteAux1(0x0D);
            m.Reset();
            Assert.That(m.ReadAux1(), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void PowerFail_RaisesIrqOnlyWhenPwrIntEnSet()
        {
            SlavioMisc m = new SlavioMisc();
            bool? lastEvent = null;
            int eventCount = 0;
            m.OnPowerFailIrq += a =>
            {
                lastEvent = a;
                eventCount++;
            };

            // Fail without PWRINTEN — no IRQ
            m.SetPowerFail(true);
            Assert.That(eventCount, Is.EqualTo(0),
                "Power-fail must NOT raise IRQ while CFG.PWRINTEN is clear");

            // Enable PWRINTEN — IRQ raises
            m.WriteCfg(0x08);   // PWRINTEN
            Assert.That(lastEvent, Is.True);
            Assert.That(eventCount, Is.EqualTo(1));

            // Ack via AUX2 PWRINTCLR — IRQ lowers
            m.WriteAux2(0x02);
            Assert.That(lastEvent, Is.False);
            Assert.That(eventCount, Is.EqualTo(2));
        }

        [Test]
        public void Reset_LowersPendingIrq()
        {
            SlavioMisc m = new SlavioMisc();
            int events = 0;
            m.OnPowerFailIrq += _ => events++;

            m.WriteCfg(0x08);
            m.SetPowerFail(true);     // IRQ goes high
            Assume.That(events, Is.EqualTo(1));

            m.Reset();
            Assert.That(events, Is.EqualTo(2),
                "Reset must lower the IRQ if it was up");
        }

        [Test]
        public void SysCtrl_ResetStat_ClearsOnRead()
        {
            SlavioMisc m = new SlavioMisc();
            m.WriteSysCtrl(0x01);                      // SYS_RESET

            uint first = m.ReadSysCtrl();
            uint second = m.ReadSysCtrl();

            Assert.That((first & 0x02u) != 0, Is.True,
                "First SYSCTRL read returns SYS_RESETSTAT");
            Assert.That((second & 0x02u) == 0, Is.True,
                "Second SYSCTRL read returns the cleared state");
        }

        // NCR89C105 manual page 6-35: SR (bit 0) "generates the equivalent of a power-on reset";
        // the chip raises OnSoftwareReset so the machine can reset the whole system.
        [Test]
        public void SysCtrl_WritingSr_RaisesSoftwareReset_OtherBitsDoNot()
        {
            SlavioMisc m = new SlavioMisc();
            int resets = 0;
            m.OnSoftwareReset += () => resets++;

            m.WriteSysCtrl(0x10);
            m.WriteSysCtrl(0x02);
            Assert.That(resets, Is.EqualTo(0), "only SR asks for a reset");

            m.WriteSysCtrl(0x01);
            Assert.That(resets, Is.EqualTo(1));
            Assert.That(m.ReadSysCtrl(peek: true) & 0x01u, Is.EqualTo(0u), "SR is self-clearing and reads 0");
        }

        // The machine resets this chip with the rest of the system, which clears RS, and then sets
        // RS again: it reads 1 after a software reset (manual page 6-35).
        [Test]
        public void MarkSoftwareReset_SetsRsAfterAReset()
        {
            SlavioMisc m = new SlavioMisc();
            m.Reset();
            Assume.That(m.ReadSysCtrl(peek: true) & 0x02u, Is.EqualTo(0u));

            m.MarkSoftwareReset();

            Assert.That(m.ReadSysCtrl(peek: true) & 0x02u, Is.EqualTo(0x02u));
        }

        [Test]
        public void Aux2_PwrFailBit_IsInputOnly()
        {
            SlavioMisc m = new SlavioMisc();
            m.WriteAux2(0x20);     // try to set PWRFAIL
            Assert.That((m.Aux2 & 0x20) == 0, Is.True,
                "PWRFAIL bit cannot be set by host writes — it's an input pin");

            m.SetPowerFail(true);
            Assert.That((m.Aux2 & 0x20) != 0, Is.True,
                "SetPowerFail latches into AUX2 bit 5");
        }
    }
}
