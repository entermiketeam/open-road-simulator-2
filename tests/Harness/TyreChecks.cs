using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>Tyres: progressive damage, the bare rim, loose tyres rolling, cars running into them, the same for the computer drivers.</summary>
    public static class TyreChecks
    {
        const float Dt = 1f / 600f;

        static World Flat(int tyres = 6)
        {
            World w = new World();
            w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.8f });
            if (tyres > 0) new TyreDebrisPool(w, tyres);
            return w;
        }

        static Vehicle Car(World w, string id)
        {
            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
            w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
            return v;
        }

        static Vec3 Hub(Vehicle v, WheelInfo w) { return (v.Body.Pos[w.Inner] + v.Body.Pos[w.Outer]) * 0.5f; }

        /// <summary>Straight down the road at a held speed, steering along the starting line; <paramref name="each"/> runs after every step.</summary>
        static void Drive(World w, Vehicle v, float kmh, float seconds, Func<float, bool> each = null, float steerOffset = 0f)
        {
            Vec3 o0, f0, u0, r0; v.Frame(out o0, out f0, out u0, out r0);
            for (float t = 0f; t < seconds; t += Dt)
            {
                float sp = v.Controller.Speed;
                Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
                float steer = Driver.SteerTo(v, o0 + r0 * steerOffset + f0 * (Vec3.Dot(o - o0, f0) + 30f + MathF.Max(0f, sp)), sp);
                v.Controller.Input = Driver.Pedals(sp, kmh / 3.6f, steer, 0.4f);
                w.Advance(Dt);
                if (each != null && !each(t)) break;
            }
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 19. Tyres, rims and loose tyres ==");

            // ---- 0. ordinary driving does not hurt a tyre; a hard landing does, in proportion ----
            {
                World w = Flat(); Vehicle v = Car(w, "stock_modern");
                Drive(w, v, 150f, 10f);
                float worst = 1f; foreach (WheelInfo q in v.Wheels) worst = MathF.Min(worst, q.Health);
                float[] after = new float[3]; int k = 0;
                foreach (float drop in new[] { 0.3f, 1.2f, 3.0f })
                {
                    World wd = Flat(); Vehicle d = Car(wd, "stock_modern");
                    Vec3 o, fw, up, rt; d.Frame(out o, out fw, out up, out rt);
                    d.Place(o + new Vec3(0f, drop, 0f), rt, up, fw);
                    d.Controller.Parked = true;
                    wd.Advance(2.5f);
                    float h = 1f; foreach (WheelInfo q in d.Wheels) h = MathF.Min(h, q.Health);
                    after[k++] = h;
                }
                check("tyres wear from what happens to them: none from driving, more from a harder landing", worst > 0.99f && after[0] > 0.98f && after[1] <= after[0] && after[2] < after[1] && after[2] < 0.95f,
                    "10 s at 150 km/h: worst tyre " + f(worst * 100, "0") + " %; dropped flat from 0.3 / 1.2 / 3 m: worst tyre " + f(after[0] * 100, "0") + " / " + f(after[1] * 100, "0") + " / " + f(after[2] * 100, "0") + " %");
            }

            // ---- 1. a cut tyre: leaks, goes flat, shreds, comes off and leaves the bare rim - step by step, never back ----
            {
                World w = Flat(); TyreDebrisPool pool = TyreDebrisPool.Of(w);
                Vehicle v = Car(w, "stock_modern");
                WheelInfo rl = v.Wheels[2];
                float tCut = -1f, tFlat = -1f, tGone = -1f, lastH = 1f, lastP = 1f, sep = 0f;
                bool monotonic = true, debrisAtGone = false; int stage = 0, backwards = 0; float speedOnRim = 0f;
                Drive(w, v, 100f, 30f, t =>
                {
                    if (tCut < 0f && t > 6f) { rl.Health = 0.55f; tCut = t; lastH = rl.Health; }    // a cut from a piece of debris
                    if (tCut < 0f) return true;
                    if (rl.Health > lastH + 1e-6f || rl.Pressure > lastP + 1e-6f) monotonic = false;
                    lastH = rl.Health; lastP = rl.Pressure;
                    int s = rl.TyreGone ? 3 : rl.Pressure < 0.5f ? 2 : 1;
                    if (s < stage) backwards++;
                    stage = Math.Max(stage, s);
                    if (tFlat < 0f && s >= 2) tFlat = t;
                    if (tGone < 0f && s == 3) { tGone = t; debrisAtGone = pool.ActiveCount == 1; }
                    if (tGone > 0f && t < tGone + 1f && pool.ActiveCount > 0) sep = MathF.Max(sep, (pool.Tyres[0].Centre - Hub(v, rl)).Length);
                    if (tGone > 0f && t > tGone + 4f) { speedOnRim = v.Controller.Speed; return false; }
                    return true;
                });
                bool ok = tFlat > tCut && tGone > tFlat && monotonic && backwards == 0 && debrisAtGone && sep > 0.4f && rl.TyreGone && !rl.RimBroken && rl.RimHealth > 0.8f && speedOnRim > 70f / 3.6f && v.Body.AllFinite;
                check("a cut stock-car tyre leaks, goes flat, shreds and comes off, leaving the bare rim", ok,
                    "cut at " + f(tCut, "0.0") + " s (100 km/h), flat after " + f(tFlat - tCut, "0.0") + " s, off the rim after " + f(tGone - tCut, "0.0") + " s; structure and air only ever went down" + (monotonic && backwards == 0 ? "" : " - NOT MONOTONIC") +
                    "; the loose tyre " + (debrisAtGone ? "appeared as a body of its own and got " + f(sep, "0.0") + " m clear of the hub" : "DID NOT APPEAR") + "; rim " + f(rl.RimHealth * 100, "0") + " %, the car still doing " + f(speedOnRim * 3.6f, "0") + " km/h 4 s later");
            }

            // ---- 2. on a bare rim the car still drives, with clearly less grip ----
            {
                float[] brake = new float[2], lat = new float[2], top = new float[2];
                for (int pass = 0; pass < 2; pass++)
                {
                    World w = Flat(0); Vehicle v = Car(w, "stock_1998");
                    if (pass == 1) { v.Wheels[0].TyreGone = true; v.Wheels[0].Health = 0f; v.Wheels[0].Pressure = 0f; }   // the front-left rubber gone
                    Drive(w, v, 100f, 8f, t => { top[pass] = MathF.Max(top[pass], v.Controller.Speed); return true; });
                    float v0 = v.Controller.Speed, t0 = 0f;
                    for (; t0 < 10f && v.Controller.Speed > 5f; t0 += Dt) { v.Controller.Input = new DriverInput { Brake = 1f }; w.Advance(Dt); }
                    brake[pass] = (v0 - v.Controller.Speed) / t0 / 9.81f;
                    // a tight circle at 70 km/h
                    World w2 = Flat(0); Vehicle c = Car(w2, "stock_1998");
                    if (pass == 1) { c.Wheels[0].TyreGone = true; c.Wheels[0].Health = 0f; c.Wheels[0].Pressure = 0f; }
                    Drive(w2, c, 70f, 5f);
                    // the sideways pull it holds round the circle, on average (a single step's peak is a jolt, not grip)
                    float sum = 0f; int n = 0;
                    for (float t = 0f; t < 6f; t += Dt)
                    {
                        c.Controller.Input = Driver.Pedals(c.Controller.Speed, 70f / 3.6f, 0.45f, 0.4f);
                        Vec3 v1 = (c.Body.Vel[c.RefFront] + c.Body.Vel[c.RefRear]) * 0.5f;
                        w2.Advance(Dt);
                        Vec3 v2 = (c.Body.Vel[c.RefFront] + c.Body.Vel[c.RefRear]) * 0.5f;
                        if (t > 2f) { float sp = v2.Length; float yawRate = (v2.Length > 1f && v1.Length > 1f) ? MathF.Acos(Math.Clamp(Vec3.Dot(v1.Normalized, v2.Normalized), -1f, 1f)) / Dt : 0f; sum += sp * yawRate / 9.81f; n++; }
                    }
                    lat[pass] = sum / Math.Max(1, n);
                }
                bool ok = top[1] > 90f / 3.6f && brake[1] < brake[0] * 0.95f && lat[1] < lat[0] * 0.97f && brake[1] > 0.3f;
                check("a car on a bare front rim still drives, but brakes and corners with clearly less grip", ok,
                    "full tyres: braking " + f(brake[0], "0.00") + " g, cornering " + f(lat[0], "0.00") + " g; front-left on its rim: up to " + f(top[1] * 3.6f, "0") + " km/h, braking " + f(brake[1], "0.00") + " g, cornering " + f(lat[1], "0.00") + " g");
            }

            // ---- 3. a loose tyre rolls on its own, keeps going, and is still there long after ----
            {
                World w = Flat(); TyreDebrisPool pool = TyreDebrisPool.Of(w);
                Vehicle v = Car(w, "stock_modern");
                WheelInfo fl = v.Wheels[0];
                fl.Spin = 15f / fl.Radius;
                // well away from the car, rolling at 54 km/h
                var t = pool.Spawn(null, fl, new Vec3(30f, fl.Radius, 0f), new Vec3(0f, 0f, 15f), new Vec3(1f, 0f, 0f), new Vec3(0f, 0f, 1f));
                Vec3 start = t.Centre; float upright = 1f, spinRatio = 0f; float dist3 = 0f; int samples = 0;
                for (float s = 0f; s < 60f; s += Dt * 10f)
                {
                    w.Advance(Dt * 10f);
                    SoftBody b = t.Body;
                    Vec3 axis = (b.Pos[0] - b.Pos[TyreDebrisPool.Segments]).Normalized;    // tread ring 0 to ring 1
                    if (s < 3f) upright = MathF.Min(upright, 1f - MathF.Abs(axis.Y));
                    if (s > 0.5f && s < 2.5f)
                    {
                        // the top of the tyre moves at about twice the speed of its centre when it rolls
                        Vec3 vc = Vec3.Zero; for (int i = 0; i < 2 * TyreDebrisPool.Segments; i++) vc = vc + b.Vel[i]; vc = vc * (1f / (2 * TyreDebrisPool.Segments));
                        int top = 0; for (int i = 0; i < TyreDebrisPool.Segments; i++) if (b.Pos[i].Y > b.Pos[top].Y) top = i;
                        if (vc.Length > 1f) { spinRatio += b.Vel[top].Length / vc.Length; samples++; }
                    }
                    if (s < 3f) dist3 = Geo.DistXZ(t.Centre, start);
                }
                spinRatio /= Math.Max(1, samples);
                bool ok = dist3 > 25f && upright > 0.8f && spinRatio > 1.6f && spinRatio < 2.4f && t.Active && t.Body.AllFinite && t.Body.Frozen;
                check("a loose tyre rolls on its own, then lies still, and stays there", ok,
                    "rolled " + f(dist3, "0") + " m in 3 s, upright (axle within " + f(MathF.Acos(upright) * 57.3f, "0") + " deg of level), top of the tyre moving " + f(spinRatio, "0.00") + " x as fast as its centre (rolling: 2); after 60 s " +
                    (t.Active ? "still there, " + f(Geo.DistXZ(t.Centre, start), "0") + " m from where it started, " + (t.Body.Frozen ? "asleep" : "awake") : "GONE"));
            }

            // ---- 4. a sliding car runs over its own tyre: the wheel climbs it, the car is thrown off line ----
            foreach (float yaw in new[] { 0f, 20f })
            {
                float[] Trace(bool withTyre, out Vec3 end, out float heading, out float moved)
                {
                    World w = Flat(); TyreDebrisPool pool = TyreDebrisPool.Of(w);
                    Vehicle v = Car(w, "stock_modern");
                    Vec3 o0, f0, u0, r0; v.Frame(out o0, out f0, out u0, out r0);
                    float a = yaw * MathF.PI / 180f;
                    Vec3 dir = new Vec3(MathF.Sin(a), 0f, MathF.Cos(a));
                    v.Place(o0, new Vec3(dir.Z, 0f, -dir.X), Vec3.Up, dir);
                    for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = new Vec3(0f, 0f, 60f / 3.6f);
                    foreach (WheelInfo q in v.Wheels) q.Spin = 60f / 3.6f * MathF.Cos(a) / q.Radius;
                    WheelInfo fl = v.Wheels[0];
                    Vec3 hub = Hub(v, fl), tyre0 = Vec3.Zero;
                    if (withTyre)
                    {
                        // its own front-left tyre, come off a moment ago and lying in the path of that wheel, under the nose
                        var t = pool.Spawn(v, fl, new Vec3(hub.X, 0.2f, hub.Z + 0.75f), Vec3.Zero, new Vec3(0f, 1f, 0f), new Vec3(1f, 0f, 0f));
                        t.FreeOf = 0; tyre0 = t.Centre;
                    }
                    List<float> trace = new List<float>(); moved = 0f;
                    for (float t = 0f; t < 2.5f; t += Dt)
                    {
                        v.Controller.Input = new DriverInput { Brake = 0.2f };
                        w.Advance(Dt);
                        foreach (WheelInfo q in v.Wheels) trace.Add(Hub(v, q).Y);
                        if (withTyre) moved = MathF.Max(moved, Geo.DistXZ(pool.Tyres[0].Centre, tyre0));
                    }
                    Vec3 o, fw, up, rt; v.Frame(out o, out fw, out up, out rt);
                    end = o; heading = MathF.Atan2(fw.X, fw.Z) * 57.3f;
                    return trace.ToArray();
                }
                Vec3 e0, e1; float h0, h1, m0, m1;
                float[] clear = Trace(false, out e0, out h0, out m0), over = Trace(true, out e1, out h1, out m1);
                float lift = 0f; for (int i = 0; i < Math.Min(clear.Length, over.Length); i++) lift = MathF.Max(lift, over[i] - clear[i]);
                float off = Geo.DistXZ(e0, e1), turn = MathF.Abs(h1 - h0);
                bool ok = lift > 0.05f && (off > 0.5f || turn > 2f) && m1 > 0.5f;
                check("a car " + (yaw > 0f ? "sliding " + f(yaw, "0") + " deg sideways" : "") + (yaw > 0f ? " " : "") + "at 60 km/h runs over its own loose tyre: the wheel climbs it and the car is knocked off line", ok,
                    "a wheel rode up to " + f(lift * 100, "0") + " cm higher than on the clear road, the car ended " + f(off, "0.0") + " m away from where it would have, turned " + f(turn, "0.0") + " deg more; the tyre was shoved " + f(m1, "0.0") + " m");
            }

            // ---- 5. the computer drivers: the same tyres, the same damage; a cut tyre sends the driver to the pits ----
            {
                MapData map = OvalTrack.Get("bowl");
                World w = WorldSetup.Create(map, 2000);
                new TyreDebrisPool(w, 8);
                RaceDirector race = new RaceDirector(map, 8) { MaxAwake = 14 };
                w.Forces.Add(race);
                Team[] teams = Team.Field(6);
                for (int i = 0; i < 6; i++)
                {
                    Vehicle v = VehicleFactory.Build(VehicleFactory.Find("stock_1998"));
                    w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                    race.Add(v, false, teams[i], i);
                }
                for (int k = 0; k < 2; k++) { Vehicle t = VehicleFactory.Build(VehicleFactory.Find("tow_truck")); w.Bodies.Add(t.Body); w.Forces.Add(t.Controller); race.AddTruck(t); }
                race.Focus = race.Entries[0];
                RaceEntry victim = race.Entries[3];
                WheelInfo tyre = victim.Car.Wheels[3];
                float tCut = -1f, tSeen = -1f, tFixed = -1f, minP = 1f; bool gone = false, finite = true; int stops = 0;
                for (float sim = 0f; sim < 200f; sim += 1f / 60f)
                {
                    w.Advance(1f / 60f);
                    if (tCut < 0f && race.Phase == RacePhase.Racing && race.Time > 12f && !victim.Asleep) { tyre.Health = 0.7f; tCut = race.Time; stops = victim.Stops; }   // a slow puncture
                    if (tCut > 0f && tSeen < 0f && victim.TyrePit) tSeen = race.Time;
                    if (tCut > 0f && tFixed < 0f) { minP = MathF.Min(minP, tyre.Pressure); gone |= tyre.TyreGone; }
                    if (tCut > 0f && tFixed < 0f && victim.Stops > stops) tFixed = race.Time;
                    if (!victim.Car.Body.AllFinite) { finite = false; break; }
                    if (tFixed > 0f && race.Time > tFixed + 3f) break;
                }
                bool ok = finite && tSeen > 0f && tFixed > 0f && tyre.Health >= 0.999f && tyre.Pressure >= 0.999f && !tyre.TyreGone;
                check("a computer car with a slow puncture: the same leak, the driver notices and pits for new tyres", ok,
                    "puncture at " + f(tCut, "0.0") + " s, noticed at " + f(tSeen, "0.0") + " s, air down to " + f(minP * 100, "0") + " %" + (gone ? " and the tyre came off" : "") + ", new tyres fitted at " + f(tFixed, "0.0") + " s (" + f(tFixed - tCut, "0") + " s later)");
            }

            // ---- 6. many loose tyres at once ----
            {
                double Cost(int loose, out int asleep)
                {
                    World w = Flat(12); TyreDebrisPool pool = TyreDebrisPool.Of(w);
                    List<Vehicle> cars = new List<Vehicle>();
                    for (int i = 0; i < 4; i++)
                    {
                        Vehicle v = Car(w, "stock_modern");
                        Vec3 o, fw, up, rt; v.Frame(out o, out fw, out up, out rt);
                        v.Place(o + rt * (i * 4f), rt, up, fw);
                        cars.Add(v);
                    }
                    WheelInfo q = cars[0].Wheels[0];
                    for (int i = 0; i < loose; i++) { q.Spin = (8f + i) / q.Radius; pool.Spawn(null, q, new Vec3(-20f - (i % 4) * 3f, q.Radius, (i / 4) * 6f), new Vec3(0f, 0f, 8f + i), new Vec3(1f, 0f, 0f), new Vec3(0f, 0f, 1f)); }
                    foreach (Vehicle v in cars) v.Controller.Input = new DriverInput { Throttle = 0.3f };
                    w.Advance(0.5f);
                    Stopwatch sw = Stopwatch.StartNew();
                    w.Advance(3f);
                    double ms = sw.Elapsed.TotalMilliseconds / 3.0;
                    w.Advance(57f);
                    asleep = loose - pool.AwakeCount;
                    return ms;
                }
                int a0, a12;
                double none = Cost(0, out a0), twelve = Cost(12, out a12);
                check("twelve loose tyres at once cost little, and go to sleep once they lie still", twelve < none * 1.6 + 30 && a12 >= 10,
                    "4 cars: " + f(none, "0") + " ms of computing per simulated second with no loose tyres, " + f(twelve, "0") + " ms with 12 rolling about; " + a12 + " of 12 asleep a minute later");
            }
        }
    }
}
