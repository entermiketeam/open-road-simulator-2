using System;
using System.Collections.Generic;

namespace CrashSim.Vehicles
{
    /// <summary>Visible add-on parts and bumper variants. The factory and the body mesh read it.</summary>
    public sealed class BodyKit
    {
        /// <summary>none, lip, ducktail, wing, roof, nascar</summary>
        public string Spoiler = "none";
        /// <summary>Height of a NASCAR blade spoiler, m.</summary>
        public float SpoilerHeight = 0.15f;
        /// <summary>stock, sport, heavy (steel / bull bar)</summary>
        public string FrontBumper = "stock", RearBumper = "stock";
        public bool Skirts, HoodScoop, RoofRack, Flares;
        /// <summary>Flat plate under the nose (2008 and 2022 stock cars).</summary>
        public bool Splitter;
        /// <summary>Wrecker equipment: lifting boom, hook, wheel-lift, roof light bar.</summary>
        public bool TowRig;
        /// <summary>Police equipment: a red and blue light bar across the roof.</summary>
        public bool PoliceBar;
        /// <summary>Rim diameter as a share of the wheel radius (bigger rims, lower profile tyres).</summary>
        public float RimShare = 0.64f;

        public BodyKit Clone() { return (BodyKit)MemberwiseClone(); }

        /// <summary>Everything that changes the body mesh, as a short key (identical keys share one mesh).</summary>
        public string MeshKey
        {
            get
            {
                return Spoiler + (Spoiler == "nascar" ? ((int)(SpoilerHeight * 100)).ToString() : "") + "|" + (Skirts ? "s" : "") + (HoodScoop ? "h" : "") + (RoofRack ? "r" : "") + (Flares ? "f" : "") + (Splitter ? "p" : "") + (TowRig ? "t" : "") + (PoliceBar ? "b" : "");
            }
        }
    }

    /// <summary>
    /// The player's modifications to one car, as sent by the client. Everything is validated against
    /// <see cref="TuningCatalog"/> before it touches a <see cref="VehicleSpec"/>.
    /// </summary>
    public sealed class TuningSetup
    {
        public readonly Dictionary<string, string> Parts = new Dictionary<string, string>();
        public readonly Dictionary<string, float> Values = new Dictionary<string, float>();

        public string Part(string key, string fallback) { string v; return Parts.TryGetValue(key, out v) ? v : fallback; }
        public float Value(string key, float fallback) { float v; return Values.TryGetValue(key, out v) && !float.IsNaN(v) && !float.IsInfinity(v) ? v : fallback; }

        /// <summary>Reads the client's JSON object (strings become parts, numbers become values).</summary>
        public static TuningSetup From(Dictionary<string, object> d)
        {
            TuningSetup t = new TuningSetup();
            if (d == null) return t;
            foreach (KeyValuePair<string, object> kv in d)
            {
                if (kv.Value is string) t.Parts[kv.Key] = (string)kv.Value;
                else if (kv.Value is double) t.Values[kv.Key] = (float)(double)kv.Value;
                else if (kv.Value is bool) t.Values[kv.Key] = (bool)kv.Value ? 1f : 0f;
            }
            return t;
        }
    }

    /// <summary>One adjustable value: allowed range and the stock setting.</summary>
    public struct TuningRange
    {
        public float Min, Max, Step, Default;
        public TuningRange(float min, float max, float step, float def) { Min = min; Max = max; Step = step; Default = def; }
    }

    /// <summary>What can be changed on one car. Different cars offer different parts.</summary>
    public sealed class TuningOptions
    {
        /// <summary>Category -> allowed choices; the first one is stock.</summary>
        public readonly Dictionary<string, string[]> Parts = new Dictionary<string, string[]>();
        public readonly Dictionary<string, TuningRange> Ranges = new Dictionary<string, TuningRange>();
    }

    /// <summary>Per-car parts catalogue and the rules that turn a <see cref="TuningSetup"/> into a modified spec.</summary>
    public static class TuningCatalog
    {
        static readonly Dictionary<string, TuningOptions> Cache = new Dictionary<string, TuningOptions>();

        public static TuningOptions For(VehicleSpec stock)
        {
            TuningOptions o;
            lock (Cache) if (Cache.TryGetValue(stock.Id, out o)) return o;
            o = new TuningOptions();
            string id = stock.Id;
            bool racing = stock.Racing;
            Action<string, string[]> part = (k, v) => o.Parts[k] = v;
            if (racing)
            {
                part("rimStyle", new[] { "racing", "steel", "five" });
                part("livery", new[] { "team", "stripes", "two_tone", "plain" });
                part("spoiler", new[] { "nascar_mid", "nascar_low", "nascar_high" });
                part("engine", new[] { "open", "tapered", "plate" });
                part("suspension", new[] { "oval", "short_track", "superspeedway" });
                part("brakes", new[] { "oval", "short_track" });
                part("gearbox", new[] { "stock", "short", "long" });
                part("drive", new[] { "rwd" });
                part("tyres", new[] { "hard", "soft" });
                part("bumperF", new[] { "stock" });
                part("bumperR", new[] { "stock" });
                o.Ranges["number"] = new TuningRange(0, 99, 1, stock.Number);
            }
            else
            {
                part("rimStyle", new[] { "stock", "five", "mesh", "deepdish", "steel", "racing" });
                part("livery", new[] { "plain", "stripes", "side_stripe", "two_tone", "race_number" });
                part("bumperF", id == "pickup" ? new[] { "stock", "heavy" } : id == "wagon" ? new[] { "stock", "sport", "heavy" } : new[] { "stock", "sport" });
                part("bumperR", id == "pickup" || id == "wagon" ? new[] { "stock", "heavy" } : new[] { "stock", "sport" });
                part("spoiler", id == "pickup" ? new[] { "none" } : id == "sedan" ? new[] { "none", "lip", "wing" } : id == "coupe" ? new[] { "none", "ducktail", "wing" } : new[] { "none", "roof" });
                part("skirts", id == "pickup" ? new[] { "none" } : new[] { "none", "sport" });
                part("scoop", id == "pickup" || id == "coupe" || id == "sedan" ? new[] { "none", "scoop" } : new[] { "none" });
                part("rack", id == "pickup" || id == "wagon" || id == "hatchback" ? new[] { "none", "rack" } : new[] { "none" });
                part("flares", id == "wagon" || id == "sedan" ? new[] { "none" } : new[] { "none", "flares" });
                part("engine", id == "pickup" ? new[] { "stock", "street", "sport" } : new[] { "stock", "street", "sport", "race" });
                part("turbo", id == "sedan" || id == "hatchback" || id == "wagon" ? new[] { "none", "turbo" } : new[] { "none" });
                part("suspension", id == "pickup" ? new[] { "stock", "sport", "offroad" } : new[] { "stock", "sport", "race" });
                part("brakes", new[] { "stock", "sport", "race" });
                part("gearbox", stock.Gears.Length >= 5 ? new[] { "stock", "close", "six" } : new[] { "stock", "close", "four" });
                part("drive", stock.RearDrive ? (id == "pickup" ? new[] { "rwd", "awd" } : new[] { "rwd" }) : new[] { "fwd", "awd" });
                part("tyres", id == "pickup" ? new[] { "stock", "economy", "sport", "offroad" } : new[] { "stock", "economy", "sport", "semislick" });
                part("wheels", id == "pickup" ? new[] { "stock", "plus1", "big" } : new[] { "stock", "plus1", "plus2" });
                o.Ranges["boost"] = new TuningRange(0.3f, 1f, 0.05f, 0.6f);
            }
            o.Ranges["height"] = new TuningRange(racing ? -0.02f : -0.04f, racing ? 0.02f : 0.04f, 0.005f, 0f);
            o.Ranges["stiffness"] = new TuningRange(0.75f, 1.4f, 0.05f, 1f);
            o.Ranges["damping"] = new TuningRange(0.75f, 1.4f, 0.05f, 1f);
            o.Ranges["finalDrive"] = new TuningRange(0.8f, 1.25f, 0.01f, 1f);
            o.Ranges["gearSpread"] = new TuningRange(0.85f, 1.15f, 0.01f, 1f);
            o.Ranges["revLimit"] = new TuningRange(-600f, 600f, 50f, 0f);
            o.Ranges["brakeBias"] = new TuningRange(0.5f, 0.75f, 0.01f, 0.61f);
            o.Ranges["torqueSplit"] = new TuningRange(0.3f, 0.6f, 0.05f, 0.4f);
            lock (Cache) Cache[stock.Id] = o;
            return o;
        }

        static string Pick(TuningOptions o, TuningSetup t, string key)
        {
            string[] allowed;
            if (!o.Parts.TryGetValue(key, out allowed)) return null;
            string want = t.Part(key, allowed[0]);
            return Array.IndexOf(allowed, want) >= 0 ? want : allowed[0];
        }

        static float Range(TuningOptions o, TuningSetup t, string key)
        {
            TuningRange r;
            if (!o.Ranges.TryGetValue(key, out r)) return 0f;
            return Math.Clamp(t.Value(key, r.Default), r.Min, r.Max);
        }

        static float[] Colour(TuningSetup t, string key, float[] fallback)
        {
            float r = t.Value(key + "R", -1f), g = t.Value(key + "G", -1f), b = t.Value(key + "B", -1f);
            if (r < 0f || g < 0f || b < 0f) return fallback;
            return new[] { Math.Clamp(r, 0f, 1f), Math.Clamp(g, 0f, 1f), Math.Clamp(b, 0f, 1f) };
        }

        /// <summary>A copy of the stock spec with every valid modification applied. Never changes <paramref name="stock"/>.</summary>
        public static VehicleSpec Apply(VehicleSpec stock, TuningSetup t)
        {
            VehicleSpec s = stock.Clone();
            if (t == null) return s;
            TuningOptions o = For(stock);
            s.Tuned = true;

            // ---- looks ----
            s.Color = Colour(t, "paint", s.Color);
            s.RimColor = Colour(t, "rim", s.RimColor);
            s.StripeColor = Colour(t, "stripe", s.StripeColor);
            s.RimStyle = Pick(o, t, "rimStyle") ?? s.RimStyle;
            s.Livery = Pick(o, t, "livery") ?? s.Livery;
            if (o.Ranges.ContainsKey("number")) s.Number = (int)Range(o, t, "number");

            BodyKit k = s.Kit;
            k.FrontBumper = Pick(o, t, "bumperF") ?? "stock";
            k.RearBumper = Pick(o, t, "bumperR") ?? "stock";
            string spoiler = Pick(o, t, "spoiler") ?? "none";
            k.Skirts = Pick(o, t, "skirts") == "sport";
            k.HoodScoop = Pick(o, t, "scoop") == "scoop";
            k.RoofRack = Pick(o, t, "rack") == "rack";
            k.Flares = Pick(o, t, "flares") == "flares";

            // ---- aerodynamics and mass of the add-ons ----
            if (s.Racing)
            {
                // a car keeps its own era's device: a blade spoiler, or the 2008 rear wing
                k.Spoiler = stock.Kit.Spoiler == "cot_wing" ? "cot_wing" : "nascar";
                float lvl = spoiler == "nascar_low" ? 0f : spoiler == "nascar_high" ? 2f : 1f;
                k.SpoilerHeight = 0.1f + 0.05f * lvl;
                s.LiftRear = 0.4f + 0.25f * lvl; s.CdA = 0.84f + 0.07f * lvl;
            }
            else
            {
                k.Spoiler = spoiler;
                if (spoiler == "wing") { s.LiftRear += 0.35f; s.CdA += 0.05f; s.Mass += 8f; }
                else if (spoiler == "lip" || spoiler == "ducktail") { s.LiftRear += 0.12f; s.CdA -= 0.01f; s.Mass += 2f; }
                else if (spoiler == "roof") { s.LiftRear += 0.08f; s.Mass += 3f; }
                if (k.FrontBumper == "sport") { s.LiftFront += 0.15f; s.Mass -= 4f; }
                if (k.FrontBumper == "heavy") { s.CdA += 0.06f; s.Mass += 30f; }
                if (k.RearBumper == "heavy") s.Mass += 18f;
                if (k.RearBumper == "sport") s.Mass -= 3f;
                if (k.Skirts) { s.CdA -= 0.01f; s.Mass += 6f; }
                if (k.HoodScoop) { s.CdA += 0.01f; s.Mass += 2f; }
                if (k.RoofRack) { s.CdA += 0.08f; s.Mass += 12f; }
                if (k.Flares) { s.CdA += 0.02f; s.Mass += 4f; }
            }

            // ---- engine ----
            string engine = Pick(o, t, "engine");
            float torque = 1f, peakShift = 0f, redShift = 0f;
            switch (engine)
            {
                case "street": torque = 1.12f; peakShift = 200f; redShift = 300f; break;
                case "sport": torque = 1.25f; peakShift = 400f; redShift = 600f; s.EngineMass += 5f; s.Mass += 5f; break;
                case "race": torque = 1.4f; peakShift = 700f; redShift = 1000f; s.EngineMass += 10f; s.Mass += 10f; break;
                case "tapered": torque = 0.86f; break;   // NASCAR: tapered spacer (intermediate tracks)
                case "plate": torque = 0.72f; break;     // NASCAR: restrictor plate (superspeedways)
            }
            s.PeakTorque *= torque; s.PeakRpm += peakShift; s.Redline += redShift;
            if (Pick(o, t, "turbo") == "turbo") { s.TurboBoost = Range(o, t, "boost"); s.EngineMass += 12f; s.Mass += 12f; }
            s.Redline = Math.Max(s.PeakRpm + 900f, s.Redline + Range(o, t, "revLimit"));

            // ---- suspension ----
            float spring = 1f, damp = 1f, ride = 0f;
            switch (Pick(o, t, "suspension"))
            {
                case "sport": spring = 1.35f; damp = 1.3f; ride = -0.025f; break;
                case "race": spring = 1.75f; damp = 1.6f; ride = -0.045f; break;
                case "offroad": spring = 0.85f; damp = 1.15f; ride = 0.06f; break;
                case "short_track": spring = 0.9f; damp = 0.95f; break;
                case "superspeedway": spring = 1.15f; damp = 1.1f; ride = -0.01f; break;
            }
            s.SpringRate *= spring * Range(o, t, "stiffness");
            s.AntiRoll *= spring * Range(o, t, "stiffness");
            // dampers stiffer than this would need a faster solver; the factory also guards the limit
            s.Damping *= Math.Min(1.35f, damp * Range(o, t, "damping"));
            s.RideOffset = ride + Range(o, t, "height");

            // ---- brakes ----
            switch (Pick(o, t, "brakes"))
            {
                case "sport": s.BrakeTorque *= 1.25f; break;
                case "race": s.BrakeTorque *= 1.5f; break;
                case "short_track": s.BrakeTorque *= 1.2f; break;
            }
            float bias = Range(o, t, "brakeBias");
            s.BrakeFront = bias * 1.65f; s.BrakeRear = (1f - bias) * 1.65f;

            // ---- gearbox and final drive ----
            float[] g = (float[])stock.Gears.Clone();
            string box = Pick(o, t, "gearbox");
            if (box == "close" || box == "short") g = Spread(g, 0.82f);
            else if (box == "long") g = Spread(g, 1.12f);
            else if (box == "six" || box == "four")
            {
                // one more gear between first and a slightly taller top gear
                int n = g.Length + 1; float first = g[0], top = g[g.Length - 1] * 0.92f;
                float[] ng = new float[n];
                for (int i = 0; i < n; i++) ng[i] = first * MathF.Pow(top / first, MathF.Pow(i / (float)(n - 1), 0.85f));
                g = ng;
            }
            g = Spread(g, Range(o, t, "gearSpread"));
            s.Gears = g;
            s.FinalDrive *= Range(o, t, "finalDrive");
            if (box == "short") s.FinalDrive *= 1.08f;
            if (box == "long") s.FinalDrive *= 0.93f;

            // ---- drivetrain ----
            string drive = Pick(o, t, "drive");
            s.AllWheelDrive = drive == "awd";
            if (drive == "rwd") s.RearDrive = true; else if (drive == "fwd") s.RearDrive = false;
            if (s.AllWheelDrive) { s.Mass += 35f; s.FrontTorqueShare = Range(o, t, "torqueSplit"); }

            // ---- tyres and wheels ----
            switch (Pick(o, t, "tyres"))
            {
                case "economy": s.Grip *= 0.92f; break;
                case "sport": s.Grip *= 1.08f; break;
                case "semislick": s.Grip *= 1.16f; break;
                case "offroad": s.Grip *= 0.97f; s.OffroadTyres = true; break;
                case "soft": s.Grip *= 1.06f; break;
            }
            switch (Pick(o, t, "wheels"))
            {
                case "plus1": k.RimShare = 0.72f; s.Grip *= 1.02f; break;
                case "plus2": k.RimShare = 0.8f; s.Grip *= 1.04f; s.Mass += 4f; break;
                case "big": s.WheelRadius += 0.04f; k.RimShare = 0.58f; s.Mass += 20f; break;
            }
            return s;
        }

        /// <summary>Spreads (>1) or closes up (<1) the ratios around the top gear.</summary>
        static float[] Spread(float[] g, float e)
        {
            float top = g[g.Length - 1];
            float[] o = new float[g.Length];
            for (int i = 0; i < g.Length; i++) o[i] = top * MathF.Pow(g[i] / top, e);
            return o;
        }
    }
}
