//
// ND Ethernet II (PCB 3094 / ND-110063) - human-readable decoders.
//
// This file is STANDALONE (no dependency on NDBusEthernetII internals) so it can be
// edited without colliding with concurrent work on NDBusEthernetII.cs. It provides:
//   * [Flags] enums for every bit-significant register (ND-100 STATUS/CONTROL, 68K
//     ETHSTAT, LANCE CSR0, LANCE descriptor flags),
//   * a MonitorCode enum for the monitor-postbox code field,
//   * EthDecode: static, allocation-frugal formatters that turn a raw word into a
//     "0x1001 = BANK16 | INT_ENABLED [INT12=CLEAR]"-style string, plus an Ethernet
//     frame decoder (dst/src MAC + EtherType/length + protocol name).
//
// Bit sources (all VERIFIED):
//   ND-100 STATUS / CONTROL / ETHSTAT: NDBusEthernetII.cs register decode + ND-12.055.1.
//   LANCE CSR0 / descriptor flags: AMD Am7990 datasheet + protocode FirmwareConstants.cs.
// Per house style: [Flags] members use 1<<n and carry the on-wire hex in their summary.
//

using System;
using System.Text;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// ND-100-side STATUS register bit flags (read at controller base+0 / base+2).
    /// Bits 15:8 are the bank number and are NOT part of this flag set - decode them
    /// separately (see <see cref="EthDecode.DescribeStatus"/>).
    /// Reference: NDBusEthernetII.cs ReadStatusRegister, ND-12.055.1.
    /// </summary>
    [Flags]
    public enum EthStatusReg : ushort
    {
        [System.ComponentModel.Browsable(false)]
        None = 0,
        /// <summary>0x0001 - interrupt enabled onto the ND-100 bus (echoes CONTROL bit 0 / RIE).</summary>
        [System.ComponentModel.Description("Bit 0: interrupt to the ND-100 enabled")]
        IntEnabledOntoBus = 1 << 0,
        /// <summary>0x0004 - INTERRUPT SET FOR ND-100 ON LEVEL 12 (the SCIP/INT12 "ready" latch).</summary>
        [System.ComponentModel.Description("Bit 2: interrupt set for the ND-100 on level 12")]
        Int12Set = 1 << 2,
        /// <summary>0x0010 - 68000 reset active.</summary>
        [System.ComponentModel.Description("Bit 4: the 68000 is held in reset")]
        ResetActive = 1 << 4,
        /// <summary>0x0020 - 68000 halted.</summary>
        [System.ComponentModel.Description("Bit 5: the 68000 is halted")]
        Halt = 1 << 5,
        /// <summary>0x0040 - memory is 512KB (ALWAYS 0 in this implementation).</summary>
        [System.ComponentModel.Description("Bit 6: the card has 512 kilobytes of memory")]
        Mem512K = 1 << 6,
        /// <summary>0xFF00 - the bank number. A field for the chip tools, not a flag.</summary>
        [System.ComponentModel.Description("Bits 8 to 15: bank number of the card in ND-100 memory")]
        BankNumber = 255 << 8,
    }

    /// <summary>
    /// ND-100-side CONTROL word bit flags (written at controller base+1 / base+3).
    /// Reference: NDBusEthernetII.cs WriteControlWord.
    /// </summary>
    [Flags]
    public enum EthControlWord : ushort
    {
        [System.ComponentModel.Browsable(false)]
        None = 0,
        /// <summary>0x0001 - enable SCIP interrupt (RIE); gates delivery of a pending SCIP -> INT12.</summary>
        [System.ComponentModel.Description("Bit 0: enable the interrupt to the ND-100")]
        EnableScipInt = 1 << 0,
        /// <summary>0x0004 - ND interrupt: drives MFP GPIP I6 (active-low) -> 68K vector 0x4E. Host->card doorbell.</summary>
        [System.ComponentModel.Description("Bit 2: interrupt the 68000")]
        NdInterrupt = 1 << 2,
        /// <summary>0x0008 - start OPCOM: 68K level-6 autovector (vector 0x1E = addr 0x78).</summary>
        [System.ComponentModel.Description("Bit 3: start OPCOM, 68000 interrupt level 6")]
        StartOpcom = 1 << 3,
        /// <summary>0x0010 - reset the 68000.</summary>
        [System.ComponentModel.Description("Bit 4: reset the 68000")]
        Reset = 1 << 4,
        /// <summary>0x0020 - halt the 68000.</summary>
        [System.ComponentModel.Description("Bit 5: halt the 68000")]
        Halt = 1 << 5,
        /// <summary>0x0040 - power low: 68K IPL 7 (NMI).</summary>
        [System.ComponentModel.Description("Bit 6: power low, 68000 interrupt level 7")]
        PowerLow = 1 << 6,
        /// <summary>0x0100 - disable parity check bit.</summary>
        [System.ComponentModel.Description("Bit 8: disable the parity check bit")]
        DisableCheckBit = 1 << 8,
    }

    /// <summary>
    /// 68000-side ETHSTAT hardware status bit flags (read at 0xEF00B8-BF). These bits are
    /// ACTIVE-LOW: each is significant only when ZERO. Reference: NDBusEthernetII.cs header,
    /// ND-12.055.1.
    /// </summary>
    [Flags]
    public enum EthHwStat : ushort
    {
        [System.ComponentModel.Browsable(false)]
        None = 0,
        /// <summary>0x0001 - LAN interrupt (significant when 0).</summary>
        [System.ComponentModel.Description("Bit 0: 0 = the LANCE asks for an interrupt")]
        LanInterrupt = 1 << 0,
        /// <summary>0x0004 - transceiver power enable (significant when 0).</summary>
        [System.ComponentModel.Description("Bit 2: 0 = the 12 volt power to the transceiver is on")]
        PowerEnable = 1 << 2,
    }

    /// <summary>
    /// AMD Am7990 LANCE CSR0 status/control bit flags (accessed via RAP/RDP).
    /// Reference: Am7990 datasheet; protocode FirmwareConstants.cs LanceCsr.
    /// </summary>
    [Flags]
    public enum LanceCsr0 : ushort
    {
        None = 0,
        /// <summary>0x0001 - INIT: initialize (read the init block).</summary>
        Init = 1 << 0,
        /// <summary>0x0002 - STRT: start.</summary>
        Strt = 1 << 1,
        /// <summary>0x0004 - STOP.</summary>
        Stop = 1 << 2,
        /// <summary>0x0008 - TDMD: transmit demand.</summary>
        Tdmd = 1 << 3,
        /// <summary>0x0010 - TXON: transmitter on (RO).</summary>
        Txon = 1 << 4,
        /// <summary>0x0020 - RXON: receiver on (RO).</summary>
        Rxon = 1 << 5,
        /// <summary>0x0040 - INEA: interrupt enable.</summary>
        Inea = 1 << 6,
        /// <summary>0x0080 - INTR: interrupt flag (RO, OR of the interrupt sources).</summary>
        Intr = 1 << 7,
        /// <summary>0x0100 - IDON: initialization done.</summary>
        Idon = 1 << 8,
        /// <summary>0x0200 - TINT: transmit interrupt.</summary>
        Tint = 1 << 9,
        /// <summary>0x0400 - RINT: receive interrupt.</summary>
        Rint = 1 << 10,
        /// <summary>0x0800 - MERR: memory error.</summary>
        Merr = 1 << 11,
        /// <summary>0x1000 - MISS: missed packet (no RX buffer).</summary>
        Miss = 1 << 12,
        /// <summary>0x2000 - CERR: collision error.</summary>
        Cerr = 1 << 13,
        /// <summary>0x4000 - BABL: babble (transmitter timeout).</summary>
        Babl = 1 << 14,
        /// <summary>0x8000 - ERR: OR of BABL|CERR|MISS|MERR.</summary>
        Err = 1 << 15,
    }

    /// <summary>
    /// AMD Am7990 LANCE receive/transmit descriptor flag bits (the word at descriptor
    /// offset +2, high byte). Reference: protocode FirmwareConstants.cs LanceRing.
    /// </summary>
    [Flags]
    public enum LanceDescFlags : ushort
    {
        None = 0,
        /// <summary>0x0100 - ENP: end of packet.</summary>
        Enp = 1 << 8,
        /// <summary>0x0200 - STP: start of packet.</summary>
        Stp = 1 << 9,
        /// <summary>0x0400 - BUFF: buffer error.</summary>
        Buff = 1 << 10,
        /// <summary>0x0800 - CRC error (RX).</summary>
        Crc = 1 << 11,
        /// <summary>0x1000 - OFLO: overflow (RX).</summary>
        Oflo = 1 << 12,
        /// <summary>0x2000 - FRAM: framing error (RX).</summary>
        Fram = 1 << 13,
        /// <summary>0x4000 - ERR: error summary.</summary>
        Err = 1 << 14,
        /// <summary>0x8000 - OWN: 1 = LANCE owns the descriptor, 0 = host (68000) owns it.</summary>
        Own = 1 << 15,
    }

    /// <summary>
    /// Monitor-postbox CODE field values (DRAM 0x40C), 68000 -> ND-100.
    /// Reference: 2026-07-07 Ghidra trace; protocode Mailboxes.cs.
    /// </summary>
    public enum MonitorCode : ushort
    {
        /// <summary>2 - sync/wait: firmware is waiting for the ND-100 monitor ack (D0==1).</summary>
        SyncWait = 2,
        /// <summary>3 - ready: firmware declares the server started.</summary>
        Ready = 3,
        /// <summary>4 - warm-boot: firmware restarted after a caught trap.</summary>
        WarmBoot = 4,
    }

    /// <summary>
    /// Static, allocation-frugal decoders that render raw controller words and Ethernet
    /// frames as human-readable strings for the debug log. All methods are pure.
    /// </summary>
    public static class EthDecode
    {
        // ---- Register formatters -------------------------------------------------------

        /// <summary>
        /// Describe the ND-100 STATUS word: bank number, decoded flags, and an explicit
        /// call-out of the INT12 "ready" bit (bit 2) since that is the bit the SINTRAN
        /// PIOCM driver waits on during START-NETWORK-SERVER.
        /// </summary>
        public static string DescribeStatus(ushort status)
        {
            int bank = (status >> 8) & 0xFF;
            var flags = (EthStatusReg)(status & 0x00FF);
            string int12 = (flags & EthStatusReg.Int12Set) != 0 ? "INT12=SET" : "INT12=CLEAR";
            return $"0x{status:X4} = BANK{bank} | {NameFlags((ushort)flags, typeof(EthStatusReg))} [{int12}]";
        }

        /// <summary>Describe the ND-100 CONTROL word.</summary>
        public static string DescribeControl(ushort control)
            => $"0x{control:X4} = {NameFlags(control, typeof(EthControlWord))}";

        /// <summary>
        /// Describe the 68K ETHSTAT word. Bits are active-low, so report which asserted
        /// (== 0) conditions are true.
        /// </summary>
        public static string DescribeHwStat(ushort ethstat)
        {
            // Active-low: a condition is ASSERTED when its bit is 0.
            var asserted = (EthHwStat)((~ethstat) & 0x0005);
            string names = NameFlags((ushort)asserted, typeof(EthHwStat));
            return $"0x{ethstat:X4} (active-low) asserted: {(asserted == EthHwStat.None ? "none" : names)}";
        }

        /// <summary>Describe a LANCE CSR0 word.</summary>
        public static string DescribeCsr0(ushort csr0)
            => $"0x{csr0:X4} = {NameFlags(csr0, typeof(LanceCsr0))}";

        /// <summary>Describe a LANCE descriptor flag word (RMD1/TMD1).</summary>
        public static string DescribeDescFlags(ushort md1)
        {
            string owner = (md1 & (ushort)LanceDescFlags.Own) != 0 ? "owner=LANCE" : "owner=68K";
            return $"0x{md1:X4} = {NameFlags(md1, typeof(LanceDescFlags))} ({owner})";
        }

        /// <summary>Describe the monitor-postbox CODE field (0x40C).</summary>
        public static string DescribeMonitorCode(ushort code)
        {
            switch (code & 0xFF)
            {
                case 2: return "2 (sync/wait)";
                case 3: return "3 (READY)";
                case 4: return "4 (warm-boot)";
                default: return $"{code} (?)";
            }
        }

        // ---- Ethernet frame formatter --------------------------------------------------

        /// <summary>
        /// Decode an Ethernet II / 802.3 frame header into
        /// "DST=.. SRC=.. TYPE=0x0800 (IPv4) len=N". Uses a span so it does not copy the
        /// frame. Safe on short buffers (reports what it can).
        /// </summary>
        public static string DescribeEthernetFrame(ReadOnlySpan<byte> frame)
        {
            if (frame.Length < 14)
                return $"[runt frame, {frame.Length} bytes]";

            ushort typeLen = (ushort)((frame[12] << 8) | frame[13]);
            // IEEE 802.3: value <= 0x05DC (1500) is a LENGTH; above is an EtherType.
            string proto = typeLen <= 0x05DC
                ? $"802.3 len={typeLen}"
                : $"TYPE=0x{typeLen:X4} ({EtherTypeName(typeLen)})";

            return $"DST={FormatMac(frame.Slice(0, 6))} SRC={FormatMac(frame.Slice(6, 6))} {proto} frame={frame.Length}B";
        }

        /// <summary>Format 6 bytes as "aa:bb:cc:dd:ee:ff". Zero heap churn beyond the result string.</summary>
        public static string FormatMac(ReadOnlySpan<byte> mac)
        {
            if (mac.Length < 6) return "??:??:??:??:??:??";
            Span<char> buf = stackalloc char[17]; // 6*2 hex + 5 colons
            int p = 0;
            for (int i = 0; i < 6; i++)
            {
                if (i > 0) buf[p++] = ':';
                byte b = mac[i];
                buf[p++] = HexNibble(b >> 4);
                buf[p++] = HexNibble(b & 0xF);
            }
            return new string(buf);
        }

        /// <summary>Known EtherType names. Norsk Data / COSMOS custom types are reported as UNKNOWN, not guessed.</summary>
        private static string EtherTypeName(ushort etherType)
        {
            switch (etherType)
            {
                case 0x0800: return "IPv4";
                case 0x0806: return "ARP";
                case 0x8035: return "RARP";
                case 0x809B: return "AppleTalk";
                case 0x8137: return "IPX/Novell";
                case 0x86DD: return "IPv6";
                case 0x88CC: return "LLDP";
                default:
                    if (etherType >= 0x6000 && etherType <= 0x600F) return "DEC/LAT";
                    return "unknown";
            }
        }

        // ---- helpers -------------------------------------------------------------------

        private static char HexNibble(int n) => (char)(n < 10 ? ('0' + n) : ('a' + (n - 10)));

        /// <summary>
        /// Render the set flag names of a value, "|"-joined, or "(none)" if zero. Iterates
        /// the enum's declared values without LINQ. Skips the zero member and any composite
        /// (multi-bit) member so only single-bit names appear.
        /// </summary>
        private static string NameFlags(ushort value, Type enumType)
        {
            if (value == 0) return "(none)";
            Array values = Enum.GetValues(enumType);
            var sb = new StringBuilder();
            for (int i = 0; i < values.Length; i++)
            {
                ushort bit = (ushort)Convert.ToUInt16(values.GetValue(i));
                if (bit == 0) continue;                        // skip None
                if ((bit & (bit - 1)) != 0) continue;          // skip composite (multi-bit) members
                if ((value & bit) == bit)
                {
                    if (sb.Length > 0) sb.Append(" | ");
                    sb.Append(Enum.GetName(enumType, bit));
                }
            }
            // Report any leftover bits we have no name for, so nothing is silently dropped.
            ushort named = 0;
            for (int i = 0; i < values.Length; i++)
            {
                ushort bit = (ushort)Convert.ToUInt16(values.GetValue(i));
                if (bit != 0 && (bit & (bit - 1)) == 0) named |= bit;
            }
            ushort unknown = (ushort)(value & ~named);
            if (unknown != 0)
            {
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append($"0x{unknown:X4}?");
            }
            return sb.Length > 0 ? sb.ToString() : "(none)";
        }
    }
}
