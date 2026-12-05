using UnityEngine;
using CrashSim.InputHandling;

namespace CrashSim.Cameras
{
    /// <summary>
    /// Free orbit camera of the physics lab: drag with the right mouse button to look around,
    /// scroll to zoom. It follows a moving target point smoothly.
    /// </summary>
    public sealed class LabOrbitCamera : MonoBehaviour
    {
        public Vector3 target = new Vector3(0f, 0.6f, 0f);
        public float distance = 9f;
        public float yaw = 55f, pitch = 18f;
        public float sensitivity = 3f;
        public float followSharpness = 6f;

        Vector3 _smoothTarget;

        void Start() { _smoothTarget = target; }

        void LateUpdate()
        {
            if (KeyInput.MouseHeld(1))
            {
                Vector2 d = KeyInput.MouseDelta;
                yaw += d.x * sensitivity;
                pitch = Mathf.Clamp(pitch - d.y * sensitivity, -5f, 85f);
            }
            distance = Mathf.Clamp(distance * (1f - KeyInput.Scroll * 1.5f), 2f, 60f);

            // Unscaled time: the camera stays responsive while the simulation is paused or slowed down.
            _smoothTarget = Vector3.Lerp(_smoothTarget, target, 1f - Mathf.Exp(-followSharpness * Time.unscaledDeltaTime));
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.SetPositionAndRotation(_smoothTarget - rotation * Vector3.forward * distance, rotation);
        }
    }
}
