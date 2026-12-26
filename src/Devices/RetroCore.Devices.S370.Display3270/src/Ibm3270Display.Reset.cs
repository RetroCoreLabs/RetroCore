//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>The 3270 display station's system reset.</summary>
    public sealed partial class Ibm3270Display : IS370ResettableDevice
    {
        /// <summary>
        /// The channel signals system reset (GA22-7000-4 page 195): status, sense, the busy time
        /// and the local read state are dropped. GA23-0061-2 page 1-20: "Once the display or
        /// printer is placed in alternate mode, operation continues in alternate mode until ...
        /// in locally attached 3270 systems, a system reset sequence occurs. Only these
        /// conditions return the display or printer to the default-value screen-size". As in the
        /// printer, the size change is made by an Erase/Write with WCC 0, the one way the 3270
        /// data stream has (page 1-20), which also clears the buffer; the manual does not say
        /// what a system reset leaves in the buffer, so a screen of the default size is kept.
        /// </summary>
        public void SystemReset()
        {
            _pending = S370UnitStatus.None;
            _sense = 0;
            _busy = false;
            _endExtra = S370UnitStatus.None;
            _transferWaitsForChannelEnd = false;
            _chainForbidden = false;
            _readState = ReadState.Normal;
            _enterData = Array.Empty<byte>();
            _queryReply = Array.Empty<byte>();
            _preparedValid = false;
            _selectExpect = Ibm3274SelectExpect.None;
            _readPosition = 0;
            _attentionDue = false;

            // A read command sent to the client and a query passed on to it belong to operations
            // the reset ended; a record the client sends for them later is taken as a key.
            _solicit = SolicitKind.None;
            _solicitPath = null;
            _queryOutstanding = false;
            if (_model.Rows != _settings.DefaultRows || _model.Columns != _settings.DefaultColumns)
            {
                Span<byte> record = stackalloc byte[2];
                record[0] = Command3270.EraseWrite;
                record[1] = 0;
                if (!ApplyAndForward(record))
                {
                    throw new InvalidOperationException("The 3270 model refused Erase/Write for system reset: " + _modelError);
                }
            }
        }
    }
}
