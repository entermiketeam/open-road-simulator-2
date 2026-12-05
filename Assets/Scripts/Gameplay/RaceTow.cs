using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>A wrecker on duty at a speedway: where it waits, where it is going, how fast.</summary>
    public sealed class TowTruck
    {
        public Vehicle Car;
        public float HomeS, HomeU;
        public TowJob Job;
        /// <summary>Driving home after dropping a car off.</summary>
        public bool Returning;
        internal TowPath Path;
        internal float D, Speed, Yaw;
        internal bool Reversing;
        internal int Hint = -1;
        public float S, U;
        internal Vec3[] Local;
        public bool Busy { get { return Job != null || Returning; } }
        /// <summary>Borrowed by the player: out of service until they get out again.</summary>
        public bool PlayerDriven;
    }

    public enum TowStage { Waiting, Approach, Reverse, Hook, Towing, Repair, Done }

    /// <summary>One car that has to be fetched: the truck sent for it, the way to the pits, the box it goes to.</summary>
    public sealed class TowJob
    {
        public RaceEntry Entry;
        public TowTruck Truck;
        public TowStage Stage;
        public float Clock, Waited;
        public int Box;
        /// <summary>+1 towed in the race direction, -1 against it.</summary>
        public int Dir = 1;
        /// <summary>Third trip of the day: the car goes behind the wall and stays there.</summary>
        public bool Retire;
        internal TowPath Path;
        internal Vec3[] Local;
        internal Vec3 O0, R0, U0, F0, CarO;
        internal float Hitch, CarEnd;
    }

    /// <summary>A polyline on the ground (x/z) with distances along it.</summary>
    internal sealed class TowPath
    {
        public readonly List<Vec3> P = new List<Vec3>();
        public readonly List<float> D = new List<float>();
        public float Length { get { return D.Count > 0 ? D[D.Count - 1] : 0f; } }

        public void Add(Vec3 p)
        {
            p = new Vec3(p.X, 0f, p.Z);
            if (P.Count > 0 && Geo.DistXZ(P[P.Count - 1], p) < 0.05f) return;
            D.Add(P.Count == 0 ? 0f : D[D.Count - 1] + Geo.DistXZ(P[P.Count - 1], p));
            P.Add(p);
        }

        public Vec3 At(float d)
        {
            if (P.Count == 1) return P[0];
            d = Math.Clamp(d, 0f, Length);
            int i = 1; while (i < P.Count - 1 && D[i] < d) i++;
            float seg = D[i] - D[i - 1], t = seg > 1e-4f ? (d - D[i - 1]) / seg : 1f;
            return P[i - 1] + (P[i] - P[i - 1]) * t;
        }

        public Vec3 Dir(float d)
        {
            if (P.Count < 2) return new Vec3(0f, 0f, 1f);
            Vec3 a = At(MathF.Max(0f, d - 1f)), b = At(MathF.Min(Length, d + 1f));
            Vec3 v = new Vec3(b.X - a.X, 0f, b.Z - a.Z);
            return v.Length > 1e-4f ? v.Normalized : new Vec3(P[P.Count - 1].X - P[0].X, 0f, P[P.Count - 1].Z - P[0].Z).Normalized;
        }

        /// <summary>The slowest the truck should be going at distance <paramref name="d"/>: for the sharp corners ahead and the stop at the end.</summary>
        public float Limit(float d, float vmax, float decel)
        {
            float lim = MathF.Sqrt(2f * decel * MathF.Max(0f, Length - d));
            for (int i = 1; i < P.Count - 1; i++)
            {
                if (D[i] < d) continue;
                if (D[i] - d > 120f) break;
                Vec3 a = (P[i] - P[i - 1]), b = (P[i + 1] - P[i]);
                float la = a.Length, lb = b.Length;
                if (la < 1e-3f || lb < 1e-3f) continue;
                float cos = Vec3.Dot(a, b) / (la * lb);
                float turn = MathF.Acos(Math.Clamp(cos, -1f, 1f));
                float vc = turn > 0.6f ? 5f : turn > 0.3f ? 9f : turn > 0.12f ? 16f : vmax;
                lim = MathF.Min(lim, MathF.Sqrt(vc * vc + 2f * decel * (D[i] - d)));
            }
            return MathF.Min(vmax, lim);
        }
    }

    /// <summary>
    /// The track service. A car that is wrecked on the racing surface (engine dead, badly broken, upside down or
    /// stuck) gets a wrecker: the nearest free truck drives round the inside of the track, backs up to the car,
    /// lifts it by the nearest end and tows it to a pit box. The crew repairs it in a few seconds and the car goes
    /// back into the race from pit road. The caution stays out while the truck is on the racing surface.
    /// </summary>
    public sealed partial class RaceDirector
    {
        public readonly List<TowTruck> Trucks = new List<TowTruck>();
        public readonly List<TowJob> TowJobs = new List<TowJob>();
        /// <summary>Completed tows (cars repaired and sent back, or retired).</summary>
        public int TowsDone;

        public const float RepairTime = 3f;
        const float TruckSpeed = 45f, TowSpeed = 40f, TruckAccel = 5f, TruckDecel = 6f, HookTime = 2f, ReverseSpeed = 3.5f, Gap = 1.1f;

        /// <summary>The service road round the inside of the track, between the apron and the inner barrier (and in pit road on the front straight).</summary>
        float RingU { get { return -Half - Track.Apron - 6f; } }

        /// <summary>Parks a wrecker at the pit exit (the first one) or halfway round the lap, inside the track.</summary>
        public TowTruck AddTruck(Vehicle truck)
        {
            float s, u;
            if (Trucks.Count % 2 == 0) { s = Track.PitTo - 6f - 12f * (Trucks.Count / 2); u = Track.PitU - Track.PitHalf - 4f; }
            else { s = Track.Length * 0.5f + 12f * (Trucks.Count / 2); u = -Half - Track.Apron - 10f; }
            TowTruck t = new TowTruck { Car = truck, HomeS = s, HomeU = u, Local = truck.LocalRest };
            Vec3 tan, right; Vec3 p = Track.At(s, u, out tan, out right);
            t.Yaw = MathF.Atan2(tan.X, tan.Z);
            PoseTruck(t, p, 0f);
            truck.Controller.Parked = true;
            truck.Body.Frozen = true;
            t.S = Track.Wrap(s); t.U = u;
            Trucks.Add(t);
            return t;
        }

        public TowTruck TruckOf(Vehicle v) { foreach (TowTruck t in Trucks) if (t.Car == v) return t; return null; }

        /// <summary>The player climbs into an idle wrecker: it becomes an ordinary car until they get out. False while it is on a job.</summary>
        public bool TakeTruck(Vehicle v)
        {
            TowTruck t = TruckOf(v);
            if (t == null || t.Job != null) return false;
            t.PlayerDriven = true; t.Returning = false; t.Path = null; t.Speed = 0f; t.Reversing = false;
            SoftBody b = v.Body;
            for (int i = 0; i < b.NodeCount; i++) { b.Vel[i] = Vec3.Zero; b.Force[i] = Vec3.Zero; }
            b.Frozen = false;
            v.Controller.Parked = true;
            return true;
        }

        /// <summary>The player has got out of a borrowed wrecker: it goes back on duty and drives home from where it was left.</summary>
        public void ReturnTruck(Vehicle v)
        {
            TowTruck t = TruckOf(v);
            if (t == null || !t.PlayerDriven) return;
            t.PlayerDriven = false;
            Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
            t.Yaw = MathF.Atan2(f.X, f.Z);
            v.Body.Frozen = true;
            v.Controller.Parked = true;
            PoseTruck(t, o, 0f);
            Release(t);
        }

        /// <summary>Calls the wrecker for a car. False when it is already on its way, or the car is not in a state to be fetched.</summary>
        public bool RequestTow(RaceEntry e)
        {
            if (e == null || e.TowPending || e.Towed || e.Finished || Phase == RacePhase.Countdown) return false;
            if (Trucks.Count == 0) return false;
            // one repair at a time: not while the crew is already working on it in its box, never a second job for the same car
            if (e.ServiceLeft > 0f) return false;
            foreach (TowJob other in TowJobs) if (other.Entry == e && other.Stage != TowStage.Done) return false;
            TowJob j = new TowJob { Entry = e, Stage = TowStage.Waiting, Retire = !e.Player && e.Tows >= 3 };
            e.TowPending = true; e.Tows++;
            TowJobs.Add(j);
            if (e.Player) Messages.Add("race.tow_called");
            else Messages.Add("race.tow_ai:" + (e.Team != null ? e.Team.Number : 0));
            return true;
        }

        /// <summary>Is the car being fetched, towed or repaired?</summary>
        public static bool InService(RaceEntry e) { return e.TowPending || e.Towed; }

        /// <summary>A car that is out of everybody's way: towed and already off the racing surface.</summary>
        bool Gone(RaceEntry o) { return o.Towed && MathF.Abs(o.U) > Half + 2f; }

        void UpdateTows(float dt)
        {
            // trucks still out on the track keep the caution flying
            for (int i = TowJobs.Count - 1; i >= 0; i--)
            {
                TowJob j = TowJobs[i];
                StepJob(j, dt);
                if (j.Stage == TowStage.Done) TowJobs.RemoveAt(i);
            }
            foreach (TowTruck t in Trucks)
            {
                if (t.Job != null || !t.Returning || t.PlayerDriven) continue;
                if (DriveTruck(t, dt, TruckSpeed)) { t.Returning = false; t.Speed = 0f; }
            }
            // free trucks go to the cars waiting longest
            foreach (TowJob j in TowJobs)
            {
                if (j.Stage != TowStage.Waiting) continue;
                // a car with a dead engine may still be rolling: the truck is sent to where it comes to rest
                if (!j.Entry.Asleep && MathF.Abs(j.Entry.Car.Controller.Speed) > 3f) continue;
                j.Waited += dt;
                TowTruck best = null; float bestD = float.MaxValue;
                foreach (TowTruck t in Trucks)
                {
                    if (t.Job != null || t.PlayerDriven) continue;
                    float d = MathF.Abs(Wrapped(j.Entry.S - t.S));
                    if (d < bestD) { bestD = d; best = t; }
                }
                if (best != null) Dispatch(j, best);
                else if (j.Waited > 30f) Teleport(j);        // a big pile-up and every truck busy: the car is craned away
            }
        }

        float Wrapped(float d) { float L = Track.Length; d %= L; if (d > L * 0.5f) d -= L; else if (d < -L * 0.5f) d += L; return d; }

        /// <summary>Distance from the car's frame origin to its front (dir +1) or rear end (dir -1).</summary>
        static float EndOf(Vehicle v, int dir)
        {
            float zMin = 0f, zMax = 0f;
            foreach (Vec3 q in v.LocalRest) { zMin = MathF.Min(zMin, q.Z); zMax = MathF.Max(zMax, q.Z); }
            return dir > 0 ? zMax : -zMin;
        }

        /// <summary>A free pit box for the repair: the one nearest the pit exit that no other job is using.</summary>
        int FreeBox()
        {
            for (int k = Track.PitBoxes.Count - 1; k >= 0; k--) if (!BoxUsed(k, null)) return k;
            return Track.PitBoxes.Count - 1;
        }

        float SRel(float s) { return s > Track.Length * 0.5f ? s - Track.Length : s; }

        /// <summary>
        /// A route from (s0, u0) to (s1, u1): across to the service road, round the inside of the track the short way,
        /// and across again at the end.
        /// </summary>
        TowPath Route(float s0, float u0, float s1, float u1, out int dir)
        {
            float delta = Wrapped(s1 - s0);
            dir = delta >= 0f ? 1 : -1;
            float e1 = s0 + delta, ring = RingU;
            TowPath path = new TowPath();
            Vec3 tan, right;
            path.Add(Track.At(s0, u0, out tan, out right));
            float lat0 = MathF.Abs(u0 - ring) > 0.5f ? MathF.Max(6f, MathF.Abs(u0 - ring) * 1.3f) : 0f;
            float lat1 = MathF.Abs(u1 - ring) > 0.5f ? MathF.Max(6f, MathF.Abs(u1 - ring) * 1.3f) : 0f;
            if (MathF.Abs(delta) < lat0 + lat1 + 6f)
            {
                // close by: straight there
                path.Add(Track.At(e1, u1, out tan, out right));
                return path;
            }
            float a = s0 + dir * lat0, b = e1 - dir * lat1;
            path.Add(Track.At(a, ring, out tan, out right));
            for (float s = a + dir * 8f; dir > 0 ? s < b : s > b; s += dir * 8f) path.Add(Track.At(s, ring, out tan, out right));
            path.Add(Track.At(b, ring, out tan, out right));
            path.Add(Track.At(e1, u1, out tan, out right));
            return path;
        }

        void Dispatch(TowJob j, TowTruck t)
        {
            RaceEntry e = j.Entry;
            j.Truck = t; t.Job = j; t.Returning = false;
            j.Box = FreeBox();
            float[] box = Track.PitBoxes[j.Box];
            // the tow: from the car to its pit box, then on past it by the length of the rig so the car ends up in the box
            j.Path = Route(e.S, e.U, box[0], box[1], out j.Dir);
            Vec3 tan, right;
            j.Path.Add(Track.At(box[0] + j.Dir * 14f, box[1], out tan, out right));
            j.CarEnd = EndOf(e.Car, j.Dir);
            j.Hitch = EndOf(t.Car, -1) + Gap + j.CarEnd;
            // the truck: to a point a little way along the tow, from where it backs up to the car
            Vec3 q = j.Path.At(j.Hitch + 14f);
            float qs, qu; int hint = -1; Track.Locate(new Vec3(q.X, Map.Terrain.Height(q.X, q.Z), q.Z), ref hint, out qs, out qu);
            int dummy;
            t.Path = Route(t.S, t.U, qs, qu, out dummy);
            t.D = 0f; t.Reversing = false;
            j.Stage = TowStage.Approach; j.Clock = 0f;
            if (e.Player) Messages.Add("race.tow_coming");
        }

        /// <summary>Every truck busy for too long: the car is lifted straight into its box.</summary>
        void Teleport(TowJob j)
        {
            RaceEntry e = j.Entry;
            j.Box = FreeBox();
            float[] box = Track.PitBoxes[j.Box];
            Capture(j);
            e.Towed = true; e.TowPending = false; e.Car.Body.Frozen = true; e.Asleep = false; e.Hint = -1;
            StartTowBookkeeping(e);
            Vec3 tan, right; Vec3 p = Track.At(box[0], box[1], out tan, out right);
            Vec3 o, r, u, f; TrafficSystem.PoseOn(Map, p.X, p.Z, tan, out o, out r, out u, out f);
            SetPose(e.Car, j.Local, o, r, u, f);
            Locate(e);
            j.Stage = TowStage.Repair; j.Clock = 0f;
            if (e.Player) Messages.Add("race.tow_repair");
        }

        void StartTowBookkeeping(RaceEntry e)
        {
            e.TowProgress = e.Progress; e.TowDisp = 0f;
            e.Car.Controller.Parked = true;
            e.Car.Controller.Speed = 0f;
        }

        /// <summary>The car's shape as it is now (dents and all), in its own frame, so it can be carried without changing it.</summary>
        void Capture(TowJob j)
        {
            Vehicle v = j.Entry.Car;
            SoftBody b = v.Body;
            Vec3 o = (b.Pos[v.RefFront] + b.Pos[v.RefRear]) * 0.5f;
            Vec3 f = (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Normalized;
            Vec3 l = b.Pos[v.RefLeft] - b.Pos[v.RefRear];
            Vec3 u = Vec3.Cross(l, f).Normalized;           // not flipped: a car on its roof is turned upright on the hook
            Vec3 r = Vec3.Cross(u, f).Normalized;
            if (!(o.IsFinite && f.IsFinite && u.IsFinite && r.IsFinite) || u.Length < 0.5f) { j.Local = v.LocalRest; v.Frame(out o, out f, out u, out r); }
            else
            {
                j.Local = new Vec3[b.NodeCount];
                for (int i = 0; i < b.NodeCount; i++)
                {
                    Vec3 d = b.Pos[i] - o;
                    j.Local[i] = d.IsFinite ? new Vec3(Vec3.Dot(d, r), Vec3.Dot(d, u), Vec3.Dot(d, f)) : v.LocalRest[i];
                }
            }
            j.O0 = o; j.F0 = f; j.U0 = u; j.R0 = r;
        }

        static void SetPose(Vehicle v, Vec3[] local, Vec3 o, Vec3 r, Vec3 u, Vec3 f)
        {
            SoftBody b = v.Body;
            for (int i = 0; i < b.NodeCount; i++)
            {
                Vec3 l = local[i];
                Vec3 p = o + r * l.X + u * l.Y + f * l.Z;
                b.Pos[i] = p; b.Pos0[i] = p; b.Vel[i] = Vec3.Zero; b.Force[i] = Vec3.Zero;
            }
        }

        void PoseTruck(TowTruck t, Vec3 p, float speed)
        {
            Vec3 dir = new Vec3(MathF.Sin(t.Yaw), 0f, MathF.Cos(t.Yaw));
            Vec3 o, r, u, f;
            TrafficSystem.PoseOn(Map, p.X, p.Z, dir, out o, out r, out u, out f);
            SetPose(t.Car, t.Local, o, r, u, f);
            float signed = t.Reversing ? -speed : speed;
            foreach (WheelInfo w in t.Car.Wheels) { w.Spin = signed / w.Radius; w.Angle += w.Spin * 0.01f; }
            t.Car.Controller.Speed = signed;
            t.Car.Controller.Rpm = 800f + MathF.Abs(speed) * 70f;
            Track.Locate(o, ref t.Hint, out t.S, out t.U);
        }

        /// <summary>Moves a truck along its path. True when it has arrived.</summary>
        bool DriveTruck(TowTruck t, float dt, float vmax)
        {
            if (t.Path == null) return true;
            float lim = t.Path.Limit(t.D, vmax, TruckDecel);
            t.Speed = t.Speed < lim ? MathF.Min(lim, t.Speed + TruckAccel * dt) : MathF.Max(lim, t.Speed - TruckDecel * 1.5f * dt);
            t.Speed = MathF.Max(t.Speed, t.D < t.Path.Length - 0.5f ? 1.5f : 0f);
            t.D = MathF.Min(t.Path.Length, t.D + t.Speed * dt);
            Vec3 p = t.Path.At(t.D);
            // heading: towards a point a few metres ahead on the path, turned at a steering rate
            Vec3 ahead = t.Path.At(t.D + 5f) - p;
            if (ahead.Length > 0.3f) Steer(t, MathF.Atan2(ahead.X, ahead.Z), dt, 0.6f + t.Speed * 0.04f);
            PoseTruck(t, p, t.Speed);
            return t.D >= t.Path.Length - 0.05f;
        }

        static void Steer(TowTruck t, float yaw, float dt, float rate)
        {
            float d = yaw - t.Yaw;
            while (d > MathF.PI) d -= 2f * MathF.PI;
            while (d < -MathF.PI) d += 2f * MathF.PI;
            t.Yaw += Math.Clamp(d, -rate * dt, rate * dt);
        }

        /// <summary>Where the hook is: just behind the truck's tail, in the middle.</summary>
        Vec3 HitchPoint(TowTruck t)
        {
            Vec3 dir = new Vec3(MathF.Sin(t.Yaw), 0f, MathF.Cos(t.Yaw));
            Vec3 o, f, u, r; t.Car.Frame(out o, out f, out u, out r);
            return new Vec3(o.X, 0f, o.Z) - dir * (EndOf(t.Car, -1) + Gap);
        }

        /// <summary>The car on the wheel-lift: its near end on the hook, lifted a little, the far end trailing on its wheels.</summary>
        void TowedPose(TowJob j, out Vec3 o, out Vec3 r, out Vec3 u, out Vec3 f)
        {
            Vehicle v = j.Entry.Car;
            Vec3 hitch = HitchPoint(j.Truck);
            Vec3 toHitch = new Vec3(hitch.X - j.CarO.X, 0f, hitch.Z - j.CarO.Z);
            Vec3 towDir = toHitch.Length > 0.2f ? toHitch.Normalized : new Vec3(MathF.Sin(j.Truck.Yaw), 0f, MathF.Cos(j.Truck.Yaw));
            Vec3 c = hitch - towDir * j.CarEnd;
            j.CarO = c;
            Vec3 fwd = towDir * j.Dir;
            Vec3 o0, r0, u0, f0;
            TrafficSystem.PoseOn(Map, c.X, c.Z, fwd, out o0, out r0, out u0, out f0);
            // lifted end: nose up when the car faces the truck, tail up when it is hooked by the rear
            float a = 0.07f * j.Dir;
            f = (f0 * MathF.Cos(a) + u0 * MathF.Sin(a)).Normalized;
            u = (u0 * MathF.Cos(a) - f0 * MathF.Sin(a)).Normalized;
            r = r0;
            float far = EndOf(v, -j.Dir);
            o = o0 + u0 * (far * MathF.Abs(MathF.Sin(a)) + 0.05f);
        }

        void StepJob(TowJob j, float dt)
        {
            RaceEntry e = j.Entry;
            TowTruck t = j.Truck;
            j.Clock += dt;
            switch (j.Stage)
            {
                case TowStage.Waiting:
                    if (DroveOff(e)) Cancel(j);     // the player drove off after all
                    return;
                case TowStage.Approach:
                    if (DroveOff(e)) { Cancel(j); return; }
                    if (DriveTruck(t, dt, TruckSpeed))
                    {
                        j.Stage = TowStage.Reverse; j.Clock = 0f; t.Reversing = true; t.Speed = 0f;
                        t.D = j.Hitch + 14f;
                    }
                    return;
                case TowStage.Reverse:
                {
                    if (DroveOff(e)) { Cancel(j); return; }
                    // back up along the tow line to the car, the tail towards it
                    t.Speed = MathF.Min(ReverseSpeed, MathF.Sqrt(2f * 2f * MathF.Max(0f, t.D - j.Hitch)) + 0.3f);
                    t.D = MathF.Max(j.Hitch, t.D - t.Speed * dt);
                    Vec3 p = j.Path.At(t.D), d = j.Path.Dir(t.D);
                    Steer(t, MathF.Atan2(d.X, d.Z), dt, 1.1f);
                    PoseTruck(t, p, t.Speed);
                    if (t.D <= j.Hitch + 0.02f)
                    {
                        // aligned enough with the tow line: hook up
                        float want = MathF.Atan2(d.X, d.Z), off = want - t.Yaw;
                        while (off > MathF.PI) off -= 2f * MathF.PI; while (off < -MathF.PI) off += 2f * MathF.PI;
                        if (MathF.Abs(off) < 0.15f || j.Clock > 12f)
                        {
                            t.Yaw = want; t.Reversing = false; t.Speed = 0f; PoseTruck(t, p, 0f);
                            Capture(j);
                            e.Towed = true; e.TowPending = false; e.Asleep = false; e.Car.Body.Frozen = true;
                            StartTowBookkeeping(e);
                            j.CarO = new Vec3(j.O0.X, 0f, j.O0.Z);
                            j.Stage = TowStage.Hook; j.Clock = 0f;
                            if (e.Player) Messages.Add("race.tow_hooked");
                        }
                    }
                    return;
                }
                case TowStage.Hook:
                {
                    // the wheel-lift swings the car round behind the truck and lifts its near end
                    float k = MathF.Min(1f, j.Clock / HookTime), sm = k * k * (3f - 2f * k);
                    Vec3 o, r, u, f; TowedPose(j, out o, out r, out u, out f);
                    Vec3 fb = Lerp(j.F0, f, sm).Normalized;
                    Vec3 ub = Lerp(j.U0, u, sm) + j.R0 * (0.3f * MathF.Sin(MathF.PI * sm) * (Vec3.Dot(j.U0, u) < 0f ? 1f : 0f));
                    ub = (ub - fb * Vec3.Dot(ub, fb)).Normalized;
                    Vec3 rb = Vec3.Cross(ub, fb).Normalized;
                    Vec3 ob = Lerp(j.O0, o, sm);
                    SetPose(e.Car, j.Local, ob, rb, ub, fb);
                    if (k >= 1f) { j.Stage = TowStage.Towing; j.Clock = 0f; t.Speed = 0f; t.Path = j.Path; t.D = j.Hitch; }
                    return;
                }
                case TowStage.Towing:
                {
                    bool there = DriveTruck(t, dt, TowSpeed);
                    Vec3 o, r, u, f; TowedPose(j, out o, out r, out u, out f);
                    SetPose(e.Car, j.Local, o, r, u, f);
                    e.Car.Controller.Speed = 0f;
                    foreach (WheelInfo w in e.Car.Wheels) w.Spin = 0f;
                    if (there && t.Speed < 0.1f)
                    {
                        // drop the car in its box, square to pit road
                        float[] box = Track.PitBoxes[j.Box];
                        Vec3 tan, right; Vec3 p = Track.At(box[0], box[1], out tan, out right);
                        Vec3 bo, br, bu, bf; TrafficSystem.PoseOn(Map, p.X, p.Z, tan, out bo, out br, out bu, out bf);
                        if (j.Retire)
                        {
                            p = Track.At(box[0], Track.PitU - Track.PitHalf - 5f, out tan, out right);
                            TrafficSystem.PoseOn(Map, p.X, p.Z, tan, out bo, out br, out bu, out bf);
                        }
                        SetPose(e.Car, j.Local, bo, br, bu, bf);
                        j.Stage = TowStage.Repair; j.Clock = 0f;
                        Release(t);
                        if (e.Player) Messages.Add("race.tow_repair");
                    }
                    return;
                }
                case TowStage.Repair:
                    if (j.Clock < RepairTime) return;
                    Finish(j);
                    return;
            }
        }

        static Vec3 Lerp(Vec3 a, Vec3 b, float t) { return a + (b - a) * t; }

        /// <summary>The player got going again under their own power before the truck hooked up (not a car rolling with a dead engine).</summary>
        static bool DroveOff(RaceEntry e) { return e.Player && CarSpeed(e) > 4f && !e.EngineOut && e.Car.Controller.EngineRunning; }

        /// <summary>The truck is done with this car and drives back to where it waits.</summary>
        void Release(TowTruck t)
        {
            if (t == null) return;
            t.Job = null; t.Returning = true; t.Reversing = false; t.Speed = 0f;
            int dummy;
            t.Path = Route(t.S, t.U, t.HomeS, t.HomeU, out dummy);
            t.D = 0f;
        }

        void Cancel(TowJob j)
        {
            RaceEntry e = j.Entry;
            e.TowPending = false; e.Tows = Math.Max(0, e.Tows - 1);
            if (j.Truck != null) { j.Truck.Reversing = false; Release(j.Truck); }
            j.Stage = TowStage.Done;
        }

        /// <summary>Repaired: a straight car in its box. It goes back out through pit road (the player drives it himself).</summary>
        void Finish(TowJob j)
        {
            RaceEntry e = j.Entry;
            j.Stage = TowStage.Done;
            TowsDone++;
            if (j.Retire)
            {
                e.Retired = true;
                Messages.Add("race.retired:" + (e.Team != null ? e.Team.Number : 0));
                return;                                             // stays frozen behind the boxes
            }
            float[] box = Track.PitBoxes[j.Box];
            Vec3 tan, right; Vec3 p = Track.At(box[0], box[1], out tan, out right);
            Vec3 o, r, u, f; TrafficSystem.PoseOn(Map, p.X, p.Z, tan, out o, out r, out u, out f);
            Vehicle v = e.Car;
            v.Reset(o, r, u, f);
            v.Body.Frozen = false;
            e.Towed = false; e.TowPending = false; e.Retired = false; e.Asleep = false;
            e.Recoveries = 0; e.StuckClock = 0f; e.RecoverClock = 0f; e.StoppedClock = 0f; e.ServiceLeft = 0f;
            EngineRepaired(e);
            e.Mode = AiMode.Follow; e.Lane = 0; e.Hint = -1;
            v.Controller.Parked = false;
            v.Controller.AutoReverse = e.Player;
            if (v.Controller.Gear < 1) v.Controller.Gear = 1;
            Locate(e);
            // laps: the distance covered on the hook counts, the way it does for a car pushed down pit road
            float L = Track.Length, frac = e.S / L;
            float virt = e.TowProgress + e.TowDisp / L;
            int laps = (int)MathF.Round(virt - frac);
            if (laps > e.Laps) e.LapStart = Time;
            e.Laps = laps; e.Gate = ((int)(frac * 4f) + 1) % 4;
            e.Progress = e.Laps < 0 ? frac - 1f : e.Laps + frac;
            if (e.Laps >= TotalLaps) { e.Finished = true; e.FinishTime = Time + e.Penalty; if (WinnerTime < 0f) WinnerTime = e.FinishTime; }
            e.Stops++;
            if (e.Player) { e.InPit = true; e.Speeding = false; e.Serviced = true; e.PitClock = 0f; Messages.Add("race.tow_ready"); }
            else
            {
                e.PitOut = true;
                e.CommandU = e.U; e.LaneU = e.U;
                Messages.Add("race.tow_back:" + (e.Team != null ? e.Team.Number : 0));
            }
        }

        /// <summary>A car on its way to the wrecker, or waiting for it: brakes on, nothing more.</summary>
        void HoldForTow(RaceEntry e)
        {
            if (e.Towed || e.Player) return;
            if (e.Asleep) return;
            VehicleController c = e.Car.Controller;
            c.Input = new DriverInput { Brake = 1f };
            if (MathF.Abs(c.Speed) < 0.5f) c.Parked = true;
        }

        /// <summary>A repaired computer car leaving pit road: pit speed to the end of the wall, then down the apron and into the bottom lane when it is clear.</summary>
        bool PitOutDecide(RaceEntry e)
        {
            if (!e.PitOut) return false;
            float sRel = SRel(e.S);
            bool inLane = sRel < Track.PitTo + 4f && sRel > Track.PitFrom - 20f;
            float lane0 = LaneU(0);
            if (inLane)
            {
                e.TargetSpeed = PitSpeedLimit - 1f;
                e.PitWant = Track.PitU;
            }
            else
            {
                bool clear = LaneClear(e, lane0, 25f, 15f);
                e.PitWant = clear ? lane0 : -Half - 0.8f;
                e.TargetSpeed = MathF.Min(TrackSpeed(e, e.CommandU) * 0.92f, clear ? 60f : 32f);
                if (Caution) e.TargetSpeed = MathF.Min(e.TargetSpeed, Track.Length < 1500f ? 27f : 35f);
                if (MathF.Abs(e.U - lane0) < 1.2f || sRel > Track.PitTo + 400f) { e.PitOut = false; e.Lane = 0; }
            }
            float g;
            RaceEntry ahead = AheadIn(e, e.CommandU, 40f, out g);
            if (ahead != null) e.TargetSpeed = MathF.Min(e.TargetSpeed, CarSpeed(ahead) + (g - (e.Length + ahead.Length) * 0.5f - 6f) * 0.5f);
            e.TargetSpeed = MathF.Max(0f, e.TargetSpeed);
            return true;
        }

        public string TowJson()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append('[');
            for (int i = 0; i < TowJobs.Count; i++)
            {
                TowJob j = TowJobs[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"num\":").Append(j.Entry.Team != null ? j.Entry.Team.Number : j.Entry.Car.Spec.Number)
                  .Append(",\"player\":").Append(j.Entry.Player ? "true" : "false")
                  .Append(",\"stage\":\"").Append(j.Stage.ToString().ToLowerInvariant()).Append("\"")
                  .Append(",\"left\":").Append(N(j.Stage == TowStage.Repair ? MathF.Max(0f, RepairTime - j.Clock) : 0f, "0.0")).Append('}');
            }
            sb.Append(']');
            return sb.ToString();
        }
    }
}
