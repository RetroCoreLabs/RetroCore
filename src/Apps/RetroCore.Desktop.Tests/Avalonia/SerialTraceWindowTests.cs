//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia.Controls;

using Avalonia.Headless.NUnit;

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Covers the Serial Byte Trace window: bytes a port emits and receives show up as hex-dump
    /// lines, an unticked port is counted but not shown, Clear empties the list, and a machine
    /// without ports is told so.
    /// </summary>
    /// <remarks>
    /// The tests drive the real <see cref="MachineConsole"/> and call <see cref="SerialTraceWindow.Pump"/>
    /// instead of waiting for the window's timer, so they assert on what is rendered without a sleep.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class SerialTraceWindowTests
    {
        private static CharacterDeviceManager OnePort(out MachineConsole port)
        {
            CharacterDeviceManager devices = new CharacterDeviceManager();
            port = new MachineConsole("ttya", ConsoleKind.Serial, 9600);
            devices.RegisterDevice(port);
            return devices;
        }

        [AvaloniaTest]
        public void BytesBothWays_ShowAsLines_AndTotalsFollow()
        {
            CharacterDeviceManager devices = OnePort(out MachineConsole port);
            SerialTraceWindow window = new SerialTraceWindow(devices, "Test machine");
            try
            {
                window.Show();

                port.EmitBytesToHost(new byte[] { (byte)'o', (byte)'k', 0x0D, 0x0A });
                port.TryWriteByte((byte)'l');
                port.TryWriteByte((byte)'s');
                window.Pump();

                IReadOnlyList<string> lines = window.Lines;
                Assert.That(lines.Count, Is.EqualTo(2));
                Assert.That(lines[0], Does.StartWith("ttya      TX  6F 6B 0D 0A "));
                Assert.That(lines[0], Does.EndWith("|ok..            |"));
                Assert.That(lines[1], Does.StartWith("ttya      RX  6C 73 "));
                // The list box virtualizes, so rows are not realized headless; the list's own item
                // count is what proves the lines reached the control.
                List<ListBox> lists = new List<ListBox>();
                LogicalTreeSearch.Collect(window, lists);
                Assert.That(lists.Count, Is.EqualTo(1));
                Assert.That(lists[0].ItemCount, Is.EqualTo(2), "the lines are in the list box");
                Assert.That(LogicalTreeSearch.FindText(window, "TX 4 B   RX 2 B"), Is.Not.Null, "the totals");
                Assert.That(window.Trace.Ports[0].MachineToHostBytes, Is.EqualTo(4));
                Assert.That(window.Trace.Ports[0].HostToMachineBytes, Is.EqualTo(2));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void UntickedPort_CountsButShowsNothing_AndClearEmptiesTheList()
        {
            CharacterDeviceManager devices = OnePort(out MachineConsole port);
            SerialTraceWindow window = new SerialTraceWindow(devices, "Test machine");
            try
            {
                window.Show();
                port.EmitByteToHost((byte)'A');
                window.Pump();
                Assert.That(window.Lines.Count, Is.EqualTo(1));

                List<CheckBox> boxes = new List<CheckBox>();
                LogicalTreeSearch.Collect(window, boxes);
                CheckBox traced = FindTick(boxes, "ttya");
                traced.IsChecked = false;

                port.EmitByteToHost((byte)'B');
                window.Pump();
                Assert.That(window.Lines.Count, Is.EqualTo(1), "nothing new while unticked");
                Assert.That(window.Trace.Ports[0].MachineToHostBytes, Is.EqualTo(2), "but still counted");

                traced.IsChecked = true;
                port.EmitByteToHost((byte)'C');
                window.Pump();
                Assert.That(window.Lines.Count, Is.EqualTo(2));

                LogicalTreeSearch.ButtonsCaptioned(window, "Clear")[0]
                    .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Lines.Count, Is.EqualTo(0));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void MachineWithoutPorts_SaysSo()
        {
            SerialTraceWindow window = new SerialTraceWindow(new CharacterDeviceManager(), "Bare machine");
            try
            {
                window.Show();
                Assert.That(LogicalTreeSearch.FindText(window,
                    "This machine has no console ports. A machine declares them with [SerialPort], and they appear here as soon as it does."),
                    Is.Not.Null);
                Assert.That(window.Trace.Ports.Count, Is.EqualTo(0));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void NoMachine_SaysSo()
        {
            SerialTraceWindow window = new SerialTraceWindow(null, "Machine");
            try
            {
                window.Show();
                Assert.That(LogicalTreeSearch.FindText(window, "No machine is attached."), Is.Not.Null);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Finds the tick box whose caption starts with the port name.
        /// </summary>
        /// <param name="boxes">
        /// Every check box in the window.
        /// </param>
        /// <param name="portName">
        /// The port name the caption starts with.
        /// </param>
        /// <returns>
        /// The tick box.
        /// </returns>
        private static CheckBox FindTick(List<CheckBox> boxes, string portName)
        {
            for (int i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Content is string caption && caption.StartsWith(portName, System.StringComparison.Ordinal))
                {
                    return boxes[i];
                }
            }
            Assert.Fail("no tick box for " + portName);
            return null!;
        }
    }
}
