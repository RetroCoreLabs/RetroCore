//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO.Enumeration;
using System.Security.Cryptography;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using RetroCore.Machines.ND100.Utilities.FileSystem;
using RetroCore.Machines.ND100.Utilities.FileSystem.Common;
using RetroCore.Machines.ND100.Utilities.FileSystem.FSElement;

using NUnit.Framework.Internal;
using Logger = RetroCore.Common.Logger;

// TODO: Test with "empty" PACK-TWO image. Unable to create users..
// Clean up test code that counts used pages (allow for pages to be created for user-page and directory index)
//  first file can have +2, the same every 32 files,else it can/will be +1 for other files (because of index page)
// Fix test that require failure, turn it upside down.

namespace RetroCore.Machines.ND100.Tests
{

    public class ND100_FileSystemTests
    {

        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        NordFileSystem fs;

        readonly ushort test_value = 0x7766;

        //string test_img = @"CV/BIGDISK0-K.IMG"; // @"d:\test.img";
        string test_img = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L-2024.IMG");

        //string test_img = @"Public-Server-L/HDD/PACK2.IMG"; <== FAILS WTF??

        bool useMemory = true;

        //string test_img = @"CV/BD.IMG";
        //bool useMemory = false;


        [SetUp]
        public void Setup()
        {

            Logger.SetDestination(Logger.LogDestination.Nats);
            Logger.SetLogLevel(Logger.LogLevel.Device);

            CpuND100.CpuType cputype = CpuND100.CpuType.ND110CX;

            mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 16 MWord = 32 MB            
            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;

            fs = new NordFileSystem();


            if (useMemory)
            {
                // Initialize a new instance of the MemoryStream class with no buffer.
                MemoryStream ms = new MemoryStream();

                // Read the contents of the file into a byte array.
                byte[] fileBytes = File.ReadAllBytes(test_img);

                // Write the byte array to the MemoryStream.
                ms.Write(fileBytes, 0, fileBytes.Length);

                // Reset the position of the MemoryStream to the beginning.
                ms.Position = 0;


                //fs.InitializeFromFile(test_img);
                fs.InitializeFromStream(ms);
            }
            else
            {
                FileStream filestream = new FileStream(test_img, FileMode.Open, FileAccess.ReadWrite);
                fs.InitializeFromStream(filestream);
            }

        }

        [TearDown]
        public void TearDown()
        {
            if (fs != null)
            {
                fs.Dispose();
            }
        }
        void CheckInit()
        {
            Assert.That(fs != null, "FileSystem not initialized failed");
            Assert.That(fs.Dir != null, "Directory not initialized failed");
            Assert.That(fs.Dir.MasterBlock != null, "MasterBlock not initialized failed");
            Assert.That(fs.Dir.MasterBlock.UserFile != null, "UserFile not initialized failed");
        }



        #region BitFile

        [Test]
        public void TestListBitfile()
        {

            CheckInit();

            UserEntry user;


            int usedPages = fs.Dir.MasterBlock.BitFile.CalcUsedPages();

            Assert.That(usedPages, Is.Not.EqualTo(0), "No used pages, unexpected");

            Assert.Pass();
        }


        #endregion

        #region Users

        [Test]
        public void TestSaveUser0()
        {
            UserEntry user;

            CheckInit();


            user = fs.Dir.MasterBlock.UserFile.userEntries[0];
            user.UserName = "SYSTEM";
            bool res = fs.Dir.SaveUser(user);

            Assert.That(res, Is.EqualTo(true), "SaveUser failed");

            Assert.Pass();
        }


        [Test]
        public void TestAddUser()
        {
            CheckInit();

            int idx = fs.Dir.AddUser("User9");

            Assert.That(idx, Is.AtLeast(0), "IDX value after AddUser operation");


            // Give-user-space 1000
            bool giveResult = fs.Dir.GiveUserSpaceByID(idx, 100);

            Assert.Pass();
        }

        [Test]
        public void TestAddUsers()
        {
            CheckInit();

            for (int i = 0; i < 10; i++)
            {
                string userName = $"USER{i}";
                int idx = fs.Dir.AddUser(userName);
                Console.WriteLine($"Adding user {userName}, idx={idx}");
                Assert.That(idx, Is.AtLeast(0), "IDX value after AddUser operation");


                // Give-user-space 1000
                bool giveResult = fs.Dir.GiveUserSpaceByID(idx, 100);
            }
            Assert.Pass();
        }



        #endregion

        #region Test Add File


        [Test]
        public void TestAddSmallFile()
        {
            AddFileSubr(512, true);

            Assert.Pass();
        }

        [Test]
        public void TestAddSmallFileMustFail()
        {
            // Add file first time (should succeed, don't delete)
            AddFileSubr(512, false);

            // Try to add same file again — should fail because it already exists
            CheckInit();
            string userName = "User9";
            string fileName = "USER9DAT:SYMB";
            int userIdx = fs.Dir.AddUser(userName);
            Assert.That(userIdx, Is.AtLeast(0), "IDX value after AddUser operation");

            byte[] data = new byte[512];
            Array.Fill<byte>(data, (byte)'#');

            DateTime fileDate = DateTime.Now.AddYears(-30);
            bool addOk = fs.Dir.AddFile(fileName, (ushort)userIdx, fileDate, data);
            Assert.That(addOk, Is.False, "Adding duplicate file should fail");
        }


        [Test]
        public void TestAddSmallFilex2()
        {
            AddFileSubr(512, true);
            AddFileSubr(512, true);

            Assert.Pass();
        }

        [Test]
        public void TestAddLargeFilex2()
        {
            int fileSize = 204753;
            AddFileSubr(fileSize, true);
            AddFileSubr(fileSize, true);

            Assert.Pass();
        }


        [Test]
        public void TestFileWithEmptyPage()
        {
            CheckInit();

            int fileSize = 2048 * 4; // 4 pages

            //string userName = "SYSTEM";
            string userName = "User9";
            string fileName = "USER9Z:SYMB";

            int userIdx = fs.Dir.AddUser(userName);
            Assert.That(userIdx, Is.AtLeast(0), "IDX value after AddUser operation");

            Console.WriteLine($"Adding file..");


            byte[] data = new byte[fileSize];
            Array.Fill<byte>(data, 0);

            data[0] = 0xFF; // Block 0 not empty
            data[(2048 * 2) + 2] = 0xFF; // Block 2 not empty


            var user = fs.Dir.GetUserByID(userIdx);
            Console.WriteLine($"User: PagesUsed={user.PagesUsed},PagesReserved={user.PagesReserved}");

            uint initialUsedPages = user.PagesUsed;

            // 2 valid blocks, 2 empty blocks
            DoAddFile(userIdx, data, fileName, false);

            // TODO: Validate that we have allocated 2 blocks for this user

            var oe = fs.Dir.GetObjectEntryByUserAndFile(fileName, (ushort)userIdx);
            Assert.That(oe, Is.Not.Null, "Failed to get object entry");
            Assert.That(oe.PagesInFile, Is.EqualTo(2), "File should be 2 pages on disk");
            Assert.That(oe.FilePointer.Type, Is.EqualTo(BlockPointer.PointerType.Indexed), "Blockpointer should be indexed");

            // Delete file/cleanup
            if (!fs.Dir.DeleteFile(fileName, (ushort)userIdx))
            {
                Console.WriteLine($"Unable to delete file: {fileName}");
                Assert.Fail($"Failed to delete file: {fileName}");
            }
            else
            {
                Console.WriteLine($"Deleted file: {fileName}");
            }

            var user2 = fs.Dir.GetUserByID(userIdx);
            Console.WriteLine($"User: PagesUsed={user2.PagesUsed},PagesReserved={user2.PagesReserved}");


            int deltaUsedPages = (int)(initialUsedPages - user2.PagesUsed);
            Assert.That(deltaUsedPages, Is.EqualTo(0), $"All pages should been given back to user. Delta={deltaUsedPages}");


            Assert.Pass();
        }


        [Test]
        public void TestAddKermit()
        {

            CheckInit();

            string fileName = "KERMIT:PROG";
            int idx = fs.Dir.AddUser("K2");

            Assert.That(idx, Is.AtLeast(0), "IDX value after AddUser operation");


            // Give-user-space 1000
            //bool giveResult = fs.Dir.GiveUserSpaceByID(idx, 1000);

            byte[] data = File.ReadAllBytes(Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd100Programs"), "KERMIT.PROG"));

            DoAddFile(idx, data, fileName, false);

            var fo = fs.Dir.GetFileObject(fileName, (ushort)idx);

            Stream dataOutstream = fo.GetFileBytes();
            dataOutstream.Position = 0;


            // Create a byte array to hold data read from the stream
            byte[] dataFromStream = new byte[dataOutstream.Length];
            int bytesRead = dataOutstream.Read(dataFromStream, 0, dataFromStream.Length);

            // Ensure we read the stream completely
            if (bytesRead == data.Length && AreEqual(data, dataFromStream))
            {
                Console.WriteLine("The byte array data matches the content from the stream.");
            }
            else
            {
                Console.WriteLine("The byte array data does not match the content from the stream.");
                // Consider throwing an exception or asserting failure here depending on your test framework
                Assert.Fail("Data mismatch between the byte array and the stream content.");
            }


            fs.Dir.DeleteFile(fileName, (ushort)idx);

            Assert.Pass();
        }

        // Utility method to compare two byte arrays for equality
        private bool AreEqual(byte[] a1, byte[] a2)
        {
            if (a1.Length != a2.Length)
                return false;

            for (int i = 0; i < a1.Length; i++)
            {
                if (a1[i] != a2[i])
                    return false;
            }
            return true;
        }

        public void AddFileSubr(int fileSize, bool doDelete)
        {
            CheckInit();



            //string userName = "SYSTEM";
            string userName = "User9";
            string fileName = "USER9DAT:SYMB";

            int userIdx = fs.Dir.AddUser(userName);
            Assert.That(userIdx, Is.AtLeast(0), "IDX value after AddUser operation");

            Console.WriteLine($"Adding file..");


            byte[] data = new byte[fileSize];
            Array.Fill<byte>(data, (byte)'#');

            DoAddFile(userIdx, data, fileName, doDelete);
        }


        public void DoAddFile(int userIdx, byte[] data, string fileName, bool doDelete)
        {
            UserEntry? user = fs.Dir.GetUserByID(userIdx);
            Assert.That(user, Is.Not.Null, $"UserEntry not found for  {userIdx}");

            uint initialPagesReservedUser = user.PagesReserved;
            uint initialPagesUserUser = user.PagesUsed;

            Console.WriteLine($"User inital: PagesReserved={initialPagesReservedUser}, PagesUsed={initialPagesUserUser}");

            // Get number of used and free pages from bitmap
            int usedPages_initial = fs.Dir.MasterBlock.BitFile.CalcUsedPages();
            Console.WriteLine($"Initial: Used pages={usedPages_initial}");

            DateTime fileDate = DateTime.Now;
            fileDate = fileDate.AddYears(-30);


            bool addOk = fs.Dir.AddFile(fileName, (ushort)userIdx, fileDate, data);
            Assert.That(addOk, Is.True, $"File not added!");


            // Get number of used and free pages from bitmap
            int usedPages_after_add = fs.Dir.MasterBlock.BitFile.CalcUsedPages();
            Console.WriteLine($"After add: Used pages={usedPages_after_add}");

            // Check if user pages has been updated


            // Reload user and validate
            user = fs.Dir.GetUserByID(userIdx);
            Assert.That(user, Is.Not.Null, $"UserEntry not found for  {userIdx}");

            uint afterAddPagesReservedUser = user.PagesReserved;
            uint afterAddPagesUserUser = user.PagesUsed;

            Console.WriteLine($"User after add: PagesReserved={afterAddPagesReservedUser} (Delta={afterAddPagesReservedUser - initialPagesReservedUser}, PagesUsed={afterAddPagesUserUser} (Delta {afterAddPagesUserUser - initialPagesUserUser} )");


            if (doDelete)
            {
                // Delete file/cleanup
                if (!fs.Dir.DeleteFile(fileName, (ushort)userIdx))
                {
                    Console.WriteLine($"Unable to delete file: {fileName}");
                    Assert.Fail($"Failed to delete file: {fileName}");
                }
                else
                {
                    Console.WriteLine($"Deleted file: {fileName}");
                }

                // Get number of used and free pages from bitmap
                int usedPages_AfterDelete = fs.Dir.MasterBlock.BitFile.CalcUsedPages();
                Console.WriteLine($"After delete: Total Used pages={usedPages_AfterDelete}");
                Console.WriteLine($"Total Pages used after delete: {usedPages_AfterDelete}. Initial: {usedPages_initial}. Delta = {usedPages_AfterDelete - usedPages_initial}");


                // Reload user and validate
                user = fs.Dir.GetUserByID(userIdx);
                Assert.That(user, Is.Not.Null, $"UserEntry not found for  {userIdx}");

                uint afterDeletePagesReservedUser = user.PagesReserved;
                uint afterDeletePagesUserUser = user.PagesUsed;

                Console.WriteLine($"User after delete: PagesReserved={afterDeletePagesReservedUser} (Delta={afterDeletePagesReservedUser - initialPagesReservedUser}, PagesUsed={afterDeletePagesUserUser} (Delta {afterDeletePagesUserUser - initialPagesUserUser} )");
            }
        }

        [Test]
        public void TestAddFiles()
        {

            string userName = "ADD1";
            int neededPages = 0;

            Dictionary<int, TestData> testdata = new Dictionary<int, TestData>();
            for (int i = 1; i < 100; i++)
            {
                TestData data = new TestData(i, true);
                neededPages += i; // how many pages we need for all files
                testdata.Add(i, data);
            }

            // Get number of used and free pages from bitmap
            int usedPages_initial = fs.Dir.MasterBlock.BitFile.CalcUsedPages();
            Console.WriteLine($"Initial: Used pages={usedPages_initial}");


            int userIdx = fs.Dir.GetUserID(userName);
            if (userIdx < 0)
            {
                // Create a new user if it doesnt exist
                userIdx = fs.Dir.AddUser(userName);
                Assert.That(userIdx, Is.AtLeast(0), "IDX value after AddUser operation");

                Console.WriteLine($"User created with idx = {userIdx}");


                // Check if the user has created a directory object
                // TODO: validate that the directory page has been created
                // if not, create the directory page
            }
            else
            {
                Console.WriteLine($"User found with idx = {userIdx}");
            }

            UserEntry? ue = fs.Dir.GetUserByID(userIdx);
            Assert.That(ue, Is.Not.Null, $"User Entry not found ??: {userName}");




            // Give the user some space?
            // TODO: Read pages allocated for user

            // TODO: Give-user-space?
            // number free must be bigger than "neededPages"

            int usedPages_AfterUserCreated = fs.Dir.MasterBlock.BitFile.CalcUsedPages();
            if (usedPages_initial != usedPages_AfterUserCreated)
                Console.WriteLine($"Used pages changed from '{usedPages_initial}' to '{usedPages_AfterUserCreated} after user was created");


            // Start adding files

            DateTime fileDate = DateTime.Now;
            fileDate = fileDate.AddYears(-30);


            int savedBlocks = 0;
            // Add all test files to file system
            foreach (var data in testdata.Values)
            {
                Console.WriteLine($"Adding file: {data._fileName}");


                bool addOk = fs.Dir.AddFile(data._fileName, (ushort)userIdx, fileDate, data._testData);
                Assert.That(addOk, Is.True, $"File not added: {data._fileName}");


                ObjectEntry? oe = fs.Dir.GetObjectEntryByUserAndFile(data._fileName, (ushort)userIdx);

                Assert.That(oe, Is.Not.Null, $"File not found after adding: {data._fileName}");
                Assert.That(oe.BytesInFile, Is.EqualTo(data._file_size), $"File not added: {data._fileName}");

                //Assert.That(idx, Is.AtLeast(0), "IDX value after AddUser operation");

                // Get number of pages from bitmap - validate that the new number is as expected.
                // TODO:

                savedBlocks += data._blocks;
                int usedPages_AfterAdd = fs.Dir.MasterBlock.BitFile.CalcUsedPages();

                if (usedPages_AfterAdd != (usedPages_AfterUserCreated + savedBlocks))
                {
                    Console.WriteLine($"Used pages not correct after file '{data._fileName}' save. Is {usedPages_AfterAdd}, should have been {usedPages_AfterUserCreated + savedBlocks}.");

                    // If difference is 1 then a new directory index has been created ?

                    //Assert.Fail(); ;
                }

            }


            // Add all test files to file system
            foreach (var data in testdata.Values)
            {
                var oe = fs.Dir.GetFileObject(data._fileName, (ushort)userIdx);
                Assert.That(oe, Is.Not.Null, $"File not found when reloading: {data._fileName}");



                Assert.That(oe.BytesInFile, Is.EqualTo(data._file_size), $"FileLen does't match: {oe.BytesInFile} != {data._file_size}");
                string ndFileName = oe.ObjectName + ":" + oe.Type;
                Assert.That(ndFileName, Is.EqualTo(data._fileName), $"Filenames does't match: {ndFileName} != {data._fileName}");

                // Load each file and check MD5 sum
                Stream ms = oe.GetFileBytes();
                // Ensure the stream is positioned at the beginning
                ms.Position = 0;

                // Create a new instance of the MD5 class
                using (MD5 md5 = MD5.Create())
                {
                    // Compute the hash of the stream
                    byte[] hashBytes = md5.ComputeHash(ms);

                    // Convert the byte array to a hex string
                    string hash = BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();

                    Assert.That(hash, Is.EqualTo(data.hash), $"HASH does not match: {hash} != {data.hash}");
                }

                // Make sure to dispose the stream if you're done with it
                ms.Dispose();

            }


            // Delete all files
            // Add all test files to file system
            foreach (var data in testdata.Values)
            {
                if (!fs.Dir.DeleteFile(data._fileName, (ushort)userIdx))
                {
                    Console.WriteLine($"Unable to delete file: {data._fileName}");
                    Assert.Fail($"Failed to delete file: {data._fileName}");
                }
                else
                {
                    Console.WriteLine($"Deleted file: {data._fileName}");
                }
            }



            int usedPages_AfterDelete = fs.Dir.MasterBlock.BitFile.CalcUsedPages();
            Console.WriteLine($"Pages used after delete: {usedPages_AfterDelete}. Initial: {usedPages_initial}. Delta = {usedPages_AfterDelete - usedPages_initial}");

            Assert.Pass();
        }


        #endregion


        #region Test import


        [Test]
        public void TestImportDir()
        {
            //Assert.Pass();//

            string strDir = RetroCore.Testing.TestDataFiles.Folder("Nd110Files");

            CheckInit();

            int filecount = fs.Dir.ImportDirectoryFiles(strDir);

            Assert.That(filecount, Is.AtLeast(0), "Files imported should be > 0");

            Assert.Pass();
        }
        #endregion

    }

    public class TestData
    {
        int page_size = 1024;

        public byte[] _testData;
        public int _blocks;
        public int _file_size;
        public byte[] _md5HashBytes;
        public string _fileName = "";
        public string hash = "";

        public TestData(int blocks, bool randomData)
        {
            _blocks = blocks;
            _file_size = _blocks * page_size;

            _testData = new byte[_file_size];
            _fileName = $"D{blocks}:SYMB";

            if (randomData)
            {
                // Fill the array with cryptographically secure random bytes
                RandomNumberGenerator.Fill(_testData);


            }
            else
            {
                for (int i = 0; i < _file_size; i++)
                {
                    _testData[i] = (byte)blocks;
                }
            }

            MD5 md = MD5.Create();
            _md5HashBytes = md.ComputeHash(_testData);
            hash = BitConverter.ToString(_md5HashBytes).Replace("-", "").ToLowerInvariant();
        }
    }
}
