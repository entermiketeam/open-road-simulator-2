using System;

namespace CrashSim.SoftBodyPhysics
{
    /// <summary>
    /// Physics test specimens. These are laboratory rigs for verifying the solver, NOT game vehicles.
    /// Axes follow Unity: X right, Y up, Z forward (travel direction).
    /// </summary>
    public static class TestSpecimens
    {
        /// <summary>Chooses the material of a lattice beam from the Z index range it spans.</summary>
        public delegate BeamMaterial ZoneMaterial(int zLow, int zHigh);

        public static string LatticeId(int x, int y, int z) { return "L" + x + "_" + y + "_" + z; }

        /// <summary>
        /// Fully braced box lattice, centred on X and Z, resting on Y = 0, with collision triangles on its skin.
        /// </summary>
        public static SoftBody Lattice(string name, int nx, int ny, int nz, float spacing, float nodeMass,
            ZoneMaterial material, float friction = 0.6f)
        {
            SoftBody body = new SoftBody { Name = name };
            int part = body.Part("structure");
            int[,,] id = new int[nx, ny, nz];
            float x0 = -(nx - 1) * spacing * 0.5f, z0 = -(nz - 1) * spacing * 0.5f;

            for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                        id[x, y, z] = body.AddNode(new Vec3(x0 + x * spacing, y * spacing, z0 + z * spacing),
                            nodeMass, part, friction, LatticeId(x, y, z));

            // Each node is tied to all 26 neighbours: edges, face diagonals and body diagonals.
            for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                        for (int dz = 0; dz <= 1; dz++)
                            for (int dy = -1; dy <= 1; dy++)
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    if (dz == 0 && (dy < 0 || (dy == 0 && dx <= 0))) continue; // one of each +/- pair
                                    int jx = x + dx, jy = y + dy, jz = z + dz;
                                    if (jx < 0 || jx >= nx || jy < 0 || jy >= ny || jz >= nz) continue;
                                    BeamMaterial m = material(z, jz);
                                    body.AddBeam(id[x, y, z], id[jx, jy, jz], in m);
                                }

            // skin
            for (int y = 0; y + 1 < ny; y++)
                for (int x = 0; x + 1 < nx; x++)
                {
                    Quad(body, id[x, y, 0], id[x + 1, y, 0], id[x + 1, y + 1, 0], id[x, y + 1, 0]);
                    Quad(body, id[x, y, nz - 1], id[x + 1, y, nz - 1], id[x + 1, y + 1, nz - 1], id[x, y + 1, nz - 1]);
                }
            for (int z = 0; z + 1 < nz; z++)
                for (int x = 0; x + 1 < nx; x++)
                {
                    Quad(body, id[x, 0, z], id[x + 1, 0, z], id[x + 1, 0, z + 1], id[x, 0, z + 1]);
                    Quad(body, id[x, ny - 1, z], id[x + 1, ny - 1, z], id[x + 1, ny - 1, z + 1], id[x, ny - 1, z + 1]);
                }
            for (int z = 0; z + 1 < nz; z++)
                for (int y = 0; y + 1 < ny; y++)
                {
                    Quad(body, id[0, y, z], id[0, y + 1, z], id[0, y + 1, z + 1], id[0, y, z + 1]);
                    Quad(body, id[nx - 1, y, z], id[nx - 1, y + 1, z], id[nx - 1, y + 1, z + 1], id[nx - 1, y, z + 1]);
                }
            return body;
        }

        static void Quad(SoftBody body, int a, int b, int c, int d)
        {
            body.AddTriangle(a, b, c);
            body.AddTriangle(a, c, d);
        }

        public const int SledNx = 4, SledNy = 3, SledNz = 11;
        public const float SledSpacing = 0.4f;
        /// <summary>Lattice planes z >= this index form the crumple zone of the sled.</summary>
        public const int SledFrontStart = 8;
        /// <summary>Lattice planes z <= this index form the rear zone of the sled.</summary>
        public const int SledRearEnd = 2;

        /// <summary>Low, as if on rollers: the sled has no wheels and must not brake itself before the impact.</summary>
        public const float SledFriction = 0.1f;

        /// <summary>
        /// Crash sled: 1.2 x 0.8 x 4.0 m rig with a soft front zone, a stiff centre cell, a medium rear
        /// zone and a separate bumper bar held by brittle fasteners.
        /// </summary>
        public static SoftBody CrashSled(float totalMass = 1200f, float strength = 1f, string name = "crash_sled")
        {
            const float bumperNodeMass = 3f;
            float nodeMass = (totalMass - SledNx * bumperNodeMass) / (SledNx * SledNy * SledNz);
            BeamMaterial front = BeamMaterial.Ductile(8.0e5f, 120f, 7.0e3f * strength);
            BeamMaterial cell = BeamMaterial.Ductile(8.0e5f, 120f, 9.0e4f * strength);
            BeamMaterial rear = BeamMaterial.Ductile(8.0e5f, 120f, 1.6e4f * strength);
            front.Hardening = cell.Hardening = rear.Hardening = 0.4f;

            SoftBody body = Lattice(name, SledNx, SledNy, SledNz, SledSpacing, nodeMass,
                (lo, hi) => Math.Max(lo, hi) > SledFrontStart ? front : Math.Min(lo, hi) < SledRearEnd ? rear : cell,
                SledFriction);

            int bumper = body.Part("bumper");
            float zFront = (SledNz - 1) * SledSpacing * 0.5f + 0.12f;
            float x0 = -(SledNx - 1) * SledSpacing * 0.5f;
            int[] bar = new int[SledNx];
            for (int x = 0; x < SledNx; x++)
                bar[x] = body.AddNode(new Vec3(x0 + x * SledSpacing, SledSpacing, zFront), bumperNodeMass, bumper, SledFriction, "bumper" + x);

            BeamMaterial barSteel = BeamMaterial.Ductile(1.0e6f, 120f, 5.0e3f);
            for (int x = 0; x + 1 < SledNx; x++) body.AddBeam(bar[x], bar[x + 1], in barSteel);
            for (int x = 0; x + 2 < SledNx; x++) body.AddBeam(bar[x], bar[x + 2], in barSteel);

            // Each bar node hangs on fasteners to the front face: straight ones plus diagonal braces.
            BeamMaterial clip = BeamMaterial.Fastener(6.0e5f, 80f, 1.6e4f);
            for (int x = 0; x < SledNx; x++)
                for (int y = 0; y < SledNy; y++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int jx = x + dx;
                        if (jx < 0 || jx >= SledNx) continue;
                        body.AddBeam(bar[x], body.FindNode(LatticeId(jx, y, SledNz - 1)), in clip);
                    }
            return body;
        }

        /// <summary>Mean Z distance between two lattice planes of a body built by <see cref="Lattice"/>.</summary>
        public static float Span(SoftBody b, int nx, int ny, int zFrom, int zTo, int onlyX = -1)
        {
            float sum = 0; int n = 0;
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    if (onlyX >= 0 && x != onlyX) continue;
                    Vec3 d = b.Pos[b.FindNode(LatticeId(x, y, zTo))] - b.Pos[b.FindNode(LatticeId(x, y, zFrom))];
                    sum += d.Length; n++;
                }
            return sum / n;
        }
    }
}
