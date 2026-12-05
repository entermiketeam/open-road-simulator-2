using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>
    /// The driver on foot. A standing capsule moved by the player's input and gravity, kept out of the same static
    /// colliders the cars hit (terrain, walls, houses, poles, the track barriers) and out of every car. A car that
    /// drives into the walker knocks them over. Stepped at the frame rate, not inside the soft-body solver.
    /// </summary>
    public sealed class Walker
    {
        /// <summary>Feet position.</summary>
        public Vec3 Pos, Vel;
        /// <summary>Heading: forward is (sin Yaw, 0, cos Yaw).</summary>
        public float Yaw;
        /// <summary>Input: forward/back and right/left, -1..1, and running.</summary>
        public float MoveF, MoveS;
        public bool Run;
        public bool Grounded;
        /// <summary>Seconds left lying on the ground after being hit by a car.</summary>
        public float Knocked;
        /// <summary>Times the walker was knocked over / put back after falling through something (for the checks).</summary>
        public int Hits, Rescues, Jumps;
        /// <summary>Space pressed: a jump, if the walker stands on something (kept for a moment, so a press just before
        /// landing still counts). No jumping in the air, while knocked down, or again straight after landing.</summary>
        public bool JumpRequest;
        float _jumpBuffer, _jumpCool;
        /// <summary>Time since the feet last touched anything, s.</summary>
        public float AirTime;
        /// <summary>Take-off speed of a standing jump, m/s: about half a metre of height.</summary>
        public const float JumpSpeed = 3.3f;
        public Vec3 LastSafe;

        public const float Radius = 0.28f, Height = 1.78f, StepUp = 0.42f, WalkSpeed = 1.7f, RunSpeed = 5.6f, Reach = 1.6f;

        static readonly float[] RingHeights = { 0.5f, 1.05f, 1.55f };
        static readonly Vec3[] RingDirs = MakeRing(8);
        readonly List<StaticCollider> _near = new List<StaticCollider>();

        static Vec3[] MakeRing(int n)
        {
            Vec3[] d = new Vec3[n];
            for (int i = 0; i < n; i++) d[i] = new Vec3(MathF.Sin(i * MathF.PI * 2f / n), 0f, MathF.Cos(i * MathF.PI * 2f / n));
            return d;
        }

        public float HorizontalSpeed { get { return MathF.Sqrt(Vel.X * Vel.X + Vel.Z * Vel.Z); } }
        public Vec3 Forward { get { return new Vec3(MathF.Sin(Yaw), 0f, MathF.Cos(Yaw)); } }

        // ------------------------------------------------------------------ stepping

        public void Step(World w, IList<Vehicle> cars, float dt)
        {
            Gather(w, Pos, 3f + HorizontalSpeed * dt, _near);
            int n = Math.Max(1, (int)MathF.Ceiling(dt / 0.008f));
            float h = dt / n;
            for (int s = 0; s < n; s++) SubStep(cars, h);
            if (Grounded && Knocked <= 0f) LastSafe = Pos;
            // fell through something or off the world: back to the last place it stood
            if (!Pos.IsFinite || Pos.Y < LastSafe.Y - 25f) { Pos = LastSafe + new Vec3(0f, 0.3f, 0f); Vel = Vec3.Zero; Rescues++; }
        }

        void SubStep(IList<Vehicle> cars, float h)
        {
            bool control = Knocked <= 0f;
            if (Knocked > 0f) Knocked -= h;
            if (JumpRequest) { _jumpBuffer = 0.15f; JumpRequest = false; }
            if (_jumpBuffer > 0f) _jumpBuffer -= h;
            if (_jumpCool > 0f && Grounded) _jumpCool -= h;
            if (_jumpBuffer > 0f && Grounded && control && _jumpCool <= 0f)
            {
                Vel = new Vec3(Vel.X, JumpSpeed, Vel.Z);
                Grounded = false; _jumpBuffer = 0f; _jumpCool = 0.35f; Jumps++;
            }
            Vec3 fwd = Forward, right = new Vec3(fwd.Z, 0f, -fwd.X);
            Vec3 want = fwd * MoveF + right * MoveS;
            float wl = want.Length;
            if (wl > 1f) want = want * (1f / wl);
            want = control ? want * (Run ? RunSpeed : WalkSpeed) : Vec3.Zero;
            float accel = Grounded ? (control ? 16f : 6f) : 2f;
            Vec3 dv = new Vec3(want.X - Vel.X, 0f, want.Z - Vel.Z);
            float dl = dv.Length, step = accel * h;
            if (dl > step) dv = dv * (step / dl);
            Vel = new Vec3(Vel.X + dv.X, Vel.Y - 9.81f * h, Vel.Z + dv.Z);
            bool wasGrounded = Grounded;
            Pos = Pos + Vel * h;
            Grounded = false;
            ResolveStatic(wasGrounded);
            ResolveCars(cars);
            AirTime = Grounded ? 0f : AirTime + h;
        }

        /// <summary>The static colliders that can touch a walker standing at <paramref name="p"/>.</summary>
        static void Gather(World w, Vec3 p, float margin, List<StaticCollider> into)
        {
            into.Clear();
            foreach (StaticCollider c in w.Colliders)
            {
                Vec3 min, max;
                if (!c.GetBounds(out min, out max)) { into.Add(c); continue; }   // terrain, planes: everywhere
                if (p.X + margin < min.X || p.X - margin > max.X || p.Z + margin < min.Z || p.Z - margin > max.Z) continue;
                if (p.Y + Height + margin < min.Y || p.Y - margin - 6f > max.Y) continue;
                into.Add(c);
            }
        }

        static bool Probe(List<StaticCollider> cs, Vec3 p, out Vec3 normal, out float depth, out bool terrain)
        {
            normal = Vec3.Zero; depth = 0f; terrain = false;
            bool hit = false;
            foreach (StaticCollider c in cs)
            {
                Vec3 nn; float d;
                if (!c.Penetration(p, out nn, out d) || d <= depth) continue;
                normal = nn; depth = d; hit = true; terrain = c is HeightField || c is PlaneCollider;
            }
            return hit;
        }

        void ResolveStatic(bool wasGrounded)
        {
            Vec3 n; float d; bool terrain;
            // feet: the ground, a slope, a kerb, the top of a box
            for (int it = 0; it < 3; it++)
            {
                if (!Probe(_near, Pos, out n, out d, out terrain)) break;
                if (terrain || n.Y > 0.55f) { Pos.Y += MathF.Min(d / MathF.Max(n.Y, 0.3f), 1.5f); Land(); continue; }
                // the side of something low: step up onto it when there is room above, otherwise it is a wall
                if (!StepOnto()) PushOut(n, d);
            }
            // keep standing on the ground going down a slope or a step
            if (wasGrounded && !Grounded && Vel.Y <= 0.5f)
            {
                Vec3 below = Pos - new Vec3(0f, 0.12f, 0f);
                if (Probe(_near, below, out n, out d, out terrain) && (terrain || n.Y > 0.55f)) { Pos.Y = below.Y + d / MathF.Max(n.Y, 0.3f); Land(); }
            }
            // body: walls, houses, poles
            for (int k = 0; k < RingHeights.Length; k++)
                foreach (Vec3 dir in RingDirs)
                {
                    Vec3 p = Pos + new Vec3(0f, RingHeights[k], 0f) + dir * Radius;
                    if (!Probe(_near, p, out n, out d, out terrain)) continue;
                    if (n.Y > 0.55f || terrain)
                    {
                        // a step or a slope at knee height: climb it if it is low enough, otherwise it blocks like a wall
                        if (k == 0 && StepOnto()) continue;
                        if (terrain && n.Y > 0.55f) continue;
                        n = new Vec3(-dir.X, 0f, -dir.Z);
                    }
                    else if (n.Y < -0.55f) { n = new Vec3(-dir.X, 0f, -dir.Z); }
                    PushOut(n, d);
                }
            // head: a ceiling
            if (Probe(_near, Pos + new Vec3(0f, Height, 0f), out n, out d, out terrain) && n.Y < -0.55f)
            { Pos.Y -= d; if (Vel.Y > 0f) Vel.Y = 0f; }
        }

        void Land() { Grounded = true; if (Vel.Y < 0f) Vel.Y = 0f; }

        /// <summary>Moves horizontally out of a surface and stops moving into it.</summary>
        void PushOut(Vec3 n, float depth)
        {
            Vec3 hn = new Vec3(n.X, 0f, n.Z);
            float l = hn.Length;
            if (l < 1e-4f) return;
            hn = hn * (1f / l);
            Pos = Pos + hn * MathF.Min(depth / l, 0.5f);
            float into = Vec3.Dot(Vel, hn);
            if (into < 0f) Vel = Vel - hn * into;
        }

        /// <summary>A kerb, a step, a low wall: lift the feet onto it if the body fits above.</summary>
        bool StepOnto()
        {
            Vec3 n; float d; bool terrain;
            for (float up = 0.05f; up <= StepUp + 1e-3f; up += 0.05f)
            {
                Vec3 p = Pos + new Vec3(0f, up, 0f);
                if (Probe(_near, p, out n, out d, out terrain)) continue;
                if (!BodyClear(_near, p)) return false;
                Pos = p; Land();
                return true;
            }
            return false;
        }

        static bool BodyClear(List<StaticCollider> cs, Vec3 feet)
        {
            Vec3 n; float d; bool terrain;
            for (int k = 0; k < RingHeights.Length; k++)
                foreach (Vec3 dir in RingDirs)
                    if (Probe(cs, feet + new Vec3(0f, RingHeights[k], 0f) + dir * (Radius * 0.9f), out n, out d, out terrain)) return false;
            return !Probe(cs, feet + new Vec3(0f, Height, 0f), out n, out d, out terrain);
        }

        // ------------------------------------------------------------------ cars

        /// <summary>Box of a car in its own frame (see <see cref="Vehicle.Frame"/>), from its undamaged nodes.</summary>
        public sealed class Shape { public Vec3 Min, Max; public float SeatZ, DriverX; }
        static readonly Dictionary<Vehicle, Shape> Shapes = new Dictionary<Vehicle, Shape>();

        public static Shape ShapeOf(Vehicle v)
        {
            lock (Shapes)
            {
                Shape s;
                if (Shapes.TryGetValue(v, out s)) return s;
                Vec3[] q = v.LocalRest;
                Vec3 o = (q[v.RefFront] + q[v.RefRear]) * 0.5f, f = (q[v.RefFront] - q[v.RefRear]).Normalized;
                Vec3 up = Vec3.Cross(q[v.RefLeft] - q[v.RefRear], f).Normalized, r = Vec3.Cross(up, f).Normalized;
                Vec3 mn = new Vec3(1e9f, 1e9f, 1e9f), mx = new Vec3(-1e9f, -1e9f, -1e9f);
                foreach (Vec3 p in q)
                {
                    Vec3 d = p - o;
                    float x = Vec3.Dot(d, r), y = Vec3.Dot(d, up), z = Vec3.Dot(d, f);
                    mn = new Vec3(MathF.Min(mn.X, x), MathF.Min(mn.Y, y), MathF.Min(mn.Z, z));
                    mx = new Vec3(MathF.Max(mx.X, x), MathF.Max(mx.Y, y), MathF.Max(mx.Z, z));
                }
                s = new Shape { Min = mn, Max = mx, SeatZ = 0f, DriverX = -1f };
                // the driver's seat: the eye anchor of the body mesh, in the same frame
                VehicleVisual vis = v.Visual;
                if (vis != null && vis.Anchors != null && vis.Anchors.Length > 0)
                {
                    int a = vis.Anchors[0] * 3;
                    Vec3 eye = new Vec3(vis.Verts[a], vis.Verts[a + 1], vis.Verts[a + 2]) - o;
                    s.SeatZ = Vec3.Dot(eye, f);
                    s.DriverX = Vec3.Dot(eye, r) <= 0f ? -1f : 1f;
                }
                if (Shapes.Count > 400) Shapes.Clear();
                Shapes[v] = s;
                return s;
            }
        }

        static Vec3 CarVelocity(Vehicle v) { return (v.Body.Vel[v.RefFront] + v.Body.Vel[v.RefRear]) * 0.5f; }

        void ResolveCars(IList<Vehicle> cars)
        {
            foreach (Vehicle v in cars)
            {
                Shape s = ShapeOf(v);
                Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
                if (Geo.DistXZ(o, Pos) > 12f) continue;
                Vec3 d = Pos - o;
                float lx = Vec3.Dot(d, r), ly = Vec3.Dot(d, u), lz = Vec3.Dot(d, f);
                if (ly + Height < s.Min.Y + 0.05f || ly > s.Max.Y + 0.05f) continue;
                float px = MathF.Min(lx - (s.Min.X - Radius), s.Max.X + Radius - lx), pz = MathF.Min(lz - (s.Min.Z - Radius), s.Max.Z + Radius - lz);
                if (px <= 0f || pz <= 0f) continue;
                Vec3 cv = CarVelocity(v);
                float top = s.Max.Y - ly;
                if (top < 0.4f && Vel.Y - Vec3.Dot(cv, u) <= 0.5f)
                {
                    // on the roof of a car
                    Pos = Pos + u * top; Land(); Vel = new Vec3(Vel.X, MathF.Max(Vel.Y, cv.Y), Vel.Z);
                    continue;
                }
                Vec3 axis = px < pz ? (lx >= (s.Min.X + s.Max.X) * 0.5f ? r : -r) : (lz >= (s.Min.Z + s.Max.Z) * 0.5f ? f : -f);
                axis = new Vec3(axis.X, 0f, axis.Z);
                if (axis.LengthSquared < 1e-4f) axis = new Vec3(r.X, 0f, r.Z);
                axis = axis.Normalized;
                Pos = Pos + axis * MathF.Min(px < pz ? px : pz, 0.6f);
                float closing = Vec3.Dot(cv - Vel, axis);
                if (cv.Length > 4f && closing > 3f)
                {
                    // hit by a moving car: thrown along with it and knocked over
                    Vel = cv * 0.85f + axis * 2.5f + new Vec3(0f, 2.5f, 0f);
                    if (Knocked <= 0f) Hits++;
                    Knocked = 2.5f;
                }
                else if (closing > 0f) Vel = Vel + axis * closing;
            }
        }

        // ------------------------------------------------------------------ getting in and out

        /// <summary>
        /// Where the driver stands after climbing out of <paramref name="car"/>: beside the driver's door if there is
        /// room, otherwise the other door, behind, in front, and last on the roof. Always on solid ground, never inside
        /// a wall, a house or another car. False when there is nowhere (the car is wedged in).
        /// </summary>
        public static bool FindExit(World w, IList<Vehicle> cars, Vehicle car, out Vec3 feet, out float yaw) { return FindExit(w, cars, car, out feet, out yaw, 0f, 0f); }

        /// <summary>As above, from a seat <paramref name="seatShift"/> metres along the car from the driver's, on the
        /// given side (-1 left, +1 right; 0 for the driver's side) - the rear bench gets out through a rear door.</summary>
        public static bool FindExit(World w, IList<Vehicle> cars, Vehicle car, out Vec3 feet, out float yaw, float seatShift, float sideOverride)
        {
            Shape s0 = ShapeOf(car);
            Shape s = seatShift == 0f && sideOverride == 0f ? s0 : new Shape { Min = s0.Min, Max = s0.Max, SeatZ = s0.SeatZ + seatShift, DriverX = sideOverride != 0f ? sideOverride : s0.DriverX };
            Vec3 o, f, u, r; car.Frame(out o, out f, out u, out r);
            Vec3 fh = new Vec3(f.X, 0f, f.Z), rh = new Vec3(r.X, 0f, r.Z);
            fh = fh.LengthSquared > 1e-4f ? fh.Normalized : new Vec3(0f, 0f, 1f);
            rh = rh.LengthSquared > 1e-4f ? rh.Normalized : new Vec3(fh.Z, 0f, -fh.X);
            yaw = MathF.Atan2(fh.X, fh.Z);
            float side = s.DriverX, gap = 0.55f;
            float dx = side < 0f ? s.Min.X - gap : s.Max.X + gap, ox = side < 0f ? s.Max.X + gap : s.Min.X - gap;
            float[][] spots =
            {
                new[] { dx, s.SeatZ }, new[] { ox, s.SeatZ }, new[] { dx, s.SeatZ - 1.1f }, new[] { ox, s.SeatZ - 1.1f },
                new[] { dx, s.SeatZ + 1.1f }, new[] { ox, s.SeatZ + 1.1f }, new[] { 0f, s.Min.Z - 0.7f }, new[] { 0f, s.Max.Z + 0.7f },
                new[] { dx - side * 0.8f, s.SeatZ }, new[] { ox + side * 0.8f, s.SeatZ },
            };
            List<StaticCollider> near = new List<StaticCollider>();
            Gather(w, o, 10f, near);
            float top = o.Y + MathF.Max(s.Max.Y, 1.2f) + 0.8f;
            foreach (float[] sp in spots)
            {
                Vec3 xz = o + rh * sp[0] + fh * sp[1];
                Vec3 g;
                if (!DropTo(near, new Vec3(xz.X, top, xz.Z), 7f, out g)) continue;
                if (MathF.Abs(g.Y - o.Y) > 2.2f) continue;            // a drop off a bridge or a cliff, not a door step
                if (!BodyClear(near, g) || InsideCar(cars, g, null)) continue;
                feet = g;
                // face away from the car when standing beside it
                Vec3 away = new Vec3(g.X - o.X, 0f, g.Z - o.Z);
                if (MathF.Abs(sp[0]) > 0.1f && away.LengthSquared > 1e-3f) yaw = MathF.Atan2(away.X, away.Z);
                return true;
            }
            // on the roof, if the car is upright and nothing is above it
            if (u.Y > 0.6f)
            {
                Vec3 roof = o + u * (s.Max.Y + 0.02f);
                if (BodyClear(near, roof)) { feet = roof; return true; }
            }
            feet = o;
            return false;
        }

        /// <summary>Lowers a point onto the first solid surface below it (within <paramref name="range"/>).</summary>
        static bool DropTo(List<StaticCollider> cs, Vec3 from, float range, out Vec3 ground)
        {
            Vec3 n; float d; bool terrain;
            if (Probe(cs, from, out n, out d, out terrain)) { ground = from; return false; }   // starting inside something
            for (float y = 0.05f; y <= range; y += 0.05f)
            {
                Vec3 p = from - new Vec3(0f, y, 0f);
                if (!Probe(cs, p, out n, out d, out terrain)) continue;
                if (!(terrain || n.Y > 0.55f)) { ground = p; return false; }               // hit the side of something
                ground = new Vec3(p.X, p.Y + d / MathF.Max(n.Y, 0.3f) + 0.01f, p.Z);
                return true;
            }
            ground = from;
            return false;
        }

        /// <summary>Is a walker standing at <paramref name="feet"/> overlapping a car?</summary>
        public static bool InsideCar(IList<Vehicle> cars, Vec3 feet, Vehicle ignore)
        {
            foreach (Vehicle v in cars)
            {
                if (v == ignore) continue;
                Shape s = ShapeOf(v);
                Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
                if (Geo.DistXZ(o, feet) > 12f) continue;
                for (float hgt = 0.1f; hgt < Height; hgt += 0.4f)
                {
                    Vec3 d = feet + new Vec3(0f, hgt, 0f) - o;
                    float lx = Vec3.Dot(d, r), ly = Vec3.Dot(d, u), lz = Vec3.Dot(d, f);
                    if (lx > s.Min.X - Radius && lx < s.Max.X + Radius && lz > s.Min.Z - Radius && lz < s.Max.Z + Radius && ly > s.Min.Y && ly < s.Max.Y) return true;
                }
            }
            return false;
        }

        /// <summary>How far the walker is from the outside of a car's box (0 when touching it).</summary>
        public static float DistanceTo(Vehicle v, Vec3 feet)
        {
            Shape s = ShapeOf(v);
            Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
            Vec3 d = feet + new Vec3(0f, 0.9f, 0f) - o;
            float lx = Vec3.Dot(d, r), ly = Vec3.Dot(d, u), lz = Vec3.Dot(d, f);
            float ex = MathF.Max(0f, MathF.Max(s.Min.X - lx, lx - s.Max.X)), ez = MathF.Max(0f, MathF.Max(s.Min.Z - lz, lz - s.Max.Z));
            float ey = MathF.Max(0f, MathF.Max(s.Min.Y - ly - 1f, ly - s.Max.Y - 1f));
            return MathF.Sqrt(ex * ex + ey * ey + ez * ez);
        }

        /// <summary>The car nearest the walker within reach, or null.</summary>
        public Vehicle Nearest(IList<Vehicle> cars, out float distance)
        {
            Vehicle best = null; distance = float.MaxValue;
            foreach (Vehicle v in cars)
            {
                Vec3 o = (v.Body.Pos[v.RefFront] + v.Body.Pos[v.RefRear]) * 0.5f;
                if (Geo.DistXZ(o, Pos) > 10f) continue;
                float d = DistanceTo(v, Pos);
                if (d < distance) { distance = d; best = v; }
            }
            if (distance > Reach) best = null;
            return best;
        }
    }
}
