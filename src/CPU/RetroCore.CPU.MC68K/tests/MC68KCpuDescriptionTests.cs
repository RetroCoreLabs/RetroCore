//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Regression guard for Motorola 68000's <see cref="CpuDescriptionAttribute"/>.
    /// MC68K powers AtariST, M68000 (CP/M-68K), MacClassic, Sun-2, Sun-3 —
    /// flipping the attribute's endian silently breaks every one of those.
    /// </summary>
    [TestFixture]
    public class MC68KCpuDescriptionTests
    {
        [Test]
        public void MC68KCpu_DeclaresCpuDescriptionAttribute()
        {
            CpuDescriptionAttribute? desc =
                (CpuDescriptionAttribute?)Attribute.GetCustomAttribute(
                    typeof(MC68KCpu), typeof(CpuDescriptionAttribute), inherit: true);
            Assert.That(desc, Is.Not.Null, "MC68KCpu must carry [CpuDescription]");
        }

        [Test]
        public void MC68KCpu_Description_DeclaresBigEndian()
        {
            CpuDescriptionAttribute desc =
                (CpuDescriptionAttribute)Attribute.GetCustomAttribute(
                    typeof(MC68KCpu), typeof(CpuDescriptionAttribute), inherit: true)!;
            Assert.That(desc.Endian, Does.Contain("ig").IgnoreCase
                .Or.EqualTo("be").IgnoreCase,
                "Motorola 68000 is big-endian — every MC68K-hosted machine relies on this");
            Assert.That(desc.AddressBits, Is.EqualTo(32));
            Assert.That(desc.StackRegister, Is.EqualTo("A7"));
        }
    }
}
