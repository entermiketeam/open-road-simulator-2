using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Gameplay
{
    /// <summary>What a race needs to know about a circuit: the centre line, banking, the pit lane.</summary>
    public sealed class TrackInfo
    {
        public string Id;
        /// <summary>Centre line, one point every <see cref="Step"/> metres, closed, driven in index order (turning left).</summary>
        public Vec3[] Center;
        /// <summary>Unit vector pointing to the outside of the track at each point.</summary>
        public Vec3[] Right;
        /// <summary>Banking angle (rad) and curvature (1/m) at each point.</summary>
        public float[] Bank, Curvature;
        public const float Step = 2f;
        public float Length, Width, Apron;
        /// <summary>Pit road: lateral position of its centre (negative = inside), half width, and where it runs (metres from the line, may be negative).</summary>
        public float PitU, PitHalf, PitFrom, PitTo, PitWallU;
        /// <summary>Pit boxes: distance from the line and lateral position of each.</summary>
        public readonly List<float[]> PitBoxes = new List<float[]>();
        public int DefaultLaps = 8;

        public int Count { get { return Center.Length; } }

        public float Wrap(float s) { s %= Length; return s < 0f ? s + Length : s; }

        /// <summary>Point on the track at distance <paramref name="s"/> from the line, <paramref name="u"/> metres to the outside of the centre.</summary>
        public Vec3 At(float s, float u, out Vec3 tangent, out Vec3 right)
        {
            s = Wrap(s);
            float f = s / Step; int i = (int)f % Count, j = (i + 1) % Count; float t = f - (int)f;
            Vec3 c = Center[i] + (Center[j] - Center[i]) * t;
            right = (Right[i] + (Right[j] - Right[i]) * t).Normalized;
            tangent = (Center[j] - Center[i]).Normalized;
            return c + right * u;
        }

        /// <summary>Nearest centre-line position to <paramref name="p"/>, searching around the previous one.</summary>
        public void Locate(Vec3 p, ref int hint, out float s, out float u)
        {
            int n = Count, best = hint; float bd = float.MaxValue;
            int span = hint < 0 ? n / 2 + 1 : 14;
            if (hint < 0) hint = 0;
            for (int k = -span; k <= span; k++)
            {
                int i = ((hint + k) % n + n) % n;
                float d = Geo.DistXZ(Center[i], p);
                if (d < bd) { bd = d; best = i; }
            }
            hint = best;
            int j = (best + 1) % n, h = (best - 1 + n) % n;
            Vec3 a = Center[best], dir = Center[j] - Center[h]; dir = new Vec3(dir.X, 0f, dir.Z).Normalized;
            Vec3 d0 = p - a;
            float along = d0.X * dir.X + d0.Z * dir.Z;
            s = Wrap(best * Step + along);
            u = d0.X * Right[best].X + d0.Z * Right[best].Z;
        }

        /// <summary>Fastest speed a car with the given grip can hold at point <paramref name="i"/>, <paramref name="u"/> metres off the centre line.</summary>
        public float CornerSpeed(int i, float u, float grip)
        {
            float k = Curvature[i];
            if (k < 1e-4f) return 150f;
            float r = 1f / k + u, th = Bank[i];
            float sin = MathF.Sin(th), cos = MathF.Cos(th);
            float den = cos - grip * sin;
            if (den <= 0.05f) return 150f;
            return MathF.Sqrt(9.81f * r * (sin + grip * cos) / den);
        }

        public string ToJson()
        {
            StringBuilder sb = new StringBuilder();
            Func<float, string> n = v => v.ToString("0.###", CultureInfo.InvariantCulture);
            sb.Append("{\"id\":\"").Append(Id).Append("\",\"length\":").Append(n(Length)).Append(",\"width\":").Append(n(Width)).Append(",\"apron\":").Append(n(Apron))
              .Append(",\"pitU\":").Append(n(PitU)).Append(",\"pitHalf\":").Append(n(PitHalf)).Append(",\"pitFrom\":").Append(n(PitFrom)).Append(",\"pitTo\":").Append(n(PitTo)).Append(",\"pitWallU\":").Append(n(PitWallU))
              .Append(",\"boxes\":[");
            for (int i = 0; i < PitBoxes.Count; i++) sb.Append(i > 0 ? "," : "").Append('[').Append(n(PitBoxes[i][0])).Append(',').Append(n(PitBoxes[i][1])).Append(']');
            return sb.Append("]}").ToString();
        }
    }

    /// <summary>Builds oval speedways: banked turns, apron, pit lane, walls, grandstands.</summary>
    public static class OvalTrack
    {
        sealed class Shape
        {
            public string Id;
            public float Straight, Radius, Transition, Width, Apron, BankTurn, BankStraight;
            public int Laps;
            public int Stands;
        }

        static readonly Dictionary<string, MapData> Cache = new Dictionary<string, MapData>();
        public static readonly string[] Ids = { "speedway", "bowl" };

        public static MapData Get(string id)
        {
            lock (Cache)
            {
                MapData m;
                if (Cache.TryGetValue(id, out m)) return m;
                Shape s = id == "bowl"
                    ? new Shape { Id = "bowl", Straight = 190f, Radius = 78f, Transition = 46f, Width = 15f, Apron = 6f, BankTurn = 26f, BankStraight = 8f, Laps = 12, Stands = 2 }
                    : new Shape { Id = "speedway", Straight = 560f, Radius = 205f, Transition = 130f, Width = 18f, Apron = 7f, BankTurn = 21f, BankStraight = 5f, Laps = 6, Stands = 4 };
                m = Build(s);
                Cache[id] = m;
                return m;
            }
        }

        /// <summary>
        /// Height of the banking <paramref name="x"/> metres up from its foot. The first two metres ease from the flat
        /// apron into the full slope, as on a real oval: a sharp crease there would catch the floor of a low car.
        /// </summary>
        public static float BankHeight(float x, float tan)
        {
            const float ease = 2f;
            return x < ease ? tan * x * x / (2f * ease) : tan * (x - ease * 0.5f);
        }

        static MapData Build(Shape sh)
        {
            // ---- centre line from its curvature: straight, easing into the turn, constant arc, easing out ----
            float kMax = 1f / sh.Radius, arc = MathF.PI * sh.Radius - sh.Transition;
            float[] pieceLen = { sh.Straight * 0.5f, sh.Transition, arc, sh.Transition, sh.Straight, sh.Transition, arc, sh.Transition, sh.Straight * 0.5f };
            int[] pieceKind = { 0, 1, 2, 3, 0, 1, 2, 3, 0 }; // 0 straight, 1 ramp up, 2 arc, 3 ramp down
            float total = 0f; foreach (float l in pieceLen) total += l;
            int count = (int)MathF.Round(total / TrackInfo.Step);
            float step = total / count;
            const int sub = 8;
            Vec3[] c = new Vec3[count]; float[] curv = new float[count];
            double x = 0, z = 0, yaw = MathF.PI / 2; // start heading +x, turning left
            float sAt = 0f;
            Func<float, float> kappa = s =>
            {
                float at = s;
                for (int p = 0; p < pieceLen.Length; p++)
                {
                    if (at <= pieceLen[p] || p == pieceLen.Length - 1)
                    {
                        float t = Math.Clamp(at / pieceLen[p], 0f, 1f);
                        float e = t * t * (3f - 2f * t);
                        return pieceKind[p] == 0 ? 0f : pieceKind[p] == 2 ? kMax : pieceKind[p] == 1 ? kMax * e : kMax * (1f - e);
                    }
                    at -= pieceLen[p];
                }
                return 0f;
            };
            for (int i = 0; i < count; i++)
            {
                c[i] = new Vec3((float)x, 0f, (float)z); curv[i] = kappa(sAt);
                for (int k = 0; k < sub; k++)
                {
                    float ds = step / sub;
                    yaw -= kappa(sAt + ds * 0.5f) * ds;
                    x += Math.Sin(yaw) * ds; z += Math.Cos(yaw) * ds;
                    sAt += ds;
                }
            }
            // close the loop exactly and centre it
            Vec3 gapV = new Vec3((float)x, 0f, (float)z) - c[0];
            Vec3 mean = Vec3.Zero;
            for (int i = 0; i < count; i++) { c[i] = c[i] - gapV * (i / (float)count); mean = mean + c[i] * (1f / count); }
            for (int i = 0; i < count; i++) c[i] = c[i] - mean;

            TrackInfo tr = new TrackInfo { Id = sh.Id, Center = c, Right = new Vec3[count], Bank = new float[count], Curvature = curv, Length = count * TrackInfo.Step, Width = sh.Width, Apron = sh.Apron, DefaultLaps = sh.Laps };
            // TrackInfo.Step is nominal; the real spacing differs by a fraction of a millimetre per metre
            for (int i = 0; i < count; i++)
            {
                Vec3 d = c[(i + 1) % count] - c[(i - 1 + count) % count]; d = new Vec3(d.X, 0f, d.Z).Normalized;
                tr.Right[i] = new Vec3(d.Z, 0f, -d.X);
                tr.Bank[i] = (sh.BankStraight + (sh.BankTurn - sh.BankStraight) * (curv[i] / kMax)) * MathF.PI / 180f;
            }
            float half = sh.Width * 0.5f;
            // pit road inside the front straight
            tr.PitWallU = -half - sh.Apron - 2f;
            tr.PitHalf = 6.5f;
            tr.PitU = tr.PitWallU - 1.5f - tr.PitHalf;
            tr.PitFrom = -sh.Straight * 0.5f + 25f; tr.PitTo = sh.Straight * 0.5f - 25f;

            // ---- terrain ----
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (Vec3 p in c) { minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X); minZ = MathF.Min(minZ, p.Z); maxZ = MathF.Max(maxZ, p.Z); }
            const float margin = 110f, cell = 1f;
            float x0 = MathF.Floor(minX - margin), z0 = MathF.Floor(minZ - margin);
            int nx = (int)((maxX - minX + 2 * margin) / cell) + 2, nz = (int)((maxZ - minZ + 2 * margin) / cell) + 2;
            float[] h = new float[nx * nz]; byte[] surf = new byte[nx * nz];
            float[] best = new float[nx * nz];
            const float infield = -0.5f;
            // rough inside / outside from a coarse outline
            List<Vec3> outline = new List<Vec3>();
            for (int i = 0; i < count; i += 8) outline.Add(c[i]);
            for (int iz = 0; iz < nz; iz++)
                for (int ix = 0; ix < nx; ix++)
                {
                    float px = x0 + ix * cell, pz = z0 + iz * cell; bool inside = false;
                    for (int a = 0, b = outline.Count - 1; a < outline.Count; b = a++)
                        if ((outline[a].Z > pz) != (outline[b].Z > pz) && px < (outline[b].X - outline[a].X) * (pz - outline[a].Z) / (outline[b].Z - outline[a].Z) + outline[a].X) inside = !inside;
                    int cellI = iz * nx + ix;
                    h[cellI] = inside ? infield : 0f; surf[cellI] = Surface.Grass; best[cellI] = float.MaxValue;
                }
            float reach = half + 62f;
            float straightHalf = sh.Straight * 0.5f;
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                Vec3 a = c[i], b = c[j];
                int ix0 = Math.Max(0, (int)((MathF.Min(a.X, b.X) - reach - x0) / cell)), ix1 = Math.Min(nx - 1, (int)((MathF.Max(a.X, b.X) + reach - x0) / cell) + 1);
                int iz0 = Math.Max(0, (int)((MathF.Min(a.Z, b.Z) - reach - z0) / cell)), iz1 = Math.Min(nz - 1, (int)((MathF.Max(a.Z, b.Z) + reach - z0) / cell) + 1);
                float dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
                for (int iz = iz0; iz <= iz1; iz++)
                    for (int ix = ix0; ix <= ix1; ix++)
                    {
                        float px = x0 + ix * cell, pz = z0 + iz * cell;
                        float t = Math.Clamp(((px - a.X) * dx + (pz - a.Z) * dz) / l2, 0f, 1f);
                        float qx = a.X + dx * t - px, qz = a.Z + dz * t - pz, d = MathF.Sqrt(qx * qx + qz * qz);
                        int cellI = iz * nx + ix;
                        if (d >= best[cellI] || d > reach) continue;
                        best[cellI] = d;
                        Vec3 right = tr.Right[i] + (tr.Right[j] - tr.Right[i]) * t;
                        float u = -(qx * right.X + qz * right.Z);
                        float bank = tr.Bank[i] + (tr.Bank[j] - tr.Bank[i]) * t, tan = MathF.Tan(bank);
                        float s = (i + t) * TrackInfo.Step; if (s > tr.Length * 0.5f) s -= tr.Length; // distance from the line, signed
                        // the banking runs on at full slope under the outer wall, which stands on it as on a real oval:
                        // levelling off at the edge of the racing surface made a lip that launched a car sliding up the
                        // banking into the air before it even reached the wall
                        const float underWall = 1.6f;
                        float topH = BankHeight(sh.Width + underWall, tan);
                        float y; byte sf;
                        if (u >= -half && u <= half + 3f) { y = BankHeight(MathF.Min(u, half + underWall) + half, tan); sf = u > half ? Surface.Concrete : Surface.Asphalt; }
                        else if (u > half)
                        {
                            // behind the wall: level ground for the stands, then down to the surroundings
                            y = topH * (1f - Geo.SmoothStep(34f, 60f, u - half)); sf = u - half < 30f ? Surface.Concrete : Surface.Grass;
                        }
                        else if (u >= -half - sh.Apron) { y = infield * (-half - u) / sh.Apron; sf = Surface.Concrete; }
                        else
                        {
                            y = infield; sf = Surface.Grass;
                            // pit road and the paved run-in / run-out
                            bool alongPit = MathF.Abs(s) < straightHalf + 40f && MathF.Abs(s) <= straightHalf + 40f;
                            if (alongPit && u > tr.PitU - tr.PitHalf - 9f)
                            {
                                bool besideBoxes = s > tr.PitFrom && s < tr.PitTo;
                                if (u <= tr.PitWallU - 1.5f) sf = u >= tr.PitU - tr.PitHalf ? Surface.Asphalt : (besideBoxes ? Surface.Concrete : Surface.Grass);
                                else sf = besideBoxes ? Surface.Grass : Surface.Asphalt; // the gap before and after the pit wall is paved
                            }
                        }
                        h[cellI] = y; surf[cellI] = sf;
                    }
            }

            MapData map = new MapData { Id = sh.Id, Track = tr, Sky = "day" };
            map.Terrain = new HeightField(x0, z0, cell, nx, nz, h, sh.Id) { Surface = surf, Grip = Surface.Grip, Friction = 0.8f };
            const float rc = 2f;
            map.RenderCell = rc; map.RenderNx = (int)((nx - 1) * cell / rc) + 1; map.RenderNz = (int)((nz - 1) * cell / rc) + 1;
            map.RenderHeights = new float[map.RenderNx * map.RenderNz]; map.RenderSurface = new byte[map.RenderNx * map.RenderNz];
            for (int iz = 0; iz < map.RenderNz; iz++)
                for (int ix = 0; ix < map.RenderNx; ix++)
                {
                    int ci = Math.Min(nz - 1, (int)(iz * rc / cell)) * nx + Math.Min(nx - 1, (int)(ix * rc / cell));
                    map.RenderHeights[iz * map.RenderNx + ix] = h[ci]; map.RenderSurface[iz * map.RenderNx + ix] = surf[ci];
                }
            // for the renderer: the racing surface as a road with banking
            MapRoad road = new MapRoad { Id = "track", Type = "oval", Width = sh.Width, SpeedLimit = 100f, SurfaceType = Surface.Asphalt, Traffic = false, Pts = new Vec3[count + 1], Flags = new byte[count + 1], Natural = new float[count + 1], Banking = new float[count + 1] };
            for (int i = 0; i <= count; i++) { road.Pts[i] = c[i % count]; road.Banking[i] = tr.Bank[i % count]; }
            map.Roads.Add(road);

            // ---- walls, stands, pits ----
            Func<float, float, float> ground = (px, pz) => map.Terrain.Height(px, pz);
            Action<string, float, float, float, float, float, float, float[], float[], bool, int> prop = (kind, s, u, w, hh, d, yawOff, col, col2, solid, variant) =>
            {
                Vec3 tan, right; Vec3 p = tr.At(s, u, out tan, out right);
                map.Props.Add(new MapProp { Kind = kind, X = p.X, Y = ground(p.X, p.Z) - (solid ? 0.3f : 0f), Z = p.Z, W = w, H = hh + (solid ? 0.3f : 0f), D = d, Yaw = MathF.Atan2(tan.X, tan.Z) + yawOff, Color = col, Color2 = col2, Solid = solid, Variant = variant });
            };
            float[] white = { 0.9f, 0.9f, 0.88f }, grey = { 0.6f, 0.61f, 0.63f }, red = { 0.75f, 0.12f, 0.1f }, blue = { 0.15f, 0.3f, 0.6f }, yellow = { 0.95f, 0.8f, 0.1f };
            const float seg = 6f;
            for (float s = 0f; s < tr.Length - 0.1f; s += seg)
            {
                // outer wall the whole way round; the wall's own index decides the stripe colour
                prop("barrier", s + seg * 0.5f, half + 0.75f, 0.5f, 1.15f, seg + 0.25f, 0f, white, ((int)(s / seg) % 6 < 3) ? red : white, true, 1);
                {
                    // The outer wall stands square to the racing surface, leaning in by the banking angle. A vertical
                    // wall on a banked turn is a ramp for a car leaning in with the banking: its push has a component
                    // along the car's own up axis that lifted it off the track and rolled it over the wall.
                    MapProp wall = map.Props[map.Props.Count - 1];
                    Vec3 tan, right; Vec3 wp = tr.At(s + seg * 0.5f, half + 0.75f, out tan, out right);
                    float bank = tr.Bank[(int)((s + seg * 0.5f) / TrackInfo.Step) % tr.Count];
                    float cy = MathF.Cos(wall.Yaw), sy = MathF.Sin(wall.Yaw);
                    Vec3 axisX = new Vec3(cy, 0f, -sy);
                    // square to the banked surface means the top tips in over the track (as real catch fences do);
                    // a wall leaning out would be a ramp the car drives up
                    float lean = Vec3.Dot(axisX, right) >= 0f ? -bank : bank;
                    wall.Roll = lean;
                    // the catch fence on top (drawn with the wall, on its centre line): solid, so a car thrown up the wall
                    // is caught instead of rolling over the top. Its collider is as thick as the wall and set back so that
                    // its face is where the mesh is drawn.
                    float cr = MathF.Cos(lean), sr = MathF.Sin(lean);
                    Vec3 upW = new Vec3(0f, cr, 0f) + axisX * sr, outW = axisX * cr - new Vec3(0f, sr, 0f);
                    float outSign = Vec3.Dot(axisX, right) >= 0f ? 1f : -1f;
                    Vec3 basePt = new Vec3(wall.X, wall.Y, wall.Z) + upW * (wall.H - 0.05f) + outW * (0.22f * outSign);
                    map.Props.Add(new MapProp { Kind = "catch_fence", X = basePt.X, Y = basePt.Y, Z = basePt.Z, W = 0.5f, H = 3.25f, D = seg + 0.25f,
                        Yaw = wall.Yaw, Roll = lean, Color = grey, Color2 = grey, Solid = true });
                }
                // inside wall along the back straight and the turns
                float ss = s > tr.Length * 0.5f ? s - tr.Length : s;
                if (MathF.Abs(ss) > straightHalf + 55f) prop("barrier", s + seg * 0.5f, -half - sh.Apron - 14f, 0.5f, 1.0f, seg + 0.25f, 0f, white, white, true, 0);
            }
            for (float s = tr.PitFrom; s < tr.PitTo - 0.1f; s += seg) prop("barrier", s + seg * 0.5f, tr.PitWallU, 0.4f, 0.95f, seg + 0.1f, 0f, white, blue, true, 2);
            // pit boxes, crew walls and the garages behind them
            int boxes = 12; float boxLen = MathF.Min(12f, (tr.PitTo - tr.PitFrom - 30f) / boxes);
            for (int k = 0; k < boxes; k++)
            {
                float s = tr.PitFrom + 15f + boxLen * (k + 0.5f);
                tr.PitBoxes.Add(new[] { s, tr.PitU - tr.PitHalf * 0.5f });
                prop("pitbox", s, tr.PitU - tr.PitHalf * 0.5f, tr.PitHalf, 0.02f, boxLen - 1f, 0f, k % 2 == 0 ? yellow : white, grey, false, k);
            }
            float garageLen = MathF.Min(140f, tr.PitTo - tr.PitFrom - 40f);
            prop("garage", 0f, tr.PitU - tr.PitHalf - 16f, 12f, 5.5f, garageLen, 0f, new[] { 0.82f, 0.83f, 0.85f }, red, true, 0);
            prop("pylon", 30f, tr.PitU - tr.PitHalf - 38f, 3f, 24f, 3f, 0f, new[] { 0.15f, 0.15f, 0.17f }, yellow, true, 0);
            // start / finish gantry posts
            prop("post", 0f, half + 2.2f, 0.6f, 9f, 0.6f, 0f, grey, grey, true, 0);
            prop("flagstand", 0f, half + 2.2f, 4f, 2.4f, 3f, 0f, white, red, false, 0);
            // grandstands
            float standLen = sh.Stands >= 4 ? 110f : 70f;
            float[][] seats = { new[] { 0.2f, 0.35f, 0.7f }, new[] { 0.75f, 0.15f, 0.15f }, new[] { 0.9f, 0.75f, 0.15f }, new[] { 0.2f, 0.55f, 0.3f } };
            int placed = 0;
            for (float s = -sh.Straight * 0.5f + standLen * 0.5f + 10f; s < sh.Straight * 0.5f - standLen * 0.5f; s += standLen + 8f)
                prop("grandstand", s, half + 8f + 13f, 26f, 17f, standLen, 0f, new[] { 0.75f, 0.76f, 0.78f }, seats[placed++ % 4], true, placed);
            float back = tr.Length * 0.5f;
            for (int k = 0; k < Math.Max(1, sh.Stands - 2); k++)
                prop("grandstand", back + (k - (Math.Max(1, sh.Stands - 2) - 1) * 0.5f) * (standLen + 12f), half + 8f + 10f, 20f, 12f, standLen * 0.8f, 0f, new[] { 0.75f, 0.76f, 0.78f }, seats[(placed++ + 1) % 4], true, placed);
            // floodlight masts
            for (float s = 40f; s < tr.Length; s += tr.Length / (sh.Stands >= 4 ? 16f : 8f))
                prop("mast", s, half + 6f, 0.7f, 28f, 0.7f, 0f, grey, white, true, 0);
            foreach (MapProp p in map.Props) if (p.Kind == "mast" || p.Kind == "post") p.Round = true;

            // the player's grid slot is decided by the race; a sensible default for free practice
            Vec3 t0, r0; Vec3 sp = tr.At(-12f, -3f, out t0, out r0);
            map.Spawn = new Vec3(sp.X, ground(sp.X, sp.Z), sp.Z); map.SpawnYaw = MathF.Atan2(t0.X, t0.Z);
            return map;
        }
    }
}
