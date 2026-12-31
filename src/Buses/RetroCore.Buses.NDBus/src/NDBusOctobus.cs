//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{

    /// <summary>
    /// ND-100 Bus Octobus Interface Device
    /// PCB 3109  - N-100 Octobus/MPM Line Driver http://sintran.com/hardware/nd-100/nd-324118.html
    /// PCB 3096  - N-100 Octobus/MPM Line Driver http://sintran.com/hardware/nd-100/nd-324133.html
    ///
    /// Both uses the ND-OBCON chip
    ///
    ///
    /// OCTOBUS INTERFACE to the ND-5000 (SAMSON) Multi-Processor System
    ///
    /// Octobus is a high-speed serial command bus for system-internal signal/command transfer.
    /// It manages and synchronizes processors in multi-processor ND-5000 (SAMSON) configurations.
    ///
    /// ═══════════════════════════════════════════════════════════════════════════════
    /// OCTOBUS PROTOCOL OVERVIEW
    /// ═══════════════════════════════════════════════════════════════════════════════
    ///
    /// Wire Format (32 bits on the bus):
    /// ┌────────┬─────────────┬───┬───┬────────┬─────────────┬────────┬─────┐
    /// │Priority│ Destination │ C │ B │ Source │ Information │ Parity │ Ack │
    /// │ 4 bits │   6 bits    │ 1 │ 1 │ 6 bits │   8 bits    │ 2 bits │ 2b  │
    /// └────────┴─────────────┴───┴───┴────────┴─────────────┴────────┴─────┘
    ///   = 1 start bit + 30 data bits + 1 stop bit = 32 bits total
    ///
    /// Priority (4 bits) - Lost Access Counter:
    ///   Managed entirely by hardware for bus arbitration.
    ///   When multiple stations request the bus simultaneously (XREQ), they all
    ///   start transmitting. A station transmitting '0' that receives '1' loses
    ///   arbitration and stops. Its priority counter increments automatically.
    ///   Higher priority values increase chances of winning next arbitration.
    ///   This prevents starvation - stations that keep losing eventually get
    ///   highest priority and guaranteed bus access.
    ///
    /// Destination (6 bits):
    ///   When B=0: Station number (1-76 octal = 1-62 decimal)
    ///             Station 0 and 63 are illegal/reserved
    ///   When B=1: Broadcast type (one of six node types)
    ///             Configured via 3-bit BT register during initialization
    ///             All nodes of the specified type accept the message
    ///             NOTE: DOMINO manual references "OCTObus Protocol Specification"
    ///                   for type definitions, but no such document found.
    ///             Likely categories based on station number ranges:
    ///               - CPUs (ND-120 station 1, ND-5000 stations 70-76)
    ///               - MFbus controllers (stations 2-7)
    ///               - Disk/SCSI controllers (stations 10-13)
    ///               - Communication controllers (stations 14-17)
    ///               - Network (Hyperchannel 20, FDDI 21-23)
    ///               - Graphics (stations 30-33)
    ///
    /// Source (6 bits):
    ///   Station number of transmitting device (set by hardware from STANO register)
    ///
    /// Parity (2 bits):
    ///   Two LSBs of count of '1' bits in frame (computed by hardware)
    ///
    /// Ack (2 bits):
    ///   00 = Timeout (15 retries)
    ///   01 = Successfully received
    ///   10 = Destination busy (255 retries)
    ///   11 = Parity error (B=0) or Ambiguous response (B=1)
    ///
    /// Software Format (16 bits in I/O registers):
    /// ┌───┬───┬─────────────┬───┬───┬───┬───┬──────────────┐
    /// │ C │ B │ DEST/SOURCE │ E │ K │ M │ S │ Data/Number  │
    /// │b15│b14│  bits 13-8  │b7 │b6 │b5 │b4 │   bits 3-0   │
    /// └───┴───┴─────────────┴───┴───┴───┴───┴──────────────┘
    ///   Hardware handles: Priority, Parity, Ack, Source (not visible to software)
    ///
    /// Node Architecture:
    /// - Each device connected to the OCTObus is called a node
    /// - Up to 62 nodes can be connected to one OCTObus
    /// - An OCTObus can be bridged to another OCTObus if 62 nodes isn't sufficient
    ///
    /// Bus Arbitration:
    /// - One node must be set up as MASTER
    /// - The MASTER node supplies the OCTObus clock (XCLK)
    /// - Any node can be set up as MASTER - the MASTER node is not special
    /// - All nodes can take control of the bus by issuing a request (XREQ)
    /// - The MASTER intercepts XREQ and grants bus access
    ///
    /// Reliability:
    /// - Power failures are tolerated by all nodes
    /// - Retries are handled by hardware
    /// - Data rates: 0.125 - 1.0 Mbits/s depending on cable length
    ///
    /// ═══════════════════════════════════════════════════════════════════════════════
    ///
    /// Each interface has TWO controllers with separate ident codes:
    /// - Input Controller (ident 40): Receives messages from SAMSON CPUs
    /// - Output Controller (ident 41): Sends messages to SAMSON CPUs
    ///
    /// ═══════════════════════════════════════════════════════════════════════════════
    /// OCTOBUS TEST PROGRAM (TPE) - 6 Test Scenarios
    /// ═══════════════════════════════════════════════════════════════════════════════
    ///
    /// Test 1: Check transmit - receive loop     (Stand-alone)
    ///         Verifies basic loopback functionality - data written to output
    ///         appears at input. Tests interface detection via IDENT codes.
    ///
    /// Test 2: Loop all possible patterns        (Stand-alone)
    ///         Exhaustive pattern test through loopback to verify data integrity
    ///         across all bit combinations.
    ///
    /// Test 3: Check receive FIFO length         (Stand-alone)
    ///         Verifies the receive FIFO can hold exactly 16 words.
    ///         Writes until FifoNotFull clears, counts words written.
    ///
    /// Test 4: Check Octobus configuration       (Stand-alone)
    ///         Station discovery - sends "Identify yourself" messages to stations
    ///         and verifies responses. Tests station registry and routing.
    ///
    /// Test 5: Echo single word message          (Stand-alone)
    ///         Tests single-word message exchange with attached stations.
    ///
    /// Test 6: Echo multi word message           (Stand-alone)
    ///         Tests multi-byte message protocol (SOMB, data frames, EOMB)
    ///         with attached stations.
    ///
    /// ═══════════════════════════════════════════════════════════════════════════════
    ///
    /// References:
    /// - ndwiki.org/wiki/OCTOBUS
    /// - PH-P2-OPPSTART.NPL lines 3893-3943 (CH5CPUPRESENT)
    /// - PH-P2-OPPSTART.NPL lines 4030-4086 (OCSTART)
    /// - MP-P2-N500.NPL (XKICK500, XRS5CPU, 5OMBREAD)
    /// </summary>
    [Chip(0,
        Name = "ND-OCTOBUS",
        Description = "Octobus interface",
        Manufacturer = "Norsk Data")]
    [ChipRegisterMap(typeof(NDBusOctobusRegister), RegisterWidthBytes = 2)]
    public partial class NDBusOctobus : NDBusDeviceBase
    {
        /*
		 * Device Address Table (from NEC-01 ND-500 Course):
		 *
		 *                                    FIRST   LAST  IDENT  INT.LEVEL   SINTRAN-III
		 * HARDWARE DEVICE NAME               DEVNO  DEVNO  -CODE 10 11 12 13  LOG. DEVNO
		 *
		 * OCTOBUS INTERFACE        1        100400 100407  40,41           X
		 * OCTOBUS INTERFACE        2        100410 100417  42,43           X
		 * OCTOBUS INTERFACE        3        100420 100427  44,45           X
		 * OCTOBUS INTERFACE        4        100430 100437  46,47           X
		 *
		 * Each interface has Input Controller (even ident) and Output Controller (odd ident).
		 * Ident formula: Ident = ((DevAddr - 100200) / 4) + 20
		 *
		 * DEBUNK (2026-07-15, byte-level carve of the L-VSX-500 resident image):
		 * the IDENT codes in this course table are WRONG for the L07 build.
		 * ITB13+37B/+40B contain the IOCT0/OOCT0 datafield addresses (123511/
		 * 123537, appearing nowhere else in the segment), i.e. interface 0 uses
		 * idents 37B (input) and 40B (output) on level 13. The formula above
		 * yields 60B and is also wrong. See the constructor comment and
		 * NDInsight/SINTRAN/ND5000/OCTOBUS-ND100-ND5000-REFERENCE.md.
		 */

        /*
		 * ╔══════════════════════════════════════════════════════════════════════════════╗
		 * ║                    OCTOBUS TRANSMIT WORD FORMAT (NPL-VERIFIED)               ║
		 * ╠══════════════════════════════════════════════════════════════════════════════╣
		 * ║                                                                              ║
		 * ║  Written to OutputWriteCommand register (+5 / 100405 octal).                 ║
		 * ║  The word is a 16-bit SOFTWARE-FORMAT OCTOBUS FRAME - the same layout        ║
		 * ║  documented in ND-05.020.01 Appendix 2 section 2.5 and seen by the           ║
		 * ║  ND-5000 microprogram in AOB/AIB:                                            ║
		 * ║                                                                              ║
		 * ║  | 15 | 14 |    13 - 8    |  7  |  6  |  5  |  4  |     3 - 0     |          ║
		 * ║  |  C |  B | DEST station |  E  |  K  |  M  |  S  | number/data   |          ║
		 * ║                                                                              ║
		 * ║  NPL EVIDENCE (PH-P2-OPPSTART.NPL:3929-3932, CH5CPUPRESENT):                 ║
		 * ║    ASTATION\/COMD=:5STATION                                                  ║
		 * ║    A SH 10 BONE CBIT BONE EBIT=:X   % SH 10 octal = shift left 8:            ║
		 * ║                                     %   station into bits 13-8               ║
		 * ║                                     % CBIT = bit 15, EBIT = bit 7            ║
		 * ║    T:=100405; A\/CMMACLE; *IOXT     % masterclear Samson (CMMAC = 041B)      ║
		 * ║    A:=X\/CMACONT; *IOXT             % continue accp     (CMACO = 042B)       ║
		 * ║                                                                              ║
		 * ║  Cross-check with the hardware manual: EBIT | CMMAC = 200B | 041B = 241B     ║
		 * ║  = exactly the "master clear" emergency code in ND-05.020.01 ch. 5.3.9,      ║
		 * ║  and EBIT | 044B = 244B = "terminate ACCP". The E bit in the frame IS        ║
		 * ║  the emergency bit; the manual quotes the whole info byte in octal.          ║
		 * ║                                                                              ║
		 * ╠══════════════════════════════════════════════════════════════════════════════╣
		 * ║  DEBUNK - the old "TRANSMIT-ON-OCTOBUS trace" table:                         ║
		 * ║                                                                              ║
		 * ║  An earlier version of this file documented a conflicting header layout      ║
		 * ║  (C=bit 9, B=bit 8, dest=bits 7-2) with these "trace-verified" octal         ║
		 * ║  values: 1404, 1424, 0450, 0074. Those values are simply the correct         ║
		 * ║  frames with their two trailing OCTAL ZEROS DROPPED:                         ║
		 * ║                                                                              ║
		 * ║  | Dest | Ctrl | Bcast | "trace" | real    | real frame decode  |            ║
		 * ║  |   1  |  1   |   1   | 1404    | 140400B | 0xC100 C,B,dest=1  |            ║
		 * ║  |   5  |  1   |   1   | 1424    | 142400B | 0xC500 C,B,dest=5  |            ║
		 * ║  |  10  |  0   |   1   | 0450    | 045000B | 0x4A00 B,dest=10   |            ║
		 * ║  |  15  |  0   |   0   | 0074    | 007400B | 0x0F00 dest=15     |            ║
		 * ║                                                                              ║
		 * ║  (C<<9)|(B<<8)|(dest<<2) is exactly the true frame shifted right 6 bits,     ║
		 * ║  so the NPL and the trace AGREE on the frame layout above. The old bit       ║
		 * ║  positions were an artifact of the truncated octal values - do not           ║
		 * ║  reintroduce them.                                                           ║
		 * ║                                                                              ║
		 * ╚══════════════════════════════════════════════════════════════════════════════╝
		 */

        #region Private Fields

        // Interface configuration
        private readonly byte _thumbwheel;

        // CPU references
        private NDSharedMemory? _sharedMemory;
        private IND500Cpu _nd500Cpu;
        // A microword CpuND5000UC does NOT implement the transport IND500Cpu, so it is never
        // stored in _nd500Cpu; this flag records "a microword CPU station is attached" so the
        // card is not treated as CPU-less (which forces loopback). Set by AttachMicrocodeStation.
        private bool _microcodeCpuAttached;
        private RAM _deviceRam;

        // Input controller state (Receive)
        private ReceiveStatusBits _inputStatus;
        private ControlWordBits _inputControl;
        private uint _inputDataRegister;


        // Output controller state (Transmit)
        private TransmitStatusBits _outputStatus;
        private ControlWordBits _outputControl;
        private uint _outputDataRegister;

        // Interrupt request flip-flops - EVENT-latched, cleared by IDENT.
        //
        // TPE OCTOBUS B00 evidence (live run 2026-07-15, file-trace.txt): with the
        // old LEVEL-triggered logic (RFT AND InterruptEnable), enabling the output
        // interrupt while RFT was already set (idle = ready) fired a spurious
        // interrupt BEFORE the transmit; IDENT consumed it (and cleared the enable
        // bit), so the real transfer-complete event later never interrupted.
        // TPE tests 1/2/4 then failed with "Mismatch between RFT, interrupt
        // enabled and detected ... No Octobus interrupt detected".
        //
        // Real-hardware model: the flip-flop is SET by the EVENT (input: a word
        // arrived; output: a transfer completed), the enable bit only GATES the
        // interrupt line (line = FF AND enable), and IDENT clears the FF - not
        // the enable bit. Enabling with RFT already set does NOT fire, because
        // idle-ready is a state, not an event.
        private bool _inputIrqPending;

        /// <summary>
        /// Number of input events that latched the request flip-flop (every call to
        /// <c>RaiseInputEvent</c>).
        /// </summary>
        /// <remarks>
        /// Diagnostic only; never read by emulation logic. Paired deliberately with
        /// <see cref="InputIrqDelivered"/> and <see cref="InputIrqRaisedWhileDisabled"/> because a
        /// single count cannot be checked against anything - see standoff section 157. The three
        /// together answer one question: does an answer written by the ND-5000 actually reach the
        /// ND-100 as an interrupt, or does it latch and stay latched.
        /// </remarks>
        public long InputIrqRaises;

        /// <summary>
        /// Number of times IDENT actually acknowledged the INPUT controller, i.e. the interrupt was
        /// really delivered to the ND-100.
        /// </summary>
        public long InputIrqDelivered;

        /// <summary>
        /// Number of input events that latched the request flip-flop while the interrupt ENABLE was
        /// clear, so the line could not fire.
        /// </summary>
        /// <remarks>
        /// This is the discriminator. IDENT is a ONE-SHOT acknowledge - it clears the request
        /// flip-flop AND the enable bit, so the driver must re-arm the enable before another
        /// interrupt can be delivered. If this counter climbs while
        /// <see cref="InputIrqDelivered"/> stays near zero, events are arriving and being latched
        /// with nothing ever fetching them, which is indistinguishable from silence on the ND-100
        /// side and would leave it spinning in a delay loop.
        /// </remarks>
        public long InputIrqRaisedWhileDisabled;
        private bool _outputIrqPending;


        // Station address (set during detection)
        private ushort _stationAddress;

        // Message queues
        private Queue<OctobusMessage> _receiveQueue;
        private Queue<OctobusMessage> _transmitQueue;

        // Receive FIFO for data words (separate from message queue)
        // The FIFO holds raw 16-bit data words received via loopback or from ND-500
        private Queue<ushort> _receiveFifo;
        private const int ReceiveFifoMaxSize = 16;  // Maximum FIFO depth

        // Frames that arrived from the octobus while the 16-word receive FIFO
        // was full. On the real bus the receiver answers Ack=10 (destination
        // busy) and the SENDER's hardware retries the frame until it is
        // accepted. The emulator delivers frames synchronously, so the retry
        // is modelled receiver-side: busy frames wait here (in arrival order)
        // and are moved into the FIFO as the software drains it. Needed for
        // multibyte replies longer than 16 frames (e.g. the 132-byte OMD-0
        // "Get present stations" reply, OCTOBUS-TEST-PROTOCOL-RE.md 3.6).
        private readonly Queue<ushort> _busyRetryQueue = new Queue<ushort>();

        // ── Inbound-frame LATENCY model (2026-07-18 octobus bring-up) ──
        // A station's reply reaches this card over the serial octobus AFTER the
        // ND-100 finished transmitting its request - the ACCP has to receive,
        // process and re-transmit, which takes real time. The fabric, however,
        // delivers a station's reply frames SYNCHRONOUSLY, nested inside the
        // ND-100's own OutputWriteCommand (+5) IOX that sent the request's EOMB.
        // That made the reply's level-13 input interrupt fire in the MIDDLE of
        // TPE's send routine, so TPE's handler consumed the frames in the wrong
        // context and its later receive loop found nothing - "No answer from
        // Octobus station number: 10D" (TPE OCTOBUS B00 test 4/5, reproduced by
        // OctobusTpeBootHarnessTests). Root cause: zero-latency reply delivery.
        //
        // Fix: inbound fabric frames are QUEUED here (in strict arrival order)
        // and released into the receive FIFO one per Clock() tick, starting a
        // few ticks after arrival - i.e. AFTER the sending IOX has completed and
        // TPE is in its receive loop. This models the bus/ACCP round-trip
        // latency and makes every reply frame raise its own input interrupt, as
        // the real hardware does (one frame per interrupt is exactly what TPE's
        // receive handler expects). Loopback traffic (dest 0, tests 1-3) never
        // comes through here - it echoes via ProcessTransmitQueue - so the
        // stand-alone loopback tests are unaffected.
        private struct InboundFrame { public ushort Frame; public byte Source; }
        private readonly Queue<InboundFrame> _inboundDelay = new Queue<InboundFrame>();
        private int _inboundTicksToNext;

        // Initial latency before the FIRST queued reply frame lands (ticks =
        // CPU clock cycles), then one frame every INBOUND_INTERVAL ticks. Small
        // but non-zero: the only hard requirement is that the first frame lands
        // AFTER the sending IOX returns; the spacing then gives TPE one input
        // interrupt per frame. Values are emulator timing, not datasheet-exact.
        // Small: the only hard requirement is that the FIRST reply frame lands a
        // few instructions AFTER the request's sending IOX returns (so the input
        // interrupt does not fire mid-send). Multi-frame draining does NOT depend
        // on this spacing - the level-sensitive re-assert in Read(InputReadData)
        // re-fires the interrupt while the FIFO holds data, so TPE drains the whole
        // reply however the frames are spaced (timing-robust; the earlier large
        // fixed spacing was flaky against the wall-clock-paced RTC).
        private const int INBOUND_LATENCY = 8;
        private const int INBOUND_INTERVAL = 2;

        // MUDOM flag indicator (multi-domain capability)
        private bool _mudomDetected;

        // Loopback mode: when enabled, data written to output is echoed to input
        // Used by test programs to verify interface functionality
        private bool _loopbackMode;

        // The octobus itself: station registry + frame routing (see OctobusFabric.cs).
        // The ND-100 side of this card is itself a station on the fabric (station 1,
        // the ND-120 CPU per the station table) via the ND100StationAdapter below.
        private readonly OctobusFabric _fabric;

        // The ND-5000 (SAMSON) access-module station, created by AttachCpu
        private OctobusND5000Station _nd5000Station;

        /// <summary>
        /// EVERY ND-5000 station on this card, one per CPU (stations 70B-73B). The single
        /// <see cref="_nd5000Station"/> field is the one attached LAST and is kept for the code
        /// that was written for one CPU; everything that must reach each CPU - the X5ACT write
        /// notification, the clock-driven poll, CONTINUE ACCP - walks this list.
        /// </summary>
        private readonly System.Collections.Generic.List<OctobusND5000Station> _nd5000Stations =
            new System.Collections.Generic.List<OctobusND5000Station>();

        /// <summary>The ND-5000 stations on this card, in the order they were attached.</summary>
        public System.Collections.Generic.IReadOnlyList<OctobusND5000Station> ND5000Stations => _nd5000Stations;

        /// <summary>Take a station off the fabric and out of the list, if it is there.</summary>
        private void RemoveNd5000StationAt(byte stationNumber)
        {
            for (int i = _nd5000Stations.Count - 1; i >= 0; i--)
            {
                if (_nd5000Stations[i].StationNumber == stationNumber)
                {
                    _fabric.UnregisterStation(stationNumber);
                    _nd5000Stations.RemoveAt(i);
                }
            }
        }

        #endregion

        #region Public Properties

        /// <summary>
        /// Second ident code for Output Controller
        /// Input Controller uses base IdentCode, Output uses IdentCode2
        /// </summary>
        public ushort IdentCode2 { get; }

        /// <summary>
        /// Output controller base offset (+4 from input base)
        /// Source: s3vs-4.symb line 12979: OOCT0 at 100400+4
        /// </summary>
        public const int OutputControllerOffset = 4;

        /// <summary>
        /// Station address on Octobus
        /// </summary>
        public ushort StationAddress => _stationAddress;

        /// <summary>
        /// True if SAMSON CPU detected (MUDOM flag)
        /// </summary>
        public bool HasND5000Cpu => _mudomDetected;

        /// <summary>
        /// Data ready flag from status register
        /// </summary>
        public bool IsDataReady => (_inputStatus & ReceiveStatusBits.ReadyForTransfer) != 0;

        /// <summary>
        /// The octobus fabric this interface is connected to.
        /// Register additional device stations here (or via RegisterStation).
        /// </summary>
        public IOctobusFabric Fabric => _fabric;

        /// <summary>
        /// The ND-5000 access-module station created by AttachCpu, or null when
        /// no SAMSON CPU is attached. Gives access to the AIB/AOB handshake state.
        /// </summary>
        public OctobusND5000Station? ND5000Station => _nd5000Station;

        /// <summary>FUNCTIONAL (ungated): give the ND-5000 station a chance to OVERRIDE this
        /// MPM-window read. During a DUCS/CMRWC read-back the station supplies the control-store
        /// microwords and the trailing checksum addend that JRWCS expects, modelling the ACCP's
        /// DMA into the parameter field. Returns true and updates <paramref name="value"/> when
        /// the station intercepts; false otherwise.</summary>
        public bool TryOverrideMpmRead(uint addr, bool isByte, ref ushort value)
        {
            for (int i = 0; i < _nd5000Stations.Count; i++)
            {
                if (_nd5000Stations[i].TryOverrideMpmRead(addr, isByte, ref value))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// ND-5000 mailbox activation notification from the ND-100 memory write path: a
        /// halfword in the MPM window just went to 0. Forward to the station, which owns the
        /// per-CPU ext-block geometry and decides whether this is the real X5ACT (0xFFFF-&gt;0),
        /// self-discovers the mailbox base, and wakes the shared servicer. No-op if no station.
        /// </summary>
        public void NotifyMpmZeroWrite(uint addr, bool wasMinusOne)
        {
            for (int i = 0; i < _nd5000Stations.Count; i++)
                _nd5000Stations[i].OnMpmActivationWrite(addr, wasMinusOne);
        }

        #endregion

        #region Constructor

        /// <summary>
        /// Create Octobus interface
        /// </summary>
        /// <param name="thumbwheel">Interface number (0-3)</param>
        /// <param name="name">Device name</param>
        /// <param name="maxunits">Maximum number of units</param>
        public NDBusOctobus(byte thumbwheel, string name = "Octobus", byte maxunits = 4) : base(name, maxunits)
        {
            _thumbwheel = thumbwheel;

            /*
			 * Device address mapping:
			 *
			 * Each interface has 8 registers total:
			 *   - Input controller at +0 to +3
			 *   - Output controller at +4 to +7
			 * Address spacing: 010 octal (8 registers per interface).
			 * Output base 100404 is BYTE-VERIFIED: the resident commoncode
			 * E-frame sender at 063247 IOXTs literal constants 100405 (write
			 * data) and 100406 (read status); input base 100400 follows from
			 * the +4 controller spacing (s3vs-4.symb: OOCT0 at 100400+4).
			 *
			 * IDENT codes - LIVE-VERIFIED by TPE OCTOBUS B00 (run 2026-07-15):
			 * the LIST-OCTOBUS-DEVICES command prints the hardware's expected
			 * table verbatim:
			 *
			 *   OCTOBUS       HARDWARE   IDENT CODES LVL 13
			 *   CONTROLLER    DEV.NO.    Receive - Transmit
			 *       1         100400        40        41
			 *       2         100410        42        43
			 *       3         100420        44        45
			 *       4         100430        46        47
			 *
			 * Receive = input controller, Transmit = output controller, all on
			 * level 13. This matches the NEC-01 course catalogue table and covers
			 * ALL FOUR interfaces (unlike SINTRAN, whose OCSTART only handles
			 * interface 0). With the earlier provisional codes 37B/40B, TPE got
			 * the level-13 interrupt but did not attribute the returned ident to
			 * the octobus controller -> "No Octobus interrupt detected".
			 *
			 * OPEN QUESTION (do not delete): the L-VSX-500 L07 byte evidence
			 * ITB13=154075, MEM[ITB13+37B]=123511=IOCT0, MEM[ITB13+40B]=123537=
			 * OOCT0 seemed to say idents 37B/40B. Since the hardware idents are
			 * 40B/41B (TPE), the ITB13 slot index is evidently NOT the ident code
			 * itself - the table interpretation (base/offset) needs a re-read.
			 * The "60B/61B" ident-formula claim remains refuted.
			 */
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("100400");
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o40");
                    IdentCode2 = (ushort)Numeric.ParseIntValue("o41");
                    break;

                case 1:
                    base.NDBusAddressBase = Numeric.ParseIntValue("100410");
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o42");
                    IdentCode2 = (ushort)Numeric.ParseIntValue("o43");
                    break;

                case 2:
                    base.NDBusAddressBase = Numeric.ParseIntValue("100420");
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o44");
                    IdentCode2 = (ushort)Numeric.ParseIntValue("o45");
                    break;

                case 3:
                    base.NDBusAddressBase = Numeric.ParseIntValue("100430");
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o46");
                    IdentCode2 = (ushort)Numeric.ParseIntValue("o47");
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(thumbwheel), "Thumbwheel must be 0-3");
            }

            base.SetMemoryName($"Octobus-{Numeric.Num2Str(thumbwheel, trim: true)}");

            // Connected to interrupt level 13
            base.InterruptLevel = 13;

            // 8 registers total (+0 to +7)
            // Source: s3vs-4.symb shows IOCT0 at 100400, OOCT0 at 100400+4
            base.NDBusAddressLength = 8;

            // Initialize message queues
            _receiveQueue = new Queue<OctobusMessage>();
            _transmitQueue = new Queue<OctobusMessage>();
            _receiveFifo = new Queue<ushort>();

            // Initialize shared memory
            // (2 x 128 MB, and nothing reads it from this card: it is made the first time the
            // SharedMemory property is read, not for every card. The 5MPM below is the card's real one.)

            // The MPM-5 (5MPM) is HARDWARE on the octobus/MPM card (PCB 3109 = octobus +
            // MPM), present whenever the card is - independent of whether an ND-5000 CPU
            // is attached. Create it here (as the ND500 3022 NDBusND500IF does in its
            // constructor) so the 5MPM shows up as shared (KMPM5) memory in the ND-100
            // memory map / SINTRAN's LOCAL-vs-MPM5 probe even for a bare card. Same
            // window as the 3022 (0x420000, 8 MB). AttachNd5000Cpu's InitializeSharedMemory
            // is guarded (DeviceRAM==null), so it reuses this same window.
            InitializeSharedMemory(NDBusND500IF.DEFAULT_SHARED_MEMORY_START,
                                   NDBusND500IF.DEFAULT_SHARED_MEMORY_SIZE);

            // Set interface ready
            // Input (Receive): FifoNotFull bit SET after initialization (FIFO is empty, has space)
            _inputStatus = ReceiveStatusBits.FifoNotFull;
            // Output (Transmit): ReadyForTransfer (bit 3) indicates ready to send
            // NotPresent (bit 6) is CLEAR when interface exists
            _outputStatus = TransmitStatusBits.ReadyForTransfer;

            // Enable loopback by default (no CPU attached at construction time)
            // This allows test programs to verify interface functionality
            _loopbackMode = true;

            // Initialize interrupt state (ensures InterruptBits is in sync with status)
            UpdateInterruptState();

            // Create the octobus fabric and hook this ND-100 interface onto it
            // as station 1 (the ND-120 CPU per the station table in ND-05.020.01
            // page 329). Frames sent by other stations to station 1 land in this
            // card's receive FIFO and raise the input interrupt - that is the
            // ND-5000 -> ND-100 talk-back path.
            _fabric = new OctobusFabric();
            _stationAddress = ND100StationNumber;
            _fabric.RegisterStation(new ND100StationAdapter(this, ND100StationNumber));

            // Register default station 10 (SCSI controller) for test compatibility.
            // Wire station 10 decimal = 12 octal, which is a valid SCSI slot
            // (SCSI range is 10-13 octal = 8-11 decimal... 12B = 10 decimal falls
            // inside 10B..13B). The CONFIG trace queried this exact wire number.
            RegisterStation(new OctobusSimpleStation(10, OctobusStationType.SCSI));

#if DEBUG_DETAIL
            Log($"Octobus interface {thumbwheel} created: Input base={Numeric.Num2Str(NDBusAddressBase)}, " +
                $"Ident={Numeric.Num2Str(IdentCode)}/{Numeric.Num2Str(IdentCode2)}");
#endif
        }

        #endregion

        #region CPU Attachment

        /// <summary>
        /// The station number this ND-100 interface occupies on the octobus.
        /// Station 1 = ND-120 CPU per the station table (ND-05.020.01 page 329).
        /// </summary>
        public const byte ND100StationNumber = 1;

        /// <summary>
        /// Attach ND-5000 (SAMSON) CPU at the default CPU station 70 octal (56 decimal).
        /// </summary>
        public void AttachCpu(IND500Cpu cpu)
        {
            AttachCpu(cpu, OctobusND5000Station.DefaultStationNumber);
        }

        /// <summary>
        /// Attach ND-5000 (SAMSON) CPU to this Octobus interface.
        ///
        /// Mirrors the NDBusND500IF.AttachCpu pattern for the 3022/5015 generation:
        /// creates the ND-5000 access-module station (OctobusND5000Station), wires
        /// it onto the fabric at the given station number (ND-5000 CPUs occupy
        /// stations 70-76 octal = 56-62 decimal), and subscribes the station to
        /// the CPU's TagWritten event for the microcode -> AIB direction.
        ///
        /// After this, SINTRAN-style traffic works end to end:
        /// - ND-100 emergency frames (CMMACLE 241B) reset the CPU
        /// - kicks reach the station's KickReceived event / AOB with ATRAP+OMESS
        /// - microcode AIB writes (with kicks enabled) arrive back at this card's
        ///   receive FIFO as station-1 frames and raise the input interrupt
        /// </summary>
        /// <param name="cpu">ND-500/5000 CPU implementation (CpuND500 or SimulatedND500)</param>
        /// <param name="stationNumber">Octobus station for this CPU (56-62 decimal = 70-76 octal)</param>
        public void AttachCpu(IND500Cpu cpu, byte stationNumber)
        {
            _nd500Cpu = cpu;
            _mudomDetected = true;

            // Real CPU attached: frames now route via the fabric, not loopback
            // (Reset() recomputes this the same way)
            _loopbackMode = false;

            // Replace a previous station AT THIS NUMBER only: a CPU attached at another
            // station number is another CPU and stays.
            RemoveNd5000StationAt(stationNumber);

            _nd5000Station = new OctobusND5000Station(stationNumber);
            _nd5000Station.AttachFabric(_fabric);
            _nd5000Station.AttachCpu(cpu);
            _fabric.RegisterStation(_nd5000Station);
            _nd5000Stations.Add(_nd5000Station);

#if DEBUG_DETAIL
            Log($"SAMSON CPU attached: {cpu.GetType().Name} at station {stationNumber} (decimal)");
#endif
        }

        /// <summary>
        /// Create and fabric-register an <see cref="OctobusND5000Station"/> for a MICROWORD
        /// <c>CpuND5000UC</c>, WITHOUT wiring a transport <see cref="IND500Cpu"/>. Returns the
        /// station so the caller can complete the attach with
        /// <c>station.AttachMicrocodeCpu(cpu, cpu.Memory)</c>.
        /// </summary>
        /// <param name="stationNumber">Octobus station for this CPU (56-62 decimal = 70-76 octal).</param>
        /// <returns>The created, fabric-registered station.</returns>
        /// <remarks>
        /// <para>
        /// This is the microword-CPU counterpart of <see cref="AttachCpu(IND500Cpu, byte)"/>. It
        /// does the SAME station creation and fabric registration, but omits the transport wiring
        /// <c>_nd500Cpu = cpu</c> / <c>station.AttachCpu(cpu)</c> - the microword CPU does not
        /// implement <see cref="IND500Cpu"/> and reaches memory through its own
        /// <c>IMicroMemory</c>. Sharing that memory with this station's MPM window is the caller's
        /// job (see <c>MpmBackedMicroMemory</c>).
        /// </para>
        /// <para>
        /// It sets <see cref="_microcodeCpuAttached"/> so the card is NOT treated as CPU-less
        /// (which would force loopback in <see cref="ProcessTransmitQueue"/> and on
        /// <see cref="Reset"/>), and flips the card out of loopback exactly as the functional path
        /// does.
        /// </para>
        /// </remarks>
        public OctobusND5000Station AttachMicrocodeStation(byte stationNumber)
        {
            _microcodeCpuAttached = true;
            _mudomDetected = true;

            // Microword CPU attached: frames route via the fabric, not loopback
            // (Reset() recomputes this the same way, now honouring _microcodeCpuAttached).
            _loopbackMode = false;

            // Replace a previous station AT THIS NUMBER only.
            RemoveNd5000StationAt(stationNumber);

            _nd5000Station = new OctobusND5000Station(stationNumber);
            _nd5000Stations.Add(_nd5000Station);
            _nd5000Station.AttachFabric(_fabric);
            // NOTE: deliberately NO _nd5000Station.AttachCpu(cpu) - that is the transport Port-B /
            // TagWritten wiring for an IND500Cpu, which AttachMicrocodeCpu also omits by design.
            _fabric.RegisterStation(_nd5000Station);

#if DEBUG_DETAIL
            Log($"SAMSON microword CPU station created at station {stationNumber} (decimal)");
#endif
            return _nd5000Station;
        }

        #endregion

        #region Station Management

        /// <summary>
        /// Register a station on the octobus fabric.
        /// The station will receive frames addressed to its station number.
        /// </summary>
        /// <param name="station">Station implementation to register</param>
        public void RegisterStation(IOctobusStation station)
        {
            // Stations built on OctobusStationBase reply asynchronously through
            // the fabric (e.g. the OMD-0 Test Protocol responder) - attach it
            // here so a plain RegisterStation gives a fully talking station.
            if (station is OctobusStationBase stationBase)
                stationBase.AttachFabric(_fabric);

            _fabric.RegisterStation(station);
#if DEBUG_DETAIL
            Log($"Station {station.StationNumber} ({station.StationType}) registered on Octobus");
#endif
        }

        /// <summary>
        /// Unregister a station from the octobus fabric.
        /// </summary>
        /// <param name="stationNumber">Station number to unregister</param>
        /// <returns>True if station was found and removed</returns>
        public bool UnregisterStation(byte stationNumber)
        {
            bool removed = _fabric.UnregisterStation(stationNumber);
#if DEBUG_DETAIL
            if (removed)
                Log($"Station {stationNumber} unregistered from Octobus");
#endif
            return removed;
        }

        /// <summary>
        /// Check if a station is registered at the given number.
        /// </summary>
        public bool HasStation(byte stationNumber)
        {
            return _fabric.HasStation(stationNumber);
        }

        /// <summary>
        /// Get all registered station numbers.
        /// </summary>
        public IEnumerable<byte> GetRegisteredStations()
        {
            return _fabric.GetRegisteredStations();
        }

        /// <summary>
        /// Get the number of registered stations (including this card's own
        /// station-1 adapter).
        /// </summary>
        public int StationCount => _fabric.StationCount;

        /// <summary>
        /// Debug: Get station for testing.
        /// </summary>
        public IOctobusStation? GetStation(byte stationNumber)
        {
            return _fabric.GetStation(stationNumber);
        }

        /// <summary>
        /// Debug: Get parsed command info for testing.
        ///
        /// The word written to +5 (100405) is a 16-bit software-format octobus
        /// frame - the SAME layout the ND-5000 side sees in AOB/AIB:
        ///   Bit 15   = C (Control flag, NPL symbol CBIT)
        ///   Bit 14   = B (Broadcast flag)
        ///   Bits 13-8 = Destination station (6 bits)
        ///   Bit 7    = E (Emergency, NPL symbol EBIT)
        ///   Bits 6-0 = Command code / data
        ///
        /// NPL-VERIFIED (PH-P2-OPPSTART.NPL:3930-3932, via
        /// NDInsight/SINTRAN/Devices/Octobus/OCTOBUS-PROTOCOL-REFERENCE.md):
        ///   A SH 10 BONE CBIT BONE EBIT =: X    % 10 octal = shift left 8: station into bits 13-8
        ///   T:=100405; A \/ CMMACLE; *IOXT      % frame = C | E | station&lt;&lt;8 | CM-code
        ///
        /// NOTE ON THE OLD "TRACE-VERIFIED" TABLE: an earlier version of this file
        /// documented a conflicting layout (C=bit 9, B=bit 8, dest=bits 7-2) from a
        /// CONFIG trace. Those trace values were simply missing their two trailing
        /// octal zeros: 1404B is really 140400B = 0xC100 (C=1,B=1,dest=1),
        /// 1424B = 142400B (dest=5), 0450B = 045000B (B=1,dest=10), 0074B =
        /// 007400B (dest=15) - all exactly this format. The two sources agree.
        /// </summary>
        public (int destination, bool controlFlag, bool broadcastFlag, byte dataByte) ParseCommand(ushort value)
        {
            bool controlFlag = (value & (1 << 15)) != 0;
            bool broadcastFlag = (value & (1 << 14)) != 0;
            int destination = (value >> 8) & 0x3F;
            byte dataByte = (byte)(value & 0xFF);
            return (destination, controlFlag, broadcastFlag, dataByte);
        }

        /// <summary>
        /// Debug: Get loopback mode state.
        /// </summary>
        public bool IsLoopbackEnabled => _loopbackMode;

        #endregion

        #region Interrupt Handling

        /// <summary>
        /// Override IDENT to return the appropriate controller ident code.
        /// The Octobus has two ident codes: input controller (base IdentCode)
        /// and output controller (IdentCode2). Input controller has priority.
        ///
        /// IDENT is a ONE-SHOT acknowledge: it clears BOTH the interrupt request
        /// flip-flop AND the InterruptEnable bit of the acknowledged controller;
        /// software must re-enable to get the next interrupt. TPE OCTOBUS B00
        /// test 2 proved this (run 3, 2026-07-16): with the enable kept, pattern
        /// iterations after the first interrupted again and TPE reported
        /// "Not enabled for Octobus interrupt / Octobus interrupt detected" -
        /// TPE expects the controller to be self-disarmed after its IDENT and
        /// polls the remaining patterns. (Same ack semantics as NDBusEthernetII.)
        /// Combined with the EVENT-latched FFs (run 2 evidence: enable with idle
        /// RFT must not fire), this is the full verified interrupt model.
        /// </summary>
        internal override ushort IDENT(ushort level)
        {
            ushort activeIdent = 0;

            // Return if interrupt bit is not set
            if ((InterruptBits & 1 << level) == 0) return 0;

            // Which controller is requesting? (FF latched by event, gated by enable)
            bool inputInterruptPending = _inputIrqPending && (_inputStatus & ReceiveStatusBits.InterruptEnable) != 0;
            bool outputInterruptPending = _outputIrqPending && (_outputStatus & TransmitStatusBits.InterruptEnable) != 0;

            // Input controller has priority
            if (inputInterruptPending)
            {
                // One-shot acknowledge: clear request FF AND enable (re-arm required)
                _inputIrqPending = false;
                _inputStatus &= ~ReceiveStatusBits.InterruptEnable;
                InputIrqDelivered++;       // diagnostic only - standoff section 157
                activeIdent = IdentCode;   // 40 for interface 0
#if DEBUG_DETAIL
                Log($"IDENT on level {level} - {Numeric.Num2Str(activeIdent)} (Input request FF + enable cleared, one-shot)");
#endif
            }
            else if (outputInterruptPending)
            {
                // One-shot acknowledge: clear request FF AND enable (re-arm required)
                _outputIrqPending = false;
                _outputStatus &= ~TransmitStatusBits.InterruptEnable;
                activeIdent = IdentCode2;  // 41 for interface 0
#if DEBUG_DETAIL
                Log($"IDENT on level {level} - {Numeric.Num2Str(activeIdent)} (Output request FF + enable cleared, one-shot)");
#endif
            }

            // Update interrupt line after clearing the request flip-flop
            UpdateInterruptState();

            return activeIdent;
        }

        /// <summary>
        /// Recompute the interrupt line.
        ///
        /// EVENT-TRIGGERED LOGIC: line = request-FF AND InterruptEnable (per
        /// controller). The FFs are set by RaiseInputEvent/RaiseOutputEvent at
        /// the moment a word arrives / a transfer completes, and cleared by
        /// IDENT. RFT is a STATUS bit, deliberately NOT part of the line logic -
        /// idle-ready must not interrupt (TPE tests 1/2/4).
        /// </summary>
        private void UpdateInterruptState()
        {
            // Input (Receive) interrupt: event FF AND InterruptEnabled
            bool inputActive = _inputIrqPending &&
                               ((_inputStatus & ReceiveStatusBits.InterruptEnable) != 0);

            // Output (Transmit) interrupt: event FF AND InterruptEnabled
            bool outputActive = _outputIrqPending &&
                                ((_outputStatus & TransmitStatusBits.InterruptEnable) != 0) &&
                                ((_outputStatus & TransmitStatusBits.Busy) == 0);


            bool shouldInterrupt = inputActive || outputActive;

            SetInterruptBit(shouldInterrupt);

#if DEBUG_DETAIL
            if (shouldInterrupt)
            {
                string source = "";
                if (inputActive) source += "[Input]";
                if (outputActive) source += (source.Length > 0 ? " " : "") + "[Output]";
                Log($"Interrupt active on level 13, source {source}");
            }
#endif
        }

        /// <summary>
        /// EVENT: a word arrived at the input controller (FIFO enqueue, message
        /// from the ND-5000, or external signal). Latches the input request FF;
        /// the line fires if the input interrupt is enabled.
        /// </summary>
        private void RaiseInputEvent()
        {
            // Diagnostic counters only - no effect on emulation. See standoff section 157.
            InputIrqRaises++;
            if ((_inputStatus & ReceiveStatusBits.InterruptEnable) == 0)
            {
                InputIrqRaisedWhileDisabled++;
            }

            _inputIrqPending = true;
            UpdateInterruptState();
        }

        /// <summary>
        /// EVENT: the output controller completed a transfer (frame sent on the
        /// bus / command processed). Latches the output request FF; the line
        /// fires if the output interrupt is enabled.
        /// </summary>
        private void RaiseOutputEvent()
        {
            _outputIrqPending = true;
            UpdateInterruptState();
        }

        /// <summary>
        /// Update receive FIFO status bits based on FIFO state
        /// - FifoNotFull (bit 2): SET when FIFO has space, CLEAR when full
        /// - ReadyForTransfer (bit 3): Set when FIFO has data available
        ///
        /// Also releases output back-pressure when FIFO has space again (loopback mode).
        /// </summary>
        private void UpdateReceiveFifoStatus()
        {
            // Update FifoNotFull based on FIFO count
            // Bit 2 has INVERTED logic: SET = has space, CLEAR = full
            if (_receiveFifo.Count >= ReceiveFifoMaxSize)
            {
                // FIFO is full - CLEAR the bit (no space available)
                _inputStatus &= ~ReceiveStatusBits.FifoNotFull;
            }
            else
            {
                // FIFO has space - SET the bit
                _inputStatus |= ReceiveStatusBits.FifoNotFull;

                // In loopback mode, release output back-pressure when FIFO has space
                // Back-pressure sets Busy and clears ReadyForTransfer to block output
                if (_loopbackMode && (_outputStatus & TransmitStatusBits.Busy) != 0)
                {
                    _outputStatus &= ~TransmitStatusBits.Busy;
                    _outputStatus |= TransmitStatusBits.ReadyForTransfer;

                    // The blocked transfer has now completed - that is an EVENT
                    _outputIrqPending = true;
                }
            }

            // Update ReadyForTransfer based on whether FIFO has data
            if (_receiveFifo.Count > 0)
            {
                _inputStatus |= ReceiveStatusBits.ReadyForTransfer;
            }
            else
            {
                _inputStatus &= ~ReceiveStatusBits.ReadyForTransfer;
            }

            // Update interrupt state based on new status
            UpdateInterruptState();
        }

        #endregion

        #region Reset

        /// <summary>
        /// Reset the Octobus interface to initial state
        /// </summary>
        public override void Reset()
        {
            // Reset input controller (Receive)
            _inputStatus = ReceiveStatusBits.FifoNotFull;  // Bit 2 SET after reset (hardware behavior)
            _inputControl = ControlWordBits.None;
            _inputDataRegister = 0;

            // Reset output controller (Transmit)
            // ReadyForTransfer (bit 3) SET, Busy (bit 7) CLEAR, NotPresent (bit 6) CLEAR
            _outputStatus = TransmitStatusBits.ReadyForTransfer;
            _outputControl = ControlWordBits.None;
            _outputDataRegister = 0;

            // Enable loopback mode by default for test programs when no CPU attached. A microword
            // CpuND5000UC attached via AttachMicrocodeStation is a CPU too (it is not in _nd500Cpu),
            // so keep the card OUT of loopback when one is present.
            _loopbackMode = (_nd500Cpu == null && !_microcodeCpuAttached);

            // Clear queues
            _receiveQueue.Clear();
            _transmitQueue.Clear();
            _receiveFifo.Clear();
            _busyRetryQueue.Clear();
            _inboundDelay.Clear(); _inboundTicksToNext = 0; // latency-queued frames too

            // Clear latched interrupt requests
            _inputIrqPending = false;
            _outputIrqPending = false;

            // Reset station address to our fixed octobus station (1 = ND-120 CPU).
            // Station registrations on the fabric survive a controller reset -
            // the bus does not forget its stations when one card clears itself.
            _stationAddress = ND100StationNumber;

            // Clear interrupt
            SetInterruptBit(false);

#if DEBUG_DETAIL
            Log("RESET");
#endif
        }

        #endregion

        #region Shared Memory

        /// <summary>
        /// Get shared memory interface for 5MPM access
        /// </summary>
        public NDSharedMemory SharedMemory => _sharedMemory ??= new NDSharedMemory();

        /// <summary>
        /// Initialize device RAM for shared memory region
        /// </summary>
        /// <param name="startAddress">Physical start address</param>
        /// <param name="size">Size in bytes</param>
        public void InitializeSharedMemory(uint startAddress, uint size)
        {
            _deviceRam = new RAM(startAddress, size, $"Octobus_SharedRAM_{MemoryName}");

            // Classify this window as MPM-5 (KMPM5 = 0x04), exactly as the ND500 3022
            // (NDBusND500IF) does for its DeviceRAM. GetMemoryTypeCode returns this RAM's
            // MemoryType, which SINTRAN's LOCAL-vs-MPM5 probe (OPPSTART/MPM4MAP) and the
            // TPE hardware-config memory map use to recognise the octobus 5MPM as shared
            // (multiport) memory rather than local RAM. Without this the ND-5000 5MPM does
            // not show up as shared memory in the configuration.
            _deviceRam.MemoryType = 0x04; // KMPM5 - MPM5 memory (octobus / ND-5000)
            base.DeviceRAM = _deviceRam;

#if DEBUG_DETAIL
            Log($"Shared memory initialized: Start=0x{startAddress:X8}, Size={size / 1024}KB (KMPM5)");
#endif
        }

        #endregion

        #region Octobus Protocol Documentation

        /*
		
		 *
		 * IMPLEMENTATION NOTES FOR EMULATOR:
		 * ==================================
		 *
		 * Test 4 "Check Octobus configuration" sends query messages to discover stations on the bus.
		 * When sending to station X (e.g., station 10 = SCSI controller), the system expects:
		 *
		 * 1. If station X exists: Station X responds with "Identify yourself" response containing
		 *    its station number. The response source station should match the queried destination.
		 *
		 * 2. If station X does not exist: No response is received (timeout).
		 *
		 * In the current emulator:
		 * - Loopback mode echoes our own transmissions back (for basic interface testing)
		 * - For proper station discovery, we need to either:
		 *   a) Attach actual device emulators at specific station numbers
		 *   b) Simulate station responses based on configured station map
		 *
		 * The test failure "Station number - response message: 11, receive data register: 10"
		 * indicates that when querying station 10, we're not properly simulating station 10's response.
		 * The loopback is echoing data but not formatting it as a proper station 10 response.
		 *
		 */

        #endregion

    }
}
