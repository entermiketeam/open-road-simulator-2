using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;
using CrashSim.Gameplay;

namespace CrashSim.Harness
{
    /// <summary>The recovery tool (key M): an overturned car is lifted, turned onto its wheels and set down, unharmed.</summary>
    public static class RecoveryChecks
    {
        static Vec3 Centre(Vehicle v) { return (v.Body.Pos[v.RefFront] + v.Body.Pos[v.RefRear]) * 0.5f; }

        public static void Run(Action<string, bool, string> check, Func<double, string, string> f)
        {
            Console.WriteLine("== 23. Jumping, and the recovery tool ==");
            // ---- the player on foot jumps: about half a metre, once per take-off, never in the air or lying down ----
            {
                World w = new World();
                w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.8f });
                List<Vehicle> none = new List<Vehicle>();
                Walker wk = new Walker { Pos = new Vec3(0f, 0f, 0f), Grounded = true, LastSafe = Vec3.Zero };
                for (int k = 0; k < 30; k++) wk.Step(w, none, 1f / 60f);
                float peak = 0f; bool airJump = false, landed = false;
                wk.JumpRequest = true;
                for (int k = 0; k < 90; k++)
                {
                    if (k == 15) { wk.JumpRequest = true; }          // pressed again high in the air
                    wk.Step(w, none, 1f / 60f);
                    peak = MathF.Max(peak, wk.Pos.Y);
                    if (k > 60 && wk.Grounded) landed = true;
                }
                airJump = wk.Jumps > 1;
                // knocked down: no jump
                wk.Knocked = 1f; int before = wk.Jumps; wk.JumpRequest = true;
                for (int k = 0; k < 20; k++) wk.Step(w, none, 1f / 60f);
                bool knockedJump = wk.Jumps > before;
                check("on foot: Space jumps about half a metre and lands; no second jump in the air; none when knocked down",
                    peak > 0.4f && peak < 0.7f && landed && !airJump && !knockedJump,
                    "jumped " + f(peak * 100, "0") + " cm, landed " + landed + "; jumped again in the air: " + airJump + "; jumped while knocked down: " + knockedJump);
            }
            foreach (string id in new[] { "sedan", "jdm_coupe", "pickup" })
            {
                World w = new World();
                w.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.8f });
                Vehicle v = VehicleFactory.Build(VehicleFactory.Find(id));
                w.Bodies.Add(v.Body); w.Forces.Add(v.Controller);
                // on its roof: turned over about its length and settled there
                Vec3 o0, f0, u0, r0; v.Frame(out o0, out f0, out u0, out r0);
                float top = 0f; foreach (Vec3 q in v.LocalRest) top = MathF.Max(top, q.Y);
                v.Reset(new Vec3(o0.X, top + 0.25f, o0.Z), r0 * -1f, Vec3.Up * -1f, f0);
                v.Controller.Parked = true;
                w.Advance(3f);
                Vec3 o, fw, u, r; v.TrueFrame(out o, out fw, out u, out r);
                bool wasUpsideDown = u.Y < -0.5f;
                int broken0 = v.Body.BrokenBeamCount; double plastic0 = w.Energy.Plastic;
                Vec3 start = Centre(v);

                RecoveryTool tool = new RecoveryTool(v, null);
                w.Forces.Add(tool);
                float maxStep = 0f; Vec3 prev = Centre(v);
                for (float t = 0f; t < 5f; t += 0.02f) { w.Advance(0.02f); Vec3 c = Centre(v); maxStep = MathF.Max(maxStep, (c - prev).Length); prev = c; }
                v.TrueFrame(out o, out fw, out u, out r);
                float heldUp = u.Y, heldAt = (Centre(v) - start).Length;
                tool.Release();
                float t2 = 0f;
                while (!tool.Done && t2 < 10f) { w.Advance(0.02f); t2 += 0.02f; Vec3 c = Centre(v); maxStep = MathF.Max(maxStep, (c - prev).Length); prev = c; }
                w.Forces.Remove(tool);
                w.Advance(1.5f);
                v.TrueFrame(out o, out fw, out u, out r);
                // and it still drives
                v.Controller.Parked = false; v.Controller.Input = new DriverInput { Throttle = 0.5f };
                Vec3 p0 = Centre(v); w.Advance(2f);
                float drove = (Centre(v) - p0).Length;
                int broke = v.Body.BrokenBeamCount - broken0; double bent = (w.Energy.Plastic - plastic0) / 1000.0;
                check("recovery: " + id + " on its roof is turned onto its wheels and set down unharmed",
                    wasUpsideDown && heldUp > 0.95f && u.Y > 0.95f && tool.Done && broke == 0 && bent < 0.2 && drove > 2f && maxStep < 0.3f && v.Body.AllFinite,
                    "was on its roof: " + wasUpsideDown + "; held upright (up " + f(heldUp, "0.00") + "), set down in " + f(t2, "0.0") + " s, standing up " + f(u.Y, "0.00") +
                    "; links broken " + broke + ", bent " + f(bent * 1000, "0") + " J; then drove " + f(drove, "0.0") + " m in 2 s; largest move in a 20 ms step " + f(maxStep * 100, "0") + " cm (no jumps)");
            }
        }
    }
}
