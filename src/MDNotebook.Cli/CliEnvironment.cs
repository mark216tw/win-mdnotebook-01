namespace Com.MdNotebook.Cli;

public sealed record CliEnvironment(
    TextWriter Output,
    TextWriter Error,
    TextReader Input,
    string SettingsPath,
    string IndexDirectory,
    string? VaultVariable);
