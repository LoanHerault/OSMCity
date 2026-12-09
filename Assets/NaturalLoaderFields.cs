using UnityEngine;

public class NaturalLoaderFields : LoaderFields
{

    [Header("Number of natural ways to model")]
    [Tooltip("If negative, all natural ways in the source file will be modeled")]
    public int nNaturalWays = -1;
    [Header("Number of natural relations (multipolygons) to model")]
    [Tooltip("If negative, all natural relations in the source file will be modeled")]
    public int nNaturalRelations = -1;
    [Header("Modeling natural objects in reverse order or not ?")]
    public bool reverseOrder;

    private void Reset()
    {
        SetDefaultValues("geneva", "naturals");
    }

}
