using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Fluorite_Eye.Views;

public partial class NewFileDialog : Window
{
    private readonly string? _projectPath;
    private readonly IReadOnlySet<string>? _openPaths;

    public NewFileDialog()
    {
        InitializeComponent();
        Opened += (_, _) => FileName.Focus();
    }

    internal NewFileDialog(string projectPath, IReadOnlySet<string> openPaths) : this()
    {
        _projectPath = projectPath;
        _openPaths = openPaths;
    }

    private void OnCreate(object? sender, RoutedEventArgs e)
    {
        if (_projectPath is null || _openPaths is null)
        {
            return;
        }

        var name = FileName.Text?.Trim() ?? "";
        if (name.Length == 0 || name is "." or ".." || name.Contains('\\') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            (OperatingSystem.IsWindows() && name.EndsWith('.')))
        {
            ShowFeedback("Введите имя файла без пути.");
            return;
        }

        var path = Path.Combine(_projectPath, name);
        if (_openPaths.Contains(path))
        {
            ShowFeedback("Файл с таким именем уже открыт.");
            return;
        }

        try
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        }
        catch (IOException) when (Path.Exists(path))
        {
            ShowFeedback("В корне проекта уже есть файл или папка с таким именем.");
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ShowFeedback($"Не удалось создать файл. {error.Message}");
            return;
        }

        Close(path);
    }

    private void ShowFeedback(string message)
    {
        Feedback.Text = message;
        Feedback.IsVisible = true;
        FileName.Focus();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
