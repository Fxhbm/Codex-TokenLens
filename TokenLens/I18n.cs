using System.Globalization;

namespace TokenLens;

public static class I18n
{
#if ENGLISH
    public static bool English { get; private set; } = true;
#else
    public static bool English { get; private set; }
#endif

    public static string T(string zh, string en) => English ? en : zh;

    // Choose once, before creating WPF controls. Both packages share the same data.
    public static void Configure(string[] args)
    {
        if (args.Contains("--en")) English = true;
        if (args.Contains("--zh")) English = false;
        var culture = CultureInfo.GetCultureInfo(English ? "en-US" : "zh-CN");
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = culture;
    }
}
