using System.Text;
using BenchmarkDotNet.Attributes;
using Centaur.Core.Terminal;

namespace Centaur.Benchmarks;

/// <summary>
/// Output throughput: 1 MB of each kind of output a shell produces, fed through the parser in
/// the 4 KB slices the read loop hands it. Scrollback is on and full-sized, as in a pane.
/// </summary>
[MemoryDiagnoser]
public class ParserThroughputBenchmarks
{
    const int targetBytes = 1 << 20;
    const int slice = 4096;

    byte[] plain = null!;
    byte[] colored = null!;
    byte[] truecolor = null!;
    byte[] unicode = null!;

    [GlobalSetup]
    public void Setup()
    {
        plain = Repeat(i =>
            $"line {i, 6} of plain output from a build tool, padded to eighty-ish\r\n"
        );
        colored = Repeat(i =>
            $"\e[01;34mfolder-{i}\e[0m  \e[01;32mrun-{i}.exe\e[0m  file-{i}.txt  \e[01;36mlink-{i}\e[0m\r\n"
        );
        truecolor = Repeat(i =>
        {
            var line = new StringBuilder();
            for (var x = 0; x < 80; x++)
            {
                line.Append(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"\e[38;2;{(x * 3) % 256};{(i * 7) % 256};{(x + i) % 256}m█"
                );
            }

            return line.Append("\e[0m\r\n").ToString();
        });
        unicode = Repeat(i => $"│ ✔ ünïcødé ─ проверка ─ 検査 {i, 6} │\r\n");
    }

    static byte[] Repeat(Func<int, string> line)
    {
        var output = new StringBuilder();
        for (var i = 0; output.Length < targetBytes; i++)
        {
            output.Append(line(i));
        }

        return Encoding.UTF8.GetBytes(output.ToString());
    }

    static void Feed(byte[] data)
    {
        var parser = new VtParser(new ScreenBuffer(120, 40), CatppuccinThemes.Macchiato);
        for (var offset = 0; offset < data.Length; offset += slice)
        {
            parser.Process(data.AsSpan(offset, Math.Min(slice, data.Length - offset)));
        }
    }

    [Benchmark]
    public void PlainText() => Feed(plain);

    [Benchmark]
    public void ColoredListing() => Feed(colored);

    [Benchmark]
    public void TruecolorPerCell() => Feed(truecolor);

    [Benchmark]
    public void UnicodeBoxDrawing() => Feed(unicode);
}
