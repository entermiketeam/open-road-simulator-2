using System;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>Door mirrors are parts of their own: on the door, with the door, and off only when something tears them off.</summary>
    public static class MirrorChecks
    {
        static World Stage(Vehicle v)
        {
            World w = new World();
            w.Bodies.Add(v.Body);
            w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.9f });
            w.Forces.Add(v.Controller);
            v.Controller.Parked = true;
            w.Advance(1.5f);
            v.Controller.Parked = false;
            return w;
        }

        static int Broken(Vehicle v, int side) { int n = 0; foreach (int i in v.MirrorMounts[side]) if (v.Body.Beams[i].Broken) n++; return n; }
        static int First(Vehicle v, int side) { SoftBody b = v.Body; for (int i = 0; i < b.NodeCount; i++) if (b.NodePart[i] == v.MirrorPart[side]) return i; return -1; }
        static Vec3 Centre(Vehicle v) { return (v.Body.Pos[v.RefFront] + v.Body.Pos[v.RefRear]) * 0.5f; }
        /// <summary>A node's place in the car's own frame (so the car settling on its tyres does not count).</summary>
        static Vec3 Local(Vehicle v, int node) { Vec3 o, fw, up, r; v.Frame(out o, out fw, out up, out r); Vec3 d = v.Body.Pos[node] - o; return new Vec3(Vec3.Dot(d, r), Vec3.Dot(d, up), Vec3.Dot(d, fw)); }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 20. Door mirrors ==");
            // every car with a cabin has two, each on its own part with its mounts
            {
                int cars = 0, ok = 0; string missing = "";
                foreach (VehicleSpec s in VehicleFactory.Specs)
                {
                    cars++;
                    Vehicle v = VehicleFactory.Build(s);
                    if (v.MirrorPart[0] >= 0 && v.MirrorPart[1] >= 0 && v.MirrorMounts[0].Count >= 4 && v.MirrorMounts[1].Count >= 4) ok++;
                    else missing += " " + s.Id;
                }
                check("mirrors: every car has two mirrors on their own mounts", ok == cars, ok + " of " + cars + " cars" + (missing != "" ? "; missing:" + missing : ""));
            }

            foreach (string id in new[] { "sedan", "jdm_coupe", "stock_modern" })
            {
                // ---- hard driving: full throttle, then an emergency stop - the mirrors stay where they are on the door ----
                {
                    Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
                    World w = Stage(v);
                    DoorInfo door = v.Doors.Find(d => d.Front && !d.Left);
                    int foot = First(v, 1), anchor = door != null ? door.Nodes[6] : v.Body.Beams[v.MirrorMounts[1][0]].B;
                    float d0 = (v.Body.Pos[foot] - v.Body.Pos[anchor]).Length, worst = 0f;
                    v.Controller.Input = new DriverInput { Throttle = 1f };
                    for (float t = 0f; t < 7f; t += 0.05f) { w.Advance(0.05f); worst = MathF.Max(worst, MathF.Abs((v.Body.Pos[foot] - v.Body.Pos[anchor]).Length - d0)); }
                    float top = v.Controller.Speed;
                    v.Controller.Input = new DriverInput { Brake = 1f };
                    for (float t = 0f; t < 5f; t += 0.05f) { w.Advance(0.05f); worst = MathF.Max(worst, MathF.Abs((v.Body.Pos[foot] - v.Body.Pos[anchor]).Length - d0)); }
                    check("mirrors: " + id + " - they stay put through hard acceleration and an emergency stop", Broken(v, 0) == 0 && Broken(v, 1) == 0 && worst < 0.01f,
                        "to " + f(top * 3.6f, "0") + " km/h and back to a stop: mounts broken " + Broken(v, 0) + "/" + Broken(v, 1) + ", the mirror's foot moved " + f(worst * 1000, "0.0") + " mm against the door");
                }
                // ---- the door opens: the mirror swings with it ----
                {
                    Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
                    World w = Stage(v);
                    v.Controller.Parked = true;
                    DoorInfo door = v.Doors.Find(d => d.Front && !d.Left);
                    if (door == null)
                    {
                        check("mirrors: " + id + " - no opening door; the mirror sits on the pillar", Broken(v, 1) == 0, "welded doors: mirror bolted to the body");
                    }
                    else
                    {
                        int outer = First(v, 1) + 2;
                        // where it is mounted: the middle of the four door-shell nodes it is screwed to
                        int[] mount = { door.Nodes[6], door.Nodes[3], door.Nodes[7], door.Nodes[4] };
                        Func<Vec3> mid = () => (v.Body.Pos[mount[0]] + v.Body.Pos[mount[1]] + v.Body.Pos[mount[2]] + v.Body.Pos[mount[3]]) * 0.25f;
                        Vec3 o0 = Local(v, outer);
                        float d0 = (v.Body.Pos[outer] - mid()).Length;
                        DoorSystem.Toggle(v, door.Index);
                        w.Advance(1.6f);
                        float moved = (Local(v, outer) - o0).Length, d1 = (v.Body.Pos[outer] - mid()).Length, openAngle = door.Angle;
                        DoorSystem.Toggle(v, door.Index);
                        w.Advance(2f);
                        // shut again: still exactly where it sits on the door
                        float back = MathF.Abs((v.Body.Pos[outer] - mid()).Length - d0);
                        if (Environment.GetEnvironmentVariable("CS_MIRROR_DEBUG") != null)
                        {
                            double dp = v.Body.Parts[door.Part].PlasticWork; int db = 0;
                            for (int i = 0; i < v.Body.BeamCount; i++) if (v.Body.Beams[i].Part == door.Part && v.Body.Beams[i].PlasticStrain > 0.002f) db++;
                            float n67 = (v.Body.Pos[door.Nodes[6]] - v.Body.Pos[door.Nodes[7]]).Length - (v.Body.Pos0[door.Nodes[6]] - v.Body.Pos0[door.Nodes[7]]).Length;
                            Console.WriteLine("    " + id + " door after the slam: plastic " + f(dp, "0.0") + " J in " + db + " beams; node 6-7 distance changed " + f(n67 * 1000, "0.0") + " mm");
                        }
                        check("mirrors: " + id + " - the mirror swings open with its door and back", moved > 0.15f && MathF.Abs(d1 - d0) < 0.005f && back < 0.01f && Broken(v, 1) == 0 && door.Latched,
                            "door opened to " + f(openAngle * 57.3f, "0") + "° then shut: the mirror's tip moved " + f(moved * 100, "0") + " cm with it (kept its place on the door to " + f(MathF.Abs(d1 - d0) * 1000, "0.0") + " mm), shut again it is " + f(back * 1000, "0.0") + " mm from its place on the door; door now " + f(door.Angle * 57.3f, "0.0") + " deg, latched " + door.Latched + ", mirror mounts broken " + Broken(v, 1));
                    }
                }
            }

            // ---- a post clips the right mirror at 30 km/h: that mirror is torn off and falls; nothing else is hurt ----
            foreach (string id in new[] { "sedan", "jdm_coupe" })
            {
                Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
                World w = Stage(v);
                Walker.Shape s = Walker.ShapeOf(v);
                float hw = v.Spec.Width * 0.5f;
                Vec3 c0 = Centre(v);
                // just outside the body's widest point, inside the mirror's reach
                w.Colliders.Add(new CylinderCollider(new Vec3(c0.X + hw + 0.08f, 0f, c0.Z + 14f), 0.035f, 1.6f, "post"));
                int broken0 = v.Body.BrokenBeamCount;
                for (float t = 0f; t < 4f; t += 0.02f)
                {
                    Vec3 c = Centre(v);
                    v.Controller.Input = Driver.Pedals(v.Controller.Speed, 8.3f, Driver.SteerTo(v, new Vec3(c0.X, c.Y, c.Z + 12f), v.Controller.Speed), 0.6f);
                    w.Advance(0.02f);
                }
                v.Controller.Input = new DriverInput { Brake = 1f };
                w.Advance(3f);
                int r = First(v, 1);
                float lowest = float.MaxValue; for (int k = 0; k < 4; k++) lowest = MathF.Min(lowest, v.Body.Pos[r + k].Y);
                bool doorsShut = v.Doors.TrueForAll(d => d.Latched);
                int otherBroken = v.Body.BrokenBeamCount - broken0 - Broken(v, 1);
                check("mirrors: " + id + " - a post tears off the mirror it hits; it falls to the road, the rest is unharmed",
                    Broken(v, 1) == v.MirrorMounts[1].Count && Broken(v, 0) == 0 && lowest < 0.15f && doorsShut && otherBroken <= 2 && v.Body.AllFinite,
                    "right mirror mounts broken " + Broken(v, 1) + "/" + v.MirrorMounts[1].Count + ", left " + Broken(v, 0) + "/" + v.MirrorMounts[0].Count +
                    "; the loose mirror lies " + f(lowest * 100, "0") + " cm above the road; doors latched " + doorsShut + "; other links broken " + otherBroken);
            }
        }
    }
}
