namespace Com.MdNotebook.Cli;

public sealed class CliArguments
{
    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal)
    {
        "help", "version", "json", "regex", "case", "mentions", "stdin",
    };

    private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
    {
        "vault", "folder", "tag", "content", "template", "date", "append",
    };

    private readonly Dictionary<string, string> _options = new(StringComparer.Ordinal);
    private readonly List<string> _positionals = [];

    private CliArguments()
    {
    }

    public string? Command { get; private set; }

    public IReadOnlyList<string> Positionals => _positionals;

    public IEnumerable<string> OptionNames => _options.Keys;

    public bool Has(string name) => _options.ContainsKey(name);

    public string? Value(string name) => _options.GetValueOrDefault(name);

    public static CliArguments Parse(IReadOnlyList<string> args)
    {
        var result = new CliArguments();
        var optionsEnded = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!optionsEnded && arg == "--")
            {
                optionsEnded = true;
                continue;
            }

            var name = optionsEnded ? null : arg switch
            {
                "-h" => "help",
                "-v" => "version",
                _ when arg.StartsWith("--", StringComparison.Ordinal) => arg[2..],
                _ => null,
            };

            if (name is null)
            {
                if (result.Command is null)
                {
                    result.Command = arg;
                }
                else
                {
                    result._positionals.Add(arg);
                }

                continue;
            }

            string value = string.Empty;
            var separator = name.IndexOf('=', StringComparison.Ordinal);
            if (separator >= 0)
            {
                value = name[(separator + 1)..];
                name = name[..separator];
            }

            if (ValueOptions.Contains(name))
            {
                if (separator < 0)
                {
                    if (++i >= args.Count)
                    {
                        throw Usage("ErrorMissingValue", arg);
                    }

                    value = args[i];
                }
            }
            else if (!Flags.Contains(name) || separator >= 0)
            {
                throw Usage("ErrorUnknownOption", arg);
            }

            if (!result._options.TryAdd(name, value))
            {
                throw Usage("ErrorDuplicateOption", $"--{name}");
            }
        }

        return result;
    }

    private static CliException Usage(string key, string value) =>
        new(CliText.Format(key, value), CliRunner.UsageExitCode);
}
