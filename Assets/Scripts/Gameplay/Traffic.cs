using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>One direction of one road: where a car drives (on the right, or on the left on a left-hand-traffic map).</summary>
    public sealed class Lane
    {
        public int Index, Road, FromNode, ToNode;
        public Vec3[] Pts;
        public float Limit, Length;
    }

    /// <summary>Lanes of every road that carries traffic, and which lanes leave each junction.</summary>
    public sealed class RoadGraph
    {
        public readonly List<Lane> Lanes = new List<Lane>();
        public List<int>[] Out;
        /// <summary>The lane of the same road the other way (-1 if it is one-way).</summary>
        public int[] Reverse;

        public static RoadGraph Build(MapData map)
        {
            RoadGraph g = new RoadGraph();
            int nodes = map.Junctions.Count;
            int[] degree = new int[nodes];
            foreach (MapRoad r in map.Roads) if (r.Traffic) { if (r.NodeA >= 0) degree[r.NodeA]++; if (r.NodeB >= 0) degree[r.NodeB]++; }
            g.Out = new List<int>[nodes];
            for (int i = 0; i < nodes; i++) g.Out[i] = new List<int>();
            for (int ri = 0; ri < map.Roads.Count; ri++)
            {
                MapRoad r = map.Roads[ri];
                if (!r.Traffic || r.NodeA < 0 || r.NodeB < 0) continue;
                for (int dir = 0; dir < 2; dir++)
                {
                    int from = dir == 0 ? r.NodeA : r.NodeB, to = dir == 0 ? r.NodeB : r.NodeA;
                    // stop short of real junctions; where a road simply continues, keep going
                    int trimFrom = degree[from] > 2 ? (int)MathF.Ceiling((r.Width * 0.5f + 4.5f) / 2f) : 1;
                    int trimTo = degree[to] > 2 ? (int)MathF.Ceiling((r.Width * 0.5f + 4.5f) / 2f) : 1;
                    List<Vec3> pts = new List<Vec3>();
                    int n = r.Pts.Length;
                    for (int k = trimFrom; k < n - trimTo; k++)
                    {
                        int i = dir == 0 ? k : n - 1 - k;
                        int j = dir == 0 ? Math.Min(n - 1, i + 1) : Math.Max(0, i - 1);
                        int j0 = dir == 0 ? Math.Max(0, i - 1) : Math.Min(n - 1, i + 1);
                        Vec3 d = r.Pts[j] - r.Pts[j0]; d = new Vec3(d.X, 0f, d.Z).Normalized;
                        Vec3 right = new Vec3(d.Z, 0f, -d.X);
                        // keep to the right - or to the left where they drive on the left (Japan)
                        pts.Add(r.Pts[i] + right * (r.Width * 0.25f * (map.LeftHandTraffic ? -1f : 1f)));
                    }
                    if (pts.Count < 3) continue;
                    float length = 0f;
                    for (int k = 1; k < pts.Count; k++) length += Geo.DistXZ(pts[k - 1], pts[k]);
                    Lane lane = new Lane { Index = g.Lanes.Count, Road = ri, FromNode = from, ToNode = to, Pts = pts.ToArray(), Limit = r.SpeedLimit, Length = length };
                    g.Lanes.Add(lane);
                    g.Out[from].Add(lane.Index);
                }
            }
            g.Reverse = new int[g.Lanes.Count];
            for (int i = 0; i < g.Lanes.Count; i++)
            {
                g.Reverse[i] = -1;
                for (int j = 0; j < g.Lanes.Count; j++)
                    if (j != i && g.Lanes[j].Road == g.Lanes[i].Road && g.Lanes[j].FromNode == g.Lanes[i].ToNode && g.Lanes[j].ToNode == g.Lanes[i].FromNode) { g.Reverse[i] = j; break; }
            }
            return g;
        }

        /// <summary>Lanes a car can take after <paramref name="lane"/> (never straight back the way it came, unless it is a dead end).</summary>
        public List<int> Next(Lane lane)
        {
            List<int> o = new List<int>();
            foreach (int k in Out[lane.ToNode]) if (Lanes[k].Road != lane.Road) o.Add(k);
            if (o.Count == 0) o.AddRange(Out[lane.ToNode]);
            return o;
        }

        /// <summary>
        /// The shortest way along the lanes from junction <paramref name="fromNode"/> to the start of lane <paramref name="goal"/>
        /// (Dijkstra over the junctions), as the lanes to drive in turn, ending with the goal itself. Empty if there is none.
        /// </summary>
        public List<int> Route(int fromNode, int goal, int noUTurnRoad = -1)
        {
            List<int> route = new List<int>();
            if (goal < 0 || goal >= Lanes.Count) return route;
            int target = Lanes[goal].FromNode, n = Out.Length;
            if (fromNode == target) { route.Add(goal); return route; }
            float[] dist = new float[n]; int[] via = new int[n];
            for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; via[i] = -1; }
            dist[fromNode] = 0f;
            bool[] done = new bool[n];
            for (int iter = 0; iter < n; iter++)
            {
                int u = -1; float best = float.MaxValue;
                for (int i = 0; i < n; i++) if (!done[i] && dist[i] < best) { best = dist[i]; u = i; }
                if (u < 0 || u == target) break;
                done[u] = true;
                foreach (int li in Out[u])
                {
                    Lane l = Lanes[li];
                    // no U-turn on the road the car is already on, at the first junction
                    if (u == fromNode && l.Road == noUTurnRoad && Out[u].Count > 1) continue;
                    float d = dist[u] + l.Length + 6f;
                    if (d < dist[l.ToNode]) { dist[l.ToNode] = d; via[l.ToNode] = li; }
                }
            }
            if (via[target] < 0) return route;
            for (int node = target; node != fromNode && via[node] >= 0; node = Lanes[via[node]].FromNode) route.Insert(0, via[node]);
            route.Add(goal);
            return route;
        }
    }

    /// <summary>Steering towards a point ahead on a path, and pedal work to hold a speed. Shared by traffic and racing drivers.</summary>
    public static class Driver
    {
        /// <summary>Steering input (-1..1) that takes the car through <paramref name="target"/> on a circular arc.</summary>
        public static float SteerTo(Vehicle car, Vec3 target, float speed)
        {
            Vec3 o, f, u, r;
            car.Frame(out o, out f, out u, out r);
            Vec3 front = car.Body.Pos[car.RefFront];
            Vec3 d = target - front;
            float x = Vec3.Dot(d, r), z = Vec3.Dot(d, f);
            float dist2 = MathF.Max(1f, x * x + z * z);
            float wheelbase = car.Spec.FrontAxleZ - car.Spec.RearAxleZ;
            float angle = MathF.Atan(wheelbase * 2f * x / dist2);
            if (z < 0f) angle = x >= 0f ? 0.6f : -0.6f; // target behind: full lock towards it
            float maxAngle = 0.6f - 0.53f * MathF.Min(1f, MathF.Abs(speed) / 30f);
            return Math.Clamp(angle / maxAngle, -1f, 1f);
        }

        public static DriverInput Pedals(float speed, float target, float steer, float aggression)
        {
            DriverInput i = new DriverInput { Steer = steer };
            float err = target - speed;
            if (err > 0f) i.Throttle = Math.Clamp(0.12f + err * aggression, 0f, 1f);
            else if (err < -0.8f) i.Brake = Math.Clamp(-err * 0.14f * (1f + aggression), 0f, 1f);
            if (target < 0.3f && speed < 1.2f) { i.Throttle = 0f; i.Brake = 0.7f; }
            return i;
        }
    }

    /// <summary>
    /// How a traffic driver behaves. Most are calm; some are not very bright: the one who reads their phone and looks up
    /// too late, the one who wanders across the lane, the one who stamps on the brakes for nothing, the lost one who
    /// crawls along and stops in the road to read the street names, and the one in a hurry who takes the bends too fast
    /// and does not wait at junctions.
    /// </summary>
    public enum DriverKind : byte { Normal = 0, Distracted = 1, Weaver = 2, BrakeChecker = 3, Slowpoke = 4, Reckless = 5 }

    /// <summary>Lamps of a car, as bits: what the renderer lights up (and what the siren does).</summary>
    public static class CarLights
    {
        public const int Brake = 1, Left = 2, Right = 4, Hazard = 8, Beacons = 16, Siren = 32, Yelp = 64;
    }

    /// <summary>
    /// Cars that drive themselves round the road network: they keep to their lane, slow down for bends,
    /// take turns at junctions one at a time, keep their distance from whatever is ahead (the player
    /// included) and are full soft-body cars like any other, so they can be hit and wrecked.
    /// With <see cref="Recycle"/> the cars the player leaves far behind come back on the roads round the
    /// player (out of sight), so wherever the player drives there is traffic: an endless stream from a fixed pool.
    /// Only the <see cref="MaxAwake"/> cars nearest the player are simulated as soft bodies; the rest drive their
    /// routes as rigid shapes, still keeping their distance and taking junctions in turn.
    /// </summary>
    public sealed partial class TrafficSystem : IForceGenerator
    {
        sealed class Car
        {
            public Vehicle V;
            public readonly List<Vec3> Path = new List<Vec3>();
            public readonly List<float> Limit = new List<float>();
            public readonly List<int> Node = new List<int>();
            /// <summary>Lane each path point belongs to (-1 on the curve through a junction).</summary>
            public readonly List<int> LaneOf = new List<int>();
            public int Cursor, LastLane, Holding = -1;
            public float Stuck, Wrecked, Wait;
            public Vec3 Pos, Fwd;
            public float Speed;
            /// <summary>Far from the player: moved along its path as a rigid shape instead of simulated.</summary>
            public bool Asleep;
            public float SleepSpeed, SleepAlong;
            /// <summary>Taken over by the player: no longer driven by the traffic system.</summary>
            public bool Released;
            // ---- the driver ----
            public DriverKind Kind;
            /// <summary>Personal pace (a fraction of the limit), how often they signal, their own clocks.</summary>
            public float Pace = 1f, Clock, QuirkClock, QuirkLeft, Phase, Amp, Freq, Lateral;
            public bool Signals = true;
            /// <summary>Turn signal for the junction ahead (CarLights.Left / Right or 0), brake lamps, hazard lights.</summary>
            public int Signal;
            public bool Braking, Hazard, Yielding;
            // ---- a police car ----
            public bool Police;
            public PoliceMode Mode;
            public float ModeClock, RouteClock;
            public int RouteGoal = -1;
            /// <summary>Chasing the player straight at them, off the lane.</summary>
            public bool Direct;
            public double LastPlastic;
        }

        /// <summary>Traffic further than this from the player sleeps; it wakes up again inside <see cref="WakeDistance"/>.</summary>
        public float SleepDistance = 140f, WakeDistance = 120f;
        /// <summary>At most this many traffic cars are simulated as soft bodies (the nearest); 0 = no limit, only distance counts.</summary>
        public int MaxAwake;
        /// <summary>Cars that end up further than <see cref="RecycleDistance"/> from the player come back between
        /// <see cref="SpawnMin"/> and <see cref="SpawnMax"/> metres from them.</summary>
        public bool Recycle;
        public float RecycleDistance = 235f, SpawnMin = 95f, SpawnMax = 210f;
        /// <summary>The share of traffic drivers that are not very bright (0..1).</summary>
        public float DumbShare;
        public int Sleeping { get { int n = 0; foreach (Car c in _cars) if (c.Asleep) n++; return n; } }

        public readonly MapData Map;
        public readonly RoadGraph Graph;
        readonly List<Car> _cars = new List<Car>();
        readonly Dictionary<Vehicle, Car> _byVehicle = new Dictionary<Vehicle, Car>();
        readonly Rng _rng;
        readonly int[] _lock;
        readonly int[] _lockAge;
        float _clock, _awakeClock, _recycleClock;
        /// <summary>Every vehicle in the world (traffic looks out for all of them) and the one the player drives.</summary>
        public readonly List<Vehicle> Everyone = new List<Vehicle>();
        public Vehicle Player;
        /// <summary>Where the player stands when on foot (traffic stops for them), or null.</summary>
        public Vec3? Pedestrian;
        public bool Enabled = true;
        /// <summary>Counters for the checks.</summary>
        public int Respawns, JunctionsPassed, Recycled;
        /// <summary>Messages for the player (the police), drained by the game.</summary>
        public readonly List<string> Messages = new List<string>();

        public int Count { get { return _cars.Count; } }
        public Vehicle Vehicle(int i) { return _cars[i].V; }

        // positions and velocities of everyone, once per update
        Vec3[] _centre = new Vec3[0], _vel = new Vec3[0];
        // every lane point on a 20 m grid, for "which lane is this on"
        readonly Dictionary<long, List<int>> _grid = new Dictionary<long, List<int>>();
        readonly List<int> _spawnPts = new List<int>();
        const float Cell = 20f;

        public TrafficSystem(MapData map, uint seed = 12345)
        {
            Map = map; Graph = RoadGraph.Build(map);
            _rng = new Rng(seed);
            _lock = new int[map.Junctions.Count]; _lockAge = new int[map.Junctions.Count];
            for (int i = 0; i < _lock.Length; i++) _lock[i] = -1;
            foreach (Lane l in Graph.Lanes)
                for (int k = 0; k < l.Pts.Length; k++)
                {
                    long key = Key(l.Pts[k]);
                    List<int> list;
                    if (!_grid.TryGetValue(key, out list)) _grid[key] = list = new List<int>();
                    list.Add(l.Index << 12 | Math.Min(k, 4095));
                    if (l.Pts.Length >= 26 && k >= 8 && k < l.Pts.Length - 12 && k % 3 == 0) _spawnPts.Add(l.Index << 12 | Math.Min(k, 4095));
                }
        }

        static long Key(Vec3 p) { return ((long)MathF.Floor(p.X / Cell) << 32) ^ (uint)(int)MathF.Floor(p.Z / Cell); }

        /// <summary>The lane point nearest to <paramref name="p"/> (within <paramref name="maxDist"/>), preferring lanes that run along
        /// <paramref name="heading"/> when it is given. False if no lane is that close.</summary>
        public bool NearestLane(Vec3 p, Vec3 heading, float maxDist, out int lane, out int index)
        {
            lane = -1; index = -1;
            float best = float.MaxValue;
            bool useHeading = heading.LengthSquared > 0.01f;
            int cx = (int)MathF.Floor(p.X / Cell), cz = (int)MathF.Floor(p.Z / Cell), reach = (int)MathF.Ceiling(maxDist / Cell);
            for (int dx = -reach; dx <= reach; dx++)
                for (int dz = -reach; dz <= reach; dz++)
                {
                    List<int> list;
                    if (!_grid.TryGetValue(((long)(cx + dx) << 32) ^ (uint)(cz + dz), out list)) continue;
                    foreach (int code in list)
                    {
                        Lane l = Graph.Lanes[code >> 12]; int k = code & 4095;
                        Vec3 q = l.Pts[k];
                        float d = Geo.DistXZ(q, p);
                        if (d > maxDist || MathF.Abs(q.Y - p.Y) > 6f) continue;
                        if (useHeading)
                        {
                            Vec3 ld = l.Pts[Math.Min(l.Pts.Length - 1, k + 1)] - l.Pts[Math.Max(0, k - 1)];
                            ld = new Vec3(ld.X, 0f, ld.Z).Normalized;
                            float align = Vec3.Dot(ld, heading);
                            d += (1f - align) * 6f;          // the lane the car is driving along, not the one beside it
                        }
                        if (d < best) { best = d; lane = l.Index; index = k; }
                    }
                }
            return lane >= 0;
        }

        /// <summary>World pose for a car standing on the terrain at (x, z) heading along <paramref name="dir"/>.</summary>
        public static void PoseOn(MapData map, float x, float z, Vec3 dir, out Vec3 origin, out Vec3 right, out Vec3 up, out Vec3 fwd)
        {
            float y = map.Terrain.HeightNormal(x, z, out up);
            origin = new Vec3(x, y + 0.03f, z);
            right = Vec3.Cross(up, dir).Normalized;
            fwd = Vec3.Cross(right, up).Normalized;
        }

        /// <summary>Hands a car to the traffic system and puts it on a free stretch of road away from <paramref name="avoid"/>.</summary>
        public void Add(Vehicle v, Vec3 avoid)
        {
            Car c = new Car { V = v };
            v.Controller.AutoReverse = false; v.Controller.Parked = false;
            _cars.Add(c); _byVehicle[v] = c;
            NewDriver(c);
            Spawn(c, avoid, 55f);
        }

        /// <summary>Spreads every car over the roads round <paramref name="around"/> (not on top of it): the town is busy from the start.</summary>
        public void Scatter(Vec3 around, Vec3 facing)
        {
            foreach (Car c in _cars)
            {
                if (c.Released || c.Police) continue;
                SpawnNear(c, around, facing, 22f, SpawnMax, true);
            }
        }

        /// <summary>A new driver behind the wheel: calm, or one of the not very bright ones.</summary>
        void NewDriver(Car c)
        {
            c.Kind = DriverKind.Normal;
            if (!c.Police && _rng.Next() < DumbShare) c.Kind = (DriverKind)(1 + _rng.Int(5));
            c.Pace = c.Kind == DriverKind.Slowpoke ? _rng.Range(0.45f, 0.62f) : c.Kind == DriverKind.Reckless ? _rng.Range(1.3f, 1.55f) : _rng.Range(0.9f, 1.08f);
            c.Signals = c.Kind == DriverKind.Normal ? _rng.Next() < 0.92f : _rng.Next() < 0.35f;
            c.Phase = _rng.Range(0f, 6.28f); c.Amp = _rng.Range(0.5f, 1.35f); c.Freq = _rng.Range(0.35f, 0.85f);
            c.QuirkClock = _rng.Range(4f, 14f); c.QuirkLeft = 0f; c.Clock = 0f; c.Lateral = 0f;
        }

        /// <summary>The player climbs into a traffic car: it stops being driven and stays wherever the player leaves it.</summary>
        public bool Release(Vehicle v)
        {
            foreach (Car c in _cars)
            {
                if (c.V != v || c.Released) continue;
                c.Released = true;
                if (c.Asleep) Wake(c);
                int index = _cars.IndexOf(c);
                if (c.Holding >= 0 && _lock[c.Holding] == index) _lock[c.Holding] = -1;
                c.Holding = -1;
                c.Signal = 0; c.Hazard = false; c.Braking = false;
                if (c.Police) { c.Mode = PoliceMode.Patrol; c.Direct = false; }
                v.Controller.Input = new DriverInput { Brake = 1f };
                return true;
            }
            return false;
        }

        public bool IsTraffic(Vehicle v) { Car c; return _byVehicle.TryGetValue(v, out c) && !c.Released; }
        /// <summary>Who is driving this traffic car (Normal for a car traffic does not drive).</summary>
        public DriverKind KindOf(Vehicle v) { Car c; return _byVehicle.TryGetValue(v, out c) ? c.Kind : DriverKind.Normal; }
        /// <summary>Is this car pulling over for a siren right now?</summary>
        public bool IsYielding(Vehicle v) { Car c; return _byVehicle.TryGetValue(v, out c) && c.Yielding; }

        /// <summary>The lamps of a car as <see cref="CarLights"/> bits (0 for a car traffic does not drive).</summary>
        public int LightsOf(Vehicle v)
        {
            Car c;
            if (!_byVehicle.TryGetValue(v, out c)) return v == Player && PlayerSiren > 0 ? PlayerLights() : 0;
            if (c.Released) return v == Player && PlayerSiren > 0 ? PlayerLights() : c.Hazard ? CarLights.Hazard : 0;
            int bits = 0;
            if (c.Braking) bits |= CarLights.Brake;
            if (c.Hazard) bits |= CarLights.Hazard;
            else bits |= c.Signal;
            if (c.Police && c.Mode != PoliceMode.Patrol) bits |= CarLights.Beacons;
            if (c.Police && (c.Mode == PoliceMode.Pursuit || c.Mode == PoliceMode.Respond)) bits |= CarLights.Siren | (Geo.DistXZ(c.Pos, PlayerPos()) < 45f ? CarLights.Yelp : 0);
            return bits;
        }

        int PlayerLights() { return CarLights.Beacons | (PlayerSiren > 1 ? CarLights.Siren : 0); }

        /// <summary>The player's own beacons when they drive a police car: 0 off, 1 lights, 2 lights and siren.</summary>
        public int PlayerSiren;

        Vec3 PlayerPos()
        {
            if (Pedestrian.HasValue) return Pedestrian.Value;
            return Player != null ? (Player.Body.Pos[Player.RefFront] + Player.Body.Pos[Player.RefRear]) * 0.5f : new Vec3(1e6f, 0f, 1e6f);
        }

        Vec3 PlayerFwd()
        {
            if (Player == null) return new Vec3(0f, 0f, 1f);
            Vec3 f = Player.Body.Pos[Player.RefFront] - Player.Body.Pos[Player.RefRear];
            f = new Vec3(f.X, 0f, f.Z);
            return f.LengthSquared > 1e-4f ? f.Normalized : new Vec3(0f, 0f, 1f);
        }

        bool Clear(Car c, Vec3 p, float room)
        {
            foreach (Vehicle o in Everyone)
            {
                if (o == c.V) continue;
                Vec3 q = (o.Body.Pos[o.RefFront] + o.Body.Pos[o.RefRear]) * 0.5f;
                if (Geo.DistXZ(p, q) < room) return false;
            }
            foreach (Car o in _cars) if (o != c && o.Path.Count > 0 && Geo.DistXZ(p, o.Pos) < room) return false;
            if (Pedestrian.HasValue && Geo.DistXZ(p, Pedestrian.Value) < room) return false;
            return true;
        }

        bool Spawn(Car c, Vec3 avoid, float keepAway)
        {
            for (int tries = 0; tries < 300; tries++)
            {
                Lane lane = Graph.Lanes[_rng.Int(Graph.Lanes.Count)];
                if (lane.Pts.Length < 26) continue;
                int i = 8 + _rng.Int(lane.Pts.Length - 20);
                Vec3 p = lane.Pts[i];
                if (Map.Roads[lane.Road].Flags[Math.Min(Map.Roads[lane.Road].Flags.Length - 1, i)] == 2 && tries < 200) continue; // not inside the tunnel
                if (Geo.DistXZ(p, avoid) < keepAway) continue;
                if (!Clear(c, p, 28f)) continue;
                Place(c, lane, i);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Brings a car back on a lane between <paramref name="min"/> and <paramref name="max"/> metres from the player: ahead of
        /// them only well out of sight, so nobody sees a car appear. It comes back as a new car with a new driver, already moving.
        /// </summary>
        bool SpawnNear(Car c, Vec3 around, Vec3 facing, float min, float max, bool anywhere = false, bool behind = false)
        {
            if (_spawnPts.Count == 0) return false;
            for (int tries = 0; tries < 500; tries++)
            {
                int code = _spawnPts[_rng.Int(_spawnPts.Count)];
                Lane lane = Graph.Lanes[code >> 12]; int i = code & 4095;
                Vec3 p = lane.Pts[i];
                float d = Geo.DistXZ(p, around);
                if (d < min || d > max) continue;
                if (behind && tries < 400)
                {
                    // behind the player, on a lane heading their way
                    Vec3 to = new Vec3(p.X - around.X, 0f, p.Z - around.Z) * (1f / MathF.Max(d, 1e-3f));
                    Vec3 ld = lane.Pts[i + 1] - lane.Pts[i]; ld = new Vec3(ld.X, 0f, ld.Z).Normalized;
                    if (Vec3.Dot(to, facing) > -0.4f || Vec3.Dot(ld, facing) < 0.2f) continue;
                }
                else if (!anywhere)
                {
                    // straight ahead of the player only far away (behind buildings and the haze)
                    Vec3 to = new Vec3(p.X - around.X, 0f, p.Z - around.Z) * (1f / MathF.Max(d, 1e-3f));
                    if (Vec3.Dot(to, facing) > 0.45f && d < max * 0.68f) continue;
                }
                if (Map.Roads[lane.Road].Flags[Math.Min(Map.Roads[lane.Road].Flags.Length - 1, i)] == 2 && tries < 350) continue;
                if (!Clear(c, p, 16f)) continue;
                Place(c, lane, i);
                NewDriver(c);
                // far from the player it drives on without a body simulation, already at its pace
                if (d > WakeDistance && !c.Asleep && (MaxAwake > 0 || Recycle)) { c.Asleep = true; c.V.Body.Frozen = true; }
                c.SleepSpeed = lane.Limit * 0.8f * c.Pace; c.SleepAlong = 0f;
                if (!c.Asleep) { SoftBody b = c.V.Body; Vec3 o, f, u, r; c.V.Frame(out o, out f, out u, out r); for (int k = 0; k < b.NodeCount; k++) b.Vel[k] = f * (c.SleepSpeed * 0.7f); foreach (WheelInfo w in c.V.Wheels) w.Spin = c.SleepSpeed * 0.7f / w.Radius; }
                return true;
            }
            return false;
        }

        void Place(Car c, Lane lane, int i)
        {
            Vec3 p = lane.Pts[i];
            Vec3 dir = (lane.Pts[i + 1] - lane.Pts[i]); dir = new Vec3(dir.X, 0f, dir.Z).Normalized;
            Vec3 origin, right, up, fwd;
            PoseOn(Map, p.X, p.Z, dir, out origin, out right, out up, out fwd);
            c.V.Reset(origin, right, up, fwd);
            c.V.Controller.AutoReverse = false;
            if (!c.V.Controller.EngineRunning) c.V.Controller.TryStart();
            c.Path.Clear(); c.Limit.Clear(); c.Node.Clear(); c.LaneOf.Clear();
            for (int k = i; k < lane.Pts.Length; k++) { c.Path.Add(lane.Pts[k]); c.Limit.Add(lane.Limit); c.Node.Add(-1); c.LaneOf.Add(lane.Index); }
            c.Cursor = 0; c.LastLane = lane.Index; c.Stuck = 0f; c.Wrecked = 0f; c.Wait = 0f;
            int index = _cars.IndexOf(c);
            if (c.Holding >= 0 && _lock[c.Holding] == index) _lock[c.Holding] = -1;
            c.Holding = -1; c.Pos = p; c.Fwd = dir; c.Speed = 0f; c.Direct = false;
            c.Signal = 0; c.Hazard = false; c.Braking = false; c.Yielding = false;
            c.LastPlastic = 0;
        }

        /// <summary>Puts a car that has strayed from its path (a police car after a chase) back on the nearest lane it is facing along.</summary>
        bool Rejoin(Car c)
        {
            int lane, k;
            if (!NearestLane(c.Pos, c.Fwd, 40f, out lane, out k)) return false;
            Lane l = Graph.Lanes[lane];
            if (k >= l.Pts.Length - 2) { c.Path.Clear(); c.Limit.Clear(); c.Node.Clear(); c.LaneOf.Clear(); c.Path.Add(l.Pts[l.Pts.Length - 1]); c.Limit.Add(l.Limit); c.Node.Add(-1); c.LaneOf.Add(lane); }
            else
            {
                c.Path.Clear(); c.Limit.Clear(); c.Node.Clear(); c.LaneOf.Clear();
                for (int q = k; q < l.Pts.Length; q++) { c.Path.Add(l.Pts[q]); c.Limit.Add(l.Limit); c.Node.Add(-1); c.LaneOf.Add(lane); }
            }
            int index = _cars.IndexOf(c);
            if (c.Holding >= 0 && _lock[c.Holding] == index) _lock[c.Holding] = -1;
            c.Holding = -1; c.Cursor = 0; c.LastLane = lane;
            return true;
        }

        void Extend(Car c) { Extend(c, -1); }

        /// <summary>Adds the curve through the next junction and the lane after it (<paramref name="nextLane"/>, or one at random).</summary>
        void Extend(Car c, int nextLane)
        {
            Lane last = Graph.Lanes[c.LastLane];
            if (nextLane < 0) { List<int> options = Graph.Next(last); nextLane = options[_rng.Int(options.Count)]; }
            Lane next = Graph.Lanes[nextLane];
            Vec3 a = c.Path[c.Path.Count - 1], b = next.Pts[0];
            Vec3 ta = (last.Pts[last.Pts.Length - 1] - last.Pts[last.Pts.Length - 2]).Normalized, tb = (next.Pts[1] - next.Pts[0]).Normalized;
            float len = (b - a).Length;
            int steps = Math.Max(2, (int)(len / 1.6f));
            Vec3 c1 = a + ta * (len * 0.4f), c2 = b - tb * (len * 0.4f);
            float limit = MathF.Min(MathF.Min(last.Limit, next.Limit), 5.5f);
            for (int k = 1; k < steps; k++)
            {
                float t = k / (float)steps, s = 1f - t;
                c.Path.Add(a * (s * s * s) + c1 * (3f * s * s * t) + c2 * (3f * s * t * t) + b * (t * t * t));
                c.Limit.Add(limit); c.Node.Add(last.ToNode); c.LaneOf.Add(-1);
            }
            for (int k = 0; k < next.Pts.Length; k++) { c.Path.Add(next.Pts[k]); c.Limit.Add(next.Limit); c.Node.Add(-1); c.LaneOf.Add(next.Index); }
            c.LastLane = next.Index;
        }

        void Trim(Car c)
        {
            if (c.Cursor <= 40) return;
            int cut = c.Cursor - 10;
            c.Path.RemoveRange(0, cut); c.Limit.RemoveRange(0, cut); c.Node.RemoveRange(0, cut); c.LaneOf.RemoveRange(0, cut); c.Cursor -= cut;
        }

        public void Apply(World world, float h)
        {
            if (!Enabled) return;
            _clock += h;
            if (_clock < 0.04f) return;
            float dt = _clock; _clock = 0f;
            for (int i = 0; i < _cars.Count; i++)
            {
                Car c = _cars[i];
                if (c.Released) continue;
                SoftBody b = c.V.Body;
                c.Pos = (b.Pos[c.V.RefFront] + b.Pos[c.V.RefRear]) * 0.5f;
                c.Fwd = (b.Pos[c.V.RefFront] - b.Pos[c.V.RefRear]).Normalized;
                c.Speed = c.V.Controller.Speed;
            }
            if (_centre.Length != Everyone.Count) { _centre = new Vec3[Everyone.Count]; _vel = new Vec3[Everyone.Count]; }
            for (int i = 0; i < Everyone.Count; i++)
            {
                Vehicle o = Everyone[i];
                _centre[i] = (o.Body.Pos[o.RefFront] + o.Body.Pos[o.RefRear]) * 0.5f;
                _vel[i] = (o.Body.Vel[o.RefFront] + o.Body.Vel[o.RefRear]) * 0.5f;
            }
            for (int i = 0; i < _lock.Length; i++) if (_lock[i] >= 0 && ++_lockAge[i] > 500) _lock[i] = -1; // 20 s: nobody owns a junction for ever
            Vec3 playerPos = PlayerPos();
            UpdatePolice(dt, playerPos);
            if (MaxAwake > 0) { _awakeClock += dt; if (_awakeClock >= 0.25f) { _awakeClock = 0f; ChooseAwake(playerPos); } }
            for (int i = 0; i < _cars.Count; i++)
            {
                Car c = _cars[i];
                if (c.Released) continue;
                c.Clock += dt;
                if (MaxAwake <= 0)
                {
                    float far = Geo.DistXZ(c.Pos, playerPos);
                    if (!c.Asleep && far > SleepDistance && CanSleep(c)) Sleep(c);
                    else if (c.Asleep && far < WakeDistance) Wake(c);
                }
                if (c.Asleep) Glide(i, dt); else Think(i, dt, playerPos);
            }
            if (Recycle && Player != null)
            {
                _recycleClock += dt;
                if (_recycleClock >= 0.5f)
                {
                    _recycleClock = 0f;
                    Vec3 facing = PlayerFwd();
                    foreach (Car c in _cars)
                    {
                        if (c.Released || (c.Police && c.Mode != PoliceMode.Patrol)) continue;
                        float far = Geo.DistXZ(c.Pos, playerPos);
                        if (far > RecycleDistance && (c.Asleep || far > RecycleDistance + 80f) && SpawnNear(c, playerPos, facing, SpawnMin, SpawnMax)) Recycled++;
                    }
                }
            }
        }

        static bool CanSleep(Car c) { return c.Wrecked <= 0f && c.V.Controller.EngineRunning && c.Path.Count > 0 && !c.Direct; }

        /// <summary>The nearest cars (a chasing police car first) are simulated; the rest drive on as rigid shapes.</summary>
        void ChooseAwake(Vec3 playerPos)
        {
            List<Car> order = new List<Car>(_cars.Count);
            foreach (Car c in _cars) if (!c.Released) order.Add(c);
            Func<Car, float> rank = c => Geo.DistXZ(c.Pos, playerPos) - (c.Police && c.Mode != PoliceMode.Patrol ? 80f : 0f);
            order.Sort((a, b) => rank(a).CompareTo(rank(b)));
            for (int i = 0; i < order.Count; i++)
            {
                Car c = order[i];
                float far = Geo.DistXZ(c.Pos, playerPos);
                if (!c.Asleep && (i >= MaxAwake + 2 || far > SleepDistance) && CanSleep(c)) Sleep(c);
                else if (c.Asleep && i < MaxAwake && far < WakeDistance && !Overlaps(c)) Wake(c);
            }
        }

        /// <summary>Would this car wake up inside another (simulated) one? Then it waits a moment.</summary>
        bool Overlaps(Car c)
        {
            for (int i = 0; i < Everyone.Count; i++)
            {
                Vehicle o = Everyone[i];
                if (o == c.V || o.Body.Frozen) continue;
                if (Geo.DistXZ(_centre[i], c.Pos) < 5.2f && MathF.Abs(_centre[i].Y - c.Pos.Y) < 3f) return true;
            }
            return false;
        }

        void Sleep(Car c)
        {
            c.Asleep = true; c.SleepSpeed = MathF.Max(0f, c.Speed); c.SleepAlong = 0f;
            if (c.Holding >= 0 && _lock[c.Holding] == _cars.IndexOf(c)) _lock[c.Holding] = -1;
            c.Holding = -1;
            c.V.Body.Frozen = true;
        }

        void Wake(Car c)
        {
            c.Asleep = false;
            SoftBody b = c.V.Body;
            Vec3 o, f, u, r; c.V.Frame(out o, out f, out u, out r);
            for (int i = 0; i < b.NodeCount; i++) { b.Vel[i] = f * c.SleepSpeed; b.Force[i] = Vec3.Zero; }
            foreach (WheelInfo w in c.V.Wheels) w.Spin = c.SleepSpeed / w.Radius;
            c.V.Controller.Parked = false;
            b.Frozen = false;
        }

        // ------------------------------------------------------------------ how fast may I go

        /// <summary>
        /// The speed this driver wants right now: the limit at their pace, the bends ahead, the junctions (one car at a time),
        /// and whatever stands or drives on the path ahead. Shared by the simulated cars and the ones gliding along.
        /// </summary>
        float Plan(Car c, int index, out float gap)
        {
            bool chase = c.Police && (c.Mode == PoliceMode.Pursuit || c.Mode == PoliceMode.Respond);
            bool reckless = c.Kind == DriverKind.Reckless;
            float pace = chase ? 1.75f : c.Pace;
            float lat = chase ? 5.8f : reckless ? 4.3f : 2.6f;
            float target = c.Limit[c.Cursor] * pace;
            // on a chase: as fast as it takes to catch up (the bends permitting)
            if (chase) target = MathF.Min(55f, MathF.Max(target, _playerSpeed + 9f));
            float straight = chase ? 55f : float.MaxValue;
            float arc = 0f;
            for (int k = c.Cursor; k + 2 < c.Path.Count && arc < 60f; k++)
            {
                float seg = Geo.DistXZ(c.Path[k], c.Path[k + 1]);
                arc += seg;
                // bends: lateral acceleration of a calm driver (a hurried one, a police driver on a call take them faster)
                Vec3 d1 = c.Path[k + 1] - c.Path[k], d2 = c.Path[k + 2] - c.Path[k + 1];
                float cross = d1.X * d2.Z - d1.Z * d2.X, l1 = MathF.Sqrt(d1.X * d1.X + d1.Z * d1.Z), l2 = MathF.Sqrt(d2.X * d2.X + d2.Z * d2.Z);
                float kappa = MathF.Abs(cross) / MathF.Max(1e-3f, l1 * l2 * (l1 + l2) * 0.5f);
                float vBend = MathF.Sqrt(lat / MathF.Max(kappa, 0.004f));
                float vHere = MathF.Min(chase ? straight : c.Limit[k + 1] * pace, vBend);
                target = MathF.Min(target, MathF.Sqrt(vHere * vHere + 2f * (chase ? 4.5f : 2.2f) * arc));
                // junctions: one car at a time (a police car on a call and some hurried drivers do not wait)
                int node = c.Node[k + 1];
                if (node >= 0 && node != c.Holding && arc < 45f)
                {
                    bool runs = chase || (reckless && ((node * 7 + index * 13) % 3) != 0);
                    if (_lock[node] < 0 && arc < 22f) { _lock[node] = index; _lockAge[node] = 0; if (c.Holding >= 0 && _lock[c.Holding] == index) _lock[c.Holding] = -1; c.Holding = node; }
                    else if (_lock[node] != index && !runs) { target = MathF.Min(target, MathF.Sqrt(2f * 2.4f * MathF.Max(0f, arc - 4.5f))); break; }
                }
            }

            // ---- anything on my path ahead? ----
            gap = float.MaxValue;
            float leadSpeed = 0f;
            bool phone = c.Kind == DriverKind.Distracted && c.QuirkLeft > 0f;
            float corridor = chase ? 1.3f : 2.5f;
            for (int i = 0; i < Everyone.Count; i++)
            {
                Vehicle o = Everyone[i];
                if (o == c.V) continue;
                Vec3 q = _centre[i];
                if (Geo.DistXZ(q, c.Pos) > 70f || MathF.Abs(q.Y - c.Pos.Y) > 5f) continue;
                // a police car on a chase does not stop behind the player (it is after them), nor behind cars pulled over for it
                if (chase && o == Player) continue;
                if (chase) { Car oc; if (_byVehicle.TryGetValue(o, out oc) && oc.Yielding) continue; }
                float along = 0f;
                for (int k = c.Cursor; k + 1 < c.Path.Count && along < 60f; k++)
                {
                    along += Geo.DistXZ(c.Path[k], c.Path[k + 1]);
                    if (Geo.DistXZ(c.Path[k + 1], q) > corridor) continue;
                    if (along < gap)
                    {
                        gap = along;
                        Vec3 dir = (c.Path[k + 1] - c.Path[k]).Normalized;
                        leadSpeed = MathF.Max(0f, Vec3.Dot(_vel[i], dir));
                    }
                    break;
                }
            }
            if (Pedestrian.HasValue && Geo.DistXZ(Pedestrian.Value, c.Pos) < 50f && MathF.Abs(Pedestrian.Value.Y - c.Pos.Y) < 4f && !chase)
            {
                // somebody on foot in the road ahead: stop short of them
                float along = 0f;
                for (int k = c.Cursor; k + 1 < c.Path.Count && along < 45f; k++)
                {
                    along += Geo.DistXZ(c.Path[k], c.Path[k + 1]);
                    if (Geo.DistXZ(c.Path[k + 1], Pedestrian.Value) > 2.2f) continue;
                    if (along - 3.5f < gap) { gap = along - 3.5f; leadSpeed = 0f; }
                    break;
                }
            }
            // reading the phone: whatever is ahead is not seen until it fills the windscreen
            if (phone && gap > 7f) gap = float.MaxValue;
            if (gap < float.MaxValue)
            {
                float keep = chase ? 5.5f : c.Kind == DriverKind.Distracted ? 4.2f : reckless ? 5f : 8.5f;   // bumper to bumper plus a safe distance
                float room = gap - keep;
                float follow = room <= 0f ? 0f : leadSpeed + MathF.Sqrt(2f * (reckless ? 3f : 2.0f) * room) * 0.7f;
                target = MathF.Min(target, follow);
            }
            // a siren behind: slow down and pull over to let it through
            if (c.Yielding) target = MathF.Min(target, 2.2f);
            return target;
        }

        /// <summary>The driver's quirks, once per update: phone, lane wandering, pointless braking, getting lost.</summary>
        float Quirks(Car c, float dt, ref float target, out bool slam)
        {
            slam = false;
            float lateral = 0f;
            if (c.Kind == DriverKind.Normal || (c.Police)) return 0f;
            c.QuirkClock -= dt;
            if (c.QuirkLeft > 0f) c.QuirkLeft -= dt;
            if (c.QuirkClock <= 0f && c.QuirkLeft <= 0f)
            {
                switch (c.Kind)
                {
                    case DriverKind.Distracted: c.QuirkLeft = _rng.Range(1.8f, 3.6f); c.QuirkClock = _rng.Range(7f, 16f); break;
                    case DriverKind.BrakeChecker: c.QuirkLeft = _rng.Range(0.6f, 1.5f); c.QuirkClock = _rng.Range(6f, 15f); break;
                    case DriverKind.Slowpoke: c.QuirkLeft = _rng.Range(3f, 8f); c.QuirkClock = _rng.Range(18f, 40f); break;
                    case DriverKind.Weaver: c.QuirkLeft = _rng.Range(0.8f, 1.6f); c.QuirkClock = _rng.Range(9f, 20f); break;
                    default: c.QuirkClock = 30f; break;
                }
            }
            bool on = c.QuirkLeft > 0f;
            switch (c.Kind)
            {
                case DriverKind.Distracted:
                    // eyes on the phone: the car drifts towards the edge of the lane, and nothing ahead is noticed
                    if (on) lateral = MathF.Sin(c.Clock * 0.6f + c.Phase) * 0.9f;
                    break;
                case DriverKind.Weaver:
                    // never quite in the middle of the lane; now and then a sudden jerk of the wheel
                    lateral = MathF.Sin(c.Clock * c.Freq + c.Phase) * c.Amp + (on ? MathF.Sin(c.Clock * 5f) * 0.9f : 0f);
                    break;
                case DriverKind.BrakeChecker:
                    if (on && c.Speed > 4f) { target = 0f; slam = true; }
                    break;
                case DriverKind.Slowpoke:
                    // lost: stops in the road with the hazard lights on to read the street names
                    if (on) { target = 0f; c.Hazard = true; } else c.Hazard = false;
                    break;
            }
            return lateral;
        }

        /// <summary>The turn signal for the junction ahead (if the driver bothers): left or right, by how the road bends through it.</summary>
        int TurnSignal(Car c)
        {
            if (!c.Signals) return 0;
            float along = 0f;
            for (int k = c.Cursor; k + 1 < c.Path.Count && along < 38f; k++)
            {
                along += Geo.DistXZ(c.Path[k], c.Path[k + 1]);
                if (c.Node[k + 1] < 0) continue;
                int k0 = Math.Max(0, k - 1), k1 = k + 1;
                while (k1 + 1 < c.Path.Count && c.Node[k1] >= 0) k1++;
                int k2 = Math.Min(c.Path.Count - 1, k1 + 2);
                Vec3 a = c.Path[k + 1] - c.Path[k0], b = c.Path[k2] - c.Path[Math.Max(0, k1 - 1)];
                a = new Vec3(a.X, 0f, a.Z).Normalized; b = new Vec3(b.X, 0f, b.Z).Normalized;
                float cross = a.X * b.Z - a.Z * b.X, dotp = Vec3.Dot(a, b);
                if (dotp > 0.9f) return 0;                       // straight on
                return cross < 0f ? CarLights.Right : CarLights.Left;
            }
            return 0;
        }

        /// <summary>A sleeping car keeps driving its route: the whole body is carried along the path, dents and all.</summary>
        void Glide(int index, float dt)
        {
            Car c = _cars[index];
            if (c.Police) PoliceRoute(c, dt);
            while (c.Path.Count - c.Cursor < 60) Extend(c);
            float gap;
            float target = Plan(c, index, out gap);
            if (c.Kind == DriverKind.Slowpoke && c.QuirkLeft > 0f) c.QuirkLeft = 0f;   // nobody sees the lost driver from here
            c.Hazard = false;
            c.SleepSpeed += Math.Clamp(target - c.SleepSpeed, -6f * dt, 2.2f * dt);
            c.SleepSpeed = MathF.Max(0f, c.SleepSpeed);
            c.Braking = target < c.SleepSpeed - 0.5f;
            c.Signal = TurnSignal(c);
            // walk the cursor forward by the distance travelled
            c.SleepAlong += c.SleepSpeed * dt;
            while (c.Cursor + 1 < c.Path.Count)
            {
                float seg = Geo.DistXZ(c.Path[c.Cursor], c.Path[c.Cursor + 1]);
                if (c.SleepAlong < seg) break;
                c.SleepAlong -= seg; c.Cursor++;
            }
            if (c.Holding >= 0 && c.Node[c.Cursor] != c.Holding) ReleaseBehind(c, index);
            float segLen = MathF.Max(1e-3f, Geo.DistXZ(c.Path[c.Cursor], c.Path[Math.Min(c.Path.Count - 1, c.Cursor + 1)]));
            Vec3 at = c.Path[c.Cursor] + (c.Path[Math.Min(c.Path.Count - 1, c.Cursor + 1)] - c.Path[c.Cursor]) * Math.Clamp(c.SleepAlong / segLen, 0f, 1f);
            if (c.Cursor > 40) { Trim(c); }
            int ahead = Math.Min(c.Path.Count - 1, c.Cursor + 2);
            Vec3 dir = c.Path[ahead] - at; dir = new Vec3(dir.X, 0f, dir.Z);
            if (dir.LengthSquared < 1e-4f) return;
            dir = dir.Normalized;
            // carry the body rigidly from its present frame to the new one
            SoftBody b = c.V.Body;
            Vec3 o0, f0, u0, r0; c.V.Frame(out o0, out f0, out u0, out r0);
            float clearance = o0.Y - Map.Terrain.Height(o0.X, o0.Z);
            Vec3 origin, r1, u1, f1;
            PoseOn(Map, at.X, at.Z, dir, out origin, out r1, out u1, out f1);
            origin = new Vec3(at.X, Map.Terrain.Height(at.X, at.Z) + clearance, at.Z);
            for (int i = 0; i < b.NodeCount; i++)
            {
                Vec3 l = b.Pos[i] - o0;
                float lx = Vec3.Dot(l, r0), ly = Vec3.Dot(l, u0), lz = Vec3.Dot(l, f0);
                b.Pos[i] = origin + r1 * lx + u1 * ly + f1 * lz;
                b.Vel[i] = f1 * c.SleepSpeed;
            }
            foreach (WheelInfo w in c.V.Wheels) { w.Spin = c.SleepSpeed / w.Radius; w.Angle += w.Spin * dt; }
            c.Pos = origin; c.Fwd = f1; c.Speed = c.SleepSpeed;
            c.V.Controller.Speed = c.SleepSpeed;
        }

        void ReleaseBehind(Car c, int index)
        {
            // left the junction (or have not reached it yet): release only once it is behind us
            bool ahead = false;
            for (int k = c.Cursor; k < Math.Min(c.Path.Count, c.Cursor + 30); k++) if (c.Node[k] == c.Holding) { ahead = true; break; }
            if (!ahead) { if (_lock[c.Holding] == index) _lock[c.Holding] = -1; c.Holding = -1; JunctionsPassed++; }
        }

        void Think(int index, float dt, Vec3 playerPos)
        {
            Car c = _cars[index];
            VehicleController ctl = c.V.Controller;
            if (!c.V.Body.AllFinite) { if (!(Recycle && SpawnNear(c, playerPos, PlayerFwd(), SpawnMin, SpawnMax))) Spawn(c, playerPos, 120f); Respawns++; return; }
            if (c.Police && PoliceDrive(c, index, dt, playerPos)) return;

            // ---- where am I on my path ----
            while (c.Cursor + 1 < c.Path.Count && Geo.DistXZ(c.Path[c.Cursor + 1], c.Pos) <= Geo.DistXZ(c.Path[c.Cursor], c.Pos) + 0.05f) c.Cursor++;
            Trim(c);
            while (c.Path.Count - c.Cursor < 60) Extend(c);
            float offPath = Geo.DistXZ(c.Path[c.Cursor], c.Pos);
            if (c.Holding >= 0 && c.Node[c.Cursor] != c.Holding) ReleaseBehind(c, index);

            float gap;
            float target = Plan(c, index, out gap);
            bool slam;
            float lateral = Quirks(c, dt, ref target, out slam);
            if (c.Yielding) lateral = 1.9f;
            // the lateral offset follows its target smoothly (no car steps sideways)
            c.Lateral += Math.Clamp(lateral - c.Lateral, -1.4f * dt, 1.4f * dt);

            // ---- drive ----
            float look = Math.Clamp(3.5f + 0.55f * c.Speed, 4.5f, 16f), walked = 0f;
            int aim = c.Cursor;
            while (aim + 1 < c.Path.Count && walked < look) { walked += Geo.DistXZ(c.Path[aim], c.Path[aim + 1]); aim++; }
            Vec3 targetPt = c.Path[aim];
            if (MathF.Abs(c.Lateral) > 0.01f)
            {
                Vec3 d = c.Path[Math.Min(c.Path.Count - 1, aim + 1)] - c.Path[Math.Max(0, aim - 1)];
                d = new Vec3(d.X, 0f, d.Z).Normalized;
                // positive: towards the kerb (right, or left where they drive on the left)
                Vec3 right = new Vec3(d.Z, 0f, -d.X) * (Map.LeftHandTraffic ? -1f : 1f);
                targetPt = targetPt + right * c.Lateral;
            }
            targetPt.Y = c.Pos.Y;
            float steer = Driver.SteerTo(c.V, targetPt, c.Speed);
            if (!ctl.EngineRunning && !ctl.EngineDead) ctl.TryStart();
            ctl.Parked = false;
            DriverInput input = Driver.Pedals(c.Speed, target, steer, c.Kind == DriverKind.Reckless ? 0.45f : 0.22f);
            if (slam) { input.Throttle = 0f; input.Brake = 1f; }
            // looking up from the phone at the last moment: a panic stop
            if (c.Kind == DriverKind.Distracted && c.QuirkLeft > 0f && gap < 9f) { input.Throttle = 0f; input.Brake = 1f; c.QuirkLeft = 0f; }
            ctl.Input = input;
            c.Braking = input.Brake > 0.08f && c.Speed > 0.3f || (c.Speed < 0.5f && target < 0.5f);
            c.Signal = TurnSignal(c);

            // ---- broken down or lost: clear the car away once the player is not around to see it ----
            bool dead = !ctl.EngineRunning || offPath > 9f || c.V.Body.Pos[c.V.RefRoof].Y < c.V.Body.Pos[c.V.RefRear].Y;
            if (dead) c.Wrecked += dt; else c.Wrecked = MathF.Max(0f, c.Wrecked - dt);
            if (c.Kind != DriverKind.Slowpoke || c.QuirkLeft <= 0f) c.Hazard = c.Wrecked > 1.5f;
            if (target > 2f && MathF.Abs(c.Speed) < 0.5f) c.Stuck += dt; else c.Stuck = MathF.Max(0f, c.Stuck - dt * 2f);
            if (target < 0.5f) c.Wait += dt; else c.Wait = 0f;
            float far = Geo.DistXZ(c.Pos, playerPos);
            if ((c.Wrecked > 8f && far > 90f) || (c.Stuck > 12f && far > 90f) || (c.Wait > 45f && far > 90f) || c.Wrecked > 90f || c.Stuck > 60f)
            {
                bool ok = Recycle ? SpawnNear(c, playerPos, PlayerFwd(), SpawnMin, SpawnMax) : Spawn(c, playerPos, 130f);
                if (ok) Respawns++;
            }
        }
    }
}
