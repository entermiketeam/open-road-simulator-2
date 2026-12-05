using System;

namespace CrashSim.SoftBodyPhysics
{
    /// <summary>
    /// Terrain: a regular grid of heights, interpolated bilinearly. Everything below the surface is solid.
    /// It is also the surface the tyres roll on (<see cref="IGroundSurface"/>): hills, banked turns and
    /// road cambers come from its slope, and each cell carries a surface type with its own grip.
    /// </summary>
    public sealed class HeightField : StaticCollider, IGroundSurface
    {
        public readonly float X0, Z0, Cell;
        public readonly int Nx, Nz;
        /// <summary>Heights, row-major: H[iz * Nx + ix] is the height at (X0 + ix * Cell, Z0 + iz * Cell).</summary>
        public readonly float[] H;
        /// <summary>Surface type per grid point (index into <see cref="Grip"/>), or null for one surface everywhere.</summary>
        public byte[] Surface;
        /// <summary>Grip factor of each surface type, 1 = dry asphalt.</summary>
        public float[] Grip = { 1f };
        readonly float _inv;

        public HeightField(float x0, float z0, float cell, int nx, int nz, float[] heights, string name = "terrain")
        {
            if (heights == null || heights.Length != nx * nz) throw new ArgumentException("heightfield: wrong number of heights");
            if (nx < 2 || nz < 2 || !(cell > 0f)) throw new ArgumentException("heightfield: grid too small");
            X0 = x0; Z0 = z0; Cell = cell; Nx = nx; Nz = nz; H = heights; Name = name;
            _inv = 1f / cell;
        }

        /// <summary>A second collider over the same grid data (each world gets its own, the heights are shared).</summary>
        public HeightField Share()
        {
            return new HeightField(X0, Z0, Cell, Nx, Nz, H, Name) { Surface = Surface, Grip = Grip, Friction = Friction, Restitution = Restitution };
        }

        public float MaxX { get { return X0 + (Nx - 1) * Cell; } }
        public float MaxZ { get { return Z0 + (Nz - 1) * Cell; } }

        void Locate(float x, float z, out int ix, out int iz, out float tx, out float tz)
        {
            float fx = (x - X0) * _inv, fz = (z - Z0) * _inv;
            if (fx < 0f) fx = 0f; else if (fx > Nx - 1.001f) fx = Nx - 1.001f;
            if (fz < 0f) fz = 0f; else if (fz > Nz - 1.001f) fz = Nz - 1.001f;
            ix = (int)fx; iz = (int)fz; tx = fx - ix; tz = fz - iz;
        }

        public float Height(float x, float z)
        {
            int ix, iz; float tx, tz;
            Locate(x, z, out ix, out iz, out tx, out tz);
            int i = iz * Nx + ix;
            float h00 = H[i], h10 = H[i + 1], h01 = H[i + Nx], h11 = H[i + Nx + 1];
            return (h00 + (h10 - h00) * tx) * (1f - tz) + (h01 + (h11 - h01) * tx) * tz;
        }

        /// <summary>Height and outward unit normal of the interpolated surface.</summary>
        public float HeightNormal(float x, float z, out Vec3 normal)
        {
            int ix, iz; float tx, tz;
            Locate(x, z, out ix, out iz, out tx, out tz);
            int i = iz * Nx + ix;
            float h00 = H[i], h10 = H[i + 1], h01 = H[i + Nx], h11 = H[i + Nx + 1];
            float dx = ((h10 - h00) * (1f - tz) + (h11 - h01) * tz) * _inv;
            float dz = ((h01 - h00) * (1f - tx) + (h11 - h10) * tx) * _inv;
            float l = MathF.Sqrt(dx * dx + 1f + dz * dz);
            normal = new Vec3(-dx / l, 1f / l, -dz / l);
            return (h00 + (h10 - h00) * tx) * (1f - tz) + (h01 + (h11 - h01) * tx) * tz;
        }

        public byte SurfaceAt(float x, float z)
        {
            if (Surface == null) return 0;
            int ix = (int)MathF.Round((x - X0) * _inv), iz = (int)MathF.Round((z - Z0) * _inv);
            ix = ix < 0 ? 0 : ix >= Nx ? Nx - 1 : ix; iz = iz < 0 ? 0 : iz >= Nz ? Nz - 1 : iz;
            return Surface[iz * Nx + ix];
        }

        public float Sample(float x, float z, out Vec3 normal, out float grip)
        {
            float h = HeightNormal(x, z, out normal);
            byte s = SurfaceAt(x, z);
            grip = s < Grip.Length ? Grip[s] : 1f;
            return h;
        }

        public override bool Penetration(in Vec3 p, out Vec3 normal, out float depth)
        {
            float h = HeightNormal(p.X, p.Z, out normal);
            if (p.Y >= h) { depth = 0f; return false; }
            // distance to the tangent plane under the point
            depth = (h - p.Y) * normal.Y;
            return depth > 0f;
        }

        // A smooth terrain cannot poke between the nodes of a panel.
        public override bool NeedsSurfaceSamples { get { return false; } }

        public override void Advance(float dt) { }
    }
}
