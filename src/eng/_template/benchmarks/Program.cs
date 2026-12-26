// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

namespace RetroCore.TEMPLATE.Benchmarks
{
    public class Program
    {
        public static void Main(string[] args)
        {
            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        }
    }

    [MemoryDiagnoser]
    public class TemplateBenchmarks
    {
        [Benchmark]
        public void Placeholder()
        {
            // Add benchmarks here
        }
    }
}
