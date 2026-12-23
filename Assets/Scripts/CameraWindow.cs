using ImGuiNET;
using UnityEngine;

/// <summary>Camera position (along the camera's right / up) and orthographic size. Saved globally.</summary>
public class CameraWindow : ImWindow
{
	public CameraWindow(MainGui m) : base(m)
	{
		Title = "Camera";
		Flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.AlwaysAutoResize;
		DefaultPosition = new Vector2(0.995f, 0.99f); // bottom right
		DefaultPivot = new Vector2(1f, 1f);
	}

	public override void OnContent()
	{
		ViewerSettings s = Main.Settings;
		Vector2 pan = s.hasCamera ? s.cameraPan : Vector2.zero;
		float size = Main.sceneCamera.orthographicSize;
		bool changed = false;

		ImGui.SetNextItemWidth(160f);
		changed |= ImGui.DragFloat("Position X", ref pan.x, 0.1f);
		ImGui.SetNextItemWidth(160f);
		changed |= ImGui.DragFloat("Position Y", ref pan.y, 0.1f);
		ImGui.SetNextItemWidth(160f);
		changed |= ImGui.DragFloat("Size", ref size, 0.05f, 0.05f, 1000f, "%.2f");
		ImGui.TextDisabled($"Size = half of the visible height (default {Main.DefaultCameraSize:0.##})");

		if (changed)
			Main.SetCamera(pan, size);

		if (ImGui.Button("Reset camera"))
			Main.ResetCamera();
	}
}
