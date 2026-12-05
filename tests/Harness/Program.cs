using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using CrashSim.SoftBodyPhysics;
using CrashSim.Tests;

namespace CrashSim.Harness
{
    /// <summary>
    /// Verifies the soft-body solver without Unity. Every check compares a measured physical quantity
    /// against what mechanics requires; nothing is asserted about pre-authored shapes because there are none.
    ///   dotnet run -c Release --project tests/Harness -- [resultsDir]
    /// </summary>
    public static class Program
    {
        static int _passed, _failed;
        static string _outDir;

        static void Check(string name, bool ok, string detail)
        {
            if (ok) _passed++; else _failed++;
            Console.WriteLine("  [" + (ok ? "PASS" : "FAIL") + "] " + name + ": " + detail);
        }

        static string F(double v, string fmt = "0.000") { return v.ToString(fmt, CultureInfo.InvariantCulture); }

        sealed class Result
        {
            public ScenarioRun Run;
            public CrashRecorder Rec;
            public double WallClock;
            public SoftBody Body { get { return Run.Subject; } }
            public float FrontCrush { get { return FrontOf(Run.Subject); } }
            public float CellCrush { get { return 2.4f - Span(Run.Subject, TestSpecimens.SledRearEnd, TestSpecimens.SledFrontStart); } }
            public float Side(int x) { return Span(Run.Subject, 0, TestSpecimens.SledNz - 1, x); }
            public double Rtf { get { return Rec.Elapsed / WallClock; } }
        }

        static float Span(SoftBody b, int z0, int z1, int onlyX = -1)
        {
            return TestSpecimens.Span(b, TestSpecimens.SledNx, TestSpecimens.SledNy, z0, z1, onlyX);
        }

        static float FrontOf(SoftBody b) { return 0.8f - Span(b, TestSpecimens.SledFrontStart, TestSpecimens.SledNz - 1); }

        static Result Crash(CrashScenario scenario, float kmh, SubjectFactory subject = null, int hz = 2000, string telemetry = null)
        {
            scenario.SpeedKmh = kmh;
            ScenarioRun run = scenario.Build(subject ?? (() => TestSpecimens.CrashSled()), hz);
            StreamWriter file = telemetry != null ? new StreamWriter(Path.Combine(_outDir, "runs", telemetry + ".jsonl")) : null;
            CrashRecorder rec = new CrashRecorder(run, file);
            Stopwatch sw = Stopwatch.StartNew();
            int quiet = 0;
            while (rec.Elapsed < scenario.Duration)
            {
                rec.Advance(0.01f);
                if (!AllFinite(run.World)) break;
                quiet = rec.AtRest && rec.Elapsed > 0.3f ? quiet + 1 : 0;
                if (quiet > 10) break;
            }
            sw.Stop();
            rec.Finish();
            if (file != null) file.Dispose();
            return new Result { Run = run, Rec = rec, WallClock = sw.Elapsed.TotalSeconds };
        }

        /// <summary>Writes the collision skin of every body in its current (deformed) state as a Wavefront OBJ.</summary>
        static void DumpObj(World w, string name)
        {
            string dir = Path.Combine(_outDir, "meshes");
            Directory.CreateDirectory(dir);
            using (StreamWriter f = new StreamWriter(Path.Combine(dir, name + ".obj")))
            {
                int offset = 1;
                foreach (SoftBody b in w.Bodies)
                {
                    f.WriteLine("o " + b.Name);
                    for (int i = 0; i < b.NodeCount; i++) f.WriteLine("v " + F(b.Pos[i].X, "0.0000") + " " + F(b.Pos[i].Y, "0.0000") + " " + F(b.Pos[i].Z, "0.0000"));
                    for (int t = 0; t < b.TriCount; t++) f.WriteLine("f " + (b.TriA[t] + offset) + " " + (b.TriB[t] + offset) + " " + (b.TriC[t] + offset));
                    offset += b.NodeCount;
                }
            }
        }

        static bool AllFinite(World w)
        {
            foreach (SoftBody b in w.Bodies) if (!b.AllFinite) return false;
            return true;
        }

        static string Describe(Result r)
        {
            return "crush front " + F(r.FrontCrush) + " m, cell " + F(r.CellCrush) + " m, peak " + F(r.Rec.PeakDecelG, "0.0") + " g, obstacle " +
                   F(r.Rec.PeakObstacleForce / 1000, "0") + " kN, broken " + r.Body.BrokenBeamCount + ", energy error " + F(r.Rec.MaxEnergyError * 100, "0.0") + " %";
        }

        public static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            if (Environment.GetEnvironmentVariable("CS_OLD_HOOD") != null) CrashSim.Vehicles.VehicleFactory.HoodOnPins = false;
            if (Environment.GetEnvironmentVariable("CS_NO_UNDER") != null) CrashSim.Vehicles.VehicleFactory.Underbody = false;
            _outDir = args.Length > 0 ? args[0] : "results";
            Directory.CreateDirectory(Path.Combine(_outDir, "runs"));
            Directory.CreateDirectory(Path.Combine(_outDir, "structures"));
            Stopwatch total = Stopwatch.StartNew();
            if (Environment.GetEnvironmentVariable("CS_ONLY_CAR") != null)
            {
                VehicleChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_COLLISION") != null)
            {
                CollisionChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_POLICE") != null)
            {
                PoliceChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_FX") != null)
            {
                FxChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_TYRES") != null)
            {
                TyreChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_WHEELS") != null)
            {
                WheelChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_RECOVERY") != null)
            {
                RecoveryChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_DRIFT") != null)
            {
                DriftChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_DAMAGE") != null)
            {
                DamageChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_AUDIT") != null)
            {
                MapAudit.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_NO_MIRRORS") != null) CrashSim.Vehicles.VehicleFactory.Mirrors = false;
            if (Environment.GetEnvironmentVariable("CS_ONLY_MIRRORS") != null)
            {
                MirrorChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_DOORS") != null)
            {
                DoorTuningChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_JAPAN") != null)
            {
                JapanChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_CONTROLS") != null)
            {
                ControlChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_ENGINE") != null)
            {
                EngineChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }
            if (Environment.GetEnvironmentVariable("CS_ONLY_FOOT") != null)
            {
                OnFootChecks.Run(Check, F);
                Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s.");
                return _failed == 0 ? 0 : 1;
            }

            Console.WriteLine("== 1. Structure, stability, conservation ==");
            {
                SoftBody sled = TestSpecimens.CrashSled();
                int node;
                float r = sled.WorstStabilityRatio(1f / 2000f, out node);
                Check("stable at 2000 Hz", r < 1f, sled.NodeCount + " nodes, " + sled.BeamCount + " beams, " + sled.TriCount + " triangles, " +
                      F(sled.TotalMass, "0") + " kg; worst ratio " + F(r) + " (node " + sled.NodeId[node] + ")");
                float r500 = sled.WorstStabilityRatio(1f / 500f, out node);
                Check("criterion flags 500 Hz as unstable", r500 > 2f, "ratio " + F(r500));

                World w = new World();
                w.Bodies.Add(sled);
                w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero));
                w.Advance(2f);
                float sag = 0;
                for (int i = 0; i < sled.NodeCount; i++) sag = Math.Max(sag, (sled.Pos[i] - sled.Pos0[i]).Length);
                Check("rests on the ground for 2 s", sled.AllFinite && w.Energy.Plastic == 0 && sled.BrokenBeamCount == 0 && sled.KineticEnergy < 0.01 && sag < 0.005f,
                      "sag " + F(sag * 1000, "0.00") + " mm, KE " + F(sled.KineticEnergy, "0.0e0") + " J, plastic " + F(w.Energy.Plastic) + " J");
            }
            {
                World w = new World { Gravity = Vec3.Zero };
                SoftBody b = TestSpecimens.CrashSled();
                for (int i = 0; i < b.NodeCount; i++) b.Vel[i] = new Vec3(5f, 1f, 0f) + Vec3.Cross(new Vec3(0f, 2f, 0.5f), b.Pos[i]);
                b.Vel[0] = b.Vel[0] + new Vec3(0f, 3f, 0f);
                w.Bodies.Add(b);
                Vec3 p0 = b.Momentum; double e0 = w.MechanicalEnergy();
                w.Advance(1f);
                double de = Math.Abs(w.MechanicalEnergy() + w.Energy.Total - e0) / e0;
                float dp = (b.Momentum - p0).Length / p0.Length;
                Check("free flight keeps momentum and energy", b.AllFinite && dp < 1e-3f && de < 0.01,
                      "momentum drift " + F(dp, "0.0e0") + ", energy error " + F(de * 100, "0.000") + " %");
            }

            Console.WriteLine("== 2. Frontal wall, speed sweep ==");
            float[] speeds = { 5f, 15f, 30f, 50f, 80f };
            List<Result> sweep = new List<Result>();
            foreach (float kmh in speeds)
            {
                Result r = Crash(new WallScenario(), kmh, telemetry: "frontal_wall_" + (int)kmh);
                sweep.Add(r);
                Console.WriteLine("  " + kmh.ToString("0").PadLeft(3) + " km/h: " + Describe(r));
            }
            Result w50 = sweep[3];
            DumpObj(w50.Run.World, "frontal_wall_50");
            DumpObj(sweep[4].Run.World, "frontal_wall_80");
            { World fresh = new World(); fresh.Bodies.Add(TestSpecimens.CrashSled()); DumpObj(fresh, "undeformed"); }
            Check("all runs finite", sweep.TrueForAll(r => AllFinite(r.Run.World)), "no NaN/Inf");
            Check("5 km/h bump is fully elastic", sweep[0].Run.World.Energy.Plastic < 1.0 && sweep[0].Body.BrokenBeamCount == 0,
                  "plastic work " + F(sweep[0].Run.World.Energy.Plastic) + " J, crush " + F(sweep[0].FrontCrush * 1000, "0.00") + " mm");
            bool mono = true;
            for (int i = 1; i < sweep.Count; i++) mono &= sweep[i].FrontCrush + sweep[i].CellCrush > sweep[i - 1].FrontCrush + sweep[i - 1].CellCrush;
            Check("deformation grows with speed", mono, string.Join(" < ", sweep.ConvertAll(r => F(r.FrontCrush + r.CellCrush))) + " m");
            {
                Result held = Crash(new WallScenario(), 50f);
                float before = held.FrontCrush;
                held.Run.World.Advance(1.0f);
                Check("deformation is permanent", before > 0.1f && Math.Abs(held.FrontCrush - before) < 0.002f,
                      F(before) + " m right after the crash, " + F(held.FrontCrush) + " m one second later");
            }
            Check("soft front zone protects the stiff cell (50 km/h)", w50.CellCrush < 0.15f * w50.FrontCrush,
                  "front " + F(w50.FrontCrush) + " m of 0.8 m, cell " + F(w50.CellCrush) + " m of 2.4 m");
            Check("energy is accounted for at every speed", sweep.TrueForAll(r => r.Rec.MaxEnergyError < 0.05),
                  string.Join(", ", sweep.ConvertAll(r => F(r.Rec.MaxEnergyError * 100, "0.0") + " %")));
            Check("plastic work absorbs most of the impact (50 km/h)", w50.Run.World.Energy.Plastic > 0.5 * w50.Rec.StartEnergy,
                  "plastic " + F(w50.Run.World.Energy.Plastic / 1000, "0.0") + " kJ of " + F(0.5 * w50.Body.TotalMass * 13.89 * 13.89 / 1000, "0.0") + " kJ kinetic");
            Check("square impact deforms symmetrically", Math.Abs(w50.Side(0) - w50.Side(3)) < 0.01f,
                  "left " + F(w50.Side(0)) + " m, right " + F(w50.Side(3)) + " m");

            Console.WriteLine("== 3. Parts and fasteners ==");
            {
                PartInfo b15 = sweep[1].Body.Parts[sweep[1].Body.FindPart("bumper")], b50 = w50.Body.Parts[w50.Body.FindPart("bumper")];
                Check("bumper survives 5 km/h", !sweep[0].Body.Parts[sweep[0].Body.FindPart("bumper")].Detached && sweep[0].Body.BrokenBeamCount == 0, "0 fasteners broken");
                Check("bumper fasteners fail at 50 km/h", b50.AttachmentBroken > 0,
                      b50.AttachmentBroken + " of " + b50.AttachmentBeams + " broken (15 km/h: " + b15.AttachmentBroken + "), detached: " + b50.Detached);
                Check("broken parts stay in the simulation", w50.Body.NodeCount == TestSpecimens.CrashSled().NodeCount && w50.Body.AllFinite,
                      w50.Body.NodeCount + " nodes before and after");
                Check("every rupture is reported as an event", w50.Run.World.BreakEvents.Count == w50.Body.BrokenBeamCount, w50.Run.World.BreakEvents.Count + " events");
                PartInfo s = w50.Body.Parts[w50.Body.FindPart("structure")];
                Check("damage is attributed to parts", s.PlasticWork > 0 && Math.Abs(s.PlasticWork + b50.PlasticWork - w50.Run.World.Energy.Plastic) < 0.01 * w50.Run.World.Energy.Plastic,
                      "structure " + F(s.PlasticWork / 1000, "0.0") + " kJ, bumper " + F(b50.PlasticWork / 1000, "0.00") + " kJ");
            }

            Console.WriteLine("== 4. Mass, strength ==");
            {
                Result heavy = Crash(new WallScenario(), 30f, () => TestSpecimens.CrashSled(2000f));
                Check("heavier body deforms more at equal speed", heavy.FrontCrush > sweep[2].FrontCrush * 1.2f,
                      F(heavy.FrontCrush) + " m (2000 kg) vs " + F(sweep[2].FrontCrush) + " m (1200 kg)");
                Result weak = Crash(new WallScenario(), 30f, () => TestSpecimens.CrashSled(1200f, 0.6f));
                Result strong = Crash(new WallScenario(), 30f, () => TestSpecimens.CrashSled(1200f, 1.8f));
                Check("weaker structure deforms more", weak.FrontCrush > sweep[2].FrontCrush * 1.2f && sweep[2].FrontCrush > strong.FrontCrush * 1.2f,
                      F(weak.FrontCrush) + " m (x0.6) > " + F(sweep[2].FrontCrush) + " m (x1.0) > " + F(strong.FrontCrush) + " m (x1.8)");
                Check("stronger structure decelerates harder", strong.Rec.PeakDecelG > weak.Rec.PeakDecelG,
                      F(strong.Rec.PeakDecelG, "0.0") + " g vs " + F(weak.Rec.PeakDecelG, "0.0") + " g");
            }

            Console.WriteLine("== 5. Impact direction and point of load ==");
            {
                Result angled = Crash(new WallScenario(30f), 50f, telemetry: "angled_wall_30");
                Console.WriteLine("  angled wall: " + Describe(angled));
                DumpObj(angled.Run.World, "angled_wall_30");
                float da = Math.Abs(angled.Side(0) - angled.Side(3));
                Check("angled wall deforms one side more", AllFinite(angled.Run.World) && da > 0.08f,
                      "x=0 side " + F(angled.Side(0)) + " m, x=3 side " + F(angled.Side(3)) + " m");
                Check("angled wall deflects the body sideways", Math.Abs(angled.Body.CenterOfMass.X) > 0.2f, "lateral shift " + F(angled.Body.CenterOfMass.X) + " m");

                Result pole = Crash(new PoleScenario(), 50f, telemetry: "pole");
                Console.WriteLine("  pole: " + Describe(pole));
                DumpObj(pole.Run.World, "pole_50");
                float centre = (pole.Side(1) + pole.Side(2)) * 0.5f, outer = (pole.Side(0) + pole.Side(3)) * 0.5f;
                Check("pole intrudes locally", AllFinite(pole.Run.World) && centre < outer - 0.1f, "centre columns " + F(centre) + " m, outer columns " + F(outer) + " m");
                Check("pole penetrates deeper than a wall at the same speed", 4.0f - centre > (w50.FrontCrush + w50.CellCrush) * 1.2f,
                      F(4.0f - centre) + " m vs " + F(w50.FrontCrush + w50.CellCrush) + " m");

                Result offset = Crash(new OffsetBarrierScenario(), 50f, telemetry: "offset_barrier");
                Console.WriteLine("  offset barrier: " + Describe(offset));
                DumpObj(offset.Run.World, "offset_barrier_50");
                Check("offset barrier crushes the struck side", AllFinite(offset.Run.World) && offset.Side(0) < offset.Side(3) - 0.1f,
                      "struck side " + F(offset.Side(0)) + " m, free side " + F(offset.Side(3)) + " m");
            }

            Console.WriteLine("== 6. Body against body ==");
            {
                // Free space, no ground: momentum of the pair must be conserved exactly.
                World w = new World { Gravity = Vec3.Zero };
                SoftBody a = TestSpecimens.CrashSled(1200f, 1f, "a"), b = TestSpecimens.CrashSled(2400f, 1f, "b");
                b.RotateY(MathF.PI);
                b.Translate(new Vec3(0f, 0f, 4.6f));
                a.SetVelocity(new Vec3(0f, 0f, 14f));
                w.Bodies.Add(a); w.Bodies.Add(b);
                Vec3 p0 = a.Momentum + b.Momentum; double e0 = w.MechanicalEnergy();
                w.Advance(0.6f);
                Vec3 p1 = a.Momentum + b.Momentum;
                float common = p0.Z / (a.TotalMass + b.TotalMass);
                double err = Math.Abs(w.MechanicalEnergy() + w.Energy.Total - e0) / e0;
                Check("collision conserves momentum", (p1 - p0).Length / p0.Length < 2e-3f, "drift " + F((p1 - p0).Length / p0.Length, "0.0e0"));
                Check("impulse is transferred to the struck body", b.MeanVelocity.Z > 0.5f * common && a.MeanVelocity.Z < 14f - 0.5f * (14f - common),
                      "1200 kg: 14.0 -> " + F(a.MeanVelocity.Z, "0.0") + " m/s, 2400 kg: 0.0 -> " + F(b.MeanVelocity.Z, "0.0") + " m/s (common velocity " + F(common, "0.0") + ")");
                Check("both bodies deform", FrontOf(a) > 0.05f && FrontOf(b) > 0.05f, "a " + F(FrontOf(a)) + " m, b " + F(FrontOf(b)) + " m");
                Check("energy balance with body contacts", err < 0.05, "error " + F(err * 100, "0.0") + " %");
                bool through = false;
                Vec3 bmin, bmax; b.Bounds(out bmin, out bmax);
                Vec3 ca = a.CenterOfMass, cb = b.CenterOfMass;
                through = ca.Z > cb.Z;
                Check("bodies do not pass through each other", !through, "centres " + F(ca.Z, "0.00") + " m and " + F(cb.Z, "0.00") + " m");
            }
            {
                Result head = Crash(new HeadOnScenario(), 50f, telemetry: "head_on");
                SoftBody a = head.Run.Subject, b = head.Run.Partner;
                DumpObj(head.Run.World, "head_on_50");
                Console.WriteLine("  head-on 50+50 km/h: a " + F(FrontOf(a)) + " m, b " + F(FrontOf(b)) + " m, body force " + F(head.Rec.PeakBodyForce / 1000, "0") + " kN, energy error " + F(head.Rec.MaxEnergyError * 100, "0.0") + " %");
                Check("head-on of equal bodies is symmetric", AllFinite(head.Run.World) && Math.Abs(FrontOf(a) - FrontOf(b)) < 0.25f * Math.Max(FrontOf(a), FrontOf(b)),
                      F(FrontOf(a)) + " m vs " + F(FrontOf(b)) + " m");
                float rel = Math.Abs(FrontOf(a) - w50.FrontCrush) / w50.FrontCrush;
                Check("head-on at v+v matches a rigid wall at v", rel < 0.35f, F(FrontOf(a)) + " m vs wall " + F(w50.FrontCrush) + " m (" + F(rel * 100, "0") + " % apart)");

                Result side = Crash(new SideImpactScenario(), 50f, telemetry: "side_impact");
                SoftBody s = side.Run.Subject, t = side.Run.Partner;
                float width = 0; int nmid = 0;
                for (int z = 3; z <= 7; z++)
                    for (int y = 0; y < TestSpecimens.SledNy; y++)
                    {
                        width += (s.Pos[s.FindNode(TestSpecimens.LatticeId(3, y, z))] - s.Pos[s.FindNode(TestSpecimens.LatticeId(0, y, z))]).Length;
                        nmid++;
                    }
                width /= nmid;
                Console.WriteLine("  side impact: subject moved " + F(s.CenterOfMass.X) + " m sideways, flank width " + F(width) + " m of 1.200 m, body force " +
                                  F(side.Rec.PeakBodyForce / 1000, "0") + " kN, energy error " + F(side.Rec.MaxEnergyError * 100, "0.0") + " %");
                Check("side impact pushes the struck body sideways", AllFinite(side.Run.World) && s.CenterOfMass.X > 0.3f, F(s.CenterOfMass.X) + " m");
                Check("soft trolley face absorbs the side impact", side.Run.World.Energy.Plastic > 1000 && width > 1.19f,
                      "plastic " + F(side.Run.World.Energy.Plastic / 1000, "0.0") + " kJ, flank width loss " + F((1.2f - width) * 1000, "0") + " mm");
                Result hard = Crash(new SideImpactScenario { FaceYield = 6.0e5f, TrolleyMass = 1800f }, 65f, () => TestSpecimens.CrashSled(2000f, 0.08f));
                SoftBody hs = hard.Run.Subject;
                DumpObj(hard.Run.World, "side_impact_hard");
                float minWidth = float.MaxValue;
                for (int z = 3; z <= 7; z++)
                    minWidth = Math.Min(minWidth, (hs.Pos[hs.FindNode(TestSpecimens.LatticeId(3, 1, z))] - hs.Pos[hs.FindNode(TestSpecimens.LatticeId(0, 1, z))]).Length);
                Check("a hard striker dents a weaker flank", AllFinite(hard.Run.World) && minWidth < 1.15f,
                      "narrowest flank section " + F(minWidth) + " m of 1.200 m, energy error " + F(hard.Rec.MaxEnergyError * 100, "0.0") + " %");
                Check("trolley stays outside the struck body", t.CenterOfMass.X < s.CenterOfMass.X - 1.0f, "trolley at " + F(t.CenterOfMass.X) + " m");
            }

            Console.WriteLine("== 7. Drop and roof crush ==");
            {
                Result d1 = Crash(new DropScenario { Height = 0.3f }, 0f), d5 = Crash(new DropScenario { Height = 5f }, 0f, telemetry: "drop_5m");
                Check("higher drop does more damage", AllFinite(d5.Run.World) && d5.Run.World.Energy.Plastic > 5 * d1.Run.World.Energy.Plastic + 100,
                      "0.3 m: " + F(d1.Run.World.Energy.Plastic / 1000, "0.00") + " kJ, 5 m: " + F(d5.Run.World.Energy.Plastic / 1000, "0.00") + " kJ plastic");
                Result roof = Crash(new RoofCrushScenario(), 0f, telemetry: "roof_crush");
                Vec3 min, max; roof.Body.Bounds(out min, out max);
                Check("roof crush records the resisting force", AllFinite(roof.Run.World) && roof.Rec.PeakObstacleForce > 1e4f && max.Y < 0.8f - 0.2f,
                      "peak " + F(roof.Rec.PeakObstacleForce / 1000, "0") + " kN, height 0.800 -> " + F(max.Y) + " m");
            }

            Console.WriteLine("== 8. Determinism, solver rate, performance ==");
            {
                Result again = Crash(new WallScenario(), 50f);
                bool same = again.Body.NodeCount == w50.Body.NodeCount;
                for (int i = 0; same && i < again.Body.NodeCount; i++)
                    same = again.Body.Pos[i].X == w50.Body.Pos[i].X && again.Body.Pos[i].Y == w50.Body.Pos[i].Y && again.Body.Pos[i].Z == w50.Body.Pos[i].Z;
                Check("identical runs are bit-identical", same, "all " + again.Body.NodeCount + " node positions equal");
                Result fine = Crash(new WallScenario(), 50f, hz: 4000);
                float diff = Math.Abs(fine.FrontCrush - w50.FrontCrush) / w50.FrontCrush;
                Check("2000 Hz agrees with 4000 Hz", diff < 0.1f, F(w50.FrontCrush) + " m vs " + F(fine.FrontCrush) + " m (" + F(diff * 100, "0.0") + " % apart)");

                Check("sled crash runs faster than real time", w50.Rtf > 2.0, F(w50.Rtf, "0.0") + "x real time, " + w50.Body.BeamCount + " beams at 2000 Hz, one thread");

                // Vehicle-sized load: two structures of the size planned for a car, colliding.
                BeamMaterial m = BeamMaterial.Ductile(2.0e6f, 300f, 1.2e4f);
                SubjectFactory big = () => TestSpecimens.Lattice("car_sized", 5, 4, 12, 0.38f, 5.5f, (lo, hi) => m);
                HeadOnScenario two = new HeadOnScenario { Duration = 1.0f };
                Result perf = Crash(two, 50f, big);
                int beams = perf.Run.Subject.BeamCount + perf.Run.Partner.BeamCount, nodes = perf.Run.Subject.NodeCount + perf.Run.Partner.NodeCount;
                Check("two car-sized bodies colliding run in real time", AllFinite(perf.Run.World) && perf.Rtf > 1.0,
                      F(perf.Rtf, "0.0") + "x real time, " + nodes + " nodes, " + beams + " beams, " + (perf.Run.Subject.TriCount * 2) + " triangles at 2000 Hz, one thread");
            }

            Console.WriteLine("== 9. Structure file ==");
            {
                SoftBody a = TestSpecimens.CrashSled();
                string json = StructureJson.Save(a);
                SoftBody b = StructureJson.Load(json);
                Check("save -> load -> save is identical", a.NodeCount == b.NodeCount && a.BeamCount == b.BeamCount && a.TriCount == b.TriCount && StructureJson.Save(b) == json,
                      b.NodeCount + " nodes, " + b.BeamCount + " beams, " + b.TriCount + " triangles, " + json.Length / 1024 + " KiB");
                Result fromFile = Crash(new WallScenario(), 50f, () => StructureJson.Load(json));
                Check("a loaded structure crashes exactly like the built one", fromFile.FrontCrush == w50.FrontCrush, F(fromFile.FrontCrush, "0.000000") + " m both");
                File.WriteAllText(Path.Combine(_outDir, "structures", "crash_sled.json"), json);
            }

            VehicleChecks.Run(Check, F);
            DoorTuningChecks.Run(Check, F);
            ControlChecks.Run(Check, F);
            JapanChecks.Run(Check, F);
            MirrorChecks.Run(Check, F);
            MapAudit.Run(Check, F);
            DamageChecks.Run(Check, F);
            RecoveryChecks.Run(Check, F);
            DriftChecks.Run(Check, F);
            if (Environment.GetEnvironmentVariable("CS_SKIP_GAMEPLAY") == null) { GameplayChecks.Run(Check, F); PoliceChecks.Run(Check, F); OnFootChecks.Run(Check, F); EngineChecks.Run(Check, F); WheelChecks.Run(Check, F); TyreChecks.Run(Check, F); FxChecks.Run(Check, F); CollisionChecks.Run(Check, F); }

            Console.WriteLine();
            Console.WriteLine(_passed + " passed, " + _failed + " failed in " + F(total.Elapsed.TotalSeconds, "0.0") + " s. Files written to " + Path.GetFullPath(_outDir));
            return _failed == 0 ? 0 : 1;
        }
    }
}
