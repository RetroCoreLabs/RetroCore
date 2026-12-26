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
/// PLIC: gateway, priorities, threshold, claim/complete (RISC-V PLIC Specification 1.0.0).
/// </summary>
[TestFixture]
public class PlicTests
{
    private const uint Base = 0x0C00_0000;
    private Plic _plic = null!;
    private bool _m;
    private bool _s;

    [SetUp]
    public void SetUp()
    {
        _plic = new Plic(Base, 53, 2);
        _plic.OnInterruptChanged += (context, level) =>
        {
            if (context == 0) _m = level; else _s = level;
        };
        _m = _s = false;
    }

    [Test]
    public void Priority_ThreeBitsWritable_SourceZeroHasNone()
    {
        Write(4 * 10, 0xFFFFFFFF);
        Assert.That(Read(4 * 10), Is.EqualTo(7u));
        Write(0, 5);
        Assert.That(Read(0), Is.EqualTo(0u));
    }

    [Test]
    public void LineHigh_SetsPending_EvenWhenNotEnabled()
    {
        _plic.SetLine(10, true);
        Assert.That(Read(0x1000), Is.EqualTo(1u << 10));
        Assert.That(_m, Is.False, "not enabled");
    }

    [Test]
    public void Output_NeedsEnable_AndPriorityAboveThreshold()
    {
        Write(4 * 10, 1);
        Write(0x2000, 1u << 10);
        Write(0x200000, 1);   // threshold 1: priority 1 is not above it
        _plic.SetLine(10, true);
        Assert.That(_m, Is.False);
        Write(0x200000, 0);
        Assert.That(_m, Is.True);
        Assert.That(_s, Is.False, "context 1 has nothing enabled");
    }

    [Test]
    public void PriorityZero_NeverInterrupts()
    {
        Write(0x2000, 1u << 10);
        _plic.SetLine(10, true);
        Assert.That(_m, Is.False);
        Assert.That(Read(0x200004), Is.EqualTo(0u), "claim finds nothing");
    }

    [Test]
    public void Claim_ReturnsHighestPriority_LowestIdOnATie_ThenComplete()
    {
        Write(4 * 3, 2);
        Write(4 * 5, 6);
        Write(4 * 7, 6);
        Write(0x2000, (1u << 3) | (1u << 5) | (1u << 7));
        _plic.SetLine(3, true);
        _plic.SetLine(5, true);
        _plic.SetLine(7, true);

        Assert.That(Read(0x200004), Is.EqualTo(5u));
        Assert.That(Read(0x200004), Is.EqualTo(7u));
        Assert.That(Read(0x200004), Is.EqualTo(3u));
        Assert.That(Read(0x200004), Is.EqualTo(0u));
        Assert.That(_m, Is.False, "everything is being served");

        // Line 5 is still high: completing it makes it pending again.
        Write(0x200004, 5);
        Assert.That(_m, Is.True);
        Assert.That(Read(0x200004), Is.EqualTo(5u));
    }

    [Test]
    public void ServedSource_DoesNotGoPendingAgainUntilComplete()
    {
        Write(4 * 10, 1);
        Write(0x2000, 1u << 10);
        _plic.SetLine(10, true);
        Assert.That(Read(0x200004), Is.EqualTo(10u));
        _plic.SetLine(10, false);
        _plic.SetLine(10, true);
        Assert.That(Read(0x1000) & (1u << 10), Is.EqualTo(0u));
        Write(0x200004, 10);
        Assert.That(Read(0x1000) & (1u << 10), Is.Not.EqualTo(0u));
    }

    [Test]
    public void Complete_ForASourceNotEnabled_IsIgnored()
    {
        Write(4 * 10, 1);
        Write(0x2000, 1u << 10);
        _plic.SetLine(10, true);
        Assert.That(Read(0x200004), Is.EqualTo(10u));
        Write(0x2000, 0);
        Write(0x200004, 10);   // ignored: 10 is no longer enabled
        Write(0x2000, 1u << 10);
        Assert.That(_m, Is.False, "still being served");
    }

    [Test]
    public void LineDroppedBeforeClaim_WithdrawsTheRequest()
    {
        Write(4 * 10, 1);
        Write(0x2000, 1u << 10);
        _plic.SetLine(10, true);
        Assert.That(_m, Is.True);
        _plic.SetLine(10, false);
        Assert.That(_m, Is.False);
    }

    [Test]
    public void EnableBits_OnlyForSourcesThatExist()
    {
        Write(0x2000, 0xFFFFFFFF);
        Assert.That(Read(0x2000), Is.EqualTo(0xFFFFFFFEu), "source 0 does not exist");
        Write(0x2004, 0xFFFFFFFF);
        Assert.That(Read(0x2004), Is.EqualTo((1u << 22) - 1), "sources 32 to 53");
    }

    [Test]
    public void ContextOne_HasItsOwnEnablesAndThreshold()
    {
        Write(4 * 10, 3);
        Write(0x2080, 1u << 10);
        _plic.SetLine(10, true);
        Assert.That(_s, Is.True);
        Assert.That(_m, Is.False);
        Assert.That(Read(0x201004), Is.EqualTo(10u));
    }

    [Test]
    public void PeekClaim_ShowsTheSource_AndClaimsNothing()
    {
        Write(4 * 10, 1);
        Write(0x2000, 1u << 10);
        _plic.SetLine(10, true);
        Assert.That(_plic.PeekByte(Base + 0x200004), Is.EqualTo(10), "peek sees the source a read would claim");
        Assert.That(_plic.PeekByte(Base + 0x200004), Is.EqualTo(10), "and again: nothing was claimed");
        Assert.That(Read(0x1000), Is.EqualTo(1u << 10), "still pending");
        Assert.That(_m, Is.True, "output still high");

        Assert.That(Read(0x200004), Is.EqualTo(10u), "a real read claims it");
        Assert.That(_plic.PeekByte(Base + 0x200004), Is.EqualTo(0), "nothing left to claim");
        Assert.That(_m, Is.False);
    }

    private void Write(uint offset, uint value)
    {
        for (int i = 0; i < 4; i++) _plic.WriteByte(Base + offset + (uint)i, (byte)(value >> (i * 8)));
    }

    private uint Read(uint offset)
    {
        uint value = 0;
        for (int i = 0; i < 4; i++) value |= (uint)_plic.ReadByte(Base + offset + (uint)i) << (i * 8);
        return value;
    }
}
