using System;
using System.IO;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Tests
{
    /// <summary>
    /// Runs a scenario and measures it: deceleration of the subject, obstacle and body-to-body loads,
    /// energy balance. Used by the in-game test screen and by the headless checks alike.
    /// </summary>
    public sealed class CrashRecorder
    {
        public readonly ScenarioRun Run;
        /// <summary>Sampling interval of the measurements, s.</summary>
        public const float SampleDt = 0.001f;

        public double StartEnergy;
        public float PeakDecelG, PeakObstacleForce, PeakBodyForce;
        /// <summary>Largest relative error of the energy account seen so far.</summary>
        public double MaxEnergyError;
        public double StartTime;

        readonly Vec3[] _velocityHistory = new Vec3[10];
        int _samples;
        double _sampleClock;
        TelemetryWriter _telemetry;

        /// <summary>Check the energy balance every sample (costly with many bodies; the free-driving maps turn it off).</summary>
        public bool TrackEnergy = true;

        public CrashRecorder(ScenarioRun run, TextWriter telemetry = null)
        {
            Run = run;
            StartEnergy = run.World.MechanicalEnergy();
            StartTime = run.World.Time;
            if (telemetry != null)
            {
                _telemetry = new TelemetryWriter(telemetry);
                _telemetry.Header(run.Scenario.Id, run.World, run.SpeedMs, run.AngleDeg);
            }
        }

        /// <summary>Advances the simulation by <paramref name="dt"/> seconds, sampling every millisecond.</summary>
        public void Advance(float dt)
        {
            World w = Run.World;
            float h = 1f / w.SolverHz;
            _sampleClock += dt;
            while (_sampleClock >= h * 0.999999)
            {
                int perSample = Math.Max(1, (int)Math.Round(SampleDt / h)), steps = 0;
                for (; steps < perSample && _sampleClock >= h * 0.999999; steps++)
                {
                    Run.Scenario.Tick(Run, h);
                    w.Step(h);
                    _sampleClock -= h;
                }
                Sample(steps * h);
            }
        }

        void Sample(float span)
        {
            World w = Run.World;
            double obstacle = 0;
            for (int c = 1; c < w.Colliders.Count; c++) obstacle += w.Colliders[c].TakeImpulse(); // 0 is the ground
            w.Colliders[0].TakeImpulse();
            float obstacleForce = (float)(obstacle / span);
            float bodyForce = (float)(w.BodyContacts.TakeImpulse() / span);
            PeakObstacleForce = Math.Max(PeakObstacleForce, obstacleForce);
            PeakBodyForce = Math.Max(PeakBodyForce, bodyForce);

            // Acceleration of the subject (any direction), averaged over 10 ms.
            Vec3 velocity = Run.Subject.MeanVelocity;
            int slot = _samples % _velocityHistory.Length;
            if (_samples >= _velocityHistory.Length)
                PeakDecelG = Math.Max(PeakDecelG, (_velocityHistory[slot] - velocity).Length / (_velocityHistory.Length * span) / 9.81f);
            _velocityHistory[slot] = velocity;
            _samples++;

            if (TrackEnergy)
            {
                double error = Math.Abs(w.MechanicalEnergy() + w.Energy.Total - w.Energy.External - StartEnergy) / Math.Max(StartEnergy + w.Energy.External, 1.0);
                if (error > MaxEnergyError) MaxEnergyError = error;
            }

            if (_telemetry != null) _telemetry.Frame(w, obstacleForce, bodyForce);
        }

        /// <summary>True once nothing moves any more.</summary>
        public bool AtRest
        {
            get
            {
                double ke = 0, m = 0;
                foreach (SoftBody b in Run.World.Bodies) { ke += b.KineticEnergy; m += b.TotalMass; }
                return ke < 0.5 * m * 0.05 * 0.05; // everything slower than ~5 cm/s on average
            }
        }

        public float Elapsed { get { return (float)(Run.World.Time - StartTime); } }

        public void Finish()
        {
            if (_telemetry != null) _telemetry.Summary(Run.World, StartEnergy);
        }
    }
}
