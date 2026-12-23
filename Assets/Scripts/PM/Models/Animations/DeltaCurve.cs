using System.Collections.Generic;
using UnityEngine;

namespace PM.Models.Animations
{
    public class DeltaCurve
    {
        public PMAnimation Animation { get; }
        public PMAData AnimData => Animation.Data;
        public PMAKeyframe[] Keyframes => AnimData.Keyframes;

        public VirtualModel[] Frames;

        // [keyframe][group transform value index]; slopes in value units per time unit
        public float[][] TransformInTangents;
        public float[][] TransformOutTangents;
        public bool[][] TransformOverridden;

        VirtualModel VirtualModel;
        AccumDelta[] VirtualDeltas;

        /// <summary>Bake the animation as decoded, without the user's keyframe edits.</summary>
        public bool IgnoreOverrides;

        public DeltaCurve(PMAnimation anim, bool ignoreOverrides = false)
        {
            Animation = anim;
            IgnoreOverrides = ignoreOverrides;
        }

        public void Bake()
        {
            VirtualModel = new VirtualModel(Animation.Model.Model);
            VirtualDeltas = new AccumDelta[] //Types of delta
            {
                new AccumDelta(k => k.VertexPositionDeltas),
                new AccumDelta(k => k.VertexNormalDeltas),
                new AccumDelta(k => k.TransformDeltas),
                new AccumDelta(k => k.VisibilityDeltas),
                new AccumDelta(k => k.TexCoordDeltas)
            };

            Frames = new VirtualModel[Keyframes.Length];

            for (int i = 0; i < Keyframes.Length; i++)
            {
                PMAKeyframe keyframe = Keyframes[i];
                for (int j = 0; j < VirtualDeltas.Length; j++)
                    ApplyDeltas(j, VirtualDeltas[j].TypeFunc(keyframe));
                Frames[i] = new VirtualModel(VirtualModel);
            }

            BakeTangents();
            if (!IgnoreOverrides)
                ApplyOverrides(Animation.Overrides);
        }

        /// <summary>
        /// Each group transform delta of keyframe k stores two tangents in degrees:
        /// the first is the out-tangent of keyframe k-1, the second the in-tangent of keyframe k.
        /// Values without a delta stay constant over that segment (flat tangents).
        /// </summary>
        void BakeTangents()
        {
            int n = Keyframes.Length;
            int count = n > 0 ? Frames[0].GroupTransforms.Length : 0;

            TransformInTangents = new float[n][];
            TransformOutTangents = new float[n][];
            TransformOverridden = new bool[n][];
            for (int k = 0; k < n; k++)
            {
                TransformInTangents[k] = new float[count];
                TransformOutTangents[k] = new float[count];
                TransformOverridden[k] = new bool[count];
            }

            for (int k = 1; k < n; k++)
            {
                int index = 0;
                foreach (PMATransformDelta delta in Keyframes[k].TransformDeltas)
                {
                    index += delta.IndexDelta;
                    if (index >= count)
                        continue;
                    TransformOutTangents[k - 1][index] = DegToSlope(delta.Source.tangentInDeg);
                    TransformInTangents[k][index] = DegToSlope(delta.Source.tangentOutDeg);
                }
            }
        }

        // A vertical tangent (|angle| >= 90) marks a stepped key, e.g. the eye blink scale jumps.
        // An infinite tangent makes Unity hold the previous key's value over that segment.
        static float DegToSlope(sbyte degrees) => degrees >= 90 || degrees <= -90
            ? float.PositiveInfinity
            : Mathf.Tan(degrees * Mathf.Deg2Rad);

        /// <summary>Applies the user's keyframe edits (absolute values) on top of the decoded keyframes.</summary>
        void ApplyOverrides(List<KeyframeOverride> overrides)
        {
            if (overrides == null)
                return;

            Group[] groups = Animation.Model.Model.Groups;
            foreach (KeyframeOverride o in overrides)
            {
                if (o.keyframe < 0 || o.keyframe >= Frames.Length || o.group < 0 || o.group >= groups.Length)
                    continue;

                Group g = groups[o.group];
                VirtualModel frame = Frames[o.keyframe];
                int tb = (int)g.transformBaseIndex;

                if (o.hasPosition)
                    SetVector(frame, o.keyframe, tb, o.position);
                if (o.hasScale)
                    SetVector(frame, o.keyframe, tb + 3, o.scale);
                if (o.hasRotation) // stored in the file as half degrees
                    SetVector(frame, o.keyframe, tb + 6, o.rotation * 0.5f);
                if (o.hasVisible && g.visibilityGroupId < frame.VisibilityGroups.Length)
                    frame.VisibilityGroups[g.visibilityGroupId] = new VisibilityGroup((byte)(o.visible ? 1 : 0));
            }
        }

        void SetVector(VirtualModel frame, int keyframe, int baseIndex, Vector3 value)
        {
            for (int i = 0; i < 3; i++)
            {
                int index = baseIndex + i;
                if (index >= frame.GroupTransforms.Length)
                    return;
                frame.GroupTransforms[index] = new GroupTransform(value[i]);
                TransformOverridden[keyframe][index] = true;
            }
        }

        void ApplyDeltas(int typeIndex, IPMADelta[] deltas)
        {
            VirtualDeltas[typeIndex].TotalIndex = 0;
            for (int i = 0; i < deltas.Length; i++)
                VirtualDeltas[typeIndex].ApplyDelta(ref VirtualModel, deltas[i]);
        }
    }

    public struct AccumDelta
    {
        public System.Func<PMAKeyframe, IPMADelta[]> TypeFunc;
        public int TotalIndex;

        public AccumDelta(System.Func<PMAKeyframe, IPMADelta[]> type)
        {
            TotalIndex = 0;
            TypeFunc = type;
        }

        public void ApplyDelta(ref VirtualModel model, IPMADelta delta)
        {
            TotalIndex += delta.IndexDelta;
            delta.ApplyDelta(ref this, ref model);
        }
    }
}