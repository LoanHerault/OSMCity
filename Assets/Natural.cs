using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;
using UnityEngine.UI;

public enum NaturalKind
{
    None, Water, Green, Woodland, Waterway
}

//A natural (or natural-looking) feature: a water area (lake, pond, reservoir...), a green area (park, grass,
//meadow...), a woodland, or a waterway (river, stream, canal...). Areas are flat meshes lying just above the
//terrain - including multipolygon relations with holes (a lake's islands) - and waterways are ribbons along
//their centerline, like highways.
public class Natural : CityObject
{

    [Header("Natural attributes")]
    public NaturalKind kind;
    [Tooltip("The OSM tag value this object was classified from (water, wood, park, river...)")]
    public string naturalType;
    [Tooltip("Width of a waterway, must be strictly positive")]
    [Min(0f)]
    [Delayed]
    public float waterwayWidth = 2f;

    private float prevWaterwayWidth = 2f;
    //stacked just above the terrain and below roads (Highway's own clearance is 0.02): green areas, woods, then
    //water on top of them (a pond in a park), then waterways over all. These millimeters only order the layers
    //up close - at a distance the depth buffer can't resolve them, and the order comes from each layer's depth
    //offset instead (see GroundOverlay)
    private const float GreenClearance = .005f, WoodlandClearance = .0075f, WaterClearance = .01f, WaterwayClearance = .015f;

    private static readonly Dictionary<string, NaturalKind> NaturalTagKinds = new Dictionary<string, NaturalKind>
    {
        { "water", NaturalKind.Water }, { "bay", NaturalKind.Water },
        { "wood", NaturalKind.Woodland }, { "scrub", NaturalKind.Woodland },
        { "grassland", NaturalKind.Green }, { "heath", NaturalKind.Green }, { "wetland", NaturalKind.Green }, { "fell", NaturalKind.Green },
    };
    private static readonly Dictionary<string, NaturalKind> LanduseTagKinds = new Dictionary<string, NaturalKind>
    {
        { "reservoir", NaturalKind.Water }, { "basin", NaturalKind.Water },
        { "forest", NaturalKind.Woodland },
        { "grass", NaturalKind.Green }, { "meadow", NaturalKind.Green }, { "village_green", NaturalKind.Green }, { "recreation_ground", NaturalKind.Green },
        { "allotments", NaturalKind.Green }, { "orchard", NaturalKind.Green }, { "vineyard", NaturalKind.Green }, { "flowerbed", NaturalKind.Green },
        { "farmland", NaturalKind.Green }, { "greenfield", NaturalKind.Green },
    };
    private static readonly Dictionary<string, NaturalKind> LeisureTagKinds = new Dictionary<string, NaturalKind>
    {
        { "park", NaturalKind.Green }, { "garden", NaturalKind.Green }, { "golf_course", NaturalKind.Green }, { "dog_park", NaturalKind.Green },
        { "swimming_pool", NaturalKind.Water },
    };
    //waterway=* values drawn as a ribbon along the way, with their default width (m) when untagged
    private static readonly Dictionary<string, float> WaterwayWidths = new Dictionary<string, float>
    {
        { "river", 8f }, { "canal", 6f }, { "tidal_channel", 3f }, { "stream", 2f }, { "ditch", 1f }, { "drain", 1f },
    };

    //flat ground-level surfaces: the terrain's own collider already covers them
    protected override bool UseMeshCollider => false;

    //what (if anything) a set of OSM tags describes, and the tag value that decided it. Water wins over
    //green (natural=water + leisure=park is a pond), and waterway=riverbank/dock are areas, not lines
    public static NaturalKind Classify(IReadOnlyDictionary<string, string> tags, out string type)
    {
        type = null;
        if (tags == null)
            return NaturalKind.None;
        if (tags.TryGetValue("waterway", out string waterway))
        {
            type = waterway;
            if (waterway == "riverbank" || waterway == "dock")
                return NaturalKind.Water;
            if (WaterwayWidths.ContainsKey(waterway))
                return NaturalKind.Waterway;
        }
        NaturalKind best = NaturalKind.None;
        foreach (var (key, kinds) in new[] { ("natural", NaturalTagKinds), ("landuse", LanduseTagKinds), ("leisure", LeisureTagKinds) })
        {
            if (tags.TryGetValue(key, out string value) && kinds.TryGetValue(value, out NaturalKind kind) && (best == NaturalKind.None || kind == NaturalKind.Water))
            {
                best = kind;
                type = value;
            }
        }
        if (best == NaturalKind.None)
            type = null;
        return best;
    }

    public float WaterwayWidth
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("width", out string strWidth)
                && float.TryParse(strWidth.Replace("m", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float w) && w > 0f)
                waterwayWidth = w;
            else if (naturalType != null && WaterwayWidths.TryGetValue(naturalType, out float defaultWidth))
                waterwayWidth = defaultWidth;
            return waterwayWidth;
        }
    }

    void Start()
    {
        transform.position = Barycenter ?? Vector3.zero;

        trueMiscellaneous = GetMiscellaneous();
        miscellaneous = trueMiscellaneous;
        trueNodePositions = GetNodePositionsText();
        nodePositions = trueNodePositions;

        kind = Classify(osmObj.Element.Tags, out naturalType);
        material = kind switch
        {
            NaturalKind.Water or NaturalKind.Waterway => NaturalLoader.WaterMat,
            NaturalKind.Woodland => NaturalLoader.WoodlandMat,
            _ => NaturalLoader.GreenMat,
        };
        prevMat = material;
        if (kind == NaturalKind.Waterway)
            prevWaterwayWidth = WaterwayWidth;

        BuildMesh();

        IsMeshCreated = true;
        // initialisation des champs
        _ = Name; _ = Source; _ = Elevation;
    }

    void Update()
    {
        //teste la validité des entrées
        if (waterwayWidth <= 0f)
            waterwayWidth = prevWaterwayWidth;
        if (nodePositions != trueNodePositions)
            nodePositions = trueNodePositions;
        if (miscellaneous != trueMiscellaneous)
            miscellaneous = trueMiscellaneous;

        //met à jour la texture si besoin
        if (material != null && material != prevMat)
        {
            ApplyMaterial();
            prevMat = material;
        }
        //met à jour la largeur d'un cours d'eau
        if (kind == NaturalKind.Waterway && waterwayWidth != prevWaterwayWidth)
        {
            if (cityObj != null)
                Destroy(cityObj);
            BuildMesh();
            prevWaterwayWidth = waterwayWidth;
        }

        // nothing above changes on its own: run once after Start, then sleep until OnValidate (an Inspector
        // edit) re-enables this - avoids one Update per natural object every frame
        enabled = false;
    }

    // called by the Editor when a field of this component is edited in the Inspector
    void OnValidate()
    {
        enabled = true;
    }

    private void BuildMesh()
    {
        if (osmObj.Element.Type == OsmGeoType.Relation)
            mesh = CreateMultiPolygonMesh((Relation)osmObj.Element);
        else if (osmObj.Element.Type == OsmGeoType.Way)
            mesh = kind == NaturalKind.Waterway ? CreateWaterwayMesh() : CreateAreaMesh();
        if (mesh == null)
        {
            IsVisible = false;
            return;
        }
        IsVisible = true;
        cityObj = mesh.gameObject;
        cityObj.name = "Natural ID = " + osmObj.Element.Id;
        cityObj.hideFlags = HideFlags.NotEditable;
        AddMeshCollider();
        AddObjInfos();
    }

    private ProBuilderMesh CreateWaterwayMesh()
    {
        Vector3[] pos = GetNodePositions(osmObj.SubNodes);
        if (pos == null || pos.Length < 2)
            return null;
        // GetNodePositions drops a closed way's repeated closing node - put it back so the ribbon closes
        Node[] subNodes = osmObj.SubNodes;
        bool closed = pos.Length > 2 && subNodes[0].Id == subNodes[subNodes.Length - 1].Id;
        if (closed)
            pos = pos.Append(pos[0]).ToArray();
        return BuildRibbonMesh(pos, waterwayWidth, closed, WaterwayClearance);
    }

    //a closed way bounding a surface; an unclosed one (broken data) has no inside to fill
    private ProBuilderMesh CreateAreaMesh()
    {
        Node[] subNodes = osmObj.SubNodes;
        if (subNodes == null || subNodes.Length < 4 || subNodes[0].Id != subNodes[subNodes.Length - 1].Id)
            return null;
        Vector3[] pos = GetNodePositions(subNodes);
        return pos == null || pos.Length < 3 ? null : CreateFlatMesh(new List<Vector3>(pos), null);
    }

    //outer/inner member ways are joined into rings, each inner ring becomes a hole of the outer ring that
    //contains it, and each outer ring is filled separately (then merged into one mesh)
    private ProBuilderMesh CreateMultiPolygonMesh(Relation relation)
    {
        Dictionary<long, Node> nodesById = new Dictionary<long, Node>();
        foreach (Node node in osmObj.SubNodes)
        {
            if (node.Id.HasValue)
                nodesById[node.Id.Value] = node;
        }
        Dictionary<long, Way> waysById = new Dictionary<long, Way>();
        foreach (Way way in osmObj.SubWays)
        {
            if (way.Id.HasValue)
                waysById[way.Id.Value] = way;
        }
        List<Way> outerWays = new List<Way>(), innerWays = new List<Way>();
        foreach (RelationMember member in relation.Members)
        {
            if (member.Type != OsmGeoType.Way || !waysById.TryGetValue(member.Id, out Way way))
                continue;
            if (member.Role == "inner")
                innerWays.Add(way);
            else if (string.IsNullOrEmpty(member.Role) || member.Role == "outer")
                outerWays.Add(way);
        }

        List<List<Vector3>> outers = ToPositions(AssembleRings(outerWays, nodesById));
        List<List<Vector3>> inners = ToPositions(AssembleRings(innerWays, nodesById));
        List<ProBuilderMesh> parts = new List<ProBuilderMesh>();
        foreach (List<Vector3> outer in outers)
        {
            List<IList<Vector3>> holes = inners.Where(inner => IsInsideGround(inner[0], outer)).Cast<IList<Vector3>>().ToList();
            ProBuilderMesh part = CreateFlatMesh(outer, holes);
            if (part != null)
                parts.Add(part);
        }
        if (parts.Count == 0)
            return null;
        if (parts.Count > 1)
        {
            // Combine merges everything into its target (one of the meshes being merged) in place
            CombineMeshes.Combine(parts, parts[0]);
            for (int i = 1; i < parts.Count; i++)
                Destroy(parts[i].gameObject);
        }
        return parts[0];
    }

    private List<List<Vector3>> ToPositions(List<List<Node>> rings)
    {
        List<List<Vector3>> result = new List<List<Vector3>>(rings.Count);
        foreach (List<Node> ring in rings)
        {
            Vector3[] pos = GetNodePositions(ring.ToArray());
            if (pos != null && pos.Length >= 3)
                result.Add(new List<Vector3>(pos));
        }
        return result;
    }

    //a single flat face (no extrusion: nothing is ever seen from below the terrain), lifted by this kind's
    //clearance. Near-collinear vertices are dropped first - they're common on traced shorelines and are a
    //known trigger for ProBuilder's triangulator failing
    private ProBuilderMesh CreateFlatMesh(List<Vector3> outer, IList<IList<Vector3>> holes)
    {
        Main main = osmObj.Loader.Main;
        float tol = .01f * Mathf.Min(main.xMeterScale, main.zMeterScale);
        List<Vector3> ring = RemoveNearCollinearPoints(outer, tol);
        if (ring.Count < 3)
            return null;
        List<IList<Vector3>> cleanHoles = holes?.Select(h => (IList<Vector3>)RemoveNearCollinearPoints(h, tol)).Where(h => h.Count >= 3).ToList();

        ProBuilderMesh flat = new GameObject().AddComponent<ProBuilderMesh>();
        if (!CreateShapeWithHoles(flat, ring, cleanHoles, 0f).ToBool())
        {
            Destroy(flat.gameObject);
            return null;
        }
        float clearance = kind switch
        {
            NaturalKind.Water => WaterClearance,
            NaturalKind.Woodland => WoodlandClearance,
            _ => GreenClearance,
        };
        flat.transform.position += new Vector3(0f, clearance, 0f);
        return flat;
    }

    private void ApplyMaterial()
    {
        if (cityObj == null || material == null)
            return;
        MeshRenderer renderer = cityObj.GetComponent<MeshRenderer>();
        // shared, not renderer.material: one material instance per lake/park would be pure memory overhead.
        // The depth-offset copy (GroundOverlay) is shared too, per layer and sub-layer
        renderer.sharedMaterial = GroundOverlay.Get(material, Layer, SubLayer(renderer.bounds));
        // a flat face lying on the terrain only casts shadow acne onto it
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private GroundLayer Layer => kind switch
    {
        NaturalKind.Water => GroundLayer.Water,
        NaturalKind.Waterway => GroundLayer.Waterway,
        NaturalKind.Woodland => GroundLayer.Woodland,
        _ => GroundLayer.Green,
    };

    //overlapping areas of the same layer (a garden inside a park, a pond inside a lake's basin...): the smaller
    //one is drawn on top. Bounding-box area in square meters, bucketed into GroundOverlay.SubLayers steps
    private int SubLayer(Bounds bounds)
    {
        float area = bounds.size.x / osmObj.Loader.Main.xMeterScale * bounds.size.z / osmObj.Loader.Main.zMeterScale;
        if (area > 1e6f)    // > 1 km²: lakes, forests
            return 0;
        if (area > 5e4f)    // > 5 ha: large parks
            return 1;
        if (area > 2e3f)
            return 2;
        return 3;
    }

    private void AddObjInfos()
    {
        ApplyMaterial();
        // debug only (Main.addDebugText) - see Highway.AddObjInfos
        if (osmObj.Loader.Main.addDebugText)
        {
            Text t = cityObj.AddComponent<Text>();
            t.text = trueNodePositions ?? GetNodePositionsText();
        }
        if (osmObj.Loader.Main.hideMeshInHierarchy)
            cityObj.hideFlags |= HideFlags.HideInHierarchy;
        cityObj.transform.SetParent(transform);
    }

}
