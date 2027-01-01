using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// The log, the pipe and the exceptions stay English. A sentence is translated only where a person sees it.
static class Lang
{
    const string Preferences = @"Software\Second Seat", Value = "UILanguage";
    static readonly CultureInfo[] languages = Languages().ToArray();
    static List<KeyValuePair<Regex, string>> known = Load(CultureInfo.CurrentUICulture);
    static string selected = "";

    internal static IEnumerable<CultureInfo> Available { get { return languages; } }
    internal static string Selected { get { return selected; } }

    static IEnumerable<CultureInfo> Languages()
    {
        yield return CultureInfo.GetCultureInfo("en"); // English is in the program, not a resource.
        var translated = new List<CultureInfo>();
        foreach (var name in typeof(Lang).Assembly.GetManifestResourceNames())
        {
            if (!name.EndsWith(".txt", StringComparison.Ordinal)) continue;
            var code = name.Substring(0, name.Length - 4);
            if (code == "" || code == "en") continue;
            try
            {
                var culture = CultureInfo.GetCultureInfo(code);
                if (culture.Name == code) translated.Add(culture);
            }
            catch (CultureNotFoundException) { }
        }
        foreach (var culture in translated.OrderBy(c => c.NativeName)) yield return culture;
    }

    // Called by the tray and setup only. A missing or unreadable preference
    // leaves Windows in charge, including its normal parent-culture fallback.
    internal static void Initialize()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Preferences))
                if (key != null) Select(key.GetValue(Value, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string, false);
        }
        catch (UnauthorizedAccessException) { }
        catch (SecurityException) { }
        catch (IOException) { }
    }

    internal static bool Select(string code, bool persist)
    {
        var culture = code == "" ? CultureInfo.CurrentUICulture :
            languages.FirstOrDefault(c => c.Name.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (culture == null) return false;
        var choice = code == "" ? "" : culture.Name;
        if (persist) try
        {
            if (choice == "")
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Preferences, true))
                    if (key != null) key.DeleteValue(Value, false);
            }
            else using (var key = Registry.CurrentUser.CreateSubKey(Preferences))
            {
                if (key == null) return false;
                key.SetValue(Value, choice, RegistryValueKind.String);
            }
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (SecurityException) { return false; }
        catch (IOException) { return false; }
        known = Load(culture);
        selected = choice;
        return true;
    }

    static List<KeyValuePair<Regex, string>> Load(CultureInfo user)
    {
        for (var c = user; c.Name != ""; c = c.Parent)
            using (var file = typeof(Lang).Assembly.GetManifestResourceStream(c.Name + ".txt")) if (file != null) using (var text = new StreamReader(file)) return Read(text.ReadToEnd());
        return new List<KeyValuePair<Regex, string>>();
    }

    static List<KeyValuePair<Regex, string>> Read(string text)
    {
        return text.Split('\n').Select(line => Regex.Split(line.Trim(), " = ")).Where(pair => pair.Length == 2)
            .Select(pair => new KeyValuePair<Regex, string>(new Regex(@"\A" + Regex.Replace(Regex.Escape(pair[0]), @"\\\{\d}", "(.+?)") + @"\z"), pair[1])).ToList();
    }

    public static string Of(string english)
    {
        foreach (var k in known) { var m = k.Key.Match(english); if (m.Success) return string.Format(k.Value, m.Groups.Cast<Group>().Skip(1).Select(g => (object)Of(g.Value)).ToArray()); }
        return english;
    }
}
