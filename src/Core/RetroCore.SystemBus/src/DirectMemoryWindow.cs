//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Tells that a <see cref="DirectMemoryWindow"/> was opened or closed.
    /// </summary>
    public delegate void DirectMemoryWindowChangedHandler();

    /// <summary>
    /// One RAM range of a <see cref="SystemBus"/> that a CPU may read and write straight in its
    /// array, for as long as that moves the same bytes as going through the bus and nothing
    /// else would have seen the access.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Opened with <see cref="SystemBus.OpenDirectWindow"/>. The bus keeps <see cref="Data"/>
    /// up to date: it is the range's array only while no memory intercept is installed, no
    /// memory streamer is attached, nobody subscribes to <see cref="SystemBus.MemoryAccessed"/>,
    /// no enabled overlay and no other fast range covers any byte of the range, and the
    /// address mask passes the whole range; otherwise it is null, and the CPU goes through the
    /// bus as before. So a debugger that starts watching memory sees every access from then on.
    /// </para>
    /// <para>
    /// The window hands out raw bytes in address order. Putting them together into a wider
    /// value in the machine's byte order is the CPU's job; the bus's
    /// <see cref="SystemBus.SetEndian"/> setting does not apply here.
    /// </para>
    /// </remarks>
    public sealed class DirectMemoryWindow
    {
        /// <summary>
        /// Bus address of the range's first byte, <c>Data[0]</c>.
        /// </summary>
        public readonly uint Start;

        /// <summary>
        /// Bus address of the range's last byte.
        /// </summary>
        public readonly uint End;

        // The range's array, kept while Data is null.
        internal readonly byte[] Range;

        /// <summary>
        /// The range's array while a direct access is the same as a bus access; null while it
        /// is not.
        /// </summary>
        public byte[]? Data;

        /// <summary>
        /// Raised after the bus has opened or closed the window, on the thread that made it do so. A CPU that is
        /// using the array stops doing it.
        /// </summary>
        public event DirectMemoryWindowChangedHandler? Changed;

        // The bus opens the window with the range's array and closes it with null.
        internal void SetData(byte[]? data)
        {
            if (ReferenceEquals(Data, data)) return;
            Data = data;
            Changed?.Invoke();
        }

        /// <summary>
        /// Makes a closed window on one RAM range; the bus opens it.
        /// </summary>
        /// <param name="start">
        /// Bus address of the first byte.
        /// </param>
        /// <param name="end">
        /// Bus address of the last byte.
        /// </param>
        /// <param name="range">
        /// The range's array.
        /// </param>
        internal DirectMemoryWindow(uint start, uint end, byte[] range)
        {
            Start = start;
            End = end;
            Range = range;
        }
    }
}
