//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// A machine whose mouse can be unplugged by a setting (the Commodore 64 and 128: the
    /// <c>mouse</c> option with the value <c>none</c>). It still takes
    /// <see cref="IPointerInputMachine.MovePointer"/> calls, but with no mouse plugged in they
    /// reach nothing.
    /// </summary>
    /// <remarks>
    /// Why it exists: a host holds and hides its own pointer for every
    /// <see cref="IPointerInputMachine"/> as soon as the pointer moves into the picture. For a
    /// machine with no mouse plugged in that would take the user's pointer away for nothing. A
    /// host asks <see cref="PointerPluggedIn"/> each time before it captures, so the setting can
    /// change while the machine runs.
    /// </remarks>
    public interface IPluggablePointerMachine : IPointerInputMachine
    {
        /// <summary>
        /// Gets a value indicating whether a mouse is plugged in now, so host pointer movement
        /// reaches the machine.
        /// </summary>
        bool PointerPluggedIn { get; }
    }
}
