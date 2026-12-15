using BenchmarkDotNet.Running;

namespace Centaur.Benchmarks;

public static class Program
{
    // dotnet run -c Release --project tests/Centaur.Benchmarks -- --filter *History*
    public static void Main(string[] args) =>
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
}
