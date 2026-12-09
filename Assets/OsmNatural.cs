public class OsmNatural : OsmObject       //classe représentant un élément naturel : plan d'eau, espace vert, cours d'eau
{

    public OsmNatural(OsmElement elem, NaturalLoader loader)
    {
        Element = elem;
        Loader = loader;
        SetSubElements();
    }

}
