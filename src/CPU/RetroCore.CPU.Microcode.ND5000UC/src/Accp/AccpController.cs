//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.CPU.Microcode.ND5000UC.Accp
{
    /// <summary>
    /// The ACCP (MC68000 access processor) behavioral model on the Access Module seam:
    /// consumes what the microprogram writes to AIB, assembles multibyte frames, answers
    /// interrogation commands, and delivers doorbells/messages into AOB.
    /// </summary>
    /// <remarks>
    /// Protocol facts validated by executing the real B30 microcode (see
    /// docs\BOOT-STARTUP.md):
    ///  - The microprogram sends bare command words (observed: 2, 1, 3 during boot) and
    ///    reads a fixed per-command number of reply words through ACCP_READ [V counts].
    ///  - Multi-word replies have NO intervening command: the ACCP refills AOB whenever
    ///    the microprogram's read clears AOBF (hence <see cref="AccessModule.OnAobRead"/>).
    ///  - Multibyte frames from the CPU are bracketed by SOMB 0x8030 and EOMB 0x8020
    ///    (the boot CPUPAR report and the mailbox answer path both use this shape) [V].
    /// This component is transport-agnostic: octobus/fabric integration (phase P4b)
    /// subscribes to <see cref="OnFrameReceived"/> and calls <see cref="SendDoorbell"/> —
    /// nothing here depends on RetroCore emulated hardware.
    /// </remarks>
    public sealed class AccpController
    {
        /// <summary>
        /// SOMB - the start-of-multibyte marker word the microprogram sends [V].
        /// </summary>
        public const uint Somb = 0x8030;

        /// <summary>
        /// EOMB - the end-of-multibyte marker word the microprogram sends [V].
        /// </summary>
        public const uint Eomb = 0x8020;

        private readonly AccessModule _access;
        private readonly Queue<uint> _pendingAob = new Queue<uint>();
        private readonly Queue<bool> _pendingAobTraps = new Queue<bool>();
        private readonly Dictionary<uint, uint[]> _commandReplies = new Dictionary<uint, uint[]>();
        private readonly List<uint> _frameInProgress = new List<uint>();
        private bool _inFrame;

        /// <summary>
        /// Every observed transfer on the seam, in order (same shape as the dev stub so
        /// tests can assert protocol traffic uniformly).
        /// </summary>
        public readonly List<AccpTrafficEntry> Log = new List<AccpTrafficEntry>();

        /// <summary>
        /// Completed multibyte frames received from the microprogram (payload words
        /// between SOMB and EOMB, markers excluded), oldest first.
        /// </summary>
        public readonly List<uint[]> ReceivedFrames = new List<uint[]>();

        /// <summary>
        /// Delegate for completed frames from the microprogram.
        /// </summary>
        /// <param name="payload">
        /// The frame payload words (SOMB/EOMB markers excluded).
        /// </param>
        public delegate void FrameReceivedHandler(uint[] payload);

        /// <summary>
        /// Raised when the microprogram completes a multibyte frame (EOMB seen). The
        /// octobus transport forwards these as mailbox answers/doorbell responses.
        /// </summary>
        public event FrameReceivedHandler? OnFrameReceived;

        /// <summary>
        /// Attaches the controller to an Access Module seam and installs the
        /// boot-verified default command replies (2 - three zero words, 1 - three zero
        /// words, 3 - one zero word).
        /// </summary>
        /// <param name="access">
        /// The Access Module to drive.
        /// </param>
        public AccpController(AccessModule access)
        {
            _access = access;
            access.OnAibWritten += HandleAibWritten;
            access.OnAobRead += HandleAobRead;

            // Boot interrogation defaults [V counts, OPEN meanings]: reply words are
            // zeros until the real ACCP firmware semantics are decoded.
            _commandReplies[2] = new uint[] { 0, 0, 0 };
            _commandReplies[1] = new uint[] { 0, 0, 0 };
            _commandReplies[3] = new uint[] { 0 };
        }

        /// <summary>
        /// Sets or replaces the scripted reply for an interrogation command.
        /// </summary>
        /// <param name="command">
        /// The command word the microprogram sends.
        /// </param>
        /// <param name="replyWords">
        /// The reply words, delivered one per AOB read (multi-word top-up).
        /// </param>
        public void SetCommandReply(uint command, uint[] replyWords)
        {
            _commandReplies[command] = replyWords;
        }

        /// <summary>
        /// Delivers a doorbell/message word toward the microprogram: immediately when
        /// AOB is free, else queued behind the words already pending.
        /// </summary>
        /// <param name="value">
        /// The message word.
        /// </param>
        /// <param name="trap">
        /// True to assert ATRAP with the delivery (asynchronous ACCP messages do).
        /// </param>
        public void SendDoorbell(uint value, bool trap)
        {
            _pendingAob.Enqueue(value);
            _pendingAobTraps.Enqueue(trap);
            DeliverPending();
        }

        private void HandleAibWritten(uint value)
        {
            Log.Add(new AccpTrafficEntry(AccpDirection.ToAccp, value));

            // The real ACCP consumes AIB promptly (RAIBF) so ACCP_WRITE never stalls.
            _access.TryTakeAib(out _);

            if (_inFrame)
            {
                if (value == Eomb)
                {
                    _inFrame = false;
                    uint[] payload = _frameInProgress.ToArray();
                    _frameInProgress.Clear();
                    ReceivedFrames.Add(payload);
                    OnFrameReceived?.Invoke(payload);
                }
                else
                {
                    _frameInProgress.Add(value);
                }
                return;
            }

            if (value == Somb)
            {
                _inFrame = true;
                _frameInProgress.Clear();
                return;
            }

            // A bare word outside a frame is an interrogation command - queue its reply.
            if (_commandReplies.TryGetValue(value, out uint[]? reply))
            {
                for (int i = 0; i < reply.Length; i++)
                {
                    _pendingAob.Enqueue(reply[i]);
                    _pendingAobTraps.Enqueue(false);
                }
                DeliverPending();
            }
        }

        private void HandleAobRead(uint value)
        {
            // The microprogram freed AOB - top up with the next pending word (this is
            // how multi-word replies flow without an intervening command [V]).
            DeliverPending();
        }

        private void DeliverPending()
        {
            // The ACCP may only write AOB while AOBF is clear - never clobber.
            if (_pendingAob.Count == 0 || _access.AobFull != 0)
            {
                return;
            }
            uint word = _pendingAob.Dequeue();
            bool trap = _pendingAobTraps.Dequeue();
            Log.Add(new AccpTrafficEntry(AccpDirection.ToCpu, word));
            _access.DeliverAob(word, trap);
        }
    }
}
