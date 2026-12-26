//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Regression guard for Z80's <see cref="CpuDescriptionAttribute"/>.
    /// </summary>
    [TestFixture]
    public class CpuZ80DescriptionTests
    {
        [Test]
        public void CpuZ80_DeclaresCpuDescriptionAttribute()
        {
            CpuDescriptionAttribute? desc =
                (CpuDescriptionAttribute?)Attribute.GetCustomAttribute(
                    typeof(CpuZ80), typeof(CpuDescriptionAttribute), inherit: true);
            Assert.That(desc, Is.Not.Null, "CpuZ80 must carry [CpuDescription]");
        }

        [Test]
        public void CpuZ80_Description_DeclaresLittleEndian()
        {
            CpuDescriptionAttribute desc =
                (CpuDescriptionAttribute)Attribute.GetCustomAttribute(
                    typeof(CpuZ80), typeof(CpuDescriptionAttribute), inherit: true)!;
            Assert.That(desc.Endian, Does.Contain("ittle").IgnoreCase
                .Or.EqualTo("le").IgnoreCase,
                "Zilog Z80 is little-endian");
            Assert.That(desc.AddressBits, Is.EqualTo(16));
        }
    }
}
