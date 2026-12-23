using ImGuiNET;
using PM.Models;
using UnityEngine;

public abstract class ImWindow
{
	public PMModel Model => Main.model;
	public MainGui Main { get; }

	public string Title;
	public ImGuiWindowFlags Flags;

	/// <summary>Optional first-time position, relative to the display (0..1), and the window pivot.</summary>
	protected Vector2? DefaultPosition;
	protected Vector2 DefaultPivot;

	public ImWindow(MainGui mainGui)
    {
		Main = mainGui;
		mainGui.windows.Add(this);
    }

	public abstract void OnContent();

	public virtual void OnLayout()
    {
		if (DefaultPosition.HasValue)
			ImGui.SetNextWindowPos(Vector2.Scale(DefaultPosition.Value, ImGui.GetIO().DisplaySize), ImGuiCond.FirstUseEver, DefaultPivot);

		// ImGui requires End() even when Begin() returns false (collapsed window)
		if (ImGui.Begin(Title, Flags))
			OnContent();
		ImGui.End();
	}

	public void Close()
    {
		Main.windows.Remove(this);
	}
}
