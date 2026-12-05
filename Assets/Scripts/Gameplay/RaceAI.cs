using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>
    /// The computer drivers. Every car runs the same race craft: hold a lane, follow close behind in the draft,
    /// pull out and pass when a lane is free and the car ahead is slower or the draft gives a run, defend against
    /// a car that is trying to pass, drop back to the bottom line when it is clear, steer round wrecks, and slow
    /// down under a caution. Cars near the player do this with their pedals and steering wheel in the full
    /// soft-body simulation; cars far away do the very same thing with a power / drag / grip model instead.
    /// </summary>
    public sealed partial class RaceDirector
    {
        /// <summary>How hard a driver corrects being off the chosen line (per metre) and sliding sideways (per m/s).</summary>
        public static float SteerP = 0.2f, SteerD = 0.15f, GripFactor = 0.46f;

        /// <summary>Most cars simulated as full soft bodies at once (the nearest to the player). 0 = all of them.</summary>
        public int MaxAwake;
        /// <summary>A wreck or a stopped car on the racing surface: everybody slows down and nobody passes.</summary>
        public bool Caution;
        public int Cautions, Overtakes;
        float _greenClock;

        float Half { get { return Track.Width * 0.5f; } }
        float LaneU(int lane) { return _lanes[Math.Clamp(lane, 0, _lanes.Length - 1)]; }

        int NearestLane(float u)
        {
            int best = 0;
            for (int i = 1; i < _lanes.Length; i++) if (MathF.Abs(_lanes[i] - u) < MathF.Abs(_lanes[best] - u)) best = i;
            return best;
        }

        static float CarSpeed(RaceEntry e) { return e.Asleep ? e.SleepSpeed : e.Car.Controller.Speed; }

        /// <summary>The cornering grip this driver trusts, with a little spread between drivers.</summary>
        float GripOf(RaceEntry e)
        {
            // what a driver dares to ask of the tyres in a turn, with a ceiling: the grippiest slicks do not make the
            // car any more forgiving when it is in someone's dirty air or bumped mid-corner
            float g = PaceGrip > 0f ? PaceGrip : MathF.Min(e.Car.Spec.Grip * GripFactor, 0.5f);
            // in another car's dirty air the nose has less downforce: a driver who knows it turns in slower
            float dirty = 0.82f + 0.18f * e.Car.Controller.FrontDownforceScale;
            // and on a damaged tyre the driver feels the car is loose and backs off to what it will still take
            return g * (0.955f + 0.045f * e.Skill) * dirty * (e.Asleep ? 1f : 0.35f + 0.65f * TyreGrip(e.Car));
        }

        /// <summary>The fastest this driver would go here in this lane: the turns ahead, braking for them.</summary>
        float TrackSpeed(RaceEntry e, float u)
        {
            int n = Track.Count, i0 = (int)(e.S / TrackInfo.Step) % n;
            float grip = GripOf(e), target = PaceCap > 0f ? PaceCap : 150f;
            // the higher lanes are not taken any faster than the bottom one: the extra radius would allow a little more,
            // but there is less room to run wide, and up there a car that slides has nowhere to go but the wall
            float bottom = LaneU(0);
            for (int k = 0; k < 110; k += 2)
            {
                float vc = MathF.Min(Track.CornerSpeed((i0 + k) % n, u, grip), Track.CornerSpeed((i0 + k) % n, bottom, grip));
                target = MathF.Min(target, MathF.Sqrt(vc * vc + 2f * 7.5f * k * TrackInfo.Step));
            }
            return target;
        }

        /// <summary>Nearest car ahead whose body overlaps the corridor of lateral position <paramref name="u"/>.</summary>
        RaceEntry AheadIn(RaceEntry e, float u, float range, out float gap)
        {
            RaceEntry best = null; gap = float.MaxValue;
            foreach (RaceEntry o in Entries)
            {
                if (o == e || Gone(o)) continue;
                if (MathF.Abs(o.U) > Half + 2f) continue;                      // off the racing surface: not in anyone's way
                float d = Ahead(e, o);
                if (d <= 0.5f || d > range) continue;
                // anything whose body overlaps my path, or that is really moving across into it
                bool crossing = !o.Player && !o.Towed && CarSpeed(o) > 5f && MathF.Abs(o.U - o.CommandU) < 3f && MathF.Abs(o.CommandU - u) < 2.8f;
                if (MathF.Abs(o.U - u) > 2.8f && !crossing) continue;
                if (d < gap) { gap = d; best = o; }
            }
            return best;
        }

        /// <summary>Is the lane at <paramref name="u"/> free from <paramref name="back"/> metres behind to <paramref name="front"/> ahead?</summary>
        bool LaneClear(RaceEntry e, float u, float back, float front)
        {
            foreach (RaceEntry o in Entries)
            {
                if (o == e || Gone(o)) continue;
                float d = Ahead(e, o);
                // a faster car coming up from behind needs more room: allow for it closing in over the next seconds
                float behind = back + MathF.Max(0f, CarSpeed(o) - CarSpeed(e)) * 2.5f;
                // and a slower car ahead will be reached sooner
                float ahead = front + MathF.Max(0f, CarSpeed(e) - CarSpeed(o)) * 2.5f;
                if (d < -behind || d > ahead) continue;
                // a car in the lane, or one already moving into it
                if (MathF.Abs(o.U - u) < 2.5f || MathF.Abs(o.CommandU - u) < 2.0f && !o.Player) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ flags, wrecks, who is simulated

        /// <summary>
        /// A car that others must steer round: wrecked, spun, pointing the wrong way or stopped on the racing surface.
        /// A car that is merely slow in a queue behind one is not.
        /// </summary>
        bool IsObstacle(RaceEntry o)
        {
            if (o.Towed) return MathF.Abs(o.U) < Half + 2f;     // still being hooked or pulled off the racing surface
            if (o.Finished) return false;
            if (MathF.Abs(o.U) > Half + 2f) return false;
            if (o.Retired || o.RecoverClock > 0f || o.StuckClock > 0.8f) return true;
            if (!o.Asleep)
            {
                SoftBody b = o.Car.Body;
                Vec3 fwd = (b.Pos[o.Car.RefFront] - b.Pos[o.Car.RefRear]).Normalized, tan, right;
                Track.At(o.S, 0f, out tan, out right);
                if (Vec3.Dot(fwd, tan) < 0.5f) return true;               // turned sideways or round
            }
            float g;
            return CarSpeed(o) < 6f && AheadIn(o, o.U, 25f, out g) == null; // stopped, and not just queueing
        }

        /// <summary>Damaged too badly to carry on.</summary>
        static bool Wrecked(RaceEntry o)
        {
            if (o.Retired || !o.Car.Controller.EngineRunning || o.Car.Body.BrokenBeamCount > 40 || o.Recoveries > 3) return true;
            if (o.Asleep) return false;
            Vehicle v = o.Car; SoftBody b = v.Body;
            bool upsideDown = b.Pos[v.RefRoof].Y < b.Pos[v.RefRear].Y;
            int flats = 0; bool collapsed = false;
            foreach (WheelInfo w in v.Wheels) { if (w.Flat) flats++; if (w.RimBroken) collapsed = true; }
            return upsideDown || flats >= 2 || collapsed;
        }

        /// <summary>The nearest tow truck at work on the racing surface ahead, within <paramref name="range"/> m and <paramref name="width"/> m of this car's line.</summary>
        TowTruck TruckAhead(RaceEntry e, float range, float width)
        {
            TowTruck best = null; float bestD = range;
            foreach (TowTruck t in Trucks)
            {
                if (!t.Busy || t.PlayerDriven || MathF.Abs(t.U) > Half + 3f) continue;
                float d = Wrapped(t.S - e.S);
                if (d > 0f && d < bestD && MathF.Abs(t.U - e.CommandU) < width) { best = t; bestD = d; }
            }
            return best;
        }

        void Flags(float dt)
        {
            if (Phase != RacePhase.Racing) return;
            bool wreck = false;
            foreach (RaceEntry o in Entries)
            {
                if (o.Towed) { if (MathF.Abs(o.U) < Half + 2f) wreck = true; continue; }
                bool stopped = IsObstacle(o) && Time > 8f;
                o.StoppedClock = stopped ? o.StoppedClock + dt : 0f;
                if (stopped && o.StoppedClock > 1.2f) wreck = true;
                if (o.TowPending || o.Finished) continue;
                // a wrecked car gets the wrecker; one that only spun gets going again by itself (or is fetched when it cannot)
                // the same rule for everybody, the player included: a driver who gets going again before the truck has
                // hooked up simply drives off and the call is cancelled
                bool call = o.StoppedClock > 2.5f && Wrecked(o) || o.StoppedClock > 15f;
                if (call) RequestTow(o);
            }
            // a wrecker working on the racing surface keeps the field slow
            foreach (TowTruck t in Trucks) if (t.Busy && MathF.Abs(t.U) < Half + 1f) wreck = true;
            if (wreck && !Caution) { Caution = true; Cautions++; Messages.Add("race.caution"); }
            if (Caution)
            {
                _greenClock = wreck ? 0f : _greenClock + dt;
                if (_greenClock > 6f) { Caution = false; Messages.Add("race.green"); }
            }
        }

        /// <summary>Only the cars nearest the player are full soft bodies; the rest are carried along by the same driver logic.</summary>
        /// <summary>The car the simulation centres on (the player's, or for tests any other).</summary>
        public RaceEntry Focus;
        /// <summary>Where the player really is when not in their race car (on foot, or driving something else).</summary>
        public Vec3? FocusPoint;

        void ChooseAwake()
        {
            RaceEntry me = Focus ?? PlayerEntry;
            if (MaxAwake <= 0 || me == null) return;
            Vec3 mp = FocusPoint ?? Centre(me);
            List<RaceEntry> ai = new List<RaceEntry>();
            foreach (RaceEntry e in Entries) if (!e.Player && !e.Towed && e != me) ai.Add(e);
            ai.Sort((a, b) => Geo.DistXZ(Centre(a), mp).CompareTo(Geo.DistXZ(Centre(b), mp)));
            for (int i = 0; i < ai.Count; i++)
            {
                RaceEntry e = ai[i];
                // a car that is off its line, spinning or wrecked stays simulated until it has sorted itself out
                bool busy = e.RecoverClock > 0f || e.StuckClock > 0f || e.Retired || e.TowPending || e.PitOut || e.PitBound || e.EngineOut || e.ServiceLeft > 0f;
                if (!e.Asleep && i >= MaxAwake + 2 && !busy) Sleep(e);
                else if (e.Asleep && i < MaxAwake && !Overlaps(e)) Wake(e);
            }
        }

        /// <summary>Would this car wake up inside another (simulated) one? Then it waits a moment.</summary>
        bool Overlaps(RaceEntry e)
        {
            foreach (RaceEntry o in Entries)
            {
                if (o == e || o.Asleep || Gone(o)) continue;
                if (MathF.Abs(Ahead(e, o)) < (e.Length + o.Length) * 0.5f + 1f && MathF.Abs(o.U - e.U) < 2.6f) return true;
            }
            return false;
        }

        static Vec3 Centre(RaceEntry e) { return (e.Car.Body.Pos[e.Car.RefFront] + e.Car.Body.Pos[e.Car.RefRear]) * 0.5f; }

        void Sleep(RaceEntry e)
        {
            Vehicle v = e.Car;
            Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
            e.Clearance = o.Y - Map.Terrain.Height(o.X, o.Z);
            e.SleepSpeed = MathF.Max(0f, v.Controller.Speed);
            e.LatRate = 0f;
            e.Asleep = true;
            v.Body.Frozen = true;
        }

        void Wake(RaceEntry e)
        {
            Vehicle v = e.Car;
            Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
            Vec3 tan, right; Track.At(e.S, 0f, out tan, out right);
            SoftBody b = v.Body;
            Vec3 vel = f * e.SleepSpeed + right * e.LatRate;
            for (int i = 0; i < b.NodeCount; i++) { b.Vel[i] = vel; b.Force[i] = Vec3.Zero; }
            foreach (WheelInfo w in v.Wheels) w.Spin = e.SleepSpeed / w.Radius;
            v.Controller.Parked = false;
            e.Asleep = false;
            b.Frozen = false;
        }

        // ------------------------------------------------------------------ decisions

        /// <summary>What the driver wants: which lane, how fast. Same for simulated and carried cars.</summary>
        void Decide(RaceEntry e, float dt)
        {
            if (e.Retired) { e.TargetSpeed = 0f; return; }
            if (PitOutDecide(e)) return;
            if (PitInDecide(e, dt)) return;
            float v = CarSpeed(e);
            e.ModeClock -= dt; e.DecideClock -= dt;
            float laneU = LaneU(e.Lane);

            // ---- the lane: decided a few times a second, with some commitment ----
            if (e.DecideClock <= 0f)
            {
                e.DecideClock = 0.2f;
                // in a turn the car already needs all its grip to hold its line: changing lanes there sends it up into
                // the wall. Lane changes happen on the straights and on the way out of a turn - except to miss a wreck.
                bool straight = Straightish(e);
                float gap;
                RaceEntry lead = AheadIn(e, e.CommandU, 45f, out gap);

                // a wreck or a stopped car ahead in my line: go round it on the side with most room
                RaceEntry wreck = null; float wreckGap = float.MaxValue;
                foreach (RaceEntry o in Entries)
                {
                    if (!IsObstacle(o) || o == e) continue;
                    float d = Ahead(e, o);
                    if (d > 0f && d < 170f && d < wreckGap && MathF.Abs(o.U - e.CommandU) < 3.4f) { wreck = o; wreckGap = d; }
                }
                float wreckU = wreck != null ? wreck.U : 0f;
                // a tow truck at work on the racing surface: give it room, the same as a wreck
                TowTruck truck = TruckAhead(e, 170f, 4f);
                if (truck != null && Wrapped(truck.S - e.S) < wreckGap) { wreckGap = Wrapped(truck.S - e.S); wreckU = truck.U; }
                if (wreck != null || truck != null)
                {
                    int best = e.Lane; float room = -1f;
                    for (int l = 0; l < _lanes.Length; l++)
                    {
                        float clearance = MathF.Abs(_lanes[l] - wreckU);
                        if (clearance > room && (l == e.Lane || LaneClear(e, _lanes[l], 8f, 20f))) { room = clearance; best = l; }
                    }
                    e.Lane = best; e.Mode = AiMode.Avoid; e.ModeClock = 1.5f;
                }
                else if (e.Mode == AiMode.Avoid && e.ModeClock <= 0f) e.Mode = AiMode.Follow;

                // after the chequered flag: a cool-down lap in its lane, no more racing
                bool green = !Caution && !NoPassing && Phase == RacePhase.Racing && !e.Finished && !e.PitBound;
                if (green && e.Mode != AiMode.Avoid && straight)
                {
                    float myPace = TrackSpeed(e, laneU);
                    if (e.Mode == AiMode.Pass)
                    {
                        // the pass is done once the other car is a few lengths behind; give up if this lane is blocked too
                        float d = e.PassTarget != null ? Ahead(e, e.PassTarget) : -99f;
                        RaceEntry block = AheadIn(e, laneU, 12f, out gap);
                        if (d < -7f) { e.Mode = AiMode.Return; e.ModeClock = 1.5f; }
                        else if (block != null && e.ModeClock <= 0f) e.Mode = AiMode.Follow;
                        else if (e.ModeClock < -6f) e.Mode = AiMode.Follow;
                    }
                    else if (e.Mode == AiMode.Return || e.Mode == AiMode.Defend)
                    {
                        // the bottom lane is the shortest way round: drop back down when it is clear
                        if (e.Lane > 0 && e.ModeClock <= 0f && LaneClear(e, LaneU(e.Lane - 1), 9f, 16f)) { e.Lane--; e.ModeClock = 1.2f; }
                        if (e.Lane == 0 || e.ModeClock < -5f) e.Mode = AiMode.Follow;
                    }

                    if (e.Mode == AiMode.Follow && lead != null && e.ModeClock <= 0f)
                    {
                        float leadV = CarSpeed(lead), closing = v - leadV;
                        // reasons to go for it: faster than the car ahead, a run in the draft, or simply a feisty driver
                        bool run = gap < 30f && (closing > 0.6f || myPace > TrackSpeed(lead, lead.CommandU) + 0.4f || gap < 16f && e.Car.Controller.DragScale < 0.85f);
                        bool urge = gap < 20f && Rnd(e) < e.Aggression * 0.08f;
                        if (run || urge)
                        {
                            int[] tryLanes = Rnd(e) < 0.5f ? new[] { e.Lane - 1, e.Lane + 1 } : new[] { e.Lane + 1, e.Lane - 1 };
                            foreach (int l in tryLanes)
                            {
                                if (l < 0 || l >= _lanes.Length) continue;
                                if (!LaneClear(e, _lanes[l], 9f, gap + 14f)) continue;
                                e.Lane = l; e.Mode = AiMode.Pass; e.PassTarget = lead; e.ModeClock = 2.5f;
                                break;
                            }
                        }
                    }

                    // defend: a car close behind is pulling out to pass - move across once to take its line away
                    if (e.Mode == AiMode.Follow && Time - e.LastDefended > 8f)
                        foreach (RaceEntry o in Entries)
                        {
                            if (o == e || o.Player || o.Mode != AiMode.Pass || o.PassTarget != e) continue;
                            float behind = -Ahead(e, o);
                            if (behind < 8f || behind > 26f) continue;          // only before it is alongside
                            if (Rnd(e) > e.Aggression) continue;
                            int l = NearestLane(o.CommandU);
                            if (l == e.Lane || !LaneClear(e, _lanes[l], 6f, 25f)) continue;
                            e.Lane = l; e.Mode = AiMode.Defend; e.ModeClock = 2.5f; e.LastDefended = Time; e.Defences++;
                            break;
                        }
                }
                else if (!green && e.Mode != AiMode.Avoid && e.Mode != AiMode.Follow) e.Mode = AiMode.Follow;
                // a hot engine: no more racing - down to the bottom lane (the side pit road is on) when it is clear
                if (e.PitBound && e.Mode != AiMode.Avoid && e.Lane > 0 && straight && LaneClear(e, LaneU(e.Lane - 1), 9f, 16f)) e.Lane--;
                laneU = LaneU(e.Lane);
            }

            // ---- the speed: the turns ahead, the car ahead, the flag ----
            float target = TrackSpeed(e, laneU);
            if (Phase == RacePhase.Countdown) target = 0f;
            float g2;
            RaceEntry ahead = AheadIn(e, e.CommandU, 80f, out g2);
            if (ahead != null)
            {
                float av = CarSpeed(ahead);
                // close up into the draft, but keep a gap (bumper to bumper) that leaves room to react
                float clear = g2 - (e.Length + ahead.Length) * 0.5f;
                float want = 3.5f + 0.16f * v + (Caution ? 10f : 0f);
                float follow = av + (clear - want) * 0.6f;
                float closing = v - av;
                if (closing > 0f && clear / closing < 1.6f) follow = MathF.Min(follow, av - 3f);   // about to hit it
                if (clear < 1.5f) follow = MathF.Min(follow, av - 4f);
                target = MathF.Min(target, MathF.Max(0f, follow));
            }
            // a wreck in the lane right ahead: slow right down
            foreach (RaceEntry o in Entries)
            {
                if (!IsObstacle(o) || o == e) continue;
                float d = Ahead(e, o);
                if (d > 0f && d < 120f && MathF.Abs(o.U - e.CommandU) < 3.2f) target = MathF.Min(target, 12f + MathF.Sqrt(2f * 6f * MathF.Max(0f, d - 14f)));
            }
            TowTruck tk = TruckAhead(e, 120f, 3.8f);
            if (tk != null) target = MathF.Min(target, 12f + MathF.Sqrt(2f * 6f * MathF.Max(0f, Wrapped(tk.S - e.S) - 14f)));
            // a hot engine is nursed to the pits: lower revs, less heat
            if (e.PitBound)
            {
                float temp = e.Car.Controller.CoolantTemp;
                target = MathF.Min(target, TrackSpeed(e, laneU) * (temp > 120f ? 0.6f : 0.8f));
            }
            if (Caution || e.Finished) target = MathF.Min(target, Track.Length < 1500f ? 27f : 35f);
            // the car is washing up the banking (pushing): ease off until it comes back down to its line
            float slide = e.U - e.CommandU;
            if (slide > 2.0f) target = MathF.Min(target, v - 1f);
            // well off its line either way (knocked aside, a moment of oversteer): settle the car before speeding up again
            if (MathF.Abs(slide) > 2.5f) target = MathF.Min(target, MathF.Max(v - 1.5f, TrackSpeed(e, e.U) * 0.9f));
            e.TargetSpeed = target;
        }

        /// <summary>No turn right here or just ahead (the car is on a straight or already unwinding out of a turn).</summary>
        bool Straightish(RaceEntry e)
        {
            int n = Track.Count, i0 = (int)(e.S / TrackInfo.Step) % n;
            float kMax = 0f; foreach (float k in Track.Curvature) kMax = MathF.Max(kMax, k);
            float here = Track.Curvature[i0], ahead = 0f;
            for (int k = 0; k < 30; k++) ahead = MathF.Max(ahead, Track.Curvature[(i0 + k) % n]);
            bool unwinding = here < kMax * 0.75f && Track.Curvature[(i0 + 10) % n] < here;
            return ahead < kMax * 0.25f || unwinding;
        }

        /// <summary>A driver's dice: deterministic, so a race replays the same way.</summary>
        float Rnd(RaceEntry e)
        {
            uint h = (uint)(e.Grid * 2654435761u) ^ (uint)(Time * 97f) * 2246822519u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return (h & 0xffff) / 65536f;
        }

        /// <summary>
        /// Lateral position command: towards the chosen lane at a steady rate, never into a car alongside,
        /// and always with a little room between door panels.
        /// </summary>
        void SteerLane(RaceEntry e, float dt)
        {
            bool pit = e.PitOut || e.PitCommit;
            float want = pit ? e.PitWant : LaneU(e.Lane), push = 0f;
            // a lane change that has not finished by the turn waits: the car holds its line through the turn
            if (e.Mode != AiMode.Avoid && !pit && !Straightish(e)) want = e.CommandU;
            foreach (RaceEntry o in Entries)
            {
                if (o == e || Gone(o)) continue;
                float d = Ahead(e, o), du = o.U - e.CommandU;
                if (MathF.Abs(d) > (e.Length + o.Length) * 0.5f + 1.5f || MathF.Abs(du) > 3.3f) continue;
                // side by side: never move towards it, and ease away when too close
                if (MathF.Sign(want - e.CommandU) == MathF.Sign(du)) want = e.CommandU;
                if (MathF.Abs(du) < 2.7f) push += du > 0f ? -1f : 1f;
            }
            want = Math.Clamp(want + push * 0.8f, e.PitCommit ? Track.PitU - Track.PitHalf + 1.2f : e.PitOut ? Track.PitU - 1f : -Half + 2.1f, Half - 3.3f);
            float latMax = e.PitCommit ? 4.5f : 2.4f;
            float rate = Math.Clamp(want - e.CommandU, -latMax * dt, latMax * dt);
            e.CommandU += rate;
            e.LatRate = rate / MathF.Max(1e-3f, dt);
        }

        // ------------------------------------------------------------------ doing it: in the simulation ...

        void Drive(RaceEntry e, float dt)
        {
            VehicleController ctl = e.Car.Controller;
            if (e.Retired) { ctl.Input = new DriverInput { Brake = 1f }; ctl.Parked = MathF.Abs(ctl.Speed) < 1f; return; }
            if (Phase == RacePhase.Countdown) return;
            float v = ctl.Speed;
            SoftBody b = e.Car.Body;
            Vec3 fwd = (b.Pos[e.Car.RefFront] - b.Pos[e.Car.RefRear]).Normalized;
            Vec3 tan, right; Track.At(e.S, 0f, out tan, out right);
            float heading = Vec3.Dot(fwd, tan);
            bool upsideDown = b.Pos[e.Car.RefRoof].Y < b.Pos[e.Car.RefRear].Y;

            if (!ctl.EngineRunning && !ctl.TryStart() || upsideDown && MathF.Abs(v) < 1f)
            {
                e.StuckClock += dt;
                if (e.StuckClock > 4f) e.Retired = true;
                ctl.Input = new DriverInput { Brake = 1f };
                return;
            }
            // spun round or stuck against the wall: back out and point the right way again
            if (e.RecoverClock > 0f)
            {
                e.RecoverClock -= dt;
                ctl.AutoReverse = true;
                float side = Vec3.Dot(fwd, right) > 0f ? 1f : -1f;
                ctl.Input = e.RecoverClock > 2.6f ? new DriverInput { Brake = 1f } : new DriverInput { Brake = 0.8f, Steer = side };
                if (e.RecoverClock <= 0f) { ctl.AutoReverse = false; e.StuckClock = 0f; if (ctl.Gear < 0) ctl.Gear = 1; }
                return;
            }
            // stuck means: pointing the wrong way, or not moving with nothing in front - not waiting in a queue
            float qGap;
            bool queueing = AheadIn(e, e.U, 14f, out qGap) != null;
            bool stuck = heading < 0.2f || MathF.Abs(v) < 1.5f && e.TargetSpeed > 3f && !queueing;
            if (stuck) e.StuckClock += dt; else e.StuckClock = MathF.Max(0f, e.StuckClock - dt);
            if (e.StuckClock > 2.5f)
            {
                // backing out only when there is room behind; otherwise wait (and the others steer round)
                bool roomBehind = true;
                foreach (RaceEntry o in Entries)
                {
                    if (o == e || Gone(o)) continue;
                    float d = Ahead(e, o);
                    if (d < 0f && d > -10f && MathF.Abs(o.U - e.U) < 3f) { roomBehind = false; break; }
                }
                if (!roomBehind) { ctl.Input = new DriverInput { Brake = 1f }; return; }
                e.Recoveries++;
                if (e.Recoveries > 6) { e.Retired = true; return; }
                e.RecoverClock = 3.6f; e.StuckClock = 0f;
                return;
            }
            ctl.AutoReverse = false;
            if (ctl.Gear < 0) ctl.Gear = 1;

            SteerLane(e, dt);
            int n = Track.Count, i0 = (int)(e.S / TrackInfo.Step) % n;
            float look = 10f + 0.75f * MathF.Max(0f, v);
            Vec3 t2, r2; Vec3 aim = Track.At(e.S + look, e.CommandU, out t2, out r2);
            aim.Y = Map.Terrain.Height(aim.X, aim.Z) + e.Car.Spec.FloorY;
            float steer = Driver.SteerTo(e.Car, aim, v);
            // hold the line on the banking: correct the sideways offset, damp the sideways drift
            Vec3 velC = (b.Vel[e.Car.RefFront] + b.Vel[e.Car.RefRear]) * 0.5f;
            float vLat = velC.X * right.X + velC.Z * right.Z;
            // limited corrections: a car knocked well off its line is brought back calmly, not flung across the track
            float correct = Math.Clamp(SteerP * (e.CommandU - e.U), -0.3f, 0.3f) - Math.Clamp(SteerD * (vLat - e.LatRate), -0.3f, 0.3f);
            steer = Math.Clamp(steer + correct, -1f, 1f);
            // gentle on the throttle in the turns, lift if the tail is stepping out
            float bend = 0f;
            for (int k = 0; k < 16; k++) bend = MathF.Max(bend, Track.Curvature[(i0 + k) % n]);
            float inTurn = Math.Clamp(bend * 220f, 0f, 1f);
            DriverInput input = Driver.Pedals(v, e.TargetSpeed, steer, 0.5f - 0.38f * inTurn);
            input.Throttle = MathF.Min(input.Throttle, 1f - 0.45f * inTurn);
            if (inTurn > 0.3f && steer * Track.Curvature[i0] > 0f && MathF.Abs(steer) > 0.25f) input.Throttle *= 0.3f;
            // nursing a hot engine: never full throttle, the less the hotter it is
            if (e.PitBound) input.Throttle = MathF.Min(input.Throttle, ctl.CoolantTemp > 118f ? 0.35f : 0.6f);
            ctl.Input = input;
        }

        // ------------------------------------------------------------------ ... or carried along

        /// <summary>
        /// A car away from the player: no body simulation, but the same decisions, its own engine power, the air drag
        /// (with the draft) and the grip in the turns decide how fast it goes.
        /// </summary>
        void Glide(RaceEntry e, float dt)
        {
            Vehicle v = e.Car;
            VehicleSpec s = v.Spec;
            if (e.Retired) return;
            SteerLane(e, dt);
            float speed = e.SleepSpeed;
            // longitudinal: engine power at the wheels against air drag, limited by what the tyres transmit
            float power = s.PeakTorque * s.PeakRpm * (MathF.PI / 30f) * 0.8f;
            float drag = 0.6f * s.CdA * v.Controller.DragScale * speed * speed;
            float accel = MathF.Min(s.Grip * 9.81f * 0.55f, power / MathF.Max(6f, speed) / s.Mass) - drag / s.Mass;
            if (Phase == RacePhase.Countdown) accel = -8f;
            float dv = e.TargetSpeed - speed;
            speed += dv > 0f ? MathF.Min(dv, MathF.Max(0f, accel) * dt) : MathF.Max(dv, -8f * dt);
            e.SleepSpeed = MathF.Max(0f, speed);
            float s1 = e.S + e.SleepSpeed * dt;
            Vec3 tan, right;
            Vec3 p = Track.At(s1, e.CommandU, out tan, out right);
            // heading follows the lane change a little
            Vec3 dir = (tan * MathF.Max(1f, e.SleepSpeed) + right * e.LatRate).Normalized;
            Vec3 origin, r1, u1, f1;
            TrafficSystem.PoseOn(Map, p.X, p.Z, dir, out origin, out r1, out u1, out f1);
            origin = new Vec3(p.X, Map.Terrain.Height(p.X, p.Z) + e.Clearance, p.Z);
            SoftBody b = v.Body;
            Vec3 o0, fw0, up0, rt0; v.Frame(out o0, out fw0, out up0, out rt0);
            for (int i = 0; i < b.NodeCount; i++)
            {
                Vec3 l = b.Pos[i] - o0;
                float lx = Vec3.Dot(l, rt0), ly = Vec3.Dot(l, up0), lz = Vec3.Dot(l, fw0);
                b.Pos[i] = origin + r1 * lx + u1 * ly + f1 * lz;
                b.Vel[i] = f1 * e.SleepSpeed;
            }
            foreach (WheelInfo w in v.Wheels) { w.Spin = e.SleepSpeed / w.Radius; w.Angle += w.Spin * dt; w.SteerAngle = 0f; }
            v.Controller.Speed = e.SleepSpeed;
            v.Controller.Rpm = MathF.Min(s.Redline * 0.95f, 2500f + e.SleepSpeed * 85f);
        }
    }
}
