//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-860228-2-EN SINTRAN III Monitor Calls
    /// </summary>
    /// <remarks>
    /// This part holds the ONE shared landing spot for every monitor call that is defined by
    /// SINTRAN but not implemented here yet.
    ///
    /// Before this existed, each stub handler threw <see cref="NotImplementedMonitorCallException"/>
    /// on its own line, which HALTED the CPU with no way to ask for anything else. That made every
    /// missing call a hard stop even when the program calling it would have been perfectly happy
    /// with an error return, and it meant the detail of the call (arguments, PC, what the manual
    /// says the parameters are) was logged differently in every file, or not at all.
    ///
    /// Now every stub calls <see cref="UnimplementedMon"/> instead. It logs the call in full and
    /// then does whatever <see cref="UnimplBehavior"/> says: carry on with an error return
    /// (the DEFAULT), or halt. See DOCS\ND500_MON_PORT_DISAGREEMENTS.md #3.
    /// </remarks>
    public partial class SintranEmulation
    {
        /// <summary>
        /// How many times each unimplemented MON call has been hit, keyed by MON number (decimal).
        /// </summary>
        /// <remarks>
        /// Kept so the shell can print "what did this program actually need?" after a run instead
        /// of the user having to scrape the log. Static, because <see cref="UnimplBehavior"/> is
        /// static too and the two belong together.
        /// </remarks>
        private static readonly Dictionary<int, int> _unimplHitCount = new Dictionary<int, int>();

        /// <summary>
        /// SINTRAN error code reported to the caller when an unimplemented MON call carries on.
        /// </summary>
        /// <remarks>
        /// 201B / 129 decimal = "Illegal function code"
        /// (ND-860228-2-EN SINTRAN III Monitor Calls, Appendix A error list).
        ///
        /// SINTRAN has NO error code meaning "this monitor call is not implemented" - on a real
        /// machine a call is either generated into the system or it is not, and MON 312B MOINF is
        /// how you ask. "Illegal function code" is the closest DOCUMENTED code and is the honest
        /// answer: the caller asked the monitor to do something this monitor cannot do.
        ///
        /// The nd500x C returns -1 here, which is not a SINTRAN code at all but a stub marker. We
        /// do not copy that: a program that branches on the error code would see a value it can
        /// never have seen on real hardware.
        /// </remarks>
        public const int UnimplementedMonErrorCode = 129;

        /// <summary>
        /// Shared landing spot for a defined-but-unimplemented monitor call.
        /// </summary>
        /// <param name="monNumber">MON call number, DECIMAL (the same value the dispatch table is keyed on).</param>
        /// <param name="name">Short mnemonic, used only if the call is missing from the dispatch table.</param>
        /// <param name="argCount">Number of arguments the caller supplied.</param>
        /// <param name="argAddresses">Effective addresses of those arguments.</param>
        /// <returns>
        /// An error result (K=1, I1 = <see cref="UnimplementedMonErrorCode"/>) when the behaviour is
        /// Continue or Break. Never returns when the behaviour is Halt - it throws
        /// <see cref="NotImplementedMonitorCallException"/>, which the CPU turns into a HALT.
        /// </returns>
        internal MonitorCallResult UnimplementedMon(int monNumber, string name, uint argCount, uint[] argAddresses)
        {
            // Count the hit first, so it is recorded even on the Halt path.
            int hits;
            if (_unimplHitCount.TryGetValue(monNumber, out hits))
            {
                _unimplHitCount[monNumber] = hits + 1;
            }
            else
            {
                hits = 0;
                _unimplHitCount[monNumber] = 1;
            }

            // Pull the full definition if we have it - the table knows the long name, the category,
            // the expected parameter count and the manual's parameter list, all of which are worth
            // printing when someone is trying to work out what to implement next.
            MonitorFunction mf;
            bool haveDef = _monitorDictionary.TryGetValue(monNumber, out mf);

            string octal = Convert.ToString(monNumber, 8);
            string shortName = haveDef ? mf.Name : (name ?? "?");
            string longName = haveDef ? mf.LongName : "?";

            LogMon(MonLogLevel.Error,
                $"MON {octal}B [{shortName} / {longName}]: NOT IMPLEMENTED (call #{hits + 1}) at PC=0x{_regs.PC:X8}, argCount={argCount}");

            if (haveDef)
            {
                LogMon(MonLogLevel.Error,
                    $"  Category={mf.FunctionType}, Status={mf.Status}, ExpectedParams={mf.ParamCount}, ND100={mf.ND100Compatible}, ND500={mf.ND500Compatible}");

                if (!string.IsNullOrEmpty(mf.Description))
                {
                    LogMon(MonLogLevel.Error, $"  What it should do: {mf.Description}");
                }
            }

            // Every argument, in every base the manual and the debugger use, plus the printable
            // bytes - a string argument is far easier to recognise as text than as 0x48454C4C.
            LogUnimplementedArguments(argCount, argAddresses);

            // The manual's own parameter list, when the table carries it.
            if (haveDef && !string.IsNullOrEmpty(mf.ParamsDescription))
            {
                LogMon(MonLogLevel.Error, "  Expected parameters (from the manual):");
                string[] lines = mf.ParamsDescription.Split(new[] { "\\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < lines.Length; i++)
                {
                    LogMon(MonLogLevel.Error, $"    {lines[i]}");
                }
            }

            switch (_unimplBehavior)
            {
                case MonUnimplBehavior.Halt:
                    LogMon(MonLogLevel.Error,
                        $"MON {octal}B [{shortName}]: behaviour=Halt -> stopping the CPU. Use the shell command MON-UNIMPLEMENTED CONTINUE to carry on instead.");
                    throw new NotImplementedMonitorCallException(monNumber, shortName, (int)argCount, argAddresses);

                case MonUnimplBehavior.Break:
                    // Break is "stop in the debugger". We have no way to suspend from inside a
                    // handler, so it behaves like Continue but says so loudly - the debugger can
                    // watch for this line or hook OnMonitorCallExecuted.
                    LogMon(MonLogLevel.Error,
                        $"MON {octal}B [{shortName}]: behaviour=Break -> break requested, returning error {UnimplementedMonErrorCode} (201B)");
                    break;

                case MonUnimplBehavior.Continue:
                default:
                    LogMon(MonLogLevel.Error,
                        $"MON {octal}B [{shortName}]: behaviour=Continue -> returning error {UnimplementedMonErrorCode} (201B, illegal function code), program carries on");
                    break;
            }

            _regs.I1 = UnimplementedMonErrorCode;
            return new MonitorCallResult(success: false, kFlag: true);
        }

        /// <summary>
        /// Dump the arguments of an unimplemented MON call: address, value in hex / decimal / octal,
        /// and the printable form of the four bytes.
        /// </summary>
        private void LogUnimplementedArguments(uint argCount, uint[] argAddresses)
        {
            if (argAddresses == null || argCount == 0)
            {
                LogMon(MonLogLevel.Error, "  (no arguments)");
                return;
            }

            for (int i = 0; i < argCount && i < argAddresses.Length; i++)
            {
                uint addr = argAddresses[i];
                uint value = 0;
                bool read = true;
                try
                {
                    value = ReadMemory32(addr);
                }
                catch
                {
                    // A bad argument address is itself worth seeing - do not let it kill the log.
                    read = false;
                }

                if (!read)
                {
                    LogMon(MonLogLevel.Error, $"  Arg[{i}] @ 0x{addr:X8} = <unreadable>");
                    continue;
                }

                LogMon(MonLogLevel.Error,
                    $"  Arg[{i}] @ 0x{addr:X8} = 0x{value:X8} = {(int)value} = {Convert.ToString(value, 8)}B  \"{PrintableWord(value)}\"");
            }
        }

        /// <summary>
        /// Render the four bytes of a big-endian ND-500 word as printable ASCII, '.' for the rest.
        /// </summary>
        /// <remarks>
        /// ND-500 IS BIG ENDIAN, so byte 0 is the most significant one - that is the order the
        /// characters of a string appear in memory.
        /// </remarks>
        private static string PrintableWord(uint value)
        {
            // 4 chars, no allocation beyond the one string we return.
            Span<char> chars = stackalloc char[4];
            for (int b = 0; b < 4; b++)
            {
                int shift = 24 - (b * 8);
                byte c = (byte)((value >> shift) & 0xFF);
                chars[b] = (c >= 0x20 && c < 0x7F) ? (char)c : '.';
            }
            return new string(chars);
        }

        /// <summary>
        /// Build a report of every unimplemented MON call hit since the last reset, most-used first.
        /// </summary>
        /// <returns>One line per MON call, or a single line saying none were hit.</returns>
        public static string GetUnimplementedMonReport()
        {
            if (_unimplHitCount.Count == 0)
            {
                return "No unimplemented MON calls have been hit.";
            }

            // Copy into arrays so we can sort by hit count without LINQ.
            int count = _unimplHitCount.Count;
            int[] numbers = new int[count];
            int[] hits = new int[count];
            int idx = 0;

            Dictionary<int, int>.Enumerator e = _unimplHitCount.GetEnumerator();
            while (e.MoveNext())
            {
                numbers[idx] = e.Current.Key;
                hits[idx] = e.Current.Value;
                idx++;
            }

            // Simple insertion sort, descending by hits - the list is at most a few hundred long.
            for (int i = 1; i < count; i++)
            {
                int hv = hits[i];
                int nv = numbers[i];
                int j = i - 1;
                while (j >= 0 && hits[j] < hv)
                {
                    hits[j + 1] = hits[j];
                    numbers[j + 1] = numbers[j];
                    j--;
                }
                hits[j + 1] = hv;
                numbers[j + 1] = nv;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("Unimplemented MON calls hit (most used first):\n");
            for (int i = 0; i < count; i++)
            {
                string octal = Convert.ToString(numbers[i], 8);
                sb.Append($"  MON {octal}B ({numbers[i]}) x{hits[i]}\n");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Forget the unimplemented-MON hit counts. Called when a new program is started.
        /// </summary>
        public static void ResetUnimplementedMonReport()
        {
            _unimplHitCount.Clear();
        }
    }
}

#endif
