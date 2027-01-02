//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Common;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// Masked log messages: the text is put together when its mask is on, and never when it is off.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    [Category("SCSI")]
    public class ScsiLogTextTests
    {
        private readonly List<string> _logged = new();
        private Logger.LogDestination _destinationBefore;
        private Logger.LogLevel _levelBefore;

        [SetUp]
        public void SetUp()
        {
            _logged.Clear();
            _destinationBefore = Logger.GetDestination();
            _levelBefore = Logger.GetLogLevel();
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.OnLogDebugMessage += Keep;
        }

        [TearDown]
        public void TearDown()
        {
            Logger.OnLogDebugMessage -= Keep;
            Logger.SetDestination(_destinationBefore);
            Logger.SetLogLevel(_levelBefore);
        }

        [Test]
        public void ADeviceMessage_WithItsMaskOff_WorksOutNoValue()
        {
            QuietDevice device = new(new SCSIBus());
            device.SetLogFilter(SCSIDevice.LogMask.Data);
            CountedValue value = new();

            device.LogMasked(SCSIDevice.LogMask.Command, $"value {value}");

            Assert.That(value.TextsMade, Is.Zero);
            Assert.That(_logged, Is.Empty);
        }

        [Test]
        public void ADeviceMessage_WithItsMaskOn_IsLoggedWithItsValuesAndFormats()
        {
            QuietDevice device = new(new SCSIBus());
            device.SetLogFilter(SCSIDevice.LogMask.Command);

            device.LogMasked(SCSIDevice.LogMask.Command, $"byte {0x5A:X4} at {17}");

            Assert.That(_logged, Has.Count.EqualTo(1));
            Assert.That(_logged[0], Does.EndWith("byte 005A at 17"));
        }

        [Test]
        public void ABusMessage_FollowsTheMaskOfTheBus()
        {
            SCSIBus bus = new();
            CountedValue value = new();

            bus.LogMasked(SCSIDevice.LogMask.Control, $"value {value}");
            Assert.That(value.TextsMade, Is.Zero);

            bus.SetLogFilter(SCSIDevice.LogMask.Control);
            bus.LogMasked(SCSIDevice.LogMask.Control, $"value {value}");
            Assert.That(value.TextsMade, Is.EqualTo(1));
            Assert.That(_logged, Has.Count.EqualTo(1));
            Assert.That(_logged[0], Does.EndWith("value counted"));
        }

        private void Keep(Logger.CoreLogMessage message) => _logged.Add(message.LogMessage);

        // Counts how often somebody asked for its text.
        private sealed class CountedValue
        {
            public int TextsMade;

            public override string ToString()
            {
                TextsMade++;
                return "counted";
            }
        }

        private sealed class QuietDevice : SCSIDevice
        {
            public QuietDevice(SCSIBus bus)
                : base(bus, 3)
            {
                DeviceName = "quiet";
            }

            public override void DeviceStart()
            {
            }

            public override void DeviceReset()
            {
            }

            public override void ControlLinesChanged()
            {
            }
        }
    }
}
