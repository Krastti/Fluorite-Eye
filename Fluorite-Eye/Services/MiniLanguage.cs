using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using System.Xml;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace Fluorite_Eye.Services;

internal static class MiniLanguage
{
    public const string Extension = ".mini";

    internal const string Identifier = "[A-Za-z_][A-Za-z_0-9]*";
    internal const string Number = @"[0-9]+(?:\.[0-9]+)?";
    private const string WordStart = "(?<![A-Za-z_0-9])";
    private const string WordEnd = "(?![A-Za-z_0-9])";

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "break", "const", "continue", "end", "for", "function", "global", "in", "otherwise",
        "print", "range", "remember", "repeat", "return", "struct", "using", "when", "while"
    };

    private static readonly Regex Declarations = new(
        $@"^[ \t]*(?<kind>remember|const|function|struct|for)[ \t]+(?<name>{Identifier})",
        RegexOptions.Multiline);

    private static readonly Regex BlockStart = new(
        $@"^[ \t]*(?:for|function|otherwise|repeat|struct|when){WordEnd}");

    private static readonly Regex StringOrEnd = new(
        $$"""
        "[^"]*(?:"|$)|{{WordStart}}(?<end>end){{WordEnd}}
        """);

    public static IHighlightingDefinition Highlighting { get; } = LoadHighlighting();

    public static bool IsIdentifierPart(char ch) =>
        char.IsAsciiLetterOrDigit(ch) || ch == '_';

    public static bool IsKeyword(string text) => Keywords.Contains(text);

    public static bool IsInsideString(ReadOnlySpan<char> lineBeforeCaret)
    {
        var inside = false;
        foreach (var ch in lineBeforeCaret)
        {
            if (ch == '"')
            {
                inside = !inside;
            }
        }

        return inside;
    }

    public static bool OpensBlock(string line) =>
        BlockStart.IsMatch(line) && !StringOrEnd.Matches(line).Any(match => match.Groups["end"].Success);

    public static IEnumerable<(string Name, string Description)> GetSuggestions(string text)
    {
        var seen = new HashSet<string>(Keywords, StringComparer.Ordinal);
        foreach (var keyword in Keywords)
        {
            yield return (keyword, "Ключевое слово MiniLang");
        }

        foreach (Match declaration in Declarations.Matches(text))
        {
            var name = declaration.Groups["name"].Value;
            if (seen.Add(name))
            {
                yield return (name, declaration.Groups["kind"].Value switch
                {
                    "const" => "Константа в этом файле",
                    "function" => "Функция в этом файле",
                    "struct" => "Структура в этом файле",
                    _ => "Переменная в этом файле"
                });
            }
        }
    }

    private static IHighlightingDefinition LoadHighlighting()
    {
        var regexWordStart = SecurityElement.Escape(WordStart);
        using var source = new StringReader($$"""
            <SyntaxDefinition name="MiniLang" extensions=".mini" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
                <Color name="Keyword" foreground="#C3B1FF" />
                <Color name="String" foreground="#9DDFC1" />
                <Color name="Number" foreground="#F4C59E" />
                <Color name="Function" foreground="#9CCAF4" />
                <Color name="Punctuation" foreground="#CBC5DB" />
                <RuleSet>
                    <Rule color="String">"[^"]*(?:"|$)</Rule>
                    <Rule color="Keyword">{{regexWordStart}}(?:{{string.Join("|", Keywords)}}){{WordEnd}}</Rule>
                    <Rule color="Function">{{regexWordStart}}{{Identifier}}(?=[ \t]*\()</Rule>
                    <Rule color="Number">{{regexWordStart}}{{Number}}{{WordEnd}}</Rule>
                    <Rule color="Punctuation">[+*/%&lt;&gt;=!.(),{}\[\]-]</Rule>
                </RuleSet>
            </SyntaxDefinition>
            """);
        using var xml = XmlReader.Create(source);
        return HighlightingLoader.Load(xml, HighlightingManager.Instance);
    }
}
