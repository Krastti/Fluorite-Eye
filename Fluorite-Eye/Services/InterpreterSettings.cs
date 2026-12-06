using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Fluorite_Eye.Models;

namespace Fluorite_Eye.Services;

internal sealed class InterpreterSettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Fluorite-Eye", "interpreters.json");

    internal static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public MiniLangInterpreter[] Interpreters { get; init; } = [];
    public Dictionary<string, string> SelectedPaths { get; init; } = new(PathComparer);

    internal static InterpreterSettings Load()
    {
        try
        {
            using var stream = File.OpenRead(SettingsPath);
            return JsonSerializer.Deserialize<InterpreterSettings>(stream) ?? new();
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
