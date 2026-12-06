using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Fluorite_Eye.Models;
using Fluorite_Eye.Services;

namespace Fluorite_Eye.Views;

public partial class NewProjectDialog : Window
{
    private bool _checkingInterpreter;
    private bool _browsing;

    public NewProjectDialog()
    {
        InitializeComponent();
        var interpreters = MiniLangProcess.FindOnPath().ToArray();
        Interpreters.ItemsSource = interpreters;
        Interpreters.SelectedIndex = interpreters.Length == 0 ? -1 : 0;
        CreateButton.IsEnabled = interpreters.Length != 0;
        InterpreterHint.Text = interpreters.Length == 0
            ? "MiniLang не найден в PATH. Добавьте папку с интерпретатором в PATH и перезапустите IDE."
            : "Доступные интерпретаторы найдены в PATH.";
        Opened += (_, _) => ProjectPath.Focus();
        Closing += (_, e) => e.Cancel = _checkingInterpreter || _browsing;
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (_checkingInterpreter || _browsing)
        {
            return;
        }

        _browsing = true;
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Выбрать папку проекта"
            });
            using var folder = folders.FirstOrDefault();
            if (folder is not null)
            {
                ProjectPath.Text = folder.TryGetLocalPath()
                    ?? throw new IOException("Выберите папку в локальной файловой системе.");
                ShowFeedback(null);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowFeedback(error.Message);
        }
        finally
        {
            _browsing = false;
        }
    }

    private async void OnCreate(object? sender, RoutedEventArgs e)
    {
        if (_checkingInterpreter || _browsing || Interpreters.SelectedItem is not string executable)
        {
            return;
        }

        var input = ProjectPath.Text;
        if (string.IsNullOrWhiteSpace(input) || !Path.IsPathFullyQualified(input))
        {
            ShowFeedback("Укажите полный путь к папке проекта.");
            ProjectPath.Focus();
            return;
        }

        NewProject? project = null;
        _checkingInterpreter = true;
        CreateButton.IsEnabled = false;
        ProjectPath.IsEnabled = Interpreters.IsEnabled = false;
        ShowFeedback("Проверяем интерпретатор MiniLang…");
        try
        {
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
            if (File.Exists(path))
            {
                ShowFeedback("По этому пути уже находится файл. Укажите папку проекта.");
                return;
            }

            var label = await MiniLangProcess.ReadLabelAsync(executable);
            project = new NewProject(path, new MiniLangInterpreter(executable, label));
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
                                      or Win32Exception or TimeoutException)
        {
            ShowFeedback(error.Message);
        }
        finally
        {
            _checkingInterpreter = false;
            CreateButton.IsEnabled = true;
            ProjectPath.IsEnabled = Interpreters.IsEnabled = true;
        }

        if (project is not null)
        {
            Close(project);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void ShowFeedback(string? message)
    {
        Feedback.Text = message;
        Feedback.IsVisible = !string.IsNullOrEmpty(message);
    }
}

internal sealed record NewProject(string Path, MiniLangInterpreter Interpreter);
