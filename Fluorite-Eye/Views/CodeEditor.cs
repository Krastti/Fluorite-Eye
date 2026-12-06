using System;
using System.Collections.Generic;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Rendering;
using Fluorite_Eye.Services;

namespace Fluorite_Eye.Views;

public sealed class CodeEditor : TextEditor
{
    private readonly MiniEditorSupport _miniSupport;
    private readonly MiniErrorMarkers _miniErrors;

    public CodeEditor()
    {
        _miniSupport = new MiniEditorSupport(TextArea);
        _miniErrors = new MiniErrorMarkers(TextArea);
    }

    internal IReadOnlyList<MiniSyntaxError> SyntaxErrors => _miniErrors.Errors;
    internal bool IsCheckingSyntax => _miniErrors.IsChecking;
    internal event EventHandler? SyntaxDiagnosticsChanged
    {
        add => _miniErrors.DiagnosticsChanged += value;
        remove => _miniErrors.DiagnosticsChanged -= value;
    }

    internal void EnableMiniSupport(bool enabled)
    {
        _miniSupport.SetEnabled(enabled);
        _miniErrors.SetEnabled(enabled);
    }

    // Наследуем шаблон оформления AvaloniaEdit, так как отдельного стиля для CodeEditor нет.
    protected override Type StyleKeyOverride => typeof(TextEditor);

    protected override IVisualLineTransformer CreateColorizer(IHighlightingDefinition definition) =>
        new DarkColorizer(definition);

    private sealed class DarkColorizer(IHighlightingDefinition definition) : HighlightingColorizer(definition)
    {
        private static readonly IBrush Comment = Brush.Parse("#9994AE");
        private static readonly IBrush String = Brush.Parse("#9DDFC1");
        private static readonly IBrush Keyword = Brush.Parse("#C3B1FF");
        private static readonly IBrush Method = Brush.Parse("#9CCAF4");
        private static readonly IBrush Literal = Brush.Parse("#F4C59E");
        private static readonly IBrush Punctuation = Brush.Parse("#CBC5DB");

        protected override void ApplyColorToElement(VisualLineElement element, HighlightingColor color)
        {
            base.ApplyColorToElement(element, color);

            // Определение языка задаёт категории токенов, а тёмная тема подбирает для них цвета.
            var name = color.Name?.ToLowerInvariant() ?? "";
            var brush = name switch
            {
                _ when name.Contains("comment") => Comment,
                "stringinterpolation" or "punctuation" => Punctuation,
                _ when name.Contains("string") || name is "char" or "character" => String,
                _ when name.Contains("number") || name.Contains("digit") ||
                       name is "truefalse" or "booleanconstants" => Literal,
                _ when name.Contains("keyword") || name is "visibility" or "modifiers" or "preprocessor" => Keyword,
                _ when color.Foreground is not null => Method,
                _ => null
            };

            if (brush is not null)
            {
                element.TextRunProperties.SetForegroundBrush(brush);
            }

            if (color.Background is not null)
            {
                element.BackgroundBrush = null;
            }
        }
    }
}
