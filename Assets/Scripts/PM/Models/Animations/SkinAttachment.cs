using System.Collections.Generic;
using UnityEngine;

namespace PM.Models.Animations
{
    /// <summary>
    /// Attaches skinned meshes (e.g. the arms, which are animated by their vertices) to two parts: the whole mesh is
    /// turned and stretched along the line between its start and end point so those points land on the attach
    /// points of the start and end part (the mesh's own shape isn't bent).
    /// </summary>
    public static class SkinAttachment
    {
        /// <summary>While set, meshes are left as animated (to see and pick their own start / end points).</summary>
        public static bool ShowUndeformed;

        /// <summary>The start / end vertex of each binding as animated, before the last attach moved the mesh.</summary>
        public static readonly Dictionary<SkinBinding, (Vector3 start, Vector3 end)> LastUndeformed = new();

        /// <summary>Finds "X_arm_skin" meshes and binds them to "X_joint1" (shoulder) and "X_hand".</summary>
        public static List<SkinBinding> Detect(PMModel model)
        {
            List<SkinBinding> result = new();
            Group[] groups = model.Model.Groups;
            for (int i = 0; i < groups.Length; i++)
            {
                string name = groups[i].name;
                int at = name.IndexOf("_arm_skin");
                if (at <= 0 || groups[i].shapeId < 0)
                    continue;
                string side = name.Substring(0, at);
                int start = Find(groups, side + "_joint1"), end = Find(groups, side + "_hand");
                if (start >= 0 && end >= 0)
                    result.Add(new SkinBinding { skin = i, start = start, end = end, enabled = true });
            }
            return result;
        }

        static int Find(Group[] groups, string name)
        {
            for (int i = 0; i < groups.Length; i++)
                if (groups[i].name == name)
                    return i;
            return -1;
        }

        static bool Valid(PMModel model, SkinBinding b)
        {
            int count = model.Groups.Length;
            return b != null && b.skin >= 0 && b.skin < count && b.start >= 0 && b.start < count && b.end >= 0 && b.end < count
                && model.Groups[b.skin].SubShapeInstances != null && model.Groups[b.skin].SubShapeInstances.Length > 0;
        }

        /// <summary>Model space (relative to the groups root) matrix of a group's Unity transform.</summary>
        public static Matrix4x4 ToModel(PMModel model, Transform t) => model.GroupsRoot.worldToLocalMatrix * t.localToWorldMatrix;

        /// <summary>Attach points on the two parts, in model space.</summary>
        public static (Vector3 start, Vector3 end) Targets(PMModel model, SkinBinding b) =>
            (ToModel(model, model.Groups[b.start].transform).MultiplyPoint3x4(b.startOffset),
             ToModel(model, model.Groups[b.end].transform).MultiplyPoint3x4(b.endOffset));

        /// <summary>The mesh's own start / end point in model space (from the mesh as currently built).</summary>
        public static bool MeshPoints(PMModel model, SkinBinding b, out Vector3 start, out Vector3 end)
        {
            start = end = default;
            PMGroup skin = model.Groups[b.skin];
            if (!TryVertex(skin, b.startSub, b.startVertex, out Vector3 s) || !TryVertex(skin, b.endSub, b.endVertex, out Vector3 e))
                return false;
            Matrix4x4 m = ToModel(model, skin.transform);
            start = m.MultiplyPoint3x4(s + b.startVertexOffset);
            end = m.MultiplyPoint3x4(e + b.endVertexOffset);
            return true;
        }

        static readonly List<Vector3> tmp = new();

        static bool TryVertex(PMGroup skin, int sub, int vertex, out Vector3 v)
        {
            v = default;
            if (sub < 0 || sub >= skin.SubShapeInstances.Length || vertex < 0)
                return false;
            Mesh mesh = skin.SubShapeInstances[sub].Mesh;
            if (vertex >= mesh.vertexCount)
                return false;
            mesh.GetVertices(tmp);
            v = tmp[vertex];
            return true;
        }

        /// <summary>
        /// Sets a mesh point (start or end) to the vertex nearest to a model space position, plus the remaining offset.
        /// </summary>
        public static void SetMeshPoint(PMModel model, SkinBinding b, bool start, Vector3 modelPoint)
        {
            PMGroup skin = model.Groups[b.skin];
            Matrix4x4 m = ToModel(model, skin.transform);
            if (Mathf.Abs(m.determinant) < 1e-12f)
                return;
            Vector3 local = m.inverse.MultiplyPoint3x4(modelPoint);

            int bestSub = 0, bestVertex = -1;
            float best = float.MaxValue;
            for (int sub = 0; sub < skin.SubShapeInstances.Length; sub++)
            {
                skin.SubShapeInstances[sub].Mesh.GetVertices(tmp);
                for (int i = 0; i < tmp.Count; i++)
                {
                    float d = (tmp[i] - local).sqrMagnitude;
                    if (d < best) { best = d; bestSub = sub; bestVertex = i; }
                }
            }
            if (bestVertex < 0)
                return;
            TryVertex(skin, bestSub, bestVertex, out Vector3 v);
            if (start) { b.startSub = bestSub; b.startVertex = bestVertex; b.startVertexOffset = local - v; }
            else { b.endSub = bestSub; b.endVertex = bestVertex; b.endVertexOffset = local - v; }
        }

        /// <summary>Default mesh points: the vertices nearest to the two attach points.</summary>
        public static void AutoMeshPoints(PMModel model, SkinBinding b)
        {
            (Vector3 s, Vector3 e) = Targets(model, b);
            SetMeshPoint(model, b, true, s);
            SetMeshPoint(model, b, false, e);
            b.startVertexOffset = b.endVertexOffset = Vector3.zero; // exactly on the vertices
        }

        /// <summary>Moves the bound meshes of the model's current pose onto their attach points.</summary>
        public static void Apply(PMModel model, List<SkinBinding> bindings)
        {
            if (bindings == null || ShowUndeformed)
                return;

            foreach (SkinBinding b in bindings)
            {
                if (!Valid(model, b) || !b.enabled)
                    continue;
                PMGroup skin = model.Groups[b.skin];
                if (!skin.gameObject.activeInHierarchy)
                    continue;
                if (b.startVertex < 0 || b.endVertex < 0)
                {
                    AutoMeshPoints(model, b);
                    ViewerSettings.MarkDirty();
                }

                if (!MeshPoints(model, b, out Vector3 s0, out Vector3 e0))
                    continue;
                TryVertex(skin, b.startSub, b.startVertex, out Vector3 sv);
                TryVertex(skin, b.endSub, b.endVertex, out Vector3 ev);
                LastUndeformed[b] = (sv, ev);
                (Vector3 s1, Vector3 e1) = Targets(model, b);

                Vector3 d0 = e0 - s0, d1 = e1 - s1;
                if (d0.sqrMagnitude < 1e-10f)
                    continue;
                Vector3 axis = d0.normalized;
                float stretch = d1.magnitude / d0.magnitude;
                Quaternion turn = Quaternion.FromToRotation(d0, d1.sqrMagnitude > 1e-10f ? d1 : d0);

                Matrix4x4 toModel = ToModel(model, skin.transform);
                if (Mathf.Abs(toModel.determinant) < 1e-12f)
                    continue;
                Matrix4x4 fromModel = toModel.inverse;

                List<Vector3> verts = new();
                foreach (PMSubShapeInstance instance in skin.SubShapeInstances)
                {
                    instance.Mesh.GetVertices(verts);
                    for (int i = 0; i < verts.Count; i++)
                    {
                        Vector3 p = toModel.MultiplyPoint3x4(verts[i]) - s0;
                        p += (stretch - 1f) * Vector3.Dot(p, axis) * axis; // stretch along the line only
                        verts[i] = fromModel.MultiplyPoint3x4(s1 + turn * p);
                    }
                    instance.Mesh.SetVertices(verts);
                    instance.Mesh.RecalculateBounds();
                }
            }
        }
    }
}
