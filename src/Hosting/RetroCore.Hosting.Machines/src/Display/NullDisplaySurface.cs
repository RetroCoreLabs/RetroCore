//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Display
{
    /// <summary>No-op <see cref="IDisplaySurface"/> for runners with no graphics capability (plain console hosts).</summary>
    /// <remarks><see cref="IsAvailable"/> and <see cref="IsOpen"/> stay <see langword="false"/>; the <c>display.*</c> commands surface an informative error instead of silently doing nothing.</remarks>
    public sealed class NullDisplaySurface : IDisplaySurface
    {
        /// <inheritdoc/>
        public bool IsAvailable => false;

        /// <inheritdoc/>
        public bool IsOpen => false;

        /// <inheritdoc/>
        public void Open(object machine)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            throw new InvalidOperationException(
                "No display surface available. This host does not support graphics — " +
                "launch a graphics-capable runner (e.g. graphicsmachinerun or avaloniamachinerun) " +
                "to open a window.");
        }

        /// <inheritdoc/>
        public void Close() { /* no-op — a null surface cannot be open */ }

        /// <inheritdoc/>
        public event SurfaceOpened? OnOpened
        {
            add { /* no-op — this surface never fires */ }
            remove { /* no-op */ }
        }

        /// <inheritdoc/>
        public event SurfaceClosed? OnClosed
        {
            add { /* no-op */ }
            remove { /* no-op */ }
        }
    }
}
