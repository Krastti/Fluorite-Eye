using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Fluorite_Eye.Views;

public partial class HomePage : UserControl
{
    public HomePage()
    {
        InitializeComponent();
    }

    internal event EventHandler? CreateRequested;
    internal event EventHandler? OpenFolderRequested;
    internal event EventHandler<string>? RecentProjectRequested;
    internal event EventHandler? ResumeRequested;

    internal void UpdateProjects(IEnumerable<string> paths, bool canResume)
    {
        var projects = paths.Select(path => new RecentProject(
            Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path,
            path)).ToArray();
        RecentProjects.ItemsSource = projects;
        EmptyMessage.IsVisible = projects.Length == 0;
        ResumeButton.IsVisible = canResume;
    }

    internal void ShowFeedback(string? message)
    {
        Feedback.Text = message;
        Feedback.IsVisible = !string.IsNullOrEmpty(message);
    }

    private void OnCreate(object? sender, RoutedEventArgs e) => CreateRequested?.Invoke(this, EventArgs.Empty);
    private void OnOpenFolder(object? sender, RoutedEventArgs e) => OpenFolderRequested?.Invoke(this, EventArgs.Empty);
    private void OnResume(object? sender, RoutedEventArgs e) => ResumeRequested?.Invoke(this, EventArgs.Empty);

    private void OnRecent(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RecentProject project })
        {
            RecentProjectRequested?.Invoke(this, project.Path);
        }
    }
}

internal sealed record RecentProject(string Name, string Path);
