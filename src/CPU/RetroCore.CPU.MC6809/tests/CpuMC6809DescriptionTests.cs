//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// Regression guard for Motorola 6809's <see cref="CpuDescriptionAttribute"/>.
    /// MC6809 was historically the only CPU that correctly propagated endian
    /// to the bus (via an explicit <c>systemBus.SetEndian</c> in its ctor);
    /// the attribute-driven path replaces that with metadata. Pin both the
    /// presence and the values so a future refactor can't silently flip the
    /// endian on the Dragon32 / Dragon64 / Tandy CoCo machine ports that
    /// depend on it.
    /// </summary>
    [TestFixture]
    public class CpuMC6809DescriptionTests
    {
        [Test]
        public void CpuMC6809_DeclaresCpuDescriptionAttribute()
        {
            CpuDescriptionAttribute? desc =
                (CpuDescriptionAttribute?)Attribute.GetCustomAttribute(
                    typeof(CpuMC6809), typeof(CpuDescriptionAttribute), inherit: true);
            Assert.That(desc, Is.Not.Null, "CpuMC6809 must carry [CpuDescription]");
        }

        [Test]
        public void CpuMC6809_Description_DeclaresBigEndian()
        {
            CpuDescriptionAttribute desc =
                (CpuDescriptionAttribute)Attribute.GetCustomAttribute(
                    typeof(CpuMC6809), typeof(CpuDescriptionAttribute), inherit: true)!;
            Assert.That(desc.Endian, Does.Contain("ig").IgnoreCase
                .Or.EqualTo("be").IgnoreCase,
                "Motorola 6809 is big-endian — Dragon32/Dragon64 boot depends on this");
            Assert.That(desc.AddressBits, Is.EqualTo(16));
        }
    }
}
