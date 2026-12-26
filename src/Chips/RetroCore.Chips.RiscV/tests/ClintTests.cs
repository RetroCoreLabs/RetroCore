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
/// CLINT: register layout, mtime from the tick source, MTIP and MSIP levels.
/// </summary>
[TestFixture]
public class ClintTests
{
    private const uint Base = 0x0200_0000;
    private ulong _ticks;
    private Clint _clint = null!;
    private bool _mtip;
    private bool _msip;

    [SetUp]
    public void SetUp()
    {
        _ticks = 0;
        _clint = new Clint(Base, 1, () => _ticks);
        _clint.OnTimerInterrupt += (hart, level) => _mtip = level;
        _clint.OnSoftwareInterrupt += (hart, level) => _msip = level;
        _mtip = _clint.IsTimerInterruptAsserted(0);
    }

    [Test]
    public void PowerOn_MtimecmpIsZero_SoMtipIsHigh()
    {
        Assert.That(_clint.GetMtimecmp(0), Is.EqualTo(0ul));
        Assert.That(_mtip, Is.True);
    }

    [Test]
    public void Mtime_FollowsTheTickSource_LittleEndian()
    {
        _ticks = 0x1122334455667788ul;
        Assert.That(_clint.ReadByte(Base + 0xBFF8), Is.EqualTo(0x88));
        Assert.That(_clint.ReadByte(Base + 0xBFFF), Is.EqualTo(0x11));
    }

    [Test]
    public void MtimeWrite_MovesTheCount_AndItKeepsTicking()
    {
        _ticks = 100;
        Write64(0xBFF8, 5000);
        Assert.That(_clint.Mtime, Is.EqualTo(5000ul));
        _ticks = 150;
        Assert.That(_clint.Mtime, Is.EqualTo(5050ul));
    }

    [Test]
    public void Mtip_LowWhileMtimeBelowMtimecmp_HighOnceReached()
    {
        Write64(0x4000, 1000);
        Assert.That(_mtip, Is.False);
        Assert.That(_clint.NextDeadline, Is.EqualTo(1000ul));
        _ticks = 999;
        _clint.Update();
        Assert.That(_mtip, Is.False);
        _ticks = 1000;
        _clint.Update();
        Assert.That(_mtip, Is.True);
        Assert.That(_clint.NextDeadline, Is.EqualTo(ulong.MaxValue));
    }

    [Test]
    public void Mtip_DropsWhenMtimecmpMovesAhead()
    {
        _ticks = 50;
        _clint.Update();
        Assert.That(_mtip, Is.True);
        Write64(0x4000, 60);
        Assert.That(_mtip, Is.False);
        Assert.That(_clint.NextDeadline, Is.EqualTo(60ul));
    }

    [Test]
    public void Msip_Bit0DrivesTheLine_UpperBitsReadZero()
    {
        _clint.WriteByte(Base, 0xFF);
        Assert.That(_msip, Is.True);
        Assert.That(_clint.ReadByte(Base), Is.EqualTo(1));
        _clint.WriteByte(Base, 0x00);
        Assert.That(_msip, Is.False);
    }

    [Test]
    public void Reset_ClearsMtimeAndMsip_KeepsMtimecmp()
    {
        Write64(0x4000, 777);
        _clint.WriteByte(Base, 1);
        _ticks = 400;
        _clint.Reset();
        Assert.That(_clint.Mtime, Is.EqualTo(0ul));
        Assert.That(_msip, Is.False);
        Assert.That(_clint.GetMtimecmp(0), Is.EqualTo(777ul));
    }

    [Test]
    public void UnusedOffsets_ReadZero()
    {
        Assert.That(_clint.ReadByte(Base + 0x0004), Is.EqualTo(0), "msip of a hart that does not exist");
        Assert.That(_clint.ReadByte(Base + 0x4008), Is.EqualTo(0), "mtimecmp of a hart that does not exist");
    }

    private void Write64(uint offset, ulong value)
    {
        for (int i = 0; i < 8; i++) _clint.WriteByte(Base + offset + (uint)i, (byte)(value >> (i * 8)));
    }
}
