using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Fluorite_Eye.Services;

internal sealed class ProjectHistory
{
    private static readonly string HistoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Fluorite-Eye", "recent-projects.json");

    internal string[] Paths { get; private set; } = [];

    internal void Load()
    {
        try
        {
            using var stream = File.OpenRead(HistoryPath);
            Paths = (JsonSerializer.Deserialize<string[]>(stream) ?? [])
                .Where(path => path is not null && Path.IsPathFullyQualified(path))
                .Distinct(InterpreterSettings.PathComparer)
                .ToArray();
        }
        catch (FileNotFoundException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    internal void Record(string path)
    {
        var next = Paths
            .Where(item => !InterpreterSettings.PathComparer.Equals(item, path))
            .Prepend(path)
            .Take(12)
            .ToArray();

        Paths = next;
        var directory = Path.GetDirectoryName(HistoryPath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $"recent-projects-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = File.Create(temporaryPath))
            {
                JsonSerializer.Serialize(stream, next);
            }

            File.Move(temporaryPath, HistoryPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
