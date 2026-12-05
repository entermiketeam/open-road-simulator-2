using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>The island with its traffic and the oval races, run without a renderer.</summary>
    public static class GameplayChecks
    {
        static Vec3 Centre(Vehicle v) { return (v.Body.Pos[v.RefFront] + v.Body.Pos[v.RefRear]) * 0.5f; }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 13. Island map ==");
            Stopwatch sw = Stopwatch.StartNew();
            MapData island = IslandMap.Get();
            double buildMs = sw.Elapsed.TotalMilliseconds;
            int bridge = 0, tunnel = 0, houses = 0, solid = 0; float worstGrade = 0f, roadLen = 0f;
            HashSet<string> types = new HashSet<string>();
            foreach (MapRoad r in island.Roads)
            {
                types.Add(r.Type); roadLen += (r.Pts.Length - 1) * 2f;
                foreach (byte fl in r.Flags) { if (fl == 1) bridge++; else if (fl == 2) tunnel++; }
                if (r.Traffic) for (int i = 1; i < r.Pts.Length; i++) worstGrade = MathF.Max(worstGrade, MathF.Abs(r.Pts[i].Y - r.Pts[i - 1].Y) / 2f);
            }
            foreach (MapProp p in island.Props) { if (p.Kind == "house") houses++; if (p.Solid) solid++; }
            check("island: roads, town, bridge and tunnel", types.Count >= 4 && bridge * 2 > 40 && tunnel * 2 > 40 && houses > 80 && worstGrade < 0.14f && island.WaterLevel == 0f,
                f(roadLen / 1000, "0.0") + " km of road in " + island.Roads.Count + " sections (" + string.Join(", ", types) + "), " + bridge * 2 + " m on bridges, " + tunnel * 2 + " m in tunnel, steepest traffic road " +
                f(worstGrade * 100, "0") + " %, " + houses + " houses, " + solid + " solid objects, built in " + f(buildMs, "0") + " ms");
            RoadGraph graph = RoadGraph.Build(island);
            bool connected = true;
            foreach (Lane l in graph.Lanes) if (graph.Next(l).Count == 0) connected = false;
            check("island: every lane leads on to another", connected && graph.Lanes.Count >= 30, graph.Lanes.Count + " lanes");

            // the player's car stands on the main street and can drive off
            {
                Vehicle car = VehicleFactory.Build(VehicleFactory.Find("sedan"));
                World w = WorldSetup.Create(island, 2000);
                WorldSetup.Place(car, island, island.Spawn.X, island.Spawn.Z, island.SpawnYaw);
                w.Bodies.Add(car.Body); w.Forces.Add(car.Controller);
                car.Controller.Parked = true; w.Advance(1.5f); car.Controller.Parked = false;
                Vec3 p0 = Centre(car);
                car.Controller.Input = new DriverInput { Throttle = 0.7f };
                w.Advance(4f);
                check("island: a car stands on the street and drives off", car.Body.AllFinite && w.Energy.Plastic < 30 && car.Body.BrokenBeamCount == 0 && (Centre(car) - p0).Length > 15f && car.Controller.SurfaceGrip > 0.85f,
                    "moved " + f((Centre(car) - p0).Length, "0") + " m in 4 s to " + f(car.Controller.Speed * 3.6f, "0") + " km/h, surface grip " + f(car.Controller.SurfaceGrip, "0.00") + ", deformation " + f(w.Energy.Plastic, "0") + " J");
            }
            // every lane of every road, driven end to end: the car never sinks into the surface it drives on
            {
                RoadGraph g = RoadGraph.Build(island);
                int ok = 0, total = 0; float deepest = 0f; string worst = "";
                foreach (Lane lane in g.Lanes)
                {
                    total++;
                    World w = WorldSetup.Create(island, 2000);
                    Vehicle v = VehicleFactory.Build(VehicleFactory.Find("hatchback"));
                    w.Bodies.Add(v.Body); w.Forces.Add(v.Controller); v.Controller.AutoReverse = false;
                    Vec3 d0 = lane.Pts[1] - lane.Pts[0];
                    WorldSetup.Place(v, island, lane.Pts[0].X, lane.Pts[0].Z, MathF.Atan2(d0.X, d0.Z));
                    int cur = 0; float t = 0f, sink = 0f, off = 0f;
                    int end = Math.Min(lane.Pts.Length - 3, 260); // the first ~500 m of the long mountain lanes is plenty
                    while (cur < end && t < 90f)
                    {
                        SoftBody b = v.Body; Vec3 c = Centre(v);
                        while (cur + 1 < lane.Pts.Length && Geo.DistXZ(lane.Pts[cur + 1], c) <= Geo.DistXZ(lane.Pts[cur], c) + 0.05f) cur++;
                        // slow for the bends ahead, like a careful driver
                        float target = MathF.Min(12f, lane.Limit);
                        for (int k = cur; k + 2 < Math.Min(lane.Pts.Length, cur + 15); k++)
                        {
                            Vec3 a1 = lane.Pts[k + 1] - lane.Pts[k], a2 = lane.Pts[k + 2] - lane.Pts[k + 1];
                            float cr = MathF.Abs(a1.X * a2.Z - a1.Z * a2.X) / MathF.Max(1e-3f, a1.Length * a2.Length * (a1.Length + a2.Length) * 0.5f);
                            target = MathF.Min(target, MathF.Sqrt(2.5f / MathF.Max(cr, 0.004f)));
                        }
                        int aim = Math.Min(lane.Pts.Length - 1, cur + 3 + (int)(v.Controller.Speed * 0.3f)); Vec3 ap = lane.Pts[aim]; ap.Y = c.Y;
                        v.Controller.Input = Driver.Pedals(v.Controller.Speed, target, Driver.SteerTo(v, ap, v.Controller.Speed), 0.3f);
                        w.Advance(0.05f); t += 0.05f;
                        for (int i = 0; i < b.NodeCount; i += 2) sink = MathF.Max(sink, island.Terrain.Height(b.Pos[i].X, b.Pos[i].Z) - b.Pos[i].Y);
                        off = MathF.Max(off, Geo.DistXZ(lane.Pts[cur], c));
                    }
                    if (sink > deepest) { deepest = sink; worst = island.Roads[lane.Road].Id; }
                    if (cur >= end && sink < 0.08f && off < 4f && v.Body.BrokenBeamCount == 0) ok++;
                    else Console.WriteLine("    lane " + lane.Index + " (" + island.Roads[lane.Road].Id + "): reached " + cur + "/" + end + ", " + f(sink, "0.00") + " m under the surface, " + f(off, "0.0") + " m off the line, " + v.Body.BrokenBeamCount + " links broken");
                }
                check("island: every lane can be driven without sinking into the road", ok == total && deepest < 0.08f,
                    ok + " of " + total + " lanes driven end to end; deepest any part of the car went below the surface: " + f(deepest * 100, "0") + " cm" + (worst != "" ? " (" + worst + ")" : ""));
            }

            // driving into the sea drowns the engine
            {
                Vehicle car = VehicleFactory.Build(VehicleFactory.Find("hatchback"));
                World w = WorldSetup.Create(island, 2000);
                WorldSetup.Place(car, island, 30f, -372f, MathF.PI);
                w.Bodies.Add(car.Body); w.Forces.Add(car.Controller);
                car.Controller.Input = new DriverInput { Throttle = 1f };
                w.Advance(9f);
                check("island: the sea stops a car", car.Body.AllFinite && !car.Controller.EngineRunning && car.Controller.Submerged,
                    "engine " + (car.Controller.EngineRunning ? "running" : "drowned") + " at " + f(Centre(car).Y, "0.0") + " m, " + f(car.Controller.Speed * 3.6f, "0") + " km/h");
            }

            Console.WriteLine("== 14. Traffic ==");
            {
                World w = WorldSetup.Create(island, 2000);
                Vehicle player = VehicleFactory.Build(VehicleFactory.Find("pickup"));
                WorldSetup.Place(player, island, island.Spawn.X, island.Spawn.Z, island.SpawnYaw);
                w.Bodies.Add(player.Body); w.Forces.Add(player.Controller);
                player.Controller.Parked = true;
                TrafficSystem traffic = new TrafficSystem(island);
                traffic.Player = player; traffic.Everyone.Add(player);
                w.Forces.Insert(0, traffic);
                const int count = 8;
                List<Vehicle> cars = new List<Vehicle>();
                for (int i = 0; i < count; i++)
                {
                    Vehicle v = VehicleFactory.Build(WorldSetup.TrafficSpec(i));
                    cars.Add(v); traffic.Everyone.Add(v);
                    w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                    traffic.Add(v, island.Spawn);
                }
                float[] travelled = new float[count]; Vec3[] last = new Vec3[count];
                for (int i = 0; i < count; i++) last[i] = Centre(cars[i]);
                int rightSide = 0, samples = 0, offRoad = 0; float topSpeed = 0f;
                sw.Restart();
                const float simTime = 75f;
                for (float t = 0; t < simTime; t += 0.25f)
                {
                    w.Advance(0.25f);
                    for (int i = 0; i < count; i++)
                    {
                        Vec3 p = Centre(cars[i]);
                        float d = Geo.DistXZ(p, last[i]);
                        if (d < 30f) travelled[i] += d; // a respawn is not driving
                        last[i] = p;
                        topSpeed = MathF.Max(topSpeed, cars[i].Controller.Speed);
                        // which side of its road is the car on, relative to the way it is heading?
                        float bestD = float.MaxValue; float side = 0f;
                        foreach (MapRoad r in island.Roads)
                        {
                            if (!r.Traffic) continue;
                            for (int k = 0; k + 1 < r.Pts.Length; k += 2)
                            {
                                float dd = Geo.DistXZ(r.Pts[k], p);
                                if (dd >= bestD) continue;
                                bestD = dd;
                                Vec3 dir = (r.Pts[k + 1] - r.Pts[k]).Normalized;
                                Vec3 fwd = (cars[i].Body.Pos[cars[i].RefFront] - cars[i].Body.Pos[cars[i].RefRear]).Normalized;
                                if (Vec3.Dot(dir, fwd) < 0f) dir = -dir;
                                Vec3 rightV = new Vec3(dir.Z, 0f, -dir.X);
                                side = Vec3.Dot(p - r.Pts[k], rightV);
                            }
                        }
                        if (cars[i].Controller.Speed > 3f && bestD < 12f) { samples++; if (side > 0.2f) rightSide++; }
                        if (bestD > 8f) offRoad++;
                    }
                }
                double wall = sw.Elapsed.TotalSeconds;
                float minTravel = float.MaxValue, sumTravel = 0f; int broken = 0; double plastic = 0;
                for (int i = 0; i < count; i++) { minTravel = MathF.Min(minTravel, travelled[i]); sumTravel += travelled[i]; broken += cars[i].Body.BrokenBeamCount; }
                plastic = w.Energy.Plastic;
                check("traffic: " + count + " cars drive round the island on their own", minTravel > 150f && topSpeed > 12f && offRoad < count * 4,
                    "in " + f(simTime, "0") + " s each car drove " + f(minTravel, "0") + " - " + f(sumTravel / count, "0") + " m (average), top speed " + f(topSpeed * 3.6f, "0") + " km/h, " + traffic.JunctionsPassed + " junctions crossed, " + offRoad + " off-road samples, " + traffic.Respawns + " cars reset");
                check("traffic: keeps to the right-hand lane", samples > 200 && rightSide > samples * 0.93f, rightSide + " of " + samples + " samples on the right side of the road");
                check("traffic: cars do not keep crashing into each other", plastic < 4000 && broken < 6,
                    "permanent deformation in the whole world after " + f(simTime, "0") + " s: " + f(plastic, "0") + " J, " + broken + " beams broken");
                check("traffic: runs faster than real time", wall < simTime,
                    (count + 1) + " soft-body cars on the island: " + f(wall / simTime * 16.7, "0.0") + " ms of solver time per 16.7 ms frame (" + f(simTime / wall, "0.0") + "x real time)");

                // a stationary car in the lane: traffic stops behind it instead of ramming it
                {
                    World w2 = WorldSetup.Create(island, 2000);
                    TrafficSystem t2 = new TrafficSystem(island, 777);
                    Vehicle ai = VehicleFactory.Build(WorldSetup.TrafficSpec(0));
                    w2.Bodies.Add(ai.Body); w2.Forces.Add(ai.Controller);
                    t2.Everyone.Add(ai);
                    w2.Forces.Insert(0, t2);
                    t2.Add(ai, new Vec3(9999f, 0f, 9999f));
                    w2.Advance(4f);
                    // put an obstacle 45 m ahead on the car's own lane
                    Vec3 p = Centre(ai), fwd = (ai.Body.Pos[ai.RefFront] - ai.Body.Pos[ai.RefRear]).Normalized;
                    Vehicle block = VehicleFactory.Build(VehicleFactory.Find("wagon"));
                    // follow the road, not the straight line
                    Lane lane = null; int at = 0; float bd = float.MaxValue;
                    foreach (Lane l in t2.Graph.Lanes) for (int k = 0; k < l.Pts.Length; k++) { float dd = Geo.DistXZ(l.Pts[k], p); Vec3 ld = (l.Pts[Math.Min(l.Pts.Length - 1, k + 1)] - l.Pts[Math.Max(0, k - 1)]).Normalized; if (dd < bd && Vec3.Dot(ld, fwd) > 0.5f) { bd = dd; lane = l; at = k; } }
                    int ahead = Math.Min(lane.Pts.Length - 2, at + 22);
                    Vec3 bp = lane.Pts[ahead], bdir = (lane.Pts[ahead + 1] - lane.Pts[ahead]).Normalized;
                    WorldSetup.Place(block, island, bp.X, bp.Z, MathF.Atan2(bdir.X, bdir.Z));
                    block.Controller.Parked = true;
                    w2.Bodies.Add(block.Body); w2.Forces.Add(block.Controller);
                    t2.Everyone.Add(block); t2.Player = block;
                    float minGap = float.MaxValue;
                    for (float t = 0; t < 14f; t += 0.1f) { w2.Advance(0.1f); minGap = MathF.Min(minGap, Geo.DistXZ(Centre(ai), Centre(block))); }
                    check("traffic: stops behind a car standing in its lane", ai.Body.BrokenBeamCount == 0 && block.Body.BrokenBeamCount == 0 && w2.Energy.Plastic < 50 && MathF.Abs(ai.Controller.Speed) < 0.7f && minGap > 4.8f && minGap < 16f && ahead - at >= 12,
                        "obstacle " + (ahead - at) * 2 + " m ahead: stopped " + f(minGap, "0.0") + " m away (centre to centre), speed " + f(ai.Controller.Speed * 3.6f, "0.0") + " km/h, deformation " + f(w2.Energy.Plastic, "0") + " J");

                    // and the player can crash into a traffic car: it is a real, deformable car
                    Vehicle ram = VehicleFactory.Build(VehicleFactory.Find("pickup"));
                    Vec3 behind = Centre(ai) - (ai.Body.Pos[ai.RefFront] - ai.Body.Pos[ai.RefRear]).Normalized * 9f;
                    Vec3 aiF = (ai.Body.Pos[ai.RefFront] - ai.Body.Pos[ai.RefRear]).Normalized;
                    WorldSetup.Place(ram, island, behind.X, behind.Z, MathF.Atan2(aiF.X, aiF.Z));
                    Vec3 o, fw, up, rt; ram.Frame(out o, out fw, out up, out rt);
                    ram.Body.SetVelocity(fw * 16f);
                    w2.Bodies.Add(ram.Body); w2.Forces.Add(ram.Controller);
                    double before = 0; foreach (PartInfo part in ai.Body.Parts) before += part.PlasticWork;
                    w2.Advance(1.5f);
                    double after = 0; foreach (PartInfo part in ai.Body.Parts) after += part.PlasticWork;
                    check("traffic: a traffic car takes real crash damage", after - before > 3000 && ai.Body.AllFinite && ram.Body.AllFinite,
                        "rear-ended at 58 km/h: the traffic car absorbed " + f((after - before) / 1000, "0.0") + " kJ, " + ai.Body.BrokenBeamCount + " beams broken");
                }
            }

            Console.WriteLine("== 15. Oval racing ==");
            foreach (string trackId in OvalTrack.Ids)
            {
                sw.Restart();
                MapData map = OvalTrack.Get(trackId);
                TrackInfo tr = map.Track;
                float maxBank = 0f; foreach (float bk in tr.Bank) maxBank = MathF.Max(maxBank, bk);
                int walls = 0, stands = 0; foreach (MapProp p in map.Props) { if (p.Kind == "barrier") walls++; if (p.Kind == "grandstand") stands++; }
                float close = Geo.DistXZ(tr.Center[0], tr.Center[tr.Count - 1]);
                check(trackId + ": banked oval with walls, pits and stands", close < 2.5f && maxBank > 0.3f && walls > 100 && stands >= 2 && tr.PitBoxes.Count >= 8,
                    f(tr.Length, "0") + " m lap, " + f(tr.Width, "0") + " m wide, banking up to " + f(maxBank * 57.3, "0") + " deg, " + walls + " wall sections, " + stands + " grandstands, " + tr.PitBoxes.Count + " pit boxes, built in " + f(sw.Elapsed.TotalMilliseconds, "0") + " ms");

                // a race the way the game runs it: a grid of computer drivers who draft, pass, defend and race to the flag
                foreach (string era in new[] { "stock_classic", "stock_modern" })
                {
                    int entrants = 16, laps = trackId == "bowl" ? 4 : 2;
                    World w = WorldSetup.Create(map, 2000);
                    RaceDirector race = new RaceDirector(map, laps);
                    w.Forces.Add(race);
                    Team[] teams = Team.Field(entrants);
                    for (int i = 0; i < entrants; i++)
                    {
                        VehicleSpec sp = VehicleFactory.Find(era).Clone(); sp.Color = teams[i].Color;
                        Vehicle v = VehicleFactory.Build(sp);
                        w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                        race.Add(v, false, teams[i], i);
                    }
                    sw.Restart();
                    float sim = 0f, spread = 0f; int spreadN = 0;
                    while (race.Phase != RacePhase.Finished && sim < 420f)
                    {
                        w.Advance(1f / 60f); sim += 1f / 60f;
                        if ((int)(sim * 60) % 60 != 0 || race.Time < 20f) continue;
                        List<RaceEntry> run = race.Entries.FindAll(e => !e.Retired && !e.Finished);
                        run.Sort((a, b) => a.Position.CompareTo(b.Position));
                        if (run.Count > 10) { spread += (run[0].Progress - run[9].Progress) * tr.Length; spreadN++; }
                    }
                    double wall = sw.Elapsed.TotalSeconds;
                    int finished = race.Entries.FindAll(e => e.Finished).Count, broken = 0, defences = 0;
                    foreach (RaceEntry e in race.Entries) { broken += e.Car.Body.BrokenBeamCount; defences += e.Defences; }
                    float pack = spreadN > 0 ? spread / spreadN : 0f;
                    check(trackId + ": " + entrants + "-car race (" + era + ") with passing and drafting", finished >= entrants - 3 && race.Overtakes >= 15 && pack < tr.Length * 0.4f,
                        finished + " of " + entrants + " finished " + laps + " laps in " + f(race.Time, "0") + " s, " + race.Overtakes + " overtakes, " + defences + " defences, " + race.Cautions + " cautions, " +
                        "1st to 10th on average " + f(pack, "0") + " m apart, " + broken + " links broken in contact, " + f(wall / sim * 16.7, "0.0") + " ms solver per frame");
                }
                // a full 50-car field: the cars around one of them simulated, the rest driven by the same logic
                {
                    int entrants = 50, laps = trackId == "bowl" ? 3 : 2;
                    World w = WorldSetup.Create(map, 2000);
                    RaceDirector race = new RaceDirector(map, laps) { MaxAwake = 14 };
                    w.Forces.Add(race);
                    Team[] teams = Team.Field(entrants);
                    for (int i = 0; i < entrants; i++)
                    {
                        Vehicle v = VehicleFactory.Build(VehicleFactory.Find("stock_1998"));
                        w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                        race.Add(v, false, teams[i], i);
                    }
                    race.Focus = race.Entries[10];
                    sw.Restart();
                    float sim = 0f; double worst = 0;
                    while (race.Phase != RacePhase.Finished && sim < 420f)
                    {
                        long t0 = Stopwatch.GetTimestamp();
                        w.Advance(1f / 60f); sim += 1f / 60f;
                        if (sim > 5f) worst = Math.Max(worst, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                    }
                    double wall = sw.Elapsed.TotalSeconds;
                    int finished = race.Entries.FindAll(e => e.Finished).Count;
                    check(trackId + ": 50-car race, 14 of them fully simulated", finished >= 45 && wall < sim && race.Overtakes > 50,
                        finished + " of 50 finished, " + race.Overtakes + " overtakes, " + race.Cautions + " cautions; solver " + f(wall / sim * 16.7, "0.0") + " ms per frame on average, worst " + f(worst, "0") + " ms");
                }
            }

            // lap counting, timing and the pit stop, with a car the director does not drive
            {
                MapData map = OvalTrack.Get("bowl");
                World w = WorldSetup.Create(map, 2000);
                RaceDirector race = new RaceDirector(map, 5);
                w.Forces.Add(race);
                Vehicle car = VehicleFactory.Build(VehicleFactory.Find("stock_modern"));
                w.Bodies.Add(car.Body); w.Forces.Add(car.Controller);
                RaceEntry me = race.Add(car, true, null, 0);
                w.Advance(4.2f);
                // bend something and flatten a tyre, then stop in a pit box
                car.Wheels[0].Flat = true;
                for (int i = 0; i < 40; i++) car.Body.Beams[i].Broken = true;
                car.Body.BrokenBeamCount = 40;
                TrackInfo tr = map.Track;
                Vec3 tan, right; Vec3 box = tr.At(tr.PitBoxes[3][0], tr.PitBoxes[3][1], out tan, out right);
                Vec3 origin, r, up, fw;
                TrafficSystem.PoseOn(map, box.X, box.Z, tan, out origin, out r, out up, out fw);
                car.Place(origin, r, up, fw);
                int gen = car.Generation;
                car.Controller.Input = new DriverInput();
                w.Advance(9.5f);
                check("pit stop: standing in a pit box gets the car repaired", me.Stops == 1 && car.Body.BrokenBeamCount == 0 && !car.Wheels[0].Flat && car.Generation == gen + 1 && race.Messages.Contains("race.pit_done") && car.Body.AllFinite,
                    "service took " + f(7.0, "0") + " s: " + car.Body.BrokenBeamCount + " broken beams left, tyre " + (car.Wheels[0].Flat ? "flat" : "new") + ", messages: " + string.Join(", ", race.Messages));
                string json = race.ToJson();
                check("race state for the HUD", json.Contains("\"me\":{\"pos\":1") && json.Contains("\"laps\":5") && MiniJson.Parse(json) != null, json.Length + " characters of standings, lap and pit data");
            }

            // a stock car that spins and slides sideways or backwards stays on its wheels: the tyres slide instead of
            // tripping it, and the roof flaps stand up and kill the lift
            {
                MapData map = OvalTrack.Get("speedway");
                TrackInfo tr = map.Track;
                int runs = 0, upright = 0; bool flapsSeen = false; List<string> rolled = new List<string>();
                foreach (string id in new[] { "stock_classic", "stock_fastback", "stock_1998", "stock_2008", "stock_modern" })
                    foreach (float kmh in new[] { 120f, 200f })
                        foreach (float yawDeg in new[] { 90f, 135f, 180f })
                        {
                            World w = WorldSetup.Create(map, 2000);
                            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
                            w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                            Vec3 tan, right; Vec3 p = tr.At(tr.PitFrom - 120f, tr.PitU, out tan, out right);
                            float a = yawDeg * MathF.PI / 180f;
                            Vec3 o, r, u, fw; TrafficSystem.PoseOn(map, p.X, p.Z, (tan * MathF.Cos(a) + right * MathF.Sin(a)).Normalized, out o, out r, out u, out fw);
                            v.Place(o, r, u, fw);
                            w.Advance(0.6f);
                            for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = tan * (kmh / 3.6f);
                            foreach (WheelInfo wh in v.Wheels) wh.Spin = 0f;
                            v.Controller.Input = new DriverInput { Brake = 1f };
                            float minUp = 1f;
                            for (int k = 0; k < 360; k++)
                            {
                                w.Advance(1f / 60f);
                                SoftBody b = v.Body;
                                Vec3 up = Vec3.Cross(b.Pos[v.RefLeft] - b.Pos[v.RefRear], (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Normalized).Normalized;
                                minUp = MathF.Min(minUp, up.Y);
                                flapsSeen |= v.Controller.RoofFlaps;
                            }
                            runs++;
                            if (minUp > 0.5f && v.Body.AllFinite) upright++; else rolled.Add(id + " " + kmh + " km/h at " + yawDeg + " deg");
                        }
                check("stock cars sliding sideways or backwards stay on their wheels", upright == runs && flapsSeen,
                    upright + " of " + runs + " slides (120 and 200 km/h, 90/135/180 deg, five generations) ended on the wheels" + (rolled.Count > 0 ? "; rolled: " + string.Join(", ", rolled) : "") + (flapsSeen ? ", roof flaps deployed" : ", roof flaps never deployed"));
            }

            // roof flaps: shut on a small drift, up on a big one (slowing the slide a little), and up when a crash throws
            // the car nose-high into the air, where they take nearly all the lift away
            {
                MapData map = OvalTrack.Get("speedway");
                TrackInfo tr = map.Track;
                Func<string, string, float, float, bool, (float speed, float open, float minUp, float maxH)> run = (id, mode, kmh, deg, flapsOn) =>
                {
                    VehicleController.FlapsEnabled = flapsOn;
                    World w = WorldSetup.Create(map, 2000);
                    Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
                    w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                    Vec3 tan, right; Vec3 p = tr.At(tr.PitFrom - 150f, tr.PitU, out tan, out right);
                    float a = mode == "drift" ? deg * MathF.PI / 180f : 0f;
                    Vec3 o, r, u, fw; TrafficSystem.PoseOn(map, p.X, p.Z, (tan * MathF.Cos(a) + right * MathF.Sin(a)).Normalized, out o, out r, out u, out fw);
                    if (mode == "launch")
                    {
                        float pa = deg * MathF.PI / 180f;
                        v.Place(o + u * 0.8f, r, u * MathF.Cos(pa) - fw * MathF.Sin(pa), fw * MathF.Cos(pa) + u * MathF.Sin(pa));
                    }
                    else { v.Place(o, r, u, fw); w.Advance(0.6f); }
                    Vec3 vel = tan * (kmh / 3.6f) + (mode == "launch" ? new Vec3(0f, 4f, 0f) : Vec3.Zero);
                    for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = vel;
                    foreach (WheelInfo wh in v.Wheels) wh.Spin = mode == "launch" ? kmh / 3.6f / wh.Radius : 0f;
                    float open = 0f, minUp = 1f, maxH = 0f;
                    for (int k = 0; k < (mode == "drift" ? 90 : 240); k++)
                    {
                        w.Advance(1f / 60f);
                        SoftBody b = v.Body;
                        Vec3 up = Vec3.Cross(b.Pos[v.RefLeft] - b.Pos[v.RefRear], (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Normalized).Normalized;
                        minUp = MathF.Min(minUp, up.Y); open = MathF.Max(open, v.Controller.FlapOpen);
                        Vec3 oo, ff, uu, rr; v.Frame(out oo, out ff, out uu, out rr);
                        maxH = MathF.Max(maxH, oo.Y - map.Terrain.Height(oo.X, oo.Z));
                    }
                    VehicleController.FlapsEnabled = true;
                    Vec3 vc = (v.Body.Vel[v.RefFront] + v.Body.Vel[v.RefRear]) * 0.5f;
                    return (vc.Length * 3.6f, open, minUp, maxH);
                };
                int small = 0, big = 0, slower = 0, flipNo = 0, flipYes = 0; string detail = "";
                foreach (string id in new[] { "stock_classic", "stock_fastback", "stock_1998", "stock_2008", "stock_modern" })
                {
                    var d15 = run(id, "drift", 200f, 15f, true);
                    var d40 = run(id, "drift", 200f, 40f, true);
                    var d40off = run(id, "drift", 200f, 40f, false);
                    var l = run(id, "launch", 270f, 18f, true);
                    var loff = run(id, "launch", 270f, 18f, false);
                    if (d15.open < 0.05f) small++;
                    if (d40.open > 0.95f) big++;
                    if (d40.speed < d40off.speed - 6f) slower++;            // a slide you can feel slowing down
                    if (loff.minUp < 0.5f) flipNo++;
                    if (l.minUp < 0.5f) flipYes++;
                    if (id == "stock_modern") detail = "modern: 40 deg drift " + f(d40.speed, "0") + " km/h after 1.5 s with flaps, " + f(d40off.speed, "0") + " without; launch with flaps up to " + f(l.maxH, "0.0") + " m";
                }
                check("roof flaps: shut on a small drift, up on a big one, and they stop a car flying over", small == 5 && big == 5 && slower == 5 && flipYes == 0,
                    "15 deg drift: shut on " + small + "/5; 40 deg drift: up on " + big + "/5, slowing the slide on " + slower + "/5; thrown nose-up at 270 km/h: " + flipYes + "/5 turned over with flaps, " + flipNo + "/5 without; " + detail);
            }

            // crashes into the outer wall of a banked turn: the wall stands square to the banking (leaning in over the
            // track, with its catch fence), so it stops the car instead of acting as a ramp that throws it over the top
            {
                MapData map = OvalTrack.Get("speedway");
                TrackInfo tr = map.Track;
                int nT = 0; float kM = 0f; for (int i = 0; i < tr.Count; i++) if (tr.Curvature[i] > kM) { kM = tr.Curvature[i]; nT = i; }
                float sT = nT * TrackInfo.Step, half = tr.Width * 0.5f;
                int runs = 0, flipped = 0; float highest = 0f; List<string> rolled = new List<string>();
                foreach (string id in new[] { "stock_classic", "stock_1998", "stock_2008", "stock_modern" })
                    foreach (string what in new[] { "wall6", "wall12", "spin120" })
                    {
                        World w = WorldSetup.Create(map, 2000);
                        Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
                        w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                        bool spin = what == "spin120";
                        float s0 = spin ? sT - 30f : sT - 60f, u0 = spin ? -half + 5f : half - 4.5f, yaw = spin ? 120f : what == "wall6" ? 6f : 12f;
                        Vec3 tan, right; Vec3 p = tr.At(s0, u0, out tan, out right);
                        float a = yaw * MathF.PI / 180f;
                        Vec3 o, r, u, fw; TrafficSystem.PoseOn(map, p.X, p.Z, (tan * MathF.Cos(a) + right * MathF.Sin(a)).Normalized, out o, out r, out u, out fw);
                        v.Place(o, r, u, fw);
                        w.Advance(0.3f);
                        Vec3 vel = spin ? tan * (250f / 3.6f) : fw * (260f / 3.6f);
                        for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = vel;
                        foreach (WheelInfo wh in v.Wheels) wh.Spin = spin ? 0f : 260f / 3.6f / wh.Radius;
                        if (!spin) v.Controller.Input = new DriverInput { Throttle = 0.2f };
                        float minUp = 1f, maxH = 0f;
                        for (int k = 0; k < 240; k++)
                        {
                            w.Advance(1f / 60f);
                            SoftBody b = v.Body;
                            Vec3 up = Vec3.Cross(b.Pos[v.RefLeft] - b.Pos[v.RefRear], (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Normalized).Normalized;
                            Vec3 n; float sf; map.Terrain.Sample(b.Pos[v.RefRear].X, b.Pos[v.RefRear].Z, out n, out sf);
                            minUp = MathF.Min(minUp, Vec3.Dot(up, n));
                            Vec3 oo, ff, uu, rr; v.Frame(out oo, out ff, out uu, out rr);
                            maxH = MathF.Max(maxH, oo.Y - map.Terrain.Height(oo.X, oo.Z));
                        }
                        runs++; highest = MathF.Max(highest, maxH);
                        if (minUp < 0.2f || !v.Body.AllFinite) { flipped++; rolled.Add(id + " " + what); }
                    }
                check("crashes into the wall of a banked turn rarely turn the car over", flipped <= 2 && highest < 3.2f,
                    flipped + " of " + runs + " crashes (260 km/h into the wall at 6 and 12 deg, a 120 deg spin up the banking) ended on the roof" + (rolled.Count > 0 ? " (" + string.Join(", ", rolled) + ")" : "") + "; highest the car got off the ground: " + f(highest, "0.0") + " m");
            }

            // the wrecker: a car (computer or player) wrecked on the track is fetched, towed to a box, repaired and races on
            foreach (bool playerCar in new[] { false, true })
            {
                MapData map = OvalTrack.Get("bowl");
                World w = WorldSetup.Create(map, 2000);
                RaceDirector race = new RaceDirector(map, 4) { MaxAwake = 14 };
                w.Forces.Add(race);
                Team[] teams = Team.Field(6);
                for (int i = 0; i < 6; i++)
                {
                    Vehicle v = VehicleFactory.Build(VehicleFactory.Find("stock_1998"));
                    w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                    race.Add(v, playerCar && i == 0, playerCar && i == 0 ? null : teams[i], i);
                }
                for (int k = 0; k < 2; k++) { Vehicle t = VehicleFactory.Build(VehicleFactory.Find("tow_truck")); w.Bodies.Add(t.Body); w.Forces.Add(t.Controller); race.AddTruck(t); }
                RaceEntry victim = race.Entries[playerCar ? 0 : 3];
                race.Focus = race.Entries[0];
                float sim = 0f, tKill = -1f, tHook = -1f, tRepair = -1f, tBack = -1f, after = 0f;
                bool upright = true, finite = true; int brokenAtRepair = -1;
                while (sim < 200f)
                {
                    w.Advance(1f / 60f); sim += 1f / 60f;
                    if (tKill < 0f && race.Phase == RacePhase.Racing && race.Time > 14f)
                    { tKill = race.Time; victim.Car.Controller.EngineRunning = false; victim.Car.Controller.EngineHealth = 0f; }
                    if (playerCar) victim.Car.Controller.Input = new DriverInput { Brake = tBack < 0f ? 1f : 0f };
                    TowJob j = race.TowJobs.Find(x => x.Entry == victim);
                    if (j != null && j.Stage == TowStage.Towing && tHook < 0f) tHook = race.Time;
                    if (j != null && j.Stage == TowStage.Towing)
                    {
                        Vec3 o, fw, up, rt; victim.Car.Frame(out o, out fw, out up, out rt);
                        SoftBody b = victim.Car.Body;
                        if (b.Pos[victim.Car.RefRoof].Y < b.Pos[victim.Car.RefRear].Y) upright = false;
                    }
                    if (j != null && j.Stage == TowStage.Repair && tRepair < 0f) { tRepair = race.Time; brokenAtRepair = victim.Car.Body.BrokenBeamCount; }
                    if (tKill > 0f && tBack < 0f && j == null && !victim.Towed && !victim.TowPending && tRepair > 0f) tBack = race.Time;
                    if (tBack > 0f) after += 1f / 60f;
                    foreach (SoftBody b in w.Bodies) if (!b.AllFinite) finite = false;
                    if (!finite || after > 3f && (playerCar || !victim.PitOut && after > 12f)) break;
                }
                bool inBox = false;
                foreach (float[] bx in map.Track.PitBoxes) if (MathF.Abs((victim.S > map.Track.Length * 0.5f ? victim.S - map.Track.Length : victim.S) - bx[0]) < 8f) inBox = true;
                bool ok = finite && tHook > 0f && tRepair > 0f && tBack > 0f && upright && victim.Car.Body.BrokenBeamCount == 0 && victim.Car.Controller.EngineRunning && !victim.Retired && race.TowsDone == 1
                    && tBack - tRepair >= RaceDirector.RepairTime - 0.1f && tBack - tRepair < RaceDirector.RepairTime + 0.5f && tBack - tKill < 60f
                    && (playerCar ? inBox && !victim.Car.Controller.Parked : MathF.Abs(victim.U) < map.Track.Width * 0.5f && victim.Car.Controller.Speed > 15f);
                check("tow truck fetches a wrecked " + (playerCar ? "player car" : "computer car") + ", it is repaired and races on", ok,
                    "engine killed at " + f(tKill, "0") + " s, on the hook at " + f(tHook, "0.0") + " s, in the box at " + f(tRepair, "0.0") + " s, released at " + f(tBack, "0.0") + " s (" + f(tBack - tKill, "0") + " s in all); " +
                    "broken beams " + brokenAtRepair + " -> " + victim.Car.Body.BrokenBeamCount + ", " + (playerCar ? (inBox ? "waiting in its box, " : "NOT in a box, ") + (victim.Car.Controller.Parked ? "parked" : "free to drive") : "back on the track at " + f(victim.Car.Controller.Speed * 3.6f, "0") + " km/h, " + (victim.PitOut ? "still leaving pit road" : "in lane " + victim.Lane)) + (upright ? "" : ", turned over on the hook"));
            }
        }
    }
}
