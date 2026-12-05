using System;
using System.Collections.Generic;

namespace CrashSim.SoftBodyPhysics
{
    /// <summary>
    /// A deformable structure: point masses (nodes) joined by beams, grouped into named parts,
    /// with collision triangles spanned between nodes. Stored as flat arrays so the solver
    /// walks memory linearly.
    /// </summary>
    public sealed class SoftBody
    {
        public string Name = "body";
        /// <summary>
        /// Not simulated for now (a car far from the player): the solver skips it entirely and whoever froze it
        /// moves it as a rigid shape. Its deformation is kept and it wakes up exactly as it was.
        /// </summary>
        public bool Frozen;

        // ---- nodes ----
        public int NodeCount;
        public Vec3[] Pos = new Vec3[64];
        /// <summary>Positions as built (undeformed shape).</summary>
        public Vec3[] Pos0 = new Vec3[64];
        public Vec3[] Vel = new Vec3[64];
        public Vec3[] Force = new Vec3[64];
        public float[] Mass = new float[64];
        public float[] InvMass = new float[64];
        public float[] Friction = new float[64];
        public int[] NodePart = new int[64];
        public string[] NodeId = new string[64];

        // ---- contact bookkeeping (solver internal) ----
        // Nodes moved by a contact during the current substep, with their state right after
        // integration and before the first contact touched them. Used for the energy account.
        internal int TouchedCount;
        internal int[] Touched = new int[64];
        internal int[] TouchStamp = new int[64];
        internal Vec3[] TouchPos = new Vec3[64], TouchVel = new Vec3[64];

        /// <summary>Must be called before a contact changes a node's position or velocity.</summary>
        internal void Touch(int i, int stamp)
        {
            if (TouchStamp[i] == stamp) return;
            TouchStamp[i] = stamp;
            TouchPos[i] = Pos[i]; TouchVel[i] = Vel[i];
            Touched[TouchedCount++] = i;
        }

        // ---- beams ----
        public int BeamCount;
        public Beam[] Beams = new Beam[256];
        public int BrokenBeamCount;

        // ---- collision surface ----
        public int TriCount;
        public int[] TriA = new int[64], TriB = new int[64], TriC = new int[64];
        /// <summary>Half thickness of the collision skin, m. Nodes of other bodies are kept this far from a triangle.</summary>
        public float CollisionThickness = 0.02f;

        public readonly List<PartInfo> Parts = new List<PartInfo>();
        readonly Dictionary<string, int> _partIndex = new Dictionary<string, int>();
        readonly Dictionary<string, int> _nodeIndex = new Dictionary<string, int>();

        public int Part(string name)
        {
            int idx;
            if (_partIndex.TryGetValue(name, out idx)) return idx;
            idx = Parts.Count;
            Parts.Add(new PartInfo { Name = name });
            _partIndex[name] = idx;
            return idx;
        }

        public int FindPart(string name) { int i; return _partIndex.TryGetValue(name, out i) ? i : -1; }
        public int FindNode(string id) { int i; return _nodeIndex.TryGetValue(id, out i) ? i : -1; }

        /// <param name="id">Unique name, or null for an automatic one.</param>
        public int AddNode(Vec3 p, float mass, int part = -1, float friction = 0.6f, string id = null)
        {
            if (!(mass > 0f) || float.IsInfinity(mass)) throw new ArgumentException("node mass must be positive and finite");
            if (!p.IsFinite) throw new ArgumentException("node position must be finite");
            if (part < 0) part = Part("body");
            if (part >= Parts.Count) throw new ArgumentException("unknown part index " + part);
            int i = NodeCount;
            if (id == null) id = "n" + i;
            if (_nodeIndex.ContainsKey(id)) throw new ArgumentException("duplicate node id '" + id + "'");
            if (i == Pos.Length)
            {
                int n = i * 2;
                Array.Resize(ref Pos, n); Array.Resize(ref Pos0, n); Array.Resize(ref Vel, n);
                Array.Resize(ref Force, n); Array.Resize(ref Mass, n); Array.Resize(ref InvMass, n);
                Array.Resize(ref Friction, n); Array.Resize(ref NodePart, n); Array.Resize(ref NodeId, n);
                Array.Resize(ref Touched, n); Array.Resize(ref TouchStamp, n);
                Array.Resize(ref TouchPos, n); Array.Resize(ref TouchVel, n);
            }
            NodeCount++;
            Pos[i] = p; Pos0[i] = p; Vel[i] = Vec3.Zero; Force[i] = Vec3.Zero;
            Mass[i] = mass; InvMass[i] = 1f / mass; Friction[i] = friction; NodePart[i] = part; NodeId[i] = id;
            _nodeIndex[id] = i;
            return i;
        }

        /// <summary>
        /// Adds a beam. It belongs to a part when both nodes do; otherwise it is an attachment
        /// between two parts, and breaking all attachments of a part detaches it.
        /// </summary>
        public int AddBeam(int a, int b, in BeamMaterial m, BeamKind kind = BeamKind.Normal)
        {
            if (a == b || a < 0 || b < 0 || a >= NodeCount || b >= NodeCount)
                throw new ArgumentException("invalid beam nodes " + a + "," + b);
            float len = (Pos[b] - Pos[a]).Length;
            if (len < 1e-5f) throw new ArgumentException("zero-length beam " + NodeId[a] + "-" + NodeId[b]);
            if (!(m.K > 0f)) throw new ArgumentException("beam stiffness must be positive");
            if (BeamCount == Beams.Length) Array.Resize(ref Beams, BeamCount * 2);

            Beam bm = new Beam();
            bm.A = a; bm.B = b; bm.Rest = len; bm.Rest0 = len;
            bm.K = m.K; bm.C = m.C; bm.YieldT = m.YieldT; bm.YieldC = m.YieldC; bm.Hardening = m.Hardening;
            bm.BreakStrainT = m.BreakStrainT; bm.BreakStrainC = m.BreakStrainC; bm.BreakForce = m.BreakForce;
            bm.MinRatio = m.MinRatio; bm.Kind = kind;

            int pa = NodePart[a], pb = NodePart[b];
            if (pa == pb) { bm.Part = pa; Parts[pa].InternalBeams++; }
            else { bm.Part = -1; Parts[pa].AttachmentBeams++; Parts[pb].AttachmentBeams++; }
            Beams[BeamCount] = bm;
            return BeamCount++;
        }

        /// <summary>Adds a collision triangle. Winding does not matter: both faces are solid.</summary>
        public int AddTriangle(int a, int b, int c)
        {
            if (a == b || b == c || a == c || a < 0 || b < 0 || c < 0 || a >= NodeCount || b >= NodeCount || c >= NodeCount)
                throw new ArgumentException("invalid triangle nodes " + a + "," + b + "," + c);
            if (TriCount == TriA.Length)
            {
                int n = TriCount * 2;
                Array.Resize(ref TriA, n); Array.Resize(ref TriB, n); Array.Resize(ref TriC, n);
            }
            if (TriRest.Length < TriA.Length * 3) Array.Resize(ref TriRest, TriA.Length * 3);
            if (TriOff.Length < TriA.Length) Array.Resize(ref TriOff, TriA.Length);
            TriA[TriCount] = a; TriB[TriCount] = b; TriC[TriCount] = c;
            TriRest[TriCount * 3] = (Pos[b] - Pos[a]).Length; TriRest[TriCount * 3 + 1] = (Pos[c] - Pos[b]).Length; TriRest[TriCount * 3 + 2] = (Pos[a] - Pos[c]).Length;
            TriOff[TriCount] = false;
            return TriCount++;
        }

        /// <summary>Edge lengths of every collision triangle as built (three per triangle).</summary>
        public float[] TriRest = new float[0];
        /// <summary>
        /// Collision triangles that no longer stand for any surface: torn apart (an edge stretched far beyond what sheet
        /// metal takes without the structure under it having broken), or spanning the gap between a part that has come off
        /// and the body it came from. They take no part in collisions - there is nothing there to hit.
        /// </summary>
        public bool[] TriOff = new bool[0];
        /// <summary>An edge stretched this many times its built length: the skin there has torn.</summary>
        public const float TearStretch = 2.5f;
        /// <summary>Torn triangles stop colliding (always, in the game). Off only to show the invisible walls they made, in tests.</summary>
        public static bool DropTornTriangles = true;
        /// <summary>How many collision triangles are torn right now.</summary>
        public int TornTriangles { get { int n = 0; for (int t = 0; t < TriCount; t++) if (TriOff[t]) n++; return n; } }
        int _triCheck;
        bool _anyTriOff;

        /// <summary>Re-reads which collision triangles are torn (every few substeps, only once something has broken).</summary>
        public void RefreshTriangles(bool force = false)
        {
            if (!force && ((++_triCheck & 7) != 0 || BrokenBeamCount == 0 && !_anyTriOff)) return;
            if (!DropTornTriangles) { if (_anyTriOff) { Array.Clear(TriOff, 0, TriCount); _anyTriOff = false; } return; }
            bool any = false;
            for (int t = 0; t < TriCount; t++)
            {
                bool off = false;
                if (BrokenBeamCount > 0)
                {
                    int a = TriA[t], b = TriB[t], c = TriC[t];
                    int pa = NodePart[a], pb = NodePart[b], pc = NodePart[c];
                    // across a seam between parts, one of which has come off
                    if ((pa != pb || pb != pc) && (pa >= 0 && Parts[pa].Detached || pb >= 0 && Parts[pb].Detached || pc >= 0 && Parts[pc].Detached)) off = true;
                    else
                    {
                        float k = TearStretch;
                        if ((Pos[b] - Pos[a]).LengthSquared > TriRest[t * 3] * TriRest[t * 3] * k * k ||
                            (Pos[c] - Pos[b]).LengthSquared > TriRest[t * 3 + 1] * TriRest[t * 3 + 1] * k * k ||
                            (Pos[a] - Pos[c]).LengthSquared > TriRest[t * 3 + 2] * TriRest[t * 3 + 2] * k * k) off = true;
                    }
                }
                TriOff[t] = off; any |= off;
            }
            _anyTriOff = any;
        }

        /// <summary>Breaks a beam from outside the solver (a part torn away by what the game knows about it). Does nothing if it is already broken.</summary>
        public void Break(int beam) { if (beam >= 0 && beam < BeamCount && !Beams[beam].Broken) RegisterBreak(beam); }

        /// <summary>Some part has been torn off: its nodes are tested against the rest of this body's surface too.</summary>
        public bool HasDetachedPart
        {
            get { foreach (PartInfo p in Parts) if (p.Detached && !p.NoSelfContact) return true; return false; }
        }

        /// <summary>Called by the solver when a beam fails.</summary>
        internal void RegisterBreak(int beam)
        {
            Beams[beam].Broken = true;
            BrokenBeamCount++;
            int p = Beams[beam].Part;
            if (p >= 0) Parts[p].InternalBroken++;
            else
            {
                Parts[NodePart[Beams[beam].A]].AttachmentBroken++;
                Parts[NodePart[Beams[beam].B]].AttachmentBroken++;
            }
        }

        /// <summary>Called by the solver when a beam deforms permanently.</summary>
        internal void RegisterPlasticWork(int beam, double joules)
        {
            Beams[beam].PlasticWork += (float)joules;
            int p = Beams[beam].Part;
            if (p >= 0) Parts[p].PlasticWork += joules;
            else
            {
                Parts[NodePart[Beams[beam].A]].PlasticWork += joules * 0.5;
                Parts[NodePart[Beams[beam].B]].PlasticWork += joules * 0.5;
            }
        }

        public float TotalMass
        {
            get { float m = 0f; for (int i = 0; i < NodeCount; i++) m += Mass[i]; return m; }
        }

        float _massCache; int _massCacheNodes = -1;
        /// <summary><see cref="TotalMass"/>, remembered (node masses do not change once a body is built).</summary>
        public float TotalMassCached
        {
            get { if (_massCacheNodes != NodeCount) { _massCache = TotalMass; _massCacheNodes = NodeCount; } return _massCache; }
        }

        public Vec3 CenterOfMass
        {
            get
            {
                double x = 0, y = 0, z = 0, m = 0;
                for (int i = 0; i < NodeCount; i++)
                {
                    x += Pos[i].X * (double)Mass[i]; y += Pos[i].Y * (double)Mass[i]; z += Pos[i].Z * (double)Mass[i];
                    m += Mass[i];
                }
                return new Vec3((float)(x / m), (float)(y / m), (float)(z / m));
            }
        }

        public Vec3 Momentum
        {
            get
            {
                double x = 0, y = 0, z = 0;
                for (int i = 0; i < NodeCount; i++)
                {
                    x += Vel[i].X * (double)Mass[i]; y += Vel[i].Y * (double)Mass[i]; z += Vel[i].Z * (double)Mass[i];
                }
                return new Vec3((float)x, (float)y, (float)z);
            }
        }

        public Vec3 MeanVelocity { get { return Momentum * (1f / TotalMass); } }

        public double KineticEnergy
        {
            get
            {
                double e = 0;
                for (int i = 0; i < NodeCount; i++) e += 0.5 * Mass[i] * Vel[i].LengthSquared;
                return e;
            }
        }

        /// <summary>Energy currently stored elastically in intact beams, J.</summary>
        public double ElasticEnergy
        {
            get
            {
                double e = 0;
                for (int i = 0; i < BeamCount; i++)
                {
                    if (Beams[i].Broken || Beams[i].Inactive) continue;
                    float ext = (Pos[Beams[i].B] - Pos[Beams[i].A]).Length - Beams[i].Rest;
                    if (Beams[i].Kind == BeamKind.Support && ext > 0f) continue;
                    if (Beams[i].Kind == BeamKind.Strap && ext < 0f) continue;
                    e += 0.5 * Beams[i].K * ext * ext;
                }
                return e;
            }
        }

        public void SetVelocity(Vec3 v) { for (int i = 0; i < NodeCount; i++) Vel[i] = v; }

        /// <summary>Moves the body including its undeformed reference shape.</summary>
        public void Translate(Vec3 d)
        {
            for (int i = 0; i < NodeCount; i++) { Pos[i] = Pos[i] + d; Pos0[i] = Pos0[i] + d; }
        }

        /// <summary>Rotates the body around the vertical axis through the origin, including the reference shape.</summary>
        public void RotateY(float radians)
        {
            float c = MathF.Cos(radians), s = MathF.Sin(radians);
            for (int i = 0; i < NodeCount; i++)
            {
                Vec3 p = Pos[i]; Pos[i] = new Vec3(p.X * c + p.Z * s, p.Y, -p.X * s + p.Z * c);
                p = Pos0[i]; Pos0[i] = new Vec3(p.X * c + p.Z * s, p.Y, -p.X * s + p.Z * c);
                p = Vel[i]; Vel[i] = new Vec3(p.X * c + p.Z * s, p.Y, -p.X * s + p.Z * c);
            }
        }

        public void Bounds(out Vec3 min, out Vec3 max)
        {
            min = new Vec3(float.MaxValue, float.MaxValue, float.MaxValue);
            max = new Vec3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < NodeCount; i++)
            {
                Vec3 p = Pos[i];
                if (p.X < min.X) min.X = p.X;
                if (p.Y < min.Y) min.Y = p.Y;
                if (p.Z < min.Z) min.Z = p.Z;
                if (p.X > max.X) max.X = p.X;
                if (p.Y > max.Y) max.Y = p.Y;
                if (p.Z > max.Z) max.Z = p.Z;
            }
        }

        public bool AllFinite
        {
            get
            {
                for (int i = 0; i < NodeCount; i++) if (!Pos[i].IsFinite || !Vel[i].IsFinite) return false;
                return true;
            }
        }

        /// <summary>
        /// Stability measure of explicit integration: dt^2 * sum(k)/m + dt * sum(c)/m, worst node.
        /// The integrator diverges near 2; structures must stay below 1 at the chosen solver rate to
        /// keep a safety margin. Fix a failing node with lower stiffness, more mass or a higher rate.
        /// </summary>
        public float WorstStabilityRatio(float dt, out int worstNode)
        {
            float[] sumK = new float[NodeCount];
            float[] sumC = new float[NodeCount];
            for (int i = 0; i < BeamCount; i++)
            {
                if (Beams[i].Broken) continue;
                sumK[Beams[i].A] += Beams[i].K; sumK[Beams[i].B] += Beams[i].K;
                sumC[Beams[i].A] += Beams[i].C; sumC[Beams[i].B] += Beams[i].C;
            }
            float worst = 0f; worstNode = -1;
            for (int i = 0; i < NodeCount; i++)
            {
                float r = dt * dt * sumK[i] * InvMass[i] + dt * sumC[i] * InvMass[i];
                if (r > worst) { worst = r; worstNode = i; }
            }
            return worst;
        }
    }
}
