using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Fluorite_Eye.Services;

namespace Fluorite_Eye.Views;

internal sealed class MiniErrorMarkers : IBackgroundRenderer
{
    private static readonly Pen ErrorPen = new(Brush.Parse("#FF777D"), 1.25);
    private readonly TextView _view;
    private readonly TextArea _textArea;
    private TextDocument? _document;
    private CancellationTokenSource? _pending;
    private IReadOnlyList<MiniSyntaxError> _errors = [];
    private bool _enabled;

    public MiniErrorMarkers(TextArea textArea)
    {
        _textArea = textArea;
        _view = textArea.TextView;
        _view.BackgroundRenderers.Add(this);
        _view.PointerHover += OnPointerHover;
        _view.PointerHoverStopped += (_, _) => SetTooltip(null);
        _view.PointerExited += (_, _) => SetTooltip(null);
        _textArea.DocumentChanged += (_, _) => UpdateDocument();
        _textArea.AttachedToVisualTree += (_, _) => UpdateDocument();
        _textArea.DetachedFromVisualTree += (_, _) => Observe(null);
    }

    public KnownLayer Layer => KnownLayer.Selection;
    internal IReadOnlyList<MiniSyntaxError> Errors => _errors;
    internal bool IsChecking => _pending is not null;
    internal event EventHandler? DiagnosticsChanged;

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        UpdateDocument();
    }

    private void UpdateDocument() => Observe(_enabled && _textArea.IsAttachedToVisualTree() ? _textArea.Document : null);

    private void Observe(TextDocument? document)
    {
        if (ReferenceEquals(_document, document))
        {
            return;
        }

        if (_document is { } previous)
        {
            previous.TextChanged -= OnTextChanged;
        }

        _document = document;
        if (document is not null)
        {
            document.TextChanged += OnTextChanged;
        }

        ScheduleCheck();
    }

    private void OnTextChanged(object? sender, EventArgs e) => ScheduleCheck();

    private void ScheduleCheck()
    {
        _pending?.Cancel();
        _pending = _document is null ? null : new CancellationTokenSource();
        SetErrors([]);
        if (_document is { } document && _pending is { } pending)
        {
            _ = CheckAsync(document, pending);
        }
    }

    private async Task CheckAsync(TextDocument document, CancellationTokenSource pending)
    {
        var token = pending.Token;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), token);
            var snapshot = document.Text;
            var errors = await Task.Run(() => MiniSyntaxChecker.Check(snapshot, token), token);
            if (!token.IsCancellationRequested)
            {
                _pending = null;
                SetErrors(errors);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_pending, pending))
            {
                _pending = null;
            }

            pending.Dispose();
        }
    }

    private void SetErrors(IReadOnlyList<MiniSyntaxError> errors)
    {
        if (_errors.Count != 0 || errors.Count != 0)
        {
            _errors = errors;
            SetTooltip(null);
            _view.InvalidateLayer(Layer);
        }

        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        foreach (var (rect, _) in VisibleErrors())
        {
            var wave = new StreamGeometry();
            using (var points = wave.Open())
            {
                var y = rect.Bottom - 1.5;
                points.BeginFigure(new Point(rect.Left, y), isFilled: false);
                var down = true;
                for (var x = rect.Left + 2; x < rect.Right; x += 2)
                {
                    points.LineTo(new Point(x, y + (down ? 1 : -1)));
                    down = !down;
                }

                points.LineTo(new Point(rect.Right, y));
                points.EndFigure(isClosed: false);
            }
            drawingContext.DrawGeometry(null, ErrorPen, wave);
        }
    }

    private IEnumerable<(Rect Bounds, string Message)> VisibleErrors()
    {
        if (_errors.Count == 0 || !_view.VisualLinesValid || _view.VisualLines.Count == 0)
        {
            yield break;
        }

        var start = _view.VisualLines[0].FirstDocumentLine.Offset;
        var end = _view.VisualLines[^1].LastDocumentLine.EndOffset;
        foreach (var error in _errors)
        {
            if (error.Offset >= end)
            {
                yield break;
            }

            if (error.Offset + error.Length <= start)
            {
                continue;
            }

            var segment = new SimpleSegment(error.Offset, error.Length);
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(_view, segment))
            {
                yield return (rect, error.Message);
            }
        }
    }

    private void OnPointerHover(object? sender, PointerEventArgs e)
    {
        var pointer = e.GetPosition(_view);
        foreach (var (bounds, message) in VisibleErrors())
        {
            if (bounds.Contains(pointer))
            {
                SetTooltip(message);
                return;
            }
        }

        SetTooltip(null);
    }

    private void SetTooltip(string? message)
    {
        if (!Equals(ToolTip.GetTip(_view), message))
        {
            ToolTip.SetIsOpen(_view, false);
            ToolTip.SetTip(_view, message);
            if (message is not null)
            {
                ToolTip.SetIsOpen(_view, true);
            }
        }
    }
}
