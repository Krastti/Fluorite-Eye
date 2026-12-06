namespace Fluorite_Eye.Models;

internal sealed record MiniProblem(int Offset, int Line, int Column, string Message)
{
    public string Location => $"Строка {Line}, столбец {Column}";
}
