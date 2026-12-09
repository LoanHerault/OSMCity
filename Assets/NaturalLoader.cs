using System;
using UnityEngine;

//Loads water areas, green areas and waterways (see Natural.Classify). Only ways and multipolygon relations
//are modeled: point features such as natural=tree are skipped on purpose - one GameObject per tree would
//not scale to a city, they belong to a single instanced-mesh manager instead.
public class NaturalLoader : Loader
{

    public static Material WaterMat, GreenMat, WoodlandMat;

    private GameObject naturalDetails;

    public NaturalLoaderFields Fields { get; private set; }

    void Start()
    {
        WaterMat = Resources.Load<Material>("Materials/sea_water");
        if (WaterMat == null)
        {
            // keeps water visible even if the material asset is missing
            WaterMat = new Material(Shader.Find("Standard")) { name = "water", color = new Color(.18f, .38f, .55f) };
            WaterMat.SetFloat("_Glossiness", .9f);
        }
        GreenMat = Resources.Load<Material>("Materials/grass");
        WoodlandMat = Resources.Load<Material>("Materials/leaves");
        Fields = GameObject.Find("/Loaders").GetComponent<NaturalLoaderFields>();
        allPath = Main.XmlPath + Fields.elementsFile;
        nodesPath = Main.XmlPath + Fields.nodesFile;
        waysPath = Main.XmlPath + Fields.waysFile;
        relationsPath = Main.XmlPath + Fields.relationsFile;
        tagsPath = Main.XmlPath + Fields.tagsFile;

        LoadXML();  //Loads XML File

        naturalDetails = new GameObject
        {
            name = "Natural Details"
        };

        CreateOsmObjs();    //Create an instance of OsmNatural for each supported way and multipolygon relation

        // every OsmNatural below has already cached its own SubNodes/SubWays from the raw lists during
        // CreateOsmObjs (see OsmObject.SetSubElements) - nothing past this point needs Loader's own copies
        ReleaseIntermediateLoadState();

        foreach (var obj in osmObjs)
        {
            CreateNatural(obj);
        }

        FinishedLoading = true; //tell the program that we’ve finished loading data.
    }

    //relations: only multipolygons describe an area - a waterway relation just groups a river's ways, which
    //are modeled on their own
    private static bool IsSupported(OsmElement elem)
    {
        NaturalKind kind = Natural.Classify(elem.Tags, out _);
        if (kind == NaturalKind.None)
            return false;
        if (elem.Type == OsmGeoType.Relation)
            return kind != NaturalKind.Waterway && elem.Tags.TryGetValue("type", out string type) && type == "multipolygon";
        return elem.Type == OsmGeoType.Way;
    }

    private void CreateOsmObjs()
    {
        int nWays = Fields.nNaturalWays < 0 ? Ways.Count : Math.Min(Fields.nNaturalWays, Ways.Count);
        int nRelations = Fields.nNaturalRelations < 0 ? Relations.Count : Math.Min(Fields.nNaturalRelations, Relations.Count);
        for (int k = 0; k < nWays; k++)
        {
            int i = Fields.reverseOrder ? Ways.Count - 1 - k : k;
            if (IsSupported(Ways[i]))
                osmObjs.Add(new OsmNatural(Ways[i], this));
        }
        for (int k = 0; k < nRelations; k++)
        {
            int i = Fields.reverseOrder ? Relations.Count - 1 - k : k;
            if (IsSupported(Relations[i]))
                osmObjs.Add(new OsmNatural(Relations[i], this));
        }
    }

    private Natural CreateNatural(OsmObject obj)
    {
        GameObject go = new GameObject();
        go.transform.SetParent(naturalDetails.transform);
        go.name = "ID = " + obj.Element.Id;
        Natural natural = go.AddComponent<Natural>();
        cityObjs.Add(natural);
        natural.SetOsmObj(obj);
        natural.SetType("natural");
        return natural;
    }

}
