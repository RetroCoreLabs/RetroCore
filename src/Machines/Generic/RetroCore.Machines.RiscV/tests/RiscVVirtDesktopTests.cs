//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.VirtIO;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.Base;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The desktop devices of a virt machine: the virtio-gpu display, keyboard and tablet in
/// slots 3, 4 and 5, and the host input that reaches them.
/// </summary>
[TestFixture]
public class RiscVVirtDesktopTests
{
    private const uint DeviceId = 0x008;

    [Test]
    public void Slots_HoldGpuKeyboardAndTablet_AfterDiskNetAndRng()
    {
        Desktop machine = new Desktop();
        for (int i = 0; i < RiscVVirt.VirtioSlots; i++)
        {
            // 2 block, 1 network, 4 entropy, 16 GPU, 18 input, 0 empty.
            uint expected = i switch { 0 => 2u, 1 => 1u, 2 => 4u, 3 => 16u, 4 => 18u, 5 => 18u, _ => 0u };
            Assert.That(Read32(machine, RiscVVirt.VirtioBase + (uint)i * 0x1000 + DeviceId), Is.EqualTo(expected), "slot " + i);
        }
        Assert.That(machine.Display, Is.SameAs(machine.Gpu));
        Assert.That(machine.PointerScreenWidth, Is.EqualTo(RiscVVirt.ScreenWidth));
        Assert.That(machine.PointerScreenHeight, Is.EqualTo(RiscVVirt.ScreenHeight));
    }

    [Test]
    public void WithoutTheDesktopDevices_TheSlotsStayEmpty()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        Assert.That(machine.Gpu, Is.Null);
        Assert.That(machine.Keyboard, Is.Null);
        Assert.That(machine.Tablet, Is.Null);
        Assert.That(machine, Is.Not.InstanceOf<IInputMachine>(), "the console machines take keys on the UART only");
    }

    [Test]
    public void KeyDown_IsOneUpdate_KeyAndSyn()
    {
        Desktop machine = new Desktop();
        machine.KeyDown(HostKey.A);
        Assert.That(machine.Keyboard!.EventsWaiting, Is.EqualTo(2));
        machine.KeyUp(HostKey.A);
        Assert.That(machine.Keyboard.EventsWaiting, Is.EqualTo(4));
    }

    [Test]
    public void KeyWithNoEvdevCode_SendsNothing()
    {
        Desktop machine = new Desktop();
        machine.KeyDown(HostKey.F13);
        Assert.That(machine.Keyboard!.EventsWaiting, Is.EqualTo(0));
    }

    [Test]
    public void TextInput_Uppercase_IsShiftKeyKeyShift()
    {
        Desktop machine = new Desktop();
        machine.TextInput('A');
        Assert.That(machine.Keyboard!.EventsWaiting, Is.EqualTo(8), "four updates of one key event and EV_SYN");
        machine.TextInput('a');
        Assert.That(machine.Keyboard.EventsWaiting, Is.EqualTo(12));
    }

    [Test]
    public void PasteQueue_DrivesTextInput_ToTheKeyboard()
    {
        Desktop machine = new Desktop();
        PasteQueue queue = new PasteQueue(0);
        Assert.That(MachineInputHelper.InjectBatch(machine, "ab", queue), Is.EqualTo(2));
        for (int i = 0; i < 10 && queue.PendingCount > 0; i++) queue.Tick(machine);
        Assert.That(machine.Keyboard!.EventsWaiting, Is.EqualTo(8));
    }

    [Test]
    public void MovePointerAbsolute_SendsBothAxesAndTheButtonChange()
    {
        Desktop machine = new Desktop();
        Assert.That(machine.MovePointerAbsolute(RiscVVirt.ScreenWidth - 1, 0, true, false), Is.True);
        Assert.That(machine.Tablet!.EventsWaiting, Is.EqualTo(4), "ABS_X, ABS_Y, BTN_LEFT, EV_SYN");
        machine.MovePointerAbsolute(10, 10, true, false);
        Assert.That(machine.Tablet.EventsWaiting, Is.EqualTo(7), "no button change the second time");
    }

    [Test]
    public void PointerScreen_IsTheScanout_1280By800_BeforeTheGuestSetsOne()
    {
        // The host maps its pointer onto the picture it shows, which is the scanout; the
        // virtio-gpu tests cover the size following a SET_SCANOUT.
        Desktop machine = new Desktop();
        Assert.That(machine.PointerScreenWidth, Is.EqualTo(RiscVVirt.ScreenWidth));
        Assert.That(machine.PointerScreenHeight, Is.EqualTo(RiscVVirt.ScreenHeight));
    }

    [Test]
    public void MovePointerAbsolute_Off_DeliversNothing()
    {
        Desktop machine = new Desktop();
        machine.AbsolutePointerEnabled = false;
        Assert.That(machine.MovePointerAbsolute(5, 5, false, false), Is.False);
        Assert.That(machine.Tablet!.EventsWaiting, Is.EqualTo(0));
    }

    [Test]
    public void MovePointer_Relative_CarriesOnlyButtonChanges()
    {
        Desktop machine = new Desktop();
        machine.MovePointer(5, 5, false, false);
        Assert.That(machine.Tablet!.EventsWaiting, Is.EqualTo(0), "the tablet has no relative axes");
        machine.MovePointer(0, 0, false, true);
        Assert.That(machine.Tablet.EventsWaiting, Is.EqualTo(2), "BTN_RIGHT, EV_SYN");
    }

    [Test]
    public void HostCursorOption_IsRead()
    {
        Desktop machine = new Desktop();
        // Off by default: the guest draws its own pointer through the virtio-gpu cursor.
        Assert.That(machine.ShowHostCursor, Is.False);
        machine.ConfigureFromArgs(new[] { "--host-cursor=true" });
        Assert.That(machine.ShowHostCursor, Is.True);
    }

    private static uint Read32(RiscVVirt machine, uint address)
    {
        uint value = 0;
        for (int i = 0; i < 4; i++) value |= (uint)machine.Bus.ReadMemory(address + (uint)i) << (8 * i);
        return value;
    }

    private sealed class Desktop : RiscVVirtDesktop
    {
        public Desktop()
            : base(Xlen.Rv64, RiscV32BareMachine.Extensions, 16u * 1024 * 1024, 1)
        {
        }
    }
}
