using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace Fluorite_Eye.Services;

internal readonly record struct MiniSyntaxError(int Offset, int Length, string Message);

internal static class MiniSyntaxChecker
{
    private static readonly Regex Tokens = new(
        $$"""
        [ \t]+|(?<word>{{FluoraLanguage.Identifier}})|(?<badDecimal>[0-9]+\.(?![0-9]))|(?<number>{{FluoraLanguage.Number}})|(?<string>"[^"]*")|(?<unclosed>"[^"]*)|(?<symbol>->|\+\+|--|\+=|-=|==|!=|<=|>=|[+*/%<>=.,(){}\[\]-])|(?<invalid>[\uD800-\uDBFF][\uDC00-\uDFFF]|.)
        """);

    public static IReadOnlyList<MiniSyntaxError> Check(string source, CancellationToken cancellationToken)
    {
        var errors = new List<MiniSyntaxError>();
        var blocks = new Stack<Block>();
        var seenStatement = false;

        for (var start = 0; start < source.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var length = source.AsSpan(start).IndexOfAny('\r', '\n');
            var end = length < 0 ? source.Length : start + length;
            var tokens = ReadTokens(source[start..end], start);
            start = end + 1;
            if (end < source.Length && source[end] == '\r')
            {
                if (start < source.Length && source[start] == '\n')
                {
                    start++;
                }
                else
                {
                    errors.Add(new MiniSyntaxError(end, 1, "После CR ожидался перевод строки LF."));
                }
            }
            if (tokens.Count == 0)
            {
                continue;
            }

            var line = new Line(tokens);
            try
            {
                CheckLine(line, blocks, seenStatement);
                line.RequireEnd();
            }
            catch (SyntaxException error)
            {
                // Новая строка — точка восстановления после ошибки в инструкции.
                errors.Add(error.Diagnostic);
            }

            seenStatement |= tokens[0].Text != "using";
        }

        foreach (var block in blocks)
        {
            errors.Add(block.Opener.Error($"Ожидался end для блока {block.Opener.Text}."));
        }

        return errors.DistinctBy(error => error.Offset).OrderBy(error => error.Offset).ToArray();
    }

    private static List<Token> ReadTokens(string line, int offset)
    {
        var tokens = new List<Token>();
        foreach (Match match in Tokens.Matches(line))
        {
            var text = match.Value;
            if (text[0] is ' ' or '\t')
            {
                continue;
            }

            var kind = match.Groups["word"].Success ? (FluoraLanguage.IsKeyword(text) ? Kind.Keyword : Kind.Name)
                : match.Groups["badDecimal"].Success ? Kind.BadDecimal
                : match.Groups["number"].Success ? Kind.Number
                : match.Groups["string"].Success ? Kind.String
                : match.Groups["unclosed"].Success ? Kind.UnclosedString
                : match.Groups["symbol"].Success ? Kind.Symbol
                : Kind.Invalid;
            tokens.Add(new Token(kind, text, offset + match.Index));
        }

        return tokens;
    }

    private static void CheckLine(Line line, Stack<Block> blocks, bool seenStatement)
    {
        var head = line.Current;
        blocks.TryPeek(out var block);
        switch (head.Text)
        {
            case "end":
                line.Advance();
                if (!blocks.TryPop(out _))
                {
                    throw new SyntaxException(head.Error("Лишний end."));
                }
                return;
            case "otherwise":
                line.Advance();
                if (block?.Opener.Text != "when" || block.HasOtherwise)
                {
                    throw new SyntaxException(head.Error("Здесь нет блока when, для которого допустим otherwise."));
                }
                block.HasOtherwise = true;
                return;
        }

        if (block?.Opener.Text == "struct")
        {
            var field = line.RequireName();
            if (!block.Fields.Add(field.Text))
            {
                throw new SyntaxException(field.Error($"Поле {field.Text} уже объявлено."));
            }

            if (line.Take("="))
            {
                line.Expression();
            }
            return;
        }

        switch (head.Text)
        {
            case "using":
                if (seenStatement || block is not null)
                {
                    throw new SyntaxException(head.Error("using допускается только в начале файла."));
                }
                line.Advance();
                line.RequirePath();
                break;
            case "struct":
            case "function":
                if (block is not null)
                {
                    throw new SyntaxException(head.Error($"Объявление {head.Text} допустимо только на верхнем уровне."));
                }

                var inlineFunction = head.Text == "function" && line.HasExpressionAfterArrow;
                if (!inlineFunction)
                {
                    blocks.Push(new Block(head));
                }

                line.Advance();
                line.RequireName();
                if (head.Text == "function")
                {
                    line.FunctionTail(inlineFunction);
                }
                break;
            case "when":
            case "repeat":
            case "for":
                blocks.Push(new Block(head));
                line.Advance();
                if (head.Text == "repeat")
                {
                    line.Require("while");
                }
                if (head.Text == "for")
                {
                    line.RequireName();
                    line.Require("in");
                    line.Require("range");
                    line.Require("(");
                }

                line.Expression();
                if (head.Text == "for")
                {
                    line.Require(")");
                }
                break;
            case "global":
            case "return":
                if (!blocks.Any(outer => outer.Opener.Text == "function"))
                {
                    throw new SyntaxException(head.Error($"{head.Text} допустим только внутри функции."));
                }

                line.Advance();
                if (head.Text == "global")
                {
                    line.RequireName();
                }
                else
                {
                    line.Expression();
                }
                break;
            case "break":
            case "continue":
                if (!blocks.Any(outer => outer.Opener.Text is "for" or "repeat"))
                {
                    throw new SyntaxException(head.Error($"{head.Text} допустим только внутри цикла."));
                }
                line.Advance();
                break;
            case "remember":
            case "const":
                line.Advance();
                line.Declaration(head.Text == "const");
                break;
            case "print":
                line.Advance();
                line.Expression();
                break;
            default:
                line.UpdateStatement();
                break;
        }
    }

    private enum Kind { Name, Number, String, Keyword, Symbol, UnclosedString, BadDecimal, Invalid }

    private readonly record struct Token(Kind Kind, string Text, int Offset)
    {
        public MiniSyntaxError Error(string message) => new(Offset, Text.Length, message);
    }

    private sealed class Block(Token opener)
    {
        public Token Opener { get; } = opener;
        public bool HasOtherwise { get; set; }
        public HashSet<string> Fields { get; } = new(StringComparer.Ordinal);
    }

    private sealed class SyntaxException(MiniSyntaxError diagnostic) : Exception(diagnostic.Message)
    {
        public MiniSyntaxError Diagnostic { get; } = diagnostic;
    }

    private sealed class Line(List<Token> tokens)
    {
        private int _index;
        private bool AtEnd => _index >= tokens.Count;
        public Token Current => AtEnd ? tokens[^1] : tokens[_index];
        private string Text => AtEnd ? "" : Current.Text;
        public bool HasExpressionAfterArrow => tokens.FindIndex(token => token.Text == "->") is var arrow &&
                                               arrow >= 0 && arrow + 1 < tokens.Count;

        public void Advance() => _index++;

        public bool Take(string text)
        {
            if (Text != text)
            {
                return false;
            }

            Advance();
            return true;
        }

        public void Require(string text)
        {
            if (!Take(text))
            {
                throw Error($"Ожидалось «{text}».");
            }
        }

        public Token RequireName()
        {
            if (AtEnd || Current.Kind != Kind.Name)
            {
                throw Error("Ожидалось имя.");
            }

            return tokens[_index++];
        }

        public void RequireEnd()
        {
            if (!AtEnd)
            {
                throw Error($"Лишний токен «{Text}» после инструкции.");
            }
        }

        public void RequirePath()
        {
            if (AtEnd || Current.Kind != Kind.String || Text.Length == 2)
            {
                throw Error("Ожидался непустой путь в двойных кавычках.");
            }

            Advance();
        }

        public void FunctionTail(bool inline)
        {
            Require("(");
            if (!Take(")"))
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                do
                {
                    var name = RequireName();
                    if (!names.Add(name.Text))
                    {
                        throw new SyntaxException(name.Error($"Параметр {name.Text} уже объявлен."));
                    }
                } while (Take(","));

                Require(")");
            }

            Require("->");
            if (inline)
            {
                Expression();
                Require("end");
            }
        }

        public void Declaration(bool constant)
        {
            RequireName();
            var isArray = !constant && Take("[");
            if (isArray)
            {
                var hasSize = !Take("]");
                if (hasSize)
                {
                    Expression();
                    Require("]");
                    if (AtEnd)
                    {
                        return;
                    }
                }
            }
            else if (!constant)
            {
                Fields();
            }

            Require("=");
            if (isArray && Take("{"))
            {
                ExpressionList("}");
            }
            else
            {
                Expression();
            }
        }

        public void UpdateStatement()
        {
            if (TakeUpdate())
            {
                RequireName();
                return;
            }

            if (Current.Kind != Kind.Name)
            {
                throw Error("Ожидалась инструкция Fluora.");
            }

            var name = RequireName().Text;
            if (Take("["))
            {
                Expression();
                Require("]");
                Require("=");
                Expression();
            }
            else if (Take("+=") || Take("-="))
            {
                Expression();
            }
            else if (name == "writeText" && Take("("))
            {
                ExpressionList(")");
            }
            else if (!TakeUpdate())
            {
                throw Error("Ожидался оператор изменения переменной.");
            }
        }

        public void Expression()
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                throw Error("Слишком глубокая вложенность выражения.");
            }

            Operand();
            while (Text is "+" or "-" or "*" or "/" or "%" or "==" or "!=" or "<" or "<=" or ">" or ">=")
            {
                Advance();
                Operand();
            }
        }

        private void Operand()
        {
            if (TakeUpdate())
            {
                RequireName();
                return;
            }

            if (Take("-"))
            {
                if (AtEnd || Current.Kind != Kind.Number)
                {
                    throw Error("Ожидалось число после минуса.");
                }

                Advance();
            }
            else if (Take("("))
            {
                var start = _index;
                Expression();
                var end = _index;
                Require(")");
                if (Text == "[" && !IsParenthesizedName(start, end))
                {
                    throw Error("Индекс допустим только после имени массива.");
                }

                Index();
            }
            else if (!AtEnd && Current.Kind == Kind.Name)
            {
                Advance();
                if (TakeUpdate())
                {
                    return;
                }
                if (Take("("))
                {
                    ExpressionList(")");
                }
                else
                {
                    Index();
                }
            }
            else if (!AtEnd && Current.Kind is Kind.Number or Kind.String)
            {
                Advance();
            }
            else
            {
                throw Error("Ожидалось выражение.");
            }

            Fields();
        }

        private bool IsParenthesizedName(int start, int end)
        {
            while (end - start > 1 && tokens[start].Text == "(" && tokens[end - 1].Text == ")")
            {
                start++;
                end--;
            }

            return end - start == 1 && tokens[start].Kind == Kind.Name;
        }

        private void Index()
        {
            if (Take("["))
            {
                Expression();
                Require("]");
            }
        }

        private void Fields()
        {
            while (Take("."))
            {
                RequireName();
            }
        }

        private void ExpressionList(string closing)
        {
            if (Take(closing))
            {
                return;
            }
            do
            {
                Expression();
            } while (Take(","));

            Require(closing);
        }

        private bool TakeUpdate() => Take("++") || Take("--");

        private SyntaxException Error(string message)
        {
            if (!AtEnd)
            {
                message = Current.Kind switch
                {
                    Kind.UnclosedString => "Строка не закрыта двойной кавычкой.",
                    Kind.BadDecimal => "Ожидалась цифра после десятичной точки.",
                    Kind.Invalid => $"Недопустимый символ «{Text}».",
                    _ => message
                };
            }

            return new SyntaxException(Current.Error(message));
        }
    }
}
