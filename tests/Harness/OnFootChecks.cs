using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>Getting out of a car, walking, getting into another; the player's livery and number.</summary>
    public static class OnFootChecks
    {
        static Vec3 Centre(Vehicle v) { return (v.Body.Pos[v.RefFront] + v.Body.Pos[v.RefRear]) * 0.5f; }

        static Walker Walk(World w, List<Vehicle> cars, Walker k, float fwd, bool run, float seconds, Action each = null)
        {
            k.MoveF = fwd; k.Run = run;
            for (float t = 0f; t < seconds; t += 1f / 60f) { w.Advance(1f / 60f); k.Step(w, cars, 1f / 60f); each?.Invoke(); }
            k.MoveF = 0f;
            return k;
        }

        /// <summary>Is any part of the walker's body inside a static collider (the ground under the feet aside)?</summary>
        static bool Embedded(World w, Walker k)
        {
            foreach (StaticCollider c in w.Colliders)
                for (float h = 0.5f; h < Walker.Height; h += 0.5f)
                    for (int i = 0; i < 8; i++)
                    {
                        Vec3 p = k.Pos + new Vec3(MathF.Sin(i * 0.785f) * 0.2f, h, MathF.Cos(i * 0.785f) * 0.2f);
                        Vec3 n; float d;
                        if (c.Penetration(p, out n, out d) && d > 0.04f) return true;
                    }
            return false;
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 16. On foot ==");
            MapData island = IslandMap.Get();

            // 1. out of a car on the main street: beside the driver's door, on the road surface, facing away from the car
            {
                World w = WorldSetup.Create(island, 2000);
                Vehicle car = VehicleFactory.Build(VehicleFactory.Find("sedan"));
                WorldSetup.Place(car, island, island.Spawn.X, island.Spawn.Z, island.SpawnYaw);
                w.Bodies.Add(car.Body); w.Forces.Add(car.Controller);
                car.Controller.Parked = true; w.Advance(1f);
                List<Vehicle> cars = new List<Vehicle> { car };
                Vec3 feet; float yaw;
                bool found = Walker.FindExit(w, cars, car, out feet, out yaw);
                float ground = island.Terrain.Height(feet.X, feet.Z);
                Vec3 o, fw, up, rt; car.Frame(out o, out fw, out up, out rt);
                float side = Vec3.Dot(feet - o, rt), along = Vec3.Dot(feet - o, fw);
                Walker k = new Walker { Pos = feet, Yaw = yaw, LastSafe = feet };
                bool clear = !Walker.InsideCar(cars, feet, null) && !Embedded(w, k);
                check("on foot: getting out puts the driver beside the door, on the ground, not inside anything", found && clear && MathF.Abs(feet.Y - ground) < 0.12f && side < -0.8f && MathF.Abs(along) < 1.2f,
                    (found ? "out " + f(-side, "0.00") + " m left of the car's centre line, " + f(along, "0.00") + " m along it, feet " + f(feet.Y - ground, "0.00") + " m above the road" : "no exit found") + (clear ? "" : ", INSIDE something"));

                // 2. walk, run, turn: moves at walking and running pace and stays on the surface
                Vec3 p0 = k.Pos;
                Walk(w, cars, k, 1f, false, 2f);
                float walked = Geo.DistXZ(k.Pos, p0);
                Vec3 p1 = k.Pos;
                k.Yaw += MathF.PI / 2f;
                Walk(w, cars, k, 1f, true, 2f);
                float ran = Geo.DistXZ(k.Pos, p1);
                float off = k.Pos.Y - island.Terrain.Height(k.Pos.X, k.Pos.Z);
                check("on foot: walks and runs on the street, stays on the surface", walked > 2.6f && walked < 3.8f && ran > 7f && ran < 12f && MathF.Abs(off) < 0.25f && k.Grounded && k.Rescues == 0,
                    "walked " + f(walked, "0.0") + " m in 2 s, ran " + f(ran, "0.0") + " m in 2 s after turning, feet " + f(off, "0.00") + " m above the ground, " + (k.Grounded ? "standing" : "IN THE AIR"));

                // 3. into a house wall: stopped by it, never inside it
                BoxCollider house = null; float best = float.MaxValue;
                foreach (StaticCollider c in w.Colliders)
                    if (c is BoxCollider b && b.Half.X > 2f && b.Half.Z > 2f && b.Half.Y > 2f && b.AxisY.Y > 0.99f)
                    {
                        float d = Geo.DistXZ(b.Center, k.Pos);
                        if (d < best) { best = d; house = b; }
                    }
                if (house != null)
                {
                    Vec3 start = house.Center - house.AxisZ * (house.Half.Z + 3f);
                    float gy = island.Terrain.Height(start.X, start.Z);
                    Walker hk = new Walker { Pos = new Vec3(start.X, gy + 0.05f, start.Z), Yaw = MathF.Atan2(house.AxisZ.X, house.AxisZ.Z) };
                    hk.LastSafe = hk.Pos;
                    bool everInside = false;
                    Walk(w, cars, hk, 1f, true, 3f, () => { Vec3 n; float d; if (house.Penetration(hk.Pos + new Vec3(0f, 1f, 0f), out n, out d)) everInside = true; });
                    float toFace = Vec3.Dot(hk.Pos - house.Center, -house.AxisZ) - house.Half.Z;
                    check("on foot: a house wall stops the walker", !everInside && toFace > 0.15f && toFace < 0.6f,
                        "stopped " + f(toFace, "0.00") + " m from the wall after running at it for 3 s" + (everInside ? ", WENT INSIDE" : ""));
                }
                else check("on foot: a house wall stops the walker", false, "no house found");

                // 4. back into the car: within reach of it, and not of a car far away
                Walker near = new Walker { Pos = o + rt * -1.6f };
                near.Pos = new Vec3(near.Pos.X, island.Terrain.Height(near.Pos.X, near.Pos.Z), near.Pos.Z);
                float dist;
                Vehicle pick = near.Nearest(cars, out dist);
                Walker far = new Walker { Pos = o + rt * -6f };
                float d2;
                check("on foot: a car within reach can be entered, one further away cannot", pick == car && far.Nearest(cars, out d2) == null,
                    "next to the door: " + (pick == car ? "the sedan, " + f(dist, "0.00") + " m from its side" : "nothing") + "; 6 m away: " + (far.Nearest(cars, out d2) == null ? "nothing" : "a car"));
            }

            // 5. a car parked against a wall on the driver's side: the driver climbs out the other side
            {
                World w = WorldSetup.Create(island, 2000);
                Vehicle car = VehicleFactory.Build(VehicleFactory.Find("hatchback"));
                WorldSetup.Place(car, island, island.Spawn.X, island.Spawn.Z, island.SpawnYaw);
                w.Bodies.Add(car.Body); w.Forces.Add(car.Controller);
                car.Controller.Parked = true; w.Advance(0.5f);
                Vec3 o, fw, up, rt; car.Frame(out o, out fw, out up, out rt);
                Walker.Shape sh = Walker.ShapeOf(car);
                Vec3 wallAt = o + rt * (sh.Min.X - 0.3f) + new Vec3(0f, 1.2f, 0f);
                w.Colliders.Add(new BoxCollider(wallAt, new Vec3(0.25f, 1.6f, 4f), MathF.Atan2(fw.X, fw.Z), "test wall"));
                w.InvalidateColliders();
                List<Vehicle> cars = new List<Vehicle> { car };
                Vec3 feet; float yaw;
                bool found = Walker.FindExit(w, cars, car, out feet, out yaw);
                float side = Vec3.Dot(feet - o, rt);
                Walker k = new Walker { Pos = feet };
                check("on foot: with a wall at the driver's door the driver gets out on the other side", found && side > 0.8f && !Embedded(w, k) && !Walker.InsideCar(cars, feet, null),
                    found ? "out " + f(side, "0.00") + " m to the right of the centre line" : "no exit found");
            }

            // 6. a car drives into the walker: knocked over and thrown clear, never left inside the car
            {
                World w = WorldSetup.Create(island, 2000);
                Vehicle car = VehicleFactory.Build(VehicleFactory.Find("sedan"));
                WorldSetup.Place(car, island, island.Spawn.X, island.Spawn.Z, island.SpawnYaw);
                w.Bodies.Add(car.Body); w.Forces.Add(car.Controller);
                car.Controller.Parked = true; w.Advance(1f); car.Controller.Parked = false;
                List<Vehicle> cars = new List<Vehicle> { car };
                Vec3 o, fw, up, rt; car.Frame(out o, out fw, out up, out rt);
                Vec3 at = o + fw * 16f;
                Walker k = new Walker { Pos = new Vec3(at.X, island.Terrain.Height(at.X, at.Z) + 0.02f, at.Z) };
                k.LastSafe = k.Pos;
                car.Controller.Input = new DriverInput { Throttle = 1f };
                bool inside = false; float peak = 0f;
                for (float t = 0f; t < 4f; t += 1f / 60f)
                {
                    w.Advance(1f / 60f); k.Step(w, cars, 1f / 60f);
                    if (k.Hits > 0) car.Controller.Input = new DriverInput { Brake = 1f };
                    if (k.Hits > 0 && t > 0.1f && Walker.InsideCar(cars, k.Pos + new Vec3(0f, 0.3f, 0f), null) && k.Knocked < 2.2f) inside = true;
                    peak = MathF.Max(peak, Vec3.Dot(car.Body.Vel[car.RefFront], fw));
                }
                check("on foot: a car that drives into the walker knocks them over", k.Hits == 1 && !inside && k.Pos.IsFinite && k.Rescues == 0,
                    "car at " + f(peak * 3.6f, "0") + " km/h, hit " + k.Hits + " time(s), " + (inside ? "LEFT INSIDE THE CAR" : "thrown clear"));
            }

            // 7. on the banking of a speedway and on pit road: walks up and down the 21 degree slope without sliding through it
            {
                MapData map = OvalTrack.Get("speedway");
                World w = WorldSetup.Create(map, 2000);
                TrackInfo tr = map.Track;
                Vec3 tan, right;
                float s = tr.Length * 0.25f;                       // the middle of a turn
                Vec3 p = tr.At(s, 0f, out tan, out right);
                Walker k = new Walker { Pos = p + new Vec3(0f, 0.5f, 0f), Yaw = MathF.Atan2(right.X, right.Z) };
                k.LastSafe = k.Pos;
                List<Vehicle> none = new List<Vehicle>();
                Walk(w, none, k, 0f, false, 0.6f);
                float y0 = k.Pos.Y;
                Walk(w, none, k, 1f, false, 3f);
                float climbed = k.Pos.Y - y0, off = k.Pos.Y - map.Terrain.Height(k.Pos.X, k.Pos.Z);
                k.Yaw += MathF.PI;
                Walk(w, none, k, 1f, true, 2f);
                float off2 = k.Pos.Y - map.Terrain.Height(k.Pos.X, k.Pos.Z);
                check("on foot: walks up and down the banking of a speedway turn", MathF.Abs(climbed) > 0.6f && MathF.Abs(off) < 0.2f && MathF.Abs(off2) < 0.25f && k.Rescues == 0,
                    "height changed " + f(climbed, "0.00") + " m walking 3 s across the banking, feet " + f(off, "0.00") + " / " + f(off2, "0.00") + " m from the surface");
            }

            // 8. never under the map: getting out at 40 places round the island, on hills, in town and in the tunnel
            {
                World w = WorldSetup.Create(island, 2000);
                RoadGraph g = RoadGraph.Build(island);
                int ok = 0, total = 0; string bad = "";
                Vehicle car = VehicleFactory.Build(VehicleFactory.Find("coupe"));
                w.Bodies.Add(car.Body);
                List<Vehicle> cars = new List<Vehicle> { car };
                for (int i = 0; i < g.Lanes.Count && total < 40; i += Math.Max(1, g.Lanes.Count / 40))
                {
                    Lane lane = g.Lanes[i];
                    if (lane.Pts.Length < 4) continue;
                    Vec3 a = lane.Pts[lane.Pts.Length / 2], b = lane.Pts[lane.Pts.Length / 2 + 1];
                    Vec3 dir = new Vec3(b.X - a.X, 0f, b.Z - a.Z).Normalized;
                    Vec3 org, r, u, fw2;
                    TrafficSystem.PoseOn(island, a.X, a.Z, dir, out org, out r, out u, out fw2);
                    car.Reset(org, r, u, fw2);
                    total++;
                    Vec3 feet; float yaw;
                    if (!Walker.FindExit(w, cars, car, out feet, out yaw)) { bad += " lane " + i + ": no exit;"; continue; }
                    Walker k = new Walker { Pos = feet, LastSafe = feet };
                    for (int s = 0; s < 60; s++) k.Step(w, cars, 1f / 60f);
                    float under = k.Pos.Y - island.Terrain.Height(k.Pos.X, k.Pos.Z);
                    if (under > -0.1f && k.Rescues == 0 && !Embedded(w, k) && k.Grounded) ok++; else bad += " lane " + i + ": " + f(under, "0.00") + " m;";
                }
                check("on foot: getting out anywhere on the island leaves the driver standing on the ground", ok == total && total >= 30,
                    ok + " of " + total + " places" + (bad.Length > 0 ? ":" + bad : ""));
            }

            // 9b. a wrecker borrowed from the race: off duty while the player drives it, back on duty and home after they get out
            {
                MapData map = OvalTrack.Get("bowl");
                World w = WorldSetup.Create(map, 2000);
                RaceDirector race = new RaceDirector(map, 4) { MaxAwake = 14 };
                w.Forces.Add(race);
                Team[] teams = Team.Field(4);
                for (int i = 0; i < 4; i++)
                {
                    Vehicle v = VehicleFactory.Build(VehicleFactory.Find("stock_1998"));
                    w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                    race.Add(v, i == 0, i == 0 ? null : teams[i], i);
                }
                List<Vehicle> trucks = new List<Vehicle>();
                for (int k = 0; k < 2; k++) { Vehicle t = VehicleFactory.Build(VehicleFactory.Find("tow_truck")); w.Bodies.Add(t.Body); w.Forces.Add(t.Controller); race.AddTruck(t); trucks.Add(t); }
                w.Advance(2f);
                Vehicle truck = trucks[0];
                TowTruck tt = race.TruckOf(truck);
                Vec3 home = Centre(truck);
                bool took = race.TakeTruck(truck);
                bool live = !truck.Body.Frozen && tt.PlayerDriven;
                truck.Controller.Parked = false; truck.Controller.Input = new DriverInput { Throttle = 0.6f };
                w.Advance(3f);
                truck.Controller.Input = new DriverInput { Brake = 1f };
                w.Advance(2f);
                float drove = Geo.DistXZ(Centre(truck), home);
                race.ReturnTruck(truck);
                bool onDuty = !tt.PlayerDriven && tt.Returning && truck.Body.Frozen;
                float t0 = 0f;
                while (tt.Returning && t0 < 90f) { w.Advance(0.5f); t0 += 0.5f; }
                float fromHome = Geo.DistXZ(Centre(truck), home);
                check("on foot: a tow truck can be borrowed during a race and goes back on duty afterwards", took && live && drove > 4f && onDuty && !tt.Returning && fromHome < 3f && truck.Body.AllFinite,
                    (took ? "taken" : "NOT taken") + ", drove " + f(drove, "0.0") + " m, " + (onDuty ? "back on duty" : "NOT on duty") + ", home again after " + f(t0, "0") + " s (" + f(fromHome, "0.0") + " m from its spot)");
            }

            // 9. the player's identity: names cleaned, number and scheme checked, painted on a racing car; no team in the field takes the player's number
            {
                Dictionary<string, object> d = new Dictionary<string, object>
                {
                    { "team", "My <b>Team</b> Racing\u0007 With A Very Long Name Indeed" }, { "name", "Lightning" }, { "num", 20.0 }, { "design", "twenty" },
                    { "sp1", "ONYX" }, { "sp2", "NOT A SPONSOR" }, { "c1", new List<object> { 0.1, 0.2, 2.0 } }, { "c2", new List<object> { 1.0, 0.8 } },
                };
                Livery l = Livery.Parse(d);
                Dictionary<string, object> d2 = new Dictionary<string, object> { { "num", 7.0 }, { "design", "twenty" } };
                Livery l2 = Livery.Parse(d2);
                VehicleSpec spec = VehicleFactory.Find("stock_modern").Clone();
                l.ApplyTo(spec);
                Vehicle v = VehicleFactory.Build(spec);
                Team[] field = Team.Field(50, 20);
                bool clash = false; HashSet<int> nums = new HashSet<int>();
                foreach (Team t in field) { if (t.Number == 20 || !nums.Add(t.Number)) clash = true; if (t.Design == null || t.Sponsor2 == null) clash = true; }
                Team[] field7 = Team.Field(50, 7);
                bool clash7 = false; foreach (Team t in field7) if (t.Number == 7) clash7 = true;
                bool ok = l.Team.Length <= 24 && !l.Team.Contains("<") && l.Number == 20 && l.Design == Livery.Twenty && l.Sponsor == "ONYX" && l.Sponsor2 == "MAXGRIP"
                    && l.Color[2] == 1f && l.Color2[0] == new Livery().Color2[0] && l2.Number == 7 && l2.Design == "classic"
                    && v.Spec.Number == 20 && v.Spec.TeamName == l.Team && v.Spec.Design == Livery.Twenty && !clash && !clash7;
                check("livery: the player's team, number 20 and the #20 scheme are checked and painted; the field gives way on the number", ok,
                    "team \"" + l.Team + "\", #" + l.Number + " " + l.Design + ", sponsors " + l.Sponsor + " / " + l.Sponsor2 + "; #7 asking for the #20 scheme gets \"" + l2.Design + "\"; " +
                    "50-car field " + (clash ? "CLASHES with" : "keeps clear of") + " #20, " + (clash7 ? "clashes with" : "keeps clear of") + " #7");
            }
        }
    }
}
