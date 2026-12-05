using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Gameplay
{
    /// <summary>
    /// "Minato-Yama": a Japanese city by the sea and the mountains behind it, about 1.6 x 1.1 km. Traffic keeps left.
    /// West: the city on its coastal plain - a grid of streets with two four-lane avenues, office towers in the
    /// business district, apartment blocks, a quarter of narrow residential lanes with small houses, an old shopping
    /// quarter with neon signs, a three-level car park you can drive up, traffic lights, utility poles, vending machines.
    /// East of the city an expressway between sound walls runs through the mountain ridge in a tunnel to the
    /// countryside: a village among rice paddies. A mountain pass (touge) climbs from the city's north-east corner in
    /// hairpins through cedar forest, past a shrine; at its foot a big empty car park is the place to practise drifting.
    /// Everything is generated, the same every time; "japan_night" is the same place after dark.
    /// </summary>
    public static class JapanMap
    {
        public const float X0 = -820f, Z0 = -560f, Cell = 1f;
        public const int Nx = 1641, Nz = 1121;
        const float RenderCell = 2.5f, CityLevel = 4f;
        static MapData _day, _night;
        static readonly object Gate = new object();

        public static MapData Get() { lock (Gate) { return _day ?? (_day = Build()); } }
        /// <summary>The same map at night; the player starts in the drift car park.</summary>
        public static MapData GetNight()
        {
            lock (Gate)
            {
                if (_night != null) return _night;
                MapData day = _day ?? (_day = Build());
                _night = day.WithSky("japan_night", "night");
                _night.Spawn = DriftLotSpawn; _night.SpawnYaw = MathF.PI * 0.5f;
                return _night;
            }
        }

        static Vec3 DriftLot = new Vec3(-40f, 0f, 478f), DriftLotSpawn;
        /// <summary>Where the lot's access road meets the lot (its gate), for tests.</summary>
        public static Vec3 LotGate;
        public static Vec3 LotCentre { get { return DriftLot; } }
        public static readonly Vec3 GarageCentre = new Vec3(-350f, 0f, -72f);

        // ------------------------------------------------------------------ the land
        static float Natural(float x, float z)
        {
            // the sea along the west edge, the city on a gentle plain rising inland
            if (x < -770f) return -12f * Geo.SmoothStep(-770f, -800f, x) - 0.5f;
            float h = CityLevel + 0.004f * (x + 770f) + 0.35f * Geo.Fbm(x / 60f, z / 60f, 3);
            // the mountains: a ridge from north to south with peaks, cut by valleys
            float ridge = 150f * MathF.Exp(-((x - 290f) / 250f) * ((x - 290f) / 250f)) * (0.72f + 0.38f * (Geo.Fbm(z / 210f + 4f, x / 300f, 3) * 0.5f + 0.5f));
            ridge += 55f * MathF.Exp(-(((x - 180f) * (x - 180f)) + (z - 300f) * (z - 300f)) / (2f * 90f * 90f));
            ridge += 7f * Geo.Fbm(x / 70f + 11f, z / 70f, 4) + 4f * Geo.Fbm(x / 160f, z / 160f + 2f, 2);
            // the pass: a saddle through the ridge where the touge crosses it
            ridge -= 45f * MathF.Exp(-(((x - 285f) * (x - 285f)) / (2f * 150f * 150f) + ((z - 395f) * (z - 395f)) / (2f * 110f * 110f)));
            ridge = MathF.Max(ridge, 0f);
            float mountain = Geo.SmoothStep(-90f, 60f, x);
            // the countryside beyond: a broad valley at about 20 m, low hills at its edges
            float valley = 18f + 6f * Geo.Fbm(x / 160f, z / 160f + 3f, 3) + 30f * Geo.SmoothStep(380f, 520f, MathF.Abs(z)) * Geo.SmoothStep(450f, 600f, x);
            float country = Geo.SmoothStep(470f, 600f, x);
            float hills = h * (1f - mountain) + MathF.Max(h, ridge + h * 0.3f) * mountain;
            return hills * (1f - country) + MathF.Max(valley, ridge * 0.4f * (1f - country)) * country;
        }

        // the street grid: every 70 m; the main lines carry streets, the minor lines lanes in two quarters
        static readonly float[] Xs = { -700f, -630f, -560f, -490f, -420f, -350f, -280f, -210f, -140f };
        static readonly float[] Zs = { -420f, -350f, -280f, -210f, -140f, -70f, 0f, 70f, 140f, 210f, 280f, 350f, 420f };
        static bool MajorX(float x) { return x == -700f || x == -560f || x == -420f || x == -280f || x == -140f; }
        static bool MajorZ(float z) { return z == -420f || z == -280f || z == -140f || z == 0f || z == 140f || z == 280f || z == 420f; }
        /// <summary>The quarter a point is in: residential lanes in the south-west, the old shopping quarter in the north-east, the business district in the middle.</summary>
        public static string Quarter(float x, float z)
        {
            if (x < -420f && z < -140f) return "residential";
            if (x > -280f && z > 140f) return "oldtown";
            if (x >= -420f && x <= -140f && z >= -140f && z <= 140f) return "business";
            return "city";
        }

        static MapData Build()
        {
            MapBuilder B = new MapBuilder(X0, Z0, Cell, Nx, Nz) { HasPavement = t => t == "jp_avenue" || t == "jp_street" };
            MapData map = new MapData { Id = "japan", WaterLevel = 0f, LeftHandTraffic = true, Region = "jp" };
            float[] h0 = B.Grid(Natural);
            List<Vec3> nodes = map.Junctions;
            Dictionary<long, int> at = new Dictionary<long, int>();
            Func<float, float, int> node = (x, z) =>
            {
                long k = ((long)(int)x << 32) ^ (uint)(int)z;
                int id;
                if (!at.TryGetValue(k, out id)) { nodes.Add(new Vec3(x, 0f, z)); id = nodes.Count - 1; at[k] = id; }
                return id;
            };
            List<RoadPlan> plans = new List<RoadPlan>();
            Action<string, string, float, float, int, int, bool> road = (id, type, w, limit, a, b, traffic) =>
                plans.Add(new RoadPlan { Id = id, Type = type, Width = w, Limit = limit, NodeA = a, NodeB = b, Traffic = traffic, Pts = MapBuilder.Line(nodes[a], nodes[b]), MaxGrade = 0.08f, MinHeight = 2.5f, Blend = 3f, Window = 6 });

            // ---- the city grid ----
            for (int i = 0; i < Xs.Length; i++)
                for (int j = 0; j < Zs.Length; j++)
                {
                    float x = Xs[i], z = Zs[j];
                    // along z (north-south) to the next row, and along x (east-west) to the next column
                    if (j + 1 < Zs.Length)
                    {
                        float z2 = Zs[j + 1], mz = (z + z2) * 0.5f;
                        string q = Quarter(x, mz);
                        bool major = MajorX(x), lane = !major && (q == "residential" || q == "oldtown");
                        if (major || lane)
                        {
                            bool avenue = x == -420f;
                            road((avenue ? "avenue_ns" : major ? "street_ns" : "lane_ns") + i + "_" + j, avenue ? "jp_avenue" : major ? "jp_street" : "jp_lane", avenue ? 14f : major ? 9f : 4.6f, avenue ? 16.7f : major ? 13.9f : 8.3f, node(x, z), node(x, z2), !lane);
                        }
                    }
                    if (i + 1 < Xs.Length)
                    {
                        float x2 = Xs[i + 1], mx = (x + x2) * 0.5f;
                        string q = Quarter(mx, z);
                        bool major = MajorZ(z), lane = !major && (q == "residential" || q == "oldtown");
                        if (major || lane)
                        {
                            bool avenue = z == 0f;
                            road((avenue ? "avenue_ew" : major ? "street_ew" : "lane_ew") + i + "_" + j, avenue ? "jp_avenue" : major ? "jp_street" : "jp_lane", avenue ? 14f : major ? 9f : 4.6f, avenue ? 16.7f : major ? 13.9f : 8.3f, node(x, z), node(x2, z), !lane);
                        }
                    }
                }
            int cityEast = node(-140f, 0f), cityNE = node(-140f, 420f);

            // ---- the expressway east through the mountains to the countryside ----
            int xEast = node(735f, 10f), village = node(690f, 310f), xSouth = node(700f, -330f);
            plans.Add(new RoadPlan { Id = "expressway", Type = "expressway", Width = 16f, Limit = 27.8f, NodeA = cityEast, NodeB = xEast, Structures = true, MaxGrade = 0.045f, MinHeight = 3f, Blend = 10f, Window = 70,
                Pts = MapBuilder.Line(nodes[cityEast], new Vec3(40f, 0f, -6f), new Vec3(300f, 0f, -20f), new Vec3(520f, 0f, 6f), nodes[xEast]) });
            // country roads: up the valley to the village, and south round the paddies
            plans.Add(new RoadPlan { Id = "rural_n", Type = "jp_rural", Width = 6f, Limit = 16.7f, NodeA = xEast, NodeB = village, MaxGrade = 0.08f, MinHeight = 3f, Blend = 6f, Window = 14,
                Pts = MapBuilder.Line(nodes[xEast], new Vec3(745f, 0f, 120f), new Vec3(705f, 0f, 220f), nodes[village]) });
            plans.Add(new RoadPlan { Id = "rural_s", Type = "jp_rural", Width = 6f, Limit = 16.7f, NodeA = xEast, NodeB = xSouth, MaxGrade = 0.08f, MinHeight = 3f, Blend = 6f, Window = 14,
                Pts = MapBuilder.Line(nodes[xEast], new Vec3(760f, 0f, -120f), new Vec3(720f, 0f, -240f), nodes[xSouth]) });

            // ---- the mountain pass: from the city's north-east corner over the ridge down to the village ----
            Vec3 pass = new Vec3(285f, 0f, 395f);
            int jPass = node(pass.X, pass.Z);
            List<Vec3> taken = new List<Vec3>();
            foreach (RoadPlan p in plans) for (int i = 0; i < p.Pts.Count; i += 2) taken.Add(p.Pts[i]);
            List<Vec3> up = B.Climb(h0, nodes[cityNE], pass, 0.1f, taken, 3f, true);
            for (int i = 0; i < up.Count; i += 2) taken.Add(up[i]);
            List<Vec3> down = B.Climb(h0, pass, nodes[village], 0.1f, taken, 3f, true);
            plans.Add(new RoadPlan { Id = "touge_w", Type = "touge", Width = 6.6f, Limit = 13.9f, NodeA = cityNE, NodeB = jPass, Pts = up, MaxGrade = 0.12f, Blend = 7f, Window = 6 });
            plans.Add(new RoadPlan { Id = "touge_e", Type = "touge", Width = 6.6f, Limit = 13.9f, NodeA = jPass, NodeB = village, Pts = down, MaxGrade = 0.12f, Blend = 7f, Window = 6 });
            // the drift car park beside the start of the pass, reached by a short drive
            int jLot = node(DriftLot.X - 50f, DriftLot.Z - 8f);
            plans.Add(new RoadPlan { Id = "lot_access", Type = "jp_street", Width = 10f, Limit = 8.3f, NodeA = cityNE, NodeB = jLot, Traffic = false, MaxGrade = 0.08f, MinHeight = 2.5f, Blend = 4f, Window = 6,
                Pts = MapBuilder.Line(nodes[cityNE], new Vec3(-118f, 0f, 452f), nodes[jLot]) });

            // ---- heights, then the land under it all ----
            B.Lay(map, plans, h0, i => CityLevel);
            int n = Nx * Nz;
            byte[] surf = new byte[n];
            for (int iz = 1; iz < Nz - 1; iz++)
                for (int ix = 1; ix < Nx - 1; ix++)
                {
                    int c = iz * Nx + ix;
                    float hh = h0[c], sx = (h0[c + 1] - h0[c - 1]) * 0.5f, sz = (h0[c + Nx] - h0[c - Nx]) * 0.5f, slope = MathF.Sqrt(sx * sx + sz * sz);
                    float x = X0 + ix * Cell;
                    float zz = Z0 + iz * Cell;
                    // the city is paved (with a small park here and there); beyond it grass and rock
                    surf[c] = hh < 0f ? Surface.Seabed : hh < 1.2f ? Surface.Sand : slope > 0.8f ? Surface.Rock : x < -150f ? (Geo.Noise(x / 45f + 3f, zz / 45f) > 0.74f ? Surface.Grass : Surface.Asphalt) : Surface.Grass;
                }
            // city blocks are paved; the drift lot, the car park's ground floor and its driveway are level pads
            // the lot is levelled to where its access road arrives, so the road runs straight onto it (levelled to the hillside
            // at its middle it stood metres above the road's end, behind an earth bank no car could climb)
            MapRoad access = map.Roads.Find(r => r.Id == "lot_access");
            Vec3 gateEnd = Geo.DistXZ(access.Pts[0], DriftLot) < Geo.DistXZ(access.Pts[access.Pts.Length - 1], DriftLot) ? access.Pts[0] : access.Pts[access.Pts.Length - 1];
            float lotH = gateEnd.Y;
            LotGate = gateEnd;
            B.Pad(h0, surf, DriftLot, 46f, 26f, lotH, Surface.Asphalt, 6f);
            float gH = B.Sample(h0, GarageCentre.X, GarageCentre.Z);
            B.Pad(h0, surf, GarageCentre, 22f, 17f, gH, Surface.Concrete, 3f);
            B.Pad(h0, surf, new Vec3(GarageCentre.X, 0f, (GarageCentre.Z + 17f - 7f) * 0.5f), 5f, MathF.Abs(-7f - (GarageCentre.Z + 17f)) * 0.5f, gH, Surface.Concrete, 2f);
            // the start: a marked bay just inside the gate, facing into the lot (the gate is on the left, 15 m away)
            DriftLotSpawn = new Vec3(DriftLot.X - 34f, 0f, DriftLot.Z + 8f);

            float[] key, renderKey;
            Func<MapRoad, float> blendOf = r => r.Type == "expressway" ? 10f : r.Type == "touge" ? 6f : r.Type == "jp_rural" ? 6f : 3f;
            float[] h1 = B.Carve(h0, surf, map.Roads, blendOf, false, out key, nodes);
            float[] hr = B.Carve(h0, null, map.Roads, blendOf, true, out renderKey, nodes);
            B.Finalize(map, h1, hr, surf, key, renderKey, RenderCell, "japan", true);

            Placer P = new Placer(B, h1, key);
            Props(map, P, gH, lotH);

            // ---- the player starts on the east-west avenue, keeping left, facing east ----
            MapRoad ave = map.Roads.Find(r => r.Id.StartsWith("avenue_ew"));
            int si = ave.Pts.Length / 3;
            Vec3 sp = ave.Pts[si], sd = (ave.Pts[si + 1] - ave.Pts[si]).Normalized;
            map.Spawn = sp + new Vec3(sd.Z, 0f, -sd.X) * (-ave.Width * 0.25f);
            map.SpawnYaw = MathF.Atan2(sd.X, sd.Z);
            DriftLotSpawn = new Vec3(DriftLotSpawn.X, lotH, DriftLotSpawn.Z);
            return map;
        }

        static readonly float[][] Plaster = { new[] { 0.86f, 0.84f, 0.78f }, new[] { 0.78f, 0.76f, 0.72f }, new[] { 0.9f, 0.88f, 0.84f }, new[] { 0.7f, 0.66f, 0.6f }, new[] { 0.82f, 0.78f, 0.7f } };
        static readonly float[][] Tile = { new[] { 0.62f, 0.6f, 0.58f }, new[] { 0.78f, 0.76f, 0.72f }, new[] { 0.55f, 0.5f, 0.45f }, new[] { 0.85f, 0.83f, 0.78f } };
        static readonly float[][] Kawara = { new[] { 0.22f, 0.24f, 0.27f }, new[] { 0.3f, 0.3f, 0.32f }, new[] { 0.35f, 0.25f, 0.18f } };

        static void Props(MapData map, Placer P, float garageH, float lotH)
        {
            Rng rng = new Rng(20261203);
            List<MapProp> props = map.Props;

            // ---- the car park: three levels, two ramps, pillars, parapets ----
            Garage(props, P, garageH);
            // ---- the drift lot: lamps round it, a low concrete edge on the far side, a vending machine by the gate ----
            // everything stands on the level lot itself (the pad is 92 x 52 m; beyond its edge the bank falls away)
            for (int k = 0; k < 8; k++)
            {
                float x = DriftLot.X - 39f + (k % 4) * 26f, z = DriftLot.Z + (k < 4 ? -24.6f : 24.6f);
                props.Add(new MapProp { Kind = "jp_lamp", X = x, Y = lotH, Z = z, W = 0.25f, H = 9f, D = 0.25f, Round = true, Yaw = k < 4 ? 0f : MathF.PI, Color = new[] { 0.55f, 0.56f, 0.58f }, Variant = 1 });
                P.Take(x, z, 0.5f);
            }
            props.Add(new MapProp { Kind = "kerb_block", X = DriftLot.X + 44.5f, Y = lotH - 0.2f, Z = DriftLot.Z, W = 0.6f, H = 0.5f, D = 48f, Color = new[] { 0.7f, 0.7f, 0.68f } });
            props.Add(new MapProp { Kind = "vending", X = DriftLot.X - 44f, Y = lotH, Z = DriftLot.Z + 21f, W = 1.0f, H = 1.85f, D = 0.8f, Yaw = MathF.PI * 0.5f, Color = new[] { 0.85f, 0.15f, 0.12f } });
            // guard rails round the edge, with the gate left open where the access road comes in
            {
                float x0 = DriftLot.X - 45.5f, x1 = DriftLot.X + 45.5f, z0 = DriftLot.Z - 25.5f, z1 = DriftLot.Z + 25.5f;
                float gz = LotGate.Z, gateHalf = 8f;
                Action<float, float, float, float> rail = (ax, az, bx, bz) =>
                {
                    float len = MathF.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                    if (len < 0.5f) return;
                    props.Add(new MapProp { Kind = "guard_rail", X = (ax + bx) * 0.5f, Y = lotH - 0.3f, Z = (az + bz) * 0.5f, W = 0.18f, H = 1.0f, D = len, Yaw = MathF.Atan2(bx - ax, bz - az), Color = new[] { 0.93f, 0.93f, 0.9f }, Variant = 1 });
                };
                rail(x0, z0, x1, z0); rail(x0, z1, x1, z1); rail(x1, z0, x1, z1);
                rail(x0, z0, x0, gz - gateHalf); rail(x0, gz + gateHalf, x0, z1);
                // the gate: two posts and a sign board over it - a white P on blue
                props.Add(new MapProp { Kind = "lot_gate", X = x0, Y = lotH, Z = gz, W = gateHalf * 2f + 0.6f, H = 4.6f, D = 0.3f, Yaw = 0f, Solid = false });
                foreach (float pz in new[] { gz - gateHalf - 0.3f, gz + gateHalf + 0.3f })
                    props.Add(new MapProp { Kind = "post", X = x0, Y = lotH, Z = pz, W = 0.22f, H = 4.6f, D = 0.22f, Round = true, Color = new[] { 0.6f, 0.61f, 0.63f } });
            }
            P.Take(DriftLot.X, DriftLot.Z, 30f);

            // ---- buildings along every city street ----
            foreach (MapRoad road in map.Roads)
            {
                bool city = road.Type == "jp_avenue" || road.Type == "jp_street" || road.Type == "jp_lane";
                if (!city || road.Id == "lot_access") continue;
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    float total = (road.Pts.Length - 1) * 2f, pos = 10f;
                    while (pos < total - 10f)
                    {
                        int i = Math.Min(road.Pts.Length - 2, (int)(pos / 2f));
                        Vec3 p = road.Pts[i], dir = (road.Pts[i + 1] - road.Pts[i]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X) * sideSign;
                        string q = Quarter(p.X + side.X * 20f, p.Z + side.Z * 20f);
                        string kind; float d, w, hgt; int floors;
                        float r = rng.Next();
                        if (road.Type == "jp_lane" || (q == "residential" && r < 0.75f))
                        { kind = "jp_house"; d = rng.Range(7.5f, 10f); w = rng.Range(8f, 10.5f); floors = 2; hgt = 6.2f; }
                        else if (q == "business" && r < 0.75f)
                        { kind = "jp_office"; d = rng.Range(16f, 26f); w = rng.Range(16f, 24f); floors = 6 + rng.Int(14); hgt = floors * 3.6f + 1.5f; }
                        else if ((q == "oldtown" || q == "business") || r < 0.35f)
                        { kind = "jp_shop"; d = rng.Range(6f, 9f); w = rng.Range(9f, 13f); floors = 2 + rng.Int(3); hgt = floors * 3.2f + 0.6f; }
                        else if (r < 0.45f && road.Type != "jp_avenue")
                        { kind = "konbini"; d = 16f; w = 13f; floors = 1; hgt = 4.6f; }
                        else
                        { kind = "jp_mansion"; d = rng.Range(14f, 22f); w = rng.Range(10f, 14f); floors = 4 + rng.Int(7); hgt = floors * 2.9f + 1f; }
                        float setback = road.Width * 0.5f + (road.Type == "jp_lane" ? 1.6f : 2.8f) + w * 0.5f;
                        float x = p.X + side.X * setback, z = p.Z + side.Z * setback;
                        // the building faces the street: its local -x side looks at the road
                        float yaw = MathF.Atan2(dir.X, dir.Z) + (sideSign > 0 ? MathF.PI : 0f);
                        pos += d + (kind == "jp_house" ? rng.Range(1.2f, 2.5f) : rng.Range(0.3f, 1.5f));
                        if (!P.ClearOfRoads(x, z, w, d, yaw, 0.3f) || !P.Free(x, z, MathF.Min(w, d) * 0.45f)) continue;
                        float[] g = P.Span(x, z, w, d, yaw);
                        if (g[0] < 1.5f || g[1] - g[0] > 3f) continue;
                        float[] wall = kind == "jp_office" ? new[] { 0.55f + rng.Range(-0.1f, 0.15f), 0.6f + rng.Range(-0.1f, 0.12f), 0.66f + rng.Range(-0.1f, 0.12f) } : kind == "jp_house" ? Plaster[rng.Int(Plaster.Length)] : Tile[rng.Int(Tile.Length)];
                        props.Add(new MapProp { Kind = kind, X = x, Y = g[0] - 0.3f, Z = z, W = w, H = g[1] - g[0] + 0.3f + hgt, D = d, Yaw = yaw, Color = wall, Color2 = kind == "jp_house" ? Kawara[rng.Int(Kawara.Length)] : new[] { rng.Next(), rng.Next(), rng.Next() }, Variant = floors + (rng.Int(8) << 6) });
                        P.Take(x, z, MathF.Min(w, d) * 0.45f);
                        // behind the street front, another building in the depth of the block (houses behind houses, flats behind shops)
                        {
                            bool small = kind == "jp_house" || q == "residential" || q == "oldtown";
                            float w2 = small ? rng.Range(8f, 10f) : rng.Range(12f, 18f), d2 = MathF.Min(d, small ? rng.Range(7.5f, 10f) : rng.Range(12f, 20f));
                            float back = setback + w * 0.5f + rng.Range(2f, 4f) + w2 * 0.5f;
                            float x2 = p.X + side.X * back, z2 = p.Z + side.Z * back;
                            if (P.ClearOfRoads(x2, z2, w2, d2, yaw, 1.5f) && P.Free(x2, z2, MathF.Min(w2, d2) * 0.45f))
                            {
                                float[] g2 = P.Span(x2, z2, w2, d2, yaw);
                                if (g2[0] > 1.5f && g2[1] - g2[0] < 3f)
                                {
                                    int fl2 = small ? 2 : 3 + rng.Int(q == "business" ? 12 : 6);
                                    string k2 = small ? "jp_house" : "jp_mansion";
                                    props.Add(new MapProp { Kind = k2, X = x2, Y = g2[0] - 0.3f, Z = z2, W = w2, H = g2[1] - g2[0] + 0.3f + (small ? 6.2f : fl2 * 2.9f + 1f), D = d2, Yaw = yaw,
                                        Color = small ? Plaster[rng.Int(Plaster.Length)] : Tile[rng.Int(Tile.Length)], Color2 = small ? Kawara[rng.Int(Kawara.Length)] : new[] { rng.Next(), rng.Next(), rng.Next() }, Variant = fl2 + (rng.Int(8) << 6) });
                                    P.Take(x2, z2, MathF.Min(w2, d2) * 0.45f);
                                }
                            }
                        }
                        // neon and shop signs on the street face, in the shopping quarters and the business district
                        if ((kind == "jp_shop" || kind == "jp_office" || kind == "konbini") && (q == "oldtown" || q == "business" || rng.Next() < 0.35f))
                        {
                            float fx = x - side.X * (w * 0.5f + 0.25f), fz = z - side.Z * (w * 0.5f + 0.25f);
                            float sy = g[0] + (kind == "konbini" ? 3.3f : 3.6f + rng.Range(0f, MathF.Max(0f, hgt - 9f)));
                            bool vertical = kind != "konbini" && rng.Next() < 0.7f;
                            props.Add(new MapProp { Kind = "neon", X = fx + dir.X * rng.Range(-d * 0.3f, d * 0.3f), Y = sy, Z = fz + dir.Z * rng.Range(-d * 0.3f, d * 0.3f), W = 0.35f, H = vertical ? rng.Range(3f, 6f) : 0.9f, D = vertical ? 0.8f : MathF.Min(d * 0.8f, 5f), Yaw = yaw, Solid = false, Variant = rng.Int(7) + (vertical ? 16 : 0) });
                        }
                        if (kind == "konbini" || (kind == "jp_house" && rng.Next() < 0.12f))
                        {
                            float vx = x - side.X * (w * 0.5f + 0.6f) + dir.X * (d * 0.5f - 1f), vz = z - side.Z * (w * 0.5f + 0.6f) + dir.Z * (d * 0.5f - 1f);
                            if (P.RoadKey(vx, vz) > 0.2f) props.Add(new MapProp { Kind = "vending", X = vx, Y = P.Ground(vx, vz), Z = vz, W = 1.0f, H = 1.85f, D = 0.8f, Yaw = yaw, Color = rng.Next() < 0.5f ? new[] { 0.9f, 0.9f, 0.92f } : new[] { 0.15f, 0.35f, 0.75f } });
                        }
                    }
                }
            }

            // ---- utility poles along streets and lanes (the client strings the wires between them), street lights on the avenues ----
            int poleLine = 0;
            foreach (MapRoad road in map.Roads)
            {
                if (road.Type != "jp_street" && road.Type != "jp_lane" && road.Type != "jp_avenue" && road.Type != "jp_rural") continue;
                poleLine++;
                bool avenue = road.Type == "jp_avenue";
                int every = avenue ? 14 : 16;
                for (int i = 6; i < road.Pts.Length - 6; i += every)
                {
                    Vec3 dir = (road.Pts[i + 1] - road.Pts[i]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X) * (avenue ? ((i / every) % 2 == 0 ? 1f : -1f) : -1f);
                    float off = road.Width * 0.5f + (road.Type == "jp_lane" ? 0.35f : 1.0f);
                    float x = road.Pts[i].X + side.X * off, z = road.Pts[i].Z + side.Z * off;
                    if (P.RoadKey(x, z) < 0.05f || !P.Free(x, z, 0.4f)) continue;
                    if (avenue) props.Add(new MapProp { Kind = "jp_lamp", X = x, Y = P.Ground(x, z), Z = z, W = 0.22f, H = 8f, D = 0.22f, Round = true, Yaw = MathF.Atan2(-side.X, -side.Z), Color = new[] { 0.5f, 0.52f, 0.55f } });
                    else props.Add(new MapProp { Kind = "utility_pole", X = x, Y = P.Ground(x, z), Z = z, W = 0.32f, H = 10.5f, D = 0.32f, Round = true, Yaw = MathF.Atan2(dir.X, dir.Z), Color = new[] { 0.62f, 0.61f, 0.58f }, Variant = poleLine });
                    P.Take(x, z, 0.4f);
                }
            }

            // ---- traffic lights at the street and avenue crossings, stop signs where a lane meets a street ----
            int[] degree = new int[map.Junctions.Count];
            bool[] bigRoad = new bool[map.Junctions.Count];
            foreach (MapRoad r in map.Roads)
                foreach (int nd in new[] { r.NodeA, r.NodeB })
                    if (nd >= 0) { degree[nd]++; if (r.Type == "jp_avenue" || r.Type == "jp_street") bigRoad[nd] = true; }
            foreach (MapRoad r in map.Roads)
            {
                if (r.Type != "jp_avenue" && r.Type != "jp_street" && r.Type != "jp_lane") continue;
                for (int end = 0; end < 2; end++)
                {
                    int nd = end == 0 ? r.NodeA : r.NodeB;
                    if (nd < 0 || degree[nd] < 3) continue;
                    // standing at the kerb on the left of the approach (traffic keeps left), a few metres before the crossing
                    int i = end == 0 ? 7 : r.Pts.Length - 8;
                    if (i < 1 || i >= r.Pts.Length - 1) continue;
                    Vec3 toward = end == 0 ? (r.Pts[0] - r.Pts[i]).Normalized : (r.Pts[r.Pts.Length - 1] - r.Pts[i]).Normalized;
                    Vec3 left = new Vec3(-toward.Z, 0f, toward.X);
                    float off = r.Width * 0.5f + 0.9f;
                    float x = r.Pts[i].X + left.X * off, z = r.Pts[i].Z + left.Z * off;
                    float facing = MathF.Atan2(-toward.X, -toward.Z);
                    if (r.Type == "jp_lane" && bigRoad[nd])
                        props.Add(new MapProp { Kind = "sign_stop", X = x, Y = P.Ground(x, z), Z = z, W = 0.1f, H = 2.6f, D = 0.1f, Round = true, Yaw = facing });
                    else if (r.Type != "jp_lane")
                        // which phase this approach is on: north-south or east-west roads go together
                        props.Add(new MapProp { Kind = "traffic_light", X = x, Y = P.Ground(x, z), Z = z, W = 0.2f, H = 5.6f, D = 0.2f, Round = true, Yaw = facing, Variant = nd * 2 + (MathF.Abs(toward.X) > MathF.Abs(toward.Z) ? 1 : 0),
                            Color2 = new[] { r.Width * 0.5f, 0f, 0f } });
                }
            }
            // speed limit signs at the start of the bigger roads, and over the expressway a direction gantry
            foreach (MapRoad r in map.Roads)
            {
                if (r.Pts.Length < 30) continue;
                int limit = (int)MathF.Round(r.SpeedLimit * 3.6f / 10f) * 10;
                Vec3 dir = (r.Pts[12] - r.Pts[11]).Normalized, left = new Vec3(-dir.Z, 0f, dir.X);
                float off = r.Width * 0.5f + 1.4f, x = r.Pts[11].X + left.X * off, z = r.Pts[11].Z + left.Z * off;
                if (P.RoadKey(x, z) > 0.2f && P.Free(x, z, 0.4f)) props.Add(new MapProp { Kind = "sign_speed", X = x, Y = P.Ground(x, z), Z = z, W = 0.08f, H = 2.8f, D = 0.08f, Round = true, Yaw = MathF.Atan2(-dir.X, -dir.Z), Variant = limit });
                if (r.Type == "expressway")
                    for (int k = 0; k < 2; k++)
                    {
                        int i = k == 0 ? 40 : r.Pts.Length - 41;
                        Vec3 dd = (r.Pts[i + 1] - r.Pts[i]).Normalized;
                        props.Add(new MapProp { Kind = "sign_gantry", X = r.Pts[i].X, Y = r.Pts[i].Y, Z = r.Pts[i].Z, W = r.Width + 3f, H = 6.5f, D = 0.5f, Yaw = MathF.Atan2(dd.X, dd.Z) + (k == 0 ? 0f : MathF.PI), Solid = false, Variant = k });
                        foreach (float s in new[] { -1f, 1f })
                        {
                            float px = r.Pts[i].X + dd.Z * s * (r.Width * 0.5f + 1.2f), pz = r.Pts[i].Z - dd.X * s * (r.Width * 0.5f + 1.2f);
                            props.Add(new MapProp { Kind = "post", X = px, Y = P.Ground(px, pz), Z = pz, W = 0.5f, H = 6.5f, D = 0.5f, Round = true, Color = new[] { 0.6f, 0.62f, 0.65f } });
                        }
                    }
            }

            // ---- along the expressway: sound walls; along the pass: white guard rails where the ground falls away ----
            foreach (MapRoad r in map.Roads)
            {
                if (r.Type != "expressway" && r.Type != "touge" && r.Type != "jp_rural") continue;
                for (int i = 0; i + 2 < r.Pts.Length; i += 2)
                {
                    Vec3 a = r.Pts[i], b = r.Pts[i + 2], mid = (a + b) * 0.5f, dir = (b - a).Normalized;
                    float len = Geo.DistXZ(a, b), yaw = MathF.Atan2(dir.X, dir.Z);
                    byte flag = r.Flags[i + 1];
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vec3 side = new Vec3(dir.Z, 0f, -dir.X) * s;
                        if (flag == 1)
                        {
                            float off = r.Width * 0.5f + 0.35f;
                            props.Add(new MapProp { Kind = "parapet", X = mid.X + side.X * off, Y = mid.Y - 0.3f, Z = mid.Z + side.Z * off, W = 0.4f, H = 1.4f, D = len + 0.1f, Yaw = yaw, Color = new[] { 0.72f, 0.72f, 0.7f } });
                        }
                        else if (flag == 2)
                        {
                            float off = r.Width * 0.5f + 1.0f;
                            props.Add(new MapProp { Kind = "tunnel_wall", X = mid.X + side.X * off, Y = mid.Y - 0.3f, Z = mid.Z + side.Z * off, W = 0.7f, H = 6f, D = len + 0.1f, Yaw = yaw });
                        }
                        else if (r.Type == "expressway")
                        {
                            if (Geo.DistXZ(mid, r.Pts[0]) < 30f || Geo.DistXZ(mid, r.Pts[r.Pts.Length - 1]) < 30f) continue;
                            float off = r.Width * 0.5f + 1.1f, x = mid.X + side.X * off, z = mid.Z + side.Z * off;
                            if (P.RoadKey(x, z) < 0.2f) continue;
                            props.Add(new MapProp { Kind = "sound_wall", X = x, Y = mid.Y - 0.2f, Z = z, W = 0.25f, H = 3.2f, D = len + 0.05f, Yaw = yaw, Color = new[] { 0.66f, 0.7f, 0.68f } });
                        }
                        else
                        {
                            float off = r.Width * 0.5f + 0.7f, x = mid.X + side.X * off, z = mid.Z + side.Z * off;
                            float drop = mid.Y - P.Ground(mid.X + side.X * (off + 10f), mid.Z + side.Z * (off + 10f));
                            if (drop < 1.4f || P.RoadKey(x, z) < 0.2f) continue;
                            props.Add(new MapProp { Kind = "guard_rail", X = x, Y = mid.Y - 0.3f, Z = z, W = 0.18f, H = 1.0f, D = len + 0.05f, Yaw = yaw, Color = new[] { 0.93f, 0.93f, 0.9f }, Variant = 1 });
                        }
                    }
                }
            }
            // a central barrier down the expressway outside the tunnel
            {
                MapRoad x = map.Roads.Find(r => r.Type == "expressway");
                for (int i = 20; i + 2 < x.Pts.Length - 20; i += 2)
                {
                    if (x.Flags[i + 1] == 2) continue;
                    Vec3 a = x.Pts[i], b = x.Pts[i + 2], mid = (a + b) * 0.5f, dir = (b - a).Normalized;
                    props.Add(new MapProp { Kind = "median", X = mid.X, Y = mid.Y, Z = mid.Z, W = 0.5f, H = 0.85f, D = Geo.DistXZ(a, b) + 0.05f, Yaw = MathF.Atan2(dir.X, dir.Z), Color = new[] { 0.75f, 0.75f, 0.72f } });
                }
            }

            // ---- the shrine at the foot of the pass: a red torii, stone lanterns, a small hall in the trees ----
            {
                Vec3 s = new Vec3(-60f, 0f, 395f);
                float g = P.Ground(s.X, s.Z);
                props.Add(new MapProp { Kind = "torii", X = s.X, Y = g, Z = s.Z, W = 5.5f, H = 5.2f, D = 0.6f, Yaw = MathF.PI * 0.5f, Solid = false, Color = new[] { 0.78f, 0.16f, 0.08f } });
                foreach (float sz in new[] { -2.4f, 2.4f }) props.Add(new MapProp { Kind = "post", X = s.X, Y = g, Z = s.Z + sz, W = 0.4f, H = 5.0f, D = 0.4f, Round = true, Color = new[] { 0.78f, 0.16f, 0.08f } });
                for (int k = 0; k < 4; k++)
                {
                    float lx = s.X + 6f + k * 5f;
                    foreach (float sz in new[] { -2.2f, 2.2f }) props.Add(new MapProp { Kind = "stone_lantern", X = lx, Y = P.Ground(lx, s.Z + sz), Z = s.Z + sz, W = 0.6f, H = 1.8f, D = 0.6f, Round = true, Color = new[] { 0.6f, 0.6f, 0.57f } });
                }
                float hx = s.X + 32f; float[] hg = P.Span(hx, s.Z, 9f, 8f, 0f);
                props.Add(new MapProp { Kind = "shrine", X = hx, Y = hg[0] - 0.4f, Z = s.Z, W = 8f, H = hg[1] - hg[0] + 5.2f, D = 9f, Yaw = MathF.PI * 0.5f, Color = new[] { 0.62f, 0.44f, 0.28f }, Color2 = Kawara[0] });
                P.Take(s.X + 16f, s.Z, 22f);
            }

            // ---- the village: farmhouses with dark tiled roofs among rice paddies ----
            Vec3 vc = map.Junctions[map.Roads.Find(r => r.Id == "rural_n").NodeB];
            for (int k = 0, made = 0; k < 400 && made < 22; k++)
            {
                float x = vc.X + rng.Range(-110f, 90f), z = vc.Z + rng.Range(-160f, 120f), yaw = rng.Next() < 0.5f ? 0f : MathF.PI * 0.5f;
                float w = rng.Range(9f, 12f), d = rng.Range(10f, 14f);
                float kk = P.RoadKey(x, z);
                if (kk < 4f || kk > 40f || !P.Free(x, z, 12f)) continue;
                float[] g = P.Span(x, z, w, d, yaw);
                if (g[1] - g[0] > 2f || !P.ClearOfRoads(x, z, w + 4f, d + 4f, yaw, 1.5f)) continue;
                props.Add(new MapProp { Kind = "jp_house", X = x, Y = g[0] - 0.3f, Z = z, W = w, H = g[1] - g[0] + 0.3f + 6.4f, D = d, Yaw = yaw, Color = Plaster[rng.Int(Plaster.Length)], Color2 = Kawara[rng.Int(Kawara.Length)], Variant = 2 });
                P.Take(x, z, 10f); made++;
            }
            for (int k = 0, made = 0; k < 900 && made < 40; k++)
            {
                float x = rng.Range(560f, 800f), z = rng.Range(-420f, 420f);
                float w = rng.Range(22f, 34f), d = rng.Range(14f, 22f);
                float kk = P.RoadKey(x, z);
                if (kk < 3f || !P.Free(x, z, MathF.Max(w, d) * 0.55f)) continue;
                float[] g = P.Span(x, z, w, d, 0f);
                if (g[1] - g[0] > 0.9f || !P.ClearOfRoads(x, z, w + 2f, d + 2f, 0f, 1f)) continue;
                props.Add(new MapProp { Kind = "paddy", X = x, Y = g[0], Z = z, W = w, H = 0.25f, D = d, Solid = false, Variant = rng.Int(4) });
                P.Take(x, z, MathF.Max(w, d) * 0.55f); made++;
            }

            // ---- forest on the mountains: cedars in dense stands, maples lower down and round the shrine ----
            int trees = 0;
            for (int tries = 0; tries < 30000 && trees < 1100; tries++)
            {
                float x = rng.Range(-160f, 800f), z = rng.Range(-540f, 540f);
                float g = P.Ground(x, z);
                if (g < 8f || P.RoadKey(x, z) < 4f || !P.Free(x, z, 2f)) continue;
                float slope = MathF.Abs(P.Ground(x + 2f, z) - g) + MathF.Abs(P.Ground(x, z + 2f) - g);
                if (slope > 2.4f) continue;
                if (Geo.Noise(x / 60f + 5f, z / 60f) < 0.35f) continue;
                bool maple = (g < 45f && Geo.Noise(x / 90f, z / 90f + 4f) > 0.6f) || (Geo.DistXZ(new Vec3(x, 0f, z), new Vec3(-30f, 0f, 395f)) < 60f && rng.Next() < 0.6f);
                props.Add(new MapProp { Kind = maple ? "maple" : "cedar", X = x, Y = g - 0.3f, Z = z, W = 0.5f, H = maple ? rng.Range(5f, 8f) : rng.Range(14f, 24f), D = 0.5f, Round = true,
                    Color = maple ? (rng.Next() < 0.55f ? new[] { 0.72f, 0.2f, 0.08f } : new[] { 0.85f, 0.45f, 0.1f }) : new[] { 0.12f, 0.26f, 0.15f }, Variant = rng.Int(4) });
                P.Take(x, z, maple ? 2.2f : 1.7f);
                trees++;
            }
            // ---- the seafront: a sea wall ----
            for (float z = -540f; z < 540f; z += 10f)
            {
                float x = -768f;
                if (P.RoadKey(x, z) < 1f) continue;
                props.Add(new MapProp { Kind = "parapet", X = x, Y = P.Ground(x, z) - 0.5f, Z = z + 5f, W = 0.8f, H = 1.6f, D = 10.05f, Color = new[] { 0.7f, 0.7f, 0.68f } });
            }
        }

        /// <summary>
        /// The multi-storey car park: a ground floor on the pad, two decks above (3 m apart) and two ramps - up the west side to the
        /// first deck, up the east side to the roof. Pillars and parapets; the ramps leave openings where cars cross.
        /// </summary>
        static void Garage(List<MapProp> props, Placer P, float g)
        {
            Vec3 c = GarageCentre;
            const float th = 0.3f, lvl = 3f;
            float[] concrete = { 0.66f, 0.66f, 0.64f };
            Action<float, float, float, float, float> slab = (x0, x1, z0, z1, top) =>
                props.Add(new MapProp { Kind = "deck", X = c.X + (x0 + x1) * 0.5f, Y = top - th, Z = c.Z + (z0 + z1) * 0.5f, W = x1 - x0, H = th, D = z1 - z0, Drivable = true, Color = concrete });
            // a ramp along z from (zLow, yLow) up to (zHigh, yHigh), between x0 and x1 (zHigh may be below zLow: it climbs towards -z)
            Action<float, float, float, float, float, float> ramp = (x0, x1, zLow, zHigh, yLow, yHigh) =>
            {
                float run = zHigh - zLow, rise = yHigh - yLow, len = MathF.Sqrt(run * run + rise * rise);
                // the box's +z end is up: for a ramp climbing towards -z it is turned round
                float yaw = run >= 0f ? 0f : MathF.PI, pitch = MathF.Atan2(rise, MathF.Abs(run));
                Vec3 top = new Vec3(c.X + (x0 + x1) * 0.5f, (yLow + yHigh) * 0.5f, c.Z + (zLow + zHigh) * 0.5f);
                // the box's up axis tilts back as it pitches: the base is that far under the top face's middle
                float cy = MathF.Cos(pitch), sy = MathF.Sin(pitch), dir = run >= 0f ? 1f : -1f;
                Vec3 ay = new Vec3(0f, cy, -sy * dir), b = top - ay * th;
                props.Add(new MapProp { Kind = "ramp", X = b.X, Y = b.Y, Z = b.Z, W = x1 - x0, H = th, D = len, Yaw = yaw, Pitch = pitch, Drivable = true, Color = concrete });
            };
            // first deck: the main floor, a landing where the west ramp arrives (north end), a landing where the east ramp leaves
            slab(-15f, 15f, -15f, 15f, g + lvl);
            slab(-20f, -15f, 7f, 15f, g + lvl);
            slab(15f, 20f, 11f, 15f, g + lvl);
            ramp(-20f, -15f, -13f, 7f, g, g + lvl);
            // the roof: over everything but the east ramp's strip, plus that ramp's landing at the south end
            slab(-20f, 15f, -15f, 15f, g + 2f * lvl);
            slab(15f, 20f, -15f, -9f, g + 2f * lvl);
            ramp(15f, 20f, 11f, -9f, g + lvl, g + 2f * lvl);
            // pillars, clear of the routes the cars take
            foreach (float[] p in new[] { new[] { -20f, -15f }, new[] { -20f, 15f }, new[] { 20f, -15f }, new[] { 20f, 15f }, new[] { -15f, -15f }, new[] { 0f, -10f }, new[] { 0f, 0f }, new[] { 0f, 10f }, new[] { 15f, -3f } })
                props.Add(new MapProp { Kind = "pillar", X = c.X + p[0], Y = g, Z = c.Z + p[1], W = 0.6f, H = 2f * lvl, D = 0.6f, Round = true, Color = concrete });
            // parapets round the decks' outer edges (none where a ramp joins a deck)
            Action<float, float, float, float, float> wall = (x0, x1, z0, z1, top) =>
                props.Add(new MapProp { Kind = "garage_wall", X = c.X + (x0 + x1) * 0.5f, Y = top, Z = c.Z + (z0 + z1) * 0.5f, W = MathF.Max(0.25f, x1 - x0), H = 1.05f, D = MathF.Max(0.25f, z1 - z0), Color = new[] { 0.72f, 0.72f, 0.7f } });
            float l1 = g + lvl, l2 = g + 2f * lvl;
            wall(-20f, 20f, 14.8f, 15f, l1); wall(-15.2f, -15f, -15f, 7f, l1); wall(15f, 15.2f, -15f, 11f, l1); wall(19.8f, 20f, 11f, 15f, l1); wall(-15f, 15f, -15f, -14.8f, l1);
            wall(-20f, 20f, -15f, -14.8f, l2); wall(-20f, 15f, 14.8f, 15f, l2); wall(-20f, -19.8f, -15f, 15f, l2); wall(15f, 15.2f, -9f, 15f, l2); wall(19.8f, 20f, -15f, -9f, l2);
            P.Take(c.X, c.Z, 24f);
            // the driveway out to the avenue stays clear
            for (float dz = 22f; dz <= 66f; dz += 8f) P.Take(c.X, c.Z + dz, 7f);
        }
    }
}
