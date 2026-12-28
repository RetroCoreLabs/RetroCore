//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Verifies the sun4c interrupt-register priority ladder and pin-aggregation logic.
    /// </summary>
    [TestFixture]
    public class Sun4cInterruptRegisterTests
    {
        // ── Reset / construction ──────────────────────────────────────────

        [Test]
        public void Reset_LeavesHighestIplZero()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            Assert.That(ir.HighestIpl, Is.EqualTo(0));
            Assert.That(ir.Register, Is.EqualTo((byte)0));
        }

        [Test]
        public void DefaultBaseAddress_Is0xF5000000()
        {
            IMemoryDevice ir = new Sun4cInterruptRegister();
            Assert.That(ir.StartAddress, Is.EqualTo(0xF500_0000u));
            Assert.That(ir.EndAddress, Is.EqualTo(0xF500_0000u));
            Assert.That(ir.Size, Is.EqualTo(1u));
        }

        // ── Master enable gating ─────────────────────────────────────────

        [Test]
        public void MasterEnableClear_MasksEveryPin()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();

            ir.Write(Sun4cInterruptRegister.IR_ENA_CLK14 | Sun4cInterruptRegister.IR_ENA_CLK10);
            // No ENA_INT bit — even with sources gated, master disabled means IPL=0.
            ir.SetCounter14Pending(true);
            ir.SetCounter10Pending(true);
            ir.SetSccPending(true);
            ir.SetScsiPending(true);

            Assert.That(ir.HighestIpl, Is.EqualTo(0));
        }

        [Test]
        public void MasterEnableSet_UnblocksUngatedSources()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.SetSccPending(true);

            // SCC stays masked until master enable is on.
            Assert.That(ir.HighestIpl, Is.EqualTo(0));

            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            Assert.That(ir.HighestIpl, Is.EqualTo(12));
        }

        // ── Per-source gating ────────────────────────────────────────────

        [Test]
        public void Counter14_RequiresEnaClk14Gate()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);

            ir.SetCounter14Pending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(0),
                "Counter14 pending but gate clear → masked");

            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_ENA_CLK14));
            Assert.That(ir.HighestIpl, Is.EqualTo(14));
        }

        [Test]
        public void Counter10_RequiresEnaClk10Gate()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);

            ir.SetCounter10Pending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(0));

            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_ENA_CLK10));
            Assert.That(ir.HighestIpl, Is.EqualTo(10));
        }

        [Test]
        public void Scc_NotGatedByRegisterBit()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            ir.SetSccPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(12));
        }

        [Test]
        public void Floppy_IsLevel11_BetweenSccAndCounter10()
        {
            // CS p27: floppy is level 11.
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_ENA_CLK10));
            ir.SetCounter10Pending(true);
            ir.SetFloppyPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(11));
            ir.SetSccPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(12));
            ir.SetSccPending(false);
            ir.SetFloppyPending(false);
            Assert.That(ir.HighestIpl, Is.EqualTo(10));
        }

        [Test]
        public void Audio_IsLevel13_BetweenCounter14AndScc()
        {
            // SPARCstation 1 Programmer's Model 4.2.1.9: the 79C30A interrupts on level 13.
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_ENA_CLK14));
            ir.SetSccPending(true);
            ir.SetAudioPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(13));
            ir.SetCounter14Pending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(14));
            ir.SetCounter14Pending(false);
            ir.SetAudioPending(false);
            Assert.That(ir.HighestIpl, Is.EqualTo(12));
        }

        [Test]
        public void Audio_MaskedByMasterEnable()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(0);
            ir.SetAudioPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(0));
        }

        [Test]
        public void Video_IsLevel7_BetweenCounter0AndSoft6()
        {
            // SPARCstation 1 Programmer's Model, section 5: level 7 is "Video, Sbus IRQ5".
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_SOFT_INT6 | Sun4cInterruptRegister.IR_ENA_CLK10);

            ir.SetVideoPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(7));
            ir.SetCounter10Pending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(10));
            ir.SetCounter10Pending(false);
            ir.SetVideoPending(false);
            Assert.That(ir.HighestIpl, Is.EqualTo(6));

            ir.SetVideoPending(true);
            ir.Reset();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            Assert.That(ir.HighestIpl, Is.Zero, "a reset drops it");
        }

        [Test]
        public void Ethernet_IsLevel5_BetweenSoft6AndSoft4()
        {
            // S4 Chip Set CS p27: level 5 is Ethernet.
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_SOFT_INT4));
            ir.SetEthernetPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(5));
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_SOFT_INT6));
            Assert.That(ir.HighestIpl, Is.EqualTo(6));
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            ir.SetEthernetPending(false);
            Assert.That(ir.HighestIpl, Is.EqualTo(0));
        }

        [Test]
        public void Ethernet_MaskedByMasterEnable_AndClearedByReset()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(0);
            ir.SetEthernetPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(0));
            ir.Reset();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            Assert.That(ir.HighestIpl, Is.EqualTo(0), "reset clears the pin");
        }

        [Test]
        public void Scsi_NotGatedByRegisterBit()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            ir.SetScsiPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(3));
        }

        // ── Software interrupts ──────────────────────────────────────────

        [Test]
        public void SoftInt6_DrivesIpl6()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_SOFT_INT6));
            Assert.That(ir.HighestIpl, Is.EqualTo(6));
        }

        [Test]
        public void SoftInt4_DrivesIpl4()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_SOFT_INT4));
            Assert.That(ir.HighestIpl, Is.EqualTo(4));
        }

        [Test]
        public void SoftInt1_DrivesIpl1()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_SOFT_INT1));
            Assert.That(ir.HighestIpl, Is.EqualTo(1));
        }

        // ── Priority ladder ──────────────────────────────────────────────

        [Test]
        public void PriorityLadder_HighestPendingWins()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT
                            | Sun4cInterruptRegister.IR_ENA_CLK14
                            | Sun4cInterruptRegister.IR_ENA_CLK10
                            | Sun4cInterruptRegister.IR_SOFT_INT6));

            // Stack every source. 14 > 12 > 10 > 6 > 3 > 1 → expect 14.
            ir.SetCounter14Pending(true);
            ir.SetCounter10Pending(true);
            ir.SetSccPending(true);
            ir.SetScsiPending(true);

            Assert.That(ir.HighestIpl, Is.EqualTo(14));
        }

        [Test]
        public void ClearingHighestSource_FallsThroughToNextPriority()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT
                            | Sun4cInterruptRegister.IR_ENA_CLK14
                            | Sun4cInterruptRegister.IR_ENA_CLK10));

            ir.SetCounter14Pending(true);
            ir.SetSccPending(true);
            ir.SetCounter10Pending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(14));

            ir.SetCounter14Pending(false);
            Assert.That(ir.HighestIpl, Is.EqualTo(12), "SCC at IPL 12 next");

            ir.SetSccPending(false);
            Assert.That(ir.HighestIpl, Is.EqualTo(10), "Counter10 at IPL 10 next");

            ir.SetCounter10Pending(false);
            Assert.That(ir.HighestIpl, Is.EqualTo(0));
        }

        // ── OnIplChanged event ───────────────────────────────────────────

        [Test]
        public void OnIplChanged_FiresOnlyOnTransition()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            List<int> seen = new List<int>();
            ir.OnIplChanged += ipl => seen.Add(ipl);

            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);     // 0 → 0, no fire
            ir.SetSccPending(true);                          // 0 → 12, fire
            ir.SetSccPending(true);                          // no change, no fire
            ir.SetSccPending(false);                         // 12 → 0, fire
            ir.SetSccPending(false);                         // no change, no fire

            Assert.That(seen, Is.EqualTo(new[] { 12, 0 }));
        }

        // ── IMemoryDevice surface ───────────────────────────────────────

        [Test]
        public void IMemoryDevice_ReadByte_ReturnsRegister()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            IMemoryDevice mem = ir;

            mem.WriteByte(0xF500_0000, (byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_SOFT_INT6));
            Assert.That(mem.ReadByte(0xF500_0000),
                Is.EqualTo((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_SOFT_INT6)));
            Assert.That(ir.HighestIpl, Is.EqualTo(6));
        }

        [Test]
        public void Reset_AfterInterruptsPending_ReturnsToZero()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            ir.SetSccPending(true);
            Assert.That(ir.HighestIpl, Is.EqualTo(12));

            ir.Reset();

            Assert.That(ir.HighestIpl, Is.EqualTo(0));
            Assert.That(ir.Register, Is.EqualTo((byte)0));
        }
    }
}
