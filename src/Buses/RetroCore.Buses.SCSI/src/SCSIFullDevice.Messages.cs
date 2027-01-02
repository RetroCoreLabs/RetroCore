//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The message system of a SCSI target: the MESSAGE OUT phase and what each message does.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
//
// What this target does with a message from the initiator:
//
//   IDENTIFY (80h-FFh)            keeps the unit number for the command
//   ABORT (06h)                   drops the command, BUS FREE, no status
//   BUS DEVICE RESET (0Ch)        hard reset of the target, BUS FREE
//   NO OPERATION (08h)            nothing
//   MESSAGE REJECT (07h)          nothing: the target sends no message an initiator may refuse
//   INITIATOR DETECTED ERROR (05h)   ends the command with CHECK CONDITION, ABORTED COMMAND
//   MESSAGE PARITY ERROR (09h)    sends its last message again
//   any other, also every extended and every two-byte message
//                                 taken whole, then answered with MESSAGE REJECT

namespace RetroCore.Buses.SCSI
{
    public partial class SCSIFullDevice
    {
        // The place a MESSAGE OUT phase broke into, or IDLE when it followed the selection.
        private ConnectionState _resume;

        // True until the first message after the selection has been looked at.
        private bool _firstMessage;

        // True while the MESSAGE IN phase sends a MESSAGE REJECT, not a step of the line.
        private bool _rejecting;

        // True from a message byte with bad parity until ATN has gone false.
        private bool _messageHasBadParity;

        // True when the initiator asked for the last message again.
        private bool _sendMessageAgain;

        // The message that is coming in: its first byte, the number of its bytes (0 while that is
        // not known yet) and the number that have come.
        private byte _messageFirstByte;
        private int _messageLength;
        private int _messageCount;

        // Sets the message system up for a new connection.
        private void BeginMessages()
        {
            _resume = ConnectionState.Idle;
            _firstMessage = false;
            _rejecting = false;
            _sendMessageAgain = false;
            _identifyHasBadBits = false;
            _messageHasBadParity = false;
            _messageCount = 0;
        }

        private void BeginMessageOut()
        {
            _messageCount = 0;
            SetPlace(ConnectionState.MessageOut);
            BeginByte();
        }

        // One byte of a message has come (ACK has risen).
        private void MessageByteCame(byte data, bool badParity)
        {
            if (badParity || _messageHasBadParity)
            {
                // After a parity error the target may leave the rest of the messages of this
                // ATN condition alone (S2 6.2.1, p.47).
                _messageHasBadParity = true;
                return;
            }

            if (_messageCount == 0)
            {
                // The first byte tells the length (S2 6.5, Table 9, p.52): 01h begins an extended
                // message, 20h to 2Fh a message of two bytes, every other value is a message of
                // one byte.
                _messageFirstByte = data;
                if (data == (byte)SCSIMessages.ExtendedMessage)
                {
                    _messageLength = 0;
                }
                else
                {
                    _messageLength = data >= 0x20 && data <= 0x2F ? 2 : 1;
                }
            }
            else if (_messageCount == 1 && _messageFirstByte == (byte)SCSIMessages.ExtendedMessage)
            {
                // The second byte of an extended message counts the bytes after it, and 0 stands
                // for 256 (S2 6.5, Table 11, p.54; S1 5.5.3, p.47).
                _messageLength = (data == 0 ? 256 : data) + 2;
            }

            _messageCount++;
        }

        // The handshake of a message byte is over (ACK has fallen).
        private void MessageByteDone(uint lines)
        {
            if (_messageHasBadParity)
            {
                // The target shows that it wants the messages again by raising REQ in the
                // MESSAGE OUT phase once more after ATN has gone false, before any other phase;
                // the initiator then sends all of them again (S2 6.1.9.2, p.46).
                if ((lines & Attention) == 0)
                {
                    _messageHasBadParity = false;
                    _messageCount = 0;
                }

                BeginByte();
                return;
            }

            bool whole = _messageLength != 0 && _messageCount >= _messageLength;
            if (!whole && (lines & Attention) != 0)
            {
                // More bytes of this message follow; they stay in this phase (S2 6.5, p.52).
                BeginByte();
                return;
            }

            _messageCount = 0;
            bool first = _firstMessage;
            _firstMessage = false;
            byte message = _messageFirstByte;

            if ((message & 0x80) != 0)
            {
                Identify(message, lines);
                return;
            }

            if (message == (byte)SCSIMessages.Abort)
            {
                // ABORT: the command of this initiator is dropped, with its data and status, and
                // the target goes to BUS FREE (S2 6.6.1, p.55; S1 5.5.2, p.45-46). It also ends a
                // contingent allegiance (S2 7.6, p.78).
                if (HoldsAllegianceFor(State.InitiatorId))
                {
                    ClearSense();
                    _allegiance = NoAllegiance;
                }

                ReleaseBus();
                return;
            }

            if (message == (byte)SCSIMessages.BusDeviceReset)
            {
                // BUS DEVICE RESET: the hard reset of this one target, then BUS FREE; unit
                // attention for all initiators follows from the reset (S2 6.6.3, p.56).
                DeviceReset();
                BusWasReset();
                return;
            }

            if (first)
            {
                // The first message after the selection must be IDENTIFY, ABORT or
                // BUS DEVICE RESET; on any other the target goes to BUS FREE (S2 6.5, p.54).
                ReleaseBus();
                return;
            }

            switch ((SCSIMessages)message)
            {
                case SCSIMessages.NoOperation:
                case SCSIMessages.MessageReject:
                    MessageTaken(lines);
                    return;

                case SCSIMessages.InitiatorDetectedError:
                    // The initiator saw an error that the target may answer with a retry
                    // (S2 6.6.10, p.59). This target has no retry. It ends the command with
                    // CHECK CONDITION, ABORTED COMMAND and the additional sense code the standard
                    // has for this message (S2 Table 71, p.122); that choice of ending is this
                    // program's own, the standard names none.
                    State.ClearSteps();
                    ReportCheckCondition(SenseKey.AbortedCommand, SCSIAdditionalSenseCodes.InitiatorDetectedErrorMessageReceived, null);
                    _resume = ConnectionState.TakeNextStep;
                    MessageTaken(lines);
                    return;

                case SCSIMessages.MessageParityError:
                    if (_resume == ConnectionState.MessageIn)
                    {
                        // The initiator got the last message byte with bad parity: the target
                        // sends the whole message again (S2 6.6.13, p.59).
                        _sendMessageAgain = true;
                        MessageTaken(lines);
                    }
                    else
                    {
                        // Under any other circumstance the message is a catastrophic error, and
                        // the target lets go of BSY (S2 6.6.13, p.59).
                        ReleaseBus();
                    }

                    return;

                default:
                    // A message this target has not, or a message that stopped before its last
                    // byte. MESSAGE REJECT goes out in a MESSAGE IN phase before the target asks
                    // for another message byte (S2 6.6.14, p.59; S1 5.5.2, p.46). This is also the
                    // answer to a request for synchronous or wide transfer, and it means
                    // asynchronous, eight bits wide (S2 6.6.21, p.62-63; S1 5.5.5, p.49-50).
                    _rejecting = true;
                    _messageByte = (byte)SCSIMessages.MessageReject;
                    SetPlace(ConnectionState.MessageIn);
                    BeginByte();
                    return;
            }
        }

        private void Identify(byte message, uint lines)
        {
            // A second IDENTIFY that names another unit in the same connection: BUS FREE
            // (S2 6.6.7, p.57).
            if (State.IdentifyMessage != 0 && ((State.IdentifyMessage ^ message) & 0x07) != 0)
            {
                ReleaseBus();
                return;
            }

            // Bits 2 to 0 are the unit; bit 6 says the initiator allows a disconnect, which this
            // target never does. Bits 5 to 3 are reserved in S1 (5.5.2, p.47). In S2 bit 5 picks a
            // target routine and bits 4 and 3 are reserved (6.6.7, p.57); this target has no
            // routines. A set bit among the three is answered with CHECK CONDITION when the
            // command has come, which S2 6.6.7 allows beside MESSAGE REJECT.
            State.IdentifyMessage = message;
            _identifyHasBadBits = (message & 0x38) != 0;
            MessageTaken(lines);
        }

        // A whole message has been dealt with.
        private void MessageTaken(uint lines)
        {
            if ((lines & Attention) != 0)
            {
                // ATN still true: the initiator has another message (S1 5.1.9.2, p.38).
                BeginMessageOut();
            }
            else
            {
                MessageOutOver();
            }
        }

        // The MESSAGE REJECT byte has gone out.
        private void RejectSent(uint lines)
        {
            _rejecting = false;

            // With ATN still true the target goes back to MESSAGE OUT, and the initiator starts
            // there with the first byte of a message (S2 6.6.14, p.59).
            MessageTaken(lines);
        }

        // ATN is false and the last message is dealt with: the target goes on.
        private void MessageOutOver()
        {
            ConnectionState place = _resume;
            _resume = ConnectionState.Idle;

            if (place == ConnectionState.Idle)
            {
                // The MESSAGE OUT phase followed the selection: the command comes next.
                BeginCommand();
                return;
            }

            // Back to where the attention condition broke in (S2 6.2.1, p.48).
            SetPlace(place);
            if (_sendMessageAgain)
            {
                _sendMessageAgain = false;
                BeginByte();
            }
            else
            {
                GoOn(place);
            }
        }
    }
}
