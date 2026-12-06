using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fluorite_Eye.Models;
using Fluorite_Eye.Services;

namespace Fluorite_Eye.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private const string Example = """
        print "Hello world!"
        """;

    private InterpreterSettings _interpreterSettings = new();

    public MainViewModel()
    {
        var example = CreateExampleDocument();
        ProjectRoots.Add(ProjectNode.ForExample(example.Name));
        Documents.Add(example);
        ActiveDocument = example;

        try
        {
            _interpreterSettings = InterpreterSettings.Load();
            RestoreInterpreter();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Status = $"Не удалось прочитать настройки MiniLang: {error.Message}";
        }
    }

    public ObservableCollection<EditorDocument> Documents { get; } = [];
    public ObservableCollection<ProjectNode> ProjectRoots { get; } = [];
    public bool CanRefreshProject => ProjectRoots[0].Path is not null;
    public bool HasActiveDocument => ActiveDocument is not null;
    public bool CanRun => HasActiveDocument && !IsRunning;
    public IReadOnlyList<MiniLangInterpreter> Interpreters => _interpreterSettings.Interpreters;
    public string InterpreterLabel => SelectedInterpreter?.Label ?? "MiniLang: не выбран";
    public string InterpreterPath => SelectedInterpreter?.Path ?? "Выбрать интерпретатор MiniLang";

    // Пустой ключ хранит выбор интерпретатора для работы без открытой папки проекта.
    private string ProjectKey => ProjectRoots[0].Path ?? "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveDocument))]
    [NotifyPropertyChangedFor(nameof(CanRun))]
    public partial EditorDocument? ActiveDocument { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InterpreterLabel), nameof(InterpreterPath))]
    public partial MiniLangInterpreter? SelectedInterpreter { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRun))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial string ProjectName { get; set; } = "Пример";

    [ObservableProperty]
    public partial string Output { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "Готово";

    [ObservableProperty]
    public partial bool IsProjectVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsOutputVisible { get; set; } = true;

    public static EditorDocument CreateExampleDocument() => new("Program.mini", Example + "\n");

    public void OpenProject(string path)
    {
        var root = ProjectNode.ForDirectory(path);
        root.IsExpanded = true;
        ProjectRoots[0] = root;
        ProjectName = root.Name;
        IsProjectVisible = true;
        RestoreInterpreter();
        OnPropertyChanged(nameof(CanRefreshProject));
    }

    public async Task AddInterpreterAsync(string path)
    {
        path = Path.GetFullPath(path);
        var interpreter = new MiniLangInterpreter(path, await MiniLangProcess.ReadLabelAsync(path));
        SelectInterpreter(interpreter);
    }

    public void SelectInterpreter(MiniLangInterpreter interpreter)
    {
        var existing = Interpreters.Any(item => InterpreterSettings.PathComparer.Equals(item.Path, interpreter.Path));
        var next = new InterpreterSettings
        {
            Interpreters = existing
                ? Interpreters.Select(item => InterpreterSettings.PathComparer.Equals(item.Path, interpreter.Path)
                    ? interpreter : item).ToArray()
                : [..Interpreters, interpreter],
            SelectedPaths = new Dictionary<string, string>(
                _interpreterSettings.SelectedPaths, InterpreterSettings.PathComparer)
            {
                [ProjectKey] = interpreter.Path
            }
        };
        // Обновляем выбранный интерпретатор в интерфейсе после успешной записи настроек.
        next.Save();
        _interpreterSettings = next;
        SelectedInterpreter = interpreter;
        Status = $"Выбран {interpreter.Label}";
    }

    public async Task RunCodeAsync(EditorDocument document, CancellationToken cancellationToken)
    {
        if (IsRunning || document.FilePath is not { } path || SelectedInterpreter is not { } interpreter)
        {
            return;
        }

        IsRunning = true;
        IsOutputVisible = true;
        var heading = $"{interpreter.Label}  •  {document.Name}";
        Output = heading;
        Status = $"Выполняется {document.Name}…";
        try
        {
            var result = await MiniLangProcess.ExecuteAsync(
                interpreter.Path, path, Path.GetDirectoryName(path)!, cancellationToken);
            Output = $"{heading}\n\n{result.StandardOutput}";
            if (!string.IsNullOrEmpty(result.StandardError))
            {
                Output = $"{Output.TrimEnd()}\n\n{result.StandardError}";
            }

            Status = result.ExitCode == 0 ? "Выполнение завершено" : $"Код завершения: {result.ExitCode}";
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Output = $"{heading}\n\n{interpreter.Path}\n{error.Message}";
            Status = "Не удалось запустить MiniLang";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = "Выполнение остановлено";
        }
        finally
        {
            IsRunning = false;
        }
    }

    private void RestoreInterpreter()
    {
        var path = _interpreterSettings.SelectedPaths
            .FirstOrDefault(entry => InterpreterSettings.PathComparer.Equals(entry.Key, ProjectKey)).Value;
        SelectedInterpreter = Interpreters.FirstOrDefault(
            interpreter => InterpreterSettings.PathComparer.Equals(interpreter.Path, path));
    }

    [RelayCommand]
    private void ClearOutput() => Output = "";
}
