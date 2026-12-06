using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Fluorite_Eye.Models;

public sealed class EditorDocument : ObservableObject
{
    private readonly Encoding _encoding;
    private readonly string _untitledName;
    private string _savedText;
    private string? _filePath;
    private bool _isModified;

    public EditorDocument(string name, string text = "")
        : this(name, text, null, new UTF8Encoding(false))
    {
    }

    private EditorDocument(string name, string text, string? filePath, Encoding encoding)
    {
        _untitledName = name;
        _savedText = text;
        _filePath = filePath;
        _encoding = encoding;
        Document = new TextDocument(text);
        Document.TextChanged += (_, _) => UpdateModified();
    }

    public TextDocument Document { get; }
    public string? FilePath => _filePath;
    public string Name => _filePath is null ? _untitledName : Path.GetFileName(_filePath);
    public string Extension => Path.GetExtension(Name);
    public string Location => _filePath ?? Name;
    public string EncodingName => _encoding.WebName.ToUpperInvariant();
    public bool IsModified => _isModified;
    public int CaretOffset { get; set; }
    public double VerticalOffset { get; set; }
    public double HorizontalOffset { get; set; }

    public static async Task<EditorDocument> OpenAsync(string path)
    {
        using var reader = new StreamReader(path, new UTF8Encoding(false, true));
        var text = await reader.ReadToEndAsync();
        if (text.Contains('\0'))
        {
            throw new InvalidDataException("Файл содержит двоичные данные.");
        }

        return new EditorDocument(Path.GetFileName(path), text, path, reader.CurrentEncoding);
    }

    public async Task SaveAsync(string path)
    {
        var text = Document.Text;
        // Если путь ведёт через символическую ссылку, сохраняем файл по её цели.
        var target = File.Exists(path) ? File.ResolveLinkTarget(path, true)?.FullName ?? path : path;
        // Временный файл создаём в той же папке для замены исходного файла одной операцией.
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".fluorite-{Guid.NewGuid():N}.tmp");

        try
        {
            await File.WriteAllTextAsync(temporary, text, _encoding);
            if (File.Exists(target))
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(temporary, File.GetUnixFileMode(target));
                }

                File.Replace(temporary, target, null);
            }
            else
            {
                File.Move(temporary, target);
            }
        }
        finally
        {
            File.Delete(temporary);
        }

        // Запоминаем снимок текста на момент записи. За время сохранения пользователь мог внести новые правки.
        _savedText = text;
        if (_filePath != path)
        {
            _filePath = path;
            OnPropertyChanged(nameof(FilePath));
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Extension));
            OnPropertyChanged(nameof(Location));
        }

        UpdateModified();
    }

    private void UpdateModified()
    {
        SetProperty(ref _isModified, !string.Equals(Document.Text, _savedText, StringComparison.Ordinal),
            nameof(IsModified));
    }
}
