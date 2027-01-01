using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// The log, the pipe and the exceptions stay English. A sentence is translated only where a person sees it.
static class Lang
{
    public const string Saved = @"\Software\Second Seat"; const string Value = "UILanguage";
    public static readonly CultureInfo[] Available = new[] { "en" }.Concat(typeof(Lang).Assembly.GetManifestResourceNames().Where(n => n.EndsWith(".txt")).Select(n => n.Substring(0, n.Length - 4))).Select(n => CultureInfo.GetCultureInfo(n)).OrderBy(Name, StringComparer.InvariantCultureIgnoreCase).ToArray();
    public static CultureInfo Now { get; private set; }
    static List<KeyValuePair<Regex, string>> known;

    static Lang() { Speak(CultureInfo.CurrentUICulture); }

    public static string Name(CultureInfo c) { return char.ToUpper(c.NativeName[0], c) + c.NativeName.Substring(1); }

    public static void Speak(CultureInfo user)
    {
        Now = CultureInfo.GetCultureInfo("en"); for (var c = user; c.Name != ""; c = c.Parent) if (Available.Any(a => a.Name == c.Name)) { Now = c; break; }
        known = Load(Now.Name);
    }

    public static void Recall(string owner)
    {
        using (var key = Registry.Users.OpenSubKey(owner + Saved)) { var name = key == null ? null : key.GetValue(Value) as string; Speak(Available.FirstOrDefault(c => c.Name == name) ?? CultureInfo.CurrentUICulture); }
    }

    public static void Remember(string owner, CultureInfo chosen) { Speak(chosen); using (var key = Registry.Users.CreateSubKey(owner + Saved)) key.SetValue(Value, chosen.Name); }

    static List<KeyValuePair<Regex, string>> Load(string language)
    {
        using (var file = typeof(Lang).Assembly.GetManifestResourceStream(language + ".txt")) using (var text = file == null ? null : new StreamReader(file)) return Read(text == null ? "" : text.ReadToEnd());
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
