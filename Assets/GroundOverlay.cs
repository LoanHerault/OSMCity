using System.Collections.Generic;
using UnityEngine;

//Draw order of the flat layers lying on the terrain, bottom to top. Each layer is drawn with a depth offset
//(see Resources/Shaders/GroundOverlay.shader) rather than only a small height clearance, so that overlapping
//layers don't z-fight once the camera is far away
public enum GroundLayer
{
    Terrain = 0, Green = 1, Woodland = 2, Water = 3, Waterway = 4, Road = 5
}

public static class GroundOverlay
{

    //sub-layers inside one layer (e.g. a garden inside a park): depth steps reserved per layer
    public const int SubLayers = 4;

    private static Shader shader;
    private static bool shaderSearched;
    private static readonly Dictionary<(Material, int), Material> cache = new Dictionary<(Material, int), Material>();

    //depth offset units of a layer/sub-layer - must match the hard-coded Offset in RoadShader.shader for roads
    public static int OffsetUnits(GroundLayer layer, int subLayer = 0)
    {
        return -(SubLayers * (int)layer + Mathf.Clamp(subLayer, 0, SubLayers - 1));
    }

    //a copy of a Standard material drawn with the given layer's depth offset, shared by every object of that
    //layer (one material per source/layer pair, not per object). Materials using another shader (e.g. the road
    //shader, which has its own offset) are returned unchanged
    public static Material Get(Material src, GroundLayer layer, int subLayer = 0)
    {
        if (src == null || src.shader == null || src.shader.name != "Standard")
            return src;
        if (!shaderSearched)
        {
            shader = Shader.Find("OSMCity/GroundOverlay");
            shaderSearched = true;
            if (shader == null)
                Debug.LogWarning("GroundOverlay shader not found - ground layers may z-fight at a distance");
        }
        if (shader == null)
            return src;
        int units = OffsetUnits(layer, subLayer);
        if (cache.TryGetValue((src, units), out Material mat) && mat != null)
            return mat;
        mat = new Material(shader)
        {
            // same name as the source: Highway compares material names to detect Inspector edits
            name = src.name,
            color = src.color,
            mainTexture = src.mainTexture,
            mainTextureScale = src.mainTextureScale,
            mainTextureOffset = src.mainTextureOffset,
        };
        if (src.HasProperty("_Glossiness"))
            mat.SetFloat("_Glossiness", src.GetFloat("_Glossiness"));
        if (src.HasProperty("_Metallic"))
            mat.SetFloat("_Metallic", src.GetFloat("_Metallic"));
        mat.SetFloat("_OffsetFactor", -1f);
        mat.SetFloat("_OffsetUnits", units);
        cache[(src, units)] = mat;
        return mat;
    }

}
