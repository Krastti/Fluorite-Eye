using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fluorite_Eye.Models;

namespace Fluorite_Eye.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private const string Example = """
        function main() ->
            print Hello world!
        end

        main()
        """;

    public MainViewModel()
    {
        var example = CreateExampleDocument();
        ProjectRoots.Add(ProjectNode.ForExample(example.Name));
        Documents.Add(example);
        ActiveDocument = example;
    }

    public ObservableCollection<EditorDocument> Documents { get; } = [];
    public ObservableCollection<ProjectNode> ProjectRoots { get; } = [];
    public bool CanRefreshProject => ProjectRoots[0].Path is not null;
    public bool HasActiveDocument => ActiveDocument is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveDocument))]
    [NotifyCanExecuteChangedFor(nameof(RunCodeCommand))]
    public partial EditorDocument? ActiveDocument { get; set; }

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
        OnPropertyChanged(nameof(CanRefreshProject));
    }

    [RelayCommand(CanExecute = nameof(HasActiveDocument))]
    private void RunCode()
    {
        if (ActiveDocument is not { } document)
        {
            return;
        }

        Output = $"Пробный запуск  •  {document.Name}\n\n{document.Document.Text}";
        IsOutputVisible = true;
        Status = "Вывод обновлён";
    }

    [RelayCommand]
    private void ClearOutput() => Output = "";
}
