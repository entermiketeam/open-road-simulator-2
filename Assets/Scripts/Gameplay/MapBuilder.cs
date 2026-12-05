using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Gameplay
{
    /// <summary>A road being planned: its centre line, width, what it is made of, the junctions at its ends.</summary>
    public sealed class RoadPlan
    {
        public string Id, Type;
        public float Width, Limit, Blend = 7f, MaxGrade = 0.1f, MinHeight = 3.2f;
        public byte Surf = Surface.Asphalt;
        public bool Traffic = true;
        /// <summary>The road may leave the ground: a bridge over a dip, a tunnel through a hill.</summary>
        public bool Structures;
        /// <summary>Smoothing window of the height profile (samples either way).</summary>
        public int Window = 12;
        public int NodeA = -1, NodeB = -1;
        public List<Vec3> Pts;
    }

    /// <summary>
    /// The tools that turn a landscape and a set of planned roads into a map: a height grid, roads that climb hills
    /// within a gradient (hairpins where they must), height profiles that meet their junctions, bridges and tunnels
    /// where the road leaves the ground, roads cut into the land with kerbs and verges, and the coarser grid the
    /// renderer draws. The same algorithms that built the island, for any size of map.
    /// </summary>
    public sealed class MapBuilder
    {
        public readonly float X0, Z0, Cell;
        public readonly int Nx, Nz;
        public float PavementWidth = 1.3f, KerbHeight = 0.13f;
        /// <summary>Road types with a raised pavement behind a kerb.</summary>
        public Func<string, bool> HasPavement = t => false;

        public MapBuilder(float x0, float z0, float cell, int nx, int nz) { X0 = x0; Z0 = z0; Cell = cell; Nx = nx; Nz = nz; }

        public float[] Grid(Func<float, float, float> f)
        {
            float[] h = new float[Nx * Nz];
            for (int iz = 0; iz < Nz; iz++)
                for (int ix = 0; ix < Nx; ix++) h[iz * Nx + ix] = f(X0 + ix * Cell, Z0 + iz * Cell);
            return h;
        }

        public float Sample(float[] h, float x, float z)
        {
            float fx = Math.Clamp((x - X0) / Cell, 0f, Nx - 1.001f), fz = Math.Clamp((z - Z0) / Cell, 0f, Nz - 1.001f);
            int ix = (int)fx, iz = (int)fz; float tx = fx - ix, tz = fz - iz;
            int i = iz * Nx + ix;
            return (h[i] + (h[i + 1] - h[i]) * tx) * (1f - tz) + (h[i + Nx] + (h[i + Nx + 1] - h[i + Nx]) * tx) * tz;
        }

        public int Index(float x, float z)
        {
            int ix = Math.Clamp((int)MathF.Round((x - X0) / Cell), 0, Nx - 1), iz = Math.Clamp((int)MathF.Round((z - Z0) / Cell), 0, Nz - 1);
            return iz * Nx + ix;
        }

        public static float SegDist(float x, float z, float ax, float az, float bx, float bz, out float t)
        {
            float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            t = l2 < 1e-6f ? 0f : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0f, 1f);
            float px = ax + dx * t - x, pz = az + dz * t - z;
            return MathF.Sqrt(px * px + pz * pz);
        }

        public static List<Vec3> Line(params Vec3[] pts) { return Geo.Resample(Geo.Spline(pts, 2f, false), 2f, false); }

        /// <summary>A way up a mountain a road can follow: limited gradient, limited sharpness of bends, clear of other roads.</summary>
        public List<Vec3> Climb(float[] h0, Vec3 from, Vec3 to, float maxGrade, List<Vec3> avoid, float minHeight, bool strict = false)
        {
            // strict: no step may be steeper than the limit, so a steep flank can only be climbed in switchbacks
            // (if no such route exists at all, fall back to the softer search)
            if (strict) { List<Vec3> s0 = Search(h0, from, to, maxGrade, avoid, minHeight, true); if (s0 != null) return s0; }
            return Search(h0, from, to, maxGrade, avoid, minHeight, false) ?? new List<Vec3> { from, to };
        }

        List<Vec3> Search(float[] h0, Vec3 from, Vec3 to, float maxGrade, List<Vec3> avoid, float minHeight, bool strict)
        {
            const float g = 8f;
            int gx = (int)((Nx - 1) * Cell / g) + 1, gz = (int)((Nz - 1) * Cell / g) + 1;
            int[] dxs = { 1, 2, 1, 1, 0, -1, -1, -2, -1, -2, -1, -1, 0, 1, 1, 2 };
            int[] dzs = { 0, 1, 1, 2, 1, 2, 1, 1, 0, -1, -1, -2, -1, -2, -1, -1 };
            Func<Vec3, int[]> cellOf = p => new[] { Math.Clamp((int)MathF.Round((p.X - X0) / g), 2, gx - 3), Math.Clamp((int)MathF.Round((p.Z - Z0) / g), 2, gz - 3) };
            Func<int, int, float> height = (ix, iz) => Sample(h0, X0 + ix * g, Z0 + iz * g);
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
            for (int d = 0; d < 16; d++) { int st = (s[1] * gx + s[0]) * 16 + d; cost[st] = 0f; open.Add(pack(0f, st)); }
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
                    if (hn < minHeight) continue;
                    if (blocked[nz * gx + nx]) continue;
                    float len = MathF.Sqrt(dxs[nd] * dxs[nd] + dzs[nd] * dzs[nd]) * g;
                    float grade = MathF.Abs(hn - hHere) / len;
                    // (near either end the road may be steeper: it has to get away from its junction somehow)
                    // (and a step that turns - part of a hairpin bend - may be steeper: the road's profile spreads that out)
                    if (strict && grade > maxGrade * (turn == 0 ? 1f : 3f) && Heur(nx, nz, e, g) > 50f && Heur(nx, nz, s, g) > 50f) continue;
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
            for (int st = goal; st >= 0; st = prev[st]) { int cell = st / 16; path.Add(new Vec3(X0 + (cell % gx) * g, 0f, Z0 + (cell / gx) * g)); }
            path.Reverse();
            if (goal < 0 || path.Count < 2) return null;
            path[0] = from; path[path.Count - 1] = to;
            for (int it = 0; it < 3; it++)
            {
                List<Vec3> o = new List<Vec3> { path[0] };
                for (int i = 0; i + 1 < path.Count; i++) { o.Add(path[i] * 0.75f + path[i + 1] * 0.25f); o.Add(path[i] * 0.25f + path[i + 1] * 0.75f); }
                o.Add(path[path.Count - 1]);
                path = o;
            }
            return Geo.Resample(path, 2f, false);
        }

        static float Heur(int x, int z, int[] e, float g) { float dx = x - e[0], dz = z - e[1]; return MathF.Sqrt(dx * dx + dz * dz) * g; }

        /// <summary>Heights along a road: the land smoothed out, kept above a minimum, gradient limited, meeting its junctions.</summary>
        public void Profile(RoadPlan p, float[] h0, float[] nodeH)
        {
            int n = p.Pts.Count, window = p.Window;
            float[] h = new float[n];
            for (int i = 0; i < n; i++) h[i] = Sample(h0, p.Pts[i].X, p.Pts[i].Z);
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
            float step = n > 1 ? Geo.DistXZ(p.Pts[0], p.Pts[1]) : 2f;
            int ramp = Math.Max(2, Math.Min(n / 2, (int)(70f / step)));
            float da = p.NodeA >= 0 ? nodeH[p.NodeA] - h[0] : 0f, db = p.NodeB >= 0 ? nodeH[p.NodeB] - h[n - 1] : 0f;
            for (int i = 0; i < n; i++) h[i] += da * Geo.SmoothStep(ramp, 0, i) + db * Geo.SmoothStep(ramp, 0, n - 1 - i);
            for (int pass = 0; pass < 40; pass++)
            {
                for (int i = 1; i < n - 1; i++) h[i] = Math.Clamp(h[i], h[i - 1] - p.MaxGrade * step, h[i - 1] + p.MaxGrade * step);
                for (int i = n - 2; i > 0; i--) h[i] = Math.Clamp(h[i], h[i + 1] - p.MaxGrade * step, h[i + 1] + p.MaxGrade * step);
            }
            for (int i = 1; i < n - 1; i++) h[i] = (h[i - 1] + h[i] * 2f + h[i + 1]) * 0.25f;
            for (int i = 0; i < n; i++) p.Pts[i] = new Vec3(p.Pts[i].X, h[i], p.Pts[i].Z);
        }

        /// <summary>The finished road: where it is a bridge (the land far below) or a tunnel (far above), tidied to sensible lengths.</summary>
        public MapRoad Finish(RoadPlan p, float[] h0)
        {
            int n = p.Pts.Count;
            MapRoad r = new MapRoad { Id = p.Id, Type = p.Type, Width = p.Width, SpeedLimit = p.Limit, SurfaceType = p.Surf, Pts = p.Pts.ToArray(), Flags = new byte[n], Natural = new float[n], NodeA = p.NodeA, NodeB = p.NodeB, Traffic = p.Traffic };
            for (int i = 0; i < n; i++)
            {
                r.Natural[i] = Sample(h0, p.Pts[i].X, p.Pts[i].Z);
                if (!p.Structures) continue;
                if (r.Natural[i] < p.Pts[i].Y - 3.5f) r.Flags[i] = 1;
                else if (r.Natural[i] > p.Pts[i].Y + 8.5f) r.Flags[i] = 2;
            }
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

        /// <summary>Junction heights from the land round them, then every road's profile; the finished roads go into the map.</summary>
        public void Lay(MapData map, List<RoadPlan> plans, float[] h0, Func<int, float> minNodeHeight)
        {
            List<Vec3> nodes = map.Junctions;
            float[] nodeH = new float[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                float sum = 0f; int cnt = 0;
                for (int dz = -12; dz <= 12; dz += 6) for (int dx = -12; dx <= 12; dx += 6) { sum += Sample(h0, nodes[i].X + dx, nodes[i].Z + dz); cnt++; }
                nodeH[i] = MathF.Max(sum / cnt, minNodeHeight(i));
                nodes[i] = new Vec3(nodes[i].X, nodeH[i], nodes[i].Z);
            }
            foreach (RoadPlan p in plans) { Profile(p, h0, nodeH); map.Roads.Add(Finish(p, h0)); }
        }

        /// <summary>
        /// Cuts the roads into the height grid (for the physics; for the renderer bridges and tunnels are left out, so the
        /// land under and over them shows). Returns the new heights; key is the signed distance to the nearest road edge.
        /// </summary>
        public float[] Carve(float[] h0, byte[] surf, List<MapRoad> roads, Func<MapRoad, float> blendOf, bool forRender, out float[] keyOut, List<Vec3> junctions)
        {
            int n = Nx * Nz;
            float[] h = (float[])h0.Clone();
            float[] key = new float[n], roadH = new float[n], blend = new float[n], key2 = new float[n], roadH2 = new float[n];
            byte[] s = new byte[n];
            bool[] kerb = new bool[n];
            int[] owner = new int[n];
            for (int i = 0; i < n; i++) { key[i] = float.MaxValue; key2[i] = float.MaxValue; owner[i] = -1; }
            int roadIndex = -1;
            foreach (MapRoad r in roads)
            {
                roadIndex++;
                bool pave = HasPavement(r.Type);
                for (int i = 0; i + 1 < r.Pts.Length; i++)
                {
                    byte flag = r.Flags[i] != 0 && r.Flags[i + 1] != 0 ? r.Flags[i] : (byte)0;
                    if (forRender && flag != 0) continue;
                    Vec3 a = r.Pts[i], b = r.Pts[i + 1];
                    float half = r.Width * 0.5f + (flag == 1 ? 0.6f : flag == 2 ? 1.3f : pave ? PavementWidth : 0.9f);
                    float bl = flag != 0 ? 0f : blendOf(r);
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
                            kerb[c] = pave && k > -PavementWidth;
                        }
                }
            }
            for (int c = 0; c < n; c++)
            {
                if (key[c] == float.MaxValue) continue;
                if (key[c] <= 0f)
                {
                    float rh = roadH[c];
                    if (key2[c] < 3f && owner[c] >= 0) rh += (roadH2[c] - rh) * 0.5f * (1f - Math.Clamp((key2[c] - key[c]) / 3f, 0f, 1f));
                    h[c] = rh + (kerb[c] ? KerbHeight : 0f);
                    if (surf != null) surf[c] = kerb[c] ? Surface.Concrete : key[c] <= -0.5f ? s[c] : surf[c] != Surface.Seabed ? Surface.Gravel : surf[c];
                }
                else h[c] = roadH[c] + (h0[c] - roadH[c]) * Geo.SmoothStep(0f, blend[c], key[c]);
            }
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
                            float t = Geo.SmoothStep(flat, ease, d), road = h[c] - (kerb[c] ? KerbHeight : 0f);
                            h[c] = j.Y + (road - j.Y) * t + (kerb[c] ? KerbHeight : 0f);
                        }
                }
            keyOut = key;
            return h;
        }

        /// <summary>A level pad in the ground (a car park, a plaza): its height and surface, easing into the land round it.</summary>
        public void Pad(float[] h, byte[] surf, Vec3 c, float halfX, float halfZ, float height, byte type, float edge)
        {
            for (int iz = (int)((c.Z - halfZ - edge - Z0) / Cell); iz <= (int)((c.Z + halfZ + edge - Z0) / Cell) + 1; iz++)
                for (int ix = (int)((c.X - halfX - edge - X0) / Cell); ix <= (int)((c.X + halfX + edge - X0) / Cell) + 1; ix++)
                {
                    if (ix < 0 || iz < 0 || ix >= Nx || iz >= Nz) continue;
                    float dx = MathF.Max(0f, MathF.Abs(X0 + ix * Cell - c.X) - halfX), dz = MathF.Max(0f, MathF.Abs(Z0 + iz * Cell - c.Z) - halfZ);
                    float d = MathF.Sqrt(dx * dx + dz * dz);
                    if (d > edge) continue;
                    int cell = iz * Nx + ix;
                    h[cell] = height + (h[cell] - height) * Geo.SmoothStep(0f, MathF.Max(0.01f, edge), d);
                    if (d < 0.5f && surf != null) surf[cell] = type;
                }
        }

        /// <summary>Terrain for the physics and the coarser grid for drawing (the drawn land sits a little under the roads).</summary>
        public void Finalize(MapData map, float[] h1, float[] hr, byte[] surf, float[] key, float[] renderKey, float renderCell, string name, bool keepPaved = false)
        {
            map.Terrain = new HeightField(X0, Z0, Cell, Nx, Nz, h1, name) { Surface = surf, Grip = Surface.Grip, Friction = 0.75f };
            map.RenderCell = renderCell;
            map.RenderNx = (int)((Nx - 1) * Cell / renderCell) + 1; map.RenderNz = (int)((Nz - 1) * Cell / renderCell) + 1;
            map.RenderHeights = new float[map.RenderNx * map.RenderNz];
            map.RenderSurface = new byte[map.RenderNx * map.RenderNz];
            int reach = Math.Max(1, (int)MathF.Round(renderCell / Cell));
            for (int iz = 0; iz < map.RenderNz; iz++)
                for (int ix = 0; ix < map.RenderNx; ix++)
                {
                    int sx = Math.Min(Nx - 1, (int)MathF.Round(ix * renderCell / Cell)), sz = Math.Min(Nz - 1, (int)MathF.Round(iz * renderCell / Cell));
                    int c = sz * Nx + sx;
                    float lowest = hr[c]; bool nearRoad = false;
                    for (int dz = -reach; dz <= reach; dz++)
                        for (int dx = -reach; dx <= reach; dx++)
                        {
                            int qx = sx + dx, qz = sz + dz;
                            if (qx < 0 || qz < 0 || qx >= Nx || qz >= Nz) continue;
                            if (renderKey[qz * Nx + qx] <= 0.4f) { nearRoad = true; lowest = MathF.Min(lowest, hr[qz * Nx + qx]); }
                        }
                    map.RenderHeights[iz * map.RenderNx + ix] = nearRoad ? lowest - 0.18f : hr[c];
                    // (paved ground away from the roads - a car park, a city block - is drawn as what it is on maps that ask for it)
                    map.RenderSurface[iz * map.RenderNx + ix] = renderKey[c] <= 0f ? Surface.Gravel : !keepPaved && surf[c] <= Surface.Gravel && key[c] > 0f && surf[c] != Surface.Gravel ? Surface.Grass : surf[c];
                }
        }
    }

    /// <summary>Placing things on a finished map: what is free, how the ground runs under a footprint, where the roads are.</summary>
    public sealed class Placer
    {
        readonly MapBuilder _b;
        readonly float[] _h, _key;
        readonly List<float[]> _taken = new List<float[]>();
        readonly Dictionary<long, List<int>> _grid = new Dictionary<long, List<int>>();
        public Placer(MapBuilder b, float[] heights, float[] roadKey) { _b = b; _h = heights; _key = roadKey; }

        public float Ground(float x, float z) { return _b.Sample(_h, x, z); }
        public float RoadKey(float x, float z) { return _key[_b.Index(x, z)]; }

        static long Cell(float x, float z) { return ((long)MathF.Floor(x / 20f) << 32) ^ (uint)(int)MathF.Floor(z / 20f); }
        public void Take(float x, float z, float r)
        {
            _taken.Add(new[] { x, z, r });
            int idx = _taken.Count - 1;
            for (float gx = x - r - 20f; gx <= x + r + 20f; gx += 20f)
                for (float gz = z - r - 20f; gz <= z + r + 20f; gz += 20f)
                {
                    long k = Cell(gx, gz); List<int> l;
                    if (!_grid.TryGetValue(k, out l)) _grid[k] = l = new List<int>();
                    if (l.Count == 0 || l[l.Count - 1] != idx) l.Add(idx);
                }
        }
        public bool Free(float x, float z, float r)
        {
            List<int> l;
            if (!_grid.TryGetValue(Cell(x, z), out l)) return true;
            foreach (int i in l) { float[] t = _taken[i]; float dx = t[0] - x, dz = t[1] - z, rr = t[2] + r; if (dx * dx + dz * dz < rr * rr) return false; }
            return true;
        }
        /// <summary>Lowest and highest ground under a rotated rectangle.</summary>
        public float[] Span(float x, float z, float w, float d, float yaw)
        {
            float lo = float.MaxValue, hi = float.MinValue, c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    float lx = i * w * 0.5f, lz = j * d * 0.5f, g = Ground(x + lx * c + lz * s, z - lx * s + lz * c);
                    lo = MathF.Min(lo, g); hi = MathF.Max(hi, g);
                }
            return new[] { lo, hi };
        }
        /// <summary>No part of the rectangle is on (or within the margin of) a road.</summary>
        public bool ClearOfRoads(float x, float z, float w, float d, float yaw, float margin)
        {
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            for (float i = -1f; i <= 1.001f; i += 0.25f)
                for (float j = -1f; j <= 1.001f; j += 0.25f)
                {
                    float lx = i * w * 0.5f, lz = j * d * 0.5f;
                    if (RoadKey(x + lx * c + lz * s, z - lx * s + lz * c) < margin) return false;
                }
            return true;
        }
    }
}
