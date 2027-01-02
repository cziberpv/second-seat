using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;

class HeldPad { public string part, rule, live; }

class SeatPads
{
    readonly string[] chosen; readonly SecurityIdentifier ownerName, guestName;
    readonly HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase); DateTime next; static readonly List<string> busy = new List<string>();

    public SeatPads(string[] chosen, uint owner, uint guest)
    {
        this.chosen = chosen ?? new string[0]; ownerName = Session.User(owner); guestName = Session.User(guest);
    }

    public static bool ForSeat(IEnumerable<string> chosen, string name) { return chosen.Any(c => HidDevice.Is(c, name)); }
    public static string Only(SecurityIdentifier who) { return "D:P(A;;FA;;;SY)(A;;0x1201bf;;;" + who.Value + ")"; }

    const string Usual = "D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x1201bf;;;WD)(A;;0x1200a9;;;RC)";
    static bool Ours(string rule) { return rule != null && Regex.IsMatch(rule, @"^D:P?\(A;;FA;;;SY\)\(A;;(FA|0x1201bf);;;S-1-(5-21|12-1)-[-\d]+\)$"); }
    public static HeldPad Before(string part, string rule, string live) { return new HeldPad { part = part, rule = Ours(rule) ? null : rule, live = Ours(live) ? Usual : live }; }

    public static string Advice(string text)
    {
        if (busy.Count == 0) return text;
        text += "|Switch this controller off and on again: " + string.Join(", ", busy); busy.Clear();

        return text;
    }

    public void Share() { Share(HidDevice.Pads, Keep); }

    internal void Share(Func<Dictionary<string, string>> find, Action<string, string> keep)
    {
        if (chosen.Length == 0 || DateTime.UtcNow < next) return;
        next = DateTime.UtcNow.AddSeconds(2);

        try { foreach (var pad in find().Where(p => done.Add(p.Key))) keep(pad.Key, pad.Value); }
        catch (Exception e) { Files.Note("controllers: " + e.Message); }
    }

    void Keep(string part, string name)
    {
        try
        {
            var seat = ForSeat(chosen, name); var rule = Only(seat ? guestName : ownerName); var doors = HidDevice.PadDoors(part); var held = Files.Pads();
            held.AddRange(doors.Where(d => !held.Any(h => h.part.Equals(d, StringComparison.OrdinalIgnoreCase))).Select(d => Before(d, HidDevice.Rule(d), HidDevice.Live(d)))); Files.Remember(held);
            foreach (var d in doors) { HidDevice.Allow(d, rule); HidDevice.AllowNow(d, rule); }

            try { HidDevice.Restart(doors.Last()); }
            catch (Exception e) { Files.Note(e.Message); busy.Add(HidDevice.PadTitle(part)); }
            for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < 3000 && !Ours(HidDevice.Live(part)); ) Thread.Sleep(100);
            Files.Note("controller " + name + " for the " + (seat ? "second" : "first") + " seat: " + (Ours(HidDevice.Live(part)) ? "held" : "not held yet"));
        }
        catch (Exception e) { Files.Note("controller " + name + " is not held: " + e.Message); }
    }

    static bool Reopen(HeldPad h)
    {
        string now = null;
        try { if (h.live != null) HidDevice.AllowNow(h.part, h.live); now = HidDevice.Live(h.part); } catch (Exception e) { Files.Note(e.Message); }

        return now != null && !Ours(now);
    }

    public static void Free()
    {
        try
        {
            busy.Clear(); var held = Files.Pads(); if (held.Count == 0) return;
            var stuck = new List<HeldPad>(); var closed = new List<string>(); var ignored = 0;
            foreach (var h in held)
                try { if (!HidDevice.IsPad(h.part)) ignored++; else { HidDevice.Allow(h.part, h.rule); if (!Reopen(h)) closed.Add(h.part); } }
                catch (Exception e) { stuck.Add(h); Files.Note("controller did not return, the next start tries again: " + e.Message); }
            foreach (var part in closed) try { HidDevice.Restart(part); } catch (Exception e) { Files.Note(e.Message + ". It is free again once it is switched off and on"); busy.Add(HidDevice.PadTitle(part)); }
            Files.Remember(stuck); Files.Note("controllers given back: " + (held.Count - stuck.Count - ignored) + " of " + held.Count + (ignored == 0 ? "" : ", not controllers: " + ignored));
        }
        catch (Exception e) { Files.Note("controllers did not return: " + e.Message); }
    }
}
