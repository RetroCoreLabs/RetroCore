//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.S370Channel;
using RetroIO.Protocols.Tn3270;
using ScreenModel = RetroIO.Protocols.Tn3270.Display3270;

namespace RetroCore.Devices.S370.Display3270.Tests
{
    /// <summary>
    /// The channel side of one command: bytes the program writes, and room for what the device
    /// reads back, limited like a CCW count.
    /// </summary>
    internal sealed class FakeDataPath : IS370DataPath
    {
        private readonly byte[] _output;
        private int _taken;
        private readonly int _limit;

        /// <summary>Create a path for a write (bytes given) or a read (count given).</summary>
        /// <param name="output">Bytes the program writes; empty for a read.</param>
        /// <param name="readCount">How many bytes the program takes on a read.</param>
        public FakeDataPath(byte[] output, int readCount = 4096)
        {
            _output = output;
            _limit = readCount;
        }

        /// <summary>Gets what the device put.</summary>
        public List<byte> Input { get; } = new List<byte>();

        /// <inheritdoc/>
        public bool TryTakeByte(out byte value)
        {
            if (_taken < _output.Length)
            {
                value = _output[_taken++];
                return true;
            }

            value = 0;
            return false;
        }

        /// <inheritdoc/>
        public bool TryPutByte(byte value)
        {
            if (Input.Count >= _limit)
            {
                return false;
            }

            Input.Add(value);
            return true;
        }
    }

    /// <summary>
    /// The channel's side of the device's own signals: the late ending of a read that waited for
    /// the client, and status the device raises on its own.
    /// </summary>
    internal sealed class FakeSignals : IS370DeviceSignals
    {
        /// <summary>Gets the endings given with EndOperation, in order.</summary>
        public List<S370UnitStatus> Endings { get; } = new List<S370UnitStatus>();

        /// <inheritdoc/>
        public void EndOperation(S370UnitStatus ending) => Endings.Add(ending);

        /// <inheritdoc/>
        public void StatusPending()
        {
        }
    }

    /// <summary>
    /// An in-memory TN3270 client: its own RetroIO screen model, fed with every record the device
    /// sends, answering what asks for an answer (a Read Buffer, a Read Modified, a Read Partition
    /// Query) the way a real client does, and pressing keys.
    /// </summary>
    internal sealed class FakeStation : IDisplayStationLink, IDisplayStationPeer
    {
        private readonly Ibm3270Display _device;
        private byte[] _lastInbound = Array.Empty<byte>();
        private bool _answered;

        /// <summary>Create the station for a device.</summary>
        /// <param name="device">The device.</param>
        public FakeStation(Ibm3270Display device)
            : this(device, 24, 80)
        {
        }

        /// <summary>Create the station for a device, with the alternate screen size of a larger model.</summary>
        /// <param name="device">The device.</param>
        /// <param name="alternateRows">The model's alternate rows (43 for a 3278-4).</param>
        /// <param name="alternateColumns">The model's alternate columns.</param>
        public FakeStation(Ibm3270Display device, int alternateRows, int alternateColumns)
        {
            _device = device;
            // The station is the display itself, on a local 3274: it answers a query also while its
            // Enter waits for the host (GA23-0061-2 Figure 1-16 part B, page 1-66).
            Terminal = new ScreenModel(24, 80, alternateRows, alternateColumns) { LocalAttachment = true };
            Terminal.InboundRecord += OnTerminalInbound;
        }

        /// <summary>Gets every record the client sent because the device asked (read commands, the query), in order.</summary>
        public List<byte[]> Answers { get; } = new List<byte[]>();

        /// <summary>Gets or sets a value indicating whether the client keeps its answers back (to test the wait).</summary>
        public bool HoldAnswers { get; set; }

        /// <summary>Gets the answer held back while <see cref="HoldAnswers"/> was set, or null.</summary>
        public byte[]? HeldAnswer { get; private set; }

        /// <summary>Gets the record the client sent for the last key the operator pressed.</summary>
        public byte[] LastKeyRecord { get; private set; } = Array.Empty<byte>();

        /// <summary>Gets the client's screen.</summary>
        public ScreenModel Terminal { get; }

        /// <summary>Gets or sets the server address the client is said to have connected to (empty: not known).</summary>
        public string ServerEndPoint { get; set; } = string.Empty;

        /// <summary>Gets or sets the client's address (empty: not known).</summary>
        public string ClientEndPoint { get; set; } = string.Empty;

        /// <summary>Gets or sets the client's terminal type (empty: none given).</summary>
        public string TerminalType { get; set; } = string.Empty;

        /// <inheritdoc/>
        public int Model { get; set; }

        /// <summary>
        /// The text of one row of the client's screen: a field attribute position and a null show
        /// as a blank, as on a real display; other bytes in code page 037.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <returns>The row's text, trailing blanks kept.</returns>
        public string RowText(int row) => ScreenText.Row(Terminal, row);

        /// <summary>Gets every record the device sent, in order.</summary>
        public List<byte[]> Sent { get; } = new List<byte[]>();

        /// <inheritdoc/>
        public void SendRecord(ReadOnlySpan<byte> record)
        {
            Sent.Add(record.ToArray());
            _answered = false;
            Terminal.ProcessOutbound(record);
            if (_answered)
            {
                // A real client answers a read command or a query at once.
                Answers.Add(_lastInbound);
                if (HoldAnswers)
                {
                    HeldAnswer = _lastInbound;
                }
                else
                {
                    _device.StationRecord(_lastInbound);
                }
            }
        }

        /// <summary>Send the answer held back.</summary>
        public void ReleaseAnswer()
        {
            byte[] held = HeldAnswer!;
            HeldAnswer = null;
            _device.StationRecord(held);
        }

        /// <summary>The operator presses an AID key; the client sends its reply to the device.</summary>
        /// <param name="aid">The AID.</param>
        /// <returns>False when the client's keyboard refused the key.</returns>
        public bool Press(byte aid)
        {
            _lastInbound = Array.Empty<byte>();
            if (!Terminal.Attention(aid))
            {
                return false;
            }

            LastKeyRecord = _lastInbound;
            _device.StationRecord(_lastInbound);
            return true;
        }

        /// <summary>The client's model built an inbound record.</summary>
        /// <param name="record">The record.</param>
        private void OnTerminalInbound(ReadOnlySpan<byte> record)
        {
            _lastInbound = record.ToArray();
            _answered = true;
        }
    }

    /// <summary>Reads a 3270 screen model as text.</summary>
    internal static class ScreenText
    {
        /// <summary>
        /// The text of one row: a field attribute position and a null show as a blank, as on a real
        /// display; other bytes in code page 037.
        /// </summary>
        /// <param name="screen">The screen.</param>
        /// <param name="row">The row.</param>
        /// <returns>The row's text.</returns>
        public static string Row(ScreenModel screen, int row)
        {
            char[] text = new char[screen.Columns];
            for (int c = 0; c < screen.Columns; c++)
            {
                int address = (row * screen.Columns) + c;
                byte b = screen.GetByte(address);
                text[c] = screen.IsFieldAttribute(address) || b == 0 ? ' ' : CodePage.Cp037.ToUnicode(b);
            }

            return new string(text);
        }
    }
}
