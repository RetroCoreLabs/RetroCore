//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Scripting.Interpreter
{
    /// <summary>
    /// One entry on the GOSUB return stack. Records the line array and the
    /// return index so <c>RETURN</c> can pop back into the correct script.
    /// </summary>
    public sealed class ScriptFrame
    {
        /// <summary>Construct a GOSUB frame.</summary>
        /// <param name="lines">Lines array that was active when GOSUB fired.</param>
        /// <param name="returnLineIndex">Index to resume at after RETURN.</param>
        /// <param name="baseDirectory">Base directory for relative paths in the paused script.</param>
        public ScriptFrame(ScriptLine[] lines, int returnLineIndex, string baseDirectory)
        {
            Lines = lines;
            ReturnLineIndex = returnLineIndex;
            BaseDirectory = baseDirectory;
        }

        /// <summary>Script lines array active when GOSUB fired.</summary>
        public ScriptLine[] Lines { get; }

        /// <summary>Line index to resume at after RETURN.</summary>
        public int ReturnLineIndex { get; }

        /// <summary>Base directory for the paused script.</summary>
        public string BaseDirectory { get; }
    }
}
