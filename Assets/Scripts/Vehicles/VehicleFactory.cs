using System;
using System.Collections.Generic;
using System.Linq;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Vehicles
{
    public enum StationKind { Bay, Cabin, Deck, Bed }

    /// <summary>One cross-section of the body shell.</summary>
    public struct Station
    {
        public float Z;
        public StationKind Kind;
        /// <summary>Height of the top row: hood, roof, boot lid or bed rail, m.</summary>
        public float TopY;
        /// <summary>Roof nodes are shifted along Z by this much (raked windscreen / rear window), m.</summary>
        public float RoofShift;
        public Station(float z, StationKind kind, float topY, float roofShift = 0f) { Z = z; Kind = kind; TopY = topY; RoofShift = roofShift; }
    }

    /// <summary>Everything that makes one car model different from another.</summary>
    public sealed class VehicleSpec
    {
        public string Id, Title, Description;
        public float Mass, Width, FloorY, BeltY, WheelRadius, Track, FrontAxleZ, RearAxleZ;
        public Station[] Stations;
        public bool RearDrive, Carburettor;
        public float PeakTorque, PeakRpm, Redline, FinalDrive, EngineMass;
        public float[] Gears;
        public float SpringRate, Damping;
        /// <summary>Tyre grip (friction coefficient). Tall vehicles on narrow tyres need less, or they trip over.</summary>
        public float Grip = 1.05f;
        /// <summary>The rear tyres' grip against the front's: well above 1 keeps a car stable (it pushes wide at the limit),
        /// near 1 lets a rear-drive car be balanced on the throttle and drifted.</summary>
        public float RearGrip = 1.3f;
        /// <summary>Anti-roll bar stiffness per axle, N/m of difference in wheel travel (0 = none).</summary>
        public float AntiRoll;
        /// <summary>Yield force of the crumple zones and of the passenger cell, N.</summary>
        public float ZoneYield, CellYield;
        public float[] Color;

        // ---- doors ----
        /// <summary>Door openings on each side (mirrored left/right), front door first. Empty = no opening doors.</summary>
        public DoorSpec[] Doors = new DoorSpec[0];

        // ---- brakes, drivetrain, aerodynamics ----
        /// <summary>Brake torque per wheel at full pedal, N*m, and the front / rear share factors.</summary>
        public float BrakeTorque = 2600f, BrakeFront = 1f, BrakeRear = 0.65f;
        public bool AllWheelDrive;
        /// <summary>Share of the torque sent to the front axle when all four wheels are driven.</summary>
        public float FrontTorqueShare = 0.4f;
        /// <summary>Drag area Cd*A, m^2, and downforce areas Cl*A at the front and rear axle, m^2.</summary>
        public float CdA = 0.75f, LiftFront, LiftRear;
        /// <summary>0 = naturally aspirated; otherwise turbo boost (0.3 .. 1).</summary>
        public float TurboBoost;
        /// <summary>
        /// The engine: its layout ("i4", "i4t" turbo four, "i6t" turbo straight six, "b4t" turbo flat four, "v8" ...) - what is
        /// drawn in the bay and how it sounds - and its size (half width, half length, height, m). Zero size keeps the classic
        /// block every older car was built with.
        /// </summary>
        public string EngineLayout = "";
        public float EngineHalfW, EngineHalfL, EngineHeight;
        /// <summary>A torque-converter automatic (P R N D lever): the player drives it as an automatic whatever the setting.</summary>
        public bool Automatic;
        /// <summary>Knobbly tyres: keep more grip on grass, gravel and dirt.</summary>
        public bool OffroadTyres;
        /// <summary>Ride height change from the stock setting, m.</summary>
        public float RideOffset;
        /// <summary>Tyre width, m, and the rim's radius (0 = 60 % of the wheel radius), m, and the mass of one tyre's rubber, kg.</summary>
        public float TyreWidth = 0.2f, RimRadius, TyreMass = 9f;

        // ---- looks ----
        public BodyKit Kit = new BodyKit();
        public float[] RimColor = { 0.72f, 0.73f, 0.75f };
        public float[] StripeColor = { 0.95f, 0.95f, 0.95f };
        public string RimStyle = "stock", Livery = "plain";
        public int Number;
        /// <summary>Racing livery: team and car names, the main and the associate sponsor, the paint scheme.</summary>
        public string TeamName = "", CarName = "", Sponsor = "", Sponsor2 = "", Design = "classic";
        /// <summary>Racing car: single seat, roll cage, welded doors, team livery.</summary>
        public bool Racing;
        /// <summary>Set when the spec came out of the tuning shop.</summary>
        public bool Tuned;

        public VehicleSpec Clone()
        {
            VehicleSpec c = (VehicleSpec)MemberwiseClone();
            c.Stations = (Station[])Stations.Clone();
            c.Gears = (float[])Gears.Clone();
            c.Color = (float[])Color.Clone();
            c.RimColor = (float[])RimColor.Clone();
            c.StripeColor = (float[])StripeColor.Clone();
            c.Doors = (DoorSpec[])Doors.Clone();
            c.Kit = Kit.Clone();
            return c;
        }

        /// <summary>Everything that changes the body mesh. Cars with the same key share one mesh.</summary>
        public string MeshKey { get { return Id + "|" + Kit.MeshKey; } }
    }

    public sealed class WheelInfo
    {
        public string Name;
        public int Inner, Outer, Part;
        /// <summary>Top of the upright (the upper ball joint), above the inner hub node: holds the wheel's camber.</summary>
        public int Upright = -1;
        public bool Front, Left, Driven;
        /// <summary>Tyre radius, the bare rim's radius, tyre width and the rubber's mass.</summary>
        public float Radius, RimRadius, TyreWidth, TyreMass;
        // runtime state
        public float Spin, Angle, Load, SteerAngle;
        // ---- the tyre: it wears out progressively from what actually happens to it ----
        /// <summary>Structure of the tyre, 1 = new, 0 = destroyed (the rubber comes off the rim).</summary>
        public float Health = 1f;
        /// <summary>Air pressure, 1 = full, 0 = completely flat. A damaged tyre leaks the faster the worse it is cut.</summary>
        public float Pressure = 1f;
        /// <summary>The rubber is gone: the wheel runs on its bare steel rim.</summary>
        public bool TyreGone;
        /// <summary>The rim itself: 1 = round, 0 = collapsed (the hub drags on the road).</summary>
        public float RimHealth = 1f;
        public bool RimBroken;
        /// <summary>Tyre temperature, °C; how much it smokes and how much a bare rim sparks right now, 0 .. 1.</summary>
        public float TyreTemp = 40f, SurfaceTemp = 40f, Smoke, Sparks;
        /// <summary>Counting down after a blowout (for the bang on the screen); blowouts so far.</summary>
        public float BlowClock; public int Blowouts;
        /// <summary>The rubber mark being laid: where its current stretch started, and the sliding work done along it.</summary>
        internal Vec3 MarkFrom; internal bool MarkValid; internal float MarkWork;
        /// <summary>Metres run flat since the last chunk of tread came off.</summary>
        internal float ShredRun;
        /// <summary>Every beam that holds this wheel to the car (arms, springs, bump stops, upright links).</summary>
        public int[] Mounts = new int[0];
        /// <summary>How close the wheel's mounts are to giving way altogether, 0 .. 1 (blows far beyond what a wheel takes, on a damaged suspension).</summary>
        public float MountStress;
        /// <summary>The blow the wheel is taking (decaying sum of jolts, m/s), and the biggest so far.</summary>
        public float Jolt, MaxJolt;
        /// <summary>How much of a new tyre's grip the wheel has (1 = new, about 0.3 on a bare rim).</summary>
        public float GripFactor = 1f;
        /// <summary>Hub velocity a substep ago, for the impacts the wheel takes from walls, kerbs and other cars.</summary>
        internal Vec3 LastHubVel;
        internal bool HubVelValid;
        internal double LastHubTime = -1;
        /// <summary>Deflated, shredded or gone: what the drivers, the HUD and the pit crew see.</summary>
        public bool Flat
        {
            get { return TyreGone || Pressure < 0.5f; }
            set { if (value) { Pressure = MathF.Min(Pressure, 0.2f); Health = MathF.Min(Health, 0.6f); } else RepairTyre(); }
        }
        /// <summary>A new tyre on a straight rim.</summary>
        public void RepairTyre() { TyreTemp = 40f; SurfaceTemp = 40f; Smoke = 0f; Sparks = 0f; BlowClock = 0f; ShredRun = 0f; MarkValid = false; MountStress = 0f; GripFactor = 1f; Health = 1f; Pressure = 1f; TyreGone = false; RimHealth = 1f; RimBroken = false; HubVelValid = false; }
        /// <summary>Body nodes the springs of this wheel are fixed to, and their distance from the hub as built.</summary>
        public int[] Tops;
        public float[] TopRest;
    }

    /// <summary>One part under the floor, for drawing it.</summary>
    public sealed class UnderPart
    {
        public string Name, Kind;
        public int[] Nodes;
        public float Radius;
    }

    /// <summary>A built car: the soft body plus what the game needs to know about it.</summary>
    public sealed class Vehicle
    {
        public VehicleSpec Spec;
        public SoftBody Body;
        public readonly List<WheelInfo> Wheels = new List<WheelInfo>();
        /// <summary>Per collision triangle: owning part and whether it is glass.</summary>
        public readonly List<int> TriPart = new List<int>();
        public readonly List<bool> TriGlass = new List<bool>();
        /// <summary>Reference nodes: floor centre front/rear of the cabin, floor left, roof centre.</summary>
        public int RefFront, RefRear, RefLeft, RefRoof;
        /// <summary>Lamp nodes: front-left, front-right, rear-left, rear-right.</summary>
        public int[] Lamps = new int[4];
        public int[] EngineNodes, RadiatorNodes;
        /// <summary>Bumper nodes, front then rear: lower row left-centre-right, then upper row.</summary>
        public int[][] Bumpers;
        /// <summary>Detailed body surface bound to the physics nodes.</summary>
        public VehicleVisual Visual;
        public VehicleController Controller;
        /// <summary>Opening doors, in the order front-left, front-right, rear-left, rear-right.</summary>
        public readonly List<DoorInfo> Doors = new List<DoorInfo>();
        /// <summary>
        /// What hangs under the floor: each part's name, how to draw it ("box": 8 corners, "pipe": a chain, "plate": 4
        /// corners), its radius for a pipe, and its nodes. All of them are ordinary soft-body parts.
        /// </summary>
        public readonly List<UnderPart> Under = new List<UnderPart>();
        /// <summary>The driveshaft's own beams (any one broken: no drive to the rear axle), and the parts of the driveline.</summary>
        public int[] ShaftBeams = new int[0];
        public int GearboxPart = -1, DiffPart = -1, ShaftPart = -1, TankPart = -1, ExhaustPart = -1;
        /// <summary>The door mirrors' own parts (left, right), -1 without one; their mounts (beams to the door or the pillar).</summary>
        public readonly int[] MirrorPart = { -1, -1 };
        public readonly List<int>[] MirrorMounts = { new List<int>(), new List<int>() };
        /// <summary>The beams that hold the hood to the body (its pins or hinges).</summary>
        public int[] HoodPins = new int[0];
        /// <summary>Everything that holds the hood in place: its pins and the links in its own plane (not the edge it merely rests on).</summary>
        public int[] HoodHolds = new int[0];
        /// <summary>Subframe pivots: front pair, then rear pair. Downforce acts on them.</summary>
        public int[] AxleNodes = new int[4];
        /// <summary>Node positions as built (car frame: x right, y up, z forward, standing on y = 0).</summary>
        public Vec3[] LocalRest;
        /// <summary>Goes up every time the car is reset or repaired, so the renderer can forget broken glass.</summary>
        public int Generation;
        /// <summary>Messages for the player (door results ...), drained by the game.</summary>
        public readonly List<string> Events = new List<string>();
        /// <summary>Mesh shared by every car built from the same spec and body kit.</summary>
        public string MeshKey;

        /// <summary>Moves the car into a world pose: its x/y/z axes become <paramref name="right"/>/<paramref name="up"/>/<paramref name="forward"/>.</summary>
        public void Place(Vec3 origin, Vec3 right, Vec3 up, Vec3 forward)
        {
            SoftBody b = Body;
            for (int i = 0; i < b.NodeCount; i++)
            {
                Vec3 l = LocalRest[i];
                Vec3 p = origin + right * l.X + up * l.Y + forward * l.Z;
                Vec3 q = b.Pos[i];
                b.Pos[i] = p;
                b.Pos0[i] = p;
                Vec3 v = b.Vel[i];
                b.Vel[i] = right * v.X + up * v.Y + forward * v.Z;
                b.Force[i] = Vec3.Zero;
                if (!q.IsFinite) b.Vel[i] = Vec3.Zero;
            }
        }

        /// <summary>As <see cref="Frame"/>, but up is the car's own roof direction even when it lies on its roof or side
        /// (Frame turns up to point skywards).</summary>
        public void TrueFrame(out Vec3 origin, out Vec3 forward, out Vec3 up, out Vec3 right)
        {
            SoftBody b = Body;
            origin = (b.Pos[RefFront] + b.Pos[RefRear]) * 0.5f;
            forward = (b.Pos[RefFront] - b.Pos[RefRear]).Normalized;
            Vec3 l = b.Pos[RefLeft] - b.Pos[RefRear];
            // which way the roof is, from the car as built (the left reference node and the roof on the same side)
            Vec3 l0 = LocalRest[RefLeft] - LocalRest[RefRear], f0 = (LocalRest[RefFront] - LocalRest[RefRear]).Normalized;
            float sign = Vec3.Cross(l0, f0).Y >= 0f ? 1f : -1f;
            up = Vec3.Cross(l, forward).Normalized * sign;
            right = Vec3.Cross(up, forward).Normalized;
        }

        /// <summary>Car frame from the floor of the cabin: position of the rear floor centre, forward, up, right.</summary>
        public void Frame(out Vec3 origin, out Vec3 forward, out Vec3 up, out Vec3 right)
        {
            SoftBody b = Body;
            origin = (b.Pos[RefFront] + b.Pos[RefRear]) * 0.5f;
            forward = (b.Pos[RefFront] - b.Pos[RefRear]).Normalized;
            Vec3 l = b.Pos[RefLeft] - b.Pos[RefRear];
            up = Vec3.Cross(l, forward).Normalized;
            if (up.Y < 0f) up = -up;
            right = Vec3.Cross(up, forward).Normalized;
        }

        /// <summary>
        /// Puts a brand-new car in the given pose: every beam straight again, nothing broken, engine healthy,
        /// doors shut. Used for repairs in the pits and for traffic that has to be cleared away.
        /// </summary>
        public void Reset(Vec3 origin, Vec3 right, Vec3 up, Vec3 forward)
        {
            SoftBody b = Body;
            for (int i = 0; i < b.NodeCount; i++) b.Vel[i] = Vec3.Zero;
            Place(origin, right, up, forward);
            for (int i = 0; i < b.BeamCount; i++)
            {
                ref Beam bm = ref b.Beams[i];
                bm.Rest = bm.Rest0; bm.PlasticStrain = 0f; bm.PlasticDelta = 0f; bm.PlasticWork = 0f; bm.Broken = false; bm.Inactive = false;
            }
            b.BrokenBeamCount = 0;
            foreach (PartInfo p in b.Parts) { p.InternalBroken = 0; p.AttachmentBroken = 0; p.PlasticWork = 0; }
            foreach (WheelInfo w in Wheels) { w.RepairTyre(); w.Spin = 0f; w.Load = 0f; }
            foreach (DoorInfo d in Doors)
            {
                d.WantOpen = false; d.Latched = true; d.Pushing = false; d.Detached = false; d.Angle = 0f; d.Rate = 0f; d.Ref = 0f; d.Severity = 0f;
                d.HingeDamaged = false; d.LatchBroken = false;
            }
            Controller.Repair();
            b.RefreshTriangles(true);                    // the skin is whole again: every collision triangle back
            Generation++;
        }

        /// <summary>Wheel hubs: their springs and arms flex and settle in normal use and say nothing about the body.</summary>
        public bool IsSuspensionNode(int node)
        {
            foreach (WheelInfo w in Wheels) if (node == w.Inner || node == w.Outer || node == w.Upright) return true;
            return false;
        }
    }

    /// <summary>
    /// Builds the five cars. Each has its own stations, proportions, masses, engine and suspension
    /// data; the shell is lofted over the stations, braced with beams and split into parts that
    /// are held together by breakable attachments.
    /// </summary>
    public static class VehicleFactory
    {
        public static readonly VehicleSpec[] Specs = { Pickup(), Sedan(), Hatchback(), Wagon(), Coupe(), Boomer(), Police(), JdmSedan(), JdmCoupe(), JdmWagon(), Brick(), TowTruck(), StockClassic(), StockFastback(), Stock1998(), Stock2008(), StockModern() };

        /// <summary>Vehicles built so far, so scenarios that only know soft bodies can be matched back to cars.</summary>
        public static readonly Dictionary<SoftBody, Vehicle> Registry = new Dictionary<SoftBody, Vehicle>();

        public static VehicleSpec Find(string id)
        {
            foreach (VehicleSpec s in Specs) if (s.Id == id) return s;
            return Specs[0];
        }

        static VehicleSpec Pickup()
        {
            return new VehicleSpec
            {
                Id = "pickup", EngineLayout = "v8c", EngineHalfW = 0.33f, EngineHalfL = 0.36f, EngineHeight = 0.5f, TyreWidth = 0.23f, TyreMass = 12f, Title = "Old Pickup", Description = "Body-on-frame build, carburetted V8, rear-wheel drive, separate cargo bed.",
                Mass = 1750f, Width = 1.92f, FloorY = 0.45f, BeltY = 1.15f, WheelRadius = 0.38f, Track = 1.62f, FrontAxleZ = 1.55f, RearAxleZ = -1.5f,
                Stations = new[]
                {
                    new Station(-2.5f, StationKind.Bed, 1.02f), new Station(-1.9f, StationKind.Bed, 1.02f), new Station(-1.25f, StationKind.Bed, 1.02f),
                    new Station(-0.6f, StationKind.Bed, 1.02f),
                    new Station(-0.45f, StationKind.Cabin, 1.8f, 0.05f), new Station(0.15f, StationKind.Cabin, 1.8f, 0f), new Station(0.8f, StationKind.Cabin, 1.8f, -0.3f),
                    new Station(1.25f, StationKind.Bay, 1.24f), new Station(1.8f, StationKind.Bay, 1.2f), new Station(2.35f, StationKind.Bay, 1.12f),
                },
                Grip = 0.74f, RearDrive = true, Carburettor = true, PeakTorque = 380f, PeakRpm = 2400f, Redline = 4400f, FinalDrive = 3.7f, EngineMass = 260f,
                Gears = new[] { 2.9f, 1.7f, 1f }, SpringRate = 52000f, Damping = 4200f, ZoneYield = 2.8e4f, CellYield = 1.2e5f,
                Color = new[] { 0.36f, 0.47f, 0.42f },
                Doors = new[] { new DoorSpec(-0.38f, 0.74f) }, CdA = 0.95f, RimStyle = "steel", RimColor = new[] { 0.85f, 0.85f, 0.82f },
            };
        }

        static VehicleSpec Sedan()
        {
            return new VehicleSpec
            {
                Id = "sedan", EngineLayout = "i4", EngineHalfW = 0.32f, EngineHalfL = 0.22f, EngineHeight = 0.44f, Title = "Sedan", Description = "Three-box body, fuel-injected engine, front-wheel drive.",
                Mass = 1400f, Width = 1.8f, FloorY = 0.28f, BeltY = 0.95f, WheelRadius = 0.32f, Track = 1.54f, FrontAxleZ = 1.45f, RearAxleZ = -1.3f,
                Stations = new[]
                {
                    new Station(-2.3f, StationKind.Deck, 0.98f), new Station(-1.75f, StationKind.Deck, 1.02f),
                    new Station(-1.2f, StationKind.Cabin, 1.42f, 0.5f), new Station(-0.55f, StationKind.Cabin, 1.44f, 0.1f), new Station(0.1f, StationKind.Cabin, 1.44f, 0f),
                    new Station(0.75f, StationKind.Cabin, 1.42f, -0.55f),
                    new Station(1.25f, StationKind.Bay, 1.0f), new Station(1.8f, StationKind.Bay, 0.95f), new Station(2.3f, StationKind.Bay, 0.84f),
                },
                PeakTorque = 240f, PeakRpm = 4000f, Redline = 6500f, FinalDrive = 3.9f, EngineMass = 150f,
                Gears = new[] { 3.5f, 2.0f, 1.35f, 1f, 0.8f }, SpringRate = 34000f, Damping = 3000f, ZoneYield = 2.6e4f, CellYield = 1.2e5f,
                Color = new[] { 0.5f, 0.09f, 0.12f },
                Doors = new[] { new DoorSpec(-0.5f, 0.71f), new DoorSpec(-1.13f, -0.56f) }, CdA = 0.68f,
            };
        }

        static VehicleSpec Hatchback()
        {
            return new VehicleSpec
            {
                Id = "hatchback", EngineLayout = "i3", Title = "Hatchback", Description = "Short, light two-box body, front-wheel drive.",
                Mass = 1150f, Width = 1.72f, FloorY = 0.27f, BeltY = 0.96f, WheelRadius = 0.3f, Track = 1.48f, FrontAxleZ = 1.25f, RearAxleZ = -1.25f,
                Stations = new[]
                {
                    new Station(-1.95f, StationKind.Cabin, 1.44f, 0.35f), new Station(-1.3f, StationKind.Cabin, 1.47f, 0.05f), new Station(-0.6f, StationKind.Cabin, 1.47f, 0f),
                    new Station(0.1f, StationKind.Cabin, 1.46f, 0f), new Station(0.7f, StationKind.Cabin, 1.44f, -0.5f),
                    new Station(1.1f, StationKind.Bay, 1.0f), new Station(1.55f, StationKind.Bay, 0.95f), new Station(1.95f, StationKind.Bay, 0.85f),
                },
                PeakTorque = 165f, PeakRpm = 4200f, Redline = 6600f, FinalDrive = 4.1f, EngineMass = 115f,
                Gears = new[] { 3.6f, 2.05f, 1.4f, 1.03f, 0.82f }, SpringRate = 29000f, Damping = 2600f, ZoneYield = 1.3e4f, CellYield = 1.0e5f,
                Color = new[] { 0.08f, 0.5f, 0.55f },
                Doors = new[] { new DoorSpec(-0.48f, 0.67f), new DoorSpec(-1.12f, -0.54f) }, CdA = 0.66f,
            };
        }

        static VehicleSpec Wagon()
        {
            return new VehicleSpec
            {
                Id = "wagon", EngineLayout = "i5", EngineHalfW = 0.37f, EngineHalfL = 0.22f, EngineHeight = 0.44f, Automatic = true, Title = "Station Wagon", Description = "Long roof down to the tailgate, big cargo area.",
                Mass = 1550f, Width = 1.82f, FloorY = 0.29f, BeltY = 0.97f, WheelRadius = 0.32f, Track = 1.55f, FrontAxleZ = 1.5f, RearAxleZ = -1.35f,
                Stations = new[]
                {
                    new Station(-2.4f, StationKind.Cabin, 1.44f, 0.2f), new Station(-1.8f, StationKind.Cabin, 1.48f, 0f), new Station(-1.15f, StationKind.Cabin, 1.49f, 0f),
                    new Station(-0.5f, StationKind.Cabin, 1.49f, 0f), new Station(0.15f, StationKind.Cabin, 1.48f, 0f), new Station(0.8f, StationKind.Cabin, 1.46f, -0.55f),
                    new Station(1.3f, StationKind.Bay, 1.01f), new Station(1.85f, StationKind.Bay, 0.96f), new Station(2.4f, StationKind.Bay, 0.85f),
                },
                PeakTorque = 280f, PeakRpm = 3600f, Redline = 6200f, FinalDrive = 3.7f, EngineMass = 165f,
                Gears = new[] { 3.5f, 2.0f, 1.35f, 1f, 0.8f }, SpringRate = 38000f, Damping = 3300f, ZoneYield = 2.8e4f, CellYield = 1.2e5f,
                Color = new[] { 0.16f, 0.27f, 0.45f },
                Doors = new[] { new DoorSpec(-0.45f, 0.76f), new DoorSpec(-1.17f, -0.51f) }, CdA = 0.72f,
            };
        }

        /// <summary>
        /// The "Hayate GT-S": a late-1990s Japanese four-door sports saloon. Long bonnet over a turbocharged straight six set well
        /// back, rear-wheel drive through a five-speed manual, a low roof and a proper rear compartment behind long rear doors.
        /// </summary>
        static VehicleSpec JdmSedan()
        {
            return new VehicleSpec
            {
                Id = "jdm_sedan", RearGrip = 1.1f, Title = "Hayate GT-S", Description = "90s Japanese sports saloon: 2.5 l turbo straight six, rear-wheel drive, five-speed manual, four doors and a real back seat.",
                Mass = 1470f, Width = 1.75f, FloorY = 0.25f, BeltY = 0.9f, WheelRadius = 0.32f, Track = 1.5f, FrontAxleZ = 1.47f, RearAxleZ = -1.32f, TyreWidth = 0.225f,
                Stations = new[]
                {
                    new Station(-2.38f, StationKind.Deck, 0.94f), new Station(-1.88f, StationKind.Deck, 0.98f),
                    new Station(-1.36f, StationKind.Cabin, 1.32f, 0.48f), new Station(-0.66f, StationKind.Cabin, 1.37f, 0.1f), new Station(0.06f, StationKind.Cabin, 1.37f, 0f),
                    new Station(0.72f, StationKind.Cabin, 1.35f, -0.52f),
                    new Station(1.2f, StationKind.Bay, 0.95f), new Station(1.78f, StationKind.Bay, 0.9f), new Station(2.36f, StationKind.Bay, 0.78f),
                },
                RearDrive = true, PeakTorque = 290f, TurboBoost = 0.6f, PeakRpm = 4000f, Redline = 7000f, FinalDrive = 3.7f, EngineMass = 215f,
                EngineLayout = "i6t", EngineHalfW = 0.24f, EngineHalfL = 0.45f, EngineHeight = 0.52f,
                Gears = new[] { 3.25f, 1.96f, 1.31f, 1.0f, 0.75f }, SpringRate = 38000f, Damping = 3300f, ZoneYield = 2.7e4f, CellYield = 1.2e5f, AntiRoll = 9000f,
                Color = new[] { 0.62f, 0.64f, 0.67f },
                Doors = new[] { new DoorSpec(-0.48f, 0.7f), new DoorSpec(-1.2f, -0.54f) }, CdA = 0.64f, RimStyle = "mesh", RimColor = new[] { 0.78f, 0.79f, 0.8f },
                Kit = new BodyKit { Spoiler = "lip", RimShare = 0.66f },
            };
        }

        /// <summary>
        /// The Nordvik 24T, the "Flying Brick": an early-80s Swedish-style rear-drive saloon with a 2.1 l turbo four. All
        /// right angles - an upright screen and rear window, a long flat bonnet, a square nose with big rectangular
        /// headlamps, five-mile-an-hour bumpers - and a passenger cell built like a vault. Styled after the type, without
        /// any real maker's name or badge.
        /// </summary>
        static VehicleSpec Brick()
        {
            return new VehicleSpec
            {
                Id = "brick", Title = "Nordvik 24T \"Flying Brick\"", Description = "Early-80s Swedish-style turbo saloon: 2.1 l turbo four, rear-wheel drive, four-speed manual with overdrive. Square, solid, quicker than it looks.",
                Mass = 1310f, Width = 1.71f, FloorY = 0.27f, BeltY = 0.92f, WheelRadius = 0.31f, Track = 1.46f, FrontAxleZ = 1.42f, RearAxleZ = -1.22f, TyreWidth = 0.195f,
                Stations = new[]
                {
                    new Station(-2.2f, StationKind.Deck, 0.97f), new Station(-1.78f, StationKind.Deck, 0.99f),
                    new Station(-1.38f, StationKind.Cabin, 1.41f, 0.3f), new Station(-0.7f, StationKind.Cabin, 1.44f, 0.04f), new Station(0.02f, StationKind.Cabin, 1.44f, 0f),
                    new Station(0.7f, StationKind.Cabin, 1.42f, -0.34f),
                    new Station(1.12f, StationKind.Bay, 1.0f), new Station(1.7f, StationKind.Bay, 0.99f), new Station(2.25f, StationKind.Bay, 0.95f),
                },
                RearDrive = true, RearGrip = 1.15f, Grip = 0.98f, PeakTorque = 240f, TurboBoost = 0.65f, PeakRpm = 3750f, Redline = 6000f, FinalDrive = 3.54f, EngineMass = 170f,
                EngineLayout = "i4t", EngineHalfW = 0.26f, EngineHalfL = 0.34f, EngineHeight = 0.5f,
                Gears = new[] { 3.71f, 2.16f, 1.37f, 1.0f, 0.79f }, SpringRate = 33000f, Damping = 3000f, ZoneYield = 2.5e4f, CellYield = 1.2e5f, AntiRoll = 6500f,
                Color = new[] { 0.42f, 0.05f, 0.06f },
                Doors = new[] { new DoorSpec(-0.5f, 0.66f), new DoorSpec(-1.25f, -0.56f) }, CdA = 0.78f, RimStyle = "five", RimColor = new[] { 0.72f, 0.73f, 0.74f },
                Kit = new BodyKit { Spoiler = "lip", RimShare = 0.62f },
            };
        }

        /// <summary>The "Kitsune RZ": a light front-engined, rear-drive Japanese coupe with a turbo four - the drifting favourite.</summary>
        static VehicleSpec JdmCoupe()
        {
            return new VehicleSpec
            {
                Id = "jdm_coupe", RearGrip = 1.12f, Title = "Kitsune RZ", Description = "Light Japanese sports coupe: 2.0 l turbo four, rear-wheel drive, five-speed manual. Balanced and eager to slide.",
                Mass = 1240f, Width = 1.72f, FloorY = 0.23f, BeltY = 0.8f, WheelRadius = 0.31f, Track = 1.48f, FrontAxleZ = 1.32f, RearAxleZ = -1.22f, TyreWidth = 0.215f,
                Stations = new[]
                {
                    new Station(-2.18f, StationKind.Deck, 0.9f), new Station(-1.78f, StationKind.Deck, 0.94f),
                    // the cabin: rear glass from the deck up to the roof, a roof about 0.75 m long, a raked windscreen
                    new Station(-1.42f, StationKind.Cabin, 1.19f, 0.56f), new Station(-0.86f, StationKind.Cabin, 1.25f, 0.14f), new Station(-0.3f, StationKind.Cabin, 1.26f, 0f),
                    new Station(0.36f, StationKind.Cabin, 1.24f, -0.5f),
                    new Station(0.86f, StationKind.Bay, 0.87f), new Station(1.32f, StationKind.Bay, 0.84f), new Station(1.8f, StationKind.Bay, 0.78f), new Station(2.24f, StationKind.Bay, 0.66f),
                },
                RearDrive = true, PeakTorque = 215f, TurboBoost = 0.75f, PeakRpm = 4200f, Redline = 7300f, FinalDrive = 4.1f, EngineMass = 150f,
                EngineLayout = "i4t", EngineHalfW = 0.27f, EngineHalfL = 0.32f, EngineHeight = 0.46f,
                Gears = new[] { 3.32f, 1.9f, 1.31f, 1.0f, 0.76f }, SpringRate = 40000f, Damping = 3400f, ZoneYield = 2.2e4f, CellYield = 1.1e5f, AntiRoll = 8000f,
                Color = new[] { 0.92f, 0.92f, 0.9f },
                Doors = new[] { new DoorSpec(-0.9f, 0.3f) }, CdA = 0.6f, RimStyle = "five", RimColor = new[] { 0.18f, 0.18f, 0.19f },
                Kit = new BodyKit { Spoiler = "ducktail", RimShare = 0.68f },
            };
        }

        /// <summary>The "Tanuki Touring GT": a Japanese estate with a turbo flat four sitting low in the bay and permanent all-wheel drive.</summary>
        static VehicleSpec JdmWagon()
        {
            return new VehicleSpec
            {
                Id = "jdm_wagon", Title = "Tanuki Touring GT", Description = "Japanese sports estate: 2.0 l turbo flat four, all-wheel drive, five-speed manual, a bonnet scoop for the intercooler.",
                Mass = 1430f, Width = 1.7f, FloorY = 0.28f, BeltY = 0.94f, WheelRadius = 0.32f, Track = 1.47f, FrontAxleZ = 1.42f, RearAxleZ = -1.24f, TyreWidth = 0.215f,
                Stations = new[]
                {
                    new Station(-2.3f, StationKind.Cabin, 1.4f, 0.22f), new Station(-1.68f, StationKind.Cabin, 1.45f, 0.04f), new Station(-1.02f, StationKind.Cabin, 1.46f, 0f),
                    new Station(-0.36f, StationKind.Cabin, 1.46f, 0f), new Station(0.28f, StationKind.Cabin, 1.45f, 0f), new Station(0.78f, StationKind.Cabin, 1.42f, -0.52f),
                    new Station(1.24f, StationKind.Bay, 0.97f), new Station(1.8f, StationKind.Bay, 0.93f), new Station(2.32f, StationKind.Bay, 0.82f),
                },
                AllWheelDrive = true, FrontTorqueShare = 0.42f, PeakTorque = 240f, TurboBoost = 0.6f, PeakRpm = 3600f, Redline = 6900f, FinalDrive = 4.1f, EngineMass = 160f,
                EngineLayout = "b4t", EngineHalfW = 0.36f, EngineHalfL = 0.28f, EngineHeight = 0.36f,
                Gears = new[] { 3.45f, 1.95f, 1.37f, 0.97f, 0.74f }, SpringRate = 36000f, Damping = 3200f, ZoneYield = 1.9e4f, CellYield = 1.2e5f,
                Color = new[] { 0.08f, 0.2f, 0.5f },
                Doors = new[] { new DoorSpec(-0.42f, 0.7f), new DoorSpec(-1.12f, -0.48f) }, CdA = 0.7f, RimStyle = "stock", RimColor = new[] { 0.82f, 0.68f, 0.2f },
                Kit = new BodyKit { HoodScoop = true, RoofRack = true, RimShare = 0.66f },
            };
        }

        static VehicleSpec Coupe()
        {
            return new VehicleSpec
            {
                Id = "coupe", RearGrip = 1.12f, EngineLayout = "v8", EngineHalfW = 0.31f, EngineHalfL = 0.34f, EngineHeight = 0.46f, Title = "Coupe", Description = "Low two-door body, long hood, powerful engine, rear-wheel drive.",
                Mass = 1380f, Width = 1.86f, FloorY = 0.27f, BeltY = 0.86f, WheelRadius = 0.33f, Track = 1.58f, FrontAxleZ = 1.5f, RearAxleZ = -1.45f,
                Stations = new[]
                {
                    new Station(-2.2f, StationKind.Deck, 0.9f), new Station(-1.7f, StationKind.Deck, 0.95f),
                    // the cabin: fastback rear glass, a roof about 0.75 m long, a raked windscreen ahead of a long bonnet
                    new Station(-1.42f, StationKind.Cabin, 1.22f, 0.56f), new Station(-0.88f, StationKind.Cabin, 1.28f, 0.14f), new Station(-0.32f, StationKind.Cabin, 1.29f, 0f),
                    new Station(0.34f, StationKind.Cabin, 1.27f, -0.5f),
                    new Station(0.84f, StationKind.Bay, 0.92f), new Station(1.32f, StationKind.Bay, 0.9f), new Station(1.8f, StationKind.Bay, 0.84f), new Station(2.25f, StationKind.Bay, 0.72f),
                },
                RearDrive = true, PeakTorque = 420f, PeakRpm = 4600f, Redline = 7000f, FinalDrive = 3.5f, EngineMass = 190f,
                Gears = new[] { 2.8f, 1.9f, 1.4f, 1.05f, 0.82f }, SpringRate = 42000f, Damping = 3600f, ZoneYield = 3.3e4f, CellYield = 1.3e5f,
                Color = new[] { 0.85f, 0.62f, 0.1f },
                Doors = new[] { new DoorSpec(-0.88f, 0.3f) }, CdA = 0.62f, RimStyle = "five",
            };
        }

        /// <summary>
        /// The black "boomer": a big 1990s Bavarian-style executive saloon - long bonnet, short boot, four doors,
        /// a V8 driving the rear wheels. Styled after the type, without any real maker's name or badge.
        /// </summary>
        static VehicleSpec Boomer()
        {
            return new VehicleSpec
            {
                Id = "boomer", RearGrip = 1.15f, EngineLayout = "v8q", EngineHalfW = 0.32f, EngineHalfL = 0.38f, EngineHeight = 0.48f, Automatic = true, TyreWidth = 0.24f, Title = "Boomer", Description = "A black 90s executive sedan: long hood, 4.4 l V8, rear-wheel drive, five gears.",
                Mass = 1780f, Width = 1.86f, FloorY = 0.27f, BeltY = 0.93f, WheelRadius = 0.33f, Track = 1.56f, FrontAxleZ = 1.9f, RearAxleZ = -1.12f,
                Stations = new[]
                {
                    new Station(-2.15f, StationKind.Deck, 0.97f), new Station(-1.65f, StationKind.Deck, 1.0f),
                    new Station(-1.15f, StationKind.Cabin, 1.39f, 0.45f), new Station(-0.45f, StationKind.Cabin, 1.43f, 0.05f), new Station(0.25f, StationKind.Cabin, 1.43f, 0f),
                    new Station(0.9f, StationKind.Cabin, 1.4f, -0.55f),
                    new Station(1.4f, StationKind.Bay, 0.99f), new Station(2f, StationKind.Bay, 0.96f), new Station(2.6f, StationKind.Bay, 0.9f), new Station(2.9f, StationKind.Bay, 0.82f),
                },
                Grip = 1.08f, RearDrive = true, PeakTorque = 440f, PeakRpm = 3900f, Redline = 6500f, FinalDrive = 2.93f, EngineMass = 215f,
                Gears = new[] { 3.57f, 2.2f, 1.51f, 1f, 0.8f }, SpringRate = 36000f, Damping = 3300f, ZoneYield = 2.9e4f, CellYield = 1.3e5f,
                Color = new[] { 0.025f, 0.025f, 0.03f }, CdA = 0.66f, RimStyle = "mesh", RimColor = new[] { 0.78f, 0.79f, 0.8f },
                Doors = new[] { new DoorSpec(-0.36f, 0.86f), new DoorSpec(-1.02f, -0.41f) },
            };
        }

        /// <summary>
        /// A patrol car: the big rear-drive V8 saloon with a police package - stiffer springs and dampers, more brakes, a steel
        /// push bar on the nose, a red and blue light bar on the roof, and the force's black and white paint (the lettering is
        /// painted by the renderer). Patrols the town with the traffic and comes after anyone driving far too fast.
        /// </summary>
        static VehicleSpec Police()
        {
            VehicleSpec s = Boomer();
            s.Id = "police"; s.Title = "Police Interceptor";
            s.Description = "A patrol car: 4.4 l V8 saloon with a police package - stiffer suspension, bigger brakes, a push bar, a light bar and a siren.";
            s.Color = new[] { 0.02f, 0.022f, 0.026f };
            s.Livery = "police";
            s.Kit.FrontBumper = "heavy"; s.Kit.PoliceBar = true;
            s.SpringRate = 41000f; s.Damping = 3700f; s.BrakeTorque = 3000f; s.PeakTorque = 470f; s.AntiRoll = 9000f;
            s.RimStyle = "steel"; s.RimColor = new[] { 0.16f, 0.16f, 0.17f };
            return s;
        }

        /// <summary>
        /// A track wrecker: a heavy cab-and-chassis truck with a diesel, a flat deck, a lifting boom with a hook and a
        /// wheel-lift at the back, and a light bar on the roof. On the speedways it fetches wrecked cars.
        /// </summary>
        static VehicleSpec TowTruck()
        {
            return new VehicleSpec
            {
                Id = "tow_truck", EngineLayout = "d6", EngineHalfW = 0.26f, EngineHalfL = 0.34f, EngineHeight = 0.54f, TyreWidth = 0.26f, TyreMass = 20f, RimRadius = 0.25f, Title = "Tow Truck", Description = "A heavy wrecker: diesel, ladder frame, boom with a hook and a wheel lift. At races it carries wrecked cars to the pits.",
                Mass = 3200f, Width = 2.1f, FloorY = 0.55f, BeltY = 1.32f, WheelRadius = 0.45f, Track = 1.8f, FrontAxleZ = 1.85f, RearAxleZ = -1.85f,
                Stations = new[]
                {
                    new Station(-3.3f, StationKind.Bed, 1.22f), new Station(-2.6f, StationKind.Bed, 1.22f), new Station(-1.9f, StationKind.Bed, 1.22f),
                    new Station(-1.2f, StationKind.Bed, 1.22f), new Station(-0.7f, StationKind.Bed, 1.22f),
                    new Station(-0.55f, StationKind.Cabin, 2.12f, 0.05f), new Station(0.2f, StationKind.Cabin, 2.12f, 0f), new Station(0.95f, StationKind.Cabin, 2.12f, -0.3f),
                    new Station(1.45f, StationKind.Bay, 1.5f), new Station(2.05f, StationKind.Bay, 1.46f), new Station(2.6f, StationKind.Bay, 1.36f),
                },
                Grip = 0.85f, RearDrive = true, PeakTorque = 900f, PeakRpm = 1800f, Redline = 3300f, FinalDrive = 4.1f, EngineMass = 420f,
                Gears = new[] { 5.5f, 3.2f, 2.0f, 1.4f, 1.0f }, SpringRate = 95000f, Damping = 7500f, ZoneYield = 4.8e4f, CellYield = 3.2e5f,
                Color = new[] { 0.95f, 0.55f, 0.08f }, CdA = 1.6f, BrakeTorque = 6500f, AntiRoll = 60000f,
                Doors = new[] { new DoorSpec(-0.45f, 0.92f) }, RimStyle = "steel", RimColor = new[] { 0.82f, 0.82f, 0.8f },
                Kit = new BodyKit { TowRig = true, RimShare = 0.6f },
            };
        }

        // ---- NASCAR-style stock cars: fictional models, no licensed names ----

        /// <summary>Long-hood 1970-style stock car: tall roof, carburettor V8, four-speed.</summary>
        static VehicleSpec StockClassic()
        {
            return new VehicleSpec
            {
                Id = "stock_classic", EngineLayout = "v8r", EngineHalfW = 0.3f, EngineHalfL = 0.33f, EngineHeight = 0.42f, Title = "NASCAR 1970", Description = "A 1970 stock car: long hood, tall roof, carburetted V8, six gears, a low spoiler on the deck lid.",
                Mass = 1650f, Width = 1.95f, FloorY = 0.24f, BeltY = 0.86f, WheelRadius = 0.36f, Track = 1.6f, FrontAxleZ = 1.55f, RearAxleZ = -1.45f,
                Stations = new[]
                {
                    new Station(-2.55f, StationKind.Deck, 0.92f), new Station(-2.0f, StationKind.Deck, 0.95f),
                    new Station(-1.45f, StationKind.Cabin, 1.22f, 0.55f), new Station(-0.75f, StationKind.Cabin, 1.3f, 0.05f), new Station(-0.05f, StationKind.Cabin, 1.3f, 0f),
                    new Station(0.6f, StationKind.Cabin, 1.26f, -0.55f),
                    new Station(1.1f, StationKind.Bay, 0.95f), new Station(1.7f, StationKind.Bay, 0.92f), new Station(2.3f, StationKind.Bay, 0.86f), new Station(2.75f, StationKind.Bay, 0.78f),
                },
                Grip = 1.1f, AntiRoll = 70000f, RearDrive = true, Carburettor = true, PeakTorque = 640f, PeakRpm = 5800f, Redline = 7600f, FinalDrive = 3.5f, EngineMass = 260f,
                Gears = new[] { 2.3f, 1.95f, 1.65f, 1.4f, 1.18f, 1f }, SpringRate = 42000f, Damping = 4600f, ZoneYield = 3.0e4f, CellYield = 1.5e5f,
                Color = new[] { 0.75f, 0.1f, 0.1f }, CdA = 0.92f, LiftFront = 0.1f, LiftRear = 0.65f, BrakeTorque = 3000f,
                Racing = true, TyreWidth = 0.27f, RimRadius = 0.19f, TyreMass = 10.5f, Number = 43, Livery = "team", RimStyle = "steel", RimColor = new[] { 0.9f, 0.9f, 0.88f },
                Kit = new BodyKit { Spoiler = "nascar", SpoilerHeight = 0.15f, RimShare = 0.66f },
            };
        }

        /// <summary>1980s aero stock car: sloped fastback roof, sharper nose.</summary>
        static VehicleSpec StockFastback()
        {
            return new VehicleSpec
            {
                Id = "stock_fastback", EngineLayout = "v8r", EngineHalfW = 0.3f, EngineHalfL = 0.33f, EngineHeight = 0.42f, Title = "NASCAR 1988", Description = "An aero stock car of the late 80s: sloping fastback roof, sharp nose, carburetted V8.",
                Mass = 1590f, Width = 1.94f, FloorY = 0.22f, BeltY = 0.84f, WheelRadius = 0.35f, Track = 1.62f, FrontAxleZ = 1.5f, RearAxleZ = -1.42f,
                Stations = new[]
                {
                    new Station(-2.45f, StationKind.Deck, 0.95f), new Station(-2.05f, StationKind.Deck, 0.99f),
                    new Station(-1.6f, StationKind.Cabin, 1.12f, 0.75f), new Station(-0.85f, StationKind.Cabin, 1.27f, 0.1f), new Station(-0.1f, StationKind.Cabin, 1.28f, 0f),
                    new Station(0.5f, StationKind.Cabin, 1.24f, -0.6f),
                    new Station(1.0f, StationKind.Bay, 0.93f), new Station(1.6f, StationKind.Bay, 0.88f), new Station(2.2f, StationKind.Bay, 0.8f), new Station(2.6f, StationKind.Bay, 0.7f),
                },
                Grip = 1.14f, AntiRoll = 75000f, RearDrive = true, Carburettor = true, PeakTorque = 660f, PeakRpm = 6000f, Redline = 8200f, FinalDrive = 3.45f, EngineMass = 240f,
                Gears = new[] { 2.5f, 2.11f, 1.79f, 1.51f, 1.28f, 1.08f }, SpringRate = 42000f, Damping = 4600f, ZoneYield = 3.0e4f, CellYield = 1.5e5f,
                Color = new[] { 0.1f, 0.2f, 0.6f }, CdA = 0.86f, LiftFront = 0.25f, LiftRear = 0.65f, BrakeTorque = 3100f,
                Racing = true, TyreWidth = 0.28f, RimRadius = 0.19f, TyreMass = 10.5f, Number = 28, Livery = "team", RimStyle = "racing", RimColor = new[] { 0.15f, 0.15f, 0.16f },
                Kit = new BodyKit { Spoiler = "nascar", SpoilerHeight = 0.15f, RimShare = 0.68f },
            };
        }

        /// <summary>Late-1990s stock car: smooth rounded body, short sloping bonnet, small blade spoiler.</summary>
        static VehicleSpec Stock1998()
        {
            return new VehicleSpec
            {
                Id = "stock_1998", EngineLayout = "v8r", EngineHalfW = 0.3f, EngineHalfL = 0.33f, EngineHeight = 0.42f, Title = "NASCAR 1998", Description = "A fourth-generation stock car: smooth rounded body, short sloping hood, carburetted V8, six gears.",
                Mass = 1560f, Width = 1.93f, FloorY = 0.22f, BeltY = 0.82f, WheelRadius = 0.35f, Track = 1.6f, FrontAxleZ = 1.48f, RearAxleZ = -1.4f,
                Stations = new[]
                {
                    new Station(-2.4f, StationKind.Deck, 0.95f), new Station(-1.95f, StationKind.Deck, 0.98f),
                    new Station(-1.5f, StationKind.Cabin, 1.15f, 0.6f), new Station(-0.8f, StationKind.Cabin, 1.26f, 0.08f), new Station(-0.1f, StationKind.Cabin, 1.27f, 0f),
                    new Station(0.5f, StationKind.Cabin, 1.22f, -0.62f),
                    new Station(1.0f, StationKind.Bay, 0.92f), new Station(1.55f, StationKind.Bay, 0.86f), new Station(2.1f, StationKind.Bay, 0.78f), new Station(2.55f, StationKind.Bay, 0.66f),
                },
                Grip = 1.14f, AntiRoll = 75000f, RearDrive = true, Carburettor = true, PeakTorque = 680f, PeakRpm = 6400f, Redline = 9000f, FinalDrive = 3.6f, EngineMass = 230f,
                Gears = new[] { 2.48f, 2.07f, 1.72f, 1.44f, 1.2f, 1f }, SpringRate = 42000f, Damping = 4600f, ZoneYield = 3.1e4f, CellYield = 1.55e5f,
                Color = new[] { 0.1f, 0.45f, 0.2f }, CdA = 0.86f, LiftFront = 0.3f, LiftRear = 0.6f, BrakeTorque = 3150f,
                Racing = true, TyreWidth = 0.29f, RimRadius = 0.19f, TyreMass = 10.5f, Number = 24, Livery = "team", RimStyle = "racing", RimColor = new[] { 0.85f, 0.85f, 0.86f },
                Kit = new BodyKit { Spoiler = "nascar", SpoilerHeight = 0.12f, RimShare = 0.68f },
            };
        }

        /// <summary>2008-era stock car: taller and boxier, a front splitter and a rear wing on stanchions instead of a spoiler.</summary>
        static VehicleSpec Stock2008()
        {
            return new VehicleSpec
            {
                Id = "stock_2008", EngineLayout = "v8r", EngineHalfW = 0.3f, EngineHalfL = 0.33f, EngineHeight = 0.42f, Title = "NASCAR 2008", Description = "Fifth generation: tall boxy body, upright windscreen, a front splitter and a rear wing on struts.",
                Mass = 1600f, Width = 2.0f, FloorY = 0.22f, BeltY = 0.88f, WheelRadius = 0.35f, Track = 1.72f, FrontAxleZ = 1.45f, RearAxleZ = -1.42f,
                Stations = new[]
                {
                    new Station(-2.35f, StationKind.Deck, 1.02f), new Station(-1.9f, StationKind.Deck, 1.04f),
                    new Station(-1.45f, StationKind.Cabin, 1.25f, 0.5f), new Station(-0.75f, StationKind.Cabin, 1.33f, 0.05f), new Station(-0.05f, StationKind.Cabin, 1.33f, 0f),
                    new Station(0.5f, StationKind.Cabin, 1.3f, -0.5f),
                    new Station(1.0f, StationKind.Bay, 1.0f), new Station(1.55f, StationKind.Bay, 0.97f), new Station(2.1f, StationKind.Bay, 0.9f), new Station(2.5f, StationKind.Bay, 0.8f),
                },
                Grip = 1.15f, AntiRoll = 80000f, RearDrive = true, PeakTorque = 700f, PeakRpm = 6500f, Redline = 9200f, FinalDrive = 3.55f, EngineMass = 225f,
                Gears = new[] { 2.5f, 2.08f, 1.73f, 1.44f, 1.2f, 1f }, SpringRate = 43000f, Damping = 4700f, ZoneYield = 3.2e4f, CellYield = 1.6e5f,
                Color = new[] { 0.92f, 0.92f, 0.94f }, CdA = 0.95f, LiftFront = 0.5f, LiftRear = 0.7f, BrakeTorque = 3250f,
                Racing = true, TyreWidth = 0.30f, RimRadius = 0.19f, TyreMass = 10.5f, Number = 48, Livery = "team", RimStyle = "racing", RimColor = new[] { 0.15f, 0.15f, 0.16f },
                Kit = new BodyKit { Spoiler = "cot_wing", SpoilerHeight = 0.15f, RimShare = 0.7f, Splitter = true },
            };
        }

        /// <summary>Modern cup car: low, wide and symmetric, five-speed sequential, wide slicks.</summary>
        static VehicleSpec StockModern()
        {
            return new VehicleSpec
            {
                Id = "stock_modern", EngineLayout = "v8r", EngineHalfW = 0.3f, EngineHalfL = 0.33f, EngineHeight = 0.42f, Title = "NASCAR 2022", Description = "The modern seventh-generation car: low, wide and symmetric, with a splitter, six gears and wide slicks.",
                Mass = 1530f, Width = 2.0f, FloorY = 0.2f, BeltY = 0.8f, WheelRadius = 0.34f, Track = 1.68f, FrontAxleZ = 1.45f, RearAxleZ = -1.4f,
                Stations = new[]
                {
                    new Station(-2.45f, StationKind.Deck, 0.92f), new Station(-1.95f, StationKind.Deck, 0.98f),
                    new Station(-1.4f, StationKind.Cabin, 1.18f, 0.5f), new Station(-0.7f, StationKind.Cabin, 1.24f, 0.05f), new Station(0f, StationKind.Cabin, 1.24f, 0f),
                    new Station(0.55f, StationKind.Cabin, 1.2f, -0.6f),
                    new Station(1.0f, StationKind.Bay, 0.9f), new Station(1.6f, StationKind.Bay, 0.86f), new Station(2.2f, StationKind.Bay, 0.78f), new Station(2.6f, StationKind.Bay, 0.68f),
                },
                Grip = 1.18f, AntiRoll = 85000f, RearDrive = true, PeakTorque = 700f, PeakRpm = 6200f, Redline = 9000f, FinalDrive = 3.4f, EngineMass = 210f,
                Gears = new[] { 2.6f, 2.14f, 1.76f, 1.45f, 1.19f, 0.98f }, SpringRate = 44000f, Damping = 4800f, ZoneYield = 3.2e4f, CellYield = 1.6e5f,
                Color = new[] { 0.95f, 0.75f, 0.1f }, CdA = 0.9f, LiftFront = 0.45f, LiftRear = 0.65f, BrakeTorque = 3300f,
                Racing = true, TyreWidth = 0.31f, RimRadius = 0.19f, TyreMass = 10.5f, Number = 9, Livery = "team", RimStyle = "racing", RimColor = new[] { 0.12f, 0.12f, 0.13f },
                Kit = new BodyKit { Spoiler = "nascar", SpoilerHeight = 0.15f, RimShare = 0.78f, Splitter = true },
            };
        }

        // ------------------------------------------------------------------------------------

        sealed class Ring
        {
            public Station S;
            /// <summary>Floor: left, centre, right.</summary>
            public int[] F;
            /// <summary>Mid-height of the side (door / fender): left, right.</summary>
            public int[] M;
            /// <summary>Belt line, fender top or bed rail: left, right.</summary>
            public int[] B;
            /// <summary>Roof (cabin) or lid panel (hood, boot): left, centre, right. Empty on the load bed.</summary>
            public int[] T = new int[0];
            public bool Cabin { get { return S.Kind == StationKind.Cabin; } }
            public List<int> All()
            {
                List<int> a = new List<int>(F); a.AddRange(M); a.AddRange(B); a.AddRange(T);
                return a;
            }
            public int[] Side(bool left)
            {
                int k = left ? 0 : 1;
                if (Cabin) return new[] { F[k * 2], M[k], B[k], T[k * 2] };
                return new[] { F[k * 2], M[k], B[k] };
            }
            public int[] Top()
            {
                if (Cabin) return T;
                return T.Length > 0 ? new[] { B[0], T[0], T[1], T[2], B[1] } : null;
            }
        }

        /// <summary>Inserts intermediate stations so the shell has a ring roughly every 0.4 m.</summary>
        static Station[] Subdivide(Station[] st, List<bool> isKey)
        {
            List<Station> o = new List<Station>();
            for (int i = 0; i < st.Length; i++)
            {
                o.Add(st[i]); isKey.Add(true);
                if (i + 1 == st.Length || st[i].Kind != st[i + 1].Kind) continue;
                float gap = st[i + 1].Z - st[i].Z;
                int extra = gap > 0.95f ? 2 : gap > 0.48f ? 1 : 0;
                for (int k = 1; k <= extra; k++)
                {
                    float t = k / (extra + 1f);
                    o.Add(new Station(st[i].Z + gap * t, st[i].Kind, st[i].TopY + (st[i + 1].TopY - st[i].TopY) * t, st[i].RoofShift + (st[i + 1].RoofShift - st[i].RoofShift) * t));
                    isKey.Add(false);
                }
            }
            return o.ToArray();
        }

        /// <summary>Calibrates the crumple zones of all cars to the number of load paths in the shell.</summary>
        const float ZoneScale = 0.22f;

        public static Vehicle Build(VehicleSpec spec)
        {
            Vehicle v = new Vehicle { Spec = spec };
            SoftBody b = v.Body = new SoftBody { Name = spec.Id, CollisionThickness = 0.03f };
            List<bool> keyRing = new List<bool>();
            Station[] st = Subdivide(spec.Stations, keyRing);
            // which ring and which place in the ring every shell node belongs to
            Dictionary<int, int> ringOf = new Dictionary<int, int>();
            Dictionary<int, string> slotOf = new Dictionary<int, string>();
            int n = st.Length;
            float hw = spec.Width * 0.5f;

            // Parts are created in a fixed order so their indices are the same for every car.
            int pFront = b.Part("front_structure"), pCabin = b.Part("cabin"), pRear = b.Part("rear_structure");
            int pHood = b.Part("hood"), pTrunk = b.Part(HasKind(st, StationKind.Bed) ? "bed" : "trunk");
            int pBumperF = b.Part("bumper_front"), pBumperR = b.Part("bumper_rear");
            int pEngine = b.Part("engine"), pRadiator = b.Part("radiator");
            bool hasBed = b.Parts[pTrunk].Name == "bed";

            // Mass budget: wheels and engine are fixed, the shell shares the rest.
            int shellNodes = 0;
            foreach (Station s in st) shellNodes += s.Kind == StationKind.Bed ? 7 : 10;
            const float wheelNodeMass = 11f, radiatorNodeMass = 3f;
            const float subframeNodeMass = 9f;
            // bumper variants: a sport bumper is a light plastic shell, a heavy one is a steel bar (a bull bar on a pickup)
            Func<string, float> bumperNode = kind => kind == "heavy" ? 2.5f + (spec.Id == "pickup" ? 30f : 18f) / 6f : kind == "sport" ? 1.8f : 2.5f;
            float bumperMassF = bumperNode(spec.Kit.FrontBumper), bumperMassR = bumperNode(spec.Kit.RearBumper);
            float doorMass = spec.Doors.Length * 2 * (12 * DoorNodeMass + 2 * DoorPivotMass);
            float shellMass = (spec.Mass - spec.EngineMass - 8 * wheelNodeMass - 6 * bumperMassF - 6 * bumperMassR - 4 * radiatorNodeMass - 4 * subframeNodeMass - doorMass) / shellNodes;

            Ring[] rings = new Ring[n];
            for (int i = 0; i < n; i++)
            {
                Station s = st[i];
                Ring r = rings[i] = new Ring { S = s };
                bool cabin = s.Kind == StationKind.Cabin, bed = s.Kind == StationKind.Bed;
                int lower = s.Kind == StationKind.Bay ? pFront : cabin ? pCabin : bed ? pTrunk : pRear;
                int lid = s.Kind == StationKind.Bay ? pHood : pTrunk;
                // The nose and tail taper in plan view.
                float taper = i == 0 || i == n - 1 ? 0.88f : i == 1 || i == n - 2 ? 0.96f : 1f;
                string id = spec.Id + "_s" + i + "_";
                float beltY = cabin ? spec.BeltY : bed ? s.TopY : s.TopY - 0.05f;
                float midY = spec.FloorY + (beltY - spec.FloorY) * 0.5f;
                int ringIndex = i;
                Func<float, float, float, int, string, int> node = (x, y, z, part, name) =>
                {
                    int created = b.AddNode(new Vec3(x, y, z), shellMass, part, 0.5f, id + name);
                    ringOf[created] = ringIndex; slotOf[created] = name;
                    return created;
                };
                r.F = new[] { node(-hw * 0.9f * taper, spec.FloorY, s.Z, lower, "FL"), node(0f, spec.FloorY - 0.02f, s.Z, lower, "FC"), node(hw * 0.9f * taper, spec.FloorY, s.Z, lower, "FR") };
                r.M = new[] { node(-hw * taper, midY, s.Z, lower, "ML"), node(hw * taper, midY, s.Z, lower, "MR") };
                r.B = new[] { node(-hw * 0.96f * taper, beltY, s.Z, lower, "BL"), node(hw * 0.96f * taper, beltY, s.Z, lower, "BR") };
                if (cabin)
                {
                    float zr = s.Z + s.RoofShift;
                    r.T = new[] { node(-hw * 0.74f, s.TopY - 0.05f, zr, pCabin, "TL"), node(0f, s.TopY, zr, pCabin, "TC"), node(hw * 0.74f, s.TopY - 0.05f, zr, pCabin, "TR") };
                }
                else if (!bed)
                    r.T = new[] { node(-hw * 0.5f * taper, s.TopY - 0.01f, s.Z, lid, "TL"), node(0f, s.TopY, s.Z, lid, "TC"), node(hw * 0.5f * taper, s.TopY - 0.01f, s.Z, lid, "TR") };
            }

            // ---- beams: brace every ring and tie neighbouring rings together ----
            BeamMaterial zone = BeamMaterial.Ductile(6.0e5f, 100f, spec.ZoneYield * ZoneScale, 0.5f);
            BeamMaterial cell = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield, 0.6f);
            // The passenger cell is not one material. Each kind of member has its own strength:
            //   floor cross members and tunnel  - the strongest part of the car
            //   sills (rockers)                 - strong box sections along the bottom of the doors
            //   pillars (A, B, C)               - stronger than the doors between them
            //   belt line and roof rails        - medium
            //   roof panel and bows             - gives way under a hard load
            //   doors and side panels           - thin sheet metal, they cave in
            //   bracing across the cabin        - only keeps the cross-section in shape; there is no
            //                                     strut between the doors of a real car
            BeamMaterial floorMember = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield * 0.6f, 0.6f);
            BeamMaterial sill = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield * 0.5f, 0.6f);
            BeamMaterial pillar = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield * 0.42f, 0.5f);
            BeamMaterial beltRail = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield * 0.2f, 0.6f);
            BeamMaterial roofRail = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield * 0.24f, 0.6f);
            BeamMaterial roof = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield * 0.16f, 0.6f);
            BeamMaterial door = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield * 0.07f, 0.45f);
            BeamMaterial brace = BeamMaterial.Ductile(4.0e5f, 100f, spec.CellYield * 0.016f, 0.8f);
            BeamMaterial rail = BeamMaterial.Ductile(6.0e5f, 100f, spec.ZoneYield * ZoneScale * 2.9f, 0.5f);
            BeamMaterial rearRail = BeamMaterial.Ductile(6.0e5f, 100f, spec.CellYield * (hasBed ? 0.6f : 0.15f), 0.5f);
            // a pickup's load bed is a steel box, twice as stout as a car's fenders
            BeamMaterial bedPanel = BeamMaterial.Ductile(6.0e5f, 100f, spec.ZoneYield * ZoneScale * 2f, 0.5f);
            bedPanel.Hardening = 0.5f;
            BeamMaterial crossMember = BeamMaterial.Ductile(6.0e5f, 100f, spec.ZoneYield * ZoneScale * 2.5f, 0.5f);
            crossMember.Hardening = 0.5f;
            zone.Hardening = cell.Hardening = floorMember.Hardening = sill.Hardening = pillar.Hardening = beltRail.Hardening = roofRail.Hardening = roof.Hardening = door.Hardening = rail.Hardening = rearRail.Hardening = 0.5f;
            brace.Hardening = 0.2f;
            if (spec.Racing)
            {
                // A stock car is a tube-frame chassis with a welded roll cage. The cage (pillars, roof hoops, door bars,
                // floor) protects the driver and hardly gives; the front and rear clips are still crumple zones, only
                // built to take a club race knock without folding.
                Func<BeamMaterial, float, BeamMaterial> stronger = (m, k) => { m.YieldT *= k; m.YieldC *= k; return m; };
                pillar = stronger(pillar, 2.4f); roofRail = stronger(roofRail, 2.8f); roof = stronger(roof, 3.2f);
                door = stronger(door, 4.5f); beltRail = stronger(beltRail, 2.4f); brace = stronger(brace, 3.5f);
                sill = stronger(sill, 2.2f); floorMember = stronger(floorMember, 2.0f);
                // the clips must stay clearly weaker than the cage, so a hard hit crushes the nose or the tail, not the cell
                zone = stronger(zone, 1.25f); rail = stronger(rail, 1.15f); crossMember = stronger(crossMember, 1.2f);
            }
            // lids hang on hinges and a latch: weak in tension, they tear off under a hard hit
            BeamMaterial hinge = BeamMaterial.Ductile(4.0e5f, 80f, spec.ZoneYield * ZoneScale * 1.15f, 0.2f);
            // a stock car's hood is held down by pins round its edge: as stout as a hinge when it is pushed, but a pin
            // pulls through its hole after a few per cent of stretch - a hood that lifts in a crash tears its pins out
            BeamMaterial hoodPin = hinge; hoodPin.BreakStrainT = 0.06f;
            bool bodyOnFrame = spec.Id == "tow_truck" || spec.Id == "pickup";
            float noseZ = st[n - 1].Z, cabinFrontZ = float.MinValue;
            foreach (Station cs in st) if (cs.Kind == StationKind.Cabin) cabinFrontZ = MathF.Max(cabinFrontZ, cs.Z);
            if (cabinFrontZ == float.MinValue) cabinFrontZ = noseZ - 1f;
            Func<int, int, BeamMaterial> pick = (x, y) =>
            {
                int px = b.NodePart[x], py = b.NodePart[y];
                if (px != py && spec.Racing && (px == pHood || py == pHood)) return hoodPin;
                if (px != py && (px == pHood || py == pHood || (!hasBed && (px == pTrunk || py == pTrunk)))) return hinge;
                string sx = slotOf[x], sy = slotOf[y];
                char rx = sx[0], ry = sy[0], ex = sx[1], ey = sy[1]; // row F/M/B/T, side L/C/R
                if (px != pCabin || py != pCabin)
                {
                    // where the tail joins the cabin (rear bulkhead, C-pillar roots) it is as stout as the belt line,
                    // otherwise the whole tail would swing sideways when the car is struck in the side
                    bool tailJoint = (px == pCabin || py == pCabin) && (px == pRear || py == pRear || px == pTrunk || py == pTrunk);
                    if (tailJoint && !(rx == 'F' && ry == 'F')) return beltRail;
                    bool behind = px == pTrunk || py == pTrunk || px == pRear || py == pRear;
                    // in the nose, every member is graded by how far forward it is: the very front gives first, so a hit
                    // folds the nose progressively back towards the bulkhead (see the rails below)
                    float zg = MathF.Min(st[ringOf[x]].Z, st[ringOf[y]].Z);
                    float tg = behind ? 1f : Math.Clamp((noseZ - zg) / MathF.Max(0.1f, noseZ - cabinFrontZ), 0f, 1f);
                    // (a truck's body-on-frame chassis is not a crumple-zone monocoque: left as it was)
                    Func<BeamMaterial, float, float, BeamMaterial> grade = (m, lo, hi) => { if (behind || bodyOnFrame) return m; float k = lo + (hi - lo) * tg; m.YieldT *= k; m.YieldC *= k; return m; };
                    // cross members between the two sides keep the nose and the tail from swinging sideways
                    if (!(rx == 'F' && ry == 'F') && ex != ey && ex != 'C' && ey != 'C') return grade(crossMember, 0.8f, 1f);
                    if (!(rx == 'F' && ry == 'F')) return hasBed && px == pTrunk && py == pTrunk ? bedPanel : grade(zone, 0.8f, 1f); // fenders, quarter panels, lids: easy to dent
                    // behind the cabin the rails must carry a frontal impact without folding the car in half
                    if (behind) return rearRail;
                    // the front rails are graded like a real car's crash rails: soft at the bumper end, strongest where they
                    // meet the cabin. A crash folds them progressively from the front back - a town-speed hit crumples the
                    // nose, a hard one crushes it most of the way to the bulkhead. Uniformly strong, they stood up to a
                    // 30 km/h hit almost untouched (the car bounced off) and then folded all at once at 60.
                    float zr = MathF.Min(st[ringOf[x]].Z, st[ringOf[y]].Z);
                    float tr = Math.Clamp((noseZ - zr) / MathF.Max(0.1f, noseZ - cabinFrontZ), 0f, 1f);
                    if (bodyOnFrame) return rail;
                    BeamMaterial graded = rail; float gk = 0.7f + 0.3f * tr;
                    graded.YieldT *= gk; graded.YieldC *= gk;
                    return graded;
                }
                // Hatchbacks and estates carry their luggage inside the cabin shell: behind the rear axle
                // that shell is a crumple zone like any boot, not part of the safety cell.
                if (st[ringOf[x]].Z < spec.RearAxleZ + 0.15f && st[ringOf[y]].Z < spec.RearAxleZ + 0.15f)
                {
                    if (rx == 'F' && ry == 'F') return rearRail;
                    if (rx == 'T' && ry == 'T') return roof;
                    return ex != ey ? brace : zone;
                }
                if (rx == 'F' && ry == 'F') return ex == ey && ex != 'C' ? sill : floorMember;
                if (rx == 'T' && ry == 'T') return ex == ey && ex != 'C' ? roofRail : roof;
                if (ex != ey) return brace;                    // from one side to the other or to the centre line
                if (ringOf[x] == ringOf[y]) return keyRing[ringOf[x]] ? pillar : door; // uprights: a pillar or a door frame
                if (rx == 'B' && ry == 'B') return beltRail;
                if (rx == 'T' || ry == 'T') return roofRail;
                return door;
            };
            for (int i = 0; i < n; i++)
            {
                List<int> a = rings[i].All();
                for (int x = 0; x < a.Count; x++)
                    for (int y = x + 1; y < a.Count; y++)
                    {
                        // Inside the cabin nothing runs straight from one door to the other: the two sides
                        // are joined only by the floor, the roof and the bracing to the centre line. A hit on
                        // one side therefore does not push the far side out.
                        string sx = slotOf[a[x]], sy = slotOf[a[y]];
                        bool acrossCabin = rings[i].Cabin && sx[1] != 'C' && sy[1] != 'C' && sx[1] != sy[1] && !(sx[0] == 'F' && sy[0] == 'F') && !(sx[0] == 'T' && sy[0] == 'T');
                        if (acrossCabin) continue;
                        BeamMaterial m = pick(a[x], a[y]); b.AddBeam(a[x], a[y], in m);
                    }
                if (i + 1 == n) break;
                foreach (int x in a)
                    foreach (int y in rings[i + 1].All())
                        if ((b.Pos[x] - b.Pos[y]).Length < 0.95f) { BeamMaterial m = pick(x, y); b.AddBeam(x, y, in m); }
            }
            // A stock car's hood lies on the body and is held by pins near its four corners. Round its edge it only rests
            // on the body (pushed, it bears on it as before; pulled, it lifts away); the pins alone hold it down, and
            // each pulls out at a set force. With all of them gone the hood is free.
            List<int> hoodPins = new List<int>(), hoodHolds = new List<int>();
            if (spec.Racing && HoodOnPins)
            {
                List<int> edge = new List<int>();
                for (int i = 0; i < b.BeamCount; i++)
                {
                    int pa = b.NodePart[b.Beams[i].A], pb = b.NodePart[b.Beams[i].B];
                    if (pa != pb && (pa == pHood || pb == pHood)) edge.Add(i);
                }
                float hx = 0f, zLo = float.MaxValue, zHi = float.MinValue;
                foreach (int i in edge) { Vec3 m = (b.Pos[b.Beams[i].A] + b.Pos[b.Beams[i].B]) * 0.5f; hx = MathF.Max(hx, MathF.Abs(m.X)); zLo = MathF.Min(zLo, m.Z); zHi = MathF.Max(zHi, m.Z); }
                foreach (float cz in new[] { zLo, zHi })
                    foreach (float cx in new[] { -hx, hx })
                    {
                        List<int> near = new List<int>(edge);
                        near.RemoveAll(i => hoodPins.Contains(i));
                        near.Sort((p1, p2) => Dist(b, p1, cx, cz).CompareTo(Dist(b, p2, cx, cz)));
                        for (int k = 0; k < 2 && k < near.Count; k++) hoodPins.Add(near[k]);
                    }
                foreach (int i in edge)
                {
                    if (hoodPins.Contains(i)) { b.Beams[i].BreakStrainT = float.PositiveInfinity; continue; }   // the controller decides when a pin pulls out
                    // round its edge it sits in the body's flanges: as stiff as before (it braces the front clip), but pulled
                    // apart it lets go after ten per cent of stretch - a hood buckled up in a crash tears out of its seat
                    b.Beams[i].BreakStrainT = 0.1f; hoodHolds.Add(i);
                }
            }

            // ---- collision skin ----
            for (int i = 0; i + 1 < n; i++)
            {
                Ring p = rings[i], q = rings[i + 1];
                Strip(v, p.Side(true), q.Side(true));
                Strip(v, q.Side(false), p.Side(false));
                Strip(v, p.F, q.F);
                int[] tp = p.Top(), tq = q.Top();
                if (tp == null && tq == null) continue; // open load bed
                Strip(v, tq ?? new[] { q.B[0], q.B[1] }, tp ?? new[] { p.B[0], p.B[1] });
            }
            Cap(v, rings[0]);
            Cap(v, rings[n - 1]);

            // ---- bumpers: two rows of nodes on brittle brackets ----
            v.Bumpers = new int[2][];
            for (int end = 0; end < 2; end++)
            {
                Ring r = end == 0 ? rings[n - 1] : rings[0];
                float dir = end == 0 ? 1f : -1f;
                int part = end == 0 ? pBumperF : pBumperR;
                string kind = end == 0 ? spec.Kit.FrontBumper : spec.Kit.RearBumper;
                float strength = kind == "heavy" ? 2.6f : kind == "sport" ? 0.8f : 1f;
                BeamMaterial bar = BeamMaterial.Ductile(5.0e5f, 60f, spec.ZoneYield * ZoneScale * (kind == "heavy" ? 3f : 1f));
                // the brackets are energy absorbers (crush cans), not brittle clips: a parking knock pushes them in a few
                // centimetres and the bumper stays on; a hard hit crushes them flat; pulled out half again their length,
                // they tear and the bumper comes off. As brittle clips they snapped at 10 km/h and the bumper fell off.
                BeamMaterial bracket = BeamMaterial.Ductile(3.0e5f, 50f, spec.ZoneYield * ZoneScale * 0.3f * strength, 0.45f);
                bracket.Hardening = 0.3f;
                float lowY = kind == "sport" ? 0.04f : kind == "heavy" ? 0.1f : 0.08f;
                float highY = kind == "sport" ? 0.26f : kind == "heavy" ? (end == 0 && spec.Id == "pickup" ? 0.46f : 0.34f) : 0.3f;
                float reach = kind == "heavy" ? 0.08f : kind == "sport" ? 0.02f : 0f;
                float nodeMass = end == 0 ? bumperMassF : bumperMassR;
                int[] bn = v.Bumpers[end] = new int[6];
                for (int k = 0; k < 6; k++)
                {
                    int col = k % 3; bool high = k >= 3;
                    bn[k] = b.AddNode(new Vec3((col - 1) * hw * 0.9f, spec.FloorY + (high ? highY : lowY), r.S.Z + dir * ((col == 1 ? 0.2f : 0.13f) + reach)),
                        nodeMass, part, 0.5f, spec.Id + (end == 0 ? "_bf" : "_br") + k);
                }
                for (int x = 0; x < 6; x++) for (int y = x + 1; y < 6; y++) b.AddBeam(bn[x], bn[y], in bar);
                List<int> ring = r.All();
                for (int k = 0; k < 6; k++)
                {
                    if (k % 3 == 1)
                    {
                        // centre nodes: fixed, mirror-symmetric brackets
                        b.AddBeam(bn[k], r.F[1], in bracket);
                        b.AddBeam(bn[k], k < 3 ? r.F[0] : r.M[0], in bracket);
                        b.AddBeam(bn[k], k < 3 ? r.F[2] : r.M[1], in bracket);
                        continue;
                    }
                    // corner nodes hang on the three nearest body nodes
                    int node = bn[k];
                    ring.Sort((x, y) => (b.Pos[x] - b.Pos[node]).LengthSquared.CompareTo((b.Pos[y] - b.Pos[node]).LengthSquared));
                    for (int j = 0; j < 3; j++) b.AddBeam(node, ring[j], in bracket);
                }
                Tri(v, bn[0], bn[1], bn[3], part); Tri(v, bn[1], bn[4], bn[3], part);
                Tri(v, bn[1], bn[2], bn[4], part); Tri(v, bn[2], bn[5], bn[4], part);
                v.Lamps[end * 2] = r.B[0]; v.Lamps[end * 2 + 1] = r.B[1];
            }

            // all shell nodes, for attaching things to whatever is nearest
            List<int> shell = new List<int>();
            foreach (Ring r in rings) shell.AddRange(r.F);
            Func<int, List<int>, int, int[]> nearest = (node, pool, count) =>
            {
                List<int> sorted = new List<int>(pool);
                sorted.Sort((x, y) => (b.Pos[x] - b.Pos[node]).LengthSquared.CompareTo((b.Pos[y] - b.Pos[node]).LengthSquared));
                return sorted.GetRange(0, count).ToArray();
            };

            List<int> fenderTops = new List<int>();
            foreach (Ring r in rings) if (r.S.Kind == StationKind.Bay) fenderTops.AddRange(r.B);
            // ---- engine on mounts, radiator ahead of it ----
            int firstBay = Array.FindIndex(st, s => s.Kind == StationKind.Bay);
            float bayZ = st[firstBay].Z + 0.05f + (spec.Carburettor ? 0.36f : 0.3f); // right in front of the bulkhead
            float ew = spec.Carburettor ? 0.3f : 0.26f, el = spec.Carburettor ? 0.36f : 0.3f, eh = Math.Min(0.5f, st[firstBay].TopY - spec.FloorY - 0.22f);
            // an engine of its own size: a long straight six, a wide flat four, a compact four
            if (spec.EngineHalfW > 0f) { ew = spec.EngineHalfW; el = spec.EngineHalfL; eh = Math.Min(spec.EngineHeight, st[firstBay].TopY - spec.FloorY - 0.2f); }
            v.EngineNodes = new int[8];
            for (int k = 0; k < 8; k++)
                v.EngineNodes[k] = b.AddNode(new Vec3((k & 1) == 0 ? -ew : ew, spec.FloorY + 0.08f + ((k & 2) == 0 ? 0f : eh), bayZ + ((k & 4) == 0 ? -el : el)),
                    spec.EngineMass / 8f, pEngine, 0.4f, spec.Id + "_eng" + k);
            BeamMaterial iron = BeamMaterial.Ductile(1.2e6f, 150f, 4.0e5f);
            for (int x = 0; x < 8; x++) for (int y = x + 1; y < 8; y++) b.AddBeam(v.EngineNodes[x], v.EngineNodes[y], in iron);
            BeamMaterial mount = BeamMaterial.Ductile(5.0e5f, 200f, spec.ZoneYield * ZoneScale * 5f, 0.12f);
            for (int k = 0; k < 8; k++)
            {
                // lower corners sit on the floor rails, upper corners hang from the fender tops,
                // so the weight is carried by beams that actually point up and down
                foreach (int h in nearest(v.EngineNodes[k], (k & 2) == 0 ? shell : fenderTops, (k & 2) == 0 ? 3 : 2)) b.AddBeam(v.EngineNodes[k], h, in mount);
                // a stay from each upper corner down to the rail takes the engine's inertia in a crash
                if ((k & 2) != 0) b.AddBeam(v.EngineNodes[k], nearest(v.EngineNodes[k], shell, 1)[0], in mount);
            }
            Ring nose = rings[n - 1];
            float rz = nose.S.Z - 0.1f;
            v.RadiatorNodes = new int[4];
            BeamMaterial core = BeamMaterial.Ductile(3.0e5f, 50f, 2.5e3f, 0.5f);
            for (int k = 0; k < 4; k++)
                v.RadiatorNodes[k] = b.AddNode(new Vec3((k & 1) == 0 ? -0.33f : 0.33f, spec.FloorY + ((k & 2) == 0 ? 0.1f : 0.45f), rz), radiatorNodeMass, pRadiator, 0.4f, spec.Id + "_rad" + k);
            for (int x = 0; x < 4; x++) for (int y = x + 1; y < 4; y++) b.AddBeam(v.RadiatorNodes[x], v.RadiatorNodes[y], in core);
            List<int> noseNodes = nose.All();
            foreach (int k in v.RadiatorNodes) foreach (int h in nearest(k, noseNodes, 3)) b.AddBeam(k, h, in core);

            // ---- wheels and suspension ----
            // Each axle has a subframe: two pivot nodes on the centre line, the same distance ahead of
            // and behind the wheels, bolted to the floor around them.
            List<int> floorAndSides = new List<int>();
            foreach (Ring r in rings) { floorAndSides.AddRange(r.F); floorAndSides.AddRange(r.M); }
            BeamMaterial subframe = BeamMaterial.Ductile(9.0e5f, 150f, 6.0e4f, 0.4f);
            int[][] pivots = new int[2][];
            for (int axle = 0; axle < 2; axle++)
            {
                float z = axle == 0 ? spec.FrontAxleZ : spec.RearAxleZ;
                pivots[axle] = new int[2];
                for (int k = 0; k < 2; k++)
                {
                    int pv = pivots[axle][k] = b.AddNode(new Vec3(0f, spec.FloorY - 0.03f, z + (k == 0 ? -0.45f : 0.45f)), subframeNodeMass,
                        axle == 0 ? pFront : b.NodePart[rings[0].F[1]], 0.5f, spec.Id + "_sub" + axle + k);
                    // tie to the floor symmetrically: centre nodes plus matching left/right pairs
                    List<int> near = new List<int>();
                    foreach (Ring r in rings)
                        if (MathF.Abs(r.S.Z - b.Pos[pv].Z) < 0.5f) { near.AddRange(r.F); near.AddRange(r.M); }
                    if (near.Count == 0) near.AddRange(nearest(pv, floorAndSides, 5));
                    foreach (int h in near) b.AddBeam(pv, h, in subframe);
                }
                b.AddBeam(pivots[axle][0], pivots[axle][1], in subframe);
                v.AxleNodes[axle * 2] = pivots[axle][0]; v.AxleNodes[axle * 2 + 1] = pivots[axle][1];
            }
            for (int w = 0; w < 4; w++)
            {
                bool front = w < 2, left = (w & 1) == 0;
                float z = front ? spec.FrontAxleZ : spec.RearAxleZ, sx = left ? -1f : 1f;
                string name = (front ? "wheel_f" : "wheel_r") + (left ? "l" : "r");
                int part = b.Part(name);
                WheelInfo wi = new WheelInfo { Name = name, Part = part, Front = front, Left = left, Radius = spec.WheelRadius, Driven = spec.AllWheelDrive || front != spec.RearDrive,
                    RimRadius = spec.RimRadius > 0f ? spec.RimRadius : spec.WheelRadius * 0.6f, TyreWidth = spec.TyreWidth, TyreMass = spec.TyreMass };
                // the hub's mass is shared with the top of its upright: the wheel weighs what it did
                wi.Inner = b.AddNode(new Vec3(sx * (spec.Track * 0.5f - 0.13f), spec.WheelRadius, z), wheelNodeMass - (Uprights ? UprightMass : 0f), part, 0.6f, spec.Id + "_" + name + "_i");
                wi.Outer = b.AddNode(new Vec3(sx * (spec.Track * 0.5f + 0.09f), spec.WheelRadius, z), wheelNodeMass, part, 0.6f, spec.Id + "_" + name + "_o");
                BeamMaterial axle = BeamMaterial.Ductile(1.5e6f, 200f, 2.0e5f);
                b.AddBeam(wi.Inner, wi.Outer, in axle);

                // Swing arms: both hub nodes pivot about the subframe axis, which leaves exactly one
                // free movement - the wheel travelling up and down.
                int[] pv = pivots[front ? 0 : 1];
                BeamMaterial arm = BeamMaterial.Ductile(9.0e5f, 180f, 3.2e4f, 0.35f);
                b.AddBeam(wi.Inner, pv[0], in arm); b.AddBeam(wi.Inner, pv[1], in arm);
                b.AddBeam(wi.Outer, pv[0], in arm); b.AddBeam(wi.Outer, pv[1], in arm);
                // the two rings closest to the wheel carry the springs
                int ia = 0;
                for (int i = 0; i + 1 < n; i++) if (MathF.Abs((st[i].Z + st[i + 1].Z) * 0.5f - z) < MathF.Abs((st[ia].Z + st[ia + 1].Z) * 0.5f - z)) ia = i;
                Ring ra = rings[ia], rb = rings[ia + 1];
                // spring + damper pairs to the body side above, pre-loaded so the car sits at its design height
                float load = spec.Mass * 9.81f * 0.25f;
                BeamMaterial spring = BeamMaterial.Ductile(spec.SpringRate * 0.5f, spec.Damping * 0.5f, 2.2e4f, 0.5f);
                // stiff dampers on a light body node would make the explicit solver unstable: keep a safety margin
                foreach (int top in new[] { ra.B[left ? 0 : 1], rb.B[left ? 0 : 1] })
                {
                    float sumK = 0f, sumC = 0f;
                    for (int i = 0; i < b.BeamCount; i++)
                        if (b.Beams[i].A == top || b.Beams[i].B == top) { sumK += b.Beams[i].K; sumC += b.Beams[i].C; }
                    const float h2 = 1f / 2000f;
                    // this top node gets one spring and one bump stop from each of the two hub nodes; only cut the
                    // damping if the node would really come close to the stability limit (extreme tuning might)
                    float stopsK = 2f * 4.0e5f, stopsC = 2f * 300f;
                    float ratio = (h2 * h2 * (sumK + 2f * spring.K + stopsK) + h2 * (sumC + 2f * spring.C + stopsC)) / b.Mass[top];
                    if (ratio > 0.93f)
                    {
                        float room = (0.93f - h2 * h2 * (sumK + 2f * spring.K + stopsK) / b.Mass[top]) * b.Mass[top] / h2 - sumC - stopsC;
                        spring.C = MathF.Max(200f, MathF.Min(spring.C, room / 2f));
                    }
                }
                BeamMaterial stop = BeamMaterial.Ductile(4.0e5f, 300f, 2.6e4f);
                wi.Tops = new[] { ra.B[left ? 0 : 1], rb.B[left ? 0 : 1] };
                Vec3 hubC = (b.Pos[wi.Inner] + b.Pos[wi.Outer]) * 0.5f;
                wi.TopRest = new[] { (b.Pos[wi.Tops[0]] - hubC).Length, (b.Pos[wi.Tops[1]] - hubC).Length };
                foreach (int top in new[] { ra.B[left ? 0 : 1], rb.B[left ? 0 : 1] })
                    foreach (int hub in new[] { wi.Inner, wi.Outer })
                    {
                        Vec3 d = b.Pos[top] - b.Pos[hub];
                        float vertical = Math.Max(0.35f, d.Y / d.Length);
                        int sb = b.AddBeam(hub, top, in spring);
                        // pre-load for the car's weight, plus the ride height the owner dialled in
                        b.Beams[sb].Rest += load * 0.25f / vertical / spring.K + spec.RideOffset * vertical;
                        b.Beams[sb].Rest0 = b.Beams[sb].Rest;
                        int bs = b.AddBeam(hub, top, in stop, BeamKind.Support);
                        b.Beams[bs].Rest -= 0.1f - spec.RideOffset * vertical; // bump stop engages after 10 cm of travel
                        b.Beams[bs].Rest0 = b.Beams[bs].Rest;
                    }
                v.Wheels.Add(wi);
            }

            // ---- doors: front pair, then rear pair ----
            for (int di = 0; di < spec.Doors.Length; di++)
                for (int side = 0; side < 2; side++)
                    BuildDoor(v, rings, spec, spec.Doors[di], side == 0, di == 0);

            // ---- uprights, built last so every node and beam above keeps the index it always had ----
            // The upright. Two hub nodes alone do not hold the wheel's camber: the axle between them points
            // almost straight away from the swing axis, so it barely resists the inner and outer node swinging
            // opposite ways, and the hub can even snap through to a mirror-image pose with the same axle length
            // (the wheel flops 40 degrees one way and then the other). A third node above the inner hub node,
            // tied to both hub nodes and to the same swing axis, makes the upright a rigid triangle that can
            // only swing as a whole. These are ordinary beams with a yield and a breaking point, so a hard
            // impact still bends the upright or tears it loose.
            if (Uprights)
                foreach (WheelInfo wi in v.Wheels)
                {
                    int[] pv = { v.AxleNodes[wi.Front ? 0 : 2], v.AxleNodes[wi.Front ? 1 : 3] };
                    Vec3 hubIn = b.Pos[wi.Inner];
                    BeamMaterial axle = BeamMaterial.Ductile(1.5e6f, 200f, 2.0e5f);
                    BeamMaterial arm = BeamMaterial.Ductile(9.0e5f, 180f, 3.2e4f, 0.35f);
                    wi.Upright = b.AddNode(hubIn + new Vec3(0f, UprightHeight * spec.WheelRadius, 0f), UprightMass, wi.Part, 0.6f, spec.Id + "_" + wi.Name + "_u");
                    b.AddBeam(wi.Upright, wi.Inner, in axle); b.AddBeam(wi.Upright, wi.Outer, in axle);
                    b.AddBeam(wi.Upright, pv[0], in arm); b.AddBeam(wi.Upright, pv[1], in arm);
                }

            // ---- the underbody: built last as well, so nothing above changes its index ----
            if (Underbody) BuildUnderbody(v, b, rings, st, spec, shell, nearest);

            // ---- door mirrors: last of all ----
            if (Mirrors) BuildMirrors(v, b, spec, shell, nearest);

            // reference frame of the cabin for cameras
            Ring cf = null, cr = null;
            foreach (Ring r in rings) if (r.Cabin) { if (cr == null) cr = r; cf = r; }
            v.RefFront = cf.F[1]; v.RefRear = cr.F[1]; v.RefLeft = cr.F[0]; v.RefRoof = cr.T[1];

            // what holds the hood on, and what holds each wheel on: every beam between that part and the rest
            {
                int hoodPart = b.FindPart("hood");
                List<int> pins = new List<int>();
                List<int>[] mounts = new List<int>[v.Wheels.Count];
                for (int k = 0; k < mounts.Length; k++) mounts[k] = new List<int>();
                for (int i = 0; i < b.BeamCount; i++)
                {
                    int pa = b.NodePart[b.Beams[i].A], pb = b.NodePart[b.Beams[i].B];
                    if (pa == pb) continue;
                    if (pa == hoodPart || pb == hoodPart) pins.Add(i);
                    for (int k = 0; k < v.Wheels.Count; k++) if (pa == v.Wheels[k].Part || pb == v.Wheels[k].Part) mounts[k].Add(i);
                }
                v.HoodPins = spec.Racing ? hoodPins.ToArray() : pins.ToArray();
                hoodHolds.AddRange(hoodPins);
                v.HoodHolds = spec.Racing ? hoodHolds.ToArray() : pins.ToArray();
                for (int k = 0; k < mounts.Length; k++) v.Wheels[k].Mounts = mounts[k].ToArray();
            }

            v.LocalRest = new Vec3[b.NodeCount];
            Array.Copy(b.Pos, v.LocalRest, b.NodeCount);
            v.MeshKey = spec.MeshKey;
            v.Visual = VisualFor(v);
            v.Controller = new VehicleController(v);
            lock (Registry) Registry[b] = v;
            return v;
        }

        // Body meshes take a while to bind; cars with the same spec and kit share one (it holds no state).
        static readonly Dictionary<string, VehicleVisual> VisualCache = new Dictionary<string, VehicleVisual>();

        static VehicleVisual VisualFor(Vehicle v)
        {
            string key = v.MeshKey + "|" + v.Spec.Mass.ToString("0.0") + "|" + v.Spec.WheelRadius.ToString("0.000") + "|" + v.Spec.Kit.FrontBumper + v.Spec.Kit.RearBumper + "|" + v.Spec.RideOffset.ToString("0.000");
            lock (VisualCache)
            {
                VehicleVisual vis;
                if (VisualCache.TryGetValue(key, out vis)) return vis;
                vis = VehicleVisual.Build(v);
                if (VisualCache.Count > 64) VisualCache.Clear();
                VisualCache[key] = vis;
                return vis;
            }
        }

        const float DoorNodeMass = 2.6f, DoorPivotMass = 2.5f;
        /// <summary>Mass of the top of each upright (taken from the inner hub node), kg, and its height above the hub in wheel radii.</summary>
        const float UprightMass = 2.5f, UprightHeight = 0.55f;

        /// <summary>
        /// Gearbox behind the engine, driveshaft and differential (rear drive), exhaust, fuel tank, the skid plate under the
        /// engine and two crossmembers. Each is a part of its own with its own nodes, beams and strength; it hits the road
        /// and kerbs with its own nodes (and the tank and the skid plate with their own surface), bends, breaks or is torn
        /// off like any other part, and what it does for the car stops when it is broken (see the controller).
        /// Its mass is taken from the car's: the gearbox from the engine block, the rest from the shell.
        /// </summary>
        static void BuildUnderbody(Vehicle v, SoftBody b, Ring[] rings, Station[] st, VehicleSpec spec, List<int> floor, Func<int, List<int>, int, int[]> nearest)
        {
            float fy = spec.FloorY;
            Vec3 Pos(int i) { return b.Pos[i]; }
            float engRear = float.MaxValue, engFront = float.MinValue;
            foreach (int e in v.EngineNodes) { engRear = MathF.Min(engRear, Pos(e).Z); engFront = MathF.Max(engFront, Pos(e).Z); }
            float tail = rings[0].S.Z, nose = rings[rings.Length - 1].S.Z;
            bool rear = spec.RearDrive || spec.AllWheelDrive;
            // the floor nodes these parts bolt to are only so heavy: the mounts are kept soft enough (lighter cars, softer still)
            // that the floor stays well inside what the solver steps stably
            float tieScale = Math.Clamp(spec.Mass / 1700f, 0.5f, 1f) * 0.6f;
            // the gearbox mount is rubber: it carries the gearbox, and a crash tears it before it can carry the engine into the floor
            BeamMaterial mount = BeamMaterial.Ductile(1.0e5f * tieScale, 40f, 5.0e3f, 0.3f);
            // where each part's mass sits: the shell gives it up there (it was part of the shell's lumped mass at that place)
            List<(Vec3 at, float mass)> placed = new List<(Vec3, float)>();
            int AddPart(string name, Vec3[] pts, float mass, float friction, bool fromShell = true)
            {
                int part = b.Part(name);
                int first = b.NodeCount;
                Vec3 c = Vec3.Zero;
                foreach (Vec3 q in pts) { b.AddNode(q, mass / pts.Length, part, friction, spec.Id + "_" + name + (b.NodeCount - first)); c = c + q; }
                if (fromShell) placed.Add((c * (1f / pts.Length), mass));
                return first;
            }
            int[] Range(int first, int count) { int[] r = new int[count]; for (int i = 0; i < count; i++) r[i] = first + i; return r; }
            void Tri(int a, int c, int d) { b.AddTriangle(a, c, d); v.TriPart.Add(b.NodePart[a]); v.TriGlass.Add(false); }
            // the floor above a part: pushed up from below, the part bears on the floor (it cannot pass up through it) and
            // is crushed or bent between the rock and the floor. Compression only: hanging, it is held by its mounts alone.
            void Bear(int node)
            {
                // nearly straight up (a brace slanting along the floor would stiffen the floor itself in a crash), and it gives
                // way to a crash's loads: it is the floor the part rests against, not a strut
                List<int> above = floor.FindAll(f => b.Pos[f].Y > b.Pos[node].Y + 0.005f && Geo2(b.Pos[f], b.Pos[node]) < 0.3f);
                if (above.Count == 0) return;
                foreach (int h in nearest(node, above, Math.Min(2, above.Count))) b.AddBeam(node, h, BeamMaterial.Ductile(1.2e5f * tieScale, 30f, 1.5e4f, 0.3f), BeamKind.Support);
            }
            void Box(int[] n, in BeamMaterial m) { for (int x = 0; x < n.Length; x++) for (int y = x + 1; y < n.Length; y++) b.AddBeam(n[x], n[y], in m); }
            void Tie(int node, List<int> pool, int count, in BeamMaterial m)
            {
                List<int> far = pool.FindAll(h => (b.Pos[h] - b.Pos[node]).Length > 0.03f);
                if (far.Count == 0) return;
                foreach (int h in nearest(node, far, Math.Min(count, far.Count))) b.AddBeam(node, h, in m);
            }
            Vec3[] BoxPts(float x0, float x1, float y0, float y1, float z0, float z1)
            {
                Vec3[] p = new Vec3[8];
                for (int k = 0; k < 8; k++) p[k] = new Vec3((k & 1) == 0 ? x0 : x1, (k & 2) == 0 ? y0 : y1, (k & 4) == 0 ? z0 : z1);
                return p;
            }
            List<int> engine = new List<int>(v.EngineNodes);
            List<int> pivotsR = new List<int> { v.AxleNodes[2], v.AxleNodes[3] }, pivotsF = new List<int> { v.AxleNodes[0], v.AxleNodes[1] };

            // ---- gearbox: cast aluminium, bolted to the back of the engine, on a mount to the floor ----
            float gbMass = spec.EngineMass * 0.18f;
            foreach (int e in v.EngineNodes) { b.Mass[e] -= gbMass / 8f; b.InvMass[e] = 1f / b.Mass[e]; }
            float gbLen = rear ? 0.55f : 0.32f;
            int g0 = AddPart("gearbox", BoxPts(-0.13f, 0.13f, fy + 0.02f, fy + 0.22f, engRear - 0.04f - gbLen, engRear - 0.04f), gbMass, 0.4f, false);   // its mass came off the engine
            int[] gb = Range(g0, 8);
            foreach (int k in gb) Bear(k);
            // stiffness to suit how heavy its nodes are (a small car's gearbox is light): well inside the solver's stable range
            float gk = MathF.Min(1.0e6f, gbMass / 8f * 1.0e5f);
            Box(gb, BeamMaterial.Ductile(gk, 100f, 1.2e5f, 0.2f));
            foreach (int k in new[] { 4, 5, 6, 7 }) Tie(gb[k], engine, 2, BeamMaterial.Ductile(gk * 0.8f, 100f, 8.0e4f, 0.25f));    // bell housing on the engine
            foreach (int k in new[] { 0, 1, 2, 3 }) Tie(gb[k], floor, 2, mount);                                                          // gearbox mount
            v.Under.Add(new UnderPart { Name = "gearbox", Kind = "box", Nodes = gb });
            v.GearboxPart = b.FindPart("gearbox");
            float gbBack = engRear - 0.04f - gbLen;

            if (rear)
            {
                // ---- differential: a heavy iron casing between the rear wheels, carried by the rear subframe ----
                float rz = spec.RearAxleZ;
                int d0 = AddPart("differential", BoxPts(-0.14f, 0.14f, fy - 0.03f, fy + 0.17f, rz - 0.13f, rz + 0.13f), 18f, 0.4f);
                int[] diff = Range(d0, 8);
                foreach (int k in diff) Bear(k);
                // a stiff casing, but its nodes are light: kept well inside what the solver steps stably
                Box(diff, BeamMaterial.Ductile(4.0e5f, 60f, 2.0e5f, 0.2f));
                // carried by both rear pivots and bolted up to the floor: held in every direction, not hung from a hinge
                foreach (int k in diff) Tie(k, pivotsR, 2, BeamMaterial.Ductile(2.5e5f, 50f, 7.0e4f, 0.3f));
                // its upper corners to the floor on their own side: the pivots it hangs from lie on the centre line, so ties
                // there alone would let it roll round that line
                foreach (int k in new[] { 2, 3, 6, 7 })
                {
                    float side = b.Pos[diff[k]].X;
                    Tie(diff[k], floor.FindAll(f => b.Pos[f].X * side > 0f && MathF.Abs(b.Pos[f].X) > 0.3f), 2, BeamMaterial.Ductile(2.5e5f, 50f, 3.0e4f, 0.25f));
                }
                v.Under.Add(new UnderPart { Name = "differential", Kind = "box", Nodes = diff });
                v.DiffPart = b.FindPart("differential");

                // ---- driveshaft: a steel tube from the gearbox to the differential, a bearing hanger in the middle ----
                Vec3 a = new Vec3(0f, fy + 0.08f, gbBack - 0.03f), c = new Vec3(0f, fy + 0.07f, rz + 0.16f);
                int s0 = AddPart("driveshaft", new[] { a, (a + c) * 0.5f, c }, 9f, 0.3f);
                int[] shaft = Range(s0, 3);
                foreach (int k in shaft) Bear(k);
                BeamMaterial tube = BeamMaterial.Ductile(1.5e6f, 150f, 5.0e4f, 0.08f);
                List<int> sb = new List<int> { b.AddBeam(shaft[0], shaft[1], in tube), b.AddBeam(shaft[1], shaft[2], in tube) };
                // the joints at its ends, and the hanger round its middle
                BeamMaterial joint = BeamMaterial.Ductile(8.0e5f, 120f, 4.0e4f, 0.15f);
                // at the gearbox a slip yoke: pushed together (a rear hit drives the axle forward) it slides in and stays in,
                // instead of ramming the gearbox and the engine off their mounts; pulled or bent it holds like the joint it is
                BeamMaterial yoke = joint; yoke.YieldC = 3.0e3f; yoke.BreakStrainC = float.PositiveInfinity;
                foreach (int k in new[] { 2, 3, 6, 7, 0, 1 }) if ((b.Pos[gb[k]] - a).Length < 0.3f) b.AddBeam(shaft[0], gb[k], in yoke);
                foreach (int k in new[] { 4, 5, 6, 7 }) b.AddBeam(shaft[2], diff[k], in joint);
                Tie(shaft[1], floor, 2, BeamMaterial.Fastener(2.0e5f * tieScale, 120f, 6000f));
                v.ShaftBeams = sb.ToArray();
                v.Under.Add(new UnderPart { Name = "driveshaft", Kind = "pipe", Nodes = shaft, Radius = 0.045f });
                v.ShaftPart = b.FindPart("driveshaft");
            }

            // ---- exhaust: from the engine down the right side to the tail, hung on rubber hangers ----
            {
                int n = 6;
                Vec3[] pts = new Vec3[n];
                // a pipe hangs below the floor pan: more room under a high floor, hardly any under a low one
                float drop = Math.Clamp((fy - 0.1f) * 0.25f, 0.02f, 0.08f);
                for (int k = 0; k < n; k++)
                {
                    float t = k / (float)(n - 1);
                    pts[k] = new Vec3(0.3f + 0.05f * t, fy - drop + (k == 0 ? 0.12f : 0f), engFront - 0.1f + (tail + 0.25f - engFront + 0.1f) * t);
                }
                int x0 = AddPart("exhaust", pts, 11f, 0.3f);
                int[] ex = Range(x0, n);
                foreach (int k in ex) Bear(k);
                BeamMaterial pipe = BeamMaterial.Ductile(6.0e5f, 80f, 1.2e4f, 0.25f);
                for (int k = 0; k + 1 < n; k++) b.AddBeam(ex[k], ex[k + 1], in pipe);
                for (int k = 0; k + 2 < n; k++) b.AddBeam(ex[k], ex[k + 2], in pipe);
                b.AddBeam(ex[0], nearest(ex[0], engine, 1)[0], in pipe);                     // the manifold on the engine
                // rubber hangers (well damped, as rubber is): two to the nearest floor, one out to the floor beyond the pipe, so
                // the pipe hangs in a V below the floor and its weight is carried (not by straps lying flat beside it)
                for (int k = 1; k < n; k++)
                {
                    BeamMaterial hanger = BeamMaterial.Fastener(1.2e5f * tieScale, 150f, k % 2 == 0 ? 6000f : 4500f);
                    int node = ex[k];
                    List<int> near2 = floor.FindAll(q => (b.Pos[q] - b.Pos[node]).Length > 0.03f);
                    int[] two = nearest(node, near2, Math.Min(2, near2.Count));
                    foreach (int q in two) b.AddBeam(node, q, in hanger);
                    List<int> outer = floor.FindAll(q => b.Pos[q].X > b.Pos[node].X + 0.1f && Array.IndexOf(two, q) < 0);
                    if (outer.Count > 0) b.AddBeam(node, nearest(node, outer, 1)[0], in hanger);
                    else if (near2.Count > 2) b.AddBeam(node, nearest(node, near2, 3)[2], in hanger);
                }
                v.Under.Add(new UnderPart { Name = "exhaust", Kind = "pipe", Nodes = ex, Radius = 0.035f });
                v.ExhaustPart = b.FindPart("exhaust");
            }

            // ---- fuel tank: a welded steel box behind the rear axle, on two straps ----
            {
                float z1 = spec.RearAxleZ - 0.3f, z0 = MathF.Max(tail + 0.35f, z1 - 0.55f);
                int t0 = AddPart("fuel_tank", BoxPts(-0.36f, 0.36f, fy - 0.01f, fy + 0.2f, z0, z1), 34f, 0.4f);
                int[] tank = Range(t0, 8);
                foreach (int k in tank) Bear(k);
                BeamMaterial sheet = BeamMaterial.Ductile(5.0e5f, 100f, 7.0e3f, 0.3f);
                Box(tank, sheet);
                // held up by its straps, not braced into the floor: in a rear hit the tail crumples round it and tears it loose
                BeamMaterial strap = BeamMaterial.Ductile(2.0e5f * tieScale, 50f, 4.0e3f, 0.15f);
                foreach (int k in tank) Tie(k, floor, 3, strap);
                // its bottom is a surface of its own: kerbs and the road strike it, not just its corners
                Tri(tank[0], tank[1], tank[5]); Tri(tank[0], tank[5], tank[4]);
                v.Under.Add(new UnderPart { Name = "fuel_tank", Kind = "box", Nodes = tank });
                v.TankPart = b.FindPart("fuel_tank");
            }

            // ---- skid plate under the engine ----
            {
                int p0 = AddPart("skid_plate", new[] { new Vec3(-0.34f, fy - 0.03f, engRear), new Vec3(0.34f, fy - 0.03f, engRear), new Vec3(-0.34f, fy - 0.01f, engFront + 0.1f), new Vec3(0.34f, fy - 0.01f, engFront + 0.1f) }, 7f, 0.25f);
                int[] plate = Range(p0, 4);
                foreach (int k in plate) Bear(k);
                BeamMaterial alu = BeamMaterial.Ductile(5.0e5f, 80f, 1.4e4f, 0.35f);
                Box(plate, alu);
                foreach (int k in plate) Tie(k, floor, 3, BeamMaterial.Fastener(2.0e5f * tieScale, 150f, 3000f));
                Tri(plate[0], plate[1], plate[3]); Tri(plate[0], plate[3], plate[2]);
                v.Under.Add(new UnderPart { Name = "skid_plate", Kind = "plate", Nodes = plate });
            }

            // ---- crossmembers: steel beams across the floor ahead of the front and behind the rear axle ----
            foreach (bool front in new[] { true, false })
            {
                float z = front ? spec.FrontAxleZ - 0.55f : spec.RearAxleZ + 0.45f, hw = spec.Width * 0.38f;
                string name = front ? "crossmember_f" : "crossmember_r";
                // not on top of a node already there (two nodes in one place make a joint of nothing): moved along the car
                // until each of its three nodes is clear of the rest
                foreach (float dz in new[] { 0f, -0.08f, 0.08f, -0.16f, 0.16f, -0.24f, 0.24f })
                {
                    bool clear = true;
                    for (int i = 0; i < b.NodeCount && clear; i++)
                        foreach (float x in new[] { -hw, 0f, hw })
                            if ((b.Pos[i] - new Vec3(x, fy - 0.015f, z + dz)).Length < 0.06f) { clear = false; break; }
                    if (clear) { z += dz; break; }
                }
                int c0 = AddPart(name, new[] { new Vec3(-hw, fy - 0.01f, z), new Vec3(0f, fy - 0.02f, z), new Vec3(hw, fy - 0.01f, z) }, 6f, 0.4f);
                int[] cm = Range(c0, 3);
                BeamMaterial rail = BeamMaterial.Ductile(1.0e6f, 150f, 6.0e4f, 0.3f);
                b.AddBeam(cm[0], cm[1], in rail); b.AddBeam(cm[1], cm[2], in rail); b.AddBeam(cm[0], cm[2], in rail);
                // bolted on with some give: a blow from below it takes against the floor (it bears on it), but the subframe it hangs
                // under is already the car's frame there - it must not stiffen that frame, and in a crash its bolts give first
                foreach (int k in cm) Tie(k, floor, 3, BeamMaterial.Ductile(1.0e5f * tieScale, 40f, 1.0e4f, 0.3f));
                v.Under.Add(new UnderPart { Name = name, Kind = "pipe", Nodes = cm, Radius = 0.04f });
            }

            // the car weighs what it did, and its mass is where it was: each new part's weight comes off the shell nodes round
            // it (a tank in the tail lightens the tail, not the whole car) - from those that have room for it (a lighter node
            // steps less stably with the same beams on it; those near the limit keep their mass)
            const float h = 1f / 2000f, limit = 0.85f;
            List<int> shellNodes = new List<int>();
            foreach (Ring r in rings) shellNodes.AddRange(r.All());
            float[] sumK = new float[b.NodeCount], sumC = new float[b.NodeCount];
            for (int i = 0; i < b.BeamCount; i++) { sumK[b.Beams[i].A] += b.Beams[i].K; sumK[b.Beams[i].B] += b.Beams[i].K; sumC[b.Beams[i].A] += b.Beams[i].C; sumC[b.Beams[i].B] += b.Beams[i].C; }
            float[] can = new float[shellNodes.Count];
            for (int k = 0; k < shellNodes.Count; k++)
            {
                int i = shellNodes[k];
                float need = (h * h * sumK[i] + h * sumC[i]) / limit;     // the least mass this node may keep
                can[k] = MathF.Max(0f, b.Mass[i] - need) * 0.5f;
            }
            float owed = 0f;
            foreach ((Vec3 at, float mass) in placed)
            {
                // the nearest shell nodes, enough of them to give twice the part's mass without any giving much
                List<int> order = new List<int>(shellNodes.Count);
                for (int k = 0; k < shellNodes.Count; k++) order.Add(k);
                order.Sort((x, y) => (b.Pos[shellNodes[x]] - at).LengthSquared.CompareTo((b.Pos[shellNodes[y]] - at).LengthSquared));
                int n = 0; float pool = 0f;
                while (n < order.Count && (pool < mass * 2f || n < 12)) pool += can[order[n++]];
                float share = pool > 0f ? MathF.Min(1f, mass / pool) : 0f;
                for (int q = 0; q < n; q++)
                {
                    int k = order[q], i = shellNodes[k];
                    float take = can[k] * share;
                    b.Mass[i] -= take; b.InvMass[i] = 1f / b.Mass[i]; can[k] -= take;
                }
                owed += mass - pool * share;
            }
            if (owed > 1e-4f)
            {
                // whatever the nearby nodes could not give: from all the rest
                float spare = 0f; foreach (float c in can) spare += c;
                float share = spare > 0f ? MathF.Min(1f, owed / spare) : 0f;
                for (int k = 0; k < shellNodes.Count; k++) { int i = shellNodes[k]; b.Mass[i] -= can[k] * share; b.InvMass[i] = 1f / b.Mass[i]; }
            }
        }

        static float Geo2(Vec3 a, Vec3 c) { return MathF.Sqrt((a.X - c.X) * (a.X - c.X) + (a.Z - c.Z) * (a.Z - c.Z)); }

        static float Dist(SoftBody b, int beam, float x, float z) { Vec3 m = (b.Pos[b.Beams[beam].A] + b.Pos[b.Beams[beam].B]) * 0.5f; return (m.X - x) * (m.X - x) + (m.Z - z) * (m.Z - z); }
        /// <summary>Build the underbody parts (always, in the game). Off only to compare with the car without them in tests.</summary>
        public static bool Underbody = true;
        /// <summary>Build the uprights (always, in the game). Off only to compare with the old two-node hub in tests.</summary>
        public static bool Uprights = true;
        /// <summary>A stock car's hood held by pins and resting on the body (always, in the game). Off only to compare with the old fixed hood in tests.</summary>
        public static bool HoodOnPins = true;

        /// <summary>Height of the roof line (the top of the side windows) at <paramref name="z"/>, from the stations.</summary>
        static float RoofLine(VehicleSpec spec, float z)
        {
            List<float[]> top = new List<float[]>();
            Station[] st = spec.Stations;
            for (int i = 0; i < st.Length; i++)
            {
                if (st[i].Kind != StationKind.Cabin) continue;
                bool first = i == 0 || st[i - 1].Kind != StationKind.Cabin, last = i == st.Length - 1 || st[i + 1].Kind != StationKind.Cabin;
                if (first) top.Add(new[] { st[i].Z - 0.02f, spec.BeltY + 0.03f });
                top.Add(new[] { st[i].Z + st[i].RoofShift, st[i].TopY });
                if (last) top.Add(new[] { st[i].Z + 0.22f, spec.BeltY + 0.05f });
            }
            top.Sort((a, b) => a[0].CompareTo(b[0]));
            if (z <= top[0][0]) return top[0][1];
            for (int i = 1; i < top.Count; i++)
                if (z <= top[i][0])
                {
                    float t = (z - top[i - 1][0]) / Math.Max(1e-4f, top[i][0] - top[i - 1][0]);
                    return top[i - 1][1] + (top[i][1] - top[i - 1][1]) * t;
                }
            return top[top.Count - 1][1];
        }

        /// <summary>Top of the wheel arch opening at <paramref name="z"/> (0 where there is no arch), with a little clearance.</summary>
        static float ArchTop(VehicleSpec spec, float z)
        {
            float arch = spec.WheelRadius + 0.1f + 0.05f, best = 0f;
            foreach (float axle in new[] { spec.FrontAxleZ, spec.RearAxleZ })
            {
                float dz = z - axle;
                if (MathF.Abs(dz) < arch) best = MathF.Max(best, spec.WheelRadius + MathF.Sqrt(arch * arch - dz * dz) + 0.03f);
            }
            return best;
        }

        /// <summary>Build door mirrors as parts of their own (off for the harness's bare reference cars).</summary>
        public static bool Mirrors = true;

        /// <summary>
        /// Each door mirror is a small part of its own: four nodes (the foot on the door, the housing's inner and outer
        /// ends and its top) braced into a stiff tetrahedron, about a kilogram. Its foot is screwed to the front door's
        /// hinge-side corner (on a car without opening doors, to the pillar there), so it swings open with the door,
        /// rides every dent of the door, and comes off only when those mounts are torn - after which it is a loose part
        /// that falls and tumbles on its own nodes like any other piece of the car.
        /// </summary>
        static void BuildMirrors(Vehicle v, SoftBody b, VehicleSpec spec, List<int> shell, Func<int, List<int>, int, int[]> nearest)
        {
            float hw = spec.Width * 0.5f, cabinFront = float.MinValue;
            foreach (Station s in spec.Stations) if (s.Kind == StationKind.Cabin) cabinFront = MathF.Max(cabinFront, s.Z);
            if (cabinFront == float.MinValue) return;
            // the same place the body mesh puts the mirror (VehicleVisual.Mirror)
            float cy = spec.BeltY + 0.09f, cz = cabinFront - 0.12f;
            const float mass = 1.0f;
            for (int sideIdx = 0; sideIdx < 2; sideIdx++)
            {
                float side = sideIdx == 0 ? -1f : 1f;
                DoorInfo door = v.Doors.Find(d => d.Front && d.Left == (side < 0f));
                List<int> pool = new List<int>();
                // on the door's shell, not its window frame (a frame that flexes when the door is slammed would swing the
                // mirror on its lever): the belt line and the middle row, at the hinge edge and one column back
                if (door != null) { pool.Add(door.Nodes[2 * 3 + 0]); pool.Add(door.Nodes[1 * 3 + 0]); pool.Add(door.Nodes[2 * 3 + 1]); pool.Add(door.Nodes[1 * 3 + 1]); }
                else
                {
                    // no opening door: the body nodes nearest the mirror's foot, on that side
                    Vec3 foot0 = new Vec3(side * hw * 0.95f, cy - 0.03f, cz);
                    List<int> sideNodes = shell.FindAll(q => b.Pos[q].X * side > hw * 0.6f);
                    sideNodes.Sort((x, y) => (b.Pos[x] - foot0).LengthSquared.CompareTo((b.Pos[y] - foot0).LengthSquared));
                    for (int k = 0; k < Math.Min(4, sideNodes.Count); k++) pool.Add(sideNodes[k]);
                }
                if (pool.Count < 3) continue;
                int part = b.Part(sideIdx == 0 ? "mirror_l" : "mirror_r");
                b.Parts[part].NoSelfContact = true;
                Vec3[] pts =
                {
                    new Vec3(side * (hw * 0.96f + 0.01f), cy - 0.035f, cz + 0.012f),   // foot on the door
                    new Vec3(side * (hw + 0.02f), cy, cz),                            // housing, inner end
                    new Vec3(side * (hw + 0.15f), cy + 0.005f, cz),                   // housing, outer end
                    new Vec3(side * (hw + 0.08f), cy + 0.05f, cz + 0.02f),            // housing, top
                };
                int first = b.NodeCount;
                for (int k = 0; k < 4; k++) b.AddNode(pts[k], mass / 4f, part, 0.5f, spec.Id + "_mirror" + (sideIdx == 0 ? "L" : "R") + k);
                // the mass comes off what it is screwed to, so the car weighs what it did
                foreach (int q in pool) { b.Mass[q] = MathF.Max(b.Mass[q] - mass / pool.Count, b.Mass[q] * 0.5f); b.InvMass[q] = 1f / b.Mass[q]; }
                // a stiff housing (well inside what the solver steps stably for nodes this light)
                float k0 = mass / 4f * 1.0e5f;
                // the housing is a stiff moulding: a door slammed shut does not bend it (it breaks off at its screws first)
                BeamMaterial housing = BeamMaterial.Ductile(k0, 14f, 4000f, 0.4f);
                for (int x = 0; x < 4; x++) for (int y = x + 1; y < 4; y++) b.AddBeam(first + x, first + y, in housing);
                // the screws: the foot and the housing's inner end to the door corner. A knock on the housing from a pole or
                // a passing car tears them; driving, the door slamming, a dent in the door do not
                // the base has some give (a rubber gasket under it): the door panel flexing as it swings and stops would
                // otherwise load stiff screws to breaking. A knock moves the mirror centimetres, and that tears them.
                BeamMaterial screw = BeamMaterial.Fastener(2500f, 6f, 220f);
                // three of its four nodes, so it cannot pivot on its foot
                // each to all four mount points: they are not in one plane (the hinge edge, the belt further back), so the
                // mirror has exactly one place to be - screwed to three points in one plane it could snap through to its
                // reflection in that plane when the door swings
                foreach (int node in new[] { first, first + 1, first + 3 })
                    foreach (int q in pool) v.MirrorMounts[sideIdx].Add(b.AddBeam(node, q, in screw));
                // its skin: four triangles (the body mesh's mirror is bound to these alone)
                int[][] faces = { new[] { 0, 1, 3 }, new[] { 1, 2, 3 }, new[] { 0, 2, 1 }, new[] { 0, 3, 2 } };
                foreach (int[] f in faces) { b.AddTriangle(first + f[0], first + f[1], first + f[2]); v.TriPart.Add(part); v.TriGlass.Add(false); }
                v.MirrorPart[sideIdx] = part;
            }
        }

        static void BuildDoor(Vehicle v, Ring[] rings, VehicleSpec spec, DoorSpec ds, bool left, bool front)
        {
            SoftBody b = v.Body;
            float sx = left ? -1f : 1f, hw = spec.Width * 0.5f;
            string name = "door_" + (front ? "f" : "r") + (left ? "l" : "r");
            int part = b.Part(name);
            DoorInfo d = new DoorInfo { Name = name, Index = v.Doors.Count, Part = part, Left = left, Front = front, ZRear = ds.ZRear, ZFront = ds.ZFront };
            float[] colZ = { ds.ZFront - 0.07f, (ds.ZFront + ds.ZRear) * 0.5f, ds.ZRear + 0.03f };
            float[] rowX = { 0.985f, 1f, 0.965f, 0.8f };
            const float offset = 0.025f;
            d.YBottom = float.MaxValue; d.YTop = 0f;
            for (int c = 0; c < 3; c++)
            {
                float z = colZ[c];
                float yb = MathF.Max(spec.FloorY + 0.1f, ArchTop(spec, z));
                float yBelt = spec.BeltY - 0.02f, yTop = MathF.Max(RoofLine(spec, z) - 0.09f, spec.BeltY + 0.1f);
                float[] rowY = { yb, (yb + yBelt) * 0.5f, yBelt, yTop };
                for (int r = 0; r < 4; r++)
                {
                    d.Nodes[r * 3 + c] = b.AddNode(new Vec3(sx * (hw * rowX[r] + offset), rowY[r], z), DoorNodeMass, part, 0.5f, spec.Id + "_" + name + "_" + r + c);
                    d.YBottom = MathF.Min(d.YBottom, rowY[r]); d.YTop = MathF.Max(d.YTop, rowY[r]);
                }
            }
            // ---- the panel: braced in itself, thin sheet steel ----
            BeamMaterial panel = BeamMaterial.Ductile(4.5e5f, 60f, spec.CellYield * 0.035f, 0.45f);
            panel.Hardening = 0.5f;
            for (int x = 0; x < 12; x++)
                for (int y = x + 1; y < 12; y++)
                    if ((b.Pos[d.Nodes[x]] - b.Pos[d.Nodes[y]]).Length < 0.9f) d.Panel.Add(b.AddBeam(d.Nodes[x], d.Nodes[y], in panel));

            // ---- hinges: two pivots on the front edge; every panel node is tied to both, so the door can only swing ----
            float zp = ds.ZFront + 0.01f;
            float ypLow = b.Pos[d.Nodes[0]].Y + 0.08f, ypHigh = spec.BeltY - 0.08f;
            d.PivotLow = b.AddNode(new Vec3(sx * (hw * 0.99f + 0.02f), ypLow, zp), DoorPivotMass, part, 0.5f, spec.Id + "_" + name + "_pl");
            d.PivotHigh = b.AddNode(new Vec3(sx * (hw * 0.985f + 0.02f), ypHigh, zp), DoorPivotMass, part, 0.5f, spec.Id + "_" + name + "_ph");
            BeamMaterial arm = BeamMaterial.Ductile(3.0e5f, 40f, spec.CellYield * 0.12f, 0.4f);
            foreach (int node in d.Nodes) { d.Panel.Add(b.AddBeam(node, d.PivotLow, in arm)); d.Panel.Add(b.AddBeam(node, d.PivotHigh, in arm)); }
            b.AddBeam(d.PivotLow, d.PivotHigh, in arm);

            // body nodes on this side of the car (and the floor centre line), for mounts, latches and seals
            List<int> sideNodes = new List<int>(), centre = new List<int>();
            foreach (Ring r in rings)
                foreach (int node in r.All())
                {
                    float x = b.Pos[node].X;
                    if (x * sx > hw * 0.3f) sideNodes.Add(node);
                    else if (MathF.Abs(x) < 0.01f && b.NodePart[node] == b.FindPart("cabin")) centre.Add(node);
                }
            // nearest first; ties broken by position so both sides of the car pick mirror images
            Func<Vec3, List<int>, int, int[]> nearest = (p, pool, count) => pool
                .OrderBy(i => MathF.Round((b.Pos[i] - p).Length * 1e4f))
                .ThenBy(i => b.Pos[i].Z).ThenBy(i => b.Pos[i].Y)
                .Take(count).ToArray();

            BeamMaterial mount = BeamMaterial.Ductile(4.0e5f, 60f, spec.CellYield * 0.1f, 0.25f);
            foreach (int pv in new[] { d.PivotLow, d.PivotHigh })
            {
                foreach (int h in nearest(b.Pos[pv], sideNodes, 4)) d.Mounts.Add(b.AddBeam(pv, h, in mount));
                d.Mounts.Add(b.AddBeam(pv, nearest(b.Pos[pv], centre, 1)[0], in mount));
            }

            // ---- latch at the rear edge: brittle, and it can be released ----
            BeamMaterial latch = BeamMaterial.Fastener(2.5e5f, 30f, 2.4e4f);
            for (int r = 1; r <= 2; r++)
            {
                int node = d.Nodes[r * 3 + 2];
                Vec3 behind = b.Pos[node] + new Vec3(0f, 0f, -0.08f);
                foreach (int h in nearest(behind, sideNodes, 2)) d.Latches.Add(b.AddBeam(node, h, in latch));
            }

            // ---- seals: the shut door rests on the body (compression only) ----
            BeamMaterial seal = BeamMaterial.Ductile(2.0e5f, 30f, spec.CellYield * 0.3f, 10f);
            // (not along the hinge edge: that edge swings inwards a little as the door opens)
            for (int r = 0; r < 3; r++)
                for (int c = 1; c < 3; c++)
                {
                    int node = d.Nodes[r * 3 + c];
                    foreach (int h in nearest(b.Pos[node], sideNodes, 2)) d.Seals.Add(b.AddBeam(node, h, in seal, BeamKind.Support));
                }

            // ---- angle reference and the check strap ----
            d.Edge = d.Nodes[1 * 3 + 2];
            d.Frame = nearest(b.Pos[d.Edge] + new Vec3(0f, 0f, -0.1f), sideNodes, 1)[0];
            Vec3 p0 = b.Pos[d.PivotLow], axis = (b.Pos[d.PivotHigh] - p0).Normalized;
            Vec3 outward = new Vec3(sx, 0f, 0f);
            Vec3 rd = b.Pos[d.Edge] - p0; rd = rd - axis * Vec3.Dot(rd, axis);
            d.Sign = Vec3.Dot(Vec3.Cross(axis, rd), outward) > 0f ? 1f : -1f;
            d.Angle0 = d.Sign * DoorSystem.RawAngle(b, d);
            d.ApertureA = nearest(new Vec3(sx * hw, b.Pos[d.Nodes[3]].Y, ds.ZFront + 0.05f), sideNodes, 1)[0];
            d.ApertureB = nearest(new Vec3(sx * hw, b.Pos[d.Nodes[5]].Y, ds.ZRear - 0.05f), sideNodes, 1)[0];
            d.Aperture0 = (b.Pos[d.ApertureA] - b.Pos[d.ApertureB]).Length;
            float inertia = 0f;
            foreach (int node in d.Nodes) { Vec3 r = b.Pos[node] - p0; r = r - axis * Vec3.Dot(r, axis); inertia += DoorNodeMass * r.LengthSquared; }
            d.Inertia = inertia;
            int strapDoor = d.Nodes[1 * 3 + 1];
            int anchor = nearest(new Vec3(0f, spec.FloorY, ds.ZFront), centre, 1)[0];
            float shut = (b.Pos[strapDoor] - b.Pos[anchor]).Length;
            float open = (DoorSystem.Rotate(b.Pos[strapDoor], p0, axis, d.Sign * (d.MaxAngle + 0.08f)) - b.Pos[anchor]).Length;
            if (open > shut + 0.05f)
            {
                BeamMaterial strap = BeamMaterial.Ductile(2.0e5f, 20f, 6.0e3f, 0.3f);
                d.Strap = b.AddBeam(strapDoor, anchor, in strap, BeamKind.Strap);
                b.Beams[d.Strap].Rest = open; b.Beams[d.Strap].Rest0 = open;
            }

            // ---- collision skin of the door ----
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 2; c++)
                {
                    int a0 = d.Nodes[r * 3 + c], a1 = d.Nodes[r * 3 + c + 1], b0 = d.Nodes[(r + 1) * 3 + c], b1 = d.Nodes[(r + 1) * 3 + c + 1];
                    Tri(v, a0, a1, b1, part); Tri(v, a0, b1, b0, part);
                }
            v.Doors.Add(d);
        }

        static bool HasKind(Station[] st, StationKind k) { foreach (Station s in st) if (s.Kind == k) return true; return false; }

        static void Tri(Vehicle v, int a, int b, int c, int part = -1)
        {
            SoftBody body = v.Body;
            body.AddTriangle(a, b, c);
            int pa = body.NodePart[a], pb = body.NodePart[b], pc = body.NodePart[c];
            v.TriGlass.Add(false);
            v.TriPart.Add(part >= 0 ? part : pa == pb || pa == pc ? pa : pb == pc ? pb : pa);
        }

        /// <summary>Triangulates the band between two node chains of possibly different length.</summary>
        static void Strip(Vehicle v, int[] a, int[] b)
        {
            int i = 0, j = 0;
            while (i + 1 < a.Length || j + 1 < b.Length)
            {
                bool advanceA = j + 1 >= b.Length || (i + 1 < a.Length && (float)(i + 1) / (a.Length - 1) <= (float)(j + 1) / (b.Length - 1));
                if (advanceA) { Tri(v, a[i], a[i + 1], b[j]); i++; }
                else { Tri(v, a[i], b[j + 1], b[j]); j++; }
            }
        }

        static void Cap(Vehicle v, Ring r)
        {
            List<int> loop = new List<int>(r.Side(true));
            int[] top = r.Top();
            if (top != null) for (int i = r.Cabin ? 1 : 1; i + 1 < top.Length; i++) loop.Add(top[i]);
            int[] right = r.Side(false);
            for (int i = right.Length - 1; i >= 0; i--) loop.Add(right[i]);
            for (int i = 0; i + 1 < loop.Count; i++) Tri(v, r.F[1], loop[i], loop[i + 1]);
        }
    }
}
