//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// Ordered log of every stack frame ENTS builds and every frame RET unwinds.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the C# half of nd500x's <c>ND500X_FRAMELOG</c> (see its Ents.c line 88 and
        /// Ret.c line 78). The two emit the SAME text, so a C run and a C# run of the same
        /// program diff line by line and the first differing line names the exact frame where
        /// the two emulators part company.
        /// </para>
        /// <para>
        /// Why this and not the instruction trace: a full ordered instruction trace of the
        /// compile is ~9 GB and has to be streamed to be read at all. The frame log of the same
        /// run is ~50,000 lines, and a frame chain going wrong is precisely the class of bug
        /// worth chasing at this level - a wrong B poisons every operand the frame addresses.
        /// </para>
        /// <para>
        /// OFF unless <c>ND500_FRAME_LOG</c> names a file to write, so a normal run pays one
        /// null check per ENTS/RET and writes nothing. The caller owns the file, including
        /// deleting it.
        /// </para>
        /// </remarks>
        private static StreamWriter _frameLogWriter;

        /// <summary>Whether the environment has been read yet (it is read once, not per call).</summary>
        private static bool _frameLogChecked;

        /// <summary>
        /// Append one line to the frame log, if one is enabled.
        /// </summary>
        /// <param name="line">The line, already formatted the way the C prints it.</param>
        protected static void FrameLog(string line)
        {
            if (_frameLogWriter == null) return;

            // STAMPED WITH THE SHARED SEQUENCE so a frame line can be ordered against a MON
            // call, an MPM write or a trap. The C side emits the bare line, so a cross-emulator
            // diff must strip this prefix - splitting on the first ']' is enough, and that is
            // cheaper than losing the ordering that blocked three questions in one session.
            _frameLogWriter.WriteLine($"[{Nd500EventClock.Next()}] {line}");
        }

        /// <summary>Whether frame logging is on, so callers can skip formatting the line.</summary>
        /// <remarks>
        /// Reads the environment ONCE. Every ENTS and RET asks this question, and a run builds
        /// tens of thousands of frames, so it must not be an environment lookup each time.
        /// </remarks>
        protected static bool FrameLogEnabled
        {
            get
            {
                if (!_frameLogChecked)
                {
                    _frameLogChecked = true;

                    string path = Environment.GetEnvironmentVariable("ND500_FRAME_LOG");
                    if (!string.IsNullOrEmpty(path))
                    {
                        // AutoFlush: the interesting runs end by being cut off at a step ceiling
                        // or by a crash, and a buffered writer loses exactly the tail that matters.
                        _frameLogWriter = new StreamWriter(path, false) { AutoFlush = true };
                    }
                }

                return _frameLogWriter != null;
            }
        }
    }
}
