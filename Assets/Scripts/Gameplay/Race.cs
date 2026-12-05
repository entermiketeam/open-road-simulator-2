using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>A fictional racing team: its colours, number and sponsor are painted on the car.</summary>
    public sealed class Team
    {
        public string Name, Sponsor, Driver;
        /// <summary>The associate sponsor on the quarter panels and bumpers, and the paint scheme.</summary>
        public string Sponsor2, Design;
        public int Number;
        public float[] Color, Color2;
        /// <summary>0..1: how close to the limit the driver runs.</summary>
        public float Skill;

        static readonly string[] Drivers =
        {
            "L. Moretti", "H. Sato", "P. Novak", "G. Ferreira", "N. Ivanova", "T. Becker", "R. Okonkwo", "M. Laine", "S. Duarte", "A. Kowalski",
            "J. Whitaker", "E. Lindgren", "C. Mendez", "F. Rossi", "I. Petrova", "D. Abernathy", "K. Yamamoto", "V. Marchetti", "B. Osei", "Y. Haddad",
            "O. Brennan", "Z. Kovac", "U. Sandoval", "W. Fischer", "X. Delgado", "Q. Holloway", "M. Arslan", "T. Varga", "P. Quinlan", "R. Castillo",
            "S. Nyberg", "L. Ferraro", "A. Mbeki", "J. Horvat", "E. Calloway", "N. Ortega", "G. Lindqvist", "H. Romero",
        };
        static readonly string[] Sponsors = { "ATLAS", "NOVA", "RIDGE", "COMET", "SUMMIT", "HARBOR", "BOLT", "CANYON", "ORBIT", "PIONEER", "GLACIER", "EMBER", "RIPTIDE" };

        /// <summary>A field of <paramref name="count"/> teams: the twelve above, then more with their own numbers, colours and sponsors.</summary>
        public static readonly string[] Designs = { "classic", "arrow", "split", "flame", "wave", "band" };
        static readonly string[] Associates = { "TRAXION", "QUICKSTOP", "REDHAWK", "MAXGRIP", "FUELCORE", "IRONCLAD", "SKYWARD", "TURBOLUBE", "NITRO X", "BRAKEFORCE", "VELOCITY", "AMERICANA" };

        /// <summary>The sponsors the player can choose from, the same ones the teams in the field carry.</summary>
        public static readonly string[] SponsorChoices = { "VOLTA", "COASTAL", "TUNDRA", "SUNWAVE", "HARVEST", "POLAR", "GALE", "STARLINE", "ONYX", "BLAZE", "LUNAR", "GOLDEN",
            "ATLAS", "NOVA", "RIDGE", "COMET", "SUMMIT", "HARBOR", "BOLT", "CANYON", "ORBIT", "PIONEER", "GLACIER", "EMBER", "RIPTIDE",
            "TRAXION", "QUICKSTOP", "REDHAWK", "MAXGRIP", "FUELCORE", "IRONCLAD", "SKYWARD", "TURBOLUBE", "NITRO X", "BRAKEFORCE", "VELOCITY", "AMERICANA" };

        /// <summary>A field of <paramref name="count"/> teams, none of them using <paramref name="avoidNumber"/> (the player's).</summary>
        public static Team[] Field(int count, int avoidNumber)
        {
            Team[] o = Field(count);
            HashSet<int> used = new HashSet<int>();
            foreach (Team t in o) used.Add(t.Number);
            used.Add(avoidNumber);
            for (int i = 0; i < o.Length; i++)
            {
                if (o[i].Number != avoidNumber) continue;
                Team c = (Team)o[i].MemberwiseClone();
                int num = 1; while (used.Contains(num)) num++;
                used.Add(num); c.Number = num; o[i] = c;
            }
            return o;
        }

        public static Team[] Field(int count)
        {
            Team[] o = new Team[count];
            HashSet<int> numbers = new HashSet<int>();
            for (int i = 0; i < count && i < All.Length; i++)
            {
                o[i] = All[i]; numbers.Add(All[i].Number);
                if (o[i].Design == null) { o[i].Design = Designs[i % Designs.Length]; o[i].Sponsor2 = Associates[(i * 5) % Associates.Length]; }
            }
            Rng rng = new Rng(4242);
            for (int i = All.Length; i < count; i++)
            {
                int num; do num = 1 + rng.Int(99); while (!numbers.Add(num));
                // colours spread round the colour wheel, a light or dark second colour
                float hue = (i * 0.61803f) % 1f;
                float[] c = Hsv(hue, 0.75f + 0.2f * rng.Next(), 0.55f + 0.4f * rng.Next());
                float[] c2 = rng.Next() < 0.5f ? new[] { 0.95f, 0.95f, 0.95f } : Hsv((hue + 0.5f) % 1f, 0.8f, 0.9f);
                o[i] = new Team { Name = Sponsors[i % Sponsors.Length].Substring(0, 1) + Sponsors[i % Sponsors.Length].Substring(1).ToLowerInvariant() + " Racing", Sponsor = Sponsors[(i * 7) % Sponsors.Length],
                    Driver = Drivers[(i - All.Length) % Drivers.Length], Number = num, Color = c, Color2 = c2, Skill = 0.9f + 0.08f * rng.Next(),
                    Design = Designs[(i * 7 + 3) % Designs.Length], Sponsor2 = Associates[(i * 5 + 2) % Associates.Length] };
            }
            return o;
        }

        static float[] Hsv(float h, float s, float v)
        {
            float r = MathF.Abs(h * 6f - 3f) - 1f, g = 2f - MathF.Abs(h * 6f - 2f), b = 2f - MathF.Abs(h * 6f - 4f);
            Func<float, float> k = x => v * (1f - s + s * Math.Clamp(x, 0f, 1f));
            return new[] { k(r), k(g), k(b) };
        }

        public static readonly Team[] All =
        {
            new Team { Name = "Redline Motorsports", Sponsor = "VOLTA", Driver = "J. Callahan", Number = 7, Color = new[] { 0.82f, 0.08f, 0.08f }, Color2 = new[] { 0.96f, 0.96f, 0.96f }, Skill = 0.97f },
            new Team { Name = "Blue Ridge Racing", Sponsor = "COASTAL", Driver = "M. Okafor", Number = 12, Color = new[] { 0.08f, 0.22f, 0.7f }, Color2 = new[] { 0.98f, 0.82f, 0.1f }, Skill = 0.95f },
            new Team { Name = "Iron Horse Racing", Sponsor = "TUNDRA", Driver = "R. Vasquez", Number = 21, Color = new[] { 0.07f, 0.07f, 0.08f }, Color2 = new[] { 0.98f, 0.45f, 0.05f }, Skill = 0.93f },
            new Team { Name = "Sunset Speed", Sponsor = "SUNWAVE", Driver = "T. Lindqvist", Number = 33, Color = new[] { 0.97f, 0.5f, 0.08f }, Color2 = new[] { 0.35f, 0.1f, 0.5f }, Skill = 0.96f },
            new Team { Name = "Green Valley Racing", Sponsor = "HARVEST", Driver = "D. Moreau", Number = 44, Color = new[] { 0.05f, 0.5f, 0.2f }, Color2 = new[] { 0.96f, 0.96f, 0.96f }, Skill = 0.92f },
            new Team { Name = "Silverline Motorsport", Sponsor = "POLAR", Driver = "K. Tanaka", Number = 5, Color = new[] { 0.72f, 0.74f, 0.77f }, Color2 = new[] { 0.1f, 0.35f, 0.75f }, Skill = 0.98f },
            new Team { Name = "Storm Front Racing", Sponsor = "GALE", Driver = "B. Hartmann", Number = 18, Color = new[] { 0.97f, 0.85f, 0.08f }, Color2 = new[] { 0.08f, 0.08f, 0.09f }, Skill = 0.94f },
            new Team { Name = "Liberty Speed", Sponsor = "STARLINE", Driver = "A. Petrovic", Number = 9, Color = new[] { 0.95f, 0.95f, 0.96f }, Color2 = new[] { 0.75f, 0.1f, 0.12f }, Skill = 0.91f },
            new Team { Name = "Midnight Racing", Sponsor = "ONYX", Driver = "S. Abara", Number = 3, Color = new[] { 0.1f, 0.1f, 0.2f }, Color2 = new[] { 0.85f, 0.7f, 0.25f }, Skill = 0.96f },
            new Team { Name = "Rapid Fire Racing", Sponsor = "BLAZE", Driver = "C. Romano", Number = 88, Color = new[] { 0.85f, 0.15f, 0.05f }, Color2 = new[] { 0.98f, 0.85f, 0.1f }, Skill = 0.93f },
            new Team { Name = "Crescent Motorsports", Sponsor = "LUNAR", Driver = "E. Novak", Number = 2, Color = new[] { 0.06f, 0.15f, 0.38f }, Color2 = new[] { 0.78f, 0.8f, 0.83f }, Skill = 0.95f },
            new Team { Name = "Prairie Racing", Sponsor = "GOLDEN", Driver = "W. Brandt", Number = 66, Color = new[] { 0.55f, 0.3f, 0.12f }, Color2 = new[] { 0.97f, 0.8f, 0.2f }, Skill = 0.9f },
        };
    }

    public sealed class RaceEntry
    {
        public Vehicle Car;
        public bool Player;
        public Team Team;
        public int Grid;
        // ---- position on the track ----
        public int Hint = -1;
        public float S, U, PrevS;
        /// <summary>Completed laps; -1 until the car first crosses the line after the start.</summary>
        public int Laps = -1, Gate;
        public float Progress;
        // ---- timing ----
        public readonly List<float> LapTimes = new List<float>();
        public float LapStart, Best = float.MaxValue, Last, FinishTime, Penalty;
        public bool Finished, Retired;
        public int Position;
        // ---- computer driver ----
        public float LaneU, CommandU, LaneClock, StuckClock, RecoverClock, Skill = 1f;
        public int Recoveries;
        // ---- pit ----
        public float PitClock, ServiceLeft;
        public bool InPit, Speeding;
        /// <summary>Already repaired on this visit to pit road (after a tow): no second service until it has left.</summary>
        public bool Serviced;
        public int Stops;
        // ---- far from the player: carried round the lap instead of simulated ----
        public bool Asleep;
        public float SleepSpeed, Clearance, LatRate;
        // ---- race craft ----
        public int Lane, PrevPosition;
        public AiMode Mode;
        public float ModeClock, DecideClock, TargetSpeed, Aggression = 0.6f, StoppedClock;
        public RaceEntry PassTarget;
        public float LastDefended = -99f;
        /// <summary>On the wrecker's hook or in its box being repaired (a frozen body moved by the tow service).</summary>
        public bool Towed;
        /// <summary>The wrecker has been called and is on its way.</summary>
        public bool TowPending;
        /// <summary>Repaired after a tow and on its way back out of pit road.</summary>
        public bool PitOut;
        public float PitWant, TowProgress, TowDisp;
        public int Tows;
        public int Passes, Defences;
        /// <summary>Bumper to bumper, m.</summary>
        public float Length = 5f;
        // ---- the engine watch (once a second) ----
        public EngineCondition Engine;
        /// <summary>Running hot: heading for a pit box to have the engine and cooling fixed.</summary>
        public bool PitBound;
        /// <summary>On the way in: off the racing line and into pit road, to box <see cref="PitBox"/>.</summary>
        public bool PitCommit;
        /// <summary>The engine has failed: out of the race until the tow truck has brought it in and the crew has fixed it.</summary>
        public bool EngineOut;
        public int PitBox = -1, StallChecks, EngineChecks;
        /// <summary>A damaged tyre has been seen: in for new ones.</summary>
        public bool TyrePit;
    }

    /// <summary>What a computer driver is trying to do right now.</summary>
    public enum AiMode { Follow, Pass, Defend, Return, Avoid }

    public enum RacePhase { Countdown, Racing, Finished }

    /// <summary>
    /// Runs a race: the grid, the start, lap counting with sector gates, positions, timing, pit service
    /// and the computer drivers. The cars are ordinary soft-body vehicles; the director only presses
    /// their pedals and turns their steering wheels.
    /// </summary>
    public sealed partial class RaceDirector : IForceGenerator
    {
        public readonly TrackInfo Track;
        public readonly MapData Map;
        public readonly List<RaceEntry> Entries = new List<RaceEntry>();
        public RacePhase Phase = RacePhase.Countdown;
        public int TotalLaps;
        public float Time, Countdown = 4f;
        /// <summary>Race time when the first car finished.</summary>
        public float WinnerTime = -1f;
        public readonly List<string> Messages = new List<string>();
        /// <summary>Practice: every computer driver uses this cornering grip and top speed (m/s), so the field keeps its gaps. 0 = own.</summary>
        public float PaceGrip, PaceCap;
        /// <summary>Practice: no overtaking, a car that catches up waits behind.</summary>
        public bool NoPassing;
        /// <summary>
        /// Computer cars further than this from the player sleep: the solver skips them and they are carried round the
        /// lap at the pace they would drive. Closer than <see cref="WakeDistance"/> they are full soft-body cars again.
        /// </summary>
        public float SleepDistance = 0f, WakeDistance = 0f;
        public int Sleeping { get { int n = 0; foreach (RaceEntry e in Entries) if (e.Asleep) n++; return n; } }
        float _clock;
        readonly float[] _lanes;

        const float PitSpeedLimit = 60f / 3.6f, ServiceTime = 7f;

        public RaceDirector(MapData map, int laps)
        {
            Map = map; Track = map.Track; TotalLaps = Math.Max(1, laps);
            float half = Track.Width * 0.5f;
            // lanes far enough apart that two cars side by side keep a metre or more between their doors even when
            // they drift a little, and the top one well clear of the wall: three on a wide track, two on a narrow one
            _lanes = Track.Width >= 17f ? new[] { -half + 2.6f, -half + 2.6f + 4.8f, -half + 2.6f + 9.6f } : new[] { -half + 2.5f, -half + 8f };
        }

        public RaceEntry PlayerEntry { get { foreach (RaceEntry e in Entries) if (e.Player) return e; return null; } }

        /// <summary>Puts a car on the grid: two by two behind the line.</summary>
        public RaceEntry Add(Vehicle car, bool player, Team team, int gridSlot)
        {
            RaceEntry e = new RaceEntry { Car = car, Player = player, Team = team, Grid = gridSlot, Skill = team != null ? team.Skill : 1f };
            float zMin = float.MaxValue, zMax = float.MinValue;
            if (car.LocalRest != null) foreach (Vec3 q in car.LocalRest) { zMin = MathF.Min(zMin, q.Z); zMax = MathF.Max(zMax, q.Z); }
            if (zMax > zMin) e.Length = zMax - zMin;
            int row = gridSlot / 2;
            float s = -10f - row * 9.5f, u = _lanes[gridSlot % 2 == 0 ? 0 : 1];
            Vec3 tan, right; Vec3 p = Track.At(s, u, out tan, out right);
            Vec3 origin, r, up, f;
            TrafficSystem.PoseOn(Map, p.X, p.Z, tan, out origin, out r, out up, out f);
            car.Place(origin, r, up, f);
            car.Controller.Parked = true;
            car.Controller.AutoReverse = player;
            e.Lane = gridSlot % 2 == 0 ? 0 : 1; e.LaneU = u; e.CommandU = u;
            if (team != null) { e.Aggression = 0.35f + 0.6f * ((team.Number * 37 % 100) / 100f); }
            e.S = e.PrevS = Track.Wrap(s); e.U = u;
            Entries.Add(e);
            return e;
        }

        /// <summary>Practice: a car already rolling at <paramref name="s"/> metres round the lap, <paramref name="u"/> off the centre line.</summary>
        public RaceEntry AddAt(Vehicle car, bool player, Team team, float s, float u)
        {
            RaceEntry e = Add(car, player, team, Entries.Count);
            Vec3 tan, right; Vec3 p = Track.At(s, u, out tan, out right);
            Vec3 origin, r, up, f;
            TrafficSystem.PoseOn(Map, p.X, p.Z, tan, out origin, out r, out up, out f);
            car.Place(origin, r, up, f);
            e.S = e.PrevS = Track.Wrap(s); e.U = u; e.CommandU = u; e.LaneU = u; e.Hint = -1;
            e.Lane = NearestLane(u);
            return e;
        }

        public void Apply(World world, float h)
        {
            Time += h;
            _clock += h;
            if (_clock < 0.01f) return;
            float dt = _clock; _clock = 0f;

            long aiStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Direct(dt); }
            finally { AiTicks += System.Diagnostics.Stopwatch.GetTimestamp() - aiStart; }
        }

        /// <summary>Time spent running the race and the computer drivers (Stopwatch ticks), for profiling.</summary>
        public long AiTicks;

        void Direct(float dt)
        {
            // only the cars round the player are full soft bodies, already on the grid: before this, all fifty were
            // simulated through the countdown (twice the time of a frame, every frame)
            if (Phase == RacePhase.Countdown) ChooseAwake();
            if (Phase == RacePhase.Countdown)
            {
                Countdown -= dt;
                foreach (RaceEntry e in Entries) e.Car.Controller.Parked = true;
                if (Countdown <= 0f)
                {
                    Phase = RacePhase.Racing; Time = 0f;
                    foreach (RaceEntry e in Entries) { e.Car.Controller.Parked = false; e.LapStart = 0f; }
                    Messages.Add("race.go");
                }
                return;
            }

            foreach (RaceEntry e in Entries) Locate(e);
            Rank();
            Flags(dt);
            EngineWatch(dt);
            UpdateTows(dt);
            ChooseAwake();
            foreach (RaceEntry e in Entries)
            {
                if (e.Towed) continue;
                if (!e.Player && e.ServiceLeft > 0f) { AiService(e, dt); continue; }
                if (!e.Player && e.EngineOut && !e.Retired) { EngineOutDrive(e, dt); continue; }
                if (e.TowPending && !e.Player) { HoldForTow(e); continue; }
                Slipstream(e);
                if (e.Player) { Pit(e, dt); continue; }
                Decide(e, dt);
                if (e.Asleep) Glide(e, dt); else Drive(e, dt);
            }
            RaceEntry player = PlayerEntry;
            if (Phase == RacePhase.Racing && player != null && (player.Finished || player.Retired)) Phase = RacePhase.Finished;
            if (Phase == RacePhase.Racing && player == null)
            {
                bool all = true; foreach (RaceEntry e in Entries) if (!e.Finished && !e.Retired) all = false;
                if (all) Phase = RacePhase.Finished;
            }
        }

        void Locate(RaceEntry e)
        {
            SoftBody b = e.Car.Body;
            Vec3 p = (b.Pos[e.Car.RefFront] + b.Pos[e.Car.RefRear]) * 0.5f;
            e.PrevS = e.S;
            Track.Locate(p, ref e.Hint, out e.S, out e.U);
            if (e.Towed)
            {
                // on the hook: no gates, but the distance covered is kept so the standings stay right
                e.TowDisp += Wrapped(e.S - e.PrevS);
                e.Progress = e.TowProgress + e.TowDisp / Track.Length;
                return;
            }
            if (e.Finished || e.Retired) return;
            float L = Track.Length;
            // sector gates at 0, 1/4, 1/2, 3/4 of the lap must be crossed forwards and in order
            float gateS = e.Gate * L * 0.25f;
            float prev = e.PrevS, now = e.S;
            bool crossed;
            if (e.Gate == 0) crossed = prev > L * 0.75f && now < L * 0.25f;
            else crossed = prev < gateS && now >= gateS && now - prev < L * 0.25f;
            bool onTrack = MathF.Abs(e.U) < Track.Width * 0.5f + Track.Apron + 2f * Track.PitHalf + 12f;
            if (crossed && onTrack)
            {
                if (e.Gate == 0)
                {
                    e.Laps++;
                    if (e.Laps >= 1)
                    {
                        e.Last = Time - e.LapStart; e.LapTimes.Add(e.Last);
                        if (e.Last < e.Best) { e.Best = e.Last; if (e.Player) Messages.Add("race.best_lap"); }
                    }
                    e.LapStart = Time;
                    if (e.Laps >= TotalLaps)
                    {
                        e.Finished = true; e.FinishTime = Time + e.Penalty;
                        if (WinnerTime < 0f) WinnerTime = e.FinishTime;
                        if (e.Player) Messages.Add("race.finished");
                    }
                    else if (e.Player && e.Laps == TotalLaps - 1) Messages.Add("race.final_lap");
                }
                e.Gate = (e.Gate + 1) % 4;
            }
            float frac = e.S / L;
            // before the first crossing the car is still behind the line
            e.Progress = e.Laps < 0 ? frac - 1f : e.Laps + frac;
        }

        void Rank()
        {
            List<RaceEntry> order = new List<RaceEntry>(Entries);
            order.Sort((a, b) =>
            {
                if (a.Finished != b.Finished) return a.Finished ? -1 : 1;
                if (a.Finished) return a.FinishTime.CompareTo(b.FinishTime);
                return b.Progress.CompareTo(a.Progress);
            });
            for (int i = 0; i < order.Count; i++) order[i].Position = i + 1;
            // count real overtakes: a car moved up past another one that was still racing at speed
            if (Phase == RacePhase.Racing && Time > 4f)
                foreach (RaceEntry e in Entries)
                {
                    if (e.PrevPosition > 0 && e.Position < e.PrevPosition && !e.Retired && !e.Finished)
                        foreach (RaceEntry o in Entries)
                            if (o != e && !o.Retired && !o.Finished && o.Position > e.Position && o.PrevPosition > 0 && o.PrevPosition < e.PrevPosition && o.Car.Controller.Speed > 15f)
                            { Overtakes++; if (!e.Player) e.Passes++; }
                }
            foreach (RaceEntry e in Entries) e.PrevPosition = e.Position;
        }

        /// <summary>Signed distance along the track from <paramref name="a"/> to <paramref name="b"/> (positive = b is ahead).</summary>
        float Ahead(RaceEntry a, RaceEntry b)
        {
            float d = b.S - a.S, L = Track.Length;
            if (d > L * 0.5f) d -= L; else if (d < -L * 0.5f) d += L;
            return d;
        }

        /// <summary>
        /// Aerodynamics between cars. Close behind another car the air drag drops (the draft, which makes passing
        /// possible) but the nose sits in turbulent air and loses downforce ("aero push" in the turns). The car in
        /// front gains a little too: the follower fills the low-pressure wake behind it.
        /// </summary>
        void Slipstream(RaceEntry e)
        {
            float drag = 1f, front = 1f, rear = 1f;
            foreach (RaceEntry o in Entries)
            {
                if (o == e) continue;
                float gap = Ahead(e, o), du = MathF.Abs(o.U - e.U);
                if (o.Car.Controller.Speed < 20f || du > 1.9f) continue;
                if (gap > 3f && gap < 35f)
                {
                    float t = (gap - 3f) / 32f;                                   // 0 right on the bumper, 1 at 35 m
                    drag = MathF.Min(drag, 0.62f + 0.38f * t);
                    front = MathF.Min(front, 0.7f + 0.3f * t);
                    rear = MathF.Min(rear, 0.85f + 0.15f * t);
                }
                else if (gap < -3f && gap > -12f) drag *= 0.95f;                  // pushed along by the car behind
            }
            VehicleController c = e.Car.Controller;
            c.DragScale = drag; c.FrontDownforceScale = front; c.RearDownforceScale = rear;
        }

        // ------------------------------------------------------------------ pit lane (player)

        void Pit(RaceEntry e, float dt)
        {
            float sRel = e.S > Track.Length * 0.5f ? e.S - Track.Length : e.S;
            bool inLane = e.U < Track.PitWallU - 0.5f && e.U > Track.PitU - Track.PitHalf - 2f && sRel > Track.PitFrom - 10f && sRel < Track.PitTo + 10f;
            float speed = MathF.Abs(e.Car.Controller.Speed);
            if (inLane && !e.InPit) { e.InPit = true; e.Speeding = false; Messages.Add("race.pit_enter"); }
            if (!inLane && e.InPit) { e.InPit = false; e.PitClock = 0f; e.Serviced = false; }
            if (e.InPit && speed > PitSpeedLimit + 1.5f && !e.Speeding && e.ServiceLeft <= 0f)
            {
                e.Speeding = true; e.Penalty += 5f; Messages.Add("race.pit_speeding");
            }
            if (e.ServiceLeft > 0f)
            {
                e.Car.Controller.Parked = true;
                e.ServiceLeft -= dt;
                if (e.ServiceLeft <= 0f)
                {
                    // the crew has finished: a straight body, fresh tyres, a healthy engine and cooling
                    ServiceComplete(e);
                    Messages.Add("race.pit_done");
                }
                return;
            }
            if (!e.InPit || e.Finished) return;
            // stopped in a pit box?
            bool inBox = false;
            foreach (float[] box in Track.PitBoxes) if (MathF.Abs(sRel - box[0]) < 5.5f && MathF.Abs(e.U - box[1]) < Track.PitHalf * 0.5f + 0.5f) inBox = true;
            // one repair at a time: not while the tow truck has been called for this car
            if (inBox && speed < 0.6f && !e.Serviced && !InService(e)) { e.PitClock += dt; if (e.PitClock > 0.8f) { e.ServiceLeft = ServiceTime; e.PitClock = 0f; Messages.Add("race.pit_service"); } }
            else e.PitClock = 0f;
        }

        // ------------------------------------------------------------------ what the client shows

        static string N(float v, string f = "0.00") { return float.IsInfinity(v) || float.IsNaN(v) || v == float.MaxValue ? "null" : v.ToString(f, CultureInfo.InvariantCulture); }

        public string ToJson()
        {
            StringBuilder sb = new StringBuilder(2048);
            RaceEntry p = PlayerEntry;
            sb.Append("{\"type\":\"race\",\"phase\":").Append((int)Phase).Append(",\"countdown\":").Append(N(MathF.Max(0f, Countdown), "0.0"))
              .Append(",\"time\":").Append(N(Phase == RacePhase.Countdown ? 0f : Time)).Append(",\"laps\":").Append(TotalLaps).Append(",\"track\":\"").Append(Track.Id).Append("\"")
              .Append(",\"lapLength\":").Append(N(Track.Length, "0")).Append(",\"caution\":").Append(Caution ? "true" : "false")
              .Append(",\"overtakes\":").Append(Overtakes).Append(",\"awake\":").Append(Entries.Count - Sleeping);
            if (p != null)
            {
                float sRel = p.S > Track.Length * 0.5f ? p.S - Track.Length : p.S;
                sb.Append(",\"me\":{\"pos\":").Append(p.Position).Append(",\"lap\":").Append(Math.Clamp(p.Laps + 1, 1, TotalLaps)).Append(",\"lapTime\":").Append(N(p.Finished || Phase == RacePhase.Countdown ? 0f : Time - p.LapStart))
                  .Append(",\"last\":").Append(N(p.Last > 0f ? p.Last : float.NaN)).Append(",\"best\":").Append(N(p.Best)).Append(",\"pit\":").Append(p.InPit ? "true" : "false")
                  .Append(",\"service\":").Append(N(MathF.Max(0f, p.ServiceLeft), "0.0")).Append(",\"penalty\":").Append(N(p.Penalty, "0")).Append(",\"draft\":").Append(N(1f - p.Car.Controller.DragScale))
                  .Append(",\"s\":").Append(N(sRel, "0"))
                  .Append(",\"engine\":\"").Append(EngineName(p.Engine)).Append("\",\"temp\":").Append(N(p.Car.Controller.CoolantTemp, "0"))
                  .Append(",\"coolant\":").Append(N(p.Car.Controller.Coolant)).Append(",\"checks\":").Append(EngineCheckRounds).Append('}');
            }
            sb.Append(",\"tows\":").Append(TowJson());
            sb.Append(",\"cars\":[");
            List<RaceEntry> order = new List<RaceEntry>(Entries);
            order.Sort((a, b) => a.Position.CompareTo(b.Position));
            RaceEntry leader = order.Count > 0 ? order[0] : null;
            for (int i = 0; i < order.Count; i++)
            {
                RaceEntry e = order[i];
                if (i > 0) sb.Append(',');
                float gap = float.NaN; int lapsDown = 0;
                if (leader != null && e != leader)
                {
                    if (e.Finished && leader.Finished) gap = e.FinishTime - leader.FinishTime;
                    else
                    {
                        float d = leader.Progress - e.Progress;
                        lapsDown = (int)MathF.Floor(d);
                        float speed = MathF.Max(15f, leader.Car.Controller.Speed);
                        gap = (d - lapsDown) * Track.Length / speed;
                    }
                }
                sb.Append("{\"pos\":").Append(e.Position).Append(",\"num\":").Append(e.Team != null ? e.Team.Number : e.Car.Spec.Number)
                  .Append(",\"name\":").Append(MiniJson.Quote(e.Player ? "" : e.Team.Driver)).Append(",\"team\":").Append(MiniJson.Quote(e.Team != null ? e.Team.Name : ""))
                  .Append(",\"player\":").Append(e.Player ? "true" : "false").Append(",\"car\":\"").Append(e.Car.Spec.Id).Append("\"")
                  .Append(",\"laps\":").Append(Math.Max(0, e.Laps)).Append(",\"gap\":").Append(N(gap)).Append(",\"down\":").Append(lapsDown)
                  .Append(",\"last\":").Append(N(e.Last > 0f ? e.Last : float.NaN)).Append(",\"best\":").Append(N(e.Best))
                  .Append(",\"total\":").Append(N(e.Finished ? e.FinishTime : float.NaN)).Append(",\"penalty\":").Append(N(e.Penalty, "0"))
                  .Append(",\"stops\":").Append(e.Stops)
                  .Append(",\"state\":\"").Append(e.Finished ? "finished" : e.Retired ? "retired" : InService(e) ? "tow" : "running").Append("\"")
                  .Append(",\"mode\":\"").Append(e.Player ? "" : e.Mode.ToString().ToLowerInvariant()).Append("\"")
                  .Append(",\"engine\":\"").Append(EngineName(e.Engine)).Append("\",\"pitting\":").Append(e.PitBound || e.ServiceLeft > 0f ? "true" : "false")
                  .Append(",\"health\":").Append(N(e.Car.Controller.EngineHealth)).Append(",\"broken\":").Append(e.Car.Body.BrokenBeamCount).Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }
    }
}
