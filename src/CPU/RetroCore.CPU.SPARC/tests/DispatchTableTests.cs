//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The table a CPU calls its instructions through holds, at each level, the routine the opcode
/// attributes name for that place.
/// </summary>
[TestFixture]
public unsafe class DispatchTableTests
{
    [TestCase(CpuLevel.MB86900)]
    [TestCase(CpuLevel.CY7C601)]
    [TestCase(CpuLevel.STP1030)]
    [TestCase(CpuLevel.STP1031)]
    public void EachPlace_HoldsTheAddressOfItsHandler(CpuLevel level)
    {
        OpHandler[] handlers = DispatchTable.Build(level);
        delegate*<ref CpuState, uint, void>* routines = DispatchTable.For(level);

        Assert.That(handlers, Has.Length.EqualTo(256));
        for (int i = 0; i < handlers.Length; i++)
        {
            IntPtr expected = handlers[i].Method.MethodHandle.GetFunctionPointer();
            Assert.That((IntPtr)routines[i], Is.EqualTo(expected), $"place {i:X2}, {handlers[i].Method.Name}");
        }
    }

    [Test]
    public void EachLevel_HasOneTable_ForAllItsCpus()
    {
        IntPtr first = (IntPtr)DispatchTable.For(CpuLevel.CY7C601);
        IntPtr again = (IntPtr)DispatchTable.For(CpuLevel.CY7C601);
        IntPtr otherLevel = (IntPtr)DispatchTable.For(CpuLevel.STP1031);
        Assert.That(again, Is.EqualTo(first));
        Assert.That(otherLevel, Is.Not.EqualTo(first));
    }
}
