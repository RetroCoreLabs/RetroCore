//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The CPU's log lines (<see cref="S370LogCategory.Cpu"/>): one per interruption taken.
    /// Wait state, stop and start lines are written where those happen
    /// (<see cref="PswIntroduced"/>, <see cref="EnterStopMode"/>, <see cref="ClearStopMode"/>).
    /// </summary>
    public sealed partial class S370Cpu
    {
        // The last program interruption written, and how many more just like it came right after.
        private ulong _loggedOldPsw;
        private ulong _loggedNewPsw;
        private int _loggedCode;
        private int _loggedIlc;
        private bool _loggedProgram;
        private long _loggedRepeats;
        private long _loggedRepeatsNext;

        /// <summary>
        /// Write how often the last program interruption repeated, if it did, and forget it. Called
        /// before any other line about what the CPU does, so the count stands where the run ended.
        /// </summary>
        private void LogRepeatsEnd()
        {
            if (_loggedProgram && _loggedRepeats > 0) LogRepeats("in all");
            _loggedProgram = false;
        }

        /// <summary>The words for an interruption class, without building a string for each interruption.</summary>
        /// <param name="kind">The class.</param>
        /// <returns>For example "program interruption".</returns>
        private static string InterruptionName(string kind)
        {
            switch (kind)
            {
                case "program": return "program interruption";
                case "external": return "external interruption";
                case "I/O": return "I/O interruption";
                case "supervisor-call": return "supervisor-call interruption";
                case "restart": return "restart interruption";
                default: return kind + " interruption";
            }
        }

        /// <summary>Write the repeat count of the last program interruption.</summary>
        /// <param name="when">Whether the run goes on ("so far") or has ended ("in all").</param>
        private void LogRepeats(string when)
        {
            S370Log.Write(S370LogCategory.Cpu, "the same program interruption (code " + _loggedCode.ToString("X4", CultureInfo.InvariantCulture)
                + ", old PSW " + _loggedOldPsw.ToString("X16", CultureInfo.InvariantCulture) + ") repeated "
                + _loggedRepeats.ToString(CultureInfo.InvariantCulture) + " times " + when);
        }

        /// <summary>
        /// Write one line for an interruption: its class, code (with the program-interruption
        /// name for a program check), the instruction-length code, the old PSW and where it was
        /// stored, and the new PSW. Call only when the CPU log part is on.
        /// </summary>
        /// <remarks>
        /// A program interruption that is the same as the one before it (code, both PSWs, length
        /// code) is counted: the count is written at 10, 100, 1000 ... repeats and when the run
        /// ends. A zero program new PSW makes such a run that never ends by itself.
        /// </remarks>
        /// <param name="kind">The class: program, supervisor-call, external, I/O, restart.</param>
        /// <param name="oldPsw">The PSW stored as the old PSW.</param>
        /// <param name="oldAddress">The real address it was stored at.</param>
        /// <param name="newPsw">The PSW loaded.</param>
        /// <param name="code">The interruption code.</param>
        /// <param name="ilc">The instruction-length code.</param>
        private void LogInterruption(string kind, ulong oldPsw, uint oldAddress, ulong newPsw, int code, int ilc)
        {
            string name = string.Empty;
            bool program = string.Equals(kind, "program", StringComparison.Ordinal);
            if (program && _loggedProgram && oldPsw == _loggedOldPsw && newPsw == _loggedNewPsw && code == _loggedCode && ilc == _loggedIlc)
            {
                _loggedRepeats++;
                if (_loggedRepeats == _loggedRepeatsNext)
                {
                    LogRepeats("so far");
                    _loggedRepeatsNext *= 10;
                }

                return;
            }

            LogRepeatsEnd();
            _loggedProgram = program;
            _loggedOldPsw = oldPsw;
            _loggedNewPsw = newPsw;
            _loggedCode = code;
            _loggedIlc = ilc;
            _loggedRepeats = 0;
            _loggedRepeatsNext = 10;
            if (program)
            {
                // Bit 0x0080 is the PER event; bit 0x0040 the monitor event; the rest is the cause.
                int cause = code & 0x003F;
                name = " " + ((S370ProgramInterruption)cause).ToString();
                if ((code & 0x0080) != 0) name += "+PER";
                if ((code & 0x0040) != 0) name += "+monitor";
            }

            S370Log.Write(S370LogCategory.Cpu, kind + " interruption code " + code.ToString("X4", CultureInfo.InvariantCulture) + name
                + " ILC " + ilc.ToString(CultureInfo.InvariantCulture)
                + ": old PSW " + oldPsw.ToString("X16", CultureInfo.InvariantCulture) + " stored at " + oldAddress.ToString("X3", CultureInfo.InvariantCulture)
                + ", new PSW " + newPsw.ToString("X16", CultureInfo.InvariantCulture));
        }
    }
}
