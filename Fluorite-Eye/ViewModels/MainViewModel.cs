using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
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

    private StreamWriter? _standardInput;
    private bool _sendingInput;

    [ObservableProperty]
    public partial string ConsoleInput { get; set; } = "";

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
            Status = $"Не удалось прочитать настройки Fluora: {error.Message}";
        }
    }

    public ObservableCollection<EditorDocument> Documents { get; } = [];
    public ObservableCollection<ProjectNode> ProjectRoots { get; } = [];
    public bool CanRefreshProject => ProjectRoots[0].Path is not null;
    public bool HasActiveDocument => ActiveDocument is not null;
    public bool CanRun => HasActiveDocument && !IsRunning;
    public IReadOnlyList<FluoraInterpreter> Interpreters => _interpreterSettings.Interpreters;
    public string InterpreterLabel => SelectedInterpreter?.Label ?? "Fluora: не выбран";
    public string InterpreterPath => SelectedInterpreter?.Path ?? "Выбрать интерпретатор Fluora";

    // Пустой ключ хранит выбор интерпретатора для работы без открытой папки проекта.
    private string ProjectKey => ProjectRoots[0].Path ?? "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveDocument))]
    [NotifyPropertyChangedFor(nameof(CanRun))]
    public partial EditorDocument? ActiveDocument { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InterpreterLabel), nameof(InterpreterPath))]
    public partial FluoraInterpreter? SelectedInterpreter { get; private set; }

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

    public static EditorDocument CreateExampleDocument() => new("Program.flu", Example + "\n");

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
        var interpreter = new FluoraInterpreter(path, await FluoraProcess.ReadLabelAsync(path));
        SelectInterpreter(interpreter);
    }

    public void SelectInterpreter(FluoraInterpreter interpreter)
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
        Output = heading + "\n\n";
        ConsoleInput = "";
        Status = $"Выполняется {document.Name}…";
        try
        {
            var result = await FluoraProcess.ExecuteAsync(
                interpreter.Path, path, Path.GetDirectoryName(path)!, cancellationToken,
                inputReady: writer => _standardInput = writer,
                outputReceived: async text => await Dispatcher.UIThread.InvokeAsync(() => Output += text));

            Status = result.ExitCode == 0 ? "Выполнение завершено" : $"Код завершения: {result.ExitCode}";
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Output = $"{heading}\n\n{interpreter.Path}\n{error.Message}";
            Status = "Не удалось запустить Fluora";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = "Выполнение остановлено";
        }
        finally
        {
            _standardInput = null;
            ConsoleInput = "";
            IsRunning = false;
        }
    }

    public async Task SendConsoleInputAsync()
    {
        if (_standardInput is not { } writer || !IsRunning || _sendingInput)
            return;

        var text = ConsoleInput;
        ConsoleInput = "";
        _sendingInput = true;
        try
        {
            Output += text + "\n";
            await writer.WriteLineAsync(text);
            await writer.FlushAsync();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Status = $"Не удалось отправить ввод: {error.Message}";
        }
        finally
        {
            _sendingInput = false;
        }
    }

    private void RestoreInterpreter()
    {
        SelectedInterpreter = _interpreterSettings.SelectedPaths.TryGetValue(ProjectKey, out var path)
            ? Interpreters.FirstOrDefault(interpreter => InterpreterSettings.PathComparer.Equals(interpreter.Path, path))
            : null;
    }

    [RelayCommand]
    private void ClearOutput() => Output = "";
}
