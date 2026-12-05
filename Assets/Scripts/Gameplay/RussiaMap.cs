using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Gameplay
{
    /// <summary>
    /// Zimogorsk: a small Russian town in winter, on a snowy plain cut by a frozen river. A Soviet-era district of
    /// five-storey panel blocks (khrushchyovki), nine-storey blocks and a tower round a main avenue, shops and bus stops,
    /// rows of lock-up garages at its edge; a country road through birch and spruce forest, over the river, to a village
    /// of log houses behind picket fences with a small church. Snow everywhere: ploughed banks along the streets, packed
    /// snow on the roads (a third of the grip of dry asphalt off the cleared avenue), tall street lamps, Russian road
    /// signs, the town's name sign at its entrance. Traffic drives on the right.
    /// </summary>
    public static class RussiaMap
    {
        public const float X0 = -600f, Z0 = -500f, Cell = 1f;
        public const int Nx = 1201, Nz = 1001;
        const float RenderCell = 2.5f, TownLevel = 12f;
        static MapData _map;
        static readonly object Gate = new object();
        public static MapData Get() { lock (Gate) { return _map ?? (_map = Build()); } }

        // the river: a frozen bend across the north of the map
        static float RiverZ(float x) { return 250f + 40f * MathF.Sin(x / 180f); }

        static float Natural(float x, float z)
        {
            // a snowy plain, gently rolling, lower towards the river
            float h = TownLevel + 2.5f * Geo.Fbm(x / 140f, z / 140f, 3) + 0.008f * (x + 600f);
            h += 6f * Geo.SmoothStep(300f, 480f, MathF.Abs(z - 60f)) * Geo.Fbm(x / 200f + 3f, z / 200f, 2);
            float d = MathF.Abs(z - RiverZ(x));
            // the river's valley and its frozen bed, 4 m down
            h -= 4.5f * (1f - Geo.SmoothStep(10f, 45f, d));
            return h;
        }

        // the town grid: a main avenue east-west and one north-south, streets between the blocks
        static readonly float[] Xs = { -560f, -450f, -340f, -230f, -120f };
        static readonly float[] Zs = { -440f, -330f, -220f, -110f, 0f, 110f };
        public static bool InTown(float x, float z) { return x > -580f && x < -100f && z > -460f && z < 130f; }

        static MapData Build()
        {
            MapBuilder B = new MapBuilder(X0, Z0, Cell, Nx, Nz) { HasPavement = t => t == "ru_prospekt" || t == "ru_street" };
            MapData map = new MapData { Id = "russia", WaterLevel = float.NegativeInfinity, Region = "ru", Sky = "winter" };
            float[] h0 = B.Grid(Natural);
            List<Vec3> nodes = map.Junctions;
            Dictionary<long, int> at = new Dictionary<long, int>();
            Func<float, float, int> node = (x, z) =>
            {
                long k = ((long)(int)x << 32) ^ (uint)(int)z;
                if (!at.TryGetValue(k, out int id)) { nodes.Add(new Vec3(x, 0f, z)); id = nodes.Count - 1; at[k] = id; }
                return id;
            };
            List<RoadPlan> plans = new List<RoadPlan>();
            Action<string, string, float, float, int, int> road = (id, type, w, limit, a, b) =>
                plans.Add(new RoadPlan { Id = id, Type = type, Width = w, Limit = limit, NodeA = a, NodeB = b, Traffic = true, Pts = MapBuilder.Line(nodes[a], nodes[b]), MaxGrade = 0.07f, MinHeight = 2f, Blend = 4f, Window = 6 });

            // ---- the town: the avenue (prospekt) along z = -110 and x = -340, streets on the other lines ----
            for (int i = 0; i < Xs.Length; i++)
                for (int j = 0; j < Zs.Length; j++)
                {
                    float x = Xs[i], z = Zs[j];
                    if (j + 1 < Zs.Length)
                    {
                        bool pr = x == -340f;
                        road((pr ? "prospekt_ns" : "street_ns") + i + "_" + j, pr ? "ru_prospekt" : "ru_street", pr ? 15f : 9f, pr ? 16.7f : 11.1f, node(x, z), node(x, Zs[j + 1]));
                    }
                    if (i + 1 < Xs.Length)
                    {
                        bool pr = z == -110f;
                        road((pr ? "prospekt_ew" : "street_ew") + i + "_" + j, pr ? "ru_prospekt" : "ru_street", pr ? 15f : 9f, pr ? 16.7f : 11.1f, node(x, z), node(Xs[i + 1], z));
                    }
                }
            // ---- the country road: east out of town through the forest, over the river, to the village ----
            int townEast = node(-120f, -110f), village = node(410f, 330f), fork = node(150f, -40f), south = node(380f, -380f);
            plans.Add(new RoadPlan { Id = "country_e", Type = "ru_country", Width = 7.5f, Limit = 16.7f, NodeA = townEast, NodeB = fork, Traffic = true, MaxGrade = 0.07f, MinHeight = 2f, Blend = 6f, Window = 10,
                Pts = MapBuilder.Line(nodes[townEast], new Vec3(-20f, 0f, -120f), new Vec3(70f, 0f, -70f), nodes[fork]) });
            plans.Add(new RoadPlan { Id = "country_n", Type = "ru_country", Width = 7.5f, Limit = 16.7f, NodeA = fork, NodeB = village, Traffic = true, Structures = true, MaxGrade = 0.07f, MinHeight = 2f, Blend = 6f, Window = 10,
                Pts = MapBuilder.Line(nodes[fork], new Vec3(230f, 0f, 60f), new Vec3(300f, 0f, 200f), new Vec3(330f, 0f, 290f), nodes[village]) });
            plans.Add(new RoadPlan { Id = "country_s", Type = "ru_country", Width = 7f, Limit = 16.7f, NodeA = fork, NodeB = south, Traffic = true, MaxGrade = 0.07f, MinHeight = 2f, Blend = 6f, Window = 10,
                Pts = MapBuilder.Line(nodes[fork], new Vec3(260f, 0f, -170f), new Vec3(330f, 0f, -290f), nodes[south]) });
            // the village's own street
            int vEnd = node(520f, 420f);
            plans.Add(new RoadPlan { Id = "village_st", Type = "ru_village", Width = 6f, Limit = 11.1f, NodeA = village, NodeB = vEnd, Traffic = true, MaxGrade = 0.08f, MinHeight = 2f, Blend = 5f, Window = 8,
                Pts = MapBuilder.Line(nodes[village], new Vec3(470f, 0f, 370f), nodes[vEnd]) });

            B.Lay(map, plans, h0, i => TownLevel);
            // the roads in winter: the avenue is ploughed down to wet asphalt, everything else is packed snow
            foreach (MapRoad r in map.Roads) r.SurfaceType = r.Type == "ru_prospekt" ? Surface.Asphalt : Surface.SnowRoad;
            int n = Nx * Nz;
            byte[] surf = new byte[n];
            for (int iz = 0; iz < Nz; iz++)
                for (int ix = 0; ix < Nx; ix++)
                {
                    int c = iz * Nx + ix;
                    float x = X0 + ix * Cell, z = Z0 + iz * Cell;
                    surf[c] = MathF.Abs(z - RiverZ(x)) < 11f ? Surface.Ice : Surface.Snow;
                }
            float[] key, renderKey;
            Func<MapRoad, float> blendOf = r => r.Type == "ru_country" ? 6f : 3f;
            float[] h1 = B.Carve(h0, surf, map.Roads, blendOf, false, out key, nodes);
            float[] hr = B.Carve(h0, null, map.Roads, blendOf, true, out renderKey, nodes);
            B.Finalize(map, h1, hr, surf, key, renderKey, RenderCell, "russia", false);

            Placer P = new Placer(B, h1, key);
            Props(map, P);

            // ---- the player starts on the avenue in the middle of town, facing east, keeping right ----
            MapRoad ave = map.Roads.Find(r => r.Id.StartsWith("prospekt_ew2"));
            int si = ave.Pts.Length / 2;
            Vec3 sp = ave.Pts[si], sd = (ave.Pts[si + 1] - ave.Pts[si]).Normalized;
            map.Spawn = sp + new Vec3(sd.Z, 0f, -sd.X) * (ave.Width * 0.25f);
            map.SpawnYaw = MathF.Atan2(sd.X, sd.Z);
            return map;
        }

        static readonly float[][] Panel = { new[] { 0.78f, 0.76f, 0.72f }, new[] { 0.7f, 0.68f, 0.66f }, new[] { 0.82f, 0.74f, 0.62f }, new[] { 0.66f, 0.7f, 0.74f } };
        static readonly float[][] Logs = { new[] { 0.42f, 0.29f, 0.18f }, new[] { 0.5f, 0.36f, 0.22f }, new[] { 0.36f, 0.25f, 0.17f } };
        static readonly float[][] Trim = { new[] { 0.2f, 0.45f, 0.75f }, new[] { 0.85f, 0.85f, 0.82f }, new[] { 0.3f, 0.55f, 0.35f }, new[] { 0.75f, 0.2f, 0.18f } };

        static void Props(MapData map, Placer P)
        {
            Rng rng = new Rng(20261125);
            List<MapProp> props = map.Props;

            // ---- the town: panel blocks set back from the streets, courtyards between them ----
            foreach (MapRoad road in map.Roads)
            {
                bool town = road.Type == "ru_prospekt" || road.Type == "ru_street";
                if (!town) continue;
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    float total = (road.Pts.Length - 1) * 2f, pos = 16f;
                    while (pos < total - 16f)
                    {
                        int i = Math.Min(road.Pts.Length - 2, (int)(pos / 2f));
                        Vec3 p = road.Pts[i], dir = (road.Pts[i + 1] - road.Pts[i]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X) * sideSign;
                        float r = rng.Next();
                        string kind; float w, d, hgt; int floors;
                        if (road.Type == "ru_prospekt" && r < 0.3f) { kind = "ru_panel"; floors = 9; w = 13f; d = rng.Range(36f, 50f); }
                        else if (r < 0.08f) { kind = "ru_panel"; floors = 16; w = 18f; d = 22f; }
                        else if (r < 0.2f) { kind = "ru_shop"; floors = 1; w = 10f; d = rng.Range(12f, 18f); }
                        else { kind = "ru_panel"; floors = 5; w = 12f; d = rng.Range(48f, 68f); }
                        hgt = kind == "ru_shop" ? 4.2f : floors * 2.8f + 1.2f;
                        float setback = road.Width * 0.5f + (kind == "ru_shop" ? 5f : rng.Range(10f, 16f)) + w * 0.5f;
                        float x = p.X + side.X * setback, z = p.Z + side.Z * setback;
                        float yaw = MathF.Atan2(dir.X, dir.Z) + (sideSign > 0 ? MathF.PI : 0f);
                        pos += d + rng.Range(8f, 18f);
                        if (!P.ClearOfRoads(x, z, w, d, yaw, 2f) || !P.Free(x, z, MathF.Min(w, d) * 0.5f)) continue;
                        float[] g = P.Span(x, z, w, d, yaw);
                        if (g[1] - g[0] > 3f) continue;
                        props.Add(new MapProp { Kind = kind, X = x, Y = g[0] - 0.3f, Z = z, W = w, H = g[1] - g[0] + 0.3f + hgt, D = d, Yaw = yaw,
                            Color = Panel[rng.Int(Panel.Length)], Color2 = Trim[rng.Int(Trim.Length)], Variant = floors + (rng.Int(8) << 6) });
                        P.Take(x, z, MathF.Max(w, d) * 0.55f);
                        // a bus stop in front of some of them
                        if (kind == "ru_panel" && rng.Next() < 0.18f)
                        {
                            float bx = p.X + side.X * (road.Width * 0.5f + 2.2f), bz = p.Z + side.Z * (road.Width * 0.5f + 2.2f);
                            if (P.Free(bx, bz, 1.5f)) { props.Add(new MapProp { Kind = "ru_busstop", X = bx, Y = P.Ground(bx, bz), Z = bz, W = 1.6f, H = 2.5f, D = 4f, Yaw = yaw, Color = new[] { 0.3f, 0.5f, 0.7f } }); P.Take(bx, bz, 2.5f); }
                        }
                    }
                }
                // ploughed snow banks along both edges, and the street lamps
                for (int i = 2; i + 2 < road.Pts.Length; i += 4)
                {
                    Vec3 p = road.Pts[i], dir = (road.Pts[i + 1] - road.Pts[i]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X);
                    bool nearJunction = false;
                    foreach (Vec3 j in map.Junctions) if (Geo.DistXZ(j, p) < road.Width + 6f) { nearJunction = true; break; }
                    if (nearJunction) continue;
                    foreach (float s in new[] { -1f, 1f })
                    {
                        float bx = p.X + side.X * s * (road.Width * 0.5f + 0.8f), bz = p.Z + side.Z * s * (road.Width * 0.5f + 0.8f);
                        props.Add(new MapProp { Kind = "snowbank", X = bx, Y = P.Ground(bx, bz) - 0.1f, Z = bz, W = 1.3f, H = 0.55f + 0.3f * rng.Next(), D = 7.5f, Yaw = MathF.Atan2(dir.X, dir.Z), Solid = false });
                    }
                    if ((i / 4) % 3 == 0)
                    {
                        float lx = p.X + side.X * (road.Width * 0.5f + 2f), lz = p.Z + side.Z * (road.Width * 0.5f + 2f);
                        if (P.Free(lx, lz, 0.6f)) { props.Add(new MapProp { Kind = "ru_lamp", X = lx, Y = P.Ground(lx, lz), Z = lz, W = 0.28f, H = 9.5f, D = 0.28f, Round = true, Yaw = MathF.Atan2(-side.X, -side.Z), Color = new[] { 0.62f, 0.62f, 0.6f } }); P.Take(lx, lz, 0.5f); }
                    }
                }
            }
            // speed limit signs and the town's name at its edge
            foreach (MapRoad road in map.Roads)
            {
                if (road.Pts.Length < 8) continue;
                Vec3 p = road.Pts[3], dir = (road.Pts[4] - road.Pts[3]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X);
                float x = p.X + side.X * (road.Width * 0.5f + 1.4f), z = p.Z + side.Z * (road.Width * 0.5f + 1.4f);
                if (!P.Free(x, z, 0.6f)) continue;
                int limit = road.Type == "ru_prospekt" ? 60 : road.Type == "ru_country" ? 60 : 40;
                props.Add(new MapProp { Kind = "ru_speed", X = x, Y = P.Ground(x, z), Z = z, W = 0.08f, H = 2.7f, D = 0.08f, Round = true, Yaw = MathF.Atan2(-dir.X, -dir.Z), Variant = limit });
                P.Take(x, z, 0.5f);
            }
            {
                MapRoad ce = map.Roads.Find(r => r.Id == "country_e");
                Vec3 p = ce.Pts[6], dir = (ce.Pts[7] - ce.Pts[6]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X);
                float x = p.X + side.X * (ce.Width * 0.5f + 1.6f), z = p.Z + side.Z * (ce.Width * 0.5f + 1.6f);
                props.Add(new MapProp { Kind = "ru_town", X = x, Y = P.Ground(x, z), Z = z, W = 2.2f, H = 2.6f, D = 0.1f, Yaw = MathF.Atan2(dir.X, dir.Z), Solid = false });
            }
            // ---- lock-up garages in rows at the south-east edge of town ----
            for (int row = 0; row < 3; row++)
                for (int k = 0; k < 10; k++)
                {
                    float x = -230f + k * 3.6f, z = -470f + row * 12f;
                    if (!P.ClearOfRoads(x, z, 3.4f, 6f, 0f, 1f) || !P.Free(x, z, 1.5f)) continue;
                    float g = P.Ground(x, z);
                    props.Add(new MapProp { Kind = "ru_garage", X = x, Y = g - 0.1f, Z = z, W = 3.4f, H = 2.6f, D = 6f, Yaw = row % 2 == 0 ? 0f : MathF.PI, Color = Trim[rng.Int(Trim.Length)] });
                }

            // ---- the village: log houses with carved window frames behind picket fences, and the church ----
            MapRoad vs = map.Roads.Find(r => r.Id == "village_st"), cn = map.Roads.Find(r => r.Id == "country_n");
            foreach (MapRoad road in new[] { vs, cn })
            {
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    float total = (road.Pts.Length - 1) * 2f, pos = road == cn ? total - 140f : 10f;
                    while (pos < total - 8f)
                    {
                        int i = Math.Min(road.Pts.Length - 2, (int)(pos / 2f));
                        Vec3 p = road.Pts[i], dir = (road.Pts[i + 1] - road.Pts[i]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X) * sideSign;
                        float w = rng.Range(7f, 9f), d = rng.Range(8f, 10f), setback = road.Width * 0.5f + 6f + w * 0.5f;
                        float x = p.X + side.X * setback, z = p.Z + side.Z * setback, yaw = MathF.Atan2(dir.X, dir.Z) + (sideSign > 0 ? MathF.PI : 0f);
                        pos += d + rng.Range(10f, 16f);
                        if (!P.ClearOfRoads(x, z, w, d, yaw, 2f) || !P.Free(x, z, MathF.Max(w, d) * 0.5f)) continue;
                        float[] g = P.Span(x, z, w, d, yaw);
                        if (g[1] - g[0] > 2f) continue;
                        props.Add(new MapProp { Kind = "ru_izba", X = x, Y = g[0] - 0.2f, Z = z, W = w, H = g[1] - g[0] + 0.2f + 6.4f, D = d, Yaw = yaw, Color = Logs[rng.Int(Logs.Length)], Color2 = Trim[rng.Int(Trim.Length)], Variant = rng.Int(4) });
                        P.Take(x, z, MathF.Max(w, d) * 0.6f);
                        // the picket fence along the street in front of it
                        float fx = p.X + side.X * (road.Width * 0.5f + 2.2f), fz = p.Z + side.Z * (road.Width * 0.5f + 2.2f);
                        props.Add(new MapProp { Kind = "ru_fence", X = fx, Y = P.Ground(fx, fz), Z = fz, W = 0.08f, H = 1.3f, D = d + 4f, Yaw = MathF.Atan2(dir.X, dir.Z), Solid = false, Color = new[] { 0.5f, 0.38f, 0.26f } });
                    }
                }
            }
            {
                Vec3 p = vs.Pts[vs.Pts.Length / 2], dir = (vs.Pts[vs.Pts.Length / 2 + 1] - p).Normalized, side = new Vec3(dir.Z, 0f, -dir.X);
                float x = p.X + side.X * 26f, z = p.Z + side.Z * 26f;
                if (P.Free(x, z, 8f))
                {
                    float[] g = P.Span(x, z, 9f, 15f, MathF.Atan2(dir.X, dir.Z));
                    props.Add(new MapProp { Kind = "ru_church", X = x, Y = g[0] - 0.3f, Z = z, W = 9f, H = g[1] - g[0] + 0.3f + 21f, D = 15f, Yaw = MathF.Atan2(dir.X, dir.Z), Color = new[] { 0.92f, 0.9f, 0.86f }, Color2 = new[] { 0.2f, 0.42f, 0.72f } });
                    P.Take(x, z, 11f);
                }
            }

            // ---- the forest: birch groves and spruce, dense away from the town ----
            int trees = 0;
            for (int tries = 0; tries < 40000 && trees < 1500; tries++)
            {
                float x = rng.Range(-590f, 590f), z = rng.Range(-490f, 490f);
                if (InTown(x, z) || MathF.Abs(z - RiverZ(x)) < 16f) continue;
                if (P.RoadKey(x, z) < 6f || !P.Free(x, z, 2f)) continue;
                if (Geo.Noise(x / 70f + 3f, z / 70f) < 0.32f) continue;
                float g = P.Ground(x, z);
                bool birch = Geo.Noise(x / 120f, z / 120f + 8f) > 0.55f;
                props.Add(new MapProp { Kind = birch ? "birch" : "spruce", X = x, Y = g - 0.2f, Z = z, W = 0.4f, H = birch ? rng.Range(9f, 15f) : rng.Range(12f, 22f), D = 0.4f, Round = true,
                    Color = birch ? new[] { 0.55f, 0.52f, 0.36f } : new[] { 0.1f, 0.2f, 0.14f }, Variant = rng.Int(4) });
                P.Take(x, z, birch ? 1.8f : 2.2f);
                trees++;
            }
            // a few trees in the town's courtyards
            for (int tries = 0; tries < 6000 && trees < 1750; tries++)
            {
                float x = rng.Range(-580f, -100f), z = rng.Range(-460f, 130f);
                if (P.RoadKey(x, z) < 6f || !P.Free(x, z, 3f)) continue;
                props.Add(new MapProp { Kind = "birch", X = x, Y = P.Ground(x, z) - 0.2f, Z = z, W = 0.35f, H = rng.Range(8f, 13f), D = 0.35f, Round = true, Color = new[] { 0.55f, 0.52f, 0.36f }, Variant = rng.Int(4) });
                P.Take(x, z, 3f); trees++;
            }
        }
    }
}
