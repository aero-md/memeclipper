using System.Diagnostics;
using System.Text;

namespace MemeClipper.Core.Processes;

/// <param name="ErrorTail">Fin de stderr, sans les lignes de progression.</param>
internal sealed record ProcessResult(int ExitCode, string Output, string ErrorTail);

internal sealed class ProcessCall(string executable, IEnumerable<string> arguments)
{
    public string Executable { get; } = executable;
    public IReadOnlyList<string> Arguments { get; } = [.. arguments];
    public string? WorkingDirectory { get; init; }
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>Quand il est fourni, stdout n'est pas accumulé.</summary>
    public Action<string>? OnOutputLine { get; init; }

    /// <summary>Rend true si la ligne est de la progression, à ne pas garder dans les détails d'erreur.</summary>
    public Func<string, bool>? OnErrorLine { get; init; }

    /// <summary>Écrit l'entrée standard, fermée ensuite. Le jeton tombe quand le processus se termine.</summary>
    public Func<Stream, CancellationToken, Task>? WriteInput { get; init; }

    /// <summary>Lit la sortie standard en binaire. Rendre la main avant la fin ferme le tuyau.</summary>
    public Func<Stream, CancellationToken, Task>? ReadOutput { get; init; }
}

internal static class ProcessRunner
{
    private const int ErrorTailLines = 60;

    public static async Task<ProcessResult> RunAsync(ProcessCall call, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(call.Executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = call.WorkingDirectory ?? "",
        };
        foreach (var argument in call.Arguments)
            info.ArgumentList.Add(argument);
        foreach (var (key, value) in call.Environment ?? new Dictionary<string, string>())
            info.Environment[key] = value;

        using var job = new JobObject();
        using var process = new Process { StartInfo = info };
        process.Start();
        var assigned = job.TryAssign(process);
        try
        {
            using var ended = new CancellationTokenSource();
            var feeding = FeedAsync(call.WriteInput, process.StandardInput, ended.Token);
            var output = new StringBuilder();
            var tail = new Queue<string>();
            var readOutput = call.ReadOutput is { } drain ? DrainAsync(drain, process.StandardOutput, ct) : ReadAsync(process.StandardOutput, line =>
            {
                if (call.OnOutputLine is { } handler) handler(line);
                else output.AppendLine(line);
            });
            var readError = ReadAsync(process.StandardError, line =>
            {
                if (string.IsNullOrWhiteSpace(line) || call.OnErrorLine?.Invoke(line) == true) return;
                tail.Enqueue(line);
                if (tail.Count > ErrorTailLines) tail.Dequeue();
            });

            await using (ct.Register(Kill).ConfigureAwait(false))
            {
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                // Un petit-enfant oublié garderait les tuyaux ouverts et la lecture ne finirait jamais.
                job.Terminate();
                await ended.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(readOutput, readError, feeding).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            return new(process.ExitCode, output.ToString(), string.Join('\n', tail));
        }
        finally
        {
            Kill();
            await job.WaitEmptyAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        void Kill()
        {
            job.Terminate();
            if (assigned) return;
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        }
    }

    private static async Task FeedAsync(Func<Stream, CancellationToken, Task>? write, StreamWriter input, CancellationToken ended)
    {
        try
        {
            await using (input.ConfigureAwait(false))
                if (write is not null) await write(input.BaseStream, ended).ConfigureAwait(false);
        }
        // Le processus est mort avant d'avoir tout lu : son code de sortie en dira plus.
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
    }

    private static async Task DrainAsync(Func<Stream, CancellationToken, Task> read, StreamReader output, CancellationToken ct)
    {
        await using var stream = output.BaseStream;
        await read(stream, ct).ConfigureAwait(false);
    }

    private static async Task ReadAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            onLine(line);
    }
}
