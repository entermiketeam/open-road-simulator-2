using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Vehicles
{
    /// <summary>What the driver is doing. Values are already in their final ranges.</summary>
    public struct DriverInput
    {
        /// <summary>0..1</summary>
        public float Throttle, Brake;
        /// <summary>-1 (left) .. 1 (right)</summary>
        public float Steer;
    }

    /// <summary>
    /// Drivetrain, brakes, steering and tyres of one car. Runs inside the solver every substep and
    /// pushes on the hub nodes, so whatever happens to the suspension geometry in a crash changes
    /// how the car drives afterwards. Engine health follows the damage of the engine bay parts.
    /// </summary>
    public sealed class VehicleController : IForceGenerator
    {
        readonly bool[] _mirrorGone = new bool[2];
        public readonly Vehicle Car;
        public DriverInput Input;
        public float SteerSensitivity = 1f;
        /// <summary>Parking brake on and gearbox in neutral: the car stays where it is.</summary>
        public bool Parked;
        /// <summary>Holding the brake at a standstill selects reverse (player). Computer drivers turn this off.</summary>
        public bool AutoReverse = true;
        /// <summary>Share of the normal air drag the car feels (below 1 in another car's slipstream).</summary>
        public float DragScale = 1f;
        /// <summary>Share of the front / rear downforce the car gets: a car in "dirty air" behind another loses front grip.</summary>
        public float FrontDownforceScale = 1f, RearDownforceScale = 1f;
        /// <summary>Roof flaps are standing up (more than half open).</summary>
        public bool RoofFlaps;
        /// <summary>
        /// Roof flaps of a stock car, 0 = flat in the roof, 1 = fully up. They pop up when the car slides well sideways
        /// or is about to leave the ground in a crash, spoil the airflow over the roof (almost no lift is left) and
        /// act as air brakes that slow the slide down a little. They fold down again once the car is straight.
        /// </summary>
        public float FlapOpen;
        /// <summary>Why the flaps last went up: 1 slide, 2 lift-off (airborne, nose up, rising, heeled over).</summary>
        public int FlapReason;
        /// <summary>Test hook: stock cars without working roof flaps.</summary>
        public static bool FlapsEnabled = true;
        /// <summary>Drag of the raised flaps (m^2, drag coefficient times area), on top of the car's own.</summary>
        public static float FlapDragArea = 2.0f;
        float _flapHold;
        /// <summary>Test hook: scales the lift of a car moving sideways or backwards.</summary>
        public static float SideLiftScale = 1f;
        /// <summary>How much of its peak friction a tyre loses when it slides fully sideways.</summary>
        public static float SlideFalloff = 0.3f;
        /// <summary>Grip of the surface under each wheel (1 = dry asphalt), for the HUD and the AI.</summary>
        public float SurfaceGrip = 1f;
        public bool Submerged;

        // ---- engine state ----
        public float Rpm = 800f;
        /// <summary>0 = neutral (parked), -1 = reverse, 1.. = forward gears.</summary>
        public int Gear = 1;
        public bool EngineRunning = true;
        /// <summary>1 = healthy, 0 = destroyed.</summary>
        public float EngineHealth = 1f;
        public float CoolantTemp = 90f;
        public bool RadiatorLeaking, FuelLeaking, IntakeDamaged, ExhaustDamaged;
        // ---- the underbody ----
        /// <summary>The gearbox is smashed (no drive at all); the driveshaft or the differential is broken (no drive to the rear wheels).</summary>
        public bool GearboxBroken, RearDriveLost;
        /// <summary>The fuel tank is holed, and the fuel left (1 = full). With none left the engine stops.</summary>
        public bool TankLeaking;
        public float Fuel = 1f;
        /// <summary>Coolant left in the system (1 = full) and how fast a damaged radiator is losing it (per second).</summary>
        public float Coolant = 1f, LeakRate;
        /// <summary>The engine is mechanically finished: the starter cannot bring it back (destroyed, seized, torn off its mounts, no fuel).</summary>
        public bool EngineDead { get { return EngineHealth < 0.15f || Car.Body.Parts[_enginePart].Detached || (FuelLeaking && IntakeDamaged) || Fuel <= 0f; } }
        public int MountsBroken;
        /// <summary>Signed speed along the car's own forward axis, m/s.</summary>
        public float Speed;
        public float Steer;
        /// <summary>The player drives this car: full steering lock while it slides, to catch it with countersteer.</summary>
        public bool CountersteerLock;

        // ---- the player's controls: manual gearbox, handbrake, ignition ----
        /// <summary>
        /// A manual gearbox (the player's car): the driver picks every gear, a friction clutch links engine and gearbox,
        /// and nothing shifts or reverses by itself. Off, the car has the automatic with a torque converter (computer drivers).
        /// The clutch pedal is worked for the driver: in for a shift, let out as the revs rise to pull away, dipped before the
        /// engine would be dragged below idle - the way a driver uses it, so the car neither stalls nor shifts on its own.
        /// </summary>
        public bool Manual;
        /// <summary>Clutch engagement, 0 pedal down .. 1 fully let out (manual only).</summary>
        public float Clutch = 1f;
        /// <summary>Handbrake lever, 0 released .. 1 pulled hard. It clamps the rear brakes only.</summary>
        public float Handbrake;
        /// <summary>Seconds left of the starter turning the engine over (0 = not cranking).</summary>
        public float Crank;
        /// <summary>Why the last shift was refused (0 none, 1 grinding into reverse or forward against the roll, 2 it would over-rev, 3 no such gear); cleared by the reader.</summary>
        public int ShiftRefused;
        /// <summary>The last start ended without the engine catching (no fuel, destroyed, under water).</summary>
        public bool StartFailed;
        /// <summary>Clamping torque of the handbrake on each rear wheel, N·m: enough to lock them on any surface.</summary>
        public const float HandbrakeTorque = 2600f;
        /// <summary>Time with the clutch down for a manual shift, s.</summary>
        public const float ShiftTime = 0.26f;
        const float CrankTime = 0.85f, CrankRpm = 260f;
        float _crankPhase;

        /// <summary>
        /// The driver moves the gear lever (manual): -1 reverse, 0 neutral, 1 .. the car's gear count.
        /// A gear that cannot go in is refused: reverse (or a forward gear) while the car still rolls the other way,
        /// or a downshift that would throw the engine past its red line.
        /// </summary>
        public bool SelectGear(int gear)
        {
            VehicleSpec s = Car.Spec;
            if (gear < -1 || gear > s.Gears.Length) { ShiftRefused = 3; return false; }
            if (gear == Gear) return true;
            if ((gear < 0 && Speed > 1.2f) || (gear > 0 && Speed < -1.2f)) { ShiftRefused = 1; return false; }
            if (gear > 0)
            {
                float wheel = 0f; int n = 0;
                foreach (WheelInfo w in Car.Wheels) if (w.Driven) { wheel += w.Spin; n++; }
                float rpm = MathF.Abs(wheel / Math.Max(1, n) * s.Gears[gear - 1] * s.FinalDrive) * (30f / MathF.PI);
                if (rpm > s.Redline * 1.08f) { ShiftRefused = 2; return false; }
            }
            Gear = gear;
            if (Manual) { _shiftTimer = gear == 0 ? 0f : ShiftTime; Clutch = 0f; }
            return true;
        }

        /// <summary>The ignition key: a running engine is switched off; a stopped one is turned over by the starter until it catches.</summary>
        public void ToggleIgnition()
        {
            if (EngineRunning) { EngineRunning = false; Crank = 0f; return; }
            if (Crank > 0f) return;
            Crank = CrankTime; StartFailed = false;
        }

        const float IdleRpm = 800f, EngineInertia = 0.25f, WheelInertia = 1.4f;
        const float TyreStiffness = 2.4e5f, TyreDamping = 2200f;
        // ---- tyre damage (per second, or per m/s of a jolt) ----
        /// <summary>A jolt to the hub up to this (m/s²) is ordinary bumps; beyond it the tyre is cut.</summary>
        public static float ImpactTolerance = 900f;
        /// <summary>Tyre structure lost per m/s of jolt beyond the tolerance.</summary>
        public static float ImpactCut = 0.05f;
        // ---- tyre heat, smoke, rubber, blowouts, the wheel's mounts ----
        const float AmbientTemp = 25f, TyreHeat = 3.3e-4f, SurfaceHeat = 2.5e-3f, BlisterTemp = 230f, BlowoutTemp = 250f;
        /// <summary>Sliding speeds (m/s) at which a tyre starts to leave rubber on the road, and to smoke.</summary>
        const float MarkSlip = 3f, SmokeSlip = 3f;
        /// <summary>A single cut this deep splits the carcass: the tyre blows.</summary>
        const float BlowoutCut = 0.3f;
        /// <summary>A flat tyre flailing on its rim throws a chunk of tread every this many metres.</summary>
        const float ShredEvery = 9f;
        /// <summary>Jolt (m/s beyond the tyre's tolerance) a wheel's mounts take before they start to give, the strain per m/s beyond it, and the load (x static) that strains them.</summary>
        const float MountJolt = 15f, MountStrain = 0.06f, MountOverload = 14f;
        /// <summary>Time over which a jolt to the hub is smoothed before it counts, s.</summary>
        const float JoltSmoothing = 0.006f;
        /// <summary>A bare rim pounded far beyond its load (x static) bends, so much per second per unit.</summary>
        const float OverloadFrom = 6f, OverloadCut = 0.8f;
        /// <summary>Structure lost per second per metre the rim pinches the tyre into the road.</summary>
        const float PinchCut = 300f;
        /// <summary>Lost per metre run per unit of missing pressure (below half).</summary>
        const float FlatShred = 0.02f;
        /// <summary>Lost per second per m/s of sliding (beyond 3 m/s) per unit of load.</summary>
        const float ScrubWear = 0.0006f;
        /// <summary>A tyre cut below this structure leaks, the faster the worse the cut (per second per unit).</summary>
        const float LeakBelow = 0.85f, TyreLeakRate = 1.2f;
        /// <summary>Friction of a bare steel rim and of a collapsed one on the road, and how fast the road grinds a rim away (per metre).</summary>
        const float RimGrip = 0.32f, CollapsedRimGrip = 0.55f, RimGrind = 0.0015f;
        float Grip { get { return Car.Spec.Grip; } }
        float _shiftTimer, _damageClock;
        bool _spinInitialised;
        readonly int _engineMountBeams, _enginePart, _hoodPart;
        readonly int[] _hoodNodes, _hoodFrontEdge;
        /// <summary>Nodes of parts that have been torn off (null while nothing has).</summary>
        bool[] _looseNode;
        /// <summary>Share of the hood's pins pulled out, 0 .. 1.</summary>
        public float HoodLoose;
        /// <summary>Throttle against the brake at a standstill: the driven wheels spin up (see <see cref="Apply"/>).</summary>
        public bool Burnout;
        /// <summary>A hood this loose (share of what holds it torn or pulled out) is held by too little to stay on: the rest tears.</summary>
        public const float HoodTearsAt = 0.06f;
        /// <summary>A hood pin holds this pull (N) for good; beyond it, so much pulling (N*s) works it out of its hole.</summary>
        const float PinHold = 7000f, PinWork = 60f;
        float[] _pinWork;
        /// <summary>Area of a loose hood the air lifts, m².</summary>
        const float HoodLiftArea = 1.6f;

        public VehicleController(Vehicle car)
        {
            Car = car;
            _enginePart = car.Body.FindPart("engine");
            _hoodPart = car.Body.FindPart("hood");
            List<int> hood = new List<int>();
            for (int i = 0; i < car.Body.NodeCount; i++) if (car.Body.NodePart[i] == _hoodPart) hood.Add(i);
            _hoodNodes = hood.ToArray();
            // the beams along the front half of the hood's edge, where it rests on the body
            List<int> front = new List<int>();
            if (_hoodPart >= 0 && _hoodNodes.Length > 0)
            {
                float zc = 0f; foreach (int i in _hoodNodes) zc += car.Body.Pos[i].Z; zc /= _hoodNodes.Length;
                for (int i = 0; i < car.Body.BeamCount; i++)
                {
                    int pa = car.Body.NodePart[car.Body.Beams[i].A], pb = car.Body.NodePart[car.Body.Beams[i].B];
                    if (pa == pb || (pa != _hoodPart && pb != _hoodPart)) continue;
                    int hn = pa == _hoodPart ? car.Body.Beams[i].A : car.Body.Beams[i].B;
                    if (car.Body.Pos[hn].Z > zc) front.Add(i);
                }
            }
            _hoodFrontEdge = front.ToArray();
            _engineMountBeams = car.Body.Parts[_enginePart].AttachmentBeams;
        }

        static float RadS(float rpm) { return rpm * (MathF.PI / 30f); }

        /// <summary>
        /// Engine and gearbox through a dry friction clutch. Engaged and not slipping it is a solid link: the engine turns
        /// exactly as fast as the gearbox makes it, and all of its torque (or its drag on a closed throttle - engine
        /// braking) goes to the wheels. Slipping, it passes friction torque up to its capacity, which the pedal sets.
        /// Returns the torque on the driven axle.
        /// </summary>
        float ManualDrive(VehicleSpec spec, float throttle, float driveSpin, float ratio, float h)
        {
            // the driver lifts off while the clutch is down for a shift, so the engine does not flare to the limiter
            if (_shiftTimer > 0f) throttle = 0f;
            float wheelSide = driveSpin * ratio;                       // rad/s the gearbox input turns at
            float wheelRpm = MathF.Abs(wheelSide) * (30f / MathF.PI);
            // the pedal: down for a shift and in neutral; let out to pull away as the revs rise; dipped if the engine
            // would be dragged below idle; held down with the handbrake pulled unless the driver is powering through
            float target;
            if (Gear == 0 || _shiftTimer > 0f) target = 0f;
            else
            {
                // pulling away: the harder the driver presses, the higher the revs he lets the clutch bite at, and the quicker
                float launch = throttle > 0.02f ? Math.Clamp((Rpm - (950f + 1300f * throttle)) / (600f + 500f * throttle), 0f, 1f) : 0f;
                float rolling = Math.Clamp((wheelRpm - IdleRpm * 0.85f) / 450f, 0f, 1f);
                target = MathF.Max(launch, rolling);
                if (Handbrake > 0.4f && throttle < 0.6f) target = 0f;
            }
            // (let out briskly after a shift on the move, gently when pulling away from rest)
            Clutch += Math.Clamp(target - Clutch, -10f * h, (wheelRpm > 1300f ? 6f : 2.2f + 3.5f * throttle) * h);
            float idleAssist = Rpm < IdleRpm ? (IdleRpm - Rpm) * 0.004f : 0f;
            float te = EngineTorque(Rpm, MathF.Min(1f, throttle + idleAssist));
            // a closed throttle: the pistons pump against a vacuum - the revs drop quickly when the clutch is in and
            // the engine holds the car back when it is out (engine braking)
            te -= (1f - MathF.Min(1f, throttle + idleAssist)) * spec.PeakTorque * 0.24f * Math.Clamp((Rpm - IdleRpm) / (spec.Redline - IdleRpm), 0f, 1f);
            float capacity = spec.PeakTorque * 1.5f * Clutch * Clutch;
            float slip = RadS(Rpm) - wheelSide;
            float tc;
            if (Clutch > 0.97f && MathF.Abs(slip) < 12f && wheelRpm > IdleRpm * 0.6f && MathF.Abs(te) < capacity)
            {
                // locked: the engine follows the wheels; its torque goes straight through
                Rpm = wheelRpm; tc = te;
            }
            else
            {
                tc = Math.Clamp(slip * 7f, -capacity, capacity);
                Rpm += (te - tc) / EngineInertia * h * (30f / MathF.PI);
                if (Rpm < 0f) Rpm = 0f;
            }
            if (Rpm < 350f && Clutch < 0.5f) Rpm = MathF.Max(Rpm, 350f);   // a dipped clutch: nothing drags the engine down
            if (Rpm < 350f) { EngineRunning = false; Rpm = 0f; return 0f; }   // stalled
            return tc * ratio;
        }

        float EngineTorque(float rpm, float throttle)
        {
            VehicleSpec s = Car.Spec;
            // Bell-shaped torque curve around the peak, falling off towards the red line.
            float x = (rpm - s.PeakRpm) / (s.Redline * 0.75f);
            // below the peak an engine still pulls with about half its best torque; past the peak it falls away
            float full = s.PeakTorque * MathF.Max(rpm < s.PeakRpm ? 0.5f : 0.25f, 1f - x * x);
            if (s.TurboBoost > 0f)
            {
                // the turbo needs exhaust flow: no boost low down, full boost from about peak torque
                float spool = Math.Clamp((rpm - s.PeakRpm * 0.45f) / (s.PeakRpm * 0.45f), 0f, 1f);
                full *= 1f + s.TurboBoost * 0.45f * spool * spool * (3f - 2f * spool);
            }
            if (rpm > s.Redline) full *= MathF.Max(0f, 1f - (rpm - s.Redline) / 300f); // limiter
            float power = EngineHealth * (IntakeDamaged ? 0.6f : 1f) * (FuelLeaking ? 0.7f : 1f);
            float friction = 0.03f * s.PeakTorque + rpm * 0.006f; // pumping and friction losses
            return full * throttle * power - friction;
        }

        public void Apply(World world, float h)
        {
            SoftBody b = Car.Body;
            if (b.Frozen) return;
            VehicleSpec spec = Car.Spec;

            // ---- car frame from the cabin floor ----
            Vec3 fwd = (b.Pos[Car.RefFront] - b.Pos[Car.RefRear]).Normalized;
            Speed = Vec3.Dot((b.Vel[Car.RefFront] + b.Vel[Car.RefRear]) * 0.5f, fwd);
            if (!_spinInitialised)
            {
                foreach (WheelInfo w in Car.Wheels) w.Spin = Speed / w.Radius;
                Rpm = IdleRpm; _spinInitialised = true;
            }

            // ---- driver: S brakes, and reverses once the car has stopped ----
            float throttle = Input.Throttle, brake = Input.Brake;
            // a burnout: full throttle against the brake, nearly standing - the brake holds only the front wheels (a
            // line lock) and nothing holds the driven wheels back: they spin, heat their tyres and smoke
            Burnout = throttle > 0.8f && brake > 0.5f && MathF.Abs(Speed) < 8f && spec.RearDrive && !spec.AllWheelDrive;
            // (a manual gearbox stays in whatever gear the driver put it in: W is the throttle, S the brake, in reverse too)
            if (Manual) { }
            else if (Parked) Gear = 1;
            else if (AutoReverse && Gear >= 0 && Speed < 0.6f && Input.Brake > 0.1f && Input.Throttle < 0.05f) Gear = -1;
            else if (Gear < 0 && Input.Throttle > 0.1f && Speed > -0.6f) Gear = 1;
            if (!Manual && Gear == 0) Gear = 1;
            if (Gear < 0 && !Manual) { throttle = Input.Brake; brake = Input.Throttle; }
            if (Parked) { throttle = 0f; brake = 1f; }

            // steering is quick at parking speed and calm on the highway
            float maxAngle = (0.6f - 0.53f * MathF.Min(1f, MathF.Abs(Speed) / 30f)) * SteerSensitivity;
            // ... but a car sliding sideways can be caught: the full lock is there for countersteering as far as the slide
            // goes (a real car has its full lock at any speed; the calmer steering above is for driving straight). For the
            // player: the computer drivers' steering is tuned to the calmer range and they do not drift.
            if (CountersteerLock)
            {
                SoftBody sb = Car.Body;
                Vec3 vc = (sb.Vel[Car.RefFront] + sb.Vel[Car.RefRear]) * 0.5f, hf = (sb.Pos[Car.RefFront] - sb.Pos[Car.RefRear]).Normalized;
                float vAlong = Vec3.Dot(vc, hf), vAcross = (vc - hf * vAlong).Length;
                if (vc.Length > 3f) maxAngle = MathF.Max(maxAngle, MathF.Min(0.6f * SteerSensitivity, MathF.Atan2(vAcross, MathF.Abs(vAlong)) * 1.1f + 0.12f));
            }
            float target = Input.Steer * maxAngle;
            Steer += Math.Clamp(target - Steer, -2.2f * h, 2.2f * h);

            // ---- gearbox ----
            float driveSpin = 0f; int driven = 0;
            foreach (WheelInfo w in Car.Wheels) if (w.Driven) { driveSpin += w.Spin; driven++; }
            driveSpin /= Math.Max(1, driven);
            float ratio = Gear == 0 ? 0f : (Gear < 0 ? -spec.Gears[0] : spec.Gears[Math.Min(spec.Gears.Length, Gear) - 1]) * spec.FinalDrive;
            _shiftTimer -= h;
            if (!Manual && Gear > 0 && _shiftTimer <= 0f)
            {
                float rpmFromWheels = MathF.Abs(driveSpin * ratio) * (30f / MathF.PI);
                float kickdown = spec.PeakRpm * (throttle > 0.7f ? 1.15f : 0.75f);
                // An engine flaring against a slipping converter is not a reason to change up if the next gear would
                // at once be low enough to change down again: that hunted between two gears every half second and
                // kicked the driven wheels with a torque step each time.
                bool flare = Rpm > spec.Redline * 0.96f && rpmFromWheels > kickdown * 1.05f;
                if ((rpmFromWheels > spec.Redline * 0.9f || flare) && Gear < spec.Gears.Length) { Gear++; _shiftTimer = 0.45f; }
                else if (Gear > 1 && rpmFromWheels * spec.Gears[Gear - 2] / spec.Gears[Gear - 1] < kickdown) { Gear--; _shiftTimer = 0.45f; }
            }

            // ---- engine and clutch (a slipping coupling, like a torque converter) ----
            UpdateDamage(world, h);
            // a hood pin pulls out of its hole when it has been pulled hard enough for long enough
            if (Car.Spec.Racing && Car.HoodPins.Length > 0)
            {
                if (_pinWork == null || _pinWork.Length != Car.HoodPins.Length) _pinWork = new float[Car.HoodPins.Length];
                for (int k = 0; k < Car.HoodPins.Length; k++)
                {
                    ref Beam pin = ref b.Beams[Car.HoodPins[k]];
                    if (pin.Broken) continue;
                    float pull = pin.K * ((b.Pos[pin.B] - b.Pos[pin.A]).Length - pin.Rest);
                    if (pull > PinHold) { _pinWork[k] += (pull - PinHold) * h; if (_pinWork[k] > PinWork) b.Break(Car.HoodPins[k]); }
                }
            }
            if (EngineRunning && world.WaterLevel > float.NegativeInfinity)
            {
                // the air intake sits on top of the engine: once it is under water, the engine hydrolocks
                Vec3 top = b.Pos[Car.EngineNodes[2]];
                Submerged = top.Y < world.WaterLevel;
                if (Submerged) { EngineRunning = false; EngineHealth = MathF.Min(EngineHealth, 0.1f); }
            }
            float wheelTorque = 0f;
            // the starter: it turns the engine over at a few hundred rpm until it catches - or does not
            if (Crank > 0f && !EngineRunning)
            {
                Crank -= h; _crankPhase += h * 9f;
                Rpm += (CrankRpm * (1f + 0.25f * MathF.Sin(_crankPhase * 6.283f)) - Rpm) * MathF.Min(1f, 25f * h);
                if (Crank <= 0f)
                {
                    Crank = 0f;
                    if (EngineDead || Submerged) { StartFailed = true; Rpm = 0f; }
                    else { EngineRunning = true; Rpm = IdleRpm * 1.45f; }   // it catches and flares, then settles to idle
                }
            }
            else if (EngineRunning && Manual)
                wheelTorque = ManualDrive(spec, throttle, driveSpin, ratio, h);
            else if (EngineRunning)
            {
                float idleAssist = Rpm < IdleRpm ? (IdleRpm - Rpm) * 0.004f : 0f;
                float te = EngineTorque(Rpm, MathF.Min(1f, throttle + idleAssist));
                float slip = RadS(Rpm) - driveSpin * ratio;
                // A torque converter: its capacity grows with the square of engine speed up to the stall speed, so the
                // engine can rev up off idle and the car only creeps; at high slip it multiplies the torque (up to x2)
                // and locks up at cruise. Output power never exceeds input power (multiplication x speed ratio <= 0.85).
                float stall = Math.Clamp(spec.PeakRpm * 0.42f, 1800f, 3000f);
                float fill = Math.Clamp((Rpm - 650f) / (stall - 650f), 0f, 1f);
                float capacity = spec.PeakTorque * 1.6f * fill * fill;
                float speedRatio = Math.Clamp(driveSpin * ratio / MathF.Max(1f, RadS(Rpm)), 0f, 1f);
                float multiply = 1f + Math.Clamp(1f - speedRatio / 0.85f, 0f, 1f);
                float tc = _shiftTimer > 0.3f || Parked ? 0f : Math.Clamp(slip * 6f, -capacity, capacity);
                // Traction control: never send more torque than the driven tyres can put on the road.
                float gripTorque = 0f;
                foreach (WheelInfo w in Car.Wheels) if (w.Driven) gripTorque += Grip * SurfaceGrip * 1.0f * w.Load * w.Radius; // keeps some grip in reserve for cornering
                float limit = gripTorque / MathF.Abs(ratio * multiply);
                if (tc > limit && !Burnout)
                {
                    // ... and close the throttle to match, so the engine does not run away against a slipping clutch
                    tc = limit;
                    if (te > limit + 20f) te = limit + 20f;
                }
                Rpm += (te - tc) / EngineInertia * h * (30f / MathF.PI);
                if (Rpm < 350f) { EngineRunning = false; Rpm = 0f; } // stalled
                wheelTorque = tc * ratio * (tc > 0f ? multiply : 1f);
            }
            else if (Crank <= 0f) Rpm = MathF.Max(0f, Rpm - 1500f * h);

            // ---- aerodynamics: drag on the whole car, downforce on the axles ----
            Vec3 vCar = (b.Vel[Car.RefFront] + b.Vel[Car.RefRear]) * 0.5f;
            float v2 = vCar.LengthSquared;
            if (v2 > 1f)
            {
                const float halfRho = 0.6f;
                Vec3 drag = vCar * (-halfRho * spec.CdA * DragScale * MathF.Sqrt(v2) / b.TotalMassCached);
                // (a part torn off - a hood, a wheel - flies through the air on its own: none of the car's airflow acts on it)
                bool[] loose = _looseNode;
                for (int i = 0, nodes = b.NodeCount; i < nodes; i++) if (loose == null || !loose[i]) b.Force[i] = b.Force[i] + drag * b.Mass[i];
                float vf = Vec3.Dot(vCar, fwd);
                if (vf > 1f)
                {
                    Vec3 bodyUp = Vec3.Cross(b.Pos[Car.RefLeft] - b.Pos[Car.RefRear], fwd).Normalized;
                    if (bodyUp.Y < 0f) bodyUp = -bodyUp;
                    float q = halfRho * vf * vf;
                    // Downforce presses on the whole body panel by panel, not on the suspension pivots: each node
                    // takes a share by its mass and by where it sits between the axles, so the front and rear totals
                    // (and the centre of pressure) are exactly the specified ones.
                    if (_aeroF == null) AeroWeights();
                    float ff = q * spec.LiftFront * FrontDownforceScale, fr = q * spec.LiftRear * RearDownforceScale;
                    for (int i = 0, nodes = b.NodeCount; i < nodes; i++)
                        if (loose == null || !loose[i]) b.Force[i] = b.Force[i] - bodyUp * (b.Mass[i] * (_aeroF[i] * ff + _aeroR[i] * fr));
                    // a hood with its pins pulled out at the front: the air gets under it and lifts it - the harder, the
                    // faster the car goes and the looser the hood, until it tears off
                    if (HoodLoose > 0.04f && _hoodNodes.Length > 0 && !b.Parts[_hoodPart].Detached)
                    {
                        // the air rams in under the free front edge: most of the lift is there, and it levers the hood up
                        // about the pins still holding it at the back
                        float zc = 0f, zf = float.MinValue;
                        foreach (int i in _hoodNodes) { float z = Vec3.Dot(b.Pos[i], fwd); zc += z; zf = MathF.Max(zf, z); }
                        zc /= _hoodNodes.Length;
                        float wsum = 0f;
                        foreach (int i in _hoodNodes) wsum += 0.2f + MathF.Max(0f, Vec3.Dot(b.Pos[i], fwd) - zc) / MathF.Max(0.05f, zf - zc);
                        // and the more the front edge has already lifted off the body (the edge it rests on opening up),
                        // the more air gets under it
                        float rise = 0f;
                        foreach (int e in _hoodFrontEdge)
                        {
                            ref Beam be = ref b.Beams[e];
                            if (!be.Broken) rise = MathF.Max(rise, (b.Pos[be.B] - b.Pos[be.A]).Length - be.Rest);
                        }
                        float opening = Math.Clamp(0.15f + rise / 0.04f, 0.15f, 1.5f);
                        float lift = q * HoodLiftArea * opening * MathF.Min(1f, HoodLoose * 6f) / wsum;
                        foreach (int i in _hoodNodes)
                        {
                            float wgt = 0.2f + MathF.Max(0f, Vec3.Dot(b.Pos[i], fwd) - zc) / MathF.Max(0.05f, zf - zc);
                            b.Force[i] = b.Force[i] + bodyUp * (lift * wgt) - fwd * (lift * wgt * 0.4f);
                        }
                    }
                }
                // Sideways or backwards the body itself becomes a wing and lifts, and a car whose nose is pitched up
                // into the airflow (air under the floor) lifts too: this is what flips spinning race cars and sends
                // them flying. Stock cars carry roof flaps that stand up and kill nearly all of that lift.
                float speed = MathF.Sqrt(v2);
                Vec3 upRaw = Vec3.Cross(b.Pos[Car.RefLeft] - b.Pos[Car.RefRear], fwd).Normalized;
                Vec3 vHat = vCar * (1f / speed);
                if (spec.Racing) UpdateFlaps(b, vCar, vHat, fwd, upRaw, speed, h);
                else { FlapOpen = 0f; RoofFlaps = false; FlapReason = 0; }
                if (speed > 15f)
                {
                    float c = vf / speed, across = vf > 0f ? 1f - c * c : 1f;
                    float lift = halfRho * v2 * 0.35f * across * SideLiftScale;
                    if (spec.Racing && upRaw.Y > 0.3f)
                    {
                        // angle of attack: the air meets the floor when the car moves "down" through its own up axis
                        float aoa = MathF.Asin(Math.Clamp(-Vec3.Dot(vHat, upRaw), -1f, 1f));
                        if (aoa > 0.1f) lift += halfRho * v2 * 7f * MathF.Sin(2f * MathF.Min(aoa, 0.785f)) * 0.5f * SideLiftScale;
                    }
                    lift *= 1f - 0.95f * FlapOpen;
                    Vec3 upForce = new Vec3(0f, lift / b.TotalMassCached, 0f);
                    // the raised flaps also brake the car through the air: enough to feel in a big slide
                    Vec3 flapDrag = FlapOpen > 0f ? vCar * (-halfRho * FlapDragArea * FlapOpen * speed / b.TotalMassCached) : Vec3.Zero;
                    for (int i = 0, nodes = b.NodeCount; i < nodes; i++) if (loose == null || !loose[i]) b.Force[i] = b.Force[i] + (upForce + flapDrag) * b.Mass[i];
                }
            }
            else if (FlapOpen > 0f) { _flapHold -= h; FlapOpen = MathF.Max(0f, FlapOpen - 2.5f * h); RoofFlaps = FlapOpen > 0.5f; }
            if (Car.Doors.Count > 0) DoorSystem.Update(Car, h);
            // a door mirror's base is one moulding: once two of its twelve screws have torn, it is cracked and lets go entirely
            for (int m = 0; m < 2; m++)
            {
                List<int> mounts = Car.MirrorMounts[m];
                if (mounts.Count == 0 || _mirrorGone[m]) continue;
                int broken = 0;
                foreach (int i in mounts) if (Car.Body.Beams[i].Broken) broken++;
                if (broken * 6 >= mounts.Count) { foreach (int i in mounts) Car.Body.Break(i); _mirrorGone[m] = true; }
            }

            // ---- wheels ----
            float brakeTorque = brake * spec.BrakeTorque;
            IGroundSurface ground = world.Ground;
            float gripSum = 0f; int gripCount = 0;
            foreach (WheelInfo w in Car.Wheels)
            {
                // the wheel's own mount: the two suspension pivots it swings on
                int ax = w.Front ? 0 : 2;
                Vec3 bodyVel = (b.Vel[Car.AxleNodes[ax]] + b.Vel[Car.AxleNodes[ax + 1]]) * 0.5f;
                Vec3 up = new Vec3(0f, 1f, 0f);
                float groundY = 0f, surface = 1f;
                if (ground != null)
                {
                    Vec3 c0 = (b.Pos[w.Inner] + b.Pos[w.Outer]) * 0.5f;
                    // (on a ground with several levels: the surface at the wheel's own height - a car-park floor, a ramp)
                    groundY = ground is ILayeredGround layered ? layered.SampleAt(c0.X, c0.Y, c0.Z, out up, out surface) : ground.Sample(c0.X, c0.Z, out up, out surface);
                    // knobbly tyres bite into grass, gravel and dirt
                    if (spec.OffroadTyres && surface < 0.95f) surface = MathF.Min(1f, surface + 0.25f);
                }
                Vec3 pi = b.Pos[w.Inner], po = b.Pos[w.Outer];
                Vec3 right = w.Left ? pi - po : po - pi;
                float axleLen = right.Length;
                if (axleLen < 1e-4f) continue;
                right = right * (1f / axleLen);
                Vec3 f = Vec3.Cross(right, up);
                float fl = f.Length;
                if (fl < 0.2f) { w.Load = 0f; continue; } // wheel lying on its side
                f = f * (1f / fl);
                Vec3 side = Vec3.Cross(up, f);
                w.SteerAngle = w.Front ? Steer : 0f;
                if (w.Front)
                {
                    float c = MathF.Cos(Steer), s = MathF.Sin(Steer);
                    Vec3 f2 = f * c + side * s;
                    side = side * c - f * s;
                    f = f2;
                }

                bool attached = !b.Parts[w.Part].Detached;
                float share = spec.AllWheelDrive ? (w.Front ? spec.FrontTorqueShare : 1f - spec.FrontTorqueShare) * 0.5f : 1f / Math.Max(1, driven);
                // the drive reaches the wheel only through an intact gearbox (and, at the back, driveshaft and differential)
                bool driveline = !GearboxBroken && !(RearDriveLost && !w.Front);
                float drive = attached && w.Driven && driveline ? wheelTorque * share : 0f;

                Vec3 centre = (pi + po) * 0.5f, vel = (b.Vel[w.Inner] + b.Vel[w.Outer]) * 0.5f;
                float fzStatic = spec.Mass * 9.81f * 0.25f;
                // ---- what the wheel rolls on: the tyre (as inflated as it still is), the bare rim, or a collapsed rim ----
                bool rubber = !w.TyreGone;
                float deflate = rubber ? (w.Radius - w.RimRadius) * 0.7f * (1f - w.Pressure) : 0f;
                float radius = rubber ? w.Radius - deflate : w.RimBroken ? w.RimRadius * 0.55f : w.RimRadius;
                // impacts on the wheel itself (a wall, a kerb, another car, a landing): the hub's change of speed beyond
                // what rolling over bumps does to it cuts the tyre, and bends the rim once the tyre is gone
                // a car asleep (carried along, not simulated) is not hurting its tyres: no jolts, no wear
                // (and the jolt is only a jolt if the last look at the hub was the substep before: a car that has
                // just woken up, or been put somewhere, has not been hit)
                bool simulated = !b.Frozen;
                if (!simulated || world.Time - w.LastHubTime > h * 1.5) w.HubVelValid = false;
                if (simulated && attached && w.HubVelValid)
                {
                    // the hub's jolt relative to its own mount: the wheel itself being hit or slammed into the road, not
                    // the whole car changing speed or the body whipping in a crash (that is the body's business)
                    // smoothed over a few milliseconds: a hub ringing on its stiff mounts during a crash is not a blow to
                    // the tyre; a real blow (a wall, a kerb, a landing) changes the hub's speed for longer than that
                    Vec3 smooth = w.LastHubVel + (vel - bodyVel - w.LastHubVel) * MathF.Min(1f, h / JoltSmoothing);
                    // only across the wheel's travel: the hub moving up and down is the suspension doing its job (a landing
                    // is the tyre's business only where the rim pinches it, below); a blow from the side or the front is not
                    Vec3 jolt = smooth - w.LastHubVel; jolt = jolt - up * Vec3.Dot(jolt, up);
                    float excess = MathF.Max(0f, jolt.Length / h - ImpactTolerance) * h;     // m/s of the jolt beyond the tolerance
                    if (excess > 0f)
                    {
                        if (rubber) w.Health -= excess * ImpactCut;
                        else w.RimHealth -= excess * ImpactCut * 0.6f;
                    }
                    // a blow far beyond anything a wheel is built for strains its mounts, the more so if they are already
                    // bent or broken: enough of that and the whole wheel is torn off. What counts is the whole blow (the
                    // hub's change of speed against its mount over a few hundredths of a second), not one instant of it.
                    w.Jolt = w.Jolt * (1f - h / 0.03f) + excess;
                    if (w.Jolt > w.MaxJolt) w.MaxJolt = w.Jolt;
                    // a blow that splits the carcass lets the air out at once: a blowout
                    if (rubber && w.Jolt * ImpactCut > BlowoutCut && w.Pressure > 0.3f) Blowout(world, w, centre, vel);
                    if (w.Jolt > MountJolt && excess > 0f) w.MountStress += excess * MountStrain * (1f + 3f * SuspensionDamage(b, w));
                }
                if (simulated) { w.LastHubVel = w.HubVelValid ? w.LastHubVel + (vel - bodyVel - w.LastHubVel) * MathF.Min(1f, h / JoltSmoothing) : vel - bodyVel; w.LastHubTime = world.Time; w.HubVelValid = true; }
                // distance from the hub to the road surface along its normal (the flat world: the plane y = 0)
                float depth = radius - (centre.Y - groundY) * up.Y;
                // a surface steeper than 60 degrees (the face of a step, the edge of a ramp) is a wall, not something a
                // tyre stands on: the plane through the point under the hub would reach far past the edge
                if (up.Y < 0.5f) depth = 0f;
                float fz = 0f, fLong = 0f, fLat = 0f, slide = 0f;
                if (depth > 0f)
                {
                    gripSum += surface; gripCount++;
                    if (rubber)
                    {
                        fz = (0.35f + 0.65f * w.Pressure) * TyreStiffness * depth - TyreDamping * Vec3.Dot(vel, up);
                        // After the sidewall is used up the rim strikes the road: almost no give left.
                        float rimStrike = depth - radius + MathF.Max(w.RimRadius + 0.01f, radius * 0.7f);
                        if (rimStrike > 0f)
                        {
                            fz += TyreStiffness * 7f * rimStrike;
                            // the rim pinching the tyre against the road cuts it, the deeper the worse
                            if (simulated) w.Health -= rimStrike * PinchCut * h;
                        }
                    }
                    else fz = TyreStiffness * 7f * depth - TyreDamping * 2f * Vec3.Dot(vel, up);   // steel on the road: hardly any give
                    fz = MathF.Max(0f, fz);
                    float vLong = Vec3.Dot(vel, f), vLat = Vec3.Dot(vel, side);
                    // Tyre friction does not keep growing with load: far beyond what the wheel normally carries (a rim
                    // slammed into the road, a landing) the rubber cannot grip in proportion, so a spike in load
                    // does not become a spike in side force that trips the car over.
                    float fzGrip = fz;
                    if (fzGrip > 3.5f * fzStatic) fzGrip = 3.5f * fzStatic + (fzGrip - 3.5f * fzStatic) * 0.25f;
                    // rubber grips by how much air and structure it has left; a bare rim is steel skating on the road,
                    // a collapsed one gouges it
                    float mu = rubber ? Grip * surface * (0.6f + 0.4f * w.Pressure) * (0.85f + 0.15f * MathF.Max(0f, w.Health)) * (w.Front ? 1f : Car.Spec.RearGrip) * fzGrip // the rear's share: more for a stable car, near even for a drift car
                                      : (w.RimBroken ? CollapsedRimGrip : RimGrip) * surface * fzGrip;
                    // rubber lying on the road: a tyre rolls on loose crumbs of rubber instead of the asphalt - the more
                    // rubber, the faster the car and the more worn the tyre, the less it grips; most of all sideways
                    float slick = 0f;
                    RubberMap rubberMap = RubberOf(world);
                    if (rubberMap != null)
                    {
                        Vec3 patch = centre - up * radius;
                        slick = rubberMap.SlipAt(patch.X, patch.Z);
                        if (slick > 0f) slick *= (0.55f + 0.45f * MathF.Min(1f, vel.Length / 30f)) * (rubber ? 1f + 0.5f * (1f - MathF.Max(0f, w.Health)) : 0.5f);
                        slick = MathF.Min(slick, 0.6f);
                    }
                    // Friction builds up with slip speed and saturates at the grip limit (a rim at once: steel does not flex).
                    float soft = rubber ? 1f : 0.3f;
                    float sLong = (w.Spin * radius - vLong) / ((0.6f + 0.06f * MathF.Abs(vLong)) * soft);
                    float sLat = -vLat / ((0.5f + 0.07f * MathF.Abs(vLong)) * soft);
                    float mag = MathF.Sqrt(sLong * sLong + sLat * sLat);
                    float scale = mag > 1f ? 1f / mag : 1f; // friction circle
                    // A tyre sliding well sideways (a spin, a car skating across the track) is past its peak: the rubber
                    // slides instead of gripping and gives only about 70 % of the peak friction. Without this drop a
                    // sliding car is caught by its tyres and tripped over onto its roof, which real cars rarely do on asphalt.
                    float slipAngle = MathF.Atan2(MathF.Abs(vLat), MathF.Abs(vLong) + 0.5f);
                    if (MathF.Abs(vLat) > 2f && slipAngle > 0.3f) scale *= 1f - SlideFalloff * Math.Clamp((slipAngle - 0.3f) / 0.6f, 0f, 1f);
                    fLong = mu * sLong * scale * (1f - 0.6f * slick); fLat = mu * sLat * scale * (1f - slick);

                    Vec3 force = up * fz + f * fLong + side * fLat;
                    // The side force acts at the road, a wheel radius below the hub. On the old two-node hub that tipping
                    // couple was taken up by the hub itself rolling over (the camber flop) and never reached the body; the
                    // upright now holds the camber, and passing the couple on would turn the swing axle into a jack that
                    // lifts the car onto its door in a slide. So with an upright the force acts at the hub, which is what
                    // the body always felt and what the cars are tuned for; without one (the old hub) it is as before.
                    Vec3 couple = w.Upright < 0 ? up * (fLat * radius / axleLen * (w.Left ? -1f : 1f)) : Vec3.Zero;
                    b.Force[w.Inner] = b.Force[w.Inner] + force * 0.5f - couple;
                    b.Force[w.Outer] = b.Force[w.Outer] + force * 0.5f + couple;

                    // ---- wear: a load far beyond what the wheel carries, running deflated, scrubbing in a slide ----
                    float load = fz / fzStatic;
                    slide = MathF.Sqrt((w.Spin * radius - vLong) * (w.Spin * radius - vLong) + vLat * vLat);
                    // the work the tyre does sliding heats it; at the road it wears rubber off and leaves it there
                    float work = MathF.Sqrt(fLong * fLong + fLat * fLat) * slide * h;
                    if (simulated && rubber)
                    {
                        w.TyreTemp += work * TyreHeat;
                        // the rubber in the contact patch flashes hot at once, and passes its heat into the tyre
                        w.SurfaceTemp += work * SurfaceHeat;
                        Vec3 patch = centre - up * radius;
                        if (rubberMap != null && slide > MarkSlip)
                        {
                            rubberMap.Deposit(patch.X, patch.Z, work);
                            w.MarkWork += work;
                            if (!w.MarkValid) { w.MarkFrom = patch; w.MarkValid = true; w.MarkWork = 0f; }
                            else if ((patch - w.MarkFrom).LengthSquared > 0.3f * 0.3f)
                            {
                                float len = (patch - w.MarkFrom).Length;
                                rubberMap.AddMark(w.MarkFrom + up * 0.006f, patch + up * 0.006f, w.TyreWidth * 0.85f, w.MarkWork / (len * 2500f));
                                w.MarkFrom = patch; w.MarkWork = 0f;
                            }
                        }
                        else w.MarkValid = false;
                        // smoke: a hot tyre sliding hard (a lock-up, wheelspin, a drift, a burnout)
                        w.Smoke = Math.Clamp((slide - SmokeSlip) / 10f, 0f, 1f) * Math.Clamp((w.SurfaceTemp - 120f) / 140f, 0f, 1f) * MathF.Min(1f, load * 0.8f);
                    }
                    else w.Smoke = 0f;
                    // a bare rim on the road throws sparks
                    w.Sparks = rubber || !simulated ? 0f : Math.Clamp((MathF.Abs(vLong) + slide) / 25f, 0f, 1f) * MathF.Min(1f, load);
                    if (simulated && load > MountOverload) w.MountStress += (load - MountOverload) * 0.03f * h;
                    if (!simulated) { }
                    else if (rubber)
                    {
                        if (w.Pressure < 0.5f)
                        {
                            w.Health -= MathF.Abs(vLong) * (0.5f - w.Pressure) * FlatShred * h;
                            // a flat tyre flailing on its rim at speed throws off chunks of tread
                            w.ShredRun += MathF.Abs(vLong) * h;
                            if (w.ShredRun > ShredEvery && MathF.Abs(vLong) > 6f)
                            {
                                w.ShredRun = 0f;
                                TyreDebrisPool pool = PoolOf(world);
                                if (pool != null) pool.SpawnChunk(Car, centre - up * radius * 0.6f + right * (w.Left ? -0.1f : 0.1f), vel + up * 3f + right * (w.Left ? -2f : 2f));
                            }
                        }
                        if (slide > 3f) w.Health -= (slide - 3f) * MathF.Min(load, 3f) * ScrubWear * h;
                        // an overheated tyre blisters and comes apart; really hot and already weak, it blows
                        if (w.TyreTemp > BlisterTemp) w.Health -= (w.TyreTemp - BlisterTemp) * 0.002f * h;
                        if (w.TyreTemp > BlowoutTemp && w.Health < 0.75f && w.Pressure > 0.3f) Blowout(world, w, centre, vel);
                    }
                    else if (!w.RimBroken)
                        w.RimHealth -= (MathF.Abs(vLong) * MathF.Min(load, 3f) * RimGrind + MathF.Max(0f, load - OverloadFrom) * OverloadCut) * h;
                }
                if (depth <= 0f) { w.Smoke = 0f; w.Sparks = 0f; w.MarkValid = false; }
                // the tyre cools in the air, faster the faster it turns
                if (simulated)
                {
                    w.TyreTemp += (AmbientTemp - w.TyreTemp) * (0.02f + 0.004f * MathF.Abs(w.Spin * radius)) * h;
                    w.SurfaceTemp += (w.TyreTemp - w.SurfaceTemp) * 2.5f * h;
                }
                if (w.BlowClock > 0f) w.BlowClock -= h;
                // ---- the whole wheel torn off: only after blows far beyond what it is built for ----
                if (attached && simulated && w.MountStress >= 1f) { foreach (int i in w.Mounts) b.Break(i); w.MountStress = 1f; }
                // ---- a cut tyre loses its air, a destroyed one comes off the rim, a ground-down rim collapses ----
                if (rubber && simulated)
                {
                    if (w.Health < LeakBelow) w.Pressure = MathF.Max(0f, w.Pressure - (LeakBelow - w.Health) * TyreLeakRate * h);
                    if (w.Health <= 0f)
                    {
                        w.Health = 0f; w.Pressure = 0f; w.TyreGone = true; w.Smoke = 0f;
                        TyreDebrisPool pool = PoolOf(world);
                        if (pool != null && attached)
                        {
                            pool.Spawn(Car, w, centre, vel, right, f);
                            pool.SpawnChunk(Car, centre - up * radius * 0.5f, vel + up * 2f - f * 2f);
                        }
                    }
                }
                else if (!w.RimBroken && w.RimHealth <= 0f) { w.RimHealth = 0f; w.RimBroken = true; }
                // a loose tyre or a rim lying in the road: the wheel runs into it
                {
                    TyreDebrisPool pool = PoolOf(world);
                    if (pool != null && pool.AnyActive)
                    {
                        Vec3 push = pool.WheelContact(Car, centre, vel, right, radius, w.TyreWidth * 0.5f);
                        if (push.LengthSquared > 0f) { b.Force[w.Inner] = b.Force[w.Inner] + push * 0.5f; b.Force[w.Outer] = b.Force[w.Outer] + push * 0.5f; }
                    }
                }
                w.GripFactor = w.TyreGone ? (w.RimBroken ? CollapsedRimGrip : RimGrip) / MathF.Max(0.3f, Grip) : (0.6f + 0.4f * w.Pressure) * (0.85f + 0.15f * w.Health);
                w.Load = fz;

                // wheel rotation: drive torque, road reaction, brake (never reverses the wheel by itself); a collapsed
                // rim does not turn any more, it is dragged along
                float spin = w.RimBroken ? 0f : w.Spin + (drive - fLong * radius) / WheelInertia * h;
                float bt = (attached && !(Burnout && w.Driven) ? brakeTorque * (w.Front ? spec.BrakeFront : spec.BrakeRear) : 0f) + 6f;
                // the handbrake clamps the rear discs (drums) only: pulled hard it locks the rear wheels
                if (attached && !w.Front && Handbrake > 0f) bt += Handbrake * HandbrakeTorque;
                float stop = bt / WheelInertia * h;
                spin = MathF.Abs(spin) <= stop ? 0f : spin - MathF.Sign(spin) * stop;
                w.Spin = spin;
                w.Angle += spin * h;
            }
            // A stock car's rear axle is locked (a spool): one driven wheel cannot spin up on its own - a bare rim in the
            // air, a wheel on the grass. Up to the speed difference of a corner the two wheels turn freely, so the
            // handling is the same; beyond it they are pulled together.
            if (spec.Racing) LockAxle(Car.Wheels, h);
            if (gripCount > 0) SurfaceGrip = gripSum / gripCount;
            if (spec.AntiRoll > 0f) AntiRollBars(b, spec.AntiRoll);
        }

        // the world's loose-tyre pool and rubber map, looked up once per world rather than for every wheel every substep
        World _fxWorld; TyreDebrisPool _pool; RubberMap _rubber;
        TyreDebrisPool PoolOf(World w) { if (w != _fxWorld) { _fxWorld = w; _pool = TyreDebrisPool.Of(w); _rubber = RubberMap.Of(w); } return _pool; }
        RubberMap RubberOf(World w) { if (w != _fxWorld) { _fxWorld = w; _pool = TyreDebrisPool.Of(w); _rubber = RubberMap.Of(w); } return _rubber; }

        /// <summary>A tyre blows: the air goes at once, the carcass is torn, chunks of tread fly off.</summary>
        void Blowout(World world, WheelInfo w, Vec3 centre, Vec3 vel)
        {
            w.Pressure = 0f; w.Health = MathF.Min(w.Health, MathF.Max(0f, w.Health - 0.2f)); w.BlowClock = 0.35f; w.Blowouts++;
            TyreDebrisPool pool = PoolOf(world);
            if (pool == null) return;
            for (int k = 0; k < 3; k++)
                pool.SpawnChunk(Car, centre + new Vec3(0f, -w.Radius * 0.5f, 0f), vel + new Vec3((k - 1) * 3f, 2.5f + k, -2f * k));
        }

        /// <summary>Share of the beams holding a wheel that are bent or broken.</summary>
        static float SuspensionDamage(SoftBody b, WheelInfo w)
        {
            if (w.Mounts.Length == 0) return 0f;
            int bad = 0; foreach (int i in w.Mounts) if (b.Beams[i].Broken || b.Beams[i].PlasticWork > 1f) bad++;
            return bad / (float)w.Mounts.Length;
        }

        /// <summary>Driven wheels on one axle whose rims' speeds differ by more than 2 m/s are brought back to that difference.</summary>
        static void LockAxle(List<WheelInfo> wheels, float h)
        {
            for (int axle = 0; axle < 2; axle++)
            {
                WheelInfo l = null, r = null;
                foreach (WheelInfo w in wheels) if (w.Driven && w.Front == (axle == 0)) { if (w.Left) l = w; else r = w; }
                if (l == null || r == null || l.RimBroken || r.RimBroken) continue;
                float rl = l.TyreGone ? l.RimRadius : l.Radius, rr = r.TyreGone ? r.RimRadius : r.Radius;
                float vl = l.Spin * rl, vr = r.Spin * rr, d = vl - vr, slack = 2f;
                if (MathF.Abs(d) <= slack) continue;
                float excess = (d - MathF.Sign(d) * slack) * 0.5f;
                l.Spin = (vl - excess) / rl; r.Spin = (vr + excess) / rr;
            }
        }

        /// <summary>Raises the roof flaps on a big slide or when the car starts to take off; lowers them when it is straight again.</summary>
        void UpdateFlaps(SoftBody b, Vec3 vCar, Vec3 vHat, Vec3 fwd, Vec3 upRaw, float speed, float h)
        {
            int reason = 0;
            if (FlapsEnabled && speed > 18f)
            {
                // slide: the direction of travel is more than ~30 degrees off the way the car points (seen from above)
                Vec3 vh = new Vec3(vCar.X, 0f, vCar.Z), fh = new Vec3(fwd.X, 0f, fwd.Z);
                if (vh.Length > 1f && fh.Length > 0.2f && Vec3.Dot(vh.Normalized, fh.Normalized) < 0.866f) reason = 1;
                // lift-off: all four wheels off the ground, rising fast, nose pitched up into the air, or heeled well over
                int onGround = 0; foreach (WheelInfo w in Car.Wheels) if (w.Load > 0f) onGround++;
                float aoa = -Vec3.Dot(vHat, upRaw);
                if (onGround == 0 && speed > 22f || vCar.Y > 2.5f || aoa > 0.14f || upRaw.Y < 0.75f) reason = 2;
            }
            if (reason > 0) { _flapHold = 0.6f; FlapReason = reason; }
            else _flapHold -= h;
            // spring-loaded, they pop up at once; they fold down slowly
            FlapOpen = _flapHold > 0f ? MathF.Min(1f, FlapOpen + 12f * h) : MathF.Max(0f, FlapOpen - 2.5f * h);
            RoofFlaps = FlapOpen > 0.5f;
        }

        /// <summary>
        /// Anti-roll bars: a torsion bar across each axle resists one wheel moving up relative to the other,
        /// so the body leans less in a corner without making the ride harsher over bumps on both wheels.
        /// </summary>
        void AntiRollBars(SoftBody b, float k)
        {
            for (int axle = 0; axle < 2; axle++)
            {
                WheelInfo l = null, r = null;
                foreach (WheelInfo w in Car.Wheels) if (w.Front == (axle == 0)) { if (w.Left) l = w; else r = w; }
                if (l == null || r == null || l.Tops == null || b.Parts[l.Part].Detached || b.Parts[r.Part].Detached) continue;
                float el = Extension(b, l), er = Extension(b, r);
                float f = Math.Clamp(k * (el - er) * 0.5f, -12000f, 12000f);
                Push(b, l, f); Push(b, r, -f);
            }
        }

        /// <summary>How far the wheel hangs below its rest position (positive = suspension extended).</summary>
        static float Extension(SoftBody b, WheelInfo w)
        {
            Vec3 hub = (b.Pos[w.Inner] + b.Pos[w.Outer]) * 0.5f;
            return ((b.Pos[w.Tops[0]] - hub).Length - w.TopRest[0] + (b.Pos[w.Tops[1]] - hub).Length - w.TopRest[1]) * 0.5f;
        }

        /// <summary>Pulls the hub towards the body (positive) with an equal and opposite force on the spring mounts.</summary>
        static void Push(SoftBody b, WheelInfo w, float f)
        {
            Vec3 hub = (b.Pos[w.Inner] + b.Pos[w.Outer]) * 0.5f;
            for (int k = 0; k < 2; k++)
            {
                Vec3 d = (b.Pos[w.Tops[k]] - hub).Normalized * (f * 0.5f);
                b.Force[w.Inner] = b.Force[w.Inner] + d * 0.5f; b.Force[w.Outer] = b.Force[w.Outer] + d * 0.5f;
                b.Force[w.Tops[k]] = b.Force[w.Tops[k]] - d;
            }
        }

        float[] _aeroF, _aeroR;

        /// <summary>
        /// Per node: its share of the front and of the rear downforce per kilogram. A node's share depends on where it
        /// sits between the axles, so the front total, the rear total and the centre of pressure come out exactly.
        /// </summary>
        void AeroWeights()
        {
            SoftBody b = Car.Body;
            VehicleSpec s = Car.Spec;
            int n = b.NodeCount;
            float[] w = new float[n];
            float sf = 0f, sr = 0f;
            for (int i = 0; i < n; i++)
            {
                float z = Car.LocalRest != null ? Car.LocalRest[i].Z : b.Pos0[i].Z;
                w[i] = Math.Clamp((z - s.RearAxleZ) / (s.FrontAxleZ - s.RearAxleZ), 0f, 1f);
                sf += b.Mass[i] * w[i]; sr += b.Mass[i] * (1f - w[i]);
            }
            _aeroF = new float[n]; _aeroR = new float[n];
            for (int i = 0; i < n; i++) { _aeroF[i] = w[i] / MathF.Max(1e-3f, sf); _aeroR[i] = (1f - w[i]) / MathF.Max(1e-3f, sr); }
        }

        /// <summary>Everything mechanical as new (after the body has been repaired).</summary>
        public void Repair()
        {
            EngineRunning = true; EngineHealth = 1f; CoolantTemp = 90f; Coolant = 1f; LeakRate = 0f; Rpm = IdleRpm; Gear = 1; Clutch = 1f; Crank = 0f; StartFailed = false; _mirrorGone[0] = _mirrorGone[1] = false;
            HoodLoose = 0f; _looseNode = null; _pinWork = null;
            GearboxBroken = RearDriveLost = TankLeaking = false; Fuel = 1f;
            RadiatorLeaking = FuelLeaking = IntakeDamaged = ExhaustDamaged = Submerged = false;
            MountsBroken = 0; Steer = 0f; _shiftTimer = 0f; _damageClock = 0f; _spinInitialised = false;
        }

        /// <summary>Turns structural damage of the engine bay into mechanical faults.</summary>
        void UpdateDamage(World world, float h)
        {
            _damageClock += h;
            if (_damageClock < 0.02f) return;
            float dt = _damageClock; _damageClock = 0f;
            SoftBody b = Car.Body;
            PartInfo engine = b.Parts[b.FindPart("engine")], radiator = b.Parts[b.FindPart("radiator")];
            // ---- the hood: pins pull out one by one; once too few are left, the rest go ----
            if (_hoodPart >= 0 && Car.HoodPins.Length > 0)
            {
                int gone = 0; foreach (int i in Car.HoodHolds) if (b.Beams[i].Broken) gone++;
                HoodLoose = gone / (float)Math.Max(1, Car.HoodHolds.Length);
                // the last pins cannot hold it alone; once every pin is gone nothing holds it at all
                if (HoodLoose >= HoodTearsAt && !b.Parts[_hoodPart].Detached)
                    for (int i = 0; i < b.BeamCount; i++)
                    {
                        int pa = b.NodePart[b.Beams[i].A], pb = b.NodePart[b.Beams[i].B];
                        if (pa != pb && (pa == _hoodPart || pb == _hoodPart)) b.Break(i);
                    }
            }
            // ---- what has been torn off flies on its own ----
            bool anyLoose = false;
            foreach (PartInfo p in b.Parts) if (p.Detached) { anyLoose = true; break; }
            if (anyLoose)
            {
                if (_looseNode == null || _looseNode.Length != b.NodeCount) _looseNode = new bool[b.NodeCount];
                for (int i = 0; i < b.NodeCount; i++) { int p = b.NodePart[i]; _looseNode[i] = p >= 0 && b.Parts[p].Detached; }
            }
            else _looseNode = null;
            PartInfo front = b.Parts[b.FindPart("front_structure")], hood = b.Parts[b.FindPart("hood")];

            MountsBroken = engine.AttachmentBroken;
            RadiatorLeaking = radiator.PlasticWork > 500.0 || radiator.InternalBroken > 0 || radiator.AttachmentBroken > 3;
            // Lines and manifolds run through the bay: heavy crushing around the engine tears them.
            double bay = front.PlasticWork + hood.PlasticWork;
            float perMass = (float)(bay / Car.Spec.Mass); // J per kg of car
            IntakeDamaged = perMass > 60f;
            FuelLeaking = perMass > 95f || MountsBroken > _engineMountBeams / 2;
            ExhaustDamaged = MountsBroken > 2 || perMass > 40f;
            // ---- under the floor: what each part still does ----
            if (Car.GearboxPart >= 0)
            {
                PartInfo gb = b.Parts[Car.GearboxPart];
                GearboxBroken = gb.Detached || gb.InternalBroken > 3;
            }
            bool shaft = false; foreach (int i in Car.ShaftBeams) if (b.Beams[i].Broken) shaft = true;
            if (Car.ShaftPart >= 0 && b.Parts[Car.ShaftPart].Detached) shaft = true;
            if (Car.DiffPart >= 0) { PartInfo d = b.Parts[Car.DiffPart]; if (d.Detached || d.InternalBroken > 3) shaft = true; }
            RearDriveLost = shaft;
            if (Car.TankPart >= 0)
            {
                PartInfo t = b.Parts[Car.TankPart];
                // a crushed or split tank leaks, the faster the worse it is
                TankLeaking = t.InternalBroken > 0 || t.PlasticWork > 600.0 || t.Detached;
                if (TankLeaking) Fuel = MathF.Max(0f, Fuel - dt * (0.004f + 0.01f * t.InternalBroken + 0.03f * Math.Clamp((float)(t.PlasticWork - 600.0) / 6000f, 0f, 1f) + (t.Detached ? 0.5f : 0f)));
            }
            if (Car.ExhaustPart >= 0)
            {
                PartInfo e = b.Parts[Car.ExhaustPart];
                if (e.Detached || e.InternalBroken > 0 || e.AttachmentBroken > 2) ExhaustDamaged = true;
            }

            float health = 1f - (float)(engine.PlasticWork / 6000.0) - 0.5f * MountsBroken / Math.Max(1, _engineMountBeams);
            // a damaged radiator loses its coolant: slowly through a cracked core, fast when it is crushed or torn loose
            LeakRate = !RadiatorLeaking ? 0f : 0.006f + 0.03f * Math.Clamp((float)(radiator.PlasticWork - 500.0) / 6000f, 0f, 1f)
                + 0.012f * Math.Min(radiator.InternalBroken, 4) + 0.01f * Math.Min(radiator.AttachmentBroken, 6);
            if (RadiatorLeaking) Coolant = MathF.Max(0f, Coolant - LeakRate * dt * (EngineRunning ? 1f : 0.3f));
            if (EngineRunning)
            {
                // what coolant is left still carries the heat away; with less of it the engine runs hotter, and hotter
                // still under load - with none left it cooks itself
                float load = Input.Throttle;
                float target = 90f + 12f * Car.Spec.TurboBoost * load + (1f - Coolant) * (50f + 45f * load);
                CoolantTemp += (target - CoolantTemp) * dt * (Coolant < 1f ? 0.12f : 0.2f);
                if (CoolantTemp > 125f) health -= (CoolantTemp - 125f) / 25f;
            }
            else CoolantTemp += (30f - CoolantTemp) * dt * 0.01f;
            EngineHealth = Math.Clamp(MathF.Min(EngineHealth, health), 0f, 1f);
            if (EngineDead) EngineRunning = false;
        }

        /// <summary>Starter: works only while the engine is still mechanically alive.</summary>
        public bool TryStart()
        {
            if (EngineRunning || EngineDead) return false;
            EngineRunning = true; Rpm = IdleRpm;
            return true;
        }
    }
}
