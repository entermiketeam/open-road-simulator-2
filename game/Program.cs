using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using CrashSim.SoftBodyPhysics;
using CrashSim.Tests;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Game
{
    /// <summary>A map to drive on freely: the island with its town, or a NASCAR speedway.</summary>
    public sealed class MapScenario : CrashScenario
    {
        readonly string _id;
        public MapScenario(string id) { _id = id; SpeedKmh = 0f; Duration = float.MaxValue; }
        public override string Id { get { return _id; } }
        public override string Title
        {
            get { return _id == "island" ? "Isola Serena: an Italian island" : _id == "japan" ? "Minato-Yama: a Japanese city and mountain pass" : _id == "japan_night" ? "Minato-Yama at night: neon streets, the touge and the drift lot" : _id == "russia" ? "Zimogorsk: a Russian town in winter" : _id == "speedway" ? "Thunder Valley Speedway: superspeedway" : "Copperhead Bowl: short oval with steep banking"; }
        }
        public override string Description
        {
            get
            {
                return _id == "island" ? "A small town with narrow streets, a square and a harbour, a coast road with a bridge and a tunnel, hairpins into the mountains, traffic."
                     : _id == "japan" ? "Traffic keeps left. A city grid with avenues, narrow lanes, traffic lights and a three-level car park; an expressway through a mountain tunnel; a touge pass through cedar forest; a village among rice paddies."
                     : _id == "japan_night" ? "The same city after dark: lit streets and neon signs, headlights. You start in the empty car park at the foot of the mountain pass - the place for drifting."
                     : _id == "russia" ? "Snow on everything. A Soviet-era district of panel blocks round a main avenue, shops, bus stops and garages; a packed-snow country road through birch and spruce forest, over a frozen river, to a village of log houses. Low grip off the ploughed avenue."
                     : _id == "speedway" ? "A 2.7 km track with 21° banking, pit road with stalls, grandstands. Race against computer drivers: up to 50 cars, drafting, passing, yellow flags."
                     : "A 960 m oval with 26° banking, pit road, grandstands. Race against computer drivers: up to 50 cars, close racing, passing, yellow flags.";
            }
        }
        public MapData Map { get { return WorldSetup.Map(_id); } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            MapData map = Map;
            ScenarioRun run = new ScenarioRun { Scenario = this, World = WorldSetup.Create(map, solverHz) };
            run.Subject = subject();
            run.World.Bodies.Add(run.Subject);
            return run;
        }
    }

    /// <summary>Open area with several obstacles and a parked target, for driving freely.</summary>
    public sealed class ProvingGroundScenario : CrashScenario
    {
        public ProvingGroundScenario() { SpeedKmh = 0f; Duration = float.MaxValue; }
        public override string Id { get { return "proving_ground"; } }
        public override string Title { get { return "Proving Ground: free driving"; } }
        public override string Description { get { return "A wall, a pole, a block, an angled barrier, a deformable trolley and a spare car. Build up speed and hit whatever you like."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            World w = run.World;
            w.Colliders.Add(new BoxCollider(new Vec3(0f, 1.5f, 90f), new Vec3(12f, 1.5f, 0.6f), 0f, "wall") { Friction = 0.4f });
            w.Colliders.Add(new CylinderCollider(new Vec3(14f, 0f, 45f), 0.17f, 4f, "pole") { Friction = 0.4f });
            w.Colliders.Add(new BoxCollider(new Vec3(-14f, 0.6f, 45f), new Vec3(0.9f, 0.6f, 0.9f), 0f, "block") { Friction = 0.5f });
            w.Colliders.Add(new BoxCollider(new Vec3(30f, 1.2f, 70f), new Vec3(8f, 1.2f, 0.5f), 0.6f, "angled wall") { Friction = 0.4f });
            w.Colliders.Add(new BoxCollider(new Vec3(-30f, 0.09f, 20f), new Vec3(3f, 0.09f, 0.25f), 0f, "kerb") { Friction = 0.6f });
            SoftBody sled = TestSpecimens.CrashSled(1100f, 0.5f, "target_sled");
            sled.RotateY(MathF.PI / 2f);
            sled.Translate(new Vec3(-9f, 0f, 62f));
            w.Bodies.Add(sled);
            run.Partner = sled;
            run.Obstacle = w.Colliders[1];
            return run;
        }
    }

    /// <summary>Nothing but flat ground: for getting to know a car without hitting anything.</summary>
    public sealed class OpenFieldScenario : CrashScenario
    {
        public OpenFieldScenario() { SpeedKmh = 0f; Duration = float.MaxValue; }
        public override string Id { get { return "open_field"; } }
        public override string Title { get { return "Open Ground: nothing to hit"; } }
        public override string Description { get { return "A flat, empty area with a spare car. Accelerate, turn and brake without hitting anything."; } }
        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            return Begin(subject, solverHz, out min, out max);
        }
    }

    /// <summary>The car alone on an empty floor: used by the car selection screen.</summary>
    public sealed class ShowroomScenario : CrashScenario
    {
        public ShowroomScenario() { SpeedKmh = 0f; Duration = float.MaxValue; }
        public override string Id { get { return "showroom"; } }
        public override string Title { get { return "Car showroom"; } }
        public override string Description { get { return ""; } }
        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            return Begin(subject, solverHz, out min, out max);
        }
    }

    /// <summary>One running game: world, car, measurements. Used from a single thread.</summary>
    public sealed class Session
    {
        public ScenarioRun Run;
        public CrashRecorder Recorder;
        public Vehicle Car;
        public readonly List<Vehicle> Cars = new List<Vehicle>();
        public CrashScenario Scenario;
        public bool Paused, Slow;
        public float Sensitivity = 1f;
        public double SolverMs;
        public string StartCar { get { return _startCar; } }
        int _breaksSeen;
        /// <summary>The driver on foot, or null while driving <see cref="Car"/> (which is then the car last driven).</summary>
        public Walker Walker;
        /// <summary>Messages for the player (getting in and out), sent with the next frame.</summary>
        public readonly List<string> Notices = new List<string>();
        /// <summary>The player drives with the manual gearbox (else the automatic, as the computer drivers do).</summary>
        public bool ManualGearbox = true;
        /// <summary>The player sits in the rear seat of <see cref="Car"/> (got in by a rear door) instead of driving it.</summary>
        public bool Passenger;
        /// <summary>The recovery tool (key M), while it holds a car.</summary>
        public RecoveryTool Recovery;
        /// <summary>The rear door the passenger used (it is shut again behind them), and the side: true for the right.</summary>
        public int RideDoor = -1; public bool RideRight;
        int _shutDoor = -1; float _shutClock; Vehicle _shutCar;
        /// <summary>The player's own team and car, painted on a racing car.</summary>
        public Livery Identity = new Livery();
        string _startCar = "pickup";

        public static readonly List<CrashScenario> Scenarios = BuildScenarios();

        static List<CrashScenario> BuildScenarios()
        {
            List<CrashScenario> list = new List<CrashScenario> { new ProvingGroundScenario(), new OpenFieldScenario(), new MapScenario("island"), new MapScenario("japan"), new MapScenario("japan_night"), new MapScenario("russia"), new MapScenario("speedway"), new MapScenario("bowl") };
            list.AddRange(ScenarioCatalog.All);
            // Cars ride on suspension, so they need a higher drop and a longer press stroke than the bare test sled.
            foreach (CrashScenario s in list)
            {
                if (s is DropScenario d) d.Height = 3f;
                // a heavier trolley with a firmer face, so the doors of every car really cave in
                if (s is SideImpactScenario si) { si.TrolleyMass = 1400f; si.FaceYield = 1.0e4f; }
                if (s is RoofCrushScenario r) { r.Travel = 0.55f; r.Duration = 3f; }
            }
            list.Add(new ShowroomScenario());
            return list;
        }

        /// <summary>Traffic cars on a free-roaming map (a pool that keeps coming back round the player), and patrol cars.</summary>
        public int TrafficCount = 36;
        public bool PoliceOn = true;
        public const int PoliceUnits = 2;
        /// <summary>Team cars on a speedway.</summary>
        public int FieldSize = 50;
        /// <summary>Race distance on a speedway.</summary>
        public int Laps = 8;
        public TrafficSystem Traffic;
        public RaceDirector Practice;
        public MapData Map;
        public TyreDebrisPool Tyres;
        public RubberMap Rubber;

        /// <summary>Rubber marks laid since mark <paramref name="from"/>: [ax,ay,az, bx,by,bz, width, dark] each.</summary>
        public string MarksJson(int from, out int next)
        {
            next = from;
            if (Rubber == null || Rubber.Marks.Count == 0 || Rubber.NextId <= from) return null;
            StringBuilder sb = new StringBuilder("{\"type\":\"marks\",\"m\":[");
            bool first = true;
            foreach (RubberMap.Mark m in Rubber.Marks)
            {
                if (m.Id < from) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append(N(m.A.X)).Append(',').Append(N(m.A.Y)).Append(',').Append(N(m.A.Z)).Append(',').Append(N(m.B.X)).Append(',').Append(N(m.B.Y)).Append(',').Append(N(m.B.Z))
                  .Append(',').Append(N(m.Width)).Append(',').Append(N(m.Dark));
            }
            next = Rubber.NextId;
            return first ? null : sb.Append("]}").ToString();
        }

        public void Start(string carId, string scenarioId, float speedKmh, int hz)
        {
            Scenario = Scenarios.Find(s => s.Id == scenarioId) ?? Scenarios[0];
            MapScenario mapScenario = Scenario as MapScenario;
            bool launched = !(Scenario is ProvingGroundScenario || Scenario is OpenFieldScenario || Scenario is ShowroomScenario || Scenario is DropScenario || Scenario is RoofCrushScenario || Scenario is SideImpactScenario || Scenario is RearImpactScenario || mapScenario != null);
            Scenario.SpeedKmh = launched || Scenario is SideImpactScenario || Scenario is RearImpactScenario ? speedKmh : 0f;
            VehicleSpec spec = VehicleFactory.Find(carId);
            _startCar = spec.Id;
            Walker = null; Notices.Clear(); Passenger = false; RideDoor = -1; _shutDoor = -1; _shutCar = null; Recovery = null;
            if (spec.Racing) { spec = spec.Clone(); Identity.ApplyTo(spec); }
            Cars.Clear();
            VehicleFactory.Registry.Clear();
            Run = Scenario.Build(() => { Vehicle v = VehicleFactory.Build(spec); Cars.Add(v); return v.Body; }, Math.Clamp(hz, 2000, 4000));
            Car = Cars[0];
            Traffic = null; Practice = null; Map = mapScenario != null ? mapScenario.Map : null;
            if (Map != null) PopulateMap();
            else if (Scenario is ProvingGroundScenario || Scenario is OpenFieldScenario) AddSpareCar();
            // tyres that come off their rims become loose bodies: made in advance, asleep out of sight until needed
            Tyres = Scenario is ShowroomScenario ? null : new TyreDebrisPool(Run.World, Map != null && Map.Track != null ? 12 : 6);
            // rubber laid down by sliding tyres: black marks, and a slippery layer where enough of it builds up
            Rubber = Scenario is ShowroomScenario ? null : new RubberMap(Run.World);
            foreach (Vehicle v in Cars)
            {
                Run.World.Forces.Add(v.Controller);
                v.Controller.SteerSensitivity = Sensitivity;
                if (v != Car && Map != null && Map.Track != null) continue; // the practice session decides (driving or parked in a box)
                v.Controller.Parked = v != Car ? false : !launched;
            }
            Car.Controller.Manual = ManualGearbox && !Car.Spec.Automatic; Car.Controller.CountersteerLock = true;
            Recorder = new CrashRecorder(Run) { TrackEnergy = Map == null };
            _breaksSeen = 0;
            Paused = false;
        }

        /// <summary>Puts the player on the map and fills it: traffic on the island, team cars in the pits of a speedway.</summary>
        void PopulateMap()
        {
            World w = Run.World;
            WorldSetup.Place(Car, Map, Map.Spawn.X, Map.Spawn.Z, Map.SpawnYaw);
            if (Map.Track == null)
            {
                // free roaming (the island, Japan ...): traffic on the map's road network. The pool of cars keeps coming back on
                // the roads round the player, so there is traffic wherever they go; only the nearest are full soft bodies.
                if (TrafficCount <= 0 && !PoliceOn) return;
                Traffic = new TrafficSystem(Map, (uint)Environment.TickCount)
                {
                    Recycle = true, MaxAwake = 8, DumbShare = 0.3f, PoliceEnabled = PoliceOn,
                };
                Traffic.Player = Car; Traffic.Everyone.Add(Car);
                List<Vehicle> added = new List<Vehicle>();
                for (int i = 0; i < TrafficCount; i++)
                {
                    Vehicle v = VehicleFactory.Build(WorldSetup.TrafficSpec(i, Map.Region));
                    Cars.Add(v); added.Add(v); w.Bodies.Add(v.Body); Traffic.Everyone.Add(v);
                }
                foreach (Vehicle v in added) Traffic.Add(v, Map.Spawn);
                if (PoliceOn)
                    for (int i = 0; i < PoliceUnits; i++)
                    {
                        Vehicle v = VehicleFactory.Build(WorldSetup.PoliceSpec(Map.Region));
                        Cars.Add(v); w.Bodies.Add(v.Body); Traffic.Everyone.Add(v);
                        Traffic.AddPolice(v, Map.Spawn);
                    }
                Vec3 sf = new Vec3(MathF.Sin(Map.SpawnYaw), 0f, MathF.Cos(Map.SpawnYaw));
                Traffic.Scatter(Map.Spawn, sf);
                w.Forces.Insert(0, Traffic);
                return;
            }
            if (Map.Track == null) return;
            TrackInfo tr = Map.Track;
            // A race: the field lines up two by two behind the start line, the player in the pack. Only the cars nearest
            // the player are full soft bodies; the rest run the same race craft without a body simulation.
            int fieldSize = Math.Clamp(FieldSize, 1, 50);
            string[] eras = { "stock_classic", "stock_fastback", "stock_1998", "stock_2008", "stock_modern" };
            // a race of one era: the field drives the same generation as the player (a road car races a mixed field)
            string[] models = Car.Spec.Racing ? new[] { Car.Spec.Id } : eras;
            Practice = new RaceDirector(Map, Math.Clamp(Laps, 1, 50)) { MaxAwake = 14 };
            w.Forces.Insert(0, Practice);
            int playerSlot = Math.Min(fieldSize, 9);
            Team[] field = Team.Field(fieldSize, Car.Spec.Racing ? Car.Spec.Number : -1);
            int slot = 0;
            for (int i = 0; i < fieldSize; i++)
            {
                if (slot == playerSlot) { Practice.Add(Car, true, null, slot); slot++; }
                VehicleSpec s = VehicleFactory.Find(models[i % models.Length]).Clone();
                Team team = field[i];
                s.Color = team.Color; s.StripeColor = team.Color2; s.Number = team.Number;
                s.TeamName = team.Name; s.CarName = team.Driver; s.Sponsor = team.Sponsor; s.Sponsor2 = team.Sponsor2; s.Design = team.Design;
                Vehicle v = VehicleFactory.Build(s);
                Cars.Add(v); w.Bodies.Add(v.Body);
                Practice.Add(v, false, team, slot++);
            }
            if (Practice.PlayerEntry == null) Practice.Add(Car, true, null, slot);
            // two wreckers: one at the pit exit, one halfway round the lap
            for (int k = 0; k < 2; k++)
            {
                Vehicle truck = VehicleFactory.Build(VehicleFactory.Find("tow_truck"));
                Cars.Add(truck); w.Bodies.Add(truck.Body);
                Practice.AddTruck(truck);
            }
        }

        /// <summary>A second car parked beside the start on the open test areas, to walk over to and drive.</summary>
        void AddSpareCar()
        {
            VehicleSpec s = VehicleFactory.Find(Car.Spec.Racing ? "sedan" : "stock_modern").Clone();
            if (s.Racing) { s.Number = 20; s.TeamName = "Proving Ground"; s.CarName = "Spare"; s.Sponsor = "ATLAS"; s.Sponsor2 = "MAXGRIP"; s.Design = "twenty"; s.Color = new[] { 0.07f, 0.07f, 0.08f }; s.StripeColor = new[] { 0.95f, 0.75f, 0.15f }; }
            Vehicle v = VehicleFactory.Build(s);
            Vec3 o, f, u, r; Car.Frame(out o, out f, out u, out r);
            Vec3 at = o + r * -5.5f + f * 1.5f;
            v.Reset(new Vec3(at.X, o.Y, at.Z), r, Vec3.Up, f);
            Cars.Add(v); Run.World.Bodies.Add(v.Body);
            v.Controller.Parked = true;
        }

        /// <summary>The player asks for the wrecker (key G): only when stopped or nearly so.</summary>
        public void CallTow()
        {
            RaceEntry me = Practice?.PlayerEntry;
            if (me == null || Practice.Phase != RacePhase.Racing || MathF.Abs(me.Car.Controller.Speed) > 3f) return;
            Practice.RequestTow(me);
        }

        // ---------- on foot ----------

        /// <summary>Key F: out of the car when it has stopped, or into the car the walker stands next to.</summary>
        public void ToggleFoot()
        {
            string why = Walker == null ? ExitVehicle() : EnterVehicle();
            if (why != null) Notices.Add(why);
        }

        public string ExitVehicle()
        {
            if (Car == null || Walker != null || Scenario is ShowroomScenario) return null;
            if (Passenger) return LeaveRearSeat();
            if (MathF.Abs(Car.Controller.Speed) > 3f) return "foot.moving";
            RaceEntry me = Practice?.PlayerEntry;
            if (me != null && me.Car == Car && me.Towed) return "foot.towed";
            Vec3 feet; float yaw;
            if (!Walker.FindExit(Run.World, Cars, Car, out feet, out yaw)) return "foot.blocked";
            Walker = new Walker { Pos = feet, Yaw = yaw, LastSafe = feet, Grounded = true };
            Car.Controller.Input = new DriverInput { Brake = 1f };
            Car.Controller.Parked = true;
            // whoever drives it next (a computer driver, the tow truck's own crew) drives the automatic way
            Car.Controller.Manual = false; Car.Controller.Handbrake = 0f; Car.Controller.CountersteerLock = false;
            if (Practice != null && Practice.TruckOf(Car) != null) Practice.ReturnTruck(Car);
            return "foot.out";
        }

        /// <summary>0: free to drive; 1: another driver's race car; 2: a wrecker on a job; 3: on the hook of a wrecker; 4: moving.</summary>
        public int CanEnter(Vehicle v)
        {
            if (Practice != null)
            {
                foreach (RaceEntry e in Practice.Entries) if (e.Car == v) { if (!e.Player) return 1; if (e.Towed) return 3; }
                TowTruck t = Practice.TruckOf(v);
                if (t != null && t.Job != null) return 2;
            }
            if (Traffic != null && Traffic.IsPolice(v) && Traffic.ModeOf(v) != PoliceMode.Patrol && Traffic.IsTraffic(v)) return 1;
            if (MathF.Abs(v.Controller.Speed) > 2.5f) return 4;
            return 0;
        }

        public string EnterVehicle()
        {
            if (Walker == null) return null;
            if (Walker.Knocked > 0f) return null;
            float d;
            Vehicle v = Walker.Nearest(Cars, out d);
            if (v == null) return "foot.none";
            int why = CanEnter(v);
            if (why == 1) return "foot.taken";
            if (why == 2) return "foot.busy";
            if (why == 3) return "foot.towed";
            if (why == 4) return "foot.moving_car";
            int rear = RearDoorAt(v, Walker.Pos);
            if (rear >= 0 && (Practice == null || Practice.TruckOf(v) == null)) return TakeRearSeat(v, rear);
            if (Practice != null && Practice.TruckOf(v) != null && !Practice.TakeTruck(v)) return "foot.busy";
            if (Traffic != null) { Traffic.Release(v); Traffic.Player = v; }
            Passenger = false; RideDoor = -1;
            Walker = null;
            if (Traffic != null) Traffic.Pedestrian = null;
            Car = v;
            v.Controller.SteerSensitivity = Sensitivity;
            v.Controller.Input = new DriverInput();
            v.Controller.Parked = true;
            v.Controller.Manual = ManualGearbox && !v.Spec.Automatic; v.Controller.CountersteerLock = true;
            if (ManualGearbox && v.Controller.Gear == 0) v.Controller.Gear = 1;
            if (!v.Controller.EngineRunning) v.Controller.TryStart();
            return "foot.in";
        }

        // ---------- the recovery tool ----------

        /// <summary>Key M: hook the car you sit in (or the one nearest you on foot) - or, holding one, set it down.</summary>
        public void ToggleRecovery()
        {
            if (Run == null || Scenario is ShowroomScenario) return;
            if (Recovery != null && !Recovery.Done) { Recovery.Release(); Notices.Add("recover.release"); return; }
            Vehicle target = null;
            if (Walker == null) target = Car;
            else
            {
                float best = 14f;
                foreach (Vehicle v in Cars) { float d = CrashSim.Gameplay.Walker.DistanceTo(v, Walker.Pos); if (d < best) { best = d; target = v; } }
            }
            if (target == null) { Notices.Add("recover.none"); return; }
            RaceEntry entry = Practice?.Entries.Find(e => e.Car == target);
            if (entry != null && !entry.Player) { Notices.Add("recover.taken"); return; }
            Recovery = new RecoveryTool(target, Map?.Terrain);
            Run.World.Forces.Add(Recovery);
            if (Traffic != null) Traffic.Release(target);
            Notices.Add("recover.on");
        }

        /// <summary>The hook moved by the player: along the ground, up and down, turned.</summary>
        public void SteerRecovery(float x, float z, float y, float yaw)
        {
            if (Recovery == null || Recovery.Done) return;
            _recSteer = new Vec3(Math.Clamp(x, -1f, 1f), Math.Clamp(y, -1f, 1f), Math.Clamp(z, -1f, 1f)); _recYaw = Math.Clamp(yaw, -1f, 1f);
        }
        Vec3 _recSteer; float _recYaw;

        // ---------- the rear seat ----------

        /// <summary>
        /// The rear door the walker stands at: behind the front seats, on the side of a rear door that is still on its
        /// hinges, of a car with a rear bench. -1 when the walker is at a front door or the car has no rear doors.
        /// </summary>
        public static int RearDoorAt(Vehicle v, Vec3 feet)
        {
            if (v.Visual == null || v.Visual.Anchors == null || v.Visual.Anchors.Length < 8) return -1;
            Walker.Shape s = Walker.ShapeOf(v);
            Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
            Vec3 d = feet + new Vec3(0f, 0.9f, 0f) - o;
            float lx = Vec3.Dot(d, r), lz = Vec3.Dot(d, f);
            if (lz > s.SeatZ - 0.5f || lz < s.SeatZ - 2.0f) return -1;
            foreach (DoorInfo door in v.Doors)
                if (!door.Front && !door.Detached && door.Left == (lx < 0f)) return door.Index;
            return -1;
        }

        /// <summary>Opens the rear door, sits the player on that side of the rear bench and shuts the door behind them.</summary>
        string TakeRearSeat(Vehicle v, int door)
        {
            DoorInfo d = v.Doors[door];
            if (!d.WantOpen)
            {
                DoorAction a = DoorSystem.Toggle(v, door);
                if (a == DoorAction.Jammed) return "ride.jammed";
                if (a == DoorAction.Detached || a == DoorAction.NoDoor) return "ride.jammed";
            }
            if (Traffic != null) { Traffic.Release(v); Traffic.Player = v; }
            Walker = null;
            if (Traffic != null) Traffic.Pedestrian = null;
            Car = v; Passenger = true; RideDoor = door; RideRight = !d.Left;
            // nobody at the wheel: it stays where it is, brakes on
            v.Controller.Input = new DriverInput { Brake = 1f };
            v.Controller.Parked = true;
            _shutCar = v; _shutDoor = door; _shutClock = 1.3f;
            return "ride.in";
        }

        string LeaveRearSeat()
        {
            Vehicle v = Car;
            if (MathF.Abs(v.Controller.Speed) > 3f) return "foot.moving";
            Vec3 feet; float yaw;
            if (!Walker.FindExit(Run.World, Cars, v, out feet, out yaw, -0.85f, RideRight ? 1f : -1f)) return "foot.blocked";
            if (RideDoor >= 0 && RideDoor < v.Doors.Count && !v.Doors[RideDoor].WantOpen && !v.Doors[RideDoor].Detached)
            {
                DoorSystem.Toggle(v, RideDoor);
                _shutCar = v; _shutDoor = RideDoor; _shutClock = 1.6f;
            }
            Walker = new Walker { Pos = feet, Yaw = yaw, LastSafe = feet, Grounded = true };
            Passenger = false; RideDoor = -1;
            return "ride.out";
        }

        public void SetWalk(float fwd, float side, bool run, float yaw, bool jump = false)
        {
            if (Walker == null) return;
            if (jump) Walker.JumpRequest = true;
            Walker.MoveF = fwd; Walker.MoveS = side; Walker.Run = run;
            if (float.IsFinite(yaw)) Walker.Yaw = yaw;
        }

        public void SetInput(float throttle, float brake, float steer, float handbrake = 0f)
        {
            if (Car == null || Walker != null || Passenger) return;
            if (Recovery != null && Recovery.Car == Car) { Car.Controller.Input = new DriverInput { Brake = 1f }; return; }   // on the hook
            if (Car.Controller.Parked && (throttle > 0.05f || (brake > 0.05f && !(Scenario is ShowroomScenario)))) Car.Controller.Parked = Scenario is ShowroomScenario;
            Car.Controller.Input = new DriverInput { Throttle = throttle, Brake = brake, Steer = steer };
            Car.Controller.Handbrake = Scenario is ShowroomScenario ? 0f : handbrake;
        }

        /// <summary>The player moves the gear lever; a gear that will not go in says why.</summary>
        public void SelectGear(int gear)
        {
            if (Car == null || Walker != null || Passenger || !Car.Controller.Manual) return;
            if (!Car.Controller.SelectGear(gear)) Notices.Add(Car.Controller.ShiftRefused == 1 ? "gear.grind" : Car.Controller.ShiftRefused == 2 ? "gear.overrev" : "gear.none");
            Car.Controller.ShiftRefused = 0;
        }

        /// <summary>Key L in a police car: beacons, then beacons and siren, then off.</summary>
        public void ToggleSiren()
        {
            if (Car == null || Walker != null || Passenger || Traffic == null || Car.Spec.Id != "police") return;
            Traffic.PlayerSiren = (Traffic.PlayerSiren + 1) % 3;
        }

        /// <summary>Key I: the ignition.</summary>
        public void Ignition()
        {
            if (Car == null || Walker != null || Passenger) return;
            bool was = Car.Controller.EngineRunning;
            Car.Controller.ToggleIgnition();
            if (!was && Car.Controller.EngineDead) Notices.Add("engine.dead");
        }

        public void SetTransmission(bool manual)
        {
            ManualGearbox = manual;
            if (Car == null || Walker != null || Passenger) return;
            Car.Controller.Manual = manual && !Car.Spec.Automatic;
            if (manual && Car.Controller.Gear == 0) Car.Controller.Gear = 1;
        }

        public void Advance(float dt)
        {
            if (Run == null || Paused) return;
            long t0 = Stopwatch.GetTimestamp();
            float step = Slow ? dt * 0.1f : dt;
            Recorder.Advance(step);
            if (Walker != null) Walker.Step(Run.World, Cars, step);
            if (Recovery != null)
            {
                Recovery.Steer(_recSteer.X, _recSteer.Z, _recSteer.Y, _recYaw, step);
                if (Recovery.Done) { Run.World.Forces.Remove(Recovery); Recovery = null; }
            }
            // a door opened for getting in or out swings shut again once the passenger is clear of it
            if (_shutDoor >= 0 && (_shutClock -= step) <= 0f)
            {
                if (_shutCar != null && _shutDoor < _shutCar.Doors.Count && _shutCar.Doors[_shutDoor].WantOpen) DoorSystem.Toggle(_shutCar, _shutDoor);
                _shutDoor = -1; _shutCar = null;
            }
            if (Traffic != null)
            {
                Traffic.Pedestrian = Walker != null ? Walker.Pos : (Vec3?)null;
                if (Traffic.Player != Car) Traffic.Player = Car;
                if (Car.Spec.Id != "police") Traffic.PlayerSiren = 0;
                if (Traffic.Messages.Count > 0) { Notices.AddRange(Traffic.Messages); Traffic.Messages.Clear(); }
            }
            if (Practice != null)
            {
                RaceEntry me = Practice.PlayerEntry;
                Practice.FocusPoint = Walker != null ? Walker.Pos : me != null && me.Car != Car ? (Car.Body.Pos[Car.RefFront] + Car.Body.Pos[Car.RefRear]) * 0.5f : (Vec3?)null;
            }
            SolverMs = SolverMs * 0.9 + Stopwatch.GetElapsedTime(t0).TotalMilliseconds * 0.1;
        }

        public bool Diverged { get { foreach (SoftBody b in Run.World.Bodies) if (!b.AllFinite) return true; return false; } }

        // ---------- wire format ----------

        static string N(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }
        static string V(Vec3 v) { return "[" + N(v.X) + "," + N(v.Y) + "," + N(v.Z) + "]"; }

        public string SceneJson()
        {
            StringBuilder sb = new StringBuilder(1 << 19);
            Dictionary<VehicleVisual, int> sentVisuals = new Dictionary<VehicleVisual, int>();
            sb.Append("{\"type\":\"scene\",\"scenario\":").Append(MiniJson.Quote(Scenario.Id)).Append(",\"title\":").Append(MiniJson.Quote(Scenario.Title))
              .Append(",\"map\":").Append(Map != null ? MiniJson.Quote(Map.Id) : "null")
              .Append(",\"hz\":").Append(Run.World.SolverHz).Append(",\"header\":").Append(HeaderFloats).Append(",\"bodies\":[");
            for (int bi = 0; bi < Run.World.Bodies.Count; bi++)
            {
                SoftBody b = Run.World.Bodies[bi];
                Vehicle v;
                VehicleFactory.Registry.TryGetValue(b, out v);
                if (bi > 0) sb.Append(',');
                sb.Append("{\"name\":").Append(MiniJson.Quote(b.Name)).Append(",\"nodes\":").Append(b.NodeCount).Append(",\"tris\":[");
                for (int t = 0; t < b.TriCount; t++) sb.Append(t > 0 ? "," : "").Append(b.TriA[t]).Append(',').Append(b.TriB[t]).Append(',').Append(b.TriC[t]);
                sb.Append("],\"triPart\":[");
                for (int t = 0; t < b.TriCount; t++) sb.Append(t > 0 ? "," : "").Append(v != null ? v.TriPart[t] : 0);
                sb.Append("],\"triGlass\":[");
                for (int t = 0; t < b.TriCount; t++) sb.Append(t > 0 ? "," : "").Append(v != null && v.TriGlass[t] ? 1 : 0);
                sb.Append("],\"beams\":[");
                for (int i = 0; i < b.BeamCount; i++) sb.Append(i > 0 ? "," : "").Append(b.Beams[i].A).Append(',').Append(b.Beams[i].B);
                sb.Append("],\"parts\":[");
                for (int p = 0; p < b.Parts.Count; p++) sb.Append(p > 0 ? "," : "").Append(MiniJson.Quote(b.Parts[p].Name));
                sb.Append("],\"nodePart\":[");
                for (int i = 0; i < b.NodeCount; i++) sb.Append(i > 0 ? "," : "").Append(b.NodePart[i]);
                sb.Append("]");
                if (v == null && Tyres != null && Tyres.Tyres.Exists(t => t.Body == b)) sb.Append(",\"debris\":true,\"segments\":").Append(TyreDebrisPool.Segments);
                if (v == null && Tyres != null && Tyres.Chunks.Exists(t => t.Body == b)) sb.Append(",\"chunk\":true");
                if (v != null)
                {
                    sb.Append(",\"car\":").Append(MiniJson.Quote(v.Spec.Id)).Append(",\"player\":").Append(v == Car ? "true" : "false")
                      .Append(",\"plate\":").Append(MiniJson.Quote(v.Spec.Racing ? "" : Plate(bi)))
                      .Append(",\"refRest\":[").Append(V(v.LocalRest[v.RefRear])).Append(',').Append(V(v.LocalRest[v.RefFront])).Append(',').Append(V(v.LocalRest[v.RefLeft])).Append(']')
                      .Append(",\"number\":").Append(v.Spec.Racing ? v.Spec.Number : 0)
                      .Append(",\"engineLayout\":").Append(MiniJson.Quote(v.Spec.EngineLayout.Length > 0 ? v.Spec.EngineLayout : "i4")).Append(",\"automatic\":").Append(v.Spec.Automatic ? "true" : "false")
                      .Append(",\"title\":").Append(MiniJson.Quote(v.Spec.Title));
                    if (v.Spec.Livery.StartsWith("police")) sb.Append(",\"police\":").Append(MiniJson.Quote(v.Spec.Livery));
                    if (v.Spec.Racing || v.Spec.Livery.StartsWith("police"))
                    {
                        // where the wheel arches are, in the same frame as the body mesh: the decals keep clear of them
                        float zf = -1e9f, zr = 1e9f, wr = 0f;
                        foreach (WheelInfo wi in v.Wheels) { float z = v.LocalRest[wi.Inner].Z; zf = MathF.Max(zf, z); zr = MathF.Min(zr, z); wr = MathF.Max(wr, wi.Radius); }
                        sb.Append(",\"axles\":[").Append(N(zf)).Append(',').Append(N(zr)).Append(',').Append(N(wr)).Append(']');
                    }
                    if (v.Spec.Racing)
                        sb.Append(",\"livery\":{\"team\":").Append(MiniJson.Quote(v.Spec.TeamName)).Append(",\"name\":").Append(MiniJson.Quote(v.Spec.CarName))
                          .Append(",\"sp1\":").Append(MiniJson.Quote(v.Spec.Sponsor)).Append(",\"sp2\":").Append(MiniJson.Quote(v.Spec.Sponsor2))
                          .Append(",\"design\":").Append(MiniJson.Quote(v.Spec.Design)).Append(",\"num\":").Append(v.Spec.Number)
                          .Append(",\"c2\":[").Append(N(v.Spec.StripeColor[0])).Append(',').Append(N(v.Spec.StripeColor[1])).Append(',').Append(N(v.Spec.StripeColor[2])).Append("]}");
                    sb
                      .Append(",\"color\":[").Append(N(v.Spec.Color[0])).Append(',').Append(N(v.Spec.Color[1])).Append(',').Append(N(v.Spec.Color[2])).Append("]")
                      .Append(",\"ref\":[").Append(v.RefFront).Append(',').Append(v.RefRear).Append(',').Append(v.RefLeft).Append(',').Append(v.RefRoof).Append("]")
                      .Append(",\"lamps\":[").Append(string.Join(",", v.Lamps)).Append("]")
                      .Append(",\"engine\":[").Append(string.Join(",", v.EngineNodes)).Append("]")
                      .Append(",\"radiator\":[").Append(string.Join(",", v.RadiatorNodes)).Append("]")
                      .Append(",\"bumpers\":[[").Append(string.Join(",", v.Bumpers[0])).Append("],[").Append(string.Join(",", v.Bumpers[1])).Append("]]")
                      .Append(",\"visual\":{\"v\":[");
                    VehicleVisual vis = v.Visual;
                    int shared;
                    if (sentVisuals.TryGetValue(vis, out shared))
                    {
                        // the same mesh as an earlier car: the client copies it from there
                        sb.Length -= ",\"visual\":{\"v\":[".Length;
                        sb.Append(",\"visualRef\":").Append(shared);
                        goto afterVisual;
                    }
                    sentVisuals[vis] = bi;
                    for (int q = 0; q < vis.Verts.Length; q++) sb.Append(q > 0 ? "," : "").Append(vis.Verts[q].ToString("0.###", CultureInfo.InvariantCulture));
                    sb.Append("],\"t\":[").Append(string.Join(",", vis.Tris)).Append("],\"m\":[").Append(string.Join(",", vis.Mat))
                      .Append("],\"bt\":[").Append(string.Join(",", vis.BindTri)).Append("],\"bd\":[");
                    for (int q = 0; q < vis.BindData.Length; q++) sb.Append(q > 0 ? "," : "").Append(vis.BindData[q].ToString("0.####", CultureInfo.InvariantCulture));
                    sb.Append("],\"seams\":[").Append(string.Join(",", vis.Seams)).Append("],\"anchors\":[").Append(string.Join(",", vis.Anchors))
                      .Append("],\"interior\":").Append(vis.InteriorStart).Append(",\"extra\":").Append(vis.ExtraStart).Append(",\"detail\":").Append(vis.DetailStart)
                      .Append(",\"lod\":[").Append(string.Join(",", vis.Lod)).Append("]")
                      .Append(",\"rg\":[").Append(string.Join(",", vis.Region)).Append("]}");
                    afterVisual:
                    sb.Append(",\"redline\":").Append(N(v.Spec.Redline)).Append(",\"wheels\":[");
                    for (int k = 0; k < v.Wheels.Count; k++)
                        sb.Append(k > 0 ? "," : "").Append("{\"i\":").Append(v.Wheels[k].Inner).Append(",\"o\":").Append(v.Wheels[k].Outer)
                          .Append(",\"r\":").Append(N(v.Wheels[k].Radius)).Append(",\"rim\":").Append(N(v.Wheels[k].RimRadius)).Append(",\"w\":").Append(N(v.Wheels[k].TyreWidth))
                          .Append(",\"left\":").Append(v.Wheels[k].Left ? "true" : "false").Append('}');
                    sb.Append("],\"rimStyle\":").Append(MiniJson.Quote(v.Spec.RimStyle)).Append(",\"rimColor\":[").Append(N(v.Spec.RimColor[0])).Append(',').Append(N(v.Spec.RimColor[1])).Append(',').Append(N(v.Spec.RimColor[2])).Append(']')
                      .Append(",\"racing\":").Append(v.Spec.Racing ? "true" : "false");
                    // what hangs under the floor, and the suspension pivots (the arms are drawn from them to the hubs)
                    sb.Append(",\"under\":[");
                    for (int u = 0; u < v.Under.Count; u++)
                        sb.Append(u > 0 ? "," : "").Append("{\"name\":").Append(MiniJson.Quote(v.Under[u].Name)).Append(",\"kind\":").Append(MiniJson.Quote(v.Under[u].Kind))
                          .Append(",\"r\":").Append(N(v.Under[u].Radius)).Append(",\"n\":[").Append(string.Join(",", v.Under[u].Nodes)).Append("]}");
                    sb.Append("],\"pivots\":[").Append(string.Join(",", v.AxleNodes)).Append("]");
                    // a stock car's driver window carries a safety net instead of glass
                    if (v.Spec.Racing) sb.Append(",\"seat\":[").Append(N(v.Visual.SeatX)).Append(',').Append(N(v.Visual.SeatZ)).Append(']');
                }
                sb.Append('}');
            }
            sb.Append("],\"colliders\":[");
            for (int c = 0; c < Run.World.Colliders.Count; c++)
            {
                StaticCollider col = Run.World.Colliders[c];
                if (c > 0) sb.Append(',');
                if (col is BoxCollider box) sb.Append("{\"kind\":\"box\",\"center\":").Append(V(box.Center)).Append(",\"half\":").Append(V(box.Half)).Append(",\"axisZ\":").Append(V(box.AxisZ)).Append('}');
                else if (col is CylinderCollider cyl) sb.Append("{\"kind\":\"cyl\",\"base\":").Append(V(cyl.Base)).Append(",\"r\":").Append(N(cyl.Radius)).Append(",\"h\":").Append(N(cyl.Height)).Append('}');
                else if (col is PlaneCollider pl) sb.Append("{\"kind\":\"plane\",\"n\":").Append(V(pl.Normal)).Append(",\"offset\":").Append(N(pl.Offset)).Append('}');
                else sb.Append("{\"kind\":\"terrain\"}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>A registration in the Italian style (two letters, three digits, two letters), different for every car.</summary>
        string Plate(int bodyIndex)
        {
            const string letters = "ABCDEFGHJKLMNPRSTVWXYZ";
            uint h = (uint)(bodyIndex * 2654435761u) ^ (uint)_plateSeed;
            Func<int, char> L = k => letters[(int)((h >> (k * 5)) % (uint)letters.Length)];
            return "" + L(0) + L(1) + " " + (100 + (h >> 7) % 900) + " " + L(3) + L(4);
        }
        readonly int _plateSeed = Environment.TickCount;

        public const int HeaderFloats = 50;
        float[] _frameFloats; byte[] _frameBytes;

        // ---- where the time goes, measured every tick and reported once a second ----
        double _pTick, _pTickWorst, _pFrame; int _pTicks;
        long _pForce, _pContact, _pAi; int _pG0, _pG2; TimeSpan _pPause;

        /// <summary>Called by the server loop after every tick: the tick's physics and frame times.</summary>
        double _bTick; int _bN;
        long _tForce, _tContact; int _tG0, _tG2;
        const int MinAwake = 4, MaxAwakeCap = 14;

        public void Measure(double tickMs, double frameMs)
        {
            _pTick += tickMs; _pFrame += frameMs; _pTicks++;
            if (tickMs > _pTickWorst) _pTickWorst = tickMs;
            // the race's physics budget: how many of the cars round the player are full soft bodies. The rest race on the
            // same driver logic without a body simulation (RaceDirector), so fewer awake cars costs nothing in the race,
            // only in how many nearby cars can be dented. Measured, not guessed: a second of ticks over 11 ms and two fewer
            // are simulated (never fewer than 4); under 7 ms and one more (up to 14) - so a fast machine keeps them all.
            if (Practice != null)
            {
                _bTick += tickMs; _bN++;
                if (_bN >= 60)
                {
                    double avg = _bTick / _bN; _bTick = 0; _bN = 0;
                    if (avg > 11.0 && Practice.MaxAwake > MinAwake) Practice.MaxAwake = Math.Max(MinAwake, Practice.MaxAwake - 2);
                    else if (avg < 7.0 && Practice.MaxAwake < MaxAwakeCap) Practice.MaxAwake++;
                }
            }
            // the same for traffic on a free-roaming map: how many of the cars round the player are simulated soft bodies
            if (Traffic != null && Practice == null && Traffic.MaxAwake > 0)
            {
                _bTick += tickMs; _bN++;
                if (_bN >= 60)
                {
                    double avg = _bTick / _bN; _bTick = 0; _bN = 0;
                    if (avg > 11.0 && Traffic.MaxAwake > 3) Traffic.MaxAwake = Math.Max(3, Traffic.MaxAwake - 2);
                    else if (avg < 7.0 && Traffic.MaxAwake < 12) Traffic.MaxAwake++;
                }
            }
            // a slow tick is reported with where its time went (forces: drivers and controllers; contacts between bodies; the
            // rest is the bodies' own integration and their collisions with the scenery), and whether the GC ran in it
            if (Run != null)
            {
                World w = Run.World;
                double fq = Stopwatch.Frequency / 1000.0;
                double force = (w.ForceTicks - _tForce) / fq, contact = (w.ContactTicks - _tContact) / fq;
                int g0 = GC.CollectionCount(0), g2 = GC.CollectionCount(2);
                if (tickMs > 60)
                    Console.WriteLine("Slow tick: " + tickMs.ToString("0") + " ms (" + Cars.Count + " cars, " + (Practice != null ? (Practice.Entries.Count - Practice.Sleeping) + " simulated" : "all simulated") +
                        "): forces " + force.ToString("0") + ", contacts " + contact.ToString("0") + ", bodies " + (tickMs - force - contact).ToString("0") + " ms; GC " + (g0 - _tG0) + "/" + (g2 - _tG2));
                _tForce = w.ForceTicks; _tContact = w.ContactTicks; _tG0 = g0; _tG2 = g2;
            }
        }

        /// <summary>The last second: physics per tick (soft bodies, contacts between bodies, the race and its drivers), the frame for the browser, the garbage collector.</summary>
        public string PerfJson()
        {
            if (Run == null || _pTicks == 0) return null;
            World w = Run.World;
            double f = Stopwatch.Frequency / 1000.0, n = _pTicks;
            long ai = Practice != null ? Practice.AiTicks : 0;
            double forces = (w.ForceTicks - _pForce) / f / n, contacts = (w.ContactTicks - _pContact) / f / n, race = (ai - _pAi) / f / n;
            double tick = _pTick / n, frame = _pFrame / n, bodies = Math.Max(0, tick - forces - contacts);
            TimeSpan pause = GC.GetTotalPauseDuration();
            string json = "{\"type\":\"perf\",\"tick\":" + N(tick) + ",\"worst\":" + N(_pTickWorst) + ",\"bodies\":" + N(bodies) + ",\"contacts\":" + N(contacts) +
                ",\"ai\":" + N(race) + ",\"cars\":" + N(forces - race) + ",\"frame\":" + N(frame) + ",\"gc0\":" + (GC.CollectionCount(0) - _pG0) + ",\"gc2\":" + (GC.CollectionCount(2) - _pG2) +
                ",\"gcPause\":" + N((pause - _pPause).TotalMilliseconds) + ",\"mb\":" + N(GC.GetTotalMemory(false) / 1048576.0) + ",\"simulated\":" + (Practice != null ? Practice.Entries.Count - Practice.Sleeping : Traffic != null ? Cars.Count - Traffic.Sleeping : Cars.Count) + ",\"awakeCap\":" + (Practice != null ? Practice.MaxAwake : Traffic != null ? Traffic.MaxAwake : -1) + "}";
            _pForce = w.ForceTicks; _pContact = w.ContactTicks; _pAi = ai; _pG0 = GC.CollectionCount(0); _pG2 = GC.CollectionCount(2); _pPause = pause;
            _pTick = _pTickWorst = _pFrame = 0; _pTicks = 0;
            return json;
        }

        /// <summary>Header, then per body all node positions, then per car 4 wheels x (angle, steer, state, tyre, smoke, sparks), then per collider one offset, then per car node damage, then per car the roof flap opening.</summary>
        public byte[] Frame()
        {
            World w = Run.World;
            int floats = HeaderFloats;
            foreach (SoftBody b in w.Bodies) floats += b.NodeCount * 3;
            floats += Cars.Count * 24 + w.Colliders.Count;
            foreach (Vehicle v in Cars) floats += v.Body.NodeCount;
            floats += Cars.Count;                               // roof flaps, per car
            floats += Cars.Count;                               // lamps and beacons, per car (CarLights bits)
            // the same two buffers every frame (they are only rebuilt once the browser has taken the last one): a new
            // pair of these large arrays 60 times a second kept the garbage collector doing full collections
            if (_frameFloats == null || _frameFloats.Length != floats) { _frameFloats = new float[floats]; _frameBytes = new byte[floats * 4]; }
            float[] f = _frameFloats;
            Array.Clear(f, 0, f.Length);
            VehicleController c = Car.Controller;
            SoftBody body = Car.Body;
            int flags = (c.EngineRunning ? 1 : 0) | (c.RadiatorLeaking ? 2 : 0) | (c.FuelLeaking ? 4 : 0) | (c.IntakeDamaged ? 8 : 0) | (c.ExhaustDamaged ? 16 : 0) |
                        (Paused ? 32 : 0) | (Slow ? 64 : 0) | (c.Parked ? 128 : 0) | (c.FlapOpen > 0.3f ? 256 : 0) |
                        (c.RearDriveLost ? 512 : 0) | (c.GearboxBroken ? 1024 : 0) | (c.TankLeaking ? 2048 : 0) | (c.Crank > 0f ? 4096 : 0) | (c.Manual ? 8192 : 0) |
                        (Passenger && Walker == null ? 16384 | (RideRight ? 32768 : 0) : 0);
            f[0] = (float)w.Time; f[1] = c.Speed * 3.6f; f[2] = c.Rpm; f[3] = c.Gear; f[4] = flags; f[5] = c.EngineHealth; f[6] = c.CoolantTemp;
            f[7] = Recorder.PeakDecelG; f[8] = Recorder.PeakObstacleForce / 1000f; f[9] = Recorder.PeakBodyForce / 1000f;
            f[10] = (float)(w.Energy.Plastic / 1000.0); f[11] = body.BrokenBeamCount; f[12] = (float)SolverMs;
            f[13] = w.BreakEvents.Count - _breaksSeen; _breaksSeen = w.BreakEvents.Count;
            f[14] = c.MountsBroken; f[15] = c.Input.Throttle; f[16] = c.Steer;
            int detached = 0, loose = 0;
            for (int p = 0; p < body.Parts.Count && p < 24; p++)
            {
                if (body.Parts[p].Detached) detached |= 1 << p;
                else if (body.Parts[p].AttachmentBroken > 0) loose |= 1 << p;
            }
            f[17] = detached; f[18] = loose; f[19] = (float)(body.Parts[body.FindPart("cabin")].PlasticWork / 1000.0);
            f[20] = (float)(w.Energy.Contact / 1000.0); f[21] = (float)(w.Energy.Damping / 1000.0); f[22] = body.BeamCount;
            // on foot: state, feet position, heading, speed; the car being driven; the car within reach and whether it can be taken
            f[29] = w.Bodies.IndexOf(Car.Body); f[30] = -1;
            f[32] = c.Fuel;
            // the controls the cabin shows: handbrake lever, the gearbox (number of gears), the clutch
            f[33] = c.Handbrake; f[34] = Car.Spec.Gears.Length; f[35] = c.Clutch;
            if (c.StartFailed) { Notices.Add("engine.nostart"); c.StartFailed = false; }
            // the recovery tool: which body it holds, where its hook is, holding (1) or setting down (2)
            f[37] = -1;
            if (Recovery != null && !Recovery.Done)
            {
                f[37] = w.Bodies.IndexOf(Recovery.Car.Body); f[38] = Recovery.Target.X; f[39] = Recovery.Target.Y; f[40] = Recovery.Target.Z; f[41] = Recovery.Lowering ? 2 : 1;
            }
            // the police: chase state, how close to a chase for speeding, the nearest chasing car, the limit here, getting away,
            // being pulled over, fines so far, the player's own beacons in a police car
            f[44] = -1f;
            if (Traffic != null)
            {
                f[42] = (int)Traffic.Wanted; f[43] = MathF.Min(1f, Traffic.Heat); f[44] = Traffic.NearestPolice; f[45] = Traffic.LimitHere * 3.6f;
                f[46] = Traffic.LostClock / TrafficSystem.LoseTime; f[47] = Traffic.ArrestClock / TrafficSystem.ArrestTime; f[48] = Traffic.Fines; f[49] = Traffic.PlayerSiren;
            }
            if (Walker != null)
            {
                // 1 on its feet, 2 knocked down, 3 in the air (a jump, a fall)
                f[23] = Walker.Knocked > 0f ? 2 : Walker.AirTime > 0.06f ? 3 : 1; f[24] = Walker.Pos.X; f[25] = Walker.Pos.Y; f[26] = Walker.Pos.Z; f[27] = Walker.Yaw; f[28] = Walker.HorizontalSpeed;
                float dist;
                Vehicle near = Walker.Nearest(Cars, out dist);
                if (near != null) { f[30] = w.Bodies.IndexOf(near.Body); f[31] = CanEnter(near); f[36] = RearDoorAt(near, Walker.Pos) >= 0 ? 1 : 0; }
            }
            int k = HeaderFloats;
            foreach (SoftBody b in w.Bodies)
                for (int i = 0; i < b.NodeCount; i++) { Vec3 p = b.Pos[i]; f[k++] = p.X; f[k++] = p.Y; f[k++] = p.Z; }
            foreach (Vehicle v in Cars)
                foreach (WheelInfo wi in v.Wheels)
                {
                    f[k++] = wi.Angle % (2f * MathF.PI); f[k++] = wi.SteerAngle;
                    f[k++] = (wi.Flat ? 1 : 0) + (v.Body.Parts[wi.Part].Detached ? 2 : 0) + (wi.TyreGone ? 4 : 0) + (wi.RimBroken ? 8 : 0) + (wi.BlowClock > 0f ? 16 : 0);
                    // the tyre's air (how far it is squashed) and what is left of its structure, or of the rim
                    f[k++] = wi.TyreGone ? -wi.RimHealth : wi.Pressure + MathF.Floor(MathF.Max(0f, wi.Health) * 100f) * 10f;
                    // smoke from a hot sliding tyre, sparks from a bare rim
                    f[k++] = wi.Smoke; f[k++] = wi.Sparks;
                }
            foreach (StaticCollider col in w.Colliders)
                f[k++] = col is PlaneCollider pl ? pl.Offset : 0f;
            // Permanent deformation around every node of every car: the largest plastic strain of the
            // structural beams meeting there. This is what glass reacts to - it is exactly zero until
            // something has actually been bent by an impact.
            foreach (Vehicle v in Cars)
            {
                SoftBody b = v.Body;
                for (int i = 0; i < b.BeamCount; i++)
                {
                    ref Beam bm = ref b.Beams[i];
                    if (bm.Kind == BeamKind.Support || v.IsSuspensionNode(bm.A) || v.IsSuspensionNode(bm.B)) continue;
                    float d = bm.Broken ? MathF.Max(0.25f, MathF.Abs(bm.PlasticDelta) / bm.Rest0) : MathF.Abs(bm.PlasticDelta) / bm.Rest0;
                    if (d > f[k + bm.A]) f[k + bm.A] = d;
                    if (d > f[k + bm.B]) f[k + bm.B] = d;
                }
                k += b.NodeCount;
            }
            foreach (Vehicle v in Cars) f[k++] = v.Controller.FlapOpen;
            foreach (Vehicle v in Cars) f[k++] = Traffic != null ? Traffic.LightsOf(v) : 0;
            byte[] bytes = _frameBytes;
            Buffer.BlockCopy(f, 0, bytes, 0, bytes.Length);
            return bytes;
        }
    }

    public static class Program
    {
        static string MetaJson()
        {
            StringBuilder sb = new StringBuilder("{\"cars\":[");
            for (int i = 0; i < VehicleFactory.Specs.Length; i++)
            {
                VehicleSpec s = VehicleFactory.Specs[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(MiniJson.Quote(s.Id)).Append(",\"title\":").Append(MiniJson.Quote(s.Title)).Append(",\"description\":").Append(MiniJson.Quote(s.Description))
                  .Append(",\"mass\":").Append((int)s.Mass).Append(",\"torque\":").Append((int)s.PeakTorque).Append(",\"drive\":").Append(MiniJson.Quote(s.RearDrive ? "rear" : "front"))
                  .Append(",\"fuel\":").Append(MiniJson.Quote(s.Carburettor ? "carburettor" : "fuel injection")).Append(",\"gears\":").Append(s.Gears.Length).Append('}');
            }
            sb.Append("],\"scenarios\":[");
            bool first = true;
            foreach (CrashScenario sc in Session.Scenarios)
            {
                if (sc is ShowroomScenario) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"id\":").Append(MiniJson.Quote(sc.Id)).Append(",\"title\":").Append(MiniJson.Quote(sc.Title)).Append(",\"description\":").Append(MiniJson.Quote(sc.Description)).Append('}');
            }
            sb.Append("],\"sponsors\":[").Append(string.Join(",", Array.ConvertAll(Team.SponsorChoices, MiniJson.Quote)));
            return sb.Append("]}").ToString();
        }

        static float Num(Dictionary<string, object> d, string key, float fallback)
        {
            object v;
            return d.TryGetValue(key, out v) && v is double ? (float)(double)v : fallback;
        }

        static string Str(Dictionary<string, object> d, string key, string fallback)
        {
            object v;
            return d.TryGetValue(key, out v) && v is string ? (string)v : fallback;
        }

        public static void Main(string[] args)
        {
            // The physics steps its bodies in parallel on the thread pool, which it shares with the network loop. Left to
            // itself the pool starts with one thread per core and adds more only every half second or so when they are all
            // busy - so a tick that found the pool short waited for it: 100-1400 ms freezes on the island with five cars.
            // Enough threads from the start, and the ticks take the 2-7 ms they need.
            {
                int cores = Environment.ProcessorCount;
                System.Threading.ThreadPool.GetMinThreads(out int w0, out int io0);
                System.Threading.ThreadPool.SetMinThreads(Math.Max(w0, Math.Max(16, cores * 3)), Math.Max(io0, 8));
            }
            // CS_NO_UNDER: the cars without their underbody parts (to compare against)
            if (Environment.GetEnvironmentVariable("CS_NO_UNDER") != null) VehicleFactory.Underbody = false;
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            if (Array.IndexOf(args, "--bench") >= 0) { Bench.Run(args); return; }
            int port = 8080;
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--port") port = int.Parse(args[i + 1]);
            string root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            if (!Directory.Exists(root)) root = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");

            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, WebRootPath = root });
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.WebHost.UseShutdownTimeout(TimeSpan.FromSeconds(2));
            // "localhost" binds both loopback addresses (127.0.0.1 and ::1): Safari resolves localhost to IPv6 first.
            builder.WebHost.UseUrls("http://localhost:" + port);
            WebApplication app = builder.Build();
            app.UseDefaultFiles();
            app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers["Cache-Control"] = "no-cache" });
            app.UseWebSockets();
            app.MapGet("/api/meta", () => Results.Text(MetaJson(), "application/json"));
            app.MapGet("/api/map/{id}", (string id) => { MapData m = WorldSetup.Map(id); return m == null ? Results.NotFound() : Results.Text(m.ToJson(), "application/json"); });
            app.MapGet("/api/map/{id}/terrain", (string id) => { MapData m = WorldSetup.Map(id); return m == null ? Results.NotFound() : Results.Bytes(m.TerrainBytes(), "application/octet-stream"); });
            app.Map("/ws", async (HttpContext ctx) =>
            {
                if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
                using WebSocket ws = await ctx.WebSockets.AcceptWebSocketAsync();
                await Play(ws, app.Lifetime);
            });
            // build the maps in the background so the first visit does not wait for them
            Task.Run(() => { IslandMap.Get(); foreach (string id in OvalTrack.Ids) OvalTrack.Get(id); JapanMap.Get(); RussiaMap.Get(); });
            Console.WriteLine(ProjectInfoText + " — the game is running: http://localhost:" + port);
            Console.WriteLine("To stop it, close this window or press Ctrl+C.");
            app.Run();
        }

        const string ProjectInfoText = "CrashSim";

        /// <summary>Serves one browser tab: reads commands, steps the world 60 times a second, streams frames.</summary>
        static async Task Play(WebSocket ws, IHostApplicationLifetime lifetime)
        {
            Session session = new Session();
            object gate = new object();
            using CancellationTokenSource cts = new CancellationTokenSource();
            // when the server is asked to stop (Ctrl+C), drop the connection at once instead of waiting for the tab
            using CancellationTokenRegistration stopping = lifetime.ApplicationStopping.Register(() => { try { cts.Cancel(); } catch (ObjectDisposedException) { } });
            string pendingScene = null, pendingNotice = null;

            Task reader = Task.Run(async () =>
            {
                byte[] buffer = new byte[8192];
                try
                {
                    while (ws.State == WebSocketState.Open)
                    {
                        WebSocketReceiveResult r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        Dictionary<string, object> m = MiniJson.Parse(Encoding.UTF8.GetString(buffer, 0, r.Count)) as Dictionary<string, object>;
                        if (m == null) continue;
                        lock (gate)
                        {
                            switch (Str(m, "t", ""))
                            {
                                case "start":
                                    session.Sensitivity = Math.Clamp(Num(m, "sens", 1f), 0.4f, 1.6f);
                                    session.TrafficCount = (int)Math.Clamp(Num(m, "traffic", 36f), 0f, 60f);
                                    session.PoliceOn = Num(m, "police", 1f) > 0.5f;
                                    session.FieldSize = (int)Math.Clamp(Num(m, "field", 50f), 1f, 50f);
                                    session.Laps = (int)Math.Clamp(Num(m, "laps", 8f), 1f, 50f);
                                    session.ManualGearbox = Num(m, "manual", 1f) > 0.5f;
                                    if (m.TryGetValue("livery", out object lv) && lv is Dictionary<string, object> ld) session.Identity = Livery.Parse(ld);
                                    session.Start(Str(m, "car", "pickup"), Str(m, "scenario", "proving_ground"), Math.Clamp(Num(m, "speed", 50f), 0f, 200f), (int)Num(m, "hz", 2000f));
                                    pendingScene = session.SceneJson();
                                    break;
                                case "in": session.SetInput(Math.Clamp(Num(m, "th", 0f), 0f, 1f), Math.Clamp(Num(m, "br", 0f), 0f, 1f), Math.Clamp(Num(m, "st", 0f), -1f, 1f), Math.Clamp(Num(m, "hb", 0f), 0f, 1f)); break;
                                case "gear": session.SelectGear((int)MathF.Round(Num(m, "g", 1f))); break;
                                case "ignition": session.Ignition(); break;
                                case "siren": session.ToggleSiren(); break;
                                // automated checks: as if the player had been caught speeding
                                case "test_wanted": if (session.Traffic != null) session.Traffic.Heat = 1.2f; break;
                                case "trans": session.SetTransmission(Num(m, "manual", 1f) > 0.5f); break;
                                case "pause": session.Paused = Num(m, "v", 0f) > 0.5f; break;
                                case "slow": session.Slow = Num(m, "v", 0f) > 0.5f; break;
                                case "engine": if (session.Car != null && !session.Passenger) session.Car.Controller.TryStart(); break;
                                case "tow": session.CallTow(); break;
                                case "foot": session.ToggleFoot(); break;
                                case "recover": session.ToggleRecovery(); break;
                                case "rcv": session.SteerRecovery(Num(m, "x", 0f), Num(m, "z", 0f), Num(m, "y", 0f), Num(m, "yaw", 0f)); break;
                                case "walk": session.SetWalk(Math.Clamp(Num(m, "f", 0f), -1f, 1f), Math.Clamp(Num(m, "s", 0f), -1f, 1f), Num(m, "run", 0f) > 0.5f, Num(m, "yaw", float.NaN), Num(m, "jump", 0f) > 0.5f); break;
                                case "quit": lifetime.StopApplication(); break;
                            }
                        }
                    }
                }
                catch (Exception) { /* tab closed */ }
                cts.Cancel();
            });

            using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000.0 / 60.0));
            long lastTick = Stopwatch.GetTimestamp();
            int tick = 0;
            // Sending never holds up the simulation: if the browser has not taken the last frame yet (a slow
            // machine drawing many cars), this frame is simply skipped. Scenes and race data wait for the next slot.
            Task sending = Task.CompletedTask;
            string sceneOut = null, raceOut = null, marksOut = null;
            int markCursor = 0, markTick = 0, perfTick = 0;
            double tickMs = 0;
            string perfOut = null;
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    string scene; byte[] frame = null; string race = null;
                    if (sending.IsFaulted || sending.IsCanceled) break;
                    bool canSend = sending.IsCompleted;
                    lock (gate)
                    {
                        scene = pendingScene; pendingScene = null;
                        if (scene != null) markCursor = 0;
                        // new rubber marks, ten times a second
                        if (++markTick % 6 == 3)
                        {
                            int next;
                            string mk = session.MarksJson(markCursor, out next);
                            if (mk != null) { marksOut = marksOut == null ? mk : marksOut; markCursor = next; }
                        }
                        // lap times and pit status of the practice session, four times a second
                        if (session.Practice != null && ++tick % 15 == 0)
                        {
                            race = session.Practice.ToJson();
                            if (session.Practice.Messages.Count > 0) { race = race.Substring(0, race.Length - 1) + ",\"messages\":[" + string.Join(",", session.Practice.Messages.ConvertAll(MiniJson.Quote)) + "]}"; session.Practice.Messages.Clear(); }
                        }
                        if (session.Notices.Count > 0)
                        {
                            string n = "{\"type\":\"notice\",\"keys\":[" + string.Join(",", session.Notices.ConvertAll(MiniJson.Quote)) + "]}";
                            session.Notices.Clear();
                            race = race == null ? n : race;
                            if (race != n) pendingNotice = n;
                        }
                        if (pendingNotice != null && race == null) { race = pendingNotice; pendingNotice = null; }
                        if (session.Run != null)
                        {
                            // Advance by the time that really passed, so a late timer tick (busy machine,
                            // several tabs) does not turn the game into slow motion.
                            long nowTick = Stopwatch.GetTimestamp();
                            float elapsed = (float)Stopwatch.GetElapsedTime(lastTick, nowTick).TotalSeconds;
                            lastTick = nowTick;
                            // at most two ticks' worth: after a slow tick the physics does not try to catch up with a
                            // bigger and bigger step (each one slower than the last); it runs a little behind for a moment
                            long ta = Stopwatch.GetTimestamp();
                            session.Advance(Math.Clamp(elapsed, 0.001f, 1f / 30f));
                            tickMs = Stopwatch.GetElapsedTime(ta).TotalMilliseconds;
                            if (session.Diverged)
                            {
                                // never leave the player with a broken world: rebuild the same test
                                Console.WriteLine("The solver diverged; the scene was restarted.");
                                session.Start(session.StartCar, session.Scenario.Id, session.Scenario.SpeedKmh, session.Run.World.SolverHz);
                                scene = session.SceneJson();
                            }
                            long tf = Stopwatch.GetTimestamp();
                            if (canSend) frame = session.Frame();
                            session.Measure(tickMs, canSend ? Stopwatch.GetElapsedTime(tf).TotalMilliseconds : 0);
                            if (++perfTick % 60 == 0) { string pj = session.PerfJson(); if (pj != null) perfOut = pj; }
                        }
                    }
                    if (scene != null) sceneOut = scene;
                    if (race != null) raceOut = race;
                    if (!canSend) continue;
                    string s1 = sceneOut, r1 = raceOut, m1 = marksOut, p1 = perfOut; byte[] f1 = frame;
                    sceneOut = null; raceOut = null; marksOut = null; perfOut = null;
                    if (s1 == null && f1 == null && r1 == null && m1 == null && p1 == null) continue;
                    sending = Task.Run(async () =>
                    {
                        if (s1 != null) await ws.SendAsync(Encoding.UTF8.GetBytes(s1), WebSocketMessageType.Text, true, cts.Token);
                        if (f1 != null) await ws.SendAsync(f1, WebSocketMessageType.Binary, true, cts.Token);
                        if (r1 != null) await ws.SendAsync(Encoding.UTF8.GetBytes(r1), WebSocketMessageType.Text, true, cts.Token);
                        if (m1 != null) await ws.SendAsync(Encoding.UTF8.GetBytes(m1), WebSocketMessageType.Text, true, cts.Token);
                        if (p1 != null) await ws.SendAsync(Encoding.UTF8.GetBytes(p1), WebSocketMessageType.Text, true, cts.Token);
                    });
                }
            }
            catch (Exception) { /* tab closed */ }
            cts.Cancel();
            try { await sending; } catch (Exception) { }
            try { await reader; } catch (Exception) { }
        }
    }
}
