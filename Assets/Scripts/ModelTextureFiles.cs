using PM.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>
/// Puts every texture of the loaded model into the project as a PNG
/// (Assets/LoadedTextures/&lt;texture file&gt;/&lt;texture file&gt;--&lt;index&gt;.png) and makes the model use those files.
/// In the Unity Editor the model references the imported texture assets; in a build the PNGs are loaded directly.
/// Saving a PNG (e.g. from Photoshop) updates the model live; Reset writes the original texture back.
/// </summary>
public class ModelTextureFiles
{
	public const string RootFolderName = "LoadedTextures";
	const float PollInterval = 0.5f;

	readonly PMModel model;
	readonly byte[][] original;      // decoded original textures as PNG
	readonly DateTime[] fileTimes;
	float nextPoll;

	public readonly string Folder;
	public readonly string[] Files;
	public readonly bool[] Modified;

	public int Count => Files.Length;
	public int ModifiedCount => Modified.Count(m => m);

	public static string RootFolder => Path.Combine(Application.dataPath, RootFolderName);

	public ModelTextureFiles(PMModel model)
	{
		this.model = model;
		string textureName = SafeName(model.Model.Header.textureName);
		Folder = Path.Combine(RootFolder, textureName);
		Directory.CreateDirectory(Folder);

		int n = model.Textures.Length;
		Files = new string[n];
		original = new byte[n][];
		fileTimes = new DateTime[n];
		Modified = new bool[n];

		// Files are named by the image index inside the TPL, not by the model's texture slot:
		// several models can share one TPL but use its images in a different order / subset.
		// '.verified' lists the TPL images whose file was written with this naming; files from the
		// earlier per-slot naming are checked once (and backed up if they differ before being reset).
		string verifiedPath = Path.Combine(Folder, ".verified");
		HashSet<uint> verified = new();
		if (File.Exists(verifiedPath))
			foreach (string line in File.ReadAllLines(verifiedPath))
				if (uint.TryParse(line.Trim(), out uint v))
					verified.Add(v);
		bool verifiedChanged = false;

		List<string> created = new();
		for (int i = 0; i < n; i++)
		{
			uint tplIndex = model.Model.Textures[i].tplIndex;
			Files[i] = Path.Combine(Folder, $"{textureName}--{tplIndex}.png");
			original[i] = model.Textures[i].EncodeToPNG();

			if (!File.Exists(Files[i]))
			{
				File.WriteAllBytes(Files[i], original[i]);
				created.Add(Files[i]);
			}
			else if (!verified.Contains(tplIndex) && !File.ReadAllBytes(Files[i]).SequenceEqual(original[i]))
			{
				// written by the old naming (possibly another model's image): keep a copy, then reset
				string backupFolder = Path.Combine(Path.GetDirectoryName(Application.dataPath), RootFolderName + "_backup", textureName);
				Directory.CreateDirectory(backupFolder);
				File.Copy(Files[i], Path.Combine(backupFolder, Path.GetFileName(Files[i])), true);
				File.WriteAllBytes(Files[i], original[i]);
				created.Add(Files[i]);
			}

			if (verified.Add(tplIndex))
				verifiedChanged = true;
		}
		if (verifiedChanged)
			File.WriteAllLines(verifiedPath, verified.OrderBy(v => v).Select(v => v.ToString()));

		ImportIntoEditor(created.Distinct().ToList());
		for (int i = 0; i < n; i++)
			Reload(i, importAsset: false);
		model.UpdateVisual(); // materials pick up the referenced textures
	}

	public static string SafeName(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return "texture";
		char[] invalid = Path.GetInvalidFileNameChars();
		string safe = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ', '-');
		return safe.Length == 0 ? "texture" : safe;
	}

	public string AssetPath(int i) => "Assets" + Files[i].Substring(Application.dataPath.Length).Replace('\\', '/');

	/// <summary>Call every frame: reloads textures whose PNG changed on disk (and recreates deleted ones).</summary>
	public void Poll()
	{
		if (Time.unscaledTime < nextPoll)
			return;
		nextPoll = Time.unscaledTime + PollInterval;

		bool changed = false;
		for (int i = 0; i < Files.Length; i++)
		{
			try
			{
				if (!File.Exists(Files[i]))
				{
					File.WriteAllBytes(Files[i], original[i]); // deleted -> back to original
					Reload(i, true);
					changed = true;
				}
				else if (File.GetLastWriteTimeUtc(Files[i]) != fileTimes[i])
				{
					Reload(i, true);
					changed = true;
				}
			}
			catch (IOException)
			{
				// file still being written; try again next poll
			}
		}
		if (changed)
			model.UpdateVisual();
	}

	/// <summary>Copies a PNG over texture <paramref name="i"/>.</summary>
	public void Replace(int i, string sourcePng)
	{
		File.Copy(sourcePng, Files[i], true);
		Reload(i, true);
		model.UpdateVisual();
	}

	public void Reset(int i)
	{
		File.WriteAllBytes(Files[i], original[i]);
		Reload(i, true);
		model.UpdateVisual();
	}

	public void ResetAll()
	{
		for (int i = 0; i < Files.Length; i++)
			if (Modified[i])
			{
				File.WriteAllBytes(Files[i], original[i]);
				Reload(i, true);
			}
		model.UpdateVisual();
	}

	public void OpenFile(int i) => Application.OpenURL("file:///" + Files[i].Replace('\\', '/'));
	public void OpenFolder() => Application.OpenURL("file:///" + Folder.Replace('\\', '/'));

	/// <summary>Points the model's texture <paramref name="i"/> at the file (the imported asset in the Editor).</summary>
	void Reload(int i, bool importAsset)
	{
		fileTimes[i] = File.GetLastWriteTimeUtc(Files[i]);
		byte[] bytes = File.ReadAllBytes(Files[i]);
		Modified[i] = !bytes.SequenceEqual(original[i]);

#if UNITY_EDITOR
		if (importAsset)
			UnityEditor.AssetDatabase.ImportAsset(AssetPath(i), UnityEditor.ImportAssetOptions.ForceUpdate);
		Texture2D asset = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(AssetPath(i));
		if (asset != null)
		{
			if (model.Textures[i] != asset)
			{
				// replace the runtime-decoded texture by the asset (reimports update the asset in place)
				if (model.Textures[i] != null && !UnityEditor.AssetDatabase.Contains(model.Textures[i]))
					UnityEngine.Object.Destroy(model.Textures[i]);
				model.Textures[i] = asset;
			}
			return;
		}
#endif
		// build (or the asset could not be imported): load the PNG into the runtime texture
		Texture2D tex = model.Textures[i];
#if UNITY_EDITOR
		if (UnityEditor.AssetDatabase.Contains(tex))
		{
			tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
			model.Textures[i] = tex;
		}
#endif
		if (tex.LoadImage(bytes, false))
			tex.filterMode = FilterMode.Point;
		else
			Debug.LogWarning($"Could not read '{Files[i]}' as an image");
	}

	static void ImportIntoEditor(List<string> files)
	{
#if UNITY_EDITOR
		if (files.Count == 0)
			return;
		UnityEditor.AssetDatabase.StartAssetEditing();
		try
		{
			foreach (string f in files)
				UnityEditor.AssetDatabase.ImportAsset("Assets" + f.Substring(Application.dataPath.Length).Replace('\\', '/'));
		}
		finally
		{
			UnityEditor.AssetDatabase.StopAssetEditing();
		}
#endif
	}
}
