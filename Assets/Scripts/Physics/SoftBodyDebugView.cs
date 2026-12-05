using System.Collections.Generic;
using UnityEngine;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Simulation
{
    /// <summary>
    /// Shows a soft body exactly as the solver sees it: the collision skin as a lit mesh whose
    /// vertices ARE the physics nodes, and the beams as lines coloured by how far each has yielded.
    /// This is the laboratory view for checking the physics, not the final look of a vehicle.
    /// </summary>
    public sealed class SoftBodyDebugView : MonoBehaviour
    {
        public bool showBeams = true;

        SoftBody _body;
        Mesh _skin, _lines;
        Vector3[] _skinVerts, _lineVerts;
        Color32[] _lineColors;
        int[] _skinNode; // skin vertex -> node index
        GameObject _lineObject;

        static readonly Color32 Intact = new Color32(70, 200, 255, 255);
        static readonly Color32 Yielded = new Color32(255, 60, 30, 255);
        static readonly Color32 Hidden = new Color32(0, 0, 0, 0);

        public static Vector3 ToUnity(Vec3 v) { return new Vector3(v.X, v.Y, v.Z); }

        public static SoftBodyDebugView Create(SoftBody body, Material skinMaterial, Material lineMaterial)
        {
            GameObject go = new GameObject("SoftBody " + body.Name);
            SoftBodyDebugView view = go.AddComponent<SoftBodyDebugView>();
            view.Build(body, skinMaterial, lineMaterial);
            return view;
        }

        void Build(SoftBody body, Material skinMaterial, Material lineMaterial)
        {
            _body = body;

            // ---- skin: one vertex per node that carries a collision triangle ----
            Dictionary<int, int> vertexOf = new Dictionary<int, int>();
            List<int> nodes = new List<int>();
            int[] indices = new int[body.TriCount * 3];
            Vec3 centre = body.CenterOfMass;
            for (int t = 0; t < body.TriCount; t++)
            {
                int a = body.TriA[t], b = body.TriB[t], c = body.TriC[t];
                // Collision triangles are two-sided; for drawing, face them away from the body centre.
                Vec3 n = Vec3.Cross(body.Pos[b] - body.Pos[a], body.Pos[c] - body.Pos[a]);
                Vec3 mid = (body.Pos[a] + body.Pos[b] + body.Pos[c]) * (1f / 3f);
                // In Unity's left-handed space Cross(b - a, c - a) is the front-face normal; flip triangles facing inward.
                if (Vec3.Dot(n, mid - centre) < 0f) { int tmp = b; b = c; c = tmp; }
                indices[t * 3] = Vertex(a, vertexOf, nodes);
                indices[t * 3 + 1] = Vertex(b, vertexOf, nodes);
                indices[t * 3 + 2] = Vertex(c, vertexOf, nodes);
            }
            _skinNode = nodes.ToArray();
            _skinVerts = new Vector3[_skinNode.Length];
            _skin = new Mesh { name = body.Name + " skin" };
            _skin.MarkDynamic();
            FillSkin();
            _skin.vertices = _skinVerts;
            _skin.triangles = indices;
            gameObject.AddComponent<MeshFilter>().sharedMesh = _skin;
            gameObject.AddComponent<MeshRenderer>().sharedMaterial = skinMaterial;

            // ---- beams ----
            _lineVerts = new Vector3[body.BeamCount * 2];
            _lineColors = new Color32[body.BeamCount * 2];
            int[] lineIndices = new int[body.BeamCount * 2];
            for (int i = 0; i < lineIndices.Length; i++) lineIndices[i] = i;
            _lines = new Mesh { name = body.Name + " beams" };
            _lines.MarkDynamic();
            if (_lineVerts.Length > 65000) _lines.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            FillLines();
            _lines.vertices = _lineVerts;
            _lines.colors32 = _lineColors;
            _lines.SetIndices(lineIndices, MeshTopology.Lines, 0);
            _lineObject = new GameObject("Beams");
            _lineObject.transform.SetParent(transform, false);
            _lineObject.AddComponent<MeshFilter>().sharedMesh = _lines;
            _lineObject.AddComponent<MeshRenderer>().sharedMaterial = lineMaterial;
            Refresh();
        }

        static int Vertex(int node, Dictionary<int, int> vertexOf, List<int> nodes)
        {
            int v;
            if (vertexOf.TryGetValue(node, out v)) return v;
            v = nodes.Count;
            nodes.Add(node);
            vertexOf[node] = v;
            return v;
        }

        void FillSkin()
        {
            Vec3[] pos = _body.Pos;
            for (int i = 0; i < _skinVerts.Length; i++)
            {
                Vec3 p = pos[_skinNode[i]];
                _skinVerts[i] = new Vector3(p.X, p.Y, p.Z);
            }
        }

        void FillLines()
        {
            Vec3[] pos = _body.Pos;
            Beam[] beams = _body.Beams;
            for (int i = 0, n = _body.BeamCount; i < n; i++)
            {
                Vec3 a = pos[beams[i].A], b = pos[beams[i].B];
                _lineVerts[i * 2] = new Vector3(a.X, a.Y, a.Z);
                _lineVerts[i * 2 + 1] = new Vector3(b.X, b.Y, b.Z);
                // 20 % of permanent strain shows as fully red; a broken beam is not drawn at all.
                Color32 c = beams[i].Broken ? Hidden : Color32.Lerp(Intact, Yielded, Mathf.Clamp01(beams[i].PlasticStrain * 5f));
                if (beams[i].Broken) _lineVerts[i * 2 + 1] = _lineVerts[i * 2];
                _lineColors[i * 2] = c;
                _lineColors[i * 2 + 1] = c;
            }
        }

        /// <summary>Copies the current physics state into the meshes.</summary>
        public void Refresh()
        {
            FillSkin();
            _skin.vertices = _skinVerts;
            _skin.RecalculateNormals();
            _skin.RecalculateBounds();

            _lineObject.SetActive(showBeams);
            if (!showBeams) return;
            FillLines();
            _lines.vertices = _lineVerts;
            _lines.colors32 = _lineColors;
            _lines.RecalculateBounds();
        }

        void LateUpdate() { if (_body != null) Refresh(); }

        void OnDestroy()
        {
            if (_skin != null) Destroy(_skin);
            if (_lines != null) Destroy(_lines);
        }
    }
}
