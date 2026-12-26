//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun4m;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// <see cref="Sun4mSlavio"/>: the 89C105 part the LX and the SPARCstation 4 and 5 share.
    /// </summary>
    [TestFixture]
    public class Sun4mSlavioTests
    {
        // Configuration register bit 3, PWR_INT_EN: the gated power-fail interrupt is enabled
        // (SlavioMisc).
        private const byte CfgPowerFailInterruptEnable = 0x08;

        private const uint Bit30 = 1u << Sun4mSlavio.IrqModuleError;

        private Sun4mSlavio _slavio = null!;

        [SetUp]
        public void SetUp()
        {
            _slavio = new Sun4mSlavio(idpromMachineType: 0x80);
            _slavio.Misc.WriteCfg(CfgPowerFailInterruptEnable);
        }

        [Test]
        public void ModuleError_StaysUp_WhenThePowerFailOutputDrops()
        {
            // NCR89C105 Figure 6-11: ME is driven by the module error and the gated power-fail
            // output together, so one of them going away leaves the other's request up.
            _slavio.SetModuleError(true);
            _slavio.Misc.SetPowerFail(true);
            _slavio.Misc.SetPowerFail(false);

            Assert.That(_slavio.IntCtl.MasterPending & Bit30, Is.EqualTo(Bit30));

            _slavio.SetModuleError(false);
            Assert.That(_slavio.IntCtl.MasterPending & Bit30, Is.EqualTo(0u));
        }

        [Test]
        public void PowerFail_StaysUp_WhenTheModuleErrorDrops()
        {
            _slavio.Misc.SetPowerFail(true);
            _slavio.SetModuleError(true);
            _slavio.SetModuleError(false);

            Assert.That(_slavio.IntCtl.MasterPending & Bit30, Is.EqualTo(Bit30));
        }

        [Test]
        public void Reset_ClearsTheModuleErrorRequest()
        {
            _slavio.SetModuleError(true);
            _slavio.Reset();

            // After the reset only the power-fail output drives ME: when it drops, ME drops.
            _slavio.Misc.WriteCfg(CfgPowerFailInterruptEnable);
            _slavio.Misc.SetPowerFail(true);
            _slavio.Misc.SetPowerFail(false);
            Assert.That(_slavio.IntCtl.MasterPending & Bit30, Is.EqualTo(0u));
        }

        [Test]
        public void Idprom_IsWritten_BelowTheClock()
        {
            // The IDPROM's first byte is the format (1), the second the machine type.
            Assert.That(_slavio.Nvram.NvramData[Sun4mSlavio.IdpromOffset], Is.EqualTo(0x01));
            Assert.That(_slavio.Nvram.NvramData[Sun4mSlavio.IdpromOffset + 1], Is.EqualTo(0x80));
        }
    }
}
