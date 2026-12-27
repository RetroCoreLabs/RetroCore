using System;
using System.IO;
using System.Text;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// Microword-by-microword STATE-CHANGE trace for the real ND-5000 control store.
    ///
    /// WHY THIS EXISTS (2026-08-24, Ronny's brief): we do NOT have the IMAP/OMAP PROMs, so we cannot
    /// read off how the real CPU decodes an opcode. What we CAN do is watch the real microcode run -
    /// startup, message handling, every register it touches - and reproduce that behaviour on the
    /// high-level (macrocode) CPU. That only works if the log is detailed enough to be a SPECIFICATION
    /// rather than a hint: which microword ran, at which control-store address, and exactly which
    /// pieces of architectural state it changed, in order.
    ///
    /// So this records, per Tick, ONE line: the CS address (octal, with the nearest label from the
    /// .LABE file), a short decode of the word, and the DELTA - every register whose value differs
    /// from before the word ran. Words that change nothing print nothing unless <see cref="Verbose"/>
    /// is set, because a swapper boot is millions of ticks and the interesting thing is the changes.
    ///
    /// WHAT IS AND IS NOT COVERED - read this before trusting a trace:
    ///  - COVERED: WRF (all 24, in ENCODING order - see the name table below), P/L/B/Npc, DPA/EA/Data/Q,
    ///    LC, IRL/MIB, the micro-status flags (MZro/MSgn/MCry/MOvfl) and the macro-visible main status
    ///    (Zro/Sgn/Cry/Ovfl/K), and a WINDOW of SRF covering the mailbox comm block (0o2000-0o2077).
    ///  - NOT COVERED: the rest of SRF (4096 words - diffing it every tick would dominate the run),
    ///    and guest MEMORY writes. Memory is deliberately left to the memory layer, which already has
    ///    ReadObserver/WriteObserver hooks on MpmBackedMicroMemory - hook those if you need the bytes.
    ///    A trace is only trustworthy if its blind spots are stated, so they are stated here.
    ///
    /// TWO WAYS A DELTA CAN BELONG TO A DIFFERENT WORD THAN THE LINE IT APPEARS ON. Both are real and
    /// both have already caused a wrong reading of this very trace:
    ///
    ///  1. THE EXUC SNEAK executes a SECOND body under the SAME Mpc (CpuND5000UC.cs:808, and trap #3 in
    ///     the octobus-nd5000 skill). This tracer samples once per Tick, so a sneak's writes appear on
    ///     the fetched word's line. Lines whose word has EXUC set say so.
    ///
    ///  2. PIPELINED LOADS COMMIT LATE. A `D,LC` is not visible when the word that wrote it runs - the
    ///     F-bus LC-load pipeline commits it at the START of a Tick, Registers.LcLoadLatency ticks
    ///     later. MEASURED on the real cold boot: INIT_ND5000 @014517 writes D,LC at t=2, and
    ///     `LC:00000000->00000FFF` shows up on the t=5 line, whose CS address is 000104 - a completely
    ///     unrelated word that merely happened to be executing when the pipe drained. Reading that
    ///     line as "000104 loads LC" is wrong, and it looks entirely convincing.
    ///
    /// So: a delta on a line says WHEN the state changed, not always WHICH word changed it. Before
    /// attributing a write to a microword, check EXUC on that word, and check whether the register is
    /// one of the pipelined ones (LC especially).
    ///
    /// Cost when OFF is one boolean test per Tick. No LINQ, no per-tick allocation: the line is built
    /// in a reusable StringBuilder and the before-image lives in preallocated arrays.
    /// </summary>
    public sealed class MicroStateTrace : IDisposable
    {
        /// <summary>WRF names in A/B-OPERAND ENCODING order - NOT architectural order. This ordering
        /// is load-bearing and is the one documented in the nd5000-microcode skill: X1=Wrf[0],
        /// A2=Wrf[5], SC1=Wrf[8], SC3=Wrf[10], SC4=Wrf[11], E4=Wrf[15], SC7=Wrf[18]. Getting this
        /// wrong renames every register in the log and quietly invalidates the whole trace.</summary>
        private static readonly string[] WrfNames =
        {
            "X1", "X2", "X3", "X4",
            "A1", "A2", "A3", "A4",
            "SC1", "SC2", "SC3", "SC4",
            "E1", "E2", "E3", "E4",
            "SC5", "SC6", "SC7", "SC10",
            "SC11", "SC12", "SC13", "SC14",
        };

        /// <summary>First SRF word of the traced window - the mailbox communication block.</summary>
        private const int SrfWindowStart = 0x400;   // 0o2000

        /// <summary>Number of SRF words traced from <see cref="SrfWindowStart"/> (0o2000-0o2077).</summary>
        private const int SrfWindowCount = 64;

        private readonly TextWriter _out;
        private readonly bool _ownsWriter;
        private readonly StringBuilder _sb = new StringBuilder(320);

        // Before-image of everything we diff. Preallocated; refreshed at the top of each Tick.
        private readonly uint[] _wrf = new uint[24];
        private readonly uint[] _srf = new uint[SrfWindowCount];
        /// <summary>EA0-EA3 before-image. EA is a FILE of four, not one register (Registers.Ea).</summary>
        private readonly uint[] _eaFile = new uint[4];

        private uint _p, _l, _b, _npc, _dpa, _latchedEa, _data, _q, _lc, _irl, _mib;
        private int _mzro, _msgn, _mcry, _movfl, _zro, _sgn, _cry, _ovfl, _k;

        /// <summary>Label names by control-store address, or null when no .LABE file was supplied.</summary>
        private readonly string?[]? _labels;

        /// <summary>When true, every word is printed even if it changed nothing.</summary>
        public bool Verbose;

        /// <summary>Ticks recorded so far (counts every Tick seen, not every line printed).</summary>
        public long Ticks;

        /// <summary>Lines actually written.</summary>
        public long Lines;

        /// <summary>
        /// Creates a tracer writing to <paramref name="writer"/>.
        /// </summary>
        /// <param name="writer">Destination. Not closed on Dispose unless <paramref name="ownsWriter"/>.</param>
        /// <param name="labelFilePath">
        /// Optional path to the microprogram cross-reference file (e.g. <c>MICRO-5800-B30.LABE</c>).
        /// When given, each line names the label the address belongs to, which is what makes a trace
        /// readable as a story ("TRAP_OMESS+3") instead of a column of octal numbers.
        /// </param>
        /// <param name="ownsWriter">True to dispose the writer with this object.</param>
        public MicroStateTrace(TextWriter writer, string? labelFilePath = null, bool ownsWriter = false)
        {
            _out = writer ?? throw new ArgumentNullException(nameof(writer));
            _ownsWriter = ownsWriter;
            if (labelFilePath != null && File.Exists(labelFilePath))
            {
                _labels = LoadLabels(labelFilePath);
            }
        }

        /// <summary>
        /// Creates a tracer writing to a new file at <paramref name="path"/>.
        /// </summary>
        /// <param name="path">Output file; overwritten if present.</param>
        /// <param name="labelFilePath">Optional .LABE cross-reference file - see the other constructor.</param>
        /// <returns>The tracer.</returns>
        public static MicroStateTrace ToFile(string path, string? labelFilePath = null)
        {
            var sw = new StreamWriter(path, false, Encoding.UTF8, 1 << 16);
            return new MicroStateTrace(sw, labelFilePath, ownsWriter: true);
        }

        /// <summary>
        /// Reads the microprogram cross-reference (.LABE) file into an address-indexed name table.
        /// </summary>
        /// <remarks>
        /// Format is <c>LABEL &lt;defaddr&gt;* &lt;refaddr&gt; &lt;refaddr&gt;...</c> in OCTAL, with
        /// the DEFINING address marked by a trailing asterisk. Only the defining address is taken;
        /// the reference addresses are call sites, not definitions. CRs are stripped because the file
        /// is CRLF and a stray CR silently corrupts the last token on every line.
        /// </remarks>
        /// <param name="path">Path to the .LABE file.</param>
        /// <returns>Name per control-store address, or null entries where nothing is defined.</returns>
        private static string?[] LoadLabels(string path)
        {
            var table = new string?[ControlStore.WordCount];
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Replace("\r", string.Empty);
                if (line.Length == 0)
                {
                    continue;
                }
                string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    continue;
                }
                // The defining address is the token ending in '*'. Everything else is a call site.
                for (int t = 1; t < parts.Length; t++)
                {
                    string tok = parts[t];
                    if (tok.Length < 2 || tok[tok.Length - 1] != '*')
                    {
                        continue;
                    }
                    string digits = tok.Substring(0, tok.Length - 1);
                    int addr = 0;
                    bool ok = digits.Length > 0;
                    for (int d = 0; d < digits.Length; d++)
                    {
                        char c = digits[d];
                        if (c < '0' || c > '7') { ok = false; break; }
                        addr = (addr << 3) | (c - '0');
                    }
                    if (ok && addr >= 0 && addr < table.Length && table[addr] == null)
                    {
                        table[addr] = parts[0];
                    }
                    break;
                }
            }
            return table;
        }

        /// <summary>
        /// Captures the before-image. Call at the TOP of Tick, after the stopped-check.
        /// </summary>
        /// <param name="cpu">The CPU being traced.</param>
        public void Begin(CpuND5000UC cpu)
        {
            Registers r = cpu.Regs;
            for (int i = 0; i < 24; i++)
            {
                _wrf[i] = r.Wrf[i];
            }
            for (int i = 0; i < SrfWindowCount; i++)
            {
                _srf[i] = r.Srf[SrfWindowStart + i];
            }
            for (int i = 0; i < 4; i++)
            {
                _eaFile[i] = r.Ea[i];
            }
            _p = r.P; _l = r.L; _b = r.B; _npc = r.Npc;
            _dpa = r.Dpa; _latchedEa = r.LatchedEa; _data = r.Data; _q = r.Q; _lc = r.Lc;
            _irl = r.Irl; _mib = r.Mib;
            _mzro = r.MZro; _msgn = r.MSgn; _mcry = r.MCry; _movfl = r.MOvfl;
            _zro = r.Zro; _sgn = r.Sgn; _cry = r.Cry; _ovfl = r.Ovfl; _k = r.K;
        }

        /// <summary>
        /// Compares against the before-image and writes one line if anything changed.
        /// Call at the END of Tick, once the sequencer has chosen the next address.
        /// </summary>
        /// <param name="cpu">The CPU being traced.</param>
        /// <param name="csAddr">Control-store address of the word that just ran.</param>
        /// <param name="word">The word that just ran, for the short decode.</param>
        /// <param name="nextCs">The address the sequencer selected next.</param>
        public void End(CpuND5000UC cpu, int csAddr, in Microword word, int nextCs)
        {
            Ticks++;
            Registers r = cpu.Regs;
            _sb.Clear();

            int changes = 0;
            for (int i = 0; i < 24; i++)
            {
                uint now = r.Wrf[i];
                if (now != _wrf[i])
                {
                    AppendDelta(WrfNames[i], _wrf[i], now);
                    changes++;
                }
            }
            changes += Diff("P", _p, r.P);
            changes += Diff("L", _l, r.L);
            changes += Diff("B", _b, r.B);
            changes += Diff("NPC", _npc, r.Npc);
            changes += Diff("DPA", _dpa, r.Dpa);
            for (int i = 0; i < 4; i++)
            {
                uint nowEa = r.Ea[i];
                if (nowEa != _eaFile[i])
                {
                    AppendDelta("EA" + i.ToString(), _eaFile[i], nowEa);
                    changes++;
                }
            }
            changes += Diff("EAlatch", _latchedEa, r.LatchedEa);
            changes += Diff("DATA", _data, r.Data);
            changes += Diff("Q", _q, r.Q);
            changes += Diff("LC", _lc, r.Lc);
            changes += Diff("IRL", _irl, r.Irl);
            changes += Diff("MIB", _mib, r.Mib);
            changes += DiffFlag("MZ", _mzro, r.MZro);
            changes += DiffFlag("MS", _msgn, r.MSgn);
            changes += DiffFlag("MC", _mcry, r.MCry);
            changes += DiffFlag("MO", _movfl, r.MOvfl);
            changes += DiffFlag("Z", _zro, r.Zro);
            changes += DiffFlag("S", _sgn, r.Sgn);
            changes += DiffFlag("C", _cry, r.Cry);
            changes += DiffFlag("O", _ovfl, r.Ovfl);
            changes += DiffFlag("K", _k, r.K);
            for (int i = 0; i < SrfWindowCount; i++)
            {
                uint now = r.Srf[SrfWindowStart + i];
                if (now != _srf[i])
                {
                    // SRF index printed in OCTAL - it is a microcode address space, like everything
                    // else in this machine, and mixing radixes here has cost real time before.
                    AppendDelta("SRF" + Convert.ToString(SrfWindowStart + i, 8), _srf[i], now);
                    changes++;
                }
            }

            if (changes == 0 && !Verbose)
            {
                return;
            }

            string deltas = _sb.ToString();
            _sb.Clear();
            _sb.Append("t=").Append(Ticks)
               .Append(" CS=").Append(Convert.ToString(csAddr, 8).PadLeft(6, '0'));
            AppendLabel(csAddr);
            _sb.Append(' ').Append(Decode(in word));
            if (nextCs != csAddr + 1)
            {
                _sb.Append(" ->").Append(Convert.ToString(nextCs, 8).PadLeft(6, '0'));
            }
            if (word.Stop != 0)
            {
                _sb.Append(" [STOP]");
            }
            if (word.Exuc != 0)
            {
                // Flagged because a sneak word's writes are attributed to THIS line - see the class summary.
                _sb.Append(" [EXUC sneak: writes below may be the sneak's]");
            }
            if (deltas.Length != 0)
            {
                _sb.Append(" |").Append(deltas);
            }
            _out.WriteLine(_sb.ToString());
            Lines++;
        }

        /// <summary>Appends " NAME:before-&gt;after" for a 32-bit register.</summary>
        private void AppendDelta(string name, uint before, uint after)
        {
            _sb.Append(' ').Append(name).Append(':')
               .Append(before.ToString("X8")).Append("->").Append(after.ToString("X8"));
        }

        /// <summary>Diffs one 32-bit register, appending it when changed.</summary>
        /// <returns>1 when it changed, else 0.</returns>
        private int Diff(string name, uint before, uint after)
        {
            if (before == after)
            {
                return 0;
            }
            AppendDelta(name, before, after);
            return 1;
        }

        /// <summary>Diffs one status flag, appending "NAME:b-&gt;a" when changed.</summary>
        /// <returns>1 when it changed, else 0.</returns>
        private int DiffFlag(string name, int before, int after)
        {
            if (before == after)
            {
                return 0;
            }
            _sb.Append(' ').Append(name).Append(':').Append(before).Append("->").Append(after);
            return 1;
        }

        /// <summary>Appends "(LABEL+n)" for an address, when a label table was loaded.</summary>
        private void AppendLabel(int csAddr)
        {
            if (_labels == null)
            {
                return;
            }
            for (int a = csAddr; a >= 0 && a > csAddr - 64; a--)
            {
                string? name = _labels[a];
                if (name == null)
                {
                    continue;
                }
                _sb.Append('(').Append(name);
                if (a != csAddr)
                {
                    _sb.Append('+').Append(csAddr - a);
                }
                _sb.Append(')');
                return;
            }
        }

        /// <summary>
        /// Short human-readable decode of a word: the A operand, B operand, destination and sequencing.
        /// </summary>
        /// <remarks>
        /// Deliberately SHORT. The full field dump belongs in the listing; what a state trace needs is
        /// enough to recognise the word. Note the rendered listing mis-renders ORCON/MARG/IX*2, so
        /// those are NOT printed here - read them from the raw word if you need them.
        /// </remarks>
        /// <param name="word">The word to decode.</param>
        /// <returns>A compact decode string.</returns>
        private static string Decode(in Microword word)
        {
            string a = Name(MicroMnemonics.AOpValues, word.AOp);
            string b = Name(MicroMnemonics.BOpValues, word.BOp);
            string d = Name(MicroMnemonics.DestValues, word.Dest);
            string sq = Name(MicroMnemonics.CondSeqValues, word.CondSeq);
            return string.Concat("A=", a, " B=", b, " D=", d, " SEQ=", sq);
        }

        /// <summary>Safe lookup into a generated mnemonic table.</summary>
        private static string Name(string?[] table, byte value)
        {
            if (value < table.Length)
            {
                string? s = table[value];
                if (s != null)
                {
                    return s;
                }
            }
            return value.ToString();
        }

        /// <summary>Flushes the writer.</summary>
        public void Flush() => _out.Flush();

        /// <inheritdoc/>
        public void Dispose()
        {
            _out.Flush();
            if (_ownsWriter)
            {
                _out.Dispose();
            }
        }
    }
}
