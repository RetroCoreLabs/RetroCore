//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.ObjectModel;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{


    /// <summary>
    /// Implementation of Bus Master controller that communicates with the devices and the ND-100 CPU.
    /// OBSOLETE: Use ISystemBus with IOPortMapper16 instead. ND100Memory now implements ISystemBus directly.
    /// </summary>
    [Obsolete("Use ISystemBus.GetIODevices16() and IOPortMapper16 instead. ND100Memory implements ISystemBus directly.")]
    public class NDBusMaster
    {
        Collection<NDBusDeviceBase> _ndBusDevices = new Collection<NDBusDeviceBase>();

        public ushort interruptBits { get; internal set; }

        public bool RtcInterrupt { get; private set; }

        public event IOFailedEvent? OnIOFailedEvent;
        public event ReadWordByVirtualAddress? OnReadWordByVirtualAddress;
        public event WriteWordByVirtualAddress? OnWriteWordByVirtualAddress;

        /// <summary>
        /// Add a new device to the controller
        /// </summary>
        /// <param name="device"></param>
        /// <param name="deviceType"></param>
        public void AddIODevice(NDBusDeviceBase device, string deviceType = "")
        {
            if (device == null) return;

            device.DeviceType = deviceType; // Store this for later identification for Attach of disk images.
            device.Reset(); // Reset and clear the device registers

            device.OnReadWordByVirtualAddress += Device_OnReadWordByVirtualAddress;
            device.OnWriteWordByVirtualAddress += Device_OnWriteWordByVirtualAddress;


            string sDevInfo = $"Added NDBus Controller [{device.MemoryName}] at [{Numeric.Num2Str(device.NDBusAddressBase).Trim()}] ";

            if (device.InterruptLevel > 0)
            {
                sDevInfo += $" InterruptLevel [{device.InterruptLevel}]";
            }

            if (device.IdentCode > 0)
            {
                sDevInfo += $" IdentCode [{Numeric.Num2Str(device.IdentCode, trim: true)}]";
            }

            Logger.Dbg(sDevInfo);

            _ndBusDevices.Add(device);
        }



        #region Device Identification

        /// <summary>
        /// Find the first NDBus device that has an active interrupt on 'level'
        /// The IDENT() function should clear "InterruptActive" flag for the level, and hence clearing its interrupt flag
        /// </summary>
        /// <param name="level"></param>
        /// <returns>Ident Code, or 0 if not found</returns>
        public int IdentDevice(ushort level)
        {
            if ((level >= 10) && (level < 14))
            {
                foreach (var d in _ndBusDevices)
                {
                    if (d.InterruptBits.BIT(level))
                    {
                        ushort ident = d.IDENT(level);

                        if ((Logger.IsLogEnabled(Logger.LogLevel.Device)) && (d.EnableInterruptLogging))
                        {
                            Logger.Log($"[IDENT] Found device [{d.MemoryName}] with active interrupt on Lvl {level}, ident {Numeric.Num2Str(ident)}", Logger.LogLevel.Device);
                        }

                        return ident;
                    }
                }
            }

            Logger.Log($"[IDENT] Unable to find device with active interrupt on Lvl {level}", Logger.LogLevel.Device);
            return -1;
        }


        #endregion Device Identification

        /// <summary>
        /// Device writes to ND memory
        /// </summary>
        /// <param name="address"></param>
        /// <param name="data"></param>
        private void Device_OnWriteWordByVirtualAddress(uint address, ushort data)
        {
            if (OnWriteWordByVirtualAddress != null)
                OnWriteWordByVirtualAddress(address, data);
        }


        /// <summary>
        /// Device reads ND memory
        /// </summary>
        /// <param name="address"></param>
        /// <param name="data"></param>
        private void Device_OnReadWordByVirtualAddress(uint address, out int data)
        {
            data = -1;
            if (OnReadWordByVirtualAddress != null)
                OnReadWordByVirtualAddress(address, out data);
        }



        /// <summary>
        /// Clock all ND devices connected to the bus.
        /// Calls Clock() on each device and aggregates InterruptBits.
        /// </summary>
        /// <param name="ii">InterruptInfo to receive aggregated interrupt bits</param>
        public void Clock(InterruptInfo ii)
        {
            for (int i = 0; i < _ndBusDevices.Count; i++)
            {
                var device = _ndBusDevices[i];
                device.Clock();
                ii.interruptBits |= device.InterruptBits;
            }
        }

        /// <summary>
        /// When doing IOX, send message to correct device
        /// </summary>
        /// <param name="address"></param>
        /// <returns></returns>
        public NDBusDeviceBase FindBusDevice(int address)
        {

            foreach (var ndbusDevice in _ndBusDevices)
            {
                if (ndbusDevice.IsMappedAddress(address))
                {
                    return ndbusDevice;
                }
            }

            Logger.Log($"Unable to find BusDevice at address {Numeric.Num2Str(address)}", Logger.LogLevel.Device);

            return null;
        }


        /// <summary>
        /// Write to device IO port
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void Handle_IOWriteEvent(object sender, RetroCore.CPU.ND100.OldFramework.CPU.IOEventArgs e)
        {
            NDBusDeviceBase iodevice = FindBusDevice(e.IOPort);

            if (iodevice == null)
            {
                ExecuteIOFailedEvent(e.IOPort, "IOWriteEvent");
                e.handled = false;
                return;
            }

            int address = e.IOPort - iodevice.NDBusAddressBase; // Calculate offset
            iodevice.Write(address, e.IOValue);

            e.handled = true;
        }


        /// <summary>
        /// Read from device IO port
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void Handle_IOReadEvent(object sender, RetroCore.CPU.ND100.OldFramework.CPU.IOEventArgs e)
        {
            NDBusDeviceBase iodevice = FindBusDevice(e.IOPort);

            if (iodevice == null)
            {
                ExecuteIOFailedEvent(e.IOPort, "IOReadEvent");
                e.handled = false;
                return;
            }

            int address = e.IOPort - iodevice.NDBusAddressBase; // Calculate offset
            e.IOValue = (ushort)iodevice.Read(address);
            e.handled = true;
        }

        /// <summary>
        /// Identify IO device.
        /// Returns with handled=true if found (and ident in IOValue)
        /// Returns with handled=false if not found
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void Handle_IOIdentEvent(object sender, RetroCore.CPU.ND100.OldFramework.CPU.IOEventArgs e)
        {
            int deviceId = IdentDevice(e.IOPort);
            if (deviceId <= 0)
            {
                e.handled = false;
            }
            else
            {
                e.IOValue = (ushort)deviceId;
                e.handled = true;
            }
        }



        /// <summary>
        /// Read or write IO failed
        /// </summary>
        /// <param name="ioaddress"></param>
        /// <param name="source"></param>
        internal void ExecuteIOFailedEvent(uint ioaddress, string source = "")
        {
            if (OnIOFailedEvent != null)
                OnIOFailedEvent(source, ioaddress);
        }


        /// <summary>
        /// Number of devices on the bus.
        /// </summary>
        public int DeviceCount => _ndBusDevices.Count;

        /// <summary>
        /// Get a device by index for enumeration.
        /// </summary>
        public NDBusDeviceBase GetDevice(int index)
        {
            if (index < 0 || index >= _ndBusDevices.Count)
                return null;
            return _ndBusDevices[index];
        }

        /// <summary>
        /// Reset the controller and all the IO devices (MasterClear).
        /// Resets each device's registers and state but preserves the device collection.
        /// Hardware does not disappear on MasterClear — only registers get reset.
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < _ndBusDevices.Count; i++)
            {
                _ndBusDevices[i].Reset();
            }
            interruptBits = 0;
        }
    }
}
