using Microsoft.Windows.ApplicationModel.Resources;

namespace Com.MdNotebook.App.Helpers;

public static class ResourceHelper
{
    private static readonly Lazy<ResourceLoader?> Loader = new(() =>
    {
        try
        {
            return new ResourceLoader();
        }
        catch
        {
            return null;
        }
    });

    public static string GetString(string key, string fallback = "")
    {
        try
        {
            var value = Loader.Value?.GetString(key);
            return string.IsNullOrEmpty(value) ? (string.IsNullOrEmpty(fallback) ? key : fallback) : value;
        }
        catch
        {
            return string.IsNullOrEmpty(fallback) ? key : fallback;
        }
    }

    public static string Format(string key, params object[] args)
    {
        var template = GetString(key);
        return string.Format(template, args);
    }
}
