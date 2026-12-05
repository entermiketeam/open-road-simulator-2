using System;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Harness
{
    /// <summary>
    /// Drifting: a rear-drive car with balanced grip slides its tail out under power and can be caught with countersteer;
    /// a front-drive saloon pushes wide instead. Different cars, different handling.
    /// </summary>
    public static class DriftChecks
    {
        static float Slip(Vehicle v)
        {
            SoftBody b = v.Body;
            Vec3 vc = (b.Vel[v.RefFront] + b.Vel[v.RefRear]) * 0.5f, f = (b.Pos[v.RefFront] - b.Pos[v.RefRear]).Normalized;
            float along = Vec3.Dot(vc, f), across = (vc - f * along).Length;
            return MathF.Atan2(across, MathF.Abs(along)) * 180f / MathF.PI;
        }
        static float Yaw(Vehicle v) { Vec3 f = v.Body.Pos[v.RefFront] - v.Body.Pos[v.RefRear]; return MathF.Atan2(f.X, f.Z); }

        public static (float peakSlip, float recovered, float spun, float entry) PowerSlide(string id)
        {
            World w = new World();
            w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.8f });
            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
            w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
            v.Controller.Parked = true; w.Advance(1.5f); v.Controller.Parked = false;
            VehicleController c = v.Controller;
            c.CountersteerLock = true;              // the player at the wheel
            float t = 0f;
            while (c.Speed < 12.5f && t < 10f) { c.Input = new DriverInput { Throttle = 0.7f }; w.Advance(0.02f); t += 0.02f; }
            float entry = c.Speed;
            float peak = 0f, y0 = Yaw(v), prev = y0, turned = 0f;
            // full throttle and a firm turn in, until the tail steps out past 25 degrees (or two seconds)
            for (float s = 0f; s < 2.0f && Slip(v) < 25f; s += 0.02f)
            {
                c.Input = new DriverInput { Throttle = 1f, Steer = 0.7f };
                w.Advance(0.02f);
                peak = MathF.Max(peak, Slip(v));
                float y = Yaw(v), dy = y - prev; if (dy > MathF.PI) dy -= 2f * MathF.PI; else if (dy < -MathF.PI) dy += 2f * MathF.PI; turned += dy; prev = y;
            }
            // catch it as a driver does: countersteer in proportion to the slide, ease the throttle, straighten up
            for (float s = 0f; s < 3f; s += 0.02f)
            {
                float sl = Slip(v);
                peak = MathF.Max(peak, sl);
                c.Input = new DriverInput { Throttle = sl > 15f ? 0.1f : 0.3f, Steer = -Math.Clamp(sl / 30f, 0f, 1f) };
                w.Advance(0.02f);
                float y = Yaw(v), dy = y - prev; if (dy > MathF.PI) dy -= 2f * MathF.PI; else if (dy < -MathF.PI) dy += 2f * MathF.PI; turned += dy; prev = y;
            }
            return (peak, Slip(v), MathF.Abs(turned) * 180f / MathF.PI, entry * 3.6f);
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 24. Drifting ==");
            var drift = PowerSlide("jdm_coupe");
            check("drift: the Kitsune RZ (rear drive, balanced grip) slides its tail out under power and is caught with countersteer",
                drift.peakSlip > 15f && drift.recovered < 8f && drift.spun < 200f,
                "from " + f(drift.entry, "0") + " km/h, full throttle and a turn in: the body slid up to " + f(drift.peakSlip, "0") + "° from where it pointed; countersteered, back to " + f(drift.recovered, "0") + "° (turned " + f(drift.spun, "0") + "° in all, no spin)");
            var push = PowerSlide("sedan");
            check("drift: the front-drive Sedan pushes wide instead of sliding its tail",
                push.peakSlip < 10f,
                "the same: the body slid at most " + f(push.peakSlip, "0") + "° (front tyres giving way first)");
            var hayate = PowerSlide("jdm_sedan");
            check("drift: the Hayate GT-S (rear drive) can be provoked into a slide too, and caught",
                hayate.peakSlip > 10f && hayate.recovered < 8f && hayate.spun < 200f,
                "body slid up to " + f(hayate.peakSlip, "0") + "°, back to " + f(hayate.recovered, "0") + "° after countersteering");
        }
    }
}
