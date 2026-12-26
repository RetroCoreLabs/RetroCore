//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests
{
    /// <summary>
    /// Regression guard for PowerPC's <see cref="CpuDescriptionAttribute"/>.
    /// No machine ships with PowerPC today, but the attribute is part of the
    /// CPU's public surface and host UIs / doc generators read it — keep it
    /// pinned so a future machine port (Mac PPC, IBM RS/6000) starts from a
    /// known-good metadata baseline.
    /// </summary>
    [TestFixture]
    public class PowerPCCpuDescriptionTests
    {
        [Test]
        public void PowerPCCpu_DeclaresCpuDescriptionAttribute()
        {
            CpuDescriptionAttribute? desc =
                (CpuDescriptionAttribute?)Attribute.GetCustomAttribute(
                    typeof(PowerPCCpu), typeof(CpuDescriptionAttribute), inherit: true);
            Assert.That(desc, Is.Not.Null, "PowerPCCpu must carry [CpuDescription]");
        }

        [Test]
        public void PowerPCCpu_Description_DeclaresBigEndian()
        {
            CpuDescriptionAttribute desc =
                (CpuDescriptionAttribute)Attribute.GetCustomAttribute(
                    typeof(PowerPCCpu), typeof(CpuDescriptionAttribute), inherit: true)!;
            Assert.That(desc.Endian, Does.Contain("ig").IgnoreCase
                .Or.EqualTo("be").IgnoreCase,
                "PowerPC is canonically big-endian (the bi-endian variants flip via MSR.LE at runtime)");
            Assert.That(desc.AddressBits, Is.EqualTo(32));
            Assert.That(desc.LinkRegister, Is.EqualTo("LR"));
        }
    }
}
