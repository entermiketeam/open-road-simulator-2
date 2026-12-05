using UnityEngine;
using CrashSim.SoftBodyPhysics;
using SolidBox = CrashSim.SoftBodyPhysics.BoxCollider; // not Unity's BoxCollider

namespace CrashSim.Simulation
{
    /// <summary>Draws a rigid obstacle of the physics world and follows it when it moves.</summary>
    public sealed class ObstacleView : MonoBehaviour
    {
        StaticCollider _collider;
        bool _isGround;

        /// <param name="isGround">The first plane of a scenario: drawn as a large slab instead of a plate.</param>
        public static ObstacleView Create(StaticCollider collider, Material material, bool isGround)
        {
            bool round = collider is CylinderCollider;
            GameObject go = GameObject.CreatePrimitive(round ? PrimitiveType.Cylinder : PrimitiveType.Cube);
            go.name = "Obstacle " + collider.Name;
            // The primitive's own Unity collider is not used: all collisions happen in the soft-body solver.
            Collider unityCollider = go.GetComponent<Collider>();
            if (unityCollider != null) Destroy(unityCollider);
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            ObstacleView view = go.AddComponent<ObstacleView>();
            view._collider = collider;
            view._isGround = isGround;
            view.Place();
            return view;
        }

        void Place()
        {
            Transform t = transform;
            SolidBox box = _collider as SolidBox;
            CylinderCollider cylinder = _collider as CylinderCollider;
            PlaneCollider plane = _collider as PlaneCollider;
            if (box != null)
            {
                t.position = SoftBodyDebugView.ToUnity(box.Center);
                t.rotation = Quaternion.LookRotation(SoftBodyDebugView.ToUnity(box.AxisZ), Vector3.up);
                t.localScale = SoftBodyDebugView.ToUnity(box.Half) * 2f;
            }
            else if (cylinder != null)
            {
                // Unity's cylinder primitive is 2 units tall and 1 unit wide.
                t.position = SoftBodyDebugView.ToUnity(cylinder.Base) + Vector3.up * (cylinder.Height * 0.5f);
                t.localScale = new Vector3(cylinder.Radius * 2f, cylinder.Height * 0.5f, cylinder.Radius * 2f);
            }
            else if (plane != null)
            {
                // A slab whose face lies on the plane and whose body is on the solid side.
                Vector3 n = SoftBodyDebugView.ToUnity(plane.Normal);
                float thickness = _isGround ? 1f : 0.1f;
                float extent = _isGround ? 400f : 6f;
                t.position = n * (plane.Offset - thickness * 0.5f);
                t.rotation = Quaternion.FromToRotation(Vector3.up, n);
                t.localScale = new Vector3(extent, thickness, extent);
            }
        }

        void LateUpdate()
        {
            if (_collider != null && _collider.Velocity.LengthSquared > 0f) Place();
        }
    }
}
