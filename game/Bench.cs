using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Game
{
    /// <summary>
    /// <c>dotnet CrashSim.Game.dll --bench speedway stock_modern 120 [field] [crash]</c>: runs a scene headless exactly the
    /// way the server does (60 ticks a second, the physics advanced by the time of a tick, a frame built for the browser
    /// every tick) and prints, second by second, where the time went: the whole tick, the soft bodies, the contacts
    /// between bodies, the race and its computer drivers, the frame for the browser, and the garbage collector.
    /// With "crash" every computer car is thrown into the one ahead at the 20 s mark, for a pile-up.
    /// </summary>
    public static class Bench
    {
        public static int Run(string[] args)
        {
            int at = Array.IndexOf(args, "--bench");
            string scenario = args.Length > at + 1 ? args[at + 1] : "speedway";
            string car = args.Length > at + 2 ? args[at + 2] : "stock_modern";
            float seconds = args.Length > at + 3 ? float.Parse(args[at + 3]) : 60f;
            int field = args.Length > at + 4 ? int.Parse(args[at + 4]) : 50;
            bool crash = Array.IndexOf(args, "crash") >= 0;
            // "nounder": the cars without their underbody parts, to see what those cost
            if (Array.IndexOf(args, "nounder") >= 0) VehicleFactory.Underbody = false;
            Session s = new Session { FieldSize = field, ManualGearbox = Environment.GetEnvironmentVariable("BENCH_DRIVE") == null };
            // BENCH_SPEED: the test speed of a crash scenario, km/h (a crash bench at 0 km/h has nothing to measure)
            float speed = float.TryParse(Environment.GetEnvironmentVariable("BENCH_SPEED"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sp) ? sp : 0f;
            s.Start(car, scenario, speed, 2000);
            World w = s.Run.World;
            Console.WriteLine("bench: " + scenario + ", " + car + ", " + s.Cars.Count + " cars, " + w.Bodies.Count + " bodies, " + seconds + " s");
            Console.WriteLine("   s | tick avg / worst ms | bodies  contacts  race+AI  cars  frame | GC gen0 gen1 gen2  pause ms | managed MB");
            const float dt = 1f / 60f;
            long f0 = w.ForceTicks, c0 = w.ContactTicks, a0 = AiTicks(s);
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            TimeSpan p0 = GC.GetTotalPauseDuration();
            double tickSum = 0, tickWorst = 0, frameSum = 0, worstAll = 0; int ticks = 0;
            double freq = Stopwatch.Frequency / 1000.0;
            for (int i = 0; i < seconds * 60; i++)
            {
                if (crash && i == 20 * 60 && s.Practice != null)
                    foreach (RaceEntry e in s.Practice.Entries)
                    {
                        if (e.Player || e.Asleep) continue;
                        Vec3 o, f, u, r; e.Car.Frame(out o, out f, out u, out r);
                        for (int n = 0; n < e.Car.Body.NodeCount; n++) e.Car.Body.Vel[n] = e.Car.Body.Vel[n] + r * (e.Grid % 2 == 0 ? 9f : -9f);
                    }
                if (i == 60 && s.Practice != null) s.SetInput(0f, 0f, 0f);
                // BENCH_DRIVE: on a free-roaming map the player floors it along the road ahead (to see the police come)
                if (s.Traffic != null && Environment.GetEnvironmentVariable("BENCH_DRIVE") != null && i % 6 == 0) BenchDrive(s, i);
                long t0 = Stopwatch.GetTimestamp();
                s.Advance(dt);
                long t1 = Stopwatch.GetTimestamp();
                s.Frame();
                long t2 = Stopwatch.GetTimestamp();
                double tick = (t2 - t0) / freq;
                if (tick > 40 && Environment.GetEnvironmentVariable("BENCH_SPEED") != null) Console.WriteLine("     slow tick at " + (i / 60f).ToString("0.00") + " s: " + tick.ToString("0") + " ms (advance " + ((t1 - t0) / freq).ToString("0") + ", frame " + ((t2 - t1) / freq).ToString("0") + "), broken beams " + s.Car.Body.BrokenBeamCount);
                tickSum += tick; frameSum += (t2 - t1) / freq; tickWorst = Math.Max(tickWorst, tick); worstAll = Math.Max(worstAll, tick); ticks++;
                if (ticks == 60)
                {
                    double forces = (w.ForceTicks - f0) / freq / 60, contacts = (w.ContactTicks - c0) / freq / 60, ai = (AiTicks(s) - a0) / freq / 60;
                    double total = tickSum / 60, frame = frameSum / 60, bodies = total - frame - forces - contacts;
                    TimeSpan p = GC.GetTotalPauseDuration();
                    Console.WriteLine(string.Format("{0,4:0} | {1,6:0.0} / {2,6:0.0}     | {3,6:0.0}  {4,7:0.0}  {5,7:0.0} {6,5:0.0}  {7,5:0.0} | {8,7} {9,4} {10,4}  {11,8:0.0} | {12,6:0}",
                        w.Time, total, tickWorst, bodies, contacts, ai, forces - ai, frame, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2,
                        (p - p0).TotalMilliseconds, GC.GetTotalMemory(false) / 1048576.0));
                    if (s.Traffic != null)
                    {
                        // how busy the roads round the player are, and what the police are doing
                        TrafficSystem t = s.Traffic; Vec3 me = (s.Car.Body.Pos[s.Car.RefFront] + s.Car.Body.Pos[s.Car.RefRear]) * 0.5f;
                        int n60 = 0, n120 = 0, n250 = 0;
                        for (int q = 0; q < t.Count; q++) { Vehicle v = t.Vehicle(q); float d = Geo.DistXZ((v.Body.Pos[v.RefFront] + v.Body.Pos[v.RefRear]) * 0.5f, me); if (d < 60f) n60++; if (d < 120f) n120++; if (d < 250f) n250++; }
                        Console.WriteLine("       traffic: " + n60 + " cars within 60 m, " + n120 + " within 120 m, " + n250 + " within 250 m; " + (t.Count - t.Sleeping) + " simulated (cap " + t.MaxAwake + "), recycled " + t.Recycled +
                            ", respawned " + t.Respawns + "; police " + t.Wanted + " heat " + t.Heat.ToString("0.00") + " nearest " + t.NearestPolice.ToString("0") + " m, limit " + (t.LimitHere * 3.6f).ToString("0") + " km/h, speed " + (s.Car.Controller.Speed * 3.6f).ToString("0"));
                    }
                    f0 = w.ForceTicks; c0 = w.ContactTicks; a0 = AiTicks(s); g0 = GC.CollectionCount(0); g1 = GC.CollectionCount(1); g2 = GC.CollectionCount(2); p0 = p;
                    tickSum = frameSum = tickWorst = 0; ticks = 0;
                }
            }
            Console.WriteLine("worst tick " + worstAll.ToString("0.0") + " ms (a tick has " + (1000.0 / 60).ToString("0.0") + " ms)");
            return 0;
        }

        static void BenchDrive(Session s, int tick)
        {
            Vehicle car = s.Car; TrafficSystem t = s.Traffic;
            Vec3 o, f, u, r; car.Frame(out o, out f, out u, out r);
            int lane, k;
            float steer = 0f;
            if (t.NearestLane(o, f, 30f, out lane, out k))
            {
                Lane l = t.Graph.Lanes[lane];
                int a = Math.Min(l.Pts.Length - 1, k + 8);
                Vec3 target = l.Pts[a];
                if (a == l.Pts.Length - 1) { var next = t.Graph.Next(l); if (next.Count > 0) target = t.Graph.Lanes[next[0]].Pts[Math.Min(3, t.Graph.Lanes[next[0]].Pts.Length - 1)]; }
                steer = Driver.SteerTo(car, target, car.Controller.Speed);
            }
            // flat out for 40 s, then stop and wait (to be pulled over)
            bool stop = tick > 60 * 40;
            float want = stop ? 0f : 40f;
            s.SetInput(car.Controller.Speed < want ? 1f : 0f, stop ? 1f : 0f, steer);
        }

        static long AiTicks(Session s) { return s.Practice != null ? s.Practice.AiTicks : 0; }
    }
}
