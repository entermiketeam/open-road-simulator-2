using System.Collections.Generic;
using System.IO;
using UnityEngine;
using CrashSim.Cameras;
using CrashSim.InputHandling;
using CrashSim.SoftBodyPhysics;
using CrashSim.Tests;

namespace CrashSim.Simulation
{
    /// <summary>Solver rate presets offered in the physics settings.</summary>
    public enum PhysicsQuality
    {
        Standard = 2000,
        High = 3000,
        Ultra = 4000,
    }

    /// <summary>
    /// Physics laboratory scene: runs any scenario from <see cref="ScenarioCatalog"/> on the test sled,
    /// steps the solver from FixedUpdate and shows live measurements.
    /// Keys: [ ] scenario, - = speed, R restart, Space pause, T slow motion, B beams.
    /// </summary>
    public sealed class CrashLab : MonoBehaviour
    {
        public PhysicsQuality quality = PhysicsQuality.Standard;
        public int scenarioIndex;
        public float speedKmh = 50f;
        [Tooltip("Write a telemetry file for every run into the user data folder.")]
        public bool recordTelemetry = true;

        ScenarioRun _run;
        CrashRecorder _recorder;
        StreamWriter _telemetryFile;
        readonly List<GameObject> _spawned = new List<GameObject>();
        readonly List<SoftBodyDebugView> _views = new List<SoftBodyDebugView>();
        Material _skinMaterial, _obstacleMaterial, _groundMaterial, _lineMaterial;
        LabOrbitCamera _camera;
        bool _paused, _slow, _showBeams = true, _finished;
        float _startLength;
        double _solverMs;
        GUIStyle _style;

        const float SlowMotionFactor = 0.1f;

        void Awake()
        {
            Time.fixedDeltaTime = 0.01f; // 100 Hz game loop; the solver subdivides it further
            _skinMaterial = Lit(new Color(0.75f, 0.12f, 0.1f), 0.6f, 0.45f);
            _obstacleMaterial = Lit(new Color(0.55f, 0.56f, 0.6f), 0f, 0.2f);
            _groundMaterial = Lit(new Color(0.23f, 0.24f, 0.26f), 0f, 0.1f);
            // "Hidden/Internal-Colored" ships with every render pipeline and draws plain vertex colours.
            _lineMaterial = new Material(Shader.Find("Hidden/Internal-Colored"));
        }

        static Material Lit(Color color, float metallic, float smoothness)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            Material m = new Material(shader) { color = color };
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness); // URP
            m.SetFloat("_Glossiness", smoothness); // built-in
            return m;
        }

        void Start()
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                _camera = cam.GetComponent<LabOrbitCamera>();
                if (_camera == null) _camera = cam.gameObject.AddComponent<LabOrbitCamera>();
            }
            Restart();
        }

        CrashScenario Scenario { get { return ScenarioCatalog.All[scenarioIndex]; } }

        public void Restart()
        {
            CloseTelemetry();
            foreach (GameObject go in _spawned) Destroy(go);
            _spawned.Clear();
            _views.Clear();

            scenarioIndex = Mathf.Clamp(scenarioIndex, 0, ScenarioCatalog.All.Count - 1);
            CrashScenario scenario = Scenario;
            scenario.SpeedKmh = speedKmh;
            _run = scenario.Build(() => TestSpecimens.CrashSled(), (int)quality);

            if (recordTelemetry)
            {
                string dir = Path.Combine(Application.persistentDataPath, "runs");
                Directory.CreateDirectory(dir);
                _telemetryFile = new StreamWriter(Path.Combine(dir, scenario.Id + "_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jsonl"));
            }
            _recorder = new CrashRecorder(_run, _telemetryFile);
            _finished = false;

            foreach (SoftBody body in _run.World.Bodies)
            {
                SoftBodyDebugView view = SoftBodyDebugView.Create(body, _skinMaterial, _lineMaterial);
                view.showBeams = _showBeams;
                _views.Add(view);
                _spawned.Add(view.gameObject);
            }
            for (int i = 0; i < _run.World.Colliders.Count; i++)
                _spawned.Add(ObstacleView.Create(_run.World.Colliders[i], i == 0 ? _groundMaterial : _obstacleMaterial, i == 0).gameObject);

            Vec3 min, max;
            _run.Subject.Bounds(out min, out max);
            _startLength = max.Z - min.Z;
        }

        void FixedUpdate()
        {
            if (_paused || _run == null) return;
            if (!_run.Subject.AllFinite) { _paused = true; Debug.LogError("Solver diverged: non-finite node state. Raise the physics quality."); return; }
            float started = Time.realtimeSinceStartup;
            _recorder.Advance(Time.fixedDeltaTime * (_slow ? SlowMotionFactor : 1f));
            _solverMs = Mathf.Lerp((float)_solverMs, (Time.realtimeSinceStartup - started) * 1000f, 0.1f);

            if (!_finished && _recorder.Elapsed > 0.3f && _recorder.AtRest)
            {
                _finished = true;
                _recorder.Finish();
                CloseTelemetry();
            }
        }

        void Update()
        {
            if (KeyInput.Pressed(Key.Restart)) Restart();
            if (KeyInput.Pressed(Key.Pause)) _paused = !_paused;
            if (KeyInput.Pressed(Key.SlowMotion)) _slow = !_slow;
            if (KeyInput.Pressed(Key.ToggleBeams))
            {
                _showBeams = !_showBeams;
                foreach (SoftBodyDebugView v in _views) v.showBeams = _showBeams;
            }
            int count = ScenarioCatalog.All.Count;
            if (KeyInput.Pressed(Key.NextScenario)) { scenarioIndex = (scenarioIndex + 1) % count; Restart(); }
            if (KeyInput.Pressed(Key.PreviousScenario)) { scenarioIndex = (scenarioIndex + count - 1) % count; Restart(); }
            if (KeyInput.Pressed(Key.SpeedUp)) { speedKmh = Mathf.Min(speedKmh + 10f, 200f); Restart(); }
            if (KeyInput.Pressed(Key.SpeedDown)) { speedKmh = Mathf.Max(speedKmh - 10f, 0f); Restart(); }

            if (_camera != null && _run != null && _run.Subject.AllFinite)
                _camera.target = SoftBodyDebugView.ToUnity(_run.Subject.CenterOfMass);
        }

        void CloseTelemetry()
        {
            if (_telemetryFile == null) return;
            _telemetryFile.Dispose();
            _telemetryFile = null;
        }

        void OnDestroy() { CloseTelemetry(); }

        // Developer read-out of the lab scene. The game's real interface is built separately in UI/.
        void OnGUI()
        {
            if (_run == null) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true };
            World w = _run.World;
            SoftBody s = _run.Subject;
            Vec3 min, max;
            s.Bounds(out min, out max);
            float fixedDt = Time.fixedDeltaTime;
            string text =
                "<b>" + Scenario.Title + "</b>  (" + (scenarioIndex + 1) + "/" + ScenarioCatalog.All.Count + ")\n" +
                Scenario.Description + "\n" +
                "Test speed: " + speedKmh.ToString("0") + " km/h    Solver: " + w.SolverHz + " Hz" +
                (_paused ? "    PAUSED" : _slow ? "    SLOW MOTION x0.1" : "") + "\n\n" +
                "Time: " + _recorder.Elapsed.ToString("0.000") + " s\n" +
                "Object speed: " + (s.MeanVelocity.Length * 3.6f).ToString("0.0") + " km/h\n" +
                "Peak deceleration: " + _recorder.PeakDecelG.ToString("0.0") + " g\n" +
                "Peak force on the obstacle: " + (_recorder.PeakObstacleForce / 1000f).ToString("0") + " kN\n" +
                "Peak force between bodies: " + (_recorder.PeakBodyForce / 1000f).ToString("0") + " kN\n" +
                "Object length: " + (max.Z - min.Z).ToString("0.000") + " m (was " + _startLength.ToString("0.000") + ")\n" +
                "Broken beams: " + s.BrokenBeamCount + " of " + s.BeamCount + "\n\n" +
                "Energy, kJ — plastic: " + (w.Energy.Plastic / 1000).ToString("0.0") + "  damping: " + (w.Energy.Damping / 1000).ToString("0.0") +
                "  contact: " + (w.Energy.Contact / 1000).ToString("0.0") + "  rupture: " + (w.Energy.Rupture / 1000).ToString("0.0") + "\n" +
                "Energy balance error: " + (_recorder.MaxEnergyError * 100).ToString("0.0") + " %\n" +
                "Physics: " + _solverMs.ToString("0.00") + " ms per step of " + (fixedDt * 1000f).ToString("0") + " ms\n\n" +
                "[ ] scenario   - = speed   R restart   Space pause   T slow motion   B beams   RMB + mouse camera";
            foreach (PartInfo p in s.Parts)
                if (p.AttachmentBeams > 0)
                    text += "\n" + p.Name + ": mounts broken " + p.AttachmentBroken + "/" + p.AttachmentBeams + (p.Detached ? "  — TORN OFF" : "");

            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(10, 10, 620, 400), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(22, 18, 600, 390), text, _style);
        }
    }
}
