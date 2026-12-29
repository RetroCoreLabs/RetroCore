//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus.Serial;
using RetroCore.Buses.NDBus.Telnet;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.OldFramework.Machine
{
    #region Enums

    /// <summary>
    /// How a character device is connected to the outside world.
    /// </summary>
    public enum ConnectionType
    {
        /// <summary>Local GUI display (Alt-F1/F2 switching)</summary>
        VirtualConsole,

        /// <summary>Accessible via TCP telnet server</summary>
        TcpServer,

        /// <summary>Outbound TCP connection</summary>
        TcpClient,

        /// <summary>Not connected to any transport</summary>
        Disconnected,

        /// <summary>
        /// Host serial port (stream devices: HDLC to a USB HDLC gateway). Added last so the older values keep their numbers.
        /// </summary>
        Serial
    }

    /// <summary>
    /// Direction of traced data.
    /// </summary>
    public enum TraceDirection
    {
        Send,
        Receive
    }

    #endregion

    #region Delegate Declarations

    public delegate void DeviceRegisteredHandler(int deviceId, string deviceName, ConnectionType type);
    public delegate void DeviceUnregisteredHandler(int deviceId);
    public delegate void DeviceConnectedHandler(int deviceId, string deviceName, string remoteEndpoint);
    public delegate void DeviceDisconnectedHandler(int deviceId, string deviceName);
    public delegate void TcpServerStartedHandler(int port, string serverName);
    public delegate void TcpServerStoppedHandler(int port, string serverName);
    public delegate void ConnectionTraceHandler(int deviceId, TraceDirection direction, byte[] data, int length);

    #endregion

    #region Data Transfer Objects

    /// <summary>
    /// Per-device connection statistics.
    /// </summary>
    public class ConnectionStats
    {
        public long BytesSent;
        public long BytesReceived;
        public string RemoteAddress;
        public DateTime ConnectedSince;
        public bool IsConnected;
    }

    /// <summary>
    /// Snapshot of a device's connection state for UI / console display.
    /// </summary>
    public class DeviceConnectionInfo
    {
        public int DeviceId;
        public string DeviceName;
        public ConnectionType ConnectionType;
        public bool IsConnected;
        public int TcpPort;
        public string RemoteEndpoint;
        public long BytesSent;
        public long BytesReceived;
        public TimeSpan ConnectedDuration;
        public bool TraceEnabled;
    }

    /// <summary>
    /// Snapshot of a TCP server's state for UI / console display.
    /// </summary>
    public class TcpServerInfo
    {
        public int Port;
        public string Name;
        public int ActiveConnections;
        public int MaxConnections;
        public int AssignedDeviceCount;
    }

    #endregion

    #region Internal Slot Types

    /// <summary>
    /// Internal: holds a TCP server instance and the device indices assigned to it.
    /// </summary>
    internal class TcpServerSlot
    {
        public int Port;
        public string Name;
        public string HelloMessage;
        public NetworkServer Server;
        public int[] AssignedDeviceIndices;
        public int AssignedCount;
        public int MaxConnections;

        /// <summary>Opened because a terminal was put on the port, not by name: closed again with its last terminal.</summary>
        public bool OpenedForTerminal;
    }

    /// <summary>
    /// Internal: holds a stream device and its connection configuration.
    /// </summary>
    internal class StreamDeviceSlot
    {
        public IStreamDevice Device;
        public IModem Modem;
        public ConnectionType ConnectionType;
        public int Port;
        public string Host;
        public bool TraceEnabled;
        public long BytesSent;
        public long BytesReceived;
        public DateTime ConnectedSince;
    }

    #endregion

    /// <summary>
    /// Centralized connection orchestrator for all character (terminal) and stream (HDLC) devices.
    /// Lives at Common/Machine level. Owned by MachineBase.
    ///
    /// Manages:
    /// - Virtual console terminals with Alt-F1/F2 switching
    /// - TCP telnet server terminals
    /// - HDLC stream device connections (server and client mode)
    /// - Connection statistics, live trace, force-disconnect
    ///
    /// Array-based internal storage for hot-path performance.
    /// </summary>
    public class ConnectionManager
    {
        const int MAX_DEVICES = 128;
        const int MAX_TCP_SERVERS = 64; // every terminal of an ND-100 can have a port of its own
        const int MAX_STREAM_DEVICES = 16;
        const int MAX_CONSOLE_SLOTS = 16;
        const int MAX_TCP_ASSIGNED = 64;

        #region Fields

        // Parallel arrays for registered character devices
        ICharacterDevice[] _devices;
        ConnectionType[] _deviceTypes;
        ConnectionStats[] _deviceStats;
        bool[] _traceEnabled;
        int[] _deviceTcpPorts;
        // Set by DisconnectDevice (UI / debugger thread); PollNetwork closes the TCP client.
        // Elements are written and read with Volatile.Write / Volatile.Read across the threads.
        bool[] _disconnectRequested;
        int _deviceCount;

        // TCP servers
        TcpServerSlot[] _tcpServers;
        int _tcpServerCount;

        // Stream devices (HDLC)
        StreamDeviceSlot[] _streamDevices;
        int _streamDeviceCount;

        // Console switching
        int[] _consoleSlots;
        int _consoleSlotCount;
        int _activeConsoleIndex;

        // Ctrl-E break on the operator console published on TCP (see ConsoleBreakLine). -1 = none.
        int _consoleBreakDeviceIndex = -1;
        ConsoleBreakLine? _consoleBreak;

        // Network polling throttle
        int _networkTickCounter;
        const int TICKS_PR_NETWORK_CHECK = 200000;

        #endregion

        #region Events

        public event DeviceRegisteredHandler OnDeviceRegistered;
        public event DeviceUnregisteredHandler OnDeviceUnregistered;
        public event DeviceConnectedHandler OnDeviceConnected;
        public event DeviceDisconnectedHandler OnDeviceDisconnected;
        public event TcpServerStartedHandler OnTcpServerStarted;
        public event TcpServerStoppedHandler OnTcpServerStopped;
        public event ConnectionTraceHandler OnConnectionTrace;

        /// <summary>
        /// Fires for the currently active virtual console only. UI subscribes to this.
        /// </summary>
        public event CharacterOutputHandler OnActiveConsoleOutput;

        #endregion

        #region Constructor

        public ConnectionManager()
        {
            _devices = new ICharacterDevice[MAX_DEVICES];
            _deviceTypes = new ConnectionType[MAX_DEVICES];
            _deviceStats = new ConnectionStats[MAX_DEVICES];
            _traceEnabled = new bool[MAX_DEVICES];
            _deviceTcpPorts = new int[MAX_DEVICES];
            _disconnectRequested = new bool[MAX_DEVICES];
            _deviceCount = 0;

            _tcpServers = new TcpServerSlot[MAX_TCP_SERVERS];
            _tcpServerCount = 0;

            _streamDevices = new StreamDeviceSlot[MAX_STREAM_DEVICES];
            _streamDeviceCount = 0;

            _consoleSlots = new int[MAX_CONSOLE_SLOTS];
            _consoleSlotCount = 0;
            _activeConsoleIndex = 0;
        }

        #endregion

        #region Device Registration

        /// <summary>
        /// Register a character device as a virtual console terminal.
        /// </summary>
        public bool RegisterConsoleDevice(ICharacterDevice device)
        {
            // A machine that is reconfigured ("cpu config") builds new devices and registers
            // its new console terminal here again, while this manager lives on. The new
            // console has the SAME device id as the one it replaces. Adding it as a second
            // entry left the old, dead object in the earlier slot, and every lookup by device
            // id found that one first: bytes from a TCP client on "tcp console" went to a
            // terminal that was no longer on the bus, and the disconnect was booked on the
            // wrong slot so the next client got "Server full". MEASURED 12-OCT-2026. The new
            // console takes the old one's slot, with its statistics and its TCP port.
            for (int i = 0; i < _deviceCount; i++)
            {
                if (_deviceTypes[i] != ConnectionType.VirtualConsole || _devices[i] == null
                    || _devices[i].DeviceId != device.DeviceId)
                {
                    continue;
                }
                if (!ReferenceEquals(_devices[i], device))
                {
                    _devices[i].OnCharacterOutput -= HandleCharacterOutput;
                    _devices[i] = device;
                    device.OnCharacterOutput += HandleCharacterOutput;
                    device.SetCarrierState(true);
                    Logger.Log($"[ConnMgr] Console device {device.DeviceName} (id={device.DeviceId}) replaces the one registered before", Logger.LogLevel.Device);
                }
                return true;
            }

            if (_deviceCount >= MAX_DEVICES) return false;
            if (_consoleSlotCount >= MAX_CONSOLE_SLOTS) return false;

            int idx = _deviceCount;
            _devices[idx] = device;
            _deviceTypes[idx] = ConnectionType.VirtualConsole;
            _deviceStats[idx] = new ConnectionStats
            {
                IsConnected = true,
                ConnectedSince = DateTime.Now
            };
            _traceEnabled[idx] = false;
            _deviceTcpPorts[idx] = 0;

            _consoleSlots[_consoleSlotCount] = idx;
            _consoleSlotCount++;
            _deviceCount++;

            // Subscribe to device output
            device.OnCharacterOutput += HandleCharacterOutput;

            // Console devices are always "connected"
            device.SetCarrierState(true);

            Logger.Log($"[ConnMgr] Registered console device: {device.DeviceName} (id={device.DeviceId})", Logger.LogLevel.Device);

            OnDeviceRegistered?.Invoke(device.DeviceId, device.DeviceName, ConnectionType.VirtualConsole);

            return true;
        }

        /// <summary>
        /// Register a character device as a TCP server terminal on the specified port.
        /// The TCP server for that port must be started first via StartTcpServer().
        /// </summary>
        public bool RegisterTcpDevice(ICharacterDevice device, int tcpPort)
        {
            int existing = FindDeviceSlot(device);
            if (existing >= 0 && _deviceTcpPorts[existing] == tcpPort && tcpPort > 0) return true;
            if (existing < 0 && _deviceCount >= MAX_DEVICES) return false;

            // Find the TCP server for this port
            TcpServerSlot serverSlot = null;
            for (int i = 0; i < _tcpServerCount; i++)
            {
                if (_tcpServers[i].Port == tcpPort)
                {
                    serverSlot = _tcpServers[i];
                    break;
                }
            }

            if (serverSlot == null)
            {
                Logger.Log($"[ConnMgr] No TCP server on port {tcpPort}. Start server first.", Logger.LogLevel.Error);
                return false;
            }

            if (serverSlot.AssignedCount >= serverSlot.AssignedDeviceIndices.Length)
            {
                Logger.Log($"[ConnMgr] TCP server on port {tcpPort} is full ({serverSlot.AssignedCount} devices).", Logger.LogLevel.Error);
                return false;
            }

            // The device may ALREADY be registered - the built-in console terminal is
            // registered as a VirtualConsole when the machine is built, and can then be
            // put on a TCP port as well so it can be driven headlessly. Give it the extra
            // TCP role in its EXISTING slot instead of adding a second entry for the same
            // object: a duplicate entry makes every lookup-by-device-id ambiguous (they all
            // return the first match), so connect/disconnect bookkeeping lands on the wrong
            // slot and the port reports "Server full" on the second connection.
            if (existing >= 0)
            {
                ReleaseTcpPort(device); // one port at a time: the old one, if any, lets go of it first
                _deviceTcpPorts[existing] = tcpPort;

                // Not currently taken by a TCP client - the carrier stays as it was, because
                // a console device is legitimately "connected" for its local role.
                if (_deviceStats[existing] != null)
                    _deviceStats[existing].IsConnected = false;

                serverSlot.AssignedDeviceIndices[serverSlot.AssignedCount] = existing;
                serverSlot.AssignedCount++;

                Logger.Log($"[ConnMgr] Existing device {device.DeviceName} (id={device.DeviceId}) also served on TCP port {tcpPort}", Logger.LogLevel.Device);
                return true;
            }

            int idx = _deviceCount;
            _devices[idx] = device;
            _deviceTypes[idx] = ConnectionType.TcpServer;
            _deviceStats[idx] = new ConnectionStats();
            _traceEnabled[idx] = false;
            _deviceTcpPorts[idx] = tcpPort;

            serverSlot.AssignedDeviceIndices[serverSlot.AssignedCount] = idx;
            serverSlot.AssignedCount++;
            _deviceCount++;

            // Subscribe to device output
            device.OnCharacterOutput += HandleCharacterOutput;

            // TCP devices start without carrier (no client connected yet)
            device.SetCarrierState(false);

            Logger.Log($"[ConnMgr] Registered TCP device: {device.DeviceName} (id={device.DeviceId}) on port {tcpPort}", Logger.LogLevel.Device);

            OnDeviceRegistered?.Invoke(device.DeviceId, device.DeviceName, ConnectionType.TcpServer);

            return true;
        }

        /// <summary>
        /// Takes a terminal off its TCP port: hangs up its client and frees the port when no other
        /// terminal is on it and nobody started its server by name. Call it on the machine's thread.
        /// </summary>
        /// <param name="device">The terminal.</param>
        /// <returns>True when the terminal was on a port.</returns>
        public bool ReleaseTcpPort(ICharacterDevice device)
        {
            int idx = FindDeviceSlot(device);
            if (idx < 0 || _deviceTcpPorts[idx] == 0) return false;

            int port = _deviceTcpPorts[idx];
            for (int i = 0; i < _tcpServerCount; i++)
            {
                TcpServerSlot slot = _tcpServers[i];
                if (slot.Port != port) continue;

                // Raises OnDisConnected, so HandleTcpDisconnected does the bookkeeping.
                if (_deviceStats[idx].IsConnected) slot.Server.DisconnectByRef(device.DeviceId);

                for (int d = 0; d < slot.AssignedCount; d++)
                {
                    if (slot.AssignedDeviceIndices[d] != idx) continue;
                    slot.AssignedCount--;
                    Array.Copy(slot.AssignedDeviceIndices, d + 1, slot.AssignedDeviceIndices, d, slot.AssignedCount - d);
                    break;
                }

                if (slot.AssignedCount == 0 && slot.OpenedForTerminal) StopTcpServer(port);
                break;
            }

            _deviceTcpPorts[idx] = 0;
            // A console terminal is connected to the screen again, as when it was registered.
            _deviceStats[idx].IsConnected = _deviceTypes[idx] == ConnectionType.VirtualConsole;
            return true;
        }

        /// <summary>
        /// Forgets the lines of every card that was added after the console terminal. For a machine
        /// whose CPU is built again: its cards are gone, and a caller must not reach one of them.
        /// </summary>
        public void ForgetAddedCards()
        {
            for (int i = _deviceCount - 1; i > 0; i--)
            {
                ICharacterDevice device = _devices[i];
                ReleaseTcpPort(device);
                device.OnCharacterOutput -= HandleCharacterOutput;
                _devices[i] = null;
                OnDeviceUnregistered?.Invoke(device.DeviceId);
            }
            if (_deviceCount > 1) _deviceCount = 1;
            if (_consoleSlotCount > 1) _consoleSlotCount = 1;
            _activeConsoleIndex = 0;

            CloseStreamDevices();
        }

        /// <summary>
        /// Register a stream device as a TCP server (listen mode).
        /// Creates and attaches a TelnetModem in server mode.
        /// </summary>
        public bool RegisterStreamServer(IStreamDevice device, int port)
        {
            if (_streamDeviceCount >= MAX_STREAM_DEVICES) return false;

            IModem modem = new TelnetModem();
            modem.StartModem(true, "", port);
            device.AttachModem(modem);

            int slotIndex = _streamDeviceCount;
            _streamDevices[slotIndex] = new StreamDeviceSlot
            {
                Device = device,
                Modem = modem,
                ConnectionType = ConnectionType.TcpServer,
                Port = port,
                Host = "",
                ConnectedSince = DateTime.Now
            };
            _streamDeviceCount++;

            // Wire modem events for trace and stats
            WireStreamModemEvents(slotIndex, modem);

            Logger.Log($"[ConnMgr] Registered stream server: {device.DeviceName} (id={device.DeviceId}) listening on port {port}", Logger.LogLevel.Device);

            return true;
        }

        /// <summary>
        /// Register a stream device as a TCP client (connect mode).
        /// Creates and attaches a TelnetModem in client mode.
        /// </summary>
        public bool RegisterStreamClient(IStreamDevice device, string host, int port)
        {
            if (_streamDeviceCount >= MAX_STREAM_DEVICES) return false;

            IModem modem = new TelnetModem();
            modem.StartModem(false, host, port);
            device.AttachModem(modem);

            int slotIndex = _streamDeviceCount;
            _streamDevices[slotIndex] = new StreamDeviceSlot
            {
                Device = device,
                Modem = modem,
                ConnectionType = ConnectionType.TcpClient,
                Port = port,
                Host = host,
                ConnectedSince = DateTime.Now
            };
            _streamDeviceCount++;

            // Wire modem events for trace and stats
            WireStreamModemEvents(slotIndex, modem);

            Logger.Log($"[ConnMgr] Registered stream client: {device.DeviceName} (id={device.DeviceId}) connecting to {host}:{port}", Logger.LogLevel.Device);

            return true;
        }

        /// <summary>
        /// Register a stream device on a host serial port (COMn / /dev/tty*).
        /// Creates a <see cref="SerialModem"/>, opens the port (8N1, no flow control, DTR and RTS
        /// raised) and attaches it. The bytes the device sends go out unchanged.
        /// </summary>
        /// <returns>
        /// False when there is no free slot or the port could not be opened (logged).
        /// </returns>
        public bool RegisterStreamSerial(IStreamDevice device, string portName, int baudRate)
        {
            if (_streamDeviceCount >= MAX_STREAM_DEVICES) return false;

            SerialModem modem = new SerialModem(portName, baudRate);
            return RegisterStreamSerial(device, modem);
        }

        /// <summary>
        /// Register a stream device on an already built <see cref="SerialModem"/> (the tests pass
        /// one over a fake port). Opens the modem and attaches it.
        /// </summary>
        /// <returns>
        /// False when there is no free slot or the port could not be opened (logged).
        /// </returns>
        public bool RegisterStreamSerial(IStreamDevice device, SerialModem modem)
        {
            if (_streamDeviceCount >= MAX_STREAM_DEVICES) return false;

            // Attach BEFORE opening: the port comes up at once and raises DSR, carrier and
            // "connected" (which the HDLC controller turns into ready-for-sending). The device
            // must already be listening, or it would never see the line come up.
            device.AttachModem(modem);
            if (!modem.Open())
            {
                Logger.Log($"[ConnMgr] Could not open serial port {modem.PortName} for {device.DeviceName}", Logger.LogLevel.Error);
                device.DetachModem();
                modem.Dispose();
                return false;
            }

            int slotIndex = _streamDeviceCount;
            _streamDevices[slotIndex] = new StreamDeviceSlot
            {
                Device = device,
                Modem = modem,
                ConnectionType = ConnectionType.Serial,
                Port = modem.BaudRate,     // for Serial the "port" field holds the line speed
                Host = modem.PortName,     // and the "host" field holds the port name
                ConnectedSince = DateTime.Now
            };
            _streamDeviceCount++;

            // Wire modem events for trace and stats
            WireStreamModemEvents(slotIndex, modem);

            Logger.Log($"[ConnMgr] Registered stream serial: {device.DeviceName} (id={device.DeviceId}) on {modem.PortName} at {modem.BaudRate}", Logger.LogLevel.Device);

            return true;
        }

        #endregion

        #region TCP Server Lifecycle

        /// <summary>
        /// Start a TCP telnet server on the specified port.
        /// Must be called before RegisterTcpDevice() for that port.
        /// </summary>
        public bool StartTcpServer(int port, string name = "", string helloMessage = "", int maxConnections = 10)
        {
            // Check if port is already in use
            for (int i = 0; i < _tcpServerCount; i++)
            {
                if (_tcpServers[i].Port == port)
                {
                    if (_tcpServers[i].OpenedForTerminal)
                    {
                        // Opened for a terminal before: now it has a name and stays open.
                        _tcpServers[i].OpenedForTerminal = false;
                        if (!string.IsNullOrEmpty(name)) _tcpServers[i].Name = name;
                        if (!string.IsNullOrEmpty(helloMessage)) _tcpServers[i].Server.SetHelloMessage(helloMessage);
                        return true;
                    }
                    Logger.Log($"[ConnMgr] TCP server already running on port {port}", Logger.LogLevel.Error);
                    return false;
                }
            }

            if (_tcpServerCount >= MAX_TCP_SERVERS) return false;

            NetworkServer server = new NetworkServer();
            if (!server.StartServer("", port, maxConnections))
            {
                Logger.Log($"[ConnMgr] TCP port {port} could not be opened", Logger.LogLevel.Error);
                return false;
            }

            if (!string.IsNullOrEmpty(helloMessage))
                server.SetHelloMessage(helloMessage);

            // Wire up events
            server.OnConnected += (ci) => HandleTcpConnected(port, ci);
            server.OnDisConnected += (ci) => HandleTcpDisconnected(port, ci);
            server.OnReceivedString += (ci, data) => HandleTcpReceived(port, ci, data);

            TcpServerSlot slot = new TcpServerSlot
            {
                Port = port,
                Name = string.IsNullOrEmpty(name) ? $"TCP:{port}" : name,
                HelloMessage = helloMessage,
                Server = server,
                AssignedDeviceIndices = new int[MAX_TCP_ASSIGNED],
                AssignedCount = 0,
                MaxConnections = maxConnections
            };

            _tcpServers[_tcpServerCount] = slot;
            _tcpServerCount++;

            Logger.Log($"[ConnMgr] Started TCP server on port {port}: {slot.Name}", Logger.LogLevel.Device);

            OnTcpServerStarted?.Invoke(port, slot.Name);

            return true;
        }

        /// <summary>
        /// Makes sure a port is served, for a terminal that is about to be put on it. A port opened
        /// here is closed again when its last terminal leaves it.
        /// </summary>
        /// <param name="port">The TCP port.</param>
        /// <returns>False when the port could not be opened.</returns>
        public bool OpenTerminalPort(int port)
        {
            for (int i = 0; i < _tcpServerCount; i++)
            {
                if (_tcpServers[i].Port == port) return true;
            }

            if (!StartTcpServer(port)) return false;
            _tcpServers[_tcpServerCount - 1].OpenedForTerminal = true;
            return true;
        }

        /// <summary>
        /// Stop a TCP telnet server on the specified port.
        /// Disconnects all clients and unassigns devices.
        /// </summary>
        public bool StopTcpServer(int port)
        {
            for (int i = 0; i < _tcpServerCount; i++)
            {
                if (_tcpServers[i].Port == port)
                {
                    string name = _tcpServers[i].Name;
                    _tcpServers[i].Server.StopServer();

                    // Disconnect all devices on this server
                    for (int d = 0; d < _tcpServers[i].AssignedCount; d++)
                    {
                        int devIdx = _tcpServers[i].AssignedDeviceIndices[d];
                        if (_devices[devIdx] != null)
                        {
                            _devices[devIdx].SetCarrierState(false);
                            _deviceStats[devIdx].IsConnected = false;
                            _deviceTcpPorts[devIdx] = 0;
                        }
                    }

                    // Remove slot by shifting
                    for (int j = i; j < _tcpServerCount - 1; j++)
                    {
                        _tcpServers[j] = _tcpServers[j + 1];
                    }
                    _tcpServers[_tcpServerCount - 1] = null;
                    _tcpServerCount--;

                    Logger.Log($"[ConnMgr] Stopped TCP server on port {port}: {name}", Logger.LogLevel.Device);

                    OnTcpServerStopped?.Invoke(port, name);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Hangs up every line and closes every port: the TCP servers, and the modems of the HDLC and
        /// sync modem cards. For when the machine is put away; it must not be running.
        /// </summary>
        public void CloseAll()
        {
            while (_tcpServerCount > 0)
            {
                StopTcpServer(_tcpServers[_tcpServerCount - 1].Port);
            }

            CloseStreamDevices();
        }

        private void CloseStreamDevices()
        {
            for (int i = 0; i < _streamDeviceCount; i++)
            {
                _streamDevices[i].Device.DetachModem();
                _streamDevices[i].Modem.Dispose();
                _streamDevices[i] = null;
            }
            _streamDeviceCount = 0;
        }

        #endregion

        #region Console Switching

        /// <summary>
        /// Switch the active virtual console display.
        /// </summary>
        /// <param name="consoleIndex">Index into the console slots (0-based)</param>
        public bool SwitchConsole(int consoleIndex)
        {
            if (consoleIndex < 0 || consoleIndex >= _consoleSlotCount) return false;
            _activeConsoleIndex = consoleIndex;

            int devIdx = _consoleSlots[_activeConsoleIndex];
            Logger.Log($"[ConnMgr] Switched to console {consoleIndex}: {_devices[devIdx]?.DeviceName}", Logger.LogLevel.Device);
            return true;
        }

        /// <summary>
        /// Currently active console index.
        /// </summary>
        public int ActiveConsoleIndex => _activeConsoleIndex;

        /// <summary>
        /// Number of registered virtual console slots.
        /// </summary>
        public int ConsoleSlotCount => _consoleSlotCount;

        /// <summary>
        /// Send a character key to the active console.
        /// </summary>
        public void SendKeyToActiveConsole(char key)
        {
            if (_consoleSlotCount == 0) return;
            int devIdx = _consoleSlots[_activeConsoleIndex];
            _devices[devIdx]?.ReceiveInput(key.ToString());

            if (_deviceStats[devIdx] != null)
                _deviceStats[devIdx].BytesReceived++;

            if (_traceEnabled[devIdx])
            {
                byte[] traceData = new byte[] { (byte)key };
                OnConnectionTrace?.Invoke(_devices[devIdx].DeviceId, TraceDirection.Receive, traceData, 1);
            }
        }

        /// <summary>
        /// Send a keycode press/release to the active console.
        /// </summary>
        public void SendKeyToActiveConsole(int keycode, bool keyDown)
        {
            if (_consoleSlotCount == 0) return;
            int devIdx = _consoleSlots[_activeConsoleIndex];
            _devices[devIdx]?.ReceiveKeyPress(keycode, keyDown);

            if (keyDown && _deviceStats[devIdx] != null)
                _deviceStats[devIdx].BytesReceived++;
        }

        #endregion

        #region Connection Inspection

        /// <summary>
        /// Get a snapshot of all registered connections (character devices + stream devices).
        /// </summary>
        public DeviceConnectionInfo[] GetAllConnections()
        {
            int totalCount = _deviceCount + _streamDeviceCount;
            DeviceConnectionInfo[] result = new DeviceConnectionInfo[totalCount];

            for (int i = 0; i < _deviceCount; i++)
            {
                result[i] = BuildConnectionInfo(i);
            }

            for (int i = 0; i < _streamDeviceCount; i++)
            {
                result[_deviceCount + i] = BuildStreamConnectionInfo(i);
            }

            return result;
        }

        /// <summary>
        /// Get connection info for a specific device by its device ID.
        /// Searches both character devices and stream devices.
        /// </summary>
        public DeviceConnectionInfo GetConnection(int deviceId)
        {
            int idx = FindDeviceIndex(deviceId);
            if (idx >= 0) return BuildConnectionInfo(idx);

            int streamIdx = FindStreamDeviceIndex(deviceId);
            if (streamIdx >= 0) return BuildStreamConnectionInfo(streamIdx);

            return null;
        }

        /// <summary>
        /// Get statistics for a specific device.
        /// </summary>
        public ConnectionStats GetStats(int deviceId)
        {
            int idx = FindDeviceIndex(deviceId);
            if (idx < 0) return null;
            return _deviceStats[idx];
        }

        /// <summary>
        /// Force-disconnect a device.
        /// </summary>
        public bool DisconnectDevice(int deviceId)
        {
            int idx = FindDeviceIndex(deviceId);
            if (idx < 0) return false;

            // A TCP terminal: close the client's socket too. Before 2026-12-09 only the line was
            // marked free, so the client stayed connected and its typing still reached the line.
            // This is called from the UI and debugger threads, and the TCP server's connection
            // list belongs to the network thread, so the close is queued for PollNetwork.
            if (_deviceTcpPorts[idx] != 0 && _deviceStats[idx].IsConnected)
            {
                System.Threading.Volatile.Write(ref _disconnectRequested[idx], true);
                Logger.Log($"[ConnMgr] Force-disconnect queued: {_devices[idx].DeviceName}", Logger.LogLevel.Device);
                return true;
            }

            _devices[idx].SetCarrierState(false);
            _deviceStats[idx].IsConnected = false;

            Logger.Log($"[ConnMgr] Force-disconnected device: {_devices[idx].DeviceName}", Logger.LogLevel.Device);

            OnDeviceDisconnected?.Invoke(deviceId, _devices[idx].DeviceName);
            return true;
        }

        /// <summary>
        /// Enable live trace on a device (character or stream).
        /// </summary>
        public bool EnableTrace(int deviceId)
        {
            int idx = FindDeviceIndex(deviceId);
            if (idx >= 0) { _traceEnabled[idx] = true; return true; }

            int streamIdx = FindStreamDeviceIndex(deviceId);
            if (streamIdx >= 0) { _streamDevices[streamIdx].TraceEnabled = true; return true; }

            return false;
        }

        /// <summary>
        /// Disable live trace on a device (character or stream).
        /// </summary>
        public bool DisableTrace(int deviceId)
        {
            int idx = FindDeviceIndex(deviceId);
            if (idx >= 0) { _traceEnabled[idx] = false; return true; }

            int streamIdx = FindStreamDeviceIndex(deviceId);
            if (streamIdx >= 0) { _streamDevices[streamIdx].TraceEnabled = false; return true; }

            return false;
        }

        /// <summary>
        /// Check if trace is enabled on a device (character or stream).
        /// </summary>
        public bool IsTraceEnabled(int deviceId)
        {
            int idx = FindDeviceIndex(deviceId);
            if (idx >= 0) return _traceEnabled[idx];

            int streamIdx = FindStreamDeviceIndex(deviceId);
            if (streamIdx >= 0) return _streamDevices[streamIdx].TraceEnabled;

            return false;
        }

        /// <summary>
        /// Get all TCP server information.
        /// </summary>
        public TcpServerInfo[] GetTcpServers()
        {
            TcpServerInfo[] result = new TcpServerInfo[_tcpServerCount];
            for (int i = 0; i < _tcpServerCount; i++)
            {
                TcpServerSlot slot = _tcpServers[i];
                result[i] = new TcpServerInfo
                {
                    Port = slot.Port,
                    Name = slot.Name,
                    ActiveConnections = slot.Server.ClientCount(),
                    MaxConnections = slot.MaxConnections,
                    AssignedDeviceCount = slot.AssignedCount
                };
            }
            return result;
        }

        /// <summary>
        /// Get total registered device count.
        /// </summary>
        public int DeviceCount => _deviceCount;

        /// <summary>
        /// Get total registered stream device count.
        /// </summary>
        public int StreamDeviceCount => _streamDeviceCount;

        #endregion

        #region Clock

        /// <summary>
        /// Called every CPU tick. Internal counter limits actual network I/O polling.
        /// </summary>
        public void Clock()
        {
            _networkTickCounter++;
            if (_networkTickCounter < TICKS_PR_NETWORK_CHECK) return;
            _networkTickCounter = 0;
            PollNetwork();
        }

        /// <summary>
        /// Service every TCP server once now (accept, send, receive). The CPU clock does this every
        /// TICKS_PR_NETWORK_CHECK ticks; the Ctrl-E command console calls it while the CPU is stopped.
        /// </summary>
        public void PollNetwork()
        {
            // Tick all TCP servers
            for (int i = 0; i < _tcpServerCount; i++)
            {
                _tcpServers[i].Server.ClockTick();
            }

            ServeDisconnectRequests();
        }

        /// <summary>
        /// Close the TCP client of every line DisconnectDevice asked to close. Runs on the same
        /// thread as the TCP servers' ClockTick, which owns their connection lists; DisconnectDevice
        /// is called from the UI and debugger threads, so it only sets the request.
        /// </summary>
        private void ServeDisconnectRequests()
        {
            for (int s = 0; s < _tcpServerCount; s++)
            {
                TcpServerSlot slot = _tcpServers[s];
                for (int d = 0; d < slot.AssignedCount; d++)
                {
                    int devIdx = slot.AssignedDeviceIndices[d];
                    ICharacterDevice dev = _devices[devIdx];
                    if (dev == null || _deviceStats[devIdx] == null || !_deviceStats[devIdx].IsConnected)
                        continue;

                    if (System.Threading.Volatile.Read(ref _disconnectRequested[devIdx]))
                    {
                        System.Threading.Volatile.Write(ref _disconnectRequested[devIdx], false);
                        // Raises OnDisConnected, so HandleTcpDisconnected does the bookkeeping.
                        slot.Server.DisconnectByRef(dev.DeviceId);
                    }
                }
            }
        }

        #endregion

        #region Private Helpers

        private int FindDeviceIndex(int deviceId)
        {
            for (int i = 0; i < _deviceCount; i++)
            {
                if (_devices[i] != null && _devices[i].DeviceId == deviceId)
                    return i;
            }
            return -1;
        }

        private DeviceConnectionInfo BuildConnectionInfo(int idx)
        {
            ICharacterDevice dev = _devices[idx];
            ConnectionStats stats = _deviceStats[idx];

            TimeSpan duration = TimeSpan.Zero;
            if (stats != null && stats.IsConnected && stats.ConnectedSince != default)
                duration = DateTime.Now - stats.ConnectedSince;

            return new DeviceConnectionInfo
            {
                DeviceId = dev?.DeviceId ?? 0,
                DeviceName = dev?.DeviceName ?? "",
                ConnectionType = _deviceTypes[idx],
                IsConnected = stats?.IsConnected ?? false,
                TcpPort = _deviceTcpPorts[idx],
                RemoteEndpoint = stats?.RemoteAddress,
                BytesSent = stats?.BytesSent ?? 0,
                BytesReceived = stats?.BytesReceived ?? 0,
                ConnectedDuration = duration,
                TraceEnabled = _traceEnabled[idx]
            };
        }

        /// <summary>
        /// Handle output from any character device and route to appropriate transport.
        /// </summary>
        private void HandleCharacterOutput(int deviceId, char outputChar)
        {
            int idx = FindDeviceIndex(deviceId);
            if (idx < 0) return;

            if (_deviceStats[idx] != null)
                _deviceStats[idx].BytesSent++;

            switch (_deviceTypes[idx])
            {
                case ConnectionType.VirtualConsole:
                    // Only fire if this is the active console
                    if (IsActiveConsole(idx))
                    {
                        OnActiveConsoleOutput?.Invoke(deviceId, outputChar);
                    }

                    // A console terminal can ALSO be published on a TCP port (see
                    // RegisterTcpDevice). Then it has two audiences at once: the local
                    // screen/log and the telnet client. Send to both, so putting the console
                    // on telnet never costs you the local boot log.
                    if (_deviceTcpPorts[idx] > 0)
                    {
                        RouteToTcpServer(idx, outputChar);
                    }
                    break;

                case ConnectionType.TcpServer:
                    // Route to the TCP server
                    RouteToTcpServer(idx, outputChar);
                    break;
            }

            // Trace
            if (_traceEnabled[idx])
            {
                byte[] traceData = new byte[] { (byte)outputChar };
                OnConnectionTrace?.Invoke(deviceId, TraceDirection.Send, traceData, 1);
            }
        }

        /// <summary>
        /// Give a device registered on a TCP port the Ctrl-E break of the RetroCore window: the byte 05
        /// from its TCP client opens the RetroCore command console on that connection. Calling it again
        /// for the same device returns the same line.
        /// </summary>
        /// <param name="device">
        /// The operator console device, already registered with <see cref="RegisterTcpDevice"/>.
        /// </param>
        /// <returns>
        /// The break line, or null when the device is not registered.
        /// </returns>
        public ConsoleBreakLine? EnableConsoleBreak(ICharacterDevice device)
        {
            int idx = FindDeviceSlot(device);
            if (idx < 0) return null;
            if (idx == _consoleBreakDeviceIndex && _consoleBreak != null) return _consoleBreak;

            _consoleBreakDeviceIndex = idx;
            _consoleBreak = new ConsoleBreakLine(text => SendToTcpClient(idx, text));
            return _consoleBreak;
        }

        /// <summary>
        /// The Ctrl-E break line of the TCP operator console, or null when none is set up.
        /// </summary>
        public ConsoleBreakLine? ConsoleBreak => _consoleBreak;

        private void SendToTcpClient(int deviceIndex, string text)
        {
            for (int i = 0; i < text.Length; i++)
                RouteToTcpServer(deviceIndex, text[i]);
        }

        private bool IsActiveConsole(int deviceIndex)
        {
            if (_consoleSlotCount == 0) return false;
            return _consoleSlots[_activeConsoleIndex] == deviceIndex;
        }

        private void RouteToTcpServer(int deviceIndex, char outputChar)
        {
            int port = _deviceTcpPorts[deviceIndex];
            for (int i = 0; i < _tcpServerCount; i++)
            {
                if (_tcpServers[i].Port == port)
                {
                    int deviceId = _devices[deviceIndex].DeviceId;
                    _tcpServers[i].Server.SendData(deviceId, outputChar);
                    return;
                }
            }
        }

        /// <summary>
        /// Find the next unallocated TCP device for the given port.
        /// </summary>
        private int FindNextFreeTcpDevice(int port)
        {
            for (int i = 0; i < _tcpServerCount; i++)
            {
                if (_tcpServers[i].Port != port) continue;

                TcpServerSlot slot = _tcpServers[i];
                for (int d = 0; d < slot.AssignedCount; d++)
                {
                    int devIdx = slot.AssignedDeviceIndices[d];

                    // Free means "no TCP client on this slot", which is the stats flag that
                    // HandleTcpConnected/HandleTcpDisconnected maintain - NOT the device's
                    // carrier. A console terminal published on TCP keeps its carrier raised
                    // for its local role, so the carrier would make it look permanently busy.
                    if (_devices[devIdx] != null
                        && _deviceStats[devIdx] != null
                        && !_deviceStats[devIdx].IsConnected)
                    {
                        return devIdx;
                    }
                }
            }
            return -1;
        }

        /// <summary>
        /// Handle a new TCP client connecting to a server.
        /// </summary>
        private void HandleTcpConnected(int port, ConnectInfo ci)
        {
            int devIdx = FindNextFreeTcpDevice(port);
            if (devIdx < 0)
            {
                Logger.Log($"[ConnMgr] No free terminal for TCP connection on port {port}", Logger.LogLevel.Warning);
                ci.Handled = true;
                ci.DeviceIDReference = -1;
                return;
            }

            ICharacterDevice dev = _devices[devIdx];
            dev.SetCarrierState(true);

            _deviceStats[devIdx].IsConnected = true;
            _deviceStats[devIdx].ConnectedSince = DateTime.Now;
            _deviceStats[devIdx].BytesSent = 0;
            _deviceStats[devIdx].BytesReceived = 0;

            ci.Handled = true;
            ci.DeviceIDReference = dev.DeviceId;
            ci.DeviceInfo = dev.DeviceName;

            Logger.Log($"[ConnMgr] TCP client connected on port {port} -> {dev.DeviceName}", Logger.LogLevel.Device);

            OnDeviceConnected?.Invoke(dev.DeviceId, dev.DeviceName, $"TCP:{port}");
        }

        /// <summary>
        /// Handle a TCP client disconnecting.
        /// </summary>
        private void HandleTcpDisconnected(int port, ConnectInfo ci)
        {
            int devIdx = FindDeviceIndexByDeviceId(ci.DeviceIDReference);
            if (devIdx < 0) return;

            ICharacterDevice dev = _devices[devIdx];

            // A console terminal published on TCP still has its local role when the telnet
            // client goes away, so do not drop its carrier - only a pure TCP terminal is
            // really "unplugged" by a disconnect.
            if (_deviceTypes[devIdx] != ConnectionType.VirtualConsole)
                dev.SetCarrierState(false);

            _deviceStats[devIdx].IsConnected = false;

            // A command console opened with Ctrl-E on this connection has lost its client.
            if (devIdx == _consoleBreakDeviceIndex)
                _consoleBreak?.HangUp();

            // Queue a space char to force terminal driver to read status
            dev.ReceiveInput(" ");

            Logger.Log($"[ConnMgr] TCP client disconnected from {dev.DeviceName} on port {port}", Logger.LogLevel.Device);

            OnDeviceDisconnected?.Invoke(dev.DeviceId, dev.DeviceName);
        }

        /// <summary>
        /// Handle data received from a TCP client.
        /// </summary>
        private void HandleTcpReceived(int port, ConnectInfo ci, string data)
        {
            int devIdx = FindDeviceIndexByDeviceId(ci.DeviceIDReference);
            if (devIdx < 0) return;

            // SINTRAN doesn't like CRLF, convert to CR only
            string fixedData = data.Replace("\r\n", "\r");

            // The operator console on TCP: Ctrl-E (byte 05) and the command lines after it go to the
            // RetroCore command console, everything else to the guest unchanged.
            if (devIdx == _consoleBreakDeviceIndex && _consoleBreak != null)
            {
                fixedData = _consoleBreak.Filter(fixedData);
                if (fixedData.Length == 0) return;
            }

            _devices[devIdx].ReceiveInput(fixedData);
            _deviceStats[devIdx].BytesReceived += fixedData.Length;

            if (_traceEnabled[devIdx])
            {
                byte[] traceData = System.Text.Encoding.ASCII.GetBytes(fixedData);
                OnConnectionTrace?.Invoke(_devices[devIdx].DeviceId, TraceDirection.Receive, traceData, traceData.Length);
            }
        }

        /// <summary>
        /// Find the slot holding this exact device object, or -1. Reference identity, not
        /// device id: two different devices may share an id, and the same device must never
        /// occupy two slots.
        /// </summary>
        private int FindDeviceSlot(ICharacterDevice device)
        {
            for (int i = 0; i < _deviceCount; i++)
            {
                if (ReferenceEquals(_devices[i], device))
                    return i;
            }
            return -1;
        }

        private int FindDeviceIndexByDeviceId(int deviceId)
        {
            for (int i = 0; i < _deviceCount; i++)
            {
                if (_devices[i] != null && _devices[i].DeviceId == deviceId)
                    return i;
            }
            return -1;
        }

        private int FindStreamDeviceIndex(int deviceId)
        {
            for (int i = 0; i < _streamDeviceCount; i++)
            {
                if (_streamDevices[i] != null && _streamDevices[i].Device.DeviceId == deviceId)
                    return i;
            }
            return -1;
        }

        private DeviceConnectionInfo BuildStreamConnectionInfo(int streamIdx)
        {
            StreamDeviceSlot slot = _streamDevices[streamIdx];
            bool isConnected = slot.Modem != null && slot.Modem.IsConnected;

            TimeSpan duration = TimeSpan.Zero;
            if (isConnected && slot.ConnectedSince != default)
                duration = DateTime.Now - slot.ConnectedSince;

            string remoteEndpoint = null;
            // For Serial this reads port-name:line-speed, for example COM10:115200.
            if ((slot.ConnectionType == ConnectionType.TcpClient || slot.ConnectionType == ConnectionType.Serial) && !string.IsNullOrEmpty(slot.Host))
                remoteEndpoint = $"{slot.Host}:{slot.Port}";

            return new DeviceConnectionInfo
            {
                DeviceId = slot.Device.DeviceId,
                DeviceName = slot.Device.DeviceName,
                ConnectionType = slot.ConnectionType,
                IsConnected = isConnected,
                TcpPort = slot.Port,
                RemoteEndpoint = remoteEndpoint,
                BytesSent = slot.BytesSent,
                BytesReceived = slot.BytesReceived,
                ConnectedDuration = duration,
                TraceEnabled = slot.TraceEnabled
            };
        }

        /// <summary>
        /// Wire modem and device events for stream device trace and statistics.
        /// </summary>
        private void WireStreamModemEvents(int slotIndex, IModem modem)
        {
            // Capture the slot index for closures
            int capturedIndex = slotIndex;
            IStreamDevice streamDevice = _streamDevices[capturedIndex].Device;

            // Track received data from modem (network → device)
            modem.OnReceivedData += (byte[] data, int length) =>
            {
                if (capturedIndex >= _streamDeviceCount) return;
                StreamDeviceSlot slot = _streamDevices[capturedIndex];
                slot.BytesReceived += length;

                if (slot.TraceEnabled)
                {
                    OnConnectionTrace?.Invoke(slot.Device.DeviceId, TraceDirection.Receive, data, length);
                }
            };

            // Track connection state changes
            modem.OnConnected += (bool connected) =>
            {
                if (capturedIndex >= _streamDeviceCount) return;
                StreamDeviceSlot slot = _streamDevices[capturedIndex];

                if (connected)
                {
                    slot.ConnectedSince = DateTime.Now;
                    Logger.Log($"[ConnMgr] Stream device connected: {slot.Device.DeviceName}", Logger.LogLevel.Device);
                    OnDeviceConnected?.Invoke(slot.Device.DeviceId, slot.Device.DeviceName,
                        slot.ConnectionType == ConnectionType.TcpClient || slot.ConnectionType == ConnectionType.Serial ? $"{slot.Host}:{slot.Port}" : $"TCP:{slot.Port}");
                }
                else
                {
                    Logger.Log($"[ConnMgr] Stream device disconnected: {slot.Device.DeviceName}", Logger.LogLevel.Device);
                    OnDeviceDisconnected?.Invoke(slot.Device.DeviceId, slot.Device.DeviceName);
                }
            };

            // Track transmitted data from device (device → network)
            streamDevice.OnStreamDataTransmitted += (int deviceId, byte[] data, int length) =>
            {
                if (capturedIndex >= _streamDeviceCount) return;
                StreamDeviceSlot slot = _streamDevices[capturedIndex];
                slot.BytesSent += length;

                if (slot.TraceEnabled)
                {
                    OnConnectionTrace?.Invoke(deviceId, TraceDirection.Send, data, length);
                }
            };
        }

        #endregion
    }
}
