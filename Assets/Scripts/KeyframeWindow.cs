using ImGuiNET;
using PM.Models;
using PM.Models.Animations;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UImGui;
using UnityEngine;

/// <summary>
/// Edits the decoded keyframes of the selected animation: visibility, position and scale of each group.
/// Edits are absolute values at a keyframe; frames in between are interpolated. Saved per animation, revertable.
/// </summary>
public class KeyframeWindow : ImWindow
{
	int keyframe;
	int selectedGroup = -1;
	bool meshesOnly = false;
	bool highlight = true;
	readonly List<(int index, int depth)> groupOrder = new();

	// keyframes edits apply to; 'keyframe' is the one shown (last clicked)
	readonly HashSet<int> selKeys = new();
	int lastClicked = -1;
	// world (model) space position editing
	bool worldSpace;
	int editVersion;
	(PMAnimation anim, int keyframe, int group, int version) worldCacheKey;
	Matrix4x4 worldCache;
	static readonly Vector4 ReplacedColor = new(0.4f, 0.8f, 1f, 1f);

	static readonly Vector4 EditedColor = new(1f, 0.7f, 0.3f, 1f);
	static readonly Vector4 HiddenColor = new(0.55f, 0.55f, 0.55f, 1f);
	static readonly Vector4 HiddenModelColor = new(0.9f, 0.4f, 0.4f, 1f);

	PMAnimation Anim => Main.AnimWindow?.SelectedAnimation;
	PMAnimator Animator => Model.Animator;
	Group[] Groups => Model.Model.Groups;

	public KeyframeWindow(MainGui m) : base(m)
	{
		Title = "Keyframes";
		Flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.AlwaysAutoResize;
		DefaultPosition = new Vector2(0.005f, 0.99f); // bottom left
		DefaultPivot = new Vector2(0f, 1f);
		BuildGroupOrder();
	}

	public void OnAnimationChanged()
	{
		keyframe = 0;
		selKeys.Clear();
		selKeys.Add(0);
		lastClicked = 0;
	}

	#region Data

	/// <summary>Hierarchy order (depth first) starting at the root group, like the model is built.</summary>
	void BuildGroupOrder()
	{
		groupOrder.Clear();
		if (Groups.Length == 0)
			return;

		HashSet<int> seen = new();
		Stack<(int, int)> stack = new();
		stack.Push((Groups.Length - 1, 0));
		while (stack.Count > 0)
		{
			(int index, int depth) = stack.Pop();
			if (index < 0 || index >= Groups.Length || !seen.Add(index))
				continue;
			groupOrder.Add((index, depth));

			Group g = Groups[index];
			stack.Push((g.nextGroupId, depth));      // sibling after the subtree
			stack.Push((g.childGroupId, depth + 1)); // children first
		}
	}

	AnimSettings GetSettings(bool create) => Main.AnimWindow?.GetSettings(create);

	List<KeyframeOverride> Overrides => GetSettings(false)?.overrides;

	KeyframeOverride FindOverride(int group, bool create) => FindOverride(keyframe, group, create);

	KeyframeOverride FindOverride(int kf, int group, bool create)
	{
		AnimSettings settings = GetSettings(create);
		if (settings == null)
			return null;

		KeyframeOverride o = settings.overrides.Find(x => x.keyframe == kf && x.group == group);
		if (o == null && create)
		{
			o = new KeyframeOverride { keyframe = kf, group = group };
			settings.overrides.Add(o);
		}
		return o;
	}

	/// <summary>Keyframes an edit applies to: the selection (the shown keyframe if nothing is selected).</summary>
	List<int> TargetKeys(int count)
	{
		List<int> keys = selKeys.Where(k => k >= 0 && k < count).OrderBy(k => k).ToList();
		if (keys.Count == 0)
			keys.Add(keyframe);
		return keys;
	}

	/// <summary>Re-bakes the animation after an edit and shows the edited keyframe.</summary>
	void Changed()
	{
		AnimSettings settings = GetSettings(false);
		settings?.overrides.RemoveAll(o => o.IsEmpty);

		Anim.Overrides = settings?.overrides;
		Anim.InvalidateCurves();
		Animator.RefreshCurves();
		editVersion++;
		ShowKeyframe();
		ViewerSettings.MarkDirty();
	}

	/// <summary>
	/// A group's matrix (and its parent's) in model space (x right, y up, independent of the parent parts) at a
	/// keyframe. Poses the model at that keyframe (without the end rotation).
	/// </summary>
	(Matrix4x4 self, Matrix4x4 parent) ModelSpaceMatricesAt(int kf, int group)
	{
		Animator.Curves.Evaluate(Model, Anim.Data.Keyframes[kf].Time);
		Matrix4x4 root = Model.GroupsRoot.worldToLocalMatrix;
		Transform t = Model.Groups[group].transform;
		Matrix4x4 parent = t.parent ? root * t.parent.localToWorldMatrix : Matrix4x4.identity;
		return (root * t.localToWorldMatrix, parent);
	}

	static Vector3 PositionOf(Matrix4x4 m) => m.GetColumn(3);
	static Vector3 ScaleOf(Matrix4x4 m) => new(m.GetColumn(0).magnitude, m.GetColumn(1).magnitude, m.GetColumn(2).magnitude);
	static Quaternion RotationOf(Matrix4x4 m)
	{
		Vector3 f = m.GetColumn(2), u = m.GetColumn(1);
		return f.sqrMagnitude > 1e-12f && u.sqrMagnitude > 1e-12f ? Quaternion.LookRotation(f, u) : Quaternion.identity;
	}

	/// <summary>Model space matrix at the shown keyframe (cached; computing it poses the model).</summary>
	Matrix4x4 ShownModelSpaceMatrix(int group)
	{
		var key = (Anim, keyframe, group, editVersion);
		if (key != worldCacheKey)
		{
			worldCache = ModelSpaceMatricesAt(keyframe, group).self;
			worldCacheKey = key;
			if (!Animator.IsPlaying)
				Animator.EvaluateTime(Anim.Data.Keyframes[keyframe].Time); // back to the full pose
		}
		return worldCache;
	}

	/// <summary>
	/// Moves the group at every target keyframe so the changed model space axes get the new value.
	/// The local translation is shifted by the model space offset converted into the parent's space at that keyframe.
	/// </summary>
	void SetModelSpacePosition(List<int> targets, int group, int tb, Vector3 before, Vector3 after)
	{
		foreach (int k in targets)
		{
			(Matrix4x4 self, Matrix4x4 parent) = ModelSpaceMatricesAt(k, group);
			Vector3 current = PositionOf(self);
			Vector3 delta = SetChangedAxes(current, before, after) - current;
			if (Mathf.Abs(parent.determinant) < 1e-12f)
				continue; // collapsed parent (scaled to 0): can't be converted
			KeyframeOverride o = FindOverride(k, group, true);
			o.position = ReadVector(Anim.KeyframeStates[k], tb) + parent.inverse.MultiplyVector(delta);
			o.hasPosition = true;
			o.worldPosition = current + delta;
			o.hasWorldPosition = true;
		}
	}

	/// <summary>
	/// Scales the group so its size along the changed model space axes gets the new value (the local scale of the
	/// same axis is multiplied by the ratio; exact when the part isn't rotated against the model).
	/// </summary>
	void SetModelSpaceScale(List<int> targets, int group, int tb, Vector3 before, Vector3 after)
	{
		foreach (int k in targets)
		{
			Vector3 current = ScaleOf(ModelSpaceMatricesAt(k, group).self);
			Vector3 wanted = SetChangedAxes(current, before, after);
			Vector3 local = ReadVector(Anim.KeyframeStates[k], tb + 3);
			for (int i = 0; i < 3; i++)
				if (current[i] > 1e-6f)
					local[i] *= wanted[i] / current[i];
				else if (!Mathf.Approximately(before[i], after[i]))
					local[i] = after[i]; // collapsed: take the value as is
			KeyframeOverride o = FindOverride(k, group, true);
			o.scale = local;
			o.hasScale = true;
		}
	}

	/// <summary>Rotates the group so its model space rotation (XYZ euler) gets the new value on the changed axes.</summary>
	void SetModelSpaceRotation(List<int> targets, int group, int tb, Vector3 before, Vector3 after)
	{
		bool joint = Groups[group].bIsJoint > 0;
		foreach (int k in targets)
		{
			(Matrix4x4 self, Matrix4x4 parent) = ModelSpaceMatricesAt(k, group);
			Vector3 current = PMGroupTransform.ToEulerXYZ(RotationOf(self));
			Vector3 wantedEuler = SetChangedAxes(current, before, after);
			Quaternion world = PMGroupTransform.EulerXYZ(wantedEuler);
			Quaternion local = Quaternion.Inverse(RotationOf(parent)) * world;
			if (joint) // local = jointOrient * R
				local = Quaternion.Inverse(PMGroupTransform.EulerXYZ(ReadVector(Anim.KeyframeStates[k], tb + 9))) * local;

			Vector3 old = ReadVector(Anim.KeyframeStates[k], tb + 6) * 2f;
			Vector3 euler = PMGroupTransform.ToEulerXYZ(local);
			for (int i = 0; i < 3; i++)
				euler[i] = old[i] + Mathf.DeltaAngle(old[i], euler[i]); // stay close to the old angles (no 360 jumps)

			KeyframeOverride o = FindOverride(k, group, true);
			o.rotation = euler;
			o.hasRotation = true;
			o.worldRotation = wantedEuler;
			o.hasWorldRotation = true;
		}
	}

	List<int> HiddenGroups => Main.CurrentItem?.hiddenGroups;

	bool IsHiddenInModel(int group) => HiddenGroups != null && HiddenGroups.Contains(group);

	void SetHiddenInModel(int group, bool hidden)
	{
		List<int> list = HiddenGroups;
		if (list == null)
			return;
		list.Remove(group);
		if (hidden)
			list.Add(group);
		ApplyHidden();
	}

	void ApplyHidden()
	{
		Model.SetHiddenGroups(HiddenGroups);
		ViewerSettings.MarkDirty();
	}

	void ShowKeyframe()
	{
		Animator.Stop();
		Animator.EvaluateTime(Anim.Data.Keyframes[keyframe].Time);
	}

	#endregion

	#region UI

	public override void OnLayout()
	{
		DrawHighlight();
		DrawSkinMarkers();
		base.OnLayout();
	}

	public override void OnContent()
	{
		PMAnimation anim = Anim;
		if (Main.IsRendering)
		{
			ImGui.TextDisabled("Rendering...");
			return;
		}

		DrawHiddenSummary();

		if (anim == null || Animator.Animation != anim)
		{
			ImGui.TextDisabled("No animation selected: only whole-model hiding is available");
			ImGui.Checkbox("Meshes only", ref meshesOnly);
			DrawGroupList(Model.VirtualModel, null, -1);
			DrawWholeModelToggle();
			return;
		}

		PMAKeyframe[] keyframes = anim.Data.Keyframes;
		keyframe = Mathf.Clamp(keyframe, 0, keyframes.Length - 1);
		List<KeyframeOverride> overrides = Overrides;

		// --- keyframe selection (also picks the shown keyframe)
		DrawKeyframeGrid(keyframes.Length, overrides);
		float time = keyframes[keyframe].Time;
		ImGui.TextDisabled($"Showing keyframe {keyframe}: time {time:0.##} = frame {time / Animator.FrameStep:0.##} at {Animator.FrameRate:0.##} fps");

		int editCount = overrides?.Count ?? 0;
		if (editCount > 0)
		{
			ImGui.TextColored(EditedColor, $"{editCount} edit(s) in this animation");
			ImGui.SameLine();
			if (ImGui.SmallButton("Revert animation"))
			{
				overrides.Clear();
				Changed();
				return;
			}
		}

		ImGui.Checkbox("Meshes only", ref meshesOnly);
		ImGui.SameLine();
		ImGui.Checkbox("Highlight", ref highlight);

		// --- group list
		VirtualModel state = anim.KeyframeStates[keyframe];
		DrawGroupList(state, overrides, keyframe);
		List<int> targets = TargetKeys(keyframes.Length);

		// --- selected group
		if (selectedGroup < 0 || selectedGroup >= Groups.Length)
		{
			ImGui.TextDisabled("Select an element to edit it at this keyframe");
			return;
		}

		DrawWholeModelToggle();
		if (IsHiddenInModel(selectedGroup))
			return; // per-keyframe edits wouldn't be visible anyway

		DrawTextureReplacements(targets);

		Group group = Groups[selectedGroup];
		int tb = (int)group.transformBaseIndex;
		int g = selectedGroup;
		List<KeyframeOverride> targetEdits = targets.Select(k => FindOverride(k, g, false)).Where(o => o != null).ToList();

		ImGui.Separator();
		ImGui.Text(group.name);
		ImGui.SameLine();
		ImGui.TextDisabled(group.bIsJoint > 0 ? "(joint)" : group.shapeId >= 0 ? "(mesh)" : "(group)");
		ImGui.SameLine();
		ImGui.TextDisabled(targets.Count == 1 ? $"- keyframe {targets[0]}" : $"- {targets.Count} keyframes (values shown: {keyframe})");

		bool vis = IsVisible(state, group);
		if (ImGui.Checkbox("Visible", ref vis))
		{
			foreach (int k in targets)
			{
				KeyframeOverride o = FindOverride(k, g, true);
				o.hasVisible = true;
				o.visible = vis;
			}
			Changed();
			return;
		}
		if (targetEdits.Any(o => o.hasVisible))
		{
			ImGui.SameLine();
			if (ImGui.SmallButton("Revert##visible")) { targetEdits.ForEach(o => o.hasVisible = false); Changed(); return; }
		}

		if (tb + 5 < state.GroupTransforms.Length)
		{
			bool world = worldSpace && !Animator.IsPlaying;
			Matrix4x4 shown = world ? ShownModelSpaceMatrix(g) : Matrix4x4.identity;

			ImGui.Checkbox("World space", ref worldSpace);
			if (ImGui.IsItemHovered())
				ImGui.SetTooltip("Edit position, scale and rotation in model space (x right, y up, z depth)\n" +
					"instead of relative to the parent part. Stored as normal keyframe edits.");
			if (worldSpace && Animator.IsPlaying)
			{
				ImGui.SameLine();
				ImGui.TextDisabled("(stop playback to edit in world space)");
			}

			Vector3 position = world ? PositionOf(shown) : ReadVector(state, tb);
			Vector3 before = position;
			ImGui.SetNextItemWidth(240f);
			if (ImGui.DragFloat3("Position", ref position, 0.05f))
			{
				// the changed axes get the same absolute value on every selected keyframe
				if (world)
					SetModelSpacePosition(targets, g, tb, before, position);
				else
				{
					foreach (int k in targets)
					{
						KeyframeOverride o = FindOverride(k, g, true);
						o.position = SetChangedAxes(ReadVector(anim.KeyframeStates[k], tb), before, position);
						o.hasPosition = true;
						o.hasWorldPosition = false;
					}
				}
				Changed();
				return;
			}
			if (targetEdits.Any(o => o.hasPosition))
			{
				ImGui.SameLine();
				if (ImGui.SmallButton("Revert##position")) { targetEdits.ForEach(o => o.hasPosition = o.hasWorldPosition = false); Changed(); return; }
			}

			Vector3 scale = world ? ScaleOf(shown) : ReadVector(state, tb + 3);
			before = scale;
			ImGui.SetNextItemWidth(240f);
			if (ImGui.DragFloat3("Scale", ref scale, 0.01f))
			{
				if (world)
					SetModelSpaceScale(targets, g, tb, before, scale);
				else
				{
					foreach (int k in targets)
					{
						KeyframeOverride o = FindOverride(k, g, true);
						o.scale = SetChangedAxes(ReadVector(anim.KeyframeStates[k], tb + 3), before, scale);
						o.hasScale = true;
					}
				}
				Changed();
				return;
			}
			if (targetEdits.Any(o => o.hasScale))
			{
				ImGui.SameLine();
				if (ImGui.SmallButton("Revert##scale")) { targetEdits.ForEach(o => o.hasScale = false); Changed(); return; }
			}

			if (tb + 11 < state.GroupTransforms.Length)
			{
				Vector3 rotation = world ? PMGroupTransform.ToEulerXYZ(RotationOf(shown))
					: ReadVector(state, tb + 6) * 2f; // half degrees -> degrees
				before = rotation;
				ImGui.SetNextItemWidth(240f);
				if (ImGui.DragFloat3("Rotation", ref rotation, 0.5f, 0f, 0f, "%.1f deg"))
				{
					if (world)
						SetModelSpaceRotation(targets, g, tb, before, rotation);
					else
					{
						foreach (int k in targets)
						{
							KeyframeOverride o = FindOverride(k, g, true);
							o.rotation = SetChangedAxes(ReadVector(anim.KeyframeStates[k], tb + 6) * 2f, before, rotation);
							o.hasRotation = true;
							o.hasWorldRotation = false;
						}
					}
					Changed();
					return;
				}
				if (targetEdits.Any(o => o.hasRotation))
				{
					ImGui.SameLine();
					if (ImGui.SmallButton("Revert##rotation")) { targetEdits.ForEach(o => o.hasRotation = o.hasWorldRotation = false); Changed(); return; }
				}
			}
		}

		DrawSkinBinding(g);

		if (overrides != null && overrides.Any(o => targets.Contains(o.keyframe)))
		{
			string what = targets.Count == 1 ? "this keyframe" : $"the {targets.Count} selected keyframes";
			if (ImGui.Button($"Revert {what} (all elements)"))
			{
				overrides.RemoveAll(o => targets.Contains(o.keyframe));
				Changed();
			}
		}
	}

	/// <summary>For a skinned mesh (e.g. an arm): attach its start / end point to points on two parts.</summary>
	void DrawSkinBinding(int group)
	{
		if (Groups[group].shapeId < 0)
			return;
		List<SkinBinding> bindings = GetSettings(false)?.skinBindings;

		SkinBinding b = bindings?.Find(x => x.skin == group);
		ImGui.Separator();
		if (b == null)
		{
			if (ImGui.SmallButton("Attach this mesh to two parts..."))
			{
				// arms get their shoulder / hand by name; other meshes start without parts
				SkinBinding added = SkinAttachment.Detect(Model).Find(x => x.skin == group)
					?? new SkinBinding { skin = group, start = -1, end = -1, enabled = true };
				AnimSettings settings = GetSettings(true);
				settings.skinBindings ??= new();
				settings.skinBindings.Add(added);
				SkinBindingsChanged();
			}
			if (ImGui.IsItemHovered())
				ImGui.SetTooltip("For skinned meshes like the arms: the mesh is turned and stretched so its\nstart and end point sit on points of two parts (e.g. shoulder and hand)");
			return;
		}

		bool enabled = b.enabled;
		if (ImGui.Checkbox("Attach to parts", ref enabled))
		{
			b.enabled = enabled;
			SkinBindingsChanged();
		}
		ImGui.SameLine();
		if (ImGui.SmallButton("Remove##skin"))
		{
			bindings.Remove(b);
			SkinBindingsChanged();
			return;
		}

		// --- where it attaches: a point on each part (offset from the part's origin, in the part's space)
		ImGui.TextDisabled("Attach points (dots in the view)");
		int start = b.start, end = b.end;
		if (GroupCombo("Start part", ref start)) { b.start = start; b.startVertex = -1; SkinBindingsChanged(); }
		Vector3 so = b.startOffset;
		ImGui.SetNextItemWidth(240f);
		if (ImGui.DragFloat3("Start offset", ref so, 0.05f)) { b.startOffset = so; SkinBindingsChanged(); }
		ImGui.SameLine();
		if (ImGui.SmallButton("Reset##so")) { b.startOffset = Vector3.zero; SkinBindingsChanged(); }

		if (GroupCombo("End part", ref end)) { b.end = end; b.endVertex = -1; SkinBindingsChanged(); }
		Vector3 eo = b.endOffset;
		ImGui.SetNextItemWidth(240f);
		if (ImGui.DragFloat3("End offset", ref eo, 0.05f)) { b.endOffset = eo; SkinBindingsChanged(); }
		ImGui.SameLine();
		if (ImGui.SmallButton("Reset##eo")) { b.endOffset = Vector3.zero; SkinBindingsChanged(); }

		// --- the mesh's own two end points; while one is being edited the mesh is shown as animated (not attached)
		ImGui.TextDisabled("End points of the mesh (rings in the view)");
		bool editing = DrawMeshPoint(b, true);
		editing |= DrawMeshPoint(b, false);
		if (editing != SkinAttachment.ShowUndeformed)
		{
			SkinAttachment.ShowUndeformed = editing;
			SkinBindingsChanged();
		}
	}

	// --- on-screen markers of the selected mesh's attachment

	/// <summary>
	/// A mesh point as an input field: its position in the mesh's own space at the shown pose. It follows the
	/// nearest vertex as the mesh animates; editing the position changes the offset from that vertex.
	/// Returns true while the field is being edited.
	/// </summary>
	bool DrawMeshPoint(SkinBinding b, bool start)
	{
		PMGroup skin = Model.Groups[b.skin];
		int sub = start ? b.startSub : b.endSub;
		int vertex = start ? b.startVertex : b.endVertex;
		Vector3 offset = start ? b.startVertexOffset : b.endVertexOffset;

		// vertex as the mesh is animated (before the attachment moved it)
		Vector3 basePos = Vector3.zero;
		if (sub >= 0 && sub < skin.SubShapeInstances.Length && vertex >= 0 && vertex < skin.SubShapeInstances[sub].Mesh.vertexCount)
		{
			List<Vector3> verts = new();
			skin.SubShapeInstances[sub].Mesh.GetVertices(verts);
			basePos = verts[vertex];
			if (!SkinAttachment.ShowUndeformed && b.enabled && SkinAttachment.LastUndeformed.TryGetValue(b, out var raw))
				basePos = start ? raw.start : raw.end;
		}

		Vector3 pos = basePos + offset;
		ImGui.SetNextItemWidth(240f);
		string name = start ? "Mesh start" : "Mesh end";
		if (ImGui.DragFloat3(name, ref pos, 0.05f))
		{
			if (start) b.startVertexOffset = pos - basePos; else b.endVertexOffset = pos - basePos;
			ViewerSettings.MarkDirty();
		}
		bool active = ImGui.IsItemActive();
		ImGui.SameLine();
		if (ImGui.SmallButton($"Reset##{name}"))
			ResetMeshPoint(b, start);
		if (ImGui.IsItemHovered())
			ImGui.SetTooltip("Back to the mesh vertex nearest to the attach point");
		return active;
	}

	/// <summary>Puts a mesh point back on the vertex nearest to its attach point (picked on the mesh as animated).</summary>
	void ResetMeshPoint(SkinBinding b, bool start)
	{
		if (b.start < 0 || b.end < 0)
			return;
		bool was = SkinAttachment.ShowUndeformed;
		SkinAttachment.ShowUndeformed = true;
		ShowKeyframe();
		(Vector3 ts, Vector3 te) = SkinAttachment.Targets(Model, b);
		SkinAttachment.SetMeshPoint(Model, b, start, start ? ts : te);
		if (start) b.startVertexOffset = Vector3.zero; else b.endVertexOffset = Vector3.zero;
		SkinAttachment.ShowUndeformed = was;
		SkinBindingsChanged();
	}

	void DrawSkinMarkers()
	{
		if (Main.IsRendering || Model == null || Anim == null || selectedGroup < 0 || selectedGroup >= Groups.Length)
			return;
		SkinBinding b = GetSettings(false)?.skinBindings?.Find(x => x.skin == selectedGroup);
		if (b == null || b.start < 0 || b.end < 0 || b.start >= Groups.Length || b.end >= Groups.Length)
			return;

		Camera cam = Main.sceneCamera;
		float h = cam.pixelHeight;
		Matrix4x4 rootToWorld = Model.GroupsRoot.localToWorldMatrix;
		Vector3 ToScreen(Vector3 modelPoint)
		{
			Vector3 sp = cam.WorldToScreenPoint(rootToWorld.MultiplyPoint3x4(modelPoint));
			return new Vector3(sp.x, h - sp.y, sp.z);
		}

		(Vector3 ts, Vector3 te) = SkinAttachment.Targets(Model, b);
		bool hasMesh = SkinAttachment.MeshPoints(Model, b, out Vector3 ms, out Vector3 me);
		Vector3[] points = { ToScreen(ts), ToScreen(te), hasMesh ? ToScreen(ms) : Vector3.zero, hasMesh ? ToScreen(me) : Vector3.zero };
		bool showMesh = hasMesh;

		ImDrawListPtr dl = ImGui.GetBackgroundDrawList();
		uint startCol = ImGui.GetColorU32(new Vector4(0.3f, 1f, 0.4f, 1f));
		uint endCol = ImGui.GetColorU32(new Vector4(1f, 0.45f, 0.3f, 1f));
		dl.AddLine(points[0], points[1], ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.5f)), 1f);
		dl.AddCircleFilled(points[0], 5f, startCol);
		dl.AddCircleFilled(points[1], 5f, endCol);
		if (showMesh)
		{
			dl.AddLine(points[2], points[3], ImGui.GetColorU32(new Vector4(1f, 1f, 0.3f, 0.6f)), 1f);
			dl.AddCircle(points[2], 7f, startCol, 12, 2f);
			dl.AddCircle(points[3], 7f, endCol, 12, 2f);
		}

	}

	bool GroupCombo(string label, ref int group)
	{
		string preview = group >= 0 && group < Groups.Length ? Groups[group].name : "(none)";
		bool changed = false;
		ImGui.SetNextItemWidth(200f);
		if (ImGui.BeginCombo(label, preview))
		{
			foreach ((int index, int depth) in groupOrder)
			{
				string text = new string(' ', depth * 2) + Groups[index].name + "##combo" + index;
				if (ImGui.Selectable(text, index == group))
				{
					group = index;
					changed = true;
				}
			}
			ImGui.EndCombo();
		}
		return changed;
	}

	void SkinBindingsChanged()
	{
		ViewerSettings.MarkDirty();
		Animator.SkinBindings = GetSettings(false)?.skinBindings;
		if (!Animator.IsPlaying && Anim != null)
			ShowKeyframe();
	}

	static Vector3 SetChangedAxes(Vector3 value, Vector3 before, Vector3 after)
	{
		for (int i = 0; i < 3; i++)
			if (!Mathf.Approximately(before[i], after[i]))
				value[i] = after[i];
		return value;
	}

	/// <summary>
	/// Keyframe grid: click selects one keyframe and shows it, ctrl-click adds / removes, shift-click selects a range.
	/// Edits (visibility, position, scale, texture) apply to every selected keyframe.
	/// </summary>
	void DrawKeyframeGrid(int count, List<KeyframeOverride> overrides)
	{
		if (selKeys.Count == 0 && lastClicked == -1)
		{
			selKeys.Add(keyframe);
			lastClicked = keyframe;
		}

		HashSet<int> edited = new(), replaced = new();
		if (selectedGroup >= 0)
		{
			if (overrides != null)
				foreach (KeyframeOverride o in overrides)
					if (o.group == selectedGroup) edited.Add(o.keyframe);
			List<TextureOverride> tex = GetSettings(false)?.textureOverrides;
			if (tex != null)
				foreach (TextureOverride o in tex)
					if (o.group == selectedGroup) replaced.Add(o.keyframe);
		}

		ImGui.Text($"Keyframes ({count})");
		ImGui.SameLine();
		ImGui.TextDisabled("click: show, ctrl: add/remove, shift: range");
		const int perRow = 16;
		int clicked = -1;
		for (int k = 0; k < count; k++)
		{
			if (k % perRow != 0)
				ImGui.SameLine();
			bool colored = replaced.Contains(k) || edited.Contains(k) || k == keyframe;
			if (colored)
				ImGui.PushStyleColor(ImGuiCol.Text, k == keyframe ? new Vector4(1f, 1f, 1f, 1f)
					: replaced.Contains(k) ? ReplacedColor : EditedColor);
			string label = k == keyframe ? $"[{k}]##kf{k}" : $"{k}##kf{k}";
			if (ImGui.Selectable(label, selKeys.Contains(k), ImGuiSelectableFlags.None, new Vector2(26f, 0f)))
				clicked = k;
			if (colored)
				ImGui.PopStyleColor();
		}

		if (clicked >= 0)
		{
			ImGuiIOPtr io = ImGui.GetIO();
			if (io.KeyShift && lastClicked >= 0 && lastClicked < count)
			{
				if (!io.KeyCtrl)
					selKeys.Clear();
				for (int i = Mathf.Min(lastClicked, clicked); i <= Mathf.Max(lastClicked, clicked); i++)
					selKeys.Add(i);
			}
			else if (io.KeyCtrl)
			{
				if (!selKeys.Remove(clicked))
					selKeys.Add(clicked);
			}
			else
			{
				selKeys.Clear();
				selKeys.Add(clicked);
			}
			lastClicked = clicked;
			keyframe = clicked;
			ShowKeyframe();
		}

		if (ImGui.ArrowButton("kf_prev", ImGuiDir.Left) && keyframe > 0) SelectSingle(keyframe - 1);
		ImGui.SameLine();
		if (ImGui.ArrowButton("kf_next", ImGuiDir.Right) && keyframe < count - 1) SelectSingle(keyframe + 1);
		ImGui.SameLine();
		if (ImGui.SmallButton("All")) { selKeys.Clear(); for (int k = 0; k < count; k++) selKeys.Add(k); }
		ImGui.SameLine();
		if (ImGui.SmallButton("Only shown")) SelectSingle(keyframe);
		if (edited.Count > 0)
		{
			ImGui.SameLine();
			if (ImGui.SmallButton("Edited")) { selKeys.Clear(); selKeys.UnionWith(edited); }
		}
		if (replaced.Count > 0)
		{
			ImGui.SameLine();
			if (ImGui.SmallButton("Texture replaced")) { selKeys.Clear(); selKeys.UnionWith(replaced); }
		}
		ImGui.SameLine();
		if (ImGui.SmallButton("Show")) ShowKeyframe();
		ImGui.SameLine();
		ImGui.TextDisabled($"{TargetKeys(count).Count} selected");
	}

	void SelectSingle(int k)
	{
		selKeys.Clear();
		selKeys.Add(k);
		lastClicked = k;
		keyframe = k;
		ShowKeyframe();
	}

	/// <summary>Replace the selected part's texture with any PNG at one or more keyframes (held until the next keyframe).</summary>
	void DrawTextureReplacements(List<int> targets)
	{
		AnimSettings existing = GetSettings(false);
		List<TextureOverride> list = existing?.textureOverrides;
		int total = list?.Count ?? 0;
		string header = total > 0 ? $"Texture replacements ({total})###texrep" : "Texture replacements###texrep";
		if (!ImGui.CollapsingHeader(header))
			return;

		PMGroup part = selectedGroup >= 0 && selectedGroup < Model.Groups.Length ? Model.Groups[selectedGroup] : null;
		if (part == null || part.SubShapeInstances == null || !part.SubShapeInstances.Any(i => i.Sampler))
		{
			ImGui.TextDisabled("Select a textured mesh part to replace its texture");
			return;
		}

		// current texture of the part
		UnityEngine.Texture current = part.SubShapeInstances.First(i => i.Sampler).MeshRenderer.sharedMaterial.mainTexture;
		if (current != null)
		{
			float s = 64f / Mathf.Max(current.width, current.height);
			ImGui.Image(UImGuiUtility.GetTextureId(current), new Vector2(current.width * s, current.height * s));
			ImGui.SameLine();
		}
		ImGui.TextDisabled($"Part '{Groups[selectedGroup].name}' at keyframe {keyframe}");

		HashSet<int> replacedKeys = new();
		if (list != null)
			foreach (TextureOverride o in list)
				if (o.group == selectedGroup)
					replacedKeys.Add(o.keyframe);

		// --- actions
		int selected = targets.Count;
		if (ImGui.Button($"Replace on {selected} keyframe(s)..."))
		{
			using Ookii.Dialogs.VistaOpenFileDialog dialog = new();
			dialog.Filter = "PNG image (*.png)|*.png";
			if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
			{
				List<TextureOverride> target = GetSettings(true).textureOverrides;
				target.RemoveAll(o => o.group == selectedGroup && targets.Contains(o.keyframe));
				foreach (int k in targets)
					target.Add(new TextureOverride { keyframe = k, group = selectedGroup, path = dialog.FileName });
				TextureReplacementsChanged();
			}
		}
		int removable = targets.Count(k => replacedKeys.Contains(k));
		if (removable > 0)
		{
			ImGui.SameLine();
			if (ImGui.Button($"Reset on {removable} keyframe(s)"))
			{
				list.RemoveAll(o => o.group == selectedGroup && targets.Contains(o.keyframe));
				TextureReplacementsChanged();
			}
		}

		// --- replacements of this part
		if (list != null)
		{
			foreach (IGrouping<string, TextureOverride> g in list.Where(o => o.group == selectedGroup).GroupBy(o => o.path))
			{
				string keys = string.Join(", ", g.Select(o => o.keyframe).OrderBy(k => k));
				bool missing = !File.Exists(g.Key);
				ImGui.TextColored(missing ? new Vector4(1f, 0.4f, 0.4f, 1f) : ReplacedColor,
					$"{Path.GetFileName(g.Key)}{(missing ? " (missing)" : string.Empty)}: keyframe {keys}");
				if (ImGui.IsItemHovered())
					ImGui.SetTooltip(g.Key);
				ImGui.SameLine();
				if (ImGui.SmallButton($"Edit##{g.Key}"))
					Application.OpenURL("file:///" + g.Key.Replace('\\', '/'));
			}
			if (total > 0 && ImGui.SmallButton("Reset all texture replacements of this animation"))
			{
				list.Clear();
				TextureReplacementsChanged();
			}
		}
		ImGui.TextDisabled("Saving a replacement PNG updates the model live");
		ImGui.Separator();
	}

	void TextureReplacementsChanged()
	{
		ViewerSettings.MarkDirty();
		Animator.TextureOverrides = GetSettings(false)?.textureOverrides;
		if (!Animator.IsPlaying)
			Animator.EvaluateTime(Main.AnimWindow.SelectedTime);
	}

	void DrawHiddenSummary()
	{
		List<int> hidden = HiddenGroups;
		if (hidden == null || hidden.Count == 0)
			return;
		ImGui.TextColored(HiddenModelColor, $"{hidden.Count} part(s) hidden in the whole model");
		ImGui.SameLine();
		if (ImGui.SmallButton("Show all"))
		{
			hidden.Clear();
			ApplyHidden();
		}
	}

	void DrawGroupList(VirtualModel state, List<KeyframeOverride> overrides, int kf)
	{
		ImGui.BeginChild("groups", new Vector2(340f, 220f), false);
		foreach ((int index, int depth) in groupOrder)
		{
			Group g = Groups[index];
			if (meshesOnly && g.shapeId < 0)
				continue;

			bool hiddenInModel = IsHiddenInModel(index);
			bool visible = IsVisible(state, g);
			bool editedHere = overrides != null && overrides.Any(o => o.group == index && o.keyframe == kf);
			bool editedAny = overrides != null && overrides.Any(o => o.group == index);
			bool texReplaced = GetSettings(false)?.textureOverrides?.Any(o => o.group == index) ?? false;

			string indent = meshesOnly ? string.Empty : new string(' ', depth * 2);
			string suffix = hiddenInModel ? "  [hidden in model]"
				: editedHere ? "  *edited" : editedAny ? "  (edited elsewhere)" : string.Empty;
			if (texReplaced && !hiddenInModel)
				suffix += "  [texture]";
			string label = $"{indent}{g.name}{suffix}##group{index}";

			bool colored = hiddenInModel || editedHere || !visible;
			if (colored)
				ImGui.PushStyleColor(ImGuiCol.Text, hiddenInModel ? HiddenModelColor : editedHere ? EditedColor : HiddenColor);
			if (ImGui.Selectable(label, selectedGroup == index))
				selectedGroup = index;
			if (colored)
				ImGui.PopStyleColor();
		}
		ImGui.EndChild();
	}

	void DrawWholeModelToggle()
	{
		if (selectedGroup < 0 || selectedGroup >= Groups.Length)
			return;
		ImGui.Separator();
		bool hide = IsHiddenInModel(selectedGroup);
		if (ImGui.Checkbox($"Hide \"{Groups[selectedGroup].name}\" in the whole model", ref hide))
			SetHiddenInModel(selectedGroup, hide);
		if (ImGui.IsItemHovered())
			ImGui.SetTooltip("Hidden in every animation, frame and render of this model (children too)");
	}

	static bool IsVisible(VirtualModel state, Group g) =>
		g.visibilityGroupId >= state.VisibilityGroups.Length || state.VisibilityGroups[g.visibilityGroupId].bVisible > 0;

	static Vector3 ReadVector(VirtualModel state, int index) =>
		new(state.GroupTransforms[index].transformValue,
			state.GroupTransforms[index + 1].transformValue,
			state.GroupTransforms[index + 2].transformValue);

	/// <summary>Outlines the selected element in the viewport.</summary>
	void DrawHighlight()
	{
		if (!highlight || selectedGroup < 0 || Model == null || selectedGroup >= Model.Groups.Length || Anim == null)
			return;
		PMGroup group = Model.Groups[selectedGroup];
		if (group == null)
			return;

		Camera cam = Main.sceneCamera;
		float h = cam.pixelHeight;
		Vector2 ToScreen(Vector3 world)
		{
			Vector3 s = cam.WorldToScreenPoint(world);
			return new Vector2(s.x, h - s.y);
		}

		ImDrawListPtr dl = ImGui.GetBackgroundDrawList();
		uint col = ImGui.GetColorU32(new Vector4(0.2f, 0.9f, 1f, 1f));

		Renderer[] renderers = group.GetComponentsInChildren<Renderer>(false);
		bool any = false;
		Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
		foreach (Renderer r in renderers)
		{
			Bounds b = r.bounds;
			for (int i = 0; i < 8; i++)
			{
				Vector3 corner = b.center + Vector3.Scale(b.extents,
					new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
				Vector2 p = ToScreen(corner);
				min = Vector2.Min(min, p);
				max = Vector2.Max(max, p);
			}
			any = true;
		}

		Vector2 origin = ToScreen(group.transform.position);
		if (any)
		{
			Vector2 tr = new(max.x, min.y), bl = new(min.x, max.y);
			dl.AddLine(min, tr, col, 1.5f);
			dl.AddLine(tr, max, col, 1.5f);
			dl.AddLine(max, bl, col, 1.5f);
			dl.AddLine(bl, min, col, 1.5f);
		}
		// pivot cross
		dl.AddLine(origin - new Vector2(6f, 0f), origin + new Vector2(6f, 0f), col, 1.5f);
		dl.AddLine(origin - new Vector2(0f, 6f), origin + new Vector2(0f, 6f), col, 1.5f);
	}

	#endregion
}
