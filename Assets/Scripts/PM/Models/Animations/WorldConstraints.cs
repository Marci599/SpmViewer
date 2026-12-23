using System.Collections.Generic;
using UnityEngine;

namespace PM.Models.Animations
{
    /// <summary>
    /// World space edits are stored as local keyframe values, which are exact at the keyframes. In between, the
    /// parents move too, so the part would wobble. Between two keyframes that both have a world space value, the
    /// part is therefore held on the line between those world values (a constant value stays perfectly still).
    /// </summary>
    public static class WorldConstraints
    {
        public static void Apply(PMModel model, PMAnimation anim, float poseTime)
        {
            List<KeyframeOverride> overrides = anim.Overrides;
            if (overrides == null || overrides.Count == 0)
                return;

            PMAKeyframe[] keys = anim.Data.Keyframes;
            int k0 = 0;
            for (int j = 1; j < keys.Length && keys[j].Time <= poseTime + 0.0001f; j++)
                k0 = j;
            int k1 = k0 + 1;
            if (k1 >= keys.Length)
                return;
            float span = keys[k1].Time - keys[k0].Time;
            float u = span > 0f ? Mathf.Clamp01((poseTime - keys[k0].Time) / span) : 0f;
            if (u <= 0f)
                return; // exactly on a keyframe: the stored local values are exact

            // world edits of both ends of the current segment, per group
            Dictionary<int, (KeyframeOverride a, KeyframeOverride b)> segment = new();
            foreach (KeyframeOverride o in overrides)
            {
                if (!o.hasWorldPosition && !o.hasWorldRotation)
                    continue;
                if (o.keyframe != k0 && o.keyframe != k1)
                    continue;
                segment.TryGetValue(o.group, out var pair);
                if (o.keyframe == k0) pair.a = o; else pair.b = o;
                segment[o.group] = pair;
            }
            if (segment.Count == 0)
                return;

            // parents first, so a constrained child sees its parent's final pose
            List<int> groups = new(segment.Keys);
            groups.Sort((x, y) => Depth(model, x).CompareTo(Depth(model, y)));

            Matrix4x4 root = model.GroupsRoot.worldToLocalMatrix;
            GroupTransform[] values = model.VirtualModel.GroupTransforms;
            foreach (int g in groups)
            {
                (KeyframeOverride a, KeyframeOverride b) = segment[g];
                if (a == null || b == null || g < 0 || g >= model.Groups.Length)
                    continue;
                PMGroup group = model.Groups[g];
                int tb = (int)group.Source.transformBaseIndex;
                Transform t = group.transform;
                Matrix4x4 parent = t.parent ? root * t.parent.localToWorldMatrix : Matrix4x4.identity;
                if (Mathf.Abs(parent.determinant) < 1e-12f)
                    continue;

                if (a.hasWorldRotation && b.hasWorldRotation)
                {
                    Quaternion world = Quaternion.Slerp(PMGroupTransform.EulerXYZ(a.worldRotation), PMGroupTransform.EulerXYZ(b.worldRotation), u);
                    Quaternion local = Quaternion.Inverse(RotationOf(parent)) * world;
                    if (BlockUtility.GetBool(group.Source.bIsJoint)) // local = jointOrient * R
                        local = Quaternion.Inverse(PMGroupTransform.EulerXYZ(Read(values, tb + 9))) * local;
                    Vector3 old = Read(values, tb + 6) * 2f;
                    Vector3 euler = PMGroupTransform.ToEulerXYZ(local);
                    for (int i = 0; i < 3; i++)
                        euler[i] = old[i] + Mathf.DeltaAngle(old[i], euler[i]);
                    Write(values, tb + 6, euler * 0.5f);
                    group.Transform.UpdateTransform();
                }

                if (a.hasWorldPosition && b.hasWorldPosition)
                {
                    Vector3 wanted = Vector3.Lerp(a.worldPosition, b.worldPosition, u);
                    Vector3 current = (root * t.localToWorldMatrix).GetColumn(3);
                    Vector3 delta = parent.inverse.MultiplyVector(wanted - current);
                    Write(values, tb, Read(values, tb) + delta);
                    group.Transform.UpdateTransform();
                }
            }
        }

        static int Depth(PMModel model, int g)
        {
            int depth = 0;
            for (Transform t = model.Groups[g].transform; t != null && t != model.GroupsRoot; t = t.parent)
                depth++;
            return depth;
        }

        static Quaternion RotationOf(Matrix4x4 m)
        {
            Vector3 f = m.GetColumn(2), u = m.GetColumn(1);
            return f.sqrMagnitude > 1e-12f && u.sqrMagnitude > 1e-12f ? Quaternion.LookRotation(f, u) : Quaternion.identity;
        }

        static Vector3 Read(GroupTransform[] v, int i) => new(v[i].transformValue, v[i + 1].transformValue, v[i + 2].transformValue);

        static void Write(GroupTransform[] v, int i, Vector3 value)
        {
            v[i] = new GroupTransform(value.x);
            v[i + 1] = new GroupTransform(value.y);
            v[i + 2] = new GroupTransform(value.z);
        }
    }
}
