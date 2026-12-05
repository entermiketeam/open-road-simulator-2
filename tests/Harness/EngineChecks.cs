using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>The engine watch: checked once a second; a hot engine goes to the pits, a dead one gets the tow truck.</summary>
    public static class EngineChecks
    {
        sealed class Rig { public World W; public RaceDirector Race; public MapData Map; }

        static Rig Setup(bool player, int cars = 6, string track = "bowl")
        {
            MapData map = OvalTrack.Get(track);
            World w = WorldSetup.Create(map, 2000);
            RaceDirector race = new RaceDirector(map, 8) { MaxAwake = 14 };
            w.Forces.Add(race);
            Team[] teams = Team.Field(cars);
            for (int i = 0; i < cars; i++)
            {
                Vehicle v = VehicleFactory.Build(VehicleFactory.Find("stock_1998"));
                w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                race.Add(v, player && i == 0, player && i == 0 ? null : teams[i], i);
            }
            for (int k = 0; k < 2; k++) { Vehicle t = VehicleFactory.Build(VehicleFactory.Find("tow_truck")); w.Bodies.Add(t.Body); w.Forces.Add(t.Controller); race.AddTruck(t); }
            race.Focus = race.Entries[0];
            return new Rig { W = w, Race = race, Map = map };
        }

        static PartInfo Part(Vehicle v, string name) { return v.Body.Parts[v.Body.FindPart(name)]; }
        static float SRel(TrackInfo t, float s) { return s > t.Length * 0.5f ? s - t.Length : s; }
        static bool InBox(TrackInfo t, RaceEntry e) { foreach (float[] b in t.PitBoxes) if (MathF.Abs(SRel(t, e.S) - b[0]) < 6f && MathF.Abs(e.U - b[1]) < t.PitHalf * 0.5f + 0.6f) return true; return false; }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 17. Engine failures, pit stops and the tow truck ==");
            const float dt = 1f / 60f;

            // ---- 1. the check runs once a second, for every car ----
            {
                Rig r = Setup(true);
                List<float> at = new List<float>();
                int rounds = 0; bool racing = false;
                while (!racing || r.Race.Time < 30.5f)
                {
                    r.W.Advance(dt);
                    if (r.Race.Phase == RacePhase.Racing) racing = true;
                    r.Race.Entries[0].Car.Controller.Input = new DriverInput { Brake = 1f };
                    if (r.Race.EngineCheckRounds != rounds) { rounds = r.Race.EngineCheckRounds; at.Add(r.Race.Time); }
                }
                float worst = 0f;
                for (int i = 1; i < at.Count; i++) worst = MathF.Max(worst, MathF.Abs(at[i] - at[i - 1] - 1f));
                bool every = true; foreach (RaceEntry e in r.Race.Entries) if (e.EngineChecks != rounds) every = false;
                check("engines are checked once a second (race time), the player's car and every computer car", rounds == 30 && worst < 0.012f && every,
                    rounds + " rounds of checks in 30.5 s of racing, interval 1 s within " + f(worst * 1000, "0") + " ms, " + (every ? "each of the " + r.Race.Entries.Count + " cars checked every time" : "SOME CARS MISSED"));
            }

            // ---- 2. a leaking radiator: the computer driver nurses the car to its box, the crew fixes it, no tow truck ----
            foreach (string track in new[] { "bowl", "speedway" })
            {
                Rig r = Setup(false, 6, track);
                RaceEntry victim = r.Race.Entries[3];
                float tHit = -1f, tSeen = -1f, tService = -1f, tFixed = -1f, maxTemp = 0f, minHealth = 1f, maxThrottle = 0f, after = 0f, outFor = 0f;
                bool passed = false, towed = false, finite = true;
                int stopsBefore = 0;
                for (float sim = 0f; sim < 300f; sim += dt)
                {
                    r.W.Advance(dt);
                    VehicleController c = victim.Car.Controller;
                    if (tHit < 0f && r.Race.Phase == RacePhase.Racing && r.Race.Time > 12f && !victim.Asleep)
                    {
                        // the nose has been pushed into the radiator: the energy a hard bump leaves in it
                        Part(victim.Car, "radiator").PlasticWork += 1500.0; tHit = r.Race.Time; stopsBefore = victim.Stops;
                    }
                    if (tHit > 0f && tSeen < 0f && victim.PitBound) tSeen = r.Race.Time;
                    if (victim.PitBound && tService < 0f)
                    {
                        maxTemp = MathF.Max(maxTemp, c.CoolantTemp); minHealth = MathF.Min(minHealth, c.EngineHealth);
                        if (victim.Mode == AiMode.Pass) passed = true;
                        if (tSeen > 0f && r.Race.Time > tSeen + 3f) maxThrottle = MathF.Max(maxThrottle, c.Input.Throttle);
                    }
                    if (victim.TowPending || victim.Towed) towed = true;
                    if (tService < 0f && victim.ServiceLeft > 0f) tService = r.Race.Time;
                    if (tService > 0f && tFixed < 0f && victim.ServiceLeft <= 0f) tFixed = r.Race.Time;
                    if (tFixed > 0f) after += dt;
                    if (!victim.Car.Body.AllFinite) { finite = false; break; }
                    // back on the track: out of the pit lane and merged onto the racing surface (given a few seconds to get there)
                    // back on the track: out of the pit lane and merged onto the racing surface (a few seconds to merge from the lane's end)
                    if (tFixed > 0f && after > 4f && !victim.PitOut) { outFor += dt; if (MathF.Abs(victim.U) < r.Map.Track.Width * 0.5f || outFor > 6f) break; }
                }
                VehicleController cc = victim.Car.Controller;
                bool ok = finite && tSeen > 0f && tSeen - tHit <= 1.02f && tService > 0f && tFixed > 0f && !towed && !passed && minHealth >= 0.15f
                    && maxThrottle <= 0.61f && victim.Stops == stopsBefore + 1 && !cc.RadiatorLeaking && cc.Coolant >= 0.999f && cc.EngineRunning && cc.EngineHealth >= 0.999f
                    && !victim.PitOut && MathF.Abs(victim.U) < r.Map.Track.Width * 0.5f && cc.Speed > 15f;
                check(track + ": a computer car with a leaking radiator stops racing, drives to its pit box and is repaired there", ok,
                    "radiator damaged at " + f(tHit, "0.0") + " s, noticed at " + f(tSeen, "0.0") + " s, in the box at " + f(tService, "0.0") + " s, repaired at " + f(tFixed, "0.0") + " s; on the way in: hottest " + f(maxTemp, "0") + " °C, engine health never below " + f(minHealth, "0.00") +
                    ", throttle at most " + f(maxThrottle, "0.00") + (passed ? ", TRIED TO PASS" : ", no passing") + (towed ? ", TOW TRUCK CALLED" : ", no tow truck") +
                    "; afterwards coolant " + f(cc.Coolant * 100, "0") + " %, radiator " + (cc.RadiatorLeaking ? "STILL LEAKING" : "sealed") + ", back on the track at " + f(cc.Speed * 3.6f, "0") + " km/h" +
                    ", stops " + (victim.Stops - stopsBefore) + ", " + (victim.PitOut ? "STILL IN THE PIT LANE" : "out of the pit lane") + ", " + f(victim.U, "0.0") + " m off the centre line, engine " + (cc.EngineRunning ? "running" : "OFF"));
            }

            // ---- 3. an engine destroyed at speed: the driver lifts, coasts to the apron, one tow truck, repaired, races on ----
            {
                Rig r = Setup(false);
                RaceDirector race = r.Race;
                RaceEntry victim = race.Entries[3];
                float tKill = -1f, tOut = -1f, tStop = -1f, tDispatch = -1f, vDispatch = -1f, tRepair = -1f, tBack = -1f, after = 0f, maxThrottle = 0f, speedAtKill = 0f, uStop = 0f;
                float closest = float.MaxValue;
                HashSet<TowJob> jobs = new HashSet<TowJob>();
                int maxJobs = 0, duplicateAccepted = 0; bool finite = true;
                for (float sim = 0f; sim < 220f; sim += dt)
                {
                    r.W.Advance(dt);
                    VehicleController c = victim.Car.Controller;
                    if (tKill < 0f && race.Phase == RacePhase.Racing && race.Time > 14f && !victim.Asleep && c.Speed > 25f)
                    { c.EngineHealth = 0f; tKill = race.Time; speedAtKill = c.Speed; }   // a rod through the block
                    if (tKill > 0f && tOut < 0f && victim.EngineOut) tOut = race.Time;
                    if (tOut > 0f && tRepair < 0f) maxThrottle = MathF.Max(maxThrottle, c.Input.Throttle);
                    if (tOut > 0f && tStop < 0f && MathF.Abs(c.Speed) < 0.5f) { tStop = race.Time; uStop = victim.U; }
                    // ask again and again: never a second job for the same car
                    if (victim.TowPending && race.RequestTow(victim)) duplicateAccepted++;
                    int n = 0;
                    foreach (TowJob j in race.TowJobs) if (j.Entry == victim) { n++; jobs.Add(j); if (j.Truck != null && tDispatch < 0f) { tDispatch = race.Time; vDispatch = MathF.Abs(c.Speed); } if (j.Stage == TowStage.Repair && tRepair < 0f) tRepair = race.Time; }
                    maxJobs = Math.Max(maxJobs, n);
                    if (tRepair > 0f && tBack < 0f && n == 0) tBack = race.Time;
                    // nobody runs into the truck at work
                    foreach (TowTruck t in race.Trucks)
                    {
                        if (!t.Busy) continue;
                        Vec3 to, tf, tu, tr; t.Car.Frame(out to, out tf, out tu, out tr);
                        foreach (RaceEntry o in race.Entries)
                        {
                            if (o == victim || o.Asleep || o.Towed) continue;
                            Vec3 co, cf, cu, cr; o.Car.Frame(out co, out cf, out cu, out cr);
                            closest = MathF.Min(closest, Geo.DistXZ(co, to));
                        }
                    }
                    if (tBack > 0f) after += dt;
                    if (!victim.Car.Body.AllFinite) { finite = false; break; }
                    if (tBack > 0f && after > 4f && !victim.PitOut) break;
                }
                VehicleController cc = victim.Car.Controller;
                float half = r.Map.Track.Width * 0.5f;
                bool ok = finite && tOut > 0f && tOut - tKill <= 1.02f && maxThrottle == 0f && tStop > 0f && uStop < -half - 2f && uStop > -half - r.Map.Track.Apron && vDispatch >= 0f && vDispatch <= 3f
                    && jobs.Count == 1 && maxJobs == 1 && duplicateAccepted == 0 && tRepair > 0f && tBack > 0f && !victim.EngineOut && cc.EngineRunning && closest > 3f
                    && !victim.PitOut && MathF.Abs(victim.U) < half && cc.Speed > 15f;
                check("an engine destroyed at speed: out of the race at once, down to the apron, one tow truck, repaired, back racing", ok,
                    "engine destroyed at " + f(tKill, "0.0") + " s at " + f(speedAtKill * 3.6f, "0") + " km/h, out of the race at " + f(tOut, "0.0") + " s, throttle afterwards " + f(maxThrottle, "0.00") +
                    ", rolled to a stop at " + f(tStop, "0.0") + " s " + f(-uStop - half, "0.0") + " m inside the racing surface (on the apron), truck sent at " + f(tDispatch, "0.0") + " s (car at " + f(vDispatch * 3.6f, "0") + " km/h); " + jobs.Count + " tow job(s), " + duplicateAccepted + " repeat calls accepted; in the box at " +
                    f(tRepair, "0.0") + " s, released at " + f(tBack, "0.0") + " s; closest any car came to a working truck " + f(closest, "0.0") + " m; now " + f(cc.Speed * 3.6f, "0") + " km/h on the track");
            }

            // ---- 4. the player's car: warned about the heat, then a complete failure (no fuel getting through): the same tow ----
            {
                Rig r = Setup(true);
                RaceDirector race = r.Race;
                RaceEntry me = race.Entries[0];
                VehicleController c = me.Car.Controller;
                float tLeak = -1f, tHotMsg = -1f, tKill = -1f, tOut = -1f, tTow = -1f, tRepair = -1f, tReady = -1f, speedKill = 0f, speedLater = 0f;
                bool hotJson = false, restarted = false, finite = true;
                int jobsSeen = 0; HashSet<TowJob> jobs = new HashSet<TowJob>();
                for (float sim = 0f; sim < 200f; sim += dt)
                {
                    // the player drives off down the front straight, then has a go at the throttle after the failure, then gives up and brakes
                    bool go = race.Phase == RacePhase.Racing && (tKill < 0f || race.Time < tKill + 3f);
                    c.Input = new DriverInput { Throttle = go && race.Time < 30f ? 0.5f : 0f, Brake = go ? 0f : 1f };
                    r.W.Advance(dt);
                    if (tLeak < 0f && race.Phase == RacePhase.Racing && race.Time > 2f) { Part(me.Car, "radiator").PlasticWork += 900.0; tLeak = race.Time; }
                    if (tLeak > 0f && tHotMsg < 0f && race.Messages.Contains("race.overheat")) tHotMsg = race.Time;
                    if (tHotMsg > 0f && !hotJson) hotJson = race.ToJson().Contains("\"engine\":\"hot\"");
                    if (tKill < 0f && race.Time > 6f && c.Speed > 12f)
                    {
                        // the engine bay crushed: the fuel line torn and the intake split - it will not start again
                        Part(me.Car, "front_structure").PlasticWork += me.Car.Spec.Mass * 110.0; tKill = race.Time; speedKill = c.Speed;
                    }
                    if (tKill > 0f && tOut < 0f && me.EngineOut) tOut = race.Time;
                    if (tKill > 0f && race.Time > tKill + 2.5f && race.Time < tKill + 3f) speedLater = c.Speed;
                    if (tOut > 0f && tRepair < 0f && c.TryStart()) restarted = true;
                    foreach (TowJob j in race.TowJobs) if (j.Entry == me) { jobs.Add(j); if (tTow < 0f) tTow = race.Time; if (j.Stage == TowStage.Repair && tRepair < 0f) tRepair = race.Time; }
                    if (tRepair > 0f && tReady < 0f && !me.TowPending && !me.Towed) tReady = race.Time;
                    if (!me.Car.Body.AllFinite) { finite = false; break; }
                    if (tReady > 0f && race.Time > tReady + 1f) break;
                }
                jobsSeen = jobs.Count;
                bool ok = finite && tHotMsg > 0f && tHotMsg - tLeak <= 1.02f && hotJson && tOut > 0f && tOut - tKill <= 1.02f && race.Messages.Contains("race.engine_dead") && !restarted
                    && speedLater <= speedKill + 0.3f && jobsSeen == 1 && tRepair > 0f && tReady > 0f && InBox(r.Map.Track, me) && c.EngineRunning && !me.EngineOut && c.Coolant >= 0.999f;
                check("the player's car follows the same rules: overheating warning, a complete failure calls the tow truck, repaired in a box", ok,
                    "radiator leak at " + f(tLeak, "0.0") + " s, warned at " + f(tHotMsg, "0.0") + " s" + (hotJson ? " (HUD shows the engine hot)" : " (HUD NOT TOLD)") + "; fuel line torn at " + f(tKill, "0.0") + " s at " + f(speedKill * 3.6f, "0") +
                    " km/h, out of the race at " + f(tOut, "0.0") + " s, throttle down for 3 s more: " + f(speedLater * 3.6f, "0") + " km/h (no drive), starter " + (restarted ? "BROUGHT IT BACK" : "dead") +
                    "; " + jobsSeen + " tow job(s), called at " + f(tTow, "0.0") + " s, in the box at " + f(tRepair, "0.0") + " s, ready at " + f(tReady, "0.0") + " s, " + (InBox(r.Map.Track, me) ? "in its box" : "NOT IN A BOX") + ", engine " + (c.EngineRunning ? "running" : "dead"));
            }

            // ---- 5. a car in its box being repaired cannot get a tow job as well, and a towed car is not serviced twice ----
            {
                Rig r = Setup(false);
                RaceDirector race = r.Race;
                RaceEntry victim = race.Entries[2];
                bool tried = false, refused = true, overlap = false, hit = false;
                int services = 0; bool wasService = false;
                for (float sim = 0f; sim < 260f; sim += dt)
                {
                    r.W.Advance(dt);
                    if (!hit && race.Phase == RacePhase.Racing && race.Time > 12f && !victim.Asleep) { Part(victim.Car, "radiator").PlasticWork += 1500.0; hit = true; }
                    if (victim.ServiceLeft > 0f)
                    {
                        if (!tried) { tried = true; if (race.RequestTow(victim)) refused = false; }
                        if (victim.TowPending || victim.Towed) overlap = true;
                    }
                    if (victim.ServiceLeft > 0f && !wasService) services++;
                    wasService = victim.ServiceLeft > 0f;
                    if (tried && victim.ServiceLeft <= 0f && !victim.PitOut && race.Time > 40f) break;
                }
                check("one repair at a time: no tow job for a car the crew is already working on", tried && refused && !overlap && services == 1,
                    (tried ? "tow truck requested during the pit service: " + (refused ? "refused" : "ACCEPTED") : "the car never reached its box") + ", " + services + " service(s), " + (overlap ? "TOW AND SERVICE OVERLAPPED" : "no overlap"));
            }
        }
    }
}
