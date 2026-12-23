using UnityEditor;
using UnityEngine;

/// <summary>
/// Import settings for the model textures the viewer writes to Assets/LoadedTextures:
/// pixel exact (no compression, no mipmaps, no resizing, point filtering) and readable, so they look like in game.
/// </summary>
public class LoadedTextureImporter : AssetPostprocessor
{
	void OnPreprocessTexture()
	{
		if (!assetPath.StartsWith("Assets/" + ModelTextureFiles.RootFolderName + "/"))
			return;

		TextureImporter importer = (TextureImporter)assetImporter;
		importer.textureType = TextureImporterType.Default;
		importer.mipmapEnabled = false;
		importer.filterMode = FilterMode.Point;
		importer.wrapMode = TextureWrapMode.Repeat;
		importer.textureCompression = TextureImporterCompression.Uncompressed;
		importer.npotScale = TextureImporterNPOTScale.None;
		importer.maxTextureSize = 8192;
		importer.alphaIsTransparency = false;
		importer.isReadable = true;
	}
}
