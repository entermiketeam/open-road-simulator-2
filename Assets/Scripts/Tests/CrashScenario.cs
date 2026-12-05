using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Tests
{
    /// <summary>Builds the test subject: centred on X and Z, facing +Z, resting on Y = 0.</summary>
    public delegate SoftBody SubjectFactory();

    /// <summary>A scenario that has been set up and is ready to simulate.</summary>
    public sealed class ScenarioRun
    {
        public CrashScenario Scenario;
        public World World;
        /// <summary>The body under test.</summary>
        public SoftBody Subject;
        /// <summary>Second soft body (impact trolley, other vehicle), or null.</summary>
        public SoftBody Partner;
        /// <summary>The rigid obstacle whose load is measured, or null.</summary>
        public StaticCollider Obstacle;
        public float SpeedMs;
        public float AngleDeg;
    }

    /// <summary>
    /// One kind of crash test. New tests are added by deriving from this class and registering
    /// an instance in <see cref="ScenarioCatalog"/>; nothing else needs to change.
    /// </summary>
    public abstract class CrashScenario
    {
        /// <summary>Stable identifier used in file names and telemetry.</summary>
        public abstract string Id { get; }
        /// <summary>Name shown to the player.</summary>
        public abstract string Title { get; }
        public abstract string Description { get; }
        public float SpeedKmh = 50f;
        /// <summary>Longest time worth simulating, s.</summary>
        public float Duration = 2.0f;

        public abstract ScenarioRun Build(SubjectFactory subject, int solverHz);

        /// <summary>Called once per substep for scenarios that drive something (press plates ...).</summary>
        public virtual void Tick(ScenarioRun run, float dt) { }

        protected ScenarioRun Begin(SubjectFactory subject, int solverHz, out Vec3 min, out Vec3 max)
        {
            ScenarioRun run = new ScenarioRun { Scenario = this, World = new World { SolverHz = solverHz }, SpeedMs = SpeedKmh / 3.6f };
            run.Subject = subject();
            run.World.Bodies.Add(run.Subject);
            run.World.Colliders.Add(new PlaneCollider(Vec3.Up, Vec3.Zero, "ground") { Friction = 0.7f });
            run.Subject.Bounds(out min, out max);
            return run;
        }

        /// <summary>Distance left between the subject and the obstacle at the start, m.</summary>
        protected const float Gap = 0.3f;
    }

    /// <summary>Full-width rigid wall, optionally rotated so the car strikes it at an angle.</summary>
    public sealed class WallScenario : CrashScenario
    {
        readonly float _angleDeg;
        public WallScenario(float angleDeg = 0f) { _angleDeg = angleDeg; }

        public override string Id { get { return _angleDeg == 0f ? "frontal_wall" : "angled_wall_" + (int)_angleDeg; } }
        public override string Title { get { return _angleDeg == 0f ? "Frontal wall impact" : "Wall impact at " + (int)_angleDeg + "°"; } }
        public override string Description { get { return "A rigid wall across the full width of the car."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            float yaw = _angleDeg * MathF.PI / 180f;
            BoxCollider wall = new BoxCollider(Vec3.Zero, new Vec3(10f, 3f, 0.5f), yaw, "wall") { Friction = 0.4f };
            // The wall face passes just ahead of the leading front corner.
            Vec3 onFace = new Vec3(0f, 1f, max.Z + Gap + (max.X - min.X) * 0.5f * MathF.Tan(MathF.Abs(yaw)));
            wall.Center = onFace + wall.AxisZ * 0.5f;
            run.World.Colliders.Add(wall);
            run.Obstacle = wall;
            run.AngleDeg = _angleDeg;
            run.Subject.SetVelocity(new Vec3(0f, 0f, run.SpeedMs));
            return run;
        }
    }

    /// <summary>Rigid pole on the centreline, or shifted sideways by a fraction of the width.</summary>
    public sealed class PoleScenario : CrashScenario
    {
        public float Radius = 0.15f;
        /// <summary>-1 .. 1: where across the width the pole stands (0 = centre).</summary>
        public float Lateral = 0f;

        public override string Id { get { return "pole"; } }
        public override string Title { get { return "Pole impact"; } }
        public override string Description { get { return "A narrow rigid obstacle: the load is concentrated in one spot."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            float x = Lateral * (max.X - min.X) * 0.5f;
            CylinderCollider pole = new CylinderCollider(new Vec3(x, 0f, max.Z + Gap + Radius), Radius, 4f) { Friction = 0.4f };
            run.World.Colliders.Add(pole);
            run.Obstacle = pole;
            run.Subject.SetVelocity(new Vec3(0f, 0f, run.SpeedMs));
            return run;
        }
    }

    /// <summary>Rigid block covering only part of the front (small / moderate overlap).</summary>
    public sealed class OffsetBarrierScenario : CrashScenario
    {
        /// <summary>Share of the vehicle width the barrier overlaps, on the left side.</summary>
        public float Overlap = 0.4f;

        public override string Id { get { return Overlap < 0.3f ? "corner_impact" : "offset_barrier"; } }
        public override string Title { get { return (Overlap < 0.3f ? "Small overlap impact (" : "Offset impact (") + (int)(Overlap * 100) + " % overlap)"; } }
        public override string Description { get { return "The barrier covers only the left part of the front end."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            float width = max.X - min.X;
            float inner = min.X + width * Overlap; // barrier spans from far left to this X
            BoxCollider block = new BoxCollider(new Vec3(inner - 1.5f, 1f, max.Z + Gap + 0.5f), new Vec3(1.5f, 3f, 0.5f), 0f, "barrier") { Friction = 0.4f };
            run.World.Colliders.Add(block);
            run.Obstacle = block;
            run.Subject.SetVelocity(new Vec3(0f, 0f, run.SpeedMs));
            return run;
        }
    }

    /// <summary>The subject stands still and a deformable trolley rams its left flank.</summary>
    public sealed class SideImpactScenario : CrashScenario
    {
        public float TrolleyMass = 950f;
        /// <summary>Yield force of the trolley's face beams, N. Higher = a harder striker.</summary>
        public float FaceYield = 1.2e4f;

        public override string Id { get { return "side_impact"; } }
        public override string Title { get { return "Side impact by a trolley"; } }
        public override string Description { get { return "A moving deformable trolley hits the left side of the parked car."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            // Trolley: 1.5 m wide, 0.5 m tall, 2.0 m long; soft face, stiff back. Built facing +Z, then turned to +X.
            BeamMaterial face = BeamMaterial.Ductile(1.0e6f, 150f, FaceYield);
            BeamMaterial back = BeamMaterial.Ductile(1.0e6f, 150f, Math.Max(1.5e5f, FaceYield));
            const int nx = 4, ny = 2, nz = 5; const float s = 0.5f;
            SoftBody trolley = TestSpecimens.Lattice("trolley", nx, ny, nz, s, TrolleyMass / (nx * ny * nz),
                (lo, hi) => Math.Max(lo, hi) >= nz - 1 ? face : back, 0.3f);
            trolley.RotateY(MathF.PI / 2f); // +Z -> +X
            Vec3 tmin, tmax;
            trolley.Bounds(out tmin, out tmax);
            // the striking face spans 0.32 - 0.82 m above the road: door height, just above the sill
            trolley.Translate(new Vec3(min.X - Gap - tmax.X, 0.32f, 0f));
            trolley.SetVelocity(new Vec3(run.SpeedMs, 0f, 0f));
            run.World.Bodies.Add(trolley);
            run.Partner = trolley;
            run.AngleDeg = 90f;
            return run;
        }
    }

    /// <summary>The subject stands still and a deformable trolley runs into its tail.</summary>
    public sealed class RearImpactScenario : CrashScenario
    {
        public float TrolleyMass = 1400f;
        public float FaceYield = 1.5e4f;

        public override string Id { get { return "rear_impact"; } }
        public override string Title { get { return "Rear impact by a trolley"; } }
        public override string Description { get { return "A moving trolley catches up with the parked car and hits it from behind."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            BeamMaterial face = BeamMaterial.Ductile(1.0e6f, 150f, FaceYield);
            BeamMaterial back = BeamMaterial.Ductile(1.0e6f, 150f, Math.Max(1.5e5f, FaceYield));
            const int nx = 4, ny = 2, nz = 5; const float s = 0.5f;
            SoftBody trolley = TestSpecimens.Lattice("trolley", nx, ny, nz, s, TrolleyMass / (nx * ny * nz),
                (lo, hi) => Math.Max(lo, hi) >= nz - 1 ? face : back, 0.3f);
            Vec3 tmin, tmax;
            trolley.Bounds(out tmin, out tmax);
            trolley.Translate(new Vec3(0f, 0.25f, min.Z - Gap - tmax.Z));
            trolley.SetVelocity(new Vec3(0f, 0f, run.SpeedMs));
            run.World.Bodies.Add(trolley);
            run.Partner = trolley;
            run.AngleDeg = 180f;
            return run;
        }
    }

    /// <summary>Two identical subjects drive into each other head-on.</summary>
    public sealed class HeadOnScenario : CrashScenario
    {
        /// <summary>Sideways shift of the oncoming vehicle as a fraction of the width (0 = full overlap).</summary>
        public float Offset = 0f;

        public override string Id { get { return "head_on"; } }
        public override string Title { get { return "Head-on collision of two cars"; } }
        public override string Description { get { return "Both cars drive towards each other at the same speed."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            SoftBody other = subject();
            other.Name = run.Subject.Name + "_oncoming";
            other.RotateY(MathF.PI);
            other.Translate(new Vec3(Offset * (max.X - min.X), 0f, (max.Z - min.Z) + Gap));
            run.World.Bodies.Add(other);
            run.Partner = other;
            run.Subject.SetVelocity(new Vec3(0f, 0f, run.SpeedMs));
            other.SetVelocity(new Vec3(0f, 0f, -run.SpeedMs));
            return run;
        }
    }

    /// <summary>The subject is dropped flat onto the ground: loads the underside and, on vehicles, the suspension.</summary>
    public sealed class DropScenario : CrashScenario
    {
        public float Height = 1.0f;

        public override string Id { get { return "drop"; } }
        public override string Title { get { return "Drop test"; } }
        public override string Description { get { return "A fall onto the floor: load on the underbody and suspension."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            run.Subject.Translate(new Vec3(0f, Height, 0f));
            run.SpeedMs = MathF.Sqrt(2f * 9.81f * Height);
            return run;
        }
    }

    /// <summary>A rigid plate presses down on the roof at constant speed: body strength test.</summary>
    public sealed class RoofCrushScenario : CrashScenario
    {
        /// <summary>Plate speed, m/s.</summary>
        public float PressSpeed = 0.5f;
        /// <summary>How far the plate travels after touching the roof, m.</summary>
        public float Travel = 0.25f;

        float _stopHeight;

        public RoofCrushScenario() { Duration = 1.5f; }

        public override string Id { get { return "roof_crush"; } }
        public override string Title { get { return "Body strength: roof crush"; } }
        public override string Description { get { return "A rigid plate is pressed down on the roof; the resisting force of the body is measured."; } }

        public override ScenarioRun Build(SubjectFactory subject, int solverHz)
        {
            Vec3 min, max;
            ScenarioRun run = Begin(subject, solverHz, out min, out max);
            // Everything above the plane is solid: normal points down.
            PlaneCollider plate = new PlaneCollider(new Vec3(0f, -1f, 0f), new Vec3(0f, max.Y + 0.02f, 0f), "press") { Friction = 0.5f };
            plate.Velocity = new Vec3(0f, -PressSpeed, 0f);
            _stopHeight = max.Y - Travel;
            run.World.Colliders.Add(plate);
            run.Obstacle = plate;
            run.SpeedMs = PressSpeed;
            return run;
        }

        public override void Tick(ScenarioRun run, float dt)
        {
            PlaneCollider plate = (PlaneCollider)run.Obstacle;
            if (-plate.Offset <= _stopHeight) plate.Velocity = Vec3.Zero; // hold at full travel
        }
    }

    /// <summary>All tests the game offers. Register new scenarios here.</summary>
    public static class ScenarioCatalog
    {
        public static readonly List<CrashScenario> All = new List<CrashScenario>
        {
            new WallScenario(),
            new WallScenario(30f),
            new OffsetBarrierScenario(),
            new OffsetBarrierScenario { Overlap = 0.25f },
            new PoleScenario(),
            new SideImpactScenario(),
            new RearImpactScenario(),
            new HeadOnScenario(),
            new DropScenario(),
            new RoofCrushScenario(),
        };

        public static CrashScenario Find(string id)
        {
            for (int i = 0; i < All.Count; i++) if (All[i].Id == id) return All[i];
            return null;
        }
    }
}
