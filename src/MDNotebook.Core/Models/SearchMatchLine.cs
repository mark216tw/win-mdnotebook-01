namespace Com.MdNotebook.Core.Models;

public sealed record SearchMatchLine(int LineNumber, string LineText, int MatchStart, int MatchLength)
{
    private int SafeStart => Math.Clamp(MatchStart, 0, LineText.Length);

    private int SafeLength => Math.Clamp(MatchLength, 0, LineText.Length - SafeStart);

    public string BeforeText => LineText[..SafeStart];

    public string MatchText => LineText.Substring(SafeStart, SafeLength);

    public string AfterText => LineText[(SafeStart + SafeLength)..];

    public bool HasMatch => SafeLength > 0;
}
