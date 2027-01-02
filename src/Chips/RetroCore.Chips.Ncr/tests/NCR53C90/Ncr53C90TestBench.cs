//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// One phase of the script a <see cref="ScriptedScsiDevice"/> plays as target.
    /// </summary>
    internal sealed class ScriptedPhase
    {
        /// <summary>
        /// The phase lines: bit 0 I/O, bit 1 C/D, bit 2 MSG.
        /// </summary>
        public int Phase;

        /// <summary>
        /// The bytes the device sends in a phase towards the initiator.
        /// </summary>
        public byte[] Send = System.Array.Empty<byte>();

        /// <summary>
        /// The number of bytes the device asks for in a phase from the initiator.
        /// </summary>
        public int Receive;
    }

    /// <summary>
    /// A SCSI device for tests that does what the test tells it and nothing else. It can play a
    /// target (answer a selection, then run a list of phases byte by byte with REQ and ACK) or
    /// an initiator (select the chip, then answer every REQ), and every line can be set by hand.
    /// </summary>
    internal sealed class ScriptedScsiDevice : SCSIDevice
    {
        private const uint Inp = (uint)SCSIControl.Input;
        private const uint Bsy = (uint)SCSIControl.Busy;
        private const uint Sel = (uint)SCSIControl.Select;
        private const uint Req = (uint)SCSIControl.Request;
        private const uint Ack = (uint)SCSIControl.Acknowledge;
        private const uint Atn = (uint)SCSIControl.Attention;

        private readonly SCSIBus _bus;
        private readonly byte _idBit;
        private State _state = State.Manual;
        private int _wait;
        private int _phaseIndex;
        private int _byteIndex;
        private int _outIndex;
        private bool _ackDriven;

        public ScriptedScsiDevice(SCSIBus bus, byte id)
            : base(bus, id, 25_000_000)
        {
            _bus = bus;
            _idBit = (byte)(1 << id);
        }

        /// <summary>
        /// The phases played as target after the selection.
        /// </summary>
        public List<ScriptedPhase> Phases { get; } = new List<ScriptedPhase>();

        /// <summary>
        /// The bytes received from the other device, in order.
        /// </summary>
        public List<byte> Received { get; } = new List<byte>();

        /// <summary>
        /// The state of ATN at each received byte (target) or the phase of each byte taken (initiator).
        /// </summary>
        public List<int> ReceivedInfo { get; } = new List<int>();

        /// <summary>
        /// The bytes given as initiator to a REQ in an out phase, in order.
        /// </summary>
        public List<byte> OutBytes { get; } = new List<byte>();

        /// <summary>
        /// Clocks between seeing the selection and answering with BSY.
        /// </summary>
        public int AnswerDelay { get; set; } = 1;

        /// <summary>
        /// When true the device lets go of the bus after the last phase.
        /// </summary>
        public bool DisconnectAtEnd { get; set; }

        /// <summary>
        /// The device lets go of the bus before the phase with this number; -1 for never.
        /// </summary>
        public int DropBeforePhase { get; set; } = -1;

        /// <summary>
        /// As initiator: ATN is released when this many bytes have been given; -1 keeps ATN as set.
        /// </summary>
        public int ReleaseAtnAtOutByte { get; set; } = -1;

        /// <summary>
        /// The data lines seen when the selection was answered.
        /// </summary>
        public byte SelectionData { get; private set; }

        /// <summary>
        /// True when ATN was driven at the moment SEL was released.
        /// </summary>
        public bool AtnAtSelectionEnd { get; private set; }

        /// <summary>
        /// True when the script has run to its end.
        /// </summary>
        public bool IsDone => _state == State.Done;

        /// <summary>
        /// True once the device was selected.
        /// </summary>
        public bool WasSelected { get; private set; }

        /// <summary>
        /// Number of bytes given so far as initiator.
        /// </summary>
        public int OutBytesGiven => _outIndex;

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
        /// Drives or releases control lines by hand.
        /// </summary>
        /// <param name="values">
        /// The lines of <paramref name="mask"/> that become true; the others of it are let go.
        /// </param>
        /// <param name="mask">
        /// The lines this call is about; every other line stays as it is.
        /// </param>
        public void Drive(SCSIControl values, SCSIControl mask)
        {
            _bus.ControlWrite(BusSlot, values, mask);
        }

        /// <summary>
        /// Drives the data lines by hand.
        /// </summary>
        /// <param name="value">
        /// The byte; 0 lets the lines go.
        /// </param>
        public void DriveData(byte value)
        {
            _bus.DataWrite(BusSlot, value);
        }

        /// <summary>
        /// Plays a target: waits to be selected, then runs <see cref="Phases"/>.
        /// </summary>
        public void PlayTarget()
        {
            _state = State.TargetWaitSelection;
        }

        /// <summary>
        /// Plays an initiator: selects the device with the given ID bit.
        /// </summary>
        /// <param name="chipIdBit">
        /// The data line of the SCSI ID of the chip.
        /// </param>
        /// <param name="withAtn">
        /// True to drive ATN during the selection.
        /// </param>
        public void SelectChip(byte chipIdBit, bool withAtn)
        {
            _bus.DataWrite(BusSlot, (byte)(_idBit | chipIdBit));
            _bus.ControlWrite(BusSlot, (SCSIControl)(Sel | (withAtn ? Atn : 0u)), (SCSIControl)(Sel | Atn));
            _outIndex = 0;
            _state = State.InitiatorWaitBusy;
        }

        /// <summary>
        /// Plays a target that reselects the device with the given ID bit, then runs <see cref="Phases"/>.
        /// </summary>
        /// <param name="chipIdBit">
        /// The data line of the SCSI ID of the chip.
        /// </param>
        public void ReselectChip(byte chipIdBit)
        {
            _bus.DataWrite(BusSlot, (byte)(_idBit | chipIdBit));
            _bus.ControlWrite(BusSlot, (SCSIControl)(Sel | Inp), (SCSIControl)(Sel | Inp));
            _state = State.ReselectWaitBusy;
        }

        /// <summary>
        /// Plays an initiator that is already connected: answers every REQ.
        /// </summary>
        public void AnswerAsInitiator()
        {
            _outIndex = 0;
            _state = State.InitiatorConnected;
        }

        /// <summary>
        /// Lets go of every line and stops the script.
        /// </summary>
        public void ReleaseAll()
        {
            _bus.DataWrite(BusSlot, 0);
            _bus.ControlWrite(BusSlot, 0, SCSIControl.All);
            _ackDriven = false;
            _state = State.Done;
        }

        internal override long ClocksUntilStep()
        {
            return _state == State.Manual || _state == State.Done || _state == State.TargetWaitSelection
                ? long.MaxValue
                : 1;
        }

        internal override void SkipClocks(long clocks)
        {
        }

        internal override void Clock()
        {
            uint ctrl = _bus.ControlRead();
            switch (_state)
            {
                case State.TargetWaitSelection:
                    if ((ctrl & (Sel | Bsy | Inp)) == Sel && (_bus.DataRead() & _idBit) != 0)
                    {
                        _wait = AnswerDelay;
                        _state = State.TargetAnswerDelay;
                    }

                    break;

                case State.TargetAnswerDelay:
                    if ((ctrl & Sel) == 0)
                    {
                        _state = State.TargetWaitSelection;
                    }
                    else if (--_wait <= 0)
                    {
                        SelectionData = _bus.DataRead();
                        WasSelected = true;
                        _bus.ControlWrite(BusSlot, (SCSIControl)Bsy, (SCSIControl)Bsy);
                        _state = State.TargetWaitSelRelease;
                    }

                    break;

                case State.TargetWaitSelRelease:
                    if ((ctrl & Sel) == 0)
                    {
                        AtnAtSelectionEnd = (ctrl & Atn) != 0;
                        _phaseIndex = 0;
                        _state = State.TargetNextPhase;
                    }

                    break;

                case State.TargetNextPhase:
                    if (_phaseIndex == DropBeforePhase || (_phaseIndex >= Phases.Count && DisconnectAtEnd))
                    {
                        ReleaseAll();
                    }
                    else if (_phaseIndex >= Phases.Count)
                    {
                        _state = State.Done;
                    }
                    else
                    {
                        _bus.ControlWrite(BusSlot, (SCSIControl)(uint)Phases[_phaseIndex].Phase, (SCSIControl)7u);
                        _byteIndex = 0;
                        _state = State.TargetRaiseReq;
                    }

                    break;

                case State.TargetRaiseReq:
                    {
                        ScriptedPhase phase = Phases[_phaseIndex];
                        if ((phase.Phase & 1) != 0)
                        {
                            _bus.DataWrite(BusSlot, phase.Send[_byteIndex]);
                        }

                        _bus.ControlWrite(BusSlot, (SCSIControl)Req, (SCSIControl)Req);
                        _state = State.TargetWaitAck;
                        break;
                    }

                case State.TargetWaitAck:
                    if ((ctrl & Ack) != 0)
                    {
                        ScriptedPhase phase = Phases[_phaseIndex];
                        if ((phase.Phase & 1) == 0)
                        {
                            Received.Add(_bus.DataRead());
                            ReceivedInfo.Add((ctrl & Atn) != 0 ? 1 : 0);
                        }

                        _bus.DataWrite(BusSlot, 0);
                        _bus.ControlWrite(BusSlot, 0, (SCSIControl)Req);
                        _state = State.TargetWaitAckRelease;
                    }

                    break;

                case State.TargetWaitAckRelease:
                    if ((ctrl & Ack) == 0)
                    {
                        ScriptedPhase phase = Phases[_phaseIndex];
                        int count = (phase.Phase & 1) != 0 ? phase.Send.Length : phase.Receive;
                        _byteIndex++;
                        if (_byteIndex < count)
                        {
                            _state = State.TargetRaiseReq;
                        }
                        else
                        {
                            _phaseIndex++;
                            _state = State.TargetNextPhase;
                        }
                    }

                    break;

                case State.InitiatorWaitBusy:
                    if ((ctrl & Bsy) != 0)
                    {
                        _bus.DataWrite(BusSlot, 0);
                        _bus.ControlWrite(BusSlot, 0, (SCSIControl)Sel);
                        _state = State.InitiatorConnected;
                    }

                    break;

                case State.InitiatorConnected:
                    if ((ctrl & Bsy) == 0)
                    {
                        ReleaseAll();
                    }
                    else if (_ackDriven)
                    {
                        if ((ctrl & Req) == 0)
                        {
                            _bus.DataWrite(BusSlot, 0);
                            _bus.ControlWrite(BusSlot, 0, (SCSIControl)Ack);
                            _ackDriven = false;
                        }
                    }
                    else if ((ctrl & Req) != 0)
                    {
                        if ((ctrl & Inp) != 0)
                        {
                            Received.Add(_bus.DataRead());
                            ReceivedInfo.Add((int)(ctrl & 7));
                        }
                        else
                        {
                            if (_outIndex + 1 == ReleaseAtnAtOutByte)
                            {
                                _bus.ControlWrite(BusSlot, 0, (SCSIControl)Atn);
                            }

                            _bus.DataWrite(BusSlot, _outIndex < OutBytes.Count ? OutBytes[_outIndex] : (byte)0);
                            _outIndex++;
                        }

                        _bus.ControlWrite(BusSlot, (SCSIControl)Ack, (SCSIControl)Ack);
                        _ackDriven = true;
                    }

                    break;

                case State.ReselectWaitBusy:
                    if ((ctrl & Bsy) != 0)
                    {
                        _bus.ControlWrite(BusSlot, (SCSIControl)Bsy, (SCSIControl)Bsy);
                        _state = State.ReselectRelease;
                    }

                    break;

                case State.ReselectRelease:
                    _bus.DataWrite(BusSlot, 0);
                    _bus.ControlWrite(BusSlot, 0, (SCSIControl)Sel);
                    _phaseIndex = 0;
                    _state = State.TargetNextPhase;
                    break;

                default:
                    break;
            }
        }

        private enum State
        {
            Manual,
            TargetWaitSelection,
            TargetAnswerDelay,
            TargetWaitSelRelease,
            TargetNextPhase,
            TargetRaiseReq,
            TargetWaitAck,
            TargetWaitAckRelease,
            InitiatorWaitBusy,
            InitiatorConnected,
            ReselectWaitBusy,
            ReselectRelease,
            Done,
        }
    }

    /// <summary>
    /// A chip on a bus with one scripted device, and the two output lines of the chip watched.
    /// </summary>
    internal sealed class Ncr53C90Bench
    {
        public const byte ChipId = 7;
        public const byte DeviceId = 2;

        public const int PhaseDataOut = 0;
        public const int PhaseDataIn = 1;
        public const int PhaseCommand = 2;
        public const int PhaseStatus = 3;
        public const int PhaseMessageOut = 6;
        public const int PhaseMessageIn = 7;

        public const byte RegCountLow = 0;
        public const byte RegCountHigh = 1;
        public const byte RegFifo = 2;
        public const byte RegCommand = 3;
        public const byte RegStatus = 4;
        public const byte RegDestination = 4;
        public const byte RegInterrupt = 5;
        public const byte RegTimeout = 5;
        public const byte RegSequence = 6;
        public const byte RegSyncPeriod = 6;
        public const byte RegFlags = 7;
        public const byte RegSyncOffset = 7;
        public const byte RegConfig1 = 8;
        public const byte RegClock = 9;
        public const byte RegTest = 10;
        public const byte RegConfig2 = 11;
        public const byte RegConfig3 = 12;

        public readonly SCSIBus Bus;
        public readonly NCR53C90 Chip;
        public readonly ScriptedScsiDevice Device;
        public readonly List<byte> DmaIn = new List<byte>();
        public readonly Queue<byte> DmaOut = new Queue<byte>();

        /// <summary>
        /// The direction the DMA controller is set to: true moves bytes from the chip to memory.
        /// </summary>
        public bool DmaInput;

        public bool Irq;
        public int IrqRises;
        public int IrqFalls;
        public bool Dreq;
        public int DreqRises;
        public long Clocks;

        public Ncr53C90Bench(Ncr53C90Model model = Ncr53C90Model.Ncr53C90)
        {
            Bus = new SCSIBus();
            Chip = new NCR53C90(Bus, ChipId, 25_000_000, 0, model);
            Chip.OnInterruptChanged += OnInterrupt;
            Chip.OnDmaRequestChanged += OnDmaRequest;
            Device = new ScriptedScsiDevice(Bus, DeviceId);
            Wr(RegConfig1, ChipId);
            Wr(RegDestination, DeviceId);
            Wr(RegTimeout, 1);
        }

        public uint Lines => Bus.ControlRead();

        public bool Line(SCSIControl line)
        {
            return (Bus.ControlRead() & (uint)line) != 0;
        }

        public byte Rd(byte register)
        {
            return Chip.Read(register);
        }

        public void Wr(byte register, byte value)
        {
            Chip.Write(register, value);
        }

        public void Command(CommandCode code, bool dma = false)
        {
            Chip.Write(RegCommand, (byte)((byte)code | (dma ? 0x80 : 0)));
        }

        public void SetCount(int count)
        {
            Wr(RegCountLow, (byte)count);
            Wr(RegCountHigh, (byte)(count >> 8));
        }

        public void Fill(params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Wr(RegFifo, bytes[i]);
            }
        }

        /// <summary>
        /// One bus clock, then the DMA controller serves the request line.
        /// </summary>
        public void Clock()
        {
            Bus.Clock();
            Clocks++;
            ServeDma();
        }

        /// <summary>
        /// Lets the bus run a number of clocks in one call, sleeping where it can.
        /// </summary>
        /// <param name="clocks">
        /// The number of bus clocks.
        /// </param>
        public void RunInOneCall(long clocks)
        {
            Bus.Run(clocks);
            Clocks += clocks;
        }

        public void Run(int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                Clock();
            }
        }

        /// <summary>
        /// Clocks until the interrupt line is driven.
        /// </summary>
        /// <param name="limit">
        /// The number of clocks after which it gives up.
        /// </param>
        /// <returns>
        /// The number of clocks it took, or -1 when the limit was reached.
        /// </returns>
        public int RunToInterrupt(int limit = 200_000)
        {
            for (int i = 0; i <= limit; i++)
            {
                if (Irq)
                {
                    return i;
                }

                Clock();
            }

            return -1;
        }

        /// <summary>
        /// Serves DMA requests the way a DMA controller does: one byte per request.
        /// </summary>
        public void ServeDma()
        {
            int guard = 0;
            while (Dreq && guard++ < 70_000)
            {
                if (DmaInput)
                {
                    DmaIn.Add(Chip.DmaRead());
                }
                else if (DmaOut.Count > 0)
                {
                    Chip.DmaWrite(DmaOut.Dequeue());
                }
                else
                {
                    break;
                }
            }
        }

        public ScriptedPhase AddPhase(int phase, params byte[] send)
        {
            ScriptedPhase item = new ScriptedPhase { Phase = phase, Send = send };
            Device.Phases.Add(item);
            return item;
        }

        public ScriptedPhase AddPhaseOut(int phase, int count)
        {
            ScriptedPhase item = new ScriptedPhase { Phase = phase, Receive = count };
            Device.Phases.Add(item);
            return item;
        }

        /// <summary>
        /// Selects the scripted device without ATN with a six-byte command block and reads the
        /// interrupt, so the chip is an idle initiator when this returns.
        /// </summary>
        public void Connect()
        {
            if (Device.Phases.Count > 0 && Device.Phases[0].Phase == PhaseCommand)
            {
                // A select command would go on sending into a command phase that follows, so
                // here the connection is made with select with ATN and stop, which ends at the
                // first request after its one message byte. ATN stays driven.
                Device.Phases.Insert(0, new ScriptedPhase { Phase = PhaseMessageOut, Receive = 1 });
                Device.PlayTarget();
                Fill(0x80);
                Command(CommandCode.SelectWithATNAndStop);
            }
            else
            {
                Device.Phases.Insert(0, new ScriptedPhase { Phase = PhaseCommand, Receive = 6 });
                Device.PlayTarget();
                Fill(0x00, 0, 0, 0, 0, 0);
                Command(CommandCode.SelectWithoutATN);
            }

            int clocks = RunToInterrupt(20_000);
            NUnit.Framework.Assert.That(clocks, NUnit.Framework.Is.GreaterThan(0), "set-up: the selection ends with an interrupt");
            NUnit.Framework.Assert.That(Rd(RegInterrupt), NUnit.Framework.Is.EqualTo(0x18), "set-up: selection complete");
        }

        /// <summary>
        /// Connects; the device then asks for one data out byte that no test step answers, so
        /// the chip is an idle initiator with REQ up.
        /// </summary>
        public void ConnectIdle()
        {
            Connect2(PhaseDataOut, 1);
        }

        /// <summary>
        /// Connects like <see cref="Connect"/>; the device then plays one more phase.
        /// </summary>
        /// <param name="phase">
        /// The phase the device plays last.
        /// </param>
        /// <param name="count">
        /// The number of bytes of that phase.
        /// </param>
        /// <param name="send">
        /// The bytes the device sends in that phase, when it is one in which the target sends.
        /// </param>
        public void Connect2(int phase, int count, params byte[] send)
        {
            if ((phase & 1) != 0)
            {
                AddPhase(phase, send);
            }
            else
            {
                AddPhaseOut(phase, count);
            }

            Connect();
        }

        /// <summary>
        /// Lets the scripted device select the chip, so the chip is a target when this returns.
        /// The interrupt is left unread.
        /// </summary>
        /// <param name="withAtn">
        /// True when the device drives ATN during the selection.
        /// </param>
        /// <param name="bytes">
        /// The bytes the device gives the chip afterwards.
        /// </param>
        /// <returns>
        /// The number of clocks until the interrupt of the selection.
        /// </returns>
        public int GetSelected(bool withAtn, params byte[] bytes)
        {
            Command(CommandCode.EnableSelectionReselection);
            Device.OutBytes.AddRange(bytes);
            Device.SelectChip(1 << ChipId, withAtn);
            return RunToInterrupt();
        }

        private void OnInterrupt(bool asserted)
        {
            Irq = asserted;
            if (asserted)
            {
                IrqRises++;
            }
            else
            {
                IrqFalls++;
            }
        }

        private void OnDmaRequest(bool asserted)
        {
            Dreq = asserted;
            if (asserted)
            {
                DreqRises++;
            }
        }
    }
}
