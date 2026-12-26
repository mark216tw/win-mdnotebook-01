using System.Globalization;
using System.Resources;

namespace Com.MdNotebook.Cli;

public static class CliText
{
    private static readonly ResourceManager Resources =
        new("Com.MdNotebook.Cli.Strings.Resources", typeof(CliText).Assembly);

    public static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new MissingManifestResourceException(key);

    public static string Format(string key, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), values);
}
