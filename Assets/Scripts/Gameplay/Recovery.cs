using System;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>
    /// The recovery tool (key M): an invisible crane hooked to one car. It lifts the car a little, turns it upright with
    /// its present heading, and holds it where the player steers the hook - pulled along, turned, raised or lowered - and
    /// on release it sets the car down on its wheels before letting go.
    ///
    /// It moves the car the way gravity does: every node gets the same acceleration field (one for the whole car's
    /// motion and one for its turning), in proportion to its own mass. Nothing is pushed against anything else, so the
    /// tool puts no load into the body's beams or the suspension - it can not bend, dent or break the car it carries,
    /// and the car arrives where it is put by moving there, never by a jump in position.
    /// </summary>
    public sealed class RecoveryTool : IForceGenerator
    {
        public readonly Vehicle Car;
        /// <summary>Where the hook holds the car's middle, and which way the car points (radians about the vertical).</summary>
        public Vec3 Target;
        public float Yaw;
        /// <summary>Set down: lowering onto the wheels; Done once it has let go.</summary>
        public bool Lowering, Done;
        float _lowerClock;
        readonly HeightField _ground;

        const float Kp = 9f, Kd = 6f, KpRot = 14f, KdRot = 7f, MaxAccel = 14f, MaxAlpha = 6f;

        public RecoveryTool(Vehicle car, HeightField ground)
        {
            Car = car; _ground = ground;
            Vec3 o, f, u, r; car.TrueFrame(out o, out f, out u, out r);
            Vec3 flat = new Vec3(f.X, 0f, f.Z);
            if (flat.LengthSquared < 1e-3f) flat = new Vec3(u.X, 0f, u.Z);         // standing on its nose or tail
            Yaw = MathF.Atan2(flat.X, flat.Z);
            // lifted clear of the ground: a car on its roof or side needs room to turn over
            float lift = u.Y < 0.6f ? 1.6f : 0.35f;
            Target = new Vec3(o.X, Ground(o.X, o.Z) + RideHeight() + lift, o.Z);
            car.Controller.Parked = true;
        }

        float Ground(float x, float z) { return _ground != null ? _ground.Height(x, z) : 0f; }

        /// <summary>How high the car's reference point sits above the ground on its wheels (from the car as built).</summary>
        float RideHeight()
        {
            Vec3[] q = Car.LocalRest;
            float floor = (q[Car.RefFront].Y + q[Car.RefRear].Y) * 0.5f, low = float.MaxValue;
            foreach (Vec3 p in q) low = MathF.Min(low, p.Y);
            return floor - low;
        }

        /// <summary>The player moves the hook: along the ground (world x, z), up and down, and turns the car.</summary>
        public void Steer(float dx, float dz, float dy, float dyaw, float dt)
        {
            if (Lowering || Done) return;
            Target = new Vec3(Target.X + dx * 3f * dt, Target.Y + dy * 1.2f * dt, Target.Z + dz * 3f * dt);
            float floor = Ground(Target.X, Target.Z) + RideHeight() + 0.15f;
            Target = new Vec3(Target.X, Math.Clamp(Target.Y, floor, floor + 3f), Target.Z);
            Yaw += dyaw * 1.2f * dt;
        }

        /// <summary>M again: set the car down on its wheels, then let go.</summary>
        public void Release()
        {
            if (Lowering) return;
            Lowering = true; _lowerClock = 0f;
        }

        public void Apply(World world, float h)
        {
            if (Done) return;
            SoftBody b = Car.Body;
            if (Lowering)
            {
                // down at a walking pace until the car rests on its wheels (or after a few seconds whatever happens)
                _lowerClock += h;
                float rest = Ground(Target.X, Target.Z) + RideHeight();
                Target = new Vec3(Target.X, MathF.Max(rest - 0.05f, Target.Y - 0.6f * h), Target.Z);
                Vec3 o0, f0, u0, r0; Car.TrueFrame(out o0, out f0, out u0, out r0);
                if (_lowerClock > 6f || (Target.Y <= rest && o0.Y - rest < 0.08f && u0.Y > 0.9f)) { Done = true; Car.Controller.Parked = true; return; }
            }
            // where the car is and how it moves as a whole: mass-weighted centre and velocity
            double mx = 0, my = 0, mz = 0, vx = 0, vy = 0, vz = 0, m = 0;
            for (int i = 0; i < b.NodeCount; i++)
            {
                float mi = b.Mass[i]; m += mi;
                mx += b.Pos[i].X * mi; my += b.Pos[i].Y * mi; mz += b.Pos[i].Z * mi;
                vx += b.Vel[i].X * mi; vy += b.Vel[i].Y * mi; vz += b.Vel[i].Z * mi;
            }
            Vec3 c = new Vec3((float)(mx / m), (float)(my / m), (float)(mz / m)), vc = new Vec3((float)(vx / m), (float)(vy / m), (float)(vz / m));
            Vec3 o, f, u, r; Car.TrueFrame(out o, out f, out u, out r);
            // the hook holds the frame's origin; the centre of mass is what is accelerated
            Vec3 err = Target - o;
            Vec3 aLin = err * Kp - vc * Kd - world.Gravity;                     // and it carries the car's weight
            float al = aLin.Length; if (al > MaxAccel) aLin = aLin * (MaxAccel / al);
            // turning it to stand upright with the wanted heading
            Vec3 ft = new Vec3(MathF.Sin(Yaw), 0f, MathF.Cos(Yaw)), ut = Vec3.Up, rt = Vec3.Cross(ut, ft);
            Vec3 rotErr = (Vec3.Cross(f, ft) + Vec3.Cross(u, ut) + Vec3.Cross(r, rt)) * 0.5f;
            Vec3 alpha = rotErr * KpRot;
            float aa = alpha.Length; if (aa > MaxAlpha) alpha = alpha * (MaxAlpha / aa);
            for (int i = 0; i < b.NodeCount; i++)
            {
                Vec3 ri = b.Pos[i] - c;
                // every node: the common acceleration, the turning one about the centre, and a damping of the car's
                // own spin (each node's motion relative to the centre, which a rigid turn is made of)
                Vec3 a = aLin + Vec3.Cross(alpha, ri) - (b.Vel[i] - vc) * KdRot;
                b.Force[i] = b.Force[i] + a * b.Mass[i];
            }
        }
    }
}
