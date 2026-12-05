using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CrashSim.SoftBodyPhysics
{
    /// <summary>Where the energy of the simulation went. Joules, cumulative.</summary>
    public struct EnergyLedger
    {
        /// <summary>Permanent deformation of beams.</summary>
        public double Plastic;
        /// <summary>Internal beam damping.</summary>
        public double Damping;
        /// <summary>Lost in contacts: inelastic impact and friction.</summary>
        public double Contact;
        /// <summary>Elastic energy released when beams ruptured.</summary>
        public double Rupture;
        /// <summary>Work put INTO the bodies by obstacles moving at a prescribed velocity (press plates).</summary>
        public double External;

        /// <summary>All dissipated energy. Mechanical energy + Total - External stays constant.</summary>
        public double Total { get { return Plastic + Damping + Contact + Rupture; } }
    }

    /// <summary>
    /// Adds external forces to nodes each substep (tyres, drivetrain, aerodynamics ...).
    /// Called after beam forces are accumulated and before integration.
    /// </summary>
    public interface IForceGenerator
    {
        void Apply(World world, float dt);
    }

    /// <summary>
    /// Simulation container and solver. Explicit (symplectic Euler) node-beam integration at a fixed
    /// rate. Forces are computed from the actual node positions every substep, so each dent is the
    /// consequence of the collision itself: there are no stored damage shapes anywhere.
    /// </summary>
    public sealed class World
    {
        public readonly List<SoftBody> Bodies = new List<SoftBody>();
        public readonly List<StaticCollider> Colliders = new List<StaticCollider>();
        public readonly List<IForceGenerator> Forces = new List<IForceGenerator>();
        /// <summary>Beams broken so far. Consumers (visuals, sound, telemetry) read and may clear it.</summary>
        public readonly List<BeamBreakEvent> BreakEvents = new List<BeamBreakEvent>();

        public Vec3 Gravity = new Vec3(0f, -9.81f, 0f);
        /// <summary>What tyres roll on. Null = the flat ground plane y = 0.</summary>
        public IGroundSurface Ground;
        /// <summary>Height of open water (sea, lakes), or negative infinity when there is none.</summary>
        public float WaterLevel = float.NegativeInfinity;
        /// <summary>Physics quality: substeps per second. Structures must pass the stability check at this rate.</summary>
        public int SolverHz = 2000;
        public double Time;
        /// <summary>Time spent so far in the force generators and in contacts between bodies (Stopwatch ticks), for profiling.</summary>
        public long ForceTicks, ContactTicks;
        /// <summary>With <see cref="Parallel"/> off: time each body spent integrating and colliding (Stopwatch ticks), for profiling. Null = not measured.</summary>
        public long[] BodyTicks;
        public EnergyLedger Energy;
        /// <summary>Collisions between soft bodies (node against triangle).</summary>
        public readonly BodyContactSolver BodyContacts = new BodyContactSolver();

        double _accumulator;
        int _stamp;
        double _external;

        /// <summary>
        /// Step bodies on several cores at once. Each body's beams, integration and obstacle contacts only touch
        /// that body; the results (energy, broken beams, obstacle loads) are merged in body order afterwards, so a
        /// run gives exactly the same numbers either way. Contacts between bodies are always resolved afterwards.
        /// </summary>
        public bool Parallel = true;
        /// <summary>Below this many bodies the work is too small to be worth spreading.</summary>
        public int ParallelFrom = 3;

        /// <summary>Per-body working memory, so bodies can be stepped at the same time.</summary>
        sealed class Scratch
        {
            public double Plastic, Damping, Rupture, External;
            public readonly List<BeamBreakEvent> Breaks = new List<BeamBreakEvent>();
            public readonly List<KeyValuePair<int, double>> Impulses = new List<KeyValuePair<int, double>>();
            public int[] Candidates = new int[16];
            public int[] Seen = new int[0];
            public int SeenStamp;
        }
        readonly List<Scratch> _scratch = new List<Scratch>();
        readonly List<int> _awake = new List<int>();

        /// <summary>
        /// Energy removed by contacts from the nodes they touched this substep: the kinetic energy each
        /// node lost over the whole substep plus the work its forces did along the path it really
        /// travelled. A node merely held against an obstacle does not move, so it dissipates nothing.
        /// </summary>
        static double ContactLoss(SoftBody body, float h)
        {
            double lost = 0;
            for (int k = 0; k < body.TouchedCount; k++)
            {
                int i = body.Touched[k];
                Vec3 f = body.Force[i];
                Vec3 vPre = body.TouchVel[i] - f * (body.InvMass[i] * h);
                Vec3 pPre = body.TouchPos[i] - body.TouchVel[i] * h;
                lost += 0.5 * body.Mass[i] * (vPre.LengthSquared - body.Vel[i].LengthSquared) + Vec3.Dot(f, body.Pos[i] - pPre);
            }
            body.TouchedCount = 0;
            return lost;
        }

        /// <summary>Advances by <paramref name="dt"/> seconds in fixed substeps of 1/SolverHz. Returns the substeps run.</summary>
        public int Advance(float dt)
        {
            float h = 1f / SolverHz;
            _accumulator += dt;
            int steps = 0;
            while (_accumulator >= h * 0.999999)
            {
                Step(h);
                _accumulator -= h;
                steps++;
            }
            return steps;
        }

        // the two per-body loops of a substep, made once (not a new closure twice per substep)
        float _h;
        Action<int> _accumulateOne, _integrateOne;

        /// <summary>Runs one substep of length <paramref name="h"/>.</summary>
        public void Step(float h)
        {
            int n = Bodies.Count;
            while (_scratch.Count < n) _scratch.Add(new Scratch());
            // only bodies that are awake are worth spreading over the cores
            _awake.Clear();
            for (int b = 0; b < n; b++) if (!Bodies[b].Frozen) _awake.Add(b);
            bool wide = Parallel && _awake.Count >= ParallelFrom;
            _h = h;
            if (wide) System.Threading.Tasks.Parallel.For(0, _awake.Count, _accumulateOne ?? (_accumulateOne = k => AccumulateForces(_awake[k], _h, _scratch[_awake[k]])));
            else for (int k = 0; k < _awake.Count; k++) AccumulateForces(_awake[k], h, _scratch[_awake[k]]);
            for (int b = 0; b < n; b++)
            {
                Scratch sc = _scratch[b];
                Energy.Plastic += sc.Plastic; Energy.Damping += sc.Damping; Energy.Rupture += sc.Rupture;
                sc.Plastic = sc.Damping = sc.Rupture = 0;
                if (sc.Breaks.Count > 0) { BreakEvents.AddRange(sc.Breaks); sc.Breaks.Clear(); }
            }
            long tf = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int f = 0; f < Forces.Count; f++) Forces[f].Apply(this, h);
            ForceTicks += System.Diagnostics.Stopwatch.GetTimestamp() - tf;
            for (int c = 0; c < Colliders.Count; c++)
                if (Colliders[c].Velocity.LengthSquared > 0f) Colliders[c].Advance(h);
            _stamp++;
            RefreshColliderCache();
            for (int k = 0; k < _unboundedOrMoving.Count; k++)
            {
                int c = _unboundedOrMoving[k];
                if (_bounded[c] && Colliders[c].Velocity.LengthSquared > 0f) Colliders[c].GetBounds(out _cMin[c], out _cMax[c]);
            }
            if (wide) System.Threading.Tasks.Parallel.For(0, _awake.Count, _integrateOne ?? (_integrateOne = k => IntegrateAndCollide(Bodies[_awake[k]], _h, _scratch[_awake[k]])));
            else for (int k = 0; k < _awake.Count; k++)
            {
                long tb = System.Diagnostics.Stopwatch.GetTimestamp();
                IntegrateAndCollide(Bodies[_awake[k]], h, _scratch[_awake[k]]);
                if (BodyTicks != null && _awake[k] < BodyTicks.Length) BodyTicks[_awake[k]] += System.Diagnostics.Stopwatch.GetTimestamp() - tb;
            }
            for (int b = 0; b < n; b++)
            {
                Scratch sc = _scratch[b];
                _external += sc.External; sc.External = 0;
                foreach (KeyValuePair<int, double> kv in sc.Impulses) Colliders[kv.Key].AccumulatedImpulse += kv.Value;
                sc.Impulses.Clear();
            }
            long tc = System.Diagnostics.Stopwatch.GetTimestamp();
            if (Bodies.Count > 1) BodyContacts.Resolve(Bodies, h, _stamp);
            ContactTicks += System.Diagnostics.Stopwatch.GetTimestamp() - tc;
            for (int b = 0; b < Bodies.Count; b++) Energy.Contact += ContactLoss(Bodies[b], h);
            // ContactLoss sees a moving obstacle's work as negative loss; book it separately.
            Energy.Contact += _external;
            Energy.External += _external;
            _external = 0;
            Time += h;
        }

        void AccumulateForces(int bodyIndex, float h, Scratch sc)
        {
            SoftBody body = Bodies[bodyIndex];
            if (body.Frozen) return;
            Vec3[] pos = body.Pos, vel = body.Vel, force = body.Force;
            float[] mass = body.Mass;
            Vec3 g = Gravity;
            for (int i = 0, n = body.NodeCount; i < n; i++) force[i] = g * mass[i];

            Beam[] beams = body.Beams;
            double plastic = 0, damping = 0, rupture = 0;

            for (int i = 0, m = body.BeamCount; i < m; i++)
            {
                ref Beam bm = ref beams[i];
                if (bm.Broken || bm.Inactive) continue;

                Vec3 d = pos[bm.B] - pos[bm.A];
                float len = d.Length;
                if (len < 1e-6f) continue;
                Vec3 dir = d * (1f / len);
                float ext = len - bm.Rest;
                if (bm.Kind == BeamKind.Support && ext > 0f) continue;
                if (bm.Kind == BeamKind.Strap && ext < 0f) continue;

                float fe = bm.K * ext;

                // Plastic flow: beyond the yield limit the rest length follows the deformation, the
                // elastic force stays on the yield surface and the work done is dissipated for good.
                float harden = 1f + bm.Hardening * bm.PlasticStrain;
                float yT = bm.YieldT * harden, yC = bm.YieldC * harden;
                if (fe > yT)
                {
                    float newRest = len - yT / bm.K;
                    float dRest = newRest - bm.Rest;
                    bm.Rest = newRest; bm.PlasticDelta += dRest; bm.PlasticStrain += dRest / bm.Rest0;
                    double w = (double)yT * dRest;
                    plastic += w; body.RegisterPlasticWork(i, w);
                    fe = yT;
                }
                else if (fe < -yC)
                {
                    float minRest = bm.Rest0 * bm.MinRatio;
                    if (bm.Rest > minRest)
                    {
                        float newRest = len + yC / bm.K;
                        if (newRest < minRest) newRest = minRest;
                        float dRest = bm.Rest - newRest;
                        if (dRest > 0f)
                        {
                            bm.Rest = newRest; bm.PlasticDelta -= dRest; bm.PlasticStrain += dRest / bm.Rest0;
                            double w = (double)yC * dRest;
                            plastic += w; body.RegisterPlasticWork(i, w);
                            fe = bm.K * (len - newRest);
                        }
                    }
                    // at the compaction limit the beam is purely elastic again: the material is fully crushed
                }

                float relV = Vec3.Dot(vel[bm.B] - vel[bm.A], dir);
                float fd = bm.C * relV;
                float f = fe + fd;

                float strain = bm.PlasticDelta / bm.Rest0;
                if (strain > bm.BreakStrainT || -strain > bm.BreakStrainC || MathF.Abs(f) > bm.BreakForce)
                {
                    float e = len - bm.Rest;
                    rupture += 0.5 * bm.K * e * e;
                    body.RegisterBreak(i);
                    sc.Breaks.Add(new BeamBreakEvent { Body = bodyIndex, Beam = i, Part = bm.Part, Time = Time });
                    continue;
                }

                damping += (double)fd * relV * h;

                Vec3 fv = dir * f;
                force[bm.A] = force[bm.A] + fv;
                force[bm.B] = force[bm.B] - fv;
            }

            sc.Plastic += plastic; sc.Damping += damping; sc.Rupture += rupture;
        }

        // ---- broadphase for static colliders ----
        // Bounded colliders whose box does not reach a body are skipped. Scenes with many obstacles
        // (towns, track walls) also get a uniform grid so a body only looks at the cells it covers.
        int _cachedColliders = -1;
        bool[] _bounded = new bool[0];
        Vec3[] _cMin = new Vec3[0], _cMax = new Vec3[0];
        readonly List<int> _unboundedOrMoving = new List<int>();
        Dictionary<long, List<int>> _cells;
        const float GridCell = 12f, BroadMargin = 0.15f;
        const int GridThreshold = 40;

        /// <summary>Call after changing the collider list in place (count unchanged) or moving a fixed collider.</summary>
        public void InvalidateColliders() { _cachedColliders = -1; }

        static long CellKey(int x, int z) { return ((long)x << 32) ^ (uint)z; }

        void RefreshColliderCache()
        {
            int n = Colliders.Count;
            if (n == _cachedColliders) return;
            _cachedColliders = n;
            _bounded = new bool[n]; _cMin = new Vec3[n]; _cMax = new Vec3[n];
            _unboundedOrMoving.Clear();
            _cells = n > GridThreshold ? new Dictionary<long, List<int>>() : null;
            for (int c = 0; c < n; c++)
            {
                _bounded[c] = Colliders[c].GetBounds(out _cMin[c], out _cMax[c]);
                bool moving = Colliders[c].Velocity.LengthSquared > 0f;
                if (!_bounded[c] || moving || _cells == null) { _unboundedOrMoving.Add(c); continue; }
                int x0 = (int)MathF.Floor(_cMin[c].X / GridCell), x1 = (int)MathF.Floor(_cMax[c].X / GridCell);
                int z0 = (int)MathF.Floor(_cMin[c].Z / GridCell), z1 = (int)MathF.Floor(_cMax[c].Z / GridCell);
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                    {
                        List<int> list;
                        long key = CellKey(x, z);
                        if (!_cells.TryGetValue(key, out list)) { list = new List<int>(4); _cells[key] = list; }
                        list.Add(c);
                    }
            }
        }

        /// <summary>Colliders that may touch a body with the given bounds, in list order.</summary>
        int GatherColliders(Vec3 bmin, Vec3 bmax, Scratch sc)
        {
            int count = 0;
            if (sc.Candidates.Length < _cachedColliders) sc.Candidates = new int[Math.Max(16, _cachedColliders)];
            if (sc.Seen.Length != _cachedColliders) sc.Seen = new int[_cachedColliders];
            int[] cand = sc.Candidates, seen = sc.Seen;
            int stamp = ++sc.SeenStamp;
            for (int k = 0; k < _unboundedOrMoving.Count; k++)
            {
                int c = _unboundedOrMoving[k];
                if (!_bounded[c] || Overlaps(c, bmin, bmax)) { cand[count++] = c; seen[c] = stamp; }
            }
            if (_cells != null)
            {
                int x0 = (int)MathF.Floor((bmin.X - BroadMargin) / GridCell), x1 = (int)MathF.Floor((bmax.X + BroadMargin) / GridCell);
                int z0 = (int)MathF.Floor((bmin.Z - BroadMargin) / GridCell), z1 = (int)MathF.Floor((bmax.Z + BroadMargin) / GridCell);
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                    {
                        List<int> list;
                        if (!_cells.TryGetValue(CellKey(x, z), out list)) continue;
                        for (int k = 0; k < list.Count; k++)
                        {
                            int c = list[k];
                            if (seen[c] == stamp) continue;
                            seen[c] = stamp;
                            if (Overlaps(c, bmin, bmax)) cand[count++] = c;
                        }
                    }
                // keep the order of the collider list, so results do not depend on the grid
                Array.Sort(cand, 0, count);
            }
            return count;
        }

        bool Overlaps(int c, Vec3 bmin, Vec3 bmax)
        {
            Vec3 lo = _cMin[c], hi = _cMax[c];
            return !(lo.X > bmax.X + BroadMargin || hi.X < bmin.X - BroadMargin || lo.Y > bmax.Y + BroadMargin || hi.Y < bmin.Y - BroadMargin ||
                     lo.Z > bmax.Z + BroadMargin || hi.Z < bmin.Z - BroadMargin);
        }

        void IntegrateAndCollide(SoftBody body, float h, Scratch sc)
        {
            if (body.Frozen) return;
            body.RefreshTriangles();
            Vec3[] pos = body.Pos, vel = body.Vel, force = body.Force;
            float[] mass = body.Mass, invMass = body.InvMass;
            int nodeCount = body.NodeCount;

            float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
            for (int i = 0; i < nodeCount; i++)
            {
                Vec3 v = vel[i] + force[i] * (invMass[i] * h);
                vel[i] = v;
                Vec3 p = pos[i] + v * h;
                pos[i] = p;
                if (p.X < x0) x0 = p.X; if (p.X > x1) x1 = p.X;
                if (p.Y < y0) y0 = p.Y; if (p.Y > y1) y1 = p.Y;
                if (p.Z < z0) z0 = p.Z; if (p.Z > z1) z1 = p.Z;
            }

            int candidates = GatherColliders(new Vec3(x0, y0, z0), new Vec3(x1, y1, z1), sc);
            for (int ci = 0; ci < candidates; ci++)
            {
                int colIndex = sc.Candidates[ci];
                StaticCollider col = Colliders[colIndex];
                Vec3 cv = col.Velocity;
                bool moving = cv.LengthSquared > 0f;
                double impulse = 0;
                // a body spread out over a long way (a part torn off and left behind) brings in many obstacles: a node
                // that is nowhere near this one is not worth the exact test
                bool bounded = _bounded[colIndex];
                Vec3 clo = bounded ? _cMin[colIndex] - new Vec3(BroadMargin, BroadMargin, BroadMargin) : Vec3.Zero, chi = bounded ? _cMax[colIndex] + new Vec3(BroadMargin, BroadMargin, BroadMargin) : Vec3.Zero;
                for (int i = 0; i < nodeCount; i++)
                {
                    if (bounded)
                    {
                        Vec3 q = pos[i];
                        if (q.X < clo.X || q.X > chi.X || q.Y < clo.Y || q.Y > chi.Y || q.Z < clo.Z || q.Z > chi.Z) continue;
                    }
                    Vec3 nrm; float depth;
                    if (!col.Penetration(in pos[i], out nrm, out depth)) continue;
                    body.Touch(i, _stamp);
                    Vec3 vBefore = vel[i];

                    // Resolved in the collider's frame, so a moving plate pushes nodes along.
                    Vec3 v = vel[i] - cv;
                    float vn = Vec3.Dot(v, nrm);
                    if (vn < 0f)
                    {
                        float jn = -vn * (1f + col.Restitution);
                        v = v + nrm * jn;

                        // Coulomb friction: the tangential velocity change is limited by mu * normal impulse.
                        Vec3 vt = v - nrm * Vec3.Dot(v, nrm);
                        float vtLen = vt.Length;
                        float maxDv = MathF.Min(col.Friction, body.Friction[i]) * jn;
                        if (vtLen <= maxDv) v = v - vt;
                        else if (vtLen > 1e-9f) v = v - vt * (maxDv / vtLen);

                        vel[i] = v + cv;
                        impulse += (double)mass[i] * jn;
                    }
                    pos[i] = pos[i] + nrm * depth;
                    if (moving) // work = impulse the obstacle delivered times its velocity
                        sc.External += mass[i] * Vec3.Dot(vel[i] - vBefore, cv);
                }
                if (col.NeedsSurfaceSamples && body.TriCount > 0) CollideSurface(body, col, ref impulse, bounded, clo, chi);
                if (impulse != 0) sc.Impulses.Add(new KeyValuePair<int, double>(colIndex, impulse));
            }
        }

        // Points tested on every collision triangle: the three edge midpoints and the centroid.
        static readonly float[] SampleA = { 0.5f, 0f, 0.5f, 1f / 3f };
        static readonly float[] SampleB = { 0.5f, 0.5f, 0f, 1f / 3f };

        /// <summary>
        /// Keeps narrow obstacles (poles, block corners) from slipping between nodes: points on the
        /// collision triangles are tested too, and their contact is shared out to the triangle's nodes.
        /// Obstacle features narrower than half the node spacing can still pass through.
        /// </summary>
        void CollideSurface(SoftBody body, StaticCollider col, ref double impulse, bool bounded, Vec3 clo, Vec3 chi)
        {
            Vec3[] pos = body.Pos, vel = body.Vel;
            float[] invMass = body.InvMass;
            Vec3 cv = col.Velocity;
            for (int t = 0, tris = body.TriCount; t < tris; t++)
            {
                if (body.TriOff[t]) continue;           // torn skin: nothing there to strike the obstacle
                int ia = body.TriA[t], ib = body.TriB[t], ic = body.TriC[t];
                if (bounded)
                {
                    Vec3 a = pos[ia], b2 = pos[ib], c2 = pos[ic];
                    if (MathF.Max(a.X, MathF.Max(b2.X, c2.X)) < clo.X || MathF.Min(a.X, MathF.Min(b2.X, c2.X)) > chi.X ||
                        MathF.Max(a.Y, MathF.Max(b2.Y, c2.Y)) < clo.Y || MathF.Min(a.Y, MathF.Min(b2.Y, c2.Y)) > chi.Y ||
                        MathF.Max(a.Z, MathF.Max(b2.Z, c2.Z)) < clo.Z || MathF.Min(a.Z, MathF.Min(b2.Z, c2.Z)) > chi.Z) continue;
                }
                for (int s = 0; s < 4; s++)
                {
                    float wa = SampleA[s], wb = SampleB[s], wc = 1f - wa - wb;
                    Vec3 p = pos[ia] * wa + pos[ib] * wb + pos[ic] * wc;
                    Vec3 nrm; float depth;
                    if (!col.Penetration(in p, out nrm, out depth)) continue;
                    body.Touch(ia, _stamp); body.Touch(ib, _stamp); body.Touch(ic, _stamp);

                    float iA = invMass[ia], iB = invMass[ib], iC = invMass[ic];
                    float invEff = wa * wa * iA + wb * wb * iB + wc * wc * iC;

                    Vec3 push = nrm * (depth / invEff);
                    pos[ia] = pos[ia] + push * (wa * iA);
                    pos[ib] = pos[ib] + push * (wb * iB);
                    pos[ic] = pos[ic] + push * (wc * iC);

                    Vec3 va = vel[ia], vb = vel[ib], vc = vel[ic];
                    Vec3 rel = va * wa + vb * wb + vc * wc - cv;
                    float vn = Vec3.Dot(rel, nrm);
                    if (vn >= 0f) continue;

                    float jn = -vn / invEff;
                    Vec3 imp = nrm * jn;
                    Vec3 tangent = rel - nrm * vn;
                    float tl = tangent.Length;
                    if (tl > 1e-6f)
                    {
                        float mu = MathF.Min(col.Friction, MathF.Min(body.Friction[ia], MathF.Min(body.Friction[ib], body.Friction[ic])));
                        imp = imp - tangent * (MathF.Min(mu * jn, tl / invEff) / tl);
                    }
                    vel[ia] = va + imp * (wa * iA);
                    vel[ib] = vb + imp * (wb * iB);
                    vel[ic] = vc + imp * (wc * iC);
                    impulse += jn;
                }
            }
        }

        /// <summary>Kinetic + elastic + gravitational energy of all bodies, J.</summary>
        public double MechanicalEnergy()
        {
            double e = 0;
            for (int b = 0; b < Bodies.Count; b++)
            {
                SoftBody body = Bodies[b];
                e += body.KineticEnergy + body.ElasticEnergy;
                for (int i = 0; i < body.NodeCount; i++)
                    e -= (double)body.Mass[i] * Vec3.Dot(Gravity, body.Pos[i]);
            }
            return e;
        }
    }
}
