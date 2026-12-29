//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Optional host capability for gating the attached machine's
    /// per-frame CPU auto-tick. Runners that own an emulation loop
    /// (<c>retrocore-cli</c>, future Avalonia host) implement this so
    /// commands like <c>machine.create</c> / <c>machine.run</c> /
    /// <c>machine.pause</c> can toggle the loop without touching
    /// runner-specific state.
    ///
    /// <para>When an <see cref="IMachineRunControl"/> isn't registered
    /// in the service container the <c>machine.create</c> /
    /// <c>machine.run</c> commands fall back to the same behaviour as
    /// <c>machine.start</c> — runners without an auto-tick loop don't
    /// need the pause/resume distinction.</para>
    /// </summary>
    public interface IMachineRunControl
    {
        /// <summary><see langword="true"/> when the runner's auto-tick loop is executing; <see langword="false"/> when it's paused (no CPU cycles per frame).</summary>
        bool IsAutoRunning { get; }

        /// <summary>Enable or disable the runner's per-frame CPU auto-tick.</summary>
        /// <param name="enabled"><see langword="true"/> to start / resume; <see langword="false"/> to pause.</param>
        void SetAutoRun(bool enabled);

        /// <summary>
        /// Lets the machine run on because the user said so (<c>machine.run</c>, the Continue
        /// button). A machine that stands at a break point is let go too; without that the runner
        /// would run it, and it would stop again on the same spot.
        /// </summary>
        void RunOn() => SetAutoRun(true);
    }
}
