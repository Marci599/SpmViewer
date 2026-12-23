using System;
using UnityEngine;

namespace PM.Models
{
    public class PMGroupTransform
    {
        public PMGroup Group { get; }

        public uint BaseIndex { get; }
        public ModelTransform Transform;

        public PMGroupTransform(PMGroup group, uint baseIndex)
        {
            BaseIndex = baseIndex;
            Group = group;

            UpdateTransform();
        }

        public void UpdateTransform()
        {
            Transform = new ModelTransform(Group.Model.VirtualModel.GroupTransforms, BaseIndex);
            Apply();
        }

        /// <summary>Maya-style XYZ rotation order (X applied first, then Y, then Z).</summary>
        public static Quaternion EulerXYZ(Vector3 e) =>
            Quaternion.AngleAxis(e.z, Vector3.forward) * Quaternion.AngleAxis(e.y, Vector3.up) * Quaternion.AngleAxis(e.x, Vector3.right);

        /// <summary>Maya XYZ euler angles (degrees) of a rotation: the inverse of <see cref="EulerXYZ"/>.</summary>
        public static Vector3 ToEulerXYZ(Quaternion q)
        {
            Matrix4x4 r = Matrix4x4.Rotate(q);
            float sy = Mathf.Clamp(-r.m20, -1f, 1f);
            float y = Mathf.Asin(sy) * Mathf.Rad2Deg;
            float x, z;
            if (Mathf.Abs(sy) < 0.99999f)
            {
                x = Mathf.Atan2(r.m21, r.m22) * Mathf.Rad2Deg;
                z = Mathf.Atan2(r.m10, r.m00) * Mathf.Rad2Deg;
            }
            else // gimbal lock: put everything into x
            {
                x = Mathf.Atan2(-r.m12, r.m11) * Mathf.Rad2Deg;
                z = 0f;
            }
            return new Vector3(x, y, z);
        }

        public void Apply() => SetUnityTransform(LocalMatrix(Transform, BlockUtility.GetBool(Group.Source.bIsJoint)));

        /// <summary>The group's matrix relative to its parent group.</summary>
        public static Matrix4x4 LocalMatrix(ModelTransform Transform, bool isJoint)
        {
            Matrix4x4 m;

            if (isJoint)
            {
                // Maya joint: T * jointOrient * R * S
                m = Matrix4x4.Translate(Transform.Translation)
                    * Matrix4x4.Rotate(EulerXYZ(Transform.JointPostRotationInDeg))
                    * Matrix4x4.Rotate(EulerXYZ(Transform.RotationIn2Deg * 2f))
                    * Matrix4x4.Scale(Transform.Scale);
            }
            else
            {
                // Maya transform: T * Rt * Rp * R * Rp^-1 * St * Sp * S * Sp^-1
                // (Rt / St = rotate / scale pivot translation, previously ignored)
                Vector3 rp = Transform.TransformRotationPivot;
                Vector3 sp = Transform.TransformScalePivot;
                m = Matrix4x4.Translate(Transform.Translation)
                    * Matrix4x4.Translate(Transform.TransformRotationOffset)
                    * Matrix4x4.Translate(rp)
                    * Matrix4x4.Rotate(EulerXYZ(Transform.RotationIn2Deg * 2f))
                    * Matrix4x4.Translate(-rp)
                    * Matrix4x4.Translate(Transform.TransformScaleOffset)
                    * Matrix4x4.Translate(sp)
                    * Matrix4x4.Scale(Transform.Scale)
                    * Matrix4x4.Translate(-sp);
            }
            return m;
        }

        void SetUnityTransform(Matrix4x4 m)
        {

            Group.transform.localPosition = m.GetColumn(3);
            Vector3 forward = m.GetColumn(2), up = m.GetColumn(1);
            if (forward.sqrMagnitude > 1e-12f && up.sqrMagnitude > 1e-12f) // zero scale (hidden by scaling) has no rotation
                Group.transform.localRotation = Quaternion.LookRotation(forward, up); //m.rotation;
            Vector3 scale = new(m.GetColumn(0).magnitude, m.GetColumn(1).magnitude, m.GetColumn(2).magnitude); //m.lossyScale
            if (m.determinant < 0f)
                scale.x = -scale.x; // mirrored (negative scale) – the rotation above can't carry the sign
            Group.transform.localScale = scale;
        }
    }

    public class ModelTransform
    {
        public const int Size = BlockUtility.Vector3Size * 8;
        public const int SizeInFloats = Size / sizeof(float);

        //naming incorrect ?
        public Vector3 Translation { get => GetVector(0); set => SetVector(0, value); } //v1
        public Vector3 Scale { get => GetVector(1); set => SetVector(1, value); } //v2
        public Vector3 RotationIn2Deg { get => GetVector(2); set => SetVector(2, value); } //v3
        public Vector3 JointPostRotationInDeg { get => GetVector(3); set => SetVector(3, value); } //v4
        public Vector3 TransformRotationPivot { get => GetVector(4); set => SetVector(4, value); } //v5
        public Vector3 TransformScalePivot { get => GetVector(5); set => SetVector(5, value); } //v6
        public Vector3 TransformRotationOffset { get => GetVector(6); set => SetVector(6, value); } //v7
        public Vector3 TransformScaleOffset { get => GetVector(7); set => SetVector(7, value); } //v8
        //1 7 2 8 4 5 3 6

        public float[] floats = new float[SizeInFloats];

        public ModelTransform(System.Func<int, float> value, int startIndex)
        {
            for (int i = 0; i < SizeInFloats; i++)
                floats[i] = value(startIndex + i);
        }

        public ModelTransform(GroupTransform[] source, uint startIndex)
        {
            for (int i = 0; i < SizeInFloats; i++)
                floats[i] = source[startIndex + i].transformValue;
        }

        public Vector3 GetVector(int index)
        {
            int baseInd = index * 3;
            return new Vector3(floats[baseInd], floats[baseInd + 1], floats[baseInd + 2]);
        }

        public void SetVector(int index, Vector3 val)
        {
            int baseInd = index * 3;
            floats[baseInd] = val.x;
            floats[baseInd + 1] = val.y;
            floats[baseInd + 2] = val.z;
        }
    }
}