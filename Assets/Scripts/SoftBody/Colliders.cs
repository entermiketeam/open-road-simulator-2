using System.Collections.Generic;
using System;

namespace CrashSim.SoftBodyPhysics
{
    /// <summary>
    /// Rigid obstacle that nodes collide with. It is not pushed back by the impact; it either stands
    /// still or moves at a prescribed <see cref="Velocity"/> (press plates, moving barriers).
    /// Each collider accumulates the normal impulse it received, so tests and telemetry can read the real load.
    /// </summary>
    public abstract class StaticCollider
    {
        public string Name = "collider";
        public float Friction = 0.6f;
        public float Restitution = 0f;
        /// <summary>Prescribed velocity, m/s. Zero for fixed obstacles.</summary>
        public Vec3 Velocity;

        /// <summary>Normal impulse received since the last call to <see cref="TakeImpulse"/>, N*s.</summary>
        public double AccumulatedImpulse;

        /// <summary>
        /// True when the obstacle can poke between the nodes of a panel (anything that is not a half-space).
        /// The solver then also tests points on the collision triangles, not just the nodes.
        /// </summary>
        public virtual bool NeedsSurfaceSamples { get { return true; } }

        /// <summary>Returns true when the point is inside; the normal points out of the collider.</summary>
        public abstract bool Penetration(in Vec3 p, out Vec3 normal, out float depth);

        /// <summary>
        /// Axis-aligned bounds. Return false for unbounded colliders (half-spaces, terrain): those are
        /// tested against every node. The solver skips bounded colliders whose box does not reach a body.
        /// </summary>
        public virtual bool GetBounds(out Vec3 min, out Vec3 max) { min = max = Vec3.Zero; return false; }

        /// <summary>Moves the collider along its prescribed velocity.</summary>
        public abstract void Advance(float dt);

        public double TakeImpulse()
        {
            double v = AccumulatedImpulse;
            AccumulatedImpulse = 0;
            return v;
        }
    }

    /// <summary>Infinite half-space: everything behind the plane is solid.</summary>
    public sealed class PlaneCollider : StaticCollider
    {
        public Vec3 Normal;
        public float Offset;

        public PlaneCollider(Vec3 normal, Vec3 pointOnPlane, string name = "plane")
        {
            Normal = normal.Normalized;
            Offset = Vec3.Dot(Normal, pointOnPlane);
            Name = name;
        }

        public override bool Penetration(in Vec3 p, out Vec3 normal, out float depth)
        {
            normal = Normal;
            depth = Offset - Vec3.Dot(Normal, p);
            return depth > 0f;
        }

        // If all nodes of a triangle are outside a half-space, so is every point between them.
        public override bool NeedsSurfaceSamples { get { return false; } }

        public override void Advance(float dt) { Offset += Vec3.Dot(Normal, Velocity) * dt; }
    }

    /// <summary>Solid box rotated around the vertical axis (walls, barriers, blocks, kerbs).</summary>
    public sealed class BoxCollider : StaticCollider
    {
        public Vec3 Center, AxisX, AxisY, AxisZ, Half;

        public BoxCollider(Vec3 center, Vec3 halfExtents, float yawRadians = 0f, string name = "box")
        {
            Center = center; Half = halfExtents; Name = name;
            float c = MathF.Cos(yawRadians), s = MathF.Sin(yawRadians);
            AxisX = new Vec3(c, 0f, -s);
            AxisY = Vec3.Up;
            AxisZ = new Vec3(s, 0f, c);
        }

        public override bool Penetration(in Vec3 p, out Vec3 normal, out float depth)
        {
            Vec3 d = p - Center;
            float lx = Vec3.Dot(d, AxisX), ly = Vec3.Dot(d, AxisY), lz = Vec3.Dot(d, AxisZ);
            float px = Half.X - MathF.Abs(lx), py = Half.Y - MathF.Abs(ly), pz = Half.Z - MathF.Abs(lz);
            if (px <= 0f || py <= 0f || pz <= 0f) { normal = Vec3.Zero; depth = 0f; return false; }
            // push out through the nearest face
            if (px <= py && px <= pz) { normal = lx >= 0f ? AxisX : -AxisX; depth = px; }
            else if (py <= pz) { normal = ly >= 0f ? AxisY : -AxisY; depth = py; }
            else { normal = lz >= 0f ? AxisZ : -AxisZ; depth = pz; }
            return true;
        }

        public override void Advance(float dt) { Center = Center + Velocity * dt; }

        public override bool GetBounds(out Vec3 min, out Vec3 max)
        {
            float ex = MathF.Abs(AxisX.X) * Half.X + MathF.Abs(AxisY.X) * Half.Y + MathF.Abs(AxisZ.X) * Half.Z;
            float ey = MathF.Abs(AxisX.Y) * Half.X + MathF.Abs(AxisY.Y) * Half.Y + MathF.Abs(AxisZ.Y) * Half.Z;
            float ez = MathF.Abs(AxisX.Z) * Half.X + MathF.Abs(AxisY.Z) * Half.Y + MathF.Abs(AxisZ.Z) * Half.Z;
            Vec3 e = new Vec3(ex, ey, ez);
            min = Center - e; max = Center + e;
            return true;
        }
    }

    /// <summary>Vertical solid cylinder (poles, trees, bollards).</summary>
    public sealed class CylinderCollider : StaticCollider
    {
        public Vec3 Base;
        public float Radius, Height;

        public CylinderCollider(Vec3 basePoint, float radius, float height, string name = "pole")
        {
            Base = basePoint; Radius = radius; Height = height; Name = name;
        }

        public override bool Penetration(in Vec3 p, out Vec3 normal, out float depth)
        {
            normal = Vec3.Zero; depth = 0f;
            float y = p.Y - Base.Y;
            if (y < 0f || y > Height) return false;
            float dx = p.X - Base.X, dz = p.Z - Base.Z;
            float r2 = dx * dx + dz * dz;
            if (r2 >= Radius * Radius) return false;
            float side = Radius - MathF.Sqrt(r2), top = Height - y;
            if (top < side) { normal = Vec3.Up; depth = top; return true; }
            float r = Radius - side;
            normal = r > 1e-6f ? new Vec3(dx / r, 0f, dz / r) : new Vec3(0f, 0f, -1f);
            depth = side;
            return true;
        }

        public override void Advance(float dt) { Base = Base + Velocity * dt; }

        public override bool GetBounds(out Vec3 min, out Vec3 max)
        {
            min = new Vec3(Base.X - Radius, Base.Y, Base.Z - Radius);
            max = new Vec3(Base.X + Radius, Base.Y + Height, Base.Z + Radius);
            return true;
        }
    }

    /// <summary>
    /// What tyres roll on. The default world has none: the ground is the plane y = 0. Terrain colliders
    /// implement it so the tyre model can follow hills, banked turns and different surfaces.
    /// </summary>
    public interface IGroundSurface
    {
        /// <summary>Ground height below (x, z), its outward normal and the grip factor of the surface there (1 = dry asphalt).</summary>
        float Sample(float x, float z, out Vec3 normal, out float grip);
    }

    /// <summary>
    /// Ground with more than one level (a multi-storey car park, an elevated road): which surface a tyre stands on
    /// depends on how high the tyre is, not only on where it is.
    /// </summary>
    public interface ILayeredGround
    {
        /// <summary>The highest drivable surface under (x, z) that something at height y can stand on.</summary>
        float SampleAt(float x, float y, float z, out Vec3 normal, out float grip);
    }

    /// <summary>A flat drivable slab (a car-park floor, a ramp): its top face is a rectangle, tilted any way.</summary>
    public sealed class Deck
    {
        /// <summary>Centre of the top face and its axes (AxisY is the face's normal); half sizes along X and Z.</summary>
        public Vec3 Top, AxisX, AxisY, AxisZ;
        public float HalfX, HalfZ, Grip = 1f;
    }

    /// <summary>
    /// The terrain plus decks above it. A tyre stands on the highest surface that is not above its own height by more
    /// than <see cref="Reach"/>: driving under a deck it stays on the floor below, driving up a ramp it climbs with it.
    /// The decks are found through a coarse grid, so a look-up costs a handful of plane tests.
    /// </summary>
    public sealed class LayeredGround : IGroundSurface, ILayeredGround
    {
        /// <summary>How far above a tyre's centre a surface may be and still be the one it stands on, m.</summary>
        public const float Reach = 0.25f;
        const float CellSize = 16f;
        readonly IGroundSurface _base;
        readonly Dictionary<long, List<Deck>> _cells = new Dictionary<long, List<Deck>>();
        public readonly List<Deck> Decks;

        public LayeredGround(IGroundSurface terrain, List<Deck> decks)
        {
            _base = terrain; Decks = decks;
            foreach (Deck d in decks)
            {
                // the footprint's corners on the ground plane
                float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                for (int i = -1; i <= 1; i += 2)
                    for (int j = -1; j <= 1; j += 2)
                    {
                        Vec3 c = d.Top + d.AxisX * (i * d.HalfX) + d.AxisZ * (j * d.HalfZ);
                        minX = MathF.Min(minX, c.X); maxX = MathF.Max(maxX, c.X); minZ = MathF.Min(minZ, c.Z); maxZ = MathF.Max(maxZ, c.Z);
                    }
                for (int cx = (int)MathF.Floor(minX / CellSize); cx <= (int)MathF.Floor(maxX / CellSize); cx++)
                    for (int cz = (int)MathF.Floor(minZ / CellSize); cz <= (int)MathF.Floor(maxZ / CellSize); cz++)
                    {
                        long k = Key(cx, cz);
                        List<Deck> list;
                        if (!_cells.TryGetValue(k, out list)) _cells[k] = list = new List<Deck>();
                        list.Add(d);
                    }
            }
        }

        static long Key(int cx, int cz) { return ((long)cx << 32) ^ (uint)cz; }

        public float Sample(float x, float z, out Vec3 normal, out float grip) { return _base.Sample(x, z, out normal, out grip); }

        public float SampleAt(float x, float y, float z, out Vec3 normal, out float grip)
        {
            float h = _base.Sample(x, z, out normal, out grip);
            List<Deck> list;
            if (!_cells.TryGetValue(Key((int)MathF.Floor(x / CellSize), (int)MathF.Floor(z / CellSize)), out list)) return h;
            foreach (Deck d in list)
            {
                if (d.AxisY.Y < 0.3f) continue;
                // where the vertical line through (x, z) meets the deck's plane
                float hy = d.Top.Y - (d.AxisY.X * (x - d.Top.X) + d.AxisY.Z * (z - d.Top.Z)) / d.AxisY.Y;
                if (hy <= h || hy > y + Reach) continue;
                Vec3 p = new Vec3(x - d.Top.X, hy - d.Top.Y, z - d.Top.Z);
                if (MathF.Abs(Vec3.Dot(p, d.AxisX)) > d.HalfX || MathF.Abs(Vec3.Dot(p, d.AxisZ)) > d.HalfZ) continue;
                h = hy; normal = d.AxisY; grip = d.Grip;
            }
            return h;
        }
    }
}
