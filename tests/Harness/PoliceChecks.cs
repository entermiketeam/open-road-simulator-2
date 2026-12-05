using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>
    /// The town's endless traffic (a pool of cars that keeps coming back round the player), the not very bright drivers in it,
    /// and the police: a chase for speeding, being pulled over, getting away. Run without a renderer.
    /// </summary>
    public static class PoliceChecks
    {
        static Vec3 Centre(Vehicle v) { return (v.Body.Pos[v.RefFront] + v.Body.Pos[v.RefRear]) * 0.5f; }

        /// <summary>
        /// Moves the player's car along the lanes at a set speed without simulating it (frozen, carried like a sleeping traffic
        /// car): what the police see is a car on the road going that fast.
        /// </summary>
        sealed class Carrier
        {
            readonly TrafficSystem _t; readonly Vehicle _v; readonly MapData _map;
            readonly List<Vec3> _path = new List<Vec3>();
            int _lane, _cursor; float _along;
            public float Speed;
            public Carrier(TrafficSystem t, Vehicle v, MapData map, int lane, int index)
            {
                _t = t; _v = v; _map = map; _lane = lane;
                Lane l = t.Graph.Lanes[lane];
                for (int k = index; k < l.Pts.Length; k++) _path.Add(l.Pts[k]);
                v.Body.Frozen = true;
                Step(0f);
            }
            public void Step(float dt)
            {
                while (_path.Count - _cursor < 40)
                {
                    List<int> next = _t.Graph.Next(_t.Graph.Lanes[_lane]);
                    // prefer the lane that carries on most nearly straight
                    Lane last = _t.Graph.Lanes[_lane]; Vec3 d0 = (last.Pts[last.Pts.Length - 1] - last.Pts[last.Pts.Length - 2]).Normalized;
                    int best = next[0]; float bd = -2f;
                    foreach (int n in next) { Lane l = _t.Graph.Lanes[n]; float d = Vec3.Dot(d0, (l.Pts[Math.Min(3, l.Pts.Length - 1)] - l.Pts[0]).Normalized); if (d > bd) { bd = d; best = n; } }
                    _lane = best;
                    foreach (Vec3 p in _t.Graph.Lanes[_lane].Pts) _path.Add(p);
                }
                _along += Speed * dt;
                while (_cursor + 1 < _path.Count) { float seg = Geo.DistXZ(_path[_cursor], _path[_cursor + 1]); if (_along < seg) break; _along -= seg; _cursor++; }
                Vec3 a = _path[_cursor], b = _path[_cursor + 1];
                float sl = MathF.Max(1e-3f, Geo.DistXZ(a, b));
                Vec3 at = a + (b - a) * Math.Clamp(_along / sl, 0f, 1f), dir = new Vec3(b.X - a.X, 0f, b.Z - a.Z).Normalized;
                Vec3 o, r, u, f; TrafficSystem.PoseOn(_map, at.X, at.Z, dir, out o, out r, out u, out f);
                _v.Place(o, r, u, f);
                for (int i = 0; i < _v.Body.NodeCount; i++) _v.Body.Vel[i] = f * Speed;
                _v.Controller.Speed = Speed;
            }
            public Vec3 Pos { get { return Centre(_v); } }
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== Traffic everywhere, not very bright drivers, police ==");
            MapData island = IslandMap.Get();
            Stopwatch sw = Stopwatch.StartNew();

            // ---- 1. wherever the player goes, there is traffic ----
            {
                World w = WorldSetup.Create(island, 2000);
                Vehicle player = VehicleFactory.Build(VehicleFactory.Find("sedan"));
                WorldSetup.Place(player, island, island.Spawn.X, island.Spawn.Z, island.SpawnYaw);
                w.Bodies.Add(player.Body); w.Forces.Add(player.Controller);
                TrafficSystem t = new TrafficSystem(island, 4242) { Recycle = true, MaxAwake = 4, DumbShare = 0.3f, PoliceEnabled = false };
                t.Player = player; t.Everyone.Add(player);
                List<Vehicle> cars = new List<Vehicle>();
                for (int i = 0; i < 30; i++)
                {
                    Vehicle v = VehicleFactory.Build(WorldSetup.TrafficSpec(i));
                    cars.Add(v); w.Bodies.Add(v.Body); w.Forces.Add(v.Controller); t.Everyone.Add(v);
                    t.Add(v, island.Spawn);
                }
                t.Scatter(island.Spawn, new Vec3(MathF.Sin(island.SpawnYaw), 0f, MathF.Cos(island.SpawnYaw)));
                w.Forces.Insert(0, t);
                int lane, idx;
                t.NearestLane(island.Spawn, Vec3.Zero, 60f, out lane, out idx);
                Carrier carrier = new Carrier(t, player, island, lane, idx) { Speed = 14f };
                int samples = 0, minNear = int.MaxValue, sumNear = 0, maxAwake = 0;
                float driven = 0f; Vec3 last = carrier.Pos;
                for (float time = 0f; time < 150f; time += 0.05f)
                {
                    carrier.Step(0.05f);
                    w.Advance(0.05f);
                    driven += Geo.DistXZ(carrier.Pos, last); last = carrier.Pos;
                    if (time > 5f && ((int)(time / 0.05f)) % 100 == 0)
                    {
                        int near = 0;
                        foreach (Vehicle v in cars) if (Geo.DistXZ(Centre(v), carrier.Pos) < 150f) near++;
                        samples++; sumNear += near; minNear = Math.Min(minNear, near);
                        maxAwake = Math.Max(maxAwake, t.Count - t.Sleeping);
                    }
                }
                check("traffic: wherever the player drives there are cars round them", samples > 20 && minNear >= 3 && sumNear >= samples * 12 && t.Recycled >= 10,
                    "drove " + f(driven / 1000f, "0.0") + " km round the island: " + minNear + " - " + f(sumNear / (double)Math.Max(1, samples), "0.0") + " (average) of 30 cars within 150 m; " + t.Recycled + " cars came back on the roads round the player");
                check("traffic: only the nearest cars are simulated", maxAwake <= t.MaxAwake + 4,
                    "at most " + maxAwake + " of 30 simulated as soft bodies (cap " + t.MaxAwake + "); the rest drive their routes as rigid shapes");
                Console.WriteLine("    (" + f(sw.Elapsed.TotalSeconds, "0") + " s)");
            }

            // ---- 2. the drivers: some are not very bright ----
            {
                sw.Restart();
                World w = WorldSetup.Create(island, 2000);
                Vehicle player = VehicleFactory.Build(VehicleFactory.Find("pickup"));
                WorldSetup.Place(player, island, island.Spawn.X, island.Spawn.Z, island.SpawnYaw);
                w.Bodies.Add(player.Body); w.Forces.Add(player.Controller);
                player.Controller.Parked = true;
                // every car simulated (whatever its distance), most of the drivers not very bright
                TrafficSystem t = new TrafficSystem(island, 99) { DumbShare = 0.75f, PoliceEnabled = false, SleepDistance = 5000f, WakeDistance = 4900f };
                t.Player = player; t.Everyone.Add(player);
                List<Vehicle> cars = new List<Vehicle>();
                for (int i = 0; i < 14; i++)
                {
                    Vehicle v = VehicleFactory.Build(WorldSetup.TrafficSpec(i));
                    cars.Add(v); w.Bodies.Add(v.Body); w.Forces.Add(v.Controller); t.Everyone.Add(v);
                    t.Add(v, island.Spawn);
                }
                w.Forces.Insert(0, t);
                HashSet<DriverKind> kinds = new HashSet<DriverKind>();
                foreach (Vehicle v in cars) kinds.Add(t.KindOf(v));
                double[] lateral = new double[6], speed = new double[6]; int[] n = new int[6];
                int brakeChecks = 0;
                for (float time = 0f; time < 45f; time += 0.1f)
                {
                    w.Advance(0.1f);
                    foreach (Vehicle v in cars)
                    {
                        if (v.Body.Frozen) continue;
                        int k = (int)t.KindOf(v);
                        Vec3 p = Centre(v), fw = (v.Body.Pos[v.RefFront] - v.Body.Pos[v.RefRear]).Normalized;
                        int lane, idx;
                        if (!t.NearestLane(p, fw, 8f, out lane, out idx)) continue;
                        // sideways from the lane's centre line (not along it)
                        Lane ln = t.Graph.Lanes[lane];
                        Vec3 a = ln.Pts[Math.Max(0, idx - 1)], b = ln.Pts[Math.Min(ln.Pts.Length - 1, idx + 1)], ab = new Vec3(b.X - a.X, 0f, b.Z - a.Z).Normalized;
                        Vec3 ap = new Vec3(p.X - a.X, 0f, p.Z - a.Z);
                        lateral[k] += MathF.Abs(ap.X * ab.Z - ap.Z * ab.X);
                        speed[k] += MathF.Abs(v.Controller.Speed) / t.Graph.Lanes[lane].Limit; n[k]++;
                        if (k == (int)DriverKind.BrakeChecker && v.Controller.Input.Brake > 0.99f && v.Controller.Speed > 4f) brakeChecks++;
                    }
                }
                Func<DriverKind, double> lat = k => n[(int)k] > 0 ? lateral[(int)k] / n[(int)k] : double.NaN;
                Func<DriverKind, double> pace = k => n[(int)k] > 0 ? speed[(int)k] / n[(int)k] : double.NaN;
                check("traffic: some drivers are not very bright", kinds.Count >= 4,
                    "14 drivers, " + kinds.Count + " kinds: " + string.Join(", ", kinds));
                bool weaves = n[(int)DriverKind.Weaver] == 0 || lat(DriverKind.Weaver) > lat(DriverKind.Normal) + 0.15;
                bool slow = n[(int)DriverKind.Slowpoke] == 0 || pace(DriverKind.Slowpoke) < pace(DriverKind.Normal) * 0.8;
                check("traffic: they drive like it", weaves && slow && (n[(int)DriverKind.BrakeChecker] == 0 || brakeChecks > 0),
                    "off the lane's middle: calm " + f(lat(DriverKind.Normal), "0.00") + " m, weaver " + f(lat(DriverKind.Weaver), "0.00") + " m; pace (share of the limit): calm " + f(pace(DriverKind.Normal), "0.00") +
                    ", lost " + f(pace(DriverKind.Slowpoke), "0.00") + ", in a hurry " + f(pace(DriverKind.Reckless), "0.00") + "; " + brakeChecks + " samples of braking for nothing");
                Console.WriteLine("    (" + f(sw.Elapsed.TotalSeconds, "0") + " s)");
            }

            // ---- 3. the police ----
            {
                sw.Restart();
                World w = WorldSetup.Create(island, 2000);
                Vehicle player = VehicleFactory.Build(VehicleFactory.Find("coupe"));
                WorldSetup.Place(player, island, island.Spawn.X, island.Spawn.Z, island.SpawnYaw);
                w.Bodies.Add(player.Body); w.Forces.Add(player.Controller);
                TrafficSystem t = new TrafficSystem(island, 777) { Recycle = true, MaxAwake = 6, DumbShare = 0f };
                t.Player = player; t.Everyone.Add(player);
                List<Vehicle> cars = new List<Vehicle>();
                for (int i = 0; i < 10; i++)
                {
                    Vehicle v = VehicleFactory.Build(WorldSetup.TrafficSpec(i));
                    cars.Add(v); w.Bodies.Add(v.Body); w.Forces.Add(v.Controller); t.Everyone.Add(v);
                    t.Add(v, island.Spawn);
                }
                List<Vehicle> police = new List<Vehicle>();
                for (int i = 0; i < 2; i++)
                {
                    Vehicle v = VehicleFactory.Build(WorldSetup.PoliceSpec(island.Region));
                    police.Add(v); w.Bodies.Add(v.Body); w.Forces.Add(v.Controller); t.Everyone.Add(v);
                    t.AddPolice(v, island.Spawn);
                }
                w.Forces.Insert(0, t);
                // the fastest long lane on the island: the coast road
                int lane = 0; float bestLimit = 0f;
                foreach (Lane l in t.Graph.Lanes) if (l.Limit > bestLimit + 0.1f || (MathF.Abs(l.Limit - bestLimit) < 0.1f && l.Length > t.Graph.Lanes[lane].Length)) { bestLimit = l.Limit; lane = l.Index; }
                Carrier carrier = new Carrier(t, player, island, lane, 4) { Speed = 10f };
                for (float time = 0f; time < 3f; time += 0.05f) { carrier.Step(0.05f); w.Advance(0.05f); }
                bool calm = t.Wanted == WantedState.None;
                // flat out: twice the limit
                carrier.Speed = MathF.Max(bestLimit * 2f, 34f);
                float started = -1f;
                for (float time = 0f; time < 6f && started < 0f; time += 0.05f) { carrier.Step(0.05f); w.Advance(0.05f); if (t.Wanted == WantedState.Pursuit) started = time; }
                check("police: driving far too fast starts a chase", calm && started >= 0f && t.Chasing >= 1,
                    "at the limit (" + f(bestLimit * 3.6f, "0") + " km/h) nothing happens; at " + f(carrier.Speed * 3.6f, "0") + " km/h the police come after you in " + f(started, "0.0") + " s (" + t.Chasing + " car)");
                // keep going a while at a speed they can match, then stop and wait
                carrier.Speed = bestLimit * 1.25f;
                float closest = float.MaxValue; int yielded = 0;
                for (float time = 0f; time < 45f; time += 0.05f)
                {
                    carrier.Step(0.05f); w.Advance(0.05f);
                    if (t.NearestPolice >= 0f) closest = MathF.Min(closest, t.NearestPolice);
                    if (Environment.GetEnvironmentVariable("CS_POLICE_DEBUG") != null && ((int)(time / 0.05f)) % 20 == 0)
                        foreach (Vehicle pv in police) Console.WriteLine("      t " + f(time, "0") + " police " + t.ModeOf(pv) + (pv.Body.Frozen ? " gliding" : " driving") + " " + f(Geo.DistXZ(Centre(pv), carrier.Pos), "0") + " m at " + f(pv.Controller.Speed * 3.6f, "0") + " km/h, " + t.Wanted);
                    foreach (Vehicle v in cars) if (t.IsYielding(v)) yielded++;
                    if (closest < 30f) break;
                }
                check("police: the patrol car catches up", closest < 30f, "closest a chasing police car came: " + f(closest, "0") + " m (the player at " + f(carrier.Speed * 3.6f, "0") + " km/h)");
                carrier.Speed = 0f;
                float busted = -1f;
                for (float time = 0f; time < 40f && busted < 0f; time += 0.05f) { carrier.Step(0.05f); w.Advance(0.05f); if (t.Wanted == WantedState.Busted) busted = time; }
                check("police: stopping with the police beside you gets you pulled over", busted >= 0f && t.Fines == 1,
                    busted >= 0f ? "pulled over " + f(busted, "0.0") + " s after stopping, fines: " + t.Fines : "not pulled over in 40 s (police " + f(t.NearestPolice, "0") + " m away, " + t.Wanted + ")");
                // a second chase, and the player vanishes far away: lost
                for (float time = 0f; time < 8f; time += 0.05f) { carrier.Step(0.05f); w.Advance(0.05f); }
                t.Heat = 1.2f;
                for (float time = 0f; time < 3f; time += 0.05f) { carrier.Step(0.05f); w.Advance(0.05f); }
                bool chased = t.Wanted == WantedState.Pursuit;
                Vec3 far = carrier.Pos; int farLane = lane, farIdx = 0; float fd = 0f;
                foreach (Lane l in t.Graph.Lanes) foreach (Vec3 p in l.Pts) { float d = Geo.DistXZ(p, far); if (d > fd) { fd = d; farLane = l.Index; } }
                Lane fl = t.Graph.Lanes[farLane]; farIdx = fl.Pts.Length / 2;
                carrier = new Carrier(t, player, island, farLane, farIdx) { Speed = 0f };
                float lost = -1f;
                for (float time = 0f; time < 30f && lost < 0f; time += 0.05f) { carrier.Step(0.05f); w.Advance(0.05f); if (t.Wanted == WantedState.Escaped) lost = time; }
                check("police: out of their reach for long enough, they lose you", chased && lost >= 0f,
                    "a second chase, then " + f(fd, "0") + " m away: lost after " + f(lost, "0.0") + " s");
                check("police: traffic pulls over for the siren", yielded > 0, yielded + " samples of traffic cars pulling over during the chase");
                Console.WriteLine("    (" + f(sw.Elapsed.TotalSeconds, "0") + " s)");
            }
        }
    }
}
