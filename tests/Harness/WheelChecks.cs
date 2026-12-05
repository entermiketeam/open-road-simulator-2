using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>
    /// The wheels stay put: camber, toe and hub position of every wheel measured in the car's own frame while it
    /// drives straight, accelerates, brakes, corners, crosses a rough road, lands a jump, rubs another stock car and
    /// drives on with a bent corner - and the suspension still bends and breaks in a hard hit.
    /// </summary>
    public static class WheelChecks
    {
        /// <summary>What the wheels did during the measured part of a run.</summary>
        sealed class Stats
        {
            public readonly List<float>[] Camber = { new List<float>(), new List<float>(), new List<float>(), new List<float>() };
            public readonly List<float>[] Hub = { new List<float>(), new List<float>(), new List<float>(), new List<float>() };
            public float MaxSpeed;
            public bool Finite = true;

            /// <summary>Wobble: RMS of camber about its own 0.25 s moving average, worst wheel, degrees.</summary>
            public float Wobble { get { float m = 0f; foreach (var s in Camber) m = MathF.Max(m, Rms(s)); return m; } }
            /// <summary>Largest camber swing (max - min) of any wheel, degrees.</summary>
            public float Range { get { float m = 0f; foreach (var s in Camber) if (s.Count > 0) { float lo = float.MaxValue, hi = float.MinValue; foreach (float x in s) { lo = MathF.Min(lo, x); hi = MathF.Max(hi, x); } m = MathF.Max(m, hi - lo); } return m; } }
            /// <summary>Largest mean camber of any wheel (how far it leans), degrees.</summary>
            public float Lean { get { float m = 0f; foreach (var s in Camber) m = MathF.Max(m, MathF.Abs(Mean(s))); return m; } }
            /// <summary>Hub movement relative to its own suspension pivots (around its moving average), worst wheel, mm.</summary>
            public float HubShake { get { float m = 0f; foreach (var s in Hub) m = MathF.Max(m, Rms(s)); return m; } }
            /// <summary>Difference in mean camber between the left and right wheel of an axle, degrees.</summary>
            public float LeftRight { get { return MathF.Max(MathF.Abs(Mean(Camber[0]) - Mean(Camber[1])), MathF.Abs(Mean(Camber[2]) - Mean(Camber[3]))); } }

            static float Mean(List<float> s) { double a = 0; foreach (float x in s) a += x; return s.Count > 0 ? (float)(a / s.Count) : 0f; }
            static float Rms(List<float> s)
            {
                const int win = 150; double acc = 0; int n = 0;
                for (int i = win; i < s.Count - win; i += 2)
                {
                    double avg = 0; int c = 0;
                    for (int j = i - win; j <= i + win; j += 5) { avg += s[j]; c++; }
                    avg /= c; acc += (s[i] - avg) * (s[i] - avg); n++;
                }
                return n > 0 ? (float)Math.Sqrt(acc / n) : 0f;
            }
        }

        const float Dt = 1f / 600f;

        static void Sample(Vehicle v, Stats st)
        {
            SoftBody b = v.Body;
            Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
            for (int k = 0; k < 4 && k < v.Wheels.Count; k++)
            {
                WheelInfo w = v.Wheels[k];
                Vec3 pi = b.Pos[w.Inner], po = b.Pos[w.Outer];
                Vec3 ax = (w.Left ? pi - po : po - pi).Normalized;
                st.Camber[k].Add(MathF.Asin(Math.Clamp(Vec3.Dot(ax, u), -1f, 1f)) * 57.2958f);
                int a = w.Front ? 0 : 1;
                Vec3 pm = (b.Pos[v.AxleNodes[a * 2]] + b.Pos[v.AxleNodes[a * 2 + 1]]) * 0.5f, d = (pi + po) * 0.5f - pm;
                st.Hub[k].Add(MathF.Sqrt(Vec3.Dot(d, f) * Vec3.Dot(d, f) + Vec3.Dot(d, r) * Vec3.Dot(d, r)) * 1000f);
            }
        }

        /// <summary>Drives along the car's own heading; <paramref name="pedals"/> may override the driver (time, speed) and returns null to stop.</summary>
        static Stats Run(World w, Vehicle v, float seconds, float measureFrom, Func<float, float, DriverInput?> pedals)
        {
            Stats st = new Stats();
            Vec3 o0, f0, u0, r0; v.Frame(out o0, out f0, out u0, out r0);
            for (float t = 0f; t < seconds; t += Dt)
            {
                float spd = v.Controller.Speed;
                Vec3 o, f, u, r; v.Frame(out o, out f, out u, out r);
                float steer = Driver.SteerTo(v, o0 + f0 * (Vec3.Dot(o - o0, f0) + 30f + MathF.Max(0f, spd)), spd);
                DriverInput? inp = pedals(t, spd);
                if (inp == null) break;
                DriverInput d = inp.Value; if (float.IsNaN(d.Steer)) d.Steer = steer;
                v.Controller.Input = d;
                w.Advance(Dt);
                st.MaxSpeed = MathF.Max(st.MaxSpeed, spd);
                if (!v.Body.AllFinite) { st.Finite = false; break; }
                if (t >= measureFrom) Sample(v, st);
            }
            return st;
        }

        static DriverInput Hold(float spd, float kmh) { DriverInput d = Driver.Pedals(spd, kmh / 3.6f, 0f, 0.4f); d.Steer = float.NaN; return d; }

        static Vehicle Car(World w, string id)
        {
            Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
            w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
            return v;
        }

        /// <summary>A straight test strip: 3 cm waves every 2.5 m and a smooth 5 cm bump every 7 m, or a ramp to jump off.</summary>
        static HeightField Strip(bool jump)
        {
            float x0 = -15f, z0 = -20f, cell = 0.25f; int nx = 121, nz = 3000;
            float[] h = new float[nx * nz];
            for (int iz = 0; iz < nz; iz++)
                for (int ix = 0; ix < nx; ix++)
                {
                    float x = x0 + ix * cell, z = z0 + iz * cell, y = 0f;
                    if (!jump && z > 20f)
                    {
                        float s = MathF.Sin(z * 2f * MathF.PI / 2.5f);
                        y = 0.03f * s * s;
                        float m = ((z % 7f) + 7f) % 7f;
                        if (m < 0.8f) y += 0.05f * MathF.Sin(m / 0.8f * MathF.PI) * ((((int)(z / 7f)) % 2 == 0) == (x < 0f) ? 1f : 0.3f);
                    }
                    if (jump && z > 60f && z < 69f) y = (z - 60f) / 9f * 0.9f;
                    h[iz * nx + ix] = y;
                }
            return new HeightField(x0, z0, cell, nx, nz, h, "strip");
        }

        static int DetachedWheels(Vehicle v) { int n = 0; foreach (WheelInfo w in v.Wheels) if (v.Body.Parts[w.Part].Detached) n++; return n; }

        /// <summary>Beams holding a wheel (hub, upright, arms, springs): how many are broken and how many are bent.</summary>
        static void SuspensionDamage(Vehicle v, WheelInfo w, out int broken, out int bent)
        {
            broken = 0; bent = 0;
            SoftBody b = v.Body;
            for (int i = 0; i < b.BeamCount; i++)
            {
                Beam bm = b.Beams[i];
                bool mine = bm.A == w.Inner || bm.B == w.Inner || bm.A == w.Outer || bm.B == w.Outer || bm.A == w.Upright || bm.B == w.Upright;
                if (!mine) continue;
                if (bm.Broken) broken++; else if (bm.PlasticWork > 1f) bent++;
            }
        }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 18. Wheels and suspension ==");

            // ---- the cause: with only two hub nodes the wheel's camber flops at speed ----
            {
                bool keep = VehicleFactory.Uprights;
                Stats before, after;
                VehicleFactory.Uprights = false;
                try { World w = new World(); Vehicle v = Car(w, "stock_modern"); before = Run(w, v, 12f, 6f, (t, s) => Hold(s, 150f)); }
                finally { VehicleFactory.Uprights = keep; }
                { World w = new World(); Vehicle v = Car(w, "stock_modern"); after = Run(w, v, 12f, 6f, (t, s) => Hold(s, 150f)); }
                check("wheel camber is held by the upright (the two-node hub let it flop at speed)", before.Range > 20f && after.Range < 8f && after.Wobble < 1.5f && after.Finite,
                    "stock car at 150 km/h - two-node hub as before: camber swings " + f(before.Range, "0") + " deg, wobble " + f(before.Wobble, "0.0") + " deg RMS; with the upright: swings " + f(after.Range, "0.0") + " deg, wobble " + f(after.Wobble, "0.00") + " deg RMS");
            }

            // ---- straight, accelerating, braking, cornering: every car ----
            foreach (string id in new[] { "stock_modern", "stock_1998", "stock_classic", "sedan", "pickup", "coupe" })
            {
                List<string> notes = new List<string>(); bool ok = true;
                foreach (float kmh in new[] { 50f, 150f })
                {
                    World w = new World(); Vehicle v = Car(w, id);
                    Stats s = Run(w, v, 12f, 6f, (t, sp) => Hold(sp, kmh));
                    bool good = s.Finite && s.Wobble < 1.5f && s.Range < 8f && s.HubShake < 5f && s.LeftRight < 2.5f;
                    ok &= good;
                    notes.Add(f(kmh, "0") + " km/h: wobble " + f(s.Wobble, "0.00") + " deg, swing " + f(s.Range, "0.0") + " deg, hub " + f(s.HubShake, "0.0") + " mm, left/right " + f(s.LeftRight, "0.0") + " deg" + (good ? "" : " (TOO MUCH)"));
                }
                {
                    World w = new World(); Vehicle v = Car(w, id);
                    Stats s = Run(w, v, 8f, 0.5f, (t, sp) => new DriverInput { Throttle = 1f, Steer = float.NaN });
                    bool good = s.Finite && s.Wobble < 1.5f && s.Range < 8f; ok &= good;
                    notes.Add("full throttle to " + f(s.MaxSpeed * 3.6f, "0") + " km/h: wobble " + f(s.Wobble, "0.00") + " deg" + (good ? "" : " (TOO MUCH)"));
                }
                {
                    World w = new World(); Vehicle v = Car(w, id);
                    bool braking = false; float bt = -1f;
                    Stats s = Run(w, v, 40f, 0f, (t, sp) =>
                    {
                        if (!braking && sp > 140f / 3.6f) { braking = true; bt = t; }
                        if (braking && sp < 1f) return null;
                        return braking ? new DriverInput { Brake = 1f, Steer = float.NaN } : new DriverInput { Throttle = 1f, Steer = float.NaN };
                    });
                    bool good = s.Finite && s.Wobble < 1.5f && s.Range < 9f && braking; ok &= good;
                    notes.Add("braking from 140 km/h: wobble " + f(s.Wobble, "0.00") + " deg" + (good ? "" : " (TOO MUCH)"));
                }
                {
                    World w = new World(); Vehicle v = Car(w, id);
                    Stats s = Run(w, v, 12f, 6f, (t, sp) => { DriverInput d = Driver.Pedals(sp, 80f / 3.6f, 0.12f, 0.4f); return d; });
                    bool good = s.Finite && s.Lean < 6f && s.Wobble < 1f; ok &= good;
                    notes.Add("tight circle at 80 km/h: wheels lean " + f(s.Lean, "0.0") + " deg, wobble " + f(s.Wobble, "0.00") + " deg" + (good ? "" : " (TOO MUCH)"));
                }
                check(id + ": wheels steady driving straight, accelerating, braking and cornering", ok, string.Join("; ", notes));
            }

            // ---- rough road and a jump ----
            foreach (string id in new[] { "stock_modern", "stock_1998", "sedan", "pickup" })
            {
                Stats rough, jump; bool landed = false; int off; float settle = 0f, tyreAir = 1f, tyreLeft = 1f;
                {
                    World w = new World(); HeightField hf = Strip(false); w.Colliders.Add(hf); w.Ground = hf;
                    Vehicle v = Car(w, id);
                    rough = Run(w, v, 14f, 2f, (t, sp) => Hold(sp, 90f));
                }
                {
                    World w = new World(); HeightField hf = Strip(true); w.Colliders.Add(hf); w.Ground = hf;
                    Vehicle v = Car(w, id);
                    bool air = false; float tLand = -1f;
                    jump = new Stats();
                    Vec3 o0, f0, u0, r0; v.Frame(out o0, out f0, out u0, out r0);
                    for (float t = 0f; t < 12f; t += Dt)
                    {
                        float sp = v.Controller.Speed;
                        Vec3 o, fw, up, rt; v.Frame(out o, out fw, out up, out rt);
                        DriverInput d = Driver.Pedals(sp, 75f / 3.6f, Driver.SteerTo(v, o0 + f0 * (Vec3.Dot(o - o0, f0) + 30f + sp), sp), 0.4f);
                        v.Controller.Input = d;
                        w.Advance(Dt);
                        if (!v.Body.AllFinite) { jump.Finite = false; break; }
                        int load = 0; foreach (WheelInfo q in v.Wheels) if (q.Load > 0f) load++;
                        if (load == 0 && t > 1f) air = true;
                        if (air && tLand < 0f && load > 0) { tLand = t; landed = true; }
                        if (tLand > 0f)
                        {
                            float vy = (v.Body.Vel[v.RefFront].Y + v.Body.Vel[v.RefRear].Y) * 0.5f;
                            if (MathF.Abs(vy) > 0.5f) settle = t - tLand;
                            if (t > tLand + 0.3f) Sample(v, jump);
                            if (t > tLand + 3f) break;
                        }
                    }
                    off = DetachedWheels(v);
                    foreach (WheelInfo q in v.Wheels) { tyreAir = MathF.Min(tyreAir, q.Pressure); tyreLeft = MathF.Min(tyreLeft, q.Health); }
                }
                bool ok = rough.Finite && rough.Wobble < 2.5f && rough.Range < 20f && jump.Finite && landed && off == 0 && jump.Wobble < 2f && jump.Range < 12f && settle < 1.2f;   // the heavy pickup bounces a little longer than the cars
                check(id + ": wheels steady on a rough road and after landing a jump", ok,
                    "rough road at 90 km/h: wobble " + f(rough.Wobble, "0.00") + " deg, swing " + f(rough.Range, "0.0") + " deg; 0.9 m ramp at 75 km/h: " + (landed ? "landed" : "NO LANDING") +
                    ", big bounce over after " + f(settle, "0.00") + " s, then wobble " + f(jump.Wobble, "0.00") + " deg, swing " + f(jump.Range, "0.0") + " deg, wheels off: " + off + "; tyres after the landing: structure " + f(tyreLeft * 100, "0") + " %, air " + f(tyreAir * 100, "0") + " %");
            }

            // ---- rubbing doors with another stock car at speed ----
            {
                World w = new World();
                Vehicle a = Car(w, "stock_1998"), b = Car(w, "stock_1998");
                Vec3 oa0, fa0, ua0, ra0; a.Frame(out oa0, out fa0, out ua0, out ra0);
                float width = a.Spec.Width;
                b.Place(oa0 + ra0 * (width + 0.5f), ra0, ua0, fa0);
                float target = 100f / 3.6f, closest = float.MaxValue; Stats st = new Stats();
                for (float t = 0f; t < 18f; t += Dt)
                {
                    foreach (Vehicle v in new[] { a, b })
                    {
                        Vec3 vo, vf, vu, vr; v.Frame(out vo, out vf, out vu, out vr);
                        float sp = v.Controller.Speed, lane = v == a ? 0f : width + 0.5f;
                        // car a leans on car b for three seconds at 100 km/h
                        if (v == a && t > 7f && t < 10f) lane = width * 0.8f;
                        Vec3 aim = oa0 + ra0 * lane + fa0 * (Vec3.Dot(vo - oa0, fa0) + 25f + sp);
                        v.Controller.Input = Driver.Pedals(sp, target, Driver.SteerTo(v, aim, sp), 0.4f);
                    }
                    w.Advance(Dt);
                    if (!a.Body.AllFinite || !b.Body.AllFinite) { st.Finite = false; break; }
                    if (t > 7f && t < 11f)
                    {
                        Vec3 x = (a.Body.Pos[a.RefFront] + a.Body.Pos[a.RefRear]) * 0.5f, y = (b.Body.Pos[b.RefFront] + b.Body.Pos[b.RefRear]) * 0.5f;
                        closest = MathF.Min(closest, MathF.Abs(Vec3.Dot(y - x, ra0)));
                    }
                    if (t > 13f) Sample(a, st);
                }
                int off = DetachedWheels(a) + DetachedWheels(b);
                bool contact = closest < width + 0.05f;
                bool ok = st.Finite && contact && off == 0 && st.Wobble < 1.5f && st.Range < 8f;
                check("stock cars rubbing doors at 100 km/h: no wheel knocked loose, wheels steady afterwards", ok,
                    (contact ? "doors pressed together (centres " + f(closest, "0.00") + " m apart, car " + f(width, "0.00") + " m wide)" : "THE CARS NEVER TOUCHED (closest " + f(closest, "0.00") + " m)") + ", wheels off " + off + ", afterwards wobble " + f(st.Wobble, "0.00") + " deg, swing " + f(st.Range, "0.0") + " deg");
            }

            // ---- a hard corner hit still bends the suspension, as much as with the old hub (nothing is welded on) ----
            // (over a range of speeds: whether one or two beams of an arm bend in one crash is a matter of chance)
            {
                float[] speeds = { 110f, 115f, 120f, 125f, 130f };
                int[] bentNew = new int[2], bentOld = new int[2]; bool fin = true; int k = 0;
                foreach (string id in new[] { "stock_1998", "sedan" })
                {
                    foreach (bool uprights in new[] { true, false })
                        foreach (float kmh in speeds)
                        {
                            bool keep = VehicleFactory.Uprights; VehicleFactory.Uprights = uprights;
                            try
                            {
                                World w = new World();
                                Vehicle v = Car(w, id);
                                WheelInfo fl = v.Wheels[0];
                                Vec3 hub = (v.Body.Pos[fl.Inner] + v.Body.Pos[fl.Outer]) * 0.5f;
                                float front = 0f; foreach (Vec3 q in v.LocalRest) front = MathF.Max(front, q.Z);
                                // a wall that only the left corner of the car meets: the wheel is driven back into the car
                                float edge = hub.X + 0.35f;
                                w.Colliders.Add(new BoxCollider(new Vec3(edge - 2f, 1f, front + 1.3f), new Vec3(2f, 1f, 1f)));
                                for (int i = 0; i < v.Body.NodeCount; i++) v.Body.Vel[i] = new Vec3(0f, 0f, kmh / 3.6f);
                                foreach (WheelInfo q in v.Wheels) q.Spin = kmh / 3.6f / q.Radius;
                                for (float t = 0f; t < 2f; t += Dt) { v.Controller.Input = new DriverInput { Brake = t > 0.1f ? 1f : 0f }; w.Advance(Dt); }
                                fin &= v.Body.AllFinite;
                                int broken, bent; SuspensionDamage(v, fl, out broken, out bent);
                                // at how many of the speeds the struck wheel's suspension was bent or broken
                                if (bent + broken > 0) { if (uprights) bentNew[k]++; else bentOld[k]++; }
                            }
                            finally { VehicleFactory.Uprights = keep; }
                        }
                    k++;
                }
                check("a hard corner hit (110 to 130 km/h) still bends the wheel's suspension, as it did before the fix", fin && bentNew[0] >= 3 && bentNew[1] >= 3 && bentNew[0] >= bentOld[0] && bentNew[1] >= bentOld[1],
                    "the struck wheel's suspension bent or broken in how many of 5 hits - stock car " + bentNew[0] + " (old hub " + bentOld[0] + "), sedan " + bentNew[1] + " (old hub " + bentOld[1] + ")");
            }

            // ---- driving on with damaged suspension: a bent arm, then a torn upright link ----
            foreach (bool torn in new[] { false, true })
            {
                World w = new World();
                Vehicle v = Car(w, "stock_1998");
                WheelInfo fl = v.Wheels[0];
                SoftBody b = v.Body;
                int bentArm = -1, brokenLink = -1;
                for (int i = 0; i < b.BeamCount; i++)
                {
                    ref Beam bm = ref b.Beams[i];
                    bool hubArm = (bm.A == fl.Inner || bm.B == fl.Inner) && (bm.A == v.AxleNodes[0] || bm.B == v.AxleNodes[0]);
                    bool upLink = (bm.A == fl.Upright || bm.B == fl.Upright) && (bm.A == v.AxleNodes[1] || bm.B == v.AxleNodes[1]);
                    if (hubArm && bentArm < 0) { bentArm = i; bm.Rest += 0.03f; }                   // the arm bent 3 cm longer
                    if (torn && upLink && brokenLink < 0) { brokenLink = i; bm.Broken = true; }    // and one upright link torn
                }
                Stats s = Run(w, v, 12f, 5f, (t, sp) => Hold(sp, 80f));
                bool ok = s.Finite && bentArm >= 0 && (brokenLink >= 0) == torn && DetachedWheels(v) == 0 && s.MaxSpeed > 70f / 3.6f
                    && (torn ? s.Range < 60f : s.Wobble < 1.5f && s.Range < 8f);
                check(torn ? "a torn upright link: the wheel is loose and leans, but stays on and the car still drives"
                           : "a bent suspension arm: the wheel sits crooked but steady at 80 km/h", ok,
                    "reached " + f(s.MaxSpeed * 3.6f, "0") + " km/h, wobble " + f(s.Wobble, "0.00") + " deg, swing " + f(s.Range, "0.0") + " deg, the wheels lean up to " + f(s.Lean, "0.0") + " deg, wheels off " + DetachedWheels(v));
            }
        }
    }
}
