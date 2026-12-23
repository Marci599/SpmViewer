using System.Collections.Generic;
using UnityEngine;

namespace PM.Models.Animations
{
    public class PMAnimator : MonoBehaviour
    {
        /// <summary>At this frame rate one output frame equals one time unit of the original animation.</summary>
        public const float BaseFrameRate = 60f;

        public PMAnimation Animation { get; private set; }
        public ModelAnimCurves Curves;

        /// <summary>Mirrored at the start, turns around at the end of the animation (paper flip).</summary>
        public bool EndWithRotate = false;

        /// <summary>Spins continuously while the animation plays; one full 360 degree turn is used / exported.</summary>
        public bool ConstantSpin = false;

        /// <summary>Spin around the viewing axis (like a wheel, the image stays fully visible) instead of the vertical axis.</summary>
        public bool SpinFacingCamera = false;

        /// <summary>Height (model units) of the point the camera-facing spin turns around; 0 = the model's origin.</summary>
        public float SpinPivotY = 0f;

        /// <summary>Spin the other way round.</summary>
        public bool SpinReverse = false;

        public bool IsPlaying { get; private set; }

        /// <summary>Skinned meshes kept attached to two parts when keyframes are edited (owned by the viewer settings).</summary>
        public List<SkinBinding> SkinBindings;

        /// <summary>Per-keyframe texture replacements of this animation (owned by the viewer settings).</summary>
        public List<TextureOverride> TextureOverrides;

        /// <summary>Animation time ranges [x, y) left out of preview / export (owned by the viewer settings).</summary>
        public List<Vector2> DisabledRanges;

        const float Eps = 0.0001f;

        /// <summary>Output frame currently shown by playback.</summary>
        public int CurrentFrame { get; private set; }
        float StartTime;

        public float Duration;

        /// <summary>Animation time units advanced per second. 60 = original speed; 30 = half speed (twice as many frames).</summary>
        public float FrameRate = BaseFrameRate;

        [SerializeField]
        public float turn180DegInFrames = 18f;

        /// <summary>Animation time the end turn finishes on; negative = the last enabled frame.</summary>
        public float TurnEndTime = -1f;

        /// <summary>Animation time between two output frames.</summary>
        public float FrameStep => Mathf.Max(0.0001f, FrameRate / BaseFrameRate);

        /// <summary>
        /// Output frames of an animation. With "end with a rotate" the turn ends on the last enabled frame; if the
        /// animation is too short for the whole turn, extra frames (holding the first pose) are added before it.
        /// Output frame i shows animation time (i - Prefix) * Step.
        /// </summary>
        public struct Timeline
        {
            public int Prefix;     // extra frames before time 0
            public int Count;      // all output frames, prefix included
            public float Step;     // animation time per output frame
            public float TurnEnd;  // time of the last enabled frame (the end turn is anchored to it)

            public float FrameToTime(int frame) => (frame - Prefix) * Step;
        }

        public static Timeline GetTimeline(float duration, bool loop, float frameRate, List<Vector2> disabledRanges,
            bool rotate, float turnFrames, float turnEndTime = -1f, bool spin = false)
        {
            float step = Mathf.Max(Eps, frameRate / BaseFrameRate);
            Timeline t = new() { Step = step, TurnEnd = Mathf.Max(0f, duration) };
            if (spin || duration <= 0f)
            {
                // spinning: 180 degrees take 'turnFrames' time units -> one full turn takes 2 * turnFrames
                t.Count = spin || rotate ? Mathf.Max(1, Mathf.RoundToInt(2f * Mathf.Max(1f, turnFrames) / step)) : 1;
                return t;
            }

            float frames = duration / step;
            t.Count = loop ? Mathf.Max(1, Mathf.CeilToInt(frames - 0.001f)) : Mathf.FloorToInt(frames + 0.001f) + 1;
            if (!rotate)
                return t;

            if (turnEndTime >= 0f)
                t.TurnEnd = Mathf.Min(turnEndTime, (t.Count - 1) * step); // chosen by the user
            else
            {
                // anchor the turn to the last frame that is actually used
                HashSet<int> disabled = GetDisabledFrames(step, disabledRanges, t.Count, 0);
                int last = -1;
                for (int i = t.Count - 1; i >= 0; i--)
                    if (!disabled.Contains(i)) { last = i; break; }
                t.TurnEnd = last >= 0 ? last * step : 0f;
            }

            float start = t.TurnEnd - turnFrames + 1f; // the turn starts this many units before the end
            if (start < -Eps)
                t.Prefix = Mathf.CeilToInt(-start / step - 0.001f);
            t.Count += t.Prefix;
            return t;
        }

        /// <summary>Output frame the end turn finishes on.</summary>
        public int TurnEndFrame
        {
            get { Timeline t = CurrentTimeline; return Mathf.RoundToInt(t.TurnEnd / t.Step) + t.Prefix; }
        }

        public Timeline CurrentTimeline => Animation == null
            ? new Timeline { Count = 1, Step = FrameStep }
            : GetTimeline(Duration, Animation.Loop, FrameRate, DisabledRanges, EndWithRotate, turn180DegInFrames, TurnEndTime, ConstantSpin);

        public int FrameCount => CurrentTimeline.Count;

        /// <summary>Extra frames added before the animation so the end turn fits.</summary>
        public int PrefixFrames => CurrentTimeline.Prefix;

        /// <summary>A single-frame animation with "end with a rotate" spins continuously (a full turn is exported).</summary>
        public bool IsSpinning => Animation != null && (ConstantSpin || (Duration <= 0f && EndWithRotate));

        /// <summary>
        /// Number of output frames: looping animations exclude the end time (it equals frame 0),
        /// others include it. A spinning single-frame animation has one full 360 degree turn.
        /// </summary>
        public float FrameToTime(int frame) => CurrentTimeline.FrameToTime(frame);

        /// <summary>
        /// Pose shown at a timeline time: frames added before the animation (negative time) take their pose from
        /// the end of the animation, so they lead into frame 0 like the animation repeating.
        /// </summary>
        public static float PoseTime(float time, float duration, bool spin = false, bool loop = false)
        {
            if (duration <= 0f)
                return time;
            if (spin) // the full turn can be longer than the animation: loop it, or hold the last pose
                return loop ? Mathf.Repeat(time, duration) : Mathf.Min(time, duration);
            return time < 0f ? Mathf.Repeat(time, duration) : time;
        }

        /// <summary>Output frames that are not disabled, in order.</summary>
        public List<int> GetEnabledFrames() => GetEnabledFrames(CurrentTimeline, DisabledRanges);

        public static List<int> GetEnabledFrames(Timeline t, List<Vector2> disabledRanges)
        {
            HashSet<int> disabled = GetDisabledFrames(t.Step, disabledRanges, t.Count, t.Prefix);
            List<int> frames = new(t.Count);
            for (int i = 0; i < t.Count; i++)
                if (!disabled.Contains(i))
                    frames.Add(i);
            return frames;
        }

        public HashSet<int> GetDisabledFrames()
        {
            Timeline t = CurrentTimeline;
            return GetDisabledFrames(t.Step, DisabledRanges, t.Count, t.Prefix);
        }

        /// <summary>
        /// Output frames (index = time / step + prefix) whose time lies inside a disabled range. A range too narrow
        /// to contain any frame at this frame rate (e.g. after lowering it) disables the frame nearest to it.
        /// </summary>
        public static HashSet<int> GetDisabledFrames(float step, List<Vector2> ranges, int count, int prefix)
        {
            HashSet<int> disabled = new();
            if (ranges == null)
                return disabled;

            step = Mathf.Max(Eps, step);
            foreach (Vector2 r in ranges)
            {
                if (r.y - r.x < Eps)
                    continue;
                int first = Mathf.CeilToInt((r.x - Eps) / step);
                int last = Mathf.CeilToInt((r.y - Eps) / step) - 1;
                if (first <= last)
                {
                    for (int i = Mathf.Max(-prefix, first); i <= Mathf.Min(count - 1 - prefix, last); i++)
                        disabled.Add(i + prefix);
                }
                else
                {
                    int nearest = Mathf.RoundToInt((r.x + r.y) * 0.5f / step) + prefix;
                    if (nearest >= 0 && nearest < count)
                        disabled.Add(nearest);
                }
            }
            return disabled;
        }

        static bool ContainsFrame(Vector2 r, float step) =>
            Mathf.CeilToInt((r.x - Eps) / step) <= Mathf.CeilToInt((r.y - Eps) / step) - 1;

        /// <summary>Enables / disables the frame at time frame * step by editing the time ranges (frame may be negative).</summary>
        public static void SetFrameDisabled(List<Vector2> ranges, int frame, float step, bool disabled)
        {
            float a = (frame - 0.5f) * step, b = (frame + 0.5f) * step;

            // cut the frame's slice out of every range
            List<Vector2> result = new();
            foreach (Vector2 r in ranges)
            {
                if (r.y <= a + Eps || r.x >= b - Eps)
                {
                    result.Add(r);
                    continue;
                }
                // leftovers of a cut range that no longer contain a frame at this rate are dropped
                Vector2 left = new(r.x, a), right = new(b, r.y);
                if (left.y - left.x > Eps && ContainsFrame(left, step)) result.Add(left);
                if (right.y - right.x > Eps && ContainsFrame(right, step)) result.Add(right);
            }

            if (disabled)
                result.Add(new Vector2(a, b));

            // merge overlapping / touching ranges
            result.Sort((p, q) => p.x.CompareTo(q.x));
            ranges.Clear();
            foreach (Vector2 r in result)
            {
                if (ranges.Count > 0 && r.x <= ranges[ranges.Count - 1].y + Eps)
                {
                    Vector2 last = ranges[ranges.Count - 1];
                    ranges[ranges.Count - 1] = new Vector2(last.x, Mathf.Max(last.y, r.y));
                }
                else
                    ranges.Add(r);
            }
        }

        public void SetAnimation(PMAnimation anim)
        {
            Animation = anim;
            Curves = anim.GetCurves();
            Duration = Animation.GetDuration();
        }

        /// <summary>Re-reads the curves after the animation's keyframes were edited.</summary>
        public void RefreshCurves()
        {
            if (Animation != null)
                Curves = Animation.GetCurves();
        }

        /// <summary>Keyframe shown at a pose time (the last one at or before it).</summary>
        public int KeyframeAt(float poseTime)
        {
            float[] times = Curves.KeyTimes;
            int key = 0;
            for (int j = 1; times != null && j < times.Length && times[j] <= poseTime + Eps; j++)
                key = j;
            return key;
        }

        void ApplyTextureOverrides(float poseTime)
        {
            PMModel model = Animation.Model;
            if (TextureOverrides == null || TextureOverrides.Count == 0)
            {
                model.GroupTextureOverrides = null;
                return;
            }

            int key = KeyframeAt(poseTime);
            Texture2D[] result = null;
            foreach (TextureOverride o in TextureOverrides)
            {
                if (o.keyframe != key || o.group < 0 || o.group >= model.Groups.Length)
                    continue;
                Texture2D tex = TextureOverrideCache.Get(o.path);
                if (tex == null)
                    continue;
                result ??= new Texture2D[model.Groups.Length];
                result[o.group] = tex;
            }
            model.GroupTextureOverrides = result;
        }

        public void ClearAnimation()
        {
            Stop();
            if (Animation != null)
                Animation.Model.GroupTextureOverrides = null;
            Animation = null;
            Duration = 0f;
        }

        public void Play()
        {
            if (Animation == null)
                return;
            if (IsPlaying)
                Stop();

            IsPlaying = true;
            StartTime = Time.time;
            List<int> frames = GetEnabledFrames();
            CurrentFrame = frames.Count > 0 ? frames[0] : 0;
            EvaluateTime(FrameToTime(CurrentFrame));
        }

        public void Stop()
        {
            IsPlaying = false;
        }

        /// <summary>Poses the model at an animation time (pose + end rotation). Used by playback, stepping and export.</summary>
        public void EvaluateTime(float time)
        {
            if (Animation == null)
                return;
            float pose = PoseTime(time, Duration, ConstantSpin, Animation.Loop);
            ApplyTextureOverrides(pose);
            Curves.Evaluate(Animation.Model, pose);
            WorldConstraints.Apply(Animation.Model, Animation, pose);
            SkinAttachment.Apply(Animation.Model, SkinBindings);
            ApplyRotation(Animation.Model.transform, time, Duration, CurrentTimeline.TurnEnd, turn180DegInFrames, EndWithRotate, ConstantSpin,
                SpinFacingCamera, SpinPivotY, SpinReverse);
        }

        /// <summary>The rotation for a time: a continuous spin for single-frame animations, otherwise the end turn.</summary>
        public static void ApplyRotation(Transform target, float time, float duration, float turnEnd, float turnFrames, bool enabled,
            bool spin = false, bool facingCamera = false, float pivotY = 0f, bool reverse = false)
        {
            target.localPosition = Vector3.zero; // only the camera-facing spin moves the model (around its pivot)
            if (spin || (enabled && duration <= 0f))
            {
                float angle = time * 180f / turnFrames * (reverse ? -1f : 1f);
                if (facingCamera)
                    ApplyWheelSpin(target, angle, pivotY);
                else
                    ApplySpin(target, angle);
            }
            else
                ApplyEndRotation(target, time, turnEnd, turnFrames, enabled);
        }

        /// <summary>Spin by <paramref name="angle"/> degrees; the back side (beyond 90 degrees) is mirrored like paper.</summary>
        /// <summary>Spin by <paramref name="angle"/> degrees around the camera's viewing axis (clockwise on screen).</summary>
        public static void ApplyWheelSpin(Transform target, float angle, float pivotY = 0f)
        {
            Camera cam = MainGui.Instance != null ? MainGui.Instance.sceneCamera : null;
            Vector3 axis = cam != null ? cam.transform.forward : Vector3.forward;
            if (target.parent != null)
                axis = target.parent.InverseTransformDirection(axis);
            Quaternion rotation = Quaternion.AngleAxis(angle, axis.normalized);
            target.localRotation = rotation;
            target.localScale = Vector3.one;
            Vector3 pivot = new(0f, pivotY, 0f); // turn around this point instead of the origin
            target.localPosition = pivot - rotation * pivot;
        }

        public static void ApplySpin(Transform target, float angle)
        {
            float y = -angle;
            target.localRotation = Quaternion.Euler(0f, y, 0f);
            float a = Mathf.DeltaAngle(0f, y);
            target.localScale = (a <= -90f || a > 90f) ? new Vector3(1f, 1f, -1f) : Vector3.one;
        }

        /// <summary>
        /// The "end with a rotate" turn as a function of time: mirrored until the turn starts
        /// (<paramref name="turnFrames"/> - 1 units before <paramref name="turnEnd"/>, the last used frame), rotates to -90 degrees (edge-on), un-mirrors
        /// and keeps turning the same way from +90 back to 0, like a sheet of paper turning over.
        /// </summary>
        public static void ApplyEndRotation(Transform target, float time, float turnEnd, float turnFrames, bool enabled)
        {
            target.localPosition = Vector3.zero;
            if (!enabled)
            {
                target.localRotation = Quaternion.identity;
                target.localScale = Vector3.one;
                return;
            }

            turnFrames = Mathf.Max(1f, turnFrames);
            float degreesPerUnit = 180f / turnFrames;
            float start = turnEnd - turnFrames + 1f;
            float u = time - start;
            float half = turnFrames * 0.5f;

            float angle;
            bool mirrored;
            if (u <= 0f)
            {
                angle = 0f;
                mirrored = true;
            }
            else if (u < half)
            {
                angle = -u * degreesPerUnit;
                mirrored = true;
            }
            else if (u < turnFrames)
            {
                angle = 90f - (u - half) * degreesPerUnit; // continue the same direction (not back the way it came)
                mirrored = false;
            }
            else
            {
                angle = 0f;
                mirrored = false;
            }

            target.localRotation = Quaternion.Euler(0f, angle, 0f);
            target.localScale = mirrored ? new Vector3(-1f, 1f, 1f) : Vector3.one;
        }

        void Update()
        {
            if (Animation == null)
                return;

            if (Duration <= 0f && !EndWithRotate && !ConstantSpin)
                return; // single frame, nothing to animate

            if (!IsPlaying)
                return;

            // step through the enabled output frames at the base rate (60 per second)
            List<int> enabled = GetEnabledFrames();
            if (enabled.Count == 0)
            {
                Stop();
                return;
            }

            int k = Mathf.FloorToInt((Time.time - StartTime) * BaseFrameRate);
            if (Animation.Loop || IsSpinning) // the spin repeats
                k %= enabled.Count;
            else if (k >= enabled.Count)
            {
                CurrentFrame = enabled[enabled.Count - 1];
                EvaluateTime(FrameToTime(CurrentFrame));
                Stop();
                return;
            }

            CurrentFrame = enabled[k];
            EvaluateTime(FrameToTime(CurrentFrame));
        }
    }
}
