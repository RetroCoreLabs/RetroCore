//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.RiscV.Tests;

/// <summary>
/// The Goldfish RTC driven in the order Linux's rtc-goldfish driver uses its registers.
/// </summary>
[TestFixture]
public class GoldfishRtcTests
{
    private const uint Base = 0x0010_1000;

    // 2026-10-29 00:00:00 UTC in nanoseconds.
    private const ulong Start = 1_793_232_000ul * 1_000_000_000ul;

    private ulong _clock;
    private GoldfishRtc _rtc = null!;
    private int _edges;

    [SetUp]
    public void SetUp()
    {
        _clock = 5_000;
        _edges = 0;
        _rtc = new GoldfishRtc(Base, () => _clock, Start);
        _rtc.OnInterruptChanged += asserted => _edges++;
    }

    [Test]
    public void ReadTime_LowThenHigh_GivesTheStartTime_ThenAdvancesWithTheClock()
    {
        Assert.That(ReadTime(), Is.EqualTo(Start));
        _clock += 2_500_000_000;
        Assert.That(ReadTime(), Is.EqualTo(Start + 2_500_000_000));
    }

    [Test]
    public void TimeHigh_IsTheValueLatchedByTimeLow()
    {
        uint low = Reg(GoldfishRtc.TimeLow);
        _clock += 1ul << 40;   // moves the high word
        uint high = Reg(GoldfishRtc.TimeHigh);
        Assert.That(((ulong)high << 32) | low, Is.EqualTo(Start), "high from the earlier latch");
    }

    [Test]
    public void SetTime_HighThenLow_IsWhatTheNextReadGives()
    {
        ulong set = 1_000_000_000ul * 1_000_000_000ul;
        SetReg(GoldfishRtc.TimeHigh, (uint)(set >> 32));
        SetReg(GoldfishRtc.TimeLow, (uint)set);
        Assert.That(ReadTime(), Is.EqualTo(set));
        _clock += 7;
        Assert.That(ReadTime(), Is.EqualTo(set + 7));
    }

    [Test]
    public void SetTime_FromTheHost_IsWhatTheNextReadGives_AndRunsOn()
    {
        ulong set = 946_684_800ul * 1_000_000_000ul;   // 2000-01-01 00:00:00 UTC
        _clock += 123;
        _rtc.SetTime(set);
        Assert.That(ReadTime(), Is.EqualTo(set));
        _clock += 1_000;
        Assert.That(ReadTime(), Is.EqualTo(set + 1_000));
    }

    [Test]
    public void PeekTimeLow_GivesTheTimeNow_AndLeavesTheHighLatch()
    {
        uint low = Reg(GoldfishRtc.TimeLow);           // a real read latches TIME_HIGH
        _clock += 1ul << 40;                           // moves the high word
        Assert.That(_rtc.PeekByte(Base + GoldfishRtc.TimeLow), Is.EqualTo((byte)((Start + (1ul << 40)) & 0xFF)), "peek reads the time now");
        uint high = Reg(GoldfishRtc.TimeHigh);
        Assert.That(((ulong)high << 32) | low, Is.EqualTo(Start), "the guest's latch is unchanged by the peek");
    }

    [Test]
    public void Alarm_ArmedByAlarmLow_FiresWhenItsTimeComes_IfEnabled()
    {
        ulong alarm = Start + 1_000_000_000;
        SetReg(GoldfishRtc.AlarmHigh, (uint)(alarm >> 32));
        SetReg(GoldfishRtc.AlarmLow, (uint)alarm);
        SetReg(GoldfishRtc.IrqEnabled, 1);
        Assert.That(Reg(GoldfishRtc.AlarmStatus), Is.EqualTo(1u), "armed");

        Assert.That(_rtc.NextDeadline, Is.EqualTo(_clock + 1_000_000_000), "deadline on the clock's own scale");
        _clock += 999_999_999;
        _rtc.Update();
        Assert.That(_rtc.IsInterruptAsserted, Is.False, "one nanosecond early");

        _clock += 1;
        _rtc.Update();
        Assert.That(_rtc.IsInterruptAsserted, Is.True);
        Assert.That(Reg(GoldfishRtc.AlarmStatus), Is.EqualTo(0u), "a fired alarm is disarmed");

        SetReg(GoldfishRtc.ClearInterrupt, 1);
        Assert.That(_rtc.IsInterruptAsserted, Is.False);
        Assert.That(_edges, Is.EqualTo(2));
    }

    [Test]
    public void Alarm_WithIrqDisabled_FiresWithoutTheLine()
    {
        SetReg(GoldfishRtc.AlarmHigh, (uint)(Start >> 32));
        SetReg(GoldfishRtc.AlarmLow, (uint)(Start & 0xFFFF_FFFF));
        _rtc.Update();
        Assert.That(_rtc.IsAlarmArmed, Is.False);
        Assert.That(_rtc.IsInterruptAsserted, Is.False);
    }

    [Test]
    public void ClearAlarm_Disarms_SoNothingFires()
    {
        SetReg(GoldfishRtc.AlarmHigh, (uint)(Start >> 32));
        SetReg(GoldfishRtc.AlarmLow, (uint)((Start + 10) & 0xFFFF_FFFF));
        SetReg(GoldfishRtc.IrqEnabled, 1);
        SetReg(GoldfishRtc.ClearAlarm, 1);
        Assert.That(Reg(GoldfishRtc.AlarmStatus), Is.EqualTo(0u));
        _clock += 100;
        _rtc.Update();
        Assert.That(_rtc.IsInterruptAsserted, Is.False);
    }

    [Test]
    public void Reset_KeepsTheTime_AndClearsTheAlarm()
    {
        SetReg(GoldfishRtc.AlarmLow, 1);
        _clock += 42;
        _rtc.Reset();
        Assert.That(_rtc.IsAlarmArmed, Is.False);
        Assert.That(ReadTime(), Is.EqualTo(Start + 42));
    }

    private ulong ReadTime()
    {
        uint low = Reg(GoldfishRtc.TimeLow);
        uint high = Reg(GoldfishRtc.TimeHigh);
        return ((ulong)high << 32) | low;
    }

    private uint Reg(uint offset)
    {
        uint value = 0;
        for (uint i = 0; i < 4; i++) value |= (uint)_rtc.ReadByte(Base + offset + i) << (int)(8 * i);
        return value;
    }

    private void SetReg(uint offset, uint value)
    {
        for (uint i = 0; i < 4; i++) _rtc.WriteByte(Base + offset + i, (byte)(value >> (int)(8 * i)));
    }
}
