using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Vehicles
{
    /// <summary>Surface materials of the body mesh. The renderer maps them to colours.</summary>
    public enum BodyMaterial : byte
    {
        Paint = 0, Glass = 1, Trim = 2, Bumper = 3, Headlight = 4, Taillight = 5,
        IndicatorFrontLeft = 6, IndicatorFrontRight = 7, IndicatorRearLeft = 8, IndicatorRearRight = 9,
        Hood = 10, Trunk = 11, Grille = 12, BedFloor = 13,
        Seat = 14, Dash = 15, Carpet = 16, Headliner = 17, DoorCard = 18, Gauge = 19,
        Chrome = 20,
        /// <summary>Clear outer lens of a lamp.</summary>
        Lens = 21,
        /// <summary>Polished reflector bowl inside a lamp.</summary>
        Reflector = 22,
        /// <summary>Dark plastic lamp housing (the bucket behind the lens).</summary>
        LampHousing = 23,
        /// <summary>Window seals and other soft black rubber.</summary>
        Rubber = 24,
        /// <summary>The dark cavity behind a grille.</summary>
        GrilleBack = 25,
        /// <summary>Gloss black plastic (grille bars and frames).</summary>
        GlossBlack = 26,
        MirrorGlass = 27,
        /// <summary>Daytime running light strip.</summary>
        Drl = 28,
        /// <summary>Radiator core seen through the grille.</summary>
        RadiatorCore = 29,
        /// <summary>Red tinted lens of a tail lamp.</summary>
        TailLens = 30,
        /// <summary>Satin silver plastic (grille slats, trim).</summary>
        Satin = 31,
        /// <summary>Infotainment / clock display.</summary>
        Screen = 32,
        /// <summary>Reversing lamp.</summary>
        ReverseLamp = 33,
        /// <summary>The red and the blue half of a police light bar.</summary>
        BeaconRed = 34, BeaconBlue = 35,
        // ---- interior surfaces (see VehicleInterior) ----
        /// <summary>Leather (seat facings, the steering wheel rim, armrests), its perforated centre panels, cloth seat facings.</summary>
        Leather = 36, LeatherPerforated = 37, Cloth = 38,
        /// <summary>Soft-touch grained dashboard skin, hard grained plastic, felt headliner, piano black and brushed aluminium trim.</summary>
        SoftDash = 39, HardPlastic = 40, Felt = 41, PianoBlack = 42, BrushedAlu = 43,
        /// <summary>Wood veneer, rubber floor mat, a stitched seam, seat belt webbing, the instrument cluster's dial faces.</summary>
        Wood = 44, FloorMat = 45, Stitch = 46, Webbing = 47, DialFace = 48,
    }

    /// <summary>
    /// The visible body of a car: a smooth surface lofted over the car's own side profile, roof line,
    /// belt line and plan shape, with wheel arches, windows, pillars, lamps and a grille.
    /// Every vertex is bound to the three nearest collision triangles of the physics structure
    /// (position inside the triangle plus height above it), so the surface follows the physics nodes
    /// exactly: it has no shape of its own once the structure bends.
    /// </summary>
    public sealed partial class VehicleVisual
    {
        /// <summary>Vertex positions of the undamaged car, xyz.</summary>
        public float[] Verts;
        public int[] Tris;
        /// <summary>One <see cref="BodyMaterial"/> per triangle.</summary>
        public byte[] Mat;
        /// <summary>Per triangle level of detail: 0 always drawn, 1 only up close (fine detail), 2 only further away (its simple stand-in).</summary>
        public byte[] Lod;
        /// <summary>First vertex of the detail added after the body kit (lamps, grille, seals); triangles before it are the original skin.</summary>
        public int ExtraStart;
        /// <summary>First vertex that is only needed up close; vertices from here to <see cref="InteriorStart"/> need not be skinned further away.</summary>
        public int DetailStart;
        /// <summary>Per vertex: three collision triangle indices.</summary>
        public int[] BindTri;
        /// <summary>Per vertex and bound triangle: b1, b2 (barycentric), height along the normal, weight.</summary>
        public float[] BindData;
        /// <summary>Vertex pairs drawn as panel gaps (door shut lines).</summary>
        public int[] Seams;
        /// <summary>Extra vertices the renderer reads: driver's eye, steering wheel hub, speedometer centre, tachometer centre.</summary>
        public int[] Anchors;
        /// <summary>First vertex of the interior; everything before it is the outer body.</summary>
        public int InteriorStart;
        /// <summary>Interior vertices found outside the body envelope when the model was built (must be 0).</summary>
        public int InteriorViolations;
        /// <summary>Per vertex: index of the door it moves with, or -1 for the body.</summary>
        public sbyte[] Region;
        /// <summary>Per door: the vertex at its outside handle (what the player clicks).</summary>
        public int[] Handles = new int[0];
        /// <summary>Where the driver sits (car frame, m): the driver's window opening is beside it.</summary>
        public float SeatX, SeatZ;

        const int Half = 13, Ring = 24;

        static float Eval(List<float[]> poly, float z)
        {
            if (z <= poly[0][0]) return poly[0][1];
            for (int i = 1; i < poly.Count; i++)
                if (z <= poly[i][0])
                {
                    float t = (z - poly[i - 1][0]) / Math.Max(1e-5f, poly[i][0] - poly[i - 1][0]);
                    return poly[i - 1][1] + (poly[i][1] - poly[i - 1][1]) * t;
                }
            return poly[poly.Count - 1][1];
        }

        /// <summary>Corner cutting: turns the key points into a rounded line.</summary>
        static List<float[]> Smooth(List<float[]> p, int iterations)
        {
            for (int it = 0; it < iterations; it++)
            {
                List<float[]> o = new List<float[]> { p[0] };
                for (int i = 0; i + 1 < p.Count; i++)
                {
                    o.Add(new[] { p[i][0] * 0.75f + p[i + 1][0] * 0.25f, p[i][1] * 0.75f + p[i + 1][1] * 0.25f });
                    o.Add(new[] { p[i][0] * 0.25f + p[i + 1][0] * 0.75f, p[i][1] * 0.25f + p[i + 1][1] * 0.75f });
                }
                o.Add(p[p.Count - 1]);
                p = o;
            }
            return p;
        }

        static float SmoothStep(float a, float b, float x)
        {
            float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        public static VehicleVisual Build(Vehicle car)
        {
            VehicleSpec spec = car.Spec;
            Station[] st = spec.Stations;
            int n = st.Length;
            float hw = spec.Width * 0.5f;

            // ---- side profile from the car's own stations ----
            List<float[]> top = new List<float[]>(), belt = new List<float[]>();
            List<float> pillars = new List<float>();
            float cabinFront = 0f, cabinRear = 0f, bedFront = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                Station s = st[i];
                if (s.Kind == StationKind.Cabin)
                {
                    bool first = i == 0 || st[i - 1].Kind != StationKind.Cabin, last = i == n - 1 || st[i + 1].Kind != StationKind.Cabin;
                    if (first) { top.Add(new[] { s.Z - 0.02f, spec.BeltY + 0.03f }); cabinRear = s.Z; }
                    top.Add(new[] { s.Z + s.RoofShift, s.TopY });
                    if (last) { top.Add(new[] { s.Z + 0.22f, spec.BeltY + 0.05f }); cabinFront = s.Z; }
                    if (!first && !last && (pillars.Count == 0 || s.Z - pillars[pillars.Count - 1] > 0.9f)) pillars.Add(s.Z);
                    belt.Add(new[] { s.Z, spec.BeltY });
                }
                else
                {
                    top.Add(new[] { s.Z, s.TopY });
                    belt.Add(new[] { s.Z, s.Kind == StationKind.Bed ? s.TopY : s.TopY - 0.06f });
                    if (s.Kind == StationKind.Bed) bedFront = s.Z;
                }
            }
            top.Sort((a, b) => a[0].CompareTo(b[0]));
            for (int i = 1; i < top.Count; i++) if (top[i][0] < top[i - 1][0] + 0.03f) top[i][0] = top[i - 1][0] + 0.03f;
            top = Smooth(top, 2);
            belt = Smooth(belt, 1);

            float zRear = st[0].Z, zFront = st[n - 1].Z, zMin = zRear - 0.22f, zMax = zFront + 0.24f;
            int sections = (int)MathF.Ceiling((zMax - zMin) / 0.085f) + 1;
            float arch = spec.WheelRadius + 0.1f;

            List<float> verts = new List<float>();
            List<int> tris = new List<int>();
            List<byte> mats = new List<byte>();
            List<sbyte> region = new List<sbyte>();
            // vertex ranges that belong to a door (interior trim, handles): start, end, door
            List<int[]> doorRanges = new List<int[]>();
            float[] secZ = new float[sections], secG = new float[sections];
            bool[] secBed = new bool[sections];
            bool[] archVert = new bool[sections * Ring];

            for (int s = 0; s < sections; s++)
            {
                float z = zMin + (zMax - zMin) * s / (sections - 1);
                float zc = Math.Clamp(z, zRear, zFront);
                // rounded nose and tail: narrower in plan, lower on top, tucked up underneath
                float e = Math.Clamp(Math.Min(z - zMin, zMax - z) / 0.42f, 0f, 1f);
                float round = MathF.Sqrt(1f - (1f - e) * (1f - e));
                float w = hw * (0.8f + 0.2f * round);
                float yb = spec.FloorY + (1f - round) * 0.1f;
                float yBelt = Eval(belt, zc), yTop = Eval(top, zc);
                bool bed = zc <= bedFront + 0.02f && z > zRear - 0.04f; // behind that the tailgate closes the bed
                float g = bed ? 0f : SmoothStep(0.06f, 0.2f, yTop - yBelt);
                yTop = yb + (yTop - yb) * (0.86f + 0.14f * round);
                yBelt = Math.Min(yBelt, yTop);
                float yMid = yb + (yBelt - yb) * 0.55f, wr = w * 0.74f, bedFloor = yb + 0.22f;
                secZ[s] = z; secG[s] = g; secBed[s] = bed;

                float[] px = new float[Half], py = new float[Half];
                px[0] = 0f; py[0] = yb;
                px[1] = 0.55f * w; py[1] = yb;
                px[2] = 0.9f * w; py[2] = yb + 0.02f;
                px[3] = w; py[3] = yb + 0.12f;
                px[4] = w; py[4] = yMid;
                px[5] = 0.985f * w; py[5] = yBelt - 0.08f;
                px[6] = 0.95f * w; py[6] = yBelt;
                if (bed)
                {
                    px[7] = 0.93f * w; py[7] = yBelt + 0.02f;
                    px[8] = 0.87f * w; py[8] = yBelt + 0.02f;
                    px[9] = 0.86f * w; py[9] = bedFloor + 0.02f;
                    px[10] = 0.5f * w; py[10] = bedFloor;
                    px[11] = 0.2f * w; py[11] = bedFloor;
                    px[12] = 0f; py[12] = bedFloor;
                }
                else
                {
                    // flat lid (hood / boot) and greenhouse (windows + roof), blended by how tall the cabin is here
                    float[] lx = { 0.88f * w, 0.7f * w, 0.5f * w, 0.3f * w, 0.12f * w, 0f };
                    float[] ly = { yBelt + (yTop - yBelt) * 0.6f, yTop - 0.02f, yTop - 0.005f, yTop, yTop + 0.008f, yTop + 0.01f };
                    float[] gx = { 0.93f * w, (0.93f * w + wr) * 0.5f, wr, wr * 0.85f, wr * 0.45f, 0f };
                    float[] gy = { yBelt + 0.02f, (yBelt + yTop) * 0.5f, yTop - 0.07f, yTop - 0.02f, yTop, yTop + 0.005f };
                    for (int j = 0; j < 6; j++) { px[7 + j] = lx[j] + (gx[j] - lx[j]) * g; py[7 + j] = ly[j] + (gy[j] - ly[j]) * g; }
                }

                for (int k = 0; k < Ring; k++)
                {
                    int j = k <= 12 ? k : Ring - k;
                    float x = k <= 12 ? px[j] : -px[j], y = py[j];
                    // wheel arch: the side skin is cut back into a recessed, dark wheel well
                    if (j >= 2 && j <= 6)
                        foreach (float axle in new[] { spec.FrontAxleZ, spec.RearAxleZ })
                        {
                            float dz = z - axle, dy = y - spec.WheelRadius;
                            if (dz * dz + dy * dy < arch * arch) { x *= 0.78f; archVert[s * Ring + k] = true; }
                        }
                    // the skin of a door moves with the door
                    sbyte rg = -1;
                    if (j >= 3 && j <= 9 && !archVert[s * Ring + k])
                        foreach (DoorInfo d in car.Doors)
                            if ((d.Left ? x < 0f : x > 0f) && z > d.ZRear && z < d.ZFront && y >= d.YBottom - 0.04f && y <= d.YTop + 0.06f) rg = (sbyte)d.Index;
                    region.Add(rg);
                    verts.Add(x); verts.Add(y); verts.Add(z);
                }
            }

            Func<float, bool> isPillar = z => { foreach (float p in pillars) if (MathF.Abs(z - p) < 0.05f) return true; return false; };

            for (int s = 0; s + 1 < sections; s++)
            {
                float zm = (secZ[s] + secZ[s + 1]) * 0.5f, gm = (secG[s] + secG[s + 1]) * 0.5f;
                float zcm = Math.Clamp(zm, zRear, zFront);
                float slope = MathF.Abs(Eval(top, zcm + 0.05f) - Eval(top, zcm - 0.05f)) / 0.1f;
                float end = Math.Min(zm - zMin, zMax - zm);
                for (int k = 0; k < Ring; k++)
                {
                    int k2 = (k + 1) % Ring;
                    int ja = k <= 12 ? k : Ring - k, jb = k2 <= 12 ? k2 : Ring - k2;
                    int jmin = Math.Min(ja, jb), jmax = Math.Max(ja, jb);
                    int a = s * Ring + k, b = s * Ring + k2, c = (s + 1) * Ring + k2, d = (s + 1) * Ring + k;
                    int inArch = (archVert[a] ? 1 : 0) + (archVert[b] ? 1 : 0) + (archVert[c] ? 1 : 0) + (archVert[d] ? 1 : 0);

                    BodyMaterial m = BodyMaterial.Paint;
                    if (inArch >= 3) m = BodyMaterial.Trim;
                    else if (jmax <= 2) m = BodyMaterial.Trim;
                    else if (end < 0.3f && jmax <= 4) m = BodyMaterial.Bumper;
                    else if (secBed[s] && secBed[s + 1]) m = jmin >= 8 ? BodyMaterial.BedFloor : BodyMaterial.Paint;
                    else if (gm > 0.55f)
                    {
                        if (jmin >= 7 && jmax <= 9) m = !isPillar(zm) && slope <= 0.6f ? BodyMaterial.Glass : BodyMaterial.Paint;
                        else if (jmin >= 10 && slope > 0.3f) m = BodyMaterial.Glass; // windscreen, rear window
                    }
                    else if (jmin >= 7 && gm < 0.05f) m = zm > cabinFront ? BodyMaterial.Hood : zm < cabinRear ? BodyMaterial.Trunk : BodyMaterial.Paint;

                    tris.Add(a); tris.Add(b); tris.Add(c); mats.Add((byte)m);
                    tris.Add(a); tris.Add(c); tris.Add(d); mats.Add((byte)m);
                }
            }

            // lofted skin only: what the panel gaps and window seals are found on
            int loftTris = mats.Count;
            // ---- nose and tail faces: lamps, grille, lower valance ----
            // per end (0 tail, 1 nose): the first vertex of the inner ring, the face's centre height, the first band triangle per ring step
            int[] capInner = new int[2];
            float[] capCy = new float[2];
            int[,] capBand = new int[2, Ring];
            for (int endIndex = 0; endIndex < 2; endIndex++)
            {
                bool front = endIndex == 1;
                int s = front ? sections - 1 : 0;
                float dir = front ? 1f : -1f, cy = 0f;
                for (int k = 0; k < Ring; k++) cy += verts[(s * Ring + k) * 3 + 1] / Ring;
                int inner = verts.Count / 3;
                capInner[endIndex] = inner; capCy[endIndex] = cy;
                for (int k = 0; k < Ring; k++)
                {
                    int o = (s * Ring + k) * 3;
                    verts.Add(verts[o] * 0.62f); verts.Add(cy + (verts[o + 1] - cy) * 0.62f); verts.Add(verts[o + 2] + dir * 0.035f);
                }
                int centre = verts.Count / 3;
                verts.Add(0f); verts.Add(cy); verts.Add(secZ[s] + dir * 0.045f);
                for (int k = 0; k < Ring; k++)
                {
                    int k2 = (k + 1) % Ring;
                    int ja = k <= 12 ? k : Ring - k, jb = k2 <= 12 ? k2 : Ring - k2;
                    int jmin = Math.Min(ja, jb), jmax = Math.Max(ja, jb);
                    bool right = k < 12;
                    BodyMaterial band, fan;
                    if (jmax <= 3) { band = BodyMaterial.Bumper; fan = jmax <= 2 ? BodyMaterial.Bumper : front ? BodyMaterial.Grille : BodyMaterial.Paint; }
                    else if (jmax <= 6)
                    {
                        // road cars carry their indicators inside the lamp units (built later); a stock car has them as decals here
                        if (jmin == 3 && !spec.Racing) band = BodyMaterial.Bumper;
                        else if (jmin == 3) band = front ? (right ? BodyMaterial.IndicatorFrontRight : BodyMaterial.IndicatorFrontLeft) : (right ? BodyMaterial.IndicatorRearRight : BodyMaterial.IndicatorRearLeft);
                        else band = front ? BodyMaterial.Headlight : BodyMaterial.Taillight;
                        fan = front ? BodyMaterial.Grille : BodyMaterial.Paint;
                    }
                    else { band = BodyMaterial.Paint; fan = band; }
                    int a = s * Ring + k, b = s * Ring + k2, c = inner + k2, d = inner + k;
                    capBand[endIndex, k] = mats.Count;
                    tris.Add(a); tris.Add(b); tris.Add(c); mats.Add((byte)band);
                    tris.Add(a); tris.Add(c); tris.Add(d); mats.Add((byte)band);
                    // the nose's middle is built later as a real fascia with a grille opening in it
                    if (!front) { tris.Add(d); tris.Add(c); tris.Add(centre); mats.Add((byte)fan); }
                }
            }

            Mesh mesh = new Mesh(verts, tris, mats);
            FrontStyle style = StyleFor(spec);

            // ---- door mirrors: a stalk, a rounded housing (body colour on road cars) and the glass ----
            // each is bound to its own physical part (VehicleFactory.BuildMirrors), so it goes where that part goes
            List<int[]> mirrorRanges = new List<int[]>();
            foreach (float side in new[] { -1f, 1f })
            {
                int mStart = mesh.Count;
                Mirror(mesh, spec, side, hw, cabinFront);
                mirrorRanges.Add(new[] { mStart, mesh.Count, side < 0f ? MirrorRegion : MirrorRegion + 1 });
            }

            // ---- outside door handles: a dark finger pocket in the skin and a chrome pull handle over it ----
            int[] handleAt = new int[car.Doors.Count];
            foreach (DoorInfo d in car.Doors)
            {
                float side = d.Left ? -1f : 1f;
                int start = verts.Count / 3;
                float hx = side * hw * 0.985f, hy = spec.BeltY - 0.1f, hz = d.ZRear + 0.15f;
                Box(verts, tris, mats, BodyMaterial.Trim, hx + side * 0.004f, hy, hz, 0.004f, 0.026f, 0.085f, 0f);
                Box(verts, tris, mats, style.HandleChrome ? BodyMaterial.Chrome : BodyMaterial.GlossBlack, hx + side * 0.026f, hy, hz, 0.01f, 0.013f, 0.075f, 0f);
                foreach (float e in new[] { -0.058f, 0.058f })
                    Box(verts, tris, mats, BodyMaterial.Trim, hx + side * 0.014f, hy, hz + e, 0.012f, 0.008f, 0.008f, 0f);
                doorRanges.Add(new[] { start, verts.Count / 3, d.Index });
            }

            // ---- body kit ----
            BuildKit(spec, verts, tris, mats, st, top, cabinFront, cabinRear, hw, arch);

            // ---- the nose and tail in detail: fascia with a real grille opening, lamp units with lenses and reflectors ----
            mesh.Sync();
            int extraStart = verts.Count / 3;
            NoseFace face = new NoseFace
            {
                Ring0 = (sections - 1) * Ring, Inner = capInner[1], Cy = capCy[1], ZRing = secZ[sections - 1], Dir = 1f,
            };
            // stand-ins drawn only further away: the flat front lamp bands (a lamp unit replaces each one up close)
            if (!spec.Racing)
                foreach (int end in new[] { 0, 1 })
                    foreach (int k in new[] { 4, 5, Ring - 6, Ring - 5 })
                    {
                        mesh.L[capBand[end, k]] = 2; mesh.L[capBand[end, k] + 1] = 2;
                    }
            Fascia(mesh, spec, style, face);
            int detailStart = verts.Count / 3;
            mesh.SetLod(1);
            Grille(mesh, spec, style, face);
            if (!spec.Racing)
            {
                LampUnit(mesh, style, face, true);
                LampUnit(mesh, style, face, false);
                NoseFace tail = new NoseFace { Ring0 = 0, Inner = capInner[0], Cy = capCy[0], ZRing = secZ[0], Dir = -1f };
                LampUnit(mesh, style, tail, true);
                LampUnit(mesh, style, tail, false);
            }
            Seals(mesh, style, loftTris, sections * Ring, region, doorRanges);
            Wipers(mesh, spec, top, cabinFront, hw);
            mesh.SetLod(0);

            int violations = 0;
            int[] anchors;
            float driverSeatX = 0f, driverSeatZ = 0f;

            // ---- interior: real geometry inside the shell, bound to the same physics nodes ----
            int firstInterior = verts.Count / 3;
            {
                float roofY = 0f, roofRearZ = 0f, roofFrontZ = 0f;
                foreach (Station s in st) if (s.Kind == StationKind.Cabin) { roofY = Math.Max(roofY, s.TopY); }
                bool gotRear = false;
                foreach (Station s in st) if (s.Kind == StationKind.Cabin) { if (!gotRear) { roofRearZ = s.Z + s.RoofShift; gotRear = true; } roofFrontZ = s.Z + s.RoofShift; }
                float fy = spec.FloorY + 0.05f, H = roofY - spec.FloorY, cabLen = cabinFront - cabinRear;
                float seatX = hw * 0.42f, seatZ = cabinFront - 0.72f;
                driverSeatX = -seatX; driverSeatZ = seatZ;
                bool bench = spec.Carburettor && !spec.Racing; // the old pickup has a single bench seat
                bool rearSeats = cabLen >= 1.75f && !spec.Racing;
                // a 2+2 coupe's rear bench sits under a sloping rear window: its backrest is cut down to fit under the glass
                float rearSeatZ = cabinFront - 0.72f - 0.82f;

                // floor carpet and headliner
                // everything low and wide stays clear of the wheel housings, which cut into the cabin
                float doorRear = Math.Max(cabinRear + 0.12f, spec.RearAxleZ + arch + 0.06f), doorFront = Math.Min(cabinFront, spec.FrontAxleZ - arch - 0.06f);
                Quad(verts, tris, mats, BodyMaterial.Carpet, -hw * 0.74f, fy, cabinRear + 0.06f, hw * 0.74f, fy, cabinFront + 0.16f);
                float linerY = roofY - 0.085f, lw = hw * 0.74f * 0.8f;
                // a short cab rounds its roof off sooner: keep the headliner under it at both ends
                linerY = MathF.Min(linerY, MathF.Min(Eval(top, roofRearZ + 0.1f), Eval(top, roofFrontZ - 0.1f)) - 0.035f);
                Quad(verts, tris, mats, BodyMaterial.Headliner, -lw, linerY, roofRearZ + 0.1f, lw, linerY, roofFrontZ - 0.1f);

                // front seats (or one bench): cushion, reclined backrest, head restraints
                float cushionTop = fy + 0.2f * H, backTop = fy + 0.64f * H;
                // the seat backs and head restraints must stay under the roof line where they stand
                float headroom = Eval(top, Math.Clamp(seatZ - 0.47f, zRear, zFront)) - 0.06f;
                if (backTop + 0.13f * H > headroom) backTop = headroom - 0.13f * H;
                float[] xs = bench ? new[] { 0f } : spec.Racing ? new[] { -seatX } : new[] { -seatX, seatX };
                float cushionHalf = bench ? hw * 0.72f : hw * 0.27f;
                foreach (float x in xs)
                {
                    Box(verts, tris, mats, BodyMaterial.Seat, x, (fy + 0.06f + cushionTop) * 0.5f, seatZ, cushionHalf, (cushionTop - fy - 0.06f) * 0.5f, 0.25f, 0f);
                    Box(verts, tris, mats, BodyMaterial.Seat, x, (cushionTop + backTop) * 0.5f, seatZ - 0.3f, cushionHalf * 0.94f, (backTop - cushionTop) * 0.5f, 0.06f, -0.16f);
                }
                foreach (float x in spec.Racing ? new[] { -seatX } : new[] { -seatX, seatX })
                    Box(verts, tris, mats, BodyMaterial.Seat, x, backTop + 0.07f * H, seatZ - 0.38f, hw * 0.13f, 0.06f * H, 0.045f, -0.1f);
                if (spec.Racing)
                {
                    // racing bucket: side bolsters; roll cage: main hoop, halo bars, door bars on the driver's side
                    foreach (float bx in new[] { -seatX - hw * 0.24f, -seatX + hw * 0.24f })
                        Box(verts, tris, mats, BodyMaterial.Seat, bx, (cushionTop + backTop) * 0.5f, seatZ - 0.22f, 0.025f, (backTop - cushionTop) * 0.5f, 0.12f, -0.16f);
                    float cageTop = roofY - 0.13f, hoopZ = seatZ - 0.5f, postX = hw * 0.58f;
                    foreach (float px in new[] { -postX, postX })
                    {
                        Box(verts, tris, mats, BodyMaterial.Chrome, px, (fy + cageTop) * 0.5f, hoopZ, 0.022f, (cageTop - fy) * 0.5f, 0.022f, 0f);
                        Box(verts, tris, mats, BodyMaterial.Chrome, px, cageTop, (hoopZ + roofFrontZ - 0.15f) * 0.5f, 0.022f, 0.022f, (roofFrontZ - 0.15f - hoopZ) * 0.5f, 0f);
                    }
                    Box(verts, tris, mats, BodyMaterial.Chrome, 0f, cageTop, hoopZ, postX, 0.022f, 0.022f, 0f);
                    for (int bar = 0; bar < 3; bar++)
                        Box(verts, tris, mats, BodyMaterial.Chrome, -hw * 0.78f, fy + 0.18f + bar * 0.13f, seatZ + 0.05f, 0.022f, 0.022f, 0.55f, 0f);
                }
                float rearBackTop = backTop;
                if (rearSeats)
                {
                    // the backrest leans back to about 0.33 m behind the cushion's middle: keep its top under the roof there
                    rearBackTop = MathF.Min(backTop, Eval(top, Math.Clamp(rearSeatZ - 0.36f, zRear, zFront)) - 0.1f);
                    if (rearBackTop < cushionTop + 0.22f) rearSeats = false;      // no room for anyone: a parcel shelf instead
                }
                if (rearSeats)
                {
                    float rz = rearSeatZ;
                    Box(verts, tris, mats, BodyMaterial.Seat, 0f, (fy + 0.06f + cushionTop) * 0.5f, rz, hw * 0.7f, (cushionTop - fy - 0.06f) * 0.5f, 0.24f, 0f);
                    Box(verts, tris, mats, BodyMaterial.Seat, 0f, (cushionTop + rearBackTop) * 0.5f - 0.02f, rz - 0.27f, hw * 0.68f, (rearBackTop - cushionTop) * 0.5f - 0.02f, 0.06f, -0.2f);
                }

                // bulkhead between the cabin and the engine bay, so the engine is not visible from the seats
                Box(verts, tris, mats, BodyMaterial.Dash, 0f, (fy + spec.BeltY) * 0.5f, cabinFront + 0.17f, hw * 0.74f, (spec.BeltY - fy) * 0.5f, 0.012f, 0f);
                // dashboard with instrument binnacle and two dials, centre console with the gear lever
                float dashTop = spec.BeltY - 0.03f, dashZ = cabinFront + 0.02f;
                // the dashboard runs from door to door; its top runs forward into the base of the windscreen (the defroster
                // panel), and a kick panel at each end closes it down to the floor against the body side - no gap anywhere
                // between the dash, the screen, the pillars and the bulkhead
                Box(verts, tris, mats, BodyMaterial.Dash, 0f, dashTop - 0.13f, dashZ, hw * 0.91f, 0.13f, 0.15f, 0f);
                {
                    float screenZ = cabinFront + 0.26f, screenY = Math.Min(spec.BeltY + 0.06f, Eval(top, screenZ) - 0.02f);
                    // a trapezoid: full width at the dash, narrowing to the screen's base as the body tapers in above the belt
                    float beltAt = Eval(belt, Math.Clamp(screenZ, zRear, zFront)), topAt = Eval(top, Math.Clamp(screenZ, zRear, zFront));
                    float tFront = Math.Clamp((screenY - beltAt) / Math.Max(0.05f, topAt - 0.07f - beltAt), 0f, 1f);
                    float wFront = hw * (0.93f + (0.74f - 0.93f) * tFront) - 0.04f, wBack = hw * 0.88f;
                    {
                        int o0 = verts.Count / 3;
                        verts.Add(-wBack); verts.Add(dashTop); verts.Add(dashZ + 0.14f);
                        verts.Add(wBack); verts.Add(dashTop); verts.Add(dashZ + 0.14f);
                        verts.Add(wFront); verts.Add(screenY); verts.Add(screenZ);
                        verts.Add(-wFront); verts.Add(screenY); verts.Add(screenZ);
                        tris.Add(o0); tris.Add(o0 + 1); tris.Add(o0 + 2); mats.Add((byte)BodyMaterial.Dash);
                        tris.Add(o0); tris.Add(o0 + 2); tris.Add(o0 + 3); mats.Add((byte)BodyMaterial.Dash);
                    }
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        float z0 = dashZ - 0.15f, z1 = Math.Min(cabinFront + 0.2f, doorFront - 0.02f);
                        if (z1 > z0) Box(verts, tris, mats, BodyMaterial.Dash, sx * hw * 0.905f, (fy + dashTop) * 0.5f, (z0 + z1) * 0.5f, 0.012f, (dashTop - fy) * 0.5f, (z1 - z0) * 0.5f, 0f);
                    }
                }
                Box(verts, tris, mats, BodyMaterial.Dash, -seatX, dashTop + 0.035f, dashZ - 0.06f, 0.2f, 0.045f, 0.07f, 0f);
                float dialZ = dashZ - 0.135f, dialY = dashTop + 0.035f;
                foreach (float dx in new[] { -0.09f, 0.09f })
                    QuadZ(verts, tris, mats, BodyMaterial.Gauge, -seatX + dx - 0.065f, dialY - 0.038f, -seatX + dx + 0.065f, dialY + 0.038f, dialZ);
                if (!bench) Box(verts, tris, mats, BodyMaterial.Dash, 0f, fy + 0.13f, seatZ + 0.12f, 0.1f, 0.13f, 0.5f, 0f);
                Box(verts, tris, mats, BodyMaterial.Dash, 0f, dashTop - 0.32f, dashZ - 0.1f, 0.13f, 0.12f, 0.06f, 0f); // centre stack
                float leverX = bench ? 0.02f : 0f, leverY = bench ? fy : fy + 0.26f;
                // the gear lever itself moves (the renderer draws it from anchor 4); here only its surround
                Box(verts, tris, mats, BodyMaterial.Trim, leverX, leverY + 0.006f, seatZ + 0.3f, 0.06f, 0.006f, 0.075f, 0f);
                Box(verts, tris, mats, BodyMaterial.GlossBlack, leverX, leverY + 0.0125f, seatZ + 0.3f, 0.066f, 0.0015f, 0.081f, 0f);

                // door cards with armrests, on both sides, front and (if any) rear doors
                float doorY0 = fy + 0.04f, doorY1 = spec.BeltY - 0.03f, cardX = hw * 0.9f;
                if (car.Doors.Count == 0)
                    foreach (float side in new[] { -1f, 1f })
                    {
                        // a finely divided panel, so it follows every dent of the door it is fixed to
                        Sheet(verts, tris, mats, BodyMaterial.DoorCard, side * cardX, doorY0, doorRear, doorY1, doorFront);
                        if (!spec.Racing) Box(verts, tris, mats, BodyMaterial.Dash, side * (cardX - 0.04f), fy + 0.3f * H, seatZ + 0.05f, 0.03f, 0.025f, 0.14f, 0f);
                    }
                foreach (DoorInfo d in car.Doors)
                {
                    // each door carries its own trim panel and armrest, so they swing open with it
                    float side = d.Left ? -1f : 1f;
                    float z0 = d.ZRear + 0.05f, z1 = d.ZFront - 0.06f, y0 = doorY0;
                    foreach (float axle in new[] { spec.FrontAxleZ, spec.RearAxleZ })
                    {
                        // keep clear of the wheel housing that cuts into the cabin behind a rear door
                        float dz = axle < z0 ? z0 - axle : axle > z1 ? axle - z1 : 0f;
                        if (dz < arch + 0.02f) y0 = MathF.Max(y0, spec.WheelRadius + MathF.Sqrt(MathF.Max(0f, (arch + 0.02f) * (arch + 0.02f) - dz * dz)) + 0.03f);
                    }
                    if (y0 > doorY1 - 0.08f) continue;
                    int start = verts.Count / 3;
                    Sheet(verts, tris, mats, BodyMaterial.DoorCard, side * cardX, y0, z0, doorY1, z1);
                    float armZ = d.Front ? seatZ + 0.05f : seatZ - 0.8f, armY = MathF.Max(fy + 0.3f * H, y0 + 0.04f);
                    if (armZ - 0.14f > z0 && armZ + 0.14f < z1 && armY < doorY1 - 0.03f)
                        Box(verts, tris, mats, BodyMaterial.Dash, side * (cardX - 0.04f), armY, armZ, 0.03f, 0.025f, 0.14f, 0f);
                    doorRanges.Add(new[] { start, verts.Count / 3, d.Index });
                }

                // dashboard detail: a soft upper pad, air vents with real louvres, a display and the radio, a glovebox lid
                {
                    float faceZ = dashZ - 0.152f;
                    Box(verts, tris, mats, BodyMaterial.Dash, 0f, dashTop - 0.012f, dashZ + 0.02f, hw * 0.8f, 0.014f, 0.13f, 0f);
                    float[] ventX = spec.Racing ? new[] { seatX * 0.2f } : new[] { -hw * 0.62f, -0.075f, 0.075f, hw * 0.62f };
                    foreach (float vx in ventX)
                    {
                        Box(verts, tris, mats, BodyMaterial.Trim, vx, dashTop - 0.075f, faceZ - 0.002f, 0.055f, 0.032f, 0.006f, 0f);
                        for (int l = 0; l < 4; l++)
                            Box(verts, tris, mats, BodyMaterial.Satin, vx, dashTop - 0.1f + l * 0.016f, faceZ - 0.01f, 0.05f, 0.0025f, 0.006f, 0.35f);
                    }
                    if (!spec.Racing && !bench)
                    {
                        Box(verts, tris, mats, BodyMaterial.GlossBlack, 0f, dashTop - 0.17f, dashZ - 0.161f, 0.105f, 0.05f, 0.004f, 0f);
                        QuadZ(verts, tris, mats, BodyMaterial.Screen, -0.095f, dashTop - 0.212f, 0.095f, dashTop - 0.128f, dashZ - 0.166f);
                        for (int kb = 0; kb < 5; kb++)
                            Box(verts, tris, mats, BodyMaterial.Satin, -0.08f + kb * 0.04f, dashTop - 0.245f, dashZ - 0.166f, 0.012f, 0.008f, 0.006f, 0f);
                        // the glovebox lid's shut line and its latch
                        Box(verts, tris, mats, BodyMaterial.Trim, seatX, dashTop - 0.2f, faceZ - 0.003f, hw * 0.24f, 0.003f, 0.004f, 0f);
                        Box(verts, tris, mats, BodyMaterial.Satin, seatX, dashTop - 0.16f, faceZ - 0.005f, 0.035f, 0.008f, 0.005f, 0f);
                    }
                    else if (bench)
                    {
                        // the old pickup: a chrome-ringed radio in a painted dash
                        Box(verts, tris, mats, BodyMaterial.Chrome, 0f, dashTop - 0.12f, faceZ - 0.006f, 0.09f, 0.03f, 0.006f, 0f);
                        QuadZ(verts, tris, mats, BodyMaterial.Gauge, -0.06f, dashTop - 0.13f, 0.06f, dashTop - 0.11f, faceZ - 0.013f);
                    }
                    if (spec.Racing)
                    {
                        // switch panel with toggles on the stock car's dash
                        Box(verts, tris, mats, BodyMaterial.Satin, seatX * 0.15f, dashTop - 0.18f, faceZ - 0.006f, 0.12f, 0.05f, 0.006f, 0f);
                        for (int kb = 0; kb < 6; kb++)
                            Box(verts, tris, mats, kb % 3 == 0 ? BodyMaterial.IndicatorFrontLeft : BodyMaterial.Trim, seatX * 0.15f - 0.09f + kb * 0.036f, dashTop - 0.18f, faceZ - 0.016f, 0.006f, 0.012f, 0.01f, 0f);
                    }
                }
                // centre console: cup holders, a handbrake lever, a storage lid with a stitched edge
                if (!bench && !spec.Racing)
                {
                    float cz = seatZ + 0.12f, consoleTop = fy + 0.26f;
                    foreach (float dz in new[] { 0.22f, 0.32f })
                        Box(verts, tris, mats, BodyMaterial.Trim, 0f, consoleTop + 0.001f, cz + dz, 0.04f, 0.002f, 0.04f, 0f);
                    // the slot the handbrake lever (drawn from anchor 5) rises out of
                    Box(verts, tris, mats, BodyMaterial.GrilleBack, 0.035f, consoleTop + 0.001f, cz - 0.08f, 0.02f, 0.002f, 0.12f, 0f);
                    Box(verts, tris, mats, BodyMaterial.Seat, 0f, consoleTop + 0.012f, cz - 0.32f, 0.095f, 0.014f, 0.16f, 0f);
                }
                // front seats: side bolsters on the cushion and the backrest, a darker insert down the middle
                if (!bench && !spec.Racing)
                    foreach (float x in new[] { -seatX, seatX })
                    {
                        foreach (float bx in new[] { x - hw * 0.235f, x + hw * 0.235f })
                        {
                            Box(verts, tris, mats, BodyMaterial.DoorCard, bx, cushionTop + 0.012f, seatZ, 0.03f, 0.03f, 0.23f, 0f);
                            Box(verts, tris, mats, BodyMaterial.DoorCard, bx, (cushionTop + backTop) * 0.5f, seatZ - 0.27f, 0.03f, (backTop - cushionTop) * 0.46f, 0.05f, -0.16f);
                        }
                        Box(verts, tris, mats, BodyMaterial.DoorCard, x, (cushionTop + backTop) * 0.5f, seatZ - 0.235f, hw * 0.12f, (backTop - cushionTop) * 0.4f, 0.006f, -0.16f);
                    }
                // door cards: pull handle, window switches and a speaker grille on every door that has a card
                foreach (DoorInfo d in car.Doors)
                {
                    float side = d.Left ? -1f : 1f, z0 = d.ZRear + 0.05f, z1 = d.ZFront - 0.06f;
                    if (z1 - z0 < 0.45f) continue;
                    int start = verts.Count / 3;
                    float x = side * (cardX - 0.012f), armY = fy + 0.3f * H;
                    if (armY + 0.16f < doorY1)
                    {
                        Box(verts, tris, mats, BodyMaterial.Chrome, x, armY + 0.13f, z1 - 0.16f, 0.008f, 0.012f, 0.045f, 0f);
                        Box(verts, tris, mats, BodyMaterial.Trim, side * (cardX - 0.004f), armY + 0.13f, z1 - 0.16f, 0.004f, 0.022f, 0.06f, 0f);
                    }
                    if (!d.Front || spec.Racing) { doorRanges.Add(new[] { start, verts.Count / 3, d.Index }); continue; }
                    // window switches on the armrest, a speaker grille low down
                    for (int kb = 0; kb < 2; kb++)
                        Box(verts, tris, mats, BodyMaterial.GlossBlack, side * (cardX - 0.045f), armY + 0.03f, seatZ + 0.12f + kb * 0.035f, 0.012f, 0.006f, 0.013f, 0f);
                    float spY = fy + 0.12f;
                    if (z1 - z0 > 0.6f)
                        for (int r = 0; r < 4; r++)
                            Box(verts, tris, mats, BodyMaterial.Trim, side * (cardX - 0.006f), spY - 0.045f + r * 0.03f, (z0 + z1) * 0.5f + 0.08f, 0.005f, 0.006f, 0.07f, 0f);
                    doorRanges.Add(new[] { start, verts.Count / 3, d.Index });
                }

                // rear-view mirror, pedals, steering column
                Box(verts, tris, mats, BodyMaterial.Dash, 0f, roofY - 0.18f, roofFrontZ - 0.06f, 0.11f, 0.035f, 0.012f, 0f);
                Box(verts, tris, mats, BodyMaterial.Trim, 0f, roofY - 0.125f, roofFrontZ - 0.05f, 0.01f, 0.025f, 0.01f, 0f);
                foreach (float px in new[] { -seatX - 0.13f, -seatX, -seatX + 0.15f })
                    Box(verts, tris, mats, BodyMaterial.Trim, px, fy + 0.13f, cabinFront + 0.08f, px > -seatX ? 0.03f : 0.045f, 0.05f, 0.012f, 0.5f);
                float hubY = dashTop - 0.06f, hubZ = cabinFront - 0.3f;
                Box(verts, tris, mats, BodyMaterial.Trim, -seatX, hubY - 0.03f, hubZ + 0.14f, 0.025f, 0.025f, 0.15f, 0.25f);

                // ---- self-check: no interior vertex may poke through the body ----
                int lastInterior = verts.Count / 3;
                for (int i = firstInterior; i < lastInterior; i++)
                {
                    float x = MathF.Abs(verts[i * 3]), y = verts[i * 3 + 1], z = verts[i * 3 + 2];
                    float zc = Math.Clamp(z, zRear, zFront);
                    float topHere = Eval(top, zc), beltHere = Eval(belt, zc);
                    // half width of the body at this height: full width up to the belt line, tapering to the roof
                    float limit = y <= beltHere ? hw * 0.95f : hw * (0.93f + (0.74f - 0.93f) * Math.Clamp((y - beltHere) / Math.Max(0.05f, topHere - 0.07f - beltHere), 0f, 1f));
                    // inside a wheel housing the side skin is pulled in to 78 % of the width
                    foreach (float axle in new[] { spec.FrontAxleZ, spec.RearAxleZ })
                    {
                        float dz = z - axle, dy = y - spec.WheelRadius;
                        if (dz * dz + dy * dy < arch * arch) limit = Math.Min(limit, hw * 0.76f);
                    }
                    if (x > limit || y < spec.FloorY || y > topHere - 0.015f)
                    {
                        violations++;
                        if (Environment.GetEnvironmentVariable("CS_INTERIOR_DEBUG") != null)
                            Console.WriteLine("    interior vertex outside: " + spec.Id + " #" + i + " x " + x.ToString("0.000") + " (limit " + limit.ToString("0.000") + ") y " + y.ToString("0.000") + " (floor " + spec.FloorY.ToString("0.00") + ", top " + (topHere - 0.015f).ToString("0.000") + ") z " + z.ToString("0.000"));
                    }
                }

                // anchors the renderer needs: driver's eye, steering wheel hub, the two dial centres
                // ... and the pivots of the gear lever and the handbrake (a pull handle under the dash in the old pickup)
                // ... and, behind a four-door cabin, the eyes of a passenger on the left and the right of the rear bench
                anchors = rearSeats
                    ? new[] { lastInterior, lastInterior + 1, lastInterior + 2, lastInterior + 3, lastInterior + 4, lastInterior + 5, lastInterior + 6, lastInterior + 7 }
                    : new[] { lastInterior, lastInterior + 1, lastInterior + 2, lastInterior + 3, lastInterior + 4, lastInterior + 5 };
                verts.Add(-seatX); verts.Add(fy + 0.74f * H); verts.Add(seatZ - 0.12f);
                verts.Add(-seatX); verts.Add(hubY); verts.Add(hubZ);
                verts.Add(-seatX - 0.09f); verts.Add(dialY); verts.Add(dialZ - 0.004f);
                verts.Add(-seatX + 0.09f); verts.Add(dialY); verts.Add(dialZ - 0.004f);
                verts.Add(leverX); verts.Add(leverY + 0.012f); verts.Add(seatZ + 0.3f);
                if (bench) { verts.Add(-seatX + 0.26f); verts.Add(dashTop - 0.27f); verts.Add(dashZ - 0.15f); }
                else { verts.Add(0.035f); verts.Add(fy + 0.272f); verts.Add(seatZ + 0.17f); }
                if (rearSeats)
                {
                    float rz = seatZ - 0.82f - 0.1f, ry = MathF.Min(fy + 0.72f * H, Eval(top, Math.Clamp(rz, zRear, zFront)) - 0.13f);
                    verts.Add(-seatX); verts.Add(ry); verts.Add(rz);
                    verts.Add(seatX); verts.Add(ry); verts.Add(rz);
                }
                foreach (DoorInfo d in car.Doors)
                {
                    float side = d.Left ? -1f : 1f;
                    int at = verts.Count / 3;
                    verts.Add(side * (hw * 0.985f + 0.06f)); verts.Add(spec.BeltY - 0.1f); verts.Add(d.ZRear + 0.15f);
                    doorRanges.Add(new[] { at, at + 1, d.Index });
                    handleAt[d.Index] = at;
                }
            }

            // ---- door shut lines ----
            List<int> seams = new List<int>();
            Func<float, int> sectionAt = z => (int)MathF.Round((z - zMin) / (zMax - zMin) * (sections - 1));
            if (car.Doors.Count == 0)
            {
                List<float> seamZ = new List<float>(pillars) { cabinFront + 0.05f, cabinRear + 0.12f };
                foreach (float z in seamZ)
                {
                    int s = sectionAt(z);
                    if (s < 0 || s >= sections) continue;
                    for (int j = 3; j < 6; j++) { seams.Add(s * Ring + j); seams.Add(s * Ring + j + 1); seams.Add(s * Ring + Ring - j); seams.Add(s * Ring + Ring - j - 1); }
                }
            }
            // the outline of every door: both vertical edges up to the window frame, and the bottom edge
            foreach (DoorInfo d in car.Doors)
            {
                Func<int, int> col = j => d.Left ? Ring - j : j;
                int sf = Math.Clamp(sectionAt(d.ZFront), 0, sections - 1), sr = Math.Clamp(sectionAt(d.ZRear), 0, sections - 1);
                foreach (int s in new[] { sf, sr })
                    for (int j = 3; j < 9; j++) { seams.Add(s * Ring + col(j)); seams.Add(s * Ring + col(j + 1)); }
                for (int s = sr; s < sf; s++)
                {
                    if (archVert[s * Ring + col(3)] || archVert[(s + 1) * Ring + col(3)]) continue;
                    seams.Add(s * Ring + col(3)); seams.Add((s + 1) * Ring + col(3));
                }
            }

            // panel gaps: wherever the hood, the boot lid or a bumper cover meets the painted body
            PanelGaps(tris, mats, loftTris, seams, sections);

            sbyte[] reg = new sbyte[verts.Count / 3];
            for (int i = 0; i < reg.Length; i++) reg[i] = i < region.Count ? region[i] : (sbyte)-1;
            foreach (int[] r in doorRanges) for (int i = r[0]; i < r[1]; i++) reg[i] = (sbyte)r[2];
            foreach (int[] r in mirrorRanges) if (car.MirrorPart[r[2] - MirrorRegion] >= 0) for (int i = r[0]; i < r[1]; i++) reg[i] = (sbyte)r[2];

            mesh.Sync();
            VehicleVisual v = new VehicleVisual { Verts = verts.ToArray(), Tris = tris.ToArray(), Mat = mats.ToArray(), Lod = mesh.L.ToArray(), ExtraStart = extraStart, DetailStart = detailStart, Seams = seams.ToArray(), Anchors = anchors, InteriorStart = firstInterior, InteriorViolations = violations, Region = reg, Handles = handleAt, SeatX = driverSeatX, SeatZ = driverSeatZ };
            v.Bind(car);
            return v;
        }


        /// <summary>Spoilers, skirts, scoop, roof rack and wheel arch flares, bound to the body like the rest of the skin.</summary>
        static void BuildKit(VehicleSpec spec, List<float> verts, List<int> tris, List<byte> mats, Station[] st, List<float[]> top, float cabinFront, float cabinRear, float hw, float arch)
        {
            BodyKit kit = spec.Kit;
            float zTail = st[0].Z, zNose = st[st.Length - 1].Z;
            bool deck = st[0].Kind == StationKind.Deck;
            float tailTop = Eval(top, zTail + 0.1f);
            switch (kit.Spoiler)
            {
                case "wing":
                    {
                        float y = tailTop + 0.2f, z = zTail + 0.16f;
                        Box(verts, tris, mats, BodyMaterial.Paint, 0f, y, z, hw * 0.82f, 0.018f, 0.12f, -0.12f);
                        foreach (float sx in new[] { -hw * 0.55f, hw * 0.55f })
                            Box(verts, tris, mats, BodyMaterial.Trim, sx, tailTop + 0.1f, z + 0.02f, 0.015f, 0.1f, 0.05f, 0f);
                        foreach (float sx in new[] { -hw * 0.84f, hw * 0.84f })
                            Box(verts, tris, mats, BodyMaterial.Paint, sx, y + 0.02f, z, 0.008f, 0.05f, 0.13f, 0f);
                        break;
                    }
                case "lip":
                    Box(verts, tris, mats, BodyMaterial.Paint, 0f, tailTop + 0.025f, zTail + 0.1f, hw * 0.62f, 0.02f, 0.07f, -0.35f);
                    break;
                case "ducktail":
                    Box(verts, tris, mats, BodyMaterial.Paint, 0f, tailTop + 0.04f, zTail + 0.08f, hw * 0.78f, 0.035f, 0.1f, -0.5f);
                    break;
                case "roof":
                    {
                        float roofZ = cabinRear + 0.02f, roofY = Eval(top, cabinRear + 0.1f);
                        Box(verts, tris, mats, BodyMaterial.Paint, 0f, roofY + 0.005f, roofZ - 0.05f, hw * 0.66f, 0.015f, 0.12f, 0.12f);
                        break;
                    }
                case "cot_wing":
                    {
                        // 2008: a full-width wing on two stanchions with big end plates
                        float y = tailTop + 0.27f, z = zTail + 0.12f;
                        Box(verts, tris, mats, BodyMaterial.Trim, 0f, y, z, hw * 0.92f, 0.016f, 0.13f, -0.08f);
                        foreach (float sx in new[] { -hw * 0.45f, hw * 0.45f })
                            Box(verts, tris, mats, BodyMaterial.Trim, sx, tailTop + 0.13f, z + 0.03f, 0.012f, 0.13f, 0.06f, 0f);
                        foreach (float sx in new[] { -hw * 0.93f, hw * 0.93f })
                            Box(verts, tris, mats, BodyMaterial.Trim, sx, y + 0.01f, z, 0.008f, 0.08f, 0.16f, 0f);
                        break;
                    }
                case "nascar":
                    if (deck)
                    {
                        // a blade across the whole rear edge of the deck lid
                        float hgt = kit.SpoilerHeight;
                        Box(verts, tris, mats, BodyMaterial.Trim, 0f, tailTop + hgt * 0.5f, zTail + 0.06f, hw * 0.9f, hgt * 0.5f, 0.008f, -0.3f);
                    }
                    break;
            }
            if (kit.TowRig)
            {
                // the boom: a mast at the front of the deck, an arm reaching back past the tail, a cable and hook
                float deckY = st[0].TopY, mastZ = cabinRear - 0.35f, tailZ = zTail - 0.25f;
                foreach (float sx in new[] { -0.32f, 0.32f })
                    Box(verts, tris, mats, BodyMaterial.Chrome, sx, deckY + 0.7f, mastZ, 0.06f, 0.7f, 0.08f, 0f);
                float armLen = mastZ - tailZ, armMid = (mastZ + tailZ) * 0.5f;
                Box(verts, tris, mats, BodyMaterial.Paint, 0f, deckY + 1.15f, armMid, 0.12f, 0.1f, armLen * 0.5f, -0.18f);
                Box(verts, tris, mats, BodyMaterial.Trim, 0f, deckY + 0.6f, tailZ + 0.05f, 0.015f, 0.45f, 0.015f, 0f);
                Box(verts, tris, mats, BodyMaterial.Chrome, 0f, deckY + 0.12f, tailZ + 0.05f, 0.06f, 0.06f, 0.04f, 0f);
                // wheel-lift: arms and a cross-bar low behind the tail
                Box(verts, tris, mats, BodyMaterial.Trim, 0f, spec.FloorY - 0.05f, zTail - 0.35f, 0.8f, 0.05f, 0.08f, 0f);
                foreach (float sx in new[] { -0.45f, 0.45f })
                    Box(verts, tris, mats, BodyMaterial.Trim, sx, spec.FloorY - 0.05f, zTail - 0.1f, 0.05f, 0.05f, 0.3f, 0f);
                // deck rails along the bed
                foreach (float sx in new[] { -hw * 0.9f, hw * 0.9f })
                    Box(verts, tris, mats, BodyMaterial.Chrome, sx, deckY + 0.12f, (zTail + mastZ) * 0.5f, 0.025f, 0.02f, (mastZ - zTail) * 0.5f, 0f);
                // amber light bar on the cab roof
                float roofZ = (cabinRear + cabinFront) * 0.5f, roofY = Eval(top, roofZ);
                Box(verts, tris, mats, BodyMaterial.IndicatorFrontLeft, -0.3f, roofY + 0.06f, roofZ, 0.28f, 0.06f, 0.12f, 0f);
                Box(verts, tris, mats, BodyMaterial.IndicatorFrontRight, 0.3f, roofY + 0.06f, roofZ, 0.28f, 0.06f, 0.12f, 0f);
            }
            if (kit.PoliceBar)
            {
                // the light bar: a low black base on two feet across the roof, a red lens on the driver's side and a blue one on the
                // other, each in three segments with a dark divider between them
                float roofZ = (cabinRear + cabinFront) * 0.5f - 0.05f, roofY = Eval(top, roofZ);
                float barW = MathF.Min(hw * 0.72f, 0.64f);
                foreach (float sx in new[] { -barW * 0.7f, barW * 0.7f })
                    Box(verts, tris, mats, BodyMaterial.GlossBlack, sx, roofY + 0.018f, roofZ, 0.04f, 0.022f, 0.1f, 0f);
                Box(verts, tris, mats, BodyMaterial.GlossBlack, 0f, roofY + 0.048f, roofZ, barW, 0.012f, 0.13f, 0f);
                for (int seg = 0; seg < 3; seg++)
                    foreach (float side in new[] { -1f, 1f })
                    {
                        float x0 = 0.03f + seg * (barW - 0.03f) / 3f, x1 = 0.03f + (seg + 1) * (barW - 0.03f) / 3f - 0.012f;
                        Box(verts, tris, mats, side < 0f ? BodyMaterial.BeaconRed : BodyMaterial.BeaconBlue, side * (x0 + x1) * 0.5f, roofY + 0.092f, roofZ, (x1 - x0) * 0.5f, 0.032f, 0.115f, 0f);
                    }
                Box(verts, tris, mats, BodyMaterial.GlossBlack, 0f, roofY + 0.128f, roofZ, barW, 0.005f, 0.125f, 0f);
                Box(verts, tris, mats, BodyMaterial.Satin, 0f, roofY + 0.092f, roofZ, 0.028f, 0.034f, 0.116f, 0f);
            }
            if (kit.Splitter)
            {
                // a flat splitter plate sticking out under the nose
                float zN = zNose + 0.2f;
                Box(verts, tris, mats, BodyMaterial.Trim, 0f, spec.FloorY - 0.03f, zN, hw * 0.94f, 0.012f, 0.16f, 0f);
            }
            if (kit.Skirts)
            {
                float z0 = spec.RearAxleZ + arch + 0.03f, z1 = spec.FrontAxleZ - arch - 0.03f;
                foreach (float sx in new[] { -1f, 1f })
                    Box(verts, tris, mats, BodyMaterial.Paint, sx * (hw + 0.012f), spec.FloorY + 0.03f, (z0 + z1) * 0.5f, 0.022f, 0.06f, (z1 - z0) * 0.5f, 0f);
            }
            if (kit.HoodScoop)
            {
                float z = (cabinFront + zNose) * 0.5f - 0.05f, y = Eval(top, z);
                Box(verts, tris, mats, BodyMaterial.Paint, 0f, y + 0.035f, z, 0.2f, 0.04f, 0.24f, 0f);
                QuadZ(verts, tris, mats, BodyMaterial.Grille, -0.16f, y + 0.01f, 0.16f, y + 0.07f, z + 0.245f);
            }
            if (kit.RoofRack)
            {
                float z0 = cabinRear + 0.25f, z1 = cabinFront - 0.15f;
                if (z1 > z0 + 0.4f)
                {
                    float roofY = Eval(top, (z0 + z1) * 0.5f);
                    foreach (float sx in new[] { -hw * 0.5f, hw * 0.5f })
                        Box(verts, tris, mats, BodyMaterial.Trim, sx, roofY + 0.05f, (z0 + z1) * 0.5f, 0.018f, 0.02f, (z1 - z0) * 0.5f, 0f);
                    for (int k = 0; k < 3; k++)
                    {
                        float z = z0 + (z1 - z0) * (0.15f + 0.35f * k);
                        Box(verts, tris, mats, BodyMaterial.Trim, 0f, Eval(top, z) + 0.075f, z, hw * 0.56f, 0.012f, 0.02f, 0f);
                    }
                }
            }
            if (kit.Flares)
                foreach (float axle in new[] { spec.FrontAxleZ, spec.RearAxleZ })
                    foreach (float sx in new[] { -1f, 1f })
                        for (int k = 0; k <= 8; k++)
                        {
                            float a = MathF.PI * k / 8f, r = arch + 0.035f;
                            Box(verts, tris, mats, BodyMaterial.Trim, sx * (hw + 0.018f), spec.WheelRadius + MathF.Sin(a) * r, axle + MathF.Cos(a) * r, 0.025f, 0.035f, 0.07f, MathF.Cos(a) * 0.9f);
                        }
        }

        /// <summary>Axis-aligned box, optionally leaned about the X axis (seat backs, pedals, levers).</summary>
        static void Box(List<float> verts, List<int> tris, List<byte> mats, BodyMaterial m, float cx, float cy, float cz, float hx, float hy, float hz, float lean)
        {
            int o = verts.Count / 3;
            float c = MathF.Cos(lean), s = MathF.Sin(lean);
            for (int k = 0; k < 8; k++)
            {
                float x = (k & 1) == 0 ? -hx : hx, y = (k & 2) == 0 ? -hy : hy, z = (k & 4) == 0 ? -hz : hz;
                verts.Add(cx + x); verts.Add(cy + y * c - z * s); verts.Add(cz + y * s + z * c);
            }
            int[] q = { 0, 1, 3, 2, 4, 6, 7, 5, 0, 2, 6, 4, 1, 5, 7, 3, 2, 3, 7, 6, 0, 4, 5, 1 };
            for (int f = 0; f < 6; f++)
            {
                tris.Add(o + q[f * 4]); tris.Add(o + q[f * 4 + 1]); tris.Add(o + q[f * 4 + 2]); mats.Add((byte)m);
                tris.Add(o + q[f * 4]); tris.Add(o + q[f * 4 + 2]); tris.Add(o + q[f * 4 + 3]); mats.Add((byte)m);
            }
        }

        /// <summary>Horizontal sheet split into a grid, so it follows the deforming shell.</summary>
        static void Quad(List<float> verts, List<int> tris, List<byte> mats, BodyMaterial m, float x0, float y0, float z0, float x1, float y1, float z1)
        {
            const int nx = 4, nz = 6;
            int o = verts.Count / 3;
            for (int j = 0; j <= nz; j++)
                for (int i = 0; i <= nx; i++) { verts.Add(x0 + (x1 - x0) * i / nx); verts.Add(y0 + (y1 - y0) * j / nz); verts.Add(z0 + (z1 - z0) * j / nz); }
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int a = o + j * (nx + 1) + i, b = a + 1, c = a + nx + 2, d = a + nx + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c); mats.Add((byte)m);
                    tris.Add(a); tris.Add(c); tris.Add(d); mats.Add((byte)m);
                }
        }

        /// <summary>Upright panel along the side of the car, split into a grid (door cards).</summary>
        static void Sheet(List<float> verts, List<int> tris, List<byte> mats, BodyMaterial m, float x, float y0, float z0, float y1, float z1)
        {
            int nz = Math.Max(4, (int)MathF.Ceiling((z1 - z0) / 0.18f));
            const int ny = 4;
            int o = verts.Count / 3;
            for (int j = 0; j <= ny; j++)
                for (int i = 0; i <= nz; i++) { verts.Add(x); verts.Add(y0 + (y1 - y0) * j / ny); verts.Add(z0 + (z1 - z0) * i / nz); }
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nz; i++)
                {
                    int a = o + j * (nz + 1) + i, b = a + 1, c = a + nz + 2, d = a + nz + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c); mats.Add((byte)m);
                    tris.Add(a); tris.Add(c); tris.Add(d); mats.Add((byte)m);
                }
        }

        /// <summary>Upright rectangle facing along Z (instrument dials).</summary>
        static void QuadZ(List<float> verts, List<int> tris, List<byte> mats, BodyMaterial m, float x0, float y0, float x1, float y1, float z)
        {
            int o = verts.Count / 3;
            verts.Add(x0); verts.Add(y0); verts.Add(z); verts.Add(x1); verts.Add(y0); verts.Add(z);
            verts.Add(x1); verts.Add(y1); verts.Add(z); verts.Add(x0); verts.Add(y1); verts.Add(z);
            tris.Add(o); tris.Add(o + 1); tris.Add(o + 2); mats.Add((byte)m);
            tris.Add(o); tris.Add(o + 2); tris.Add(o + 3); mats.Add((byte)m);
        }

        /// <summary>Attaches every vertex to the three nearest collision triangles of the body shell.</summary>
        /// <summary>Region of the vertices of the left (and, +1, the right) door mirror: bound to that mirror's part.</summary>
        const int MirrorRegion = 16;

        void Bind(Vehicle car)
        {
            SoftBody b = car.Body;
            List<int>[] mirrorTris = { new List<int>(), new List<int>() };
            int bumperF = b.FindPart("bumper_front"), bumperR = b.FindPart("bumper_rear");
            List<int> shell = new List<int>();
            List<int>[] doorTris = new List<int>[car.Doors.Count];
            for (int d = 0; d < doorTris.Length; d++) doorTris[d] = new List<int>();
            for (int t = 0; t < b.TriCount; t++)
            {
                int part = car.TriPart[t];
                if (part == bumperF || part == bumperR) continue; // bumpers are drawn from their own nodes
                if (car.Under.Exists(u => b.FindPart(u.Name) == part)) continue;   // so is what hangs under the floor
                if (part == car.MirrorPart[0] || part == car.MirrorPart[1]) { mirrorTris[part == car.MirrorPart[0] ? 0 : 1].Add(t); continue; }
                DoorInfo door = car.Doors.Find(x => x.Part == part);
                if (door != null) doorTris[door.Index].Add(t); else shell.Add(t);
            }

            int count = Verts.Length / 3;
            BindTri = new int[count * 3];
            BindData = new float[count * 12];
            float[] best = new float[3];
            for (int i = 0; i < count; i++)
            {
                Vec3 p = new Vec3(Verts[i * 3], Verts[i * 3 + 1], Verts[i * 3 + 2]);
                best[0] = best[1] = best[2] = float.MaxValue;
                int[] pick = { -1, -1, -1 };
                foreach (int t in Region[i] >= MirrorRegion ? mirrorTris[Region[i] - MirrorRegion] : Region[i] >= 0 ? doorTris[Region[i]] : shell)
                {
                    float d = DistanceSquared(p, b.Pos[b.TriA[t]], b.Pos[b.TriB[t]], b.Pos[b.TriC[t]]);
                    for (int k = 0; k < 3; k++)
                        if (d < best[k])
                        {
                            for (int m = 2; m > k; m--) { best[m] = best[m - 1]; pick[m] = pick[m - 1]; }
                            best[k] = d; pick[k] = t;
                            break;
                        }
                }
                float total = 0f;
                for (int k = 0; k < 3; k++)
                {
                    int t = pick[k];
                    Vec3 a = b.Pos[b.TriA[t]], ab = b.Pos[b.TriB[t]] - a, ac = b.Pos[b.TriC[t]] - a;
                    Vec3 nrm = Vec3.Cross(ab, ac).Normalized;
                    Vec3 ap = p - a;
                    float h = Vec3.Dot(ap, nrm);
                    Vec3 q = ap - nrm * h;
                    float d00 = Vec3.Dot(ab, ab), d01 = Vec3.Dot(ab, ac), d11 = Vec3.Dot(ac, ac), d20 = Vec3.Dot(q, ab), d21 = Vec3.Dot(q, ac);
                    float den = d00 * d11 - d01 * d01;
                    // the nearest triangle dominates; the others only smooth the joints between panels
                    float w = 1f / (best[k] + 0.0004f);
                    w *= w;
                    BindTri[i * 3 + k] = t;
                    BindData[i * 12 + k * 4] = (d11 * d20 - d01 * d21) / den;
                    BindData[i * 12 + k * 4 + 1] = (d00 * d21 - d01 * d20) / den;
                    BindData[i * 12 + k * 4 + 2] = h;
                    BindData[i * 12 + k * 4 + 3] = w;
                    total += w;
                }
                for (int k = 0; k < 3; k++) BindData[i * 12 + k * 4 + 3] /= total;
            }
        }

        /// <summary>Squared distance from a point to a triangle (closest point on the triangle).</summary>
        static float DistanceSquared(Vec3 p, Vec3 a, Vec3 b, Vec3 c)
        {
            Vec3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vec3.Dot(ab, ap), d2 = Vec3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return ap.LengthSquared;
            Vec3 bp = p - b;
            float d3 = Vec3.Dot(ab, bp), d4 = Vec3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return bp.LengthSquared;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return (ap - ab * (d1 / (d1 - d3))).LengthSquared;
            Vec3 cp = p - c;
            float d5 = Vec3.Dot(ab, cp), d6 = Vec3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return cp.LengthSquared;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return (ap - ac * (d2 / (d2 - d6))).LengthSquared;
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return (bp - (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)))).LengthSquared;
            float denom = 1f / (va + vb + vc);
            return (ap - ab * (vb * denom) - ac * (vc * denom)).LengthSquared;
        }
    }
}
