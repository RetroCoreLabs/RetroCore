//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// An IBM 2741 Communications Terminal with the Receive Interrupt feature, in correspondence or
    /// PTTC/EBCD code, as IBM 2741 Communications Terminal GA24-3415-3 describes its line control
    /// (pages 11-13): one start bit, B A 8 4 2 1 C, one stop bit.
    /// </summary>
    /// <remarks>
    /// <para>Line control (page 11, Figure 4): switched to communicate (here: the call comes up) the
    /// terminal is in control-receive, shifts to lower case, goes to transmit, sends EOA by itself and
    /// unlocks the keyboard. The operator types; the carrier return key sends NL and then EOT, the
    /// attention key sends EOT; EOT puts the terminal in receive-control with the keyboard locked,
    /// waiting for EOA. EOA from the computer: receive state, every valid code prints. EOT from the
    /// computer: transmit again, keyboard unlocked, EOA sent by itself.</para>
    /// <para>Receive Interrupt (page 13): the attention key while receiving sends a continuous space
    /// of 200 to 360 ms; this terminal holds it 200 ms. Transmit Interrupt (page 13): a space from the
    /// computer of at least three characters puts the terminal in receive-control.</para>
    /// <para>Case: a key on the other case first sends UC or LC (the 2741's shift codes); received UC
    /// and LC shift the print element. Keys pressed while the keyboard is locked do nothing, as on the
    /// real typewriter. What is typed prints at once, as the typewriter prints it. Characters the
    /// keyboard does not have are not sent and do not print.</para>
    /// <para>The telnet end of line (CR, after <see cref="TelnetTerminalPort"/> has folded CR LF and
    /// CR NUL into it) is the carrier return key; telnet BREAK or IP is the attention key.</para>
    /// </remarks>
    public sealed class Ibm2741Terminal : IStartStopTerminal
    {
        /// <summary>Line speed: 134.5 bits a second, in thousandths (GA27-2703-2 page 39: 14.8 characters a second at 134.5 bps).</summary>
        public const long MilliBitsPerSecond = 134_500;

        /// <summary>Bit times of the attention space: 200 ms at 134.5 bits a second is 26.9, so 27 (page 13: 200 to 360 ms).</summary>
        public const int AttentionBits = 27;

        private readonly ITerminalHost _host;
        private readonly Ibm2741Code _code;
        private readonly int[] _queue = new int[256];
        private readonly byte[] _print = new byte[4];
        private int _head;
        private int _count;
        private State _state;
        private bool _upper;
        private bool _printInhibit;

        /// <summary>Make the terminal.</summary>
        /// <param name="kind">Its line code.</param>
        /// <param name="host">Where it prints.</param>
        public Ibm2741Terminal(Ibm2741CodeKind kind, ITerminalHost host)
        {
            ArgumentNullException.ThrowIfNull(host);
            _host = host;
            _code = Ibm2741Code.For(kind);
            Kind = kind;
        }

        private enum State
        {
            /// <summary>Not in communicate mode.</summary>
            Off,

            /// <summary>Keyboard unlocked.</summary>
            Transmit,

            /// <summary>Keyboard locked, waiting for EOA.</summary>
            ReceiveControl,

            /// <summary>Printing.</summary>
            Receive,
        }

        /// <summary>Gets the line code.</summary>
        public Ibm2741CodeKind Kind { get; }

        /// <summary>Gets a value indicating whether the keyboard is unlocked.</summary>
        public bool KeyboardUnlocked => _state == State.Transmit;

        /// <inheritdoc/>
        public int DataBits => 7;

        /// <inheritdoc/>
        public int StopBits => 1;

        /// <inheritdoc/>
        public void PowerOn()
        {
            _head = 0;
            _count = 0;
            _upper = false;
            _printInhibit = false;
            GoTransmit();
        }

        /// <inheritdoc/>
        public void Input(int input)
        {
            if (input == TerminalInput.Break)
            {
                // The attention key: EOT in transmit; the interrupt space while receiving.
                if (_state == State.Transmit)
                {
                    Queue(Ibm2741Code.EndOfTransmission);
                    _state = State.ReceiveControl;
                }
                else if (_state == State.Receive)
                {
                    Queue(-AttentionBits);
                }

                return;
            }

            if (_state != State.Transmit) return;
            if (input == '\r')
            {
                // The carrier return key: NL, then EOT (page 11).
                Queue(Ibm2741Code.NewLine);
                Queue(Ibm2741Code.EndOfTransmission);
                _state = State.ReceiveControl;
                PrintText("\r\n");
                return;
            }

            if (!_code.TryCode((char)input, out int code, out bool upper)) return;
            if (code != Ibm2741Code.Space && upper != _upper)
            {
                Queue(upper ? Ibm2741Code.UpperCase : Ibm2741Code.LowerCase);
                _upper = upper;
            }

            Queue(code);
            PrintGraphic(code == Ibm2741Code.Space ? ' ' : _code.Graphic(code, _upper));
        }

        /// <inheritdoc/>
        public bool TryNextSend(out int code, out int spaceBits)
        {
            code = 0;
            spaceBits = 0;
            if (_count == 0) return false;
            int item = _queue[_head];
            _head = (_head + 1) % _queue.Length;
            _count--;
            if (item < 0)
            {
                code = -1;
                spaceBits = -item;
                return true;
            }

            code = item;
            return true;
        }

        /// <inheritdoc/>
        public void Received(int code, bool stopMark)
        {
            if (!stopMark && code == 0)
            {
                // A space for a whole character from the computer: Transmit Interrupt (page 13).
                if (_state == State.Transmit) _state = State.ReceiveControl;
                return;
            }

            switch (_state)
            {
                case State.ReceiveControl:
                    if (code == Ibm2741Code.EndOfAddress) _state = State.Receive;
                    else if (code == Ibm2741Code.EndOfTransmission) GoTransmit();
                    return;
                case State.Receive:
                    Print(code);
                    return;
                default:
                    return;
            }
        }

        /// <summary>Into transmit: lower case, keyboard unlocked, EOA sent by itself (page 11).</summary>
        private void GoTransmit()
        {
            _state = State.Transmit;
            Queue(Ibm2741Code.EndOfAddress);
        }

        /// <summary>A code received in receive state.</summary>
        private void Print(int code)
        {
            switch (code)
            {
                case Ibm2741Code.EndOfTransmission:
                    GoTransmit();
                    return;
                case Ibm2741Code.UpperCase:
                    _upper = true;
                    return;
                case Ibm2741Code.LowerCase:
                    _upper = false;
                    return;
                case Ibm2741Code.Bypass:
                    _printInhibit = true;
                    return;
                case Ibm2741Code.Restore:
                    _printInhibit = false;
                    return;
                case Ibm2741Code.NewLine:
                    PrintText("\r\n");
                    return;
                case Ibm2741Code.LineFeed:
                    PrintText("\n");
                    return;
                case Ibm2741Code.Tab:
                    PrintText("\t");
                    return;
                case Ibm2741Code.Backspace:
                    PrintText("\b");
                    return;
                case Ibm2741Code.Space:
                    PrintGraphic(' ');
                    return;
                default:
                    // Idle, delete, prefix, the punch and reader codes and EOB print nothing.
                    PrintGraphic(_code.Graphic(code, _upper));
                    return;
            }
        }

        private void Queue(int item)
        {
            if (_count == _queue.Length) return;
            _queue[(_head + _count) % _queue.Length] = item;
            _count++;
        }

        private void PrintGraphic(char c)
        {
            if (c == '\0' || _printInhibit) return;
            int n = Ibm2741Code.Utf8(c, _print);
            _host.Print(_print.AsSpan(0, n));
        }

        private void PrintText(string text)
        {
            for (int i = 0; i < text.Length; i++) _print[i] = (byte)text[i];
            _host.Print(_print.AsSpan(0, text.Length));
        }
    }
}
