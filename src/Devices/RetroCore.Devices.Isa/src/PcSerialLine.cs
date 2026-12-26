//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.NationalSemi;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The serial line between one PC/AT serial port (an NS16450) and whatever the host connects
    /// to it: a terminal tab, a telnet session or a modem, all of which reach the line through the
    /// port's <see cref="MachineConsole"/>, or a mouse or a serial printer on the line itself.
    /// </summary>
    /// <remarks>
    /// <para><b>Time.</b> The line owns the UART's time: one tick per bit clock, <see cref="BitClockHz"/>
    /// (1.8432 MHz crystal / 16, IBM PC AT Technical Reference, "Serial/Parallel Adapter": the
    /// adapter's NS16450 runs from a 1.8432 MHz crystal), so one bit at divisor N lasts N ticks.
    /// Each <see cref="Clock"/> advances it and runs the chip's events that are due
    /// (<see cref="Ns16550.NextDeadline"/>, <see cref="Ns16550.Update"/>).</para>
    /// <para><b>Transmit.</b> The chip sends at the speed the guest programmed (its transmit
    /// timing), and each finished character goes to the console
    /// (<see cref="Ns16550.OnTransmit"/>).</para>
    /// <para><b>Receive.</b> A byte from the host is handed to the chip no faster than the line
    /// could carry it at the speed the guest programmed: one character time, the chip's
    /// <see cref="Ns16550.CharacterBitClocks"/>, between bytes. A byte waits in the console's queue while the chip still holds the
    /// previous one unread (<see cref="Ns16550.CanReceive"/>), so typed or pasted text is never
    /// lost to an overrun the host could have avoided.</para>
    /// <para><b>Modem inputs.</b> <see cref="Connected"/> models the cable: a terminal or a
    /// connection on the other end drives DSR, DCD and CTS active, as a terminal's DTR and RTS do
    /// through a null-modem cable; with nothing connected all four inputs are inactive.</para>
    /// <para><b>Mouse.</b> With a Microsoft serial mouse on the line (<see cref="AttachMouse"/>)
    /// the received bytes come from the mouse instead of the console, at the same pace. The line
    /// watches the port's RTS output, which powers the mouse: RTS dropping switches it off, and
    /// RTS rising starts it, so it sends 'M' 14 ms later (Linux mouse(4), "Microsoft
    /// protocol"). In loopback the chip holds its modem-control outputs inactive (NS16450 data
    /// sheet, MCR bit 4), so RTS at the connector is low then.</para>
    /// <para><b>Modem.</b> With a Hayes modem on the line (<see cref="AttachModem"/>) the modem takes
    /// the place of the console at the far end: what the chip sends goes to the modem, with the
    /// speed the guest programmed (the crystal over 16 x divisor), and what the modem sends comes
    /// back at the same pace as console bytes. The modem drives the chip's DCD, DSR, CTS and RI
    /// inputs and sees its DTR and RTS outputs (MCR bits 0 and 1, inactive in loopback), all once
    /// per bit clock on the line's time, which is the modem's clock.</para>
    /// <para><b>Printer.</b> With a serial printer on the line (<see cref="AttachPrinter"/>) every
    /// character the chip finishes sending goes to <see cref="Printer"/> instead of the console,
    /// with only the data bits the guest programmed (LCR bits 0 and 1, PC16550D data sheet page 20:
    /// 5 to 8 bits; the higher bits of the byte written never reach the line). The printer is
    /// never busy (<see cref="PortPrinter.IsReady"/>), sends nothing back (no XON/XOFF, so the
    /// chip receives nothing while it is on the line) and, through its cable, holds CTS, DSR and
    /// DCD active (<see cref="SetConnected"/>): the printer's RTS output (pin 4, "HIGH when unit
    /// is powered on") and DTR output (pin 20, high "when the printer is ready for data"), HP
    /// LaserJet series II Technical Reference 33440-90905, Table B-2 and page B-11. Which PC input
    /// each of those reaches depends on the cable, which the book leaves to the user; we take a
    /// null-modem printer cable, DTR to DSR and DCD, RTS to CTS (BUGS.md).</para>
    /// </remarks>
    public sealed class PcSerialLine : ISchedulableDevice
    {
        /// <summary>The adapter's crystal, 1.8432 MHz, over 16: one bit time at a divisor of 1.</summary>
        public const double BitClockHz = CrystalHz / 16.0;

        /// <summary>The adapter's crystal (the NS16450's XIN), 1.8432 MHz.</summary>
        public const ulong CrystalHz = 1_843_200;

        private readonly Ns16550 _uart;
        private readonly MachineConsole _console;

        // Bit clocks left until the next byte may be handed to the chip.
        private ulong _wait;

        // The line's time in bit clocks: the UART's time source.
        private ulong _now;

        // The port's I/O base, for reading MCR without side effects.
        private readonly uint _basePort;

        // The mouse on the line, or null; the time its identification byte is due.
        private MicrosoftSerialMouse? _mouse;
        private ulong _identifyAt;

        // The modem on the line and its telephone line, or null; the modem outputs last given to
        // the chip, as MSR-order bits (CTS 1, DSR 2, RI 4, DCD 8).
        private HayesSmartmodem2400? _modem;
        private IModemPhoneLine? _phoneLine;
        private int _modemInputs = -1;

        // The printer at the far end, and whether it is on the line now (the port's setting is
        // printer): the shared serial printer code.
        private readonly SerialLinePrinter _printer;

        /// <summary>
        /// Builds a serial port's UART (an NS16450 on the line's time) and the line to its console.
        /// </summary>
        /// <param name="basePort">The port's I/O base address (0x3F8 for COM1).</param>
        /// <param name="console">The port's console, which the host connects to.</param>
        public PcSerialLine(uint basePort, MachineConsole console)
        {
            _basePort = basePort;
            _uart = new Ns16550(basePort, 8, Ns16550Variant.Ns16450, 0, Now, (ulong)BitClockHz, CrystalHz, pacedTransmit: true);
            _console = console;
            _uart.OnTransmit += OnUartTransmit;
            // The port id is the console's name (tty0 for COM1), the name of the setting that puts
            // the printer on the line.
            _printer = new SerialLinePrinter(console.Name, "Serial printer on " + console.DisplayName, attached: false);
        }

        /// <summary>
        /// Gets the printer that is on the line while the port is set to <c>printer</c>: its model,
        /// its outputs and its pages. It keeps them while it is off the line.
        /// </summary>
        public PortPrinter Printer => _printer.Printer;

        /// <summary>
        /// Gets a value indicating whether the printer is on the line now.
        /// </summary>
        public bool PrinterAttached => _printer.Attached;

        /// <summary>
        /// Puts the serial printer on the line, or takes it off. Taking it off ends its print job
        /// in progress, so its outputs get all of it.
        /// </summary>
        /// <param name="attached">True for the printer on the line.</param>
        public void AttachPrinter(bool attached)
        {
            _printer.Attach(attached);
        }

        /// <summary>
        /// Gets the console the host connects to this line.
        /// </summary>
        public MachineConsole Console => _console;

        /// <summary>
        /// Gets the UART at the machine end of the line.
        /// </summary>
        public Ns16550 Uart => _uart;

        /// <summary>
        /// Gets the mouse on the line, or null when there is none.
        /// </summary>
        public MicrosoftSerialMouse? Mouse => _mouse;

        /// <summary>
        /// Puts a Microsoft serial mouse on the line, or takes it off.
        /// </summary>
        /// <param name="attached">True for a mouse on the line.</param>
        /// <remarks>
        /// A new mouse sees the port's RTS as it is now: plugged into a port whose RTS is already
        /// high, it starts up and identifies itself 14 ms later, as a real one would.
        /// </remarks>
        public void AttachMouse(bool attached)
        {
            if (!attached)
            {
                _mouse = null;
                return;
            }
            if (_mouse == null)
            {
                _mouse = new MicrosoftSerialMouse();
                SyncMousePower();
            }
        }

        /// <summary>
        /// Gets the modem on the line, or null when there is none.
        /// </summary>
        public HayesSmartmodem2400? Modem => _modem;

        /// <summary>
        /// Puts a Hayes modem on the line, plugged into a telephone line (TCP, or the emulated
        /// ISP's), or takes it off.
        /// </summary>
        /// <param name="phoneLine">
        /// The telephone line for the modem, or null for no modem. The line owns it from now on
        /// and closes it when the modem is taken off.
        /// </param>
        public void AttachModem(IModemPhoneLine? phoneLine)
        {
            if (_phoneLine != null)
            {
                _modem!.PowerOn();      // ends any call
                (_phoneLine as IDisposable)?.Dispose();
            }
            _phoneLine = phoneLine;
            _modem = phoneLine != null ? new HayesSmartmodem2400(phoneLine, (ulong)BitClockHz) : null;
            _modemInputs = -1;
            if (_modem != null)
            {
                SyncModem();
            }
        }

        /// <summary>
        /// Closes the modem's telephone line: its listening port and every call on it. The modem
        /// stays on the serial line and sees the calls end.
        /// </summary>
        /// <remarks>
        /// Safe from any thread (the machine is being released); the serial line itself is not
        /// touched.
        /// </remarks>
        public void ClosePhoneLine()
        {
            (_phoneLine as IDisposable)?.Dispose();
        }

        /// <summary>
        /// Gets whether something is connected to the other end of the line.
        /// </summary>
        public bool Connected { get; private set; }

        /// <summary>
        /// Says whether something is connected to the other end: a terminal or a connection drives
        /// DSR, DCD and CTS active; nothing connected leaves every modem input inactive.
        /// </summary>
        /// <param name="connected">True when a terminal or connection is on the line.</param>
        /// <param name="carrier">
        /// Whether DCD (carrier) is active while connected. A modem that has not made a call keeps
        /// it off.
        /// </param>
        public void SetConnected(bool connected, bool carrier)
        {
            Connected = connected;
            _uart.SetModemInputs(cts: connected, dsr: connected, ri: false, dcd: connected && carrier);
        }

        /// <summary>
        /// One bit clock of the line.
        /// </summary>
        /// <param name="tick">Scheduler timing (unused).</param>
        public void Clock(in SchedulerTick tick)
        {
            _now++;
            if (_now >= _uart.NextDeadline)
            {
                _uart.Update();
            }

            if (_modem != null)
            {
                SyncModem();
            }

            if (_wait > 0)
            {
                _wait--;
                return;
            }

            byte b;
            if (_modem != null)
            {
                if (!_uart.CanReceive || !_modem.TryTakeByteForComputer(out b))
                {
                    return;
                }
            }
            else if (_mouse != null)
            {
                SyncMousePower();
                if (_mouse.IdentifyPending && _now >= _identifyAt)
                {
                    _mouse.Identify();
                }
                if (!_uart.CanReceive || !_mouse.TryTakeByte(out b))
                {
                    return;
                }
            }
            else if (_printer.Attached)
            {
                // The printer sends nothing back.
                return;
            }
            else if (!_uart.CanReceive || !_console.TryDequeueInput(out b))
            {
                return;
            }

            _uart.Receive(b);

            // The byte took one character time to arrive; the next one cannot start before that.
            ulong length = _uart.CharacterBitClocks;
            _wait = length > 0 ? length - 1 : 0;
        }

        /// <summary>
        /// Forgets the character in flight (machine reset).
        /// </summary>
        public void Reset()
        {
            _wait = 0;
            if (_mouse != null)
            {
                SyncMousePower();
            }
        }

        // Tells the mouse the RTS level at the connector: MCR bit 1, forced inactive in loopback
        // (MCR bit 4). On a rise, the identification byte is due 14 ms of line time later.
        private void SyncMousePower()
        {
            byte mcr = _uart.PeekByte(_basePort + 4);
            bool rts = (mcr & 0x02) != 0 && (mcr & 0x10) == 0;
            if (rts == _mouse!.Powered)
            {
                return;
            }
            _mouse.SetRts(rts);
            if (rts)
            {
                _identifyAt = _now + (ulong)(MicrosoftSerialMouse.IdentifyDelayMicroseconds * BitClockHz / 1_000_000.0 + 0.5);
            }
        }

        // A character the chip finished sending: to the modem when there is one, else the console.
        private void OnUartTransmit(byte value)
        {
            if (_modem != null)
            {
                int divisor = _uart.Divisor;
                int speed = divisor > 0 ? (int)(CrystalHz / 16 / (ulong)divisor) : 0;
                _modem.ReceiveFromComputer(value, speed, _now);
                return;
            }
            if (_printer.Attached)
            {
                // LCR bits 0 and 1: 5 + n data bits were on the line (machine-specific: where the
                // NS16450 keeps the length; SerialLinePrinter cuts the byte to it).
                _printer.Send(value, 5 + (_uart.PeekByte(_basePort + 3) & 0x03));
                return;
            }
            _console.EmitByteToHost(value);
        }

        // Gives the modem the chip's DTR and RTS at the connector (MCR bits 0 and 1, held inactive
        // in loopback, MCR bit 4), runs its timers, and hands its outputs to the chip's inputs
        // when they change.
        private void SyncModem()
        {
            byte mcr = _uart.PeekByte(_basePort + 4);
            bool loop = (mcr & 0x10) != 0;
            _modem!.SetDtr((mcr & 0x01) != 0 && !loop, _now);
            _modem.SetRts((mcr & 0x02) != 0 && !loop);
            _modem.Update(_now);
            int inputs = (_modem.Cts ? 1 : 0) | (_modem.Dsr ? 2 : 0) | (_modem.Ri ? 4 : 0) | (_modem.Dcd ? 8 : 0);
            if (inputs != _modemInputs)
            {
                _modemInputs = inputs;
                _uart.SetModemInputs(cts: (inputs & 1) != 0, dsr: (inputs & 2) != 0, ri: (inputs & 4) != 0, dcd: (inputs & 8) != 0);
            }
        }

        // The UART's time source.
        private ulong Now() => _now;
    }
}
