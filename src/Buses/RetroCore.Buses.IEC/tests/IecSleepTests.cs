//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Buses.IEC.Tests
{
    /// <summary>
    /// The scheduler skips the clocks in which the devices on the serial bus only count. Two buses get the
    /// same traffic on the same clocks, one asleep in between and one given every clock, and every line must
    /// change on the same clock.
    /// </summary>
    [TestFixture]
    public class IecSleepTests
    {
        private const double ClockHz = 985248;
        private const byte Listen8 = 0x28;
        private const byte Listen9 = 0x29;
        private const byte Talk8 = 0x48;

        [Test]
        public void Bus_AsleepOrNot_ChangesItsLinesOnTheSameClocks([Range(0, 19)] int seed)
        {
            List<string> asleep = new Traffic(seed, maySleep: true).Run();
            List<string> awake = new Traffic(seed, maySleep: false).Run();

            Assert.That(awake.FindAll(line => line.Contains("sent")), Is.Not.Empty, "the device never got to talk");
            Assert.That(awake.FindAll(line => line.Contains("got")), Is.Not.Empty, "the device never got a byte");
            Assert.That(asleep, Is.EqualTo(awake));
        }

        [Test]
        public void QuietBus_NeedsNoClock()
        {
            IECBus bus = new IECBus();
            bus.AddDevice(new Wires());
            bus.AddDevice(new Peripheral(new List<string>()));

            Assert.That(bus.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        [Test]
        public void DeviceThatSaysNothing_GetsEveryClock()
        {
            IECBus bus = new IECBus();
            bus.AddDevice(new Peripheral(new List<string>()));
            bus.AddDevice(new OwnProcessor());

            Assert.That(bus.ClocksUntilWork(), Is.Zero);
        }

        // What the computer does on the bus, with waits of random length and no look at the answers.
        private sealed class Traffic
        {
            private readonly Random _random;
            private readonly List<string> _log = new List<string>();
            private readonly DeviceScheduler _scheduler = new DeviceScheduler(ClockHz);
            private readonly Wires _wires = new Wires();

            public Traffic(int seed, bool maySleep)
            {
                _random = new Random(seed);
                IECBus bus = new IECBus();
                bus.AddDevice(_wires);
                bus.AddDevice(new Peripheral(_log));
                bus.OnBusChanged += state => _log.Add($"{_scheduler.CurrentTick} {state}");
                _scheduler.RegisterDeviceByFrequency(maySleep ? bus : new EveryClock(bus), ClockHz, "bus");
            }

            public List<string> Run()
            {
                for (int i = 0; i < 40; i++)
                {
                    int what = _random.Next(3);
                    Set(IECLine.Atn | IECLine.Clk);
                    Wait(200, 1200);
                    SendByte(what == 0 ? Listen8 : what == 1 ? Talk8 : Listen9, IECLine.Atn);
                    if (what == 1)
                    {
                        Set(IECLine.Data);          // the computer listens from here on
                        Wait(20, 600);
                        for (int line = 0; line < 12; line++)
                        {
                            Set(IECLine.None);
                            Wait(100, 2500);
                            Set(IECLine.Data);
                            Wait(20, 300);
                        }
                    }
                    else
                    {
                        Set(IECLine.Clk);
                        for (int sent = 0; sent < 4; sent++)
                        {
                            Wait(50, 200);
                            SendByte((byte)_random.Next(256), IECLine.None);
                        }
                    }
                    Set(IECLine.None);
                    Wait(1, 3000);
                }
                return _log;
            }

            private void SendByte(byte value, IECLine held)
            {
                Set(held);
                Wait(40, 700);      // past the end-of-file limit now and then
                for (int bit = 0; bit < 8; bit++)
                {
                    IECLine data = (value & (1 << bit)) == 0 ? IECLine.Data : IECLine.None;
                    Set(held | IECLine.Clk | data);
                    Wait(20, 90);
                    Set(held | data);
                    Wait(20, 90);
                }
                Set(held | IECLine.Clk);
                Wait(20, 400);
            }

            private void Set(IECLine lines) => _wires.Pull(lines);

            private void Wait(int least, int most)
            {
                for (int clocks = _random.Next(least, most); clocks > 0; clocks--)
                {
                    _scheduler.ProcessTick();
                }
            }
        }

        private sealed class EveryClock : ISchedulableDevice
        {
            private readonly ISchedulableDevice _device;

            public EveryClock(ISchedulableDevice device) => _device = device;

            public void Clock(in SchedulerTick tick) => _device.Clock(in tick);
        }

        private sealed class Wires : IECDevice
        {
            public Wires() : base(ControllerDeviceNumber)
            {
            }

            public void Pull(IECLine lines) => SetOutput(lines);

            protected override void OnBusChanged(IECLine busState)
            {
            }
        }

        private sealed class OwnProcessor : IECDevice
        {
            public OwnProcessor() : base(9)
            {
            }

            public override bool NeedsClock => true;

            protected override void OnBusChanged(IECLine busState)
            {
            }
        }

        private sealed class Peripheral : IecSerialDevice
        {
            private readonly List<string> _log;
            private byte _next;

            public Peripheral(List<string> log) : base(8) => _log = log;

            protected override void OnCommand(IECCommandInfo command)
            {
                switch (command.Command)
                {
                    case IECCommand.Listen when command.Address == DeviceNumber:
                        BecomeListener();
                        break;
                    case IECCommand.Talk when command.Address == DeviceNumber:
                        BecomeTalker();
                        break;
                    default:
                        StopListening();
                        StopTalking();
                        break;
                }
            }

            protected override void OnDataReceived(byte data, bool eoi) => _log.Add($"got {data} {eoi}");

            protected override bool OnTalkByte(out byte data, out bool eoi)
            {
                data = _next++;
                eoi = _next % 5 == 0;
                _log.Add($"sent {data} {eoi}");
                return _next % 11 != 0;
            }
        }
    }
}
