using ImGuiNET;
using ImGuizmoNET;
using PM.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UImGui;
using UnityEngine;

public class MainGui : MonoBehaviour
{
	public static MainGui Instance { get; private set; }

	public Transform rootTransform;
	public Camera sceneCamera;

	public PMModel model;
	public List<ImWindow> windows;
	public List<ImWindow> staticWindows;

	public string path = string.Empty;
	public string[] files = null;
	public string[] fileLabels = null; // display names shown in the model list
	public int selectedPathIndex = 0;

	public ViewerSettings Settings { get; private set; }
	public string CurrentFilePath { get; private set; } = string.Empty;
	public ItemSettings CurrentItem { get; private set; }
	public AnimationWindow AnimWindow { get; private set; }
	public RenderWindow RenderWin { get; private set; }
	public KeyframeWindow KeyframeWin { get; private set; }
	public ModelTextureFiles TextureFiles { get; private set; }

	Vector3 defaultCameraPosition;
	float defaultCameraSize;
	public bool IsRendering => RenderWin != null && RenderWin.IsRendering;

    void Awake()
	{
		Instance = this;
		windows = new();
		staticWindows = new();
        files = null;

		Settings = ViewerSettings.Load();

		defaultCameraPosition = sceneCamera.transform.position;
		defaultCameraSize = sceneCamera.orthographicSize;
		ApplyCamera();

		staticWindows.Add(new ConsoleWindow(this));
		staticWindows.Add(new CameraWindow(this));
		ClearWindows();

		UImGuiUtility.Layout += OnLayout;
	}

	void Start()
	{
		RestoreLastSession();
	}

	void Update()
	{
		ViewerSettings.SaveIfDirty();
		if (model && TextureFiles != null)
			TextureFiles.Poll();
		if (model && TextureOverrideCache.Poll() && model.Animator.Animation != null && !model.Animator.IsPlaying && AnimWindow != null)
			model.Animator.EvaluateTime(AnimWindow.SelectedTime); // a replacement PNG was saved: show it
	}

	void OnApplicationQuit()
	{
		ViewerSettings.Save();
	}

	void RestoreLastSession()
	{
		try
		{
			if (!string.IsNullOrEmpty(Settings.lastFolder) && Directory.Exists(Settings.lastFolder))
				LoadFolder(Settings.lastFolder, Settings.lastFile);
			else if (!string.IsNullOrEmpty(Settings.lastFile) && File.Exists(Settings.lastFile))
				LoadFile(Settings.lastFile);
		}
		catch (Exception e)
		{
			Debug.LogError("Could not restore last session: " + e.Message);
		}
	}

	void ClearWindows()
    {
		windows.Clear();
		windows.AddRange(staticWindows);
		AnimWindow = null;
		RenderWin = null;
		KeyframeWin = null;
		TextureFiles = null;
	}

	#region Camera

	public float DefaultCameraSize => defaultCameraSize;

	/// <summary>Applies the saved camera pan / size (pan is along the camera's right / up).</summary>
	public void ApplyCamera()
	{
		Transform t = sceneCamera.transform;
		Vector2 pan = Settings.hasCamera ? Settings.cameraPan : Vector2.zero;
		float size = Settings.hasCamera && Settings.cameraSize > 0f ? Settings.cameraSize : defaultCameraSize;
		t.position = defaultCameraPosition + t.right * pan.x + t.up * pan.y;
		sceneCamera.orthographicSize = size;
	}

	public void SetCamera(Vector2 pan, float size)
	{
		Settings.hasCamera = true;
		Settings.cameraPan = pan;
		Settings.cameraSize = Mathf.Max(0.01f, size);
		ViewerSettings.MarkDirty();
		ApplyCamera();
	}

	public void ResetCamera()
	{
		Settings.hasCamera = false;
		Settings.cameraPan = Vector2.zero;
		Settings.cameraSize = 0f;
		ViewerSettings.MarkDirty();
		ApplyCamera();
	}

	#endregion

	/// <summary>Moves the subject sideways (screen-right) relative to the model origin, which is the rotation axis.</summary>
	public void ApplySubjectOffset()
	{
		if (!model || !model.GroupsRoot)
			return;
		Transform parent = model.transform.parent;
		Vector3 axis = parent ? parent.right : Vector3.right;
		float sign = Vector3.Dot(sceneCamera.transform.right, axis) >= 0f ? 1f : -1f;
		model.GroupsRoot.localPosition = new Vector3(sign * (CurrentItem?.subjectOffsetX ?? 0f), 0f, 0f);
	}

	/// <summary>Model list labels: the item's display name if set, otherwise the file name.</summary>
	public void RefreshFileLabels()
	{
		if (files == null)
		{
			fileLabels = null;
			return;
		}
		fileLabels = files.Select(f =>
		{
			ItemSettings item = Settings.GetItem(Path.Combine(path, f), false);
			return item != null && !string.IsNullOrWhiteSpace(item.displayName) ? item.displayName : f;
		}).ToArray();
	}

	static string[] GetModelFiles(string folder)
	{
		return Directory.GetFiles(folder)
			.Where(p => Path.GetExtension(p) == "" && !Path.GetFileName(p).EndsWith("-"))
			.Select(Path.GetFileName)
			.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
			.ToArray();
	}

	/// <summary>Opens a folder; selects <paramref name="preferredFile"/> if it is in the folder, otherwise the first item.</summary>
	void LoadFolder(string folder, string preferredFile = null)
	{
		string[] found = GetModelFiles(folder);
		if (found.Length == 0)
		{
			Debug.LogWarning($"No model files in '{folder}'");
			return;
		}

		path = folder;
		files = found;
		RefreshFileLabels();
		Settings.lastFolder = folder;
		ViewerSettings.MarkDirty();

		int index = 0;
		if (!string.IsNullOrEmpty(preferredFile))
		{
			string name = Path.GetFileName(preferredFile);
			int i = Array.FindIndex(files, f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
			if (i >= 0)
				index = i;
		}
		SelectFile(index);
	}

	void SelectFile(int index)
	{
		if (files == null || files.Length == 0)
			return;

		// wrap around
		selectedPathIndex = ((index % files.Length) + files.Length) % files.Length;
		LoadFile(Path.Combine(path, files[selectedPathIndex]));
	}

	void LoadFile(string filePath)
	{
		PMModel loaded;
		try
		{
			loaded = PMModel.Load(filePath);
		}
		catch (Exception e)
		{
			Debug.LogError($"Could not load '{Path.GetFileName(filePath)}': {e.Message}");
			return;
		}

		CurrentFilePath = filePath;
		CurrentItem = Settings.GetItem(filePath);
		Settings.lastFile = filePath;
		ViewerSettings.MarkDirty();

		SetModel(loaded);
	}

	void OpenDialog()
	{
		using (Ookii.Dialogs.VistaFolderBrowserDialog dialog = new())
		{
			if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
				dialog.SelectedPath = path;

			if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
				LoadFolder(dialog.SelectedPath);
		}
	}

    void OpenFileDialog()
    {
        using (Ookii.Dialogs.VistaOpenFileDialog dialog = new())
        {
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
				string folder = Path.GetDirectoryName(dialog.FileName);
				string name = Path.GetFileName(dialog.FileName);

				// If the file is a regular model of its folder, open the folder too so the item list works
				if (GetModelFiles(folder).Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)))
					LoadFolder(folder, name);
				else
				{
					files = null;
					fileLabels = null;
					path = folder;
					Settings.lastFolder = string.Empty;
					LoadFile(dialog.FileName);
				}
            }
        }
    }

    void CloseModel()
	{
		if (model)
		{
			RenderWin?.Cancel();
			ClearWindows();
			Destroy(model.gameObject);
			model = null;
		}
	}

	void SetModel(PMModel m)
    {
		if (model)
			CloseModel();

		model = m;

		// keyframe edits saved for this model
		foreach (PM.Models.Animations.PMAnimation anim in model.Animations)
			anim.Overrides = CurrentItem?.GetAnim(anim.Name, false)?.overrides;

		if (CurrentItem != null)
		{
			CurrentItem.hiddenGroups ??= new();
			model.SetHiddenGroups(CurrentItem.hiddenGroups);

		}

		// read before the animation window picks its default (which would overwrite it)
		string savedAnimation = CurrentItem?.lastAnimation;

		AnimWindow = new AnimationWindow(this);
		if (!string.IsNullOrEmpty(savedAnimation))
			AnimWindow.SelectAnimation(savedAnimation);

		if (model.HasTextures)
		{
			try
			{
				TextureFiles = new ModelTextureFiles(model);
			}
			catch (Exception e)
			{
				Debug.LogError("Could not put the textures into the project: " + e.Message);
				TextureFiles = null;
			}
			new TextureWindow(this);
		}

		ApplySubjectOffset();
		RenderWin = new RenderWindow(this);
		KeyframeWin = new KeyframeWindow(this); // also hides parts for the whole model, so always present

		Debug.Log("Set model to " + model.Model.Header.modelName);
	}

	void DrawGizmos()
	{
		/*Matrix4x4 view = sceneCamera.worldToCameraMatrix;
		Matrix4x4 proj = sceneCamera.projectionMatrix;
		Matrix4x4 m = Matrix4x4.identity;

		//ImGuizmo.DrawGrid(ref view.m00, ref proj.m00, ref m.m00, 10f);

		if (model)
		{
			m = model.transform.localToWorldMatrix;
			if (ImGuizmo.Manipulate(ref view.m00, ref proj.m00, OPERATION.TRANSLATE, MODE.LOCAL, ref m.m00))
				model.transform.position = m.GetColumn(3);
			if (ImGuizmo.Manipulate(ref view.m00, ref proj.m00, OPERATION.ROTATE, MODE.LOCAL, ref m.m00))
				model.transform.rotation = m.rotation;
		}*/
	}

	void OnLayout(UImGui.UImGui obj)
	{
		ImGuizmo.SetRect(0f, 0f, Screen.width, Screen.height);
		DrawGizmos();

		ImGui.BeginMainMenuBar();
		if (ImGui.BeginMenu("File"))
		{
			if (ImGui.MenuItem("Open Folder", null, false, !IsRendering))
				OpenDialog();

            if (ImGui.MenuItem("Open File", null, false, !IsRendering))
                OpenFileDialog();

            if (ImGui.MenuItem("Close", null, false, !IsRendering))
				CloseModel();

			if (ImGui.MenuItem("Exit"))
			{
				Debug.Log("Exit");
				Application.Quit();
			}
            ImGui.EndMenu();

        }

		if (files != null && !IsRendering)
		{
            if (ImGui.ArrowButton("model_prev", ImGuiDir.Left))
                SelectFile(selectedPathIndex - 1);

			int comboIndex = selectedPathIndex;
            if (ImGui.Combo("##model", ref comboIndex, fileLabels, fileLabels.Length))
                SelectFile(comboIndex);

            if (ImGui.ArrowButton("model_next", ImGuiDir.Right))
                SelectFile(selectedPathIndex + 1);
        }
		else if (files != null)
			ImGui.TextDisabled(fileLabels[selectedPathIndex]);

        ImGui.EndMainMenuBar();

        ImGui.SetNextWindowPos(ImGui.GetWindowContentRegionMin() + new Vector2(5f, 5f), ImGuiCond.Once);
		if (ImGui.Begin("Scene Graph", ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
			GraphTree(rootTransform);
		ImGui.End();

		// iterate over a copy: windows may be added/removed while drawing (e.g. loading a model)
		foreach (ImWindow win in windows.ToArray())
			win.OnLayout();
	}

	void GraphTree(Transform parent)
    {
		for (int i = 0; i < parent.childCount; i++)
		{
			Transform child = parent.GetChild(i);
			string label = child.gameObject.name;

			if (child.childCount == 0)
			{
				ImGui.Indent();
				ImGui.Text(label);
				ImGui.Unindent();
			}
			else if (ImGui.TreeNode(label))
			{
				GraphTree(child);
				ImGui.TreePop();
			}
		}
	}

	void OnDisable()
	{
		UImGuiUtility.Layout -= OnLayout;
		ViewerSettings.Save();
	}
}

public class TextureWindow : ImWindow
{
	public int TextureIndex;

	public TextureWindow(MainGui m) : base(m)
    {
		Title = "Textures";
		Flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize;
	}

    public override void OnContent()
    {
		ImGui.Text($"Textures from '{Model.Model.Header.textureName}-'");

		if (ImGui.ArrowButton("texview_left", ImGuiDir.Left)) TextureIndex--;
		ImGui.SameLine();
		if (ImGui.ArrowButton("texview_right", ImGuiDir.Right)) TextureIndex++;
		ImGui.SameLine();

		TextureIndex = Mathf.Clamp(TextureIndex, 0, Model.Textures.Length - 1);
		ImGui.Text($"Texture {TextureIndex}/{Model.Textures.Length - 1}");

		ImGui.Text(Model.Model.Textures[TextureIndex].unk_c);

		Texture2D tex = Model.Textures[TextureIndex];
		ModelTextureFiles files = Main.TextureFiles;
		if (files != null && TextureIndex < files.Count)
		{
			ImGui.TextDisabled(files.AssetPath(TextureIndex));
			if (files.Modified[TextureIndex])
			{
				ImGui.SameLine();
				ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), "modified");
			}

			if (ImGui.Button("Replace..."))
			{
				using (Ookii.Dialogs.VistaOpenFileDialog dialog = new())
				{
					dialog.Filter = "PNG image (*.png)|*.png";
					if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
						files.Replace(TextureIndex, dialog.FileName);
				}
			}
			ImGui.SameLine();
			if (ImGui.Button("Edit"))
				files.OpenFile(TextureIndex);
			ImGui.SameLine();
			if (ImGui.Button("Folder"))
				files.OpenFolder();
			if (files.Modified[TextureIndex])
			{
				ImGui.SameLine();
				if (ImGui.Button("Reset"))
					files.Reset(TextureIndex);
			}
			int modified = files.ModifiedCount;
			if (modified > 0)
			{
				ImGui.SameLine();
				if (ImGui.Button($"Reset all ({modified})"))
					files.ResetAll();
			}
			ImGui.TextDisabled("Saving the PNG (e.g. in Photoshop) updates the model live");
			tex = Model.Textures[TextureIndex]; // may have been swapped above
		}

		if (ImGui.Button("Export Texture"))
		{
			using (Ookii.Dialogs.VistaSaveFileDialog dialog = new())
			{
				dialog.Filter = "PNG image (*.png)|*.png";
				dialog.DefaultExt = "png";
				dialog.AddExtension = true;
				dialog.FileName = $"Texture_{TextureIndex}.png";

				if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
					File.WriteAllBytes(dialog.FileName, tex.EncodeToPNG());
			}
		}

		ImGui.Image(UImGuiUtility.GetTextureId(tex), new Vector2(tex.width, tex.height));
	}
}
