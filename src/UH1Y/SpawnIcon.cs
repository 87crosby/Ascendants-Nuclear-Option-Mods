using System.IO;
using UnityEngine;

namespace UH1Y
{
    // Both AircraftSelectionButton and the map copy mapIcon on initialization.
    // Keep the stock helicopter's map scale and shared HUD relation markers.
    internal static class SpawnIcon
    {
        internal static Sprite Create()
        {
            using var stream = typeof(SpawnIcon).Assembly.GetManifestResourceStream("UH1Y.SpawnIcon")
                ?? throw new InvalidDataException("Missing UH1Y.SpawnIcon");
            using var reader = new BinaryReader(stream);
            var pixels = reader.ReadBytes((int)stream.Length);
            var texture = new Texture2D(256, 256, TextureFormat.RGBA32, true)
            {
                name = "UH1Y_mapIcon",
                hideFlags = HideFlags.DontUnloadUnusedAsset,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            if (!ImageConversion.LoadImage(texture, pixels, false) || texture.width != 256 || texture.height != 256)
            {
                Object.Destroy(texture);
                throw new InvalidDataException("Invalid UH1Y.SpawnIcon");
            }
            texture.Apply(true, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 256, 256), new Vector2(.5f, .5f),
                                       100f, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return sprite;
        }
    }
}
