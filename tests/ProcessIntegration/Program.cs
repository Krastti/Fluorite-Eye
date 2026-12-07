using Fluorite_Eye.Services;

// Linux/macOS regression check, no interpreter or test packages required.
if (OperatingSystem.IsWindows())
    throw new PlatformNotSupportedException("Run this integration check on Linux/macOS (/bin/sh).");

var directory = Directory.CreateTempSubdirectory("fluorite-process-test-");
try
{
    var script = Path.Combine(directory.FullName, "interactive.sh");
    await File.WriteAllTextAsync(script, "printf 'Name: '; IFS= read -r name; printf 'Hello %s\\n' \"$name\"; printf 'Again: ' >&2; IFS= read -r second; printf '[%s]\\n' \"$second\"");
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var prompt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var received = "";
    var gate = new object();
    StreamWriter? input = null;
    var run = FluoraProcess.ExecuteAsync("/bin/sh", script, directory.FullName, timeout.Token,
        writer => input = writer, text =>
        {
            lock (gate)
            {
                received += text;
                if (received.Contains("Name: ")) prompt.TrySetResult();
                if (received.Contains("Again: ")) again.TrySetResult();
            }
            return Task.CompletedTask;
        });
    await prompt.Task.WaitAsync(timeout.Token);
    if (run.IsCompleted) throw new Exception("Process exited before input.");
    await input!.WriteLineAsync("Привет мир");
    await input.FlushAsync();
    await again.Task.WaitAsync(timeout.Token);
    await input.WriteLineAsync("");
    await input.FlushAsync();
    var result = await run;
    if (result.ExitCode != 0 || !result.StandardOutput.Contains("Hello Привет мир\n[]\n") || result.StandardError != "Again: ")
        throw new Exception($"Unexpected result: {result}");
    Console.WriteLine("PASS: live prompt without newline, stderr, Unicode input, empty second line.");

    await File.WriteAllTextAsync(script, "read -r value");
    using var cancel = new CancellationTokenSource();
    var waiting = FluoraProcess.ExecuteAsync("/bin/sh", script, directory.FullName, cancel.Token, _ => { });
    cancel.Cancel();
    try { await waiting; throw new Exception("Cancellation was ignored."); }
    catch (OperationCanceledException) { }
    Console.WriteLine("PASS: cancellation while waiting for input.");

    result = await FluoraProcess.ExecuteAsync("/bin/sh", script, directory.FullName, timeout.Token);
    if (result.ExitCode == 0) throw new Exception("Non-interactive invocation did not receive EOF.");
    Console.WriteLine("PASS: non-interactive checks still receive EOF.");
}
finally { directory.Delete(true); }

namespace Fluorite_Eye.Services
{
    // Only the path comparer is needed by the linked process service.
    internal static class InterpreterSettings
    {
        internal static StringComparer PathComparer => StringComparer.Ordinal;
    }
}
