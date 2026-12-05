using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Harness
{
    /// <summary>
    /// How much damage a frontal hit does, and where: a parking knock leaves a scratch, a town-speed hit crumples the nose,
    /// a 60 km/h hit crushes the front hard - and in none of them does the damage travel back to the roof.
    /// </summary>
    public static class DamageChecks
    {
        const float Dt = 1f / 600f;

        public struct Result
        {
            public float Crush, Roof, Cabin, FrontKJ, CabinKJ, RearKJ, Pillar;
            public string BrokenWhere;
            public int Broken;
            public bool Finite;
        }

        /// <summary>A car into a rigid wall at <paramref name="kmh"/>, braking after the hit; measured once it has come to rest.</summary>
        public static Result Frontal(string id, float kmh)
        {
            World w = new World();
            w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.7f });
            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
            w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
            SoftBody b = v.Body;
            float front = 0f; foreach (Vec3 q in v.LocalRest) front = MathF.Max(front, q.Z);
            w.Colliders.Add(new BoxCollider(new Vec3(0f, 1f, front + 1.0f), new Vec3(6f, 1f, 1f)));
            // the roof: the top nodes of the cabin rings; the nose: the last ring's floor centre
            List<int> roof = new List<int>();
            int cabinPart = b.FindPart("cabin");
            for (int ring = 0; ring <= 60; ring++)
                foreach (string slot in new[] { "TL", "TC", "TR" })
                {
                    int i = b.FindNode(v.Spec.Id + "_s" + ring + "_" + slot);
                    if (i >= 0 && b.NodePart[i] == cabinPart) roof.Add(i);
                }
            int nose = -1, noseRing = -1;
            for (int i = 60; i >= 0 && nose < 0; i--) { nose = b.FindNode(v.Spec.Id + "_s" + i + "_FC"); if (nose >= 0) noseRing = i; }
            // every node of the nose ring (floor, middle, belt line, top): the crush is the most any of them was pushed back
            List<int> noseNodes = new List<int>();
            foreach (string slot in new[] { "FL", "FC", "FR", "ML", "MR", "BL", "BR", "TL", "TC", "TR" }) { int q = b.FindNode(v.Spec.Id + "_s" + noseRing + "_" + slot); if (q >= 0) noseNodes.Add(q); }
            float[] noseLen0 = noseNodes.ConvertAll(q => (b.Pos[q] - b.Pos[v.RefFront]).Length).ToArray();
            Vec3[] local0 = Local(v, roof);
            // each cabin ring's height: its roof centre above its floor centre (does not depend on any frame)
            List<int[]> rings = new List<int[]>();
            for (int ring = 0; ring <= 60; ring++)
            {
                int tc = b.FindNode(v.Spec.Id + "_s" + ring + "_TC"), fl = b.FindNode(v.Spec.Id + "_s" + ring + "_FL"), fr = b.FindNode(v.Spec.Id + "_s" + ring + "_FR");
                if (tc >= 0 && fl >= 0 && fr >= 0 && b.NodePart[tc] == cabinPart) rings.Add(new[] { tc, fl, fr });
            }
            // the roof's height above the cabin floor, ring by ring, leaving out the front ring (its floor node is the footwell,
            // which a frontal crash pushes back - that is not the roof coming down)
            if (rings.Count > 1) rings.RemoveAt(rings.Count - 1);
            // the roof centre's height over the line between the ring's two floor corners: the ring's own shape, whatever
            // way the car is pitched or turned
            Func<int[], float> roofHeight = r => { Vec3 a = b.Pos[r[1]], e = b.Pos[r[2]] - a; return Vec3.Cross(b.Pos[r[0]] - a, e).Length / MathF.Max(1e-4f, e.Length); };
            float[] h0 = rings.ConvertAll(r => roofHeight(r)).ToArray();
            float len0 = (b.Pos[nose] - b.Pos[v.RefFront]).Length, cab0 = (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Length;
            for (int i = 0; i < b.NodeCount; i++) b.Vel[i] = new Vec3(0f, 0f, kmh / 3.6f);
            foreach (WheelInfo q in v.Wheels) q.Spin = kmh / 3.6f / q.Radius;
            for (float t = 0f; t < 2.0f; t += Dt) { v.Controller.Input = new DriverInput { Brake = t > 0.1f ? 1f : 0f }; w.Advance(Dt); }
            Vec3[] local1 = Local(v, roof);
            float roofMove = 0f;
            for (int k = 0; k < roof.Count; k++) roofMove = MathF.Max(roofMove, (local1[k] - local0[k]).Length);
            int rear = b.FindPart("rear_structure");
            // the cabin's own beams (the joints between the nose and the cabin count half to each part in the part totals)
            double cabinOwn = 0;
            for (int i = 0; i < b.BeamCount; i++) if (b.Beams[i].Part == cabinPart) cabinOwn += b.Beams[i].PlasticWork;
            float pillar = 0f;
            for (int k = 0; k < rings.Count; k++) pillar = MathF.Max(pillar, h0[k] - roofHeight(rings[k]));
            Dictionary<string, int> where = new Dictionary<string, int>();
            for (int i = 0; i < b.BeamCount; i++)
            {
                if (!b.Beams[i].Broken) continue;
                int pa = b.NodePart[b.Beams[i].A], pb = b.NodePart[b.Beams[i].B];
                string k = pa == pb ? b.Parts[pa].Name : b.Parts[Math.Min(pa, pb)].Name + "/" + b.Parts[Math.Max(pa, pb)].Name;
                where.TryGetValue(k, out int c); where[k] = c + 1;
            }
            string bw = ""; foreach (var kv in where) bw += " " + kv.Key + ":" + kv.Value;
            if (Environment.GetEnvironmentVariable("CS_DAMAGE_DEBUG") != null)
            {
                // the cabin's plastic work by kind of member (told apart by their yield force) and by height
                Dictionary<string, double> byYield = new Dictionary<string, double>();
                for (int i = 0; i < b.BeamCount; i++)
                {
                    ref Beam bm = ref b.Beams[i];
                    if (bm.Part != cabinPart || bm.PlasticWork <= 0f) continue;
                    float ya = b.Pos0[bm.A].Y, yb = b.Pos0[bm.B].Y;
                    string k = "yield " + (bm.YieldT / (1f + bm.Hardening * bm.PlasticStrain) / v.Spec.CellYield).ToString("0.00") + (MathF.Min(ya, yb) > v.Spec.BeltY ? " high" : MathF.Max(ya, yb) < v.Spec.FloorY + 0.15f ? " floor" : " mid");
                    byYield.TryGetValue(k, out double c); byYield[k] = c + bm.PlasticWork;
                }
                var list = new List<KeyValuePair<string, double>>(byYield); list.Sort((x, y) => y.Value.CompareTo(x.Value));
                string dbg = ""; for (int k = 0; k < Math.Min(8, list.Count); k++) dbg += " | " + list[k].Key + ": " + (list[k].Value / 1000).ToString("0.0") + " kJ";
                Console.WriteLine("    " + id + " " + kmh + " km/h cabin plastic by member:" + dbg);
            }
            return new Result
            {
                Crush = MaxCrush(b, v, noseNodes, noseLen0),
                Roof = roofMove,
                Cabin = (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Length / cab0,
                FrontKJ = (float)(b.Parts[b.FindPart("front_structure")].PlasticWork / 1000.0),
                CabinKJ = (float)(cabinOwn / 1000.0),
                RearKJ = rear >= 0 ? (float)(b.Parts[rear].PlasticWork / 1000.0) : 0f,
                Broken = b.BrokenBeamCount, Finite = b.AllFinite, Pillar = pillar, BrokenWhere = bw.Trim(),
            };
        }

        static float MaxCrush(SoftBody b, Vehicle v, List<int> nodes, float[] len0)
        {
            float m = 0f;
            for (int k = 0; k < nodes.Count; k++) m = MathF.Max(m, len0[k] - (b.Pos[nodes[k]] - b.Pos[v.RefFront]).Length);
            return m;
        }

        /// <summary>Node positions in the cabin's own frame (the car moving or tilting does not count).</summary>
        static Vec3[] Local(Vehicle v, List<int> nodes)
        {
            Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
            Vec3[] p = new Vec3[nodes.Count];
            for (int k = 0; k < nodes.Count; k++) { Vec3 d = v.Body.Pos[nodes[k]] - o; p[k] = new Vec3(Vec3.Dot(d, r), Vec3.Dot(d, u), Vec3.Dot(d, f)); }
            return p;
        }

        public static string Describe(Result r, Func<double, string, string> f)
        {
            return "nose crushed " + f(r.Crush * 100, "0") + " cm, roof moved " + f(r.Roof * 100, "0.0") + " cm in the cabin's frame (roof came down " + f(r.Pillar * 100, "0.0") + " cm over the floor), cabin kept " + f(r.Cabin * 100, "0.0") + " %, broken " + r.Broken +
                ", kJ front " + f(r.FrontKJ, "0.0") + " cabin itself " + f(r.CabinKJ, "0.0") + " rear " + f(r.RearKJ, "0.0") + (Environment.GetEnvironmentVariable("CS_DAMAGE_WHERE") != null ? " [" + r.BrokenWhere + "]" : "");
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 22. Damage in proportion: knocks, town speed, 60 km/h ==");
            foreach (string id in new[] { "sedan", "hatchback", "coupe", "jdm_sedan", "jdm_coupe", "boomer" })
            {
                Result knock = Frontal(id, 10f), town = Frontal(id, 30f), hard = Frontal(id, 60f);
                check("damage: " + id + " - a 10 km/h knock only marks the nose", knock.Finite && knock.Crush < 0.05f && knock.Pillar < 0.005f && knock.CabinKJ < 0.3f && knock.Broken <= 4, Describe(knock, f));
                check("damage: " + id + " - at 30 km/h the nose crumples, the cabin and roof are untouched", town.Finite && town.Crush > 0.03f && town.Crush < 0.45f && town.Pillar < 0.02f && town.Cabin > 0.99f && town.FrontKJ > town.CabinKJ * 1.5f, Describe(town, f));
                check("damage: " + id + " - at 60 km/h the front is crushed hard, the damage does not reach the roof", hard.Finite && hard.Crush > 0.25f && hard.Pillar < 0.03f && hard.Cabin > 0.95f && hard.FrontKJ > hard.CabinKJ * 3f && hard.RearKJ < hard.FrontKJ * 0.1f, Describe(hard, f));
            }
        }
    }
}
