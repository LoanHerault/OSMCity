using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;
using UnityEngine.UI;

public class Building : CityObject
{

    //the height is used for all buildings where the real height is not known (its value should correspond to the approximative height of a floor)
    [Header("Building attributes")]
    [Tooltip("Height must be strictly positive")]
    [Min(0f)]
    [Delayed]
    public float height = 3f;
    [Tooltip("Number of floors must be strictly positive")]
    [Min(0f)]
    [Delayed]
    public float nFloors = 1f;
    [Tooltip("Surface must be strictly positive")]
    [Min(0f)]
    public float netInternalSurface;
    public string buildingType = "yes";
    public string age;
    public Color color = Color.clear;
    public string houseNumber;
    public string postCode;
    public string street, city, country;

    [Header("Picture of a face of the building")]
    public Texture2D picture;
    [Header("Using width/length, a color marker, and controller position ?")]
    public bool isWidth = true;
    public bool useMarker = true;
    public bool useControllerPos = false;
    [Header("Colors used for edge detection and marker")]
    public Color edgeCol = Color.white;
    public Color markerCol = Color.red;
    [Header("Tolerance used for testing the equality of colors")]
    [Tooltip("Tolerance value must be between 0 and 1 included")]
    [Range(0f, 1f)]
    public double tolCol = 0;
    [Header("Minimal number of pixels of vertical lines for edge detection")]
    [Tooltip("Number of pixels must be greater or equal to 1")]
    [Min(1)]
    public int nPixelsEdge = 20;
    [Header("Method used for the height prediction")]
    public PredictionMethod predMethod;

    private static readonly string[] StartDateFormats = { "yyyy", "yyyy-MM", "yyyy-MM-dd" };
    private const double AxisToleranceDeg = 5d, ParallelToleranceDeg = 10d, MainWallMinShare = .25d;
    private float prevNFloors = 1f, prevHeight, prev_height, prevNetInternalSurface;
    private float? heightCache, levelsTagValue;
    private bool prevIsWidth = true, prevUseMarker = true, prevUseControllerPos = false;
    private Color prevEdgeCol = Color.white, prevMarkerCol = Color.red, prevColor;
    private double prevTolCol;
    private int prevNPixelsEdge = 20, pictureWidth, pictureHeight;
    private Texture2D prevPicture;
    private Vector3[] positions;
    private bool isUnderground, isLevelsTagParsed;
    private OrientedRect? orientedBounds;
    private bool isOrientedBoundsComputed;
    public bool IsUnderground => isUnderground;
    public Vector3[] GroundPositions => positions;
    protected override bool UseMeshCollider => osmObj.Loader.Main.addBuildingColliders;

    //the rectangle spanned by the building's main walls, aligned on its main axis - see ComputeOrientedBounds.
    //null for a node building or a relation (multi-polygon) one, which have no single footprint ring
    public OrientedRect? OrientedBounds
    {
        get
        {
            if (!isOrientedBoundsComputed && positions != null)
            {
                isOrientedBoundsComputed = true;
                Main main = osmObj.Loader.Main;
                orientedBounds = ComputeOrientedBounds(positions, .5f * Mathf.Min(main.xMeterScale, main.zMeterScale));
            }
            return orientedBounds;
        }
    }

    //attributs cadastres
    public float NFloors
    {
        get
        {
            // the tag is parsed only once (this getter runs from Start, Height, NetInternalSurface and every
            // Update), so an invalid value is logged once instead of every frame; the parsed value is still
            // re-applied on each call, as before
            if (!isLevelsTagParsed)
            {
                isLevelsTagParsed = true;
                if (osmObj.Element.Tags.TryGetValue("building:levels", out string nLevels))
                    levelsTagValue = ParseLevels(nLevels);
            }
            if (levelsTagValue.HasValue)
                SetNFloors(levelsTagValue.Value);
            return nFloors;
        }
    }

    private static float? ParseLevels(string nLevels)
    {
        try
        {
            return float.Parse(nLevels, CultureInfo.InvariantCulture);
        }
        catch (Exception exc)
        {
            // malformed values like "3bâtiment": fall back to the first number inside the string.
            // ';' separates multiple OSM values (e.g. "1;3" for parts of 1 and 3 floors): take the
            // largest. If no number is found, store nothing and report the original parse failure
            float? best = null;
            foreach (string part in nLevels.Split(';'))
            {
                Match match = Regex.Match(part, @"[-+]?\d+(?:\.\d+)?");
                if (match.Success && float.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float n)
                    && (best == null || n > best))
                    best = n;
            }
            if (!best.HasValue)
                Debug.LogWarning(exc.Message + nLevels);
            return best;
        }
    }

    private void SetNFloors(float n)
    {
        isUnderground = n < 0f;
        // fractional levels are valid (e.g. 0.5 for a half-level); 0, negative (underground)
        // or NaN can't drive a per-floor height, so those keep the current value (default 1)
        if (n > 0f)
            nFloors = n;
    }

    public string Type
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("building", out string type))
            {
                buildingType = type;
            }
            return buildingType;
        }
    }

    public string Age
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("start_date", out string date))
            {
                DateTime? start = ParseStartDate(date);
                if (start.HasValue)
                {
                    TimeSpan timespan = DateTime.Now - start.Value;
                    age = timespan.ToString();
                    return age;
                }
                Debug.LogWarning("String was not recognized as a valid start date." + date);
            }
            return age;
        }
    }

    //OSM start_date values seen in the data: "yyyy", "yyyy-MM", "yyyy-MM-dd", centuries ("C16") and
    //';'-separated lists ("1886;1997"). For a list, the earliest date is used (the oldest part of the
    //building). Anything else falls back to the first 4-digit year in the string (e.g. "~1900", "1890s")
    private static DateTime? ParseStartDate(string date)
    {
        DateTime? earliest = null;
        foreach (string rawPart in date.Split(';'))
        {
            string part = rawPart.Trim();
            DateTime? d = null;
            if (DateTime.TryParseExact(part, StartDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime exact))
                d = exact;
            else
            {
                // century, e.g. "C16" = 1501-1600: use its middle year (1550) as the best estimate
                Match century = Regex.Match(part, @"^C(\d{1,2})$", RegexOptions.IgnoreCase);
                if (century.Success)
                {
                    int c = int.Parse(century.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (c >= 1 && c <= 21)
                        d = new DateTime((c - 1) * 100 + 50, 1, 1);
                }
                else
                {
                    Match year = Regex.Match(part, @"\d{4}");
                    if (year.Success)
                    {
                        int y = int.Parse(year.Value, CultureInfo.InvariantCulture);
                        if (y >= 1 && y <= 9999)
                            d = new DateTime(y, 1, 1);
                    }
                }
            }
            if (d.HasValue && (earliest == null || d < earliest))
                earliest = d;
        }
        return earliest;
    }

    public float NetInternalSurface
    {
        get
        {
            return GroundArea * NFloors;
        }
    }
    
    //attributs géométriques
    public float Height
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("height", out string strHeight))
            {
                float h = 0;
                try
                {
                    if (strHeight.Contains('m'))
                    {
                        h = float.Parse(strHeight.Substring(0, strHeight.IndexOf('m') - 1), CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        if (strHeight.Contains('\'') || strHeight.Contains('\"'))
                        {
                            h = FeetsInchesToMeters(strHeight);
                        }
                        else
                        {
                            h = float.Parse(strHeight, CultureInfo.InvariantCulture);
                        }
                    }
                }
                catch (Exception exc)
                {
                    Debug.LogWarning(exc.Message + strHeight);
                }
                if (h == 0f)
                {
                    return GetHeight(predMethod);
                }
                else
                {
                    height = h * osmObj.Loader.Main.yMeterScale;
                    return height;
                }
            }
            else
            {
                return GetHeight(predMethod);
            }
        }
    }

    public readonly struct OrientedRect
    {
        public OrientedRect(float angle, float length, float width, Vector3 center, float fillRatio)
        {
            Angle = angle;
            Length = length;
            Width = width;
            Center = center;
            FillRatio = fillRatio;
        }

        public float Angle { get; }         //bearing of the long axis, in degrees clockwise from +z (north), in [0, 180)
        public float Length { get; }        //extent along the long axis
        public float Width { get; }         //extent across the long axis
        public Vector3 Center { get; }
        public float FillRatio { get; }     //footprint area / area of the axis-aligned rectangle around all its corners (1 for a rectangle, ~0.5 for an L)
    }

    //Finds the rectangle a building's roof should cover:
    //1. main axis: every wall votes for its own direction, folded into [0°, 90°) (a wall and its perpendicular
    //   walls belong to the same axis pair), weighted by its length - so a 50m façade outvotes any number of
    //   small protrusion/chamfer walls. The winner is refined to the length-weighted mean of the walls within
    //   AxisToleranceDeg of it.
    //2. extents: across the axis, the walls parallel to it are grouped by offset (within clusterTol); on each
    //   side, the outermost group whose walls add up to MainWallMinShare of the building's length is kept as
    //   that side's main façade line - shallower protrusions/recesses beyond it are ignored. Same along the
    //   axis with the end walls. A side with no such group falls back to the outermost corner.
    //The long axis is whichever of the two resulting extents is longer.
    internal static OrientedRect? ComputeOrientedBounds(IList<Vector3> pts, float clusterTol)
    {
        int n = pts?.Count ?? 0;
        if (n < 3)
            return null;
        Vector3 origin = pts[0];
        double[] bearing = new double[n], length = new double[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 e = pts[(i + 1) % n] - pts[i];
            length[i] = System.Math.Sqrt(e.x * e.x + e.z * e.z);
            bearing[i] = System.Math.Atan2(e.x, e.z) * Mathf.Rad2Deg;
        }

        // 1. main axis
        int best = -1;
        double bestScore = 0d;
        for (int i = 0; i < n; i++)
        {
            if (length[i] <= 0d)
                continue;
            double score = 0d;
            for (int j = 0; j < n; j++)
                if (AngleDiff(bearing[i], bearing[j], 90d) < AxisToleranceDeg)
                    score += length[j];
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        if (best < 0)
            return null;
        // mean of directions modulo 90°: average the unit vectors of 4x the angles
        double sx = 0d, sy = 0d;
        for (int j = 0; j < n; j++)
        {
            if (AngleDiff(bearing[best], bearing[j], 90d) < AxisToleranceDeg)
            {
                double a = 4d * bearing[j] * Mathf.Deg2Rad;
                sx += length[j] * System.Math.Cos(a);
                sy += length[j] * System.Math.Sin(a);
            }
        }
        double axis = System.Math.Atan2(sy, sx) * Mathf.Rad2Deg / 4d;
        axis = (axis % 90d + 90d) % 90d;

        // 2. extents, in the (u: along axis, v: across it) frame
        double rad = axis * Mathf.Deg2Rad;
        Vector3 u = new Vector3((float)System.Math.Sin(rad), 0f, (float)System.Math.Cos(rad));
        Vector3 v = new Vector3(u.z, 0f, -u.x);
        double[] s = new double[n], t = new double[n];
        double sMin = double.MaxValue, sMax = double.MinValue, tMin = double.MaxValue, tMax = double.MinValue;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = pts[i] - origin;
            s[i] = Vector3.Dot(p, u);
            t[i] = Vector3.Dot(p, v);
            sMin = System.Math.Min(sMin, s[i]); sMax = System.Math.Max(sMax, s[i]);
            tMin = System.Math.Min(tMin, t[i]); tMax = System.Math.Max(tMax, t[i]);
        }
        if (sMax - sMin <= 0d || tMax - tMin <= 0d)
            return null;
        List<(double offset, double weight)> alongWalls = new List<(double, double)>(), endWalls = new List<(double, double)>();
        for (int i = 0; i < n; i++)
        {
            int k = (i + 1) % n;
            if (AngleDiff(bearing[i], axis, 180d) < ParallelToleranceDeg)
                alongWalls.Add(((t[i] + t[k]) / 2d, System.Math.Abs(s[k] - s[i])));
            else if (AngleDiff(bearing[i], axis + 90d, 180d) < ParallelToleranceDeg)
                endWalls.Add(((s[i] + s[k]) / 2d, System.Math.Abs(t[k] - t[i])));
        }
        (double tLo, double tHi) = MainWallLines(alongWalls, MainWallMinShare * (sMax - sMin), tMin, tMax, clusterTol);
        (double sLo, double sHi) = MainWallLines(endWalls, MainWallMinShare * (tMax - tMin), sMin, sMax, clusterTol);

        double alongExtent = sHi - sLo, acrossExtent = tHi - tLo;
        Vector3 center = origin + u * (float)((sLo + sHi) / 2d) + v * (float)((tLo + tHi) / 2d);
        double area = 0d;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = pts[i] - origin, b = pts[(i + 1) % n] - origin;
            area += (double)a.x * b.z - (double)b.x * a.z;
        }
        float fillRatio = (float)(System.Math.Abs(area) / 2d / ((sMax - sMin) * (tMax - tMin)));
        if (alongExtent >= acrossExtent)
            return new OrientedRect((float)axis, (float)alongExtent, (float)acrossExtent, center, fillRatio);
        return new OrientedRect((float)((axis + 90d) % 180d), (float)acrossExtent, (float)alongExtent, center, fillRatio);
    }

    //smallest difference between two directions, both taken modulo period (180°: a line, 90°: a line and its perpendicular)
    private static double AngleDiff(double a, double b, double period)
    {
        double d = System.Math.Abs(a - b) % period;
        return System.Math.Min(d, period - d);
    }

    //on each side of [min, max], the outermost group of walls (offsets within tol of each other) whose summed
    //weight reaches minWeight - stopping at the middle; a side with no such group keeps the raw min/max
    private static (double lo, double hi) MainWallLines(List<(double offset, double weight)> walls, double minWeight, double min, double max, double tol)
    {
        walls.Sort((a, b) => a.offset.CompareTo(b.offset));
        double mid = (min + max) / 2d, lo = min, hi = max;
        for (int i = 0; i < walls.Count && walls[i].offset < mid; )
        {
            int j = i;
            double weight = 0d;
            while (j < walls.Count && walls[j].offset - walls[i].offset <= tol)
                weight += walls[j++].weight;
            if (weight >= minWeight)
            {
                lo = walls[i].offset;
                break;
            }
            i = j;
        }
        for (int i = walls.Count - 1; i >= 0 && walls[i].offset > mid; )
        {
            int j = i;
            double weight = 0d;
            while (j >= 0 && walls[i].offset - walls[j].offset <= tol)
                weight += walls[j--].weight;
            if (weight >= minWeight)
            {
                hi = walls[i].offset;
                break;
            }
            i = j;
        }
        return (lo, hi);
    }

    //attributs qualitatifs relatifs aux bâtiments
    public string HouseNumber
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("addr:housenumber", out string number))
            {
                houseNumber = number;
            }
            return houseNumber;
        }
    }

    public string PostCode
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("addr:postcode", out string code))
            {
                postCode = code;
            }
            return postCode;
        }
    }

    public string Street
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("addr:street", out string street))
            {
                this.street = street;
            }
            return this.street;
        }
    }

    public string City
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("addr:city", out string city))
            {
                this.city = city;
            }
            return this.city;
        }
    }

    public string Country
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("addr:country", out string country))
            {
                this.country = country;
            }
            return this.country;
        }
    }

    public Color BuildingColor
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("building:colour", out string strColor))
            {
                Color? col = Convert(strColor);
                color = col ?? Color.clear;
            }
            return color;
        }
    }

    public Material BuildingMaterial
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("building:material", out string strMaterial))
            {
                surface = strMaterial;
                Material mat = Resources.Load<Material>("Materials/" + strMaterial);
                if (mat != null)
                    material = mat;
            }
            return material;
        }
    }


    // Start is called before the first frame update
    void Start()
    {
        // set once, not touched again: children of this GameObject (the wall mesh, the roof mesh)
        // are parented with worldPositionStays, so this must stay fixed after they're attached
        transform.position = Barycenter ?? Vector3.zero;

        trueMiscellaneous = GetMiscellaneous();
        miscellaneous = trueMiscellaneous;
        trueNodePositions = GetNodePositionsText();
        nodePositions = trueNodePositions;
        picture = Resources.Load<Texture2D>("Pictures/" + Name) ?? Resources.Load<Texture2D>("Pictures/" + osmObj.Element.Id);
        prevPicture = picture;
        predMethod = ((BuildingLoader)osmObj.Loader).Fields.predMethod;

        // Add a material
        if (Surface != null)
            material = Resources.Load<Material>("Materials/" + surface);
        if (BuildingMaterial == null)
            material = BuildingLoader.DefBuildingMat;
        prevMat = material;
        prevSurface = surface;
        prevColor = BuildingColor;
        prevHeight = Height; prev_height = prevHeight;

        if (osmObj.Element.Type == OsmGeoType.Relation)
        {
            CreateMultiPolygon((Relation)osmObj.Element);
        }
        else
        {
            if (osmObj.Element.Type == OsmGeoType.Way)
            {
                Vector3[] pos = GetNodePositions(osmObj.SubNodes);
                if (pos != null)
                {
                    if (pos.Length > 2)
                        CreatePolygon(pos);
                    else
                    {
                        if (pos.Length == 2)
                        {
                            AddPrimitive(pos[0]);
                            AddPrimitive(pos[1]);
                        }
                        else
                        {
                            if (pos.Length == 1)
                                AddPrimitive(pos[0]);
                        }
                    }
                }
            }
            else
            {
                AddPrimitive((Node)osmObj.Element);
            }
        }

        if (cityObj != null && IsVisible)
        {
            if (isUnderground)
                cityObj.transform.position -= new Vector3(0, prev_height, 0);
            if (osmObj.Element.Tags.ContainsKey("roof:shape"))
                CreateRoof();
            else
                UpdateRoofMaterial(BuildingLoader.DefRoofMat);
        }

        IsMeshCreated = true;
        prev_height = height;
        prevNetInternalSurface = NetInternalSurface;
        prevNFloors = NFloors;
        // initialisation des champs restants
        _ = Length; _ = Width; _ = Amenity; _ = Source; _ = Elevation; _ = Surface;
        // attributs relatifs aux bâtiments
        _ = Type; _ = Age; _ = HouseNumber; _ = PostCode; _ = Street; _ = City; _ = Country;
    }

    // Update is called once per frame
    void Update()
    {
        //teste la validité des entrées
        if (height <= 0)
            height = prev_height;
        if (netInternalSurface <= 0)
            netInternalSurface = prevNetInternalSurface;
        if (nFloors <= 0f)
            nFloors = prevNFloors;
        if (width <= 0)
            width = prevWidth;
        if (length <= 0)
            length = prevLength;
        if (tolCol < 0 || tolCol > 1)
            tolCol = prevTolCol;
        if (nPixelsEdge <= 0)
            nPixelsEdge = prevNPixelsEdge;
        if (nodePositions != trueNodePositions)
            nodePositions = trueNodePositions;
        if (miscellaneous != trueMiscellaneous)
            miscellaneous = trueMiscellaneous;

        //charge les données sur les hauteurs si besoin
        if (predMethod == PredictionMethod.Text && ((BuildingLoader)osmObj.Loader).Heights.Count == 0)
        {
            ((BuildingLoader)osmObj.Loader).LoadHeights();
        }

        if (predMethod == PredictionMethod.Picture)
        {
            if (useControllerPos != prevUseControllerPos)
            {
                heightCache = null;
                prevUseControllerPos = useControllerPos;
            }
            if (picture != null && prevPicture != null && picture.name != prevPicture.name)
            {
                heightCache = null;
                prevPicture = picture;
            }
            if (isWidth != prevIsWidth || useMarker != prevUseMarker || tolCol != prevTolCol)
            {
                heightCache = null;
                prevIsWidth = isWidth; prevUseMarker = useMarker; prevTolCol = tolCol;
            }
            if (useMarker && markerCol != prevMarkerCol)
            {
                heightCache = null;
                prevMarkerCol = markerCol;
            }
            if (!useMarker && (edgeCol != prevEdgeCol || nPixelsEdge != prevNPixelsEdge))
            {
                heightCache = null;
                prevEdgeCol = edgeCol;
                prevNPixelsEdge = nPixelsEdge;
            }
        }

        //met à jour la texture et la couleur si besoin
        if (material != null && prevMat != null && material.name != prevMat.name)
        {
            UpdateMaterial();
            prevMat = material;
            surface = material.name;
        }
        if (surface != prevSurface)
        {
            Material mat = Resources.Load<Material>("Materials/" + surface);
            if (mat != null)
            {
                material = mat;
                UpdateMaterial();
            }
            prevSurface = surface;
        }
        if (color != prevColor)
        {
            UpdateColor(color);
            prevColor = color;
        }

        prev_height = Height;
        if (osmObj.Element.Type == OsmGeoType.Node)
        {
            //met à jour la géométrie pour les noeuds si besoin
            if (geometry != PrimitiveType.Plane && geometry != PrimitiveType.Quad && geometry != prevGeometry)
            {
                Destroy(cityObj);
                AddPrimitive((Node)osmObj.Element);
                prevGeometry = geometry;
            }
            if (width != prevWidth || length != prevLength || prev_height != prevHeight)
            {
                UpdatePrimitive((Node)osmObj.Element);
                prevWidth = width;
                prevLength = length;
                prevHeight = prev_height;
            }
        }
        else
        {
            if (prev_height != prevHeight)
            {
                UpdateMesh(prev_height - prevHeight);
                prevHeight = prev_height;
            }
        }
        prev_height = height;

        // the roof validates itself against this building's height: let it re-check after any change here
        if (TryGetComponent(out Roof roof))
            roof.enabled = true;
        // nothing above changes on its own, so run once after Start, then sleep until OnValidate (an Inspector
        // edit) re-enables this - avoids one Update per building every frame. Exception: a picture-based
        // height seen from the controller's position follows the player, so that one keeps updating
        enabled = predMethod == PredictionMethod.Picture && useControllerPos;
    }

    // called by the Editor when a field of this component is edited in the Inspector
    void OnValidate()
    {
        enabled = true;
    }

    private float GetHeight(PredictionMethod method)
    {
        if (method == PredictionMethod.Text && osmObj.Element.Id != null)
        {
            if (((BuildingLoader)osmObj.Loader).Heights.TryGetValue((long)osmObj.Element.Id, out float h))
            {
                if (h > 0)
                {
                    height = h * osmObj.Loader.Main.yMeterScale;
                    return height;
                }
                else
                    return height * osmObj.Loader.Main.yMeterScale * NFloors;
            }
            else
                return height * osmObj.Loader.Main.yMeterScale * NFloors;
        }
        else
        {
            if (method == PredictionMethod.Picture)
            {
                if (!useControllerPos && heightCache.HasValue)
                {
                    height = heightCache.Value;
                    return height;
                }
                float h;
                if (useControllerPos && heightCache.HasValue)
                {
                    h = GetHeightFromControllerView(pictureWidth, pictureHeight);
                }
                else
                {
                    if (useMarker)
                        h = GetHeightFromPicture(markerCol, tolCol);
                    else
                        h = GetHeightFromPicture(edgeCol, tolCol, nPixelsEdge);
                }
                if (h > 0)
                {
                    height = h * osmObj.Loader.Main.yMeterScale;
                    heightCache = height;
                    return height;
                }
                else
                    return height * osmObj.Loader.Main.yMeterScale * NFloors;
            }
            else
            {
                return height * osmObj.Loader.Main.yMeterScale * NFloors;
            }
        }
    }

    private float GetHeightFromPicture(Color edgeCol, double tol, int nPixels)      //prédit la hauteur réelle à partir d'une image de contours du bâtiment, en identifiant toutes les lignes verticales de couleur 'edgeCol' et de 'nPixels' pixels au minimum
                                                                                    //si 'isWidth=true(resp. false)', la largeur du bâtiment mesurée en pixels sur l'image correspond à la largeur (resp. longueur) réelle du bâtiment: la façade du bâtiment
                                                                                    //qui a été photographiée est donc exposé face Est ou Ouest (resp. Nord ou Sud)
    {
        if (picture == null || !picture.isReadable)
            return 0;
        int edgeXMin = picture.width-1, edgeXMax = 0, edgeYMin = picture.height-1, edgeYMax = 0;
        for (int i = 0; i < picture.width; i++)
        {
            int countPixels = 0;
            for (int j = 0; j < picture.height; j++)
            {
                Color c = picture.GetPixel(i, j);
                // teste si la couleur du pixel est approximativement égale à 'edgeCol', suivant la valeur du paramètre de tolérance
                if (c.r >= edgeCol.r-tol && c.r <= edgeCol.r+tol && c.g >= edgeCol.g - tol && c.g <= edgeCol.g + tol && c.b >= edgeCol.b - tol && c.b <= edgeCol.b + tol)
                {
                    countPixels++;
                    if (countPixels >= nPixels)
                    {
                        if (i < edgeXMin)
                            edgeXMin = i;
                        edgeXMax = i;
                        if (j - countPixels + 1 < edgeYMin)
                            edgeYMin = j - countPixels + 1;
                        if (j > edgeYMax)
                            edgeYMax = j;
                    }
                }
                else
                {
                    countPixels = 0;
                }
            }
        }
        int w = edgeXMax - edgeXMin + 1, h = edgeYMax - edgeYMin + 1;
        if (w > 0 && h > 0)
        {
            pictureWidth = w;
            pictureHeight = h;
            if (useControllerPos)
            {
                return GetHeightFromControllerView(w, h);
            }
            else
            {
                if (isWidth)
                    return h * Width / w;
                else
                    return h * Length / w;
            }
        }
        else
            return 0;
    }

    private float GetHeightFromPicture(Color markerCol, double tol)     //prédit la hauteur réelle à partir d'une image de contours du bâtiment, en mesurant les dimensions de la zone délimitée par un marqueur de couleur 'markerCol'
                                                                        //si 'isWidth=true(resp. false)', la largeur du bâtiment mesurée en pixels sur l'image correspond à la largeur (resp. longueur) réelle du bâtiment: la façade du bâtiment
                                                                        //qui a été photographiée est donc exposé face Est ou Ouest (resp. Nord ou Sud)
    {
        if (picture == null || !picture.isReadable)
            return 0;
        int xMax = 0, yMax = 0, xMin = picture.width - 1, yMin = picture.height - 1;
        for (int i = 0; i < picture.width; i++)
        {
            for (int j = 0; j < picture.height; j++)
            {
                Color c = picture.GetPixel(i, j);
                // teste si la couleur du pixel est approximativement égale à celle du marqueur, suivant la valeur du paramètre de tolérance
                if (c.r >= markerCol.r - tol && c.r <= markerCol.r + tol && c.g >= markerCol.g - tol && c.g <= markerCol.g + tol && c.b >= markerCol.b - tol && c.b <= markerCol.b + tol)
                {
                    xMax = i;
                    if (i < xMin)
                        xMin = i;
                    if (j > yMax)
                        yMax = j;
                    if (j < yMin)
                        yMin = j;
                }
            }
        }
        int w = xMax - xMin + 1, h = yMax - yMin + 1;
        if (w > 0 && h > 0)
        {
            pictureWidth = w;
            pictureHeight = h;
            if (useControllerPos)
            {
                return GetHeightFromControllerView(w, h);
            }
            else
            {
                if (isWidth)
                    return h * Width / w;
                else
                    return h * Length / w;
            }
        }
        else
            return 0;
    }

    private float GetHeightFromControllerView(int w, int h)
    {
        if (w <= 0 || h <= 0)
            return 0;
        if (isWidth)
            return (float)(w * GetDimFromControllerView(Length, Width).width / h);
        else
            return (float)(w * GetDimFromControllerView(Length, Width).length / h);
    }

    private (float length, float width) GetDimFromControllerView(float l, float w)
    {
        GameObject go = osmObj.Loader.Main.Controller;
        if (!Barycenter.HasValue || go.transform.position.z == Barycenter.Value.z)
        {
            return (l, w);
        }
        float xMeter = go.transform.position.x / osmObj.Loader.Main.xMeterScale;
        float zMeter = go.transform.position.z / osmObj.Loader.Main.zMeterScale;
        float min = Mathf.Min(Mathf.Abs(xMeter - Barycenter.Value.x), Mathf.Abs(zMeter - Barycenter.Value.z));
        float max = Mathf.Max(Mathf.Abs(xMeter - Barycenter.Value.x), Mathf.Abs(zMeter - Barycenter.Value.z));
        float angle = Mathf.Atan2(max, min);
        float a = l * Mathf.Cos(angle) + w * Mathf.Sin(angle);
        float b = w * Mathf.Cos(angle) + l * Mathf.Sin(angle);
        return (a, b);      //a = new Length, b = new Width
    }

    private float FeetsInchesToMeters(string measure)
    {
        
        float feets = 0, inches = 0;
        try
        {
            if (measure.Contains('\''))
            {
                int ind = measure.IndexOf('\'');
                feets = float.Parse(measure.Substring(0, ind), CultureInfo.InvariantCulture);
                if (measure.Contains('\"'))
                    inches = float.Parse(measure.Substring(ind + 1, measure.IndexOf('\"') - ind - 1), CultureInfo.InvariantCulture);
            }
            else
            {
                if (measure.Contains('\"'))
                    inches = float.Parse(measure.Substring(0, measure.IndexOf('\"')), CultureInfo.InvariantCulture);
            }
        }
        catch (Exception)
        {
            return 0;
        }
        return .3048f * feets + .0254f * inches;
    }

    private void AddPrimitive(Node node)
    {
        Vector3? pos = GetNodePosition(node);
        if (pos.HasValue)
            AddPrimitive(pos.Value);
    }

    private void AddPrimitive(Vector3 pos)
    {
        cityObj = GameObject.CreatePrimitive(geometry);
        cityObj.name = "Building ID = " + osmObj.Element.Id;
        cityObj.hideFlags = HideFlags.NotEditable;
        cityObj.transform.position = new Vector3(pos.x, pos.y + prev_height / 2f, pos.z);
        cityObj.transform.localScale = new Vector3(Length, prev_height, Width);
        IsVisible = true;
        // Add infos
        AddObjInfos();
    }

    private void UpdatePrimitive(Node node)
    {
        Vector3? pos = GetNodePosition(node);
        if (pos.HasValue)
        {
            cityObj.transform.position = new Vector3(pos.Value.x, pos.Value.y + prev_height / 2f, pos.Value.z);
            cityObj.transform.localScale = new Vector3(Length, prev_height, Width);
        }
    }

    public void UpdatePrimitiveHeight(float heightOffset)
    {
        Vector3? pos = GetNodePosition((Node)osmObj.Element);
        if (pos.HasValue)
        {
            cityObj.transform.position = new Vector3(pos.Value.x, pos.Value.y + (height + heightOffset) / 2f, pos.Value.z);
            cityObj.transform.localScale = new Vector3(Length, height + heightOffset, Width);
        }
    }

    private void CreateRoof()
    {
        Roof roof = gameObject.AddComponent<Roof>();
        roof.SetBuilding(this);
    }

    private void CreatePolygon(Vector3[] pos)
    {
        positions = pos;
        cityObj = new GameObject
        {
            name = "Building ID = " + osmObj.Element.Id,
            hideFlags = HideFlags.NotEditable
        };
        // Add a ProBuilderMesh component (ProBuilder mesh data is stored here)
        mesh = cityObj.AddComponent<ProBuilderMesh>();
        // Drop vertices lying (almost) on a straight wall (< 1 cm off): they're invisible but make ProBuilder's
        // triangulator fail. `positions` keeps the original outline for roofs and side computations.
        Main main = osmObj.Loader.Main;
        List<Vector3> outline = RemoveNearCollinearPoints(pos, .01f * Mathf.Min(main.xMeterScale, main.zMeterScale));
        // Create a mesh from the polygon shape with the real or predicted height
        ActionResult act = mesh.CreateShapeFromPolygon(outline, prev_height, false);
        // ProBuilder's own triangulator can still fail on some valid footprints (e.g. a round tower
        // approximated by many evenly-spaced points) - see CreateEarClippedShapeFromPolygon's comment.
        // Retry with ear clipping instead of leaving an empty mesh.
        if (!act.ToBool())
            act = CreateEarClippedShapeFromPolygon(mesh, outline, prev_height, false);
        mesh.DuplicateAndFlip(mesh.faces.ToArray());
        IsVisible = act.ToBool();
        // Add a mesh collider
        AddMeshCollider();
        // Add infos
        AddObjInfos();
    }

    private void AddObjInfos()
    {
        // Update the texture and the color
        UpdateMaterial();
        if (color != Color.clear)
            UpdateColor(color);
        // Add a text field for node positions (debug only: a Text + CanvasRenderer per object adds up to a lot
        // of memory on a city-sized extract). Reuses the string already built for the Inspector
        if (osmObj.Loader.Main.addDebugText)
        {
            Text t = cityObj.AddComponent<Text>();
            t.text = trueNodePositions ?? GetNodePositionsText();
        }
        if (osmObj.Loader.Main.hideMeshInHierarchy)
            cityObj.hideFlags = HideFlags.HideInHierarchy;
        cityObj.transform.SetParent(transform);
    }
    
    private void CreateMultiPolygon(Relation relation)
    {
        //for each outer or inner way, we associate an index
        Dictionary<Way, int> outerWays = new Dictionary<Way, int>();
        Dictionary<Way, int> innerWays = new Dictionary<Way, int>();
        int indWay = 0;
        bool isLastWayInner = false;
        foreach (var member in relation.Members)
        {
            if (member.Type == OsmGeoType.Node)
            {
                var nodes = from node in osmObj.DirectSubNodes
                            where node.Id == member.Id
                            select node;
                if (nodes.Any())
                {
                    AddPrimitive(nodes.First());
                }
            }
            else
            {
                if (member.Type == OsmGeoType.Way)
                {
                    var ways = from way in osmObj.SubWays
                               where way.Id == member.Id
                               select way;
                    if (ways.Any())
                    {
                        if (member.Role == "outer")
                        {
                            if (isLastWayInner)
                                indWay++;
                            outerWays.Add(ways.First(), indWay);
                            isLastWayInner = false;
                        }
                        else
                        {
                            if (member.Role == "inner")
                            {
                                innerWays.Add(ways.First(), indWay);
                                isLastWayInner = true;
                            }
                        }
                    }
                }
                else
                {
                    var subRelations = from subRelation in osmObj.SubRelations
                                       where subRelation.Id == member.Id
                                       select subRelation;
                    if (subRelations.Any())
                    {
                        CreateMultiPolygon(subRelations.First());
                    }
                }
            }
        }

        //find the outer and inner paths of the multi-polygon
        List<Vector3[]> outerPaths = new List<Vector3[]>();
        List<Vector3[]> innerPaths = new List<Vector3[]>();
        foreach (var way in outerWays.Keys)
        {
            var nodes = from node in osmObj.SubNodes
                        where node.Id != null && way.Nodes.ToList().Contains((long)node.Id)
                        select node;
            if (nodes.Any()) {
                Vector3[] pos = GetNodePositions(nodes.ToArray());
                outerPaths.Add(pos);
            }
        }
        foreach (var way in innerWays.Keys)
        {
            var nodes = from node in osmObj.SubNodes
                        where node.Id != null && way.Nodes.ToList().Contains((long)node.Id)
                        select node;
            if (nodes.Any())
            {
                Vector3[] pos = GetNodePositions(nodes.ToArray());
                innerPaths.Add(pos);
            }
        }

        //join multiple adjacent outer paths in a ring if necessary
        List<Vector3> completeOuterPath = new List<Vector3>();
        for (int i = 0; i < outerPaths.Count(); i++)
        {

        }

    }

    public void UpdateRoofMaterial(Material mat)
    {
        Face ceilingFace = GetCeilingFace();
        if (material == null || mat == null || ceilingFace == null)
            return;
        MeshRenderer renderer = cityObj.GetComponent<MeshRenderer>();
        renderer.sharedMaterials = new Material[2]
        {
            material, mat
        };
        ceilingFace.submeshIndex = 1;
        mesh.ToMesh();
        mesh.Refresh();
    }

}
