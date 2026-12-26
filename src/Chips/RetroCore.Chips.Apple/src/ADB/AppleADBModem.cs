//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Apple.ADB
{
    /// <summary>
    /// Active-low IRQ output delegate for the ADB Modem's PB3 line.
    /// </summary>
    /// <param name="asserted">True when the modem asserts IRQ (PB3 pulled low).</param>
    public delegate void AppleADBModemIrqChanged(bool asserted);

    /// <summary>
    /// One byte ready for VIA1's shift register, sourced by the modem.
    /// </summary>
    /// <param name="data">The byte to inject into VIA1's SR.</param>
    public delegate void AppleADBModemDataToHost(byte data);

    /// <summary>
    /// Apple ADB Modem — part number 342S0440-B (PIC1654S running modem firmware).
    /// </summary>
    /// <remarks>
    /// <para>This is the OLDER ADB controller, used by:
    /// <list type="bullet">
    ///   <item><description>Macintosh II, IIx, IIcx, IIci, IIfx</description></item>
    ///   <item><description>Macintosh SE, SE/30, Classic, Portable</description></item>
    /// </list>
    /// Later machines (IIsi, LC, Quadra, PowerBook 1xx) replaced it with the
    /// CUDA controller — see <see cref="ADBModem"/>.</para>
    ///
    /// <para><b>Real-hardware interface</b> (per the reference ADB-modem device model):
    /// <list type="bullet">
    ///   <item><description>Pin 27 RA0 ← VIA1 PB4 — newaction bit 0</description></item>
    ///   <item><description>Pin 28 RA1 ← VIA1 PB5 — newaction bit 1</description></item>
    ///   <item><description>Pin  3 RTCC ← ADB line</description></item>
    ///   <item><description>Pin  2 RA3  ← ADB line input</description></item>
    ///   <item><description>Pin  1 RA2  → ADB out (inverted, open-drain)</description></item>
    ///   <item><description>Pin 13 RB2  → VIA1 CB1 (serial shift clock to VIA1)</description></item>
    ///   <item><description>Pin 14 RB3  → VIA1 CB2 (serial shift data, bidirectional)</description></item>
    ///   <item><description>Pin 16 RB4  → VIA1 PB3 (IRQ, active low)</description></item>
    /// </list>
    /// </para>
    ///
    /// <para><b>Newaction protocol</b> (host-driven via VIA1 PB4-PB5):
    /// <list type="bullet">
    ///   <item><description><c>0x00</c> — IDLE / wait state</description></item>
    ///   <item><description><c>0x01</c> — CMD: host will send command + LISTEN payload via VIA SR</description></item>
    ///   <item><description><c>0x02</c> — EVEN: even-byte transfer phase (mid-transaction)</description></item>
    ///   <item><description><c>0x03</c> — SYNC: end of transaction / abort</description></item>
    /// </list>
    /// Exact semantics are derived from the firmware ROM
    /// (<c>342s0440-b.bin</c>) and Tashtari's reverse-engineering
    /// project <c>macseadb88</c> (https://github.com/lampmerchant/macseadb88).</para>
    ///
    /// <para><b>This implementation is HLE</b> — we skip the PIC1654S
    /// microcontroller emulation and synthesise the observable behaviour
    /// (newaction → shift register exchange → IRQ pulse). Bytes flow:
    /// <list type="number">
    ///   <item><description>Host transitions PB4-5 to <c>0x01</c> → modem listens for command byte from VIA1 SR</description></item>
    ///   <item><description>Host writes command byte to VIA1 SR → <c>OnShiftOutput</c> event delivers it to us</description></item>
    ///   <item><description>We decode address+command: TALK reg → query <see cref="ADBBus"/>; LISTEN reg → accept payload bytes; FLUSH/RESET → bus admin</description></item>
    ///   <item><description>For TALK with a response: push response bytes back into VIA1 SR via <see cref="OnDataToHost"/>, pulse PB3 IRQ via <see cref="OnIrqChanged"/></description></item>
    /// </list>
    /// </para>
    ///
    /// <para><b>STATUS:</b> Initial scaffold — implements the data path
    /// from <c>SetViaState</c> + <c>OnByteFromHost</c>, but the actual ADB
    /// device polling logic is still skeletal. Expect iterative refinement
    /// as we observe Mac IIci ROM behaviour against this implementation.</para>
    /// </remarks>
    // Cli chip-browser decoration (retrocore-chip-cli-decoration skill): [Chip] identity only.
    // NO [ChipRegisterMap] — the modem PIC has no bus-mapped registers; the host talks to it bit-
    // serially through VIA1 (newaction on PB4-5 + the CB1/CB2 shift register), so there is no
    // memory-mapped register layout to decode. chip.ports correctly reports "no register map".
    [Chip(0,
        Name = "Apple ADB Modem",
        Description = "PIC1654S running 342S0440-B firmware — ADB bus controller for Mac II, IIcx, IIci, IIfx, SE, Classic, Portable. Bridges VIA1 newaction (PB4-5) + shift register (CB1/CB2) to the ADB serial bus.",
        Manufacturer = "Apple",
        PartNumber = "342S0440-B",
        Year = 1987)]
    public class AppleADBModem : ChipBase
    {
        #region Constants

        // Newaction values written to VIA1 PB4-PB5 by the host.
        // These are 2-bit codes that signal the modem about transaction phase.
        // Values per the reference adbmodem firmware analysis + lampmerchant docs.
        /// <summary>
        /// ADB transceiver state reported on VIA1 PB4-7 before ADB init (reference
        /// <c>ADB_STATE_NOTINIT</c>). Shifted left 4 -&gt; 0x40 (PB6), part of the IIci POST
        /// classifier signature. See <see cref="TransceiverState"/>.
        /// </summary>
        public const byte AdbStateNotInit = 4;

        const byte NewactionIdle = 0x00; // No transaction
        const byte NewactionCmd = 0x01;  // Host will send command byte
        const byte NewactionEven = 0x02; // Mid-transaction (even byte boundary)
        const byte NewactionSync = 0x03; // End / abort

        // ADB command bytes (address << 4 | cmd):
        //   cmd 0 = SendReset    (0x00)         — broadcast reset
        //   cmd 1 = Flush        (0xA1, 0xB1)   — flush device queue (per-device)
        //   cmd 2 = Reserved
        //   cmd 3 = Reserved
        //   cmd 4-7 = Reserved
        //   cmd 8-B = Listen reg0..3 (0x?8-0x?B)
        //   cmd C-F = Talk reg0..3   (0x?C-0x?F)
        const byte AdbCmdReset = 0x00;
        const byte AdbCmdFlushMask = 0x0F;
        const byte AdbCmdFlush = 0x01;
        const byte AdbCmdListenMask = 0x0C;
        const byte AdbCmdListen = 0x08;
        const byte AdbCmdTalkMask = 0x0C;
        const byte AdbCmdTalk = 0x0C;

        #endregion Constants

        #region Fields

        readonly ADBBus _adbBus;

        // Host-driven newaction state (PB4-5).
        byte _newaction;
        byte _prevNewaction;

        // Transaction state.
        ModemPhase _phase;
        byte _cmdByte;              // Last command byte received from host (addr << 4 | cmd)
        readonly byte[] _txBuffer = new byte[8]; // Bytes to push to host (TALK response)
        int _txCount;
        int _txIndex;
        readonly byte[] _rxBuffer = new byte[8]; // Bytes received from host (LISTEN payload)
        int _rxCount;

        // IRQ output state (PB3, active LOW — true = asserted = line low).
        bool _irqAsserted;

        #endregion Fields

        #region Events

        /// <summary>
        /// Fires when our IRQ output (VIA1 PB3, active LOW) changes state.
        /// The host machine subscribes to drive VIA1 PB3 input accordingly.
        /// </summary>
        public event AppleADBModemIrqChanged? OnIrqChanged;

        /// <summary>
        /// Fires when we have a byte to push into VIA1's shift register
        /// (TALK response or polled mouse/keyboard data). The host machine
        /// subscribes and calls <c>via1.sr.ReceiveSerialData(data)</c>.
        /// </summary>
        public event AppleADBModemDataToHost? OnDataToHost;

        #endregion Events

        #region Constructor

        /// <summary>
        /// Create an Apple 342S0440-B ADB Modem bound to the given ADB bus.
        /// </summary>
        /// <param name="adbBus">Bus carrying ADB devices (keyboard, mouse).</param>
        /// <param name="name">Optional debug name.</param>
        public AppleADBModem(ADBBus adbBus, string name = "AppleADBModem")
        {
            Name = name;
            _adbBus = adbBus ?? throw new ArgumentNullException(nameof(adbBus));
            Reset();
        }

        #endregion Constructor

        #region Properties

        /// <summary>The ADB bus this modem bridges to.</summary>
        public ADBBus Bus => _adbBus;

        /// <summary>True while our IRQ line is asserted (PB3 driven low).</summary>
        public bool IrqAsserted => _irqAsserted;

        /// <summary>The current newaction value last set by the host (PB4-5).</summary>
        public byte Newaction => _newaction;

        /// <summary>
        /// ADB transceiver lifecycle state the host reads back on VIA1 PB4-7. The Mac IIci POST
        /// machine classifier folds this nibble into its hardware signature.
        /// </summary>
        /// <remarks>
        /// Equivalent to the reference <c>macadb::get_adb_state()</c>, whose value the IIci VIA1 Port B
        /// input handler shifts into PB4-7 (<c>val |= get_adb_state() &lt;&lt; 4</c>). Before the
        /// ROM runs ADB initialisation the transceiver state is <see cref="AdbStateNotInit"/>
        /// (4), so PB6 reads 1 — the bit the classifier requires (signature byte s2 = 0x48 = ADB
        /// NOTINIT 0x40 | ADB-IRQ-clear 0x08). The HLE does not yet drive the post-init ADB state
        /// transitions, so it reports the uninitialised state, matching the reference at the classifier.
        /// </remarks>
        public virtual byte TransceiverState => AdbStateNotInit;

        #endregion Properties

        #region Public methods

        /// <inheritdoc/>
        /// <remarks>
        /// Resets the HLE state machine and the ADB bus. <c>virtual</c> so the
        /// firmware-backed <see cref="AppleADBModemPic"/> can reset the PIC core
        /// instead (it still resets the shared <see cref="ADBBus"/> via the base call).
        /// </remarks>
        public override void Reset()
        {
            _newaction = NewactionIdle;
            _prevNewaction = NewactionIdle;
            _phase = ModemPhase.Idle;
            _cmdByte = 0;
            _txCount = 0;
            _txIndex = 0;
            _rxCount = 0;
            _irqAsserted = false;
            _adbBus.Reset();
        }

        /// <summary>
        /// Called by the host machine when VIA1 Port B bits 4-5 change.
        /// The 2-bit value is the "newaction" signal — host's intent about
        /// the current ADB transaction phase.
        /// </summary>
        /// <param name="newaction">Newaction value (0..3) extracted from PB4-5.</param>
        /// <remarks>
        /// <c>virtual</c>: <see cref="AppleADBModemPic"/> overrides this to drive the
        /// real firmware's newaction input (RA0/RA1) instead of the HLE state machine.
        /// </remarks>
        public virtual void SetViaState(byte newaction)
        {
            newaction &= 0x03;
            _prevNewaction = _newaction;
            _newaction = newaction;

            if (_prevNewaction == _newaction)
                return;

            // Newaction transition — drive state machine.
            // Per the reference adbmodem device model + macseadb88 analysis, the host's
            // newaction sequence for a typical TALK transaction is:
            //   IDLE → CMD (host posts command byte to VIA SR)
            //        → EVEN (mid-byte boundary)
            //        ... back-and-forth as bytes shift ...
            //        → SYNC (end of transaction)
            //        → IDLE
            //
            // For now we use the simplest pattern: IDLE→CMD starts a new
            // transaction, SYNC→anything ends it. Internal phase tracks
            // whether we're waiting for the cmd byte vs payload vs response.
            switch (_newaction)
            {
                case NewactionCmd:
                    // Host is about to send command byte via SR.
                    _phase = ModemPhase.AwaitingCommand;
                    _rxCount = 0;
                    _txCount = 0;
                    _txIndex = 0;
                    DeassertIrq();
                    break;

                case NewactionSync:
                    // End of transaction. If we accumulated LISTEN bytes,
                    // forward them to the ADB bus now.
                    if (_phase == ModemPhase.ReceivingPayload && _rxCount > 0)
                    {
                        byte address = (byte)((_cmdByte >> 4) & 0x0F);
                        byte register = (byte)(_cmdByte & 0x03);
                        _adbBus.Listen(address, register, _rxBuffer, _rxCount);
                    }
                    _phase = ModemPhase.Idle;
                    DeassertIrq();
                    break;

                case NewactionEven:
                    // Mid-transaction boundary marker — no state change for us,
                    // but the host may use this to signal "I'm ready for the
                    // next byte" during multi-byte transfers.
                    if (_phase == ModemPhase.SendingResponse)
                    {
                        PushNextResponseByte();
                    }
                    break;

                case NewactionIdle:
                    // Returning to idle — may complete a previous transaction.
                    break;
            }
        }

        /// <summary>
        /// Called when VIA1's shift register clocks OUT a byte (host → modem).
        /// The host machine subscribes to <c>via1.OnShiftOutput</c> and
        /// forwards each byte here.
        /// </summary>
        /// <param name="data">Byte the host just shifted out of VIA1's SR.</param>
        /// <remarks>
        /// <c>virtual</c>: <see cref="AppleADBModemPic"/> overrides this to feed the
        /// byte's bits to the firmware over CB2 as the PIC clocks CB1.
        /// </remarks>
        public virtual void OnByteFromHost(byte data)
        {
            switch (_phase)
            {
                case ModemPhase.AwaitingCommand:
                    _cmdByte = data;
                    DispatchCommand(data);
                    break;

                case ModemPhase.ReceivingPayload:
                    if (_rxCount < _rxBuffer.Length)
                    {
                        _rxBuffer[_rxCount++] = data;
                    }
                    break;

                default:
                    // Spurious byte while idle — ignore.
                    break;
            }
        }

        /// <summary>
        /// Per-tick clock advance. Forwards to the ADB bus for keyboard /
        /// mouse polling timing.
        /// </summary>
        /// <remarks>
        /// <c>virtual</c>: <see cref="AppleADBModemPic"/> overrides this to also step
        /// the PIC core forward by the elapsed device ticks.
        /// </remarks>
        public virtual void Clock(int elapsedTicks)
        {
            _adbBus.Clock(elapsedTicks);
        }

        #endregion Public methods

        #region Protected methods — output hooks for subclasses

        /// <summary>
        /// Raise <see cref="OnDataToHost"/> with a byte sourced by a subclass (e.g. the
        /// firmware-backed modem decoded a byte off the CB1/CB2 shift lines).
        /// </summary>
        /// <param name="data">
        /// The byte to inject into VIA1's shift register.
        /// </param>
        protected void RaiseDataToHost(byte data)
        {
            OnDataToHost?.Invoke(data);
        }

        /// <summary>
        /// Drive the IRQ output (VIA1 PB3, active low) from a subclass, firing
        /// <see cref="OnIrqChanged"/> only on an actual level change.
        /// </summary>
        /// <param name="asserted">
        /// True to assert IRQ (PB3 low), false to release it (PB3 high).
        /// </param>
        protected void DriveIrq(bool asserted)
        {
            if (asserted)
            {
                AssertIrq();
            }
            else
            {
                DeassertIrq();
            }
        }

        #endregion Protected methods — output hooks for subclasses

        #region Private methods

        /// <summary>
        /// Decode the command byte and set up the appropriate phase.
        /// </summary>
        /// <param name="cmd">Command byte — high nibble = device address, low nibble = command code.</param>
        private void DispatchCommand(byte cmd)
        {
            byte address = (byte)((cmd >> 4) & 0x0F);
            byte cmdCode = (byte)(cmd & 0x0F);

            // RESET (cmd == 0x00) — broadcast reset to all devices.
            if (cmd == AdbCmdReset)
            {
                _adbBus.Reset();
                _phase = ModemPhase.Idle;
                return;
            }

            // FLUSH (low nibble == 0x01) — per-device flush.
            if (cmdCode == AdbCmdFlush)
            {
                // ADBBus doesn't expose a per-device flush yet; treat as no-op.
                _phase = ModemPhase.Idle;
                return;
            }

            // TALK (cmd & 0x0C == 0x0C) — query device for response.
            if ((cmdCode & AdbCmdTalkMask) == AdbCmdTalk)
            {
                byte reg = (byte)(cmdCode & 0x03);
                _txCount = QueryDevice(address, reg, _txBuffer);
                _txIndex = 0;
                if (_txCount > 0)
                {
                    _phase = ModemPhase.SendingResponse;
                    PushNextResponseByte();
                    AssertIrq();
                }
                else
                {
                    _phase = ModemPhase.Idle;
                }
                return;
            }

            // LISTEN (cmd & 0x0C == 0x08) — host will send payload bytes.
            if ((cmdCode & AdbCmdListenMask) == AdbCmdListen)
            {
                _phase = ModemPhase.ReceivingPayload;
                _rxCount = 0;
                return;
            }

            // Unknown command — drop to idle.
            _phase = ModemPhase.Idle;
        }

        /// <summary>
        /// Query the ADB bus for a TALK response from the addressed device.
        /// Delegates to <see cref="ADBBus.QueryTalk(int, int, byte[])"/>.
        /// </summary>
        /// <param name="address">ADB device address (0-15).</param>
        /// <param name="register">Register index (0-3) the host wants to read.</param>
        /// <param name="buffer">Output buffer for the response bytes.</param>
        /// <returns>Number of bytes the device wants to send (0-8).</returns>
        private int QueryDevice(byte address, byte register, byte[] buffer)
        {
            return _adbBus.QueryTalk(address, register, buffer);
        }

        /// <summary>
        /// Push the next response byte into VIA1's SR via <see cref="OnDataToHost"/>.
        /// </summary>
        private void PushNextResponseByte()
        {
            if (_txIndex < _txCount && OnDataToHost != null)
            {
                byte data = _txBuffer[_txIndex++];
                OnDataToHost(data);
                AssertIrq();
            }
            else
            {
                _phase = ModemPhase.Idle;
                DeassertIrq();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void AssertIrq()
        {
            if (!_irqAsserted)
            {
                _irqAsserted = true;
                OnIrqChanged?.Invoke(true);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DeassertIrq()
        {
            if (_irqAsserted)
            {
                _irqAsserted = false;
                OnIrqChanged?.Invoke(false);
            }
        }

        #endregion Private methods

        #region Nested types

        /// <summary>
        /// Internal transaction phase for the host ↔ modem state machine.
        /// </summary>
        enum ModemPhase : byte
        {
            /// <summary>No transaction in progress.</summary>
            Idle,

            /// <summary>Host has signalled CMD newaction — waiting for command byte.</summary>
            AwaitingCommand,

            /// <summary>LISTEN command — accepting payload bytes from host.</summary>
            ReceivingPayload,

            /// <summary>TALK command — sending response bytes to host.</summary>
            SendingResponse,
        }

        #endregion Nested types
    }
}
