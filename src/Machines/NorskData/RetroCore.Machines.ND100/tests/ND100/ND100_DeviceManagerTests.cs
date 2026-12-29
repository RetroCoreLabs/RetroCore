//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;

using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Machines.ND100;
using NUnit.Framework;
using RetroCore.Commands.Scripting.Interpreter;
using RetroCore.Machines.ND100.Tests.Rebuilt;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Tests for ND-100 device management functionality:
    /// - StorageManager operations (MountFromData, Unmount, GetDeviceInfo, ReadBlock, WriteBlock)
    /// - NDBus device creation and properties (all controller types)
    /// - Dynamic device registration via ND100Memory.RegisterIODevice
    /// - Controller registration and enumeration via MachineBase
    /// - ND100Machine.CreateAndRegisterDevice for dynamic device add
    /// - ND100Machine.LoadBootStrapperFromDevice for boot loading
    /// </summary>
    [TestFixture]
    public class ND100_DeviceManagerTests
    {
        ND100Memory mem;
        CpuND100 cpu;
        MachineStorageManager storageManager;

        [SetUp]
        public void Setup()
        {
            CpuND100.CpuType cputype = CpuND100.CpuType.ND100;
            mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test);
            cpu = new CpuND100(mem.Bus, cputype) { PhysicalMemory = mem };

            // Create standalone StorageManager for storage tests
            IStorageBackend backend = new FileSystemStorageBackend();
            storageManager = new MachineStorageManager(backend);
        }

        [TearDown]
        public void TearDown()
        {
        }

        // ====================================================================
        // StorageManager — MountFromData
        // ====================================================================

        [Test]
        public void StorageManager_MountFromData_Succeeds()
        {
            byte[] data = new byte[4096];
            bool result = storageManager.MountFromData("smd0", 0, "test://disk.img", data, false);

            Assert.That(result, Is.True);
        }

        [Test]
        public void StorageManager_MountFromData_DeviceInfo_Correct()
        {
            byte[] data = new byte[8192];
            storageManager.MountFromData("smd0", 0, "test://disk.img", data, false);

            DeviceInfo info = storageManager.GetDeviceInfo("smd0", 0);

            Assert.That(info, Is.Not.Null);
            Assert.That(info.FilePath, Is.EqualTo("test://disk.img"));
            Assert.That(info.Size, Is.EqualTo(8192));
            Assert.That(info.IsReadOnly, Is.False);
        }

        [Test]
        public void StorageManager_MountFromData_ReadOnly_Propagated()
        {
            byte[] data = new byte[1024];
            storageManager.MountFromData("floppy0", 0, "test://floppy.img", data, true);

            DeviceInfo info = storageManager.GetDeviceInfo("floppy0", 0);

            Assert.That(info, Is.Not.Null);
            Assert.That(info.IsReadOnly, Is.True);
        }

        [Test]
        public void StorageManager_IsMounted_True_After_Mount()
        {
            byte[] data = new byte[512];
            storageManager.MountFromData("scsi0", 0, "test://scsi.img", data, false);

            Assert.That(storageManager.IsMounted("scsi0", 0), Is.True);
        }

        [Test]
        public void StorageManager_IsMounted_False_Before_Mount()
        {
            Assert.That(storageManager.IsMounted("scsi0", 0), Is.False);
        }

        [Test]
        public void StorageManager_Unmount_Removes_Device()
        {
            byte[] data = new byte[512];
            storageManager.MountFromData("smd0", 0, "test://disk.img", data, false);

            Assert.That(storageManager.IsMounted("smd0", 0), Is.True);

            bool unmounted = storageManager.Unmount("smd0", 0);

            Assert.That(unmounted, Is.True);
            Assert.That(storageManager.IsMounted("smd0", 0), Is.False);
        }

        [Test]
        public void StorageManager_Unmount_Nonexistent_Returns_False()
        {
            bool result = storageManager.Unmount("smd0", 0);
            Assert.That(result, Is.False);
        }

        [Test]
        public void StorageManager_ReadBlock_Returns_Data()
        {
            byte[] data = new byte[1024];
            data[0] = 0xAB;
            data[1] = 0xCD;
            data[100] = 0x42;
            storageManager.MountFromData("smd0", 0, "test://disk.img", data, false);

            byte[] read = storageManager.ReadBlock("smd0", 0, 0, 1024);

            Assert.That(read, Is.Not.Null);
            Assert.That(read.Length, Is.EqualTo(1024));
            Assert.That(read[0], Is.EqualTo(0xAB));
            Assert.That(read[1], Is.EqualTo(0xCD));
            Assert.That(read[100], Is.EqualTo(0x42));
        }

        [Test]
        public void StorageManager_WriteBlock_Updates_Data()
        {
            byte[] data = new byte[1024];
            storageManager.MountFromData("smd0", 0, "test://disk.img", data, false);

            byte[] writeData = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
            storageManager.WriteBlock("smd0", 0, 0, writeData);

            byte[] readBack = storageManager.ReadBlock("smd0", 0, 0, 4);

            Assert.That(readBack[0], Is.EqualTo(0xDE));
            Assert.That(readBack[1], Is.EqualTo(0xAD));
            Assert.That(readBack[2], Is.EqualTo(0xBE));
            Assert.That(readBack[3], Is.EqualTo(0xEF));
        }

        [Test]
        public void StorageManager_GetMountedDevices_Returns_Units()
        {
            byte[] data = new byte[512];
            storageManager.MountFromData("smd0", 0, "test://d0.img", data, false);
            storageManager.MountFromData("smd0", 1, "test://d1.img", data, false);
            storageManager.MountFromData("smd0", 3, "test://d3.img", data, false);

            int[] units = storageManager.GetMountedDevices("smd0");

            Assert.That(units.Length, Is.EqualTo(3));
        }

        [Test]
        public void StorageManager_GetControllers_Returns_Ids()
        {
            byte[] data = new byte[512];
            storageManager.MountFromData("smd0", 0, "test://smd.img", data, false);
            storageManager.MountFromData("floppy0", 0, "test://fd.img", data, false);
            storageManager.MountFromData("scsi0", 0, "test://scsi.img", data, false);

            string[] controllers = storageManager.GetControllers();

            Assert.That(controllers.Length, Is.EqualTo(3));
        }

        [Test]
        public void StorageManager_GetTotalMountedDeviceCount_Correct()
        {
            byte[] data = new byte[512];
            storageManager.MountFromData("smd0", 0, "test://d0.img", data, false);
            storageManager.MountFromData("smd0", 1, "test://d1.img", data, false);
            storageManager.MountFromData("floppy0", 0, "test://fd.img", data, false);

            int count = storageManager.GetTotalMountedDeviceCount();

            Assert.That(count, Is.EqualTo(3));
        }

        [Test]
        public void StorageManager_MountFromData_NullData_Returns_False()
        {
            bool result = storageManager.MountFromData("smd0", 0, "test://null.img", null, false);
            Assert.That(result, Is.False);
        }

        [Test]
        public void StorageManager_UnmountAll_Removes_AllDevices()
        {
            byte[] data = new byte[512];
            storageManager.MountFromData("smd0", 0, "test://d0.img", data, false);
            storageManager.MountFromData("smd0", 1, "test://d1.img", data, false);
            storageManager.MountFromData("smd0", 2, "test://d2.img", data, false);

            int count = storageManager.UnmountAll("smd0");

            Assert.That(count, Is.EqualTo(3));
            Assert.That(storageManager.IsMounted("smd0", 0), Is.False);
            Assert.That(storageManager.IsMounted("smd0", 1), Is.False);
            Assert.That(storageManager.IsMounted("smd0", 2), Is.False);
        }

        [Test]
        public void StorageManager_Remount_Replaces_Existing()
        {
            byte[] data1 = new byte[1024];
            data1[0] = 0x11;
            storageManager.MountFromData("smd0", 0, "test://v1.img", data1, false);

            byte[] data2 = new byte[2048];
            data2[0] = 0x22;
            storageManager.MountFromData("smd0", 0, "test://v2.img", data2, false);

            DeviceInfo info = storageManager.GetDeviceInfo("smd0", 0);
            Assert.That(info.FilePath, Is.EqualTo("test://v2.img"));
            Assert.That(info.Size, Is.EqualTo(2048));

            byte[] read = storageManager.ReadBlock("smd0", 0, 0, 1);
            Assert.That(read[0], Is.EqualTo(0x22));
        }

        [Test]
        public void StorageManager_GetDeviceInfo_Nonexistent_Returns_Null()
        {
            DeviceInfo info = storageManager.GetDeviceInfo("nonexistent", 0);
            Assert.That(info, Is.Null);
        }

        [Test]
        public void StorageManager_GetDeviceSize_Returns_Correct_Value()
        {
            byte[] data = new byte[65536];
            storageManager.MountFromData("smd0", 0, "test://big.img", data, false);

            long size = storageManager.GetDeviceSize("smd0", 0);
            Assert.That(size, Is.EqualTo(65536));
        }

        // ====================================================================
        // NDBus Device Creation — Verify properties of each controller type
        // ====================================================================

        [Test]
        public void NDBus_Create_FloppyDMA_Properties()
        {
            var device = new NDBusFloppyDMA(0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(11));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
            Assert.That(device.NDBusAddressLength, Is.GreaterThan((ushort)0));
            Assert.That(device.MaxDevices, Is.GreaterThan(0));
        }

        [Test]
        public void NDBus_Create_FloppyPIO_Properties()
        {
            var device = new NDBusFloppyPIO(0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(11));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
            Assert.That(device.NDBusAddressLength, Is.GreaterThan((ushort)0));
        }

        [Test]
        public void NDBus_Create_SMD_ECC_Properties()
        {
            var device = new NDBusDiscControllerSMD(ControllerType.ECC_DISC_CONTR, 0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(11));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
            Assert.That(device.MaxDevices, Is.EqualTo(4));
        }

        [Test]
        public void NDBus_Create_SMD_10MHz_Properties()
        {
            var device = new NDBusDiscControllerSMD(ControllerType.SMD_10MHZ_CONTR, 0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(11));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
            Assert.That(device.MaxDevices, Is.EqualTo(4));
        }

        [Test]
        public void NDBus_Create_Winchester_Properties()
        {
            var device = new NDBusDiscControllerWinchester(0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(11));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
            // Two units: ND-11.015.01 sec 3.1, "Each disk system may consist of 2 disk units",
            // unit select in control word bit 9. The constructor default became 2 in commit
            // e7202b220; this test still said 1.
            Assert.That(device.MaxDevices, Is.EqualTo(2));
        }

        [Test]
        public void NDBus_Create_SCSI_Properties()
        {
            var device = new NDBusDiscControllerSCSI(0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(11));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
            Assert.That(device.MaxDevices, Is.EqualTo(7));
        }

        [Test]
        public void NDBus_Create_PaperTapeReader_Properties()
        {
            var device = new NDBusPapertapeReader(0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(12));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
        }

        [Test]
        public void NDBus_Create_PaperTapeWriter_Properties()
        {
            var device = new NDBusPapertapeWriter(0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(10));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
        }

        [Test]
        public void NDBus_Create_Terminal_Properties()
        {
            var device = new NDBusTerminal(1);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
            Assert.That(device.NDBusAddressLength, Is.GreaterThan((ushort)0));
        }

        [Test]
        public void NDBus_Create_Ethernet_Properties()
        {
            var device = new NDBusEthernetII(0);

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(12));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
        }

        [Test]
        public void NDBus_Create_HDLC_Properties()
        {
            var device = new NDBusHDLC(1, "");

            Assert.That(device.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(device.InterruptLevel, Is.EqualTo(12));
            Assert.That(device.NDBusAddressBase, Is.GreaterThan(0));
        }

        // ====================================================================
        // NDBus Device Registration via ND100Memory
        // ====================================================================

        [Test]
        public void RegisterIODevice_FloppyDMA_Increases_DeviceCount()
        {
            int before = mem.GetIODevices16().Count;

            var floppy = new NDBusFloppyDMA(0);
            mem.RegisterIODevice(floppy, "FD");

            Assert.That(mem.GetIODevices16().Count, Is.EqualTo(before + 1));
        }

        [Test]
        public void RegisterIODevice_SMD_Increases_DeviceCount()
        {
            int before = mem.GetIODevices16().Count;

            var smd = new NDBusDiscControllerSMD(ControllerType.SMD_10MHZ_CONTR, 0);
            mem.RegisterIODevice(smd, "BD");

            Assert.That(mem.GetIODevices16().Count, Is.EqualTo(before + 1));
        }

        [Test]
        public void RegisterIODevice_SCSI_Increases_DeviceCount()
        {
            int before = mem.GetIODevices16().Count;

            var scsi = new NDBusDiscControllerSCSI(0);
            mem.RegisterIODevice(scsi, "SI");

            Assert.That(mem.GetIODevices16().Count, Is.EqualTo(before + 1));
        }

        [Test]
        public void RegisterIODevice_Winchester_Increases_DeviceCount()
        {
            int before = mem.GetIODevices16().Count;

            var winchester = new NDBusDiscControllerWinchester(0);
            mem.RegisterIODevice(winchester, "HD");

            Assert.That(mem.GetIODevices16().Count, Is.EqualTo(before + 1));
        }

        [Test]
        public void RegisterIODevice_Sets_DMABus_Reference()
        {
            var floppy = new NDBusFloppyDMA(0);
            mem.RegisterIODevice(floppy, "FD");

            // (old: Is.SameAs(mem) - the old memory class was the system bus itself. Here it holds
            // the bus, and the card gets that bus.)
            Assert.That(floppy.DMABus, Is.SameAs(mem.Bus));
        }

        [Test]
        public void RegisterIODevice_Multiple_Devices_Sequential()
        {
            int before = mem.GetIODevices16().Count;

            var floppy = new NDBusFloppyDMA(0);
            mem.RegisterIODevice(floppy, "FD");

            var smd = new NDBusDiscControllerSMD(ControllerType.SMD_10MHZ_CONTR, 0);
            mem.RegisterIODevice(smd, "BD");

            var scsi = new NDBusDiscControllerSCSI(0);
            mem.RegisterIODevice(scsi, "SI");

            Assert.That(mem.GetIODevices16().Count, Is.EqualTo(before + 3));
        }

        [Test]
        public void IODevice_GetDevice_Returns_Registered_Device()
        {
            int idx = mem.GetIODevices16().Count;

            var floppy = new NDBusFloppyDMA(0);
            mem.RegisterIODevice(floppy, "FD");

            NDBusDeviceBase device = mem.GetIODevices16()[idx] as NDBusDeviceBase;
            Assert.That(device, Is.SameAs(floppy));
        }

        [Test]
        public void RegisterIODevice_Sets_DeviceType()
        {
            var floppy = new NDBusFloppyDMA(0);
            mem.RegisterIODevice(floppy, "FD");

            Assert.That(floppy.DeviceType, Is.EqualTo("FD"));
        }

        // ====================================================================
        // ND100Machine — CreateAndRegisterDevice
        // ====================================================================

        [Test]
        public void Machine_CreateAndRegisterDevice_FX_Returns_FloppyDMA()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            int before = machine.GetHardwareDevices().Length;
            NDBusDeviceBase device = machine.CreateAndRegisterDevice("FX", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusFloppyDMA>());
            Assert.That(machine.GetHardwareDevices().Length, Is.GreaterThan(before));
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_DuplicateThumbwheel_IsRejected()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // First ETH 0 registers normally.
            NDBusDeviceBase first = machine.CreateAndRegisterDevice("ETH", 0);
            Assert.That(first, Is.Not.Null);
            Assert.That(first, Is.InstanceOf<NDBusEthernetII>());
            int countAfterFirst = machine.GetHardwareDevices().Length;

            // Second ETH 0 = same device number (thumbwheel) -> IOX/IDENT/level collision.
            // It must be REJECTED (return null) and NOT registered; only the first is kept.
            NDBusDeviceBase second = machine.CreateAndRegisterDevice("ETH", 0);
            Assert.That(second, Is.Null, "a duplicate controller on the same thumbwheel must be rejected");
            Assert.That(machine.GetHardwareDevices().Length, Is.EqualTo(countAfterFirst),
                "the duplicate must not be registered - device count unchanged");
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_FD_Returns_FloppyPIO()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("FD", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusFloppyPIO>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_SMD_Returns_SMDController()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("SMD", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusDiscControllerSMD>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_HD_Returns_Winchester()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("HD", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusDiscControllerWinchester>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_SCSI_Returns_SCSIController()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("SCSI", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusDiscControllerSCSI>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_TERM_Returns_Terminal()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // TERM 5 (address 340B) - a free terminal. NOTE: TERM 1 (and 0) alias the
            // auto-created console terminal at 300B, so adding TERM 1 is correctly rejected
            // as a duplicate (see Machine_CreateAndRegisterDevice_TermThumbwheel1_IsConsoleDuplicate).
            NDBusDeviceBase device = machine.CreateAndRegisterDevice("TERM", 5);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusTerminal>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_AdjacentTerminals_BothRegister()
        {
            // Adjacent terminals occupy adjacent, non-overlapping 8-word ranges (5->340B, 6->350B),
            // so the duplicate guard must NOT reject them - this protects the standard multi-terminal
            // config (TERM 5,6,7,8,9,10).
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase t5 = machine.CreateAndRegisterDevice("TERM", 5);
            NDBusDeviceBase t6 = machine.CreateAndRegisterDevice("TERM", 6);

            Assert.That(t5, Is.Not.Null, "TERM 5 should register");
            Assert.That(t6, Is.Not.Null, "TERM 6 must register too - adjacent terminals do not overlap");
            Assert.That(t5.NDBusAddressBase, Is.Not.EqualTo(t6.NDBusAddressBase));
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_TermThumbwheel1_IsConsoleDuplicate()
        {
            // TERM thumbwheel 0 and 1 both map to 300B = the auto-created console terminal, so
            // adding TERM 1 must be rejected as a duplicate on the same thumbwheel.
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase dup = machine.CreateAndRegisterDevice("TERM", 1);
            Assert.That(dup, Is.Null, "TERM 1 duplicates the console terminal at 300B and must be rejected");
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_PT_Returns_PaperTapeReader()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("PT", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusPapertapeReader>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_PTW_Returns_PaperTapeWriter()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("PTW", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusPapertapeWriter>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_ETH_Returns_Ethernet()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("ETH", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusEthernetII>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_HDLC_Returns_HDLC()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("HDLC", 1);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusHDLC>());
        }

        /// <summary>
        /// A malformed --serial= spec must not open anything and must not stop the controller
        /// being added: it is logged, and the controller comes up with no line. (No real port is
        /// touched - the spec is rejected before any port is opened.)
        /// </summary>
        [Test]
        public void Machine_CreateAndRegisterDevice_HDLC_BadSerialSpec_AddsControllerWithoutLine()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);
            int before = machine.ConnectionManager.StreamDeviceCount;

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("HDLC", 1, serialSpec: "COM10:fast");

            Assert.That(device, Is.InstanceOf<NDBusHDLC>());
            Assert.That(machine.ConnectionManager.StreamDeviceCount, Is.EqualTo(before));
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_ECC_Returns_SMDController()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("ECC", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusDiscControllerSMD>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_ND500_Returns_ND500IF()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("ND500", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusND500IF>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_ND5000_Returns_Octobus()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("ND5000", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusOctobus>());
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_Invalid_Returns_Null()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("NONEXISTENT", 0);

            Assert.That(device, Is.Null);
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_CaseInsensitive()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            NDBusDeviceBase device = machine.CreateAndRegisterDevice("smd", 0);

            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf<NDBusDiscControllerSMD>());
        }

        // ====================================================================
        // ND100Machine — Controller Registration
        // ====================================================================

        [Test]
        public void Machine_CreateAndRegisterDevice_SMD_Registers_Controller()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            machine.CreateAndRegisterDevice("SMD", 0);

            string[] ids = [.. machine.GetControllerIds()];
            bool found = false;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("smd"))
                {
                    found = true;
                    break;
                }
            }
            Assert.That(found, Is.True, "SMD device should register as smd controller");
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_FX_Registers_FloppyController()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            machine.CreateAndRegisterDevice("FX", 0);

            string[] ids = [.. machine.GetControllerIds()];
            bool found = false;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("floppy"))
                {
                    found = true;
                    break;
                }
            }
            Assert.That(found, Is.True, "FX device should register as floppy controller");
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_SCSI_Registers_Controller()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            machine.CreateAndRegisterDevice("SCSI", 0);

            string[] ids = [.. machine.GetControllerIds()];
            bool found = false;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("scsi"))
                {
                    found = true;
                    break;
                }
            }
            Assert.That(found, Is.True, "SCSI device should register as scsi controller");
        }

        [Test]
        public void Machine_CreateAndRegisterDevice_HD_Registers_WinchesterController()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            machine.CreateAndRegisterDevice("HD", 0);

            string[] ids = [.. machine.GetControllerIds()];
            bool found = false;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("winchester"))
                {
                    found = true;
                    break;
                }
            }
            Assert.That(found, Is.True, "HD device should register as winchester controller");
        }

        // ====================================================================
        // ND100Machine — StorageManager Mount + Boot Integration
        // ====================================================================

        [Test]
        public void Machine_StorageManager_MountFromData_And_IsMounted()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // Add an SMD controller first
            machine.CreateAndRegisterDevice("SMD", 0);

            // Find the registered controller ID
            string smdControllerId = null;
            string[] ids = [.. machine.GetControllerIds()];
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("smd"))
                {
                    smdControllerId = ids[i];
                    break;
                }
            }
            Assert.That(smdControllerId, Is.Not.Null, "SMD controller should be registered");

            // Mount in-memory data
            byte[] diskData = new byte[4096];
            bool mounted = machine.StorageManager.MountFromData(smdControllerId, 0, "test://smd.img", diskData, false);

            Assert.That(mounted, Is.True);
            Assert.That(machine.StorageManager.IsMounted(smdControllerId, 0), Is.True);
        }

        [Test]
        public void Machine_LoadBootStrapperFromDevice_With_Mounted_Data()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // Add SMD controller
            machine.CreateAndRegisterDevice("SMD", 0);

            // Find registered controller ID
            string smdControllerId = null;
            string[] ids = [.. machine.GetControllerIds()];
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("smd"))
                {
                    smdControllerId = ids[i];
                    break;
                }
            }
            Assert.That(smdControllerId, Is.Not.Null);

            // Create boot block: 2048 words (4096 bytes) of data
            // ND-100 is big-endian: word = (byte[offset] << 8) | byte[offset + 1]
            byte[] bootBlock = new byte[4096];
            // Put a recognizable pattern at word 0: 0xABCD
            bootBlock[0] = 0xAB;
            bootBlock[1] = 0xCD;
            // Put a pattern at word 1: 0x1234
            bootBlock[2] = 0x12;
            bootBlock[3] = 0x34;

            bool mounted = machine.StorageManager.MountFromData(smdControllerId, 0, "test://boot.img", bootBlock, false);
            Assert.That(mounted, Is.True);

            // Load bootstrapper — should read boot block and write to memory
            int startAddress = machine.LoadBootStrapperFromDevice("BD0");

            Assert.That(startAddress, Is.EqualTo(0), "Boot start address should be 0");

            // Verify data was written to memory (big-endian words)
            ushort word0 = machine.mem.ReadMemoryW(0);
            ushort word1 = machine.mem.ReadMemoryW(2);

            Assert.That(word0, Is.EqualTo(0xABCD), "First word should match boot block data");
            Assert.That(word1, Is.EqualTo(0x1234), "Second word should match boot block data");
        }

        [Test]
        public void Machine_LoadBootStrapperFromDevice_Unmounted_Returns_Negative()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // Add SMD but don't mount anything
            machine.CreateAndRegisterDevice("SMD", 0);

            int result = machine.LoadBootStrapperFromDevice("BD0");

            Assert.That(result, Is.LessThan(0), "Boot from unmounted device should fail");
        }

        [Test]
        public void Machine_LoadBootStrapperFromDevice_InvalidDevice_Returns_Negative()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            int result = machine.LoadBootStrapperFromDevice("NONEXISTENT0");

            Assert.That(result, Is.LessThan(0), "Boot from invalid device should fail");
        }

        // ====================================================================
        // ND100Machine — Storage Callback Wiring
        // ====================================================================

        [Test]
        public void Machine_AddController_Wires_BlockReadCallback()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            machine.CreateAndRegisterDevice("SMD", 0);

            string smdControllerId = null;
            string[] ids = [.. machine.GetControllerIds()];
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("smd"))
                {
                    smdControllerId = ids[i];
                    break;
                }
            }

            object ctrl = machine.GetController(smdControllerId);
            Assert.That(ctrl, Is.InstanceOf<DeviceControllerBase>());

            var dcb = (DeviceControllerBase)ctrl;
            Assert.That(dcb.BlockReadCallback, Is.Not.Null, "BlockReadCallback should be wired");
            Assert.That(dcb.BlockWriteCallback, Is.Not.Null, "BlockWriteCallback should be wired");
            Assert.That(dcb.DeviceInfoCallback, Is.Not.Null, "DeviceInfoCallback should be wired");
            Assert.That(dcb.IsMountedCallback, Is.Not.Null, "IsMountedCallback should be wired");
        }

        [Test]
        public void Machine_AddController_Sets_ControllerId()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            machine.CreateAndRegisterDevice("SCSI", 0);

            string scsiControllerId = null;
            string[] ids = [.. machine.GetControllerIds()];
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("scsi"))
                {
                    scsiControllerId = ids[i];
                    break;
                }
            }

            object ctrl = machine.GetController(scsiControllerId);
            var dcb = (DeviceControllerBase)ctrl;
            Assert.That(dcb.ControllerId, Is.EqualTo(scsiControllerId));
        }

        // ====================================================================
        // NDBus Device MaxDevices Property
        // ====================================================================

        // ====================================================================
        // Generic CPU Configuration Interface
        // ====================================================================

        [Test]
        public void CpuConfig_GetKeys_ReturnsTheWholeKeyList()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            string[] keys = machine.GetCpuConfigKeys();

            // "charset" was added with the local-console national charset feature
            // (7-bit ISO 646 presentation). The keys after it were added on purpose later:
            // the VERSN / back-wiring-PROM and ND-500 identity keys (0b51c67c1), the component
            // settings that replaced environment variables (a8cf3347b) and the RTC time base
            // "rtc" (c783f9ca7). This test kept the old count of 5; the full list is checked here
            // so a key that is added or dropped by accident shows up.
            string[] expected =
            {
                "cpu", "mms", "fpp", "memory", "charset",
                "sintran",
                "cpu_number", "system_type", "legal_users",
                "print_number", "print_release", "eco_level",
                "installation_number", "microcode_version", "print_version",
                "nd500_cpu_type_and_model", "nd500_micro_version", "nd500_cpu_parameter", "nd500_system_parameters",
                "nd100_clock_isolation",
                "rtc",
                "demand_segments", "trap_dispatch", "octobus_sniff_require_init", "octobus_sniff_repeat",
            };
            Assert.That(keys, Is.EqualTo(expected));
        }

        [Test]
        public void CpuConfig_GetValue_ReturnsDefaults()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            Assert.That(machine.GetCpuConfigValue("cpu"), Is.EqualTo("ND100CX"));
            Assert.That(machine.GetCpuConfigValue("mms"), Is.EqualTo("MMS2"));
            Assert.That(machine.GetCpuConfigValue("fpp"), Is.EqualTo("FPP48"));
            Assert.That(machine.GetCpuConfigValue("memory"), Is.EqualTo("2048")); // 2048 KB = 2 MB
        }

        [Test]
        public void CpuConfig_SupportsCpuReconfiguration_IsTrue()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            Assert.That(machine.SupportsCpuReconfiguration, Is.True);
        }

        [Test]
        public void CpuConfig_SetAndApply_ChangesCpuType()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            bool set = machine.SetCpuConfigValue("cpu", "ND100");
            Assert.That(set, Is.True);

            bool applied = machine.ApplyCpuConfig();
            Assert.That(applied, Is.True);

            Assert.That(machine.GetCpuConfigValue("cpu"), Is.EqualTo("ND100"));
        }

        [Test]
        public void CpuConfig_SetAndApply_ChangesMmsType()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            bool set = machine.SetCpuConfigValue("mms", "MMS1");
            Assert.That(set, Is.True);

            bool applied = machine.ApplyCpuConfig();
            Assert.That(applied, Is.True);

            Assert.That(machine.GetCpuConfigValue("mms"), Is.EqualTo("MMS1"));
        }

        [Test]
        public void CpuConfig_SetAndApply_ChangesFppType()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            bool set = machine.SetCpuConfigValue("fpp", "FPP32");
            Assert.That(set, Is.True);

            bool applied = machine.ApplyCpuConfig();
            Assert.That(applied, Is.True);

            Assert.That(machine.GetCpuConfigValue("fpp"), Is.EqualTo("FPP32"));
        }

        [Test]
        public void CpuConfig_SetAndApply_ChangesMemorySize()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            bool set = machine.SetCpuConfigValue("memory", "512");
            Assert.That(set, Is.True);

            bool applied = machine.ApplyCpuConfig();
            Assert.That(applied, Is.True);

            Assert.That(machine.GetCpuConfigValue("memory"), Is.EqualTo("512"));
        }

        [Test]
        public void CpuConfig_ApplyResetsDevices()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // Add some devices
            machine.CreateAndRegisterDevice("SMD", 0);
            machine.CreateAndRegisterDevice("FX", 0);
            int devicesBefore = machine.GetHardwareDevices().Length;
            Assert.That(devicesBefore, Is.GreaterThan(2)); // RTC + Console + SMD + FX

            // Reconfigure — should reset to base (RTC + Console only)
            machine.SetCpuConfigValue("cpu", "ND100");
            machine.ApplyCpuConfig();

            int devicesAfter = machine.GetHardwareDevices().Length;
            Assert.That(devicesAfter, Is.EqualTo(2)); // Only RTC + Console
        }

        [Test]
        public void CpuConfig_CanAddDevicesAfterApply()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // Reconfigure
            machine.SetCpuConfigValue("cpu", "ND100");
            machine.ApplyCpuConfig();

            // Add a device after reconfiguration
            var device = machine.CreateAndRegisterDevice("SMD", 0);
            Assert.That(device, Is.Not.Null);
            Assert.That(machine.GetHardwareDevices().Length, Is.EqualTo(3)); // RTC + Console + SMD
        }

        [Test]
        public void CpuConfig_InvalidValue_ReturnsFalse()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            bool set = machine.SetCpuConfigValue("cpu", "INVALID_CPU");
            Assert.That(set, Is.False);
        }

        [Test]
        public void CpuConfig_InvalidKey_ReturnsFalse()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            bool set = machine.SetCpuConfigValue("nonexistent", "value");
            Assert.That(set, Is.False);
        }

        // ====================================================================
        // Generic Hardware Device Listing
        // ====================================================================

        [Test]
        public void GetHardwareDevices_ReturnsDevicesAfterAdd()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            machine.CreateAndRegisterDevice("SMD", 0);

            var devices = machine.GetHardwareDevices();
            Assert.That(devices.Length, Is.GreaterThan(2)); // RTC + Console + SMD
        }

        [Test]
        public void GetHardwareDevices_EmptyOnBareMachine()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            var devices = machine.GetHardwareDevices();
            Assert.That(devices.Length, Is.EqualTo(2)); // Only RTC + Console
        }

        [Test]
        public void GetHardwareDevices_HasCorrectFields()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            var devices = machine.GetHardwareDevices();
            Assert.That(devices.Length, Is.GreaterThanOrEqualTo(1));

            // First device should have valid fields
            var dev = devices[0];
            Assert.That(dev.Name, Is.Not.Null.And.Not.Empty);
            Assert.That(dev.Address, Is.Not.Null.And.Not.Empty);
            Assert.That(dev.TypeName, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void GetCpuConfigValidValues_ReturnsValues()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            string[] cpuValues = machine.GetCpuConfigValidValues("cpu");
            Assert.That(cpuValues.Length, Is.GreaterThan(0));

            string[] mmsValues = machine.GetCpuConfigValidValues("mms");
            Assert.That(mmsValues.Length, Is.GreaterThan(0));

            string[] fppValues = machine.GetCpuConfigValidValues("fpp");
            Assert.That(fppValues.Length, Is.GreaterThan(0));

            string[] memValues = machine.GetCpuConfigValidValues("memory");
            Assert.That(memValues.Length, Is.GreaterThan(0));
        }

        // ====================================================================
        // NDBus Device MaxDevices Property
        // ====================================================================

        [Test]
        public void NDBus_FloppyDMA_MaxDevices_Is_4()
        {
            var device = new NDBusFloppyDMA(0);
            Assert.That(device.MaxDevices, Is.EqualTo(4));
        }

        [Test]
        public void NDBus_SMD_MaxDevices_Is_4()
        {
            var device = new NDBusDiscControllerSMD(ControllerType.SMD_10MHZ_CONTR, 0);
            Assert.That(device.MaxDevices, Is.EqualTo(4));
        }

        [Test]
        public void NDBus_SCSI_MaxDevices_Is_7()
        {
            var device = new NDBusDiscControllerSCSI(0);
            Assert.That(device.MaxDevices, Is.EqualTo(7));
        }

        [Test]
        public void NDBus_Winchester_MaxDevices_Is_2()
        {
            // The card drives two units (ND-11.015.01 sec 3.1; unit select is control word
            // bit 9). Was MaxDevices_Is_1, written when the constructor defaulted to one unit;
            // commit e7202b220 changed the default to 2 and left this test behind.
            var device = new NDBusDiscControllerWinchester(0);
            Assert.That(device.MaxDevices, Is.EqualTo(2));
        }

        // ====================================================================
        // ND100Machine — Floppy Boot (BPUN) Tests
        // ====================================================================

        /// <summary>
        /// Creates a minimal valid BPUN image for testing.
        /// Preamble: "0/0\r0!" → Start=0, Boot=0
        /// Address=0, Count=2 words, Data: 0xABCD 0x1234, Action=0 (execute)
        /// </summary>
        private static byte[] CreateTestBpunFloppyImage()
        {
            byte[] bpunHeader = new byte[]
            {
				// Preamble: "0/0\r0!" → Start=0, Boot=0
				// Two digits, "00": the floppy card (ROM 34300G, 1AF9H-1B14H) looks for a digit two places
				// in front of the CR and refuses the floppy when there is none.
				(byte)'0', (byte)'/', (byte)'0', (byte)'0', 0x0D, (byte)'0', (byte)'!',
				// Address: word 0 (BE)
				0x00, 0x00,
				// Count: 2 words (BE)
				0x00, 0x02,
				// Data: 0xABCD 0x1234
				0xAB, 0xCD, 0x12, 0x34,
				// Checksum: 0xBE01 (0xABCD + 0x1234)
				0xBE, 0x01,
				// Action: 0x0000 (execute at Start)
				0x00, 0x00
            };

            // Pad to floppy track size (8192 bytes)
            byte[] floppyImage = new byte[8192];
            System.Array.Copy(bpunHeader, floppyImage, bpunHeader.Length);
            return floppyImage;
        }

        [Test]
        public void Machine_LoadBootStrapperFromFloppy_BPUN_Success()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // Add floppy DMA controller
            machine.CreateAndRegisterDevice("FX", 0);

            // Find the registered controller ID
            string floppyId = null;
            string[] ids = [.. machine.GetControllerIds()];
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("floppy"))
                {
                    floppyId = ids[i];
                    break;
                }
            }
            Assert.That(floppyId, Is.Not.Null, "Floppy controller should be registered");

            // Mount BPUN floppy image
            byte[] floppyImage = CreateTestBpunFloppyImage();
            bool mounted = machine.StorageManager.MountFromData(floppyId, 0, "test://boot.img", floppyImage, false);
            Assert.That(mounted, Is.True, "Floppy image should mount");

            // Load bootstrapper
            int startAddress = machine.LoadBootStrapperFromDevice("FD0");

            Assert.That(startAddress, Is.GreaterThanOrEqualTo(0), "Floppy boot should succeed");
            Assert.That(startAddress, Is.EqualTo(0), "Boot address should be 0 (from BPUN Boot field)");

            // Verify data was written to memory
            ushort word0 = machine.mem.ReadMemoryW(0);
            ushort word1 = machine.mem.ReadMemoryW(2);
            Assert.That(word0, Is.EqualTo(0xABCD), "First word should match BPUN data");
            Assert.That(word1, Is.EqualTo(0x1234), "Second word should match BPUN data");
        }

        [Test]
        public void Machine_FloppyBoot_SetsRunState_RUN()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);
            machine.CreateAndRegisterDevice("FX", 0);

            string floppyId = null;
            string[] ids = [.. machine.GetControllerIds()];
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("floppy"))
                {
                    floppyId = ids[i];
                    break;
                }
            }
            Assert.That(floppyId, Is.Not.Null);

            byte[] floppyImage = CreateTestBpunFloppyImage();
            machine.StorageManager.MountFromData(floppyId, 0, "test://boot.img", floppyImage, false);

            // Verify initial state — Registers constructor calls ResetRegs() which sets RUN
            var ndcpu = (CpuND100)machine.cpu;
            var initialState = ndcpu.regs.runState;
            TestContext.Out.WriteLine($"Initial runState: {initialState}");

            // Load bootstrapper
            int startAddress = machine.LoadBootStrapperFromDevice("FD0");
            Assert.That(startAddress, Is.GreaterThanOrEqualTo(0));

            // Verify runState is now RUN
            Assert.That(ndcpu.regs.runState, Is.EqualTo(Registers.STATE.RUN),
                "CPU runState should be RUN after successful boot");
        }

        [Test]
        public void Machine_FloppyBoot_Failed_SetsRunState_HALT()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);
            machine.CreateAndRegisterDevice("FX", 0);

            // Don't mount anything — boot should fail
            int startAddress = machine.LoadBootStrapperFromDevice("FD0");
            Assert.That(startAddress, Is.LessThan(0), "Boot from unmounted floppy should fail");

            var ndcpu = (CpuND100)machine.cpu;
            Assert.That(ndcpu.regs.runState, Is.EqualTo(Registers.STATE.HALT),
                "CPU runState should be HALT after failed boot");
        }

        [Test]
        public void Machine_BuildBootDeviceString_FX_Produces_FD0()
        {
            // Verify that the Avalonia UI's BuildBootDeviceString logic
            // matches what LoadBootStrapperFromDevice expects
            var machine = new ND100Machine(MachineEnvironment.Test);
            machine.CreateAndRegisterDevice("FX", 0);

            // The UI builds "FD0" from controller ID "floppy0" with unit 0
            // Verify the full round-trip through ResolveBootDevice
            string[] ids = [.. machine.GetControllerIds()];
            string floppyId = null;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("floppy"))
                {
                    floppyId = ids[i];
                    break;
                }
            }
            Assert.That(floppyId, Is.EqualTo("floppy0"), "FX controller should register as floppy0");

            // Mount and verify boot resolves correctly
            byte[] floppyImage = CreateTestBpunFloppyImage();
            machine.StorageManager.MountFromData(floppyId, 0, "test://boot.img", floppyImage, false);

            // This is what the UI does: strips "floppy" prefix digits → "FLOPPY" → maps to "FD" + unit "0" → "FD0"
            int result = machine.LoadBootStrapperFromDevice("FD0");
            Assert.That(result, Is.GreaterThanOrEqualTo(0), "FD0 should resolve to floppy0 and boot successfully");
        }

        // ====================================================================
        // Startup Script — CommandParser StartupMode Tests
        // ====================================================================

        [Test]
        public void StartupScript_CommandParser_StartupMode_Default_False()
        {
            // (old: var parser = new CommandParser(); Assert.That(parser.StartupMode, Is.False);
            // The old parser's start-up mode had one effect: with it off, "boot" typed by hand
            // also ran the machine; with it on, as while a set-up file was read, it did not.
            // Here there is no such switch: "device.boot" tells the host to run the machine, and
            // the host does so when the command, or the set-up file, is finished.)
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            SetUpScriptRunner runner = new SetUpScriptRunner(machine);
            runner.RunText("device.add FX 0");
            Assert.That(machine.AttachDeviceFile("FD0", "boot.img", CreateTestBpunFloppyImage(), loadBootStrap: false), Is.True, machine.LastAttachError);
            Assert.That(runner.HostToldToRun, Is.False);

            runner.RunText("device.boot FD0");

            Assert.That(runner.Errors, Is.Empty);
            Assert.That(runner.HostToldToRun, Is.True);
        }

        [Test]
        public void StartupScript_CommandParser_PreSelectedMenuChoice_Default_Null()
        {
            // (old: var parser = new CommandParser(); Assert.That(parser.PreSelectedMenuChoice, Is.Null);
            // Here the script reader holds no line chosen beforehand: it asks whoever answers
            // its menus. So: nothing is chosen before a script runs, and a menu in the script
            // asks, once.)
            SetUpScriptRunner runner = new SetUpScriptRunner(new ND100Machine(MachineEnvironment.Test));
            Assert.That(runner.MenuKey, Is.Null);
            runner.RunText("MENUSTART SELECT;Select Config;1;30\nMENUCHOICE 1;DEFAULT;Default Config\nMENUEND\nSHOWMENU SELECT\nEOF\nDEFAULT:\nEOF\n");
            Assert.That(runner.MenusAsked, Is.EqualTo(1));
        }

        [Test]
        public void StartupScript_ExecuteScript_DeviceAdd_InStartupMode()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);
            int devicesBefore = machine.GetHardwareDevices().Length;

            // Create a temp script
            string tempDir = Path.Combine(Path.GetTempPath(), "retrocore_test_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string scriptPath = Path.Combine(tempDir, "test.ini");

            try
            {
                File.WriteAllText(scriptPath, "device add FX 0\ndevice add SMD 0\nEOF\n");

                // (old: a CommandParser with StartupMode = true read the file. Here the script
                // reader reads it and hands each line to the machine's own commands.)
                SetUpScriptRunner runner = new SetUpScriptRunner(machine);
                runner.RunFile(scriptPath);

                int devicesAfter = machine.GetHardwareDevices().Length;
                Assert.That(devicesAfter, Is.GreaterThan(devicesBefore), "Devices should be added by script");

                // Verify specific devices were added
                bool foundFloppy = false;
                bool foundSmd = false;
                string[] controllerIds = [.. machine.GetControllerIds()];
                for (int i = 0; i < controllerIds.Length; i++)
                {
                    if (controllerIds[i].StartsWith("floppy")) foundFloppy = true;
                    if (controllerIds[i].StartsWith("smd")) foundSmd = true;
                }
                Assert.That(foundFloppy, Is.True, "Floppy controller should exist after script");
                Assert.That(foundSmd, Is.True, "SMD controller should exist after script");
            }
            finally
            {
                if (File.Exists(scriptPath)) File.Delete(scriptPath);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void StartupScript_BootInStartupMode_SetsPCNotRun()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // Add floppy, mount BPUN image
            machine.CreateAndRegisterDevice("FX", 0);

            string floppyId = null;
            string[] ids = [.. machine.GetControllerIds()];
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i].StartsWith("floppy")) { floppyId = ids[i]; break; }
            }
            Assert.That(floppyId, Is.Not.Null);

            byte[] floppyImage = CreateTestBpunFloppyImage();
            machine.StorageManager.MountFromData(floppyId, 0, "test://boot.img", floppyImage, false);

            // Create a script that boots
            string tempDir = Path.Combine(Path.GetTempPath(), "retrocore_test_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string scriptPath = Path.Combine(tempDir, "test.ini");

            try
            {
                File.WriteAllText(scriptPath, "device.boot FD0\nEOF\n");
                machine.cpu.CpuRegisters.PC = 0x1234; // so that the check below can fail

                // (old: a CommandParser with StartupMode = true read the file. Here the script
                // reader reads it; "device.boot" sets the program counter, and the host runs the
                // machine when the file is finished.)
                SetUpScriptRunner runner = new SetUpScriptRunner(machine);
                runner.RunFile(scriptPath);
                Assert.That(runner.Errors, Is.Empty);

                // In startup mode, boot should set PC but NOT call machine.Run()
                // PC should be 0 (from our BPUN test image)
                // (Here "device.boot" presses the LOAD button: the card sends the program when the
                // host runs the machine, and the PC is set at the end of that.)
                Assert.That(machine.Dbg_Cpu.TotalInstructionsExecuted, Is.Zero, "the boot runs nothing itself");
                for (int i = 0; i < 1_000_000 && machine.Dbg_Cpu.regs.runState != Registers.STATE.RUN; i++) machine.Run(0u, 1);
                Assert.That(machine.cpu.CpuRegisters.PC, Is.EqualTo(0), "PC should be set to boot address");

                // HALT should be cleared (boot clears it in startup mode)
                Assert.That(machine.cpu.StopMode & StopMode.HALT, Is.EqualTo(StopMode.NONE),
                    "HALT flag should be cleared after startup boot");
            }
            finally
            {
                if (File.Exists(scriptPath)) File.Delete(scriptPath);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void StartupScript_GetStartupScriptPath_ReturnsNull_WhenNoScript()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // The ND100 machine directory likely doesn't have a default.ini
            // GetStartupScriptPath should return null gracefully
            // (old: machine.Directories.GetStartupScriptPath(). Here the host's helper answers
            // where a machine's start-up script is, whether the file is there or not.)
            string path = RetroCore.Hosting.Machines.Session.MachineStartupScript.PathFor(machine.GetType());

            // We can't assert it's null because the user MIGHT have one already
            // But we can assert it doesn't throw
            Assert.Pass("GetStartupScriptPath returned without throwing");
        }

        [Test]
        public void StartupScript_MenuPreScan_ParsesMenuDefinitions()
        {
            // Test that Menu class works correctly for pre-scanning
            // (old: the menu was filled by hand with StartMenu("Select Config", '1', 30) and two
            // AddChoice calls. Here the script reader fills it from the menu lines of a set-up
            // file, which is the scan itself.)
            SetUpScriptRunner runner = new SetUpScriptRunner(new ND100Machine(MachineEnvironment.Test));
            runner.RunText("MENUSTART SELECT;Select Config;1;30\nMENUCHOICE 1;DEFAULT;Default Configuration\nMENUCHOICE 2;FULL;Full Configuration\nMENUEND\n");
            Menu menu = runner.Host.Menus["SELECT"];

            Assert.That(menu.Choices.Count, Is.EqualTo(2));
            Assert.That(menu.Title, Is.EqualTo("Select Config"));
            Assert.That(menu.DefaultKey, Is.EqualTo("1"));
            Assert.That(menu.TimeoutSeconds, Is.EqualTo(30));

            // Test getGoto resolves correctly
            Assert.That(SetUpScriptRunner.LabelOf(menu, "1"), Is.EqualTo("DEFAULT"));
            Assert.That(SetUpScriptRunner.LabelOf(menu, "2"), Is.EqualTo("FULL"));
            Assert.That(SetUpScriptRunner.LabelOf(menu, "9"), Is.EqualTo(""));
        }

        [Test]
        public void StartupScript_PreSelectedMenuChoice_SkipsConsoleInput()
        {
            var machine = new ND100Machine(MachineEnvironment.Test);

            // Create script with menu + device commands per label
            string tempDir = Path.Combine(Path.GetTempPath(), "retrocore_test_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string scriptPath = Path.Combine(tempDir, "test.ini");

            try
            {
                string script =
                    "MENUSTART SELECT;Select Config;1;30\n" +
                    "MENUCHOICE 1;DEFAULT;Default Config\n" +
                    "MENUCHOICE 2;FULL;Full Config\n" +
                    "MENUEND\n" +
                    "SHOWMENU SELECT\n" +
                    "EOF\n" +
                    "DEFAULT:\n" +
                    "device add FX 0\n" +
                    "EOF\n" +
                    "FULL:\n" +
                    "device add FX 0\n" +
                    "device add SMD 0\n" +
                    "EOF\n";

                File.WriteAllText(scriptPath, script);

                // Execute with pre-selected choice "2" → should GOTO FULL label
                // (old: a CommandParser with StartupMode = true and PreSelectedMenuChoice = "2"
                // read the file. Here the menu is answered with key 2 by the one who answers
                // the script reader's menus.)
                SetUpScriptRunner runner = new SetUpScriptRunner(machine);
                runner.MenuKey = "2";
                runner.RunFile(scriptPath);

                // FULL adds both FX and SMD
                bool foundFloppy = false;
                bool foundSmd = false;
                string[] controllerIds = [.. machine.GetControllerIds()];
                for (int i = 0; i < controllerIds.Length; i++)
                {
                    if (controllerIds[i].StartsWith("floppy")) foundFloppy = true;
                    if (controllerIds[i].StartsWith("smd")) foundSmd = true;
                }

                Assert.That(foundFloppy, Is.True, "FULL config should add floppy controller");
                Assert.That(foundSmd, Is.True, "FULL config should add SMD controller");
            }
            finally
            {
                if (File.Exists(scriptPath)) File.Delete(scriptPath);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }
    }
}
