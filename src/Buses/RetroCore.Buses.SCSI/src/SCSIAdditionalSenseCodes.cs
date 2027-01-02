//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Codes of the SCSI standard, by the names the standard gives them.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
// The comment on an enum names the table it was taken from and the printed page.
//
// Names: the name of the standard with every word starting in a capital and nothing between the
// words; the comment on a member gives the standard's own writing. A number in brackets in the
// standard's name, as in READ(10), is the number of command bytes and follows the name.

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Additional sense code and qualifier in one value: the code times 256 plus the qualifier.
    /// </summary>
    /// <remarks>
    /// S2 8.2.14.3, Table 71, p.121-124. The list holds 146 of the pairs of that table; a pair
    /// that is not here is written as a number with the page of the table beside it.
    /// </remarks>
    public enum SCSIAdditionalSenseCodes : uint
    {
        /// <summary>
        /// 00h/00h NO ADDITIONAL SENSE INFORMATION.
        /// </summary>
        NoAdditionalSenseInformation = 0x0000,

        /// <summary>
        /// 00h/01h FILEMARK DETECTED.
        /// </summary>
        FilemarkDetected = 0x0001,

        /// <summary>
        /// 00h/02h END-OF-PARTITION/MEDIUM DETECTED.
        /// </summary>
        EndOfPartitionMediumDetected = 0x0002,

        /// <summary>
        /// 00h/03h SETMARK DETECTED.
        /// </summary>
        SetmarkDetected = 0x0003,

        /// <summary>
        /// 00h/04h BEGINNING-OF-PARTITION/MEDIUM DETECTED.
        /// </summary>
        BeginningOfPartitionMediumDetected = 0x0004,

        /// <summary>
        /// 00h/05h END-OF-DATA DETECTED.
        /// </summary>
        EndOfDataDetected = 0x0005,

        /// <summary>
        /// 00h/11h AUDIO PLAY OPERATION IN PROGRESS.
        /// </summary>
        AudioPlayOperationInProgress = 0x0011,

        /// <summary>
        /// 00h/12h AUDIO PLAY OPERATION PAUSED.
        /// </summary>
        AudioPlayOperationPaused = 0x0012,

        /// <summary>
        /// 00h/13h AUDIO PLAY OPERATION SUCCESSFULLY COMPLETED.
        /// </summary>
        AudioPlayOperationSuccessfullyCompleted = 0x0013,

        /// <summary>
        /// 00h/14h AUDIO PLAY OPERATION STOPPED DUE TO ERROR.
        /// </summary>
        AudioPlayOperationStoppedDueToError = 0x0014,

        /// <summary>
        /// 00h/15h NO CURRENT AUDIO STATUS TO RETURN.
        /// </summary>
        NoCurrentAudioStatusToReturn = 0x0015,

        /// <summary>
        /// 01h/00h NO INDEX/SECTOR SIGNAL.
        /// </summary>
        NoIndexSectorSignal = 0x0100,

        /// <summary>
        /// 02h/00h NO SEEK COMPLETE.
        /// </summary>
        NoSeekComplete = 0x0200,

        /// <summary>
        /// 03h/00h PERIPHERAL DEVICE WRITE FAULT.
        /// </summary>
        PeripheralDeviceWriteFault = 0x0300,

        /// <summary>
        /// 03h/01h NO WRITE CURRENT.
        /// </summary>
        NoWriteCurrent = 0x0301,

        /// <summary>
        /// 03h/02h EXCESSIVE WRITE ERRORS.
        /// </summary>
        ExcessiveWriteErrors = 0x0302,

        /// <summary>
        /// 04h/00h LOGICAL UNIT NOT READY, CAUSE NOT REPORTABLE.
        /// </summary>
        LogicalUnitNotReadyCauseNotReportable = 0x0400,

        /// <summary>
        /// 04h/01h LOGICAL UNIT IS IN PROCESS OF BECOMING READY.
        /// </summary>
        LogicalUnitIsInProcessOfBecomingReady = 0x0401,

        /// <summary>
        /// 04h/02h LOGICAL UNIT NOT READY, INITIALIZING COMMAND REQUIRED.
        /// </summary>
        LogicalUnitNotReadyInitializingCommandRequired = 0x0402,

        /// <summary>
        /// 04h/03h LOGICAL UNIT NOT READY, MANUAL INTERVENTION REQUIRED.
        /// </summary>
        LogicalUnitNotReadyManualInterventionRequired = 0x0403,

        /// <summary>
        /// 04h/04h LOGICAL UNIT NOT READY, FORMAT IN PROGRESS.
        /// </summary>
        LogicalUnitNotReadyFormatInProgress = 0x0404,

        /// <summary>
        /// 05h/00h LOGICAL UNIT DOES NOT RESPOND TO SELECTION.
        /// </summary>
        LogicalUnitDoesNotRespondToSelection = 0x0500,

        /// <summary>
        /// 06h/00h NO REFERENCE POSITION FOUND.
        /// </summary>
        NoReferencePositionFound = 0x0600,

        /// <summary>
        /// 07h/00h MULTIPLE PERIPHERAL DEVICES SELECTED.
        /// </summary>
        MultiplePeripheralDevicesSelected = 0x0700,

        /// <summary>
        /// 09h/02h FOCUS SERVO FAILURE.
        /// </summary>
        FocusServoFailure = 0x0902,

        /// <summary>
        /// 0Ah/00h ERROR LOG OVERFLOW.
        /// </summary>
        ErrorLogOverflow = 0x0A00,

        /// <summary>
        /// 0Ch/00h WRITE ERROR.
        /// </summary>
        WriteError = 0x0C00,

        /// <summary>
        /// 11h/00h UNRECOVERED READ ERROR.
        /// </summary>
        UnrecoveredReadError = 0x1100,

        /// <summary>
        /// 11h/01h READ RETRIES EXHAUSTED.
        /// </summary>
        ReadRetriesExhausted = 0x1101,

        /// <summary>
        /// 11h/02h ERROR TOO LONG TO CORRECT.
        /// </summary>
        ErrorTooLongToCorrect = 0x1102,

        /// <summary>
        /// 11h/03h MULTIPLE READ ERRORS.
        /// </summary>
        MultipleReadErrors = 0x1103,

        /// <summary>
        /// 11h/05h L-EC UNCORRECTABLE ERROR.
        /// </summary>
        LEcUncorrectableError = 0x1105,

        /// <summary>
        /// 11h/06h CIRC UNRECOVERED ERROR.
        /// </summary>
        CircUnrecoveredError = 0x1106,

        /// <summary>
        /// 11h/07h DATA RESYNCHRONIZATION ERROR.
        /// </summary>
        DataResynchronizationError = 0x1107,

        /// <summary>
        /// 11h/09h NO GAP FOUND.
        /// </summary>
        NoGapFound = 0x1109,

        /// <summary>
        /// 11h/0Ah MISCORRECTED ERROR.
        /// </summary>
        MiscorrectedError = 0x110A,

        /// <summary>
        /// 12h/00h ADDRESS MARK NOT FOUND FOR ID FIELD.
        /// </summary>
        AddressMarkNotFoundForIdField = 0x1200,

        /// <summary>
        /// 13h/00h ADDRESS MARK NOT FOUND FOR DATA FIELD.
        /// </summary>
        AddressMarkNotFoundForDataField = 0x1300,

        /// <summary>
        /// 14h/00h RECORDED ENTITY NOT FOUND.
        /// </summary>
        RecordedEntityNotFound = 0x1400,

        /// <summary>
        /// 14h/01h RECORD NOT FOUND.
        /// </summary>
        RecordNotFound = 0x1401,

        /// <summary>
        /// 14h/02h FILEMARK OR SETMARK NOT FOUND.
        /// </summary>
        FilemarkOrSetmarkNotFound = 0x1402,

        /// <summary>
        /// 14h/03h END-OF-DATA NOT FOUND.
        /// </summary>
        EndOfDataNotFound = 0x1403,

        /// <summary>
        /// 14h/04h BLOCK SEQUENCE ERROR.
        /// </summary>
        BlockSequenceError = 0x1404,

        /// <summary>
        /// 15h/00h RANDOM POSITIONING ERROR.
        /// </summary>
        RandomPositioningError = 0x1500,

        /// <summary>
        /// 15h/01h MECHANICAL POSITIONING ERROR.
        /// </summary>
        MechanicalPositioningError = 0x1501,

        /// <summary>
        /// 15h/02h POSITIONING ERROR DETECTED BY READ OF MEDIUM.
        /// </summary>
        PositioningErrorDetectedByReadOfMedium = 0x1502,

        /// <summary>
        /// 16h/00h DATA SYNCHRONIZATION MARK ERROR.
        /// </summary>
        DataSynchronizationMarkError = 0x1600,

        /// <summary>
        /// 17h/00h RECOVERED DATA WITH NO ERROR CORRECTION APPLIED.
        /// </summary>
        RecoveredDataWithNoErrorCorrectionApplied = 0x1700,

        /// <summary>
        /// 17h/01h RECOVERED DATA WITH RETRIES.
        /// </summary>
        RecoveredDataWithRetries = 0x1701,

        /// <summary>
        /// 17h/03h RECOVERED DATA WITH NEGATIVE HEAD OFFSET.
        /// </summary>
        RecoveredDataWithNegativeHeadOffset = 0x1703,

        /// <summary>
        /// 17h/04h RECOVERED DATA WITH RETRIES AND/OR CIRC APPLIED.
        /// </summary>
        RecoveredDataWithRetriesAndOrCircApplied = 0x1704,

        /// <summary>
        /// 17h/05h RECOVERED DATA USING PREVIOUS SECTOR ID.
        /// </summary>
        RecoveredDataUsingPreviousSectorId = 0x1705,

        /// <summary>
        /// 17h/06h RECOVERED DATA WITHOUT ECC - DATA AUTO-REALLOCATED.
        /// </summary>
        RecoveredDataWithoutEccDataAutoReallocated = 0x1706,

        /// <summary>
        /// 17h/07h RECOVERED DATA WITHOUT ECC - RECOMMEND REASSIGNMENT.
        /// </summary>
        RecoveredDataWithoutEccRecommendReassignment = 0x1707,

        /// <summary>
        /// 17h/08h RECOVERED DATA WITHOUT ECC - RECOMMEND REWRITE.
        /// </summary>
        RecoveredDataWithoutEccRecommendRewrite = 0x1708,

        /// <summary>
        /// 18h/00h RECOVERED DATA WITH ERROR CORRECTION APPLIED.
        /// </summary>
        RecoveredDataWithErrorCorrectionApplied = 0x1800,

        /// <summary>
        /// 18h/01h RECOVERED DATA WITH ERROR CORRECTION AND RETRIES APPLIED (the table writes the
        /// "and" as a sign).
        /// </summary>
        RecoveredDataWithErrorCorrectionRetriesApplied = 0x1801,

        /// <summary>
        /// 18h/02h RECOVERED DATA. - DATA AUTO-REALLOCATED.
        /// </summary>
        RecoveredDataDataAutoReallocated = 0x1802,

        /// <summary>
        /// 18h/03h RECOVERED DATA WITH CIRC.
        /// </summary>
        RecoveredDataWithCirc = 0x1803,

        /// <summary>
        /// 18h/04h RECOVERED DATA WITH L-EC.
        /// </summary>
        RecoveredDataWithLEc = 0x1804,

        /// <summary>
        /// 18h/05h RECOVERED DATA - RECOMMEND REASSIGNMENT.
        /// </summary>
        RecoveredDataRecommendReassignment = 0x1805,

        /// <summary>
        /// 18h/06h RECOVERED DATA - RECOMMEND REWRITE.
        /// </summary>
        RecoveredDataRecommendRewrite = 0x1806,

        /// <summary>
        /// 19h/00h DEFECT LIST ERROR.
        /// </summary>
        DefectListError = 0x1900,

        /// <summary>
        /// 19h/01h DEFECT LIST NOT AVAILABLE.
        /// </summary>
        DefectListNotAvailable = 0x1901,

        /// <summary>
        /// 19h/02h DEFECT LIST ERROR IN PRIMARY LIST.
        /// </summary>
        DefectListErrorInPrimaryList = 0x1902,

        /// <summary>
        /// 19h/03h DEFECT LIST ERROR IN GROWN LIST.
        /// </summary>
        DefectListErrorInGrownList = 0x1903,

        /// <summary>
        /// 1Ah/00h PARAMETER LIST LENGTH ERROR.
        /// </summary>
        ParameterListLengthError = 0x1A00,

        /// <summary>
        /// 1Ch/00h DEFECT LIST NOT FOUND.
        /// </summary>
        DefectListNotFound = 0x1C00,

        /// <summary>
        /// 1Ch/01h PRIMARY DEFECT LIST NOT FOUND.
        /// </summary>
        PrimaryDefectListNotFound = 0x1C01,

        /// <summary>
        /// 1Dh/00h MISCOMPARE DURING VERIFY OPERATION.
        /// </summary>
        MiscompareDuringVerifyOperation = 0x1D00,

        /// <summary>
        /// 20h/00h INVALID COMMAND OPERATION CODE.
        /// </summary>
        InvalidCommandOperationCode = 0x2000,

        /// <summary>
        /// 21h/00h LOGICAL BLOCK ADDRESS OUT OF RANGE.
        /// </summary>
        LogicalBlockAddressOutOfRange = 0x2100,

        /// <summary>
        /// 21h/01h INVALID ELEMENT ADDRESS.
        /// </summary>
        InvalidElementAddress = 0x2101,

        /// <summary>
        /// 24h/00h INVALID FIELD IN CDB.
        /// </summary>
        InvalidFieldInCdb = 0x2400,

        /// <summary>
        /// 25h/00h LOGICAL UNIT NOT SUPPORTED.
        /// </summary>
        LogicalUnitNotSupported = 0x2500,

        /// <summary>
        /// 26h/00h INVALID FIELD IN PARAMETER LIST.
        /// </summary>
        InvalidFieldInParameterList = 0x2600,

        /// <summary>
        /// 26h/01h PARAMETER NOT SUPPORTED.
        /// </summary>
        ParameterNotSupported = 0x2601,

        /// <summary>
        /// 26h/02h PARAMETER VALUE INVALID.
        /// </summary>
        ParameterValueInvalid = 0x2602,

        /// <summary>
        /// 27h/00h WRITE PROTECTED.
        /// </summary>
        WriteProtected = 0x2700,

        /// <summary>
        /// 28h/00h NOT READY TO READY TRANSITION, MEDIUM MAY HAVE CHANGED.
        /// </summary>
        NotReadyToReadyTransitionMediumMayHaveChanged = 0x2800,

        /// <summary>
        /// 28h/01h IMPORT OR EXPORT ELEMENT ACCESSED.
        /// </summary>
        ImportOrExportElementAccessed = 0x2801,

        /// <summary>
        /// 29h/00h POWER ON, RESET, OR BUS DEVICE RESET OCCURRED.
        /// </summary>
        PowerOnResetOrBusDeviceResetOccurred = 0x2900,

        /// <summary>
        /// 2Ah/00h PARAMETERS CHANGED.
        /// </summary>
        ParametersChanged = 0x2A00,

        /// <summary>
        /// 2Ah/01h MODE PARAMETERS CHANGED.
        /// </summary>
        ModeParametersChanged = 0x2A01,

        /// <summary>
        /// 2Ah/02h LOG PARAMETERS CHANGED.
        /// </summary>
        LogParametersChanged = 0x2A02,

        /// <summary>
        /// 2Bh/00h COPY CANNOT EXECUTE SINCE HOST CANNOT DISCONNECT.
        /// </summary>
        CopyCannotExecuteSinceHostCannotDisconnect = 0x2B00,

        /// <summary>
        /// 2Ch/00h COMMAND SEQUENCE ERROR.
        /// </summary>
        CommandSequenceError = 0x2C00,

        /// <summary>
        /// 2Ch/02h INVALID COMBINATION OF WINDOWS SPECIFIED.
        /// </summary>
        InvalidCombinationOfWindowsSpecified = 0x2C02,

        /// <summary>
        /// 2Dh/00h OVERWRITE ERROR ON UPDATE IN PLACE.
        /// </summary>
        OverwriteErrorOnUpdateInPlace = 0x2D00,

        /// <summary>
        /// 2Fh/00h COMMANDS CLEARED BY ANOTHER INITIATOR.
        /// </summary>
        CommandsClearedByAnotherInitiator = 0x2F00,

        /// <summary>
        /// 30h/00h INCOMPATIBLE MEDIUM INSTALLED.
        /// </summary>
        IncompatibleMediumInstalled = 0x3000,

        /// <summary>
        /// 30h/01h CANNOT READ MEDIUM - UNKNOWN FORMAT.
        /// </summary>
        CannotReadMediumUnknownFormat = 0x3001,

        /// <summary>
        /// 30h/02h CANNOT READ MEDIUM - INCOMPATIBLE FORMAT.
        /// </summary>
        CannotReadMediumIncompatibleFormat = 0x3002,

        /// <summary>
        /// 30h/03h CLEANING CARTRIDGE INSTALLED.
        /// </summary>
        CleaningCartridgeInstalled = 0x3003,

        /// <summary>
        /// 31h/00h MEDIUM FORMAT CORRUPTED.
        /// </summary>
        MediumFormatCorrupted = 0x3100,

        /// <summary>
        /// 31h/01h FORMAT COMMAND FAILED.
        /// </summary>
        FormatCommandFailed = 0x3101,

        /// <summary>
        /// 32h/00h NO DEFECT SPARE LOCATION AVAILABLE.
        /// </summary>
        NoDefectSpareLocationAvailable = 0x3200,

        /// <summary>
        /// 32h/01h DEFECT LIST UPDATE FAILURE.
        /// </summary>
        DefectListUpdateFailure = 0x3201,

        /// <summary>
        /// 36h/00h RIBBON, INK, OR TONER FAILURE.
        /// </summary>
        RibbonInkOrTonerFailure = 0x3600,

        /// <summary>
        /// 37h/00h ROUNDED PARAMETER.
        /// </summary>
        RoundedParameter = 0x3700,

        /// <summary>
        /// 39h/00h SAVING PARAMETERS NOT SUPPORTED.
        /// </summary>
        SavingParametersNotSupported = 0x3900,

        /// <summary>
        /// 3Ah/00h MEDIUM NOT PRESENT.
        /// </summary>
        MediumNotPresent = 0x3A00,

        /// <summary>
        /// 3Bh/05h PAPER JAM.
        /// </summary>
        PaperJam = 0x3B05,

        /// <summary>
        /// 3Bh/06h FAILED TO SENSE TOP-OF-FORM.
        /// </summary>
        FailedToSenseTopOfForm = 0x3B06,

        /// <summary>
        /// 3Bh/07h FAILED TO SENSE BOTTOM-OF-FORM.
        /// </summary>
        FailedToSenseBottomOfForm = 0x3B07,

        /// <summary>
        /// 3Bh/08h REPOSITION ERROR.
        /// </summary>
        RepositionError = 0x3B08,

        /// <summary>
        /// 3Bh/09h READ PAST END OF MEDIUM.
        /// </summary>
        ReadPastEndOfMedium = 0x3B09,

        /// <summary>
        /// 3Bh/0Ah READ PAST BEGINNING OF MEDIUM.
        /// </summary>
        ReadPastBeginningOfMedium = 0x3B0A,

        /// <summary>
        /// 3Bh/0Bh POSITION PAST END OF MEDIUM.
        /// </summary>
        PositionPastEndOfMedium = 0x3B0B,

        /// <summary>
        /// 3Bh/0Ch POSITION PAST BEGINNING OF MEDIUM.
        /// </summary>
        PositionPastBeginningOfMedium = 0x3B0C,

        /// <summary>
        /// 3Bh/0Dh MEDIUM DESTINATION ELEMENT FULL.
        /// </summary>
        MediumDestinationElementFull = 0x3B0D,

        /// <summary>
        /// 3Bh/0Eh MEDIUM SOURCE ELEMENT EMPTY.
        /// </summary>
        MediumSourceElementEmpty = 0x3B0E,

        /// <summary>
        /// 3Dh/00h INVALID BITS IN IDENTIFY MESSAGE.
        /// </summary>
        InvalidBitsInIdentifyMessage = 0x3D00,

        /// <summary>
        /// 3Eh/00h LOGICAL UNIT HAS NOT SELF-CONFIGURED YET.
        /// </summary>
        LogicalUnitHasNotSelfConfiguredYet = 0x3E00,

        /// <summary>
        /// 3Fh/01h MICROCODE HAS BEEN CHANGED.
        /// </summary>
        MicrocodeHasBeenChanged = 0x3F01,

        /// <summary>
        /// 3Fh/02h CHANGED OPERATING DEFINITION.
        /// </summary>
        ChangedOperatingDefinition = 0x3F02,

        /// <summary>
        /// 3Fh/03h INQUIRY DATA HAS CHANGED.
        /// </summary>
        InquiryDataHasChanged = 0x3F03,

        /// <summary>
        /// 43h/00h MESSAGE ERROR.
        /// </summary>
        MessageError = 0x4300,

        /// <summary>
        /// 44h/00h INTERNAL TARGET FAILURE.
        /// </summary>
        InternalTargetFailure = 0x4400,

        /// <summary>
        /// 45h/00h SELECT OR RESELECT FAILURE.
        /// </summary>
        SelectOrReselectFailure = 0x4500,

        /// <summary>
        /// 47h/00h SCSI PARITY ERROR.
        /// </summary>
        ScsiParityError = 0x4700,

        /// <summary>
        /// 48h/00h INITIATOR DETECTED ERROR MESSAGE RECEIVED.
        /// </summary>
        InitiatorDetectedErrorMessageReceived = 0x4800,

        /// <summary>
        /// 49h/00h INVALID MESSAGE ERROR.
        /// </summary>
        InvalidMessageError = 0x4900,

        /// <summary>
        /// 4Ah/00h COMMAND PHASE ERROR.
        /// </summary>
        CommandPhaseError = 0x4A00,

        /// <summary>
        /// 4Bh/00h DATA PHASE ERROR.
        /// </summary>
        DataPhaseError = 0x4B00,

        /// <summary>
        /// 4Ch/00h LOGICAL UNIT FAILED SELF-CONFIGURATION.
        /// </summary>
        LogicalUnitFailedSelfConfiguration = 0x4C00,

        /// <summary>
        /// 4Eh/00h OVERLAPPED COMMANDS ATTEMPTED.
        /// </summary>
        OverlappedCommandsAttempted = 0x4E00,

        /// <summary>
        /// 50h/02h POSITION ERROR RELATED TO TIMING.
        /// </summary>
        PositionErrorRelatedToTiming = 0x5002,

        /// <summary>
        /// 51h/00h ERASE FAILURE.
        /// </summary>
        EraseFailure = 0x5100,

        /// <summary>
        /// 52h/00h CARTRIDGE FAULT.
        /// </summary>
        CartridgeFault = 0x5200,

        /// <summary>
        /// 53h/00h MEDIA LOAD OR EJECT FAILED.
        /// </summary>
        MediaLoadOrEjectFailed = 0x5300,

        /// <summary>
        /// 53h/02h MEDIUM REMOVAL PREVENTED.
        /// </summary>
        MediumRemovalPrevented = 0x5302,

        /// <summary>
        /// 54h/00h SCSI TO HOST SYSTEM INTERFACE FAILURE.
        /// </summary>
        ScsiToHostSystemInterfaceFailure = 0x5400,

        /// <summary>
        /// 58h/00h GENERATION DOES NOT EXIST.
        /// </summary>
        GenerationDoesNotExist = 0x5800,

        /// <summary>
        /// 5Ah/01h OPERATOR MEDIUM REMOVAL REQUEST.
        /// </summary>
        OperatorMediumRemovalRequest = 0x5A01,

        /// <summary>
        /// 5Ah/02h OPERATOR SELECTED WRITE PROTECT.
        /// </summary>
        OperatorSelectedWriteProtect = 0x5A02,

        /// <summary>
        /// 5Ah/03h OPERATOR SELECTED WRITE PERMIT.
        /// </summary>
        OperatorSelectedWritePermit = 0x5A03,

        /// <summary>
        /// 5Bh/00h LOG EXCEPTION.
        /// </summary>
        LogException = 0x5B00,

        /// <summary>
        /// 5Bh/02h LOG COUNTER AT MAXIMUM.
        /// </summary>
        LogCounterAtMaximum = 0x5B02,

        /// <summary>
        /// 5Bh/03h LOG LIST CODES EXHAUSTED.
        /// </summary>
        LogListCodesExhausted = 0x5B03,

        /// <summary>
        /// 5Ch/00h RPL STATUS CHANGE.
        /// </summary>
        RplStatusChange = 0x5C00,

        /// <summary>
        /// 60h/00h LAMP FAILURE.
        /// </summary>
        LampFailure = 0x6000,

        /// <summary>
        /// 61h/02h OUT OF FOCUS.
        /// </summary>
        OutOfFocus = 0x6102,

        /// <summary>
        /// 62h/00h SCAN HEAD POSITIONING ERROR.
        /// </summary>
        ScanHeadPositioningError = 0x6200,

        /// <summary>
        /// 63h/00h END OF USER AREA ENCOUNTERED ON THIS TRACK.
        /// </summary>
        EndOfUserAreaEncounteredOnThisTrack = 0x6300,

        /// <summary>
        /// 64h/00h ILLEGAL MODE FOR THIS TRACK.
        /// </summary>
        IllegalModeForThisTrack = 0x6400,
    }
}
