//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Net.Sockets;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.Acia.MOS6551;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The cable of a Super Serial Card and what is at its other end: a terminal, a printer or a modem.
    /// </summary>
    public sealed class AppleIISerialLine : IWakeableDevice, IDisposable
    {
        // How often a line at rest looks for a character from outside: once a millisecond.
        private const long LookEvery = (long)(MOS6551.BitClockHz / 1000);

        private readonly MachineConsole _console;
        private readonly SerialLinePrinter _printer;
        private MOS6551? _chip;
        private DeviceWake? _wake;
        private ulong _now;             // the time of the line in bit clocks
        private long _busy;             // left until the character that is coming in is there
        private HayesSmartmodem2400? _modem;
        private TcpPhoneLine? _phoneLine;

        /// <summary>Makes the line.</summary>
        /// <param name="name">Its name, which is also the name of its setting.</param>
        /// <param name="slot">The slot of its card.</param>
        /// <param name="setting">What is connected at first.</param>
        internal AppleIISerialLine(string name, int slot, string setting)
        {
            Slot = slot;
            _console = new MachineConsole(name, ConsoleKind.Serial) { DisplayName = "Super Serial Card, slot " + slot };
            _printer = new SerialLinePrinter(name, "Printer on the Super Serial Card, slot " + slot, attached: false);
            // The switches of the card are set for it. BASIC sends its characters with bit 7 on, which this printer drops.
            _printer.Printer.SetModel(new ImageWriter2Printer());
            Setting = setting;
            _printer.Attach(setting == SerialConnectionSetting.Printer);
        }

        /// <summary>The slot of its card.</summary>
        public int Slot { get; }

        /// <summary>What is connected, as the setting writes it.</summary>
        public string Setting { get; private set; }

        /// <summary>The terminal.</summary>
        public MachineConsole Console => _console;

        /// <summary>The printer.</summary>
        public PortPrinter Printer => _printer.Printer;

        /// <summary>Whether the printer is the thing connected.</summary>
        public bool HasPrinter => _printer.Attached;

        /// <summary>Whether a card is on the line.</summary>
        public bool HasCard => _chip != null;

        /// <summary>Plugs the cable into a card.</summary>
        /// <param name="chip">The serial chip of the card.</param>
        internal void Connect(MOS6551 chip)
        {
            _chip = chip;
            chip.OnCharacterSent += Send;
            SyncSignals();
        }

        /// <summary>Takes the cable out of the card.</summary>
        internal void Disconnect()
        {
            if (_chip == null) return;
            _chip.OnCharacterSent -= Send;
            _chip = null;
        }

        /// <summary>Changes what is connected.</summary>
        /// <param name="setting">The setting.</param>
        /// <exception cref="ArgumentException">The modem cannot take calls on the port that was asked for.</exception>
        internal void SetConnection(SerialConnectionSetting setting)
        {
            // The same modem again keeps its call: a host gives all settings again when one changes.
            if (setting.Text == Setting && (!setting.IsModem || _modem != null)) return;
            Dispose();
            if (setting.IsModem)
            {
                try
                {
                    _phoneLine = new TcpPhoneLine(setting.ModemPort, PhoneBook);
                }
                catch (SocketException ex)
                {
                    throw new ArgumentException(_console.Name + ": the modem cannot take calls on TCP port " + setting.ModemPort + ": " + ex.Message, ex);
                }
                _modem = new HayesSmartmodem2400(_phoneLine, (ulong)MOS6551.BitClockHz);
            }
            Setting = setting.Text;
            SharedClient = false;
            _printer.Attach(setting.IsPrinter);
            _wake?.Invoke();
            SyncSignals();
        }

        /// <summary>The numbers the modem knows.</summary>
        internal ModemPhoneBook? PhoneBook { get; set; }

        /// <summary>Whether somebody is on the line of a port of the shared serial server.</summary>
        internal bool SharedClient { get; set; }

        /// <summary>Ends a call and closes the port the modem takes calls on.</summary>
        public void Dispose()
        {
            _modem?.PowerOn();
            _phoneLine?.Dispose();
            _modem = null;
            _phoneLine = null;
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <inheritdoc/>
        public long ClocksUntilWork() => _busy > 0 ? _busy - 1 : LookEvery - 1;

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            _now += (ulong)tick.Clocks;
            if (_busy > 0) _busy -= Math.Min(_busy, tick.Clocks);
            if (_chip == null) return;
            if (_modem != null)
            {
                _modem.SetDtr(_chip.DataTerminalReady, _now);
                _modem.SetRts(_chip.RequestToSend);
                _modem.Update(_now);
            }
            SyncSignals();
            if (_busy > 0 || !_chip.CanReceive || !TryTakeCharacter(out byte value)) return;

            _chip.Receive(value);
            _busy = _chip.CharacterClocks;      // the next one cannot be there before that
        }

        private bool TryTakeCharacter(out byte value)
        {
            value = 0;
            if (_modem != null) return _modem.TryTakeByteForComputer(out value);
            return !HasPrinter && _console.TryDequeueInput(out value);
        }

        // DSR, carrier and CTS as the other end gives them. A terminal and a printer are always ready.
        internal void SyncSignals()
        {
            if (_chip == null) return;
            if (_modem != null)
            {
                _chip.SetModemInputs(_modem.Dsr, _modem.Dcd, _modem.Cts);
                return;
            }
            bool on = Setting != SerialConnectionSetting.Shared || SharedClient;
            _chip.SetModemInputs(on, on, on);
        }

        private void Send(byte value)
        {
            if (_modem != null)
            {
                _wake?.Invoke();    // the modem measures the time between characters
                _modem.ReceiveFromComputer(value, _chip!.BitsPerSecond, _now);
            }
            else if (HasPrinter)
            {
                _printer.Send(value, _chip!.DataBits);
            }
            else
            {
                _console.EmitByteToHost(value);
            }
        }
    }
}
