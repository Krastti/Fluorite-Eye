using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Fluorite_Eye.Services;

internal static class FluoraProcess
{
    internal static IEnumerable<string> FindOnPath()
    {
        var searchPath = Environment.GetEnvironmentVariable("PATH") ?? "";
        var names = OperatingSystem.IsWindows()
            ? new[] { "fluora.exe", "Fluora.exe", "mini.exe", "minilang.exe", "MiniLangCpp.exe" }
            : new[] { "fluora", "Fluora", "mini", "minilang", "MiniLang", "MiniLangCpp", "minilangcpp" };
        var seen = new HashSet<string>(InterpreterSettings.PathComparer);
        foreach (var entry in searchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var directory = entry.Trim('"');
            if (!Path.IsPathFullyQualified(directory))
            {
                continue;
            }

            try
            {
                directory = Path.GetFullPath(directory);
            }
            catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException)
            {
                continue;
            }

            foreach (var name in names)
            {
                var path = Path.Combine(directory, name);
                if (seen.Add(path) && IsExecutable(path))
                {
                    yield return path;
                }
            }
        }
    }

    private static bool IsExecutable(string path)
    {
        try
        {
            return File.Exists(path) && (OperatingSystem.IsWindows() ||
                (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute |
                    UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static async Task<string> ReadLabelAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            var directory = Path.GetDirectoryName(path)!;
            var result = await ExecuteAsync(path, "--version", directory, timeout.Token);
            var version = result.StandardOutput.Trim();
            if (result.ExitCode == 0 && version.Length <= 80 && !version.Contains('\n') && !version.Contains('\r')
                && (version.StartsWith("Fluora ", StringComparison.OrdinalIgnoreCase) ||
                    version.StartsWith("MiniLang ", StringComparison.OrdinalIgnoreCase)))
            {
                return "Fluora " + version[(version.IndexOf(' ') + 1)..];
            }

            // Старые сборки принимают --version за имя исходного файла. Их проверяем запуском короткого скрипта.
            await CheckScriptAsync(path, timeout.Token);
            if (result.ExitCode == 0 && version.Length is > 0 and <= 80 && !version.Contains('\n') &&
                !version.Contains('\r'))
            {
                return $"Fluora {version}";
            }

            var label = Path.GetFileName(directory);
            if (label == "bin")
            {
                label = Directory.GetParent(directory)?.Name;
            }

            return $"Fluora ({(string.IsNullOrEmpty(label) ? Path.GetFileName(path) : label)})";
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException("Истекло время проверки Fluora.");
        }
    }

    private static async Task CheckScriptAsync(string executable, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory("fluorite-fluora-");
        try
        {
            var path = Path.Combine(directory.FullName, "check.flu");
            var marker = Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(path, $"print \"{marker}\"\n", cancellationToken);
            var result = await ExecuteAsync(executable, path, directory.FullName, cancellationToken);
            if (result.ExitCode != 0 || result.StandardOutput.Trim() != marker)
            {
                throw new IOException("Выбранный файл не смог выполнить проверочный скрипт Fluora.");
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    internal static async Task<Result> ExecuteAsync(
        string executable, string argument, string workingDirectory, CancellationToken cancellationToken,
        Action<StreamWriter>? inputReady = null, Func<string, Task>? outputReceived = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new IOException("Не удалось запустить интерпретатор.");
        var stopResult = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Запрашиваем завершение сразу, в том числе при закрытии последнего окна IDE.
        using var stopProcess = cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception error) when ((error is InvalidOperationException or Win32Exception) && process.HasExited)
            {
                // Процесс успел завершиться до отмены.
            }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception or AggregateException)
            {
                stopResult.SetResult(error);
                return;
            }

            stopResult.SetResult(null);
        });
        try
        {
            // Проверки версии работают без ввода; при запуске программы поток остаётся открытым.
            if (inputReady is null)
                process.StandardInput.Close();
            else
                inputReady(process.StandardInput);
            // Читаем вывод и ошибки одновременно, иначе переполненный буфер одного из потоков может остановить процесс.
            var output = ReadOutputAsync(process.StandardOutput, outputReceived, cancellationToken);
            var errors = ReadOutputAsync(process.StandardError, outputReceived, cancellationToken);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            return new Result(process.ExitCode, await output, await errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (await stopResult.Task is { } stopError)
            {
                throw new IOException($"Не удалось остановить Fluora: {stopError.Message}", stopError);
            }

            await process.WaitForExitAsync();
            throw;
        }
    }

    private static async Task<string> ReadOutputAsync(
        StreamReader reader, Func<string, Task>? received, CancellationToken cancellationToken)
    {
        var result = new System.Text.StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) != 0)
        {
            var text = new string(buffer, 0, count);
            result.Append(text);
            if (received is not null)
                await received(text);
        }
        return result.ToString();
    }

    internal sealed record Result(int ExitCode, string StandardOutput, string StandardError);
}
