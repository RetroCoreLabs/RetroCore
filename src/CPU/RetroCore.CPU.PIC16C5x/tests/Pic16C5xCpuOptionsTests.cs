//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    [TestFixture]
    public class Pic16C5xCpuOptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal, options => new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus(), Pic16C5xVariant.Pic1654S, options));
        }
    }
}
