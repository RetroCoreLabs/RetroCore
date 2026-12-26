//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// A call-stack tracker that only records what the core told it.
    /// </summary>
    public sealed class RecordingTracker : ICallStackTracker
    {
        /// <summary>
        /// The return addresses of the open calls.
        /// </summary>
        private readonly List<uint> _frames = new List<uint>();

        /// <summary>
        /// Calls reported.
        /// </summary>
        public int Calls { get; private set; }

        /// <summary>
        /// Returns reported.
        /// </summary>
        public int Returns { get; private set; }

        /// <summary>
        /// Caller PC of the last call.
        /// </summary>
        public uint LastCaller { get; private set; }

        /// <summary>
        /// Target of the last call.
        /// </summary>
        public uint LastTarget { get; private set; }

        /// <summary>
        /// Return address of the last call.
        /// </summary>
        public uint LastReturn { get; private set; }

        /// <summary>
        /// Address of the last return.
        /// </summary>
        public uint LastReturnTo { get; private set; }

        /// <inheritdoc/>
        public int Depth => _frames.Count;

        /// <inheritdoc/>
        public void OnCall(uint callerPc, uint targetPc, uint returnPc)
        {
            Calls++;
            LastCaller = callerPc;
            LastTarget = targetPc;
            LastReturn = returnPc;
            _frames.Add(returnPc);
        }

        /// <inheritdoc/>
        public void OnReturn(uint toPc)
        {
            Returns++;
            LastReturnTo = toPc;
            if (_frames.Count > 0) _frames.RemoveAt(_frames.Count - 1);
        }

        /// <inheritdoc/>
        public void Clear() => _frames.Clear();

        /// <inheritdoc/>
        public IReadOnlyList<uint> GetFrames() => _frames;

        /// <inheritdoc/>
        public uint? GetStepOutTarget() => _frames.Count == 0 ? null : _frames[_frames.Count - 1];
    }
}
