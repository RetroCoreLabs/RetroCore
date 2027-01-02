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
    /// An initiator that a test moves by hand, one line change at a time.
    /// </summary>
    /// <remarks>
    /// It gives the bus clocks where it has to wait for the target, and never more than
    /// <see cref="Patience"/> of them, so a test ends whether the times of the bus are zero or real.
    /// </remarks>
    internal sealed class HandInitiator : SCSIDevice
    {
        /// <summary>
        /// The most bus clocks the initiator waits for one answer of the target.
        /// </summary>
        internal const int Patience = 100_000;

        private const uint PhaseMask = (uint)SCSIControl.PhaseMask;

        internal HandInitiator(SCSIBus bus, byte id = 7)
            : base(bus, id)
        {
            DeviceName = "initiator";
        }

        /// <summary>
        /// Gets the control lines as the bus shows them.
        /// </summary>
        internal uint Lines => Bus.ControlRead();

        /// <summary>
        /// Gets a value indicating whether BSY is true.
        /// </summary>
        internal bool Busy => (Lines & (uint)SCSIControl.Busy) != 0;

        /// <summary>
        /// Gets a value indicating whether REQ is true.
        /// </summary>
        internal bool Request => (Lines & (uint)SCSIControl.Request) != 0;

        /// <summary>
        /// Gets the three phase lines.
        /// </summary>
        internal SCSIControl Phase => (SCSIControl)(Lines & PhaseMask);

        /// <summary>
        /// Gets the number of bus clocks the last wait took.
        /// </summary>
        internal long ClocksWaited { get; private set; }

        public override void DeviceStart()
        {
        }

        public override void DeviceReset()
        {
        }

        public override void ControlLinesChanged()
        {
        }

        /// <summary>
        /// Sets or lets go of control lines.
        /// </summary>
        /// <param name="lines">
        /// The lines of <paramref name="mask"/> that become true; the others of it are let go.
        /// </param>
        /// <param name="mask">
        /// The lines this call is about; every other line stays as it is.
        /// </param>
        internal void Drive(SCSIControl lines, SCSIControl mask)
        {
            Bus.ControlWrite(BusSlot, lines, mask);
        }

        /// <summary>
        /// Puts a byte on the data lines.
        /// </summary>
        /// <param name="value">
        /// The byte; 0 lets the lines go.
        /// </param>
        internal void Data(byte value)
        {
            Bus.DataWrite(BusSlot, value);
        }

        /// <summary>
        /// Selects a target: the ID bits go on the data lines, SEL rises, and the initiator waits for
        /// BSY. Then it lets go of SEL and the data lines.
        /// </summary>
        /// <param name="target">
        /// The SCSI ID of the target.
        /// </param>
        /// <param name="attention">
        /// True to drive ATN during the selection, which says that a message will follow.
        /// </param>
        /// <param name="showOwnId">
        /// False to leave the own ID bit off the data lines, as a lone initiator of the older standard may.
        /// </param>
        /// <param name="clocks">
        /// The number of bus clocks the target gets to answer.
        /// </param>
        /// <returns>
        /// True when the target answered with BSY.
        /// </returns>
        internal bool SelectTarget(int target, bool attention, bool showOwnId = true, int clocks = 8)
        {
            bool answered = BeginSelection((byte)((1 << target) | (showOwnId ? 1 << ScsiId : 0)), attention, clocks);
            EndSelection();
            return answered;
        }

        /// <summary>
        /// The first half of a selection: ID bits, SEL, and the wait for BSY.
        /// </summary>
        /// <param name="idBits">
        /// The ID bits that go on the data lines.
        /// </param>
        /// <param name="attention">
        /// True to drive ATN during the selection, which says that a message will follow.
        /// </param>
        /// <param name="clocks">
        /// The number of bus clocks the target gets to answer.
        /// </param>
        /// <returns>
        /// True when the target answered with BSY.
        /// </returns>
        internal bool BeginSelection(byte idBits, bool attention, int clocks = 8)
        {
            Data(idBits);
            Drive(SCSIControl.Select | (attention ? SCSIControl.Attention : 0), SCSIControl.Select | SCSIControl.Attention);
            ClocksWaited = 0;
            while (!Busy && ClocksWaited < clocks)
            {
                Bus.Clock();
                ClocksWaited++;
            }

            return Busy;
        }

        /// <summary>
        /// The second half of a selection: SEL and the data lines are let go.
        /// </summary>
        internal void EndSelection()
        {
            Data(0);
            Drive(0, SCSIControl.Select);
        }

        /// <summary>
        /// Waits for REQ.
        /// </summary>
        /// <returns>
        /// True when REQ is true; false when the target let go of BSY or never asked.
        /// </returns>
        internal bool AwaitRequest()
        {
            ClocksWaited = 0;
            while (!Request && Busy && ClocksWaited < Patience)
            {
                Bus.Clock();
                ClocksWaited++;
            }

            return Request;
        }

        /// <summary>
        /// Takes one byte from the target with the REQ/ACK handshake.
        /// </summary>
        /// <param name="phase">
        /// The phase the target has to show on its three phase lines meanwhile.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        internal byte Take(SCSIControl phase)
        {
            Assert.That(AwaitRequest(), Is.True, "the target asks for a byte");
            Assert.That(Phase, Is.EqualTo(phase), "phase of the byte");
            byte value = Bus.DataRead();
            Drive(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
            Assert.That(Request, Is.False, "REQ goes false when ACK is true");
            Drive(0, SCSIControl.Acknowledge);
            return value;
        }

        /// <summary>
        /// Gives one byte to the target with the REQ/ACK handshake.
        /// </summary>
        /// <param name="phase">
        /// The phase the target has to show on its three phase lines meanwhile.
        /// </param>
        /// <param name="value">
        /// The byte to give.
        /// </param>
        internal void Give(SCSIControl phase, byte value)
        {
            Assert.That(AwaitRequest(), Is.True, "the target asks for a byte");
            Assert.That(Phase, Is.EqualTo(phase), "phase of the byte");
            Data(value);
            Drive(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
            Assert.That(Request, Is.False, "REQ goes false when ACK is true");
            Data(0);
            Drive(0, SCSIControl.Acknowledge);
        }

        /// <summary>
        /// Gives the last byte of the MESSAGE OUT phase: ATN goes false before ACK does.
        /// </summary>
        /// <param name="value">
        /// The byte to give.
        /// </param>
        internal void GiveLastMessageByte(byte value)
        {
            Assert.That(AwaitRequest(), Is.True, "the target asks for a message byte");
            Assert.That(Phase, Is.EqualTo(SCSIControl.PhaseMessageOut), "phase of the byte");
            Data(value);
            Drive(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
            Drive(0, SCSIControl.Attention);
            Data(0);
            Drive(0, SCSIControl.Acknowledge);
        }

        /// <summary>
        /// Gives the bytes of a command.
        /// </summary>
        /// <param name="bytes">
        /// All bytes of the command, the operation code first.
        /// </param>
        internal void Command(params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Give(SCSIControl.PhaseCommand, bytes[i]);
            }
        }

        /// <summary>
        /// Takes the status byte and the COMMAND COMPLETE message, and sees the bus go free.
        /// </summary>
        /// <returns>
        /// The status byte.
        /// </returns>
        internal byte Finish()
        {
            byte status = Take(SCSIControl.PhaseStatus);
            Assert.That(Take(SCSIControl.PhaseMessageIn), Is.EqualTo((byte)SCSIMessages.CommandComplete), "message after the status");
            Assert.That(AwaitRequest(), Is.False, "no byte after COMMAND COMPLETE");
            Assert.That(Lines, Is.Zero, "BUS FREE after COMMAND COMPLETE");
            return status;
        }

        /// <summary>
        /// Selects without ATN, gives a command that moves no data, and finishes.
        /// </summary>
        /// <param name="target">
        /// The SCSI ID of the target.
        /// </param>
        /// <param name="command">
        /// All bytes of the command, the operation code first.
        /// </param>
        /// <returns>
        /// The status byte.
        /// </returns>
        internal byte Run(int target, params byte[] command)
        {
            Assert.That(SelectTarget(target, false), Is.True, "selection");
            Command(command);
            return Finish();
        }

        /// <summary>
        /// Selects without ATN, gives a command, takes its data and finishes.
        /// </summary>
        /// <param name="target">
        /// The SCSI ID of the target.
        /// </param>
        /// <param name="data">
        /// Gets the bytes the target sends; its length is the number that has to come.
        /// </param>
        /// <param name="command">
        /// All bytes of the command, the operation code first.
        /// </param>
        /// <returns>
        /// The status byte.
        /// </returns>
        internal byte RunIn(int target, byte[] data, params byte[] command)
        {
            Assert.That(SelectTarget(target, false), Is.True, "selection");
            Command(command);
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = Take(SCSIControl.PhaseDataIn);
            }

            return Finish();
        }
    }

    /// <summary>
    /// A target with three commands of its own on top of the base.
    /// </summary>
    /// <remarks>
    /// INQUIRY (12h) sends 36 bytes that begin 00h, 80h. READ(6) (08h) sends as many bytes as byte 4
    /// of the command says, counting up from 10h. WRITE(6) (0Ah) takes as many bytes as byte 4 says.
    /// Every other command goes to the base.
    /// </remarks>
    internal sealed class HandTarget : SCSIFullDevice
    {
        internal readonly byte[] Written = new byte[256];
        internal readonly byte[] LastCommand = new byte[16];

        internal HandTarget(SCSIBus bus, byte id, int clockspeed = 0)
            : base(bus, id, clockspeed)
        {
            DeviceName = "target";
        }

        internal int Commands { get; private set; }

        internal int Resets { get; private set; }

        internal int BusResets { get; private set; }

        internal int WrittenCount { get; private set; }

        internal int StopReadAfter { get; set; } = int.MaxValue;

        internal int UnitInCommand { get; private set; }

        public override void DeviceReset()
        {
            base.DeviceReset();
            Resets++;
        }

        public override void ExecuteCommand()
        {
            Commands++;
            UnitInCommand = GetLogicalUnit(MainStore[1] >> 5);
            for (int i = 0; i < State.CommandLength; i++)
            {
                LastCommand[i] = MainStore[i];
            }

            switch (MainStore[0])
            {
                case 0x12:
                    MainStore.Fill(0, 36, 0);
                    MainStore[1] = 0x80;
                    SendData(TargetStore.Main, 36);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case 0x08:
                    SendData(TargetStore.DiskData, MainStore[4]);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case 0x0A:
                    WrittenCount = 0;
                    ReceiveData((int)TargetStore.DiskData, MainStore[4]);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case 0x28:
                case 0xA8:
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                default:
                    base.ExecuteCommand();
                    break;
            }
        }

        public override byte GetByteToSend(TargetStore id, int pos)
        {
            if (id != TargetStore.DiskData)
            {
                return base.GetByteToSend(id, pos);
            }

            if (pos + 1 >= StopReadAfter)
            {
                EndDataPhase();
            }

            return (byte)(0x10 + pos);
        }

        public override void TakeReceivedByte(TargetStore id, int pos, byte data)
        {
            if (id != TargetStore.DiskData)
            {
                base.TakeReceivedByte(id, pos, data);
                return;
            }

            Written[pos] = data;
            WrittenCount = pos + 1;
        }

        internal override void BusWasReset()
        {
            BusResets++;
        }
    }
}
