using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Vehicles
{
    /// <summary>
    /// Tyres that have come off their rims. Each is a soft body of its own - two tread rings and two bead rings of
    /// nodes, braced into a ring of rubber, with a collision skin - so it rolls on its own nodes' contacts with the
    /// ground, bounces, falls over and slides, other cars' bodies hit it, and a wheel that runs into it climbs over it
    /// or shoves it away (see <see cref="WheelContact"/>). The bodies are made in advance (one pool per world, parked
    /// out of sight and asleep), so a tyre coming off never adds anything to the scene; a tyre lying still goes to
    /// sleep and costs nothing until a car comes near it. Tyres stay where they end up: only when every one in the
    /// pool is out does the oldest lying one go back into the pool for a new one.
    /// </summary>
    public sealed class TyreDebrisPool : IForceGenerator
    {
        /// <summary>Segments round the tyre; rings: 0 and 1 the tread edges, 2 and 3 the beads.</summary>
        public const int Segments = 12, Rings = 4, NodesPer = Segments * Rings;
        /// <summary>Contact radius of a tyre node against a wheel, m.</summary>
        const float NodeRadius = 0.05f;
        /// <summary>Wheel against loose tyre: stiffness, N/m, and damping, N*s/m, of the rubber squeezed between them.</summary>
        const float ContactK = 1.5e5f, ContactC = 40f;

        public sealed class Tyre
        {
            public SoftBody Body;
            public bool Active;
            /// <summary>World time it came off, and how long it has been lying still.</summary>
            public double Since;
            public float Still;
            /// <summary>Centre and reach of the tyre, refreshed every substep.</summary>
            public Vec3 Centre;
            public float Reach, Radius, RimRadius, Width;
            /// <summary>The car and the wheel it came off (the client draws it in that car's style).</summary>
            public Vehicle From;
            public int Wheel = -1;
            /// <summary>Just off the rim: the wheel it came off does not catch it again straight away.</summary>
            public double FreeOf;
            /// <summary>A chunk of tread torn off a shredding tyre (four nodes), not a whole tyre.</summary>
            public bool IsChunk;
        }

        /// <summary>Loose chunks of rubber from tyres coming apart.</summary>
        public readonly List<Tyre> Chunks = new List<Tyre>();
        int _chunkSeed;

        public readonly List<Tyre> Tyres = new List<Tyre>();
        readonly World _world;
        float _clock;
        static readonly ConditionalWeakTable<World, TyreDebrisPool> Pools = new ConditionalWeakTable<World, TyreDebrisPool>();

        /// <summary>The pool of a world, or null if it has none (then a tyre that comes off simply disappears from the rim).</summary>
        public static TyreDebrisPool Of(World w) { TyreDebrisPool p; return w != null && Pools.TryGetValue(w, out p) ? p : null; }

        public bool AnyActive { get; private set; }
        public int ActiveChunks { get { int n = 0; foreach (Tyre t in Chunks) if (t.Active) n++; return n; } }
        public int ActiveCount { get { int n = 0; foreach (Tyre t in Tyres) if (t.Active) n++; return n; } }
        public int AwakeCount { get { int n = 0; foreach (Tyre t in Tyres) if (t.Active && !t.Body.Frozen) n++; return n; } }

        /// <summary>Adds <paramref name="count"/> parked tyre bodies to the world and starts looking after them.</summary>
        public TyreDebrisPool(World world, int count)
        {
            _world = world;
            for (int i = 0; i < count; i++)
            {
                SoftBody b = Build(i);
                world.Bodies.Add(b);
                Tyres.Add(new Tyre { Body = b });
                Park(Tyres[i], i);
            }
            for (int i = 0; i < count * 3; i++)
            {
                SoftBody b = BuildChunk(i);
                world.Bodies.Add(b);
                Chunks.Add(new Tyre { Body = b, IsChunk = true });
                ParkChunk(Chunks[i], i);
            }
            world.Forces.Add(this);
            Pools.Remove(world);
            Pools.Add(world, this);
        }

        static int N(int ring, int k) { return ring * Segments + ((k % Segments) + Segments) % Segments; }

        static SoftBody Build(int index)
        {
            SoftBody b = new SoftBody { Name = "tyre_debris_" + index, CollisionThickness = 0.03f };
            int part = b.Part("tyre");
            for (int r = 0; r < Rings; r++)
                for (int k = 0; k < Segments; k++)
                    b.AddNode(new Vec3(0f, -500f, 0f) + Ring(r, k, 0.33f, 0.19f, 0.15f, new Vec3(1f, 0f, 0f), new Vec3(0f, 0f, 1f), new Vec3(0f, 1f, 0f)),
                        r < 2 ? 0.3f : 0.15f, part, 0.9f, "tyre" + index + "_" + r + "_" + k);
            // rubber: it flexes, but holds its round shape and does not tear
            BeamMaterial rubber = BeamMaterial.Ductile(3.0e4f, 15f, 1.0e6f, 5f);
            for (int k = 0; k < Segments; k++)
            {
                for (int r = 0; r < Rings; r++) b.AddBeam(N(r, k), N(r, k + 1), in rubber);
                // tread band
                b.AddBeam(N(0, k), N(1, k), in rubber); b.AddBeam(N(0, k), N(1, k + 1), in rubber); b.AddBeam(N(1, k), N(0, k + 1), in rubber);
                // sidewalls
                for (int side = 0; side < 2; side++)
                {
                    int tr = side, bd = 2 + side;
                    b.AddBeam(N(tr, k), N(bd, k), in rubber); b.AddBeam(N(tr, k), N(bd, k + 1), in rubber); b.AddBeam(N(bd, k), N(tr, k + 1), in rubber);
                }
                // bead to bead across the hole, and chords across the tread that keep it round
                b.AddBeam(N(2, k), N(3, k), in rubber);
                if (k < Segments / 2) { b.AddBeam(N(0, k), N(0, k + Segments / 2), in rubber); b.AddBeam(N(1, k), N(1, k + Segments / 2), in rubber); }
                b.AddBeam(N(0, k), N(0, k + Segments / 3), in rubber); b.AddBeam(N(1, k), N(1, k + Segments / 3), in rubber);
            }
            // skin: the tread and both sidewalls
            for (int k = 0; k < Segments; k++)
            {
                b.AddTriangle(N(0, k), N(0, k + 1), N(1, k + 1)); b.AddTriangle(N(0, k), N(1, k + 1), N(1, k));
                b.AddTriangle(N(0, k), N(2, k + 1), N(0, k + 1)); b.AddTriangle(N(0, k), N(2, k), N(2, k + 1));
                b.AddTriangle(N(1, k), N(1, k + 1), N(3, k + 1)); b.AddTriangle(N(1, k), N(3, k + 1), N(3, k));
            }
            b.Frozen = true;
            return b;
        }

        static readonly Vec3[] ChunkShape = { new Vec3(-0.08f, 0f, -0.04f), new Vec3(0.08f, 0f, -0.04f), new Vec3(0f, 0f, 0.07f), new Vec3(0f, 0.035f, 0f) };

        static SoftBody BuildChunk(int index)
        {
            SoftBody b = new SoftBody { Name = "rubber_chunk_" + index, CollisionThickness = 0.015f };
            int part = b.Part("rubber");
            for (int i = 0; i < 4; i++) b.AddNode(new Vec3(0f, -520f, 0f) + ChunkShape[i], 0.07f, part, 0.9f, "chunk" + index + "_" + i);
            BeamMaterial rubber = BeamMaterial.Ductile(1.5e4f, 4f, 1.0e5f, 5f);
            for (int i = 0; i < 4; i++) for (int j = i + 1; j < 4; j++) b.AddBeam(i, j, in rubber);
            b.AddTriangle(0, 2, 1); b.AddTriangle(0, 1, 3); b.AddTriangle(1, 2, 3); b.AddTriangle(2, 0, 3);
            b.Frozen = true;
            return b;
        }

        void ParkChunk(Tyre t, int index)
        {
            SoftBody b = t.Body;
            Vec3 at = new Vec3(index * 0.5f, -520f, 0f);
            for (int i = 0; i < 4; i++) { b.Pos[i] = at + ChunkShape[i]; b.Pos0[i] = b.Pos[i]; b.Vel[i] = Vec3.Zero; }
            b.Frozen = true; t.Active = false; t.From = null; t.Centre = at;
        }

        /// <summary>A chunk of tread flung off a tyre at <paramref name="at"/>, flying at <paramref name="vel"/>.</summary>
        public Tyre SpawnChunk(Vehicle from, Vec3 at, Vec3 vel)
        {
            Tyre t = null;
            foreach (Tyre q in Chunks) if (!q.Active) { t = q; break; }
            if (t == null) foreach (Tyre q in Chunks) if (q.Body.Frozen && (t == null || q.Since < t.Since)) t = q;
            if (t == null) foreach (Tyre q in Chunks) if (t == null || q.Since < t.Since) t = q;
            if (t == null) return null;
            SoftBody b = t.Body;
            // a different orientation and tumble for every chunk
            uint h = (uint)(++_chunkSeed * 2654435761u);
            float yaw = (h & 1023) / 1023f * 6.283f, roll = ((h >> 10) & 1023) / 1023f * 6.283f;
            float cy = MathF.Cos(yaw), sy = MathF.Sin(yaw), cr = MathF.Cos(roll), sr = MathF.Sin(roll);
            Vec3 spin = new Vec3(((h >> 20) & 15) - 7.5f, ((h >> 24) & 15) - 7.5f, ((h >> 28) & 15) - 7.5f) * 2f;
            if (at.Y < 0.06f) at = new Vec3(at.X, 0.06f, at.Z);
            for (int i = 0; i < 4; i++)
            {
                Vec3 c = ChunkShape[i];
                Vec3 r1 = new Vec3(c.X, c.Y * cr - c.Z * sr, c.Y * sr + c.Z * cr);
                Vec3 r2 = new Vec3(r1.X * cy + r1.Z * sy, r1.Y, -r1.X * sy + r1.Z * cy);
                b.Pos[i] = at + r2; b.Pos0[i] = b.Pos[i];
                b.Vel[i] = vel + Vec3.Cross(spin, r2); b.Force[i] = Vec3.Zero;
            }
            for (int i = 0; i < b.BeamCount; i++) { ref Beam bm = ref b.Beams[i]; bm.Rest = bm.Rest0 = (b.Pos[bm.B] - b.Pos[bm.A]).Length; bm.Broken = false; bm.PlasticWork = 0f; bm.PlasticDelta = 0f; bm.PlasticStrain = 0f; }
            t.Active = true; t.Since = _world.Time; t.Still = 0f; t.From = from; t.FreeOf = _world.Time + 0.3; t.Centre = at; t.Reach = 0.12f;
            b.Frozen = false;
            AnyActive = true;
            return t;
        }

        /// <summary>Where node k of ring r sits for a tyre of radius R on a rim of radius rr, width w, around axis a with u, v spanning its plane.</summary>
        static Vec3 Ring(int r, int k, float R, float rr, float w, Vec3 a, Vec3 u, Vec3 v)
        {
            float t = k * (2f * MathF.PI / Segments);
            float rad = r < 2 ? R : rr, ax = (r % 2 == 0 ? 0.5f : -0.5f) * w * (r < 2 ? 1f : 0.8f);
            return (u * MathF.Cos(t) + v * MathF.Sin(t)) * rad + a * ax;
        }

        void Park(Tyre t, int index)
        {
            SoftBody b = t.Body;
            Vec3 at = new Vec3(index * 3f, -500f, 0f);
            for (int i = 0; i < b.NodeCount; i++) { b.Pos[i] = at + Ring(i / Segments, i % Segments, 0.33f, 0.19f, 0.15f, new Vec3(1f, 0f, 0f), new Vec3(0f, 0f, 1f), new Vec3(0f, 1f, 0f)); b.Pos0[i] = b.Pos[i]; b.Vel[i] = Vec3.Zero; }
            b.Frozen = true; t.Active = false; t.From = null; t.Wheel = -1; t.Centre = at;
        }

        /// <summary>
        /// A tyre comes off a wheel: the next free body in the pool (or the one that has been lying longest) takes the
        /// tyre's size and mass and leaves the rim with the wheel's speed and spin, thrown a little outwards.
        /// </summary>
        public Tyre Spawn(Vehicle car, WheelInfo w, Vec3 centre, Vec3 vel, Vec3 axleRight, Vec3 forward)
        {
            Tyre t = null;
            foreach (Tyre q in Tyres) if (!q.Active) { t = q; break; }
            if (t == null) foreach (Tyre q in Tyres) if (q.Body.Frozen && (t == null || q.Since < t.Since)) t = q;
            if (t == null) foreach (Tyre q in Tyres) if (t == null || q.Since < t.Since) t = q;
            if (t == null) return null;
            SoftBody b = t.Body;
            Vec3 a = axleRight.Normalized;
            Vec3 u = (forward - a * Vec3.Dot(forward, a)).Normalized;
            if (!u.IsFinite || u.LengthSquared < 0.5f) u = Math.Abs(a.Y) < 0.9f ? Vec3.Cross(a, new Vec3(0f, 1f, 0f)).Normalized : new Vec3(1f, 0f, 0f);
            Vec3 v = Vec3.Cross(a, u);
            float R = w.Radius, rr = w.RimRadius, width = w.TyreWidth;
            // spinning with the wheel: rolling forward, the top of the tyre runs ahead
            Vec3 up = new Vec3(0f, 1f, 0f), fh = new Vec3(forward.X, 0f, forward.Z);
            Vec3 omega = fh.LengthSquared > 1e-4f ? Vec3.Cross(up, fh.Normalized) * w.Spin : Vec3.Zero;
            Vec3 outward = a * (w.Left ? -1f : 1f);
            // it leaves the rim sideways: it starts just outside the wheel, clear of the rim it sat on
            centre = centre + outward * (width + 0.04f);
            // standing on the road, not sunk into it (the hub of a flat tyre sits lower than a full tyre's radius)
            float groundY = 0f; Vec3 gn; float grip;
            if (_world.Ground is ILayeredGround layered) groundY = layered.SampleAt(centre.X, centre.Y, centre.Z, out gn, out grip);
            else if (_world.Ground != null) groundY = _world.Ground.Sample(centre.X, centre.Z, out gn, out grip);
            float lowest = 0f;
            for (int k = 0; k < Segments; k++) lowest = MathF.Min(lowest, Vec3.Dot(Ring(0, k, R, rr, width, a, u, v), up));
            lowest -= width * 0.5f * MathF.Abs(a.Y);
            if (centre.Y + lowest < groundY + 0.01f) centre = new Vec3(centre.X, groundY + 0.01f - lowest, centre.Z);
            float tread = w.TyreMass * 0.7f / (2 * Segments), bead = w.TyreMass * 0.3f / (2 * Segments);
            for (int i = 0; i < b.NodeCount; i++)
            {
                int r = i / Segments, k = i % Segments;
                Vec3 rel = Ring(r, k, R, rr, width, a, u, v);
                b.Pos[i] = centre + rel; b.Pos0[i] = b.Pos[i];
                b.Vel[i] = vel + Vec3.Cross(omega, rel) + outward * 1.2f + up * 0.4f;
                b.Mass[i] = r < 2 ? tread : bead; b.InvMass[i] = 1f / b.Mass[i];
                b.Force[i] = Vec3.Zero;
            }
            for (int i = 0; i < b.BeamCount; i++)
            {
                ref Beam bm = ref b.Beams[i];
                bm.Rest = bm.Rest0 = (b.Pos[bm.B] - b.Pos[bm.A]).Length;
                bm.PlasticStrain = 0f; bm.PlasticDelta = 0f; bm.PlasticWork = 0f; bm.Broken = false;
            }
            t.FreeOf = _world.Time + 0.5;
            t.Active = true; t.Since = _world.Time; t.Still = 0f; t.From = car; t.Wheel = car != null ? car.Wheels.IndexOf(w) : -1;
            t.Radius = R; t.RimRadius = rr; t.Width = width; t.Centre = centre; t.Reach = R + width;
            b.Frozen = false;
            AnyActive = true;
            return t;
        }

        /// <summary>
        /// A wheel (hub at <paramref name="hub"/>, axle along <paramref name="axle"/>, rolling radius and half width) against
        /// every loose tyre near it: each tyre node inside the wheel's cylinder is pushed out of it, and the wheel gets the
        /// opposite push - so the wheel climbs over a tyre lying in its way, or shoves it along. Returns the force on the hub.
        /// </summary>
        public Vec3 WheelContact(Vehicle car, Vec3 hub, Vec3 hubVel, Vec3 axle, float radius, float halfWidth)
        {
            Vec3 total = Vec3.Zero;
            float reachWheel = radius + halfWidth + NodeRadius;
            for (int li = 0; li < 2; li++)
            foreach (Tyre t in li == 0 ? Tyres : Chunks)
            {
                if (!t.Active || t.From == car && _world.Time < t.FreeOf) continue;
                Vec3 dc = t.Centre - hub;
                float lim = reachWheel + t.Reach;
                if (dc.X > lim || dc.X < -lim || dc.Y > lim || dc.Y < -lim || dc.Z > lim || dc.Z < -lim) continue;
                SoftBody b = t.Body;
                for (int i = 0; i < b.NodeCount; i++)
                {
                    Vec3 d = b.Pos[i] - hub;
                    float ax = Vec3.Dot(d, axle);
                    float penA = halfWidth + NodeRadius - MathF.Abs(ax);
                    if (penA <= 0f) continue;
                    Vec3 rad = d - axle * ax;
                    float rl = rad.Length;
                    float penR = radius + NodeRadius - rl;
                    if (penR <= 0f || rl < 1e-4f) continue;
                    if (b.Frozen) { b.Frozen = false; t.Still = 0f; }
                    // out through the nearer face: the tread, or the side of the wheel
                    Vec3 n; float pen;
                    if (penA < penR && rl < radius) { n = axle * (ax >= 0f ? 1f : -1f); pen = penA; }
                    else { n = rad * (1f / rl); pen = penR; }
                    float vn = Vec3.Dot(b.Vel[i] - hubVel, n);
                    float fm = ContactK * pen - ContactC * vn;
                    if (fm <= 0f) continue;
                    Vec3 fv = n * fm;
                    b.Force[i] = b.Force[i] + fv;
                    total = total - fv;
                }
            }
            return total;
        }

        /// <summary>Keeps the tyres' centres up to date, sends tyres lying still to sleep, wakes them when a car comes near.</summary>
        public void Apply(World world, float h)
        {
            bool any = false;
            for (int li = 0; li < 2; li++)
            foreach (Tyre t in li == 0 ? Tyres : Chunks)
            {
                if (!t.Active) continue;
                any = true;
                SoftBody b = t.Body;
                if (b.Frozen) continue;
                int n = t.IsChunk ? 4 : Segments * 2;
                Vec3 c = Vec3.Zero; for (int i = 0; i < n; i++) c = c + b.Pos[i];
                t.Centre = c * (1f / n);
            }
            AnyActive = any;
            if (!any) return;
            _clock += h;
            if (_clock < 0.05f) return;
            float dt = _clock; _clock = 0f;
            for (int li = 0; li < 2; li++)
            foreach (Tyre t in li == 0 ? Tyres : Chunks)
            {
                if (!t.Active) continue;
                SoftBody b = t.Body;
                if (!b.Frozen)
                {
                    if (!b.AllFinite || t.Centre.Y < -100f) { if (t.IsChunk) ParkChunk(t, Chunks.IndexOf(t)); else Park(t, Tyres.IndexOf(t)); continue; }   // fell out of the world
                    float vmax = 0f; for (int i = 0; i < b.NodeCount; i++) vmax = MathF.Max(vmax, b.Vel[i].LengthSquared);
                    t.Still = vmax < 0.3f * 0.3f ? t.Still + dt : 0f;
                    if (t.Still > 1.5f && !CarNear(world, t, 2.5f)) { for (int i = 0; i < b.NodeCount; i++) b.Vel[i] = Vec3.Zero; b.Frozen = true; }
                }
                else if (CarNear(world, t, 2.5f)) { b.Frozen = false; t.Still = 0f; }
            }
        }

        /// <summary>Is any simulated car's body within <paramref name="margin"/> of this tyre?</summary>
        static bool CarNear(World world, Tyre t, float margin)
        {
            float r = t.Reach + margin;
            foreach (SoftBody b in world.Bodies)
            {
                if (b.Frozen || b == t.Body) continue;
                Vehicle v; bool car;
                lock (VehicleFactory.Registry) car = VehicleFactory.Registry.TryGetValue(b, out v);
                if (!car) continue;
                Vec3 mn, mx; b.Bounds(out mn, out mx);
                Vec3 c = t.Centre;
                if (c.X > mn.X - r && c.X < mx.X + r && c.Y > mn.Y - r && c.Y < mx.Y + r && c.Z > mn.Z - r && c.Z < mx.Z + r) return true;
            }
            return false;
        }
    }
}
