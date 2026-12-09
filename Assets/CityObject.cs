using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor.ProBuilder;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;

public abstract class CityObject : MonoBehaviour
{

    protected string type, trueNodePositions, trueMiscellaneous, prevSurface;
    protected OsmObject osmObj;
    protected ProBuilderMesh mesh;
    protected GameObject cityObj;
    protected Material prevMat;
    protected PrimitiveType prevGeometry = PrimitiveType.Cube;
    protected float prevWidth = 3f, prevLength = 3f;

    [Header("General attributes")]
    [TextArea]
    public string nodePositions;
    // the current texture/material used by this city object
    public Material material;
    // the width, length and geometry fields are used for city objects related to a single node
    public PrimitiveType geometry = PrimitiveType.Cube;
    [Min(0f)]
    [Delayed]
    [Tooltip("Width must be strictly positive")]
    public float width = 3f;
    [Min(0f)]
    [Delayed]
    [Tooltip("Length must be strictly positive")]
    public float length = 3f;
    [Delayed]
    public string objName, amenity, source, surface;
    [Min(0)]
    [Delayed]
    [Tooltip("Elevation must be positive")]
    public int elevation;
    [TextArea]
    public string miscellaneous;

    private float? groundArea, perimeter;
    private Vector3? barycenter;

    public OsmObject OsmObject => osmObj;
    public IList<Vector3> MeshPos => mesh.positions;
    public bool IsMeshCreated { get; protected set; }
    public bool IsVisible { get; protected set; }
    //whether this kind of city object gets a MeshCollider (see Main.addBuildingColliders/addHighwayColliders)
    protected virtual bool UseMeshCollider => true;


    //attributs qualitatifs

    public string Name
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("name", out string name))
            {
                objName = name;
            }
            return objName;
        }
    }
    public string Amenity
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("amenity", out string amenity))
            {
                this.amenity = amenity;
            }
            return this.amenity;
        }
    }

    public string Source
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("source", out string source))
            {
                this.source = source;
            }
            return this.source;
        }
    }

    public string Surface
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("surface", out string surface))
            {
                this.surface = surface;
            }
            return this.surface;
        }
    }

    public int Elevation
    {
        get
        {
            if (osmObj.Element.Tags.TryGetValue("ele", out string ele))
            {
                try
                {
                    elevation = int.Parse(ele, CultureInfo.InvariantCulture);
                }
                catch (System.Exception exc)
                {
                    Debug.LogWarning(exc.Message + ele);
                }
            }
            return elevation;
        }
    }

    //attributs géométriques
    public float Width    //largeur du rectangle circonscrit au polygone associé à la marque du bâtiment
    {
        get
        {
            if (osmObj.Element.Type == OsmGeoType.Node)
            {
                return width * osmObj.Loader.Main.zMeterScale;
            }
            else
            {
                Vector3 maxCoords = osmObj.Loader.Main.GetTerrainCoords(osmObj.Bounds.MaxLat, osmObj.Bounds.MaxLon);
                Vector3 minCoords = osmObj.Loader.Main.GetTerrainCoords(osmObj.Bounds.MinLat, osmObj.Bounds.MinLon);
                double w = maxCoords.z - minCoords.z;
                if (w == 0d)
                    return width * osmObj.Loader.Main.zMeterScale;
                else
                {
                    width = (float)w;
                    return (float)w;
                }
            }
        }
    }

    public float Length    //longueur du rectangle circonscrit au polygone associé à la marque du bâtiment
    {
        get
        {
            if (osmObj.Element.Type == OsmGeoType.Node)
            {
                return length * osmObj.Loader.Main.xMeterScale;
            }
            else
            {
                Vector3 maxCoords = osmObj.Loader.Main.GetTerrainCoords(osmObj.Bounds.MaxLat, osmObj.Bounds.MaxLon);
                Vector3 minCoords = osmObj.Loader.Main.GetTerrainCoords(osmObj.Bounds.MinLat, osmObj.Bounds.MinLon);
                double l = maxCoords.x - minCoords.x;
                if (l == 0d)
                    return length * osmObj.Loader.Main.xMeterScale;
                else
                {
                    length = (float)l;
                    return (float)l;
                }
            }
        }
    }

    public float GroundArea        //computes the ground area of the building
    {
        get
        {
            if (osmObj.Element.Type == OsmGeoType.Node)
            {
                return width * length;
            }
            else
            {
                if (groundArea != null)
                    return (float)groundArea;
                Face groundFace = GetGroundFace();
                if (groundFace == null)
                    return 0;

                // finds the 3D coordinates of the vertices of each triangle that compounds this face
                List<Vector3> vects = new List<Vector3>();
                foreach (var ind in groundFace.indexes)
                {
                    vects.Add(mesh.positions[ind]);
                }

                //computes the area of each triangle that compounds this face using Heron's formula, then sums these to get the ground area
                float totalArea = 0;
                for (int i = 0; i < vects.Count(); i += 3)
                {
                    totalArea += Math.TriangleArea(vects[i], vects[i + 1], vects[i + 2]);
                }
                groundArea = totalArea;
                return totalArea;
            }
        }
    }

    public float Perimeter
    {
        get
        {
            if (osmObj.Element.Type == OsmGeoType.Node)
            {
                return 2 * width + 2 * length;
            }
            else
            {
                if (perimeter != null)
                    return (float)perimeter;
                Vector3[] pos = GetNodePositions(osmObj.SubNodes);
                if (pos == null || pos.Length == 0)
                    return 0;
                float p = 0;
                for (int i = 0; i < pos.Length - 1; i++)
                {
                    p += ComputeDist(pos[i], pos[i + 1]);
                }
                p += ComputeDist(pos[pos.Length-1], pos[0]);
                perimeter = p;
                return p;
            }
        }
    }

    public double NormPerimeterIndex
    {
        get
        {
            return 2 * System.Math.Sqrt(System.Math.PI * GroundArea) / Perimeter;
        }
    }

    public Vector3? Barycenter
    {
        get
        {
            if (osmObj.Element.Type == OsmGeoType.Node)
            {
                return GetNodePosition((Node)osmObj.Element);
            }
            else
            {
                if (barycenter != null)
                    return (Vector3)barycenter;
                double sLat = 0, sLon = 0;
                int count = 0;
                foreach (Node node in osmObj.SubNodes)
                {
                    if (node.Latitude != null && node.Longitude != null)
                    {
                        sLon += (double)node.Longitude;
                        sLat += (double)node.Latitude;
                        count++;
                    }
                }
                // dividing by SubNodes.Length (rather than the count of nodes that actually had
                // coordinates) produced 0/0 = NaN whenever a way's nodes failed to resolve (e.g. a missing
                // nodesFile) or none carried lat/lon - that NaN then crashed GetTerrainCoords several calls
                // downstream instead of being caught here, where "no barycenter" can be reported honestly
                if (count == 0)
                    return null;
                barycenter = osmObj.Loader.Main.GetTerrainCoords(sLat / count, sLon / count);
                return barycenter;
            }
        }
    }

    public Vector3? Center
    {
        get
        {
            if (osmObj.Element.Type == OsmGeoType.Node)
            {
                return GetNodePosition((Node)osmObj.Element);
            }
            else
            {
                double lat = (osmObj.Bounds.MinLat + osmObj.Bounds.MaxLat) / 2;
                double lon = (osmObj.Bounds.MinLon + osmObj.Bounds.MaxLon) / 2;
                return osmObj.Loader.Main.GetTerrainCoords(lat, lon);
            }
        }
    }

    public void SetOsmObj(OsmObject osmObj)
    {
        this.osmObj = osmObj;
    }

    public void SetType(string type)
    {
        this.type = type;
    }

    public Vector3[] GetNodePositions(Node[] nodes)      //get real world coordinates of the nodes included in the array and drop duplicates (coordinates should be ordered)
    {
        if (nodes == null || nodes.Length == 0)
            return null;
        int length;
        if (nodes.Length == 1 || nodes[0].Id != nodes[nodes.Length - 1].Id)
        {
            length = nodes.Length;
        }
        else
        {
            length = nodes.Length - 1;
        }
        List<Vector3> vects = new List<Vector3>();
        for (int i = 0; i < length; i++)
        {
            if (nodes[i].Longitude != null && nodes[i].Latitude != null)
            {
                Vector3 vect = osmObj.Loader.Main.GetTerrainCoords((double)nodes[i].Latitude, (double)nodes[i].Longitude);
                vects.Add(vect);
            }
        }
        return vects.ToArray();
    }

    public Vector3? GetNodePosition(Node node)
    {
        if (node.Latitude != null && node.Longitude != null)
            return osmObj.Loader.Main.GetTerrainCoords((double)node.Latitude, (double)node.Longitude);
        else
            return null;
    }

    protected Face GetGroundFace()
    {
        Face groundFace = null;
        // finds the face of the mesh component on the ground
        if (mesh != null && mesh.faceCount > 0)
        {
            foreach (var face in mesh.faces)
            {
                var verticeInds = from ind in face.distinctIndexes
                                  where mesh.positions[ind].y != 0f
                                  select ind;

                if (!verticeInds.Any())
                {
                    groundFace = face;
                    break;
                }
            }
        }
        return groundFace;
    }

    protected Face GetCeilingFace()
    {
        Face ceilingFace = null;
        // finds the face of the mesh component related to the ceiling of the building
        if (mesh != null && mesh.faceCount > 0)
        {
            foreach (var face in mesh.faces)
            {
                var verticeInds = from ind in face.distinctIndexes
                                  where mesh.positions[ind].y == 0f
                                  select ind;

                if (!verticeInds.Any())
                {
                    ceilingFace = face;
                    break;
                }
            }
        }
        return ceilingFace;
    }

    public void UpdateMesh(float heightOffset)
    {
        if (mesh == null || heightOffset == 0f)
            return;
        Face ceilingFace = GetCeilingFace();
        if (ceilingFace != null)
        {
            mesh.TranslateVertices(new Face[] { ceilingFace }, new Vector3(0, heightOffset, 0));
            mesh.ToMesh();
            mesh.Refresh();
        }
    }

    protected void UpdateMaterial()
    {
        if (cityObj == null)
            return;
        MeshRenderer renderer = cityObj.GetComponent<MeshRenderer>();
        if (material != null)
            renderer.material = RenderMaterial(material);
    }

    //the material actually put on the renderer for a given material - lets ground-level objects (roads) swap
    //in a depth-offset copy (GroundOverlay) while the material field keeps the original, e.g. for shader checks
    protected virtual Material RenderMaterial(Material mat)
    {
        return mat;
    }

    protected void UpdateColor(Color col)
    {
        if (cityObj == null)
            return;
        MeshRenderer renderer = cityObj.GetComponent<MeshRenderer>();
        renderer.material.color = col;
    }

    protected void AddMeshCollider()
    {
        if (mesh == null || !UseMeshCollider)
            return;
        mesh.gameObject.AddComponent<MeshCollider>();
        EditorMeshUtility.RebuildColliders(mesh);
    }

    //ProBuilder's own CreateShapeFromPolygon relies on a sweep-line Delaunay triangulator (Triangulation.
    //TriangulateVertices, using the bundled Poly2Tri library) that fails on some perfectly valid polygons:
    //highly regular/symmetric ones (a round tower approximated by many evenly-spaced points, a long evenly
    //subdivided road ribbon) and ones with vertices lying (almost) exactly on the line through their
    //neighbours (common in OSM footprints, e.g. way 372682369 with vertices 1 mm off a straight wall). The
    //failure is silent from the caller's perspective: CreateShapeFromPolygon just returns a Failure
    //ActionResult and clears the mesh to empty.
    //This fallback triangulates the ring by ear clipping instead, which is correct for ANY simple polygon,
    //convex or not. (A centroid triangle fan was used before, but that is only valid for star-shaped
    //polygons: on a concave footprint with wings/notches its triangles overlap, spill outside the outline
    //and come out with mixed windings.) This mirrors CreateShapeFromPolygon's own duplicate-then-extrude
    //sequence (see ProBuilder's AppendElements.cs) using only its public API, so a caller can use it as a
    //drop-in retry and get equivalent geometry to what a successful call would have produced - including
    //the same normal-facing convention (flipNormals=false faces the cap up).
    internal static ActionResult CreateEarClippedShapeFromPolygon(ProBuilderMesh mesh, IList<Vector3> points, float extrude, bool flipNormals)
    {
        List<Vector3> ring = new List<Vector3>(points);
        if (ring.Count > 1 && ring[0] == ring[ring.Count - 1])
            ring.RemoveAt(ring.Count - 1);
        int n = ring.Count;
        if (n < 3)
        {
            mesh.Clear();
            mesh.ToMesh();
            mesh.Refresh();
            return new ActionResult(ActionResult.Status.NoChange, "Too Few Points");
        }

        // all triangles come out with one consistent winding; whether that faces up or down depends on
        // the ring's own point order (callers don't guarantee a handedness), so it is corrected below by
        // checking the ACTUAL resulting normal rather than assuming one
        int[] indexes = TriangulateEarClipping(ring);
        Face capFace = new Face(indexes);
        mesh.RebuildWithPositionsAndFaces(ring, new Face[] { capFace });

        // same check CreateShapeFromPolygon itself uses internally (see ProBuilder's AppendElements.cs):
        // flipNormals=false should face the cap toward the mesh's own up, so reverse it if it doesn't
        Vector3 nrm = mesh.gameObject.transform.TransformDirection(Math.Normal(mesh, capFace));
        if (flipNormals ? Vector3.Dot(mesh.gameObject.transform.up, nrm) > 0f
                         : Vector3.Dot(mesh.gameObject.transform.up, nrm) < 0f)
            capFace.Reverse();

        if (extrude != 0f)
        {
            // duplicate the flat cap into two coincident faces (one stays as the base, the other gets
            // extruded outward with connecting side walls) - the exact sequence CreateShapeFromPolygon
            // itself uses internally
            mesh.DuplicateAndFlip(mesh.faces.ToArray());
            Face extrudeFace = flipNormals ? mesh.faces[1] : mesh.faces[0];
            mesh.Extrude(new Face[] { extrudeFace }, ExtrudeMethod.IndividualFaces, extrude);
            if ((extrude < 0f && !flipNormals) || (extrude > 0f && flipNormals))
            {
                foreach (var face in mesh.faces)
                    face.Reverse();
            }
        }

        mesh.ToMesh();
        mesh.Refresh();
        return new ActionResult(ActionResult.Status.Success, "Create Polygon Shape (ear clipping fallback)");
    }

    //Ear-clipping triangulation of a simple (non self-intersecting) polygon ring, convex or concave. The
    //ring is projected onto its own best-fit plane (Newell normal), so it works for horizontal footprints
    //as well as any other planar orientation. Returns triangle indexes into ring, all with the same winding.
    internal static int[] TriangulateEarClipping(IList<Vector3> ring)
    {
        int n = ring.Count;
        List<int> tris = new List<int>((n - 2) * 3);
        if (n < 3)
            return tris.ToArray();

        // Newell normal of the ring, then an orthonormal (u, v) basis of the plane it spans
        Vector3 normal = Vector3.zero;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = ring[i], b = ring[(i + 1) % n];
            normal.x += (a.y - b.y) * (a.z + b.z);
            normal.y += (a.z - b.z) * (a.x + b.x);
            normal.z += (a.x - b.x) * (a.y + b.y);
        }
        if (normal.sqrMagnitude < 1e-12f)
            normal = Vector3.up;
        normal.Normalize();
        Vector3 u = Vector3.Cross(normal, Mathf.Abs(normal.y) < .9f ? Vector3.up : Vector3.right).normalized;
        Vector3 v = Vector3.Cross(normal, u);

        // 2D coordinates relative to the first point, in double precision for the orientation tests
        double[] xs = new double[n], ys = new double[n];
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        for (int i = 0; i < n; i++)
        {
            Vector3 d = ring[i] - ring[0];
            xs[i] = Vector3.Dot(d, u);
            ys[i] = Vector3.Dot(d, v);
            minX = System.Math.Min(minX, xs[i]); maxX = System.Math.Max(maxX, xs[i]);
            minY = System.Math.Min(minY, ys[i]); maxY = System.Math.Max(maxY, ys[i]);
        }
        double extent = System.Math.Max(maxX - minX, maxY - minY);
        double eps = extent * extent * 1e-12;   // area tolerance for "collinear"

        // work on a CCW list of remaining vertex indexes
        double area2 = 0;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            area2 += xs[i] * ys[j] - xs[j] * ys[i];
        }
        List<int> rem = new List<int>(n);
        for (int i = 0; i < n; i++)
            rem.Add(area2 >= 0 ? i : n - 1 - i);

        double Cross(int a, int b, int c) =>
            (xs[b] - xs[a]) * (ys[c] - ys[a]) - (ys[b] - ys[a]) * (xs[c] - xs[a]);

        bool IsEar(int ip, int ic, int inx)
        {
            if (Cross(ip, ic, inx) <= eps)
                return false;   // reflex or collinear tip
            foreach (int k in rem)
            {
                if (k == ip || k == ic || k == inx)
                    continue;
                // a vertex sharing a position with the triangle's corners can't block it
                if ((xs[k] == xs[ip] && ys[k] == ys[ip]) || (xs[k] == xs[ic] && ys[k] == ys[ic]) || (xs[k] == xs[inx] && ys[k] == ys[inx]))
                    continue;
                // inside or on the boundary (incl. on the diagonal ip-inx) blocks this ear
                if (Cross(ip, ic, k) >= -eps && Cross(ic, inx, k) >= -eps && Cross(inx, ip, k) >= -eps)
                    return false;
            }
            return true;
        }

        int guard = 0;
        int idx = 0;
        while (rem.Count > 3 && guard < rem.Count)
        {
            int m = rem.Count;
            int ip = rem[(idx - 1 + m) % m], ic = rem[idx % m], inx = rem[(idx + 1) % m];
            if (IsEar(ip, ic, inx))
            {
                tris.Add(ip); tris.Add(ic); tris.Add(inx);
                rem.RemoveAt(idx % m);
                guard = 0;
                // stay at the same position: the next vertex has shifted into it
                idx = idx % rem.Count;
            }
            else
            {
                idx = (idx + 1) % m;
                guard++;
            }
        }
        // no proper ear left (degenerate input, e.g. collinear runs or slight self-overlap): clip whatever
        // remains as a fan of the remaining vertices so no part of the outline is dropped
        for (int i = 1; i + 1 < rem.Count; i++)
        {
            tris.Add(rem[0]); tris.Add(rem[i]); tris.Add(rem[i + 1]);
        }
        return tris.ToArray();
    }

    //Drops vertices lying within `tolerance` (world units) of the straight line through their kept
    //neighbours, plus consecutive near-duplicates. Such vertices add nothing visible to a footprint but are
    //a known trigger for ProBuilder's Poly2Tri triangulator failing (see CreateEarClippedShapeFromPolygon).
    internal static List<Vector3> RemoveNearCollinearPoints(IList<Vector3> points, float tolerance)
    {
        List<Vector3> ring = new List<Vector3>(points);
        if (ring.Count > 1 && ring[0] == ring[ring.Count - 1])
            ring.RemoveAt(ring.Count - 1);
        bool removed = true;
        while (removed && ring.Count > 3)
        {
            removed = false;
            for (int i = 0; i < ring.Count && ring.Count > 3; i++)
            {
                Vector3 prev = ring[(i - 1 + ring.Count) % ring.Count];
                Vector3 cur = ring[i];
                Vector3 next = ring[(i + 1) % ring.Count];
                Vector3 dir = next - prev;
                float dist = dir.sqrMagnitude < 1e-12f
                    ? Vector3.Distance(cur, prev)
                    : Vector3.Cross(dir.normalized, cur - prev).magnitude;
                if (dist < tolerance || Vector3.Distance(cur, prev) < tolerance)
                {
                    ring.RemoveAt(i);
                    removed = true;
                    i--;
                }
            }
        }
        return ring;
    }

    //inserts intermediate points along any segment longer than maxSegmentLength, so BuildRibbonMesh never
    //produces a single quad edge long enough to trip PhysX's large-triangle mesh collider warning. closed
    //also subdivides the wraparound segment back from the last point to pos[0], and re-appends the closing
    //duplicate point, matching pos's own closed-ring convention (pos[0] == pos[pos.Length-1]).
    protected static Vector3[] SubdivideLongSegments(Vector3[] pos, bool closed, float maxSegmentLength = 50f)
    {
        int n = closed ? pos.Length - 1 : pos.Length;
        int segCount = closed ? n : n - 1;
        List<Vector3> result = new List<Vector3>();
        for (int i = 0; i < segCount; i++)
        {
            Vector3 start = pos[i];
            Vector3 end = pos[(i + 1) % n];
            result.Add(start);
            int extra = Mathf.FloorToInt(Vector3.Distance(start, end) / maxSegmentLength);
            for (int j = 1; j <= extra; j++)
                result.Add(Vector3.Lerp(start, end, (float)j / (extra + 1)));
        }
        result.Add(closed ? result[0] : pos[n - 1]);
        return result.ToArray();
    }

    //builds a ribbon (a road, a river...) `clearance` above the given path as a strip of independent convex quads instead of one big polygon, avoiding
    //CreateShapeFromPolygon's ear-clipping (which fills concave/annulus shapes solid, and can locally
    //self-intersect at sharp turns - visible as tonal/gradient banding - on a long or complex path).
    //closed wraps the last quad back to the first point (pos[0] == pos[pos.Length-1] is expected, and its
    //duplicate final point is dropped); open builds one fewer quad than points, with one-sided end directions.
    protected static ProBuilderMesh BuildRibbonMesh(Vector3[] pos, float width, bool closed, float clearance)
    {
        // A long straight stretch between two widely-spaced OSM nodes would otherwise become a single quad
        // edge long enough to trip PhysX's large-triangle mesh collider warning
        pos = SubdivideLongSegments(pos, closed);
        int n = closed ? pos.Length - 1 : pos.Length;
        Vector3[] outer = new Vector3[n];
        Vector3[] inner = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 dir;
            if (closed)
            {
                int prevIdx = (i - 1 + n) % n;
                int nextIdx = (i + 1) % n;
                dir = ((pos[nextIdx] - pos[i]).normalized + (pos[i] - pos[prevIdx]).normalized).normalized;
            }
            else if (i == 0)
                dir = (pos[i + 1] - pos[i]).normalized;
            else if (i == n - 1)
                dir = (pos[i] - pos[i - 1]).normalized;
            else
                dir = ((pos[i + 1] - pos[i]).normalized + (pos[i] - pos[i - 1]).normalized).normalized;
            Vector3 normal = new Vector3(-dir.z, 0, dir.x);
            Vector3 lifted = pos[i] + Vector3.up * clearance;
            outer[i] = lifted + normal * width / 2f;
            inner[i] = lifted - normal * width / 2f;
        }

        List<Vector3> vertices = new List<Vector3>();
        List<Face> faces = new List<Face>();
        int numQuads = closed ? n : n - 1;
        for (int i = 0; i < numQuads; i++)
        {
            int next = closed ? (i + 1) % n : i + 1;
            int b = vertices.Count;
            vertices.Add(outer[i]);
            vertices.Add(outer[next]);
            vertices.Add(inner[next]);
            vertices.Add(inner[i]);
            faces.Add(new Face(new int[] { b, b + 1, b + 2, b, b + 2, b + 3 }));
        }

        ProBuilderMesh ribbon = new GameObject().AddComponent<ProBuilderMesh>();
        ribbon.RebuildWithPositionsAndFaces(vertices, faces);
        ribbon.DuplicateAndFlip(ribbon.faces.ToArray());
        ribbon.ToMesh();
        ribbon.Refresh();
        return ribbon;
    }

    //Joins ways end to end into closed rings - a multipolygon's outer (or inner) boundary is often split into
    //several ways that only connect at shared end nodes, in any order and direction. A way that is already
    //closed is a ring on its own. Chains that never close (missing members at the edge of an extract) are
    //dropped rather than closed with a made-up edge. Returned rings don't repeat their first node at the end.
    internal static List<List<Node>> AssembleRings(IEnumerable<Way> ways, IReadOnlyDictionary<long, Node> nodesById)
    {
        List<List<long>> open = new List<List<long>>();
        List<List<Node>> rings = new List<List<Node>>();
        foreach (Way way in ways)
        {
            if (way?.Nodes == null || way.Nodes.Length < 2)
                continue;
            List<long> ids = new List<long>(way.Nodes);
            if (ids[0] == ids[ids.Count - 1])
                AddRing(ids);
            else
                open.Add(ids);
        }
        while (open.Count > 0)
        {
            List<long> chain = open[0];
            open.RemoveAt(0);
            bool extended = true;
            while (extended && chain[0] != chain[chain.Count - 1])
            {
                extended = false;
                for (int i = 0; i < open.Count; i++)
                {
                    List<long> other = open[i];
                    long head = chain[0], tail = chain[chain.Count - 1];
                    if (other[0] == tail)
                        chain.AddRange(other.Skip(1));
                    else if (other[other.Count - 1] == tail)
                        chain.AddRange(Enumerable.Reverse(other).Skip(1));
                    else if (other[other.Count - 1] == head)
                        chain.InsertRange(0, other.Take(other.Count - 1));
                    else if (other[0] == head)
                        chain.InsertRange(0, Enumerable.Reverse(other).Take(other.Count - 1));
                    else
                        continue;
                    open.RemoveAt(i);
                    extended = true;
                    break;
                }
            }
            if (chain.Count > 3 && chain[0] == chain[chain.Count - 1])
                AddRing(chain);
        }
        return rings;

        void AddRing(List<long> ids)
        {
            List<Node> ring = new List<Node>(ids.Count - 1);
            for (int i = 0; i < ids.Count - 1; i++)
            {
                if (nodesById.TryGetValue(ids[i], out Node node) && node.Latitude != null && node.Longitude != null)
                    ring.Add(node);
            }
            if (ring.Count >= 3)
                rings.Add(ring);
        }
    }

    //signed area of a ring projected on the ground (x, z): positive when counter-clockwise seen from above
    internal static double SignedGroundArea(IList<Vector3> ring)
    {
        double area = 0d;
        for (int i = 0; i < ring.Count; i++)
        {
            Vector3 a = ring[i], b = ring[(i + 1) % ring.Count];
            area += (double)a.x * b.z - (double)b.x * a.z;
        }
        return area / 2d;
    }

    //even-odd point-in-polygon test on the ground plane (x, z)
    internal static bool IsInsideGround(Vector3 p, IList<Vector3> ring)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            Vector3 a = ring[i], b = ring[j];
            if ((a.z > p.z) != (b.z > p.z) && p.x < (b.x - a.x) * (p.z - a.z) / (b.z - a.z) + a.x)
                inside = !inside;
        }
        return inside;
    }

    //Fills an outer ring minus its holes (a lake's islands, a park's buildings...) as one flat face, extruded
    //by `extrude` if non-zero. ProBuilder's own triangulator (Poly2Tri) handles holes natively but fails on
    //some valid polygons (see CreateEarClippedShapeFromPolygon); the fallback cuts each hole into the outer
    //ring with a two-way seam (BridgeHoles), which turns it into a single ring the ear clipper can fill.
    internal static ActionResult CreateShapeWithHoles(ProBuilderMesh mesh, IList<Vector3> outer, IList<IList<Vector3>> holes, float extrude)
    {
        if (holes == null || holes.Count == 0)
        {
            ActionResult simple = mesh.CreateShapeFromPolygon(outer, extrude, false);
            return simple.ToBool() ? simple : CreateEarClippedShapeFromPolygon(mesh, outer, extrude, false);
        }
        ActionResult act = mesh.CreateShapeFromPolygon(outer, extrude, false, holes);
        if (act.ToBool())
            return act;
        return CreateEarClippedShapeFromPolygon(mesh, BridgeHoles(outer, holes), extrude, false);
    }

    //Merges holes into the outer ring: each hole (rightmost first) is joined to the closest ring vertex it can
    //see by a seam walked in both directions (outer..P, M..hole..M, P..outer). The result is a single,
    //weakly-simple ring - its seam vertices repeat, which TriangulateEarClipping explicitly tolerates.
    internal static List<Vector3> BridgeHoles(IList<Vector3> outer, IList<IList<Vector3>> holes)
    {
        List<Vector3> ring = new List<Vector3>(outer);
        if (SignedGroundArea(ring) < 0d)
            ring.Reverse();
        List<List<Vector3>> pending = new List<List<Vector3>>();
        foreach (var hole in holes)
        {
            if (hole == null || hole.Count < 3)
                continue;
            List<Vector3> h = new List<Vector3>(hole);
            if (SignedGroundArea(h) > 0d)
                h.Reverse();    // holes run the opposite way to the outer ring
            pending.Add(h);
        }
        pending.Sort((a, b) => b.Max(p => p.x).CompareTo(a.Max(p => p.x)));

        for (int hi = 0; hi < pending.Count; hi++)
        {
            List<Vector3> hole = pending[hi];
            int m = 0;
            for (int i = 1; i < hole.Count; i++)
                if (hole[i].x > hole[m].x)
                    m = i;
            Vector3 mp = hole[m];
            // candidate ring vertices, closest first; keep the first whose seam crosses no edge
            int[] order = Enumerable.Range(0, ring.Count).OrderBy(i => (ring[i] - mp).sqrMagnitude).ToArray();
            int p = order[0];
            foreach (int candidate in order)
            {
                if (!SeamCrossesEdges(mp, ring[candidate], ring) && !pending.Skip(hi).Any(other => SeamCrossesEdges(mp, ring[candidate], other)))
                {
                    p = candidate;
                    break;
                }
            }
            List<Vector3> merged = new List<Vector3>(ring.Count + hole.Count + 2);
            merged.AddRange(ring.Take(p + 1));
            for (int k = 0; k <= hole.Count; k++)
                merged.Add(hole[(m + k) % hole.Count]);
            merged.Add(ring[p]);
            merged.AddRange(ring.Skip(p + 1));
            ring = merged;
        }
        return ring;
    }

    //whether segment a-b properly crosses any edge of ring (touching at a shared endpoint doesn't count)
    private static bool SeamCrossesEdges(Vector3 a, Vector3 b, IList<Vector3> ring)
    {
        for (int i = 0; i < ring.Count; i++)
        {
            Vector3 c = ring[i], d = ring[(i + 1) % ring.Count];
            if (c == a || c == b || d == a || d == b)
                continue;
            double d1 = Orient(c, d, a), d2 = Orient(c, d, b), d3 = Orient(a, b, c), d4 = Orient(a, b, d);
            if (((d1 > 0d && d2 < 0d) || (d1 < 0d && d2 > 0d)) && ((d3 > 0d && d4 < 0d) || (d3 < 0d && d4 > 0d)))
                return true;
        }
        return false;

        static double Orient(Vector3 o, Vector3 p, Vector3 q) => ((double)p.x - o.x) * ((double)q.z - o.z) - ((double)p.z - o.z) * ((double)q.x - o.x);
    }

    protected string GetNodePositionsText()
    {
        if (osmObj.Element.Type == OsmGeoType.Node)
        {
            Node node = (Node)osmObj.Element;
            return $"lat={node.Latitude} lon={node.Longitude}";
        }
        else
        {
            // StringBuilder rather than string += in a loop, which re-copied the whole string for every node
            StringBuilder text = new StringBuilder();
            foreach (Node node in osmObj.SubNodes)
            {
                text.Append("id=").Append(node.Id).Append(" lat=").Append(node.Latitude).Append(" lon=").Append(node.Longitude).Append('\n');
            }
            return text.ToString();
        }
    }

    protected string GetMiscellaneous()
    {
        StringBuilder text = new StringBuilder();
        foreach (var tag in osmObj.Element.Tags)
        {
            if (tag.Key != "name" && tag.Key != "amenity" && tag.Key != "source" && tag.Key != "surface" && tag.Key != "ele" && tag.Key != "building" && tag.Key != "height")
                text.Append(tag.Key).Append(" = ").Append(tag.Value).Append('\n');
        }
        return text.ToString();
    }

    public static float ComputeDist(Vector3 pos1, Vector3 pos2)
    {
        return (pos1 - pos2).magnitude;
    }

    public static Color? Convert(string strColor)
    {
        switch (strColor)
        {
            case "cream":
                return new Color(1.00f, 0.99f, 0.82f);
            case "sand":
                return new Color(0.76f, 0.70f, 0.50f);
            case "rgb(114,␣200,␣251)":
                return new Color32(114, 200, 251, 255);
            default:
                if (strColor.Contains("rgb"))
                {
                    try
                    {
                        int ind1 = strColor.IndexOf(',');
                        byte r = byte.Parse(strColor.Substring(4, ind1 - 4), CultureInfo.InvariantCulture);
                        int ind2 = strColor.IndexOf(',', ind1 + 1);
                        byte g = byte.Parse(strColor.Substring(ind1 + 1, ind2 - ind1 - 1), CultureInfo.InvariantCulture);
                        byte b = byte.Parse(strColor.Substring(ind2 + 1, strColor.IndexOf(')') - ind2 - 1), CultureInfo.InvariantCulture);
                        return new Color32(r, g, b, 255);
                    }
                    catch (System.Exception exc)
                    {
                        Debug.LogWarning(exc.Message);
                        return null;
                    }
                }
                string newStrColor = strColor.Replace("_", "");
                if (ColorUtility.TryParseHtmlString(newStrColor, out Color col))
                    return col;
                else
                    return null;
        }
    }

    public CityObject[] GetNeighbors(float radius)      //obtient le nombre d'objets voisins du même type dont une partie se trouve dans un rayon donné (en m)
    {
        List<CityObject> neighbors = new List<CityObject>();
        IReadOnlyList<CityObject> cityObjects = osmObj.Loader.CityObjects;
        int indObj = osmObj.Loader.IndexOf(this);
        int nNeighbors = osmObj.Loader.Main.nNeighbors, objLength = cityObjects.Count;
        int begin = nNeighbors < 0 || nNeighbors > objLength ? 0 : Mathf.Max(0, indObj - Mathf.CeilToInt(nNeighbors / 2f));
        int count = nNeighbors < 0 || nNeighbors > objLength ? objLength - 1 : nNeighbors;
        if (nNeighbors >= 0 && nNeighbors <= objLength && indObj + Mathf.FloorToInt(nNeighbors / 2f) > objLength - 1)
            begin = objLength - 1 - nNeighbors;
        for (int i = begin; i <= begin + count; i++)
        {
            CityObject cityObj = cityObjects[i];
            if (cityObj.osmObj.Element.Id != osmObj.Element.Id && cityObj.type == type)
            {
                // a standalone-node city object (e.g. nBuildingNodes/nHighwayNodes set to load isolated
                // nodes) has no SubNodes of its own (see OsmObject.SetSubElements - a single node isn't a
                // polygon with sub-nodes, it IS the point) - fall back to its own single position instead
                Node[] neighborNodes = cityObj.osmObj.SubNodes ?? new[] { (Node)cityObj.osmObj.Element };
                foreach (var node in neighborNodes)
                {
                    Vector3? pos = GetNodePosition(node);
                    if (pos == null || Barycenter == null)
                        continue;
                    float d = ComputeDist(pos.Value, Barycenter.Value);
                    float dx = Mathf.Abs(pos.Value.x - Barycenter.Value.x);
                    float dz = Mathf.Abs(pos.Value.z - Barycenter.Value.z);
                    float xRadius = radius * Mathf.Cos(Mathf.Atan2(dz, dx));
                    float zRadius = radius * Mathf.Sin(Mathf.Atan2(dz, dx));
                    Vector3 realRadius = new Vector3(xRadius * osmObj.Loader.Main.xMeterScale, 0, zRadius * osmObj.Loader.Main.zMeterScale);
                    if (d < realRadius.magnitude && cityObj.Elevation == Elevation)
                    {
                        neighbors.Add(cityObj);
                        break;
                    }
                }
            }
        }
        return neighbors.ToArray();
    }

    public float GetOrientation()       //obtient l'angle d'orientation de l'objet urbain en degrés
    {
        Vector3 minCoord = osmObj.Loader.Main.GetTerrainCoords(osmObj.Bounds.MinLat, osmObj.Bounds.MinLon);
        Vector3[] pos = GetNodePositions(osmObj.SubNodes);
        float l = 1, w = 1;
        foreach (var vect in pos)
        {
            if (vect == minCoord)
                return 0;
            if (vect.x == minCoord.x)
            {
                w = vect.z - minCoord.z;
            }
            else
            {
                if (vect.z == minCoord.z)
                {
                    l = vect.x - minCoord.x;
                }
            }
        }
        return Mathf.Atan2(w, l) * 180 / Mathf.PI;
    }

}
