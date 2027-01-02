//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// <see cref="ScsiLineHost"/>: the seat on the SCSI bus for a host that moves the lines by
    /// hand. Two hosts on one bus stand in for a host and a target, since both only pull lines.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class ScsiLineHostTests
    {
        /// <summary>
        /// The control lines read are the wired-OR of what every device pulls.
        /// </summary>
        [Test]
        public void Control_IsTheWiredOrOfAllDevices()
        {
            SCSIBus bus = new();
            ScsiLineHost host = new(bus, 7, "HOST");
            ScsiLineHost other = new(bus, 0, "OTHER");

            host.SetControl(SCSIControl.Select, SCSIControl.Select);
            other.SetControl(SCSIControl.Busy, SCSIControl.Busy);

            Assert.That(host.Control, Is.EqualTo(SCSIControl.Select | SCSIControl.Busy));
            Assert.That(other.Control, Is.EqualTo(SCSIControl.Select | SCSIControl.Busy));

            host.SetControl(0, SCSIControl.Select);
            Assert.That(host.Control, Is.EqualTo(SCSIControl.Busy), "the other device still pulls BSY");
        }

        /// <summary>
        /// The mask of SetControl leaves the host's other lines as they were.
        /// </summary>
        [Test]
        public void SetControl_ChangesOnlyTheMaskedLines()
        {
            SCSIBus bus = new();
            ScsiLineHost host = new(bus, 7, "HOST");

            host.SetControl(SCSIControl.Select | SCSIControl.Attention, SCSIControl.Select | SCSIControl.Attention);
            host.SetControl(0, SCSIControl.Select);

            Assert.That(host.Control, Is.EqualTo(SCSIControl.Attention));
        }

        /// <summary>
        /// The data lines are the wired-OR too; writing 0 lets go of them.
        /// </summary>
        [Test]
        public void Data_IsTheWiredOr_AndZeroLetsGo()
        {
            SCSIBus bus = new();
            ScsiLineHost host = new(bus, 7, "HOST");
            ScsiLineHost other = new(bus, 0, "OTHER");

            host.SetData(0x81);
            Assert.That(other.Data, Is.EqualTo(0x81));

            other.SetData(0x12);
            Assert.That(host.Data, Is.EqualTo(0x93));

            host.SetData(0);
            Assert.That(host.Data, Is.EqualTo(0x12));
        }

        /// <summary>
        /// A host hears about a control line another device changed, with the lines as they are
        /// then, and does not hear about its own writes.
        /// </summary>
        [Test]
        public void OnLinesChanged_FiresForOtherDevices_NotForOwnWrites()
        {
            SCSIBus bus = new();
            ScsiLineHost host = new(bus, 7, "HOST");
            ScsiLineHost other = new(bus, 0, "OTHER");
            ChangeLog log = new();
            host.OnLinesChanged += log.Note;

            host.SetControl(SCSIControl.Select, SCSIControl.Select);
            Assert.That(log.Calls, Is.EqualTo(0), "own write");

            other.SetData(0x5A);
            other.SetControl(SCSIControl.Busy | SCSIControl.Request, SCSIControl.Busy | SCSIControl.Request);
            Assert.That(log.Calls, Is.EqualTo(1));
            Assert.That(log.LastControl, Is.EqualTo(SCSIControl.Select | SCSIControl.Busy | SCSIControl.Request));
            Assert.That(log.LastData, Is.EqualTo(0x5A));
        }

        /// <summary>
        /// ReleaseAll lets go of every line the host holds and of the data lines.
        /// </summary>
        [Test]
        public void ReleaseAll_LetsGoOfEverything()
        {
            SCSIBus bus = new();
            ScsiLineHost host = new(bus, 7, "HOST");

            host.SetData(0xFF);
            host.SetControl(SCSIControl.Select | SCSIControl.Acknowledge | SCSIControl.Reset, SCSIControl.All);
            host.ReleaseAll();

            Assert.That(host.Control, Is.EqualTo((SCSIControl)0));
            Assert.That(host.Data, Is.EqualTo(0));
        }

        private sealed class ChangeLog
        {
            public int Calls;
            public SCSIControl LastControl;
            public byte LastData;

            public void Note(SCSIControl control, byte data)
            {
                Calls++;
                LastControl = control;
                LastData = data;
            }
        }
    }
}
