using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Fluorite_Eye.Models;

namespace Fluorite_Eye.Services;

internal sealed class InterpreterSettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Fluorite-Eye", "interpreters.json");

    internal static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public FluoraInterpreter[] Interpreters { get; init; } = [];
    public Dictionary<string, string> SelectedPaths { get; init; } = new(PathComparer);

    internal static InterpreterSettings Load()
    {
        try
        {
            using var stream = File.OpenRead(SettingsPath);
            var settings = JsonSerializer.Deserialize<InterpreterSettings>(stream);
            var selectedPaths = new Dictionary<string, string>(PathComparer);
            foreach (var (project, interpreter) in settings?.SelectedPaths ?? [])
            {
                if (!string.IsNullOrWhiteSpace(interpreter))
                {
                    selectedPaths.TryAdd(project, interpreter);
                }
            }

            return new InterpreterSettings
            {
                Interpreters = (settings?.Interpreters ?? [])
                    .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Path) &&
                        !item.Path.Contains('\0') && Path.IsPathFullyQualified(item.Path) &&
                        !string.IsNullOrWhiteSpace(item.Label))
                    .Select(item => item.Label.StartsWith("MiniLang ", StringComparison.OrdinalIgnoreCase)
                        ? item with { Label = "Fluora " + item.Label[9..] }
                        : item)
                    .DistinctBy(item => item.Path, PathComparer)
                    .ToArray(),
                SelectedPaths = selectedPaths
            };
        }
        catch (FileNotFoundException)
        {
            return new();
        }
        catch (DirectoryNotFoundException)
        {
            return new();
        }
    }

    internal void Save()
    {
        var directory = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(directory);
        // Заменяем настройки после полной записи JSON, чтобы при сбое сохранился предыдущий файл.
        var temporaryPath = Path.Combine(directory, $"interpreters-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = File.Create(temporaryPath))
            {
                JsonSerializer.Serialize(stream, this);
            }

            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
