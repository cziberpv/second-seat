using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

// Run tests\lang.cmd after changing a sentence in the program or a file in src\lang.
static class LangTests
{
    static readonly List<string> wrong = new List<string>();

    static void Lines(string file, string program)
    {
        var seen = new HashSet<string>(); var name = Path.GetFileName(file);
        foreach (var line in File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l != ""))
        {
            var pair = Regex.Split(line, " = "); if (pair.Length != 2) { wrong.Add(name + ": not \"English = translation\": " + line); continue; }
            Func<string, string> holes = s => string.Join("", Regex.Matches(s, @"\{\d}").Cast<Match>().Select(m => m.Value).Distinct().OrderBy(h => h));
            if (!seen.Add(pair[0])) wrong.Add(name + ": twice: " + pair[0]);
            if (holes(pair[0]) != holes(pair[1])) wrong.Add(name + ": different {0} {1}: " + line);
            if (Regex.Split(pair[0], @"\{\d}").Any(part => !program.Contains(part))) wrong.Add(name + ": the program does not say this any more: " + pair[0]);
        }
    }

    static void Speaks(string windows, string file, string a)
    {
        Lang.Speak(new CultureInfo(windows)); var known = (System.Collections.ICollection)typeof(Lang).GetField("known", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var lines = file == null ? 0 : File.ReadAllLines(Path.Combine(a, "lang", file)).Count(l => l.Contains(" = ")); if (known.Count != lines) wrong.Add(windows + ": " + known.Count + " sentences instead of " + lines);
    }

    static void Says(string english, string expected) { var said = Lang.Of(english); if (said != expected) wrong.Add("expected \"" + expected + "\", got \"" + said + "\""); }

    static void Chosen(string code, string expected, string english, string said)
    {
        Lang.Speak(new CultureInfo(code)); if (Lang.Now.Name != expected) wrong.Add(code + ": speaks " + Lang.Now.Name + " instead of " + expected); Says(english, said);
    }

    static void Switching(string folder)
    {
        var files = Directory.GetFiles(folder, "*.txt").Select(Path.GetFileNameWithoutExtension).Concat(new[] { "en" }); if (!Lang.Available.Select(c => c.Name).OrderBy(n => n).SequenceEqual(files.OrderBy(n => n))) wrong.Add("the list is not English and every translation once");
        foreach (var c in Lang.Available) if (!char.IsUpper(Lang.Name(c)[0]) && c.TextInfo.ToUpper(Lang.Name(c)[0]) != Lang.Name(c)[0]) wrong.Add(c.Name + ": small letter");
        Chosen("ru", "ru", "since 10:27", "с 10:27"); Chosen("en", "en", "since 10:27", "since 10:27"); Chosen("zh-CN", "zh-Hans", "since 10:27", "自 10:27 起"); Chosen("sw-KE", "en", "since 10:27", "since 10:27"); Chosen("de-AT", "de", "Language", "Sprache");
    }

    static int Main(string[] a)
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ru-RU");
        var program = string.Join("\n", Directory.GetFiles(a[0], "*.cs").Select(File.ReadAllText)); foreach (var file in Directory.GetFiles(Path.Combine(a[0], "lang"), "*.txt")) Lines(file, program);
        Speaks("en-US", null, a[0]); Speaks("sw-KE", null, a[0]); Speaks("de-AT", "de.txt", a[0]); Speaks("pt-BR", "pt.txt", a[0]); Speaks("zh-CN", "zh-Hans.txt", a[0]); foreach (var file in Directory.GetFiles(Path.Combine(a[0], "lang"), "*.txt")) Speaks(Path.GetFileNameWithoutExtension(file), Path.GetFileName(file), a[0]);
        Lang.Speak(new CultureInfo("ru-RU")); Says("Quit the program", "Выйти из программы"); Says("since 10:27", "с 10:27"); Says("something new", "something new"); Says("", "");
        Says("Windows did not let Player2 in within 60 s", "Windows не впустила Player2 за 60 с"); Says("Windows did not let Player2 in, code 0002000c", "Windows не впустила Player2, код 0002000c");
        Switching(Path.Combine(a[0], "lang"));
        foreach (var w in wrong) Console.WriteLine(w); Console.WriteLine(wrong.Count == 0 ? "Language tests passed." : wrong.Count + " wrong"); return wrong.Count == 0 ? 0 : 1;
    }
}
