using System;
using System.Linq;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Indentation;
using Fluorite_Eye.Services;

namespace Fluorite_Eye.Views;

internal sealed class MiniEditorSupport
{
    private const int IndentationSize = 2;

    private readonly TextArea _textArea;
    private readonly IIndentationStrategy? _defaultIndentation;
    private readonly int _defaultIndentationSize;
    private readonly bool _defaultConvertTabsToSpaces;
    private readonly MiniIndentation _miniIndentation = new();
    private CompletionWindow? _completion;
    private bool _enabled;

    public MiniEditorSupport(TextArea textArea)
    {
        _textArea = textArea;
        _defaultIndentation = textArea.IndentationStrategy;
        _defaultIndentationSize = textArea.Options.IndentationSize;
        _defaultConvertTabsToSpaces = textArea.Options.ConvertTabsToSpaces;
        textArea.TextEntering += OnTextEntering;
        textArea.TextEntered += OnTextEntered;
        textArea.DocumentChanged += (_, _) => _completion?.Close();
        textArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    public void SetEnabled(bool enabled)
    {
        _completion?.Close();
        if (_enabled == enabled)
        {
            return;
        }

        _enabled = enabled;
        _textArea.IndentationStrategy = enabled ? _miniIndentation : _defaultIndentation;
        _textArea.Options.IndentationSize = enabled ? IndentationSize : _defaultIndentationSize;
        _textArea.Options.ConvertTabsToSpaces = enabled || _defaultConvertTabsToSpaces;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_enabled && !_textArea.IsReadOnly && e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            ShowCompletion(manual: true);
        }
    }

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (!_enabled || _textArea.IsReadOnly)
        {
            return;
        }

        if (e.Text is [var ch] && FluoraLanguage.IsIdentifierPart(ch))
        {
            if (_completion is not { } completion)
            {
                ShowCompletion(manual: false);
            }
            else
            {
                var start = completion.StartOffset;
                var prefix = _textArea.Document.GetText(start, _textArea.Caret.Offset - start);
                if (!completion.CompletionList.CompletionData.Any(item =>
                        item.Text.StartsWith(prefix, StringComparison.Ordinal) && item.Text != prefix))
                {
                    completion.Close();
                }
            }
        }
        else
        {
            _completion?.Close();
        }
    }

    private void ShowCompletion(bool manual)
    {
        if (_completion is not null || !_textArea.Selection.IsEmpty)
        {
            return;
        }

        var document = _textArea.Document;
        var offset = _textArea.Caret.Offset;
        var line = document.GetLineByOffset(offset);
        var beforeCaret = document.GetText(line.Offset, offset - line.Offset);
        var start = beforeCaret.Length;
        while (start > 0 && FluoraLanguage.IsIdentifierPart(beforeCaret[start - 1]))
        {
            start--;
        }

        var prefix = beforeCaret[start..];
        if (FluoraLanguage.IsInsideString(beforeCaret) ||
            beforeCaret.AsSpan(0, start).TrimEnd().EndsWith(".", StringComparison.Ordinal) ||
            prefix.Length > 0 && char.IsAsciiDigit(prefix[0]))
        {
            return;
        }

        var suggestions = FluoraLanguage.GetSuggestions(document.Text)
            .OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();
        if (!suggestions.Any(item => item.Name.StartsWith(prefix, StringComparison.Ordinal) &&
                                     (manual || item.Name != prefix)))
        {
            return;
        }

        var completion = new CompletionWindow(_textArea)
        {
            StartOffset = line.Offset + start,
            CloseWhenCaretAtBeginning = !manual
        };
        completion.CompletionList.IsFiltering = true;
        foreach (var (name, description) in suggestions)
        {
            completion.CompletionList.CompletionData.Add(new Suggestion(name, description));
        }

        _completion = completion;
        completion.Closed += (_, _) => _completion = null;
        completion.Show();
        completion.CompletionList.SelectItem(prefix);
    }

    private void OnTextEntering(object? sender, TextInputEventArgs e)
    {
        if (!_enabled || _textArea.IsReadOnly || !_textArea.Selection.IsEmpty ||
            e.Text is not [var ch] || ch is not ('(' or '[' or '{' or '"' or ')' or ']' or '}'))
        {
            return;
        }

        var document = _textArea.Document;
        var offset = _textArea.Caret.Offset;
        var line = document.GetLineByOffset(offset);
        var insideString = FluoraLanguage.IsInsideString(document.GetText(line.Offset, offset - line.Offset));
        var next = offset < line.EndOffset ? document.GetCharAt(offset) : '\0';

        if (next == ch && (ch == '"' ? insideString : !insideString && ch is ')' or ']' or '}'))
        {
            _completion?.Close();
            _textArea.Caret.Offset = offset + 1;
            e.Handled = true;
            return;
        }

        var closing = ch switch
        {
            '(' => ')',
            '[' => ']',
            '{' => '}',
            '"' => '"',
            _ => '\0'
        };
        if (closing != '\0' && !insideString &&
            (char.IsWhiteSpace(next) || next is '\0' or ')' or ']' or '}' or ','))
        {
            _completion?.Close();
            document.Insert(offset, new string([ch, closing]));
            _textArea.Caret.Offset = offset + 1;
            e.Handled = true;
        }
    }

    private sealed class Suggestion(string text, string description) : ICompletionData
    {
        public IImage? Image => null;
        public string Text => text;
        public object Content => text;
        public object Description => description;
        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            var document = textArea.Document;
            var end = completionSegment.EndOffset;
            while (end < document.TextLength && FluoraLanguage.IsIdentifierPart(document.GetCharAt(end)))
            {
                end++;
            }

            document.Replace(completionSegment.Offset, end - completionSegment.Offset, Text);
            textArea.Caret.Offset = completionSegment.Offset + Text.Length;
        }
    }

    private sealed class MiniIndentation : DefaultIndentationStrategy
    {
        public override void IndentLine(TextDocument document, DocumentLine line)
        {
            base.IndentLine(document, line);
            if (line.PreviousLine is { } previous &&
                FluoraLanguage.OpensBlock(document.GetText(previous.Offset, previous.Length)))
            {
                var leading = TextUtilities.GetWhitespaceAfter(document, line.Offset);
                document.Insert(leading.EndOffset, new string(' ', IndentationSize));
            }
        }
    }
}
