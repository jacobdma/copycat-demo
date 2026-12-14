using UnityEditor;

namespace Asl.Editor
{
    /// <summary>
    /// Import settings for the copycat UI images from Figma: full-quality textures with clean transparent edges.
    /// The Figma exports are 3x, so mipmaps keep them smooth when the window is small.
    /// </summary>
    sealed class CopycatImport : AssetPostprocessor
    {
        const string Folder = "Assets/Resources/ASL/UI/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder))
                return;

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
