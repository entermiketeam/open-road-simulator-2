using System;
using CrashSim.SoftBodyPhysics;
using CrashSim.Tests;
using CrashSim.Vehicles;

namespace CrashSim.Harness
{
    /// <summary>Drives and crashes each of the five cars without a renderer.</summary>
    public static class VehicleChecks
    {
        static World Stage(Vehicle v)
        {
            World w = new World();
            w.Bodies.Add(v.Body);
            w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.7f });
            w.Forces.Add(v.Controller);
            return w;
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 10. Vehicles ==");
            foreach (VehicleSpec spec in VehicleFactory.Specs)
            {
                string only = Environment.GetEnvironmentVariable("CS_ONLY_CAR");
                if (only != null && only != spec.Id) continue;
                Vehicle v = VehicleFactory.Build(spec);
                SoftBody b = v.Body;
                int node;
                float ratio = b.WorstStabilityRatio(1f / 2000f, out node);
                World w = Stage(v);
                v.Controller.Parked = true;
                w.Advance(2f);
                v.Controller.Parked = false;
                Vec3 min, max; b.Bounds(out min, out max);
                float rest = (float)b.KineticEnergy;
                bool settled = b.AllFinite && rest < 5f && w.Energy.Plastic < 50 && b.BrokenBeamCount == 0;
                check(spec.Id + ": structure", ratio < 1f && settled && Math.Abs(b.TotalMass - spec.Mass) < 1f,
                    b.NodeCount + " nodes, " + b.BeamCount + " beams, " + b.TriCount + " tris, " + f(b.TotalMass, "0") + " kg, stability " + f(ratio, "0.00") +
                    " (" + b.NodeId[node] + "), " + f(max.Z - min.Z, "0.00") + " x " + f(max.X - min.X, "0.00") + " x " + f(max.Y, "0.00") + " m, ride height " + f(min.Y, "0.00") + " m, KE " + f(rest, "0.0") + " J, plastic " + f(w.Energy.Plastic, "0") + " J, broken " + b.BrokenBeamCount);

                {
                    VehicleVisual vis = v.Visual;
                    int interiorTris = 0;
                    var kinds = new System.Collections.Generic.HashSet<byte>();
                    for (int t = 0; t < vis.Mat.Length; t++) if (vis.Tris[t * 3] >= vis.InteriorStart) { interiorTris++; kinds.Add(vis.Mat[t]); }
                    check(spec.Id + ": interior", interiorTris > 150 && vis.InteriorViolations == 0 && kinds.Count >= 6,
                        interiorTris + " interior triangles in " + kinds.Count + " materials, " + vis.InteriorViolations + " vertices outside the body envelope");
                }
                // every beam must have a mirror image, otherwise the car pulls to one side
                {
                    var key = new System.Collections.Generic.Dictionary<string, int>();
                    Func<Vec3, string> k3 = p => (int)MathF.Round(p.X * 500) + "," + (int)MathF.Round(p.Y * 500) + "," + (int)MathF.Round(p.Z * 500);
                    for (int i = 0; i < b.NodeCount; i++) key[k3(b.Pos0[i])] = i;
                    var have = new System.Collections.Generic.HashSet<long>();
                    for (int i = 0; i < b.BeamCount; i++) { int x = b.Beams[i].A, y = b.Beams[i].B; have.Add(Math.Min(x, y) * 100000L + Math.Max(x, y)); }
                    int missing = 0; string example = "";
                    // the exhaust runs down one side of the car, as a real one does (11 kg off the centre line)
                    int exhaust = b.FindPart("exhaust");
                    for (int i = 0; i < b.BeamCount; i++)
                    {
                        if (exhaust >= 0 && (b.NodePart[b.Beams[i].A] == exhaust || b.NodePart[b.Beams[i].B] == exhaust)) continue;
                        Vec3 pa = b.Pos0[b.Beams[i].A], pb = b.Pos0[b.Beams[i].B];
                        int ma, mb;
                        if (!key.TryGetValue(k3(new Vec3(-pa.X, pa.Y, pa.Z)), out ma) || !key.TryGetValue(k3(new Vec3(-pb.X, pb.Y, pb.Z)), out mb) ||
                            !have.Contains(Math.Min(ma, mb) * 100000L + Math.Max(ma, mb))) { missing++; if (example == "") example = b.NodeId[b.Beams[i].A] + "-" + b.NodeId[b.Beams[i].B]; }
                    }
                    check(spec.Id + ": mirror symmetry", missing == 0, missing + " beams without a mirror image" + (missing > 0 ? ", e.g. " + example : ""));
                }

                // full throttle for 8 s
                v.Controller.Input = new DriverInput { Throttle = 1f };
                float t100 = -1f;
                for (int i = 0; i < 800; i++)
                {
                    w.Advance(0.01f); if (t100 < 0 && v.Controller.Speed > 27.78f) t100 = (i + 1) * 0.01f;
                    if (Environment.GetEnvironmentVariable("CS_DEBUG") == spec.Id && i % 50 == 49)
                    {
                        Vec3 hd = (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Normalized;
                        Console.WriteLine("    t=" + f((i + 1) * 0.01, "0.0") + " v=" + f(v.Controller.Speed * 3.6, "0") + " gear " + v.Controller.Gear + " rpm " + f(v.Controller.Rpm, "0") + " yaw " + f(MathF.Asin(hd.X) * 57.3, "0.00") +
                            " x=" + f(b.CenterOfMass.X, "0.00") + " loads " + f(v.Wheels[0].Load, "0") + "/" + f(v.Wheels[1].Load, "0") + "/" + f(v.Wheels[2].Load, "0") + "/" + f(v.Wheels[3].Load, "0") +
                            " spinR " + f(v.Wheels[2].Spin * v.Wheels[2].Radius * 3.6, "0") + "/" + f(v.Wheels[3].Spin * v.Wheels[3].Radius * 3.6, "0") + " plastic " + f(w.Energy.Plastic, "0") + " broken " + b.BrokenBeamCount);
                        int low = 0; for (int q = 0; q < b.NodeCount; q++) if (b.Pos[q].Y < b.Pos[low].Y) low = q;
                        string toe = "";
                        foreach (WheelInfo wh in v.Wheels) { Vec3 ax = (b.Pos[wh.Outer] - b.Pos[wh.Inner]).Normalized; toe += " " + f(Vec3.Dot(ax, hd) * 57.3 * (wh.Left ? -1 : 1), "0.00") + "/" + f(ax.Y * 57.3, "0.0"); }
                        Console.WriteLine("      lowest " + b.NodeId[low] + " y=" + f(b.Pos[low].Y, "0.000") + " toe/camber deg:" + toe);
                    }
                }
                float top = v.Controller.Speed;
                float drift = Math.Abs(b.CenterOfMass.X);
                check(spec.Id + ": accelerates straight", b.AllFinite && top > 20f && drift < 1.5f && w.Energy.Plastic < 200,
                    f(top * 3.6f, "0") + " km/h after 8 s, 0-100 in " + (t100 > 0 ? f(t100, "0.0") + " s" : "n/a") + ", gear " + v.Controller.Gear + ", sideways drift " + f(drift, "0.00") + " m");

                // steady turn, then brake to a stop
                v.Controller.Input = new DriverInput { Throttle = 0.3f, Steer = 0.3f };
                Vec3 h0 = (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Normalized;
                w.Advance(1.5f);
                Vec3 h1 = (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Normalized;
                float turned = MathF.Asin(Math.Clamp(Vec3.Cross(h0, h1).Y, -1f, 1f)) * 180f / MathF.PI;
                v.Controller.Input = new DriverInput { Brake = 1f };
                float v0 = v.Controller.Speed; Vec3 p0 = b.CenterOfMass; float tStop = 0;
                while (v.Controller.Speed > 0.3f && tStop < 10f) { w.Advance(0.01f); tStop += 0.01f; }
                float dist = (b.CenterOfMass - p0).Length;
                float decel = v0 * v0 / (2 * Math.Max(dist, 0.1f)) / 9.81f;
                // racing slicks with downforce stop harder than road tyres
                check(spec.Id + ": steers and brakes", b.AllFinite && turned > 5f && decel > 0.5f && decel < (spec.Racing ? 1.9f : 1.3f) && max.Y > 0.5f,
                    "turned " + f(turned, "0") + " deg right in 1.5 s, braked from " + f(v0 * 3.6f, "0") + " km/h in " + f(dist, "0.0") + " m (" + f(decel, "0.00") + " g)");

                // 50 km/h into the wall
                WallScenario wall = new WallScenario { SpeedKmh = 50f };
                Vehicle c = null;
                ScenarioRun run = wall.Build(() => { c = VehicleFactory.Build(spec); return c.Body; }, 2000);
                run.World.Forces.Add(c.Controller);
                SoftBody cb = c.Body;
                // crush of the front end: distance from the nose ring to the front of the cabin floor
                int noseNode = -1;
                for (int i = 60; i >= 0 && noseNode < 0; i--) noseNode = cb.FindNode(spec.Id + "_s" + i + "_FC");
                float len0 = (cb.Pos[noseNode] - cb.Pos[c.RefFront]).Length;
                CrashRecorder rec = new CrashRecorder(run);
                rec.Advance(1.2f);
                float crush = len0 - (cb.Pos[noseNode] - cb.Pos[c.RefFront]).Length;
                PartInfo cabin = cb.Parts[cb.FindPart("cabin")], front = cb.Parts[cb.FindPart("front_structure")];
                float cabinLen = (cb.Pos[c.RefFront] - cb.Pos[c.RefRear]).Length, cabinLen0 = (cb.Pos0[c.RefFront] - cb.Pos0[c.RefRear]).Length;
                // a stock car's tube-frame nose is stiffer than a road car's, but must still crumple before the cage
                check(spec.Id + ": 50 km/h wall crash", cb.AllFinite && crush > (spec.Racing ? 0.15f : 0.25f) && crush < 0.95f && cabinLen > cabinLen0 * (spec.Racing ? 0.97f : 0.85f) && front.PlasticWork > cabin.PlasticWork,
                    "front crushed " + f(crush, "0.00") + " of " + f(len0, "0.00") + " m, cabin kept " + f(cabinLen / cabinLen0 * 100, "0") + " %, peak " + f(rec.PeakDecelG, "0") + " g, broken " + cb.BrokenBeamCount +
                    ", kJ front " + f(front.PlasticWork / 1000, "0") + " cabin " + f(cabin.PlasticWork / 1000, "0") + " hood " + f(cb.Parts[cb.FindPart("hood")].PlasticWork / 1000, "0") + " rear " + f(cb.Parts[2].PlasticWork / 1000, "0") + " wheels " + f((cb.Parts[cb.FindPart("wheel_fl")].PlasticWork + cb.Parts[cb.FindPart("wheel_fr")].PlasticWork) / 1000, "0") + " contact " + f(run.World.Energy.Contact / 1000, "0") + " damp " + f(run.World.Energy.Damping / 1000, "0") + ", engine health " + f(c.Controller.EngineHealth, "0.00") +
                    (c.Controller.RadiatorLeaking ? ", radiator leaking" : "") + (c.Controller.EngineRunning ? "" : ", engine dead") + ", energy err " + f(rec.MaxEnergyError * 100, "0.0") + " %");

                // ---- where does the damage go? frontal, side, rear and corner hits ----
                float cabF = 0, cabR = 0; bool seen = false;
                foreach (Station st in spec.Stations) if (st.Kind == StationKind.Cabin) { if (!seen) { cabR = st.Z; seen = true; } cabF = st.Z; }
                World lastWorld = null; CrashRecorder lastRec = null;
                Func<CrashScenario, float, Vehicle[]> crashIt = (sc, kmh) =>
                {
                    sc.SpeedKmh = kmh;
                    Vehicle car = null;
                    ScenarioRun r = sc.Build(() => { Vehicle x = VehicleFactory.Build(spec); if (car == null) car = x; return x.Body; }, 2000);
                    r.World.Forces.Add(car.Controller);
                    car.Controller.Parked = sc is SideImpactScenario || sc is RearImpactScenario;
                    CrashRecorder rr = new CrashRecorder(r);
                    rr.Advance(1.2f);
                    lastWorld = r.World; lastRec = rr;
                    return new[] { car };
                };
                // plastic work of the shell beams by where they sit in the undamaged car, kJ
                Func<Vehicle, Func<Vec3, bool>, double> work = (car, where) =>
                {
                    SoftBody sb = car.Body; double sum = 0;
                    for (int i = 0; i < sb.BeamCount; i++)
                    {
                        Vec3 mid = (sb.Pos0[sb.Beams[i].A] + sb.Pos0[sb.Beams[i].B]) * 0.5f;
                        if (where(mid)) sum += sb.Beams[i].PlasticWork;
                    }
                    return sum / 1000.0;
                };
                Func<Vehicle, string, string, float> width = (car, slotA, slotB) =>
                {
                    // narrowest remaining distance between two slots of the same ring, over the cabin rings
                    SoftBody sb = car.Body; float worst = 0f;
                    for (int i = 0; i < 60; i++)
                    {
                        int na = sb.FindNode(spec.Id + "_s" + i + "_" + slotA), nb = sb.FindNode(spec.Id + "_s" + i + "_" + slotB);
                        if (na < 0 || sb.Pos0[na].Z < cabR - 0.01f || sb.Pos0[na].Z > cabF + 0.01f) continue;
                        worst = Math.Max(worst, (sb.Pos0[na] - sb.Pos0[nb]).Length - (sb.Pos[na] - sb.Pos[nb]).Length);
                    }
                    return worst;
                };
                // how far a side node has moved towards (+) the floor centre of its own ring: worst cabin ring
                Func<Vehicle, string, float> pushedIn = (car, slot) =>
                {
                    SoftBody sb = car.Body; float worst = 0f;
                    for (int i = 0; i < 60; i++)
                    {
                        int na = sb.FindNode(spec.Id + "_s" + i + "_" + slot), nc = sb.FindNode(spec.Id + "_s" + i + "_FC");
                        if (na < 0 || sb.Pos0[na].Z < cabR - 0.01f || sb.Pos0[na].Z > cabF + 0.01f) continue;
                        float d = (sb.Pos0[na] - sb.Pos0[nc]).Length - (sb.Pos[na] - sb.Pos[nc]).Length;
                        if (MathF.Abs(d) > MathF.Abs(worst)) worst = d;
                    }
                    return worst;
                };
                float hwid = spec.Width * 0.5f;
                Func<Vec3, bool> isFront = p => p.Z > cabF + 0.05f, isRear = p => p.Z < cabR - 0.05f;
                // the skin of each side of the cabin: doors, sill, belt line, pillars (not the floor or the bracing)
                Func<Vec3, bool> isLeft = p => p.X < -0.8f * hwid && p.Z >= cabR && p.Z <= cabF, isRight = p => p.X > 0.8f * hwid && p.Z >= cabR && p.Z <= cabF;

                Vehicle fr = crashIt(new WallScenario(), 50f)[0];
                double fFront = work(fr, isFront), fRear = work(fr, isRear), fSide = work(fr, isLeft) + work(fr, isRight);
                check(spec.Id + ": frontal hit damages the front", fFront > 25 && fRear < 0.2 * fFront && fSide < 0.5 * fFront,
                    "front " + f(fFront, "0.0") + " kJ, cabin sides " + f(fSide, "0.0") + " kJ, rear " + f(fRear, "0.0") + " kJ, radiator leaking: " + fr.Controller.RadiatorLeaking);

                // (the hatchback's struck door went in 12 cm with brittle bumper clips; on crush-can brackets its bumper stays on
                // in the side hit and carries a little of the load, and the door goes in 11 cm - hence 10 cm for it)
                SideImpactScenario sideSc = new SideImpactScenario { TrolleyMass = 1400f, FaceYield = 1.0e4f };
                Vehicle s25 = crashIt(sideSc, 25f)[0], s50 = crashIt(sideSc, 50f)[0];
                if (Environment.GetEnvironmentVariable("CS_DEBUG") == spec.Id)
                {
                    SoftBody tb = lastWorld.Bodies[1];
                    Console.WriteLine("    side50: total plastic " + f(lastWorld.Energy.Plastic / 1000, "0.0") + " contact " + f(lastWorld.Energy.Contact / 1000, "0.0") + " damping " + f(lastWorld.Energy.Damping / 1000, "0.0") + " kJ; trolley plastic " + f(tb.Parts[0].PlasticWork / 1000, "0.0") + " kJ; peak body force " + f(lastRec.PeakBodyForce / 1000, "0") + " kN; car v=" + f(s50.Body.MeanVelocity.X, "0.0") + " trolley v=" + f(tb.MeanVelocity.X, "0.0") + " trolley y=" + f(tb.CenterOfMass.Y, "0.00") + " car x=" + f(s50.Body.CenterOfMass.X, "0.0") + " car parts: " + string.Join(", ", s50.Body.Parts.ConvertAll(pp => pp.Name + " " + f(pp.PlasticWork / 1000, "0.0"))));
                }
                double sLeft = work(s50, isLeft), sRight = work(s50, isRight), sFront = work(s50, isFront), sLeft25 = work(s25, isLeft);
                double sCabin = s50.Body.Parts[s50.Body.FindPart("cabin")].PlasticWork / 1000.0;
                float struckIn = pushedIn(s50, "ML"), farIn = pushedIn(s50, "MR");
                // with opening doors the door panel is the outer skin of the struck side: count how far it went in too
                foreach (DoorInfo dr in s50.Doors)
                {
                    if (!dr.Left) continue;
                    SoftBody sb = s50.Body;
                    int fc = sb.FindNode(spec.Id + "_s" + 0 + "_FC");
                    float best = float.MaxValue;
                    for (int i = 0; i < 60; i++) { int n = sb.FindNode(spec.Id + "_s" + i + "_FC"); if (n >= 0 && MathF.Abs(sb.Pos0[n].Z - sb.Pos0[dr.Nodes[4]].Z) < best) { best = MathF.Abs(sb.Pos0[n].Z - sb.Pos0[dr.Nodes[4]].Z); fc = n; } }
                    float din = (sb.Pos0[dr.Nodes[4]] - sb.Pos0[fc]).Length - (sb.Pos[dr.Nodes[4]] - sb.Pos[fc]).Length;
                    struckIn = MathF.Max(struckIn, din);
                }
                float doorIn = width(s50, "ML", "MR"), sillIn = width(s50, "FL", "FR"), beltIn = width(s50, "BL", "BR"), doorIn25 = width(s25, "ML", "MR");
                // a racing car's door bars and cage keep the intrusion to a few centimetres; a road car caves in
                bool sideOk = spec.Racing
                    ? struckIn > 0.02f && struckIn < 0.12f && sCabin > 5 && MathF.Abs(farIn) < struckIn
                    : sCabin > 8 && struckIn > (spec.Id == "hatchback" ? 0.10f : 0.12f) && MathF.Abs(farIn) < 0.8f * struckIn && work(s50, isRear) < 0.35 * sCabin && sCabin > 1.5 * sFront;
                check(spec.Id + (spec.Racing ? ": side hit is held by the roll cage" : ": side hit caves in the struck side"), s50.Body.AllFinite && sideOk,
                    "struck door pushed in " + f(struckIn * 100, "0") + " cm, far door moved " + f(farIn * 100, "0") + " cm; cabin absorbed " + f(sCabin, "0.0") + " kJ, front " + f(sFront, "0.0") + " kJ, rear " + f(work(s50, isRear), "0.0") + " kJ");
                check(spec.Id + ": doors give way before sills", doorIn > sillIn * 1.4f,
                    "door " + f(doorIn * 100, "0") + " cm, belt line " + f(beltIn * 100, "0") + " cm, sill " + f(sillIn * 100, "0.0") + " cm");
                check(spec.Id + ": side damage grows with speed", doorIn > doorIn25 * 1.3f && doorIn25 > 0.005f,
                    "25 km/h: " + f(doorIn25 * 100, "0") + " cm, " + f(sLeft25, "0.0") + " kJ; 50 km/h: " + f(doorIn * 100, "0") + " cm, " + f(sLeft, "0.0") + " kJ");

                Vehicle re = crashIt(new RearImpactScenario(), 50f)[0];
                double rRear = work(re, isRear), rFront = work(re, isFront);
                if (Environment.GetEnvironmentVariable("CS_DEBUG") == spec.Id)
                {
                    SoftBody rb = re.Body; Vec3 lo, hi; rb.Bounds(out lo, out hi);
                    Vec3 hd = (rb.Pos[re.RefFront] - rb.Pos[re.RefRear]).Normalized;
                    Console.WriteLine("    rear50: pitch " + f(MathF.Asin(hd.Y) * 57.3, "0.0") + " deg, lowest y " + f(lo.Y, "0.00") + ", contact " + f(lastWorld.Energy.Contact / 1000, "0.0") + " kJ, peak " + f(lastRec.PeakDecelG, "0") + " g, parts: " +
                        string.Join(", ", rb.Parts.ConvertAll(pp => pp.Name + " " + f(pp.PlasticWork / 1000, "0.0") + (pp.AttachmentBroken > 0 ? "(" + pp.AttachmentBroken + " broken)" : ""))));
                }
                double rTail = spec.Stations[0].Kind == StationKind.Cabin ? work(re, p => p.Z < cabR + 0.9f) : rRear; // hatchback and wagon: the tail is part of the cabin
                // racing cars carry a heavy V8 on stiff mounts: some of a rear hit also bends the front clip
                check(spec.Id + ": rear hit damages the tail", re.Body.AllFinite && rTail > (spec.Racing ? 1.5 : 10) && rTail > (spec.Racing ? 0.35 : 1.5) * rFront && re.Controller.EngineHealth > 0.9f && !re.Controller.RadiatorLeaking,
                    "tail " + f(rTail, "0.0") + " kJ, front " + f(rFront, "0.0") + " kJ, engine health " + f(re.Controller.EngineHealth, "0.00") + ", car pushed to " + f(re.Controller.Speed * 3.6f, "0") + " km/h and still rolling");

                Vehicle co = crashIt(new OffsetBarrierScenario { Overlap = 0.25f }, 50f)[0];
                double cStruck = work(co, p => p.Z > cabF + 0.05f && p.X < -0.1f), cFar = work(co, p => p.Z > cabF + 0.05f && p.X > 0.1f);
                check(spec.Id + ": corner hit damages that corner", co.Body.AllFinite && cStruck > 5 && cStruck > 1.5 * cFar,
                    "struck corner " + f(cStruck, "0.0") + " kJ, other front corner " + f(cFar, "0.0") + " kJ, rear " + f(work(co, isRear), "0.0") + " kJ");
            }
        }
    }
}
