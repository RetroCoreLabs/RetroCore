//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The command of a SCSI target: its bytes, the checks every target makes before a command is
// carried out, and the few commands the base carries out itself.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
//
// Before the device type sees a command, in this order:
//
//   another initiator holds the sense data      BUSY
//   not REQUEST SENSE                           the sense data of the last command is cleared
//   a command byte had bad parity               CHECK CONDITION, ABORTED COMMAND
//   group without a known length                CHECK CONDITION, invalid operation code
//   IDENTIFY had a reserved bit set             CHECK CONDITION, invalid bits in IDENTIFY
//   link or flag bit set                        CHECK CONDITION, invalid field in CDB
//   the unit is not there                       INQUIRY answers "no device"; REQUEST SENSE says
//                                               why; any other command CHECK CONDITION
//   unit attention waits for this initiator     INQUIRY is carried out; REQUEST SENSE reports
//                                               it; any other command CHECK CONDITION

namespace RetroCore.Buses.SCSI
{
    public partial class SCSIFullDevice
    {
        // Byte 0 of the INQUIRY data for a unit the target has not: peripheral qualifier 011b
        // and device type 1Fh (S2 8.2.5.1, p.97).
        private const byte InquiryNoUnit = 0x7F;

        // Every bit of _unitAttention: one for each SCSI ID.
        private const byte AllInitiators = 0xFF;

        // The value of _allegiance when no initiator is owed sense data.
        private const int NoAllegiance = -2;

        private bool _holdsUnitAttention = true;

        // What the unit attention condition that waits is about: additional sense code and
        // qualifier.
        private SCSIAdditionalSenseCodes _unitAttentionCode = SCSIAdditionalSenseCodes.PowerOnResetOrBusDeviceResetOccurred;

        // One bit for each initiator that has not been told of the unit attention condition yet.
        private byte _unitAttention;

        // The SCSI ID of the initiator the sense data is kept for (-1: an initiator that did not
        // show its ID), or NoAllegiance.
        private int _allegiance = NoAllegiance;

        // True when the first byte of the command is of a group whose length nobody knows.
        private bool _groupHasNoLength;

        // True when a byte of the command came with bad parity.
        private bool _commandHasBadParity;

        // True when the IDENTIFY message of this connection had a reserved bit set.
        private bool _identifyHasBadBits;

        // True while the first byte of the INQUIRY data for a missing unit is still to go out.
        private bool _inquiryOfMissingUnit;

        /// <summary>
        /// Gets or sets a value indicating whether the target holds unit attention conditions.
        /// </summary>
        /// <value>
        /// True, the value at start: as the standard has it (S2 7.9, p.83; S1 6.1.3, p.52-53),
        /// after power-on, after every reset, and when the device type says its unit needs
        /// attention. False for a drive that must never stop a command for unit attention;
        /// setting false also drops a condition that waits.
        /// </value>
        public bool UnitAttention
        {
            get => _holdsUnitAttention;
            set
            {
                _holdsUnitAttention = value;
                if (!value)
                {
                    _unitAttention = 0;
                }
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the target answers a command for a unit it has
        /// not in the way of the standard.
        /// </summary>
        /// <value>
        /// True, the value at start: as the standard has it (S2 7.5.3, p.75). False for a drive
        /// that must take a command whatever unit it names.
        /// </value>
        public bool ChecksLogicalUnit { get; set; } = true;

        /// <summary>
        /// Gets a value indicating whether a unit attention condition waits for some initiator.
        /// </summary>
        internal bool UnitAttentionWaits => _unitAttention != 0;

        /// <summary>
        /// Carries out the command in the main store and lines up the steps of its answer. A
        /// device type overrides this and hands the commands it does not know to this one.
        /// </summary>
        /// <remarks>
        /// The base knows TEST UNIT READY, REZERO UNIT and REQUEST SENSE. Every other command
        /// ends with CHECK CONDITION, ILLEGAL REQUEST, invalid command operation code.
        /// </remarks>
        public virtual void ExecuteCommand()
        {
            switch ((SCSICommands)MainStore[0])
            {
                case SCSICommands.TestUnitReady:
                    if (HasMedia())
                    {
                        CompleteWithStatus(SCSIStatus.Good);
                    }
                    else
                    {
                        ReportMediumNotPresent();
                    }

                    break;

                case SCSICommands.RezeroUnit:
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.RequestSense:
                    AnswerRequestSense((byte)GetLogicalUnit(MainStore[1] >> 5));
                    break;

                default:
                    ReportUnknownCommand();
                    break;
            }
        }

        /// <summary>
        /// Gives the number of bytes of a command from its first byte.
        /// </summary>
        /// <param name="operationCode">
        /// The first byte of the command. Its top three bits are the group.
        /// </param>
        /// <returns>
        /// Group 0: 6. Groups 1 and 2: 10. Group 5: 12 (S2 7.2.1, p.69; S1 6.2.1, p.53 has group 2
        /// reserved). Groups 3 and 4 are reserved: the base answers 0 for them, "not known".
        /// Groups 6 and 7 are the vendor's own and no document gives them a length; the base
        /// answers 6, the length of the vendor commands of the drives built on it. A device type
        /// with other vendor commands overrides this and gives their lengths.
        /// </returns>
        protected internal virtual int CommandLength(byte operationCode)
        {
            switch (operationCode >> 5)
            {
                case 0:
                    return 6;
                case 1:
                case 2:
                    return 10;
                case 5:
                    return 12;
                case 6:
                case 7:
                    return 6;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Says whether the target has a logical unit.
        /// </summary>
        /// <param name="lun">
        /// The unit number, 0 to 7.
        /// </param>
        /// <returns>
        /// True for unit 0 in the base: a target of this type is one unit.
        /// </returns>
        protected internal virtual bool HasLogicalUnit(int lun)
        {
            return lun == 0;
        }

        /// <summary>
        /// Starts a unit attention condition for every initiator (S2 7.9, p.83): after a reset,
        /// or when the medium may have been changed.
        /// </summary>
        /// <param name="code">
        /// What it is about: the additional sense code and qualifier the initiators are told.
        /// </param>
        internal void RaiseUnitAttention(SCSIAdditionalSenseCodes code)
        {
            if (_holdsUnitAttention)
            {
                _unitAttention = AllInitiators;
                _unitAttentionCode = code;
            }
        }

        /// <summary>
        /// Gives the unit number of the present command.
        /// </summary>
        /// <param name="unitInCommand">
        /// The number to answer when no IDENTIFY message came: the caller passes the three bits
        /// from byte 1 of the command.
        /// </param>
        /// <returns>
        /// The unit of the IDENTIFY message when one came, since it then counts and the bits in the
        /// command do not (S2 7.2.2, p.70; S1 6.2.2, p.56); else <paramref name="unitInCommand"/>.
        /// </returns>
        internal int GetLogicalUnit(int unitInCommand)
        {
            return State.IdentifyMessage != 0 ? State.IdentifyMessage & 0x07 : unitInCommand;
        }

        /// <summary>
        /// Ends the present command as one the target does not know: CHECK CONDITION,
        /// ILLEGAL REQUEST, invalid command operation code (S2 Table 71, p.122).
        /// </summary>
        internal void ReportUnknownCommand()
        {
            if (ScsiTrace)
            {
                LogMasked(LogMask.Unsupported, $"command {MainStore[0]:X2}h is not known");
            }

            ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidCommandOperationCode, null);
        }

        private void BeginCommand()
        {
            State.CommandPosition = 0;
            State.CommandLength = 0;
            _groupHasNoLength = false;
            _commandHasBadParity = false;
            SetPlace(ConnectionState.Command);
            BeginByte();
        }

        // One byte of the command has come (ACK has risen).
        private void CommandByteCame(byte data)
        {
            if (State.CommandPosition == 0)
            {
                int length = CommandLength(data);
                if (length <= 0)
                {
                    // Nobody knows how many bytes follow. The target takes no more of them and
                    // ends the command; it may leave the COMMAND phase after a part of the
                    // command bytes, as the initiator follows the phase the target sets.
                    _groupHasNoLength = true;
                    length = 1;
                }

                State.CommandLength = length;
            }

            TakeReceivedByte(TargetStore.Main, State.CommandPosition++, data);
        }

        // The last byte of the command has been acknowledged.
        private void CommandCame()
        {
            OnCommand?.Invoke(MainStore.Bytes, State.CommandLength);

            if (ScsiTrace)
            {
                LogMasked(LogMask.Command, $"command {MainStore[0]:X2}h, {State.CommandLength} bytes");
            }

            SetPlace(ConnectionState.CommandDelay);
            State.WaitClocks = ClocksBeforeAnswer();
            if (State.WaitClocks == 0)
            {
                CarryOutCommand();
            }
        }

        private void CarryOutCommand()
        {
            State.ClearSteps();
            if (AnswersBeforeTheDeviceType())
            {
                ExecuteCommand();
            }

            NextStep();
        }

        // Makes the checks every target makes. False when the command is answered already and
        // the device type must not see it.
        private bool AnswersBeforeTheDeviceType()
        {
            SCSICommands command = (SCSICommands)MainStore[0];
            int initiator = State.InitiatorId;

            if (_allegiance != NoAllegiance)
            {
                // Sense data is kept for one initiator. A target that cannot keep it for each
                // initiator apart answers the others BUSY meanwhile (S2 7.6, p.78).
                if (!HoldsAllegianceFor(initiator))
                {
                    CompleteWithStatus(SCSIStatus.Busy);
                    return false;
                }

                // Any next command of that initiator ends the keeping (S2 7.6, p.78).
                _allegiance = NoAllegiance;
            }

            if (!KeepsSenseAt((byte)command))
            {
                // Sense data is cleared when any later command comes; REQUEST SENSE sends it
                // first and clears it then (S2 8.2.14, p.113; S1 7.1.2, p.63).
                ClearSense();
            }

            if (_commandHasBadParity)
            {
                // A command that came with bad parity is not carried out. This target has no
                // retry, so the command ends with CHECK CONDITION, ABORTED COMMAND, SCSI parity
                // error (47h 00h, S2 Table 71, p.123).
                ReportCheckCondition(SenseKey.AbortedCommand, SCSIAdditionalSenseCodes.ScsiParityError, null);
                return false;
            }

            if (_groupHasNoLength)
            {
                ReportUnknownCommand(command);
                return false;
            }

            if (_identifyHasBadBits)
            {
                ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidBitsInIdentifyMessage, null);
                return false;
            }

            // The control byte is the last byte: bit 0 is link, bit 1 is flag. A target that has
            // no linked commands ends a command with either bit set with CHECK CONDITION,
            // ILLEGAL REQUEST (S2 7.2.7, p.71; S1 6.2.6, p.57-58).
            if ((MainStore[State.CommandLength - 1] & 0x03) != 0)
            {
                ReportInvalidCommandField();
                return false;
            }

            int lun = GetLogicalUnit(MainStore[1] >> 5);
            if (ChecksLogicalUnit && !HasLogicalUnit(lun))
            {
                // A unit the target has not (S2 7.5.3, p.75).
                if (command == SCSICommands.Inquiry)
                {
                    _inquiryOfMissingUnit = true;
                    return true;
                }

                if (command == SCSICommands.RequestSense)
                {
                    StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.LogicalUnitNotSupported);
                    return true;
                }

                ReportUnsupportedUnit(command, (byte)lun);
                return false;
            }

            if (OwesUnitAttentionTo(initiator))
            {
                // Unit attention (S2 7.9, p.83; S1 6.1.3, p.52-53).
                if (command == SCSICommands.Inquiry)
                {
                    // Carried out; the condition stays.
                    return true;
                }

                UnitAttentionToldTo(initiator);
                if (command == SCSICommands.RequestSense)
                {
                    // The standard lets the target report the unit attention here and clear it.
                    // A device type that has put its own unit attention bytes into the sense
                    // store keeps them.
                    if ((SenseStore[2] & 0x0F) != (int)SenseKey.UnitAttention)
                    {
                        WriteSenseStore(false, false, 0, (int)SenseKey.UnitAttention, (int)((uint)_unitAttentionCode >> 8), (int)((uint)_unitAttentionCode & 0xFF), 0);
                    }

                    return true;
                }

                // Any other command is not carried out.
                WriteSenseStore(false, false, 0, (int)SenseKey.UnitAttention, (int)((uint)_unitAttentionCode >> 8), (int)((uint)_unitAttentionCode & 0xFF), 0);
                CompleteWithStatus(SCSIStatus.CheckCondition);
                return false;
            }

            return true;
        }

        // A status byte is about to go out.
        private void StatusGoesOut(byte status)
        {
            if (status == (byte)SCSIStatus.CheckCondition || status == (byte)SCSIStatus.CommandTerminated)
            {
                // From here the sense data is kept for this initiator: the contingent allegiance
                // condition (S2 7.6, p.78).
                _allegiance = State.InitiatorId;
            }

            if (_senseWasGiven && status == (byte)SCSIStatus.Good)
            {
                // The sense data has gone to the initiator in the DATA IN phase before this
                // status: it is cleared now (S2 8.2.14, p.113).
                ClearSense();
            }

            if (ScsiTrace)
            {
                LogMasked(LogMask.Command, $"status {status:X2}h");
            }
        }

        // True when the sense data is kept for this initiator. An initiator that did not show its
        // ID at selection is alone on the bus (S1 5.1.3.4, p.33), so it is always the one.
        private bool HoldsAllegianceFor(int initiator)
        {
            return _allegiance != NoAllegiance && (_allegiance == initiator || _allegiance < 0 || initiator < 0);
        }

        private bool OwesUnitAttentionTo(int initiator)
        {
            return initiator < 0 ? _unitAttention != 0 : (_unitAttention & (1 << initiator)) != 0;
        }

        private void UnitAttentionToldTo(int initiator)
        {
            if (initiator < 0)
            {
                // The one initiator of a bus where it does not show its ID.
                _unitAttention = 0;
            }
            else
            {
                _unitAttention &= (byte)~(1 << initiator);
            }
        }
    }
}
