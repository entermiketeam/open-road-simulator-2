using System;
using System.Collections.Generic;

namespace CrashSim.SoftBodyPhysics
{
    /// <summary>
    /// Collisions between different soft bodies: every node of one body is tested against the
    /// collision triangles of the other. A contact exchanges an impulse between the node and the
    /// three triangle nodes (weighted by where the node touches), so momentum is conserved and both
    /// bodies deform. Triangles are found through a uniform grid that is rebuilt only while the
    /// bodies' bounding boxes overlap.
    /// Known limit: edge-against-edge contact is not detected, only node-against-face.
    /// </summary>
    public sealed class BodyContactSolver
    {
        /// <summary>Extra search distance around the collision skin, m. Covers nodes that crossed a face within one substep.</summary>
        public float Slack = 0.03f;
        /// <summary>Normal impulse exchanged between bodies since the last call to <see cref="TakeImpulse"/>, N*s.</summary>
        public double AccumulatedImpulse;
        /// <summary>Parts torn off a body collide with the rest of it (on in the game; off only to measure what it costs).</summary>
        public static bool SelfContacts = true;
        /// <summary>Node-triangle contacts resolved during the last substep.</summary>
        public int LastContactCount;

        Vec3[] _min = new Vec3[4], _max = new Vec3[4];

        public double TakeImpulse()
        {
            double v = AccumulatedImpulse;
            AccumulatedImpulse = 0;
            return v;
        }

        /// <summary>Resolves all body-body contacts for one substep. Touched nodes are flagged for the energy account.</summary>
        internal void Resolve(List<SoftBody> bodies, float h, int stamp)
        {
            int n = bodies.Count;
            if (_min.Length < n) { _min = new Vec3[n]; _max = new Vec3[n]; }
            for (int i = 0; i < n; i++)
            {
                if (bodies[i].Frozen) continue; // asleep: not simulated, takes no part in contacts
                bodies[i].Bounds(out _min[i], out _max[i]);
            }

            LastContactCount = 0;
            _substep++;
            // a part torn off a body (a hood, a wheel, a bumper) is an object of its own: it hits the body it came from
            for (int i = 0; i < n; i++)
            {
                if (!SelfContacts || bodies[i].Frozen || !bodies[i].HasDetachedPart) continue;
                while (_self.Count <= i) _self.Add(new SelfState());
                SelfState ss = _self[i];
                // the grids over the body's own surface are rebuilt every few substeps (with room for what moves meanwhile)
                if (++ss.Age >= SelfRebuild)
                {
                    ss.Age = 0;
                    Vec3 llo, lhi;
                    PartBoxes pb = Boxes(bodies[i], i, h);
                    ss.Near = pb.LooseNear(bodies[i].Parts, 0.3f, out llo, out lhi);
                    if (ss.Near)
                    {
                        // room for what moves before the next rebuild (a car at speed carries its grids along)
                        float reach = bodies[i].CollisionThickness + Slack + MathF.Max(SelfSlack, pb.MaxSpeed * h * (SelfRebuild + 1));
                        Vec3 r = new Vec3(reach, reach, reach);
                        llo = llo - r; lhi = lhi + r;
                        // the torn-off parts near the body: their skins, and their nodes (to test against the rest)
                        int nt = pb.Gather(pb.Tris, true, ref _scratch);
                        ss.Loose.Build(bodies[i], reach, GridSet.Detached, llo, lhi, _scratch, nt);
                        ss.LooseNodesN = pb.Gather(pb.Tris, false, ref ss.LooseNodes);
                        // the parts round them: their nodes (to test against the torn-off skins) and their skins
                        Vec3 slo, shi;
                        pb.Select(llo, lhi, pb.Nodes, out slo, out shi);
                        ss.NearNodesN = pb.Gather(pb.Nodes, false, ref ss.NearNodes);
                        nt = pb.Gather(pb.Nodes, true, ref _scratch);
                        ss.Rest.Build(bodies[i], reach, GridSet.Attached, llo, lhi, _scratch, nt);
                    }
                }
                if (!ss.Near) continue;
                NodesAgainstTriangles(bodies[i], bodies[i], ss.Loose, h, stamp, SelfPass.AnyNode, ss.NearNodes, ss.NearNodesN);
                NodesAgainstTriangles(bodies[i], bodies[i], ss.Rest, h, stamp, SelfPass.LooseNodes, ss.LooseNodes, ss.LooseNodesN);
            }
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    if (bodies[i].Frozen || bodies[j].Frozen) continue;
                    float reach = MathF.Max(bodies[i].CollisionThickness, bodies[j].CollisionThickness) + Slack;
                    if (_min[i].X > _max[j].X + reach || _min[j].X > _max[i].X + reach ||
                        _min[i].Y > _max[j].Y + reach || _min[j].Y > _max[i].Y + reach ||
                        _min[i].Z > _max[j].Z + reach || _min[j].Z > _max[i].Z + reach) continue;
                    // only the parts of each body that come near the other can touch it, and only where they do: the
                    // grids cover just that (a car whose torn-off hood lies by the next car is not searched end to end every substep)
                    PairDirection(bodies[i], i, bodies[j], j, h, stamp, reach);
                    PairDirection(bodies[j], j, bodies[i], i, h, stamp, reach);
                }
        }

        /// <summary>The nodes of <paramref name="a"/> against the triangles of <paramref name="b"/>, block by block.</summary>
        void PairDirection(SoftBody a, int ia, SoftBody b, int ib, float h, int stamp, float reach)
        {
            PartBoxes pa = Boxes(a, ia, h), pb = Boxes(b, ib, h);
            Vec3 r = new Vec3(reach, reach, reach);
            // a's parts within reach of b's box, and the region they cover there
            Vec3 lo, hi;
            if (!pa.Select(_min[ib] - r, _max[ib] + r, pa.Nodes, out lo, out hi)) return;
            // b's parts within reach of that region (they hold the triangles to search), and where those are
            Vec3 lo2, hi2;
            if (!pb.Select(lo - r, hi + r, pb.Tris, out lo2, out hi2)) return;
            lo = Max(lo, lo2) - r; hi = Min(hi, hi2) + r;
            int nt = pb.Gather(pb.Tris, true, ref _scratch);
            _pairGrid.Build(b, b.CollisionThickness + Slack, GridSet.All, lo, hi, _scratch, nt);
            int nn = pa.Gather(pa.Nodes, false, ref _pairNodes);
            NodesAgainstTriangles(a, b, _pairGrid, h, stamp, SelfPass.None, _pairNodes, nn);
        }

        /// <summary>
        /// A body cut into blocks (each part cut by a 0.6 m grid laid over the body as built): the box round each block's
        /// nodes and the triangles hanging from them, measured every few substeps with a margin. The broad phase between
        /// bodies, and between a body and its own torn-off parts, works block by block, so only the nodes and triangles of
        /// the blocks that come near each other are searched.
        /// </summary>
        sealed class PartBoxes
        {
            public Vec3[] Lo = new Vec3[0], Hi = new Vec3[0];
            public bool[] Nodes = new bool[0], Tris = new bool[0];
            public int Count, Substep = -1;
            /// <summary>The fastest node at the last measurement, m/s.</summary>
            public float MaxSpeed;

            int[][] _nodesOf, _trisOf;

            /// <summary>The nodes (or triangles) of the parts marked in <paramref name="use"/>, into <paramref name="buf"/>; how many.</summary>
            public int Gather(bool[] use, bool tris, ref int[] buf)
            {
                int[][] of = tris ? _trisOf : _nodesOf;
                int n = 0;
                for (int k = 0; k < Count; k++) if (use[k]) n += of[k].Length;
                if (buf.Length < n) buf = new int[n * 2];
                n = 0;
                for (int k = 0; k < Count; k++) if (use[k]) { Array.Copy(of[k], 0, buf, n, of[k].Length); n += of[k].Length; }
                return n;
            }

            /// <summary>The part each block belongs to (-1: none). A part is cut into blocks about <see cref="Block"/> across.</summary>
            public int[] PartOf = new int[0];
            int[] _unitOfNode = new int[0];
            const float Block = 0.6f;

            void Lists(SoftBody b)
            {
                int[] np = b.NodePart;
                // blocks: a part cut by a grid laid over the body as it is now (as built, the first time it is needed)
                Dictionary<long, int> units = new Dictionary<long, int>();
                List<int> partOf = new List<int>();
                _unitOfNode = new int[b.NodeCount];
                for (int i = 0; i < b.NodeCount; i++)
                {
                    Vec3 q = b.Pos[i];
                    long key = ((long)(np[i] + 1) << 40) ^ ((long)((int)MathF.Floor(q.X / Block) & 0x3FFF) << 26) ^ ((long)((int)MathF.Floor(q.Y / Block) & 0x1FFF) << 13) ^ ((int)MathF.Floor(q.Z / Block) & 0x1FFF);
                    int u;
                    if (!units.TryGetValue(key, out u)) { u = partOf.Count; units.Add(key, u); partOf.Add(np[i]); }
                    _unitOfNode[i] = u;
                }
                Count = partOf.Count;
                PartOf = partOf.ToArray();
                if (Lo.Length < Count) { Lo = new Vec3[Count]; Hi = new Vec3[Count]; Nodes = new bool[Count]; Tris = new bool[Count]; }
                int[] cn = new int[Count], ct = new int[Count];
                for (int i = 0; i < b.NodeCount; i++) cn[_unitOfNode[i]]++;
                for (int t = 0; t < b.TriCount; t++) ct[_unitOfNode[b.TriA[t]]]++;
                _nodesOf = new int[Count][]; _trisOf = new int[Count][];
                for (int k = 0; k < Count; k++) { _nodesOf[k] = new int[cn[k]]; _trisOf[k] = new int[ct[k]]; cn[k] = ct[k] = 0; }
                for (int i = 0; i < b.NodeCount; i++) { int k = _unitOfNode[i]; _nodesOf[k][cn[k]++] = i; }
                for (int t = 0; t < b.TriCount; t++) { int k = _unitOfNode[b.TriA[t]]; _trisOf[k][ct[k]++] = t; }
                _listNodes = b.NodeCount; _listTris = b.TriCount;
            }
            int _listNodes = -1, _listTris = -1;

            public void Measure(SoftBody b, float margin, float lead)
            {
                if (_nodesOf == null || _listNodes != b.NodeCount || _listTris != b.TriCount) Lists(b);
                Vec3 big = new Vec3(float.MaxValue, float.MaxValue, float.MaxValue);
                for (int k = 0; k < Count; k++) { Lo[k] = big; Hi[k] = -big; }
                int[] np = b.NodePart; Vec3[] pos = b.Pos;
                int[] uon = _unitOfNode; Vec3[] vel = b.Vel;
                float v2 = 0f;
                for (int i = 0, n = b.NodeCount; i < n; i++) { int k = uon[i]; Lo[k] = Min(Lo[k], pos[i]); Hi[k] = Max(Hi[k], pos[i]); v2 = MathF.Max(v2, vel[i].LengthSquared); }
                MaxSpeed = MathF.Sqrt(v2);
                margin += MaxSpeed * lead;                    // as far as the fastest node can go before the next measurement
                bool[] off = b.TriOff;
                for (int t = 0, n = b.TriCount; t < n; t++)
                {
                    if (off[t]) continue;                           // torn skin: not there to touch
                    int k = uon[b.TriA[t]];
                    Vec3 q = pos[b.TriB[t]], w = pos[b.TriC[t]];
                    Lo[k] = Min(Lo[k], Min(q, w)); Hi[k] = Max(Hi[k], Max(q, w));
                }
                Vec3 m = new Vec3(margin, margin, margin);
                for (int k = 0; k < Count; k++) { Lo[k] = Lo[k] - m; Hi[k] = Hi[k] + m; }
            }


            /// <summary>
            /// The torn-off parts that lie within <paramref name="margin"/> of the box round the rest of the body (a hood
            /// lying far behind its car does not), marked in <see cref="Tris"/>; and the box round them.
            /// </summary>
            public bool LooseNear(List<PartInfo> parts, float margin, out Vec3 rlo, out Vec3 rhi)
            {
                Vec3 lo = new Vec3(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
                rlo = lo; rhi = hi;
                for (int k = 0; k < Count; k++)
                    if (Lo[k].X <= Hi[k].X && (PartOf[k] < 0 || !parts[PartOf[k]].Detached)) { lo = Min(lo, Lo[k]); hi = Max(hi, Hi[k]); }
                lo = lo - new Vec3(margin, margin, margin); hi = hi + new Vec3(margin, margin, margin);
                bool any = false;
                for (int k = 0; k < Count; k++)
                {
                    Vec3 a = Lo[k], c = Hi[k];
                    Tris[k] = PartOf[k] >= 0 && parts[PartOf[k]].Detached && a.X <= c.X && !(a.X > hi.X || c.X < lo.X || a.Y > hi.Y || c.Y < lo.Y || a.Z > hi.Z || c.Z < lo.Z);
                    if (!Tris[k]) continue;
                    any = true; rlo = Min(rlo, a); rhi = Max(rhi, c);
                }
                return any;
            }

            /// <summary>Marks the parts whose box reaches into lo .. hi; the region (within lo .. hi) they cover.</summary>
            public bool Select(Vec3 lo, Vec3 hi, bool[] use, out Vec3 rlo, out Vec3 rhi)
            {
                rlo = new Vec3(float.MaxValue, float.MaxValue, float.MaxValue); rhi = -rlo;
                bool any = false;
                for (int k = 0; k < Count; k++)
                {
                    Vec3 a = Lo[k], c = Hi[k];
                    use[k] = !(a.X > hi.X || c.X < lo.X || a.Y > hi.Y || c.Y < lo.Y || a.Z > hi.Z || c.Z < lo.Z);
                    if (!use[k]) continue;
                    any = true;
                    rlo = Min(rlo, Max(a, lo)); rhi = Max(rhi, Min(c, hi));
                }
                return any;
            }
        }

        readonly List<PartBoxes> _boxes = new List<PartBoxes>();
        int _substep;
        const int BoxRefresh = 4;
        const float BoxMargin = 0.05f;

        PartBoxes Boxes(SoftBody b, int index, float h)
        {
            while (_boxes.Count <= index) _boxes.Add(new PartBoxes());
            PartBoxes pb = _boxes[index];
            // measured every few substeps, with room for what moves meanwhile
            if (pb.Substep < 0 || _substep - pb.Substep >= BoxRefresh) { pb.Measure(b, BoxMargin, h * (BoxRefresh + 1)); pb.Substep = _substep; }
            return pb;
        }

        readonly TriangleGrid _pairGrid = new TriangleGrid();
        int[] _scratch = new int[0], _pairNodes = new int[0];

        /// <summary>A body with parts torn off: the grids over them and over the body round them, and the nodes to test.</summary>
        sealed class SelfState
        {
            public readonly TriangleGrid Loose = new TriangleGrid(), Rest = new TriangleGrid();
            public int[] LooseNodes = new int[0], NearNodes = new int[0];
            public int LooseNodesN, NearNodesN, Age = SelfRebuild;
            public bool Near;
        }
        readonly List<SelfState> _self = new List<SelfState>();
        const int SelfRebuild = 4;
        const float SelfSlack = 0.1f;

        static Vec3 Min(Vec3 a, Vec3 b) { return new Vec3(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Min(a.Z, b.Z)); }
        static Vec3 Max(Vec3 a, Vec3 b) { return new Vec3(MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y), MathF.Max(a.Z, b.Z)); }

        enum SelfPass { None, AnyNode, LooseNodes }

        void NodesAgainstTriangles(SoftBody nodes, SoftBody surface, TriangleGrid grid, float h, int stamp, SelfPass pass, int[] list = null, int listCount = 0)
        {
            if (surface.TriCount == 0 || !grid.Valid) return;
            float t = surface.CollisionThickness;
            float reach = t + Slack;
            bool self = pass != SelfPass.None;
            int[] nodePart = nodes.NodePart;
            List<PartInfo> parts = nodes.Parts;

            Vec3[] np = nodes.Pos, nv = nodes.Vel, sp = surface.Pos, sv = surface.Vel;
            float[] nInv = nodes.InvMass, sInv = surface.InvMass;
            int[] ta = surface.TriA, tb = surface.TriB, tc = surface.TriC;
            double impulse = 0;

            for (int ni = 0, count = list != null ? listCount : nodes.NodeCount; ni < count; ni++)
            {
                int i = list != null ? list[ni] : ni;
                int first, end;
                // against its own body: only a node of a torn-off part against the rest, or the rest against a torn-off part
                int pi = self ? nodePart[i] : -1;
                if (pass == SelfPass.LooseNodes && (pi < 0 || !parts[pi].Detached)) continue;
                if (!grid.Cell(in np[i], out first, out end)) continue;
                for (int k = first; k < end; k++)
                {
                    int tri = grid.Items[k];
                    if (surface.TriOff[tri]) continue;             // torn skin, or the gap to a part that has come off
                    int ia = ta[tri], ib = tb[tri], ic = tc[tri];
                    if (self)
                    {
                        if (ia == i || ib == i || ic == i) continue;
                        if (nodePart[ia] == pi) continue;       // its own part (the grids hold no seams between parts)
                    }
                    Vec3 p = np[i], a = sp[ia], b = sp[ib], c = sp[ic];
                    Vec3 ab = b - a, ac = c - a;
                    Vec3 nrm = Vec3.Cross(ab, ac);
                    float area2 = nrm.Length;
                    if (area2 < 1e-9f) continue;
                    nrm = nrm * (1f / area2);
                    Vec3 ap = p - a;
                    float dist = Vec3.Dot(ap, nrm);
                    if (dist > reach || dist < -reach) continue;

                    // Where does the node project onto the triangle?
                    Vec3 q = ap - nrm * dist;
                    float d00 = Vec3.Dot(ab, ab), d01 = Vec3.Dot(ab, ac), d11 = Vec3.Dot(ac, ac);
                    float d20 = Vec3.Dot(q, ab), d21 = Vec3.Dot(q, ac);
                    float den = d00 * d11 - d01 * d01;
                    if (den < 1e-12f) continue;
                    float wb = (d11 * d20 - d01 * d21) / den;
                    float wc = (d00 * d21 - d01 * d20) / den;
                    float wa = 1f - wb - wc;
                    const float tol = -0.02f;
                    if (wa < tol || wb < tol || wc < tol) continue;

                    // The node belongs on the side of the face it was on before this substep, so a node
                    // that slipped through a thin panel within one step is still pushed back correctly.
                    Vec3 va = sv[ia], vb = sv[ib], vc = sv[ic], vp = nv[i];
                    Vec3 a0 = a - va * h;
                    Vec3 n0 = Vec3.Cross(b - vb * h - a0, c - vc * h - a0);
                    float side = Vec3.Dot(p - vp * h - a0, n0) >= 0f ? 1f : -1f;
                    float pen = t - side * dist;
                    if (pen <= 0f) continue;
                    nrm = nrm * side;

                    if (wa < 0f) wa = 0f;
                    if (wb < 0f) wb = 0f;
                    if (wc < 0f) wc = 0f;
                    float ws = 1f / (wa + wb + wc);
                    wa *= ws; wb *= ws; wc *= ws;

                    float ip = nInv[i], iA = sInv[ia], iB = sInv[ib], iC = sInv[ic];
                    float invEff = ip + wa * wa * iA + wb * wb * iB + wc * wc * iC;

                    nodes.Touch(i, stamp); surface.Touch(ia, stamp); surface.Touch(ib, stamp); surface.Touch(ic, stamp);

                    // Separate the node and the face, each moving in proportion to how light it is.
                    Vec3 push = nrm * (pen / invEff);
                    np[i] = p + push * ip;
                    sp[ia] = a - push * (wa * iA);
                    sp[ib] = b - push * (wb * iB);
                    sp[ic] = c - push * (wc * iC);

                    Vec3 rel = vp - (va * wa + vb * wb + vc * wc);
                    float vn = Vec3.Dot(rel, nrm);
                    if (vn >= 0f) continue;

                    float jn = -vn / invEff; // perfectly inelastic along the normal
                    Vec3 imp = nrm * jn;
                    Vec3 tangent = rel - nrm * vn;
                    float tl = tangent.Length;
                    if (tl > 1e-6f)
                    {
                        float mu = MathF.Min(nodes.Friction[i], MathF.Min(surface.Friction[ia], MathF.Min(surface.Friction[ib], surface.Friction[ic])));
                        float jt = MathF.Min(mu * jn, tl / invEff);
                        imp = imp - tangent * (jt / tl);
                    }

                    nv[i] = vp + imp * ip;
                    sv[ia] = va - imp * (wa * iA);
                    sv[ib] = vb - imp * (wb * iB);
                    sv[ic] = vc - imp * (wc * iC);
                    impulse += jn;
                    LastContactCount++;
                }
            }
            AccumulatedImpulse += impulse;
        }
    }

    /// <summary>Which of a body's triangles a grid holds: all, only the torn-off parts' own, or only the attached parts' own.</summary>
    enum GridSet { All, Detached, Attached }

    /// <summary>Uniform grid over one body's collision triangles. Buffers are reused, so rebuilding does not allocate.</summary>
    sealed class TriangleGrid
    {
        public bool Valid;
        public int[] Items = new int[256];

        Vec3 _min;
        float _invCell;
        int _nx, _ny, _nz;
        int[] _start = new int[1];
        int[] _fill = new int[1];

        const int MaxCellsPerAxis = 48;

        /// <summary>The triangles of <paramref name="set"/> that reach into the box lo .. hi.</summary>
        public void Build(SoftBody body, float reach, GridSet set, Vec3 min, Vec3 max, int[] triList = null, int triCount = 0)
        {
            Valid = false;
            if (min.X > max.X || min.Y > max.Y || min.Z > max.Z) return;
            int[] np = body.NodePart;
            List<PartInfo> parts = body.Parts;
            Vec3 size = max - min;
            // cells about the size of a collision triangle: much finer and every triangle lands in hundreds of
            // cells, which made the grid rebuild (every substep while two bodies touch) the most expensive part
            float cell = MathF.Max(0.45f, MathF.Max(size.X, MathF.Max(size.Y, size.Z)) / MaxCellsPerAxis);
            _min = min; _invCell = 1f / cell;
            _nx = (int)(size.X * _invCell) + 1; _ny = (int)(size.Y * _invCell) + 1; _nz = (int)(size.Z * _invCell) + 1;
            int cells = _nx * _ny * _nz;
            if (_start.Length < cells + 1) { _start = new int[cells + 1]; _fill = new int[cells + 1]; }
            Array.Clear(_start, 0, cells + 1);

            Vec3[] pos = body.Pos;
            int[] ta = body.TriA, tb = body.TriB, tc = body.TriC;
            bool[] off = body.TriOff;
            int tris = triList != null ? triCount : body.TriCount;
            if (_cand.Length < tris * 7) _cand = new int[tris * 7];
            int nc = 0;
            // one pass picks the triangles in the box and counts them into their cells; the second fills just those in
            for (int ti = 0; ti < tris; ti++)
            {
                int t = triList != null ? triList[ti] : ti;
                if (off[t]) continue;
                int ia = ta[t], ib = tb[t], ic = tc[t];
                if (set != GridSet.All)
                {
                    int pt = np[ia];
                    if (np[ib] != pt || np[ic] != pt) continue;                      // a seam between parts
                    bool loose = pt >= 0 && parts[pt].Detached;
                    if (loose != (set == GridSet.Detached)) continue;
                }
                Vec3 a = pos[ia], b = pos[ib], c = pos[ic];
                float lx = MathF.Min(a.X, MathF.Min(b.X, c.X)) - reach, hx = MathF.Max(a.X, MathF.Max(b.X, c.X)) + reach;
                if (hx < min.X || lx > max.X) continue;
                float ly = MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - reach, hy = MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + reach;
                if (hy < min.Y || ly > max.Y) continue;
                float lz = MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) - reach, hz = MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) + reach;
                if (hz < min.Z || lz > max.Z) continue;
                int x0 = Index(lx - min.X, _nx), x1 = Index(hx - min.X, _nx);
                int y0 = Index(ly - min.Y, _ny), y1 = Index(hy - min.Y, _ny);
                int z0 = Index(lz - min.Z, _nz), z1 = Index(hz - min.Z, _nz);
                _cand[nc++] = t; _cand[nc++] = x0; _cand[nc++] = x1; _cand[nc++] = y0; _cand[nc++] = y1; _cand[nc++] = z0; _cand[nc++] = z1;
                for (int z = z0; z <= z1; z++)
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++) _start[(z * _ny + y) * _nx + x + 1]++;
            }
            for (int i = 0; i < cells; i++) _start[i + 1] += _start[i];
            if (Items.Length < _start[cells]) Items = new int[_start[cells] * 2];
            Array.Copy(_start, _fill, cells);
            for (int k = 0; k < nc; k += 7)
            {
                int t = _cand[k];
                for (int z = _cand[k + 5]; z <= _cand[k + 6]; z++)
                    for (int y = _cand[k + 3]; y <= _cand[k + 4]; y++)
                        for (int x = _cand[k + 1]; x <= _cand[k + 2]; x++) Items[_fill[(z * _ny + y) * _nx + x]++] = t;
            }
            Valid = true;
        }

        int[] _cand = new int[0];

        int Index(float offset, int n)
        {
            int i = (int)(offset * _invCell);
            return i < 0 ? 0 : i >= n ? n - 1 : i;
        }

        /// <summary>Triangles that can touch a point: Items[first .. end).</summary>
        public bool Cell(in Vec3 p, out int first, out int end)
        {
            first = end = 0;
            float fx = (p.X - _min.X) * _invCell, fy = (p.Y - _min.Y) * _invCell, fz = (p.Z - _min.Z) * _invCell;
            if (fx < 0f || fy < 0f || fz < 0f) return false;
            int x = (int)fx, y = (int)fy, z = (int)fz;
            if (x >= _nx || y >= _ny || z >= _nz) return false;
            int cellIndex = (z * _ny + y) * _nx + x;
            first = _start[cellIndex]; end = _start[cellIndex + 1];
            return end > first;
        }
    }
}
