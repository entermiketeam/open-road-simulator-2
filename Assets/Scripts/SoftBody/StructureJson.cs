using System;
using System.Collections.Generic;
using System.Text;

namespace CrashSim.SoftBodyPhysics
{
    /// <summary>
    /// Structure file format, schema "crashsim.structure/1". Shared with the Go tool (tools/ctsd).
    /// {
    ///   "schema": "crashsim.structure/1", "name": "...", "collisionThickness": m,
    ///   "nodes": [ { "id": "n0", "pos": [x, y, z], "mass": kg, "part": "frame", "friction": 0.6 } ],
    ///   "beams": [ { "a": "n0", "b": "n1", "k": N/m, "c": N*s/m, "yieldT": N, "yieldC": N, "hardening": 0.4,
    ///                "breakT": 0.6, "breakC": null, "breakForce": null, "minRatio": 0.25, "kind": "normal" | "support" } ],
    ///   "triangles": [ ["n0", "n1", "n2"] ]
    /// }
    /// null for a limit means "never" (infinity).
    /// </summary>
    public static class StructureJson
    {
        public const string Schema = "crashsim.structure/1";

        public static string Save(SoftBody body)
        {
            StringBuilder sb = new StringBuilder(body.BeamCount * 170 + body.NodeCount * 100);
            sb.Append("{\n  \"schema\": ").Append(MiniJson.Quote(Schema));
            sb.Append(",\n  \"name\": ").Append(MiniJson.Quote(body.Name));
            sb.Append(",\n  \"collisionThickness\": ").Append(MiniJson.Num(body.CollisionThickness));
            sb.Append(",\n  \"nodes\": [\n");
            for (int i = 0; i < body.NodeCount; i++)
            {
                Vec3 p = body.Pos0[i];
                sb.Append("    {\"id\": ").Append(MiniJson.Quote(body.NodeId[i]))
                  .Append(", \"pos\": [").Append(MiniJson.Num(p.X)).Append(", ").Append(MiniJson.Num(p.Y)).Append(", ").Append(MiniJson.Num(p.Z))
                  .Append("], \"mass\": ").Append(MiniJson.Num(body.Mass[i]))
                  .Append(", \"part\": ").Append(MiniJson.Quote(body.Parts[body.NodePart[i]].Name))
                  .Append(", \"friction\": ").Append(MiniJson.Num(body.Friction[i]))
                  .Append(i + 1 < body.NodeCount ? "},\n" : "}\n");
            }
            sb.Append("  ],\n  \"beams\": [\n");
            for (int i = 0; i < body.BeamCount; i++)
            {
                Beam b = body.Beams[i];
                sb.Append("    {\"a\": ").Append(MiniJson.Quote(body.NodeId[b.A]))
                  .Append(", \"b\": ").Append(MiniJson.Quote(body.NodeId[b.B]))
                  .Append(", \"k\": ").Append(MiniJson.Num(b.K))
                  .Append(", \"c\": ").Append(MiniJson.Num(b.C))
                  .Append(", \"yieldT\": ").Append(MiniJson.Num(b.YieldT))
                  .Append(", \"yieldC\": ").Append(MiniJson.Num(b.YieldC))
                  .Append(", \"hardening\": ").Append(MiniJson.Num(b.Hardening))
                  .Append(", \"breakT\": ").Append(MiniJson.Num(b.BreakStrainT))
                  .Append(", \"breakC\": ").Append(MiniJson.Num(b.BreakStrainC))
                  .Append(", \"breakForce\": ").Append(MiniJson.Num(b.BreakForce))
                  .Append(", \"minRatio\": ").Append(MiniJson.Num(b.MinRatio))
                  .Append(", \"kind\": ").Append(b.Kind == BeamKind.Support ? "\"support\"" : b.Kind == BeamKind.Strap ? "\"strap\"" : "\"normal\"")
                  .Append(i + 1 < body.BeamCount ? "},\n" : "}\n");
            }
            sb.Append("  ],\n  \"triangles\": [\n");
            for (int i = 0; i < body.TriCount; i++)
            {
                sb.Append("    [").Append(MiniJson.Quote(body.NodeId[body.TriA[i]])).Append(", ")
                  .Append(MiniJson.Quote(body.NodeId[body.TriB[i]])).Append(", ")
                  .Append(MiniJson.Quote(body.NodeId[body.TriC[i]]))
                  .Append(i + 1 < body.TriCount ? "],\n" : "]\n");
            }
            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        public static SoftBody Load(string json)
        {
            Dictionary<string, object> root = MiniJson.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new FormatException("structure: root must be an object");
            object schema;
            if (!root.TryGetValue("schema", out schema) || (schema as string) != Schema)
                throw new FormatException("structure: expected schema '" + Schema + "'");

            SoftBody body = new SoftBody();
            object name;
            if (root.TryGetValue("name", out name) && name is string) body.Name = (string)name;
            body.CollisionThickness = Num(root, "collisionThickness", body.CollisionThickness);

            foreach (object o in Array(root, "nodes", true))
            {
                Dictionary<string, object> n = (Dictionary<string, object>)o;
                List<object> pos = (List<object>)n["pos"];
                if (pos.Count != 3) throw new FormatException("structure: node pos needs 3 numbers");
                body.AddNode(new Vec3((float)(double)pos[0], (float)(double)pos[1], (float)(double)pos[2]),
                    Num(n, "mass", float.NaN), body.Part((string)n["part"]), Num(n, "friction", 0.6f), (string)n["id"]);
            }
            foreach (object o in Array(root, "beams", true))
            {
                Dictionary<string, object> b = (Dictionary<string, object>)o;
                BeamMaterial m;
                m.K = Num(b, "k", float.NaN);
                m.C = Num(b, "c", 0f);
                m.YieldT = Num(b, "yieldT", float.PositiveInfinity);
                m.YieldC = Num(b, "yieldC", float.PositiveInfinity);
                m.Hardening = Num(b, "hardening", 0f);
                m.BreakStrainT = Num(b, "breakT", float.PositiveInfinity);
                m.BreakStrainC = Num(b, "breakC", float.PositiveInfinity);
                m.BreakForce = Num(b, "breakForce", float.PositiveInfinity);
                m.MinRatio = Num(b, "minRatio", 0.25f);
                object kind;
                string kindName = b.TryGetValue("kind", out kind) ? kind as string : null;
                BeamKind bk = kindName == "support" ? BeamKind.Support : kindName == "strap" ? BeamKind.Strap : BeamKind.Normal;
                body.AddBeam(Node(body, b["a"]), Node(body, b["b"]), in m, bk);
            }
            foreach (object o in Array(root, "triangles", false))
            {
                List<object> t = (List<object>)o;
                if (t.Count != 3) throw new FormatException("structure: triangle needs 3 node ids");
                body.AddTriangle(Node(body, t[0]), Node(body, t[1]), Node(body, t[2]));
            }
            return body;
        }

        static int Node(SoftBody body, object id)
        {
            int i = body.FindNode(id as string ?? "");
            if (i < 0) throw new FormatException("structure: unknown node '" + id + "'");
            return i;
        }

        static List<object> Array(Dictionary<string, object> d, string key, bool required)
        {
            object v;
            if (d.TryGetValue(key, out v) && v is List<object>) return (List<object>)v;
            if (required) throw new FormatException("structure: '" + key + "' array missing");
            return new List<object>();
        }

        static float Num(Dictionary<string, object> d, string key, float fallback)
        {
            object v;
            return d.TryGetValue(key, out v) && v is double ? (float)(double)v : fallback;
        }
    }
}
