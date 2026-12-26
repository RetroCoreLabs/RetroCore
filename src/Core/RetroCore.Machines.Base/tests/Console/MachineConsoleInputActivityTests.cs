//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// Tests for the host → machine RX activity hook (<see cref="IConsoleInputActivity.OnByteInput"/>)
    /// that <see cref="MachineConsole"/> raises, used to light a serial RX LED without polling.
    /// </summary>
    [TestFixture]
    public class MachineConsoleInputActivityTests
    {
        [Test]
        public void MachineConsole_Implements_IConsoleInputActivity()
        {
            MachineConsole port = new MachineConsole("p", ConsoleKind.Serial);
            Assert.That(port is IConsoleInputActivity, Is.True);
        }

        [Test]
        public void TryWriteByte_RaisesOnByteInput_WithByte_AndReturnsTrue()
        {
            MachineConsole port = new MachineConsole("p", ConsoleKind.Serial);
            byte? observed = null;
            int fires = 0;
            ((IConsoleInputActivity)port).OnByteInput += b => { observed = b; fires++; };

            bool ok = port.TryWriteByte(0x42);

            Assert.That(ok, Is.True);
            Assert.That(fires, Is.EqualTo(1));
            Assert.That(observed, Is.EqualTo((byte)0x42));
        }

        [Test]
        public void TryWriteBytes_RaisesOnByteInput_PerByte_InOrder()
        {
            MachineConsole port = new MachineConsole("p", ConsoleKind.Serial);
            List<byte> rx = new List<byte>();
            ((IConsoleInputActivity)port).OnByteInput += b => rx.Add(b);

            bool ok = port.TryWriteBytes(new byte[] { 0x10, 0x20, 0x30 });

            Assert.That(ok, Is.True);
            Assert.That(rx, Is.EqualTo(new byte[] { 0x10, 0x20, 0x30 }));
        }

        [Test]
        public void RejectedWrite_DoesNotRaiseOnByteInput()
        {
            // Small buffer so we can fill it deterministically.
            MachineConsole port = new MachineConsole("p", ConsoleKind.Serial, bufferSize: 8);
            int fires = 0;
            ((IConsoleInputActivity)port).OnByteInput += _ => fires++;

            int accepted = 0;
            for (int i = 0; i < 100; i++)
            {
                if (port.TryWriteByte((byte)i)) accepted++;
                else break;
            }

            // After the queue is full, the next write is rejected and must NOT fire the RX event.
            Assert.That(port.TryWriteByte(0xFF), Is.False, "queue should be full now");
            Assert.That(fires, Is.EqualTo(accepted), "OnByteInput fires exactly once per ACCEPTED byte, never for a rejected one");
        }
    }
}
