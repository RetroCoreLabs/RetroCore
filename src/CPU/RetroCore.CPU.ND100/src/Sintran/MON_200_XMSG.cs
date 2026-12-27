//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net;
using System.Reflection.Metadata;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static System.Reflection.Metadata.BlobBuilder;

namespace RetroCore.CPU.ND100.Sintran
{

    #region XMSG Enums


    // Enums converted from XMSG-VALUES-L:SYMB
    // Values are decimal

    /// <summary>
    /// XMSG - Function values (XMSG version L 87.01.05)
    /// </summary>
    public enum XmsgFunction
    {
        /// <summary>Dummy function</summary>
        XFDUM = 0,

        /// <summary>Disconnect from message system</summary>
        XFDCT = 1,

        /// <summary>Get message space</summary>
        XFGET = 2,

        /// <summary>Release message space</summary>
        XFREL = 3,

        /// <summary>Read header from a message (6 bytes)</summary>
        XFRHD = 4,

        /// <summary>Write header to a message (6 bytes)</summary>
        XFWHD = 5,

        /// <summary>Read from message to user buffer</summary>
        XFREA = 6,

        /// <summary>Write from user to message</summary>
        XFWRI = 7,

        /// <summary>Set current message</summary>
        XFSCM = 8,

        /// <summary>Get message status</summary>
        XFMST = 9,

        /// <summary>Open port</summary>
        XFOPN = 10,

        /// <summary>Close port</summary>
        XFCLS = 11,

        /// <summary>Send message to a remote port</summary>
        XFSND = 12,

        /// <summary>Receive a message on a given port</summary>
        XFRCV = 13,

        /// <summary>Get local port status</summary>
        XFPST = 14,

        /// <summary>General status or wait</summary>
        XFGST = 15,

        /// <summary>Service initialization function (privileged)</summary>
        XFSIN = 16,

        /// <summary>Service release function (obsolete)</summary>
        XFSRL = 17,

        /// <summary>Absolute read block from XMSG area (privileged)</summary>
        XFABR = 18,

        /// <summary>Absolute write block to XMSG area (obsolete)</summary>
        XFABW = 19,

        /// <summary>Lock message system (obsolete)</summary>
        XFMLK = 20,

        /// <summary>Unlock message system (obsolete)</summary>
        XFMUL = 21,

        /// <summary>Magic number to system number and port ID</summary>
        XFM2P = 22,

        /// <summary>Port to magic number</summary>
        XFP2M = 23,

        /// <summary>Routing initialise (obsolete)</summary>
        XFRIN = 24,

        /// <summary>Create driver with context (privileged)</summary>
        XFCRD = 25,

        /// <summary>Start driver (privileged)</summary>
        XFSTD = 26,

        /// <summary>Define indirect buffer (obsolete)</summary>
        XFDIB = 27,

        /// <summary>Read from indirect buffer (obsolete)</summary>
        XFRIB = 28,

        /// <summary>Write to indirect buffer (obsolete)</summary>
        XFWIB = 29,

        /// <summary>Request privilege</summary>
        XFPRV = 30,

        /// <summary>Write word 0 and return message</summary>
        XFRTN = 31,

        /// <summary>Receive message and read word 0</summary>
        XFRRH = 32,

        /// <summary>Define user buffer area for current message (privileged)</summary>
        XFDUB = 33,

        /// <summary>Define wake-up context (drivers only)</summary>
        XFWDF = 34,

        /// <summary>Define bank number (drivers only)</summary>
        XFDBK = 35,

        /// <summary>Start multi-function call</summary>
        XFSMC = 36,

        /// <summary>Define max memory for a task (privileged)</summary>
        XFDMM = 37,

        /// <summary>Allocate messages to a task</summary>
        XFALM = 38,

        /// <summary>Free allocated messages</summary>
        XFFRM = 39,

        /// <summary>List messages and ports</summary>
        XFLMP = 40,

        /// <summary>Receive and read message</summary>
        XFRRE = 41,

        /// <summary>Check system and/or user privileges</summary>
        XFCPV = 42,

        /// <summary>Write and return message</summary>
        XFWRT = 43,

        /// <summary>Modify routing tables (privileged - COSROUT only)</summary>
        XFMRT = 44,

        /// <summary>Send message via specified link/netserver (privileged - COSROUT only)</summary>
        /// <remarks>
        /// NDIX (ND-500 Unix, Release C 1988) calls function 45 (055 octal) XETHER, "special
        /// Ethernet call" - the function it uses for every packet it transmits. Very likely the
        /// same kernel function under a different vendor name: "send via a specified netserver" is
        /// exactly what NDIX's XETHER does (A = system, D = own port, X = length, plus the
        /// interface magno). Not proven - would need the kernel dispatch carve for T=45. See
        /// NDInsight NDIX-XMSG-VS-SINTRAN-ETHII-CROSSCHECK-FINDINGS-2026-08-08.md section 2.
        /// </remarks>
        XFSFM = 45,

        /// <summary>Cosrout receive and read message (privileged - COSROUT only)</summary>
        XFCRR = 46,

        /// <summary>General status multiple or wait</summary>
        XFGSM = 47,

        /// <summary>== END MARKER == LEAVE ME HERE PLEASE</summary>
        /// <remarks>
        /// VERSION GATE. In the SINTRAN M-era kernel the function table ends at 47 (XFGSM), so 48
        /// is only the end marker - there is NO function 48. NDIX (Release C 1988) instead defines
        /// 48 (060 octal) as XFRREN, "receive and read, don't wait", its standing receive that it
        /// re-arms after every packet. Against an M-vintage XMSG that call returns invalid function
        /// (XEILF) and, by NDIX's no-recovery design, receive goes dead. Serving NDIX therefore
        /// requires a kernel generation whose function table includes 48 (K/L-era ND-500-serving
        /// kernels need checking). A future NDIX-side trace showing T=48 is NOT this end marker -
        /// it is XFRREN on a newer kernel. See
        /// NDInsight NDIX-XMSG-VS-SINTRAN-ETHII-CROSSCHECK-FINDINGS-2026-08-08.md section 2.
        /// </remarks>
        X5FUN = 48
    }

    /// <summary>
    /// Bit flags (options) in the function code register (T-reg)
    /// Used in XMSG calls to modify behavior
    /// </summary>
    [Flags]
    public enum XmsgOptions
    {
        /// <summary>None</summary>
        None = 0,

        /// <summary>If set, wait if operation not terminated</summary>
        XFWTF = 1 << 15,

        /// <summary>Wake up task on status change (used in XFRCV, XFPST, XFGST, XFRRH, XFRRE)</summary>
        XFWAK = 1 << 14,

        // 13: This bit is overloaded across many uses
        /// <summary>Driver to run with paging on (used in XFSTD)</summary>
        XFPON = 1 << 13,

        /// <summary>High-priority message (in XFSND, XFRTN, XFWRT, XFSFM)  
        /// Also used in XFPST, XFGST to wake task if no high-priority message is pending</summary>
        XFHIP = 1 << 13,

        /// <summary>If XFROU, send to non-local XROUT (system number in A-register, used in XFSND)</summary>
        XFRRO = 1 << 13,

        /// <summary>Allocate/reserve exclusive message buffer(s) (in XFALM, XFGET)  
        /// Free exclusive buffer(s) in XFFRM</summary>
        XFEXC = 1 << 13,

        // 12: Also shared
        /// <summary>Reset message length to 0 before writing (in XFWRI, XFWRT also resets displacement)</summary>
        XFRES = 1 << 12,

        /// <summary>Release message if last byte is read (used in XFRRE)</summary>
        /// <remarks>
        /// NDIX (1988) confirms this bit: XFRMR 0x1000 on XFRRE/XFRREN means "release after read" -
        /// the buffer-recycling bit. Same bit value as XFRES/XFBNC below; the meaning is
        /// function-dependent (this is XFRRE/XFRREN context, XFBNC is XFSND context).
        /// </remarks>
        XFRMR = 1 << 12,

        /// <summary>Bounce message (in XFSND, XFRTN, XFWRT)</summary>
        XFBNC = 1 << 12,

        /// <summary>Forward message (in XFSND, XFRTN, XFWRT, XFSFM)</summary>
        XFFWD = 1 << 11,

        // 10
        /// <summary>Send message to XROUT (see XFRRO), used in XFSND</summary>
        XFROU = 1 << 10,

        /// <summary>Reset message displacement to 0 (used in XFWRT)</summary>
        XFRDI = 1 << 10,

        /// <summary>Secure message — return if not delivered (in XFSND, XFRTN, XFWRT)</summary>
        XFSEC = 1 << 9,

        /// <summary>Send task current message (in XFSND, XFSFM)</summary>
        XFTCM = 1 << 8,

        // WARNING: Bits 8–14 are used for bank number in XFABR

        /// <summary>Indicates system mode call (system domain)</summary>
        XFSYS = 1 << 7
    }


    /// <summary>
    /// Function codes for DRXMSG when called from drivers
    /// </summary>
    public enum DrxmsgFunction
    {
        /// <summary>Get message info</summary>
        XDINF = 1,

        /// <summary>Set byte pointer</summary>
        XDSBP = 2,

        /// <summary>Put byte sequential</summary>
        XDPUS = 3,

        /// <summary>Put byte random</summary>
        XDPUR = 4,

        /// <summary>Get byte sequential</summary>
        XDGES = 5,

        /// <summary>Get byte random</summary>
        XDGER = 6
    }


    /// <summary>
    /// XMSG - Message types: Returned as successful status from XFRCV (nb: max 4 bits)
    /// </summary>
    public enum XmsgXFRCVReturnType
    {
        /// <summary>Normal message</summary>
        XMTNO = 1,

        /// <summary>Routed message (via XROUT)</summary>
        XMROU = 2,

        /// <summary>High priority message</summary>
        XMTHI = 3,

        /// <summary>Return message (abnormal condition)</summary>
        XMTRE = 4,

        /// <summary>XROUT has been kicked (no message)</summary>
        XMKIK = 5,

        /// <summary>Pseudo message (not used)</summary>
        XMTPS = 6
    }


    /// <summary>
    /// XMSG User Error Codes
    /// Returned in the T-register on error
    /// </summary>
    public enum XmsgErrorCode
    {
        /// <summary>Base for standard error system (octal 41000)</summary>
        XKXXX = 16896,

        /// <summary>No more XT-blocks free</summary>
        XENOT = -1,

        /// <summary>Non-local remote port illegal here</summary>
        XEIRM = -2,

        /// <summary>Network layer initialization reject (internal)</summary>
        XENIR = -3,

        /// <summary>Task not allowed any more memory</summary>
        XETMM = -4,

        /// <summary>Facility not yet implemented</summary>
        XENIM = -5,

        /// <summary>Illegal message buffer pointer</summary>
        XEIBP = -6,

        /// <summary>Message buffer not yours</summary>
        XEBNY = -7,

        /// <summary>Illegal function for RT-programs (only drivers)</summary>
        XEIRT = -8,

        /// <summary>No more ports available</summary>
        XENOP = -9,

        /// <summary>Function not available to drivers</summary>
        XEIDR = -10,

        /// <summary>No default message</summary>
        XENDM = -11,

        /// <summary>Message is already chained</summary>
        XEMCH = -12,

        /// <summary>Message is in a queue</summary>
        XEBFC = -13,

        /// <summary>XMSG Kernel already initialised</summary>
        XEAIN = -14,

        /// <summary>Return of a bounce message</summary>
        XEBNC = -15,

        /// <summary>Write Not Allowed (Indirect buffer)</summary>
        XEWNA = -16,

        /// <summary>No valid indirect buffer defined</summary>
        XENVI = -17,

        /// <summary>Illegal function code</summary>
        XEILF = -18,

        /// <summary>Invalid magic number</summary>
        XEIMA = -19,

        /// <summary>Message space full or buffer not available</summary>
        XEMFL = -20,

        /// <summary>Illegal message size or not enough space left</summary>
        XEILM = -21,

        /// <summary>Illegal port number</summary>
        XEIPN = -22,

        /// <summary>Privileged function called without privilege</summary>
        XEPRV = -23,

        /// <summary>Privilege request refused</summary>
        XEPVR = -24,

        /// <summary>Remote system not available</summary>
        XERNA = -25,

        /// <summary>Remote task space overflow</summary>
        XEROV = -26,

        /// <summary>Message already has XMSG buffer (XFDUB)</summary>
        XEXBF = -27,

        /// <summary>Driver called XMSG before return from previous</summary>
        XEDRI = -28,

        /// <summary>No port open (so 'default port' param invalid)</summary>
        XENDP = -29,

        /// <summary>Illegal transfer length for read/write</summary>
        XEITL = -30,

        /// <summary>Illegal displacement in read/write</summary>
        XEIDP = -31,

        /// <summary>Illegal use of reentrant segment in XFDIB</summary>
        XEILR = -32,

        /// <summary>Indirect Buffer not on valid segment</summary>
        XENOS = -33,

        /// <summary>Network sequencing error (internal)</summary>
        XENSE = -34,

        /// <summary>Remote system not defined</summary>
        XERND = -35,

        /// <summary>Remote port closed while message queued</summary>
        XEPCL = -36,

        /// <summary>XMSG not running — do not move, used in SINTRAN</summary>
        XENRU = -37,

        /// <summary>Timeout detected by network layer</summary>
        XENTO = -38,

        /// <summary>No user segment info defined (XFUSG option)</summary>
        XENUS = -39,

        /// <summary>Network remote reject (request retransmit)</summary>
        XEREJ = -40,

        /// <summary>Driver called XMSG with illegal XT-block</summary>
        XEIXT = -41,

        /// <summary>Too many multi-call functions</summary>
        XETMU = -42,

        /// <summary>Network checksum error (internal)</summary>
        XENCE = -43,

        /// <summary>Function not available to tasks other than COSROUT</summary>
        XEICM = -44,

        /// <summary>XMSG crash (info in basefield)</summary>
        XECRA = -63
    }

    /// <summary>
    /// XROUT Service Values (Byte 1 of message; Bit 6 set => service request)
    /// </summary>
    public enum XroutService
    {
        /// <summary>Null command returns 0 status to sender</summary>
        XSNUL = 64,

        /// <summary>Send a letter</summary>
        XSLET = 65,

        /// <summary>Give name to this port</summary>
        XSNAM = 66,

        /// <summary>Clear name of this port</summary>
        XSCNM = 67,

        /// <summary>Get name of port (param: MAGNO)</summary>
        XSGNM = 68,

        /// <summary>Get name (param: MC/PORTNO)</summary>
        XSGNI = 69,

        /// <summary>Get magic number from name (privileged)</summary>
        XSGMG = 71,

        /// <summary>Define remote name (privileged)</summary>
        XSDRN = 73,

        /// <summary>Define routing for system N (privileged)</summary>
        XSDSY = 74,

        /// <summary>Alias for XSDSY — Define routing for system N (old symbol)</summary>
        XSDMC = XSDSY,

        /// <summary>Get routing info for system N</summary>
        XSGSY = 75,

        /// <summary>Alias for XSGSY — Get routing info for system N (old symbol)</summary>
        XSGMC = XSGSY,

        /// <summary>Start up specified link (privileged)</summary>
        XSLKI = 76,

        /// <summary>Initialise tracing (open file, etc.) (privileged)</summary>
        XSTIN = 77,

        /// <summary>Close tracing (privileged)</summary>
        XSTCL = 78,

        /// <summary>Define tracing conditions (privileged)</summary>
        XSTDC = 79,

        /// <summary>Create service (name, init no of SPs)</summary>
        XSCRS = 80,

        /// <summary>New service point(s) (increment/decrement in SPs)</summary>
        XSNSP = 81,

        /// <summary>Get information about name</summary>
        XSGIN = 82,

        /// <summary>Define local system (privileged)</summary>
        XSDLO = 83,

        /// <summary>Send letter and kick if unavailable (privileged) — not available when COSROUT is running</summary>
        XSLEK = 84,

        /// <summary>Start/stop gateway (network server) (privileged)</summary>
        XSNET = 85,

        /// <summary>Set crash information (privileged)</summary>
        XSSCI = 86,

        /// <summary>Get/check attribute</summary>
        XSGAT = 87,

        /// <summary>Define/remove attribute (privileged)</summary>
        XSDAT = 88,

        /// <summary>Get network server information (privileged)</summary>
        XSNSI = 89,

        /// <summary>Get information about a link (privileged)</summary>
        XSLIN = 90,

        /// <summary>Get information about named ports</summary>
        XSPIN = 91,

        /// <summary>Get information about a system (privileged)</summary>
        XSLSY = 92,

        /// <summary>Get info about system utilization (privileged)</summary>
        XSGSU = 93,

        /// <summary>Start/stop Cosmos routing manager (privileged – COSROUT only)</summary>
        XSCRM = 94,

        /// <summary>Get information from link tables (privileged – COSROUT only)</summary>
        XSGLI = 95,

        /// <summary>Get info about system generation variables (privileged)</summary>
        XSGSG = 96,

        /// <summary>Maximum legal service value</summary>
        XSMAX = XSGSG
    }

    /// <summary>
    /// XROUT Sub-service Values for use with XSSCI, XSGAT, and XSDAT
    /// </summary>
    public enum XroutSubService
    {
        /// <summary>Enable or disable auto-restart of XMSG</summary>
        XSDAR = 1,

        /// <summary>Define or remove restart-files</summary>
        XSDRF = 2,

        /// <summary>Define or remove dump-files</summary>
        XSDDF = 3,

        /// <summary>Get defined dump-files</summary>
        XSGDF = 4,

        /// <summary>Dump XMSG onto files</summary>
        XSDUX = 5,

        /// <summary>Get defined restart-files</summary>
        XSGRF = 6,

        /// <summary>Get auto-restart definition</summary>
        XSGAR = 7
    }

    /// <summary>
    /// XROUT Sub-service Values for XSGAT
    /// </summary>
    public enum XsgatSubService
    {
        /// <summary>Get XMSG version and revision</summary>
        XSGXV = 1,

        /// <summary>Check magic number</summary>
        XSCMG = 2,

        /// <summary>Get complete system or port name (deabbreviate name)</summary>
        XSGCN = 3,

        /// <summary>Get friend information (privileged)</summary>
        XSGFR = 4,

        /// <summary>Get local system number and name</summary>
        XSGLO = 5
    }

    /// <summary>
    /// XROUT Sub-service Values for XSDAT (privileged)
    /// </summary>
    public enum XsdatSubService
    {
        /// <summary>Define friend system</summary>
        XSDFR = 1,

        /// <summary>Remove friend system</summary>
        XSRFR = 2,

        /// <summary>Enable checksum</summary>
        XSECS = 3,

        /// <summary>Disable checksum</summary>
        XSDCS = 4,

        /// <summary>Define alternative link</summary>
        XSDAL = 5,

        /// <summary>Set route-through flag</summary>
        XSSRT = 6
    }


    /// <summary>
    /// XROUT / Network Server Error Codes  
    /// Returned in byte 1 of return message (Bit 6 reset)
    /// </summary>
    public enum XroutError
    {
        /// <summary>Base for XROUT errors (octal 41100)</summary>
        XRXXX = 16960,

        /// <summary>OK – not an error</summary>
        XRSOK = 0,

        /// <summary>Illegal service number</summary>
        XRISN = 1,

        /// <summary>Unknown name (of server or system)</summary>
        XRUNN = 2,

        /// <summary>Another port already has this name</summary>
        XRDDF = 3,

        /// <summary>No space left for names</summary>
        XRNSP = 4,

        /// <summary>Illegal parameter type</summary>
        XRIPT = 5,

        /// <summary>Missing mandatory parameter</summary>
        XRMMP = 6,

        /// <summary>Unknown magic number</summary>
        XRUNM = 7,

        /// <summary>Too short message or resulting message too long</summary>
        XRMTL = 8,

        /// <summary>Standard message format not handled</summary>
        XRSMF = 9,

        /// <summary>Caller was not privileged</summary>
        XRPRV = 10,

        /// <summary>Illegal system number parameter</summary>
        XRISY = 11,

        /// <summary>No access to remote system</summary>
        XRNRO = 12,

        /// <summary>Illegal integer value</summary>
        XRIIV = 13,

        /// <summary>Cannot define route to a neighbour</summary>
        XRNEI = 14,

        /// <summary>Invalid service request — not available to current caller</summary>
        XRNXM = 15,

        /// <summary>Illegal/Reserved LUN (Logical Unit Number) for link</summary>
        XRILN = 16,

        /// <summary>No more Link Descriptors (XL-blocks) for start-link/netserver</summary>
        XRNXL = 17,

        /// <summary>Not enough resources (XD/XF/XM-Blocks) for start-link/netserver</summary>
        XRNXD = 18,

        /// <summary>No trace generated (no trace buffer available)</summary>
        XRNTR = 19,

        /// <summary>Trace already active</summary>
        XRTRA = 20,

        /// <summary>Trace passive</summary>
        XRTRP = 21,

        /// <summary>Trace/dump file open error (see parameter 1)</summary>
        XRTFE = 22,

        /// <summary>Trace RT-program (XTRACE) not found</summary>
        XRTRT = 23,

        /// <summary>Illegal trace system number</summary>
        XRTIS = 24,

        /// <summary>Bad link – open unsuccessful</summary>
        XRBLK = 25,

        /// <summary>Attempt to redefine local system number</summary>
        XRSYD = 26,

        /// <summary>No local system number defined</summary>
        XRNLS = 27,

        /// <summary>Too many remote names to this system</summary>
        XRTRE = 28,

        /// <summary>Old service calls (&lt;64) cannot go remote</summary>
        XRRNA = 29,

        /// <summary>Service points busy</summary>
        XRBUS = 30,

        /// <summary>This is not a service port</summary>
        XRNSE = 31,

        /// <summary>Remote port statically declared</summary>
        XRRPN = 32,

        /// <summary>Unknown remote system name or number</summary>
        XRUKS = 33,

        /// <summary>Remote system message table space full</summary>
        XRMFL = 34,

        /// <summary>Remote task message space used up</summary>
        XRROV = 35,

        /// <summary>Routing table full (too many systems)</summary>
        XRRFU = 36,

        /// <summary>No remote batch service available</summary>
        XRNRB = 37,

        /// <summary>Unknown RT name</summary>
        XRURT = 38,

        /// <summary>This server is not running</summary>
        XRSNR = 39,

        /// <summary>Remote system is not defined (Netserver)</summary>
        XRRND = 40,

        /// <summary>Network not available (Netserver)</summary>
        XRNNA = 41,

        /// <summary>Internal server error (Netserver)</summary>
        XRISE = 42,

        /// <summary>Invalid request (Netserver)</summary>
        XRIRQ = 43,

        /// <summary>XMSG not configured with gateway code</summary>
        XRNGA = 44,

        /// <summary>Remote system not on same LAN</summary>
        XRRNL = 45,

        /// <summary>No connection to this system (unknown status)</summary>
        XRNCO = 46,

        /// <summary>Ambiguous name</summary>
        XRAMB = 47,

        /// <summary>Friend system table full (too many friends)</summary>
        XRFFU = 48,

        /// <summary>Network temporarily not available (Netserver)</summary>
        XRNTA = 49,

        /// <summary>Message too old (Netserver)</summary>
        XRMTO = 50,

        /// <summary>COSMOS routing manager is not running</summary>
        XRCNR = 51,

        /// <summary>COSMOS routing manager is already running</summary>
        XRICR = 52,

        /// <summary>Routing information defined (start/stop inhibited)</summary>
        XRRID = 53,

        /// <summary>Invalid request (COSMOS routing manager)</summary>
        XRIRR = 54
    }
    /// <summary>
    /// XMFIDO Status Codes  
    /// Returned as parameter 1 in XROUT format letter
    /// </summary>
    public enum XmfidoStatus
    {
        /// <summary>OK (not part of error range)</summary>
        XEFOK = 0,

        /// <summary>Watched port closed</summary>
        XEFCL = 17024, // X412B + 0

        /// <summary>System connection up</summary>
        XEFSU = 17025, // X412B + 1

        /// <summary>System connection down</summary>
        XEFSD = 17026, // X412B + 2

        /// <summary>Timeout on request (no answer from remote XMFIDO)</summary>
        XEFTO = 17027, // X412B + 3

        /// <summary>Start service for this port is already requested</summary>
        XEFAR = 17028, // X412B + 4

        /// <summary>Illegal parameters</summary>
        XEFIP = 17029, // X412B + 5

        /// <summary>Time parameter outside legal values</summary>
        XEFOV = 17030, // X412B + 6

        /// <summary>No corresponding port found</summary>
        XEFNP = 17031, // X412B + 7

        /// <summary>Internal error in XMFIDO</summary>
        XEFIE = 17032, // X412B + 8

        /// <summary>Local XMFIDO is terminating</summary>
        XEFLT = 17033, // X412B + 9

        /// <summary>Remote XMFIDO has terminated</summary>
        XEFRT = 17034, // X412B + 10

        /// <summary>Table resources used in XMFIDO</summary>
        XEFRU = 17035  // X412B + 11
    }

    /// <summary>
    /// XMSG / XROUT Crash Codes  
    /// Printed on the system console and saved in the XMSG basefield
    /// </summary>
    public enum XmsgCrashCode
    {
        /// <summary>Illegal port address in the creation of magic number</summary>
        XXEIE = 1,

        /// <summary>Illegal owner of buffer</summary>
        XXIOW = 2,

        /// <summary>Memory allocation inconsistency</summary>
        XXBIN = 3,

        /// <summary>Message queue length inconsistency</summary>
        XXMCE = 4,

        /// <summary>ZRALL gave port not in XQTAB (Not used)</summary>
        XXIEN = 5,

        /// <summary>XROUT: ZFUNC function > X5FUN</summary>
        XXIFL = 6,

        /// <summary>Illegal RT-Description address used (Not used)</summary>
        XXIRT = 7,

        /// <summary>INIT: No buffer space available (Not used)</summary>
        XXNBF = 8,

        /// <summary>Inconsistency in resource allocation</summary>
        XXRIN = 9,

        /// <summary>More memory released than owned</summary>
        XXNMM = 10,

        /// <summary>Not implemented (Cannot recover) (Not used)</summary>
        XXNIM = 11,

        /// <summary>Inconsistency in port chain when closing</summary>
        XXCLS = 12,

        /// <summary>Double chaining attempted</summary>
        XXCHE = 13,

        /// <summary>No XMSG-RESIDENT found by initialization (Not used)</summary>
        XXNOR = 14,

        /// <summary>Inconsistency in XMPRT/XPCMS Pair</summary>
        XXICM = 15,

        /// <summary>This can only be done on ND-100s (Not used)</summary>
        XX100 = 16,

        /// <summary>Inconsistency in level 5 monitor queues</summary>
        XXMON = 17,

        /// <summary>Multisystem XMSG not implemented/generated (Not used)</summary>
        XXMMC = 18,

        /// <summary>Frame buffer handling inconsistency</summary>
        XXFBI = 19,

        /// <summary>Protocol error in communications system</summary>
        XXPER = 20,

        /// <summary>Illegal LOG NO for HDLC (bad LOGPH) (Not used)</summary>
        XXILN = 21,

        /// <summary>No legal routing (XROUT) port defined</summary>
        XXROU = 22,

        /// <summary>Error in HDLC Driver or interface to it</summary>
        XXHER = 23,

        /// <summary>XROUT fatal error — see XROUT Basefield</summary>
        XXRO2 = 24,

        /// <summary>Task handling (wait/resume) error</summary>
        XXTAS = 25,

        /// <summary>Message handling error (kernel-net interface)</summary>
        XXMER = 26,

        /// <summary>Network gateway error</summary>
        XXNER = 27,

        /// <summary>No legal COSMOS routing manager port defined</summary>
        XXCRM = 28,

        /// <summary>Inconsistency in COSMOS routing manager</summary>
        XXRIC = 29,

        /// <summary>Gateway code not generated (Not used)</summary>
        XXNGA = 30,

        /// <summary>XROUT: Resource inconsistency</summary>
        XXRI2 = 31,

        /// <summary>XROUT: Releasing invalid name unit</summary>
        XXINP = 32,

        /// <summary>XROUT: Buffer handling error (xb... routines)</summary>
        XXBER = 33,

        /// <summary>XROUT: Response with no request outstanding (Not used)</summary>
        XXRUT = 34,

        /// <summary>XROUT: No multi-system XMSG – inconsistent! (Not used)</summary>
        XXNXM = 35,

        /// <summary>XROUT: Not loaded correctly with RT loader</summary>
        XXNLD = 36,

        /// <summary>XROUT: Stopped by 'STOP-XMSG' in SINTRAN-SERVICE (Not used)</summary>
        XXUSR = 37,

        /// <summary>XROUT: 8X100 library mark set, but this is ND-10 (Not used)</summary>
        XXN10 = 38,

        /// <summary>XROUT: No space available for fixing tables and/or message area</summary>
        XXNSG = 39,

        /// <summary>XROUT: Not yet implemented (Not used)</summary>
        XXNI2 = 40,

        /// <summary>XROUT: System / routing table inconsistency</summary>
        XXMIN = 41,

        /// <summary>XROUT: Table allocation inconsistency</summary>
        XXTAI = 42,

        /// <summary>XROUT: Wrong SINTRAN III SYMBOL--LISTs</summary>
        XXWS3 = 43,

        /// <summary>XROUT: Not enough space for seg 33 (or too big)</summary>
        XXN33 = 44,

        /// <summary>XROUT: PIT3 version must run on S3 version I or later</summary>
        XXVSX = 45,

        /// <summary>XROUT: CX version must run on a ND-100/CX or a ND-110</summary>
        XXNCX = 46,

        /// <summary>XROUT: Not generated for this system</summary>
        XXWSY = 47,

        /// <summary>XROUT: Length of system/port names too long</summary>
        XXMNL = 48,

        /// <summary>XROUT: Not allowed on this system (error from MON CPUST/ENTSG)</summary>
        XXILL = 50,

        /// <summary>XROUT: Kernel tables are too big, reduce system parameters</summary>
        XXKTB = 51,

        /// <summary>XROUT: XMSG is not initialized to SINTRAN</summary>
        XXNIN = 52,

        /// <summary>XROUT: Too many systems, reduce max number of accessible systems</summary>
        XXNSA = 53,

        /// <summary>XROUT: Too many named ports, reduce max number of named ports</summary>
        XXNNP = 54,

        /// <summary>XROUT: XMSG is not generated correctly</summary>
        XXILG = 55,

        /// <summary>XROUT: Physical tables are too big (>64K)</summary>
        XXTBT = 56,

        /// <summary>XROUT: Message buffer pool is too big (>256K)</summary>
        XXTBM = 57
    }


    #endregion XMSG Enums

    /// <summary>
    /// A Sintran Emulator layer implemented ref "ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983_ocr"
    /// MON 200 - XMSG - XMSGFunction
    ///
    /// Performs various data communication functions. All types of programs may communicate through this monitor call. The programs may be in different computers in a network.
    /// The monitor call operates by sending and receiving messages.
    ///
    /// The COSMOS Programmer Guide(ND-860164) describes XMSGfunction.
    /// The COSMOS Programmer Guide (ND-860164) describes the communication facilities offered to high-level languages.
    /// </summary>
    public partial class SintranLayer
    {

        /// <summary>
        /// ABSTR
        /// Code 131
        /// </summary>
        /// <returns></returns>
        internal bool MON_200_XMSG()
        {

            // TODO: Implement
            return true;
        }

        // Deferred XFREA content dump. XFREA copies the received message INTO the user buffer DURING the
        // call, but this tracer runs at call ENTRY, so at XFREA time the buffer is not populated yet. We
        // therefore record the XFREA target here and dump its (now-filled) content at the START of the NEXT
        // XMSG call. This is how we read the 511-byte port-5 message the net-server (PIL=1) receives right
        // after the card completes the *XM-ENNS0 letter - the first word that differs oracle-vs-HLE is the
        // "proceed to build msg2" vs "keep looping keepalive" decision. See the burst-2 findings doc.
        private uint _pendingReadUADD;
        private uint _pendingReadNBYTES;
        private int _pendingReadPil = -1;


        internal bool MON_200_XMSG_TRACE()
        {
            uint xmsg_portno = _regs.generalRegisters[_regs.PIL].A; // Address to params
            uint xmsg_function = _regs.generalRegisters[_regs.PIL].T; // option bits set in the high order byte when required

            string extraData = "";

            // Deferred dump of the buffer the PREVIOUS XFREA filled (see the _pendingRead* note). Do it
            // before anything else so the content is logged in call order. Cap the dump so the log stays
            // readable - the decisive difference is in the first words.
            if (_pendingReadPil >= 0)
            {
                uint capBytes = _pendingReadNBYTES > 96 ? 96u : _pendingReadNBYTES;
                string dump = "";
                for (uint i = 0; i < capBytes / 2; i++)
                {
                    uint data = (uint)_ndcpu.ReadVirtualMemory((_pendingReadUADD + i), CpuND100.PageTable.AlternativePageTable);
                    dump += $"[0x{data:X4}]";
                }
                Logger.Log($"XMSG - PIL={_pendingReadPil} XFREA-CONTENT @0x{_pendingReadUADD:X4} NBYTES={_pendingReadNBYTES} (first {capBytes}B): {dump}", Logger.LogLevel.Device);
                _pendingReadPil = -1;
            }

            uint iFunc = xmsg_function & 0x7F;


            XmsgFunction iFuncEnum = (XmsgFunction)iFunc;
            XmsgOptions options = (XmsgOptions)xmsg_function;


            string iFuncName = iFuncEnum.ToString();
            if (options.HasFlag(XmsgOptions.XFSEC))
            {
                iFuncName += "(Secure message)";
            }



            if (options.HasFlag(XmsgOptions.XFFWD))
            {
                iFuncName += "(Forwarding message)";
            }


            if (options.HasFlag(XmsgOptions.XFROU))
            {
                iFuncName += "(Route message)";
            }
            if (options.HasFlag(XmsgOptions.XFRRO))
            {
                iFuncName += "(Remote Route message)";
            }
            if (options.HasFlag(XmsgOptions.XFHIP))
            {
                iFuncName += "(High pri)";
            }
            if (options.HasFlag(XmsgOptions.XFHIP))
            {
                iFuncName += "(Bounce)";
            }

            switch (iFuncEnum)
            {
                case XmsgFunction.XFDUM:
                    break;
                case XmsgFunction.XFDCT: // 01: Disconnect from message system
                    extraData = "Disconnect from message system";
                    break;
                case XmsgFunction.XFGET:
                    break;
                case XmsgFunction.XFREL:  // 03: Release message space
                    break;
                case XmsgFunction.XFRHD:
                    break;
                case XmsgFunction.XFWHD:
                    break;
                case XmsgFunction.XFREA:   // 06: Read from message to user buffer
                    uint R_NBYTES = (uint)(_regs.generalRegisters[_regs.PIL].D);
                    uint R_UADD = (uint)(_regs.generalRegisters[_regs.PIL].A);  // Address of user buffer
                    uint R_DISP = (uint)(_regs.generalRegisters[_regs.PIL].X);  // Displacement withing message in bytes
                    extraData = $"NBYTES={R_NBYTES} Address=0x{R_UADD:X4} Displacement={R_DISP}";

                    // Arm the deferred content dump: the buffer at R_UADD is filled DURING this XFREA and
                    // read out at the next XMSG call (see _pendingRead* note). Used to diff the port-5
                    // message content oracle-vs-HLE at the start-net-server decision point.
                    _pendingReadUADD = R_UADD;
                    _pendingReadNBYTES = R_NBYTES;
                    _pendingReadPil = _regs.PIL;

                    break;
                case XmsgFunction.XFWRI:   // 07: Write from user to message
                    uint W_NBYTES = (uint)(_regs.generalRegisters[_regs.PIL].D);
                    uint W_UADD = (uint)(_regs.generalRegisters[_regs.PIL].A);  // Address of user buffer
                    uint W_DISP = (uint)(_regs.generalRegisters[_regs.PIL].X);  // Displacement withing message in bytes


                    // DISP is a displacement within the MESSAGE, not within the user buffer, so it
                    // must NOT be applied to the reads below - the user buffer always starts at
                    // UADD. (0xFFFF = -1 means "append at the current displacement".)
                    string dispText = W_DISP == 0xFFFF ? "append" : W_DISP.ToString();
                    extraData = $"NBYTES={W_NBYTES} Address=0x{W_UADD:X4} Displacement={dispText}";

                    // Dump the whole buffer. ND is big-endian, so word N prints as the byte pair
                    // (high, low). An ODD byte count leaves a final byte that is the HIGH half of
                    // the last word - printing only NBYTES/2 words silently dropped it, which made
                    // captured names such as "*TADADM" read as "*TADAD".
                    for (uint i = 0; i < W_NBYTES / 2; i++)
                    {
                        uint data = (uint)_ndcpu.ReadVirtualMemory((W_UADD + i), CpuND100.PageTable.AlternativePageTable);
                        extraData += $"[0x{data:X4}]";
                    }

                    if ((W_NBYTES & 1) != 0)
                    {
                        uint tail = (uint)_ndcpu.ReadVirtualMemory((W_UADD + (W_NBYTES / 2)), CpuND100.PageTable.AlternativePageTable);
                        extraData += $"[0x{(tail >> 8) & 0xFF:X2}]";   // odd trailing byte, high half
                    }

                    // MON call retusns ISTAT in T and Number of bytes actually written in D
                    break;
                case XmsgFunction.XFSCM:
                    break;
                case XmsgFunction.XFMST: // 11: Get message status
                    // XFMST(A=message handle) is exactly where burst-2 fails with -13 XEBFC
                    // ("message is in a queue"): A carries the MESAD handle (e.g. 0xE39A) that the
                    // preceding XFRRE was supposed to have dequeued. The old tracer logged NOTHING
                    // here, so the failing handle was invisible in the device log. Dump A/D/X so the
                    // HLE-vs-oracle handle divergence is directly visible in the trace.
                    // See DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md.
                    uint MST_A = (uint)_regs.generalRegisters[_regs.PIL].A;
                    uint MST_D = (uint)_regs.generalRegisters[_regs.PIL].D;
                    uint MST_X = (uint)_regs.generalRegisters[_regs.PIL].X;
                    extraData = $"handle A=0x{MST_A:X4} D=0x{MST_D:X4} X=0x{MST_X:X4}";

                    // Arm the CPU to log this XFMST's RESULT registers when the guest returns (entry-only
                    // trace can't see T=METYP / X=NBYTES). _regs.PC points at the return address (PC was
                    // already stepped past the MON). Only the *XM-ENNS0 server letter handles matter.
                    if (MST_A >= 0x0100 && MST_A != 0xFFFF)
                    {
                        CpuND100.MonRetArmed = true;
                        CpuND100.MonRetPC = (ushort)_regs.PC;
                        CpuND100.MonRetPIL = (byte)_regs.PIL;
                        CpuND100.MonRetLabel = $"XFMST(A=0x{MST_A:X4})";
                    }

                    // Dump the MESSAGE BUFFER at the handle (MESAD=A) so we can compare, oracle-vs-HLE, what
                    // the sender's letter (e.g. 0xE385) actually contains at the status-poll instant. The
                    // gate to the msg2-build is X-C's XFMST(0xE385) reaching X=0x0015 (a 21-byte reply
                    // attached); if the oracle's 0xE385 carries a reply the HLE's lacks, this shows it and
                    // the exact bytes. Try both page tables since a message buffer may not be in the alt PT.
                    if (MST_A >= 0x0100 && MST_A != 0xFFFF)
                    {
                        string mAlt = "", mNorm = "";
                        // The 16-word buffer is: word0=MESAD, word1=type/flags, word2=0, then triples
                        // (segAddr, segFlags, segLen). A segFlags of 0x8007 (bit15 set) marks a REPLY
                        // segment; 0x0007 is a plain data segment. Capture the raw chain first.
                        for (uint i = 0; i < 16; i++)
                        {
                            uint da = (uint)_ndcpu.ReadVirtualMemory((MST_A + i), CpuND100.PageTable.AlternativePageTable);
                            uint dn = (uint)_ndcpu.ReadVirtualMemory((MST_A + i), CpuND100.PageTable.StandardPageTable);
                            mAlt += $"[0x{da:X4}]";
                            mNorm += $"[0x{dn:X4}]";
                        }
                        Logger.Log($"XMSG - PIL={_regs.PIL} XFMST-MSGBUF @0x{MST_A:X4} altPT:{mAlt} normPT:{mNorm}", Logger.LogLevel.Device);

                        // Now dump the CONTENT of each segment so we can read the actual reply bytes and
                        // compare oracle-vs-HLE (the reply-length discrepancy: oracle X=0x000A vs HLE
                        // X=0x0015). Walk the triples at words 3,6,9,12; for each segAddr>=0x100 dump the
                        // first 8 words of payload from BOTH page tables, tagging the segFlags.
                        for (uint t = 3; t + 1 < 16; t += 3)
                        {
                            uint segAddr = (uint)_ndcpu.ReadVirtualMemory((MST_A + t), CpuND100.PageTable.AlternativePageTable);
                            uint segFlags = (uint)_ndcpu.ReadVirtualMemory((MST_A + t + 1), CpuND100.PageTable.AlternativePageTable);
                            if (segAddr < 0x0100 || segAddr == 0xFFFF) continue;
                            string sAlt = "", sNorm = "";
                            for (uint i = 0; i < 8; i++)
                            {
                                uint da = (uint)_ndcpu.ReadVirtualMemory((segAddr + i), CpuND100.PageTable.AlternativePageTable);
                                uint dn = (uint)_ndcpu.ReadVirtualMemory((segAddr + i), CpuND100.PageTable.StandardPageTable);
                                sAlt += $"[0x{da:X4}]";
                                sNorm += $"[0x{dn:X4}]";
                            }
                            Logger.Log($"XMSG - PIL={_regs.PIL} XFMST-SEG @0x{segAddr:X4} flags=0x{segFlags:X4}{((segFlags & 0x8000) != 0 ? " (REPLY)" : "")} altPT:{sAlt} normPT:{sNorm}", Logger.LogLevel.Device);
                        }
                    }
                    break;
                case XmsgFunction.XFOPN:
                    break;
                case XmsgFunction.XFCLS:
                    break;
                case XmsgFunction.XFSND:  // 14: Send message to a remote port

                    // Magic number (high 16 bits) and local port number (low 16 bits)
                    uint MAGNO = (uint)(_regs.generalRegisters[_regs.PIL].A << 16 | _regs.generalRegisters[_regs.PIL].D);
                    int PORTNO = _regs.generalRegisters[_regs.PIL].X;

                    extraData = $"Receiving port: 0x{MAGNO:X8} Sending port: {PORTNO}";
                    break;
                case XmsgFunction.XFRCV:  // receive next
                    int R_PORTNO = _regs.generalRegisters[_regs.PIL].A;
                    extraData = $"Receiving port:  {R_PORTNO}";

                    break;
                case XmsgFunction.XFPST:
                    break;
                case XmsgFunction.XFGST:
                    break;
                case XmsgFunction.XFSIN:
                    // Initialize for System Functions (XFSIN)
                    // This returns the base field address (B register) of the memory bank where the XMSG kernel code has the XMSG system in been fixed.
                    // This address is needed in order to be able to access XMSG tables by the use of the system functions.
                    break;
                case XmsgFunction.XFABR:
                    // Absolute Read from Physical Memory (XFABR)
                    // This function allows a program to read a block of data from the part of the physical memory which is used by XMSG, into its own user area.

                    uint X_ULEN = (uint)(_regs.generalRegisters[_regs.PIL].D); // Number of bytes to read
                    uint X_PDISP = (uint)(_regs.generalRegisters[_regs.PIL].X);  // X=address within the bank
                    uint X_ADDR = (uint)(_regs.generalRegisters[_regs.PIL].A);  // A=address of user buffer
                    uint X_BANK = (uint)(((_regs.generalRegisters[_regs.PIL].T) >> 8) & 0x0F);  // BANK

                    extraData = $"Address A:0x{X_ADDR:X4} Bank T:0x{X_BANK:X2} Displacement 0x{X_PDISP:X4} ULEN D:0x{X_ULEN:X4}";
                    break;

                case XmsgFunction.XFM2P:
                    // Convert Magic Number to Port and System Number(XFM2P)
                    int M_MAGNO_A = _regs.generalRegisters[_regs.PIL].A;
                    int M_MAGNO_D = _regs.generalRegisters[_regs.PIL].D;
                    extraData = $"Magic number:  A:0x{M_MAGNO_A:X4} D:0x{M_MAGNO_D:X4}";
                    break;
                case XmsgFunction.XFP2M:
                    break;
                case XmsgFunction.XFCRD:
                    break;
                case XmsgFunction.XFSTD:
                    break;
                case XmsgFunction.XFPRV:
                    break;
                case XmsgFunction.XFRTN:
                    break;
                case XmsgFunction.XFRRH:
                    break;
                case XmsgFunction.XFDUB:
                    break;
                case XmsgFunction.XFWDF:
                    break;
                case XmsgFunction.XFDBK:
                    break;
                case XmsgFunction.XFSMC:   // 36: Start multi-function call
                    // XFSMC batches several XF* sub-calls described by a parameter block the caller
                    // points A at. We do NOT yet have the byte-verified block layout from the COSMOS
                    // guide, so instead of guessing field meanings we dump the raw registers and the
                    // first 16 words at A - enough to reverse-engineer the multi-call structure from a
                    // SUCCESSFUL oracle run (see DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md).
                    uint SMC_A = (uint)_regs.generalRegisters[_regs.PIL].A;
                    uint SMC_D = (uint)_regs.generalRegisters[_regs.PIL].D;
                    uint SMC_X = (uint)_regs.generalRegisters[_regs.PIL].X;
                    extraData = $"A=0x{SMC_A:X4} D=0x{SMC_D:X4} X=0x{SMC_X:X4} block@A:";
                    for (uint i = 0; i < 16; i++)
                    {
                        uint data = (uint)_ndcpu.ReadVirtualMemory((SMC_A + i), CpuND100.PageTable.AlternativePageTable);
                        extraData += $"[0x{data:X4}]";
                    }
                    break;
                case XmsgFunction.XFDMM:
                    break;
                case XmsgFunction.XFALM:
                    break;
                case XmsgFunction.XFFRM:
                    break;
                case XmsgFunction.XFLMP:
                    break;
                case XmsgFunction.XFRRE:   // 41: Receive and read message
                    // XFRRE(A=port) is the receive that must dequeue the queued message so the next
                    // XFMST can operate on it. The oracle's XFRRE on the server port dequeues handle
                    // 0xE39A; the HLE's returns empty and 0xE39A stays queued -> XFMST -13. Dump the
                    // port (A) plus D/X so the receive port and any returned handle are visible.
                    uint RRE_A = (uint)_regs.generalRegisters[_regs.PIL].A;
                    uint RRE_D = (uint)_regs.generalRegisters[_regs.PIL].D;
                    uint RRE_X = (uint)_regs.generalRegisters[_regs.PIL].X;
                    extraData = $"port A=0x{RRE_A:X4} D=0x{RRE_D:X4} X=0x{RRE_X:X4}";
                    break;
                case XmsgFunction.XFCPV:
                    break;
                default:
                    break;
            }


            // Prefix with the current interrupt level (PIL). Different callers run on different
            // levels - the card-side MBOXH driver, the XROUT/network-server RT programs and the
            // XMSG-COMMAND (X-C) program are distinguishable by PIL, which is essential for reading
            // the interleaved burst-2 trace (who issued the XFRRE that came back empty vs the XFMST
            // that then hit -13). See DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md.
            Logger.Log($"XMSG - PIL={_regs.PIL} iFunc='{iFuncEnum}' ({Numeric.Num2Str(iFunc)}) [{extraData}]", Logger.LogLevel.Device);

            return true;
        }






    }
}

