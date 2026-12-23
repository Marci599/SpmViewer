using ImGuiNET;
using PM.Models.Animations;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class AnimationWindow : ImWindow
{
	public int ComboAnimIndex;
	readonly string[] AnimNames;   // original names, [0] = "[None]"
	string[] AnimLabels;           // names shown in the combo (display name overrides)
	int selectedFrame = 0;

	// right-mouse "paint" through the frame grid
	bool painting;
	bool paintDisable;
	int paintLast = -1;

	public const string NoneName = "[None]";
	const int FramesPerRow = 16;
	const int MaxGridFrames = 2000;

	static readonly Vector4 DisabledFrameColor = new(0.45f, 0.12f, 0.12f, 1f);
	static readonly Vector4 DisabledFrameHover = new(0.6f, 0.2f, 0.2f, 1f);
	static readonly Vector4 CurrentFrameColor = new(0.95f, 0.7f, 0.15f, 1f);

	/// <summary>The animation selected in the combo, or null for [None].</summary>
	public PMAnimation SelectedAnimation => ComboAnimIndex > 0 ? Model.Animations[ComboAnimIndex - 1] : null;
	public string SelectedAnimationName => AnimNames[ComboAnimIndex];
	public int SelectedFrame => selectedFrame;
	public float SelectedTime => Animator.FrameToTime(selectedFrame);

	PMAnimator Animator => Model.Animator;
	ItemSettings Item => Main.CurrentItem;

    public AnimationWindow(MainGui m) : base(m)
	{
		Title = "Animation";
		Flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize;
		AnimNames = Model.Animations.Select(a => a.Name).Prepend(NoneName).ToArray();
		RefreshLabels();

		ComboAnimIndex = AnimNames.Length == 2 ? 1 : AnimNames.Length > 2 ? 2 : 0;
		AnimChange();
	}

	/// <summary>Settings of the selected animation for the current item (null for [None]).</summary>
	public AnimSettings GetSettings(bool create)
	{
		if (SelectedAnimation == null || Item == null)
			return null;
		return Item.GetAnim(SelectedAnimationName, create);
	}

	/// <summary>Rebuilds the combo labels after a display name changed.</summary>
	public void RefreshLabels()
	{
		AnimLabels = AnimNames.Select((name, i) =>
		{
			if (i == 0 || Item == null)
				return name;
			string display = Item.GetAnimDisplayName(name);
			return string.IsNullOrWhiteSpace(display) ? name : display;
		}).ToArray();
	}

	/// <summary>Selects an animation by its original name. Returns false if not found.</summary>
	public bool SelectAnimation(string name)
	{
		int index = System.Array.IndexOf(AnimNames, name);
		if (index < 0)
			return false;

		ComboAnimIndex = index;
		AnimChange();
		return true;
	}

	/// <summary>Stops playback and shows the given frame (disabled frames can be shown too, to re-enable them).</summary>
	public void ShowFrame(int frame)
	{
		if (SelectedAnimation == null)
			return;
		int count = Animator.FrameCount;
		selectedFrame = ((frame % count) + count) % count;
		Animator.Stop();
		Animator.EvaluateTime(Animator.FrameToTime(selectedFrame));
	}

	/// <summary>Enables / disables output frames (indices of the current layout); returns the change of the prefix.</summary>
	int SetFramesEnabled(int from, int to, bool enabled, HashSet<int> current = null)
	{
		AnimSettings settings = GetSettings(true);
		int prefix = Animator.PrefixFrames; // indices refer to this layout
		for (int f = from; f <= to; f++)
			if (current == null || current.Contains(f) == enabled)
				PMAnimator.SetFrameDisabled(settings.disabledRanges, f - prefix, Animator.FrameStep, !enabled);
		Animator.DisabledRanges = settings.disabledRanges;
		ViewerSettings.MarkDirty();
		return KeepSelectionOnPrefixChange(prefix);
	}

	void RotationModeChanged()
	{
		selectedFrame = Mathf.Clamp(selectedFrame, 0, Animator.FrameCount - 1);
		if (Animator.IsSpinning && Main.Settings.autoPlay)
			Animator.Play(); // start the spin right away
		else
		{
			if (Animator.Duration <= 0f)
				Animator.Stop(); // spin switched off: back to the still pose
			if (!Animator.IsPlaying)
				Animator.EvaluateTime(SelectedTime);
		}
	}

	/// <summary>Which frame the end turn finishes on (default: the last used frame).</summary>
	void DrawTurnEnd(int prefixBefore)
	{
		AnimSettings s = GetSettings(false);
		bool custom = s != null && s.hasTurnEnd;
		int end = Animator.TurnEndFrame;
		ImGui.SetNextItemWidth(100f);
		if (ImGui.InputInt("Turn ends on frame", ref end, 1))
			SetTurnEnd((end - Animator.PrefixFrames) * Animator.FrameStep, prefixBefore);
		ImGui.SameLine();
		if (ImGui.SmallButton("Current"))
			SetTurnEnd(Mathf.Max(0f, SelectedTime), prefixBefore);
		ImGui.SameLine();
		if (custom)
		{
			if (ImGui.SmallButton("Auto##turnEnd"))
			{
				s.hasTurnEnd = false;
				ApplyTurnEnd(prefixBefore);
			}
		}
		else
			ImGui.TextDisabled("(auto: last used frame)");
	}

	void SetTurnEnd(float time, int prefixBefore)
	{
		AnimSettings s = GetSettings(true);
		float maxTime = (Animator.FrameCount - 1 - Animator.PrefixFrames) * Animator.FrameStep;
		s.hasTurnEnd = true;
		s.turnEnd = Mathf.Clamp(time, 0f, Mathf.Max(0f, maxTime));
		ApplyTurnEnd(prefixBefore);
	}

	void ApplyTurnEnd(int prefixBefore)
	{
		AnimSettings s = GetSettings(false);
		Animator.TurnEndTime = s != null && s.hasTurnEnd ? s.turnEnd : -1f;
		ViewerSettings.MarkDirty();
		KeepSelectionOnPrefixChange(prefixBefore);
		if (!Animator.IsPlaying)
			Animator.EvaluateTime(SelectedTime);
	}

	void SetFrameEnabled(int frame, bool enabled) => SetFramesEnabled(frame, frame, enabled);

	/// <summary>
	/// The frames added before the animation for the end turn depend on the last used frame and the turn length;
	/// when their number changes, keep the selection on the same animation time.
	/// </summary>
	int KeepSelectionOnPrefixChange(int oldPrefix)
	{
		int delta = Animator.PrefixFrames - oldPrefix;
		if (delta == 0)
			return 0;
		selectedFrame = Mathf.Clamp(selectedFrame + delta, 0, Animator.FrameCount - 1);
		if (!Animator.IsPlaying)
			Animator.EvaluateTime(SelectedTime);
		return delta;
	}

	public override void OnContent()
	{
		if (Main.IsRendering)
		{
			ImGui.Text($"Rendering '{AnimLabels[ComboAnimIndex]}'...");
			return;
		}

		int prevIndex = ComboAnimIndex;

		if (ImGui.ArrowButton("anim_prev", ImGuiDir.Left)) ComboAnimIndex--;
		ImGui.SameLine();
        ImGui.Combo("##anim", ref ComboAnimIndex, AnimLabels, AnimLabels.Length);
        ImGui.SameLine();
        if (ImGui.ArrowButton("anim_next", ImGuiDir.Right)) ComboAnimIndex++;
		ComboAnimIndex = Mathf.Clamp(ComboAnimIndex, 0, AnimNames.Length - 1);

		if (prevIndex != ComboAnimIndex)
			AnimChange();

		bool autoPlay = Main.Settings.autoPlay;
		if (ImGui.Checkbox("Auto play", ref autoPlay))
		{
			Main.Settings.autoPlay = autoPlay;
			ViewerSettings.MarkDirty();
		}

		if (SelectedAnimation == null || Animator.Animation == null)
			return;

		int count = Animator.FrameCount;
		selectedFrame = Mathf.Clamp(selectedFrame, 0, count - 1);

		// --- playback / frame stepping
		if (!Animator.IsPlaying)
		{
			if (ImGui.Button("Play")) Animator.Play();
		}
		else
		{
			if (ImGui.Button("Stop"))
			{
				Animator.Stop();
				selectedFrame = Animator.CurrentFrame;
			}
		}
		ImGui.SameLine();
		ImGui.SetNextItemWidth(100f);
		int frame = Animator.IsPlaying ? Animator.CurrentFrame : selectedFrame;
		if (ImGui.InputInt("##frame", ref frame, 1))
			ShowFrame(frame);
		ImGui.SameLine();
		ImGui.Text($"/ {count - 1}");

		// --- frame rate
		float fps = Animator.FrameRate;
		ImGui.SetNextItemWidth(130f);
		if (ImGui.DragFloat("Frame rate", ref fps, 0.25f, 1f, 600f, "%.2f fps"))
			SetFrameRate(fps);
		ImGui.SameLine();
		if (ImGui.SmallButton("60"))
			SetFrameRate(PMAnimator.BaseFrameRate);

		bool rotate = Animator.EndWithRotate;
		bool spin = Animator.ConstantSpin;
		int prefixBefore = Animator.PrefixFrames;
		if (ImGui.Checkbox("Constant spin", ref spin))
		{
			GetSettings(true).constantSpin = spin;
			ViewerSettings.MarkDirty();
			Animator.ConstantSpin = spin;
			RotationModeChanged();
		}
		if (ImGui.IsItemHovered())
			ImGui.SetTooltip("Spins all the time while the animation plays; one full 360 degree turn is used / exported");
		if (Animator.IsSpinning)
		{
			ImGui.SameLine();
			bool facing = Animator.SpinFacingCamera;
			if (ImGui.Checkbox("Facing the camera", ref facing))
			{
				GetSettings(true).spinFacingCamera = facing;
				ViewerSettings.MarkDirty();
				Animator.SpinFacingCamera = facing;
				if (!Animator.IsPlaying)
					Animator.EvaluateTime(SelectedTime);
			}
			if (ImGui.IsItemHovered())
				ImGui.SetTooltip("Spin like a wheel around the viewing axis, so the image stays fully visible (no paper flip)");
			ImGui.SameLine();
			bool reverse = Animator.SpinReverse;
			if (ImGui.Checkbox("Reverse", ref reverse))
			{
				GetSettings(true).spinReverse = reverse;
				ViewerSettings.MarkDirty();
				Animator.SpinReverse = reverse;
				if (!Animator.IsPlaying)
					Animator.EvaluateTime(SelectedTime);
			}
			if (ImGui.IsItemHovered())
				ImGui.SetTooltip("Spin the other way round");
			if (facing)
			{
				float pivot = Animator.SpinPivotY;
				ImGui.SetNextItemWidth(120f);
				if (ImGui.DragFloat("Pivot Y", ref pivot, 0.05f, 0f, 0f, "%.2f"))
				{
					GetSettings(true).spinPivotY = pivot;
					ViewerSettings.MarkDirty();
					Animator.SpinPivotY = pivot;
					if (!Animator.IsPlaying)
						Animator.EvaluateTime(SelectedTime);
				}
				if (ImGui.IsItemHovered())
					ImGui.SetTooltip("Height of the point the model spins around (model units; 0 = the model's origin, usually the feet)");
				ImGui.SameLine();
				if (ImGui.SmallButton("Reset##pivot"))
				{
					GetSettings(true).spinPivotY = 0f;
					ViewerSettings.MarkDirty();
					Animator.SpinPivotY = 0f;
					if (!Animator.IsPlaying)
						Animator.EvaluateTime(SelectedTime);
				}
			}
		}
		if (rotate || spin)
		{
			ImGui.SameLine();
			float turn = Animator.turn180DegInFrames;
			ImGui.SetNextItemWidth(90f);
			if (ImGui.DragFloat("Turn length", ref turn, 0.25f, 1f, 600f, "%.1f"))
			{
				turn = Mathf.Clamp(turn, 1f, 600f);
				GetSettings(true).turnLength = turn;
				ViewerSettings.MarkDirty();
				Animator.turn180DegInFrames = turn;
				KeepSelectionOnPrefixChange(prefixBefore);
				if (!Animator.IsPlaying)
					Animator.EvaluateTime(SelectedTime);
			}
			if (ImGui.IsItemHovered())
				ImGui.SetTooltip($"Frames at 60 fps for a half turn (180 degrees). Default {AnimSettings.DefaultTurnLength}");
			ImGui.SameLine();
			if (ImGui.SmallButton("Reset##turn"))
			{
				GetSettings(true).turnLength = AnimSettings.DefaultTurnLength;
				ViewerSettings.MarkDirty();
				Animator.turn180DegInFrames = AnimSettings.DefaultTurnLength;
				KeepSelectionOnPrefixChange(prefixBefore);
				if (!Animator.IsPlaying)
					Animator.EvaluateTime(SelectedTime);
			}
			if (Animator.Duration > 0f && rotate && !spin)
				DrawTurnEnd(prefixBefore);
			if (Animator.PrefixFrames > 0)
				ImGui.TextDisabled($"(+{Animator.PrefixFrames} frame(s) from the end of the animation added before it for the turn)");
		}
		prefixBefore = Animator.PrefixFrames;
		if (spin)
			ImGui.TextDisabled("End with a rotate: off while spinning");
		else if (ImGui.Checkbox("End with a rotate", ref rotate))
		{
			GetSettings(true).endWithRotate = rotate;
			ViewerSettings.MarkDirty();
			Animator.EndWithRotate = rotate;
			KeepSelectionOnPrefixChange(prefixBefore);
			RotationModeChanged();
		}

		// --- frames used in preview / export
		ImGui.Separator();
		HashSet<int> disabled = Animator.GetDisabledFrames();
		int disabledCount = disabled.Count(f => f >= 0 && f < count);
		ImGui.Text($"Frames used: {count - disabledCount} / {count}");
		ImGui.TextDisabled($"({Animator.Duration:0.##} units, {Animator.FrameStep:0.###} per frame)");
		if (disabledCount > 0)
		{
			ImGui.SameLine();
			if (ImGui.SmallButton("Use all"))
			{
				GetSettings(true).disabledRanges.Clear();
				ViewerSettings.MarkDirty();
			}
		}

		bool used = !disabled.Contains(selectedFrame);
		if (ImGui.Checkbox($"Use frame {selectedFrame}", ref used))
			SetFrameEnabled(selectedFrame, used);

		if (count <= MaxGridFrames)
			DrawFrameGrid(count, disabled);
		else
			ImGui.TextDisabled("Too many frames for the grid - use the frame field above");
    }

	/// <summary>One button per frame: click shows it, right-click toggles whether it is used.</summary>
	void DrawFrameGrid(int count, HashSet<int> disabled)
	{
		ImGuiStylePtr style = ImGui.GetStyle();
		Vector2 cell = new(30f, 20f);
		int rows = (count + FramesPerRow - 1) / FramesPerRow;
		float width = FramesPerRow * (cell.x + style.ItemSpacing.x) + style.ScrollbarSize;
		float height = Mathf.Min(rows, 6) * (cell.y + style.ItemSpacing.y);

		int current = Animator.IsPlaying ? Animator.CurrentFrame : selectedFrame;
		int show = -1, rightClicked = -1, hovered = -1;

		ImGui.BeginChild("frames", new Vector2(width, height), false);
		for (int i = 0; i < count; i++)
		{
			if (i % FramesPerRow != 0)
				ImGui.SameLine();

			bool isDisabled = disabled.Contains(i);
			bool isCurrent = i == current;
			int colors = 0;
			if (isDisabled)
			{
				ImGui.PushStyleColor(ImGuiCol.Button, DisabledFrameColor);
				ImGui.PushStyleColor(ImGuiCol.ButtonHovered, DisabledFrameHover);
				colors += 2;
			}
			if (isCurrent)
			{
				ImGui.PushStyleColor(ImGuiCol.Text, CurrentFrameColor);
				colors++;
			}

			if (ImGui.Button($"{i}##frame{i}", cell))
				show = i;
			if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
				rightClicked = i;
			if (ImGui.IsItemHovered())
				hovered = i;

			if (colors > 0)
				ImGui.PopStyleColor(colors);
		}
		ImGui.EndChild();
		ImGui.TextDisabled("Click: show frame   Right-click / right-drag: use / skip frames");

		if (show >= 0)
			ShowFrame(show);

		// right-drag paints the state the first frame was switched to over every frame passed
		if (rightClicked >= 0)
		{
			painting = true;
			paintDisable = !disabled.Contains(rightClicked);
			paintLast = rightClicked + SetFramesEnabled(rightClicked, rightClicked, !paintDisable);
		}
		else if (painting)
		{
			if (!ImGui.IsMouseDown(ImGuiMouseButton.Right))
				painting = false;
			else if (hovered >= 0 && hovered != paintLast)
			{
				int from = Mathf.Min(paintLast, hovered), to = Mathf.Max(paintLast, hovered);
				// fill skipped cells when the mouse moves fast (only frames not already in the painted state)
				paintLast = hovered + SetFramesEnabled(from, to, !paintDisable, disabled);
			}
		}
	}

	void SetFrameRate(float fps)
	{
		fps = Mathf.Clamp(fps, 1f, 600f);
		GetSettings(true).frameRate = fps;
		ViewerSettings.MarkDirty();
		Animator.FrameRate = fps;

		selectedFrame = Mathf.Clamp(selectedFrame, 0, Animator.FrameCount - 1);
		if (!Animator.IsPlaying)
			Animator.EvaluateTime(SelectedTime);
	}

	void AnimChange()
	{
		Animator.Stop();
		selectedFrame = 0;

		if (Item != null)
		{
			Item.lastAnimation = AnimNames[ComboAnimIndex];
			ViewerSettings.MarkDirty();
		}

		PMAnimation anim = SelectedAnimation;
		if (anim == null)
		{
			Animator.ClearAnimation();
			Model.ResetVirtualModel();
			PMAnimator.ApplyEndRotation(Model.transform, 0f, 0f, 1f, false);
		}
		else
		{
			AnimSettings settings = GetSettings(false);
			Animator.SetAnimation(anim);
			Animator.FrameRate = settings?.FrameRate ?? PMAnimator.BaseFrameRate;
			Animator.EndWithRotate = settings?.endWithRotate ?? false;
			Animator.ConstantSpin = settings?.constantSpin ?? false;
			Animator.SpinFacingCamera = settings?.spinFacingCamera ?? false;
			Animator.SpinPivotY = settings?.spinPivotY ?? 0f;
			Animator.SpinReverse = settings?.spinReverse ?? false;
			Animator.TextureOverrides = settings?.textureOverrides;
			Animator.SkinBindings = settings?.skinBindings;
			Animator.turn180DegInFrames = settings?.TurnLength ?? AnimSettings.DefaultTurnLength;
			Animator.TurnEndTime = settings != null && settings.hasTurnEnd ? settings.turnEnd : -1f;
			Animator.DisabledRanges = settings?.disabledRanges;

			if (Main.Settings.autoPlay)
				Animator.Play();
			else
			{
				List<int> enabled = Animator.GetEnabledFrames();
				selectedFrame = enabled.Count > 0 ? enabled[0] : 0;
				Animator.EvaluateTime(SelectedTime);
			}
		}

		Main.KeyframeWin?.OnAnimationChanged();
	}
}
