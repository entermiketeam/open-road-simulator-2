using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Vehicles
{
    /// <summary>One door opening on each side of the car, measured along the car (Z), m. Hinges are at the front edge.</summary>
    public struct DoorSpec
    {
        public float ZRear, ZFront;
        public DoorSpec(float zRear, float zFront) { ZRear = zRear; ZFront = zFront; }
    }

    /// <summary>What happened when the player pulled a door handle.</summary>
    public enum DoorAction { None, Opening, Closing, Jammed, Detached, Stiff, NoDoor, Blocked, WontLatch }

    /// <summary>
    /// A door: its own panel of nodes hung on two hinge pivots at the front edge. The pivots are bolted to the
    /// pillar with breakable mounts, the rear edge is held by a latch (brittle links that can be released),
    /// compression-only seals let the shut door rest on the body and pass side loads into it, and a
    /// tension-only check strap limits how far it swings. Opening and closing is done by a limited hand force,
    /// so anything in the way - a wall, another car, a crushed pillar - really stops the door.
    /// </summary>
    public sealed class DoorInfo
    {
        public string Name;
        public int Index, Part;
        public bool Left, Front;
        /// <summary>Panel nodes: row * 3 + column. Rows bottom, middle, belt line, window frame; column 0 at the hinges.</summary>
        public readonly int[] Nodes = new int[12];
        public int PivotLow, PivotHigh;
        /// <summary>Hinge mounts (pivot to body), latch links, seals, the panel's own beams, the check strap.</summary>
        public readonly List<int> Mounts = new List<int>(), Latches = new List<int>(), Seals = new List<int>(), Panel = new List<int>();
        public int Strap = -1;
        /// <summary>Door node at the latch edge and the body node next to it: the opening angle is measured between them.</summary>
        public int Edge, Frame;
        /// <summary>Body nodes at the hinge side and the latch side of the opening, and their distance as built.</summary>
        public int ApertureA, ApertureB;
        public float Aperture0;
        public float ZRear, ZFront, YBottom, YTop;
        /// <summary>+1 or -1 so that opening is a positive angle; the raw angle of the shut door.</summary>
        public float Sign = 1f, Angle0;
        /// <summary>How far the door opens, rad, and its moment of inertia about the hinge axis, kg*m^2.</summary>
        public float MaxAngle = 1.15f, Inertia = 5f;

        // ---- state ----
        public bool WantOpen, Latched = true, Pushing, Detached;
        public float Angle, Rate, Ref, PushClock, Severity, Target;

        public bool HingeDamaged, LatchBroken;
    }

    public static class DoorSystem
    {
        const float Kp = 30f, Kd = 9f, HandForce = 320f, YankForce = 520f, SwingRate = 2.2f, StiffRate = 0.9f;
        /// <summary>Bent door or pillar beyond these values and the door is stuck in its frame.</summary>
        const float JamStrain = 0.025f, JamAperture = 0.03f, JamAngle = 0.075f;

        static Vec3 Perp(Vec3 r, Vec3 a) { return r - a * Vec3.Dot(r, a); }

        /// <summary>Raw (unsigned convention) angle of the door edge around the hinge axis, relative to the frame node.</summary>
        public static float RawAngle(SoftBody b, DoorInfo d)
        {
            Vec3 p0 = b.Pos[d.PivotLow];
            Vec3 a = (b.Pos[d.PivotHigh] - p0).Normalized;
            Vec3 rs = Perp(b.Pos[d.Frame] - p0, a), rd = Perp(b.Pos[d.Edge] - p0, a);
            return MathF.Atan2(Vec3.Dot(Vec3.Cross(rs, rd), a), Vec3.Dot(rs, rd));
        }

        /// <summary>Opening angle, rad: 0 = shut, positive = open.</summary>
        public static float Measure(SoftBody b, DoorInfo d)
        {
            float a = d.Sign * RawAngle(b, d) - d.Angle0;
            if (a > MathF.PI) a -= 2f * MathF.PI; else if (a < -MathF.PI) a += 2f * MathF.PI;
            return a;
        }

        /// <summary>Rotates <paramref name="p"/> about the axis through <paramref name="o"/> along unit <paramref name="a"/> (Rodrigues).</summary>
        public static Vec3 Rotate(Vec3 p, Vec3 o, Vec3 a, float angle)
        {
            Vec3 r = p - o;
            float c = MathF.Cos(angle), s = MathF.Sin(angle);
            return o + r * c + Vec3.Cross(a, r) * s + a * (Vec3.Dot(a, r) * (1f - c));
        }

        /// <summary>
        /// How badly the door and its frame are bent: 0 = like new, 1 or more = jammed. Three things count:
        /// the shut door driven out of line with its frame, the opening itself racked, and the panel crumpled.
        /// </summary>
        public static float Assess(SoftBody b, DoorInfo d)
        {
            float strain = 0f;
            foreach (int i in d.Panel) strain += b.Beams[i].Broken ? 0.3f : MathF.Abs(b.Beams[i].PlasticDelta) / b.Beams[i].Rest0;
            strain /= d.Panel.Count;
            float ap = MathF.Abs((b.Pos[d.ApertureA] - b.Pos[d.ApertureB]).Length - d.Aperture0) / d.Aperture0;
            float offLine = d.Latched ? MathF.Abs(Measure(b, d)) : 0f;
            int broken = 0; foreach (int i in d.Mounts) if (b.Beams[i].Broken) broken++;
            float s = MathF.Max(MathF.Max(strain / JamStrain, ap / JamAperture), offLine / JamAngle);
            return MathF.Max(s, broken > d.Mounts.Count / 2 ? 0.5f : 0f);
        }

        public static DoorAction Toggle(Vehicle car, int index)
        {
            if (index < 0 || index >= car.Doors.Count) return DoorAction.NoDoor;
            DoorInfo d = car.Doors[index];
            SoftBody b = car.Body;
            if (d.Detached) return DoorAction.Detached;
            d.PushClock = 0f;
            if (d.WantOpen)
            {
                d.WantOpen = false; d.Pushing = true; d.Ref = d.Angle;
                return DoorAction.Closing;
            }
            d.Severity = Assess(b, d);
            if (d.Severity >= 1f && d.Latched) return DoorAction.Jammed;
            foreach (int i in d.Latches) b.Beams[i].Inactive = true;
            d.Latched = false;
            d.WantOpen = true; d.Pushing = true; d.Ref = d.Angle;
            d.Target = d.Severity > 0.4f ? MathF.Min(d.MaxAngle, 0.65f) : d.MaxAngle;
            return d.Severity > 0.4f ? DoorAction.Stiff : DoorAction.Opening;
        }

        /// <summary>Called by the vehicle controller every substep.</summary>
        public static void Update(Vehicle car, float h)
        {
            SoftBody b = car.Body;
            for (int k = 0; k < car.Doors.Count; k++)
            {
                DoorInfo d = car.Doors[k];
                if (d.Detached) continue;
                int brokenMounts = 0, brokenLatches = 0;
                foreach (int i in d.Mounts) if (b.Beams[i].Broken) brokenMounts++;
                foreach (int i in d.Latches) if (b.Beams[i].Broken) brokenLatches++;
                d.HingeDamaged = brokenMounts > 0; d.LatchBroken = brokenLatches > 0;
                if (brokenMounts == d.Mounts.Count)
                {
                    d.Detached = true; d.WantOpen = false; d.Pushing = false; d.Latched = false;
                    car.Events.Add("door.torn_off:" + k);
                    continue;
                }
                // a crash that snaps every latch link throws the door open
                if (d.Latched && brokenLatches == d.Latches.Count) d.Latched = false;

                Vec3 p0 = b.Pos[d.PivotLow];
                Vec3 a = (b.Pos[d.PivotHigh] - p0).Normalized;
                Vec3 rd = Perp(b.Pos[d.Edge] - p0, a);
                float r2 = MathF.Max(1e-4f, rd.LengthSquared);
                // opening speed from the angle itself (relative to the body): node velocities would also carry the
                // rotation of the whole car, and a car spinning after a crash then pushed its doors the wrong way
                float angle = Measure(b, d);
                d.Rate += ((angle - d.Angle) / h - d.Rate) * 0.05f;
                d.Angle = angle;
                if (d.Latched) continue;

                float force = 0f;
                if (d.Pushing)
                {
                    d.PushClock += h;
                    float goal = d.WantOpen ? d.Target : 0f;
                    float rate = d.Severity > 0.4f ? StiffRate : SwingRate;
                    if (!d.WantOpen && d.Ref < 0.3f) rate = MathF.Min(rate, 0.7f); // the last bit is closed gently, not slammed
                    d.Ref += Math.Clamp(goal - d.Ref, -rate * h, rate * h);
                    float err = d.Ref - d.Angle;
                    float limit = d.Severity > 0.4f ? YankForce : HandForce;
                    force = Math.Clamp(d.Inertia * (Kp * err - Kd * d.Rate) / MathF.Sqrt(r2), -limit, limit);
                    if (d.WantOpen && MathF.Abs(goal - d.Angle) < 0.04f && MathF.Abs(d.Rate) < 0.3f) d.Pushing = false;
                    else if (MathF.Abs(err) > 0.3f && d.PushClock > 0.7f || d.PushClock > 5f)
                    {
                        // the door cannot follow the hand: something is in the way
                        d.Pushing = false; d.Ref = d.Angle;
                        if (!(d.WantOpen == false && d.Angle < 0.06f)) car.Events.Add("door.blocked:" + k);
                    }
                    // the latch only catches when the door is really in its frame, not swung through it
                    if (!d.WantOpen && d.Angle < 0.035f && d.Angle > -0.03f) TryLatch(car, d, k);
                }
                else if (d.WantOpen)
                {
                    // detent: an open door stays roughly where it was left
                    force = Math.Clamp(d.Inertia * (8f * (d.Target - d.Angle) - 4f * d.Rate) / MathF.Sqrt(r2), -70f, 70f);
                }
                else if (d.Angle < 0.035f && d.Angle > -0.03f) TryLatch(car, d, k);
                if (force == 0f) continue;

                // the hand pushes along the latch edge; the reaction goes into the hinges
                Vec3 total = Vec3.Zero;
                for (int row = 0; row < 4; row++)
                {
                    int n = d.Nodes[row * 3 + 2];
                    Vec3 r = Perp(b.Pos[n] - p0, a);
                    Vec3 t = Vec3.Cross(a, r).Normalized * (d.Sign * force * 0.25f);
                    b.Force[n] = b.Force[n] + t;
                    total = total + t;
                }
                b.Force[d.PivotLow] = b.Force[d.PivotLow] - total * 0.5f;
                b.Force[d.PivotHigh] = b.Force[d.PivotHigh] - total * 0.5f;
            }
        }

        static void TryLatch(Vehicle car, DoorInfo d, int k)
        {
            SoftBody b = car.Body;
            if (d.LatchBroken)
            {
                if (d.Pushing) { d.Pushing = false; car.Events.Add("door.wont_latch:" + k); }
                return;
            }
            foreach (int i in d.Latches)
            {
                float len = (b.Pos[b.Beams[i].B] - b.Pos[b.Beams[i].A]).Length;
                if (MathF.Abs(len - b.Beams[i].Rest0) > 0.045f)
                {
                    if (d.Pushing && d.PushClock > 1.5f) { d.Pushing = false; car.Events.Add("door.wont_latch:" + k); }
                    return;
                }
            }
            // the latch catches and pulls the door into its seals
            foreach (int i in d.Latches) { b.Beams[i].Inactive = false; b.Beams[i].Rest = b.Beams[i].Rest0; }
            d.Latched = true; d.Pushing = false; d.Ref = 0f;
        }

        /// <summary>State bits sent to the renderer.</summary>
        public static int Flags(DoorInfo d)
        {
            return (d.WantOpen ? 1 : 0) | (d.Latched ? 2 : 0) | (d.Severity >= 1f ? 4 : 0) | (d.Detached ? 8 : 0) | (d.Pushing ? 16 : 0) |
                   (d.HingeDamaged ? 32 : 0) | (d.LatchBroken ? 64 : 0) | (d.Severity > 0.4f && d.Severity < 1f ? 128 : 0);
        }
    }
}
