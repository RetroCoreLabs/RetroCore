//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.VirtIO.Tests;

/// <summary>
/// The chip browser's metadata: the chips name their year, the transport names its register
/// map, and every register in the map lies inside the window and says what it is.
/// </summary>
[TestFixture]
public class RegisterMapTests
{
    [TestCase(typeof(VirtioMmio))]
    [TestCase(typeof(VirtioGpu))]
    public void Chip_SetsItsYear(Type chip)
    {
        ChipAttribute? info = chip.GetCustomAttribute<ChipAttribute>();
        Assert.That(info, Is.Not.Null);
        Assert.That(info!.Year, Is.GreaterThan(1970), "year set (1970 is the attribute's default)");
    }

    [Test]
    public void Transport_DeclaresItsMap_AndEveryRegisterIsInsideTheWindow()
    {
        ChipRegisterMapAttribute[] maps = ChipRegisterInspection.GetRegisterMapsOfType(typeof(VirtioMmio));
        Assert.That(maps.Length, Is.EqualTo(5), "the transport and the configuration of four kinds of device");
        Assert.That(maps[0].RegisterEnum, Is.EqualTo(typeof(VirtioMmioRegister)));

        FieldInfo[] fields = typeof(VirtioMmioRegister).GetFields(BindingFlags.Public | BindingFlags.Static);
        Assert.That(fields.Length, Is.GreaterThan(0));
        for (int i = 0; i < fields.Length; i++)
        {
            ulong offset = Convert.ToUInt64(fields[i].GetRawConstantValue());
            Assert.That(offset, Is.LessThan((ulong)VirtioMmio.WindowSize), fields[i].Name + " is outside the window");
            Assert.That(offset % 4, Is.EqualTo(0UL), fields[i].Name + " is not on a 32-bit boundary");
            Assert.That(fields[i].GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(), Is.Not.Null, fields[i].Name + " has no description");
        }
    }
}
