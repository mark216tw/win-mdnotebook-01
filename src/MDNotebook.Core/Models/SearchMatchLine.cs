namespace Com.MdNotebook.Core.Models;

public sealed record SearchMatchLine(int LineNumber, string LineText, int MatchStart, int MatchLength);
