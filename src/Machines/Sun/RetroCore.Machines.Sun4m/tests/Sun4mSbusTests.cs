//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Sun4m;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// <see cref="Sun4mSbus"/>: the slots and the wired-OR interrupt levels of a Sun-4m SBus.
    /// </summary>
    [TestFixture]
    public class Sun4mSbusTests
    {
        private const uint Level2 = 1u << Sun4mSlavio.IrqSbusLevel2;
        private const uint Level5 = 1u << Sun4mSlavio.IrqSbusLevel5;

        private Sun4mSlavio _slavio = null!;
        private Sun4mSbus _sbus = null!;

        [SetUp]
        public void SetUp()
        {
            _slavio = new Sun4mSlavio(idpromMachineType: 0x80);
            _sbus = new Sun4mSbus(_slavio);
        }

        [Test]
        public void Level_StaysUp_WhileAnotherSlotStillPullsIt()
        {
            // The SBus levels are open-drain lines: one device letting go leaves another's request.
            _sbus.SetLevel(Sun4mSbus.OnBoardSlot, 2, true);
            _sbus.SetLevel(1, 2, true);
            _sbus.SetLevel(Sun4mSbus.OnBoardSlot, 2, false);

            Assert.That(_slavio.IntCtl.MasterPending & Level2, Is.EqualTo(Level2), "slot 1 still pulls level 2");

            _sbus.SetLevel(1, 2, false);
            Assert.That(_slavio.IntCtl.MasterPending & Level2, Is.EqualTo(0u));
        }

        [Test]
        public void Level_ReachesItsOwn89C105Bit()
        {
            // Bits 7 to 13 of the master source register are SBus levels 1 to 7.
            _sbus.SetLevel(2, 5, true);

            Assert.That(_slavio.IntCtl.MasterPending & (Level2 | Level5), Is.EqualTo(Level5));
        }

        // The GX drives SBIRQ5* (Single Chip GX/TGX Theory of Operations, Sun, July 1993); SunOS
        // prints "cgsix0 at SBus slot 3 0x0 pri 9 (sbus level 5)" on the LX.
        [Test]
        public void GxCard_PullsLevel5_UntilTheDriverClearsItsInterrupt()
        {
            Sun4mGxCard card = new Sun4mGxCard(Sun4mSbus.SlotBase(3), 0x0010_0000u, "GX");
            _sbus.Connect(null, null, static () => 0);
            _sbus.Slot(3).Plug(card);
            _sbus.Install(new MachineBuilder().Memory().Space(0, "Physical"));
            uint hcmiscLow = card.Gx.StartAddress + 0x10181B;

            card.Gx.WriteByte(hcmiscLow, 0xA4);
            card.Gx.Tick();
            Assert.That(_slavio.IntCtl.MasterPending, Is.EqualTo(Level5));

            card.Gx.WriteByte(hcmiscLow, 0xB4);
            Assert.That(_slavio.IntCtl.MasterPending, Is.EqualTo(0u));
        }

        [Test]
        public void Reset_ReleasesEveryLevel()
        {
            _sbus.SetLevel(0, 2, true);
            _sbus.Reset();

            Assert.That(_slavio.IntCtl.MasterPending & Level2, Is.EqualTo(0u));
        }

        [TestCase(0, 0x3000_0000u)]
        [TestCase(2, 0x5000_0000u)]
        [TestCase(3, 0x6000_0000u)]
        [TestCase(4, 0x7000_0000u)]
        public void Slot_IsAt_ItsSlaveSelectWindow(int slot, uint expectedBase)
        {
            Assert.That(_sbus.Slot(slot).Base, Is.EqualTo(expectedBase));
        }

        [Test]
        public void Plug_IntoTheBoardsOwnSlot4_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => _sbus.Slot(4).Plug(new Sun4mGxCard(Sun4mSbus.SlotBase(4), 0x0010_0000u, "GX")));
        }

        [Test]
        public void Plug_IntoAFullSlot_Throws()
        {
            _sbus.Slot(3).Plug(new Sun4mGxCard(Sun4mSbus.SlotBase(3), 0x0010_0000u, "GX"));

            Assert.Throws<InvalidOperationException>(() => _sbus.Slot(3).Plug(new Sun4mGxCard(Sun4mSbus.SlotBase(3), 0x0010_0000u, "second GX")));
        }

        [Test]
        public void SetLevel_OutsideOneToSeven_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _sbus.SetLevel(0, 0, true));
            Assert.Throws<ArgumentOutOfRangeException>(() => _sbus.SetLevel(0, 8, true));
        }
    }
}
