using System;
using System.Collections.Generic;
using System.Text;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>
    /// The player's own racing identity: team name, car name, number, two colours, two sponsors and a paint scheme.
    /// It is painted on any NASCAR car the player drives; the race tower and results show the number.
    /// </summary>
    public sealed class Livery
    {
        public string Team = "Thunder Road Racing", Car = "Rookie", Sponsor = "VOLTA", Sponsor2 = "MAXGRIP", Design = Twenty;
        public int Number = 20;
        public float[] Color = { 0.06f, 0.07f, 0.09f }, Color2 = { 0.98f, 0.76f, 0.12f };

        /// <summary>The special scheme made for car number 20.</summary>
        public const string Twenty = "twenty";

        public static bool ValidDesign(string d) { return d == Twenty || Array.IndexOf(Gameplay.Team.Designs, d) >= 0; }

        public void ApplyTo(VehicleSpec s)
        {
            s.Number = Number; s.TeamName = Team; s.CarName = Car; s.Sponsor = Sponsor; s.Sponsor2 = Sponsor2; s.Design = Design;
            s.Color = (float[])Color.Clone(); s.StripeColor = (float[])Color2.Clone();
        }

        /// <summary>Reads what the browser sent, keeping only sensible values (anything else falls back to the default).</summary>
        public static Livery Parse(Dictionary<string, object> d)
        {
            Livery l = new Livery();
            l.Team = Clean(Str(d, "team"), 24, l.Team);
            l.Car = Clean(Str(d, "name"), 20, l.Car);
            object n;
            if (d.TryGetValue("num", out n) && n is double num && num >= 0 && num <= 99) l.Number = (int)num;
            string sp = Str(d, "sp1"), sp2 = Str(d, "sp2"), design = Str(d, "design");
            if (sp != null && Array.IndexOf(Gameplay.Team.SponsorChoices, sp) >= 0) l.Sponsor = sp;
            if (sp2 != null && Array.IndexOf(Gameplay.Team.SponsorChoices, sp2) >= 0) l.Sponsor2 = sp2;
            if (design != null && ValidDesign(design)) l.Design = design;
            if (l.Design == Twenty && l.Number != 20) l.Design = "classic";   // the #20 scheme is drawn around the number 20
            l.Color = Rgb(d, "c1", l.Color); l.Color2 = Rgb(d, "c2", l.Color2);
            return l;
        }

        static string Str(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) ? v as string : null; }

        static float[] Rgb(Dictionary<string, object> d, string key, float[] fallback)
        {
            object v;
            if (!d.TryGetValue(key, out v) || !(v is List<object> list) || list.Count != 3) return fallback;
            float[] c = new float[3];
            for (int i = 0; i < 3; i++) { if (!(list[i] is double x) || double.IsNaN(x)) return fallback; c[i] = (float)Math.Clamp(x, 0.0, 1.0); }
            return c;
        }

        /// <summary>Letters, digits, spaces and a little punctuation; trimmed to <paramref name="max"/> characters.</summary>
        public static string Clean(string s, int max, string fallback)
        {
            if (s == null) return fallback;
            StringBuilder sb = new StringBuilder();
            foreach (char ch in s)
            {
                if (sb.Length >= max) break;
                if (char.IsLetterOrDigit(ch) || ch == ' ' || "-&.'!#/".IndexOf(ch) >= 0) sb.Append(ch);
            }
            string o = sb.ToString().Trim();
            return o.Length == 0 ? fallback : o;
        }
    }
}
