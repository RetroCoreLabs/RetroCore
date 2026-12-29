//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// A peripheral that speaks the real CBM serial (IEC) protocol over the
    /// CLK / DATA / ATN lines — the same byte-level handshake the C64 KERNAL
    /// bit-bangs on CIA2. Concrete devices (the HLE disk drive, the printer)
    /// extend this and implement the command / data hooks; the bit-level
    /// handshake, the EOI timeout and the TALK turnaround live here.
    /// </summary>
    /// <remarks>
    /// Protocol per Jim Butterfield, "How the VIC/64 Serial Bus Works"
    /// (Compute! 1983) and the "IEC disected" timing table (J. Derogee, 2008):
    ///  - lines are wired-OR, active-low (asserted = pulled to 0V = "true").
    ///  - bytes are sent LSB first; a bit is valid on the CLK rising edge (release).
    ///  - the listener detects EOI as a >200µs gap before the talker re-asserts CLK
    ///    after the listener signalled ready-for-data, and acknowledges by pulsing
    ///    DATA true.
    ///  - after a TALK command the bus "turns around" so the device becomes talker.
    ///
    /// This is real-hardware wiring, not a KERNAL trap: the device only ever reads
    /// and drives the bus lines, so it interoperates with the genuine KERNAL ROM
    /// (which implements the identical handshake) bit-for-bit. The device is
    /// clocked (<see cref="IECDevice.Tick"/>) so it can time the EOI window and
    /// pace the bits it sends.
    /// </remarks>
    public abstract class IecSerialDevice : IECDevice
    {
        // Timing (in machine-clock ticks; ≈ 1 tick per µs at ~1 MHz). Values from the
        // Butterfield/Derogee IEC timing table + the 1541 ROM / Meatloaf transmitIECByte.
        private const int EoiTimeoutTicks = 250;  // listener: no CLK within ~250µs (TYE) ⇒ EOI
        private const int EoiAckHoldTicks = 80;   // listener: hold DATA for the EOI ack (TEI ≥60-80µs)

        // Talker data-phase bit cell: set DATA while CLK is low (setup), then release
        // CLK so the listener samples the valid bit. A C64 KERNAL listener needs the
        // valid (CLK-high) window held ≥60µs (Meatloaf: "60µs insufficient for some
        // games"), so use 70µs (Tv); the CLK-low setup is ~80µs (Ts).
        private const int TalkerSetupHoldTicks = 80;  // Ts: CLK low, data setup
        private const int TalkerValidHoldTicks = 70;  // Tv: CLK high, data valid (≥60µs for a C64 listener)

        // How long CLOCK stays pulled when the device becomes the talker, before it is ready with the
        // first byte. Counted in the 1541-II ROM 251968-03 from the write that pulls CLOCK ($E9B3,
        // called from $E8F4) to the write that lets it go ($E9BC, called from $E91F), for a file that
        // is ready to be read: 138 processor cycles at 1 MHz. A controller that looks at the line only
        // now and then must still see it; with 80 the bustakeover program of the C64 test collection
        // missed it and waited for ever.
        private const int TurnaroundHoldTicks = 138;

        // How long DATA stays pulled as the answer to a LISTEN or TALK address of another
        // device before this device lets go of the bus. Counted in the 1541-II ROM 251968-03
        // from the write that pulls DATA after the eighth bit ($E9AA, called from $EA28) to
        // the write that lets go ($E8FF) on the path of an address that is not the drive's:
        // 52 processor cycles at 1 MHz.
        private const int OtherAddressAckHoldTicks = 52;

        private Phase _phase = Phase.Idle;
        private bool _atnPrev;

        // Addressing state (updated by command bytes under ATN).
        private bool _listening;     // we are the addressed listener
        private bool _talking;       // we are the addressed talker (after turnaround)
        private bool _commandMode;   // ATN asserted ⇒ incoming bytes are commands

        // Byte transfer working state.
        private int _bitCount;
        private byte _shift;
        private bool _eoi;
        private int _timer;
        private bool _rfdArmed;   // listener: CLK seen low ⇒ a CLK release now means "ready to send"

        // Talker's current byte.
        private byte _txByte;
        private bool _txEoi;
        private bool _txHasByte;

        /// <summary>Construct a serial peripheral at the given IEC address.</summary>
        /// <param name="deviceNumber">IEC bus address (4-30).</param>
        protected IecSerialDevice(int deviceNumber) : base(deviceNumber)
        {
        }

        /// <inheritdoc/>
        public override bool NeedsClock => true;

        /// <inheritdoc/>
        public override long ClocksUntilWork()
        {
            int limit = TimedClocks();
            return limit == 0 ? IWakeableDevice.NoWorkUntilWoken : Math.Max(0, limit - _timer - 1);
        }

        /// <inheritdoc/>
        public override void SkipClocks(long clocks)
        {
            if (TimedClocks() != 0)
            {
                _timer += (int)clocks;
            }
        }

        // The clocks Tick waits in the phase the device is in, or 0 when it waits for a line.
        private int TimedClocks()
        {
            switch (_phase)
            {
                case Phase.RxWaitClk: return _commandMode ? 0 : EoiTimeoutTicks;
                case Phase.RxEoiAck: return EoiAckHoldTicks;
                case Phase.RxAckThenLeave: return OtherAddressAckHoldTicks;
                case Phase.TxBitHold: return TalkerValidHoldTicks;
                case Phase.TxBitHigh: return TalkerSetupHoldTicks;
                case Phase.TxStart: return TurnaroundHoldTicks;
                case Phase.TxClkBeat: return TalkerSetupHoldTicks;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            base.Reset();
            _phase = Phase.Idle;
            _listening = false;
            _talking = false;
            _commandMode = false;
            _atnPrev = false;
            _txHasByte = false;
            _rfdArmed = false;
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            // Time-based transitions (EOI detection while listening, bit pacing
            // while talking, EOI-ack hold).
            switch (_phase)
            {
                case Phase.RxWaitClk:
                    // EOI only happens during a DATA transfer (ATN released). Under ATN
                    // the controller is sending command bytes which are never EOI, so a
                    // slow gap before the next CLK must NOT be mistaken for EOI — doing
                    // so would falsely pulse DATA and desync the command handshake (this
                    // broke the C64 LOAD's OPEN→TALK handover).
                    if (!_commandMode && ++_timer >= EoiTimeoutTicks)
                    {
                        // ~250µs elapsed with no CLK ⇒ talker is signalling EOI (TYE).
                        _eoi = true;
                        Assert(IECLine.Data); // EOI acknowledge pulse
                        _timer = 0;
                        _phase = Phase.RxEoiAck;
                    }
                    break;

                case Phase.RxEoiAck:
                    if (++_timer >= EoiAckHoldTicks)
                    {
                        Release(IECLine.Data);
                        _phase = Phase.RxWaitClkAfterEoi;
                    }
                    break;

                case Phase.RxAckThenLeave:
                    if (++_timer >= OtherAddressAckHoldTicks)
                    {
                        Release(IECLine.Data);
                        Release(IECLine.Clk);
                        _phase = Phase.Idle;
                    }
                    break;

                case Phase.TxBitHold:
                    // CLK released (data valid) hold — Tv; the listener samples here.
                    if (++_timer >= TalkerValidHoldTicks)
                    {
                        AdvanceTalkerBit();
                    }
                    break;

                case Phase.TxBitHigh:
                    // CLK asserted (between bits) hold — Ts setup before the next bit.
                    if (++_timer >= TalkerSetupHoldTicks)
                    {
                        SetTalkerBit();
                    }
                    break;

                case Phase.TxStart:
                    // Hold CLK true (asserted) for a "talker rest" beat after the
                    // turnaround, THEN begin sending. The beat must be long enough that
                    // a coarse-polling controller — the real C64 KERNAL only samples
                    // CIA2 between instructions — observes the talker handover (CLK low)
                    // before we release CLK for the first bit. Without it the KERNAL
                    // misses the brief CLK pulse and deadlocks holding DATA.
                    if (++_timer >= TurnaroundHoldTicks)
                    {
                        BeginTalkByte();
                    }
                    break;

                case Phase.TxClkBeat:
                    // Hold CLK true briefly (the "not EOI" signal) before bit 0 — Ts.
                    if (++_timer >= TalkerSetupHoldTicks)
                    {
                        BeginTalkerBits();
                    }
                    break;
            }
        }

        private void StartClkBeat()
        {
            Assert(IECLine.Clk);
            _timer = 0;
            _phase = Phase.TxClkBeat;
        }

        // ── Command / data hooks for concrete devices ──

        /// <summary>A command byte was received under ATN — update addressing here.</summary>
        /// <param name="command">The decoded command.</param>
        protected abstract void OnCommand(IECCommandInfo command);

        /// <summary>A data byte was received as the addressed listener (ATN released).</summary>
        /// <param name="data">The data byte.</param>
        /// <param name="eoi">True when this is the last byte of the transfer.</param>
        protected abstract void OnDataReceived(byte data, bool eoi);

        /// <summary>Provide the next byte to send as the addressed talker.</summary>
        /// <param name="data">The byte to send.</param>
        /// <param name="eoi">Set true when this is the last byte (signals EOI).</param>
        /// <returns>True when a byte is available; false to end the talk (release the bus).</returns>
        protected abstract bool OnTalkByte(out byte data, out bool eoi);

        /// <summary>
        /// Takes back the byte the last <see cref="OnTalkByte"/> gave: the controller called with
        /// ATN before it had taken it, so the channel must give the same byte at the next TALK.
        /// Called before the command bytes come. A device whose bytes cannot be asked for again
        /// leaves this empty.
        /// </summary>
        /// <remarks>
        /// BASIC's GET# reads one byte and sends UNTALK. This device has its next byte ready as
        /// soon as the one before is acknowledged, so without this every second byte of a file
        /// read with GET# was lost (measured 2026-12-29 on the C128: 11708 of 23414 bytes).
        /// </remarks>
        protected virtual void OnTalkByteNotTaken()
        {
        }

        // ── Addressing helpers used by OnCommand implementations ──

        /// <summary>
        /// Mark this device as the addressed listener (after LISTEN to our number). It is no
        /// longer the talker: a device is never both.
        /// </summary>
        /// <remarks>
        /// A computer that gave up on a device it told to send (a file that is not there:
        /// the device sends nothing) may go on with a LISTEN without an UNTALK first. While
        /// the device still counted as the talker it turned the bus round at the end of the
        /// next command instead of taking the bytes, so every later LOAD failed (measured
        /// 2026-12-27 on the C64 and the C128 with the built-in drive).
        /// </remarks>
        protected void BecomeListener()
        {
            _listening = true;
            _talking = false;
        }

        /// <summary>
        /// Mark this device as the addressed talker (after TALK to our number). It is no
        /// longer a listener: a device is never both.
        /// </summary>
        protected void BecomeTalker()
        {
            _talking = true;
            _listening = false;
        }

        /// <summary>Stop listening (UNLISTEN, or LISTEN to another device).</summary>
        protected void StopListening() => _listening = false;

        /// <summary>Stop talking (UNTALK, or TALK to another device).</summary>
        protected void StopTalking() => _talking = false;

        // ── Bus-edge driven state machine ──

        /// <inheritdoc/>
        protected override void OnBusChanged(IECLine busState)
        {
            // A bus RESET drops the device back to power-on state.
            if ((busState & IECLine.Reset) != 0)
            {
                Reset();
                return;
            }

            bool atn = (busState & IECLine.Atn) != 0;

            // ATN edges override everything.
            if (atn && !_atnPrev)
            {
                bool heldClock = (OutputLines & IECLine.Clk) != 0;
                EnterCommandMode();
                if (heldClock)
                {
                    // The bus still shows the CLK this device just let go of, which would pass for the
                    // controller's. Letting go makes the bus call again with the real level.
                    _atnPrev = true;
                    return;
                }
            }
            else if (!atn && _atnPrev)
            {
                LeaveCommandMode();
            }
            _atnPrev = atn;

            Step();
        }

        private void EnterCommandMode()
        {
            // Acknowledge ATN: pull DATA true and prepare to receive command bytes.
            // A device that was talking lets go of CLK: the controller drives it from here on. A
            // program may close a file at any byte, and the device can be holding CLK for the next one.
            // A byte is taken only when its frame is acknowledged, and then the next one is in its place.
            if (_txHasByte)
            {
                _txHasByte = false;
                OnTalkByteNotTaken();
            }
            _commandMode = true;
            Release(IECLine.Clk);
            Assert(IECLine.Data);
            StartReceive();
        }

        private void LeaveCommandMode()
        {
            _commandMode = false;
            if (_talking)
            {
                // Bus turnaround: the controller has released ATN and is now the
                // listener (holding DATA). We become the talker.
                _phase = Phase.TurnaroundWaitClk;
            }
            else if (_listening)
            {
                // Keep listening — the controller now sends data with ATN high.
                StartReceive();
            }
            else
            {
                // Not addressed: drop off the bus.
                Release(IECLine.Data);
                Release(IECLine.Clk);
                _phase = Phase.Idle;
            }
        }

        private void StartReceive()
        {
            Assert(IECLine.Data); // hold DATA true ("I'm here / not ready")
            _phase = Phase.RxWaitReady;
            _bitCount = 0;
            _shift = 0;
            _eoi = false;
            _rfdArmed = false;    // must observe CLK held low before honouring a CLK release
        }

        // Level-based evaluation, re-run on every bus edge.
        private void Step()
        {
            bool clk = Reads(IECLine.Clk);
            bool data = Reads(IECLine.Data);

            switch (_phase)
            {
                case Phase.RxWaitReady:
                    // "Ready to send" = the talker RELEASES CLK — but only after it has
                    // first HELD CLK low (the ATN setup, ~1 ms, and the gap between
                    // bytes). At a fresh ATN the controller may momentarily have CLK
                    // high before it asserts that setup low; if we treated that initial
                    // high as "ready to send" we would drop our ATN-ack DATA early and
                    // the talker would hang forever waiting for ready-for-data (the C64
                    // LOAD's OPEN→TALK hang). So arm on CLK low, release DATA on the
                    // following CLK high.
                    if (clk)
                    {
                        _rfdArmed = true;
                    }
                    else if (_rfdArmed)
                    {
                        Release(IECLine.Data); // ready for data
                        _timer = 0;
                        _phase = Phase.RxWaitClk;
                    }
                    break;

                case Phase.RxWaitClk:
                    // Wait for the talker to re-assert CLK (or Tick declares EOI).
                    if (clk)
                    {
                        _bitCount = 0;
                        _shift = 0;
                        _phase = Phase.RxBitWaitRelease;
                    }
                    break;

                case Phase.RxWaitClkAfterEoi:
                    if (clk)
                    {
                        _bitCount = 0;
                        _shift = 0;
                        _phase = Phase.RxBitWaitRelease;
                    }
                    break;

                case Phase.RxBitWaitRelease:
                    // Bit is valid when CLK is released (rising edge).
                    if (!clk)
                    {
                        // DATA asserted (low) = logical 0, released (high) = logical 1.
                        if (!data)
                        {
                            _shift |= (byte)(1 << _bitCount);
                        }
                        _bitCount++;
                        _phase = _bitCount >= 8 ? Phase.RxFrameAck : Phase.RxBitWaitAssert;
                    }
                    break;

                case Phase.RxBitWaitAssert:
                    if (clk)
                    {
                        _phase = Phase.RxBitWaitRelease;
                    }
                    break;

                case Phase.RxFrameAck:
                    // After the 8th bit the talker re-asserts CLK; we acknowledge by
                    // pulling DATA true, then deliver the byte.
                    if (clk)
                    {
                        Assert(IECLine.Data);
                        DeliverByte();
                        if (_commandMode && IsAddressOfAnotherDevice(_shift))
                        {
                            // The controller called another device: answer this byte like
                            // every device does, then let go of the bus and stay out until
                            // ATN ends, so the controller sees an empty number as empty
                            // (see IsAddressOfAnotherDevice; Tick ends the answer).
                            _timer = 0;
                            _phase = Phase.RxAckThenLeave;
                        }
                        else if (_eoi)
                        {
                            _phase = Phase.Idle;
                        }
                        else
                        {
                            _phase = Phase.RxWaitReady; // ready for the next byte
                        }
                    }
                    break;

                case Phase.TurnaroundWaitClk:
                    // Controller released CLK; we take it (become talker) and hold
                    // it true for a rest beat before sending (see Tick: TxStart).
                    if (!clk)
                    {
                        Release(IECLine.Data);
                        Assert(IECLine.Clk);
                        _timer = 0;
                        _phase = Phase.TxStart;
                    }
                    break;

                case Phase.TxWaitDataReady:
                    // We released CLK; wait for the listener to release DATA.
                    if (!data)
                    {
                        if (_txEoi)
                        {
                            _phase = Phase.TxEoiWaitAck;
                        }
                        else
                        {
                            StartClkBeat();
                        }
                    }
                    break;

                case Phase.TxEoiWaitAck:
                    // Listener pulses DATA true to acknowledge the EOI.
                    if (data)
                    {
                        _phase = Phase.TxEoiWaitAckEnd;
                    }
                    break;

                case Phase.TxEoiWaitAckEnd:
                    if (!data)
                    {
                        StartClkBeat();
                    }
                    break;

                case Phase.TxFrameWaitAck:
                    // Listener pulls DATA true to acknowledge the frame.
                    if (data)
                    {
                        BeginTalkByte();
                    }
                    break;
            }
        }

        /// <summary>
        /// Says whether a byte sent under ATN is a LISTEN or TALK address of another device.
        /// </summary>
        /// <remarks>
        /// Every device on the bus takes the first byte under ATN. A device that is not the
        /// one called then lets go of DATA and CLOCK and waits for ATN to end; it does not
        /// answer the bytes that follow. That is how the controller finds a number empty: its
        /// next byte gets no answer on DATA ("device not present"). Read from the 1541-II ROM
        /// 251968-03, ATN service at $E884-$E907: the byte is compared with $3F (unlisten),
        /// $5F (untalk), the drive's own talk address ($78) and listen address ($77); any other
        /// byte whose bits 5 and 6 are not both set goes to $E8FD, which writes $10 to $1800
        /// (DATA and CLOCK let go, no automatic answer to ATN) and loops at $E902 until ATN
        /// is gone. Before this rule the device answered every byte under ATN, so a call to a
        /// number with no device looked answered (measured 2026-12-26 on the C128: status 0
        /// for device 12, and GEOS 128 waiting for ever on a drive that was not there).
        /// </remarks>
        /// <param name="commandByte">The byte received under ATN.</param>
        /// <returns>True when the byte calls another device.</returns>
        private bool IsAddressOfAnotherDevice(byte commandByte)
        {
            const byte Unlisten = 0x3F;
            const byte Untalk = 0x5F;
            const byte SecondaryBits = 0x60;
            const byte DeviceBits = 0x1F;
            if (commandByte == Unlisten || commandByte == Untalk)
            {
                return false;
            }
            if ((commandByte & SecondaryBits) == SecondaryBits)
            {
                return false;   // a secondary address ($60-$7F, $E0-$FF)
            }
            return (commandByte & DeviceBits) != DeviceNumber;
        }

        private void DeliverByte()
        {
            if (_commandMode)
            {
                OnCommand(IECCommandInfo.Decode(_shift));
            }
            else
            {
                OnDataReceived(_shift, _eoi);
            }
        }

        // ── Talker ──

        private void BeginTalkByte()
        {
            _txHasByte = OnTalkByte(out _txByte, out _txEoi);
            if (!_txHasByte)
            {
                // Nothing to send (e.g. file not found): release the bus.
                Release(IECLine.Clk);
                Release(IECLine.Data);
                _phase = Phase.Idle;
                return;
            }

            // Step 1: signal "ready to send" by releasing CLK.
            Release(IECLine.Clk);
            _phase = Phase.TxWaitDataReady;
        }

        private void BeginTalkerBits()
        {
            // CLK is already asserted (the "not EOI" beat). Emit bit 0.
            _bitCount = 0;
            SetTalkerBit();
        }

        // Drive the current bit and release CLK (data-ready), then hold.
        private void SetTalkerBit()
        {
            bool bit = (_txByte & (1 << _bitCount)) != 0;
            if (bit)
            {
                Release(IECLine.Data); // logical 1 = DATA high
            }
            else
            {
                Assert(IECLine.Data);  // logical 0 = DATA low
            }
            Release(IECLine.Clk);      // data valid on CLK rising edge
            _timer = 0;
            _phase = Phase.TxBitHold;
        }

        private void AdvanceTalkerBit()
        {
            Assert(IECLine.Clk);   // end the bit (CLK true)
            Release(IECLine.Data);
            _bitCount++;
            if (_bitCount >= 8)
            {
                _phase = Phase.TxFrameWaitAck; // holds CLK true awaiting the ack
            }
            else
            {
                _timer = 0;
                _phase = Phase.TxBitHigh;      // hold CLK true before the next bit
            }
        }

        private enum Phase
        {
            Idle,

            // Listener (receive).
            RxWaitReady,
            RxWaitClk,
            RxWaitClkAfterEoi,
            RxEoiAck,
            RxBitWaitRelease,
            RxBitWaitAssert,
            RxFrameAck,
            RxAckThenLeave,   // answered the address of another device; lets go after a hold

            // Turnaround.
            TurnaroundWaitClk,
            TxStart,

            // Talker (send).
            TxWaitDataReady,
            TxEoiWaitAck,
            TxEoiWaitAckEnd,
            TxClkBeat,
            TxBitHold,
            TxBitHigh,
            TxFrameWaitAck
        }
    }
}
