//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Microcode.ND5000UC;
using RetroCore.Machines.Accp.Devices;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Joins the ACCP's control-store link to the ND-5000's real control store, so the
    /// microwords the firmware loads are the microwords a <c>CpuND5000UC</c> executes.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this class exists at all</b></para>
    /// The ACCP package must never depend on the CPU package - the real card knows nothing
    /// about our CPU model. So the ACCP side is written against
    /// <see cref="IControlStoreSink"/>, and the two halves are joined HERE, in the wiring
    /// layer, which is the only place both are visible. Without this adapter "the controller
    /// loads code into the ND-5000" stays one join short of true: the firmware writes, and
    /// nothing executes what it wrote.
    /// <para><b>The written-map, and why it is not just bookkeeping</b></para>
    /// <see cref="TryReadWord"/> must be able to answer "nothing has been written there".
    /// A control store is zero-filled, so without tracking writes an unwritten slot and a
    /// slot legitimately holding all-zero microcode are indistinguishable, and the ACCP's
    /// read-back verify would happily confirm a load that never happened.
    /// <para><b>The trap this sits next to</b></para>
    /// The ACCP has two different operations and only one of them is addressed:
    /// <c>0x0018</c> (perform) carries an address phase and writes the control store, while
    /// <c>0x2018</c> (operation) has no address at all and targets the MIR register. Routing
    /// both here would send every MIR load to control-store address 0 - which fails nothing,
    /// because the read-back verify then reads back the slot it just overwrote. Only
    /// addressed writes may reach this sink.
    /// </remarks>
    public sealed class Nd5000ControlStoreSink : IControlStoreSink
    {
        private readonly ControlStore _store;

        /// <summary>
        /// Which addresses have actually been written, so a read-back can distinguish an
        /// unwritten slot from one holding all-zero microcode.
        /// </summary>
        private readonly bool[] _written;

        /// <summary>
        /// Wrap an ND-5000 control store as a sink the ACCP link can write into.
        /// </summary>
        /// <param name="store">
        /// The control store a <c>CpuND5000UC</c> executes from.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="store"/> is null.
        /// </exception>
        public Nd5000ControlStoreSink(ControlStore store)
        {
            if (store == null)
            {
                throw new ArgumentNullException(nameof(store));
            }

            _store = store;
            _written = new bool[ControlStore.WordCount];
        }

        /// <summary>
        /// The wrapped control store.
        /// </summary>
        public ControlStore Store => _store;

        /// <summary>
        /// Number of microwords the far end can address.
        /// </summary>
        public int WordCount => ControlStore.WordCount;

        /// <summary>
        /// Count of distinct addresses written at least once.
        /// </summary>
        /// <remarks>
        /// Diagnostic. Counts ADDRESSES, not writes, so re-loading the same slot does not
        /// inflate it - which is exactly the confusion that let 284 unaddressed MIR loads
        /// look like a healthy control-store load.
        /// </remarks>
        public int WordsWritten
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _written.Length; i++)
                {
                    if (_written[i])
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        /// <summary>
        /// Write one 128-bit microword.
        /// </summary>
        /// <param name="address">
        /// Microword address.
        /// </param>
        /// <param name="hi">
        /// Bits 127-64.
        /// </param>
        /// <param name="lo">
        /// Bits 63-0.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="address"/> is outside the control store.
        /// </exception>
        public void WriteWord(int address, ulong hi, ulong lo)
        {
            if (address < 0 || address >= ControlStore.WordCount)
            {
                throw new ArgumentOutOfRangeException(nameof(address));
            }

            _store.WriteWord(address, hi, lo);
            _written[address] = true;
        }

        /// <summary>
        /// Read one microword back, if it has been written.
        /// </summary>
        /// <param name="address">
        /// Microword address.
        /// </param>
        /// <param name="hi">
        /// Receives bits 127-64, or zero when nothing has been written there.
        /// </param>
        /// <param name="lo">
        /// Receives bits 63-0, or zero when nothing has been written there.
        /// </param>
        /// <returns>
        /// True when the address holds a written microword; false for an out-of-range or
        /// never-written address.
        /// </returns>
        public bool TryReadWord(int address, out ulong hi, out ulong lo)
        {
            if (address < 0 || address >= ControlStore.WordCount || !_written[address])
            {
                hi = 0;
                lo = 0;
                return false;
            }

            hi = _store.Hi[address];
            lo = _store.Lo[address];
            return true;
        }
    }
}
