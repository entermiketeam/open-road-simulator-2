using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using CrashSim.Cameras;
using CrashSim.Simulation;

namespace CrashSim.EditorTools
{
    /// <summary>
    /// Creates the physics laboratory scene. Menu: CrashSim > Create Physics Lab Scene.
    /// From a terminal: Unity -batchmode -quit -projectPath . -executeMethod CrashSim.EditorTools.PhysicsLabSceneBuilder.Create
    /// </summary>
    public static class PhysicsLabSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/PhysicsLab.unity";

        [MenuItem("CrashSim/Create Physics Lab Scene")]
        public static void Create()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            Camera cam = Camera.main;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;
            cam.fieldOfView = 50f;
            cam.gameObject.AddComponent<LabOrbitCamera>();

            Light sun = Object.FindObjectOfType<Light>();
            if (sun != null)
            {
                sun.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
                sun.shadows = LightShadows.Soft;
                sun.intensity = 1.2f;
            }

            new GameObject("CrashLab").AddComponent<CrashLab>();

            EditorSceneManager.SaveScene(scene, ScenePath);

            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == ScenePath))
            {
                scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }
            Debug.Log("Physics lab scene saved to " + ScenePath);
        }
    }
}
