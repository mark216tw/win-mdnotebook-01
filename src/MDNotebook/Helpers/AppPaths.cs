namespace Com.MdNotebook.App.Helpers;

public static class AppPaths
{
    private static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MDNotebook");

    public static string LogDirectory => Path.Combine(Root, "logs");

    public static string RecoveryDirectory => Path.Combine(Root, "recovery");
}
