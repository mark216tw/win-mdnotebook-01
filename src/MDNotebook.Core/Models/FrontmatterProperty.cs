namespace Com.MdNotebook.Core.Models;

public sealed record FrontmatterProperty(string Key, string Value, bool IsList = false);
