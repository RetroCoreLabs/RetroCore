//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The sense data of a SCSI target: the store, the ready-made reports, and REQUEST SENSE.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
//
// The sense store holds the extended sense data of S2 8.2.14, Table 65, p.114:
//
//   byte 0      bit 7 valid (the information field holds what the standard defines);
//               bits 6-0 the error code, 70h for the present command, 71h for a deferred error
//   byte 1      segment number (not used here)
//   byte 2      bit 7 filemark, bit 6 end of medium, bit 5 incorrect length; bits 3-0 sense key
//   bytes 3-6   information, 32 bits, highest byte first
//   byte 7      additional sense length: the number of bytes that follow, 10
//   bytes 8-11  command-specific information (not used here)
//   byte 12     additional sense code
//   byte 13     additional sense code qualifier
//   bytes 14-17 field replaceable unit, sense-key specific (not used here)

namespace RetroCore.Buses.SCSI
{
    public partial class SCSIFullDevice
    {
        /// <summary>
        /// The number of bytes of the extended sense data a target must be able to send
        /// (S2 8.2.14, p.113).
        /// </summary>
        internal const int ExtendedSenseLength = 18;

        /// <summary>
        /// The number of bytes of the non-extended sense data (S1 7.1.2.1, Table 7-4, p.64).
        /// </summary>
        internal const int NonExtendedSenseLength = 4;

        private const byte SenseValid = 0x80;
        private const byte SenseFilemark = 0x80;
        private const byte SenseEndOfMedium = 0x40;
        private const byte SenseIncorrectLength = 0x20;

        // A field and not a property: it is read for every byte of sense data.

        /// <summary>
        /// The sense store: the 18 bytes of extended sense data kept for the initiator.
        /// </summary>
        internal ByteStore SenseStore = new ByteStore(ExtendedSenseLength);

        // True from the moment a REQUEST SENSE has lined up the sense store itself as its answer
        // until the store is written again.
        private bool _senseWasGiven;

        // What a REQUEST SENSE sends in the layout of the drive: a copy of the sense data in the layout of the drive, made
        // before the store is cleared. 255 bytes is the most an allocation length can ask for.
        private readonly ByteStore _senseAnswer = new ByteStore(255);

        /// <summary>
        /// Gets or sets a value indicating whether the base answers REQUEST SENSE with the four
        /// bytes of non-extended sense data.
        /// </summary>
        /// <value>
        /// False, the value at start: the 18 bytes of extended sense data. True for a drive of the
        /// older kind (S1 7.1.2.1, p.64); an allocation length of 0 then asks for the four bytes
        /// (S1 7.1.2, p.63), and <see cref="NonExtendedErrorCode"/> gives byte 0.
        /// </value>
        public bool NonExtendedSense { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether an allocation length of 0 in REQUEST SENSE
        /// asks for four bytes.
        /// </summary>
        /// <value>
        /// False, the value at start: 0 asks for no bytes, as in S2 (7.2.6, p.70). True for a
        /// SCSI-1 drive: 0 asks for four bytes there (S1 7.1.2, p.63).
        /// </value>
        public bool SenseAllocationZeroIsFour { get; set; }

        /// <summary>
        /// Says whether a command leaves the sense data of an earlier command in the store.
        /// </summary>
        /// <param name="operationCode">
        /// The first byte of the command that has come.
        /// </param>
        /// <returns>
        /// True for REQUEST SENSE only in the base: every other command clears the sense data
        /// (S2 8.2.14, p.113). A drive whose manual has another rule overrides this.
        /// </returns>
        protected internal virtual bool KeepsSenseAt(byte operationCode)
        {
            return operationCode == (byte)SCSICommands.RequestSense;
        }

        /// <summary>
        /// Gives the error class and the error code of non-extended sense data for what the sense
        /// store holds.
        /// </summary>
        /// <returns>
        /// The class in bits 6 to 4 and the code in bits 3 to 0. Both are the vendor's own
        /// (S1 7.1.2.1, p.64), so the base has none and answers 0; a drive overrides this with the
        /// codes of its manual.
        /// </returns>
        protected internal virtual byte NonExtendedErrorCode()
        {
            return 0;
        }

        /// <summary>
        /// Stores sense data with no information: the valid bit is 0 (S2 8.2.14, p.114: the bit says
        /// that the information field holds what the standard defines for it).
        /// </summary>
        /// <param name="deferred">
        /// True for a deferred error (error code 71h).
        /// </param>
        /// <param name="key">
        /// The sense key.
        /// </param>
        /// <param name="asc">
        /// The additional sense code.
        /// </param>
        /// <param name="ascq">
        /// The additional sense code qualifier.
        /// </param>
        internal void StoreSense(bool deferred, SenseKey key, int asc = 0, int ascq = 0)
        {
            WriteSenseStore(false, deferred, 0, (int)key, asc, ascq, 0);
            UnitAttentionStoredWhileIdle(key, (SCSIAdditionalSenseCodes)((asc << 8) | (ascq & 0xFF)));
        }

        /// <summary>
        /// Stores sense data whose information field says nothing: the valid bit is 0.
        /// </summary>
        /// <param name="key">
        /// The sense key.
        /// </param>
        /// <param name="code">
        /// The additional sense code and qualifier.
        /// </param>
        internal void StoreSenseWithoutInformation(SenseKey key, SCSIAdditionalSenseCodes code)
        {
            WriteSenseStore(false, false, 0, (int)key, (int)((uint)code >> 8), (int)((uint)code & 0xFF), 0);
            UnitAttentionStoredWhileIdle(key, code);
        }

        /// <summary>
        /// Drops sense data that belongs to an earlier command: the store then says NO SENSE, no
        /// additional sense information. A device type calls this when a command has come.
        /// </summary>
        /// <remarks>
        /// Sense data lives until REQUEST SENSE has fetched it or another command comes
        /// (S2 8.2.14, p.113). So for a command that does not keep it (<see cref="KeepsSenseAt"/>)
        /// the store is cleared, and for REQUEST SENSE it is cleared only when an earlier
        /// REQUEST SENSE has been given it already. On a bus the base does all of this itself
        /// before a command reaches the device type; the call is for a device type whose
        /// <see cref="ExecuteCommand"/> is driven directly.
        /// </remarks>
        internal void ForgetOldSense()
        {
            if (!KeepsSenseAt(MainStore[0]) || _senseWasGiven)
            {
                ClearSense();
            }
        }

        /// <summary>
        /// Stores sense data and ends the present command with CHECK CONDITION.
        /// </summary>
        /// <param name="key">
        /// The sense key.
        /// </param>
        /// <param name="code">
        /// The additional sense code and qualifier.
        /// </param>
        /// <param name="data">
        /// The flags and the information field, or null: there is then no information, and the
        /// valid bit is 0.
        /// </param>
        internal void ReportCheckCondition(SenseKey key, SCSIAdditionalSenseCodes code, SenseDetails? data = null)
        {
            int asc = (int)((uint)code >> 8);
            int ascq = (int)((uint)code & 0xFF);
            if (data == null)
            {
                WriteSenseStore(false, false, 0, (int)key, asc, ascq, 0);
            }
            else
            {
                int flags = (data.Filemark ? SenseFilemark : 0) | (data.EndOfMedium ? SenseEndOfMedium : 0) | (data.IncorrectLength ? SenseIncorrectLength : 0);
                WriteSenseStore(!data.InformationInvalid, data.Deferred, flags, (int)key, asc, ascq, data.Information);
            }

            CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        /// <summary>
        /// Reports a command for a unit the target has not: ILLEGAL REQUEST, logical unit not
        /// supported (S2 7.5.3, p.75).
        /// </summary>
        /// <param name="command">
        /// The command, for the log.
        /// </param>
        /// <param name="lun">
        /// The unit, for the log.
        /// </param>
        internal void ReportUnsupportedUnit(SCSICommands command, byte lun)
        {
            if (ScsiTrace)
            {
                LogMasked(LogMask.Unsupported, $"command {(byte)command:X2}h for unit {lun}, which is not there");
            }

            ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.LogicalUnitNotSupported, null);
        }

        /// <summary>
        /// Reports a unit the target has not: ILLEGAL REQUEST, logical unit not supported.
        /// </summary>
        internal void ReportUnsupportedUnit()
        {
            ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.LogicalUnitNotSupported, null);
        }

        /// <summary>
        /// Reports a command the target does not know: ILLEGAL REQUEST, invalid command operation
        /// code.
        /// </summary>
        /// <param name="command">
        /// The command, for the log.
        /// </param>
        internal void ReportUnknownCommand(SCSICommands command)
        {
            if (ScsiTrace)
            {
                LogMasked(LogMask.Unsupported, $"command {(byte)command:X2}h is not known");
            }

            ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidCommandOperationCode, null);
        }

        /// <summary>
        /// Reports a bad field in the command: ILLEGAL REQUEST, invalid field in CDB.
        /// </summary>
        internal void ReportInvalidCommandField()
        {
            ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb, null);
        }

        /// <summary>
        /// Reports a bad field in the parameters a command brought: ILLEGAL REQUEST, invalid field
        /// in parameter list.
        /// </summary>
        internal void ReportInvalidParameterField()
        {
            ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInParameterList, null);
        }

        /// <summary>
        /// Reports a parameter list of a wrong length: ILLEGAL REQUEST, parameter list length
        /// error.
        /// </summary>
        internal void ReportParameterListLengthError()
        {
            ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.ParameterListLengthError, null);
        }

        /// <summary>
        /// Reports that the target cannot save parameters: ILLEGAL REQUEST, saving parameters not
        /// supported.
        /// </summary>
        internal void ReportSavingNotSupported()
        {
            ReportCheckCondition(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.SavingParametersNotSupported, null);
        }

        /// <summary>
        /// Reports that no medium is in: NOT READY, medium not present.
        /// </summary>
        internal void ReportMediumNotPresent()
        {
            ReportCheckCondition(SenseKey.NotReady, SCSIAdditionalSenseCodes.MediumNotPresent, null);
        }

        /// <summary>
        /// Reports that the medium may have been changed: UNIT ATTENTION, not ready to ready
        /// transition.
        /// </summary>
        internal void ReportMediumChanged()
        {
            ReportCheckCondition(SenseKey.UnitAttention, SCSIAdditionalSenseCodes.NotReadyToReadyTransitionMediumMayHaveChanged, null);
        }

        /// <summary>
        /// Reports a write to a protected medium: DATA PROTECT, write protected.
        /// </summary>
        internal void ReportWriteProtected()
        {
            ReportCheckCondition(SenseKey.DataProtect, SCSIAdditionalSenseCodes.WriteProtected, null);
        }

        /// <summary>
        /// Reports a read that failed: MEDIUM ERROR, unrecovered read error.
        /// </summary>
        internal void ReportReadFailure()
        {
            ReportCheckCondition(SenseKey.MediumError, SCSIAdditionalSenseCodes.UnrecoveredReadError, null);
        }

        /// <summary>
        /// Reports a write that failed: MEDIUM ERROR, write error.
        /// </summary>
        internal void ReportWriteFailure()
        {
            ReportCheckCondition(SenseKey.MediumError, SCSIAdditionalSenseCodes.WriteError, null);
        }

        /// <summary>
        /// Reports an erase that failed: MEDIUM ERROR, erase failure.
        /// </summary>
        internal void ReportEraseFailure()
        {
            ReportCheckCondition(SenseKey.MediumError, SCSIAdditionalSenseCodes.EraseFailure, null);
        }

        // The six reports below are a tape's. The additional sense codes are those of S2 Table 71,
        // p.121-124. Which sense key and which of the three bits go with each is as the tape
        // drives built on this base report them; that was not checked against a document here
        // and belongs to the description of the tapes.

        /// <summary>
        /// Reports a filemark met while reading or spacing: the filemark bit, NO SENSE, filemark
        /// detected.
        /// </summary>
        /// <param name="info">
        /// The information field: what was asked for and not done.
        /// </param>
        /// <param name="eom">
        /// True to set the end-of-medium bit as well.
        /// </param>
        internal void ReportFilemark(int info, bool eom)
        {
            WriteSenseStore(true, false, SenseFilemark | (eom ? SenseEndOfMedium : 0), (int)SenseKey.NoSense, 0x00, 0x01, info);
            CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        /// <summary>
        /// Reports the beginning of the medium met while moving backwards: the end-of-medium bit,
        /// NO SENSE, beginning-of-partition/medium detected.
        /// </summary>
        /// <param name="info">
        /// The information field.
        /// </param>
        internal void ReportBeginningOfMedium(int info)
        {
            WriteSenseStore(true, false, SenseEndOfMedium, (int)SenseKey.NoSense, 0x00, 0x04, info);
            CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        /// <summary>
        /// Reports the early warning near the end of the medium: the end-of-medium bit, NO SENSE,
        /// end-of-partition/medium detected.
        /// </summary>
        /// <param name="info">
        /// The information field.
        /// </param>
        internal void ReportEarlyWarning(int info)
        {
            WriteSenseStore(true, false, SenseEndOfMedium, (int)SenseKey.NoSense, 0x00, 0x02, info);
            CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        /// <summary>
        /// Reports the end of the recorded data: BLANK CHECK, end-of-data detected.
        /// </summary>
        /// <param name="info">
        /// The information field.
        /// </param>
        /// <param name="eom">
        /// True to set the end-of-medium bit.
        /// </param>
        internal void ReportEndOfData(int info, bool eom)
        {
            WriteSenseStore(true, false, eom ? SenseEndOfMedium : 0, (int)SenseKey.BlankCheck, 0x00, 0x05, info);
            CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        /// <summary>
        /// Reports the end of the medium: the end-of-medium bit, end-of-partition/medium detected,
        /// with VOLUME OVERFLOW for a write and MEDIUM ERROR for a read.
        /// </summary>
        /// <param name="write">
        /// True when the command was writing.
        /// </param>
        /// <param name="info">
        /// The information field.
        /// </param>
        /// <param name="invalid">
        /// True when the information field says nothing: the valid bit is then 0.
        /// </param>
        internal void ReportEndOfMedium(bool write, int info = 0, bool invalid = false)
        {
            SenseKey key = write ? SenseKey.VolumeOverflow : SenseKey.MediumError;
            WriteSenseStore(!invalid, false, SenseEndOfMedium, (int)key, 0x00, 0x02, info);
            CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        /// <summary>
        /// Reports a block that was not as long as asked: the incorrect length bit, NO SENSE.
        /// </summary>
        /// <param name="over">
        /// True when the block was longer than asked. The sense data is the same either way; the
        /// sign of <paramref name="info"/> tells the two apart.
        /// </param>
        /// <param name="info">
        /// The information field: the length asked for less the length of the block.
        /// </param>
        internal void ReportIncorrectLength(bool over, int info)
        {
            WriteSenseStore(true, false, SenseIncorrectLength, (int)SenseKey.NoSense, 0x00, 0x00, info);
            CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        /// <summary>
        /// Carries out REQUEST SENSE as the base does it: sends the extended sense data straight
        /// from the sense store. The store is cleared when the status of the command goes out:
        /// sense data is cleared once it has been fetched (S2 8.2.14, p.113).
        /// </summary>
        /// <param name="lun">
        /// The unit of the command. The base makes the check of the unit before the command
        /// comes here, so the value is not looked at.
        /// </param>
        internal void AnswerRequestSense(byte lun)
        {
            // Byte 1 has the unit in its top three bits and five reserved bits; bytes 2 and 3 are
            // reserved (S2 8.2.14, Table 64, p.112). A reserved bit that is set is one of the
            // faults REQUEST SENSE itself ends with CHECK CONDITION for (S2 8.2.14, p.113).
            if ((MainStore[1] & 0x1F) != 0 || MainStore[2] != 0 || MainStore[3] != 0)
            {
                ReportInvalidCommandField();
                return;
            }

            int allocation = MainStore[4];
            if (allocation == 0 && (SenseAllocationZeroIsFour || NonExtendedSense))
            {
                allocation = NonExtendedSenseLength;
            }

            if (NonExtendedSense)
            {
                int length = BuildNonExtendedSense(_senseAnswer, NonExtendedErrorCode());
                ClearSense();
                SendData(TargetStore.SenseAnswer, Math.Min(allocation, length));
                CompleteWithStatus(SCSIStatus.Good);
                return;
            }

            _senseWasGiven = true;
            SendData(TargetStore.Sense, Math.Min(allocation, ExtendedSenseLength));
            CompleteWithStatus(SCSIStatus.Good);
        }

        /// <summary>
        /// Lines up the sense data as the answer to REQUEST SENSE in the layout of the drive
        /// (<see cref="BuildSenseAnswer"/>), with GOOD status, and clears the sense store at once:
        /// the answer is a copy. Sense data is cleared once it has been fetched
        /// (S2 8.2.14, p.113).
        /// </summary>
        /// <param name="size">
        /// The most bytes the initiator takes. The target sends no more than the sense data has.
        /// </param>
        internal void SendSenseAndClear(int size)
        {
            int length = BuildSenseAnswer(_senseAnswer);
            ClearSense();
            SendData(TargetStore.SenseAnswer, Math.Min(size, length));
            CompleteWithStatus(SCSIStatus.Good);
        }

        /// <summary>
        /// Writes the sense data as this drive sends it. The base writes the 18 bytes of the
        /// extended sense data; a drive with a layout of its own overrides this.
        /// </summary>
        /// <param name="answer">
        /// The store the answer is written into, from its first byte; it has room for 255 bytes.
        /// </param>
        /// <returns>
        /// The number of bytes of the answer.
        /// </returns>
        internal virtual int BuildSenseAnswer(ByteStore answer)
        {
            SenseStore.CopyData(0, ExtendedSenseLength, answer, 0);
            return ExtendedSenseLength;
        }

        /// <summary>
        /// Writes the four bytes of non-extended sense data, for a drive that sends that layout
        /// from its <see cref="BuildSenseAnswer"/>.
        /// </summary>
        /// <param name="answer">
        /// The store the answer is written into.
        /// </param>
        /// <param name="errorClassAndCode">
        /// The error class in bits 6 to 4 and the error code in bits 3 to 0. Both are the vendor's
        /// own (S1 7.1.2.1, p.64), so the drive gives them.
        /// </param>
        /// <returns>
        /// The number of bytes of the answer, 4.
        /// </returns>
        /// <remarks>
        /// Layout of S1 Table 7-4, p.64: byte 0 has the address valid bit in bit 7, then class and
        /// code; bytes 1 to 3 hold a logical block address of 21 bits, taken here from the
        /// information field of the sense store, with the valid bit of the store.
        /// </remarks>
        internal int BuildNonExtendedSense(ByteStore answer, byte errorClassAndCode)
        {
            answer[0] = (byte)((SenseStore[0] & SenseValid) | (errorClassAndCode & 0x7F));
            answer[1] = (byte)(SenseStore[4] & 0x1F);
            answer[2] = SenseStore[5];
            answer[3] = SenseStore[6];
            return NonExtendedSenseLength;
        }

        // A device type that stores UNIT ATTENTION sense data while no initiator is connected
        // says that its unit needs attention: after its own reset, or when its medium was
        // changed. That starts the unit attention condition for every initiator
        // (S2 7.9, p.83), and the stored sense data is what a REQUEST SENSE reports.
        private void UnitAttentionStoredWhileIdle(SenseKey key, SCSIAdditionalSenseCodes code)
        {
            if (key == SenseKey.UnitAttention && Place == ConnectionState.Idle)
            {
                RaiseUnitAttention(code);
            }
        }

        // Sets the sense store to "nothing to report".
        private void ClearSense()
        {
            WriteSenseStore(false, false, 0, (int)SenseKey.NoSense, 0, 0, 0);
        }

        // Writes all 18 bytes of the sense store.
        private void WriteSenseStore(bool valid, bool deferred, int flags, int key, int asc, int ascq, int information)
        {
            _senseWasGiven = false;
            ByteStore store = SenseStore;
            store.Fill(0);
            store[0] = (byte)((valid ? SenseValid : 0) | (deferred ? 0x71 : 0x70));
            store[2] = (byte)(flags | (key & 0x0F));
            store.WriteInt32BigEndian(3, information);
            store[7] = ExtendedSenseLength - 8;
            store[12] = (byte)asc;
            store[13] = (byte)ascq;
        }
    }
}
