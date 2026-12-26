//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// PIC16C5x disassembler. Renders each 12-bit instruction word in the conventional
    /// Microchip PIC16C5x assembly syntax of the datasheet / reference manual: uppercase
    /// mnemonics, <c>0x..</c> literals and jump targets, datasheet special-function-register
    /// names (<c>INDF</c>, <c>TMR0</c>, <c>PCL</c>, <c>STATUS</c>, <c>FSR</c>, <c>PORTA</c>…)
    /// with general-purpose file registers shown as <c>0xNN</c>, the <c>, W</c> / <c>, F</c>
    /// destination select, and datasheet bit names (<c>C</c>/<c>DC</c>/<c>Z</c>/<c>PD</c>/
    /// <c>TO</c>/<c>PA0-2</c> for STATUS, <c>RAn</c>/<c>RBn</c>/<c>RCn</c> for ports).
    /// </summary>
    /// <remarks>
    /// Decoding uses a mask/bits table walk: each format pattern (a 12-character string of
    /// <c>0</c>/<c>1</c>/operand letters) yields a fixed-bit mask and value; the matching
    /// entry's parse string then shifts out the operand fields, which are substituted into
    /// the format string. Register and bit naming is variant-aware (a port name is only used
    /// when the variant actually has that port; otherwise the address is a plain
    /// general-purpose register). Jump/call targets are shown as absolute addresses
    /// (<c>goto 0x007</c>) since the bare disassembler has no symbol table to resolve labels.
    /// </remarks>
    public sealed class Pic16C5xDisassembler : DisassemblerBase
    {
        /// <summary>
        /// Datasheet bit names for the STATUS register (bit 0..7).
        /// </summary>
        private static readonly string[] s_statusBits = { "C", "DC", "Z", "PD", "TO", "PA0", "PA1", "PA2" };

        /// <summary>
        /// The opcode-format table: pairs of a 12-bit
        /// pattern string and the corresponding format string. <c>0</c>/<c>1</c> are
        /// fixed bits; <c>a</c>/<c>b</c>/<c>d</c>/<c>f</c>/<c>k</c> are operand bits.
        /// </summary>
        private static readonly string[] s_formats =
        {
            "000000000000", "nop",
            "000000000010", "option",
            "000000000011", "sleep",
            "000000000100", "clrwdt",
            "000000000101", "tris   PORTA",
            "000000000110", "tris   PORTB",
            "000000000111", "tris   PORTC",
            "0000001fffff", "movwf  %F",
            "000001000000", "clrw",
            "0000011fffff", "clrf   %F",
            "000010dfffff", "subwf  %F, %D",
            "000011dfffff", "decf   %F, %D",
            "000100dfffff", "iorwf  %F, %D",
            "000101dfffff", "andwf  %F, %D",
            "000110dfffff", "xorwf  %F, %D",
            "000111dfffff", "addwf  %F, %D",
            "001000dfffff", "movf   %F, %D",
            "001001dfffff", "comf   %F, %D",
            "001010dfffff", "incf   %F, %D",
            "001011dfffff", "decfsz %F, %D",
            "001100dfffff", "rrf    %F, %D",
            "001101dfffff", "rlf    %F, %D",
            "001110dfffff", "swapf  %F, %D",
            "001111dfffff", "incfsz %F, %D",
            "0100bbbfffff", "bcf    %F, %B",
            "0101bbbfffff", "bsf    %F, %B",
            "0110bbbfffff", "btfsc  %F, %B",
            "0111bbbfffff", "btfss  %F, %B",
            "1000kkkkkkkk", "retlw  %K",
            "1001aaaaaaaa", "call   %A",
            "101aaaaaaaaa", "goto   %A",
            "1100kkkkkkkk", "movlw  %K",
            "1101kkkkkkkk", "iorlw  %K",
            "1110kkkkkkkk", "andlw  %K",
            "1111kkkkkkkk", "xorlw  %K"
        };

        /// <summary>
        /// One decoded entry of the format table: the fixed-bit mask/value plus the pattern and format strings.
        /// </summary>
        private readonly struct OpFormat
        {
            public readonly ushort Mask;
            public readonly ushort Bits;
            public readonly string Pattern;
            public readonly string Format;

            public OpFormat(ushort mask, ushort bits, string pattern, string format)
            {
                Mask = mask;
                Bits = bits;
                Pattern = pattern;
                Format = format;
            }
        }

        /// <summary>
        /// Decoded format table, built once from <see cref="s_formats"/>.
        /// </summary>
        private static readonly OpFormat[] s_ops = BuildOps();

        private readonly Pic16C5xCpu _cpu;

        /// <summary>
        /// Numeric radix used to render literals, addresses, and general-purpose register
        /// numbers. The prefix is driven entirely by this setting — <see cref="Numeric.NumericPresentation.Hex"/>
        /// emits <c>0x..</c>, <see cref="Numeric.NumericPresentation.CmbHex"/> emits <c>$..</c>,
        /// <see cref="Numeric.NumericPresentation.Octal"/> emits <c>0..</c>, and
        /// <see cref="Numeric.NumericPresentation.Decimal"/> emits plain decimal. Defaults to
        /// the CPU's declared <c>[CpuDescription]</c> presentation (Hex for the PIC16C5x);
        /// a host may override it at runtime.
        /// </summary>
        public Numeric.NumericPresentation Numbers { get; set; }

        /// <summary>
        /// Construct a disassembler bound to <paramref name="cpu"/> (reads the CPU's internal program store).
        /// </summary>
        /// <param name="cpu">
        /// CPU whose program ROM drives decoding. Must not be null.
        /// </param>
        public Pic16C5xDisassembler(Pic16C5xCpu cpu)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

            // Seed the radix from the CPU's declared numeric presentation so it is the
            // radix — not a hard-coded prefix — that decides 0x.. vs $.. etc.
            Numbers = Numeric.NumericPresentation.Hex;
            string? declared = _cpu.Description?.NumericPresentation;
            if (!string.IsNullOrWhiteSpace(declared) &&
                Enum.TryParse(declared, ignoreCase: true, out Numeric.NumericPresentation parsed))
            {
                Numbers = parsed;
            }
        }

        /// <summary>
        /// Disassemble word addresses from <paramref name="startAddress"/> up to (but not including) <paramref name="endAddress"/>.
        /// </summary>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> list = new Dictionary<uint, string>();
            for (uint address = startAddress; address < endAddress; address++)
            {
                list.Add(address, DisassembleSingleInstruction(address));
            }
            return list;
        }

        /// <summary>
        /// Disassemble the single 12-bit word at <paramref name="address"/> into a mnemonic string.
        /// </summary>
        public override string DisassembleSingleInstruction(uint address)
        {
            ushort code = (ushort)(_cpu.ReadProgram(address) & 0x0FFF);
            return UppercaseLeadingToken(Format(code));
        }

        /// <summary>
        /// Upper-case the leading mnemonic token of <paramref name="s"/>, leaving the
        /// operands (and their hex digits / register names) untouched. Mnemonics are
        /// always rendered upper-case to match the Microchip reference manuals.
        /// </summary>
        private static string UppercaseLeadingToken(string s)
        {
            int i = 0;
            while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
            if (i == 0) return s;
            return string.Concat(s.AsSpan(0, i).ToString().ToUpperInvariant(), s.AsSpan(i));
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            return ExtractMnemonic(DisassembleSingleInstruction(address));
        }

        // ── Decode / format ──────────────────────────────────────────────────

        /// <summary>
        /// Render one 12-bit opcode word as a disassembly string. Walks
        /// the format table to find the matching entry, shifts out the operand fields
        /// from the pattern, and substitutes them into the format string.
        /// </summary>
        private string Format(ushort code)
        {
            int op = -1;
            for (int i = 0; i < s_ops.Length; i++)
            {
                if ((code & s_ops[i].Mask) == s_ops[i].Bits)
                {
                    op = i; // keep the last match (entries are mutually exclusive)
                }
            }

            if (op == -1)
            {
                // Unknown encoding — render as a raw data word in the active radix.
                return "dw " + FormatNum(code, 3);
            }

            // Shift out operands a/b/d/f/k from the pattern, MSB (bit 11) first.
            int a = 0, b = 0, d = 0, f = 0, k = 0;
            string pattern = s_ops[op].Pattern;
            int bit = 11;
            for (int p = 0; p < pattern.Length && bit >= 0; p++)
            {
                int bitval = (code >> bit) & 1;
                switch (pattern[p])
                {
                    case 'a': a = (a << 1) | bitval; bit--; break;
                    case 'b': b = (b << 1) | bitval; bit--; break;
                    case 'd': d = (d << 1) | bitval; bit--; break;
                    case 'f': f = (f << 1) | bitval; bit--; break;
                    case 'k': k = (k << 1) | bitval; bit--; break;
                    case '0':
                    case '1': bit--; break;
                }
            }

            // Substitute %A/%B/%D/%F/%K into the format string (datasheet syntax).
            string fmt = s_ops[op].Format;
            StringBuilder sb = new StringBuilder(fmt.Length + 16);
            for (int i = 0; i < fmt.Length; i++)
            {
                char c = fmt[i];
                if (c == '%' && i + 1 < fmt.Length)
                {
                    char spec = fmt[++i];
                    switch (spec)
                    {
                        case 'A': sb.Append(ResolveLabel((uint)a) ?? FormatNum(a, 3)); break; // jump/call target (label if known)
                        case 'B': sb.Append(FormatBit(f & 0x1F, b & 7)); break; // bit operand (named when known)
                        case 'D': sb.Append((d & 1) != 0 ? 'F' : 'W'); break;   // destination select
                        case 'F': sb.Append(FormatFile(f & 0x1F)); break;       // file register (named SFR or numeric)
                        case 'K': sb.Append(FormatNum(k, 2)); break;            // 8-bit literal
                        default: sb.Append(spec); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Render a file-register operand: a datasheet special-function-register name for
        /// the known SFR addresses, or <c>0xNN</c> for general-purpose RAM. Port names are
        /// variant-aware — a port is only named when the variant actually implements it
        /// (e.g. address 0x07 is PORTC on a 3-port part, but plain RAM on a 2-port part).
        /// </summary>
        /// <param name="f">
        /// File-register address (0x00-0x1F).
        /// </param>
        private string FormatFile(int f)
        {
            int ports = _cpu.Profile.PortCount;
            switch (f)
            {
                case 0: return "INDF";
                case 1: return "TMR0";
                case 2: return "PCL";
                case 3: return "STATUS";
                case 4: return "FSR";
                case 5: return "PORTA";
                case 6: return "PORTB";
                case 7: if (ports >= 3) return "PORTC"; break;
                case 8: if (ports >= 4) return "PORTD"; break;
            }
            return FormatNum(f, 2); // general-purpose register → numeric, in the active radix
        }

        /// <summary>
        /// Resolve a jump/call target address to a symbol name via the CPU's attached
        /// <see cref="ISymbolProvider"/>, when one exists at that exact address. Returns
        /// <see langword="null"/> when no provider is attached, it has no symbols, or no
        /// symbol sits exactly at <paramref name="address"/> — in which case the caller
        /// falls back to the numeric address.
        /// </summary>
        /// <param name="address">
        /// The (page-0) target word address.
        /// </param>
        private string? ResolveLabel(uint address)
        {
            ISymbolProvider? sym = _cpu.SymbolProvider;
            if (sym != null && sym.HasSymbols && sym.TryResolveExactAddress(address, out SymbolEntry entry))
            {
                return entry.Name;
            }
            return null;
        }

        /// <summary>
        /// Render <paramref name="value"/> as a numeric literal in the disassembler's active
        /// <see cref="Numbers"/> radix: <c>0x..</c> for Hex, <c>$..</c> for CmbHex, <c>0..</c>
        /// for Octal, or plain decimal. Hex/CmbHex are zero-padded to <paramref name="hexDigits"/>.
        /// </summary>
        /// <param name="value">
        /// The value to format.
        /// </param>
        /// <param name="hexDigits">
        /// Minimum hex-digit width for the Hex / CmbHex radices.
        /// </param>
        private string FormatNum(int value, int hexDigits)
        {
            switch (Numbers)
            {
                case Numeric.NumericPresentation.CmbHex:
                    return "$" + value.ToString("x" + hexDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                case Numeric.NumericPresentation.Decimal:
                    return value.ToString(CultureInfo.InvariantCulture);
                case Numeric.NumericPresentation.Octal:
                    return "0" + Convert.ToString(value, 8);
                case Numeric.NumericPresentation.Hex:
                default:
                    return "0x" + value.ToString("x" + hexDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// Render a bit operand using its datasheet name when the register is one with
        /// named bits: STATUS bits (C/DC/Z/PD/TO/PA0-2) and the port bits (RAn/RBn/RCn/RDn).
        /// For every other register the bit is shown as a plain number.
        /// </summary>
        /// <param name="f">
        /// File-register address the bit lives in.
        /// </param>
        /// <param name="b">
        /// Bit position (0-7).
        /// </param>
        private string FormatBit(int f, int b)
        {
            int ports = _cpu.Profile.PortCount;
            switch (f)
            {
                case 3: return s_statusBits[b];                                           // STATUS
                case 5: return "RA" + b.ToString(CultureInfo.InvariantCulture);           // PORTA
                case 6: return "RB" + b.ToString(CultureInfo.InvariantCulture);           // PORTB
                case 7: if (ports >= 3) return "RC" + b.ToString(CultureInfo.InvariantCulture); break; // PORTC
                case 8: if (ports >= 4) return "RD" + b.ToString(CultureInfo.InvariantCulture); break; // PORTD
            }
            return b.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Decode <see cref="s_formats"/> into fixed-bit masks/values.
        /// </summary>
        private static OpFormat[] BuildOps()
        {
            int count = s_formats.Length / 2;
            OpFormat[] ops = new OpFormat[count];
            for (int i = 0; i < count; i++)
            {
                string pattern = s_formats[i * 2];
                string format = s_formats[i * 2 + 1];

                ushort mask = 0;
                ushort bits = 0;
                int bit = 11;
                for (int p = 0; p < pattern.Length && bit >= 0; p++)
                {
                    char c = pattern[p];
                    if (c == '1') { mask |= (ushort)(1 << bit); bits |= (ushort)(1 << bit); bit--; }
                    else if (c == '0') { mask |= (ushort)(1 << bit); bit--; }
                    else { bit--; } // operand letter — not a fixed bit
                }
                ops[i] = new OpFormat(mask, bits, pattern, format);
            }
            return ops;
        }
    }
}
