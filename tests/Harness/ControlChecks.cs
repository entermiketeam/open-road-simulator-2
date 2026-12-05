using System;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>The player's controls: the manual gearbox and its clutch, the ignition and starter, the handbrake.</summary>
    public static class ControlChecks
    {
        static World Stage(Vehicle v)
        {
            World w = new World();
            w.Bodies.Add(v.Body);
            w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.7f });
            w.Forces.Add(v.Controller);
            v.Controller.Parked = true;
            w.Advance(1.5f);
            v.Controller.Parked = false;
            return w;
        }

        static Vehicle Car(string id, bool manual)
        {
            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
            v.Controller.Manual = manual;
            return v;
        }

        static float Yaw(Vehicle v) { Vec3 f = v.Body.Pos[v.RefFront] - v.Body.Pos[v.RefRear]; return MathF.Atan2(f.X, f.Z); }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 18. Gearbox, ignition and handbrake ==");
            const float dt = 1f / 60f;

            // ---- 1. a manual car pulls away in first by itself, revs to the limiter, and does not change up on its own ----
            {
                Vehicle v = Car("sedan", true); World w = Stage(v); VehicleController c = v.Controller;
                c.Input = new DriverInput { Throttle = 1f };
                float maxRpm = 0f;
                for (int i = 0; i < 360; i++) { w.Advance(dt); maxRpm = MathF.Max(maxRpm, c.Rpm); }
                float v1 = c.Speed * 3.6f;
                check("manual: pulls away in first and stays in it (no automatic up-shift)", c.Gear == 1 && v1 > 25f && c.EngineRunning && maxRpm > v.Spec.Redline * 0.9f,
                    f(v1, "0") + " km/h after 6 s in gear " + c.Gear + ", engine up to " + f(maxRpm, "0") + " rpm (red line " + f(v.Spec.Redline, "0") + "), clutch " + f(c.Clutch, "0.00"));
                // change up through the box: each gear drops the revs and the car keeps accelerating
                float rpmBefore = c.Rpm; bool shifted = c.SelectGear(2);
                float rpmAfter = float.MaxValue;
                for (int i = 0; i < 48; i++) { w.Advance(dt); rpmAfter = MathF.Min(rpmAfter, c.Rpm); }
                for (int g = 3; g <= v.Spec.Gears.Length; g++) { for (int i = 0; i < 180; i++) w.Advance(dt); c.SelectGear(g); }
                for (int i = 0; i < 240; i++) w.Advance(dt);
                float top = c.Speed * 3.6f;
                check("manual: changing up drops the revs and the car goes on faster in each gear", shifted && rpmAfter < rpmBefore * 0.8f && top > v1 + 40f && c.Gear == v.Spec.Gears.Length,
                    "1->2 at " + f(rpmBefore, "0") + " rpm -> " + f(rpmAfter, "0") + " rpm; " + f(top, "0") + " km/h in gear " + c.Gear);
                // impossible gears: reverse at speed, a downshift into first that would blow the engine
                bool rev = c.SelectGear(-1); int why1 = c.ShiftRefused; c.ShiftRefused = 0;
                bool first = c.SelectGear(1); int why2 = c.ShiftRefused; c.ShiftRefused = 0;
                bool none = c.SelectGear(v.Spec.Gears.Length + 1);
                check("manual: impossible gears are refused (reverse while rolling forward, an over-revving downshift, a gear the box does not have)", !rev && why1 == 1 && !first && why2 == 2 && !none && c.Gear == v.Spec.Gears.Length,
                    "reverse at " + f(c.Speed * 3.6f, "0") + " km/h refused (" + why1 + "), first refused (" + why2 + "), gear " + (v.Spec.Gears.Length + 1) + " refused; still in " + c.Gear);
                // neutral: the engine is free, no drive, it falls back to idle while the car rolls on
                c.SelectGear(0); c.Input = new DriverInput { Throttle = 0f };
                for (int i = 0; i < 120; i++) w.Advance(dt);
                check("manual: in neutral the engine idles and the car coasts", c.Gear == 0 && c.Rpm < 1300f && c.EngineRunning && c.Speed > 10f,
                    f(c.Rpm, "0") + " rpm, still " + f(c.Speed * 3.6f, "0") + " km/h");
            }

            // ---- 2. engine braking and stopping without stalling; reverse from standstill ----
            {
                Vehicle v = Car("hatchback", true); World w = Stage(v); VehicleController c = v.Controller;
                c.Input = new DriverInput { Throttle = 1f };
                for (int i = 0; i < 240; i++) w.Advance(dt);
                c.SelectGear(2);
                for (int i = 0; i < 120; i++) w.Advance(dt);
                float s0 = c.Speed;
                c.Input = new DriverInput();
                for (int i = 0; i < 120; i++) w.Advance(dt);
                float decelGear = (s0 - c.Speed) / 2f;
                c.Input = new DriverInput { Brake = 1f };
                for (int i = 0; i < 360; i++) w.Advance(dt);
                bool stoppedRunning = c.EngineRunning && MathF.Abs(c.Speed) < 0.3f;
                c.Input = new DriverInput(); c.SelectGear(-1); c.Input = new DriverInput { Throttle = 0.6f };
                for (int i = 0; i < 180; i++) w.Advance(dt);
                check("manual: closed throttle in gear brakes the car (engine braking); braking to a stop does not stall it", decelGear > 0.6f && stoppedRunning,
                    "engine braking " + f(decelGear, "0.00") + " m/s² in second; stopped with the engine " + (stoppedRunning ? "still running" : "STALLED"));
                check("manual: reverse goes in at a standstill and W drives backwards", c.Gear == -1 && c.Speed < -1.5f, f(c.Speed * 3.6f, "0.0") + " km/h in gear " + c.Gear);
            }

            // ---- 3. the ignition: off means no power at all; the starter turns it over and it catches ----
            {
                Vehicle v = Car("coupe", true); World w = Stage(v); VehicleController c = v.Controller;
                c.ToggleIgnition();
                c.Input = new DriverInput { Throttle = 1f };
                for (int i = 0; i < 120; i++) w.Advance(dt);
                bool dead = !c.EngineRunning && c.Rpm < 1f && MathF.Abs(c.Speed) < 0.3f;
                c.Input = new DriverInput();
                c.ToggleIgnition();
                float crankRpm = 0f; bool sawCrank = false;
                for (int i = 0; i < 30; i++) { w.Advance(dt); if (c.Crank > 0f) { sawCrank = true; crankRpm = MathF.Max(crankRpm, c.Rpm); } }
                bool notYet = !c.EngineRunning;
                for (int i = 0; i < 90; i++) w.Advance(dt);
                check("ignition: switched off the engine stops, the revs fall to zero and full throttle does nothing", dead, "running " + c.EngineRunning + ", speed " + f(c.Speed * 3.6f, "0.0") + " km/h");
                check("ignition: the starter cranks for a moment, then the engine catches and idles", sawCrank && notYet && crankRpm > 150f && crankRpm < 450f && c.EngineRunning && c.Rpm > 650f && c.Rpm < 1300f,
                    "cranking at up to " + f(crankRpm, "0") + " rpm, then running at " + f(c.Rpm, "0") + " rpm");
                // a car with no fuel turns over and does not start
                c.ToggleIgnition(); c.Fuel = 0f;
                for (int i = 0; i < 10; i++) w.Advance(dt);
                c.ToggleIgnition();
                for (int i = 0; i < 90; i++) w.Advance(dt);
                check("ignition: with an empty tank it turns over but will not start", !c.EngineRunning && c.StartFailed, "running " + c.EngineRunning + ", start failed " + c.StartFailed);
            }

            // ---- 4. the handbrake: it locks the rear wheels, and pulled in a corner it swings the tail round ----
            foreach (string id in new[] { "coupe", "sedan" })
            {
                float[] turned = new float[2]; float rearSpin = 0f, frontSpin = 0f, speed = 0f; bool upright = true;
                for (int run = 0; run < 2; run++)
                {
                    Vehicle v = Car(id, true); World w = Stage(v); VehicleController c = v.Controller;
                    c.Input = new DriverInput { Throttle = 1f };
                    for (int i = 0; i < 400 && c.Speed < 14f; i++) w.Advance(dt);
                    speed = c.Speed * 3.6f;
                    float yaw0 = Yaw(v);
                    c.Input = new DriverInput { Steer = 1f }; c.Handbrake = run;
                    for (int i = 0; i < 45; i++)
                    {
                        w.Advance(dt);
                        if (run == 1 && i == 25) foreach (WheelInfo wh in v.Wheels) { if (wh.Front) frontSpin += MathF.Abs(wh.Spin * wh.Radius) * 0.5f; else rearSpin += MathF.Abs(wh.Spin * wh.Radius) * 0.5f; }
                    }
                    turned[run] = MathF.Abs(Yaw(v) - yaw0) * 57.3f;
                    c.Handbrake = 0f; c.Input = new DriverInput { Brake = 1f };
                    for (int i = 0; i < 240; i++) w.Advance(dt);
                    upright &= Vec3.Cross(v.Body.Pos[v.RefLeft] - v.Body.Pos[v.RefRear], v.Body.Pos[v.RefFront] - v.Body.Pos[v.RefRear]).Y > 0f && v.Body.AllFinite;
                }
                check(id + ": handbrake locks the rear wheels and swings the tail round (" + (VehicleFactory.Find(id).RearDrive ? "rear" : "front") + "-wheel drive)", rearSpin < 0.5f && frontSpin > 5f && turned[1] > turned[0] * 1.4f && upright,
                    "from " + f(speed, "0") + " km/h, full lock for 0.75 s: turned " + f(turned[0], "0") + "° without, " + f(turned[1], "0") + "° with the handbrake; rear wheels " + f(rearSpin, "0.0") + " m/s at the rim, front " + f(frontSpin, "0.0") + " m/s; " + (upright ? "upright" : "ROLLED"));
            }

            // ---- 4b. pulling away flat out in first: as quick as the automatic with its torque converter ----
            foreach (string id in new[] { "stock_modern", "sedan" })
            {
                float[] v = new float[2];
                for (int run = 0; run < 2; run++)
                {
                    Vehicle car = Car(id, run == 0); World w = Stage(car);
                    car.Controller.Input = new DriverInput { Throttle = 1f };
                    for (int i = 0; i < 150; i++) w.Advance(dt);
                    v[run] = car.Controller.Speed * 3.6f;
                }
                check(id + ": a flat-out start in the manual is as quick as the automatic", v[0] > v[1] * 0.85f && v[0] > 25f, f(v[0], "0") + " km/h after 2.5 s in the manual, " + f(v[1], "0") + " km/h in the automatic");
            }

            // ---- 6. floors above the ground: up a ramp onto a slab 3 m up, and under that slab on the floor below ----
            {
                Func<MapData> deckMap = () =>
                {
                    MapData m = new MapData { Id = "decktest" };
                    int nx = 61, nz = 101; float[] h = new float[nx * nz];
                    m.Terrain = new HeightField(-60f, -60f, 2f, nx, nz, h, "flat") { Friction = 0.75f };
                    float rise = 3f, run = 20f, pitch = MathF.Atan2(rise, run), len = MathF.Sqrt(rise * rise + run * run), th = 0.3f;
                    // the ramp: its top face from (z 10, y 0) to (z 30, y 3); the box hangs below that face
                    Vec3 top = new Vec3(-6f, rise * 0.5f, 10f + run * 0.5f), ay = new Vec3(0f, MathF.Cos(pitch), -MathF.Sin(pitch)), b = top - ay * th;
                    m.Props.Add(new MapProp { Kind = "ramp", X = b.X, Y = b.Y, Z = b.Z, W = 4f, H = th, D = len, Pitch = pitch, Drivable = true });
                    m.Props.Add(new MapProp { Kind = "deck", X = 0f, Y = rise - th, Z = 30f + 15f, W = 16f, H = th, D = 30f, Drivable = true });
                    return m;
                };
                float[] endY = new float[2]; float[] dist = new float[2];
                for (int run = 0; run < 2; run++)
                {
                    MapData m = deckMap();
                    World w = new World(); m.AddColliders(w);
                    Vehicle v = Car("sedan", true);
                    v.Place(new Vec3(run == 0 ? -6f : 4f, 0.05f, 2f), new Vec3(1f, 0f, 0f), new Vec3(0f, 1f, 0f), new Vec3(0f, 0f, 1f));
                    w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                    v.Controller.Parked = true; w.Advance(1f); v.Controller.Parked = false;
                    v.Controller.Input = new DriverInput { Throttle = 0.55f };
                    for (int i = 0; i < 420 && v.Body.Pos[v.RefFront].Z < 48f; i++) w.Advance(dt);
                    v.Controller.Input = new DriverInput { Brake = 1f };
                    for (int i = 0; i < 120; i++) w.Advance(dt);
                    endY[run] = (v.Body.Pos[v.RefFront].Y + v.Body.Pos[v.RefRear].Y) * 0.5f; dist[run] = v.Body.Pos[v.RefFront].Z;
                    if (run == 0) check("decks: a car drives up a ramp onto a floor 3 m up and stands on it", endY[0] > 3.1f && dist[0] > 35f && v.Body.AllFinite && v.Body.BrokenBeamCount == 0,
                        "cabin floor at " + f(endY[0], "0.00") + " m (deck 3.00 m) at z " + f(dist[0], "0") + " m, " + v.Body.BrokenBeamCount + " beams broken");
                    else check("decks: under the same floor a car stays on the ground below it", endY[1] < 1.2f && dist[1] > 35f && v.Body.AllFinite,
                        "cabin floor at " + f(endY[1], "0.00") + " m under the deck at z " + f(dist[1], "0") + " m");
                }
            }

            // ---- 5. the automatic is untouched: it still changes up by itself ----
            {
                Vehicle v = Car("sedan", false); World w = Stage(v); VehicleController c = v.Controller;
                c.Input = new DriverInput { Throttle = 1f };
                for (int i = 0; i < 600; i++) w.Advance(dt);
                check("automatic (computer drivers): still changes up on its own", c.Gear >= 3 && c.Speed * 3.6f > 90f, "gear " + c.Gear + ", " + f(c.Speed * 3.6f, "0") + " km/h after 10 s");
            }
        }
    }
}
