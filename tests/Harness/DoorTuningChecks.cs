using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Tests;
using CrashSim.Vehicles;

namespace CrashSim.Harness
{
    /// <summary>Doors on real hinges, and the tuning shop: every option must leave a sound, drivable car.</summary>
    public static class DoorTuningChecks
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
            Console.WriteLine("== 11. Doors ==");
            string only = Environment.GetEnvironmentVariable("CS_DOOR_CAR");
            foreach (VehicleSpec spec in VehicleFactory.Specs)
            {
                if (only != null && spec.Id != only) continue;
                if (spec.Doors.Length == 0)
                {
                    Vehicle rc = VehicleFactory.Build(spec);
                    check(spec.Id + ": racing body has welded doors", rc.Doors.Count == 0 && DoorSystem.Toggle(rc, 0) == DoorAction.NoDoor, "no opening doors, handle reports 'no door'");
                    continue;
                }
                Vehicle v = VehicleFactory.Build(spec);
                World w = Stage(v);
                v.Controller.Parked = true;
                w.Advance(1.5f);
                bool shut = true; string angles = "";
                foreach (DoorInfo d in v.Doors) { shut &= d.Latched && MathF.Abs(d.Angle) < 0.03f; angles += " " + f(d.Angle * 57.3, "0.0"); }
                check(spec.Id + ": " + v.Doors.Count + " doors shut and latched at rest", shut && v.Body.BrokenBeamCount == 0, "angles" + angles + " deg");

                foreach (DoorInfo d in v.Doors)
                {
                    float side = d.Left ? -1f : 1f;
                    float edgeX0 = v.Body.Pos[d.Edge].X * side;
                    float pivotY0 = v.Body.Pos[d.PivotHigh].Y;
                    DoorAction a = DoorSystem.Toggle(v, d.Index);
                    w.Advance(1.6f);
                    float open = d.Angle, edgeOut = v.Body.Pos[d.Edge].X * side - edgeX0;
                    // a door on hinges: the edge swings out, the hinge line stays where it was
                    float hingeMoved = MathF.Abs(v.Body.Pos[d.PivotHigh].Y - pivotY0);
                    a = a == DoorAction.Opening ? DoorSystem.Toggle(v, d.Index) : a;
                    w.Advance(2.0f);
                    check(spec.Id + ": " + d.Name + " opens on its hinges and shuts again",
                        open > d.MaxAngle - 0.12f && open < d.MaxAngle + 0.15f && edgeOut > 0.3f && hingeMoved < 0.02f && d.Latched && MathF.Abs(d.Angle) < 0.04f && v.Body.BrokenBeamCount == 0 && v.Body.AllFinite,
                        "opened to " + f(open * 57.3, "0") + " deg (edge " + f(edgeOut * 100, "0") + " cm out, hinge moved " + f(hingeMoved * 1000, "0") + " mm), closed to " + f(d.Angle * 57.3, "0.0") + " deg, latched " + d.Latched);
                }

                // a wall right next to the car: the door opens until it hits it and no further
                {
                    Vehicle c = VehicleFactory.Build(spec);
                    World cw = Stage(c);
                    float hw = spec.Width * 0.5f;
                    BoxCollider wall = new BoxCollider(new Vec3(-hw - 0.4f - 0.25f, 1.2f, 0f), new Vec3(0.25f, 1.2f, 6f), 0f, "wall") { Friction = 0.5f };
                    cw.Colliders.Add(wall);
                    c.Controller.Parked = true;
                    cw.Advance(1f);
                    DoorInfo d = c.Doors[0];
                    DoorSystem.Toggle(c, 0);
                    cw.Advance(2f);
                    float minX = float.MaxValue;
                    foreach (int n in d.Nodes) minX = MathF.Min(minX, c.Body.Pos[n].X);
                    float face = -hw - 0.4f;
                    check(spec.Id + ": door stops at a wall beside the car", d.Angle < 0.6f && d.Angle > 0.08f && minX > face - 0.03f && c.Body.AllFinite,
                        "wall " + f(0.4, "0.00") + " m away: door stopped at " + f(d.Angle * 57.3, "0") + " deg, outermost door node " + f((face - minX) * 100, "0.0") + " cm into the wall face");
                }

                // after a hard side impact on the left, the struck door is jammed or torn, the far one still opens
                {
                    SideImpactScenario sc = new SideImpactScenario { TrolleyMass = 1400f, FaceYield = 1.0e4f, SpeedKmh = 55f };
                    Vehicle c = null;
                    ScenarioRun run = sc.Build(() => { c = VehicleFactory.Build(spec); return c.Body; }, 2000);
                    run.World.Forces.Add(c.Controller);
                    c.Controller.Parked = true;
                    run.World.Advance(1.4f);
                    DoorInfo struck = c.Doors[0], far = c.Doors[1];
                    float sev = DoorSystem.Assess(c.Body, struck);
                    // racked: the far door's opening has been bent out of line (rather than its own panel crushed)
                    bool farRacked = DoorSystem.Assess(c.Body, far) >= 1f && far.Latched;
                    DoorAction a = DoorSystem.Toggle(c, struck.Index), b = DoorSystem.Toggle(c, far.Index);
                    run.World.Advance(1.6f);
                    // what the handle does must follow the damage: jammed when bent beyond the limit, stiff when bent a little
                    bool consistent = sev >= 1f ? a == DoorAction.Jammed || struck.LatchBroken || a == DoorAction.Detached
                                    : sev > 0.4f ? a == DoorAction.Stiff : a == DoorAction.Opening;
                    // a pickup takes the trolley on its high frame and sill; every car body must be bent at the door
                    bool bent = spec.Id == "pickup" || sev > 0.4f || a == DoorAction.Detached || struck.LatchBroken;
                    check(spec.Id + ": side impact jams the struck door, the other one still works",
                        // the far side can be racked too (the whole cell bends): then the door must say it is stuck
                        // (a far door pushed in by the racked cell may even be jammed: then it says so, and it is not torn)
                        consistent && bent && !far.Detached && !far.LatchBroken &&
                        ((b == DoorAction.Opening || b == DoorAction.Stiff) && (far.Angle > 0.55f || c.Events.Contains("door.blocked:" + far.Index)) || b == DoorAction.Jammed && farRacked),
                        "struck door: " + a + " (damage " + f(sev, "0.00") + (struck.LatchBroken ? ", latch broken" : "") + (struck.HingeDamaged ? ", hinge damaged" : "") + "), far door: " + b + " to " + f(far.Angle * 57.3, "0") + " deg" + (c.Events.Contains("door.blocked:" + far.Index) ? " (reported blocked: the far side of the cell is racked)" : "") + (b == DoorAction.Jammed ? " (jammed shut: the far side of the cell is racked)" : ""));
                }
            }

            Console.WriteLine("== 12. Tuning ==");
            foreach (VehicleSpec stock in VehicleFactory.Specs)
            {
                TuningOptions o = TuningCatalog.For(stock);
                // every part at its last (most extreme) option, every value at its minimum, then at its maximum
                for (int pass = 0; pass < 2; pass++)
                {
                    TuningSetup t = new TuningSetup();
                    foreach (KeyValuePair<string, string[]> kv in o.Parts) t.Parts[kv.Key] = kv.Value[kv.Value.Length - 1];
                    foreach (KeyValuePair<string, TuningRange> kv in o.Ranges) t.Values[kv.Key] = pass == 0 ? kv.Value.Min : kv.Value.Max;
                    t.Values["paintR"] = 0.1f; t.Values["paintG"] = 0.8f; t.Values["paintB"] = 0.3f;
                    VehicleSpec s = TuningCatalog.Apply(stock, t);
                    Vehicle v = VehicleFactory.Build(s);
                    int node;
                    float ratio = v.Body.WorstStabilityRatio(1f / 2000f, out node);
                    World w = Stage(v);
                    v.Controller.Parked = true;
                    w.Advance(2f);
                    v.Controller.Parked = false;
                    Vec3 min, max; v.Body.Bounds(out min, out max);
                    bool settled = v.Body.AllFinite && v.Body.KineticEnergy < 5.0 && w.Energy.Plastic < 50 && v.Body.BrokenBeamCount == 0;
                    v.Controller.Input = new DriverInput { Throttle = 1f };
                    w.Advance(5f);
                    float drift = MathF.Abs(v.Body.CenterOfMass.X);
                    check(stock.Id + ": fully tuned (" + (pass == 0 ? "values at minimum" : "values at maximum") + ") stays sound",
                        ratio < 1f && settled && MathF.Abs(v.Body.TotalMass - s.Mass) < 1f && v.Controller.Speed > (pass == 0 ? 10f : 15f) && drift < 1.5f && w.Energy.Plastic < 200 && s.Color[1] == 0.8f,
                        "stability " + f(ratio, "0.00") + " (" + v.Body.NodeId[node] + "), " + f(v.Body.TotalMass, "0") + " kg, settled " + settled + ", ride " + f(min.Y, "0.00") + " m, " +
                        f(v.Controller.Speed * 3.6f, "0") + " km/h after 5 s, drift " + f(drift, "0.00") + " m, gears " + s.Gears.Length + ", drive " + (s.AllWheelDrive ? "AWD" : s.RearDrive ? "RWD" : "FWD"));
                }
            }

            // tuning really changes the car: engine, ride height, brakes
            {
                VehicleSpec stock = VehicleFactory.Find("sedan");
                Func<TuningSetup, float[]> measure = t =>
                {
                    VehicleSpec s = TuningCatalog.Apply(stock, t);
                    Vehicle v = VehicleFactory.Build(s);
                    World w = Stage(v);
                    v.Controller.Parked = true; w.Advance(1.5f); v.Controller.Parked = false;
                    float floor = v.Body.Pos[v.RefFront].Y;
                    v.Controller.Input = new DriverInput { Throttle = 1f };
                    float t100 = 99f;
                    for (int i = 0; i < 1200 && t100 > 50f; i++) { w.Advance(0.01f); if (v.Controller.Speed > 27.78f) t100 = (i + 1) * 0.01f; }
                    v.Controller.Input = new DriverInput { Brake = 1f };
                    Vec3 p0 = v.Body.CenterOfMass; float v0 = v.Controller.Speed;
                    while (v.Controller.Speed > 0.3f) w.Advance(0.01f);
                    float dist = (v.Body.CenterOfMass - p0).Length;
                    return new[] { t100, floor, v0 * v0 / (2f * dist) / 9.81f };
                };
                TuningSetup stockSetup = new TuningSetup();
                TuningSetup tuned = new TuningSetup();
                tuned.Parts["engine"] = "race"; tuned.Parts["turbo"] = "turbo"; tuned.Parts["suspension"] = "race"; tuned.Parts["brakes"] = "race"; tuned.Parts["tyres"] = "semislick";
                float[] a = measure(stockSetup), b = measure(tuned);
                check("tuning changes how the sedan performs", b[0] < a[0] * 0.85f && b[1] < a[1] - 0.03f && b[2] > a[2] * 1.05f,
                    "0-100 km/h " + f(a[0], "0.0") + " s -> " + f(b[0], "0.0") + " s, floor height " + f(a[1], "0.000") + " -> " + f(b[1], "0.000") + " m, braking " + f(a[2], "0.00") + " g -> " + f(b[2], "0.00") + " g");
            }
        }
    }
}
