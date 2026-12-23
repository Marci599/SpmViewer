using ImGuiNET;
using PM.Models;
using PM.Models.Animations;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>
/// Render frame editor (drag / resize a 2D rectangle over the viewport), per-item resolution and
/// display names, and frame-by-frame PNG export of the selected animation.
/// The rectangle is stored in camera-plane coordinates: x along the camera's right, y along its up (world units).
/// </summary>
public class RenderWindow : ImWindow
{
	public bool IsRendering { get; private set; }
	public float Progress { get; private set; }

	string progressText = string.Empty;
	bool cancelRequested;

	// dragging
	bool dragging, dragL, dragR, dragT, dragB, dragMove;
	Vector2 dragStartMouse, dragStartMin, dragStartMax;

	const float EdgeGrab = 6f;       // px
	const float HandleSize = 4f;     // px (half size)
	const float MinRectSize = 0.05f; // world units
	const int MaxResolution = 16384;
	const string NoAnimationFolder = "no_animation";

	// cached count of existing PNGs in the output folder (checked at most once a second)
	string pngCountFolder;
	int pngCount;
	float pngCountTime = -10f;

	ItemSettings Item => Main.CurrentItem;
	ViewerSettings Settings => Main.Settings;
	Camera Cam => Main.sceneCamera;

	public RenderWindow(MainGui m) : base(m)
	{
		Title = "Render";
		Flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.AlwaysAutoResize;

		// the render scale is shared by all models; seed it once (from this model's old scale if it had one)
		if (Settings.pixelsPerUnit <= 0f)
		{
			Settings.pixelsPerUnit = Item != null && Item.hasRenderRect && Item.pixelsPerUnit > 0f
				? Item.pixelsPerUnit
				: ScreenPixelsPerUnit * DefaultQuality;
			ViewerSettings.MarkDirty();
		}

		if (Item != null && (!Item.hasRenderRect || Item.rectSize.x <= 0f || Item.rectSize.y <= 0f))
			FitToAnimation();
	}

	public void Cancel() => cancelRequested = true;

	#region Geometry

	float DefaultQuality => Settings.defaultQuality > 0f ? Settings.defaultQuality : 2f;

	float ScreenPixelsPerUnit => Cam.pixelHeight / (2f * Cam.orthographicSize);

	int PixelWidth => Mathf.Clamp(Mathf.RoundToInt(Item.rectSize.x * Settings.pixelsPerUnit), 1, MaxResolution);
	int PixelHeight => Mathf.Clamp(Mathf.RoundToInt(Item.rectSize.y * Settings.pixelsPerUnit), 1, MaxResolution);

	/// <summary>ImGui screen position (top-left origin) to camera-plane coordinates.</summary>
	Vector2 ScreenToPlane(Vector2 imguiPos)
	{
		Vector3 world = Cam.ScreenToWorldPoint(new Vector3(imguiPos.x, Cam.pixelHeight - imguiPos.y, Cam.nearClipPlane));
		return WorldToPlane(world);
	}

	/// <summary>Camera-plane coordinates to ImGui screen position (top-left origin).</summary>
	Vector2 PlaneToScreen(Vector2 p)
	{
		Transform ct = Cam.transform;
		Vector3 world = ct.right * p.x + ct.up * p.y + ct.forward * (Vector3.Dot(ct.position, ct.forward) + Cam.nearClipPlane + 1f);
		Vector3 s = Cam.WorldToScreenPoint(world);
		return new Vector2(s.x, Cam.pixelHeight - s.y);
	}

	Vector2 WorldToPlane(Vector3 world)
	{
		Transform ct = Cam.transform;
		return new Vector2(Vector3.Dot(world, ct.right), Vector3.Dot(world, ct.up));
	}

	void SetRect(Vector2 min, Vector2 size)
	{
		Item.rectMin = min;
		Item.rectSize = new Vector2(Mathf.Max(size.x, MinRectSize), Mathf.Max(size.y, MinRectSize));
		Item.hasRenderRect = true;
		ViewerSettings.MarkDirty();
	}

	void SetPixelsPerUnit(float ppu)
	{
		float maxPpu = MaxResolution / Mathf.Max(Item.rectSize.x, Item.rectSize.y);
		Settings.pixelsPerUnit = Mathf.Clamp(ppu, 0.01f, maxPpu);
		ViewerSettings.MarkDirty();
	}

	#endregion

	#region Fitting

	bool AccumulateModelBounds(ref Vector2 min, ref Vector2 max)
	{
		bool any = false;
		foreach (Renderer r in Model.GetComponentsInChildren<Renderer>(false))
		{
			if (!r.enabled)
				continue;
			Bounds b = r.bounds;
			if (b.size == Vector3.zero)
				continue;

			for (int i = 0; i < 8; i++)
			{
				Vector3 corner = b.center + Vector3.Scale(b.extents,
					new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
				Vector2 p = WorldToPlane(corner);
				min = Vector2.Min(min, p);
				max = Vector2.Max(max, p);
			}
			any = true;
		}
		return any;
	}

	void FitTo(Vector2 min, Vector2 max)
	{
		if (Settings.fitCentered && Model != null)
		{
			// widen symmetrically so the rectangle's centre is the model origin (x = 0, the rotation axis)
			float axis = WorldToPlane(AxisOrigin).x;
			float half = Mathf.Max(axis - min.x, max.x - axis);
			min.x = axis - half;
			max.x = axis + half;
		}

		Vector2 size = max - min;
		Vector2 pad = Vector2.one * (Mathf.Max(size.x, size.y) * 0.05f + 0.1f);
		SetRect(min - pad, size + pad * 2f);
	}

	void FitToModel()
	{
		Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
		if (AccumulateModelBounds(ref min, ref max))
			FitTo(min, max);
		else
			FitToView();
	}

	/// <summary>Fits the rectangle around every frame of the selected animation.</summary>
	void FitToAnimation()
	{
		PMAnimation anim = Main.AnimWindow?.SelectedAnimation;
		if (anim == null || Model.Animator.Animation != anim || Model.Animator.Duration <= 0f)
		{
			FitToModel();
			return;
		}

		Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
		bool any = false;
		PMAnimator animator = Model.Animator;
		foreach (int f in animator.GetEnabledFrames())
		{
			animator.EvaluateTime(animator.FrameToTime(f));
			any |= AccumulateModelBounds(ref min, ref max);
		}
		RestorePose();

		if (any)
			FitTo(min, max);
		else
			FitToView();
	}

	/// <summary>Fits the rectangle around every frame of every animation of the model (with their own settings).</summary>
	void FitToAllAnimations()
	{
		if (Model.Animations.Length == 0)
		{
			FitToModel();
			return;
		}

		Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
		bool any = false;

		foreach (PMAnimation anim in Model.Animations)
		{
			AnimSettings s = Item.GetAnim(anim.Name, false);
			float fps = s?.FrameRate ?? PMAnimator.BaseFrameRate;
			bool rotate = s?.endWithRotate ?? false;
			bool spin = s?.constantSpin ?? false;
			bool facing = s?.spinFacingCamera ?? false;
			float pivotY = s?.spinPivotY ?? 0f;
			bool reverse = s?.spinReverse ?? false;
			float turnFrames = s?.TurnLength ?? AnimSettings.DefaultTurnLength;
			float duration = anim.GetDuration();
			ModelAnimCurves curves = anim.GetCurves();
			float turnEnd = s != null && s.hasTurnEnd ? s.turnEnd : -1f;
			PMAnimator.Timeline timeline = PMAnimator.GetTimeline(duration, anim.Loop, fps, s?.disabledRanges, rotate, turnFrames, turnEnd, spin);

			foreach (int f in PMAnimator.GetEnabledFrames(timeline, s?.disabledRanges))
			{
				float t = timeline.FrameToTime(f);
				curves.Evaluate(Model, PMAnimator.PoseTime(t, duration, spin, anim.Loop));
				PMAnimator.ApplyRotation(Model.transform, t, duration, timeline.TurnEnd, turnFrames, rotate, spin, facing, pivotY, reverse);
				any |= AccumulateModelBounds(ref min, ref max);
			}
		}
		RestorePose();

		if (any)
			FitTo(min, max);
		else
			FitToView();
	}

	/// <summary>
	/// Sets the subject X offset so the used frames of the current animation are centred on the rotation axis
	/// (measured without the end rotation).
	/// </summary>
	void CenterSubject()
	{
		Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
		PMAnimator animator = Model.Animator;
		bool any;
		if (animator.Animation != null)
		{
			any = false;
			foreach (int f in animator.GetEnabledFrames())
			{
				float t = animator.FrameToTime(f);
				animator.Curves.Evaluate(Model, PMAnimator.PoseTime(t, animator.Duration, animator.ConstantSpin, animator.Animation.Loop));
				PMAnimator.ApplyEndRotation(Model.transform, t, animator.Duration, animator.turn180DegInFrames, false);
				any |= AccumulateModelBounds(ref min, ref max);
			}
		}
		else
		{
			PMAnimator.ApplyEndRotation(Model.transform, 0f, 0f, 1f, false);
			any = AccumulateModelBounds(ref min, ref max);
		}

		if (any)
		{
			float axis = WorldToPlane(AxisOrigin).x;
			float delta = (min.x + max.x) * 0.5f - axis;
			Item.subjectOffsetX -= delta;
			ViewerSettings.MarkDirty();
			Main.ApplySubjectOffset();
		}
		RestorePose();
	}

	/// <summary>Vertical line through the model origin = the axis the model turns around.</summary>
	/// <summary>
	/// The model's resting origin (x = 0, the rotation axis), not moved by the camera-facing spin's pivot offset.
	/// </summary>
	Vector3 AxisOrigin => Model.transform.parent ? Model.transform.parent.position : Vector3.zero;

	void DrawCenterLine()
	{
		if (!Settings.showCenterLine || Model == null || Cam == null)
			return;
		Vector3 s = Cam.WorldToScreenPoint(AxisOrigin);
		uint col = ImGui.GetColorU32(new Vector4(1f, 0.25f, 0.85f, 0.85f));
		ImDrawListPtr dl = ImGui.GetBackgroundDrawList();
		dl.AddLine(new Vector2(s.x, 0f), new Vector2(s.x, Cam.pixelHeight), col, 1.5f);
		dl.AddText(new Vector2(s.x + 4f, Cam.pixelHeight - 20f), col, "x = 0");
	}

	/// <summary>Marks the point the camera-facing spin turns around.</summary>
	void DrawSpinPivot()
	{
		if (Model == null || Cam == null)
			return;
		PMAnimator animator = Model.Animator;
		if (animator == null || !animator.IsSpinning || !animator.SpinFacingCamera)
			return;
		Transform parent = Model.transform.parent;
		Vector3 pivot = parent ? parent.TransformPoint(new Vector3(0f, animator.SpinPivotY, 0f)) : new Vector3(0f, animator.SpinPivotY, 0f);
		Vector3 s = Cam.WorldToScreenPoint(pivot);
		Vector2 p = new(s.x, Cam.pixelHeight - s.y);
		uint col = ImGui.GetColorU32(new Vector4(1f, 0.9f, 0.2f, 1f));
		ImDrawListPtr dl = ImGui.GetBackgroundDrawList();
		dl.AddCircle(p, 7f, col, 16, 2f);
		dl.AddLine(p - new Vector2(10f, 0f), p + new Vector2(10f, 0f), col, 1.5f);
		dl.AddLine(p - new Vector2(0f, 10f), p + new Vector2(0f, 10f), col, 1.5f);
		dl.AddText(p + new Vector2(9f, -18f), col, "spin pivot");
	}

	/// <summary>Puts the model back into the pose the viewer shows (a playing animator re-evaluates by itself).</summary>
	void RestorePose()
	{
		PMAnimator animator = Model.Animator;
		if (animator.Animation != null)
		{
			if (!animator.IsPlaying)
				animator.EvaluateTime(Main.AnimWindow?.SelectedTime ?? 0f);
		}
		else
		{
			Model.ResetVirtualModel();
			PMAnimator.ApplyEndRotation(Model.transform, 0f, 0f, 1f, false);
		}
	}

	void FitToView()
	{
		Vector2 a = ScreenToPlane(new Vector2(Cam.pixelWidth * 0.2f, Cam.pixelHeight * 0.8f));
		Vector2 b = ScreenToPlane(new Vector2(Cam.pixelWidth * 0.8f, Cam.pixelHeight * 0.2f));
		SetRect(Vector2.Min(a, b), Vector2.Max(a, b) - Vector2.Min(a, b));
	}

	#endregion

	#region Overlay

	public override void OnLayout()
	{
		DrawCenterLine();
		DrawSpinPivot();
		DrawOverlay();
		base.OnLayout();
	}

	void DrawOverlay()
	{
		if (Item == null || !Item.hasRenderRect || !Settings.showRenderRect || Cam == null)
			return;

		Vector2 a = PlaneToScreen(new Vector2(Item.rectMin.x, Item.rectMin.y + Item.rectSize.y)); // top-left
		Vector2 b = PlaneToScreen(new Vector2(Item.rectMin.x + Item.rectSize.x, Item.rectMin.y)); // bottom-right
		Vector2 sMin = Vector2.Min(a, b), sMax = Vector2.Max(a, b);

		if (!IsRendering)
			HandleInput(sMin, sMax);
		else
			dragging = false;

		// recompute after a possible drag this frame
		a = PlaneToScreen(new Vector2(Item.rectMin.x, Item.rectMin.y + Item.rectSize.y));
		b = PlaneToScreen(new Vector2(Item.rectMin.x + Item.rectSize.x, Item.rectMin.y));
		sMin = Vector2.Min(a, b);
		sMax = Vector2.Max(a, b);

		ImDrawListPtr dl = ImGui.GetBackgroundDrawList();
		Vector2 display = new(Cam.pixelWidth, Cam.pixelHeight);
		Vector2 cMin = Vector2.Max(Vector2.zero, Vector2.Min(sMin, display));
		Vector2 cMax = Vector2.Max(Vector2.zero, Vector2.Min(sMax, display));

		// dim everything outside the frame
		uint dim = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.35f));
		dl.AddRectFilled(Vector2.zero, new Vector2(display.x, cMin.y), dim);
		dl.AddRectFilled(new Vector2(0f, cMax.y), display, dim);
		dl.AddRectFilled(new Vector2(0f, cMin.y), new Vector2(cMin.x, cMax.y), dim);
		dl.AddRectFilled(new Vector2(cMax.x, cMin.y), new Vector2(display.x, cMax.y), dim);

		// outline
		uint col = ImGui.GetColorU32(dragging ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(1f, 0.85f, 0.1f, 1f));
		Vector2 tr = new(sMax.x, sMin.y), bl = new(sMin.x, sMax.y);
		dl.AddLine(sMin, tr, col, 2f);
		dl.AddLine(tr, sMax, col, 2f);
		dl.AddLine(sMax, bl, col, 2f);
		dl.AddLine(bl, sMin, col, 2f);

		// handles
		uint handleFill = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f));
		uint handleBorder = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 1f));
		Vector2 mid = (sMin + sMax) * 0.5f;
		Vector2[] handles =
		{
			sMin, tr, sMax, bl,
			new(mid.x, sMin.y), new(mid.x, sMax.y), new(sMin.x, mid.y), new(sMax.x, mid.y)
		};
		Vector2 hs = Vector2.one * HandleSize;
		foreach (Vector2 h in handles)
		{
			dl.AddRectFilled(h - hs, h + hs, handleFill);
			dl.AddRect(h - hs, h + hs, handleBorder);
		}

		dl.AddText(new Vector2(sMin.x, sMin.y - 20f), col, $"{PixelWidth} x {PixelHeight}");
	}

	void HandleInput(Vector2 sMin, Vector2 sMax)
	{
		ImGuiIOPtr io = ImGui.GetIO();
		Vector2 mouse = io.MousePos;

		if (dragging)
		{
			if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
				ApplyDrag(mouse);
			else
			{
				dragging = false;
				ViewerSettings.MarkDirty();
			}
			SetCursor(dragL, dragR, dragT, dragB);
			return;
		}

		if (io.WantCaptureMouse)
			return;

		bool inX = mouse.x >= sMin.x - EdgeGrab && mouse.x <= sMax.x + EdgeGrab;
		bool inY = mouse.y >= sMin.y - EdgeGrab && mouse.y <= sMax.y + EdgeGrab;
		if (!inX || !inY)
			return;

		float dLeft = Mathf.Abs(mouse.x - sMin.x), dRight = Mathf.Abs(mouse.x - sMax.x);
		float dTop = Mathf.Abs(mouse.y - sMin.y), dBottom = Mathf.Abs(mouse.y - sMax.y);

		bool l = dLeft <= EdgeGrab && dLeft <= dRight;
		bool r = !l && dRight <= EdgeGrab;
		bool t = dTop <= EdgeGrab && dTop <= dBottom;
		bool b = !t && dBottom <= EdgeGrab;
		bool edge = l || r || t || b;
		bool inside = mouse.x > sMin.x && mouse.x < sMax.x && mouse.y > sMin.y && mouse.y < sMax.y;

		if (!edge && !inside)
			return;

		SetCursor(l, r, t, b);

		if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
		{
			dragging = true;
			dragL = l; dragR = r; dragT = t; dragB = b;
			dragMove = !edge;
			dragStartMouse = ScreenToPlane(mouse);
			dragStartMin = Item.rectMin;
			dragStartMax = Item.rectMin + Item.rectSize;
		}
	}

	void ApplyDrag(Vector2 mouse)
	{
		Vector2 delta = ScreenToPlane(mouse) - dragStartMouse;
		Vector2 min = dragStartMin, max = dragStartMax;

		if (dragMove)
		{
			min += delta;
			max += delta;
		}
		else
		{
			if (dragL) min.x += delta.x;
			if (dragR) max.x += delta.x;
			if (dragB) min.y += delta.y; // screen bottom = plane min y
			if (dragT) max.y += delta.y;
		}

		// dragging an edge past the opposite one simply flips the rectangle
		Vector2 newMin = Vector2.Min(min, max);
		SetRect(newMin, Vector2.Max(min, max) - newMin);
	}

	static void SetCursor(bool l, bool r, bool t, bool b)
	{
		ImGuiMouseCursor cursor = ImGuiMouseCursor.ResizeAll;
		if ((l && t) || (r && b)) cursor = ImGuiMouseCursor.ResizeNWSE;
		else if ((r && t) || (l && b)) cursor = ImGuiMouseCursor.ResizeNESW;
		else if (l || r) cursor = ImGuiMouseCursor.ResizeEW;
		else if (t || b) cursor = ImGuiMouseCursor.ResizeNS;
		ImGui.SetMouseCursor(cursor);
	}

	#endregion

	#region Window

	public override void OnContent()
	{
		if (Item == null)
		{
			ImGui.TextDisabled("No item loaded");
			return;
		}

		if (IsRendering)
		{
			ImGui.Text(progressText);
			ImGui.ProgressBar(Progress, new Vector2(300f, 0f), $"{Mathf.RoundToInt(Progress * 100f)}%");
			if (ImGui.Button("Cancel"))
				cancelRequested = true;
			return;
		}

		// --- frame
		bool show = Settings.showRenderRect;
		if (ImGui.Checkbox("Show frame", ref show))
		{
			Settings.showRenderRect = show;
			ViewerSettings.MarkDirty();
		}
		ImGui.SameLine();
		if (ImGui.Button("Fit to animation")) FitToAnimation();
		ImGui.SameLine();
		if (ImGui.Button("Fit to all animations")) FitToAllAnimations();
		ImGui.SameLine();
		if (ImGui.Button("Fit to pose")) FitToModel();
		ImGui.SameLine();
		if (ImGui.Button("Fit to view")) FitToView();

		bool centered = Settings.fitCentered;
		if (ImGui.Checkbox("Fit centred on x = 0", ref centered))
		{
			Settings.fitCentered = centered;
			ViewerSettings.MarkDirty();
		}
		ImGui.SameLine();
		ImGui.TextDisabled("(width grows so the frame's centre is the model origin)");

		// --- resolution
		ImGui.Separator();
		int w = PixelWidth, h = PixelHeight;
		ImGui.SetNextItemWidth(90f);
		if (ImGui.InputInt("W", ref w, 0))
			SetPixelsPerUnit(Mathf.Clamp(w, 1, MaxResolution) / Item.rectSize.x);
		ImGui.SameLine();
		ImGui.SetNextItemWidth(90f);
		if (ImGui.InputInt("H", ref h, 0))
			SetPixelsPerUnit(Mathf.Clamp(h, 1, MaxResolution) / Item.rectSize.y);
		ImGui.SameLine();
		if (ImGui.Button("/2")) SetPixelsPerUnit(Settings.pixelsPerUnit * 0.5f);
		ImGui.SameLine();
		if (ImGui.Button("x2")) SetPixelsPerUnit(Settings.pixelsPerUnit * 2f);

		// presets relative to the screen resolution
		ImGui.TextUnformatted("Screen:");
		for (int q = 1; q <= 3; q++)
		{
			ImGui.SameLine();
			if (ImGui.Button($"{q}x")) SetPixelsPerUnit(ScreenPixelsPerUnit * q);
		}
		ImGui.SameLine();
		if (ImGui.Button($"Default ({DefaultQuality:0.##}x)")) SetPixelsPerUnit(ScreenPixelsPerUnit * DefaultQuality);
		ImGui.SameLine();
		float quality = DefaultQuality;
		ImGui.SetNextItemWidth(70f);
		if (ImGui.DragFloat("Default##quality", ref quality, 0.05f, 0.25f, 8f, "%.2fx"))
		{
			Settings.defaultQuality = Mathf.Clamp(quality, 0.25f, 8f);
			ViewerSettings.MarkDirty();
		}
		if (ImGui.IsItemHovered())
			ImGui.SetTooltip("Resolution multiplier used by the Default button and for the first render scale");

		float ppu = Settings.pixelsPerUnit;
		ImGui.SetNextItemWidth(190f);
		if (ImGui.DragFloat("px / unit", ref ppu, 0.1f, 0.01f, 4096f, "%.2f"))
			SetPixelsPerUnit(ppu);
		ImGui.SameLine();
		ImGui.TextDisabled($"({Settings.pixelsPerUnit / ScreenPixelsPerUnit:0.##}x screen, shared by all models)");

		// --- subject
		ImGui.Separator();
		bool line = Settings.showCenterLine;
		if (ImGui.Checkbox("Center line", ref line))
		{
			Settings.showCenterLine = line;
			ViewerSettings.MarkDirty();
		}
		ImGui.SameLine();
		float offset = Item.subjectOffsetX;
		ImGui.SetNextItemWidth(110f);
		if (ImGui.DragFloat("Subject X", ref offset, 0.05f, 0f, 0f, "%.2f"))
		{
			Item.subjectOffsetX = offset;
			ViewerSettings.MarkDirty();
			Main.ApplySubjectOffset();
		}
		ImGui.SameLine();
		if (ImGui.SmallButton("Center"))
			CenterSubject();
		ImGui.SameLine();
		if (ImGui.SmallButton("Reset##subject"))
		{
			Item.subjectOffsetX = 0f;
			ViewerSettings.MarkDirty();
			Main.ApplySubjectOffset();
		}

		// --- names
		ImGui.Separator();
		ImGui.SetNextItemWidth(220f);
		if (ImGui.InputTextWithHint("Model name", Model.Model.Header.modelName, ref Item.displayName, 128))
		{
			ViewerSettings.MarkDirty();
			Main.RefreshFileLabels();
		}

		PMAnimation anim = Main.AnimWindow?.SelectedAnimation;
		if (anim != null)
		{
			string animName = Main.AnimWindow.SelectedAnimationName;
			string animDisplay = Item.GetAnimDisplayName(animName);
			ImGui.SetNextItemWidth(220f);
			if (ImGui.InputTextWithHint("Animation name", animName, ref animDisplay, 128))
			{
				Item.SetAnimDisplayName(animName, animDisplay);
				Main.AnimWindow.RefreshLabels();
			}
		}
		else
			ImGui.TextDisabled("No animation selected - renders a single frame");

		// --- export
		ImGui.Separator();
		string exportFolder = Settings.exportFolder ?? string.Empty;
		ImGui.SetNextItemWidth(300f);
		if (ImGui.InputTextWithHint("##exportfolder", "Export folder", ref exportFolder, 1024))
		{
			Settings.exportFolder = exportFolder;
			ViewerSettings.MarkDirty();
		}
		ImGui.SameLine();
		if (ImGui.Button("..."))
			PickExportFolder();
		ImGui.SameLine();
		if (ImGui.Button("Open"))
			OpenExportFolder();

		string outDir = GetOutputFolder();
		if (outDir != null)
		{
			ImGui.TextDisabled(Path.Combine(outDir, "0000.png"));
			int existing = CountPngs(outDir);
			if (existing > 0)
				ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), $"{existing} existing PNG file(s) in this folder will be deleted");
		}
		else
			ImGui.TextDisabled("Choose an export folder");

		int frames = GetFrameCount();
		string plural = frames == 1 ? string.Empty : "s";
		if (ImGui.Button($"Render {frames} frame{plural} ({PixelWidth} x {PixelHeight})", new Vector2(300f, 30f)))
			StartRender();
	}

	bool PickExportFolder()
	{
		using (Ookii.Dialogs.VistaFolderBrowserDialog dialog = new())
		{
			if (!string.IsNullOrEmpty(Settings.exportFolder) && Directory.Exists(Settings.exportFolder))
				dialog.SelectedPath = Settings.exportFolder;

			if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
			{
				Settings.exportFolder = dialog.SelectedPath;
				ViewerSettings.MarkDirty();
				return true;
			}
		}
		return false;
	}

	void OpenExportFolder()
	{
		string dir = GetOutputFolder();
		if (dir == null || !Directory.Exists(dir))
			dir = Settings.exportFolder;
		if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
			Application.OpenURL("file:///" + dir.Replace('\\', '/'));
	}

	#endregion

	#region Export

	static string SafeName(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return "_";
		char[] invalid = Path.GetInvalidFileNameChars();
		string safe = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
		return safe.Length == 0 ? "_" : safe;
	}

	string ModelExportName => SafeName(string.IsNullOrWhiteSpace(Item.displayName) ? Model.Model.Header.modelName : Item.displayName);

	string AnimExportName
	{
		get
		{
			if (Main.AnimWindow?.SelectedAnimation == null)
				return NoAnimationFolder;
			string name = Main.AnimWindow.SelectedAnimationName;
			string display = Item.GetAnimDisplayName(name);
			return SafeName(string.IsNullOrWhiteSpace(display) ? name : display);
		}
	}

	/// <summary>export/model/animation, or null when no export folder is set.</summary>
	string GetOutputFolder()
	{
		if (string.IsNullOrWhiteSpace(Settings.exportFolder))
			return null;
		try
		{
			return Path.Combine(Settings.exportFolder.Trim(), ModelExportName, AnimExportName);
		}
		catch
		{
			return null; // invalid characters in the typed folder
		}
	}

	/// <summary>Output frames to export (frame rate applied, disabled frames left out).</summary>
	List<int> GetExportFrames()
	{
		PMAnimation anim = Main.AnimWindow?.SelectedAnimation;
		if (anim == null || Model.Animator.Animation != anim)
			return new List<int> { 0 };
		return Model.Animator.GetEnabledFrames();
	}

	int GetFrameCount() => GetExportFrames().Count;

	int CountPngs(string folder)
	{
		if (folder != pngCountFolder || Time.unscaledTime - pngCountTime > 1f)
		{
			pngCountFolder = folder;
			pngCountTime = Time.unscaledTime;
			try
			{
				pngCount = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.png").Length : 0;
			}
			catch
			{
				pngCount = 0;
			}
		}
		return pngCount;
	}

	void StartRender()
	{
		if (IsRendering)
			return;
		if (string.IsNullOrWhiteSpace(Settings.exportFolder) && !PickExportFolder())
			return;

		string outDir = GetOutputFolder();
		if (outDir == null)
		{
			Debug.LogError("Invalid export folder");
			return;
		}
		if (GetFrameCount() == 0)
		{
			Debug.LogWarning("Every frame is disabled - nothing to render");
			return;
		}

		IsRendering = true;
		Progress = 0f;
		progressText = "Preparing...";
		cancelRequested = false;
		dragging = false;
		Main.StartCoroutine(RenderRoutine(outDir));
	}

	IEnumerator RenderRoutine(string outDir)
	{
		PMModel model = Model;
		PMAnimator animator = model.Animator;
		PMAnimation anim = Main.AnimWindow?.SelectedAnimation;
		if (anim != null && animator.Animation != anim)
			anim = null; // should not happen, but never render with mismatched curves

		bool wasPlaying = animator.IsPlaying;
		float restoreTime = Main.AnimWindow?.SelectedTime ?? 0f;
		animator.Stop();

		List<int> exportFrames = GetExportFrames();
		int frameCount = exportFrames.Count;
		int width = PixelWidth, height = PixelHeight;
		Vector2 rectMin = Item.rectMin, rectSize = Item.rectSize;

		GameObject camObject = null;
		RenderTexture rt = null;
		Texture2D readback = null;
		int written = 0;

		try
		{
			Directory.CreateDirectory(outDir);

			// start clean: remove every PNG of a previous render
			foreach (string png in Directory.GetFiles(outDir, "*.png"))
				File.Delete(png);
			pngCountTime = -10f;

			camObject = new GameObject("Render Camera") { hideFlags = HideFlags.DontSave };
			Camera rc = camObject.AddComponent<Camera>();
			rc.enabled = false;

			rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
			rt.Create();
			rc.targetTexture = rt;

			Transform ct = Cam.transform;
			Vector2 center = rectMin + rectSize * 0.5f;
			rc.transform.SetPositionAndRotation(
				ct.right * center.x + ct.up * center.y + ct.forward * Vector3.Dot(ct.position, ct.forward),
				ct.rotation);
			rc.orthographic = true;
			rc.orthographicSize = rectSize.y * 0.5f;
			rc.aspect = rectSize.x / rectSize.y;
			rc.nearClipPlane = Cam.nearClipPlane;
			rc.farClipPlane = Cam.farClipPlane;
			rc.cullingMask = Cam.cullingMask;
			rc.clearFlags = CameraClearFlags.SolidColor;
			rc.backgroundColor = new Color(0f, 0f, 0f, 0f); // transparent
			rc.allowHDR = false;
			rc.allowMSAA = false;

			readback = new Texture2D(width, height, TextureFormat.RGBA32, false);

			yield return null; // render outside of the ImGui layout callback

			for (int f = 0; f < frameCount; f++)
			{
				if (cancelRequested || Main.model != model)
					break;

				if (anim != null)
					animator.EvaluateTime(animator.FrameToTime(exportFrames[f])); // pose + end rotation

				rc.Render();

				RenderTexture prev = RenderTexture.active;
				RenderTexture.active = rt;
				readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
				readback.Apply(false);
				RenderTexture.active = prev;

				File.WriteAllBytes(Path.Combine(outDir, f.ToString("0000") + ".png"), readback.EncodeToPNG());
				written++;

				Progress = (f + 1) / (float)frameCount;
				progressText = $"Frame {f + 1} / {frameCount}  ->  {outDir}";
				yield return null;
			}
		}
		finally
		{
			if (camObject)
				Object.Destroy(camObject);
			if (rt)
			{
				rt.Release();
				Object.Destroy(rt);
			}
			if (readback)
				Object.Destroy(readback);

			IsRendering = false;

			// restore the viewer state
			if (Main.model == model && anim != null)
			{
				if (wasPlaying)
					animator.Play();
				else
					animator.EvaluateTime(restoreTime);
			}

			if (written > 0)
				Debug.Log($"Rendered {written}/{frameCount} frame(s) to '{outDir}'" + (cancelRequested ? " (cancelled)" : ""));
		}
	}

	#endregion
}
