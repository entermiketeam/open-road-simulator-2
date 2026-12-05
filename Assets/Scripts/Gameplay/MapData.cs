using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Gameplay
{
    /// <summary>Surface types of the terrain grid. The index is also what the renderer colours by.</summary>
    public static class Surface
    {
        public const byte Asphalt = 0, Cobble = 1, Gravel = 2, Grass = 3, Sand = 4, Rock = 5, Concrete = 6, Seabed = 7, Paint = 8, Snow = 9, SnowRoad = 10, Ice = 11;
        /// <summary>Grip factor per surface (1 = dry asphalt). Winter: deep snow off the road, snow packed hard by traffic, ice.</summary>
        public static readonly float[] Grip = { 1f, 0.92f, 0.72f, 0.6f, 0.5f, 0.75f, 0.97f, 0.45f, 0.98f, 0.3f, 0.42f, 0.15f };
    }

    /// <summary>
    /// Something standing on the map: a house, a wall, a tree, a grandstand. The renderer draws it by
    /// <see cref="Kind"/>; when <see cref="Solid"/> it is also an obstacle (a box, or a cylinder when round).
    /// </summary>
    public sealed class MapProp
    {
        public string Kind;
        /// <summary>Centre of the base.</summary>
        public float X, Y, Z;
        /// <summary>Width (local x), height, depth (local z). For round props W is the diameter.</summary>
        public float W, H, D;
        public float Yaw;
        /// <summary>Lean about the prop's own z axis (radians, towards +x at the top): the outer wall of a banked turn stands square to the track.</summary>
        public float Roll;
        /// <summary>Tilt about the prop's own x axis (radians, the +z end up): a ramp.</summary>
        public float Pitch;
        /// <summary>Its top face is a surface tyres drive on (a car-park floor, a ramp, an elevated road).</summary>
        public bool Drivable;
        public float[] Color = { 0.8f, 0.8f, 0.8f }, Color2 = { 0.6f, 0.3f, 0.2f };
        public int Variant;
        public bool Solid = true, Round;
    }

    /// <summary>A road: a centre line sampled every couple of metres, with its width and what it is made of.</summary>
    public sealed class MapRoad
    {
        public string Id, Type;
        public float Width, SpeedLimit;
        public byte SurfaceType;
        public Vec3[] Pts;
        /// <summary>Per sample: 0 = on the ground, 1 = bridge, 2 = tunnel.</summary>
        public byte[] Flags;
        /// <summary>Per sample: height of the untouched terrain (what is above a tunnel, below a bridge).</summary>
        public float[] Natural;
        /// <summary>Junction at each end (-1 = dead end) and whether traffic uses the road.</summary>
        public int NodeA = -1, NodeB = -1;
        public bool Traffic = true;
        public float[] Banking;
    }

    /// <summary>A finished map: terrain, roads, objects, where the player starts. Built once and shared; it holds no simulation state.</summary>
    public sealed class MapData
    {
        public string Id;
        public HeightField Terrain;
        public float WaterLevel = float.NegativeInfinity;
        public readonly List<MapRoad> Roads = new List<MapRoad>();
        public readonly List<MapProp> Props = new List<MapProp>();
        public readonly List<Vec3> Junctions = new List<Vec3>();
        public Vec3 Spawn;
        public float SpawnYaw;
        /// <summary>Coarser copy of the terrain for drawing: bridges and tunnels are left out, so the land under and over them shows.</summary>
        public float[] RenderHeights;
        public byte[] RenderSurface;
        public int RenderNx, RenderNz;
        public float RenderCell;
        public TrackInfo Track;
        public string Sky = "day";
        /// <summary>Traffic keeps to the left (Japan).</summary>
        public bool LeftHandTraffic;
        /// <summary>Which country the map is in: decides what the walking driver wears ("it", "jp", "nascar" ...).</summary>
        public string Region = "it";

        /// <summary>The same map at another time of day: shares everything built, only the sky differs.</summary>
        public MapData WithSky(string id, string sky)
        {
            MapData m = (MapData)MemberwiseClone();
            m.Id = id; m.Sky = sky; m._json = null; m._bytes = null;
            return m;
        }

        /// <summary>Fresh obstacles for one world (colliders keep per-world impulse counters).</summary>
        public void AddColliders(World w)
        {
            HeightField hf = Terrain.Share();
            w.Colliders.Add(hf);
            w.Ground = hf;
            List<Deck> decks = new List<Deck>();
            w.WaterLevel = WaterLevel;
            foreach (MapProp p in Props)
            {
                if (!p.Solid) continue;
                if (p.Round) w.Colliders.Add(new CylinderCollider(new Vec3(p.X, p.Y, p.Z), p.W * 0.5f, p.H, p.Kind) { Friction = 0.5f });
                else
                {
                    BoxCollider bc = new BoxCollider(new Vec3(p.X, p.Y + p.H * 0.5f, p.Z), new Vec3(p.W * 0.5f, p.H * 0.5f, p.D * 0.5f), p.Yaw, p.Kind) { Friction = p.Drivable ? 0.8f : 0.45f };
                    if (p.Pitch != 0f)
                    {
                        // a ramp: the +z end tilted up, the box rising from its base along its own up axis
                        float cp = MathF.Cos(p.Pitch), sp = MathF.Sin(p.Pitch);
                        Vec3 az = bc.AxisZ, ay = bc.AxisY;
                        bc.AxisZ = az * cp + ay * sp; bc.AxisY = ay * cp - az * sp;
                        bc.Center = new Vec3(p.X, p.Y, p.Z) + bc.AxisY * (p.H * 0.5f);
                    }
                    if (p.Drivable)
                        decks.Add(new Deck { Top = bc.Center + bc.AxisY * (p.H * 0.5f), AxisX = bc.AxisX, AxisY = bc.AxisY, AxisZ = bc.AxisZ, HalfX = p.W * 0.5f, HalfZ = p.D * 0.5f, Grip = 0.98f });
                    if (p.Roll != 0f)
                    {
                        // leaning: the up axis tips towards +x, and the box rises from its base along it
                        float cr = MathF.Cos(p.Roll), sr = MathF.Sin(p.Roll);
                        Vec3 ax = bc.AxisX, ay = bc.AxisY;
                        bc.AxisX = ax * cr - ay * sr; bc.AxisY = ay * cr + ax * sr;
                        bc.Center = new Vec3(p.X, p.Y, p.Z) + bc.AxisY * (p.H * 0.5f);
                    }
                    w.Colliders.Add(bc);
                }
            }
            // floors above the ground: the tyres find the level they are on
            if (decks.Count > 0) w.Ground = new LayeredGround(hf, decks);
            w.InvalidateColliders();
        }

        static string N(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        static string C(float[] c) { return "[" + c[0].ToString("0.###", CultureInfo.InvariantCulture) + "," + c[1].ToString("0.###", CultureInfo.InvariantCulture) + "," + c[2].ToString("0.###", CultureInfo.InvariantCulture) + "]"; }

        string _json;
        /// <summary>Everything the renderer needs except the height grid (that goes as binary).</summary>
        public string ToJson()
        {
            if (_json != null) return _json;
            StringBuilder sb = new StringBuilder(1 << 18);
            sb.Append("{\"id\":\"").Append(Id).Append("\",\"water\":").Append(float.IsNegativeInfinity(WaterLevel) ? "null" : N(WaterLevel))
              .Append(",\"sky\":\"").Append(Sky).Append("\",\"region\":\"").Append(Region).Append("\",\"left\":").Append(LeftHandTraffic ? "true" : "false")
              .Append(",\"grid\":{\"x0\":").Append(N(Terrain.X0)).Append(",\"z0\":").Append(N(Terrain.Z0)).Append(",\"cell\":").Append(N(RenderCell))
              .Append(",\"nx\":").Append(RenderNx).Append(",\"nz\":").Append(RenderNz).Append("}")
              .Append(",\"spawn\":[").Append(N(Spawn.X)).Append(',').Append(N(Spawn.Y)).Append(',').Append(N(Spawn.Z)).Append(',').Append(SpawnYaw.ToString("0.###", CultureInfo.InvariantCulture)).Append("],\"roads\":[");
            for (int r = 0; r < Roads.Count; r++)
            {
                MapRoad road = Roads[r];
                if (r > 0) sb.Append(',');
                sb.Append("{\"id\":\"").Append(road.Id).Append("\",\"type\":\"").Append(road.Type).Append("\",\"w\":").Append(N(road.Width))
                  .Append(",\"a\":").Append(road.NodeA).Append(",\"b\":").Append(road.NodeB).Append(",\"lim\":").Append(N(road.SpeedLimit)).Append(",\"p\":[");
                for (int i = 0; i < road.Pts.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(N(road.Pts[i].X)).Append(',').Append(N(road.Pts[i].Y)).Append(',').Append(N(road.Pts[i].Z));
                }
                sb.Append("],\"f\":[");
                for (int i = 0; i < road.Flags.Length; i++) sb.Append(i > 0 ? "," : "").Append(road.Flags[i]);
                sb.Append("],\"n\":[");
                for (int i = 0; i < road.Natural.Length; i++) sb.Append(i > 0 ? "," : "").Append(N(road.Natural[i]));
                // the surface the tyres really roll on, across the road at -1, -1/2, 0, 1/2, 1 of the half width:
                // the renderer draws exactly this, so the road you see is the road you drive on
                sb.Append("],\"hs\":[");
                int last = road.Pts.Length - 1;
                for (int i = 0; i <= last; i++)
                {
                    Vec3 d = road.Pts[Math.Min(last, i + 1)] - road.Pts[Math.Max(0, i - 1)];
                    d = new Vec3(d.X, 0f, d.Z).Normalized;
                    Vec3 rt = new Vec3(d.Z, 0f, -d.X);
                    for (int k = -2; k <= 2; k++)
                    {
                        Vec3 q = road.Pts[i] + rt * (road.Width * 0.5f * 0.995f * k / 2f);
                        sb.Append(i > 0 || k > -2 ? "," : "").Append(Terrain.Height(q.X, q.Z).ToString("0.###", CultureInfo.InvariantCulture));
                    }
                }
                sb.Append("]");
                if (road.Banking != null)
                {
                    sb.Append(",\"bank\":[");
                    for (int i = 0; i < road.Banking.Length; i++) sb.Append(i > 0 ? "," : "").Append(road.Banking[i].ToString("0.####", CultureInfo.InvariantCulture));
                    sb.Append("]");
                }
                sb.Append('}');
            }
            sb.Append("],\"junctions\":[");
            for (int i = 0; i < Junctions.Count; i++) sb.Append(i > 0 ? "," : "").Append(N(Junctions[i].X)).Append(',').Append(N(Junctions[i].Y)).Append(',').Append(N(Junctions[i].Z));
            sb.Append("],\"props\":[");
            for (int i = 0; i < Props.Count; i++)
            {
                MapProp p = Props[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"k\":\"").Append(p.Kind).Append("\",\"x\":").Append(N(p.X)).Append(",\"y\":").Append(N(p.Y)).Append(",\"z\":").Append(N(p.Z))
                  .Append(",\"w\":").Append(N(p.W)).Append(",\"h\":").Append(N(p.H)).Append(",\"d\":").Append(N(p.D)).Append(",\"yaw\":").Append(p.Yaw.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(p.Roll != 0f ? ",\"roll\":" + p.Roll.ToString("0.####", CultureInfo.InvariantCulture) : "")
                  .Append(p.Pitch != 0f ? ",\"pitch\":" + p.Pitch.ToString("0.####", CultureInfo.InvariantCulture) : "")
                  .Append(",\"c\":").Append(C(p.Color)).Append(",\"c2\":").Append(C(p.Color2)).Append(",\"v\":").Append(p.Variant).Append('}');
            }
            sb.Append("]");
            if (Track != null) sb.Append(",\"track\":").Append(Track.ToJson());
            sb.Append('}');
            return _json = sb.ToString();
        }

        byte[] _bytes;
        /// <summary>Render grid: heights as little-endian int16 centimetres, then one surface byte per point.</summary>
        public byte[] TerrainBytes()
        {
            if (_bytes != null) return _bytes;
            int n = RenderNx * RenderNz;
            byte[] o = new byte[n * 3];
            for (int i = 0; i < n; i++)
            {
                int cm = (int)MathF.Round(Math.Clamp(RenderHeights[i], -300f, 300f) * 100f);
                o[i * 2] = (byte)(cm & 0xff); o[i * 2 + 1] = (byte)((cm >> 8) & 0xff);
                o[n * 2 + i] = RenderSurface[i];
            }
            return _bytes = o;
        }
    }

    /// <summary>Small deterministic random generator, so a map is the same every time it is built.</summary>
    public sealed class Rng
    {
        uint _s;
        public Rng(uint seed) { _s = seed == 0 ? 1u : seed; }
        public float Next() { _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5; return (_s & 0xffffff) / 16777216f; }
        public float Range(float a, float b) { return a + (b - a) * Next(); }
        public int Int(int n) { return Math.Min(n - 1, (int)(Next() * n)); }
    }

    /// <summary>Curves and noise used by the map builders.</summary>
    public static class Geo
    {
        public static float SmoothStep(float a, float b, float x)
        {
            float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        static float Hash(int x, int z)
        {
            uint h = (uint)(x * 374761393) ^ (uint)(z * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xffffff) / 16777216f;
        }

        /// <summary>Smooth value noise, 0..1.</summary>
        public static float Noise(float x, float z)
        {
            int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
            float tx = x - ix, tz = z - iz;
            tx = tx * tx * (3f - 2f * tx); tz = tz * tz * (3f - 2f * tz);
            float a = Hash(ix, iz), b = Hash(ix + 1, iz), c = Hash(ix, iz + 1), d = Hash(ix + 1, iz + 1);
            return (a + (b - a) * tx) * (1f - tz) + (c + (d - c) * tx) * tz;
        }

        /// <summary>Several octaves of noise, roughly -1..1.</summary>
        public static float Fbm(float x, float z, int octaves)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < octaves; o++) { sum += (Noise(x, z) * 2f - 1f) * amp; norm += amp; x *= 2.03f; z *= 2.03f; amp *= 0.5f; }
            return sum / norm;
        }

        /// <summary>Catmull-Rom spline through the points, sampled about every <paramref name="step"/> metres (x/z plane).</summary>
        public static List<Vec3> Spline(IList<Vec3> p, float step, bool closed)
        {
            List<Vec3> o = new List<Vec3>();
            int n = p.Count, segs = closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                Vec3 p0 = p[closed ? (i - 1 + n) % n : Math.Max(0, i - 1)], p1 = p[i], p2 = p[(i + 1) % n], p3 = p[closed ? (i + 2) % n : Math.Min(n - 1, i + 2)];
                int k = Math.Max(1, (int)MathF.Ceiling((p2 - p1).Length / step));
                for (int j = 0; j < k; j++)
                {
                    float t = j / (float)k, t2 = t * t, t3 = t2 * t;
                    o.Add((p1 * 2f + (p2 - p0) * t + (p0 * 2f - p1 * 5f + p2 * 4f - p3) * t2 + (p1 * 3f - p0 - p2 * 3f + p3) * t3) * 0.5f);
                }
            }
            if (!closed) o.Add(p[n - 1]);
            return o;
        }

        /// <summary>Re-samples a line so its points are evenly spaced.</summary>
        public static List<Vec3> Resample(IList<Vec3> p, float step, bool closed)
        {
            List<Vec3> o = new List<Vec3> { p[0] };
            float carry = 0f;
            int n = p.Count, segs = closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                Vec3 a = p[i], b = p[(i + 1) % n];
                float len = (b - a).Length, at = step - carry;
                while (at <= len) { o.Add(a + (b - a) * (at / len)); at += step; }
                carry = len - (at - step);
            }
            if (!closed && (o[o.Count - 1] - p[n - 1]).Length > step * 0.3f) o.Add(p[n - 1]); else if (!closed) o[o.Count - 1] = p[n - 1];
            return o;
        }

        public static float DistXZ(Vec3 a, Vec3 b) { float dx = a.X - b.X, dz = a.Z - b.Z; return MathF.Sqrt(dx * dx + dz * dz); }
    }
}
