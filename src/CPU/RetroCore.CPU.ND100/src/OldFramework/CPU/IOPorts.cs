//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Memory;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; namespace RetroCore.CPU.ND100.OldFramework.CPU
{

    public class IOEventArgs : EventArgs
    {
        public IOEventArgs(ushort port, ushort value)
        {
            IOPort = port;
            IOValue = value;
            handled = false;
        }

        public ushort IOPort { get; internal set; }
        public ushort IOValue { get; set; }

        public bool handled { get; set; }
    }



    public class IOPorts
    {
        public event EventHandler<IOEventArgs> OnIOReadEvent;
        public event EventHandler<IOEventArgs> OnIOWriteEvent;
        public event EventHandler<IOEventArgs> OnIOIdentEvent; // Identify IO Device

        // Reference to CPU for breakpoint checking
        private CpuBase? _cpu;

        /// <summary>
        /// Set CPU reference for automatic IO breakpoint checking
        /// This should be called during CPU initialization
        /// </summary>
        /// <param name="cpu">CPU instance that owns this IOPorts</param>
        public void SetCpuReference(CpuBase cpu)
        {
            _cpu = cpu;
        }

        public ushort ReadIOPort(ushort port)
        {
            // Check for IO read breakpoints before processing
            // (The check asked the old break point manager and did nothing with the answer:)
            // Breakpoint hit - this should pause execution in the debugger
            // The actual pausing logic is handled by the machine/debugger layer
            // (This repository has no such manager. Break points on I/O come from the bus, which
            // tells the debugger about every I/O access that goes through it.)

            IOEventArgs args = new IOEventArgs(port, 0);
            OnIOReadEvent?.Invoke(this, args);

            ushort result = args.handled ? args.IOValue : (ushort)0;

            // Record IO read access for debugger streaming (zero overhead when disabled)
            if (_cpu != null)
            {
                _cpu.Bus.MemoryStreamer?.RecordMemoryAccess(port, result, MemoryAccessType.IORead);
            }

            return result;
        }

        public bool WriteIOPort(ushort port, ushort data)
        {
            // Check for IO write breakpoints before processing
            // (The check asked the old break point manager and did nothing with the answer:)
            // Breakpoint hit - this should pause execution in the debugger
            // The actual pausing logic is handled by the machine/debugger layer
            // (This repository has no such manager. Break points on I/O come from the bus, which
            // tells the debugger about every I/O access that goes through it.)

            IOEventArgs args = new IOEventArgs(port, data);
            OnIOWriteEvent?.Invoke(this, args);

            /* EVALUATE IF WRITEIO and WriteIO16 should move here??
			// Record IO write access for debugger streaming (zero overhead when disabled)
			if (_cpu != null)
			{
				_cpu.SystemBus.WriteIO(port, data);
				_cpu.SystemBus.MemoryStreamer?.RecordMemoryAccess(port, data, MemoryAccessType.IOWrite);
			}
			*/
            return args.handled;
        }


        /// <summary>
        /// Event handler specially made for ND-100 CPU to do IO to ask for the IDENTIY of the IO Device
        /// (Maybe it can be reused by other CPU's ?)
        /// </summary>
        /// <param name="port"></param>
        /// <returns>-1 if device not found, else the IDENT code</returns>
        public int IdentIOPort(ushort port)
        {
            IOEventArgs args = new IOEventArgs(port, 0);
            OnIOIdentEvent?.Invoke(this, args);

            if (args.handled)
            {
                return args.IOValue;
            }
            else
            {
                return -1;
            }

        }
    }
}
