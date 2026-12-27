//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.NDBus.Telnet;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// A synchronous modem line carried over a byte stream (the same TCP modem the HDLC card
    /// uses, made by the ConnectionManager for <c>--listen=</c> / <c>--connect=</c>).
    /// </summary>
    /// <remarks>
    /// What this line is, and what it is not:
    /// - It plays the part of a pair of synchronous modems joined by a wire. It gives the card
    ///   both bit clocks at <see cref="BitRate"/>, as a real synchronous modem does.
    /// - Every character the card's USRT shifts out while request to send is on, data AND idle
    ///   fill, goes on the stream as one byte. A real modem puts every bit on the line while it
    ///   sends, so the far side gets the fill too and can hunt for sync in it.
    /// - Received bytes are turned back into bits, least significant bit first, the same order
    ///   the COM2601 model uses (ASSUMPTION, see COM2601 remarks). The far end's character
    ///   boundaries are NOT passed on: its USRT must find them by the sync hunt, as on a real line.
    /// - When no received byte is waiting, the line gives 1 (mark, idle line). This is a limit
    ///   of carrying a clocked line over TCP: if the stream arrives late in the middle of a
    ///   block, the mark bits shift the far receiver's framing and the block is lost, as it
    ///   would be on a real line that dropped bits. Each such gap is counted in
    ///   <see cref="ReceiveUnderruns"/>.
    /// - Carrier and data set ready are "the TCP connection is up". Ready for sending
    ///   (clear to send) follows the card's own request to send while the connection is up: the
    ///   local modem answers it. The modem control lines are not carried to the far side
    ///   (the TCP modem has no way to), so the far card does not see our request to send.
    ///
    /// Thread rule: the TCP modem raises received data on its own worker thread. Bytes are
    /// handed over through a locked ring buffer; everything else runs on the machine thread.
    /// </remarks>
    public sealed class SyncModemStreamLine : ISyncModemLine
    {
        #region Fields

        private readonly IModem _modem;
        private readonly int _bitRate;
        private readonly object _receiveLock = new();
        private readonly byte[] _receiveRing = new byte[ReceiveRingSize];
        private int _receiveHead;
        private int _receiveCount;

        private bool _dataTerminalReady;
        private bool _requestToSend;

        private int _receiveShift;
        private int _receiveBitsLeft;
        private long _receiveUnderruns;
        private long _receiveOverflows;

        #endregion Fields

        #region Constants

        /// <summary>
        /// Bytes held between the TCP worker thread and the card (64 KiB).
        /// </summary>
        private const int ReceiveRingSize = 65536;

        #endregion Constants

        #region Constructors

        /// <summary>
        /// Wrap a TCP modem as a synchronous line.
        /// </summary>
        /// <param name="modem">
        /// The modem the ConnectionManager made and started.
        /// </param>
        /// <param name="bitRate">
        /// Bit rate of both line clocks, bits per second (above 0).
        /// </param>
        public SyncModemStreamLine(IModem modem, int bitRate)
        {
            if (bitRate <= 0)
                throw new ArgumentOutOfRangeException(nameof(bitRate), bitRate, "A synchronous line needs a bit rate above 0.");
            _modem = modem ?? throw new ArgumentNullException(nameof(modem));
            _bitRate = bitRate;
            _modem.OnReceivedData += ModemReceivedData;
        }

        #endregion Constructors

        #region Properties

        /// <inheritdoc/>
        public int BitRate => _bitRate;

        /// <inheritdoc/>
        public bool Carrier => _modem.IsConnected;

        /// <inheritdoc/>
        public bool DataSetReady => _modem.IsConnected;

        /// <inheritdoc/>
        public bool ReadyForSending => _requestToSend && _modem.IsConnected;

        /// <inheritdoc/>
        public bool CallingIndicator => false;

        /// <summary>
        /// The card's data terminal ready, as last set.
        /// </summary>
        public bool DataTerminalReady => _dataTerminalReady;

        /// <summary>
        /// Bit times where no received byte was waiting and a mark (1) was given.
        /// </summary>
        public long ReceiveUnderruns => _receiveUnderruns;

        /// <summary>
        /// Received bytes dropped because the ring buffer was full.
        /// </summary>
        public long ReceiveOverflows => _receiveOverflows;

        /// <summary>
        /// The modem under this line.
        /// </summary>
        public IModem Modem => _modem;

        #endregion Properties

        #region Public methods

        /// <inheritdoc/>
        public void SetDataTerminalReady(bool on)
        {
            _dataTerminalReady = on;
            _modem.SetDTR(on);
        }

        /// <inheritdoc/>
        public void SetRequestToSend(bool on)
        {
            _requestToSend = on;
            _modem.SetRTS(on);
        }

        /// <inheritdoc/>
        public void TransmitBit(int bit)
        {
            // Characters go on the stream whole, from TransmitCharacterStarted.
        }

        /// <inheritdoc/>
        public void TransmitCharacterStarted(byte character, bool isFill)
        {
            // A modem only sends while request to send is on (and the line is up).
            if (_requestToSend && _modem.IsConnected)
                _modem.SendByte(character);
        }

        /// <inheritdoc/>
        public int ReceiveBit()
        {
            if (_receiveBitsLeft == 0)
            {
                if (!TryTakeReceivedByte(out byte next))
                {
                    _receiveUnderruns++;
                    return 1; // idle line: mark
                }
                _receiveShift = next;
                _receiveBitsLeft = 8;
            }

            int bit = _receiveShift & 1;   // LSB first (ASSUMPTION, see class remarks)
            _receiveShift >>= 1;
            _receiveBitsLeft--;
            return bit;
        }

        /// <summary>
        /// Put received bytes on the line as if the TCP modem had delivered them. For tests and
        /// for the modem event; safe from any thread.
        /// </summary>
        /// <param name="data">
        /// The bytes.
        /// </param>
        public void Deliver(ReadOnlySpan<byte> data)
        {
            lock (_receiveLock)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    if (_receiveCount == ReceiveRingSize)
                    {
                        _receiveOverflows++;
                        continue;
                    }
                    _receiveRing[(_receiveHead + _receiveCount) % ReceiveRingSize] = data[i];
                    _receiveCount++;
                }
            }
        }

        /// <summary>
        /// Stop listening to the modem (on detach).
        /// </summary>
        public void Detach() => _modem.OnReceivedData -= ModemReceivedData;

        #endregion Public methods

        #region Private methods

        private void ModemReceivedData(byte[] data, int length) => Deliver(new ReadOnlySpan<byte>(data, 0, length));

        private bool TryTakeReceivedByte(out byte value)
        {
            lock (_receiveLock)
            {
                if (_receiveCount == 0)
                {
                    value = 0;
                    return false;
                }
                value = _receiveRing[_receiveHead];
                _receiveHead = (_receiveHead + 1) % ReceiveRingSize;
                _receiveCount--;
                return true;
            }
        }

        #endregion Private methods
    }
}
