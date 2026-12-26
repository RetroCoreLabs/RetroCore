//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Audio
{
    /// <summary>
    /// The host's MIDI output devices through the Windows MIDI service (winmm.dll,
    /// <c>midiOut*</c>): the synthesizer built into Windows, a USB MIDI interface, a software
    /// synthesizer's input port. On other systems there are none, and <see cref="Unavailable"/>
    /// says so.
    /// </summary>
    /// <remarks>
    /// <para>Both hosts use this one class: winmm needs no extra package, only P/Invoke into a DLL
    /// every Windows has. Devices are named as Windows names them (<c>midiOutGetDevCaps</c>); two
    /// devices with the same name get " #2", " #3" after the second and later ones.</para>
    /// <para>A short message goes out with <c>midiOutShortMsg</c>. System exclusive data goes out
    /// with <c>midiOutLongMsg</c> from a buffer outside the managed heap, and the call waits until
    /// Windows marks the buffer done (MHDR_DONE) before letting it go, at most two seconds; that
    /// wait is on the machine's thread, so a long system exclusive message holds the machine for
    /// as long as Windows takes to send it.</para>
    /// </remarks>
    public sealed class WinMmMidiOutputs : IHostMidiOutputs
    {
        // ── Fields ──

        private const int MmSysErrNoError = 0;
        private const uint MhdrDone = 0x00000001;

        // How long a system exclusive buffer may take to go out before the device is reset.
        private const int SysExTimeoutMilliseconds = 2000;

        // ── Properties ──

        /// <inheritdoc/>
        public string? Unavailable => OperatingSystem.IsWindows()
            ? null
            : "Host MIDI output is built only for Windows (its system MIDI service); on this system no MIDI device can be chosen.";

        // ── Public methods ──

        /// <inheritdoc/>
        public IReadOnlyList<string> DeviceNames()
        {
            List<string> names = new List<string>();
            if (!OperatingSystem.IsWindows())
            {
                return names;
            }
            uint count = NativeMethods.midiOutGetNumDevs();
            for (uint i = 0; i < count; i++)
            {
                MidiOutCaps caps = default;
                string name = NativeMethods.midiOutGetDevCapsW((UIntPtr)i, ref caps, (uint)Marshal.SizeOf<MidiOutCaps>()) == MmSysErrNoError
                    ? caps.Name ?? string.Empty
                    : "MIDI output " + i;
                names.Add(Unique(names, name));
            }
            return names;
        }

        /// <inheritdoc/>
        public bool TryOpen(string name, out IMidiOutputDevice? device, out string? problem)
        {
            device = null;
            string? why = Unavailable;
            if (why != null)
            {
                problem = why;
                return false;
            }
            IReadOnlyList<string> names = DeviceNames();
            int id = -1;
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    id = i;
                    break;
                }
            }
            if (id < 0)
            {
                problem = "No MIDI output device named '" + name + "'. audio.midi.list shows the ones this computer has.";
                return false;
            }
            int result = NativeMethods.midiOutOpen(out IntPtr handle, (uint)id, IntPtr.Zero, IntPtr.Zero, 0);
            if (result != MmSysErrNoError)
            {
                problem = "Windows could not open the MIDI output device '" + names[id] + "' (error " + result + "; another program may be using it).";
                return false;
            }
            device = new Device(names[id], handle);
            problem = null;
            return true;
        }

        // ── Private methods ──

        // The name, or the name with " #n" when it is in the list already.
        private static string Unique(List<string> names, string name)
        {
            string candidate = name;
            int n = 1;
            while (Contains(names, candidate))
            {
                n++;
                candidate = name + " #" + n;
            }
            return candidate;
        }

        private static bool Contains(List<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        // ── Nested types ──

        // One open winmm MIDI output.
        private sealed class Device : IMidiOutputDevice
        {
            private readonly string _name;
            private IntPtr _handle;

            public Device(string name, IntPtr handle)
            {
                _name = name;
                _handle = handle;
            }

            public string Name => _name;

            public void SendShort(byte status, byte data1, byte data2, int length)
            {
                IntPtr handle = _handle;
                if (handle == IntPtr.Zero)
                {
                    return;
                }
                // Status in the low byte, then the data bytes (midiOutShortMsg); the service sends
                // only the bytes the status calls for.
                uint message = status | ((uint)data1 << 8) | ((uint)data2 << 16);
                NativeMethods.midiOutShortMsg(handle, message);
            }

            public void SendSystemExclusive(byte[] data, int count)
            {
                IntPtr handle = _handle;
                if (handle == IntPtr.Zero || count <= 0)
                {
                    return;
                }
                int headerSize = Marshal.SizeOf<MidiHeader>();
                IntPtr buffer = Marshal.AllocHGlobal(count);
                IntPtr header = Marshal.AllocHGlobal(headerSize);
                try
                {
                    Marshal.Copy(data, 0, buffer, count);
                    MidiHeader h = default;
                    h.Data = buffer;
                    h.BufferLength = (uint)count;
                    h.BytesRecorded = (uint)count;
                    Marshal.StructureToPtr(h, header, false);
                    if (NativeMethods.midiOutPrepareHeader(handle, header, (uint)headerSize) != MmSysErrNoError)
                    {
                        return;
                    }
                    if (NativeMethods.midiOutLongMsg(handle, header, (uint)headerSize) == MmSysErrNoError)
                    {
                        WaitDone(handle, header);
                    }
                    NativeMethods.midiOutUnprepareHeader(handle, header, (uint)headerSize);
                }
                finally
                {
                    Marshal.FreeHGlobal(header);
                    Marshal.FreeHGlobal(buffer);
                }
            }

            public void Dispose()
            {
                IntPtr handle = _handle;
                _handle = IntPtr.Zero;
                if (handle != IntPtr.Zero)
                {
                    NativeMethods.midiOutReset(handle);
                    NativeMethods.midiOutClose(handle);
                }
            }

            // Waits for Windows to mark the buffer done; resets the device if it never does, so
            // the buffer can be let go safely.
            private static void WaitDone(IntPtr handle, IntPtr header)
            {
                int flagsOffset = (int)Marshal.OffsetOf<MidiHeader>(nameof(MidiHeader.Flags));
                long deadline = Environment.TickCount64 + SysExTimeoutMilliseconds;
                while ((unchecked((uint)Marshal.ReadInt32(header, flagsOffset)) & MhdrDone) == 0)
                {
                    if (Environment.TickCount64 > deadline)
                    {
                        NativeMethods.midiOutReset(handle);
                        return;
                    }
                    Thread.Sleep(1);
                }
            }
        }

        // MIDIOUTCAPSW (mmeapi.h).
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MidiOutCaps
        {
            public ushort Mid;
            public ushort Pid;
            public uint DriverVersion;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string? Name;

            public ushort Technology;
            public ushort Voices;
            public ushort Notes;
            public ushort ChannelMask;
            public uint Support;
        }

        // MIDIHDR (mmeapi.h), with its eight reserved pointer-sized words.
        [StructLayout(LayoutKind.Sequential)]
        private struct MidiHeader
        {
            public IntPtr Data;
            public uint BufferLength;
            public uint BytesRecorded;
            public IntPtr User;
            public uint Flags;
            public IntPtr Next;
            public IntPtr Reserved;
            public uint Offset;
            public IntPtr Reserved0;
            public IntPtr Reserved1;
            public IntPtr Reserved2;
            public IntPtr Reserved3;
            public IntPtr Reserved4;
            public IntPtr Reserved5;
            public IntPtr Reserved6;
            public IntPtr Reserved7;
        }

        // winmm.dll entry points.
        private static class NativeMethods
        {
            [DllImport("winmm.dll")]
            public static extern uint midiOutGetNumDevs();

            [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
            public static extern int midiOutGetDevCapsW(UIntPtr deviceId, ref MidiOutCaps caps, uint size);

            [DllImport("winmm.dll")]
            public static extern int midiOutOpen(out IntPtr handle, uint deviceId, IntPtr callback, IntPtr instance, uint flags);

            [DllImport("winmm.dll")]
            public static extern int midiOutShortMsg(IntPtr handle, uint message);

            [DllImport("winmm.dll")]
            public static extern int midiOutPrepareHeader(IntPtr handle, IntPtr header, uint size);

            [DllImport("winmm.dll")]
            public static extern int midiOutLongMsg(IntPtr handle, IntPtr header, uint size);

            [DllImport("winmm.dll")]
            public static extern int midiOutUnprepareHeader(IntPtr handle, IntPtr header, uint size);

            [DllImport("winmm.dll")]
            public static extern int midiOutReset(IntPtr handle);

            [DllImport("winmm.dll")]
            public static extern int midiOutClose(IntPtr handle);
        }
    }
}
