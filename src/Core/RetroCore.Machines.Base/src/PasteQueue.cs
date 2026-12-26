//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Drip-feed paste queue — one shared mechanism for both keyboard paste
    /// (Apple I / Apple II latches; CPU needs ~100 ms between bytes to
    /// acknowledge) AND console paste (UART RX FIFO; drain a few bytes per
    /// frame and respect back-pressure when the FIFO is full). Pacing is
    /// parameterised by frames-between-batches and chars-per-batch; the
    /// sink decides whether each char was accepted via a return-true
    /// signal.
    /// </summary>
    /// <remarks>
    /// <para>Matrix-keyboard machines should NOT use this class — their
    /// <see cref="IMatrixKeyboardMachine.QueueChar"/> path already
    /// scan-paces correctly. <see cref="MachineInputHelper.InjectBatch"/>
    /// picks the right path automatically.</para>
    /// </remarks>
    public sealed class PasteQueue
    {
        private readonly Queue<char> _chars;
        private readonly int _framesBetweenBatches;
        private readonly int _charsPerBatch;
        private int _framesUntilNext;

        /// <summary>
        /// Construct a paste queue with the given pacing. Two cadences:
        /// <list type="bullet">
        ///   <item><description><b>One char per N frames</b> — pass
        ///   <c>framesBetweenBatches=N, charsPerBatch=1</c>. Apple I /
        ///   Apple II latch keyboards use <c>N=6</c> (~100 ms at 60 fps).</description></item>
        ///   <item><description><b>N chars per frame</b> — pass
        ///   <c>framesBetweenBatches=0, charsPerBatch=N</c>. UART RX FIFOs
        ///   use <c>N=4</c> (drain ≤4 bytes per frame, stop on
        ///   back-pressure).</description></item>
        /// </list>
        /// </summary>
        /// <param name="framesBetweenBatches">Frames to wait after each successful batch. Zero = drain every frame.</param>
        /// <param name="charsPerBatch">Maximum chars to drain in one batch. Default 1.</param>
        public PasteQueue(int framesBetweenBatches, int charsPerBatch = 1)
        {
            if (charsPerBatch < 1) charsPerBatch = 1;
            _chars = new Queue<char>();
            _framesBetweenBatches = framesBetweenBatches;
            _charsPerBatch = charsPerBatch;
            _framesUntilNext = 0;
        }

        /// <summary>Append every character of <paramref name="text"/> to the queue. Empty / null inputs are ignored.</summary>
        /// <param name="text">Text to enqueue.</param>
        public void Enqueue(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < text.Length; i++) _chars.Enqueue(text[i]);
        }

        /// <summary>Number of characters still waiting to be delivered. Diagnostic; used by <c>console.stats</c>.</summary>
        public int PendingCount => _chars.Count;

        /// <summary>Drop every queued character and reset the inter-frame countdown. Call when a paste should be cancelled (e.g. machine detached).</summary>
        public void Clear()
        {
            _chars.Clear();
            _framesUntilNext = 0;
        }

        /// <summary>
        /// Tick the queue once per host frame. When the cooldown is zero and
        /// the queue has chars, drains up to <c>charsPerBatch</c> chars
        /// through the <paramref name="sink"/> closure. The sink returns
        /// <see langword="true"/> when the char was accepted (advance head,
        /// keep draining), <see langword="false"/> when rejected
        /// (back-pressure — char stays at head, stop the batch). After a
        /// successful batch, the cooldown resets to
        /// <c>framesBetweenBatches</c> frames.
        /// </summary>
        /// <param name="sink">Per-char delivery callback. Returns <see langword="true"/> on accept, <see langword="false"/> on back-pressure.</param>
        public void Tick(Func<char, bool> sink)
        {
            if (_chars.Count == 0) { _framesUntilNext = 0; return; }
            if (_framesUntilNext > 0) { _framesUntilNext--; return; }

            for (int n = 0; n < _charsPerBatch && _chars.Count > 0; n++)
            {
                char c = _chars.Peek();
                if (!sink(c)) return; // back-pressure — retry next frame, no cooldown
                _chars.Dequeue();
            }
            _framesUntilNext = _framesBetweenBatches;
        }

        /// <summary>Sugar for <see cref="IInputMachine"/> sinks — the keyboard paste path. <see cref="IInputMachine.TextInput"/> can't reject, so the sink always returns <see langword="true"/>.</summary>
        /// <param name="machine">The currently attached machine. Must not be <see langword="null"/>.</param>
        public void Tick(IInputMachine machine) => Tick(c => { machine.TextInput(c); return true; });

        /// <summary>Sugar for <see cref="IMachineConsole"/> sinks — the console paste path. Honours <see cref="IMachineConsole.TryWriteByte"/>'s back-pressure return.</summary>
        /// <param name="console">The console port to drain into.</param>
        /// <remarks>
        /// Pasted text is typed as a terminal of the console's line format would type it: on a 7-bit line
        /// (<see cref="ConsoleLineFormat"/>) every byte carries the parity bit.
        /// </remarks>
        public void Tick(IMachineConsole console)
        {
            ConsoleLineFormat line = ConsoleLineFormats.Of(console);
            Tick(c => console.TryWriteByte(line.FromTerminal((byte)c)));
        }
    }
}
