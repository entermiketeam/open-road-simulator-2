using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Vehicles
{
    /// <summary>
    /// The fine exterior detail of the body mesh: a nose fascia with a real grille opening (frame, bars or mesh,
    /// a dark cavity and the radiator core behind it), lamp units (housing, reflector bowls, projectors, bulbs,
    /// daytime running lights, a separate lens), window seals, mirrors, wipers and panel gaps.
    /// All of it is ordinary body-mesh geometry: it is bound to the physics triangles like the rest of the skin,
    /// so it dents, bends and tears with the car; none of it takes part in the physics.
    /// </summary>
    public sealed partial class VehicleVisual
    {
        /// <summary>Appends to the body mesh lists; keeps a level of detail per triangle (see <see cref="Lod"/>).</summary>
        sealed class Mesh
        {
            public readonly List<float> V;
            public readonly List<int> T;
            public readonly List<byte> M;
            public readonly List<byte> L = new List<byte>();
            byte _lod;
            public Mesh(List<float> v, List<int> t, List<byte> m) { V = v; T = t; M = m; }
            public int Count { get { return V.Count / 3; } }
            /// <summary>Triangles added from now on get this level of detail.</summary>
            public void SetLod(byte lod) { Sync(); _lod = lod; }
            /// <summary>Gives every triangle added so far (also by the static helpers) the current level of detail.</summary>
            public void Sync() { while (L.Count < M.Count) L.Add(_lod); }
            public int Add(Vec3 p) { V.Add(p.X); V.Add(p.Y); V.Add(p.Z); return V.Count / 3 - 1; }
            public Vec3 P(int i) { return new Vec3(V[i * 3], V[i * 3 + 1], V[i * 3 + 2]); }
            public void Tri(int a, int b, int c, BodyMaterial m) { T.Add(a); T.Add(b); T.Add(c); M.Add((byte)m); }
            public void Quad(int a, int b, int c, int d, BodyMaterial m) { Tri(a, b, c, m); Tri(a, c, d, m); }
            /// <summary>Closed band between two rings of n vertices.</summary>
            public void Strip(int a, int b, int n, BodyMaterial m) { for (int k = 0; k < n; k++) Quad(a + k, a + (k + 1) % n, b + (k + 1) % n, b + k, m); }
            /// <summary>Closes a ring of n vertices with a fan round a new centre vertex.</summary>
            public void Fan(int ring, int n, Vec3 centre, BodyMaterial m) { int c = Add(centre); for (int k = 0; k < n; k++) Tri(ring + k, ring + (k + 1) % n, c, m); }
            /// <summary>A copy of a ring, so a sharp edge can be drawn there.</summary>
            public int Copy(int ring, int n) { int o = Count; for (int k = 0; k < n; k++) Add(P(ring + k)); return o; }
        }

        /// <summary>How a car's front end looks: grille pattern, lamp layout, trim finishes.</summary>
        sealed class FrontStyle
        {
            /// <summary>slats, bars, egg, mesh, honeycomb, kidney, race</summary>
            public string Grille = "slats";
            /// <summary>round, twin, projector, projector2, twin_round, triple, rect, rect_proj, slit</summary>
            public string Lamp = "twin";
            public BodyMaterial Frame = BodyMaterial.Chrome, Bars = BodyMaterial.GlossBlack;
            /// <summary>Where the grille sits in the free part of the nose: bottom and top as a share of its height, half width as a share of its half width.</summary>
            public float Bottom = 0.05f, Top = 1f, Width = 0.78f;
            /// <summary>Corner sharpness of the grille opening (superellipse exponent).</summary>
            public float Corner = 4f;
            public float FrameWidth = 0.018f, FrameHeight = 0.012f;
            public bool Drl, Bolts, HandleChrome = true, BeltChrome;
        }

        static FrontStyle StyleFor(VehicleSpec spec)
        {
            if (spec.Racing)
                return new FrontStyle { Grille = "race", Lamp = "none", Frame = BodyMaterial.GlossBlack, Bars = BodyMaterial.GlossBlack, Bottom = 0f, Top = 0.62f, Width = 0.84f, Corner = 3f, FrameWidth = 0.01f, FrameHeight = 0.006f, HandleChrome = false };
            switch (spec.Id)
            {
                case "pickup":
                    return new FrontStyle { Grille = "bars", Lamp = "round", Frame = BodyMaterial.Chrome, Bars = BodyMaterial.Chrome, Bottom = 0f, Width = 0.9f, Corner = 7f, FrameWidth = 0.028f, FrameHeight = 0.016f, Bolts = true };
                case "tow_truck":
                    return new FrontStyle { Grille = "bars", Lamp = "round", Frame = BodyMaterial.Chrome, Bars = BodyMaterial.Chrome, Bottom = 0f, Width = 0.9f, Corner = 8f, FrameWidth = 0.03f, FrameHeight = 0.018f, Bolts = true, HandleChrome = false };
                case "sedan":
                    return new FrontStyle { Grille = "slats", Lamp = "twin", Frame = BodyMaterial.Chrome, Bars = BodyMaterial.Satin, Width = 0.74f, Corner = 4f, BeltChrome = true };
                case "hatchback":
                    return new FrontStyle { Grille = "honeycomb", Lamp = "projector", Frame = BodyMaterial.GlossBlack, Bars = BodyMaterial.GlossBlack, Bottom = 0f, Top = 0.85f, Width = 0.72f, Corner = 3.2f, FrameWidth = 0.012f, Drl = true, HandleChrome = false };
                case "wagon":
                    return new FrontStyle { Grille = "egg", Lamp = "rect", Frame = BodyMaterial.Satin, Bars = BodyMaterial.GlossBlack, Width = 0.76f, Corner = 5f, Drl = true, BeltChrome = true };
                case "coupe":
                    return new FrontStyle { Grille = "mesh", Lamp = "projector2", Frame = BodyMaterial.GlossBlack, Bars = BodyMaterial.GlossBlack, Bottom = 0.3f, Top = 1f, Width = 0.84f, Corner = 3f, FrameWidth = 0.012f, Drl = true, HandleChrome = false };
                case "jdm_sedan":
                    return new FrontStyle { Grille = "slats", Lamp = "triple", Frame = BodyMaterial.GlossBlack, Bars = BodyMaterial.GlossBlack, Bottom = 0.25f, Top = 0.95f, Width = 0.7f, Corner = 6f, FrameWidth = 0.01f, FrameHeight = 0.006f, Drl = false, HandleChrome = false };
                case "jdm_coupe":
                    return new FrontStyle { Grille = "mesh", Lamp = "slit", Frame = BodyMaterial.GlossBlack, Bars = BodyMaterial.GlossBlack, Bottom = 0f, Top = 0.55f, Width = 0.6f, Corner = 3f, FrameWidth = 0.01f, Drl = false, HandleChrome = false };
                case "jdm_wagon":
                    return new FrontStyle { Grille = "honeycomb", Lamp = "rect_proj", Frame = BodyMaterial.Satin, Bars = BodyMaterial.GlossBlack, Bottom = 0.1f, Top = 0.9f, Width = 0.72f, Corner = 4f, FrameWidth = 0.014f, Drl = false, HandleChrome = false };
                case "brick":
                    // a chrome-framed grille of fine bars between two big rectangular headlamps in chrome surrounds
                    return new FrontStyle { Grille = "bars", Lamp = "rect_chrome", Frame = BodyMaterial.Chrome, Bars = BodyMaterial.GlossBlack, Bottom = 0.08f, Top = 0.92f, Width = 0.5f, Corner = 9f, FrameWidth = 0.02f, FrameHeight = 0.014f, BeltChrome = true };
                case "boomer":
                    return new FrontStyle { Grille = "kidney", Lamp = "twin_round", Frame = BodyMaterial.Chrome, Bars = BodyMaterial.GlossBlack, Bottom = 0.1f, Top = 1f, Width = 0.4f, Corner = 3.4f, FrameWidth = 0.016f, BeltChrome = true };
            }
            return new FrontStyle();
        }

        /// <summary>One end face of the body: its outer ring, the inset inner ring, and (once built) the grille outline on it.</summary>
        sealed class NoseFace
        {
            public int Ring0, Inner;
            public float Cy, ZRing, Dir;
            /// <summary>Plane of the face (the inner ring), grille outline (counter-clockwise seen from the front) and its centre.</summary>
            public float ZFace, Gcx, Gcy, GW, GY0, GY1;
            public float[] Gx, Gy;
            /// <summary>Bottom of the painted fascia that is not hidden by the bumper.</summary>
            public float BumperTop;
        }

        const int GrilleSamples = 48;

        // ------------------------------------------------------------------ 2D helpers on the face plane

        /// <summary>Distance along a ray to the first edge of a closed polygon.</summary>
        static float RayHit(float ox, float oy, float dx, float dy, float[] px, float[] py)
        {
            float best = float.MaxValue;
            int n = px.Length;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float ex = px[j] - px[i], ey = py[j] - py[i], den = dx * ey - dy * ex;
                if (MathF.Abs(den) < 1e-9f) continue;
                float t = ((px[i] - ox) * ey - (py[i] - oy) * ex) / den, s = ((px[i] - ox) * dy - (py[i] - oy) * dx) / den;
                if (t > 0f && s >= 0f && s <= 1f && t < best) best = t;
            }
            return best;
        }

        /// <summary>The part of a line inside a (convex) polygon, as a parameter range; false if it misses.</summary>
        static bool Clip(float ox, float oy, float dx, float dy, float[] px, float[] py, out float t0, out float t1)
        {
            t0 = float.MaxValue; t1 = float.MinValue;
            int n = px.Length;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float ex = px[j] - px[i], ey = py[j] - py[i], den = dx * ey - dy * ex;
                if (MathF.Abs(den) < 1e-9f) continue;
                float t = ((px[i] - ox) * ey - (py[i] - oy) * ex) / den, s = ((px[i] - ox) * dy - (py[i] - oy) * dx) / den;
                if (s < 0f || s > 1f) continue;
                t0 = MathF.Min(t0, t); t1 = MathF.Max(t1, t);
            }
            return t1 > t0;
        }

        static bool Inside(float x, float y, float[] px, float[] py)
        {
            bool inside = false;
            for (int i = 0, j = px.Length - 1; i < px.Length; j = i++)
                if ((py[i] > y) != (py[j] > y) && x < (px[j] - px[i]) * (y - py[i]) / (py[j] - py[i]) + px[i]) inside = !inside;
            return inside;
        }

        /// <summary>A bar with a rounded look (front face and two sides sharing their edges), from a to b, standing out along nrm.</summary>
        static void Bar(Mesh m, Vec3 a, Vec3 b, Vec3 nrm, float halfThick, float halfDepth, BodyMaterial mat)
        {
            Vec3 d = b - a;
            if (d.LengthSquared < 1e-6f) return;
            Vec3 side = Vec3.Cross(nrm, d).Normalized * halfThick, f = nrm * halfDepth;
            int o = m.Count;
            foreach (Vec3 p in new[] { a, b })
            {
                m.Add(p + side + f); m.Add(p - side + f); m.Add(p + side - f); m.Add(p - side - f);
            }
            m.Quad(o, o + 4, o + 5, o + 1, mat);         // front
            m.Quad(o + 2, o + 6, o + 4, o, mat);         // one side
            m.Quad(o + 1, o + 5, o + 7, o + 3, mat);     // the other side
        }

        /// <summary>A bar lying in an end face (x, y at depth z), standing out towards the face's own forward direction.</summary>
        static void FaceBar(Mesh m, NoseFace f, float ax, float ay, float bx, float by, float z, float halfThick, float halfDepth, BodyMaterial mat)
        {
            Bar(m, new Vec3(ax, ay, z), new Vec3(bx, by, z), new Vec3(0f, 0f, f.Dir), halfThick, halfDepth, mat);
        }

        /// <summary>The part of a line (point, direction) inside the grille opening, drawn as a bar.</summary>
        static void GrilleLine(Mesh m, NoseFace f, float[] px, float[] py, float ox, float oy, float dx, float dy, float z, float halfThick, float halfDepth, BodyMaterial mat)
        {
            float t0, t1;
            if (!Clip(ox, oy, dx, dy, px, py, out t0, out t1)) return;
            FaceBar(m, f, ox + dx * t0, oy + dy * t0, ox + dx * t1, oy + dy * t1, z, halfThick, halfDepth, mat);
        }

        /// <summary>A short cylinder along the face's forward direction: side, and a cap on the front.</summary>
        static void Stud(Mesh m, NoseFace f, float x, float y, float z, float r, float len, int seg, BodyMaterial side, BodyMaterial cap)
        {
            int back = m.Count;
            for (int k = 0; k < seg; k++) { float a = MathF.PI * 2f * k / seg; m.Add(new Vec3(x + MathF.Cos(a) * r, y + MathF.Sin(a) * r, z)); }
            int front = m.Count;
            for (int k = 0; k < seg; k++) { float a = MathF.PI * 2f * k / seg; m.Add(new Vec3(x + MathF.Cos(a) * r, y + MathF.Sin(a) * r, z + f.Dir * len)); }
            m.Strip(back, front, seg, side);
            int capRing = m.Copy(front, seg);
            m.Fan(capRing, seg, new Vec3(x, y, z + f.Dir * len * 1.15f), cap);
        }

        // ------------------------------------------------------------------ nose fascia and grille

        /// <summary>
        /// The middle of the nose: a painted fascia from the inner ring of the end face to the grille outline.
        /// Further away the opening is closed by a flat dark panel; up close <see cref="Grille"/> builds the real opening.
        /// </summary>
        static void Fascia(Mesh m, VehicleSpec spec, FrontStyle st, NoseFace f)
        {
            int n = Ring;
            float[] ix = new float[n], iy = new float[n];
            for (int k = 0; k < n; k++) { Vec3 p = m.P(f.Inner + k); ix[k] = p.X; iy[k] = p.Y; }
            f.ZFace = m.P(f.Inner).Z;
            float top = float.MinValue, bottom = float.MaxValue;
            for (int k = 0; k < n; k++) { top = MathF.Max(top, iy[k]); bottom = MathF.Min(bottom, iy[k]); }

            // the grille sits above the bumper, below the hood's edge
            string kind = spec.Kit.FrontBumper;
            float highY = kind == "sport" ? 0.26f : kind == "heavy" ? (spec.Id == "pickup" ? 0.46f : 0.34f) : 0.3f;
            f.BumperTop = spec.FloorY + highY + 0.02f;
            float lo = MathF.Max(bottom + 0.015f, f.BumperTop), hi = top - 0.03f;
            if (hi - lo < 0.1f) lo = MathF.Max(bottom + 0.015f, hi - 0.12f);
            f.GY0 = lo + (hi - lo) * st.Bottom; f.GY1 = lo + (hi - lo) * st.Top;
            f.Gcx = 0f; f.Gcy = (f.GY0 + f.GY1) * 0.5f;
            float t0, t1;
            float halfAt = Clip(0f, f.Gcy, 1f, 0f, ix, iy, out t0, out t1) ? t1 : 0.4f;
            f.GW = halfAt * st.Width;
            float gh = (f.GY1 - f.GY0) * 0.5f, corner = st.Corner;

            // the grille outline: a rounded rectangle, kept inside the face
            int N = GrilleSamples;
            f.Gx = new float[N]; f.Gy = new float[N];
            for (int i = 0; i < N; i++)
            {
                float a = -MathF.PI * 0.5f + MathF.PI * 2f * i / N, c = MathF.Cos(a), s = MathF.Sin(a);
                float r = MathF.Pow(MathF.Pow(MathF.Abs(c) / f.GW, corner) + MathF.Pow(MathF.Abs(s) / gh, corner), -1f / corner);
                r = MathF.Min(r, RayHit(f.Gcx, f.Gcy, c, s, ix, iy) * 0.9f);
                f.Gx[i] = f.Gcx + c * r; f.Gy[i] = f.Gcy + s * r;
            }

            int g = m.Count;
            for (int i = 0; i < N; i++) m.Add(new Vec3(f.Gx[i], f.Gy[i], f.ZFace));
            // fascia: zip the inner ring and the grille outline together by angle round the grille's centre
            float[] ao = new float[n], ag = new float[N];
            for (int k = 0; k < n; k++) ao[k] = Angle(ix[k] - f.Gcx, iy[k] - f.Gcy);
            for (int i = 0; i < N; i++) ag[i] = Angle(f.Gx[i] - f.Gcx, f.Gy[i] - f.Gcy);
            int io = 0, ig = 0;
            const float Tau = MathF.PI * 2f;
            while (io < n || ig < N)
            {
                float nextO = io < n ? ao[(io + 1) % n] + (io + 1 >= n ? Tau : 0f) : float.MaxValue;
                float nextG = ig < N ? ag[(ig + 1) % N] + (ig + 1 >= N ? Tau : 0f) : float.MaxValue;
                int a = f.Inner + io % n, b, c;
                float yMid;
                if (nextO <= nextG) { b = f.Inner + (io + 1) % n; c = g + ig % N; io++; }
                else { b = g + (ig + 1) % N; c = g + ig % N; ig++; }
                yMid = (m.P(a).Y + m.P(b).Y + m.P(c).Y) / 3f;
                m.Tri(a, b, c, yMid < f.BumperTop - 0.01f ? BodyMaterial.Bumper : BodyMaterial.Paint);
            }
            // further away: the opening closed by a flat dark panel
            m.SetLod(2);
            m.Fan(g, N, new Vec3(f.Gcx, f.Gcy, f.ZFace), BodyMaterial.Grille);
            m.SetLod(0);
        }

        /// <summary>Angle round the grille centre, from straight down (−π/2) counter-clockwise to 3π/2.</summary>
        static float Angle(float dx, float dy)
        {
            float a = MathF.Atan2(dy, dx);
            if (a < -MathF.PI * 0.5f - 1e-4f) a += MathF.PI * 2f;
            return a;
        }

        /// <summary>The grille up close: a deep dark opening with the radiator core at its back, a raised frame round it, and the car's own bar pattern.</summary>
        static void Grille(Mesh m, VehicleSpec spec, FrontStyle st, NoseFace f)
        {
            int N = GrilleSamples;
            float z = f.ZFace, dir = f.Dir, depth = 0.075f;
            // the opening: walls going back into the nose, closed at the back
            int a = m.Count;
            for (int i = 0; i < N; i++) m.Add(new Vec3(f.Gx[i], f.Gy[i], z - dir * 0.004f));
            int b = m.Count;
            for (int i = 0; i < N; i++) m.Add(new Vec3(f.Gcx + (f.Gx[i] - f.Gcx) * 0.96f, f.Gcy + (f.Gy[i] - f.Gcy) * 0.96f, z - dir * depth));
            m.Strip(a, b, N, BodyMaterial.GrilleBack);
            m.Fan(m.Copy(b, N), N, new Vec3(f.Gcx, f.Gcy, z - dir * depth), BodyMaterial.GrilleBack);

            // inside, the radiator core: fine horizontal fins just in front of the back wall
            float[] px = new float[N], py = new float[N];
            for (int i = 0; i < N; i++) { px[i] = f.Gcx + (f.Gx[i] - f.Gcx) * 0.95f; py[i] = f.Gcy + (f.Gy[i] - f.Gcy) * 0.95f; }
            for (float y = f.GY0 + 0.012f; y < f.GY1 - 0.006f; y += 0.022f)
                GrilleLine(m, f, px, py, 0f, y, 1f, 0f, z - dir * (depth - 0.014f), 0.0035f, 0.006f, BodyMaterial.RadiatorCore);
            GrilleLine(m, f, px, py, 0f, f.Gcy, 0f, 1f, z - dir * (depth - 0.02f), 0.012f, 0.008f, BodyMaterial.RadiatorCore);

            // the frame: a rounded bezel standing proud of the fascia, its lip turning into the opening
            float fw = st.FrameWidth, fh = st.FrameHeight;
            float[] ox = new float[N], oy = new float[N];
            for (int i = 0; i < N; i++)
            {
                int i0 = (i + N - 1) % N, i1 = (i + 1) % N;
                float tx = f.Gx[i1] - f.Gx[i0], ty = f.Gy[i1] - f.Gy[i0], l = MathF.Sqrt(tx * tx + ty * ty) + 1e-9f;
                ox[i] = ty / l; oy[i] = -tx / l;           // outward, for a counter-clockwise outline
            }
            int rIn = m.Count;
            for (int i = 0; i < N; i++) m.Add(new Vec3(f.Gx[i] - ox[i] * 0.002f, f.Gy[i] - oy[i] * 0.002f, z + dir * fh));
            int rMid = m.Count;
            for (int i = 0; i < N; i++) m.Add(new Vec3(f.Gx[i] + ox[i] * fw * 0.5f, f.Gy[i] + oy[i] * fw * 0.5f, z + dir * fh * 1.35f));
            int rOut = m.Count;
            for (int i = 0; i < N; i++) m.Add(new Vec3(f.Gx[i] + ox[i] * fw, f.Gy[i] + oy[i] * fw, z + dir * fh * 0.55f));
            m.Strip(rIn, rMid, N, st.Frame);
            m.Strip(rMid, rOut, N, st.Frame);
            int rOutBase = m.Count;
            for (int i = 0; i < N; i++) m.Add(new Vec3(f.Gx[i] + ox[i] * fw * 1.08f, f.Gy[i] + oy[i] * fw * 1.08f, z - dir * 0.001f));
            m.Strip(m.Copy(rOut, N), rOutBase, N, st.Frame);
            int lip = m.Count;
            for (int i = 0; i < N; i++) m.Add(new Vec3(f.Gx[i] - ox[i] * 0.004f, f.Gy[i] - oy[i] * 0.004f, z - dir * 0.02f));
            m.Strip(m.Copy(rIn, N), lip, N, st.Frame);

            // the bars, clipped to the opening (they end under the frame's lip)
            for (int i = 0; i < N; i++) { px[i] = f.Gcx + (f.Gx[i] - f.Gcx) * 0.995f; py[i] = f.Gcy + (f.Gy[i] - f.Gcy) * 0.995f; }
            float h = f.GY1 - f.GY0, zb = z - dir * 0.014f;
            switch (st.Grille)
            {
                case "slats":
                    {
                        int count = Math.Max(3, (int)(h / 0.03f));
                        for (int i = 0; i < count; i++)
                            GrilleLine(m, f, px, py, 0f, f.GY0 + h * (i + 0.5f) / count, 1f, 0f, zb, 0.0065f, 0.012f, st.Bars);
                        GrilleLine(m, f, px, py, 0f, f.Gcy, 0f, 1f, zb - dir * 0.006f, 0.008f, 0.01f, BodyMaterial.GlossBlack);
                        break;
                    }
                case "bars":
                    {
                        // three heavy chrome bars and a centre post in front of a fine black egg-crate
                        for (int i = 1; i <= 2; i++)
                            GrilleLine(m, f, px, py, 0f, f.GY0 + h * i / 3f, 1f, 0f, z - dir * 0.002f, 0.017f, 0.02f, st.Bars);
                        GrilleLine(m, f, px, py, 0f, f.Gcy, 0f, 1f, z - dir * 0.004f, 0.016f, 0.018f, st.Bars);
                        for (float x = -f.GW; x < f.GW; x += 0.042f)
                            GrilleLine(m, f, px, py, x, f.Gcy, 0f, 1f, z - dir * 0.035f, 0.004f, 0.01f, BodyMaterial.GlossBlack);
                        for (float y = f.GY0 + 0.03f; y < f.GY1; y += 0.06f)
                            GrilleLine(m, f, px, py, 0f, y, 1f, 0f, z - dir * 0.036f, 0.004f, 0.01f, BodyMaterial.GlossBlack);
                        break;
                    }
                case "egg":
                    {
                        for (float y = f.GY0 + 0.022f; y < f.GY1 - 0.01f; y += 0.044f)
                            GrilleLine(m, f, px, py, 0f, y, 1f, 0f, zb, 0.004f, 0.014f, st.Bars);
                        for (float x = 0f; x < f.GW; x += 0.05f)
                            foreach (float sx in x == 0f ? new[] { 0f } : new[] { -x, x })
                                GrilleLine(m, f, px, py, sx, f.Gcy, 0f, 1f, zb - dir * 0.0015f, 0.004f, 0.0135f, st.Bars);
                        break;
                    }
                case "mesh":
                case "race":
                    {
                        // a diamond mesh: two families of diagonal strands, one just behind the other
                        float pitch = st.Grille == "race" ? 0.034f : 0.04f, reach = f.GW + h;
                        for (int fam = 0; fam < 2; fam++)
                        {
                            float sgn = fam == 0 ? 1f : -1f, dx = 0.7071f, dy = 0.7071f * sgn, nx = -dy, ny = dx;
                            for (float o = -reach; o <= reach; o += pitch)
                                GrilleLine(m, f, px, py, f.Gcx + nx * o, f.Gcy + ny * o, dx, dy, zb - dir * 0.004f * fam, 0.0042f, 0.008f, st.Bars);
                        }
                        break;
                    }
                case "honeycomb":
                    {
                        // real hexagonal cells: every edge once
                        const float rho = 0.026f;
                        float colStep = rho * 1.5f, rowStep = rho * 1.7320508f;
                        HashSet<long> done = new HashSet<long>();
                        int col = 0;
                        for (float cx = -f.GW - rho; cx <= f.GW + rho; cx += colStep, col++)
                            for (float cy = f.GY0 - rowStep + ((col & 1) != 0 ? rowStep * 0.5f : 0f); cy <= f.GY1 + rowStep; cy += rowStep)
                                for (int e = 0; e < 6; e++)
                                {
                                    float a0 = MathF.PI / 3f * e, a1 = MathF.PI / 3f * (e + 1);
                                    float x0 = cx + MathF.Cos(a0) * rho, y0 = cy + MathF.Sin(a0) * rho, x1 = cx + MathF.Cos(a1) * rho, y1 = cy + MathF.Sin(a1) * rho;
                                    long key = (long)MathF.Round((x0 + x1) * 2000f) * 100000L + (long)MathF.Round((y0 + y1) * 2000f);
                                    if (!done.Add(key)) continue;
                                    bool in0 = Inside(x0, y0, px, py), in1 = Inside(x1, y1, px, py);
                                    if (!in0 && !in1) continue;
                                    if (in0 != in1)
                                    {
                                        // cut where the edge leaves the opening
                                        float t0, t1;
                                        if (!Clip(x0, y0, x1 - x0, y1 - y0, px, py, out t0, out t1)) continue;
                                        float ta = MathF.Max(0f, t0), tb = MathF.Min(1f, t1);
                                        if (tb <= ta) continue;
                                        float xa = x0 + (x1 - x0) * ta, ya = y0 + (y1 - y0) * ta;
                                        x1 = x0 + (x1 - x0) * tb; y1 = y0 + (y1 - y0) * tb; x0 = xa; y0 = ya;
                                    }
                                    FaceBar(m, f, x0, y0, x1, y1, zb, 0.0035f, 0.01f, st.Bars);
                                }
                        break;
                    }
                case "kidney":
                    {
                        // two kidneys: a body-coloured divider down the middle, fine vertical slats in each half
                        for (float x = 0.03f; x < f.GW; x += 0.024f)
                            foreach (float sx in new[] { -x, x })
                                GrilleLine(m, f, px, py, sx, f.Gcy, 0f, 1f, zb, 0.0045f, 0.012f, st.Bars);
                        FaceBar(m, f, 0f, f.GY0 - fw - 0.006f, 0f, f.GY1 + fw + 0.006f, z + dir * 0.006f, 0.03f, 0.016f, BodyMaterial.Paint);
                        break;
                    }
            }

            // mounting detail: bolt heads on a truck's frame, quick-release fasteners round a stock car's opening
            if (st.Bolts)
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sy in new[] { -1f, 1f })
                    {
                        float x = f.Gcx + sx * (f.GW + fw * 0.5f) * 0.97f, y = (sy < 0f ? f.GY0 : f.GY1) - sy * 0.004f;
                        Stud(m, f, x - sx * 0.02f, y + sy * fw * 0.45f, z + dir * fh * 1.2f, 0.007f, 0.007f, 6, BodyMaterial.Chrome, BodyMaterial.Chrome);
                    }
            if (spec.Racing)
                foreach (float sx in new[] { -0.75f, -0.25f, 0.25f, 0.75f })
                    Stud(m, f, f.Gcx + sx * f.GW, f.GY1 + 0.035f, z, 0.011f, 0.003f, 10, BodyMaterial.Satin, BodyMaterial.Satin);
        }

        // ------------------------------------------------------------------ lamp units

        /// <summary>
        /// A lamp unit in place of the flat lamp band of one end face: a dark housing going back into the body,
        /// reflector bowls, projectors and bulbs inside it (or the tail lamp's light bars and reflector), a daytime
        /// running light strip, and a separate lens over the opening.
        /// </summary>
        static void LampUnit(Mesh m, FrontStyle st, NoseFace f, bool right)
        {
            // the outline of the opening: outer ring and inner ring, rows 4 to 6
            int[] js = { 4, 5, 6 };
            Func<int, int> col = j => right ? j : (Ring - j) % Ring;
            const int no = 6;
            Vec3[] o = new Vec3[no];
            for (int q = 0; q < 3; q++) { o[q] = m.P(f.Ring0 + col(js[q])); o[no - 1 - q] = m.P(f.Inner + col(js[q])); }
            bool front = f.Dir > 0f;
            float dir = f.Dir, zr = f.ZRing;
            Vec3 c = Vec3.Zero;
            foreach (Vec3 p in o) c = c + p * (1f / no);
            Vec3 fwd = new Vec3(0f, 0f, dir);

            // housing: walls back into the body, and its back
            int rim = m.Count;
            foreach (Vec3 p in o) m.Add(p - fwd * 0.002f);
            int back = m.Count;
            foreach (Vec3 p in o) { Vec3 q = c + (p - c) * 0.88f; m.Add(new Vec3(q.X, q.Y, zr - dir * 0.085f)); }
            m.Strip(rim, back, no, BodyMaterial.LampHousing);
            m.Fan(m.Copy(back, no), no, new Vec3(c.X, c.Y, zr - dir * 0.085f), BodyMaterial.LampHousing);

            // the lens over the whole opening, slightly domed
            int lens = m.Count;
            foreach (Vec3 p in o) m.Add(p + fwd * 0.001f);
            m.Fan(lens, no, c + fwd * 0.012f, front ? BodyMaterial.Lens : BodyMaterial.TailLens);

            float[] px = new float[no], py = new float[no];
            for (int q = 0; q < no; q++) { px[q] = o[q].X; py[q] = o[q].Y; }
            // the indicator: a slim amber light along the bottom edge of the unit, on its own reflector strip
            {
                Vec3 e0 = o[0], e1 = o[no - 1];
                float h = MathF.Min(MathF.Abs(o[1].Y - o[0].Y), MathF.Abs(o[no - 2].Y - o[no - 1].Y));
                Vec3 lift = new Vec3(0f, h * 0.32f, 0f), in0 = (e1 - e0) * 0.1f;
                BodyMaterial amber = front ? (right ? BodyMaterial.IndicatorFrontRight : BodyMaterial.IndicatorFrontLeft) : (right ? BodyMaterial.IndicatorRearRight : BodyMaterial.IndicatorRearLeft);
                Vec3 p0 = e0 + in0 + lift, p1 = e1 - in0 + lift;
                Bar(m, new Vec3(p0.X, p0.Y, zr - dir * 0.03f), new Vec3(p1.X, p1.Y, zr - dir * 0.03f), fwd, h * 0.2f, 0.004f, BodyMaterial.Reflector);
                Bar(m, new Vec3(p0.X, p0.Y, zr - dir * 0.016f), new Vec3(p1.X, p1.Y, zr - dir * 0.016f), fwd, h * 0.12f, 0.005f, amber);
                // the lamp proper keeps above it
                for (int q = 0; q < no; q++) if (q == 0 || q == no - 1) py[q] += h * 0.55f;
            }
            float uMin = float.MaxValue, uMax = float.MinValue;
            foreach (Vec3 p in o) { uMin = MathF.Min(uMin, MathF.Abs(p.X)); uMax = MathF.Max(uMax, MathF.Abs(p.X)); }
            float sx = right ? 1f : -1f, zIn = zr - dir * 0.008f;

            if (!front)
            {
                // tail lamp: a ribbed reflector behind two light bars, a reversing lamp at the inner end
                float t0, t1;
                for (float u = uMin + 0.015f; u < uMax - 0.01f; u += 0.018f)
                    if (Clip(sx * u, c.Y, 0f, 1f, px, py, out t0, out t1))
                        Bar(m, new Vec3(sx * u, c.Y + t0 * 0.85f, zr - dir * 0.05f), new Vec3(sx * u, c.Y + t1 * 0.85f, zr - dir * 0.05f), fwd, 0.006f, 0.008f, BodyMaterial.Reflector);
                foreach (float share in new[] { 0.32f, 0.7f })
                {
                    float lo, hi, y = c.Y;
                    if (Clip(sx * (uMin + uMax) * 0.5f, c.Y, 0f, 1f, px, py, out lo, out hi)) y = c.Y + lo + (hi - lo) * share;
                    if (!Clip(0f, y, 1f, 0f, px, py, out t0, out t1)) continue;
                    // the inner quarter is left for the reversing lamp
                    float x0 = right ? t0 + (t1 - t0) * 0.25f : t0 + 0.012f, x1 = right ? t1 - 0.012f : t1 - (t1 - t0) * 0.25f;
                    Bar(m, new Vec3(x0, y, zIn - dir * 0.006f), new Vec3(x1, y, zIn - dir * 0.006f), fwd, 0.011f, 0.006f, BodyMaterial.Taillight);
                }
                float ru = uMin + 0.03f;
                if (Clip(sx * ru, c.Y, 0f, 1f, px, py, out t0, out t1))
                    Bar(m, new Vec3(sx * ru, c.Y + t0 * 0.6f, zIn - dir * 0.008f), new Vec3(sx * ru, c.Y + t1 * 0.6f, zIn - dir * 0.008f), fwd, 0.014f, 0.006f, BodyMaterial.ReverseLamp);
                return;
            }

            // head lamp: one or two bowls side by side, each a reflector with a bulb, or a projector
            string kind = st.Lamp;
            // each car its own lamps: one big round (old trucks), two side by side, three in a row (the 90s saloon),
            // one wide rectangular reflector (the estate), a slim slit of a projector (the coupe), and so on
            int count = kind == "round" || kind == "rect" || kind == "slit" || kind == "rect_chrome" ? 1 : kind == "triple" ? 3 : 2;
            float span = (uMax - uMin) / count;
            for (int e = 0; e < count; e++)
            {
                // inner element first (nearer the grille)
                float u = uMin + span * (e + 0.5f) + (count == 2 ? (e == 0 ? 0.008f : -0.004f) : 0f), lo, hi;
                if (!Clip(sx * u, c.Y, 0f, 1f, px, py, out lo, out hi)) continue;
                float yc = c.Y + (lo + hi) * 0.5f, r = MathF.Min((hi - lo) * 0.4f, span * 0.42f);
                if (kind == "round") r = MathF.Min((hi - lo) * 0.44f, span * 0.46f);
                if (kind == "rect_chrome")
                {
                    // a big square-cut lamp: a chrome surround, the multi-facet reflector, the bulb
                    float hw2 = span * 0.46f, hh = (hi - lo) * 0.4f;
                    Vec3 rc = new Vec3(sx * u, yc, zIn);
                    Box(m.V, m.T, m.M, BodyMaterial.Chrome, rc.X, rc.Y, rc.Z - fwd.Z * 0.012f, hw2 * 1.06f, hh * 1.12f, 0.012f, 0f);
                    Box(m.V, m.T, m.M, BodyMaterial.LampHousing, rc.X, rc.Y, rc.Z - fwd.Z * 0.02f, hw2, hh, 0.016f, 0f);
                    for (int k = 0; k < 5; k++)
                    {
                        float x = rc.X - hw2 * 0.8f + hw2 * 1.6f * k / 4f;
                        Bar(m, new Vec3(x, rc.Y - hh * 0.85f, rc.Z), new Vec3(x, rc.Y + hh * 0.85f, rc.Z), fwd, 0.003f, 0.003f, BodyMaterial.Reflector);
                    }
                    Cylinder(m, rc - fwd * 0.02f, fwd, MathF.Min(hw2, hh) * 0.2f, 0.025f, 8, BodyMaterial.Headlight);
                    continue;
                }
                if (kind == "rect" || (kind == "rect_proj" && e == 1))
                {
                    // a wide rectangular reflector: a shallow housing, horizontal facet bars across the reflector, the bulb
                    float hw2 = span * 0.44f, hh = (hi - lo) * 0.34f;
                    Vec3 rc = new Vec3(sx * u, yc, zIn);
                    Box(m.V, m.T, m.M, BodyMaterial.LampHousing, rc.X, rc.Y, rc.Z - fwd.Z * 0.02f, hw2, hh, 0.018f, 0f);
                    for (int k = 0; k < 4; k++)
                    {
                        float y = rc.Y - hh * 0.75f + hh * 1.5f * k / 3f;
                        Bar(m, new Vec3(rc.X - hw2 * 0.9f, y, rc.Z + fwd.Z * 0.0f), new Vec3(rc.X + hw2 * 0.9f, y, rc.Z + fwd.Z * 0.0f), fwd, 0.004f, 0.003f, BodyMaterial.Reflector);
                    }
                    Cylinder(m, rc - fwd * 0.02f, fwd, MathF.Min(hw2, hh) * 0.22f, 0.025f, 8, BodyMaterial.Headlight);
                    continue;
                }
                if (kind == "slit")
                {
                    // a slim slit: a long low housing with a small projector at its outer end and a lit strip along it
                    float hw2 = span * 0.46f, hh = MathF.Min((hi - lo) * 0.18f, 0.035f);
                    Vec3 rc = new Vec3(sx * u, yc, zIn);
                    Box(m.V, m.T, m.M, BodyMaterial.LampHousing, rc.X, rc.Y, rc.Z - fwd.Z * 0.015f, hw2, hh, 0.015f, 0f);
                    Vec3 pj = new Vec3(rc.X + sx * hw2 * 0.55f, rc.Y, rc.Z);
                    Cylinder(m, pj - fwd * 0.02f, fwd, hh * 0.8f, 0.028f, 12, BodyMaterial.LampHousing);
                    Disc(m, pj - fwd * 0.003f, fwd, hh * 0.65f, 10, BodyMaterial.Headlight);
                    Bar(m, new Vec3(rc.X - sx * hw2 * 0.85f, rc.Y, rc.Z), new Vec3(rc.X + sx * hw2 * 0.25f, rc.Y, rc.Z), fwd, 0.006f, 0.004f, BodyMaterial.Headlight);
                    continue;
                }
                if (kind == "triple") r = MathF.Min((hi - lo) * 0.36f, span * 0.44f);
                bool projector = kind == "projector2" || (kind == "projector" && e == 0) || (kind == "rect_proj" && e == 0) || (kind == "triple" && e == 1);
                Vec3 at = new Vec3(sx * u, yc, zIn);
                Bowl(m, at, fwd, r, kind == "twin_round" || kind == "round" ? BodyMaterial.Chrome : BodyMaterial.LampHousing);
                if (projector)
                {
                    // a projector: a short barrel, a clear condenser lens, the lit lamp behind it
                    float pr = r * 0.6f;
                    Cylinder(m, at - fwd * 0.03f, fwd, pr, 0.034f, 14, BodyMaterial.LampHousing);
                    Annulus(m, at + fwd * 0.004f, fwd, pr, pr * 1.18f, 14, BodyMaterial.Chrome);
                    Disc(m, at - fwd * 0.004f, fwd, pr * 0.8f, 12, BodyMaterial.Headlight);
                    int lr = m.Count;
                    for (int k = 0; k < 14; k++) { float a = MathF.PI * 2f * k / 14; m.Add(at + new Vec3(MathF.Cos(a) * pr, MathF.Sin(a) * pr, 0f) + fwd * 0.004f); }
                    m.Fan(lr, 14, at + fwd * 0.014f, BodyMaterial.Lens);
                }
                else
                {
                    // a bulb in the middle of the bowl, with its cap
                    Cylinder(m, at - fwd * 0.035f, fwd, r * 0.12f, 0.03f, 8, BodyMaterial.Headlight);
                    Disc(m, at - fwd * 0.004f, fwd, r * 0.16f, 8, BodyMaterial.Chrome);
                    if (kind == "twin_round") Annulus(m, at + fwd * 0.002f, fwd, r * 0.98f, r * 1.12f, 18, BodyMaterial.Chrome);
                }
            }
            if (st.Drl)
            {
                // an L-shaped light strip along the bottom and outer edge, just behind the lens
                Vec3[] path = { o[5], o[0], o[1], o[2] };
                for (int q = 0; q + 1 < path.Length; q++)
                {
                    Vec3 p0 = c + (path[q] - c) * 0.86f, p1 = c + (path[q + 1] - c) * 0.86f;
                    Bar(m, new Vec3(p0.X, p0.Y, zIn), new Vec3(p1.X, p1.Y, zIn), fwd, 0.0045f, 0.004f, BodyMaterial.Drl);
                }
            }
        }

        static void Frame(Vec3 axis, out Vec3 u, out Vec3 v)
        {
            u = MathF.Abs(axis.Y) < 0.9f ? Vec3.Cross(Vec3.Up, axis).Normalized : new Vec3(1f, 0f, 0f);
            v = Vec3.Cross(axis, u);
        }

        /// <summary>A reflector bowl opening towards axis: a polished parabola-like cup and a flat bezel ring round its mouth.</summary>
        static void Bowl(Mesh m, Vec3 at, Vec3 axis, float r, BodyMaterial bezel)
        {
            Vec3 u, v;
            Frame(axis, out u, out v);
            const int seg = 12;
            float[] rs = { 1f, 0.72f, 0.3f }, zs = { 0f, -0.024f, -0.046f };
            int first = m.Count;
            for (int ring = 0; ring < rs.Length; ring++)
                for (int k = 0; k < seg; k++)
                {
                    float a = MathF.PI * 2f * k / seg;
                    m.Add(at + (u * MathF.Cos(a) + v * MathF.Sin(a)) * (r * rs[ring]) + axis * zs[ring]);
                }
            for (int ring = 0; ring + 1 < rs.Length; ring++) m.Strip(first + ring * seg, first + (ring + 1) * seg, seg, BodyMaterial.Reflector);
            m.Fan(first + (rs.Length - 1) * seg, seg, at + axis * -0.052f, BodyMaterial.Reflector);
            Annulus(m, at + axis * 0.001f, axis, r, r * 1.14f, seg, bezel);
        }

        static void Annulus(Mesh m, Vec3 at, Vec3 axis, float r0, float r1, int seg, BodyMaterial mat)
        {
            Vec3 u, v;
            Frame(axis, out u, out v);
            int a = m.Count;
            for (int k = 0; k < seg; k++) { float t = MathF.PI * 2f * k / seg; m.Add(at + (u * MathF.Cos(t) + v * MathF.Sin(t)) * r0); }
            int b = m.Count;
            for (int k = 0; k < seg; k++) { float t = MathF.PI * 2f * k / seg; m.Add(at + (u * MathF.Cos(t) + v * MathF.Sin(t)) * r1); }
            m.Strip(a, b, seg, mat);
        }

        static void Disc(Mesh m, Vec3 at, Vec3 axis, float r, int seg, BodyMaterial mat)
        {
            Vec3 u, v;
            Frame(axis, out u, out v);
            int a = m.Count;
            for (int k = 0; k < seg; k++) { float t = MathF.PI * 2f * k / seg; m.Add(at + (u * MathF.Cos(t) + v * MathF.Sin(t)) * r); }
            m.Fan(a, seg, at, mat);
        }

        /// <summary>An open tube from at, length len along axis, with a cap at its far end.</summary>
        static void Cylinder(Mesh m, Vec3 at, Vec3 axis, float r, float len, int seg, BodyMaterial mat)
        {
            Vec3 u, v;
            Frame(axis, out u, out v);
            int a = m.Count;
            for (int k = 0; k < seg; k++) { float t = MathF.PI * 2f * k / seg; m.Add(at + (u * MathF.Cos(t) + v * MathF.Sin(t)) * r); }
            int b = m.Count;
            for (int k = 0; k < seg; k++) { float t = MathF.PI * 2f * k / seg; m.Add(at + (u * MathF.Cos(t) + v * MathF.Sin(t)) * r + axis * len); }
            m.Strip(a, b, seg, mat);
            m.Fan(m.Copy(b, seg), seg, at + axis * (len * 1.02f), mat);
        }

        // ------------------------------------------------------------------ mirrors, seals, wipers, panel gaps

        /// <summary>A door mirror: a stalk from the door, a rounded housing and the glass facing back.</summary>
        static void Mirror(Mesh m, VehicleSpec spec, float side, float hw, float cabinFront)
        {
            float cx = side * (hw + 0.07f), cy = spec.BeltY + 0.09f, cz = cabinFront - 0.12f;
            BodyMaterial shell = spec.Racing || spec.Id == "pickup" || spec.Id == "tow_truck" ? BodyMaterial.Trim : BodyMaterial.Paint;
            const int seg = 14;
            float ha = 0.085f, hb = 0.052f;
            float[] zs = { -0.032f, 0.0f, 0.028f, 0.046f }, ss = { 1f, 0.985f, 0.8f, 0.46f };
            int first = m.Count;
            for (int ring = 0; ring < zs.Length; ring++)
                for (int k = 0; k < seg; k++)
                {
                    float a = MathF.PI * 2f * k / seg, c = MathF.Cos(a), s = MathF.Sin(a);
                    // a rounded rectangle, a little taller on the outboard side
                    float r = MathF.Pow(MathF.Pow(MathF.Abs(c) / ha, 3f) + MathF.Pow(MathF.Abs(s) / hb, 3f), -1f / 3f);
                    float lift = c * side > 0f ? 1f + 0.12f * c * side : 1f;
                    m.Add(new Vec3(cx + c * r * ss[ring], cy + s * r * ss[ring] * lift, cz + zs[ring]));
                }
            for (int ring = 0; ring + 1 < zs.Length; ring++) m.Strip(first + ring * seg, first + (ring + 1) * seg, seg, shell);
            m.Fan(m.Copy(first + (zs.Length - 1) * seg, seg), seg, new Vec3(cx, cy, cz + 0.052f), shell);
            // the back: a black rim, then the glass set into it
            int rim = m.Copy(first, seg), inner = m.Count;
            for (int k = 0; k < seg; k++) { Vec3 p = m.P(first + k); m.Add(new Vec3(cx + (p.X - cx) * 0.88f, cy + (p.Y - cy) * 0.86f, cz - 0.026f)); }
            m.Strip(rim, inner, seg, BodyMaterial.Trim);
            m.Fan(m.Copy(inner, seg), seg, new Vec3(cx, cy, cz - 0.024f), BodyMaterial.MirrorGlass);
            // the stalk and its foot on the door
            Bar(m, new Vec3(side * hw * 0.955f, cy - 0.035f, cz + 0.012f), new Vec3(cx - side * 0.05f, cy - 0.022f, cz + 0.002f), new Vec3(0f, 1f, 0f), 0.022f, 0.011f, BodyMaterial.Trim);
            Box(m.V, m.T, m.M, BodyMaterial.Trim, side * hw * 0.965f, cy - 0.04f, cz + 0.02f, 0.012f, 0.032f, 0.055f, 0f);
        }

        /// <summary>
        /// Rubber seals round every window: a rounded bead along each edge where glass meets the body.
        /// Along the bottom of the side windows some cars have a chrome belt moulding instead.
        /// </summary>
        static void Seals(Mesh m, FrontStyle st, int loftTris, int loftVerts, List<sbyte> region, List<int[]> doorRanges)
        {
            Vec3[] nrm = new Vec3[loftVerts];
            Dictionary<long, int> edges = new Dictionary<long, int>();
            for (int t = 0; t < loftTris; t++)
            {
                int a = m.T[t * 3], b = m.T[t * 3 + 1], c = m.T[t * 3 + 2];
                Vec3 n = Vec3.Cross(m.P(b) - m.P(a), m.P(c) - m.P(a));
                nrm[a] = nrm[a] + n; nrm[b] = nrm[b] + n; nrm[c] = nrm[c] + n;
            }
            for (int t = 0; t < loftTris; t++)
                for (int e = 0; e < 3; e++)
                {
                    int i = m.T[t * 3 + e], j = m.T[t * 3 + (e + 1) % 3];
                    long key = Math.Min(i, j) * 1000000L + Math.Max(i, j);
                    int other;
                    if (!edges.TryGetValue(key, out other)) { edges[key] = t; continue; }
                    bool ga = m.M[t] == (byte)BodyMaterial.Glass, gb = m.M[other] == (byte)BodyMaterial.Glass;
                    if (ga == gb) continue;
                    int glassTri = ga ? t : other;
                    Vec3 pa = m.P(i), pb = m.P(j), d = pb - pa;
                    Vec3 n = (nrm[i] + nrm[j]).Normalized;
                    Vec3 gc = (m.P(m.T[glassTri * 3]) + m.P(m.T[glassTri * 3 + 1]) + m.P(m.T[glassTri * 3 + 2])) * (1f / 3f);
                    Vec3 s = Vec3.Cross(n, d).Normalized;
                    if (Vec3.Dot(s, gc - pa) < 0f) s = -s;                 // s points onto the glass
                    float len = d.Length;
                    bool belt = st.BeltChrome && MathF.Abs(d.Z) > 0.85f * len && MathF.Abs(n.X) > 0.5f && gc.Y > (pa.Y + pb.Y) * 0.5f;
                    float w = belt ? 0.009f : 0.0065f, h = belt ? 0.0045f : 0.005f;
                    Vec3 shift = belt ? s * -0.005f : Vec3.Zero;
                    // a rounded bead: from the glass up over a ridge and down onto the body (smooth normals round it)
                    int o = m.Count;
                    foreach (Vec3 p in new[] { pa, pb })
                    {
                        Vec3 q = p + shift;
                        m.Add(q + s * w + n * 0.0006f); m.Add(q + n * h); m.Add(q - s * w + n * 0.0006f);
                    }
                    BodyMaterial mat = belt ? BodyMaterial.Chrome : BodyMaterial.Rubber;
                    m.Quad(o, o + 3, o + 4, o + 1, mat); m.Quad(o + 1, o + 4, o + 5, o + 2, mat);
                    // a seal on a door window moves with the door
                    sbyte ri = i < region.Count ? region[i] : (sbyte)-1, rj = j < region.Count ? region[j] : (sbyte)-1;
                    if (ri >= 0 && ri == rj) doorRanges.Add(new[] { o, m.Count, (int)ri });
                }
        }

        /// <summary>Two wiper arms with their blades, parked along the bottom of the windscreen.</summary>
        static void Wipers(Mesh m, VehicleSpec spec, List<float[]> top, float cabinFront, float hw)
        {
            if (spec.Racing) return;
            float z = cabinFront + 0.15f, y = Eval(top, z);
            float slope = (Eval(top, z + 0.04f) - Eval(top, z - 0.04f)) / 0.08f;
            Vec3 n = new Vec3(0f, 1f, -slope).Normalized;
            float half = hw * 0.56f;
            foreach (float[] blade in new[] { new[] { -half, -0.06f * hw }, new[] { 0f, half * 0.92f } })
            {
                Func<float, Vec3> on = x => new Vec3(x, y - 0.03f * (x / half) * (x / half) + 0.004f, z) + n * 0.016f;
                // the blade in three pieces following the glass, its rubber edge underneath
                for (int k = 0; k < 3; k++)
                {
                    float x0 = blade[0] + (blade[1] - blade[0]) * k / 3f, x1 = blade[0] + (blade[1] - blade[0]) * (k + 1) / 3f;
                    Bar(m, on(x0), on(x1), n, 0.006f, 0.007f, BodyMaterial.GlossBlack);
                    Bar(m, on(x0) - n * 0.01f, on(x1) - n * 0.01f, n, 0.0015f, 0.003f, BodyMaterial.Rubber);
                }
                // the arm, from its pivot at the base of the screen to the blade's middle
                float xp = blade[0] + (blade[1] - blade[0]) * 0.2f, xm = (blade[0] + blade[1]) * 0.5f;
                Bar(m, new Vec3(xp, y - 0.02f, z + 0.06f) + n * 0.012f, on(xm) + n * 0.012f, n, 0.007f, 0.006f, BodyMaterial.GlossBlack);
                Box(m.V, m.T, m.M, BodyMaterial.GlossBlack, xp, y - 0.018f, z + 0.06f, 0.014f, 0.01f, 0.014f, 0f);
            }
        }

        /// <summary>Shut lines where the hood, the boot lid or a bumper cover meets the painted body.</summary>
        static void PanelGaps(List<int> tris, List<byte> mats, int loftTris, List<int> seams, int sections)
        {
            // the front edge of the hood and the back edge of the boot lid, where they meet the end faces
            for (int k = 0; k < Ring; k++)
            {
                if (mats[((sections - 2) * Ring + k) * 2] == (byte)BodyMaterial.Hood) { seams.Add((sections - 1) * Ring + k); seams.Add((sections - 1) * Ring + (k + 1) % Ring); }
                if (mats[k * 2] == (byte)BodyMaterial.Trunk) { seams.Add(k); seams.Add((k + 1) % Ring); }
            }
            Func<byte, int> panel = mt => mt == (byte)BodyMaterial.Paint ? 0 : mt == (byte)BodyMaterial.Hood ? 1 : mt == (byte)BodyMaterial.Trunk ? 2 : mt == (byte)BodyMaterial.Bumper ? 3 : -1;
            Dictionary<long, int> edges = new Dictionary<long, int>();
            for (int t = 0; t < loftTris; t++)
                for (int e = 0; e < 3; e++)
                {
                    int i = tris[t * 3 + e], j = tris[t * 3 + (e + 1) % 3];
                    long key = Math.Min(i, j) * 1000000L + Math.Max(i, j);
                    int other;
                    if (!edges.TryGetValue(key, out other)) { edges[key] = t; continue; }
                    int pa = panel(mats[t]), pb = panel(mats[other]);
                    if (pa < 0 || pb < 0 || pa == pb) continue;
                    seams.Add(i); seams.Add(j);
                }
        }
    }
}
