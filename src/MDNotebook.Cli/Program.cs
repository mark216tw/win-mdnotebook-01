using System.Text;

namespace Com.MdNotebook.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var utf8 = new UTF8Encoding(false);
        if (Console.OutputEncoding.CodePage != utf8.CodePage)
        {
            Console.OutputEncoding = utf8;
        }

        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MDNotebook");

        var environment = new CliEnvironment(
            Console.Out,
            Console.Error,
            input,
            Path.Combine(appData, "settings.json"),
            // Separate from the app's index so the two never write the same database.
            Path.Combine(appData, "cli-indexes"),
            Environment.GetEnvironmentVariable("MDNB_VAULT"));

        return await new CliRunner(environment).RunAsync(args).ConfigureAwait(false);
    }
}
