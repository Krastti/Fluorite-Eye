using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Fluorite_Eye.Models;

public sealed class ProjectNode : ObservableObject
{
    private bool _isExpanded;
    private bool _loaded;

    private ProjectNode(string name, string? path = null, bool isFolder = false, bool isExample = false)
    {
        Name = name;
        Path = path;
        IsFolder = isFolder;
        IsExample = isExample;
        _loaded = !isFolder || path is null;

        if (!_loaded)
        {
            // Узел-заглушка позволяет раскрыть папку до первого чтения её содержимого.
            Children.Add(new ProjectNode("Загрузка…"));
        }
    }

    public string Name { get; }
    public string? Path { get; }
    public bool IsFolder { get; }
    public bool IsFile => !IsFolder && (Path is not null || IsExample);
    public bool IsExample { get; }
    public ObservableCollection<ProjectNode> Children { get; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value) && value && !_loaded)
            {
                LoadChildren();
            }
        }
    }

    public static ProjectNode ForDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        return new ProjectNode(info.Name, info.FullName, isFolder: true);
    }

    public static ProjectNode ForExample(string fileName)
    {
        var root = new ProjectNode("Пример", isFolder: true);
        root.Children.Add(new ProjectNode(fileName, isExample: true));
        root.IsExpanded = true;
        return root;
    }

    public void Refresh()
    {
        if (IsFolder && Path is not null)
        {
            LoadChildren();
            foreach (var child in Children.Where(child => child.IsExpanded))
            {
                child.Refresh();
            }
        }
    }

    private void LoadChildren()
    {
        try
        {
            var entries = new DirectoryInfo(Path!).GetFileSystemInfos()
                .Where(entry => entry.Name != ".git")
                .OrderBy(entry => entry is not DirectoryInfo)
                .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            // Повторно используем существующие узлы, чтобы при обновлении сохранить состояние раскрытых папок.
            var existing = Children.Where(child => child.Path is not null)
                .ToDictionary(child => child.Path!, StringComparer.Ordinal);
            var updated = entries.Select(entry =>
            {
                var isFolder = entry is DirectoryInfo;
                return existing.TryGetValue(entry.FullName, out var child) && child.IsFolder == isFolder
                    ? child
                    : new ProjectNode(entry.Name, entry.FullName, isFolder);
            }).ToArray();

            var retained = updated.ToHashSet();
            for (var index = Children.Count - 1; index >= 0; index--)
            {
                if (!retained.Contains(Children[index]))
                {
                    Children.RemoveAt(index);
                }
            }

            for (var index = 0; index < updated.Length; index++)
            {
                if (index < Children.Count && ReferenceEquals(Children[index], updated[index]))
                {
                    continue;
                }

                var oldIndex = Children.IndexOf(updated[index]);
                if (oldIndex < 0)
                {
                    Children.Insert(index, updated[index]);
                }
                else if (oldIndex != index)
                {
                    Children.Move(oldIndex, index);
                }
            }

            _loaded = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Children.Clear();
            Children.Add(new ProjectNode("Нет доступа к папке"));
            _loaded = false;
        }
    }
}
