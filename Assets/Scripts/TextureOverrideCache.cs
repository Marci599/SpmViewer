using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// PNG files used as per-keyframe texture replacements. Loaded once and reloaded when the file changes on disk.
/// </summary>
public static class TextureOverrideCache
{
	class Entry
	{
		public Texture2D Texture;
		public DateTime WriteTime;
	}

	static readonly Dictionary<string, Entry> entries = new(StringComparer.OrdinalIgnoreCase);
	static float nextPoll;

	/// <summary>The texture of a PNG file, or null if it can't be read.</summary>
	public static Texture2D Get(string path)
	{
		if (string.IsNullOrEmpty(path))
			return null;
		if (entries.TryGetValue(path, out Entry e))
			return e.Texture;

		e = new Entry();
		Load(path, e);
		entries[path] = e;
		return e.Texture;
	}

	static void Load(string path, Entry e)
	{
		try
		{
			if (!File.Exists(path))
			{
				e.Texture = null;
				e.WriteTime = default;
				return;
			}
			e.WriteTime = File.GetLastWriteTimeUtc(path);
			byte[] data = File.ReadAllBytes(path);
			if (e.Texture == null)
				e.Texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = Path.GetFileName(path) };
			if (!e.Texture.LoadImage(data))
				Debug.LogWarning("Could not read texture replacement: " + path);
		}
		catch (Exception ex)
		{
			Debug.LogWarning($"Could not load texture replacement '{path}': {ex.Message}");
		}
	}

	/// <summary>Reloads changed files (at most twice a second); true if any changed.</summary>
	public static bool Poll()
	{
		if (Time.unscaledTime < nextPoll || entries.Count == 0)
			return false;
		nextPoll = Time.unscaledTime + 0.5f;

		bool changed = false;
		foreach (KeyValuePair<string, Entry> pair in entries)
		{
			DateTime time = File.Exists(pair.Key) ? File.GetLastWriteTimeUtc(pair.Key) : default;
			if (time != pair.Value.WriteTime)
			{
				Load(pair.Key, pair.Value);
				changed = true;
			}
		}
		return changed;
	}
}
