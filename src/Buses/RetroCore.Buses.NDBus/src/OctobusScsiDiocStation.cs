//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// DOMINO SCSI Device I/O Controller (DIOC) as an octobus station - phase S1
    /// bring-up skeleton.
    ///
    /// To the ND-100 the DIOC is a BLACK BOX: SINTRAN never touches SCSI targets,
    /// LUNs or CDBs (all internal to the absent DIOC firmware). What crosses the
    /// octobus is only NUCLEUS messages in shared MPM (the BDIO records: fn 166B
    /// read / 167B write / 213B compare) and octobus KICK 1 as the doorbell in
    /// each direction (S0 CONKI carve: the NUCLEUS doorbell is kick 1 -> DKICK
    /// @044747, NOT kick 5). So this station is a NUCLEUS message endpoint that
    /// moves blocks between a disk image and MPM - not a register-mapped device
    /// and NOT the SCSI-bus chip emulation.
    ///
    /// Module / station numbers (all OCTAL in the ND docs, DECIMAL in code):
    /// - SINTRAN module type 21B = PMA-SCSI-BDIO (the DIOC firmware kind).
    /// - Station 13B = 11 decimal, in the SCSI controller range 10-13B
    ///   (OctobusStationType.SCSI). See ND-05.020.01 page 329 station table.
    ///
    /// WHAT S1 DOES (this file): register on the fabric, answer the shared OMD-0
    /// Octobus Test Protocol (identify / get-present-stations / get-module-type,
    /// all served by OctobusStationBase), decode idents/kicks/emergencies, and
    /// emit NOTHING unsolicited. That is the S1 harness gate.
    ///
    /// WHAT S1 DOES NOT DO YET (later phases, marked TODO below):
    /// - S2 NucleusClient: NUCLEUS port/message provisioning + kick-1 doorbell
    ///   draining over the shared <see cref="MpmWindow"/>.
    /// - S3 BdioEngine: decode fn 166B/167B/213B and transfer blocks against a
    ///   backing disk image, then write the REBDIO DSSTS completion + kick 1 back
    ///   to the ND-100 (station 1).
    ///
    /// Reuse (no copied code): identity / reply-stamping / SendMultibyteMessage /
    /// the OMD-0 responder come from <see cref="OctobusStationBase"/>; SOMB/EOMB
    /// reassembly is the shared <see cref="OctobusMultibyteCollector"/>; MPM word
    /// access + the NUCLEUS TSET lock domain is the shared <see cref="MpmWindow"/>.
    /// </summary>
    public class OctobusScsiDiocStation : OctobusStationBase
    {
        // OMD-0 multibyte command collector (identify / get-module-type / echo).
        // Shared reassembly helper - one instance per independent message stream.
        private readonly OctobusMultibyteCollector _testMessage = new OctobusMultibyteCollector();

        // The shared MPM view the BDIO engine reads/writes records and buffers
        // through. Attached via AttachSharedMemory.
        private readonly MpmWindow _mpm = new MpmWindow();

        // S3 BDIO engine (null until AttachBackingStore), plus the record the next
        // kick-1 doorbell should service. In SINTRAN mode the record base is
        // discovered from the NUCLEUS message [S2, OPEN]; for test-program mode
        // SetPendingBdioRecord supplies it explicitly.
        private BdioEngine? _bdio;
        private uint? _pendingRecordBase;         // null = no request waiting
        private const byte HostStationNumber = 1; // the ND-100 (octobus station 1)

        /// <summary>
        /// Default station number: 13 octal = 11 decimal (SCSI range 10-13B).
        /// </summary>
        public const byte DefaultStationNumber = 11;

        // Emergency low-byte codes (octal in the manual). 241B = master clear,
        // sent to every station by SINTRAN's presence scan (same code the ND-5000
        // station decodes). 241 octal = 0xA1.
        private const byte EmergencyMasterClear = 0xA1;

        /// <summary>
        /// Signature for <see cref="KickReceived"/>: the kick number (bits 5-0 of
        /// the frame).
        /// </summary>
        /// <param name="kickNumber">
        /// The octobus kick number (bits 5-0). Kick 1 is the NUCLEUS doorbell.
        /// </param>
        public delegate void KickReceivedHandler(int kickNumber);

        /// <summary>
        /// Signature for <see cref="FrameObserved"/>: the raw inbound frame word
        /// and its source station.
        /// </summary>
        /// <param name="frame">
        /// The raw 16-bit inbound frame word, before decoding.
        /// </param>
        /// <param name="sourceStation">
        /// Station number that sent the frame.
        /// </param>
        public delegate void FrameObservedHandler(ushort frame, byte sourceStation);

        /// <summary>
        /// Signature for <see cref="MasterCleared"/>: emergency 241B master clear
        /// was decoded.
        /// </summary>
        public delegate void MasterClearedHandler();

        /// <summary>
        /// Signature for <see cref="BdioServiced"/>: a kick-1 doorbell serviced a
        /// BDIO request with the given outcome.
        /// </summary>
        /// <param name="result">
        /// The outcome of the BDIO transfer.
        /// </param>
        public delegate void BdioServicedHandler(BdioResult result);

        /// <summary>
        /// Raised when a kick message arrives for this DIOC (parameter = kick
        /// number, bits 5-0). Kick 1 is the NUCLEUS completion/request doorbell
        /// [S0 CONKI carve]. S1 only surfaces it for tests/diagnostics; the S2
        /// NucleusClient will drain the inbound BDIO records on kick 1.
        /// </summary>
        public event KickReceivedHandler? KickReceived;

        /// <summary>
        /// DIAGNOSTIC: raised for EVERY inbound octobus frame (frame word + source
        /// station) before decoding - lets a harness assert exactly what SINTRAN
        /// sends the DIOC, and that the DIOC answers nothing unsolicited.
        /// </summary>
        public event FrameObservedHandler? FrameObserved;

        /// <summary>
        /// Raised on emergency 241B master clear (after the station state is
        /// reset).
        /// </summary>
        public event MasterClearedHandler? MasterCleared;

        /// <summary>
        /// Raised after a kick-1 doorbell services a BDIO request (before the
        /// completion kick is sent). For tests / diagnostics.
        /// </summary>
        public event BdioServicedHandler? BdioServiced;

        /// <summary>
        /// Create a DOMINO SCSI DIOC octobus station.
        /// </summary>
        /// <param name="stationNumber">
        /// Station number, 10-13 octal = 8-11 decimal (default 11 = 13B).
        /// </param>
        public OctobusScsiDiocStation(byte stationNumber = DefaultStationNumber)
            : base(stationNumber, OctobusStationType.SCSI)
        {
            // OMD-0 "get module type" reply code: 1 = Domino controller (this IS a
            // Domino controller - the DIOC baby card). [UNCERTAIN] whether a real
            // SCSI DIOC returns a distinct code here; correct from a live capture.
            ModuleTypeCode = 1;
        }

        /// <summary>
        /// The shared MPM window (backing RAM + bounds + big-endian words + TSET
        /// lock). Populated by <see cref="AttachSharedMemory"/>.
        /// </summary>
        public MpmWindow Mpm => _mpm;

        /// <summary>
        /// Hand the DIOC the SAME shared-memory RAM the ND-100 sees as its MPM
        /// window (one backing array, two ports). The NUCLEUS client (S2) reads
        /// and writes BDIO records through this window.
        /// </summary>
        /// <param name="ram">
        /// The MPM RAM object (Port A = ND-100 window).
        /// </param>
        /// <param name="startAddress">
        /// ND-100 physical byte address of the window start.
        /// </param>
        /// <param name="size">
        /// Window size in bytes.
        /// </param>
        public void AttachSharedMemory(RAM ram, uint startAddress, uint size)
        {
            _mpm.Attach(ram, startAddress, size);
#if DEBUG_DETAIL
            Log($"MPM attached: start=0x{startAddress:X8} size={size / 1024}KB");
#endif
        }

        /// <summary>
        /// Bind the DIOC's backing disk store: builds a <see cref="BdioEngine"/>
        /// over this station's MPM window and the given block delegates (the same
        /// storage contract the ND-100 disk controllers use).
        /// </summary>
        /// <param name="controllerId">
        /// Controller id passed to the block delegates.
        /// </param>
        /// <param name="unit">
        /// Device unit number passed to the block delegates.
        /// </param>
        /// <param name="blockRead">
        /// Backing-store block read (disk to buffer).
        /// </param>
        /// <param name="blockWrite">
        /// Backing-store block write (buffer to disk).
        /// </param>
        public void AttachBackingStore(
            string controllerId,
            int unit,
            BlockReadDelegate blockRead,
            BlockWriteDelegate blockWrite)
        {
            _bdio = new BdioEngine(_mpm, controllerId, unit, blockRead, blockWrite);
        }

        /// <summary>
        /// Supply the MPM byte address of the BDIO record the NEXT kick-1 doorbell
        /// should service. This is the test-program-mode seam; SINTRAN mode will
        /// discover the record base from the NUCLEUS message instead [S2, OPEN].
        /// </summary>
        /// <param name="recordByteBase">
        /// Window byte address of the record's word 0 (DSVER).
        /// </param>
        public void SetPendingBdioRecord(uint recordByteBase)
        {
            _pendingRecordBase = recordByteBase;
        }

        /// <summary>
        /// Handle an incoming octobus frame (the fabric has already rewritten bits
        /// 13-8 to the SOURCE station). Routing mirrors the documented station
        /// decode (ND-05.020.01 chapter 5.3.1); OMD-0 is the shared test protocol.
        /// </summary>
        public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
        {
            FrameObserved?.Invoke(frame, sourceStation);

            bool isControl = (frame & (ushort)OctobusFrameBits.C_Control) != 0;
            bool isBroadcast = (frame & (ushort)OctobusFrameBits.B_Broadcast) != 0;
            bool isEmergency = (frame & (ushort)OctobusFrameBits.E_Emergency) != 0;
            bool isKick = (frame & (ushort)OctobusFrameBits.K_Kick) != 0;
            bool isMultibyte = (frame & (ushort)OctobusFrameBits.M_Multibyte) != 0;

            // Emergency (C=1, E=1): decoded here, no bus-level reply.
            if (isControl && isEmergency)
            {
                HandleEmergency((byte)(frame & 0xFF));
                return null;
            }

            // Kick (C=1, K=1). Broadcast kicks are illegal (page 336).
            if (isControl && isKick && !isMultibyte)
            {
                if (isBroadcast)
                {
#if DEBUG_DETAIL
                    Log($"broadcast KICK from {Numeric.Num2Str(sourceStation)} rejected (not allowed, page 336)");
#endif
                    return null;
                }

                int kickNumber = frame & 0x3F;
#if DEBUG_DETAIL
                Log($"KICK {kickNumber} from {Numeric.Num2Str(sourceStation)}");
#endif
                KickReceived?.Invoke(kickNumber);

                // Kick 1 (N100KICK) is the NUCLEUS doorbell [S0 CONKI carve]: a
                // BDIO request is waiting. Service it (test-program mode uses the
                // record base from SetPendingBdioRecord; SINTRAN-mode NUCLEUS
                // record discovery is S2/OPEN, so with no pending record the
                // doorbell is a no-op and nothing unsolicited is emitted).
                if (kickNumber == 1)
                    ServiceBdioDoorbell();
                return null;
            }

            // Multibyte SOMB/EOMB (C=1, M=1). OMD number in bits 3-0.
            if (isControl && isMultibyte)
            {
                bool isStart = (frame & (ushort)OctobusFrameBits.S_StartStop) != 0;
                int omd = frame & 0x0F;

                if (omd == 0)
                {
                    // The Octobus Test Protocol, served by the shared base responder.
                    if (isStart)
                    {
                        _testMessage.Begin(sourceStation);
                    }
                    else if (_testMessage.IsOpen)
                    {
                        // EOMB: message complete - answer via the shared responder.
                        byte[] message = _testMessage.Complete();
                        AnswerTestProtocolMessage(message, _testMessage.Source);
                    }
                    return null;
                }

                // TODO S2: other OMDs carry NUCLEUS messages once the NucleusClient
                // lands. S1 acks-and-drops them (no consumer yet).
#if DEBUG_DETAIL
                Log($"multibyte {(isStart ? "SOMB" : "EOMB")} from {Numeric.Num2Str(sourceStation)}, OMD {omd} - no consumer yet (S1)");
#endif
                return null;
            }

            // Ident (C=1, E=K=M=0). Broadcast idents are illegal (page 336).
            if (isControl)
            {
                if (isBroadcast)
                    return null;
                byte identNumber = (byte)(frame & (ushort)OctobusFrameBits.NumberMask);
                return new ushort[] { HandleIdentRequest(identNumber, sourceStation) };
            }

            // C=0: data byte - body of the OMD-0 message in progress, if any.
            _testMessage.AddByte((byte)(frame & 0xFF));
            return null;
        }

        /// <summary>
        /// Decode an emergency low-byte code. 241B master clear resets the station
        /// (drops any in-progress message); other codes are not modelled yet.
        /// </summary>
        private void HandleEmergency(byte code)
        {
            switch (code)
            {
                case EmergencyMasterClear:
#if DEBUG_DETAIL
                    Log("EMERGENCY 241B MASTER CLEAR - resetting station state");
#endif
                    _testMessage.Reset();
                    // TODO S2/S3: also reset the NucleusClient / BdioEngine state.
                    MasterCleared?.Invoke();
                    break;

                default:
#if DEBUG_DETAIL
                    Log($"EMERGENCY {Numeric.Num2Str(code)} - not modelled, ignored");
#endif
                    break;
            }
        }

        // Service a kick-1 BDIO doorbell: run the engine on the pending record and,
        // on success, send the completion kick back to the ND-100.
        private void ServiceBdioDoorbell()
        {
            if (_bdio == null || _pendingRecordBase == null)
            {
#if DEBUG_DETAIL
                Log("kick 1 doorbell but no engine / pending record - NUCLEUS record discovery is S2 (OPEN)");
#endif
                return;
            }

            uint recordBase = _pendingRecordBase.Value;
            _pendingRecordBase = null; // one doorbell, one request
            BdioResult result = _bdio.Service(recordBase);
#if DEBUG_DETAIL
            Log($"BDIO serviced @0x{recordBase:X8}: {result}");
#endif
            BdioServiced?.Invoke(result);
            if (result == BdioResult.Ok && Fabric != null)
                SendKick(Fabric, HostStationNumber, 1); // completion doorbell back to the ND-100
        }

        private void Log(string message)
        {
            Logger.Log($"OctobusScsiDioc[st {Numeric.Num2Str(StationNumber)}]: {message}", Logger.LogLevel.Device);
        }
    }
}
