using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using Fluorite_Eye.Models;
using Fluorite_Eye.Services;
using Fluorite_Eye.ViewModels;

namespace Fluorite_Eye.Views;

public partial class MainWindow : Window
{
    private static readonly StringComparer FilePathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly GridLength _islandGap;
    private readonly CancellationTokenSource _windowLifetime = new();
    private readonly ProjectHistory _projectHistory = new();
    private MainViewModel? _viewModel;
    private EditorDocument? _editorDocument;
    private bool _operationInProgress;
    private bool _canClose;
    private int _untitledCount;
    private GridLength _projectWidth = new(252);
    private GridLength _outputHeight = new(172);

    public MainWindow()
    {
        InitializeComponent();
        _islandGap = WorkspaceLayout.ColumnDefinitions[1].Width;
        Editor.Options.HighlightCurrentLine = true;
        Editor.TextArea.TextView.CurrentLineBackground = (IBrush)this.FindResource("EditorLineBrush")!;
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent);
        Editor.TextArea.SelectionBrush = (IBrush)this.FindResource("EditorSelectionBrush")!;
        Editor.TextArea.CaretBrush = (IBrush)this.FindResource("AccentBrush")!;
        Editor.TextArea.Caret.PositionChanged += (_, _) => UpdateCaretStatus();
        Editor.SyntaxDiagnosticsChanged += (_, _) => UpdateProblems();
        DataContextChanged += OnDataContextChanged;
        StartPage.CreateRequested += OnCreateProject;
        StartPage.OpenFolderRequested += (_, _) => OnOpenFolder(this, new RoutedEventArgs());
        StartPage.RecentProjectRequested += async (_, path) => await RunFileOperationAsync(() => OpenFromHomeAsync(path));
        StartPage.ResumeRequested += (_, _) => ShowWorkspace();
        Opened += OnStartup;
        Closing += OnWindowClosing;
        Closed += (_, _) =>
        {
            _windowLifetime.Cancel();
            _windowLifetime.Dispose();
        };
        EditorTabs.AddHandler(PointerReleasedEvent, OnTabPointerReleased, RoutingStrategies.Bubble,
            handledEventsToo: true);
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
    }

    private void OnStartup(object? sender, EventArgs e)
    {
        try
        {
            _projectHistory.Load();
            if (_projectHistory.Paths.FirstOrDefault() is { } path)
            {
                EnsureProjectExists(path);
                var viewModel = _viewModel!;
                viewModel.OpenProject(path);
                viewModel.ActiveDocument = null;
                viewModel.Documents.Clear();
                viewModel.Status = $"Открыт проект {viewModel.ProjectName}";
                ShowWorkspace();
                return;
            }
        }
        catch (Exception error) when (IsFileError(error) || error is JsonException)
        {
            StartPage.ShowFeedback($"Не удалось восстановить последний проект. {error.Message}");
        }

        StartPage.UpdateProjects(_projectHistory.Paths, canResume: false);
    }

    private void OnShowHome(object? sender, RoutedEventArgs e)
    {
        if (_operationInProgress)
        {
            return;
        }

        StartPage.UpdateProjects(_projectHistory.Paths, canResume: true);
        StartPage.ShowFeedback(null);
        WorkspaceHeader.IsVisible = WorkspaceBody.IsVisible = WorkspaceStatus.IsVisible = false;
        StartPage.IsVisible = true;
    }

    private void ShowWorkspace()
    {
        StartPage.IsVisible = false;
        WorkspaceHeader.IsVisible = WorkspaceBody.IsVisible = WorkspaceStatus.IsVisible = true;
        Editor.TextArea.Focus();
    }

    private async void OnCreateProject(object? sender, EventArgs e) => await RunFileOperationAsync(async () =>
    {
        StartPage.ShowFeedback(null);
        if (await new NewProjectDialog().ShowDialog<NewProject?>(this) is { } project)
        {
            await OpenFromHomeAsync(project.Path, project.Interpreter);
        }
    });

    private async Task OpenFromHomeAsync(string path, FluoraInterpreter? interpreter = null)
    {
        var current = _viewModel!;
        var sameProject = FilePathComparer.Equals(path, current.ProjectRoots[0].Path);
        if (!sameProject)
        {
            if (current.IsRunning)
            {
                StartPage.ShowFeedback("Дождитесь завершения выполнения Fluora перед сменой проекта.");
                return;
            }

            foreach (var document in current.Documents.Where(document => document.IsModified).ToArray())
            {
                if (!await ConfirmCloseAsync(document))
                {
                    return;
                }
            }
        }

        if (interpreter is not null)
        {
            Directory.CreateDirectory(path);
        }

        EnsureProjectExists(path);
        var next = sameProject ? current : new MainViewModel();
        if (!sameProject)
        {
            next.OpenProject(path);
            next.ActiveDocument = null;
            next.Documents.Clear();
        }

        if (interpreter is not null)
        {
            next.SelectInterpreter(interpreter);
        }

        DataContext = next;
        ShowWorkspace();
        RecordOpenedProject(path);
    }

    private static void EnsureProjectExists(string path)
    {
        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException($"Папка проекта недоступна: {path}");
        }

        using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
        entries.MoveNext();
    }

    private void RecordOpenedProject(string path)
    {
        try
        {
            _projectHistory.Record(path);
            _viewModel!.Status = $"Открыт проект {_viewModel.ProjectName}";
        }
        catch (Exception error) when (IsFileError(error))
        {
            _viewModel!.Status = $"Не удалось сохранить недавний проект: {error.Message}";
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = DataContext as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
            ShowDocument(_viewModel.ActiveDocument);
            ApplyPanelVisibility();
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.ActiveDocument):
                ShowDocument(_viewModel!.ActiveDocument);
                break;
            case nameof(MainViewModel.IsProjectVisible):
            case nameof(MainViewModel.IsOutputVisible):
                ApplyPanelVisibility();
                break;
        }
    }

    private void ShowDocument(EditorDocument? document)
    {
        if (ReferenceEquals(_editorDocument, document))
        {
            return;
        }

        if (_editorDocument is { } previous)
        {
            previous.CaretOffset = Editor.CaretOffset;
            previous.HorizontalOffset = Editor.HorizontalOffset;
            previous.VerticalOffset = Editor.VerticalOffset;
            previous.PropertyChanged -= OnDocumentChanged;
        }

        _editorDocument = document;
        Editor.Document = document?.Document ?? new TextDocument();
        UpdateDocumentPresentation();
        UpdateCaretStatus();

        if (document is not null)
        {
            document.PropertyChanged += OnDocumentChanged;
            Editor.CaretOffset = Math.Min(document.CaretOffset, document.Document.TextLength);

            // Восстанавливаем прокрутку после пересчёта разметки, если вкладка ещё активна.
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_editorDocument, document))
                {
                    Editor.ScrollToHorizontalOffset(document.HorizontalOffset);
                    Editor.ScrollToVerticalOffset(document.VerticalOffset);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorDocument.Name))
        {
            UpdateDocumentPresentation();
        }
    }

    private void UpdateDocumentPresentation()
    {
        var extension = _editorDocument?.Extension.ToLowerInvariant() ?? "";
        var isMini = extension == FluoraLanguage.Extension;
        var highlighting = isMini
            ? FluoraLanguage.Highlighting
            : HighlightingManager.Instance.GetDefinitionByExtension(extension == ".axaml" ? ".xaml" : extension);
        Editor.EnableMiniSupport(isMini);
        Editor.SyntaxHighlighting = highlighting;
        FileTypeStatus.Text = extension switch
        {
            ".cs" => "C#",
            ".axaml" or ".xaml" => "XAML",
            "" => "Текст",
            _ => highlighting?.Name ?? extension[1..].ToUpperInvariant()
        };
        UpdateProblems();
    }

    private void UpdateProblems()
    {
        var document = _editorDocument;
        var isMini = document is not null &&
                     string.Equals(document.Extension, FluoraLanguage.Extension, StringComparison.OrdinalIgnoreCase);
        var problems = isMini
            ? Editor.SyntaxErrors.Select(error =>
            {
                var location = Editor.Document.GetLocation(error.Offset);
                return new MiniProblem(error.Offset, location.Line, location.Column, error.Message);
            }).ToArray()
            : [];
        ProblemsList.ItemsSource = problems;
        ProblemsList.IsVisible = problems.Length != 0;
        ProblemsFile.Text = isMini ? document!.Name : null;
        ProblemsFile.IsVisible = isMini;
        ProblemsStatus.IsVisible = problems.Length == 0;
        ProblemsStatus.Text = !isMini ? "Откройте файл Fluora (.flu)."
            : Editor.IsCheckingSyntax ? "Проверка синтаксиса…"
            : "Синтаксических ошибок нет.";
    }

    private void OnProblemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source &&
            (source as ListBoxItem ?? source.FindAncestorOfType<ListBoxItem>())?.DataContext is MiniProblem problem)
        {
            GoToProblem(problem);
        }
    }

    private void OnProblemKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ProblemsList.SelectedItem is MiniProblem problem)
        {
            e.Handled = true;
            GoToProblem(problem);
        }
    }

    private void GoToProblem(MiniProblem problem)
    {
        if (!ProblemsList.Items.Contains(problem))
        {
            return;
        }

        Editor.Select(problem.Offset, 0);
        Editor.CaretOffset = problem.Offset;
        Editor.ScrollTo(problem.Line, problem.Column);
        Editor.TextArea.Focus();
    }

    private void UpdateCaretStatus()
    {
        if (_editorDocument is not null)
        {
            var caret = Editor.TextArea.Caret;
            CaretStatus.Text = $"Строка {caret.Line}, столбец {caret.Column}";
        }
    }

    private void ApplyPanelVisibility()
    {
        // Запоминаем размеры панелей перед скрытием, чтобы восстановить их после повторного открытия.
        var projectColumn = WorkspaceLayout.ColumnDefinitions[0];
        var showProject = _viewModel!.IsProjectVisible;
        if (ProjectPane.IsVisible != showProject)
        {
            if (!showProject && projectColumn.ActualWidth > 0)
            {
                _projectWidth = new GridLength(projectColumn.ActualWidth);
            }

            ProjectPane.IsVisible = ProjectSplitter.IsVisible = showProject;
            projectColumn.MinWidth = showProject ? 150 : 0;
            projectColumn.Width = showProject ? _projectWidth : new GridLength(0);
            WorkspaceLayout.ColumnDefinitions[1].Width = showProject ? _islandGap : new GridLength(0);
        }

        var outputRow = OutputLayout.RowDefinitions[2];
        var showOutput = _viewModel.IsOutputVisible;
        if (OutputPane.IsVisible != showOutput)
        {
            if (!showOutput && outputRow.ActualHeight > 0)
            {
                _outputHeight = new GridLength(outputRow.ActualHeight);
            }

            OutputPane.IsVisible = OutputSplitter.IsVisible = showOutput;
            outputRow.MinHeight = showOutput ? 80 : 0;
            outputRow.Height = showOutput ? _outputHeight : new GridLength(0);
            OutputLayout.RowDefinitions[1].Height = showOutput ? _islandGap : new GridLength(0);
        }
    }

    private async void OnNewFile(object? sender, RoutedEventArgs e) => await RunFileOperationAsync(async () =>
    {
        var viewModel = _viewModel!;
        var root = viewModel.ProjectRoots[0];
        if (root.Path is not { } projectPath)
        {
            var document = new EditorDocument($"Без имени {++_untitledCount}");
            viewModel.Documents.Add(document);
            ActivateDocument(document);
            return;
        }

        var openPaths = viewModel.Documents.Select(document => document.FilePath).OfType<string>();
        var dialog = new NewFileDialog(projectPath, openPaths.ToHashSet(FilePathComparer));
        if (await dialog.ShowDialog<string?>(this) is { } path)
        {
            root.IsExpanded = true;
            root.Refresh();
            await OpenDocumentAsync(path);
            viewModel.Status = $"Создан файл {Path.GetFileName(path)}";
        }
    });

    private async void OnOpenFiles(object? sender, RoutedEventArgs e) => await RunFileOperationAsync(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Открыть файл",
            AllowMultiple = true
        });

        var errors = new List<string>();
        foreach (var file in files)
        {
            using (file)
            {
                try
                {
                    await OpenDocumentAsync(GetLocalPath(file));
                }
                catch (Exception error) when (IsFileError(error))
                {
                    errors.Add($"{file.Name} — {error.Message}");
                }
            }
        }

        if (errors.Count != 0)
        {
            _viewModel!.Status = string.Join(Environment.NewLine, errors);
        }
    });

    private async void OnOpenFolder(object? sender, RoutedEventArgs e) => await RunFileOperationAsync(async () =>
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Открыть папку проекта"
        });

        if (folders.FirstOrDefault() is { } folder)
        {
            using (folder)
            {
                var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(GetLocalPath(folder)));
                if (StartPage.IsVisible)
                {
                    await OpenFromHomeAsync(path);
                    return;
                }

                EnsureProjectExists(path);
                _viewModel!.OpenProject(path);
                RecordOpenedProject(path);
            }
        }
    });

    private async void OnProjectItemDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source &&
            (source as TreeViewItem ?? source.FindAncestorOfType<TreeViewItem>())?.DataContext is ProjectNode { IsFile: true } node)
        {
            e.Handled = true;
            await OpenProjectFileAsync(node);
        }
    }

    private async void OnProjectItemKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ProjectTree.SelectedItem is ProjectNode { IsFile: true } node)
        {
            e.Handled = true;
            await OpenProjectFileAsync(node);
        }
    }

    private Task OpenProjectFileAsync(ProjectNode node) => RunFileOperationAsync(async () =>
    {
        if (node.IsExample)
        {
            var documents = _viewModel!.Documents;
            var example = documents.FirstOrDefault(document => document.FilePath is null && document.Name == node.Name);
            if (example is null)
            {
                example = MainViewModel.CreateExampleDocument();
                documents.Add(example);
            }

            ActivateDocument(example);
        }
        else if (node.Path is { } path)
        {
            await OpenDocumentAsync(path);
        }
    });

    private async Task OpenDocumentAsync(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var document = _viewModel!.Documents.FirstOrDefault(item => FilePathComparer.Equals(item.FilePath, fullPath));
        if (document is null)
        {
            document = await EditorDocument.OpenAsync(fullPath);
            _viewModel.Documents.Add(document);
        }

        ActivateDocument(document);
        _viewModel.Status = $"Открыт файл {document.Name}";
    }

    private void ActivateDocument(EditorDocument document)
    {
        _viewModel!.ActiveDocument = document;
        Editor.TextArea.Focus();
    }

    private async void OnSave(object? sender, RoutedEventArgs e) => await SaveActiveAsync();
    private async void OnSaveAs(object? sender, RoutedEventArgs e) => await SaveActiveAsync(saveAs: true);

    private void OnShowInterpreters(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not { } viewModel || _operationInProgress)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.TopEdgeAlignedRight };
        foreach (var interpreter in viewModel.Interpreters)
        {
            var item = new MenuItem
            {
                Header = interpreter.Label,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = interpreter == viewModel.SelectedInterpreter
            };
            ToolTip.SetTip(item, interpreter.Path);
            item.Click += async (_, _) => await RunFileOperationAsync(() =>
            {
                viewModel.SelectInterpreter(interpreter);
                return Task.CompletedTask;
            });
            menu.Items.Add(item);
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        var add = new MenuItem { Header = "Добавить интерпретатор…" };
        add.Click += OnAddInterpreter;
        menu.Items.Add(add);
        menu.ShowAt(InterpreterSelector);
    }

    private async void OnAddInterpreter(object? sender, RoutedEventArgs e) => await RunFileOperationAsync(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выбрать исполняемый файл Fluora",
            AllowMultiple = false
        });
        if (files.FirstOrDefault() is not { } file)
        {
            return;
        }

        using (file)
        {
            try
            {
                await _viewModel!.AddInterpreterAsync(GetLocalPath(file));
            }
            catch (Exception error) when (error is Win32Exception or TimeoutException)
            {
                _viewModel!.Status = $"Не удалось проверить интерпретатор: {error.Message}";
            }
        }
    });

    private async void OnConsoleInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel is { } viewModel)
        {
            e.Handled = true;
            await viewModel.SendConsoleInputAsync();
        }
    }

    private async void OnRunCode(object? sender, RoutedEventArgs e)
    {
        if (_operationInProgress || _viewModel is not { CanRun: true, ActiveDocument: { } document } viewModel)
        {
            return;
        }

        if (!string.Equals(document.Extension, FluoraLanguage.Extension, StringComparison.OrdinalIgnoreCase))
        {
            viewModel.Status = "Для запуска откройте файл .flu.";
            return;
        }

        if (viewModel.SelectedInterpreter is null)
        {
            viewModel.Status = "Выберите интерпретатор Fluora.";
            OnShowInterpreters(InterpreterSelector, e);
            return;
        }

        // Интерпретатор читает файл с диска, поэтому перед запуском сохраняем правки из редактора.
        var ready = document.FilePath is not null && !document.IsModified;
        if (!ready)
        {
            await RunFileOperationAsync(async () => ready = await SaveDocumentAsync(document));
        }

        if (!ready)
        {
            return;
        }

        if (document.IsModified)
        {
            viewModel.Status = "Файл изменился во время сохранения. Запустите Fluora ещё раз.";
            return;
        }

        // В диалоге сохранения пользователь мог указать имя с другим расширением.
        if (!string.Equals(document.Extension, FluoraLanguage.Extension, StringComparison.OrdinalIgnoreCase))
        {
            viewModel.Status = "Для запуска сохраните файл с расширением .flu.";
            return;
        }

        OutputTab.IsSelected = true;
        await viewModel.RunCodeAsync(document, _windowLifetime.Token);
    }

    private Task SaveActiveAsync(bool saveAs = false) => RunFileOperationAsync(async () =>
    {
        if (_viewModel!.ActiveDocument is { } document)
        {
            await SaveDocumentAsync(document, saveAs);
        }
    });

    private async Task<bool> SaveDocumentAsync(EditorDocument document, bool saveAs = false)
    {
        var path = document.FilePath;
        var choosePath = saveAs || path is null;
        if (choosePath)
        {
            using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Сохранить файл",
                SuggestedFileName = document.Name,
                ShowOverwritePrompt = true
            });

            if (file is null)
            {
                return false;
            }

            path = Path.GetFullPath(GetLocalPath(file));
            if (_viewModel!.Documents.Any(item => item != document && FilePathComparer.Equals(item.FilePath, path)))
            {
                throw new IOException("Этот файл уже открыт в другой вкладке.");
            }
        }

        await document.SaveAsync(path!);
        _viewModel!.Status = $"Сохранён файл {document.Name}";
        if (choosePath)
        {
            _viewModel.ProjectRoots[0].Refresh();
        }

        return true;
    }

    private void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left && e.Source is Visual source &&
            source is not Button && source.FindAncestorOfType<Button>() is null &&
            (source as ListBoxItem ?? source.FindAncestorOfType<ListBoxItem>())?.DataContext is EditorDocument document &&
            ReferenceEquals(document, _editorDocument))
        {
            Editor.TextArea.Focus();
        }
    }

    private async void OnCloseTab(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: EditorDocument document })
        {
            await CloseDocumentAsync(document);
        }
    }

    private async void OnCloseActiveTab(object? sender, RoutedEventArgs e)
    {
        if (_viewModel!.ActiveDocument is { } document)
        {
            await CloseDocumentAsync(document);
        }
    }

    private Task CloseDocumentAsync(EditorDocument document) => RunFileOperationAsync(async () =>
    {
        var documents = _viewModel!.Documents;
        if (!await ConfirmCloseAsync(document))
        {
            return;
        }

        if (_viewModel.ActiveDocument == document)
        {
            var index = documents.IndexOf(document);
            _viewModel.ActiveDocument = documents.Count switch
            {
                1 => null,
                _ when index + 1 < documents.Count => documents[index + 1],
                _ => documents[index - 1]
            };
        }

        documents.Remove(document);
        Editor.TextArea.Focus();
    });

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_canClose)
        {
            return;
        }

        if (_operationInProgress)
        {
            e.Cancel = true;
            return;
        }

        var modified = _viewModel?.Documents.Where(document => document.IsModified).ToArray();
        if (modified is not { Length: > 0 })
        {
            return;
        }

        // Откладываем закрытие окна до ответа на все диалоги о несохранённых документах.
        e.Cancel = true;
        await RunFileOperationAsync(async () =>
        {
            foreach (var document in modified)
            {
                if (!await ConfirmCloseAsync(document))
                {
                    return;
                }
            }

            _canClose = true;
            Close();
        });
    }

    private async Task<bool> ConfirmCloseAsync(EditorDocument document)
    {
        if (!document.IsModified)
        {
            return true;
        }

        var dialog = new Window
        {
            Title = "Несохранённые изменения",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            Background = (IBrush)this.FindResource("PanelBrush")!,
            Foreground = (IBrush)this.FindResource("TextBrush")!
        };
        var save = new Button { Content = "Сохранить", IsDefault = true };
        var discard = new Button { Content = "Закрыть без сохранения" };
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        save.Click += (_, _) => dialog.Close(CloseDecision.Save);
        discard.Click += (_, _) => dialog.Close(CloseDecision.Discard);
        cancel.Click += (_, _) => dialog.Close(CloseDecision.Cancel);
        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, discard, save }
        };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = $"Сохранить изменения в «{document.Name}»?", MaxWidth = 470, TextWrapping = TextWrapping.Wrap },
                buttons
            }
        };

        return await dialog.ShowDialog<CloseDecision>(this) switch
        {
            CloseDecision.Save => await SaveDocumentAsync(document) && !document.IsModified,
            CloseDecision.Discard => true,
            _ => false
        };
    }

    private void OnRefreshProject(object? sender, RoutedEventArgs e) => _viewModel!.ProjectRoots[0].Refresh();
    private void OnToggleProject(object? sender, RoutedEventArgs e) => _viewModel!.IsProjectVisible = !_viewModel.IsProjectVisible;
    private void OnToggleOutput(object? sender, RoutedEventArgs e) => ToggleBottomTab(OutputTab);
    private void OnToggleProblems(object? sender, RoutedEventArgs e) => ToggleBottomTab(ProblemsTab);
    private void OnHideBottomPanel(object? sender, RoutedEventArgs e) => _viewModel!.IsOutputVisible = false;

    private void ToggleBottomTab(TabItem tab)
    {
        var show = !_viewModel!.IsOutputVisible || !tab.IsSelected;
        if (show)
        {
            tab.IsSelected = true;
        }

        _viewModel.IsOutputVisible = show;
    }
    private void OnUndo(object? sender, RoutedEventArgs e) => Editor.Undo();
    private void OnRedo(object? sender, RoutedEventArgs e) => Editor.Redo();

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (StartPage.IsVisible)
        {
            return;
        }

        var command = (e.KeyModifiers, e.Key) switch
        {
            (KeyModifiers.Control, Key.N) => (Action)(() => OnNewFile(this, e)),
            (KeyModifiers.Control, Key.O) => () => OnOpenFiles(this, e),
            (KeyModifiers.Control | KeyModifiers.Alt, Key.O) => () => OnOpenFolder(this, e),
            (KeyModifiers.Control, Key.S) => () => OnSave(this, e),
            (KeyModifiers.Control | KeyModifiers.Alt, Key.S) => () => OnSaveAs(this, e),
            (KeyModifiers.Control, Key.W) => () => OnCloseActiveTab(this, e),
            (KeyModifiers.Alt, Key.D1) => () => OnToggleProject(this, e),
            (KeyModifiers.Alt, Key.D4) => () => OnToggleOutput(this, e),
            (KeyModifiers.Alt, Key.D6) => () => OnToggleProblems(this, e),
            (KeyModifiers.None, Key.F10) when _viewModel?.HasActiveDocument == true => () => OnRunCode(this, e),
            _ => null
        };

        if (command is not null)
        {
            e.Handled = true;
            command();
        }
    }

    private async Task RunFileOperationAsync(Func<Task> operation)
    {
        // Пока открыт диалог или идёт запись, не запускаем другую файловую операцию из меню или по горячей клавише.
        if (_operationInProgress)
        {
            return;
        }

        _operationInProgress = true;
        try
        {
            await operation();
        }
        catch (Exception error) when (IsFileError(error))
        {
            if (StartPage.IsVisible)
            {
                StartPage.ShowFeedback(error.Message);
            }
            else
            {
                _viewModel!.Status = error.Message;
            }
        }
        finally
        {
            _operationInProgress = false;
        }
    }

    private static string GetLocalPath(IStorageItem item) =>
        item.TryGetLocalPath() ?? throw new IOException("Файлы должны находиться в локальной файловой системе.");

    private static bool IsFileError(Exception error) =>
        error is IOException or UnauthorizedAccessException or DecoderFallbackException or EncoderFallbackException;

    private enum CloseDecision
    {
        Cancel,
        Save,
        Discard
    }
}
