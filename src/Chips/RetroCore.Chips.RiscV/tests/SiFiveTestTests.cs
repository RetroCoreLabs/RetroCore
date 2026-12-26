//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.RiscV;
using NUnit.Framework;

namespace RetroCore.Chips.RiscV.Tests;

/// <summary>
/// SiFive test device: the three commands, the exit code, and nothing for other values.
/// </summary>
[TestFixture]
public class SiFiveTestTests
{
    private const uint Base = 0x0010_0000;

    [TestCase(0x00005555u, SiFiveTestRequest.Pass, (ushort)0)]
    [TestCase(0x002A3333u, SiFiveTestRequest.Fail, (ushort)0x2A)]
    [TestCase(0x00007777u, SiFiveTestRequest.Reset, (ushort)0)]
    public void Command_RaisesItsRequest(uint value, SiFiveTestRequest expected, ushort code)
    {
        SiFiveTest test = new SiFiveTest(Base);
        SiFiveTestRequest? seen = null;
        ushort seenCode = 0xFFFF;
        test.OnRequest += (request, c) =>
        {
            seen = request;
            seenCode = c;
        };
        Write(test, value);
        Assert.That(seen, Is.EqualTo(expected));
        Assert.That(seenCode, Is.EqualTo(code));
    }

    [Test]
    public void OtherValues_DoNothing_ReadsAreZero()
    {
        SiFiveTest test = new SiFiveTest(Base);
        bool fired = false;
        test.OnRequest += (request, c) => fired = true;
        Write(test, 0x1234);
        Assert.That(fired, Is.False);
        Assert.That(test.ReadByte(Base), Is.EqualTo(0));
    }

    [Test]
    public void TheCommandActsOnlyWhenTheWholeWordHasArrived()
    {
        SiFiveTest test = new SiFiveTest(Base);
        bool fired = false;
        test.OnRequest += (request, c) => fired = true;
        test.WriteByte(Base, 0x55);
        test.WriteByte(Base + 1, 0x55);
        Assert.That(fired, Is.False);
        test.WriteByte(Base + 2, 0);
        test.WriteByte(Base + 3, 0);
        Assert.That(fired, Is.True);
    }

    private static void Write(SiFiveTest test, uint value)
    {
        for (int i = 0; i < 4; i++) test.WriteByte(Base + (uint)i, (byte)(value >> (i * 8)));
    }
}
