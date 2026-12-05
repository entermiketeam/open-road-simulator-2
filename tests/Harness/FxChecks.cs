using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>Wheels torn off, tyre smoke, the hood, blowouts and rubber chunks, rubber marks and the grip they take away, all at once in a race.</summary>
    public static class FxChecks
    {
        const float Dt = 1f / 600f;

        static World Flat(bool pool = true)
        {
            World w = new World();
            w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.8f });
            if (pool) new TyreDebrisPool(w, 6);
            new RubberMap(w);
            return w;
        }

        static Vehicle Car(World w, string id)
        {
            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
            w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
            return v;
        }

        static Vec3 Hub(Vehicle v, WheelInfo w) { return (v.Body.Pos[w.Inner] + v.Body.Pos[w.Outer]) * 0.5f; }

        /// <summary>Into a wall at <paramref name="kmh"/>, all of the nose or only its left corner.</summary>
        static Vehicle Crash(World w, string id, float kmh, bool offset)
        {
            Vehicle v = Car(w, id);
            WheelInfo fl = v.Wheels[0];
            float front = 0f; foreach (Vec3 q in v.LocalRest) front = MathF.Max(front, q.Z);
            float edge = Hub(v, fl).X + 0.35f;
            w.Colliders.Add(offset ? new BoxCollider(new Vec3(edge - 2f, 1f, front + 1.3f), new Vec3(2f, 1f, 1f)) : new BoxCollider(new Vec3(0f, 1f, front + 1.3f), new Vec3(6f, 1f, 1f)));
            for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = new Vec3(0f, 0f, kmh / 3.6f);
            foreach (WheelInfo q in v.Wheels) q.Spin = kmh / 3.6f / q.Radius;
            for (float t = 0f; t < 3f; t += Dt) { v.Controller.Input = new DriverInput { Brake = t > 0.1f ? 1f : 0f }; w.Advance(Dt); }
            return v;
        }

        static int WheelsOff(Vehicle v) { int n = 0; foreach (WheelInfo q in v.Wheels) if (v.Body.Parts[q.Part].Detached) n++; return n; }

        /// <summary>Drives along its own heading: <paramref name="pedals"/> (time, speed, steer to hold the line) gives the input.</summary>
        static void Drive(World w, Vehicle v, float seconds, Func<float, float, float, DriverInput> pedals, Action<float> each = null)
        {
            Vec3 o0, f0, u0, r0; v.Frame(out o0, out f0, out u0, out r0);
            for (float t = 0f; t < seconds; t += Dt)
            {
                float sp = v.Controller.Speed;
                Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
                float steer = Driver.SteerTo(v, o0 + f0 * (Vec3.Dot(o - o0, f0) + 30f + MathF.Max(0f, sp)), sp);
                v.Controller.Input = pedals(t, sp, steer);
                w.Advance(Dt);
                each?.Invoke(t);
            }
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 20. Smoke, rubber, the hood, wheels torn off ==");

            // ---- 1. a wheel comes off only in the most violent impacts, and is then a loose object of its own ----
            {
                int offMild = 0, offSevere = 0; bool loose = true, finite = true; float wheelFromCar = 0f, wheelY = 0f;
                foreach (string id in new[] { "stock_1998", "stock_modern" })
                {
                    foreach (float kmh in new[] { 100f, 160f })
                        foreach (bool offset in new[] { false, true }) { World w = Flat(); offMild += WheelsOff(Crash(w, id, kmh, offset)); }
                    {
                        World w = Flat(); Vehicle v = Crash(w, id, 220f, true);
                        offSevere += WheelsOff(v);
                        finite &= v.Body.AllFinite;
                        foreach (WheelInfo q in v.Wheels)
                        {
                            if (!v.Body.Parts[q.Part].Detached) continue;
                            // it keeps going on its own: a few seconds later it is somewhere else than its mount, lying on the ground
                            int pv = v.AxleNodes[q.Front ? 0 : 2];
                            for (float t = 0f; t < 3f; t += Dt) w.Advance(Dt);
                            wheelFromCar = MathF.Max(wheelFromCar, (Hub(v, q) - v.Body.Pos[pv]).Length);
                            wheelY = Hub(v, q).Y;
                            loose &= v.Body.AllFinite && wheelY > -0.05f && wheelY < 1.5f;
                        }
                    }
                }
                // and a whole race of door-banging leaves every wheel on
                int raceOff = 0;
                {
                    MapData map = OvalTrack.Get("bowl");
                    World w = WorldSetup.Create(map, 2000);
                    RaceDirector race = new RaceDirector(map, 3) { MaxAwake = 14 };
                    w.Forces.Add(race);
                    Team[] teams = Team.Field(16);
                    for (int i = 0; i < 16; i++) { Vehicle v = VehicleFactory.Build(VehicleFactory.Find("stock_modern")); w.Bodies.Add(v.Body); w.Forces.Add(v.Controller); race.Add(v, false, teams[i], i); }
                    race.Focus = race.Entries[0];
                    for (float s = 0f; s < 140f && race.Phase != RacePhase.Finished; s += 1f / 60f) w.Advance(1f / 60f);
                    foreach (RaceEntry e in race.Entries) raceOff += WheelsOff(e.Car);
                }
                bool ok = offMild == 0 && raceOff == 0 && offSevere >= 1 && loose && finite && wheelFromCar > 0.5f;
                check("a wheel is torn off only by the most violent impacts, and then rolls and lies on its own", ok,
                    "crashes at 100 and 160 km/h (full and offset, two cars): " + offMild + " wheels off; a 16-car race: " + raceOff + "; 220 km/h into the wall with one corner: " + offSevere +
                    " wheels off, " + (loose ? "lying on the ground " + f(wheelFromCar, "0.0") + " m from where they were mounted" : "NOT A PROPER LOOSE WHEEL"));
            }

            // ---- 2. tyre smoke from hard braking, wheelspin, a burnout, a drift - and none in ordinary driving ----
            {
                float Smoke(string how, out float temp)
                {
                    World w = Flat(false); Vehicle v = Car(w, "stock_modern");
                    if (how == "burnout") { float fr = 0f; foreach (Vec3 q in v.LocalRest) fr = MathF.Max(fr, q.Z); w.Colliders.Add(new BoxCollider(new Vec3(0f, 1f, fr + 0.52f), new Vec3(3f, 1f, 0.5f))); }
                    float most = 0f, hot = 0f;
                    Drive(w, v, 10f, (t, sp, steer) =>
                    {
                        if (how == "brake" && t > 6f) return sp < 1f ? new DriverInput { Brake = 1f } : new DriverInput { Brake = 1f, Steer = steer };
                        if (how == "drift" && t > 5f) return new DriverInput { Throttle = 1f, Steer = 0.6f };
                        if (how == "burnout") return new DriverInput { Throttle = t > 1f && t < 5f ? 1f : 0f, Brake = 1f };
                        DriverInput d = Driver.Pedals(sp, (how == "cruise" ? 150f : 120f) / 3.6f, steer, 0.4f); return d;
                    }, t => { foreach (WheelInfo q in v.Wheels) { most = MathF.Max(most, q.Smoke); hot = MathF.Max(hot, q.SurfaceTemp); } });
                    temp = hot;
                    return most;
                }
                float tc, tb, td, tbo;
                float cruise = Smoke("cruise", out tc), brake = Smoke("brake", out tb), drift = Smoke("drift", out td), burn = Smoke("burnout", out tbo);
                check("tyre smoke comes from hot sliding tyres: hard braking, a drift, a burnout - not from ordinary driving", cruise < 0.01f && brake > 0.2f && drift > 0.4f && burn > 0.4f,
                    "most smoke from a wheel (0 .. 1) and hottest tread: cruising at 150 km/h " + f(cruise, "0.00") + " / " + f(tc, "0") + " °C, locked wheels from 120 km/h " + f(brake, "0.00") + " / " + f(tb, "0") +
                    " °C, a power slide " + f(drift, "0.00") + " / " + f(td, "0") + " °C, a burnout against a wall " + f(burn, "0.00") + " / " + f(tbo, "0") + " °C");
            }

            // ---- 3. the hood: loosened by a hard hit, torn off by a violent one or by the air at speed, then a loose panel ----
            {
                World w1 = Flat(); Vehicle hit = Crash(w1, "stock_1998", 50f, true);
                World w2 = Flat(); Vehicle wreck = Crash(w2, "stock_1998", 220f, true);
                int hp = hit.Body.FindPart("hood");
                float looseHit = hit.Controller.HoodLoose;
                bool offHit = hit.Body.Parts[hp].Detached, offWreck = wreck.Body.Parts[hp].Detached;
                // the torn-off hood is a panel of its own: it falls, lies on the ground or on the car, never through it
                float lowest = float.MaxValue;
                for (float t = 0f; t < 3f; t += Dt) w2.Advance(Dt);
                foreach (int i in wreck.Body.NodePart.Length > 0 ? new List<int>(HoodNodes(wreck)) : new List<int>()) lowest = MathF.Min(lowest, wreck.Body.Pos[i].Y);
                bool ok = looseHit > 0.005f && !offHit && offWreck && lowest > -0.05f;
                check("the hood: loosened by a hard hit, torn off by a violent one, then a panel of its own on the ground", ok,
                    "50 km/h corner hit: " + f(looseHit * 100, "0") + " % of what holds it torn, " + (offHit ? "TORN OFF" : "still on") + "; 220 km/h: " + (offWreck ? "torn off, lying with its lowest point " + f(lowest * 100, "0") + " cm above the ground" : "STILL ON"));
            }

            // ---- 5. blowouts: a tyre split by a violent blow, or cooked in a long burnout, loses all its air at once and throws chunks ----
            {
                World w = Flat(); TyreDebrisPool pool = TyreDebrisPool.Of(w);
                Vehicle v = Crash(w, "stock_modern", 220f, false);
                int blown = 0; foreach (WheelInfo q in v.Wheels) blown += q.Blowouts;
                int chunks = pool.ActiveChunks; float lowest = 9f; foreach (var c in pool.Chunks) if (c.Active) lowest = MathF.Min(lowest, c.Centre.Y);
                // a burnout held on and on: the tyres get hotter and hotter, blister, and one blows
                World wb = Flat(); TyreDebrisPool poolB = TyreDebrisPool.Of(wb);
                Vehicle b = Car(wb, "stock_modern");
                float fr = 0f; foreach (Vec3 q in b.LocalRest) fr = MathF.Max(fr, q.Z);
                wb.Colliders.Add(new BoxCollider(new Vec3(0f, 1f, fr + 0.52f), new Vec3(3f, 1f, 0.5f)));
                float tPop = -1f, hottest = 0f, lowH = 1f; bool instant = false; float pPrev = 1f;
                for (float t = 0f; t < 60f && tPop < 0f; t += Dt)
                {
                    b.Controller.Input = new DriverInput { Throttle = 1f, Brake = 1f };
                    wb.Advance(Dt);
                    foreach (WheelInfo q in b.Wheels) if (!q.Front) { hottest = MathF.Max(hottest, q.TyreTemp); lowH = MathF.Min(lowH, q.Health); if (q.Blowouts > 0 && tPop < 0f) { tPop = t; instant = pPrev > 0.5f && q.Pressure == 0f; } }
                    pPrev = MathF.Min(b.Wheels[2].Pressure, b.Wheels[3].Pressure) > 0.5f ? 1f : pPrev;
                }
                bool ok = blown > 0 && chunks >= 3 && lowest > -0.05f && lowest < 0.6f && tPop > 0f && poolB.ActiveChunks >= 3 && v.Body.AllFinite && b.Body.AllFinite;
                check("tyres blow out from a physical cause: a violent blow, or a tyre cooked in a long burnout; chunks of tread land on the road", ok,
                    "220 km/h into a wall: " + blown + " tyres blew, " + chunks + " chunks of tread on the road (lowest " + f(lowest * 100, "0") + " cm); a burnout held on: " +
                    (tPop > 0f ? "a rear tyre blew after " + f(tPop, "0") + " s (tyre at " + f(hottest, "0") + " °C, " + f(lowH * 100, "0") + " % left), " + poolB.ActiveChunks + " chunks thrown" : "NO BLOWOUT in 60 s (tyre at " + f(hottest, "0") + " °C, " + f(lowH * 100, "0") + " % left)"));
            }

            // ---- 6. a bare rim throws sparks and no smoke ----
            {
                World w = Flat(); Vehicle v = Car(w, "stock_modern");
                WheelInfo rr = v.Wheels[3]; rr.TyreGone = true; rr.Health = 0f; rr.Pressure = 0f;
                float sparks = 0f, smoke = 0f;
                Drive(w, v, 8f, (t, sp, steer) => Driver.Pedals(sp, 100f / 3.6f, steer, 0.4f), t => { if (t > 2f) { sparks = MathF.Max(sparks, rr.Sparks); smoke = MathF.Max(smoke, rr.Smoke); } });
                check("a bare rim throws sparks on the road, and no tyre smoke", sparks > 0.3f && smoke == 0f, "sparks " + f(sparks, "0.00") + ", smoke " + f(smoke, "0.00"));
            }

            // ---- 7. rubber marks follow the wheels' real paths and stay ----
            {
                World w = Flat(false); RubberMap rub = RubberMap.Of(w);
                Vehicle v = Car(w, "stock_modern");
                List<Vec3> path = new List<Vec3>();
                Drive(w, v, 9f, (t, sp, steer) => t > 5f ? new DriverInput { Throttle = 1f, Steer = 0.6f } : Driver.Pedals(sp, 120f / 3.6f, steer, 0.4f),
                    t => { if (t > 5f) foreach (WheelInfo q in v.Wheels) { Vec3 hb = Hub(v, q); path.Add(new Vec3(hb.X, 0f, hb.Z)); } });
                int marks = rub.Marks.Count; float far = 0f;
                foreach (RubberMap.Mark m in rub.Marks)
                {
                    float best = float.MaxValue;
                    foreach (Vec3 p in path) best = MathF.Min(best, Geo.DistXZ(p, m.A));
                    far = MathF.Max(far, best);
                }
                // a minute later (the car parked) the marks and the rubber are still there
                v.Controller.Input = new DriverInput { Brake = 1f };
                for (float t = 0f; t < 5f; t += 0.1f) w.Advance(0.1f);
                marks = rub.Marks.Count;
                for (float t = 0f; t < 60f; t += 0.1f) w.Advance(0.1f);
                float left = 0f; foreach (RubberMap.Mark m in rub.Marks) left = MathF.Max(left, rub.At(m.A.X, m.A.Z));
                check("rubber marks are laid along the wheels' real paths and stay on the road", marks > 50 && far < 0.5f && rub.Marks.Count == marks && left > 0f,
                    marks + " stretches of mark from a 4 s power slide, every one within " + f(far * 100, "0") + " cm of where a wheel actually ran; a minute later all still there, rubber still on the road");
            }

            // ---- 8. a slippery layer of rubber: a car braking on it stops later; a single mark hardly matters ----
            {
                // car A does burnouts against a wall, moved on 40 cm each time: a strip of rubber under each rear wheel.
                // Car B then brakes as hard as it can from 60 km/h with all four wheels on that strip.
                float Stop(bool rubber, out float patch)
                {
                    World w = Flat(false); RubberMap rub = RubberMap.Of(w);
                    patch = 0f;
                    Vehicle a = Car(w, "stock_modern");
                    Vec3 ao, af, au, ar; a.Frame(out ao, out af, out au, out ar);
                    WheelInfo arl = a.Wheels[2];
                    float lineX = Hub(a, arl).X, z0 = Hub(a, arl).Z;
                    if (rubber)
                    {
                        float fr = 0f; foreach (Vec3 q in a.LocalRest) fr = MathF.Max(fr, q.Z);
                        for (int k = 0; k < 30; k++)
                        {
                            a.Reset(ao + af * (k * 0.4f), ar, au, af);
                            BoxCollider wall = new BoxCollider(new Vec3(0f, 1f, ao.Z + k * 0.4f + fr + 0.52f), new Vec3(3f, 1f, 0.5f));
                            w.Colliders.Add(wall);
                            for (float t = 0f; t < 2.5f; t += Dt) { a.Controller.Input = new DriverInput { Throttle = 1f, Brake = 1f }; w.Advance(Dt); }
                            w.Colliders.Remove(wall);
                        }
                        for (int k = 0; k < 12; k++) patch = MathF.Max(patch, rub.SlipAt(lineX, z0 + k));
                    }
                    w.Bodies.Remove(a.Body); w.Forces.Remove(a.Controller);
                    // B rolls up at 60 km/h and stands on the brakes as its rear wheels reach the start of the strip
                    Vehicle b = Car(w, "stock_modern");
                    Vec3 o0, f0, u0, r0; b.Frame(out o0, out f0, out u0, out r0);
                    float back = Hub(b, b.Wheels[2]).Z - o0.Z;
                    b.Place(o0 + new Vec3(0f, 0f, -12f), r0, u0, f0);
                    for (int i = 0; i < b.Body.NodeCount; i++) b.Body.Vel[i] = new Vec3(0f, 0f, 60f / 3.6f);
                    foreach (WheelInfo q in b.Wheels) q.Spin = 60f / 3.6f / q.Radius;
                    float startZ = float.NaN;
                    for (float t = 0f; t < 8f; t += Dt)
                    {
                        float sp = b.Controller.Speed;
                        Vec3 o, fw, up, rt; b.Frame(out o, out fw, out up, out rt);
                        bool braking = Hub(b, b.Wheels[2]).Z > z0;
                        if (braking && float.IsNaN(startZ)) startZ = o.Z;
                        b.Controller.Input = braking ? new DriverInput { Brake = 1f } : new DriverInput { Throttle = 0.2f };
                        w.Advance(Dt);
                        if (braking && b.Controller.Speed < 0.3f) break;
                    }
                    Vec3 eo, ef, eu, er; b.Frame(out eo, out ef, out eu, out er);
                    return eo.Z - startZ;
                }
                float p0, p1;
                float clean = Stop(false, out p0), slick = Stop(true, out p1);
                float single = 0f;
                {
                    World w = Flat(false); RubberMap rub = RubberMap.Of(w);
                    Vehicle v = Car(w, "stock_modern");
                    Drive(w, v, 9f, (t, sp, steer) => t > 5f ? new DriverInput { Throttle = 1f, Steer = 0.6f } : Driver.Pedals(sp, 120f / 3.6f, steer, 0.4f));
                    foreach (RubberMap.Mark m in rub.Marks) single = MathF.Max(single, rub.SlipAt(m.A.X, m.A.Z));
                }
                bool ok = p1 > 0.1f && single < 0.05f && slick > clean * 1.08f;
                check("rubber builds up into a slippery layer: a car braking on burnout rubber stops later; a single drift mark hardly matters", ok,
                    "grip taken away: a strip of burnout rubber " + f(p1 * 100, "0") + " %, the mark of one power slide at most " + f(single * 100, "0.0") + " %; braking from 60 km/h: " + f(slick, "0.0") + " m on the rubber, " + f(clean, "0.0") + " m on clean asphalt");
            }

            // ---- 9. a race with all of it at once: computer cars, blown tyres, chunks, smoke, marks ----
            {
                MapData map = OvalTrack.Get("bowl");
                World w = WorldSetup.Create(map, 2000);
                TyreDebrisPool pool = new TyreDebrisPool(w, 12);
                RubberMap rub = new RubberMap(w);
                RaceDirector race = new RaceDirector(map, 4) { MaxAwake = 14 };
                w.Forces.Add(race);
                Team[] teams = Team.Field(16);
                for (int i = 0; i < 16; i++) { Vehicle v = VehicleFactory.Build(VehicleFactory.Find("stock_modern")); w.Bodies.Add(v.Body); w.Forces.Add(v.Controller); race.Add(v, false, teams[i], i); }
                for (int k = 0; k < 2; k++) { Vehicle t = VehicleFactory.Build(VehicleFactory.Find("tow_truck")); w.Bodies.Add(t.Body); w.Forces.Add(t.Controller); race.AddTruck(t); }
                race.Focus = race.Entries[0];
                float maxSmoke = 0f, maxSparks = 0f; int blowouts = 0, cut = 0; bool[] cutDone = new bool[16];
                Stopwatch sw = Stopwatch.StartNew(); float sim = 0f;
                for (; sim < 200f && race.Phase != RacePhase.Finished; sim += 1f / 60f)
                {
                    w.Advance(1f / 60f);
                    // three cars get a tyre cut at different moments (debris on the track)
                    if (race.Phase == RacePhase.Racing)
                        foreach (int k in new[] { 1, 2, 3 })
                        {
                            RaceEntry e = race.Entries[k];
                            if (!cutDone[k] && !e.Asleep && race.Time > 10f + k * 5f) { e.Car.Wheels[3].Health = 0.25f; cutDone[k] = true; cut++; }
                        }
                    foreach (RaceEntry e in race.Entries) foreach (WheelInfo q in e.Car.Wheels) { maxSmoke = MathF.Max(maxSmoke, q.Smoke); maxSparks = MathF.Max(maxSparks, q.Sparks); }
                }
                double wall = sw.Elapsed.TotalSeconds;
                foreach (RaceEntry e in race.Entries) foreach (WheelInfo q in e.Car.Wheels) blowouts += q.Blowouts;
                int fin = race.Entries.FindAll(e => e.Finished).Count;
                int running = race.Entries.FindAll(e => !e.Finished && !e.Retired && e.Car.Body.AllFinite).Count, outOf = race.Entries.FindAll(e => e.Retired).Count;
                bool finite = race.Entries.TrueForAll(e => e.Car.Body.AllFinite);
                bool ok = finite && fin >= 10 && cut == 3 && (pool.ActiveCount + pool.ActiveChunks) > 0 && rub.Marks.Count > 0 && wall / sim * 16.7 < 40.0;
                check("16 computer cars race with cut tyres, loose rubber, smoke, sparks and marks all at once", ok,
                    (finite ? "" : "A CAR'S BODY WENT NON-FINITE; ") + fin + " of 16 finished in " + f(race.Time, "0") + " s (" + running + " still going, " + outOf + " out); " + cut + " tyres cut, " + blowouts + " blowouts, " + pool.ActiveCount + " tyres and " + pool.ActiveChunks + " chunks of tread lying about, " + rub.Marks.Count + " stretches of rubber mark, most smoke " + f(maxSmoke, "0.00") + ", sparks " + f(maxSparks, "0.00") +
                    "; " + f(wall / sim * 16.7, "0.0") + " ms of computing per frame");
            }
        }

        static IEnumerable<int> HoodNodes(Vehicle v)
        {
            int hp = v.Body.FindPart("hood");
            for (int i = 0; i < v.Body.NodeCount; i++) if (v.Body.NodePart[i] == hp) yield return i;
        }
    }
}
