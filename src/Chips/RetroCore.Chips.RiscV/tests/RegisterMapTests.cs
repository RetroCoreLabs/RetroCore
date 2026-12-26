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

namespace RetroCore.Chips.RiscV.Tests;

/// <summary>
/// The chip browser's metadata: every chip names its year and register map, and every register
/// in a map lies inside the chip's window and says what it is.
/// </summary>
[TestFixture]
public class RegisterMapTests
{
    [TestCase(typeof(Clint), typeof(ClintRegister), Clint.WindowSize)]
    [TestCase(typeof(Plic), typeof(PlicRegister), Plic.WindowSize)]
    [TestCase(typeof(GoldfishRtc), typeof(GoldfishRtcRegister), GoldfishRtc.WindowSize)]
    [TestCase(typeof(SiFiveTest), typeof(SiFiveTestRegister), SiFiveTest.WindowSize)]
    public void Chip_DeclaresItsMap_AndEveryRegisterIsInsideItsWindow(Type chip, Type registers, uint window)
    {
        ChipAttribute? info = chip.GetCustomAttribute<ChipAttribute>();
        Assert.That(info, Is.Not.Null);
        Assert.That(info!.Year, Is.GreaterThan(1970), "year set (1970 is the attribute's default)");
        ChipRegisterMapAttribute? map = chip.GetCustomAttribute<ChipRegisterMapAttribute>();
        Assert.That(map, Is.Not.Null, "register map");
        Assert.That(map!.RegisterEnum, Is.EqualTo(registers));

        FieldInfo[] fields = registers.GetFields(BindingFlags.Public | BindingFlags.Static);
        Assert.That(fields.Length, Is.GreaterThan(0));
        for (int i = 0; i < fields.Length; i++)
        {
            ulong offset = Convert.ToUInt64(fields[i].GetRawConstantValue());
            Assert.That(offset, Is.LessThan((ulong)window), fields[i].Name + " is outside the window");
            Assert.That(fields[i].GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(), Is.Not.Null, fields[i].Name + " has no description");
        }
    }
}
