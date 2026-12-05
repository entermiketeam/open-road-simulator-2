using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>The Japan region: the map itself, driving on the left, the multi-storey car park, the night drift lot, the JDM cars.</summary>
    public static class JapanChecks
    {
        static Vec3 Centre(Vehicle v) { return (v.Body.Pos[v.RefFront] + v.Body.Pos[v.RefRear]) * 0.5f; }
        static float Yaw(Vehicle v) { Vec3 f = v.Body.Pos[v.RefFront] - v.Body.Pos[v.RefRear]; return MathF.Atan2(f.X, f.Z); }

        static (World, Vehicle) Put(MapData map, string car, float x, float z, float yaw)
        {
            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(car));
            World w = WorldSetup.Create(map, 2000);
            WorldSetup.Place(v, map, x, z, yaw);
            w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
            v.Controller.Parked = true; w.Advance(1.5f); v.Controller.Parked = false;
            return (w, v);
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 19. Japan ==");
            Stopwatch sw = Stopwatch.StartNew();
            MapData jp = JapanMap.Get();
            double ms = sw.Elapsed.TotalMilliseconds;

            // ---- the map: a city grid, an expressway with a tunnel, the touge, and what stands along them ----
            {
                HashSet<string> types = new HashSet<string>();
                float km = 0f; int tunnel = 0;
                foreach (MapRoad r in jp.Roads) { types.Add(r.Type); km += (r.Pts.Length - 1) * 2f / 1000f; foreach (byte fl in r.Flags) if (fl == 2) tunnel++; }
                Dictionary<string, int> kinds = new Dictionary<string, int>();
                int decks = 0;
                foreach (MapProp p in jp.Props) { kinds.TryGetValue(p.Kind, out int n); kinds[p.Kind] = n + 1; if (p.Drivable) decks++; }
                int Count(string k) { return kinds.TryGetValue(k, out int n) ? n : 0; }
                bool ok = jp.Region == "jp" && jp.LeftHandTraffic && types.Contains("touge") && types.Contains("expressway") && tunnel * 2 > 50 &&
                          Count("traffic_light") >= 20 && Count("neon") >= 20 && Count("torii") >= 1 && decks >= 6 && jp.Props.Count > 2000;
                check("japan: city, expressway with tunnel, touge, signals, neon, shrine, car park", ok,
                    f(km, "0.0") + " km of road (" + string.Join(", ", types) + "), " + tunnel * 2 + " m in tunnel, " + Count("traffic_light") + " traffic lights, " +
                    Count("neon") + " neon signs, " + decks + " drivable decks/ramps, " + jp.Props.Count + " objects, built in " + f(ms, "0") + " ms");
            }

            // ---- every lane leads on, and traffic keeps to the left of the road ----
            {
                RoadGraph g = RoadGraph.Build(jp);
                int dead = 0, left = 0, right = 0;
                foreach (Lane l in g.Lanes)
                {
                    if (g.Next(l).Count == 0) dead++;
                    MapRoad road = jp.Roads[l.Road];
                    if (road.Pts.Length < 6 || l.Pts.Length < 6) continue;
                    // the lane's side of the road's centre line, looking the way the lane runs
                    Vec3 lp = l.Pts[l.Pts.Length / 2], d = l.Pts[l.Pts.Length / 2 + 1] - lp;
                    int best = 0; float bd = float.MaxValue;
                    for (int i = 0; i < road.Pts.Length; i++) { float dd = Geo.DistXZ(road.Pts[i], lp); if (dd < bd) { bd = dd; best = i; } }
                    Vec3 o = lp - road.Pts[best];
                    float side = o.X * d.Z - o.Z * d.X;     // > 0: to the right of the direction of travel
                    if (bd < 0.3f) continue;
                    if (side > 0f) right++; else left++;
                }
                check("japan: every lane leads on, and traffic keeps left", dead == 0 && g.Lanes.Count > 50 && left > 0 && right == 0,
                    g.Lanes.Count + " lanes, " + dead + " dead ends, " + left + " lanes on the left of their road, " + right + " on the right");
            }

            // ---- the JDM saloon stands at the spawn and drives off ----
            {
                (World w, Vehicle car) = Put(jp, "jdm_sedan", jp.Spawn.X, jp.Spawn.Z, jp.SpawnYaw);
                Vec3 p0 = Centre(car);
                car.Controller.Input = new DriverInput { Throttle = 0.6f };
                w.Advance(4f);
                float moved = (Centre(car) - p0).Length;
                check("japan: the Hayate GT-S stands on the street and drives off", car.Body.AllFinite && car.Body.BrokenBeamCount == 0 && moved > 12f && w.Energy.Plastic < 30,
                    "moved " + f(moved, "0") + " m in 4 s to " + f(car.Controller.Speed * 3.6f, "0") + " km/h, deformation " + f(w.Energy.Plastic, "0") + " J");
            }

            // ---- the multi-storey car park: up the west ramp onto the first deck ----
            {
                Vec3 c = JapanMap.GarageCentre;
                float floor = float.MaxValue;
                foreach (MapProp p in jp.Props) if (p.Kind == "deck") floor = MathF.Min(floor, p.Y + p.H);
                float ground = floor - 3f;
                (World w, Vehicle car) = Put(jp, "jdm_coupe", c.X - 17.5f, c.Z - 22f, 0f);
                float top = float.MinValue, t = 0f;
                while (t < 20f)
                {
                    Vec3 p = Centre(car);
                    Vec3 aim = new Vec3(c.X - 17.5f, p.Y, MathF.Min(p.Z + 6f, c.Z + 12f));
                    float target = p.Z > c.Z + 10f ? 0f : 4f;
                    car.Controller.Input = Driver.Pedals(car.Controller.Speed, target, Driver.SteerTo(car, aim, car.Controller.Speed), 0.4f);
                    w.Advance(0.05f); t += 0.05f;
                    top = MathF.Max(top, Centre(car).Y);
                    if (p.Z > c.Z + 10f && MathF.Abs(car.Controller.Speed) < 0.3f) break;
                }
                Vec3 end = Centre(car);
                bool up = end.Y > ground + 3.0f && end.Z > c.Z + 5f;
                check("japan: drive up the car-park ramp onto the first deck", up && car.Body.BrokenBeamCount < 5,
                    "ground floor " + f(ground, "0.0") + " m, the car ended " + f(end.Y - ground, "0.00") + " m above it at z " + f(end.Z - c.Z, "0.0") + " m from the middle, " + car.Body.BrokenBeamCount + " links broken");
            }

            // ---- the night drift lot: a handbrake turn on the open asphalt ----
            {
                MapData night = JapanMap.GetNight();
                (World w, Vehicle car) = Put(night, "jdm_coupe", night.Spawn.X, night.Spawn.Z, night.SpawnYaw);
                VehicleController ctl = car.Controller;
                float t = 0f;
                while (ctl.Speed < 12f && t < 8f) { ctl.Input = new DriverInput { Throttle = 0.8f }; w.Advance(0.05f); t += 0.05f; }
                float y0 = Yaw(car), turned = 0f, prev = y0, entry = ctl.Speed;
                for (float s = 0f; s < 2.5f; s += 0.05f)
                {
                    ctl.Input = new DriverInput { Throttle = s < 0.6f ? 0f : 0.5f, Steer = -1f };
                    ctl.Handbrake = s < 0.6f ? 1f : 0f;
                    w.Advance(0.05f);
                    float y = Yaw(car), dy = y - prev;
                    if (dy > MathF.PI) dy -= 2f * MathF.PI; else if (dy < -MathF.PI) dy += 2f * MathF.PI;
                    turned += dy; prev = y;
                }
                ctl.Handbrake = 0f;
                float deg = MathF.Abs(turned) * 180f / MathF.PI;
                check("japan night: a handbrake turn on the drift lot", night.Id == "japan_night" && night.Sky == "night" && deg > 90f && car.Body.AllFinite && car.Body.BrokenBeamCount == 0,
                    "reached " + f(entry * 3.6f, "0") + " km/h, then turned " + f(deg, "0") + "° in 2.5 s with the handbrake; " + car.Body.BrokenBeamCount + " links broken");
            }

            // ---- the drift lot connects to the road: from the start bay out of the gate and down the access road to the city ----
            {
                MapData night = JapanMap.GetNight();
                MapRoad access = night.Roads.Find(r => r.Id == "lot_access");
                // the road's points from the lot end to the city end
                List<Vec3> route = new List<Vec3>(access.Pts);
                if (Geo.DistXZ(route[0], JapanMap.LotCentre) > Geo.DistXZ(route[route.Count - 1], JapanMap.LotCentre)) route.Reverse();
                float lotStep = MathF.Abs(night.Terrain.Height(JapanMap.LotGate.X + 6f, JapanMap.LotGate.Z) - route[0].Y);
                // first a few points inside the lot towards the gate
                Vec3 inside = new Vec3(JapanMap.LotGate.X + 12f, route[0].Y, JapanMap.LotGate.Z);
                route.Insert(0, inside);
                (World w, Vehicle car) = Put(night, "jdm_coupe", night.Spawn.X, night.Spawn.Z, night.SpawnYaw);
                int cur = 0; float t = 0f, sink = 0f, worstClimb = 0f; Vec3 last = Centre(car);
                while (cur < route.Count - 1 && t < 60f)
                {
                    Vec3 c = Centre(car);
                    while (cur + 1 < route.Count && Geo.DistXZ(route[cur], c) < 4f) cur++;
                    Vec3 aim = route[Math.Min(route.Count - 1, cur + 1)]; aim.Y = c.Y;
                    car.Controller.Input = Driver.Pedals(car.Controller.Speed, 7f, Driver.SteerTo(car, aim, car.Controller.Speed), 0.4f);
                    w.Advance(0.05f); t += 0.05f;
                    for (int i = 0; i < car.Body.NodeCount; i += 3) sink = MathF.Max(sink, night.Terrain.Height(car.Body.Pos[i].X, car.Body.Pos[i].Z) - car.Body.Pos[i].Y);
                }
                Vec3 end = Centre(car);
                bool arrived = Geo.DistXZ(end, route[route.Count - 1]) < 8f;
                check("japan night: from the start bay out of the lot gate and down the road to the city", arrived && car.Body.BrokenBeamCount == 0 && w.Energy.Plastic < 50f && lotStep < 0.25f,
                    (arrived ? "reached the city junction" : "stopped " + f(Geo.DistXZ(end, route[route.Count - 1]), "0") + " m short") + " in " + f(t, "0") + " s over " + route.Count + " route points; " +
                    "lot to road step at the gate " + f(lotStep * 100, "0") + " cm; deformation " + f(w.Energy.Plastic, "0") + " J, links broken " + car.Body.BrokenBeamCount);
            }

            // ---- the JDM cars: each its own engine, drivetrain and gearbox; the saloon has a rear bench and rear doors ----
            {
                VehicleSpec s = VehicleFactory.Find("jdm_sedan"), c = VehicleFactory.Find("jdm_coupe"), wg = VehicleFactory.Find("jdm_wagon");
                bool distinct = s.EngineLayout != c.EngineLayout && c.EngineLayout != wg.EngineLayout && s.RearDrive && !s.AllWheelDrive && wg.AllWheelDrive &&
                                (s.FrontAxleZ - s.RearAxleZ) != (c.FrontAxleZ - c.RearAxleZ) && s.PeakTorque != wg.PeakTorque;
                Vehicle sedan = VehicleFactory.Build(s);
                int rearDoors = 0; foreach (DoorInfo d in sedan.Doors) if (!d.Front) rearDoors++;
                bool bench = sedan.Visual != null && sedan.Visual.Anchors.Length >= 8;
                Vehicle coupe = VehicleFactory.Build(c);
                bool coupeNoBack = coupe.Doors.Count == 2;
                check("japan: three JDM cars, each its own; the saloon has rear doors and a rear bench", distinct && rearDoors == 2 && bench && coupeNoBack,
                    s.Title + " " + s.EngineLayout + " " + (s.RearDrive ? "RWD" : "FWD") + ", " + c.Title + " " + c.EngineLayout + ", " + wg.Title + " " + wg.EngineLayout + (wg.AllWheelDrive ? " AWD" : "") +
                    "; saloon: " + rearDoors + " rear doors, rear-seat eye points " + (bench ? "present" : "missing") + "; coupe: " + coupe.Doors.Count + " doors");
            }

            // ---- traffic in Japan is Japanese ----
            {
                int jdm = 0;
                for (int i = 0; i < 8; i++) if (WorldSetup.TrafficSpec(i, "jp").Id.StartsWith("jdm_")) jdm++;
                check("japan: traffic is mostly Japanese cars", jdm >= 5, jdm + " of the first 8 traffic cars are JDM models");
            }
        }
    }
}
