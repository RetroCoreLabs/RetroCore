//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   VIRTIO 1.4 (virtio-v1.4-cs01), the Input Device chapter: one event per eventq buffer, an
//   update closed by EV_SYN / SYN_REPORT.
//   Linux include/uapi/linux/input-event-codes.h (6.19.14): the evdev codes.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.VirtIO;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.RiscV
{
    /// <summary>
    /// A virt machine with a screen, a keyboard and a pointer: the virtio-gpu display, the
    /// virtio keyboard and the virtio tablet in slots 3, 4 and 5.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The host's keys reach the keyboard as Linux evdev codes by their position on a PC
    /// keyboard (<see cref="EvdevKeyMap"/>); the guest's own keymap decides what they type.
    /// Typed or pasted text goes the same way, one press and release per character, with Shift
    /// around the characters a US keyboard needs it for.
    /// </para>
    /// <para>
    /// The pointer is the tablet, an absolute device: the host's position is scaled to the
    /// tablet's 0 to <see cref="VirtioInput.TabletMax"/> range across the screen, so the guest
    /// pointer lands on the pixel under the host pointer. The tablet has no relative axes, so a
    /// relative movement from the host only carries its buttons.
    /// </para>
    /// <para>
    /// Each change goes out as one update closed by EV_SYN; an update that does not fit the
    /// device's event ring is dropped whole and counted in <see cref="VirtioInput.UpdatesDropped"/>.
    /// </para>
    /// </remarks>
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = AbsolutePointerOptions.HostCursor, Kind = MachineOptionKind.Bool, Default = "false", RequiresReset = false,
        Description = "Keep the host mouse cursor visible over the display. Off by default: the desktop draws its own pointer through the virtio-gpu cursor, so showing both puts two arrows on the same pixel. Turn it on for a text console, which draws none.")]
    public abstract class RiscVVirtDesktop : RiscVVirt, IGraphicsMachine, IInputMachine, IPointerInputMachine, IAbsolutePointerMachine
    {
        private readonly VirtioGpu _gpuDevice;
        private readonly VirtioInput _keyboardDevice;
        private readonly VirtioInput _tabletDevice;
        private bool _button1;
        private bool _button2;

        /// <summary>
        /// Builds the machine with the desktop devices.
        /// </summary>
        /// <param name="xlen">
        /// Register width.
        /// </param>
        /// <param name="extensions">
        /// The hart's extensions.
        /// </param>
        /// <param name="ramBytes">
        /// RAM size in bytes.
        /// </param>
        /// <param name="cyclesPerTick">
        /// CPU cycles per timebase tick; it must divide 100.
        /// </param>
        protected RiscVVirtDesktop(Xlen xlen, IsaExtensions extensions, uint ramBytes, int cyclesPerTick)
            : base(xlen, extensions, ramBytes, cyclesPerTick, true)
        {
            _gpuDevice = Gpu!;
            _keyboardDevice = Keyboard!;
            _tabletDevice = Tablet!;
        }

        /// <summary>
        /// The display: the virtio-gpu scanout.
        /// </summary>
        public IDisplayChip Display => _gpuDevice;

        /// <inheritdoc/>
        public bool AbsolutePointerSupported => true;

        /// <inheritdoc/>
        /// <remarks>
        /// On by default, and the only way the tablet moves.
        /// </remarks>
        public bool AbsolutePointerEnabled { get; set; } = true;

        /// <inheritdoc/>
        public bool ShowHostCursor { get; private set; }

        /// <inheritdoc/>
        /// <remarks>
        /// The scanout the guest has set, which the host's picture shows; 1280 until it sets one.
        /// </remarks>
        public int PointerScreenWidth => _gpuDevice.Capabilities.Width;

        /// <inheritdoc/>
        /// <remarks>
        /// The scanout the guest has set; 800 until it sets one.
        /// </remarks>
        public int PointerScreenHeight => _gpuDevice.Capabilities.Height;

        /// <inheritdoc/>
        public void KeyDown(HostKey key)
        {
            SendKey(key, 1);
        }

        /// <inheritdoc/>
        public void KeyUp(HostKey key)
        {
            SendKey(key, 0);
        }

        /// <inheritdoc/>
        public void TextInput(char c)
        {
            if (!AsciiHostKeyMap.TryMap(c, out HostKey key, out bool needsShift)) return;
            if (needsShift) SendKey(HostKey.LeftShift, 1);
            SendKey(key, 1);
            SendKey(key, 0);
            if (needsShift) SendKey(HostKey.LeftShift, 0);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The tablet has no relative axes, so only the buttons go to the guest.
        /// </remarks>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            if (SendButtons(button1, button2)) _tabletDevice.Commit();
        }

        /// <inheritdoc/>
        public bool MovePointerAbsolute(int x, int y, bool button1, bool button2)
        {
            if (!AbsolutePointerEnabled) return false;
            _tabletDevice.Send(VirtioInput.EvAbs, VirtioInput.AbsX, Scale(x, PointerScreenWidth));
            _tabletDevice.Send(VirtioInput.EvAbs, VirtioInput.AbsY, Scale(y, PointerScreenHeight));
            SendButtons(button1, button2);
            _tabletDevice.Commit();
            return true;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <c>--host-cursor=true|false</c> as well as everything the virt machine reads.
        /// </remarks>
        public override void ConfigureFromArgs(string[] args)
        {
            base.ConfigureFromArgs(args);
            ShowHostCursor = AbsolutePointerOptions.ParseHostCursor(args, ShowHostCursor);
        }

        // One key change as its own update.
        private void SendKey(HostKey key, uint value)
        {
            if (!EvdevKeyMap.TryMap(key, out ushort code)) return;
            _keyboardDevice.Send(VirtioInput.EvKey, code, value);
            _keyboardDevice.Commit();
        }

        // The button changes since the last report; true when any was sent.
        private bool SendButtons(bool button1, bool button2)
        {
            bool sent = false;
            if (button1 != _button1)
            {
                _button1 = button1;
                _tabletDevice.Send(VirtioInput.EvKey, VirtioInput.BtnLeft, button1 ? 1u : 0u);
                sent = true;
            }
            if (button2 != _button2)
            {
                _button2 = button2;
                _tabletDevice.Send(VirtioInput.EvKey, VirtioInput.BtnRight, button2 ? 1u : 0u);
                sent = true;
            }
            return sent;
        }

        // A pixel of the shown scanout on the tablet's 0 to TabletMax axis, pinned to the screen.
        private static uint Scale(int pixel, int size)
        {
            if (pixel <= 0) return 0;
            if (pixel >= size - 1) return VirtioInput.TabletMax;
            return (uint)((long)pixel * VirtioInput.TabletMax / (size - 1));
        }
    }
}
