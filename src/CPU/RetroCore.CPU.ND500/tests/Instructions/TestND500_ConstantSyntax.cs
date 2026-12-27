using System;
using NUnit.Framework;
using RetroCore.CPU.ND500.Assembler;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    [TestFixture]
    [Category("ND500")]
    [Category("Assembler")]
    [Category("Syntax")]
    public class TestND500_ConstantSyntax
    {
        [Test]
        public void Test_Constant_With_Dollar_Prefix()
        {
            // $ prefix should produce CONSTANT mode (0xCD/0xCE/0xCF)
            var result = ND500Assembler.AssembleSingleStatement("W1 := $100");
            
            Assert.That(result.Success, Is.True, "Assembly should succeed");
            Assert.That(result.Bytes.Length, Is.GreaterThan(0), "Should produce bytes");
            
            // Check for CONSTANT addressing mode (0xCD-0xCF range)
            var addrMode = result.Bytes[1];
            Assert.That(addrMode, Is.InRange((byte)0xCD, (byte)0xCF), 
                $"Should use CONSTANT mode (0xCD-0xCF), got 0x{addrMode:X2}");
                
            Console.WriteLine($"W1 := $100 => {string.Join(" ", result.Bytes.Select(b => $"{b:X2}"))}");
        }
        
        [Test]
        public void Test_Absolute_Without_Dollar_Prefix()
        {
            // Bare number should produce ABSOLUTE mode (0xC4)
            var result = ND500Assembler.AssembleSingleStatement("W1 := 0x2000");
            
            Assert.That(result.Success, Is.True, "Assembly should succeed");
            Assert.That(result.Bytes.Length, Is.GreaterThan(0), "Should produce bytes");
            
            // Check for ABSOLUTE addressing mode (0xC4)
            var addrMode = result.Bytes[1];
            Assert.That(addrMode, Is.EqualTo((byte)0xC4), 
                $"Should use ABSOLUTE mode (0xC4), got 0x{addrMode:X2}");
                
            Console.WriteLine($"W1 := 0x2000 => {string.Join(" ", result.Bytes.Select(b => $"{b:X2}"))}");
        }
        
        [Test]
        public void Test_Constant_Hex_With_Dollar()
        {
            var result = ND500Assembler.AssembleSingleStatement("W1 := $0x1234");
            
            Assert.That(result.Success, Is.True, "Assembly should succeed");
            
            var addrMode = result.Bytes[1];
            Assert.That(addrMode, Is.InRange((byte)0xCD, (byte)0xCF), 
                $"Should use CONSTANT mode, got 0x{addrMode:X2}");
                
            Console.WriteLine($"W1 := $0x1234 => {string.Join(" ", result.Bytes.Select(b => $"{b:X2}"))}");
        }
        
        [Test]
        public void Test_Decimal_Absolute()
        {
            var result = ND500Assembler.AssembleSingleStatement("W1 := 100");
            
            Assert.That(result.Success, Is.True, "Assembly should succeed");
            
            var addrMode = result.Bytes[1];
            Assert.That(addrMode, Is.EqualTo((byte)0xC4), 
                $"Should use ABSOLUTE mode, got 0x{addrMode:X2}");
                
            Console.WriteLine($"W1 := 100 => {string.Join(" ", result.Bytes.Select(b => $"{b:X2}"))}");
        }
    }
}
