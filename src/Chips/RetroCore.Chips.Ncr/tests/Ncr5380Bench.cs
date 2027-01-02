//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// What a <see cref="ScsiTestDevice"/> does by itself.
    /// </summary>
    internal enum ScsiTestRole
    {
        /// <summary>
        /// Nothing: the test sets every line.
        /// </summary>
        Manual,

        /// <summary>
        /// A target that sends the bytes of its list to the initiator, one REQ/ACK handshake
        /// each.
        /// </summary>
        TargetSends,

        /// <summary>
        /// A target that sends like <see cref="TargetSends"/>, but puts the next byte out inside
        /// the call that tells it ACK went false, without waiting for a bus clock. Only the
        /// first byte waits for one.
        /// </summary>
        TargetSendsAtOnce,

        /// <summary>
        /// A target that asks the initiator for bytes and keeps them.
        /// </summary>
        TargetReceives,

        /// <summary>
        /// A target that receives like <see cref="TargetReceives"/>, but asks for the next byte
        /// inside the call that tells it ACK went false, without waiting for a bus clock. Only
        /// the first byte waits for one.
        /// </summary>
        TargetReceivesAtOnce,

        /// <summary>
        /// An initiator that answers every REQ: it takes the byte when I/O is true and gives the
        /// next byte of its list when I/O is false.
        /// </summary>
        Initiator,
    }

    /// <summary>
    /// A second device on the test bus. The test sets its lines by hand, or lets it play one side
    /// of the REQ/ACK handshake the way the targets of the bus package do: REQ goes true only in
    /// a bus clock, and REQ goes false inside the call that tells the device of ACK.
    /// </summary>
    internal sealed class ScsiTestDevice : SCSIDevice
    {
        private readonly SCSIBus _bus;
        private int _next;

        /// <summary>
        /// Makes the device and puts it on the bus.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="id">
        /// SCSI ID of the device.
        /// </param>
        public ScsiTestDevice(SCSIBus bus, byte id)
            : base(bus, id, 0)
        {
            _bus = bus;
            _bus.ControlWait(BusSlot, SCSIControl.All, SCSIControl.All);
        }

        /// <summary>
        /// Gets the control lines this device drives.
        /// </summary>
        public SCSIControl Lines { get; private set; }

        /// <summary>
        /// Gets or sets what the device does by itself.
        /// </summary>
        public ScsiTestRole Role { get; set; } = ScsiTestRole.Manual;

        /// <summary>
        /// Gets the bytes the device sends when its role sends.
        /// </summary>
        public List<byte> ToSend { get; } = new List<byte>();

        /// <summary>
        /// Gets the bytes the device has taken in.
        /// </summary>
        public List<byte> Received { get; } = new List<byte>();

        /// <summary>
        /// Gets or sets the number of bytes a receiving target asks for.
        /// </summary>
        public int ToReceive { get; set; }

        /// <summary>
        /// Gets the number of times the bus told this device of a line change.
        /// </summary>
        public int Notifications { get; private set; }

        /// <summary>
        /// Gets the control lines of the bus, as every device sees them.
        /// </summary>
        public SCSIControl BusLines => (SCSIControl)_bus.ControlRead();

        /// <summary>
        /// Gets the data lines of the bus.
        /// </summary>
        public byte BusData => _bus.DataRead();

        /// <summary>
        /// Sets all control lines of this device.
        /// </summary>
        /// <param name="lines">
        /// The lines to drive true; every other line is let go.
        /// </param>
        public void Drive(SCSIControl lines)
        {
            Lines = lines;
            _bus.ControlWrite(BusSlot, lines, SCSIControl.All);
        }

        /// <summary>
        /// Drives more lines true.
        /// </summary>
        /// <param name="lines">
        /// The lines to add.
        /// </param>
        public void Assert(SCSIControl lines)
        {
            Drive(Lines | lines);
        }

        /// <summary>
        /// Lets lines go.
        /// </summary>
        /// <param name="lines">
        /// The lines to let go.
        /// </param>
        public void Release(SCSIControl lines)
        {
            Drive(Lines & ~lines);
        }

        /// <summary>
        /// Puts a byte on the data lines; 0 lets them go.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void PutData(byte value)
        {
            _bus.DataWrite(BusSlot, value);
        }

        /// <inheritdoc />
        public override void DeviceStart()
        {
        }

        /// <inheritdoc />
        public override void DeviceReset()
        {
        }

        /// <inheritdoc />
        public override void ControlLinesChanged()
        {
            Notifications++;
            SCSIControl bus = BusLines;
            bool request = (bus & SCSIControl.Request) != 0;
            bool acknowledge = (bus & SCSIControl.Acknowledge) != 0;
            switch (Role)
            {
                case ScsiTestRole.TargetSends:
                    if ((Lines & SCSIControl.Request) != 0 && acknowledge)
                    {
                        _next++;
                        Release(SCSIControl.Request);
                    }
                    break;
                case ScsiTestRole.TargetSendsAtOnce:
                    if ((Lines & SCSIControl.Request) != 0 && acknowledge)
                    {
                        _next++;
                        Release(SCSIControl.Request);
                    }
                    else if ((Lines & SCSIControl.Request) == 0 && !acknowledge && _next > 0 && _next < ToSend.Count)
                    {
                        PutData(ToSend[_next]);
                        Assert(SCSIControl.Request);
                    }
                    break;
                case ScsiTestRole.TargetReceives:
                    if ((Lines & SCSIControl.Request) != 0 && acknowledge)
                    {
                        Received.Add(BusData);
                        Release(SCSIControl.Request);
                    }
                    break;
                case ScsiTestRole.TargetReceivesAtOnce:
                    if ((Lines & SCSIControl.Request) != 0 && acknowledge)
                    {
                        Received.Add(BusData);
                        Release(SCSIControl.Request);
                    }
                    else if ((Lines & SCSIControl.Request) == 0 && !acknowledge && Received.Count > 0 && Received.Count < ToReceive)
                    {
                        Assert(SCSIControl.Request);
                    }
                    break;
                case ScsiTestRole.Initiator:
                    if (request && (Lines & SCSIControl.Acknowledge) == 0)
                    {
                        if ((bus & SCSIControl.Input) != 0)
                        {
                            Received.Add(BusData);
                        }
                        else
                        {
                            PutData(_next < ToSend.Count ? ToSend[_next] : (byte)0);
                            _next++;
                        }
                        Assert(SCSIControl.Acknowledge);
                    }
                    else if (!request && (Lines & SCSIControl.Acknowledge) != 0)
                    {
                        Release(SCSIControl.Acknowledge);
                    }
                    break;
            }
        }

        /// <inheritdoc />
        internal override void Clock()
        {
            if ((Lines & SCSIControl.Request) != 0) return;
            if ((BusLines & SCSIControl.Acknowledge) != 0) return;
            if ((Role == ScsiTestRole.TargetSends || Role == ScsiTestRole.TargetSendsAtOnce) && _next < ToSend.Count)
            {
                PutData(ToSend[_next]);
                Assert(SCSIControl.Request);
            }
            else if ((Role == ScsiTestRole.TargetReceives || Role == ScsiTestRole.TargetReceivesAtOnce) && Received.Count < ToReceive)
            {
                Assert(SCSIControl.Request);
            }
        }

        /// <inheritdoc />
        internal override long ClocksUntilStep()
        {
            if ((Lines & SCSIControl.Request) != 0) return long.MaxValue;
            if ((Role == ScsiTestRole.TargetSends || Role == ScsiTestRole.TargetSendsAtOnce) && _next < ToSend.Count) return 1;
            if ((Role == ScsiTestRole.TargetReceives || Role == ScsiTestRole.TargetReceivesAtOnce) && Received.Count < ToReceive) return 1;
            return long.MaxValue;
        }
    }

    /// <summary>
    /// One NCR 5380 on a SCSI bus with one <see cref="ScsiTestDevice"/>, and the pins of the chip
    /// as a board would see them. The chip is put on the bus first, so the bus clocks it first.
    /// </summary>
    internal sealed class Ncr5380Bench
    {
        /// <summary>
        /// Address 0: Current SCSI Data when read, Output Data when written.
        /// </summary>
        public const byte Data = 0;

        /// <summary>
        /// Address 1: Initiator Command.
        /// </summary>
        public const byte Icr = 1;

        /// <summary>
        /// Address 2: Mode.
        /// </summary>
        public const byte Mode = 2;

        /// <summary>
        /// Address 3: Target Command.
        /// </summary>
        public const byte Tcr = 3;

        /// <summary>
        /// Address 4: Current SCSI Bus Status when read, Select Enable when written.
        /// </summary>
        public const byte Status = 4;

        /// <summary>
        /// Address 5: Bus and Status when read, Start DMA Send when written.
        /// </summary>
        public const byte BusAndStatus = 5;

        /// <summary>
        /// Address 6: Input Data when read, Start DMA Target Receive when written.
        /// </summary>
        public const byte InputData = 6;

        /// <summary>
        /// Address 7: Reset Parity/Interrupts when read, Start DMA Initiator Receive when written.
        /// </summary>
        public const byte ResetIrq = 7;

        /// <summary>
        /// SCSI ID of the chip's board.
        /// </summary>
        public const byte ChipId = 7;

        /// <summary>
        /// SCSI ID of the other device.
        /// </summary>
        public const byte OtherId = 0;

        /// <summary>
        /// Makes the bench.
        /// </summary>
        /// <param name="variant">
        /// The part to test.
        /// </param>
        /// <param name="clockHz">
        /// Clock rate of the bus. With a rate the chip runs as built, with the waits of the
        /// manual. Without one (0) the bench sets every wait to zero: those tests look at what
        /// the chip does, not at when, and a step of the chip then needs no clock.
        /// </param>
        public Ncr5380Bench(Ncr5380Variant variant = Ncr5380Variant.Ncr5380, int clockHz = 0)
        {
            Bus = new SCSIBus();
            Chip = new NCR5380SCSI(Bus, ChipId, clockHz, variant);
            if (clockHz == 0) Chip.Timing = Ncr5380Timing.None;
            Chip.OnInterrupt += InterruptChanged;
            Chip.OnDataRequest += DataRequestChanged;
            Chip.DeviceStart();
            Other = new ScsiTestDevice(Bus, OtherId);
        }

        /// <summary>
        /// Gets the bus.
        /// </summary>
        public SCSIBus Bus { get; }

        /// <summary>
        /// Gets the chip.
        /// </summary>
        public NCR5380SCSI Chip { get; }

        /// <summary>
        /// Gets the other device on the bus.
        /// </summary>
        public ScsiTestDevice Other { get; }

        /// <summary>
        /// Gets a value indicating whether the IRQ pin is true, as told by the chip's event.
        /// </summary>
        public bool Irq { get; private set; }

        /// <summary>
        /// Gets the number of times the IRQ pin went true.
        /// </summary>
        public int IrqRises { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the DRQ pin is true, as told by the chip's event.
        /// </summary>
        public bool Drq { get; private set; }

        /// <summary>
        /// Gets the number of times the DRQ pin went true.
        /// </summary>
        public int DrqRises { get; private set; }

        /// <summary>
        /// Reads a chip register as a program does.
        /// </summary>
        /// <param name="register">
        /// Register address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte Read(byte register)
        {
            return Chip.ReadRegister(register);
        }

        /// <summary>
        /// Writes a chip register.
        /// </summary>
        /// <param name="register">
        /// Register address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(byte register, int value)
        {
            Chip.WriteRegister(register, (byte)value);
        }

        /// <summary>
        /// Another device takes BSY and lets it go: the bus has just come free, and the bus-free
        /// filter of the chip starts to time it (page 18, table 11.10). A bench that was just
        /// made stands for a bus that has been free for long.
        /// </summary>
        public void BusComesFree()
        {
            Other.Drive(SCSIControl.Busy);
            Other.Drive(0);
        }

        /// <summary>
        /// Clocks the bus.
        /// </summary>
        /// <param name="clocks">
        /// Number of single clocks.
        /// </param>
        public void Clock(int clocks = 1)
        {
            for (int i = 0; i < clocks; i++)
            {
                Bus.Clock();
            }
        }

        /// <summary>
        /// Tells whether a bit of a register is set.
        /// </summary>
        /// <param name="register">
        /// Register address.
        /// </param>
        /// <param name="bit">
        /// The bit as a mask.
        /// </param>
        /// <returns>
        /// True when the bit reads 1.
        /// </returns>
        public bool Bit(byte register, int bit)
        {
            return (Read(register) & bit) != 0;
        }

        /// <summary>
        /// Tells whether a control line of the bus is true.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// True when any device drives it.
        /// </returns>
        public bool Line(SCSIControl line)
        {
            return (Other.BusLines & line) != 0;
        }

        /// <summary>
        /// The other device becomes a connected target: BSY and the phase lines given.
        /// </summary>
        /// <param name="phase">
        /// The phase lines (I/O, C/D, MSG) to drive.
        /// </param>
        public void TargetHoldsBus(SCSIControl phase)
        {
            Other.Drive(SCSIControl.Busy | phase);
        }

        private void InterruptChanged(bool asserted)
        {
            Irq = asserted;
            if (asserted) IrqRises++;
        }

        private void DataRequestChanged(bool asserted)
        {
            Drq = asserted;
            if (asserted) DrqRises++;
        }
    }
}
