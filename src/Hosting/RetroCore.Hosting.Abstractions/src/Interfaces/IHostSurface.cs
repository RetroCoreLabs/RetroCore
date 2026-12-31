//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// The host window's own command overlay / console panel — the surface that takes keystrokes
    /// while it is open, instead of the emulated machine.
    /// </summary>
    /// <remarks>
    /// Each UI implements this over whatever it actually has: the SDL3 host has a drop-down
    /// overlay, the Avalonia UI has a console panel. The <c>host.overlay.*</c> commands drive it
    /// through this interface so they live in the shared host layer instead of one app.
    /// </remarks>
    public interface IHostOverlay
    {
        /// <summary><see langword="true"/> while the overlay is open and taking keystrokes.</summary>
        bool IsOpen { get; }

        /// <summary>Open the overlay.</summary>
        void Open();

        /// <summary>Close the overlay so keys reach the emulated machine again.</summary>
        void Close();
    }

    /// <summary>
    /// Injects a keystroke at the HOST level — as if the user physically pressed the key on the
    /// host window, ahead of any per-machine key mapping.
    /// </summary>
    /// <remarks>
    /// This is deliberately not the same as the machine-level <c>kb.*</c> commands. A host-level
    /// press reaches things a machine-level one cannot, such as firmware hot-keys the host OS
    /// would otherwise swallow. Key names are host-defined (SDL uses its own names).
    /// </remarks>
    public interface IHostKeyInjector
    {
        /// <summary>Press and release a key.</summary>
        /// <param name="keyName">Host key name, e.g. <c>a</c>, <c>Return</c>, <c>F12</c>.</param>
        /// <returns><see langword="true"/> when the name resolved and the key was injected.</returns>
        bool TryPressKey(string keyName);

        /// <summary>Press (and hold) a key.</summary>
        /// <param name="keyName">Host key name.</param>
        /// <returns><see langword="true"/> when the name resolved and the key was injected.</returns>
        bool TryKeyDown(string keyName);

        /// <summary>Release a held key.</summary>
        /// <param name="keyName">Host key name.</param>
        /// <returns><see langword="true"/> when the name resolved and the key was injected.</returns>
        bool TryKeyUp(string keyName);

        /// <summary>Type a whole string as individual host keystrokes.</summary>
        /// <param name="text">Text to type.</param>
        /// <returns>Number of characters injected.</returns>
        int TypeText(string text);
    }

    /// <summary>
    /// Captures what the host window is currently showing, to an image file.
    /// </summary>
    /// <remarks>
    /// Capture usually has to run on the host's own render thread, so the contract is deliberately
    /// asynchronous: <see cref="RequestCapture"/> queues the request and the host services it on
    /// its next frame, publishing the outcome through <see cref="LastResult"/>.
    /// </remarks>
    public interface IHostScreenshot
    {
        /// <summary>Queue a capture of the next rendered frame.</summary>
        /// <param name="path">Destination file path.</param>
        void RequestCapture(string path);

        /// <summary>Outcome of the most recent capture, or <see langword="null"/> when none has completed.</summary>
        string? LastResult { get; }
    }
}
