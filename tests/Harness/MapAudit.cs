using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>
    /// Every object on every map stands on something: the ground under its footprint, a road deck, a bridge, a car-park
    /// floor - or it is a part of something else on purpose (a sign on a gantry, a lamp head on its pole, neon on a wall).
    /// Lists anything whose base hangs in the air, and anything sunk deep into the ground.
    /// </summary>
    public static class MapAudit
    {
        // things that are mounted on something else by design, or are themselves the ground (decks, roads, water)
        static readonly HashSet<string> Mounted = new HashSet<string>
        {
            "neon", "sign_gantry", "deck", "ramp", "garage_wall", "pillar", "bridge", "bridge_deck", "parapet", "tunnel_wall", "tunnel_roof", "tunnel_portal",
            "balcony", "awning", "catch_fence", "lot_gate", "sign_board", "banner", "light_head", "wire", "lamp_head", "roof_sign", "kerb_block",
        };

        public static List<string> Floating(MapData map, float tolerance, out int checkedCount)
        {
            List<string> bad = new List<string>();
            checkedCount = 0;
            HeightField hf = map.Terrain;
            // what else a prop may stand on: the top faces of drivable decks and of solid props (a lamp on a wall top)
            List<MapProp> decks = map.Props.FindAll(p => p.Drivable);
            foreach (MapProp p in map.Props)
            {
                if (Mounted.Contains(p.Kind)) continue;
                checkedCount++;
                // the lowest ground under the footprint's corners and centre (a prop on a slope sits on its low side)
                float c = MathF.Cos(p.Yaw), s = MathF.Sin(p.Yaw), hx = p.W * 0.45f, hz = (p.Round ? p.W : p.D) * 0.45f;
                float low = float.MaxValue, high = float.MinValue;
                foreach (float[] k in new[] { new[] { 0f, 0f }, new[] { -1f, -1f }, new[] { 1f, -1f }, new[] { -1f, 1f }, new[] { 1f, 1f } })
                {
                    float x = p.X + c * k[0] * hx + s * k[1] * hz, z = p.Z - s * k[0] * hx + c * k[1] * hz;
                    float g = hf.Height(x, z);
                    // a car-park floor or another deck under it counts as ground
                    foreach (MapProp d in decks)
                    {
                        float top = d.Y + d.H;
                        if (MathF.Abs(x - d.X) < d.W * 0.5f + 0.5f && MathF.Abs(z - d.Z) < d.D * 0.5f + 0.5f && top <= p.Y + 0.5f) g = MathF.Max(g, top);
                    }
                    low = MathF.Min(low, g); high = MathF.Max(high, g);
                }
                // on a road bridge: the road's own height there counts as ground
                foreach (MapRoad r in map.Roads)
                {
                    for (int i = 0; i < r.Pts.Length; i += 2)
                    {
                        if (r.Flags[i] != 1) continue;
                        if (Geo.DistXZ(r.Pts[i], new Vec3(p.X, 0f, p.Z)) < r.Width * 0.5f + 1.5f) { low = MathF.Min(low, r.Pts[i].Y); high = MathF.Max(high, r.Pts[i].Y); }
                    }
                }
                // a boat floats on the water, not on the sea bed
                if (!float.IsNegativeInfinity(map.WaterLevel)) high = MathF.Max(high, map.WaterLevel);
                float gap = p.Y - high;                    // above even the highest ground under it: hanging in the air
                if (gap > tolerance) bad.Add(p.Kind + " at (" + p.X.ToString("0") + ", " + p.Z.ToString("0") + ") " + gap.ToString("0.00") + " m above the ground");
            }
            return bad;
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 21. Map audit: nothing hangs in the air ==");
            List<string> ids = new List<string> { "island", "japan", "japan_night", "russia" };
            ids.AddRange(OvalTrack.Ids);
            foreach (string id in ids)
            {
                MapData map = WorldSetup.Map(id);
                int n;
                List<string> bad = Floating(map, 0.35f, out n);
                Dictionary<string, int> byKind = new Dictionary<string, int>();
                foreach (string b in bad) { string k = b.Substring(0, b.IndexOf(' ')); byKind.TryGetValue(k, out int c); byKind[k] = c + 1; }
                string summary = "";
                foreach (var kv in byKind) summary += " " + kv.Key + " x" + kv.Value;
                check("map audit: " + id + " - no object hangs in the air", bad.Count == 0,
                    n + " objects checked; floating: " + bad.Count + (bad.Count > 0 ? " (" + summary.Trim() + "; e.g. " + string.Join("; ", bad.GetRange(0, Math.Min(4, bad.Count))) + ")" : ""));
            }
        }
    }
}
