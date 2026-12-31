using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    public class CityInput
    {
        public HeightGrid terrain;
        public List<Site> sites = new List<Site>();
        public List<(List<Vector2> pts, float width)> drawn = new List<(List<Vector2>, float)>();
        public List<Footprint> models = new List<Footprint>();
        public CityGeneratorSettings settings;
    }

    public class CityResult
    {
        public HeightGrid terrain;  // graded
        public bool graded;
        public MeshData streets = new MeshData(), highways = new MeshData(), markings = new MeshData(),
                        junctions = new MeshData(), kerbs = new MeshData(), foundations = new MeshData();
        public List<Placement> buildings = new List<Placement>();
        public List<Line> lines;
        public List<(Vector2 center, float radius)> cityAreas = new List<(Vector2, float)>();
        public int cityCount, highwayCount, junctionCount;
        public float steepest;
    }

    /// <summary>Runs all features. Independent of the scene.</summary>
    public static class Pipeline
    {
        public static CityResult Run(CityInput input, Action<string, float> progress = null)
        {
            var s = input.settings;
            var terrain = input.terrain;
            progress?.Invoke("Street grids", 0.05f);
            var cities = City.Merge(input.sites, s);
            foreach (var c in cities) c.BuildGrid(terrain, s);
            cities.RemoveAll(c => c.edges.Count == 0);
            if (cities.Count == 0 && input.drawn.Count == 0)
                throw new InvalidOperationException("No streets fit. Check city radius, block size, max slope and that markers are over the terrain.");

            float streetW = ProfileWidth(s.streetProfile, s.streetWidth);
            float highwayW = ProfileWidth(s.highwayProfile, s.highwayWidth);
            var lines = new List<Line>();
            foreach (var city in cities)
                foreach (var (a, b) in city.edges)
                    lines.Add(new Line(new List<Vector2> { city.nodes[a], city.nodes[b] }, streetW, 0));

            progress?.Invoke("Routing highways", 0.15f);
            var result = new CityResult { cityCount = cities.Count, lines = lines };
            foreach (var city in cities)
                foreach (var disc in city.discs)
                    result.cityAreas.Add((disc.pos, disc.radius));
            var built = new List<List<Vector2>>();
            foreach (var (i, j) in Highways.Links(cities))
            {
                City a = cities[i], b = cities[j];
                var na = a.nodes.OrderBy(p => (p - b.center).sqrMagnitude).First();
                var nb = b.nodes.OrderBy(p => (p - na).sqrMagnitude).First();
                var route = Highways.AStar(terrain, cities, na, nb, s);
                foreach (var piece in Highways.FollowExisting(route, built, highwayW * 1.5f))
                {
                    built.Add(piece);
                    lines.Add(new Line(piece, highwayW, 1));
                }
                result.highwayCount++;
            }
            foreach (var (pts, w) in input.drawn)
            {
                float width = w > 0 ? w : streetW;
                lines.Add(new Line(pts, width, width >= highwayW ? 1 : 2));
            }

            progress?.Invoke("Junctions", 0.3f);
            var graph = RoadNetwork.Split(lines);
            // first pass finds the junctions, so each can get a level base
            var chains = RoadNetwork.Chains(graph, out var ids);
            var shapes = Junctions.Solve(chains, ids, s.cornerRadius).shapes;
            foreach (var shape in shapes)
                shape.z = shape.polys.SelectMany(p => p).Average(p => terrain.HeightOrNear(p.x, p.y));

            progress?.Invoke("Grading highways", 0.4f);
            var segments = new List<Segment>();
            if (graph.edges.Values.Any(e => e.kind == 1))
                segments = Grading.HighwayProfile(terrain, graph, shapes, s, out result.steepest);
            chains = RoadNetwork.Chains(graph, out ids);
            var roads = Junctions.Solve(chains, ids, s.cornerRadius).roads;
            if (segments.Count > 0 || shapes.Count > 0)
            {
                progress?.Invoke("Cut and fill", 0.5f);
                terrain = Grading.Flatten(terrain, segments, shapes, s.shoulderBlend, Mathf.Max(streetW, highwayW));
                result.graded = true;
            }
            result.terrain = terrain;
            result.junctionCount = shapes.Count;

            progress?.Invoke("Road meshes", 0.65f);
            foreach (var c in roads)
            {
                bool big = c.kind == 1;
                var custom = big ? s.highwayProfile : s.streetProfile;
                bool standard = Mathf.Abs(c.width - (big ? highwayW : streetW)) <= 0.01f;
                var profile = custom != null && custom.Count > 1 && standard ? custom : Deck(c.width, s.skirtDepth);
                var path = Drape(terrain, Geo.Respace(c.trimmed, s.pointDistance), c.width, s.roadLift, big, out var bank);
                (big ? result.highways : result.streets).Sweep(path, bank, profile);
                if (s.laneMarkings) Dashes(result.markings, path, bank, big ? 6 : 3, big ? 4 : 3);
            }

            progress?.Invoke("Junction surfaces", 0.75f);
            var kerb = new List<Vector2> { new Vector2(-0.2f, -s.skirtDepth), new Vector2(-0.2f, 0.15f),
                                           new Vector2(0.2f, 0.15f), new Vector2(0.2f, -s.skirtDepth) };
            Vector3 Lift(Vector2 p) => new Vector3(p.x, terrain.HeightOrNear(p.x, p.y) + s.roadLift, p.y);
            foreach (var cluster in JunctionSurface.Cluster(shapes))
            {
                var surface = JunctionSurface.Build(cluster);
                var mesh = result.junctions;
                int k = mesh.vertices.Count;
                foreach (var p in surface.points) { mesh.vertices.Add(Lift(p)); mesh.uvs.Add(p); }
                foreach (var t in surface.triangles) foreach (int i in t) mesh.triangles.Add(k + i);
                foreach (var line in surface.kerbs)
                    result.kerbs.Sweep(Geo.Respace(line, s.pointDistance).Select(Lift).ToList(), null, kerb);
            }

            progress?.Invoke("Buildings", 0.85f);
            var index = new SegmentIndex(s.blockSize);
            foreach (var line in lines)
                for (int i = 1; i < line.pts.Count; i++) index.Add(line.pts[i - 1], line.pts[i], line.width * 0.5f);
            if (input.models.Count > 0)
            {
                var occupancy = new Buildings.Occupancy(s.blockSize);
                var rng = new System.Random(s.seed);
                foreach (var city in cities)
                    Buildings.Place(terrain, city, input.models, index, occupancy, s, rng, result.buildings);
                foreach (var b in result.buildings)
                    if (b.top - b.bottom > 0.05f) result.foundations.Box(b.rect, b.bottom - 0.3f, b.top);
            }
            return result;
        }

        static float ProfileWidth(List<Vector2> profile, float fallback)
        {
            if (profile == null || profile.Count < 2) return fallback;
            float w = profile.Max(p => p.x) - profile.Min(p => p.x);
            if (w <= 0) throw new InvalidOperationException("A road profile has no width along X.");
            return w;
        }

        static List<Vector2> Deck(float width, float depth)
        {
            float half = width * 0.5f;
            return new List<Vector2> { new Vector2(-half, -depth), new Vector2(-half, 0), new Vector2(half, 0), new Vector2(half, -depth) };
        }

        /// <summary>Puts road points on the ground; streets bank with it, highways stay level across.</summary>
        static List<Vector3> Drape(HeightGrid terrain, List<Vector2> pts, float width, float lift, bool level, out List<float> bank)
        {
            var path = new List<Vector3>();
            bank = new List<float>();
            for (int i = 0; i < pts.Count; i++)
            {
                var p = pts[i];
                var d = (pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)]).normalized;
                var right = new Vector2(d.y, -d.x) * (width * 0.5f);
                float zr = terrain.HeightOrNear(p.x + right.x, p.y + right.y);
                float zl = terrain.HeightOrNear(p.x - right.x, p.y - right.y);
                float zc = terrain.HeightOrNear(p.x, p.y);
                float y = level ? Mathf.Max(zc, Mathf.Max(zl, zr)) : Mathf.Max(zc, (zl + zr) * 0.5f);
                path.Add(new Vector3(p.x, y + lift, p.y));
                bank.Add(level ? 0 : Mathf.Atan2(zr - zl, width));
            }
            return path;
        }

        /// <summary>Lane dashes cut from the road path itself, so they stay on it.</summary>
        static void Dashes(MeshData mesh, List<Vector3> path, List<float> bank, float length, float gap)
        {
            var at = new float[path.Count];
            for (int i = 1; i < path.Count; i++) at[i] = at[i - 1] + Vector3.Distance(path[i], path[i - 1]);
            float total = at[path.Count - 1];
            var flat = new List<Vector2> { new Vector2(-0.15f, 0.08f), new Vector2(0.15f, 0.08f) };
            for (float t = gap; t + length <= total - gap; t += length + gap)
            {
                var pts = new List<Vector3>();
                var tilts = new List<float>();
                void Sample(float d)
                {
                    int i = 0;
                    while (i < path.Count - 2 && at[i + 1] < d) i++;
                    float f = (d - at[i]) / Mathf.Max(1e-5f, at[i + 1] - at[i]);
                    pts.Add(Vector3.Lerp(path[i], path[i + 1], f));
                    tilts.Add(Mathf.Lerp(bank[i], bank[i + 1], f));
                }
                Sample(t);
                for (int i = 0; i < path.Count; i++)
                    if (at[i] > t + 0.05f && at[i] < t + length - 0.05f) { pts.Add(path[i]); tilts.Add(bank[i]); }
                Sample(t + length);
                mesh.Sweep(pts, tilts, flat);
            }
        }
    }
}
