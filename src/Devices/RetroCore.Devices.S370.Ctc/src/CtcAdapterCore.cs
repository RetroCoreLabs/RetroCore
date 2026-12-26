//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Ctc
{
    /// <summary>
    /// The adapter itself: both command registers, the latches of both sides and the matching of
    /// commands (GA22-6983-0 pages 5-14). It lives in the X machine; the X side calls it directly,
    /// the Y side through the link. Every member takes a lock, so the X machine thread and the
    /// link thread can both call it; what a side must do is handed to that side as an event.
    /// </summary>
    /// <remarks>
    /// Side numbers: 0 is X, 1 is Y. "o" in the comments is the other side, as the manual swaps X
    /// and Y freely ("'X' and 'Y' may be interchanged to show the operation for either side", page 8).
    /// </remarks>
    internal sealed class CtcAdapterCore
    {
        private readonly object _lock = new object();
        private readonly SideState[] _sides = { new SideState(), new SideState() };
        private readonly ICtcEventSink?[] _sinks = new ICtcEventSink?[2];

        // Plugwired at installation (page 6): two bytes taken ahead from the writing channel.
        private readonly bool _highSpeed;

        // Events for the Y side while the adapter is offline to it (page 11). An offline unit
        // gates off its line drivers (GA22-6974-4 page 30), so it cannot ask the Y channel for
        // service; the adapter's latches keep the condition, and it is raised when the switch
        // goes back to ENBL.
        private readonly List<CtcEvent> _held = new List<CtcEvent>();

        // The I/O interface switch (true = ENBL) and the I/O INTF DSBLD indicator (page 11,
        // Figure 2).
        private bool _switchEnabled;
        private bool _offline;

        /// <summary>Create the adapter.</summary>
        /// <param name="highSpeed">True when plugwired for high-speed data mode (page 6).</param>
        /// <param name="switchEnabled">The I/O interface switch position at power on: true is ENBL.</param>
        public CtcAdapterCore(bool highSpeed, bool switchEnabled)
        {
            _highSpeed = highSpeed;
            _switchEnabled = switchEnabled;
        }

        /// <summary>Gets a value indicating whether the adapter is in extended mode (page 12: "When either or both inhibit compatibility latches are set").</summary>
        public bool Extended
        {
            get
            {
                lock (_lock)
                {
                    return IsExtended;
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether the I/O INTF DSBLD indicator is lit: the switch is at
        /// DSBL and the four conditions of page 11 were met together, so the adapter is offline to
        /// the Y side until the switch goes back to ENBL.
        /// </summary>
        public bool IndicatorLit
        {
            get
            {
                lock (_lock)
                {
                    return _offline;
                }
            }
        }

        private bool IsExtended => _sides[0].InhibitCompatibility || _sides[1].InhibitCompatibility;

        /// <summary>Say where a side's events go (null drops them: the side is not there).</summary>
        /// <param name="side">0 = X, 1 = Y.</param>
        /// <param name="sink">The sink.</param>
        public void SetSink(int side, ICtcEventSink? sink)
        {
            lock (_lock)
            {
                _sinks[side] = sink;
            }
        }

        /// <summary>
        /// Move the I/O interface switch (page 11, Figure 2). To DSBL: the adapter goes offline
        /// to the Y side as soon as the four conditions of page 11 hold on both sides at once
        /// (perhaps at once, perhaps later). To ENBL: the indicator goes out, the adapter is
        /// available to the Y side again ("ready status is a program function", Figure 2), and
        /// status held for the Y side while it was offline is raised.
        /// </summary>
        /// <param name="enabled">True for ENBL, false for DSBL.</param>
        public void SetInterfaceSwitch(bool enabled)
        {
            lock (_lock)
            {
                _switchEnabled = enabled;
                if (enabled && _offline)
                {
                    _offline = false;
                    int n = _held.Count;
                    for (int i = 0; i < n; i++)
                    {
                        Post(1, _held[i]);
                    }

                    _held.Clear();
                }

                EvaluateOffline();
            }
        }

        /// <summary>
        /// A side says whether its interface is in use: an operation or channel program running
        /// with the adapter, or status pending or stacked (page 11 conditions 1 to 3, seen from
        /// that side's channel).
        /// </summary>
        /// <param name="side">The side.</param>
        /// <param name="busy">True while in use.</param>
        /// <param name="handled">How many adapter events the side had carried out when it decided; a report older than the latest event sent to it does not count.</param>
        public void SetInterfaceBusy(int side, bool busy, int handled)
        {
            lock (_lock)
            {
                _sides[side].Probed = false;
                _sides[side].InterfaceBusy = busy;
                _sides[side].Handled = handled;
                EvaluateOffline();
            }
        }

        /// <summary>
        /// A new connection to the Y machine: the counts of events sent and carried out start from
        /// zero on both sides, and the Y side's interface counts as in use until it reports.
        /// </summary>
        /// <param name="side">The side.</param>
        public void SideConnected(int side)
        {
            lock (_lock)
            {
                _sides[side].Posted = 0;
                _sides[side].Handled = 0;
                _sides[side].InterfaceBusy = true;
            }
        }

        /// <summary>A side is gone (the link to the Y machine went): nothing of it is in use, and nothing sent to it is waiting.</summary>
        /// <param name="side">The side.</param>
        public void SideGone(int side)
        {
            lock (_lock)
            {
                _sides[side].InterfaceBusy = false;
                _sides[side].Probed = false;
                _sides[side].Handled = _sides[side].Posted;
                EvaluateOffline();
            }
        }

        /// <summary>
        /// Initial selection of a command from one side: decode it, compare it with the other
        /// side's command register, and answer with the initial status.
        /// </summary>
        /// <param name="side">The side issuing it.</param>
        /// <param name="command">The command byte.</param>
        /// <returns>The answer.</returns>
        public CtcSelectAnswer Select(int side, byte command)
        {
            lock (_lock)
            {
                SideState s = _sides[side];
                SideState o = _sides[1 - side];
                bool extended = IsExtended;
                CtcCommandKind kind = CtcCommand.Decode(command, extended);

                // Page 11: "An unavailable adapter does not respond to its address if selection is
                // attempted but always propagates select-out." Only the Y side is removed.
                if (side == 1)
                {
                    s.Probed = false;
                    if (_offline)
                    {
                        return CtcSelectAnswer.NoResponse(kind);
                    }
                }

                // Figure 3 note: "The response given to the channel when the adapter has an
                // outstanding control command (no Y sense command to an X control command) is
                // always 'busy', presented as initial status."
                if (s.Outstanding == CtcCommandKind.Control && s.HasOutstanding)
                {
                    return new CtcSelectAnswer(S370UnitStatus.Busy, kind, 0, 0);
                }

                if (extended && kind != CtcCommandKind.SenseAdapterState)
                {
                    // Page 8: "Any command (except test I/O or sense adapter state) issued by
                    // channel X makes the X side of the adapter ready. The not ready to ready
                    // transition causes a device-end interruption to channel Y."
                    if (s.NotReady)
                    {
                        s.NotReady = false;
                        s.NotReadyByHalt = false;
                        Post(1 - side, new CtcEvent(CtcEventKind.AddStatus, S370UnitStatus.DeviceEnd, 0));
                    }

                    // "While the X side is not ready, any command (other than sense adapter state)
                    // issued by channel Y is rejected with a unit check indicated in the initial
                    // status."
                    if (o.NotReady)
                    {
                        return new CtcSelectAnswer(S370UnitStatus.UnitCheck, kind, 0, 0);
                    }
                }

                if (extended && s.AttentionWaiting && kind == CtcCommandKind.WriteEndOfFile)
                {
                    // Page 5 item 3 (extended mode): "No operation with the adapter can be
                    // performed by channel Y until that attention interruption condition is
                    // recognized and cleared by channel Y"; the attention comes back as busy and
                    // attention (page 13, "Attention").
                    return BusyAttention(side, kind);
                }

                if (s.EndOfFile)
                {
                    // Page 10: a read with end-of-file set "is rejected with the unit exception bit
                    // presented in the initial status byte"; any other command resets the latch
                    // (Figure 3, Write EOF column: "Reset X EOF"). Not stackable, so the read
                    // resets it too.
                    s.EndOfFile = false;
                    if (kind == CtcCommandKind.Read || kind == CtcCommandKind.ReadBackward)
                    {
                        return new CtcSelectAnswer(S370UnitStatus.UnitException, kind, 0, 0);
                    }
                }

                switch (kind)
                {
                    case CtcCommandKind.NoOperation:
                    case CtcCommandKind.DisableCompatibility:
                    case CtcCommandKind.EnableCompatibility:
                        if (o.HasOutstanding)
                        {
                            return BusyAttention(side, kind);
                        }

                        // Page 10: the modified no-operation sets or resets this side's inhibit
                        // compatibility latch; otherwise as a no-operation: CE and DE.
                        if (kind == CtcCommandKind.DisableCompatibility)
                        {
                            s.InhibitCompatibility = true;
                        }
                        else if (kind == CtcCommandKind.EnableCompatibility)
                        {
                            s.InhibitCompatibility = false;
                        }

                        return new CtcSelectAnswer(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd, kind, 0, 0);

                    case CtcCommandKind.SenseAdapterState:
                        if (o.HasOutstanding)
                        {
                            return BusyAttention(side, kind);
                        }

                        // Page 9, "Significant Sense Bit Combinations": bit 1 intervention required
                        // (the other side not ready), bit 7 with it when a halt or selective reset
                        // made it so. Equipment and parity checks never happen here.
                        byte sense = 0;
                        if (o.NotReady)
                        {
                            sense = (byte)(0x40 | (o.NotReadyByHalt ? 0x01 : 0x00));
                        }

                        return new CtcSelectAnswer(S370UnitStatus.None, kind, sense, 0);

                    case CtcCommandKind.SenseCommandByte:
                        return SenseCommandByte(side, kind);

                    case CtcCommandKind.WriteEndOfFile:
                        if (!o.HasOutstanding)
                        {
                            // Page 10: sets the EOF latch in the other side; on this side it is a
                            // no-operation, CE and DE in the initial status. No attention (page 11).
                            o.EndOfFile = true;
                            return new CtcSelectAnswer(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd, kind, 0, 0);
                        }

                        if (o.Outstanding == CtcCommandKind.Read || o.Outstanding == CtcCommandKind.ReadBackward)
                        {
                            // "A pending read on channel Y receives channel end, device end, and unit
                            // exception ending status before any data has been transferred."
                            o.HasOutstanding = false;
                            CancelAttention(side);
                            Post(1 - side, new CtcEvent(CtcEventKind.EndOperation, S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitException, 0));
                            return new CtcSelectAnswer(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd, kind, 0, 0);
                        }

                        return BusyAttention(side, kind);

                    case CtcCommandKind.Read:
                    case CtcCommandKind.ReadBackward:
                        if (o.HasOutstanding && o.Outstanding == CtcCommandKind.Write)
                        {
                            return Match(side, command, kind);
                        }

                        return o.HasOutstanding ? BusyAttention(side, kind) : Outstanding(side, command, kind, S370UnitStatus.None);

                    case CtcCommandKind.Write:
                        if (o.HasOutstanding && (o.Outstanding == CtcCommandKind.Read || o.Outstanding == CtcCommandKind.ReadBackward))
                        {
                            return Match(side, command, kind);
                        }

                        return o.HasOutstanding ? BusyAttention(side, kind) : Outstanding(side, command, kind, S370UnitStatus.None);

                    case CtcCommandKind.Control:
                        // Page 8: "always an immediate command": channel end in the initial status,
                        // attention to the other side, device end when the other side senses it.
                        return o.HasOutstanding ? BusyAttention(side, kind) : Outstanding(side, command, kind, S370UnitStatus.ChannelEnd);

                    default:
                        throw new System.InvalidOperationException("Command kind " + kind + " not handled.");
                }
            }
        }

        /// <summary>
        /// TEST I/O from one side (page 10, "Test I/O", item 3): "If channel Y has previously
        /// issued a read, read backward, write or control that is still in the adapter, and an X
        /// test I/O command is issued, the adapter responds with attention status to channel X";
        /// page 13: "Any subsequent test I/O receives the attention status until a match". Only
        /// asked when the side holds no pending status; busy for its own outstanding control is
        /// the side's own <c>Busy</c>.
        /// </summary>
        /// <param name="side">The side issuing TEST I/O.</param>
        /// <returns>Attention, or none.</returns>
        public S370UnitStatus TestStatus(int side)
        {
            lock (_lock)
            {
                if (side == 1)
                {
                    _sides[1].Probed = false;
                    if (_offline)
                    {
                        return S370UnitStatus.None;
                    }
                }

                return _sides[1 - side].HasOutstanding ? S370UnitStatus.Attention : S370UnitStatus.None;
            }
        }

        /// <summary>
        /// The Y side's channel is about to select the adapter: is it there (page 11, online)?
        /// When it is, it stays online until that selection arrives, or Y next reports its
        /// interface (the switch takes the adapter offline only between Y's instructions, so
        /// Y's channel never selects an adapter that went away after it was found there).
        /// </summary>
        /// <returns>True when the adapter is online to the Y side.</returns>
        public bool ProbeY()
        {
            lock (_lock)
            {
                if (_offline)
                {
                    return false;
                }

                _sides[1].Probed = true;
                return true;
            }
        }

        /// <summary>The program of a side took the attention with this number (TEST I/O, an interruption, or START I/O with it as status).</summary>
        /// <param name="side">The side.</param>
        /// <param name="attention">The attention number.</param>
        public void AttentionTaken(int side, int attention)
        {
            lock (_lock)
            {
                SideState s = _sides[side];
                if (s.AttentionWaiting && s.AttentionNumber <= attention)
                {
                    s.AttentionWaiting = false;
                }
            }
        }

        /// <summary>The data transfer of a side has ended.</summary>
        /// <param name="side">The side.</param>
        public void TransferEnded(int side)
        {
            lock (_lock)
            {
                _sides[side].Transferring = false;
            }
        }

        /// <summary>
        /// HALT I/O or HALT DEVICE on one side: the interface disconnect of page 11.
        /// </summary>
        /// <param name="side">The halting side.</param>
        /// <param name="operationWaiting">True when this side has a read or write in progress with the adapter (it ends with CE, DE).</param>
        /// <returns>Status to add to the halting side's pending status.</returns>
        public S370UnitStatus Halt(int side, bool operationWaiting)
        {
            lock (_lock)
            {
                // Offline to Y: the adapter does not respond to Y's channel at all (page 11), so
                // a halt from Y reaches nothing.
                if (side == 1)
                {
                    _sides[1].Probed = false;
                    if (_offline)
                    {
                        return S370UnitStatus.None;
                    }
                }

                S370UnitStatus give = Disconnect(side, operationWaiting, true);
                EvaluateOffline();
                return give;
            }
        }

        /// <summary>
        /// A system reset of one side (page 11, "A system or selective reset is handled like an
        /// interface disconnect, except that no channel end or device end is sent to the issuing
        /// channel and the inhibit compatibility latch on the side of the system reset is reset").
        /// Also used when the link to the Y machine is gone; that mapping is our choice, the manual
        /// has no lost cable.
        /// </summary>
        /// <param name="side">The side reset.</param>
        public void Reset(int side)
        {
            lock (_lock)
            {
                // GA22-6974-4 page 23: a system reset reaches a control unit "in the online
                // mode"; offline to Y, a reset from Y's channel does not reach the adapter.
                if (side == 1 && _offline)
                {
                    return;
                }

                SideState o = _sides[1 - side];
                if (o.HasOutstanding && o.Outstanding == CtcCommandKind.Control)
                {
                    // Page 12, initial program loading: the reset pulse terminates "any other
                    // outstanding operation on the other side ... with ... device end sent to a
                    // control operation".
                    o.HasOutstanding = false;
                    Post(1 - side, new CtcEvent(CtcEventKind.AddStatus, S370UnitStatus.DeviceEnd, 0));
                }

                Disconnect(side, false, false);
                _sides[side].InhibitCompatibility = false;
                _sides[side].AttentionWaiting = false;

                // Page 11: the reset makes the side not ready "only if one inhibit compatibility
                // latch is still on".
                _sides[side].NotReady = IsExtended;
                _sides[side].NotReadyByHalt = false;
                EvaluateOffline();
            }
        }

        /// <summary>The interface disconnect (halt) or reset of one side.</summary>
        /// <param name="side">The side.</param>
        /// <param name="operationWaiting">True when its channel has an operation with the adapter.</param>
        /// <param name="halt">True for a halt (the halting channel gets status), false for a reset.</param>
        /// <returns>Status for the halting side.</returns>
        private S370UnitStatus Disconnect(int side, bool operationWaiting, bool halt)
        {
            SideState s = _sides[side];
            SideState o = _sides[1 - side];
            bool extended = IsExtended;
            S370UnitStatus give = S370UnitStatus.None;

            if (s.HasOutstanding && s.Outstanding == CtcCommandKind.Control)
            {
                // A control the other side has not sensed: the halt ends it. The manual says the
                // normal initial status is sent (page 13); its device end is given now so the
                // device is not busy for ever. Our reading.
                give |= S370UnitStatus.DeviceEnd;
            }

            s.HasOutstanding = false;
            bool otherWorking = o.Transferring || (o.HasOutstanding && o.Outstanding != CtcCommandKind.Control);
            s.Transferring = false;
            if (otherWorking)
            {
                // Page 11: "If the other channel is operating with the adapter, it receives channel
                // end, device end, and unit check" (unit check is not used in compatibility mode,
                // page 6 status byte table).
                o.HasOutstanding = false;
                o.Transferring = false;
                S370UnitStatus ending = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                if (extended)
                {
                    ending |= S370UnitStatus.UnitCheck;
                }

                Post(1 - side, new CtcEvent(CtcEventKind.EndOperation, ending, 0));
            }

            // Page 13: "A pending or stacked attention on one side of the adapter is reset by an
            // interface disconnect issued to either side". Page 10: the EOF condition is reset too.
            CancelAttention(side);
            CancelAttention(1 - side);
            s.EndOfFile = false;
            o.EndOfFile = false;

            if (extended)
            {
                // Page 5 item 4 and page 11: the halt "makes the adapter not ready"; sense bits 1
                // and 7 on the other side.
                s.NotReady = true;
                s.NotReadyByHalt = halt;
            }
            else if (halt && !operationWaiting && give == S370UnitStatus.None)
            {
                // Page 12, compatibility mode: "Channel end and device end bits are presented to
                // the halting channel even when the halt occurs before initial status time."
                give = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            return halt ? give : S370UnitStatus.None;
        }

        /// <summary>Sense command byte (page 9 and Figure 3, Sense Command Byte row).</summary>
        /// <param name="side">The side issuing it.</param>
        /// <param name="kind">The decoded kind.</param>
        /// <returns>The answer: accepted, with the other side's command byte as its data.</returns>
        private CtcSelectAnswer SenseCommandByte(int side, CtcCommandKind kind)
        {
            SideState o = _sides[1 - side];
            if (!o.HasOutstanding)
            {
                // "If the adapter is idle when the sense command is performed, the data byte
                // contains all zeros."
                return new CtcSelectAnswer(S370UnitStatus.None, kind, 0, 0);
            }

            byte data = o.Command;
            if (o.Outstanding == CtcCommandKind.Control)
            {
                // Page 8: the sense command byte frees the adapter; "At the termination of the
                // sense command-byte command from channel Y, a device end for channel X is
                // generated"; Figure 3: "Reset Attention. Device End Interruption to Y". The
                // device end is given now, at initial selection; the sense ends with channel end
                // and device end at once, so the order cannot be seen by either program.
                o.HasOutstanding = false;
                CancelAttention(side);
                Post(1 - side, new CtcEvent(CtcEventKind.AddStatus, S370UnitStatus.DeviceEnd, 0));
            }

            // A read or write outstanding: "Force Zero Initial Status; Y Command Byte to X", the
            // attention stays until a matching command comes.
            return new CtcSelectAnswer(S370UnitStatus.None, kind, data, 0);
        }

        /// <summary>
        /// A read, write or control that waits for the other side: kept in this side's command
        /// register, attention to the other side (page 11: "A start I/O (other than a sense, write
        /// EOF, or a no-operation on either side) generates an attention interruption on the
        /// opposite side if there was not an outstanding command already on the opposite side").
        /// </summary>
        /// <param name="side">The side.</param>
        /// <param name="command">The command byte.</param>
        /// <param name="kind">The decoded kind.</param>
        /// <param name="initial">The initial status (zero for a read or write, channel end for a control).</param>
        /// <returns>The answer.</returns>
        private CtcSelectAnswer Outstanding(int side, byte command, CtcCommandKind kind, S370UnitStatus initial)
        {
            SideState s = _sides[side];
            SideState o = _sides[1 - side];
            s.HasOutstanding = true;
            s.Outstanding = kind;
            s.Command = command;
            o.AttentionNumber++;
            o.AttentionWaiting = true;
            Post(1 - side, new CtcEvent(CtcEventKind.AddStatus, S370UnitStatus.Attention, o.AttentionNumber));
            return new CtcSelectAnswer(initial, kind, 0, 0);
        }

        /// <summary>
        /// A read meets a write: the data transfer starts. In extended mode an attention to this
        /// side that its program has not taken yet is given now instead, as busy and attention,
        /// and the command must be issued again (page 11 item 2).
        /// </summary>
        /// <param name="side">The side issuing the matching command.</param>
        /// <param name="command">The command byte.</param>
        /// <param name="kind">The decoded kind.</param>
        /// <returns>The answer.</returns>
        private CtcSelectAnswer Match(int side, byte command, CtcCommandKind kind)
        {
            SideState s = _sides[side];
            SideState o = _sides[1 - side];
            if (IsExtended && s.AttentionWaiting)
            {
                s.AttentionWaiting = false;
                return new CtcSelectAnswer(S370UnitStatus.Busy | S370UnitStatus.Attention, kind, 0, s.AttentionNumber);
            }

            // Compatibility mode: "the attention interruption is not presented but is reset because
            // of the matched commands, and the operation proceeds" (page 11 item 1).
            CancelAttention(side);
            o.HasOutstanding = false;
            s.Command = command;
            s.Transferring = true;
            o.Transferring = true;
            bool thisWrites = kind == CtcCommandKind.Write;
            int speed = _highSpeed ? CtcEvent.StartHighSpeed : 0;
            Post(1 - side, new CtcEvent(CtcEventKind.StartTransfer, S370UnitStatus.None, speed | (thisWrites ? 0 : CtcEvent.StartWriter)));
            Post(side, new CtcEvent(CtcEventKind.StartTransfer, S370UnitStatus.None, speed | (thisWrites ? CtcEvent.StartWriter : 0)));
            return new CtcSelectAnswer(S370UnitStatus.None, kind, 0, 0);
        }

        /// <summary>
        /// Busy and attention: the other side has a command this one does not match (Figure 3).
        /// The attention counts as given to this side's program ("the X read command clears
        /// attention as an interrupting condition", page 9).
        /// </summary>
        /// <param name="side">The side.</param>
        /// <param name="kind">The decoded kind.</param>
        /// <returns>The answer.</returns>
        private CtcSelectAnswer BusyAttention(int side, CtcCommandKind kind)
        {
            SideState s = _sides[side];
            int presented = s.AttentionWaiting ? s.AttentionNumber : 0;
            s.AttentionWaiting = false;
            return new CtcSelectAnswer(S370UnitStatus.Busy | S370UnitStatus.Attention, kind, 0, presented);
        }

        /// <summary>Withdraw an attention to this side that its program has not taken yet.</summary>
        /// <param name="side">The side.</param>
        private void CancelAttention(int side)
        {
            SideState s = _sides[side];
            if (!s.AttentionWaiting)
            {
                return;
            }

            s.AttentionWaiting = false;
            Post(side, new CtcEvent(CtcEventKind.CancelAttention, S370UnitStatus.None, s.AttentionNumber));
        }

        /// <summary>
        /// Page 11: the indicator lights, and the adapter goes offline to the Y side, when the
        /// switch is at DSBL and on both sides at the same time: 1. neither interface is
        /// operating with a channel; 2. neither interface is chaining commands; 3. neither has
        /// pending or stacked status; 4. neither side has a control command outstanding. 1 to 3
        /// are what each side reports (<see cref="SetInterfaceBusy"/>); 1 and 4 are also the
        /// adapter's own command registers and transfers. Figure 2: offline, "The adapter is not
        /// ready": the Y side is made not ready, which counts in extended mode only (page 12:
        /// compatibility mode forces the ready latches on).
        /// </summary>
        private void EvaluateOffline()
        {
            if (_switchEnabled || _offline)
            {
                return;
            }

            SideState x = _sides[0];
            SideState y = _sides[1];
            // A side's report counts only once it has carried out every event the adapter sent it
            // (status the adapter gave it may still be on its way); an attention the program has
            // not taken is pending status the adapter itself holds.
            if (x.InterfaceBusy || y.InterfaceBusy || y.Probed || x.Handled != x.Posted || y.Handled != y.Posted
                || x.HasOutstanding || y.HasOutstanding || x.Transferring || y.Transferring
                || x.AttentionWaiting || y.AttentionWaiting)
            {
                return;
            }

            _offline = true;
            y.NotReady = IsExtended;
            y.NotReadyByHalt = false;
        }

        /// <summary>Hand an event to a side; held while the adapter is offline to the Y side.</summary>
        /// <param name="side">The side.</param>
        /// <param name="e">The event.</param>
        private void Post(int side, in CtcEvent e)
        {
            if (side == 1 && _offline)
            {
                Hold(e);
                return;
            }

            ICtcEventSink? sink = _sinks[side];
            if (sink != null && sink.Post(e))
            {
                _sides[side].Posted++;
            }
        }

        /// <summary>
        /// Keep an event for the Y side until the switch goes back to ENBL. A withdrawn attention
        /// is taken out of the held status instead of being kept, so it never reaches Y.
        /// </summary>
        /// <param name="e">The event.</param>
        private void Hold(in CtcEvent e)
        {
            if (e.Kind != CtcEventKind.CancelAttention)
            {
                _held.Add(e);
                return;
            }

            for (int i = _held.Count - 1; i >= 0; i--)
            {
                CtcEvent h = _held[i];
                if (h.Kind == CtcEventKind.AddStatus && (h.Status & S370UnitStatus.Attention) != 0 && h.Value <= e.Value)
                {
                    S370UnitStatus left = h.Status & ~S370UnitStatus.Attention;
                    if (left == S370UnitStatus.None)
                    {
                        _held.RemoveAt(i);
                    }
                    else
                    {
                        _held[i] = new CtcEvent(CtcEventKind.AddStatus, left, 0);
                    }
                }
            }
        }

        /// <summary>The adapter's state for one side.</summary>
        private sealed class SideState
        {
            /// <summary>Gets or sets a value indicating whether the command register holds a read, write or control waiting for the other side.</summary>
            public bool HasOutstanding { get; set; }

            /// <summary>Gets or sets the kind of that command.</summary>
            public CtcCommandKind Outstanding { get; set; }

            /// <summary>Gets or sets the command register (page 6: "The adapter also has two command registers").</summary>
            public byte Command { get; set; }

            /// <summary>Gets or sets a value indicating whether a read and write of this side are moving data.</summary>
            public bool Transferring { get; set; }

            /// <summary>Gets or sets the EOF latch: the other side gave write end-of-file.</summary>
            public bool EndOfFile { get; set; }

            /// <summary>Gets or sets this side's inhibit compatibility latch.</summary>
            public bool InhibitCompatibility { get; set; }

            /// <summary>Gets or sets a value indicating whether this side is not ready (extended mode).</summary>
            public bool NotReady { get; set; }

            /// <summary>Gets or sets a value indicating whether a halt (not a system reset) made it not ready: sense bit 7 on the other side.</summary>
            public bool NotReadyByHalt { get; set; }

            /// <summary>Gets or sets a value indicating whether an attention to this side waits for its program.</summary>
            public bool AttentionWaiting { get; set; }

            /// <summary>Gets or sets the number of the latest attention to this side.</summary>
            public int AttentionNumber { get; set; }

            /// <summary>Gets or sets a value indicating whether this side's interface is in use (page 11 conditions 1 to 3, as the side reports them).</summary>
            public bool InterfaceBusy { get; set; }

            /// <summary>Gets or sets how many events the adapter has sent to this side.</summary>
            public int Posted { get; set; }

            /// <summary>Gets or sets how many of them the side had carried out at its last report.</summary>
            public int Handled { get; set; }

            /// <summary>Gets or sets a value indicating whether the side's channel found the adapter online and is about to select it (<see cref="ProbeY"/>).</summary>
            public bool Probed { get; set; }
        }
    }
}
