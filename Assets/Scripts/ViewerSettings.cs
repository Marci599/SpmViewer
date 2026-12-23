using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// Persistent viewer state (last folder / item, export folder, camera, per-item render and animation settings).
/// Stored as JSON in Application.persistentDataPath.
/// </summary>
[Serializable]
public class ViewerSettings
{
	public string lastFolder = string.Empty;
	public string lastFile = string.Empty;
	public string exportFolder = string.Empty;
	public bool showRenderRect = true;
	public bool autoPlay = true;
	public bool showCenterLine = true;
	public bool fitCentered;

	/// <summary>Render scale shared by every model (0 = not set yet), so look-alike models export at the same size.</summary>
	public float pixelsPerUnit;

	/// <summary>Resolution multiplier (relative to the screen) used for the initial/default render scale.</summary>
	public float defaultQuality = 2f;

	// camera (pan is in camera right/up units relative to the scene's default camera position)
	public bool hasCamera;
	public Vector2 cameraPan;
	public float cameraSize;

	public List<ItemSettings> items = new();

	public static ViewerSettings Current { get; private set; }
	public static string FilePath => Path.Combine(Application.persistentDataPath, "SpmViewerSettings.json");

	static bool dirty;
	static float lastSaveTime;

	public static ViewerSettings Load()
	{
		ViewerSettings settings = null;
		try
		{
			if (File.Exists(FilePath))
				settings = JsonUtility.FromJson<ViewerSettings>(File.ReadAllText(FilePath));
		}
		catch (Exception e)
		{
			Debug.LogWarning("Could not read settings: " + e.Message);
		}

		settings ??= new ViewerSettings();
		settings.items ??= new List<ItemSettings>();
		foreach (ItemSettings item in settings.items)
			item.Migrate();

		Current = settings;
		return settings;
	}

	public static void MarkDirty() => dirty = true;

	/// <summary>Call every frame; writes at most once per second.</summary>
	public static void SaveIfDirty()
	{
		if (dirty && Time.unscaledTime - lastSaveTime > 1f)
			Save();
	}

	public static void Save()
	{
		if (Current == null)
			return;
		try
		{
			File.WriteAllText(FilePath, JsonUtility.ToJson(Current, true));
			dirty = false;
			lastSaveTime = Time.unscaledTime;
		}
		catch (Exception e)
		{
			Debug.LogWarning("Could not save settings: " + e.Message);
		}
	}

	public static string NormalizePath(string path)
	{
		if (string.IsNullOrEmpty(path))
			return string.Empty;
		try { path = Path.GetFullPath(path); } catch { }
		return path.Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
	}

	public ItemSettings GetItem(string filePath, bool create = true)
	{
		string key = NormalizePath(filePath);
		foreach (ItemSettings item in items)
			if (item.key == key)
				return item;

		if (!create)
			return null;

		ItemSettings newItem = new() { key = key };
		items.Add(newItem);
		MarkDirty();
		return newItem;
	}
}

/// <summary>Old format (display names only) – kept so older settings files still load.</summary>
[Serializable]
public class AnimDisplayName
{
	public string animation;
	public string displayName;
}

/// <summary>A user edit of one group at one keyframe of an animation. Values are absolute.</summary>
[Serializable]
public class KeyframeOverride
{
	public int keyframe;
	public int group;

	public bool hasVisible;
	public bool visible;
	public bool hasPosition;
	public Vector3 position;
	public bool hasScale;
	public Vector3 scale;
	public bool hasRotation;
	public Vector3 rotation; // degrees (Maya XYZ euler)

	// Set by world space edits: the model space value is held between two such keyframes (no wobble from the parents)
	public bool hasWorldPosition;
	public Vector3 worldPosition;
	public bool hasWorldRotation;
	public Vector3 worldRotation; // degrees, model space XYZ euler

	public bool IsEmpty => !hasVisible && !hasPosition && !hasScale && !hasRotation;
}

[Serializable]
public class SkinBinding
{
	public int skin;   // group with the skinned mesh
	public int start;  // part the start of the mesh stays attached to
	public int end;    // part the end of the mesh stays attached to
	public bool enabled = true;

	// where on the parts the mesh attaches (in the part's local space; 0 = the part's origin)
	public Vector3 startOffset;
	public Vector3 endOffset;

	// the mesh's own start / end point: a vertex (follows the mesh's animation) plus an offset in the mesh's space
	public int startSub, endSub;
	public int startVertex = -1, endVertex = -1;
	public Vector3 startVertexOffset, endVertexOffset;
}

[Serializable]
public class TextureOverride
{
	public int keyframe;
	public int group = -1; // model part whose meshes get the texture
	public string path;    // any PNG file
}

[Serializable]
public class AnimSettings
{
	public const float DefaultFrameRate = 60f;
	public const float DefaultTurnLength = 18f;

	public string animation;
	public string displayName = string.Empty;
	public float frameRate = DefaultFrameRate;
	public bool skipFirstFrame; // legacy, migrated into disabledRanges
	public bool endWithRotate;

	/// <summary>Length of the end turn: animation time units (frames at 60 fps) per 180 degrees.</summary>
	public float turnLength = DefaultTurnLength;

	/// <summary>Spin continuously during the animation (one full turn is exported).</summary>
	public bool constantSpin;

	/// <summary>Spin around the viewing axis (image always fully visible) instead of turning like paper.</summary>
	public bool spinFacingCamera;
	public float spinPivotY; // height of the camera-facing spin's centre (model units)
	public bool spinReverse;  // spin the other way round

	/// <summary>Animation time the end turn finishes on (set by the user); otherwise the last used frame.</summary>
	public bool hasTurnEnd;
	public float turnEnd;
	public List<KeyframeOverride> overrides = new();

	/// <summary>Skinned meshes (e.g. arms) attached to two parts in this animation.</summary>
	public List<SkinBinding> skinBindings = new();

	/// <summary>Textures replaced by a PNG file at specific keyframes (held until the next keyframe).</summary>
	public List<TextureOverride> textureOverrides = new();

	public List<float> disabledTimes = new(); // legacy, migrated into disabledRanges

	/// <summary>
	/// Frames left out of preview / export, stored as animation time ranges [x, y) so they survive frame rate
	/// changes: at any frame rate every frame inside a range is disabled (no enabled gaps appear).
	/// </summary>
	public List<Vector2> disabledRanges = new();

	public float FrameRate => frameRate > 0f ? frameRate : DefaultFrameRate;
	public float TurnLength => turnLength >= 1f ? turnLength : DefaultTurnLength;
}

[Serializable]
public class ItemSettings
{
	public string key;                       // normalized full path of the model file
	public string displayName = string.Empty; // overrides the model name in export paths and the model list
	public string lastAnimation = string.Empty;

	// Render rectangle in camera-plane coordinates (x = camera right, y = camera up, world units)
	public bool hasRenderRect;
	public Vector2 rectMin;
	public Vector2 rectSize;
	public float pixelsPerUnit = 32f; // legacy per-model scale; only used to seed the shared scale once

	/// <summary>Moves the subject sideways relative to its rotation axis (screen-right, world units).</summary>
	public float subjectOffsetX;

	public List<SkinBinding> skinBindings = new(); // legacy (now per animation), unused
	public bool skinBindingsDetected;

	/// <summary>Groups (by index) hidden in every animation and frame of this model.</summary>
	public List<int> hiddenGroups = new();

	public List<AnimSettings> animations = new();
	public List<AnimDisplayName> animationNames = new(); // legacy, migrated into 'animations'

	public void Migrate()
	{
		animations ??= new List<AnimSettings>();
		if (animationNames != null && animationNames.Count > 0)
		{
			foreach (AnimDisplayName n in animationNames)
				GetAnim(n.animation).displayName = n.displayName;
			animationNames.Clear();
			ViewerSettings.MarkDirty();
		}
		foreach (AnimSettings a in animations)
		{
			a.overrides ??= new List<KeyframeOverride>();
			a.disabledTimes ??= new List<float>();
			a.disabledRanges ??= new List<Vector2>();
			if (a.skipFirstFrame)
			{
				if (!a.disabledTimes.Contains(0f))
					a.disabledTimes.Add(0f);
				a.skipFirstFrame = false;
			}
			if (a.disabledTimes.Count > 0)
			{
				// single disabled frames -> ranges one frame wide at the animation's frame rate
				float step = a.FrameRate / AnimSettings.DefaultFrameRate;
				foreach (float t in a.disabledTimes)
					PM.Models.Animations.PMAnimator.SetFrameDisabled(a.disabledRanges, Mathf.RoundToInt(t / step), step, true);
				a.disabledTimes.Clear();
				ViewerSettings.MarkDirty();
			}
		}
	}

	public AnimSettings GetAnim(string animation, bool create = true)
	{
		animations ??= new List<AnimSettings>();
		AnimSettings found = animations.Find(a => a.animation == animation);
		if (found != null || !create)
			return found;

		found = new AnimSettings { animation = animation };
		animations.Add(found);
		ViewerSettings.MarkDirty();
		return found;
	}

	public string GetAnimDisplayName(string animation) => GetAnim(animation, false)?.displayName ?? string.Empty;

	public void SetAnimDisplayName(string animation, string displayName)
	{
		GetAnim(animation).displayName = string.IsNullOrWhiteSpace(displayName) ? string.Empty : displayName;
		ViewerSettings.MarkDirty();
	}
}
