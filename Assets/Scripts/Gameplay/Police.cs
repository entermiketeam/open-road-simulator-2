using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>What a police car is doing: driving round with the traffic, chasing the player, or stopped behind them.</summary>
    public enum PoliceMode : byte { Patrol = 0, Respond = 1, Pursuit = 2, Stopped = 3 }

    /// <summary>The player and the police: nothing, a chase, caught (pulled over), got away.</summary>
    public enum WantedState : byte { None = 0, Pursuit = 2, Busted = 3, Escaped = 4 }

    /// <summary>
    /// The police: patrol cars drive round with the traffic. Drive much too fast for the road (or ram a patrol car) and the
    /// nearest one turns on its beacons and siren and comes after you - along the roads while it is far, straight at you once
    /// it is close; a second car joins a long or very fast chase. Traffic pulls over to let a siren through. Stop with a
    /// police car beside you and you are pulled over (a fine); stay out of reach long enough and they lose you.
    /// </summary>
    public sealed partial class TrafficSystem
    {
        public WantedState Wanted;
        /// <summary>How close the player is to being chased for speeding (1 = the chase starts).</summary>
        public float Heat;
        /// <summary>The speed limit where the player is, m/s; the nearest chasing police car, m (-1: none).</summary>
        public float LimitHere = 50f / 3.6f, NearestPolice = -1f;
        public float PursuitClock, ArrestClock, LostClock, StateClock;
        public int Fines;
        public bool PoliceEnabled = true;
        /// <summary>How far over the limit before the police take an interest, m/s; and never below this speed, m/s.</summary>
        public float Tolerance = 30f / 3.6f, MinChaseSpeed = 80f / 3.6f;
        public const float ArrestTime = 3.5f, LoseTime = 14f;
        readonly List<Car> _police = new List<Car>();
        int _playerLane = -1, _playerIdx = -1;
        float _playerSpeed;
        float _noUnitClock;

        public int PoliceCount { get { return _police.Count; } }
        public bool IsPolice(Vehicle v) { Car c; return _byVehicle.TryGetValue(v, out c) && c.Police; }
        /// <summary>Police cars chasing the player right now.</summary>
        public int Chasing { get { int n = 0; foreach (Car c in _police) if (!c.Released && c.Mode == PoliceMode.Pursuit) n++; return n; }}
        public PoliceMode ModeOf(Vehicle v) { Car c; return _byVehicle.TryGetValue(v, out c) ? c.Mode : PoliceMode.Patrol; }

        /// <summary>A patrol car: it drives with the traffic until it is needed.</summary>
        public void AddPolice(Vehicle v, Vec3 avoid)
        {
            Car c = new Car { V = v, Police = true, Mode = PoliceMode.Patrol };
            v.Controller.AutoReverse = false; v.Controller.Parked = false;
            _cars.Add(c); _byVehicle[v] = c; _police.Add(c);
            NewDriver(c);
            Spawn(c, avoid, 90f);
        }

        void UpdatePolice(float dt, Vec3 playerPos)
        {
            // traffic pulls over for a siren coming up behind it (the police's, or the player's own in a police car)
            foreach (Car c in _cars)
            {
                if (c.Released || c.Police) { c.Yielding = false; continue; }
                bool yield = false;
                foreach (Car p in _police)
                {
                    if (p.Released || (p.Mode != PoliceMode.Pursuit && p.Mode != PoliceMode.Respond)) continue;
                    if (Behind(c, p.Pos, p.Fwd)) { yield = true; break; }
                }
                if (!yield && PlayerSiren > 1 && Player != null && !Pedestrian.HasValue) yield = Behind(c, playerPos, PlayerFwd());
                c.Yielding = yield;
            }
            if (Player == null || _police.Count == 0) { Wanted = WantedState.None; Heat = 0f; NearestPolice = -1f; return; }

            Vec3 fwd = PlayerFwd();
            bool onFoot = Pedestrian.HasValue;
            float speed = onFoot ? 0f : MathF.Abs(Player.Controller.Speed);
            _playerSpeed = speed;
            int lane, k;
            if (NearestLane(playerPos, fwd, 14f, out lane, out k)) { LimitHere = Graph.Lanes[lane].Limit; _playerLane = lane; _playerIdx = k; }
            else { LimitHere = 90f / 3.6f; if (!onFoot && NearestLane(playerPos, fwd, 60f, out lane, out k)) { _playerLane = lane; _playerIdx = k; } }
            bool inPolice = IsPolice(Player);
            float threshold = MathF.Max(LimitHere + Tolerance, MinChaseSpeed);
            if (!inPolice && !onFoot && speed > threshold && Wanted != WantedState.Busted && PoliceEnabled)
                Heat = MathF.Min(1.5f, Heat + dt * (0.7f + (speed - threshold) / 7f));
            else if (Wanted != WantedState.Pursuit) Heat = MathF.Max(0f, Heat - dt * 0.2f);

            // ramming a patrol car is noticed at once
            foreach (Car p in _police)
            {
                if (p.Released) continue;
                double plastic = 0; foreach (PartInfo part in p.V.Body.Parts) plastic += part.PlasticWork;
                if (plastic - p.LastPlastic > 800 && Geo.DistXZ(p.Pos, playerPos) < 8f && !inPolice && PoliceEnabled && Wanted != WantedState.Busted) Heat = MathF.Max(Heat, 1.2f);
                p.LastPlastic = plastic;
            }

            NearestPolice = -1f;
            foreach (Car p in _police)
                if (!p.Released && p.Mode != PoliceMode.Patrol)
                {
                    float d = Geo.DistXZ(p.Pos, playerPos);
                    if (NearestPolice < 0f || d < NearestPolice) NearestPolice = d;
                }

            switch (Wanted)
            {
                case WantedState.None:
                    if (Heat >= 1f) StartPursuit(playerPos, fwd);
                    break;
                case WantedState.Pursuit:
                {
                    PursuitClock += dt;
                    int able = 0;
                    foreach (Car p in _police) if (!p.Released && p.Mode == PoliceMode.Pursuit && p.V.Controller.EngineRunning && p.Wrecked < 2f) able++;
                    // backup: a long or very fast chase, or the chasing car wrecked
                    if (able == 0) _noUnitClock += dt; else _noUnitClock = 0f;
                    if (able < 2 && (PursuitClock > 25f || speed > 42f) && Chasing < 2) { if (Dispatch(playerPos, fwd)) Messages.Add("police.backup"); }
                    else if (_noUnitClock > 3f) { _noUnitClock = 0f; Dispatch(playerPos, fwd); }
                    // stopped with a police car right there: pulled over
                    float reach = onFoot ? 9f : 14f;
                    if ((speed < 1.6f || onFoot) && NearestPolice >= 0f && NearestPolice < reach) ArrestClock += dt;
                    else ArrestClock = MathF.Max(0f, ArrestClock - dt * 0.5f);
                    if (ArrestClock > ArrestTime) { EndPursuit(WantedState.Busted); Fines++; Messages.Add("police.busted"); break; }
                    // out of reach for long enough: they lose you
                    if (NearestPolice < 0f || NearestPolice > 170f) LostClock += dt; else LostClock = MathF.Max(0f, LostClock - dt * 2f);
                    if (LostClock > LoseTime) { EndPursuit(WantedState.Escaped); Messages.Add("police.lost"); }
                    break;
                }
                default:
                    StateClock += dt;
                    if (StateClock > 5f) { Wanted = WantedState.None; StateClock = 0f; }
                    break;
            }
        }

        /// <summary>Is the siren at <paramref name="pos"/> coming up behind car <paramref name="c"/> (same way, close)?</summary>
        static bool Behind(Car c, Vec3 pos, Vec3 dir)
        {
            float d = Geo.DistXZ(c.Pos, pos);
            if (d > 40f || d < 1f || MathF.Abs(pos.Y - c.Pos.Y) > 5f) return false;
            Vec3 to = new Vec3(pos.X - c.Pos.X, 0f, pos.Z - c.Pos.Z) * (1f / d);
            return Vec3.Dot(to, c.Fwd) < -0.3f && Vec3.Dot(dir, c.Fwd) > 0.2f;
        }

        void StartPursuit(Vec3 playerPos, Vec3 fwd)
        {
            if (!Dispatch(playerPos, fwd)) return;
            Wanted = WantedState.Pursuit; PursuitClock = 0f; ArrestClock = 0f; LostClock = 0f; StateClock = 0f; _noUnitClock = 0f;
            Messages.Add("police.pursuit");
        }

        void EndPursuit(WantedState how)
        {
            Wanted = how; StateClock = 0f; Heat = 0f; ArrestClock = 0f; LostClock = 0f;
            foreach (Car p in _police)
            {
                if (p.Released || p.Mode == PoliceMode.Patrol) continue;
                if (how == WantedState.Busted && !p.Asleep && Geo.DistXZ(p.Pos, PlayerPos()) < 30f) { p.Mode = PoliceMode.Stopped; p.ModeClock = 0f; }
                else { p.Mode = PoliceMode.Patrol; p.Direct = false; if (!p.Asleep) Rejoin(p); }
            }
        }

        /// <summary>Sends the nearest free patrol car after the player; one too far away to matter comes from behind them, out of sight.</summary>
        bool Dispatch(Vec3 playerPos, Vec3 fwd)
        {
            Car best = null; float bd = float.MaxValue;
            foreach (Car p in _police)
            {
                if (p.Released || p.Mode == PoliceMode.Pursuit || p.Wrecked > 2f || !p.V.Controller.EngineRunning && !p.Asleep) continue;
                float d = Geo.DistXZ(p.Pos, playerPos);
                if (d < bd) { bd = d; best = p; }
            }
            if (best == null)
                foreach (Car p in _police) if (!p.Released && p.Mode != PoliceMode.Pursuit) { best = p; bd = Geo.DistXZ(p.Pos, playerPos); break; }
            if (best == null) return false;
            if (bd > 300f || (!best.V.Controller.EngineRunning && !best.Asleep))
            {
                if (!SpawnNear(best, playerPos, fwd, 110f, 220f, false, true) && !SpawnNear(best, playerPos, fwd, 120f, 260f, true)) return false;
            }
            best.Mode = PoliceMode.Pursuit; best.ModeClock = 0f; best.RouteClock = 0f; best.Direct = false;
            return true;
        }

        /// <summary>
        /// Keeps a chasing police car's path pointed at the player. If the player is somewhere on the path ahead, it simply
        /// drives on; otherwise it takes the shortest way along the lanes to the road the player is on (either way along it,
        /// to meet them head on if that is quicker) - and a car far out of sight may simply turn round where it is.
        /// </summary>
        void PoliceRoute(Car c, float dt)
        {
            if (c.Mode != PoliceMode.Pursuit || c.Direct || _playerLane < 0) return;
            c.RouteClock -= dt;
            if (c.RouteClock > 0f) return;
            c.RouteClock = 1.2f;
            Vec3 player = PlayerPos();
            // the player on the path ahead already?
            float along = 0f;
            for (int k = c.Cursor; k + 1 < c.Path.Count && along < 450f; k++)
            {
                along += Geo.DistXZ(c.Path[k], c.Path[k + 1]);
                if (Geo.DistXZ(c.Path[k + 1], player) < 9f) return;
            }
            int cur = -1, end = -1;
            for (int k = c.Cursor; k < c.Path.Count; k++)
                if (c.LaneOf[k] >= 0) { cur = c.LaneOf[k]; end = k; while (end + 1 < c.Path.Count && c.LaneOf[end + 1] == cur) end++; break; }
            if (cur < 0) return;
            Lane here = Graph.Lanes[cur];
            float toEnd = 0f;
            for (int k = c.Cursor; k < end && k + 1 < c.Path.Count; k++) toEnd += Geo.DistXZ(c.Path[k], c.Path[k + 1]);
            // the goal: the player's lane (then along it to them) or the same road the other way (meeting them head on)
            Lane goal = Graph.Lanes[_playerLane];
            int rev = Graph.Reverse[_playerLane];
            float alongGoal = _playerIdx * 2f, alongRev = rev >= 0 ? MathF.Max(0f, Graph.Lanes[rev].Length - _playerIdx * 2f) : 0f;
            List<int> best = null; float bestCost = float.MaxValue; bool turn = false; int turnLane = -1, turnIdx = 0;
            foreach (int g in new[] { _playerLane, rev })
            {
                if (g < 0) continue;
                List<int> r = Graph.Route(here.ToNode, g, here.Road);
                if (r.Count == 0) continue;
                float cost = toEnd + (g == _playerLane ? alongGoal : alongRev);
                for (int q = 0; q + 1 < r.Count; q++) cost += Graph.Lanes[r[q]].Length + 6f;
                if (cost < bestCost) { bestCost = cost; best = r; }
            }
            // out of sight it may turn round on the spot: back the other way along its own road
            int back = Graph.Reverse[cur];
            if (c.Asleep && back >= 0 && Geo.DistXZ(c.Pos, player) > WakeDistance)
            {
                Lane bl = Graph.Lanes[back];
                int bi = 0; float bd = float.MaxValue;
                for (int q = 0; q < bl.Pts.Length; q++) { float d = Geo.DistXZ(bl.Pts[q], c.Pos); if (d < bd) { bd = d; bi = q; } }
                float rest = MathF.Max(0f, bl.Length - bi * 2f), cost = float.MaxValue;
                List<int> after = null;
                if (back == _playerLane && bi <= _playerIdx) cost = (_playerIdx - bi) * 2f;
                else if (back == rev && rev >= 0 && bi <= bl.Pts.Length - 1 - _playerIdx) cost = (bl.Pts.Length - 1 - _playerIdx - bi) * 2f;
                else
                    foreach (int g in new[] { _playerLane, rev })
                    {
                        if (g < 0) continue;
                        List<int> r = Graph.Route(bl.ToNode, g, bl.Road);
                        if (r.Count == 0) continue;
                        float cst = rest + (g == _playerLane ? alongGoal : alongRev);
                        for (int q = 0; q + 1 < r.Count; q++) cst += Graph.Lanes[r[q]].Length + 6f;
                        if (cst < cost) { cost = cst; after = r; }
                    }
                if (cost + 40f < bestCost) { turn = true; turnLane = back; turnIdx = bi; bestCost = cost; best = after; }
            }
            if (turn)
            {
                Lane bl = Graph.Lanes[turnLane];
                c.Path.Clear(); c.Limit.Clear(); c.Node.Clear(); c.LaneOf.Clear();
                for (int q = turnIdx; q < bl.Pts.Length; q++) { c.Path.Add(bl.Pts[q]); c.Limit.Add(bl.Limit); c.Node.Add(-1); c.LaneOf.Add(turnLane); }
                int index = _cars.IndexOf(c);
                if (c.Holding >= 0 && _lock[c.Holding] == index) _lock[c.Holding] = -1;
                c.Holding = -1; c.Cursor = 0; c.SleepAlong = 0f; c.LastLane = turnLane;
                if (best != null) foreach (int li in best) Extend(c, li);
                return;
            }
            if (best == null) return;
            if (end + 1 < c.Path.Count)
            {
                int n = c.Path.Count - (end + 1);
                c.Path.RemoveRange(end + 1, n); c.Limit.RemoveRange(end + 1, n); c.Node.RemoveRange(end + 1, n); c.LaneOf.RemoveRange(end + 1, n);
            }
            c.LastLane = cur;
            foreach (int li in best) Extend(c, li);
            c.RouteGoal = best[best.Count - 1];
        }

        /// <summary>
        /// A police car's own driving when it is not simply following its path: straight at the player once close, or parked
        /// behind them after pulling them over. False: drive the path like any car (on a chase: faster, through the junctions).
        /// </summary>
        bool PoliceDrive(Car c, int index, float dt, Vec3 playerPos)
        {
            if (c.Mode == PoliceMode.Patrol || c.Mode == PoliceMode.Respond) return false;
            VehicleController ctl = c.V.Controller;
            float dist = Geo.DistXZ(c.Pos, playerPos);
            if (c.Mode == PoliceMode.Stopped)
            {
                // the beacons on behind the stopped car while the ticket is written
                ctl.Input = new DriverInput { Brake = 1f }; c.Braking = true; c.Signal = 0;
                c.ModeClock += dt;
                if (c.ModeClock > 6f) { c.Mode = PoliceMode.Patrol; c.Direct = false; Rejoin(c); }
                return true;
            }
            if (!c.Direct && dist < 50f && MathF.Abs(playerPos.Y - c.Pos.Y) < 4f) c.Direct = true;
            else if (c.Direct && (dist > 80f || MathF.Abs(playerPos.Y - c.Pos.Y) > 6f)) { c.Direct = false; Rejoin(c); c.RouteClock = 0f; }
            if (!c.Direct) { PoliceRoute(c, dt); return false; }

            // straight at the player: where they will be in a moment
            Vec3 pv = Pedestrian.HasValue || Player == null ? Vec3.Zero : (Player.Body.Vel[Player.RefFront] + Player.Body.Vel[Player.RefRear]) * 0.5f;
            pv = new Vec3(pv.X, 0f, pv.Z);
            float ps = pv.Length;
            Vec3 aim = playerPos + pv * Math.Clamp(dist / 25f, 0.15f, 0.9f);
            float want;
            if (ps < 2f) want = Math.Clamp((dist - 7.5f) * 0.7f, 0f, 14f);          // they have stopped: pull up behind them
            else want = dist < 11f ? ps * 0.97f : ps + Math.Clamp((dist - 11f) * 0.55f, 0f, 20f);
            aim.Y = c.Pos.Y;
            float steer = Driver.SteerTo(c.V, aim, c.Speed);
            if (!ctl.EngineRunning && !ctl.EngineDead) ctl.TryStart();
            ctl.Parked = false;
            DriverInput input = Driver.Pedals(c.Speed, want, steer, 0.6f);
            ctl.Input = input;
            c.Braking = input.Brake > 0.1f;
            c.Signal = 0;
            bool dead = !ctl.EngineRunning || c.V.Body.Pos[c.V.RefRoof].Y < c.V.Body.Pos[c.V.RefRear].Y;
            if (dead) c.Wrecked += dt; else c.Wrecked = MathF.Max(0f, c.Wrecked - dt);
            c.Hazard = false;
            return true;
        }
    }
}
