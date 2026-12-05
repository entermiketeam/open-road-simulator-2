using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>The collision skin follows the damaged body (and has no invisible walls); the underbody parts.</summary>
    public static class CollisionChecks
    {
        const float Dt = 1f / 600f;

        static World Flat()
        {
            World w = new World();
            w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.7f });
            return w;
        }

        static Vehicle Car(World w, string id)
        {
            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
            w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
            return v;
        }

        static PartInfo Part(Vehicle v, string name) { return v.Body.Parts[v.Body.FindPart(name)]; }

        /// <summary>Into a wall at <paramref name="kmh"/>: all of the nose, or only its left corner.</summary>
        static Vehicle Crash(World w, string id, float kmh, bool offset, out BoxCollider wall)
        {
            Vehicle v = Car(w, id);
            WheelInfo fl = v.Wheels[0];
            float front = 0f; foreach (Vec3 q in v.LocalRest) front = MathF.Max(front, q.Z);
            float edge = ((v.Body.Pos[fl.Inner] + v.Body.Pos[fl.Outer]) * 0.5f).X + 0.35f;
            wall = offset ? new BoxCollider(new Vec3(edge - 2f, 1f, front + 1.3f), new Vec3(2f, 1f, 1f)) : new BoxCollider(new Vec3(0f, 1f, front + 1.3f), new Vec3(6f, 1f, 1f));
            w.Colliders.Add(wall);
            for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = new Vec3(0f, 0f, kmh / 3.6f);
            foreach (WheelInfo q in v.Wheels) q.Spin = kmh / 3.6f / q.Radius;
            for (float t = 0f; t < 2.5f; t += Dt) { v.Controller.Input = new DriverInput { Brake = t > 0.1f ? 1f : 0f }; w.Advance(Dt); }
            return v;
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 21. The collision skin of a damaged car, and the underbody ==");

            // ---- 1. a torn-off part leaves no invisible wall behind ----
            {
                bool Probe(bool dropTorn, out int torn, out float bounce)
                {
                    SoftBody.DropTornTriangles = dropTorn;
                    try
                    {
                        World w = Flat(); Vehicle v = Car(w, "stock_1998");
                        int hp = v.Body.FindPart("hood");
                        // the hood torn off and thrown up 1.2 m: the skin triangles across its seam are stretched up to it
                        for (int i = 0; i < v.Body.BeamCount; i++) { int pa = v.Body.NodePart[v.Body.Beams[i].A], pb = v.Body.NodePart[v.Body.Beams[i].B]; if (pa != pb && (pa == hp || pb == hp)) v.Body.Break(i); }
                        for (int i = 0; i < v.Body.NodeCount; i++) if (v.Body.NodePart[i] == hp) v.Body.Pos[i] = v.Body.Pos[i] + new Vec3(0f, 1.2f, 0f);
                        v.Body.RefreshTriangles(true);
                        torn = v.Body.TornTriangles;
                        // the largest seam triangle: a probe node flies straight into the middle of it
                        int best = -1; float area = 0f;
                        for (int t = 0; t < v.Body.TriCount; t++)
                        {
                            int a = v.Body.TriA[t], b = v.Body.TriB[t], c = v.Body.TriC[t];
                            if (!((v.Body.NodePart[a] == hp) ^ (v.Body.NodePart[b] == hp) || (v.Body.NodePart[b] == hp) ^ (v.Body.NodePart[c] == hp))) continue;
                            float ar = Vec3.Cross(v.Body.Pos[b] - v.Body.Pos[a], v.Body.Pos[c] - v.Body.Pos[a]).Length;
                            if (ar > area) { area = ar; best = t; }
                        }
                        Vec3 pa0 = v.Body.Pos[v.Body.TriA[best]], pb0 = v.Body.Pos[v.Body.TriB[best]], pc0 = v.Body.Pos[v.Body.TriC[best]];
                        Vec3 mid = (pa0 + pb0 + pc0) * (1f / 3f), nrm = Vec3.Cross(pb0 - pa0, pc0 - pa0).Normalized;
                        SoftBody probe = new SoftBody { Name = "probe" };
                        probe.AddNode(mid + nrm * 0.25f, 2f, probe.Part("probe")); probe.AddNode(mid + nrm * 0.35f, 2f, probe.Part("probe"));
                        probe.AddBeam(0, 1, BeamMaterial.Ductile(2.0e4f, 5f, 1.0e5f));
                        Vec3 vel = -nrm * 6f; probe.Vel[0] = vel; probe.Vel[1] = vel;
                        w.Bodies.Add(probe);
                        // the car itself held still for the moment of the test (only the probe moves)
                        v.Body.Frozen = false;
                        for (float t = 0f; t < 0.08f; t += 1f / 2000f) { w.Step(1f / 2000f); for (int i = 0; i < v.Body.NodeCount; i++) { v.Body.Vel[i] = Vec3.Zero; } }
                        bounce = Vec3.Dot(probe.Vel[0], nrm);    // > 0: it came back off something
                        return true;
                    }
                    finally { SoftBody.DropTornTriangles = true; }
                }
                int tornOn, tornOff; float bOn, bOff;
                Probe(true, out tornOn, out bOn); Probe(false, out tornOff, out bOff);
                check("a torn-off part leaves no invisible wall: the skin stretched across its seam does not collide", tornOn > 0 && bOn < -3f && bOff > -3f,
                    "hood torn off and lifted 1.2 m: " + tornOn + " seam triangles out of the collision skin; a node thrown into the biggest of them flies on through (" + f(-bOn, "0.0") + " m/s), with the old skin it bounced off thin air (" + f(-bOff, "0.0") + " m/s)");
            }

            // ---- 2. a crushed car pushed into the wall again does not pass into it; a repair brings the whole skin back ----
            {
                World w = Flat(); BoxCollider wall;
                Vehicle v = Crash(w, "stock_1998", 160f, true, out wall);
                int tornAfter = v.Body.TornTriangles;
                float face = wall.Center.Z - wall.Half.Z, deepest = 0f;
                for (float t = 0f; t < 3f; t += Dt)
                {
                    v.Controller.Input = new DriverInput { Throttle = 1f };
                    w.Advance(Dt);
                    for (int i = 0; i < v.Body.NodeCount; i++)
                    {
                        Vec3 p = v.Body.Pos[i];
                        // inside the wall's thickness: a loose part thrown clear over it (a door mirror torn off in the
                        // crash, lying on the ground beyond) is not a node pushed into it
                        if (MathF.Abs(p.X - wall.Center.X) < wall.Half.X && p.Y < wall.Center.Y + wall.Half.Y && p.Z < wall.Center.Z + wall.Half.Z && p.Z - face > deepest)
                        {
                            deepest = p.Z - face;
                            if (Environment.GetEnvironmentVariable("CS_WALL_DEBUG") != null && deepest > 0.5f) Console.WriteLine("    deep node " + i + " part " + v.Body.Parts[v.Body.NodePart[i]].Name + " at " + p + " t=" + t.ToString("0.00"));
                        }
                    }
                }
                Vec3 o, fw, up, rt; v.Frame(out o, out fw, out up, out rt);
                v.Reset(o, rt, up, fw);
                check("a crushed car shoved into the wall again stays out of it; a repair brings the whole collision skin back", deepest < 0.06f && v.Body.TornTriangles == 0 && v.Body.AllFinite,
                    "160 km/h corner crash (" + tornAfter + " torn skin triangles), then 3 s of full throttle into the wall: deepest node " + f(deepest * 100, "0.0") + " cm into it; after the repair " + v.Body.TornTriangles + " torn");
            }

            // ---- 3. the underbody parts: every car built sound, with its parts and its mass ----
            {
                List<string> bad = new List<string>(); int parts = 0;
                foreach (VehicleSpec spec in VehicleFactory.Specs)
                {
                    Vehicle v = VehicleFactory.Build(spec);
                    int node; float ratio = v.Body.WorstStabilityRatio(1f / 2000f, out node);
                    parts += v.Under.Count;
                    bool rwd = spec.RearDrive || spec.AllWheelDrive;
                    if (ratio >= 1f || MathF.Abs(v.Body.TotalMass - spec.Mass) > 1f || v.Under.Count != (rwd ? 8 : 6)) bad.Add(spec.Id + " (stability " + f(ratio, "0.00") + ", " + v.Under.Count + " parts)");
                    // standing and driving: nothing hanging under the floor comes loose by itself
                    World w = Flat(); w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                    Vec3 o0, f0, u0, r0; v.Frame(out o0, out f0, out u0, out r0);
                    for (float t = 0f; t < 6f; t += Dt)
                    {
                        float sp = v.Controller.Speed; Vec3 o, fw, up, rt; v.Frame(out o, out fw, out up, out rt);
                        v.Controller.Input = Driver.Pedals(sp, 100f / 3.6f, Driver.SteerTo(v, o0 + f0 * (Vec3.Dot(o - o0, f0) + 30f + sp), sp), 0.4f);
                        w.Advance(Dt);
                    }
                    foreach (UnderPart u in v.Under) { PartInfo p = Part(v, u.Name); if (p.AttachmentBroken > 0 || p.InternalBroken > 0) bad.Add(spec.Id + " " + u.Name + " came loose on a plain drive"); }
                }
                check("every car has its gearbox, driveline, exhaust, fuel tank, skid plate and crossmembers, soundly built, none of it coming loose on a drive", bad.Count == 0,
                    parts + " underbody parts on " + VehicleFactory.Specs.Length + " cars (rear-wheel drive: 8 each, front-wheel drive: 6), the cars' masses unchanged, every one stable, nothing loose after 6 s at 100 km/h" + (bad.Count > 0 ? ": " + string.Join(", ", bad) : ""));
            }

            // ---- 4. a rock struck from below: the harder, the more breaks ----
            {
                string Hit(float kmh, out float work, out int hurtCount)
                {
                    World w = Flat(); Vehicle v = Car(w, "sedan");
                    w.Colliders.Add(new BoxCollider(new Vec3(0.05f, 0.2f, 12f), new Vec3(0.2f, 0.2f, 0.2f)));
                    for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = new Vec3(0f, 0f, kmh / 3.6f);
                    foreach (WheelInfo q in v.Wheels) q.Spin = kmh / 3.6f / q.Radius;
                    for (float t = 0f; t < 4f; t += Dt) { v.Controller.Input = new DriverInput { Throttle = 0.2f }; w.Advance(Dt); }
                    work = 0f; List<string> hurt = new List<string>();
                    foreach (UnderPart u in v.Under)
                    {
                        PartInfo p = Part(v, u.Name);
                        work += (float)p.PlasticWork;
                        if (p.PlasticWork > 20 || p.AttachmentBroken > 0 || p.InternalBroken > 0) hurt.Add(u.Name + (p.Detached ? " torn off" : p.AttachmentBroken > 0 ? " loosened" : " dented"));
                    }
                    hurtCount = hurt.Count;
                    return hurt.Count == 0 ? "nothing touched" : string.Join(", ", hurt);
                }
                float w30, w60, w90; int e30, e60, e90;
                string h30 = Hit(30f, out w30, out e30), h60 = Hit(60f, out w60, out e60), h90 = Hit(90f, out w90, out e90);
                check("a 40 cm rock in the road struck from below: the faster the car, the more of the underbody is bent or torn loose", w30 < w60 && w60 < w90 && e30 < e60 && e60 <= e90 && e90 >= 3,
                    "sedan at 30 km/h: " + h30 + "; 60 km/h: " + h60 + " (" + f(w60 / 1000, "0.0") + " kJ); 90 km/h: " + h90 + " (" + f(w90 / 1000, "0.0") + " kJ)");
            }

            // ---- 4b. the direction of a blow: from the side the body takes it, not the underbody ----
            {
                World w = Flat(); Vehicle v = Car(w, "sedan");
                float side = 0f; foreach (Vec3 q in v.LocalRest) side = MathF.Max(side, q.X);
                w.Colliders.Add(new BoxCollider(new Vec3(side + 1.2f, 1f, 0f), new Vec3(1f, 1f, 6f)));
                for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = new Vec3(60f / 3.6f, 0f, 0f);
                for (float t = 0f; t < 2f; t += Dt) w.Advance(Dt);
                double body = 0, under = 0; int loose = 0;
                for (int p = 0; p < v.Body.Parts.Count; p++)
                {
                    PartInfo pi = v.Body.Parts[p];
                    if (v.Under.Exists(u => u.Name == pi.Name)) { under += pi.PlasticWork; loose += pi.AttachmentBroken; } else body += pi.PlasticWork;
                }
                check("a blow from the side crushes the body and leaves the underbody whole (a blow from below does the opposite)", body > 20000 && under < body * 0.03 && loose == 0,
                    "sedan slid sideways into a wall at 60 km/h: the body took " + f(body / 1000, "0") + " kJ, the underbody parts " + f(under / 1000, "0.0") + " kJ, " + loose + " of their mounts broken");
            }

            // ---- 5. what a broken part does to the car ----
            {
                float Speed(string id, Action<Vehicle> damage, out VehicleController ctl)
                {
                    World w = Flat(); Vehicle v = Car(w, id);
                    damage(v);
                    for (float t = 0f; t < 6f; t += Dt) { v.Controller.Input = new DriverInput { Throttle = 1f }; w.Advance(Dt); }
                    ctl = v.Controller;
                    return v.Controller.Speed * 3.6f;
                }
                VehicleController c0, c1, c2, c3, c4;
                float whole = Speed("stock_1998", v => { }, out c0);
                float shaft = Speed("stock_1998", v => { foreach (int i in v.ShaftBeams) v.Body.Break(i); }, out c1);          // the driveshaft snapped
                float gear = Speed("sedan", v => { for (int i = 0; i < v.Body.BeamCount; i++) if (v.Body.Beams[i].Part == v.GearboxPart) v.Body.Break(i); }, out c2); // the gearbox casing smashed
                float fwdShaft = Speed("sedan", v => { }, out c3);
                float fuelLeft = 1f; bool dead = false;
                {
                    World w = Flat(); Vehicle v = Car(w, "stock_1998");
                    Part(v, "fuel_tank").PlasticWork += 4000.0;           // the tank crushed on a kerb
                    for (float t = 0f; t < 90f; t += 0.01f) { v.Controller.Input = new DriverInput { Throttle = 0.3f }; w.Advance(0.01f); }
                    fuelLeft = v.Controller.Fuel; dead = !v.Controller.EngineRunning && !v.Controller.TryStart();
                }
                bool ok = whole > 50f && shaft < 3f && c1.RearDriveLost && gear < 3f && c2.GearboxBroken && fwdShaft > 50f && fuelLeft == 0f && dead;
                check("a broken part stops doing its job: a snapped driveshaft or a smashed gearbox leaves no drive, a holed tank runs dry and the engine stops", ok,
                    "6 s of full throttle: whole car " + f(whole, "0") + " km/h, driveshaft snapped " + f(shaft, "0") + " km/h, sedan with its gearbox smashed " + f(gear, "0") + " km/h (whole: " + f(fwdShaft, "0") + "); a crushed tank: fuel left after 90 s " + f(fuelLeft * 100, "0") + " %, engine " + (dead ? "stopped and will not start" : "STILL RUNNING"));
            }

            // ---- 6. several wrecks with parts hanging off: what it costs ----
            {
                double Cost(bool wrecked)
                {
                    World w = Flat(); List<Vehicle> cars = new List<Vehicle>();
                    for (int i = 0; i < 4; i++)
                    {
                        Vehicle v = Car(w, "stock_1998");
                        Vec3 o, fw, up, rt; v.Frame(out o, out fw, out up, out rt);
                        v.Place(o + rt * (i * 5f), rt, up, fw);
                        if (wrecked)
                        {
                            // hood and exhaust torn off and thrown aside, a wheel's mounts torn
                            foreach (string part in new[] { "hood", "exhaust" })
                            {
                                int pp = v.Body.FindPart(part);
                                for (int k = 0; k < v.Body.BeamCount; k++) { int pa = v.Body.NodePart[v.Body.Beams[k].A], pb = v.Body.NodePart[v.Body.Beams[k].B]; if (pa != pb && (pa == pp || pb == pp)) v.Body.Break(k); }
                                for (int k = 0; k < v.Body.NodeCount; k++) if (v.Body.NodePart[k] == pp) v.Body.Vel[k] = new Vec3(4f, 3f, -2f);
                            }
                            foreach (int k in v.Wheels[0].Mounts) v.Body.Break(k);
                        }
                        cars.Add(v);
                    }
                    w.Advance(1f);
                    Stopwatch sw = Stopwatch.StartNew();
                    w.Advance(3f);
                    return sw.Elapsed.TotalMilliseconds / 3.0;
                }
                double intact = Cost(false), wrecks = Cost(true);
                check("four wrecks with their hoods, exhausts and a wheel off cost about what four whole cars do", wrecks < intact * 1.6 + 20,
                    f(intact, "0") + " ms of computing per simulated second for four whole cars, " + f(wrecks, "0") + " ms for four wrecks with parts lying about");
            }
        }
    }
}
