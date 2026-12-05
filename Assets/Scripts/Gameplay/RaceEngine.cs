using System;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>What the once-a-second engine check found.</summary>
    public enum EngineCondition { Ok, Overheating, Stalled, Destroyed }

    /// <summary>
    /// The engine watch. Once a second (race time) every car's engine is looked at - the computer cars and the
    /// player's alike. An engine that is running hot (a leaking radiator, the temperature climbing) sends a computer
    /// driver to its pit box: no more racing, the bottom lane, easy on the throttle, down pit road at the limit, and
    /// the crew fixes the engine and the cooling. An engine that is finished - destroyed, seized, torn off its mounts,
    /// or one that keeps stalling however often the driver turns the key - takes the car out of the race at once: the
    /// driver lifts, coasts down to the apron out of everybody's way, and the tow truck is called (once). The truck
    /// brings the car to a box, where it is repaired and sent back out.
    /// </summary>
    public sealed partial class RaceDirector
    {
        /// <summary>How often the engines are checked, seconds of race time.</summary>
        public const float EngineCheckInterval = 1f;
        /// <summary>Coolant temperature at which a driver sees the needle in the red, °C.</summary>
        public const float HotTemp = 112f;
        /// <summary>Checks in a row an engine may be found stalled after the driver has tried the starter before it counts as a complete failure.</summary>
        public const int StallChecksToFail = 3;
        /// <summary>Rounds of engine checks done so far.</summary>
        public int EngineCheckRounds;
        float _engineClock;

        void EngineWatch(float dt)
        {
            _engineClock += dt;
            if (_engineClock < EngineCheckInterval) return;
            _engineClock -= EngineCheckInterval;
            if (_engineClock > EngineCheckInterval) _engineClock = 0f;   // after a long hitch: one check, not a burst
            EngineCheckRounds++;
            foreach (RaceEntry e in Entries) CheckEngine(e);
        }

        static EngineCondition ConditionOf(VehicleController c)
        {
            if (c.EngineDead) return EngineCondition.Destroyed;
            if (!c.EngineRunning) return EngineCondition.Stalled;
            if (c.CoolantTemp >= HotTemp || c.RadiatorLeaking) return EngineCondition.Overheating;
            return EngineCondition.Ok;
        }

        void CheckEngine(RaceEntry e)
        {
            e.EngineChecks++;
            VehicleController c = e.Car.Controller;
            EngineCondition was = e.Engine, now = ConditionOf(c);
            e.Engine = now;
            // on the hook, in the crew's hands, out of the race or done: nothing for the driver to decide
            if (e.Towed || e.ServiceLeft > 0f || e.Retired || e.Finished) return;
            int num = e.Team != null ? e.Team.Number : e.Car.Spec.Number;

            if (now == EngineCondition.Stalled)
            {
                e.StallChecks++;
                // the driver turns the key; an engine that will not keep running is as good as dead
                if (!e.Player) c.TryStart();
                else if (was != EngineCondition.Stalled) Messages.Add("race.stalled");
                if (e.StallChecks < StallChecksToFail || e.Player) return;
            }
            else if (now != EngineCondition.Destroyed) e.StallChecks = 0;

            if (now == EngineCondition.Destroyed || now == EngineCondition.Stalled)
            {
                if (!e.EngineOut)
                {
                    e.EngineOut = true;
                    e.PitBound = false; e.PitCommit = false; e.PitBox = -1;
                    Messages.Add(e.Player ? "race.engine_dead" : "race.engine_dead_ai:" + num);
                }
                // once: RequestTow refuses a second job for the same car, and it is tried again next second if no truck could be asked yet
                if (!InService(e)) RequestTow(e);
                return;
            }

            // a tyre losing its air, flat, or the rubber gone: the same trip to the box
            int bad = BadTyres(e.Car);
            if (bad > 0 && !e.TyrePit)
            {
                e.TyrePit = true;
                Messages.Add(e.Player ? "race.tyre" : "race.tyre_ai:" + num);
                if (!e.Player && !e.PitBound && !InService(e) && Phase == RacePhase.Racing && Track.PitBoxes.Count > 0) { e.PitBound = true; e.PitCommit = false; e.PitBox = -1; }
            }
            if (e.TyrePit && !e.Player && !e.PitBound && !InService(e) && Phase == RacePhase.Racing) { e.PitBound = true; e.PitCommit = false; e.PitBox = -1; }

            if (now == EngineCondition.Overheating)
            {
                if (e.Player) { if (was != EngineCondition.Overheating) Messages.Add("race.overheat"); return; }
                if (!e.PitBound && !InService(e) && Phase == RacePhase.Racing && Track.PitBoxes.Count > 0)
                {
                    e.PitBound = true; e.PitCommit = false; e.PitBox = -1;
                    Messages.Add("race.overheat_ai:" + num);
                }
                return;
            }
            // cooled down without a leak (a hot spell in the draft): carry on racing
            if (e.PitBound && !e.PitCommit && !e.TyrePit && !c.RadiatorLeaking && c.CoolantTemp < HotTemp - 8f) e.PitBound = false;
        }

        // ------------------------------------------------------------------ an engine that is finished

        /// <summary>
        /// A computer car whose engine has failed: off the throttle, down to the apron out of the racing line while it
        /// still rolls, then the brakes - and it waits there for the wrecker.
        /// </summary>
        void EngineOutDrive(RaceEntry e, float dt)
        {
            VehicleController ctl = e.Car.Controller;
            if (e.Asleep) { e.TargetSpeed = 0f; Glide(e, dt); return; }
            float v = ctl.Speed;
            SoftBody b = e.Car.Body;
            bool upsideDown = b.Pos[e.Car.RefRoof].Y < b.Pos[e.Car.RefRear].Y;
            float apron = -Half - MathF.Min(MathF.Max(1f, Track.Apron * 0.5f), 3f);
            if (upsideDown || MathF.Abs(v) < 1.5f)
            {
                ctl.Input = new DriverInput { Brake = 1f };
                if (MathF.Abs(v) < 0.5f) ctl.Parked = true;
                return;
            }
            // move across only when nobody is alongside on the inside
            bool blocked = false;
            foreach (RaceEntry o in Entries)
            {
                if (o == e || Gone(o)) continue;
                float d = Ahead(e, o);
                if (MathF.Abs(d) < (e.Length + o.Length) * 0.5f + 2f && o.U < e.U && e.U - o.U < 4f) blocked = true;
            }
            float want = blocked ? e.CommandU : apron;
            float rate = Math.Clamp(want - e.CommandU, -3f * dt, 3f * dt);
            e.CommandU += rate; e.LatRate = rate / MathF.Max(1e-3f, dt);
            Vec3 t2, r2; Vec3 aim = Track.At(e.S + 10f + 0.75f * MathF.Max(0f, v), e.CommandU, out t2, out r2);
            aim.Y = Map.Terrain.Height(aim.X, aim.Z) + e.Car.Spec.FloorY;
            float steer = Driver.SteerTo(e.Car, aim, v);
            bool off = e.U < -Half - 2.3f;
            // hardly any braking while crossing, so the cars behind are not surprised; then braking along the apron, still steering
            ctl.Input = new DriverInput { Steer = steer, Throttle = 0f, Brake = !off ? 0.04f : v > 6f ? 0.35f : 1f };
        }

        // ------------------------------------------------------------------ an engine running hot: to the pits

        /// <summary>A free pit box: none of the tow jobs, the player or another car on its way in is using it.</summary>
        bool BoxUsed(int k, RaceEntry except)
        {
            foreach (TowJob j in TowJobs) if (j.Box == k && j.Stage != TowStage.Waiting && j.Stage != TowStage.Done) return true;
            foreach (RaceEntry o in Entries) if (o != except && o.PitBox == k && (o.PitCommit || o.ServiceLeft > 0f)) return true;
            RaceEntry p = PlayerEntry;
            if (p != null && p != except && !InService(p) && p.InPit && MathF.Abs(SRel(p.S) - Track.PitBoxes[k][0]) < 8f) return true;
            return false;
        }

        /// <summary>
        /// A computer car heading for its box with a hot engine. Away from pit road it races on gently (the rest of
        /// <see cref="Decide"/>); from the last turn it takes over: down to pit speed, into pit road, into the box.
        /// </summary>
        bool PitInDecide(RaceEntry e, float dt)
        {
            if (!e.PitBound) return false;
            float sRel = SRel(e.S), v = CarSpeed(e);
            float entry = Track.PitFrom - 110f;                 // where the car leaves the track for pit road
            if (!e.PitCommit)
            {
                float toEntry = entry - sRel;
                if (toEntry < 0f || toEntry > 650f) return false;
                // can it slow down in time? If not, round once more
                if ((v * v - 20f * 20f) / (2f * 6f) > toEntry) return false;
                int box = -1;
                for (int k = Track.PitBoxes.Count - 1; k >= 0; k--) if (!BoxUsed(k, e)) { box = k; break; }
                if (box < 0) return false;                     // every box busy: another lap
                e.PitCommit = true; e.PitBox = box; e.PitClock = 0f;
                e.Mode = AiMode.Follow; e.Lane = 0;
                e.PitWant = LaneU(0);
            }
            float[] bx = Track.PitBoxes[e.PitBox];
            float boxS = bx[0], laneU = Track.PitU + Track.PitHalf * 0.5f;
            float target;
            if (sRel < entry) { e.PitWant = LaneU(0); target = MathF.Min(TrackSpeed(e, e.CommandU), MathF.Sqrt(20f * 20f + 2f * 6f * (entry - sRel))); }
            else if (sRel < boxS - 24f)
            {
                e.PitWant = laneU;
                // down to the limit by the start of the pit wall
                target = MathF.Max(PitSpeedLimit - 1f, MathF.Min(20f, PitSpeedLimit - 1f + (Track.PitFrom - 10f - sRel) * 0.05f));
            }
            else
            {
                e.PitWant = bx[1];
                target = MathF.Min(PitSpeedLimit - 1f, MathF.Sqrt(2f * 2.5f * MathF.Max(0f, boxS - sRel - 0.2f)));
                if (sRel > boxS + 4f)
                {
                    // overshot the box: on down pit road and try again next lap
                    e.PitCommit = false; e.PitBox = -1; e.PitBound = true; e.PitOut = true; e.CommandU = e.U;
                    return false;
                }
                bool inBox = MathF.Abs(sRel - boxS) < 5.5f && MathF.Abs(e.U - bx[1]) < Track.PitHalf * 0.5f + 0.5f;
                if (inBox && MathF.Abs(v) < 0.6f && !InService(e))
                {
                    e.PitClock += dt;
                    if (e.PitClock > 0.8f)
                    {
                        e.ServiceLeft = ServiceTime; e.PitClock = 0f;
                        Messages.Add("race.pit_ai:" + (e.Team != null ? e.Team.Number : 0));
                    }
                }
                else e.PitClock = 0f;
            }
            // somebody in the way on pit road
            float g;
            RaceEntry ahead = AheadIn(e, e.CommandU, 40f, out g);
            if (ahead != null) target = MathF.Min(target, CarSpeed(ahead) + (g - (e.Length + ahead.Length) * 0.5f - 5f) * 0.5f);
            if (Caution) target = MathF.Min(target, Track.Length < 1500f ? 27f : 35f);
            e.TargetSpeed = MathF.Max(0f, target);
            return true;
        }

        /// <summary>A computer car stopped in its box: the crew works on it, then it leaves down pit road.</summary>
        void AiService(RaceEntry e, float dt)
        {
            VehicleController c = e.Car.Controller;
            c.Parked = true; c.Input = new DriverInput { Brake = 1f };
            e.ServiceLeft -= dt;
            if (e.ServiceLeft > 0f) return;
            ServiceComplete(e);
            e.PitOut = true; e.CommandU = e.U; e.LaneU = e.U; e.Lane = 0; e.Mode = AiMode.Follow;
            Messages.Add("race.engine_fixed:" + (e.Team != null ? e.Team.Number : 0));
        }

        /// <summary>
        /// The crew has finished (a car that drove into its box): engine, cooling, fuel and intake, the body and the
        /// tyres - everything as new, the car standing where it stopped.
        /// </summary>
        void ServiceComplete(RaceEntry e)
        {
            e.ServiceLeft = 0f;
            Vec3 o, f, up, r;
            e.Car.Frame(out o, out f, out up, out r);
            Vec3 flat = new Vec3(f.X, 0f, f.Z).Normalized;
            Vec3 origin, right, upG, fwd;
            TrafficSystem.PoseOn(Map, o.X, o.Z, flat, out origin, out right, out upG, out fwd);
            e.Car.Reset(origin, right, upG, fwd);
            e.Car.Controller.Parked = false; e.Car.Controller.AutoReverse = e.Player;
            e.Stops++;
            EngineRepaired(e);
        }

        /// <summary>Whatever repaired the car (the crew in the box, or after a tow): the engine watch starts afresh.</summary>
        /// <summary>Tyres on a wheel still attached that are losing air, flat or gone.</summary>
        static int BadTyres(Vehicle v)
        {
            int n = 0;
            foreach (WheelInfo w in v.Wheels) if (!v.Body.Parts[w.Part].Detached && (w.TyreGone || w.Pressure < 0.75f)) n++;
            return n;
        }

        /// <summary>How much of its grip the car has left on its worst tyre (1 = all as new).</summary>
        static float TyreGrip(Vehicle v)
        {
            float g = 1f;
            foreach (WheelInfo w in v.Wheels) if (!v.Body.Parts[w.Part].Detached) g = MathF.Min(g, w.GripFactor);
            return g;
        }

        static void EngineRepaired(RaceEntry e)
        {
            e.TyrePit = false;
            e.Engine = EngineCondition.Ok; e.EngineOut = false; e.StallChecks = 0;
            e.PitBound = false; e.PitCommit = false; e.PitBox = -1; e.PitClock = 0f;
        }

        static string EngineName(EngineCondition c)
        {
            return c == EngineCondition.Overheating ? "hot" : c == EngineCondition.Stalled ? "stalled" : c == EngineCondition.Destroyed ? "dead" : "ok";
        }
    }
}
