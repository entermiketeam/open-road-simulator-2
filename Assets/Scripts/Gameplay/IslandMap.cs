using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Gameplay
{
    /// <summary>
    /// "Isola Serena": a Mediterranean island about a kilometre across. A coast road runs all the way round
    /// (over a river mouth on a bridge, through a headland in a tunnel), a mountain road zigzags up to a
    /// viewpoint and down the other side, a small town with narrow streets, a square and a harbour sits on
    /// the south coast, and a gravel track leads to a lighthouse. Everything is generated, the same every time.
    /// </summary>
    public static class IslandMap
    {
        public const float X0 = -640f, Z0 = -520f, Cell = 1f;
        public const int Nx = 1281, Nz = 1041;
        const float RenderCell = 2.5f;

        static MapData _cache;
        static readonly object Gate = new object();

        public static MapData Get()
        {
            lock (Gate) { return _cache ?? (_cache = Build()); }
        }

        // ------------------------------------------------------------------ shape of the land

        static float CoastRadius(float th)
        {
            return 400f * (1f + 0.10f * MathF.Sin(2f * th + 0.6f) + 0.06f * MathF.Sin(3f * th + 1.9f) + 0.035f * MathF.Sin(5f * th + 0.4f));
        }

        /// <summary>0 at the middle of the island, 1 on the shoreline.</summary>
        static float Q(float x, float z)
        {
            float ex = x / 1.3f;
            return MathF.Sqrt(ex * ex + z * z) / CoastRadius(MathF.Atan2(z, ex));
        }

        /// <summary>Point at angle <paramref name="deg"/> (0 = east, 90 = north) and relative distance from the centre.</summary>
        static Vec3 Polar(float deg, float q)
        {
            float th = deg * MathF.PI / 180f, r = CoastRadius(th) * q;
            return new Vec3(MathF.Cos(th) * r * 1.3f, 0f, MathF.Sin(th) * r);
        }

        static float Gauss(float x, float z, float cx, float cz, float sigma)
        {
            float dx = x - cx, dz = z - cz;
            return MathF.Exp(-(dx * dx + dz * dz) / (2f * sigma * sigma));
        }

        static float SegDist(float x, float z, float ax, float az, float bx, float bz, out float t)
        {
            float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            t = l2 < 1e-6f ? 0f : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0f, 1f);
            float px = ax + dx * t - x, pz = az + dz * t - z;
            return MathF.Sqrt(px * px + pz * pz);
        }

        static readonly float[] River = { 330f, 135f, 420f, 150f, 520f, 138f, 640f, 150f };
        public static readonly Vec3 TownCentre = new Vec3(25f, 0f, -285f);

        /// <summary>The land before any road is cut into it.</summary>
        static float Natural(float x, float z)
        {
            float q = Q(x, z);
            if (q >= 1f) return -MathF.Min(22f, (q - 1f) * 110f);
            float h = 3f + 16f * (1f - MathF.Pow(q, 2.2f));
            h += 80f * Gauss(x, z, -110f, 120f, 140f);    // Monte Serena
            h += 38f * Gauss(x, z, 270f, 55f, 95f);       // eastern hill
            h += 46f * Gauss(x, z, -385f, -85f, 80f);     // south-west headland, reaches the sea
            h += 4.5f * Geo.Fbm(x / 90f, z / 90f, 4) + 1.2f * Geo.Fbm(x / 22f + 7f, z / 22f, 3);
            // river valley running to the east coast: below sea level near the mouth, so the sea comes in
            float best = float.MaxValue, along = 0f;
            for (int i = 0; i + 3 < River.Length; i += 2)
            {
                float t, d = SegDist(x, z, River[i], River[i + 1], River[i + 2], River[i + 3], out t);
                if (d < best) { best = d; along = (i / 2 + t) / (River.Length / 2 - 1); }
            }
            float width = 22f + 30f * along;
            h -= (5f + 20f * along) * MathF.Exp(-(best / width) * (best / width));
            h *= Geo.SmoothStep(1f, 0.86f, q);
            // the town stands on a gentle slope above its harbour wall
            float tdx = (x - TownCentre.X) / 1.5f, tdz = z - TownCentre.Z;
            float town = Geo.SmoothStep(165f, 100f, MathF.Sqrt(tdx * tdx + tdz * tdz)) * Geo.SmoothStep(0.995f, 0.955f, q);
            if (town > 0f) h += (4.2f + (z + 345f) * 0.05f - h) * town;
            return h;
        }

        // ------------------------------------------------------------------ roads

        sealed class Plan
        {
            public string Id, Type;
            public float Width, Limit, Blend = 7f, MaxGrade = 0.1f, MinHeight = 3.2f;
            public byte Surf;
            public bool Traffic = true;
            public int NodeA = -1, NodeB = -1;
            public List<Vec3> Pts;
        }

        static float Sample(float[] h, float x, float z)
        {
            float fx = Math.Clamp((x - X0) / Cell, 0f, Nx - 1.001f), fz = Math.Clamp((z - Z0) / Cell, 0f, Nz - 1.001f);
            int ix = (int)fx, iz = (int)fz; float tx = fx - ix, tz = fz - iz;
            int i = iz * Nx + ix;
            return (h[i] + (h[i + 1] - h[i]) * tx) * (1f - tz) + (h[i + Nx] + (h[i + Nx + 1] - h[i + Nx]) * tx) * tz;
        }

        /// <summary>Finds a way up a mountain that a road can follow: limited gradient, limited sharpness of bends.</summary>
        static List<Vec3> Climb(float[] h0, Vec3 from, Vec3 to, float maxGrade, List<Vec3> avoid)
        {
            const float g = 8f;
            int gx = (int)((Nx - 1) * Cell / g) + 1, gz = (int)((Nz - 1) * Cell / g) + 1;
            int[] dxs = { 1, 2, 1, 1, 0, -1, -1, -2, -1, -2, -1, -1, 0, 1, 1, 2 };
            int[] dzs = { 0, 1, 1, 2, 1, 2, 1, 1, 0, -1, -1, -2, -1, -2, -1, -1 };
            Func<Vec3, int[]> cellOf = p => new[] { Math.Clamp((int)MathF.Round((p.X - X0) / g), 2, gx - 3), Math.Clamp((int)MathF.Round((p.Z - Z0) / g), 2, gz - 3) };
            Func<int, int, float> height = (ix, iz) => Sample(h0, X0 + ix * g, Z0 + iz * g);
            // keep well away from other roads (except where this one has to join them): two roads side by side at
            // different heights cannot both be cut into one ground surface
            bool[] blocked = new bool[gx * gz];
            foreach (Vec3 a in avoid)
            {
                if (Geo.DistXZ(a, from) < 45f || Geo.DistXZ(a, to) < 45f) continue;
                int cx = (int)MathF.Round((a.X - X0) / g), cz = (int)MathF.Round((a.Z - Z0) / g);
                for (int dz = -3; dz <= 3; dz++)
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= gx || z >= gz) continue;
                        if (MathF.Sqrt(dx * dx + dz * dz) * g < 22f) blocked[z * gx + x] = true;
                    }
            }
            int[] s = cellOf(from), e = cellOf(to);
            int states = gx * gz * 16;
            float[] cost = new float[states];
            int[] prev = new int[states];
            for (int i = 0; i < states; i++) { cost[i] = float.MaxValue; prev[i] = -1; }
            SortedSet<long> open = new SortedSet<long>();
            Func<float, int, long> pack = (f, st) => ((long)(f * 16f) << 24) | (uint)st;
            for (int d = 0; d < 16; d++)
            {
                int st = (s[1] * gx + s[0]) * 16 + d;
                cost[st] = 0f; open.Add(pack(0f, st));
            }
            int goal = -1;
            while (open.Count > 0)
            {
                long top = open.Min; open.Remove(top);
                int st = (int)(top & 0xffffff);
                int d = st % 16, cell = st / 16, ix = cell % gx, iz = cell / gx;
                if (ix == e[0] && iz == e[1]) { goal = st; break; }
                float hHere = height(ix, iz);
                for (int turn = -2; turn <= 2; turn++)
                {
                    int nd = (d + turn + 16) % 16;
                    int nx = ix + dxs[nd], nz = iz + dzs[nd];
                    if (nx < 2 || nz < 2 || nx >= gx - 2 || nz >= gz - 2) continue;
                    float hn = height(nx, nz);
                    if (hn < 3f) continue; // keep off the beach
                    if (blocked[nz * gx + nx]) continue;
                    float len = MathF.Sqrt(dxs[nd] * dxs[nd] + dzs[nd] * dzs[nd]) * g;
                    float grade = MathF.Abs(hn - hHere) / len;
                    float over = MathF.Max(0f, grade - maxGrade * 0.85f) / maxGrade;
                    float c = cost[st] + len * (1f + 14f * over + 60f * over * over) + (turn == 0 ? 0f : MathF.Abs(turn) == 1 ? 3f : 16f);
                    int ns = (nz * gx + nx) * 16 + nd;
                    if (c >= cost[ns]) continue;
                    if (cost[ns] < float.MaxValue) open.Remove(pack(cost[ns] + Heur(nx, nz, e, g), ns));
                    cost[ns] = c; prev[ns] = st;
                    open.Add(pack(c + Heur(nx, nz, e, g), ns));
                }
            }
            List<Vec3> path = new List<Vec3>();
            for (int st = goal; st >= 0; st = prev[st])
            {
                int cell = st / 16;
                path.Add(new Vec3(X0 + (cell % gx) * g, 0f, Z0 + (cell / gx) * g));
            }
            path.Reverse();
            if (path.Count < 2) return new List<Vec3> { from, to };
            path[0] = from; path[path.Count - 1] = to;
            // round the corners of the grid path
            for (int it = 0; it < 3; it++)
            {
                List<Vec3> o = new List<Vec3> { path[0] };
                for (int i = 0; i + 1 < path.Count; i++) { o.Add(path[i] * 0.75f + path[i + 1] * 0.25f); o.Add(path[i] * 0.25f + path[i + 1] * 0.75f); }
                o.Add(path[path.Count - 1]);
                path = o;
            }
            return path;
        }

        static float Heur(int x, int z, int[] e, float g) { float dx = x - e[0], dz = z - e[1]; return MathF.Sqrt(dx * dx + dz * dz) * g; }

        /// <summary>Heights along a road: the land smoothed out, kept above the sea, gradient limited, fixed at both ends.</summary>
        static void Profile(Plan p, float[] h0, float[] nodeH, int window)
        {
            int n = p.Pts.Count;
            float[] nat = new float[n], h = new float[n];
            for (int i = 0; i < n; i++) nat[i] = Sample(h0, p.Pts[i].X, p.Pts[i].Z);
            Array.Copy(nat, h, n);
            for (int pass = 0; pass < 3; pass++)
            {
                float[] o = new float[n];
                double sum = 0; int count = 0, lo = 0, hi = -1;
                for (int i = 0; i < n; i++)
                {
                    int a = Math.Max(0, i - window), b = Math.Min(n - 1, i + window);
                    while (hi < b) { hi++; sum += h[hi]; count++; }
                    while (lo < a) { sum -= h[lo]; lo++; count--; }
                    o[i] = (float)(sum / count);
                }
                h = o;
            }
            for (int i = 0; i < n; i++) h[i] = MathF.Max(h[i], p.MinHeight);
            // meet the junctions at their height
            float step = n > 1 ? Geo.DistXZ(p.Pts[0], p.Pts[1]) : 2f;
            int ramp = Math.Max(2, Math.Min(n / 2, (int)(70f / step)));
            float da = p.NodeA >= 0 ? nodeH[p.NodeA] - h[0] : 0f, db = p.NodeB >= 0 ? nodeH[p.NodeB] - h[n - 1] : 0f;
            for (int i = 0; i < n; i++)
            {
                float wa = Geo.SmoothStep(ramp, 0, i), wb = Geo.SmoothStep(ramp, 0, n - 1 - i);
                h[i] += da * wa + db * wb;
            }
            // limit the gradient, working inwards from both fixed ends
            for (int pass = 0; pass < 40; pass++)
            {
                for (int i = 1; i < n - 1; i++) h[i] = Math.Clamp(h[i], h[i - 1] - p.MaxGrade * step, h[i - 1] + p.MaxGrade * step);
                for (int i = n - 2; i > 0; i--) h[i] = Math.Clamp(h[i], h[i + 1] - p.MaxGrade * step, h[i + 1] + p.MaxGrade * step);
            }
            for (int i = 1; i < n - 1; i++) h[i] = (h[i - 1] + h[i] * 2f + h[i + 1]) * 0.25f;
            for (int i = 0; i < n; i++) p.Pts[i] = new Vec3(p.Pts[i].X, h[i], p.Pts[i].Z);
        }

        static MapRoad Finish(Plan p, float[] h0)
        {
            int n = p.Pts.Count;
            MapRoad r = new MapRoad
            {
                Id = p.Id, Type = p.Type, Width = p.Width, SpeedLimit = p.Limit, SurfaceType = p.Surf, Pts = p.Pts.ToArray(), Flags = new byte[n], Natural = new float[n],
                NodeA = p.NodeA, NodeB = p.NodeB, Traffic = p.Traffic,
            };
            for (int i = 0; i < n; i++)
            {
                r.Natural[i] = Sample(h0, p.Pts[i].X, p.Pts[i].Z);
                if (p.Type != "coast" && p.Type != "mountain") continue;
                if (r.Natural[i] < p.Pts[i].Y - 3.5f) r.Flags[i] = 1;
                else if (r.Natural[i] > p.Pts[i].Y + 8.5f) r.Flags[i] = 2;
            }
            // tidy up: no one-sample bridges, tunnels at least 30 m long with a few metres of portal at each end
            for (byte kind = 1; kind <= 2; kind++)
            {
                int i = 0;
                while (i < n)
                {
                    if (r.Flags[i] != kind) { i++; continue; }
                    int j = i; while (j < n && r.Flags[j] == kind) j++;
                    int minLen = kind == 2 ? 15 : 4;
                    if (j - i < minLen) for (int k = i; k < j; k++) r.Flags[k] = 0;
                    else
                    {
                        int grow = kind == 2 ? 3 : 2;
                        for (int k = Math.Max(1, i - grow); k < i; k++) r.Flags[k] = kind;
                        for (int k = j; k < Math.Min(n - 1, j + grow); k++) r.Flags[k] = kind;
                    }
                    i = j + 3;
                }
            }
            return r;
        }

        /// <summary>Cuts the roads into the height grid. For the render grid bridges and tunnels are skipped.</summary>
        public const float PavementWidth = 1.3f, KerbHeight = 0.13f;

        static float[] Carve(float[] h0, byte[] surf, List<MapRoad> roads, Dictionary<string, float> blendOf, bool forRender, out float[] keyOut, List<Vec3> junctions)
        {
            int n = Nx * Nz;
            float[] h = (float[])h0.Clone();
            float[] key = new float[n], roadH = new float[n], blend = new float[n];
            byte[] s = new byte[n];
            bool[] kerb = new bool[n];
            // the second-nearest road (a different one) under each point, to blend where two roads overlap
            float[] key2 = new float[n], roadH2 = new float[n];
            int[] owner = new int[n];
            for (int i = 0; i < n; i++) { key[i] = float.MaxValue; key2[i] = float.MaxValue; owner[i] = -1; }
            int roadIndex = -1;
            foreach (MapRoad r in roads)
            {
                roadIndex++;
                for (int i = 0; i + 1 < r.Pts.Length; i++)
                {
                    byte flag = r.Flags[i] != 0 && r.Flags[i + 1] != 0 ? r.Flags[i] : (byte)0;
                    if (forRender && flag != 0) continue;
                    Vec3 a = r.Pts[i], b = r.Pts[i + 1];
                    bool town = r.Type == "town";
                    float half = r.Width * 0.5f + (flag == 1 ? 0.6f : flag == 2 ? 1.3f : town ? PavementWidth : 0.9f);
                    float bl = flag != 0 ? 0f : blendOf[r.Id];
                    float reach = half + bl + 1f;
                    int x0 = Math.Max(0, (int)((MathF.Min(a.X, b.X) - reach - X0) / Cell)), x1 = Math.Min(Nx - 1, (int)((MathF.Max(a.X, b.X) + reach - X0) / Cell) + 1);
                    int z0 = Math.Max(0, (int)((MathF.Min(a.Z, b.Z) - reach - Z0) / Cell)), z1 = Math.Min(Nz - 1, (int)((MathF.Max(a.Z, b.Z) + reach - Z0) / Cell) + 1);
                    for (int iz = z0; iz <= z1; iz++)
                        for (int ix = x0; ix <= x1; ix++)
                        {
                            float t, d = SegDist(X0 + ix * Cell, Z0 + iz * Cell, a.X, a.Z, b.X, b.Z, out t);
                            float k = d - half;
                            if (k > bl) continue;
                            int c = iz * Nx + ix;
                            float here = a.Y + (b.Y - a.Y) * t;
                            if (k >= key[c])
                            {
                                if (owner[c] != roadIndex && k < key2[c] && flag == 0) { key2[c] = k; roadH2[c] = here; }
                                continue;
                            }
                            if (owner[c] != roadIndex && owner[c] >= 0 && key[c] < key2[c]) { key2[c] = key[c]; roadH2[c] = roadH[c]; }
                            owner[c] = flag == 0 ? roadIndex : -2 - roadIndex;
                            key[c] = k; roadH[c] = here; blend[c] = bl; s[c] = r.SurfaceType;
                            // the outer strip of a town street is a raised pavement behind a kerb
                            kerb[c] = town && k > -PavementWidth;
                        }
                }
            }
            for (int c = 0; c < n; c++)
            {
                if (key[c] == float.MaxValue) continue;
                if (key[c] <= 0f)
                {
                    // where another road's surface overlaps this one, meet it half way instead of leaving a step
                    float rh = roadH[c];
                    if (key2[c] < 3f && owner[c] >= 0) rh += (roadH2[c] - rh) * 0.5f * (1f - Math.Clamp((key2[c] - key[c]) / 3f, 0f, 1f));
                    h[c] = rh + (kerb[c] ? KerbHeight : 0f);
                    if (surf != null) surf[c] = kerb[c] ? Surface.Concrete : key[c] <= -0.5f ? s[c] : surf[c] != Surface.Seabed ? Surface.Gravel : surf[c];
                }
                else h[c] = roadH[c] + (h0[c] - roadH[c]) * Geo.SmoothStep(0f, blend[c], key[c]);
            }
            // junctions: a level plateau at the junction's own height, easing into each road's profile, so roads that
            // arrive at different gradients meet without a step
            if (junctions != null)
                foreach (Vec3 j in junctions)
                {
                    const float flat = 4.5f, ease = 11f;
                    int x0 = Math.Max(0, (int)((j.X - ease - X0) / Cell)), x1 = Math.Min(Nx - 1, (int)((j.X + ease - X0) / Cell) + 1);
                    int z0 = Math.Max(0, (int)((j.Z - ease - Z0) / Cell)), z1 = Math.Min(Nz - 1, (int)((j.Z + ease - Z0) / Cell) + 1);
                    for (int iz = z0; iz <= z1; iz++)
                        for (int ix = x0; ix <= x1; ix++)
                        {
                            int c = iz * Nx + ix;
                            if (key[c] > 0f) continue;
                            float dx = X0 + ix * Cell - j.X, dz = Z0 + iz * Cell - j.Z, d = MathF.Sqrt(dx * dx + dz * dz);
                            if (d > ease) continue;
                            float t = Geo.SmoothStep(flat, ease, d);
                            float road = h[c] - (kerb[c] ? KerbHeight : 0f);
                            h[c] = j.Y + (road - j.Y) * t + (kerb[c] ? KerbHeight : 0f);
                        }
                }
            keyOut = key;
            return h;
        }

        static readonly float[][] Walls =
        {
            new[] { 0.93f, 0.85f, 0.66f }, new[] { 0.9f, 0.72f, 0.5f }, new[] { 0.86f, 0.6f, 0.45f }, new[] { 0.95f, 0.9f, 0.8f },
            new[] { 0.88f, 0.66f, 0.58f }, new[] { 0.93f, 0.8f, 0.5f }, new[] { 0.8f, 0.72f, 0.6f }, new[] { 0.96f, 0.93f, 0.88f },
        };
        static readonly float[][] Roofs = { new[] { 0.7f, 0.33f, 0.2f }, new[] { 0.62f, 0.3f, 0.2f }, new[] { 0.76f, 0.4f, 0.24f } };

        static MapData Build()
        {
            MapData map = new MapData { Id = "island", WaterLevel = 0f };
            int n = Nx * Nz;
            float[] h0 = new float[n];
            for (int iz = 0; iz < Nz; iz++)
                for (int ix = 0; ix < Nx; ix++) h0[iz * Nx + ix] = Natural(X0 + ix * Cell, Z0 + iz * Cell);

            // ---- junctions ----
            List<Vec3> nodes = map.Junctions;
            Func<Vec3, int> node = p => { nodes.Add(p); return nodes.Count - 1; };
            Func<float, float> ringQ = deg => 0.83f - 0.3f * MathF.Exp(-((deg + 90f) / 36f) * ((deg + 90f) / 36f));
            float[] ringAngles = { -111f, -61f, -28f, 72f, 172f };
            // ---- coast road: one loop, cut where other roads join it ----
            List<Vec3> ringCtl = new List<Vec3>();
            for (float deg = -180f; deg < 180f; deg += 10f) ringCtl.Add(Polar(deg, ringQ(deg)));
            List<Vec3> ring = Geo.Resample(Geo.Spline(ringCtl, 2f, true), 2f, true);
            int[] ringAt = new int[ringAngles.Length], ringNode = new int[ringAngles.Length];
            for (int k = 0; k < ringAngles.Length; k++)
            {
                Vec3 want = Polar(ringAngles[k], ringQ(ringAngles[k]));
                int best = 0;
                for (int i = 0; i < ring.Count; i++) if (Geo.DistXZ(ring[i], want) < Geo.DistXZ(ring[best], want)) best = i;
                ringAt[k] = best; ringNode[k] = node(ring[best]);
            }
            List<Plan> plans = new List<Plan>();
            for (int k = 0; k < ringAngles.Length; k++)
            {
                int a = ringAt[k], b = ringAt[(k + 1) % ringAngles.Length];
                List<Vec3> pts = new List<Vec3>();
                for (int i = a; ; i = (i + 1) % ring.Count) { pts.Add(ring[i]); if (i == b) break; }
                plans.Add(new Plan { Id = "coast" + k, Type = "coast", Width = 7.4f, Limit = 19.5f, Surf = Surface.Asphalt, NodeA = ringNode[k], NodeB = ringNode[(k + 1) % ringAngles.Length], Pts = pts, MaxGrade = 0.085f, MinHeight = 5.5f, Blend = 9f });
            }
            int jTownW = ringNode[0], jTownE = ringNode[1], jLight = ringNode[2], jMtnE = ringNode[3], jMtnW = ringNode[4];

            // ---- town: three streets along the slope, three lanes across them ----
            float[] colX = { -96f, 28f, 146f };
            float[] rowZ = { -322f, -284f, -248f };
            int[,] town = new int[3, 3];
            Rng jitter = new Rng(7);
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++) town[r, c] = node(new Vec3(colX[c] + jitter.Range(-5f, 5f), 0f, rowZ[r] + jitter.Range(-3f, 3f)));
            string[] rowName = { "lungomare", "corso", "via_alta" };
            float[] rowW = { 6.4f, 6.2f, 5.4f };
            Action<string, string, float, float, byte, int, int, float> street = (id, type, w, limit, surfType, a, b, bend) =>
            {
                Vec3 pa = nodes[a], pb = nodes[b], mid = (pa + pb) * 0.5f;
                Vec3 dir = (pb - pa).Normalized, side = new Vec3(dir.Z, 0f, -dir.X);
                List<Vec3> pts = Geo.Resample(Geo.Spline(new List<Vec3> { pa, mid + side * bend, pb }, 2f, false), 2f, false);
                plans.Add(new Plan { Id = id, Type = type, Width = w, Limit = limit, Surf = surfType, NodeA = a, NodeB = b, Pts = pts, MaxGrade = 0.12f, MinHeight = 2.2f, Blend = 3.5f });
            };
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 2; c++) street(rowName[r] + c, "town", rowW[r], 8.5f, r == 0 ? Surface.Asphalt : Surface.Cobble, town[r, c], town[r, c + 1], (r + c) % 2 == 0 ? 4f : -4f);
            for (int c = 0; c < 3; c++)
                for (int r = 0; r < 2; r++) street("vicolo" + c + r, "town", 5.2f, 7f, Surface.Cobble, town[r, c], town[r + 1, c], (r + c) % 2 == 0 ? -2.5f : 2.5f);
            street("salita_w", "town", 6f, 11f, Surface.Asphalt, town[2, 0], jTownW, 6f);
            street("salita_e", "town", 6f, 11f, Surface.Asphalt, town[2, 2], jTownE, -6f);

            // ---- mountain road: up to the viewpoint and down the other side ----
            Vec3 belvedere = new Vec3(-45f, 0f, 62f);
            int jBelv = node(belvedere);
            List<Vec3> taken = new List<Vec3>();
            foreach (Plan p in plans) for (int i = 0; i < p.Pts.Count; i += 2) taken.Add(p.Pts[i]);
            List<Vec3> upWest = Geo.Resample(Climb(h0, nodes[jMtnW], belvedere, 0.095f, taken), 2f, false);
            for (int i = 0; i < upWest.Count; i += 2) taken.Add(upWest[i]);
            List<Vec3> downEast = Geo.Resample(Climb(h0, belvedere, nodes[jMtnE], 0.095f, taken), 2f, false);
            plans.Add(new Plan { Id = "montagna_w", Type = "mountain", Width = 6.2f, Limit = 12.5f, Surf = Surface.Asphalt, NodeA = jMtnW, NodeB = jBelv, Pts = upWest, MaxGrade = 0.115f, Blend = 6f });
            plans.Add(new Plan { Id = "montagna_e", Type = "mountain", Width = 6.2f, Limit = 12.5f, Surf = Surface.Asphalt, NodeA = jBelv, NodeB = jMtnE, Pts = downEast, MaxGrade = 0.115f, Blend = 6f });

            // ---- gravel track to the lighthouse on the south-east cape ----
            Vec3 cape = Polar(-30f, 0.955f);
            plans.Add(new Plan { Id = "faro", Type = "gravel", Width = 4.6f, Limit = 9f, Surf = Surface.Gravel, NodeA = jLight, NodeB = -1, Traffic = false, MaxGrade = 0.13f, MinHeight = 2.5f, Blend = 5f,
                Pts = Geo.Resample(Geo.Spline(new List<Vec3> { nodes[jLight], (nodes[jLight] + cape) * 0.5f + new Vec3(10f, 0f, 12f), cape }, 2f, false), 2f, false) });

            // ---- junction heights, then the height profile of every road ----
            float[] nodeH = new float[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                float sum = 0f; int cnt = 0;
                for (int dz = -12; dz <= 12; dz += 6) for (int dx = -12; dx <= 12; dx += 6) { sum += Sample(h0, nodes[i].X + dx, nodes[i].Z + dz); cnt++; }
                nodeH[i] = MathF.Max(sum / cnt, i < ringNode.Length ? 5.5f : 4.2f);
                nodes[i] = new Vec3(nodes[i].X, nodeH[i], nodes[i].Z);
            }
            Dictionary<string, float> blendOf = new Dictionary<string, float>();
            foreach (Plan p in plans)
            {
                Profile(p, h0, nodeH, p.Type == "coast" ? 55 : p.Type == "mountain" ? 16 : 10);
                blendOf[p.Id] = p.Blend;
                map.Roads.Add(Finish(p, h0));
            }

            // ---- surfaces of the open land ----
            byte[] surf = new byte[n];
            for (int iz = 1; iz < Nz - 1; iz++)
                for (int ix = 1; ix < Nx - 1; ix++)
                {
                    int c = iz * Nx + ix;
                    float h = h0[c];
                    float sx = (h0[c + 1] - h0[c - 1]) * 0.5f, sz = (h0[c + Nx] - h0[c - Nx]) * 0.5f;
                    float slope = MathF.Sqrt(sx * sx + sz * sz);
                    surf[c] = h < 0f ? Surface.Seabed : h < 1.6f ? Surface.Sand : slope > 0.75f ? Surface.Rock : Surface.Grass;
                }

            // ---- the square, the viewpoint terrace, the lighthouse yard and the harbour pier are part of the ground ----
            Vec3 piazza = new Vec3((nodes[town[1, 1]].X + nodes[town[1, 2]].X) * 0.5f - 12f, 0f, (rowZ[1] + rowZ[2]) * 0.5f);
            float piazzaH = Sample(h0, piazza.X, piazza.Z);
            Action<Vec3, float, float, float, byte, float> pad = (c, halfX, halfZ, height, type, edge) =>
            {
                for (int iz = (int)(c.Z - halfZ - edge - Z0); iz <= (int)(c.Z + halfZ + edge - Z0) + 1; iz++)
                    for (int ix = (int)(c.X - halfX - edge - X0); ix <= (int)(c.X + halfX + edge - X0) + 1; ix++)
                    {
                        if (ix < 0 || iz < 0 || ix >= Nx || iz >= Nz) continue;
                        float dx = MathF.Max(0f, MathF.Abs(X0 + ix - c.X) - halfX), dz = MathF.Max(0f, MathF.Abs(Z0 + iz - c.Z) - halfZ);
                        float d = MathF.Sqrt(dx * dx + dz * dz);
                        if (d > edge) continue;
                        int cell = iz * Nx + ix;
                        h0[cell] = height + (h0[cell] - height) * Geo.SmoothStep(0f, MathF.Max(0.01f, edge), d);
                        if (d < 0.5f) surf[cell] = type;
                    }
            };
            pad(piazza, 26f, 12f, piazzaH, Surface.Cobble, 4f);
            pad(new Vec3(belvedere.X + 4f, 0f, belvedere.Z - 14f), 13f, 8f, nodeH[jBelv], Surface.Gravel, 5f);
            pad(cape, 9f, 9f, map.Roads[map.Roads.Count - 1].Pts[map.Roads[map.Roads.Count - 1].Pts.Length - 1].Y, Surface.Gravel, 4f);
            Vec3 pierStart = new Vec3(nodes[town[0, 1]].X + 22f, 0f, nodes[town[0, 1]].Z - 8f);
            for (int k = 0; k < 2; k++) pad(new Vec3(pierStart.X, 0f, pierStart.Z - 24f - k * 34f), 3.6f, 20f, 1.9f, Surface.Concrete, 0.01f);
            pad(new Vec3(pierStart.X, 0f, pierStart.Z - 4f), 3.6f, 6f, 1.9f, Surface.Concrete, 3f);

            // ---- cut the roads in ----
            float[] key, renderKey;
            float[] h1 = Carve(h0, surf, map.Roads, blendOf, false, out key, nodes);
            float[] hr = Carve(h0, null, map.Roads, blendOf, true, out renderKey, nodes);
            map.Terrain = new HeightField(X0, Z0, Cell, Nx, Nz, h1, "island") { Surface = surf, Grip = Surface.Grip, Friction = 0.75f };

            // ---- render grid ----
            map.RenderCell = RenderCell;
            map.RenderNx = (int)((Nx - 1) * Cell / RenderCell) + 1; map.RenderNz = (int)((Nz - 1) * Cell / RenderCell) + 1;
            map.RenderHeights = new float[map.RenderNx * map.RenderNz];
            map.RenderSurface = new byte[map.RenderNx * map.RenderNz];
            for (int iz = 0; iz < map.RenderNz; iz++)
                for (int ix = 0; ix < map.RenderNx; ix++)
                {
                    int sx = Math.Min(Nx - 1, (int)MathF.Round(ix * RenderCell / Cell)), sz = Math.Min(Nz - 1, (int)MathF.Round(iz * RenderCell / Cell));
                    int c = sz * Nx + sx;
                    // under and next to a road the drawn land sits a little lower, so the road surface always covers it
                    float lowest = hr[c]; bool nearRoad = false;
                    for (int dz = -2; dz <= 2; dz++)
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int qx = sx + dx, qz = sz + dz;
                            if (qx < 0 || qz < 0 || qx >= Nx || qz >= Nz) continue;
                            if (renderKey[qz * Nx + qx] <= 0.4f) { nearRoad = true; lowest = MathF.Min(lowest, hr[qz * Nx + qx]); }
                        }
                    map.RenderHeights[iz * map.RenderNx + ix] = nearRoad ? lowest - 0.18f : hr[c];
                    map.RenderSurface[iz * map.RenderNx + ix] = renderKey[c] <= 0f ? Surface.Gravel : surf[c] <= Surface.Gravel && key[c] > 0f && surf[c] != Surface.Gravel ? Surface.Grass : surf[c];
                }

            BuildProps(map, h1, key, nodes, town, piazza, piazzaH, belvedere, cape, pierStart);

            // ---- the player starts on the main street, facing east ----
            MapRoad corso = map.Roads.Find(r => r.Id == "corso0");
            int si = corso.Pts.Length / 3;
            Vec3 sp = corso.Pts[si], sd = (corso.Pts[si + 1] - corso.Pts[si]).Normalized;
            Vec3 right = new Vec3(sd.Z, 0f, -sd.X);
            map.Spawn = sp + right * (corso.Width * 0.25f);
            map.SpawnYaw = MathF.Atan2(sd.X, sd.Z);
            return map;
        }

        static void BuildProps(MapData map, float[] h, float[] key, List<Vec3> nodes, int[,] town, Vec3 piazza, float piazzaH, Vec3 belvedere, Vec3 cape, Vec3 pierStart)
        {
            Rng rng = new Rng(20261116);
            List<float[]> taken = new List<float[]>(); // x, z, radius of everything placed so far
            Func<float, float, float> ground = (x, z) => Sample(h, x, z);
            Func<float, float, float> roadKey = (x, z) =>
            {
                int ix = Math.Clamp((int)MathF.Round(x - X0), 0, Nx - 1), iz = Math.Clamp((int)MathF.Round(z - Z0), 0, Nz - 1);
                return key[iz * Nx + ix];
            };
            Func<float, float, float, bool> free = (x, z, radius) =>
            {
                foreach (float[] t in taken) { float dx = t[0] - x, dz = t[1] - z, rr = t[2] + radius; if (dx * dx + dz * dz < rr * rr) return false; }
                return true;
            };
            // the lowest and highest ground under a rotated rectangle
            Func<float, float, float, float, float, float[]> span = (x, z, w, d, yaw) =>
            {
                float lo = float.MaxValue, hi = float.MinValue, c = MathF.Cos(yaw), s = MathF.Sin(yaw);
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                    {
                        float lx = i * w * 0.5f, lz = j * d * 0.5f;
                        float g = ground(x + lx * c + lz * s, z - lx * s + lz * c);
                        lo = MathF.Min(lo, g); hi = MathF.Max(hi, g);
                    }
                return new[] { lo, hi };
            };
            // is any part of the rectangle on (or right next to) a road?
            Func<float, float, float, float, float, float, bool> clearOfRoads = (x, z, w, d, yaw, margin) =>
            {
                float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
                for (float i = -1f; i <= 1.001f; i += 0.25f)
                    for (float j = -1f; j <= 1.001f; j += 0.25f)
                    {
                        float lx = i * w * 0.5f, lz = j * d * 0.5f;
                        if (roadKey(x + lx * c + lz * s, z - lx * s + lz * c) < margin) return false;
                    }
                return true;
            };

            // ---- the square: church with its bell tower, fountain ----
            taken.Add(new[] { piazza.X, piazza.Z, 26f });
            float churchX = piazza.X + 26f + 9f, churchZ = piazza.Z + 2f;
            map.Props.Add(new MapProp { Kind = "church", X = churchX, Y = piazzaH - 0.5f, Z = churchZ, W = 13f, H = 13f, D = 20f, Yaw = MathF.PI / 2f, Color = new[] { 0.93f, 0.88f, 0.76f }, Color2 = Roofs[0] });
            map.Props.Add(new MapProp { Kind = "campanile", X = churchX + 2f, Y = piazzaH - 0.5f, Z = churchZ - 11.5f, W = 5.4f, H = 27f, D = 5.4f, Color = new[] { 0.9f, 0.84f, 0.7f }, Color2 = Roofs[1] });
            taken.Add(new[] { churchX, churchZ, 15f }); taken.Add(new[] { churchX + 2f, churchZ - 11.5f, 5f });
            map.Props.Add(new MapProp { Kind = "fountain", X = piazza.X - 4f, Y = piazzaH, Z = piazza.Z, W = 5.2f, H = 0.75f, D = 5.2f, Round = true, Color = new[] { 0.82f, 0.8f, 0.74f } });

            // ---- town houses shoulder to shoulder along every street ----
            foreach (MapRoad road in map.Roads)
            {
                if (road.Type != "town") continue;
                bool salita = road.Id.StartsWith("salita");
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    float at = salita ? 16f : 9f, total = (road.Pts.Length - 1) * 2f;
                    while (at < total - 9f)
                    {
                        // w = depth away from the street (local x), d = frontage along it (local z)
                        float d = rng.Range(8f, 13.5f), w = rng.Range(8.5f, 12f);
                        int floors = 2 + rng.Int(salita ? 2 : 3);
                        int i = Math.Min(road.Pts.Length - 2, (int)((at + d * 0.5f) / 2f));
                        Vec3 p = road.Pts[i], dir = (road.Pts[i + 1] - road.Pts[i]).Normalized;
                        Vec3 side = new Vec3(dir.Z, 0f, -dir.X) * sideSign;
                        float setback = road.Width * 0.5f + 2.3f + w * 0.5f;
                        float x = p.X + side.X * setback, z = p.Z + side.Z * setback, yaw = MathF.Atan2(dir.X, dir.Z);
                        at += d + (rng.Next() < 0.18f ? rng.Range(2.5f, 6f) : 0.15f);
                        if (!clearOfRoads(x, z, w, d, yaw, 0.2f) || !free(x, z, MathF.Min(w, d) * 0.33f)) continue;
                        float[] g = span(x, z, w, d, yaw);
                        if (g[0] < 1.2f || g[1] - g[0] > 5f) continue;
                        map.Props.Add(new MapProp { Kind = "house", X = x, Y = g[0] - 0.4f, Z = z, W = w, H = g[1] - g[0] + 0.4f + floors * 3.1f, D = d, Yaw = yaw, Color = Walls[rng.Int(Walls.Length)], Color2 = Roofs[rng.Int(Roofs.Length)], Variant = floors + (sideSign > 0 ? 8 : 0) });
                        taken.Add(new[] { x, z, MathF.Min(w, d) * 0.33f });
                    }
                }
            }

            // ---- street lamps in town ----
            foreach (MapRoad road in map.Roads)
            {
                if (road.Type != "town") continue;
                for (int i = 8; i < road.Pts.Length - 8; i += 14)
                {
                    Vec3 dir = (road.Pts[i + 1] - road.Pts[i]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X) * (i % 28 == 8 ? 1f : -1f);
                    float x = road.Pts[i].X + side.X * (road.Width * 0.5f + 1.25f), z = road.Pts[i].Z + side.Z * (road.Width * 0.5f + 1.25f);
                    if (roadKey(x, z) < 0.3f || !free(x, z, 0.3f)) continue;
                    map.Props.Add(new MapProp { Kind = "lamp", X = x, Y = ground(x, z), Z = z, W = 0.22f, H = 4.6f, D = 0.22f, Round = true, Color = new[] { 0.16f, 0.2f, 0.18f } });
                }
            }

            // ---- bridge parapets, tunnel walls, stone walls and guard rails ----
            foreach (MapRoad road in map.Roads)
            {
                int n = road.Pts.Length;
                for (int i = 0; i + 2 < n; i += 2)
                {
                    Vec3 a = road.Pts[i], b = road.Pts[i + 2], mid = (a + b) * 0.5f, dir = (b - a).Normalized;
                    float len = Geo.DistXZ(a, b), yaw = MathF.Atan2(dir.X, dir.Z);
                    byte flag = road.Flags[i + 1];
                    for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                    {
                        Vec3 side = new Vec3(dir.Z, 0f, -dir.X) * sideSign;
                        if (flag == 1)
                        {
                            float off = road.Width * 0.5f + 0.35f;
                            map.Props.Add(new MapProp { Kind = "parapet", X = mid.X + side.X * off, Y = mid.Y - 0.3f, Z = mid.Z + side.Z * off, W = 0.4f, H = 1.3f, D = len + 0.1f, Yaw = yaw, Color = new[] { 0.8f, 0.78f, 0.72f } });
                        }
                        else if (flag == 2)
                        {
                            float off = road.Width * 0.5f + 1.0f;
                            map.Props.Add(new MapProp { Kind = "tunnel_wall", X = mid.X + side.X * off, Y = mid.Y - 0.3f, Z = mid.Z + side.Z * off, W = 0.7f, H = 6f, D = len + 0.1f, Yaw = yaw, Color = new[] { 0.55f, 0.54f, 0.5f } });
                        }
                        else if (road.Type == "mountain" || road.Type == "coast")
                        {
                            // where the ground falls away beside the road: a stone wall in the mountains, a steel rail on the coast
                            float off = road.Width * 0.5f + 0.75f;
                            float x = mid.X + side.X * off, z = mid.Z + side.Z * off;
                            float far = road.Type == "mountain" ? 12f : 14f;
                            float drop = mid.Y - ground(mid.X + side.X * (off + far), mid.Z + side.Z * (off + far));
                            if (drop < (road.Type == "mountain" ? 1.5f : 2.2f)) continue;
                            if (roadKey(x, z) < 0.25f) continue; // another road joins here
                            if (road.Type == "mountain")
                                map.Props.Add(new MapProp { Kind = "stone_wall", X = x, Y = mid.Y - 0.5f, Z = z, W = 0.5f, H = 1.25f, D = len + 0.05f, Yaw = yaw, Color = new[] { 0.72f, 0.68f, 0.6f } });
                            else
                                map.Props.Add(new MapProp { Kind = "guard_rail", X = x, Y = mid.Y - 0.3f, Z = z, W = 0.18f, H = 1.0f, D = len + 0.05f, Yaw = yaw, Color = new[] { 0.72f, 0.74f, 0.76f } });
                        }
                    }
                }
            }

            // ---- lighthouse, viewpoint kiosk, harbour boats ----
            map.Props.Add(new MapProp { Kind = "lighthouse", X = cape.X + 4f, Y = ground(cape.X + 4f, cape.Z - 5f) - 0.5f, Z = cape.Z - 5f, W = 5f, H = 21f, D = 5f, Round = true, Color = new[] { 0.96f, 0.95f, 0.92f }, Color2 = new[] { 0.75f, 0.15f, 0.12f } });
            taken.Add(new[] { cape.X, cape.Z, 14f });
            {
                float kx = belvedere.X + 10f, kz = belvedere.Z - 19f;
                float[] g = span(kx, kz, 7f, 5f, 0f);
                map.Props.Add(new MapProp { Kind = "house", X = kx, Y = g[0] - 0.4f, Z = kz, W = 7f, H = g[1] - g[0] + 3.6f, D = 5f, Yaw = 0f, Color = Walls[3], Color2 = Roofs[0], Variant = 1 });
                taken.Add(new[] { belvedere.X + 4f, belvedere.Z - 14f, 18f });
            }
            for (int k = 0; k < 9; k++)
            {
                float bx = pierStart.X + (k % 2 == 0 ? -9f : 9f) + rng.Range(-1.5f, 1.5f), bz = pierStart.Z - 18f - (k / 2) * 12f;
                if (k == 8) { bx = pierStart.X - 40f; bz = pierStart.Z - 30f; }
                map.Props.Add(new MapProp { Kind = "boat", X = bx, Y = 0f, Z = bz, W = 2.4f, H = 1.1f, D = rng.Range(5.5f, 8f), Yaw = rng.Range(-0.3f, 0.3f) + MathF.PI * 0.5f * (k % 2), Solid = false,
                    Color = new[] { new[] { 0.95f, 0.95f, 0.93f }, new[] { 0.2f, 0.4f, 0.7f }, new[] { 0.8f, 0.2f, 0.15f } }[k % 3], Color2 = new[] { 0.35f, 0.22f, 0.12f } });
            }
            for (int k = 0; k < 4; k++)
                map.Props.Add(new MapProp { Kind = "bollard", X = pierStart.X - 2.7f + k * 1.8f, Y = 1.9f, Z = pierStart.Z - 9f, W = 0.3f, H = 0.9f, D = 0.3f, Round = true, Color = new[] { 0.2f, 0.2f, 0.22f } });

            // ---- farmhouses in the countryside ----
            int farms = 0;
            for (int tries = 0; tries < 900 && farms < 16; tries++)
            {
                float x = rng.Range(-560f, 560f), z = rng.Range(-430f, 430f), yaw = rng.Range(0f, MathF.PI);
                float w = rng.Range(10f, 15f), d = rng.Range(8f, 11f);
                float k = roadKey(x, z);
                if (k < 9f || k > 30f || !free(x, z, 24f)) continue;
                float[] g = span(x, z, w, d, yaw);
                if (g[0] < 5f || g[1] - g[0] > 2.6f || !clearOfRoads(x, z, w + 6f, d + 6f, yaw, 2f)) continue;
                map.Props.Add(new MapProp { Kind = "house", X = x, Y = g[0] - 0.4f, Z = z, W = w, H = g[1] - g[0] + 0.4f + 6.2f, D = d, Yaw = yaw, Color = Walls[rng.Int(Walls.Length)], Color2 = Roofs[rng.Int(Roofs.Length)], Variant = 2 });
                taken.Add(new[] { x, z, MathF.Max(w, d) * 0.6f });
                farms++;
            }

            // ---- cypresses along the roads out of town and up the mountain ----
            foreach (MapRoad road in map.Roads)
            {
                if (!(road.Id.StartsWith("salita") || road.Type == "mountain" || road.Type == "gravel")) continue;
                int stepN = road.Type == "mountain" ? 11 : 6;
                for (int i = 6; i < road.Pts.Length - 6; i += stepN)
                {
                    if (road.Flags[i] != 0) continue;
                    Vec3 dir = (road.Pts[i + 1] - road.Pts[i]).Normalized, side = new Vec3(dir.Z, 0f, -dir.X) * (road.Type == "mountain" ? ((i / stepN) % 2 == 0 ? 1f : -1f) : (i % (2 * stepN) == 6 ? 1f : -1f));
                    float off = road.Width * 0.5f + 3.2f;
                    float x = road.Pts[i].X + side.X * off, z = road.Pts[i].Z + side.Z * off;
                    if (roadKey(x, z) < 2.2f || !free(x, z, 1.6f) || ground(x, z) < 2f) continue;
                    map.Props.Add(new MapProp { Kind = "cypress", X = x, Y = ground(x, z) - 0.3f, Z = z, W = 0.5f, H = rng.Range(8f, 12f), D = 0.5f, Round = true, Color = new[] { 0.13f, 0.28f, 0.16f } });
                    taken.Add(new[] { x, z, 1.2f });
                }
            }

            // ---- stone pines and olive trees scattered over the hills ----
            int trees = 0;
            for (int tries = 0; tries < 6000 && trees < 420; tries++)
            {
                float x = rng.Range(-600f, 600f), z = rng.Range(-470f, 470f);
                float g = ground(x, z);
                if (g < 2.5f || roadKey(x, z) < 4.5f || !free(x, z, 2.2f)) continue;
                float slope = MathF.Abs(ground(x + 2f, z) - g) + MathF.Abs(ground(x, z + 2f) - g);
                if (slope > 1.7f) continue;
                // groves: denser where the noise says so
                if (Geo.Noise(x / 70f + 3f, z / 70f) < 0.42f + (g > 60f ? 0.2f : 0f)) continue;
                bool olive = Geo.Noise(x / 120f, z / 120f + 9f) > 0.55f && g < 45f;
                map.Props.Add(new MapProp { Kind = olive ? "olive" : "pine", X = x, Y = g - 0.3f, Z = z, W = olive ? 0.4f : 0.5f, H = olive ? rng.Range(3.5f, 5f) : rng.Range(7f, 11f), D = 0.5f, Round = true,
                    Color = olive ? new[] { 0.42f, 0.5f, 0.38f } : new[] { 0.18f, 0.36f, 0.2f }, Variant = rng.Int(4) });
                taken.Add(new[] { x, z, 1.8f });
                trees++;
            }
        }
    }
}
