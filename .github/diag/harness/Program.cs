// TEMPORARY diagnostic: the steps of TimedTenet.RunAsync with a timestamp after each one.
using System.Diagnostics;

var payload = File.ReadAllBytes(args[0]);
var folder = args[1];
var ballast = new List<byte[]>();
for (var i = 0; i < int.Parse(args[2]); i++) { var block = new byte[1 << 20]; Array.Fill(block, (byte)i); ballast.Add(block); }
var programs = args[3..];
var ms = 1000.0 / Stopwatch.Frequency;
for (var block = 0; block < 4; block++)
{
    foreach (var program in programs)
    {
        var rows = new List<double[]>();
        for (var run = block == 0 ? -2 : 0; run < 20; run++)
        {
            var info = new ProcessStartInfo(program) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = folder };
            info.Environment["XDG_CONFIG_HOME"] = folder;
            info.Environment["SHIM_MARKS"] = "1";
            foreach (var a in new[] { "hook", "claude-code", "post-tool-use" }) info.ArgumentList.Add(a);
            var t0 = Stopwatch.GetTimestamp();
            using var process = Process.Start(info)!;
            var started = Stopwatch.GetTimestamp();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.StandardInput.BaseStream.WriteAsync(payload);
            process.StandardInput.Close();
            await process.WaitForExitAsync();
            await output;
            var text = await error;
            var end = Stopwatch.GetTimestamp();
            var marks = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Skip(1).Select(long.Parse).ToArray();
            var main = marks[0];
            var done = marks[^1];
            if (run >= 0) rows.Add([(end - t0) * ms, (started - t0) * ms, (main - t0) * ms, (done - main) * ms, (end - done) * ms]);
        }
        string S(int c) { var v = rows.Select(r => r[c]).Order().ToArray(); return $"{(v[9] + v[10]) / 2,6:0.0}/{v[18],6:0.0}"; }
        Console.WriteLine($"block {block} {Path.GetFileName(Path.GetDirectoryName(program)),-6} median/p95 ms: total {S(0)} | Process.Start call {S(1)} | t0->child Main {S(2)} | inside child {S(3)} | child end->harness done {S(4)}");
    }
}
GC.KeepAlive(ballast);
