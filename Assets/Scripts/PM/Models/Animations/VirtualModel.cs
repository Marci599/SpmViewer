using UnityEngine;

namespace PM.Models.Animations
{
    public struct VirtualModel
    {
        public Vector3[] VertexPositions;
        public Vector3[] VertexNormals;
        public GroupTransform[] GroupTransforms;
        public VisibilityGroup[] VisibilityGroups;
        public TexCoordTransform[] TexCoordTransforms;
        
        public VirtualModel(Model model)
        {
            VertexPositions = (Vector3[])model.VertexPositions.Clone();
            VertexNormals = (Vector3[])model.VertexNormals.Clone();
            GroupTransforms = (GroupTransform[])model.GroupTransforms.Clone();
            VisibilityGroups = (VisibilityGroup[])model.VisibilityGroups.Clone();
            TexCoordTransforms = (TexCoordTransform[])model.TexCoordTransforms.Clone();
        }

        public VirtualModel(VirtualModel model)
        {
            VertexPositions = (Vector3[])model.VertexPositions.Clone();
            VertexNormals = (Vector3[])model.VertexNormals.Clone();
            GroupTransforms = (GroupTransform[])model.GroupTransforms.Clone();
            VisibilityGroups = (VisibilityGroup[])model.VisibilityGroups.Clone();
            TexCoordTransforms = (TexCoordTransform[])model.TexCoordTransforms.Clone();
        }
    }

    public class Vector3Curve
    {
        public AnimationCurve x, y, z;

        public Vector3Curve()
        {
            x = new AnimationCurve();
            y = new AnimationCurve();
            z = new AnimationCurve();
        }

        public void AddKey(float time, Vector3 value)
        {
            x.AddKey(time, value.x);
            y.AddKey(time, value.y);
            z.AddKey(time, value.z);
        }

        public void AddKey(Keyframe xkey, Keyframe ykey, Keyframe zkey)
        {
            x.AddKey(xkey);
            y.AddKey(ykey);
            z.AddKey(zkey);
        }

        public Vector3 Evaluate(float time)
        {
            return new Vector3(x.Evaluate(time), y.Evaluate(time), z.Evaluate(time));
        }
    }

    public class Vector4Curve
    {
        public AnimationCurve x, y, z, w;

        public Vector4Curve()
        {
            x = new AnimationCurve();
            y = new AnimationCurve();
            z = new AnimationCurve();
            w = new AnimationCurve();
        }

        public void AddKey(float time, Vector4 value)
        {
            x.AddKey(time, value.x);
            y.AddKey(time, value.y);
            z.AddKey(time, value.z);
            w.AddKey(time, value.w);
        }

        public Vector4 Evaluate(float time)
        {
            return new Vector4(x.Evaluate(time), y.Evaluate(time), z.Evaluate(time), w.Evaluate(time));
        }
    }

    public struct ModelAnimCurves
    {
        public Vector3Curve[] VertexPositions;
        public Vector3Curve[] VertexNormals;
        public AnimationCurve[] GroupTransforms;
        public float[] KeyTimes;
        public VisibilityGroup[][] VisibilityStates; // per keyframe; visibility holds until the next keyframe
        public Vector3Curve[] TexCoordTransforms;

        public ModelAnimCurves(PMAKeyframe[] keyframes, DeltaCurve baked)
        {
            VirtualModel[] modelFrames = baked.Frames;
            VirtualModel main = modelFrames[0];

            VertexPositions = CreateCurve<Vector3Curve>(keyframes, modelFrames, main.VertexPositions.Length,
                (c, i, t, m) => c.AddKey(t, m.VertexPositions[i]));

            VertexNormals = CreateCurve<Vector3Curve>(keyframes, modelFrames, main.VertexNormals.Length,
                (c, i, t, m) => c.AddKey(t, m.VertexNormals[i]));

            // Hermite interpolation with the tangents stored in the file (edited keys get smooth tangents)
            GroupTransforms = new AnimationCurve[main.GroupTransforms.Length];
            for (int i = 0; i < GroupTransforms.Length; i++)
            {
                AnimationCurve curve = new();
                for (int j = 0; j < keyframes.Length; j++)
                {
                    int key = curve.AddKey(new Keyframe(keyframes[j].Time, modelFrames[j].GroupTransforms[i].transformValue,
                        baked.TransformInTangents[j][i], baked.TransformOutTangents[j][i]));
                    if (key >= 0 && baked.TransformOverridden[j][i])
                        curve.SmoothTangents(key, 0f);
                }
                for (int j = 0; j < keyframes.Length; j++) // neighbours of edited keys
                    if (baked.TransformOverridden[j][i])
                    {
                        if (j > 0 && j - 1 < curve.length) curve.SmoothTangents(j - 1, 0f);
                        if (j + 1 < curve.length) curve.SmoothTangents(j + 1, 0f);
                    }
                GroupTransforms[i] = curve;
            }

            KeyTimes = new float[keyframes.Length];
            VisibilityStates = new VisibilityGroup[keyframes.Length][];
            for (int j = 0; j < keyframes.Length; j++)
            {
                KeyTimes[j] = keyframes[j].Time;
                VisibilityStates[j] = modelFrames[j].VisibilityGroups;
            }

            TexCoordTransforms = CreateCurve<Vector3Curve>(keyframes, modelFrames, main.TexCoordTransforms.Length,
                (c, i, t, m) =>
                {
                    var tex = m.TexCoordTransforms[i];
                    c.AddKey(new Keyframe(t, tex.translationX), new Keyframe(t, tex.translationY),
                        new Keyframe(t, tex.textureFrameOffset, float.NegativeInfinity, float.NegativeInfinity));
                });
        }

        static TCurve[] CreateCurve<TCurve>(PMAKeyframe[] keyframes, VirtualModel[] modelFrames, 
            int curveCount, System.Action<TCurve, int, float, VirtualModel> addKey) where TCurve : new()
        {
            TCurve[] curves = new TCurve[curveCount];
            for (int i = 0; i < curveCount; i++)
            {
                TCurve curve = new();
                for (int j = 0; j < keyframes.Length; j++)
                    addKey(curve, i, keyframes[j].Time, modelFrames[j]);
                curves[i] = curve;
            }
            return curves;
        }

        public void Evaluate(PMModel model, float time)
        {
            for (int i = 0; i < VertexPositions.Length; i++)
                model.VirtualModel.VertexPositions[i] = VertexPositions[i].Evaluate(time);
            for (int i = 0; i < VertexNormals.Length; i++)
                model.VirtualModel.VertexNormals[i] = VertexNormals[i].Evaluate(time);

            for (int i = 0; i < GroupTransforms.Length; i++)
                model.VirtualModel.GroupTransforms[i] = new GroupTransform(GroupTransforms[i].Evaluate(time));
            // step: state of the last keyframe at or before 'time'
            int key = 0;
            for (int j = 1; j < KeyTimes.Length && KeyTimes[j] <= time + 0.0001f; j++)
                key = j;
            VisibilityGroup[] visibility = VisibilityStates[key];
            for (int i = 0; i < visibility.Length && i < model.VirtualModel.VisibilityGroups.Length; i++)
                model.VirtualModel.VisibilityGroups[i] = visibility[i];
            for (int i = 0; i < TexCoordTransforms.Length; i++)
            {
                Vector3 eval = TexCoordTransforms[i].Evaluate(time);
                model.VirtualModel.TexCoordTransforms[i] = new TexCoordTransform(model.VirtualModel.TexCoordTransforms[i],
                    eval.x, eval.y, (byte)Mathf.RoundToInt(eval.z));
            }
            model.UpdateVisual();
        }
    }
}