using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZombieGame.EditorTools
{
    /// <summary>One of the 16 x 4 colours of the palette texture (column from the left, row from the top).</summary>
    public readonly struct Cell
    {
        public readonly int col, row;
        public Cell(int c, int r) { col = c; row = r; }

        /// <summary>0 = top of the gradient (light), 1 = bottom (dark).</summary>
        public Vector2 At(float v) => new Vector2((col + 0.5f) / 16f, 1f - (row + Mathf.Lerp(0.06f, 0.94f, Mathf.Clamp01(v))) / 4f);

        public static Cell Of(Vector2 uv) => new Cell(Mathf.Clamp((int)(uv.x * 16f), 0, 15), Mathf.Clamp((int)((1f - uv.y) * 4f), 0, 3));
        public Vector2 Shift(Vector2 uv, Cell to) => uv + new Vector2((to.col - col) / 16f, -(to.row - row) / 4f);
        public bool Is(int c, int r) => col == c && row == r;

        // first row: the game's own colours (make_textures.py)
        public static readonly Cell KidSkin = new Cell(0, 0), BigSkin = new Cell(1, 0), AquaSkin = new Cell(2, 0), Teal = new Cell(3, 0), Candy = new Cell(4, 0),
            NightStone = new Cell(5, 0), Glove = new Cell(6, 0), Gold = new Cell(7, 0), Grass = new Cell(8, 0), Violet = new Cell(9, 0), Cloud = new Cell(10, 0),
            Soil = new Cell(11, 0), Coral = new Cell(12, 0), SkyBlue = new Cell(13, 0), Ink = new Cell(14, 0), Plain = new Cell(15, 0);
        // Kenney
        public static readonly Cell Red = new Cell(1, 1), Blue = new Cell(3, 1), LightBlue = new Cell(5, 1), Purple = new Cell(7, 1), Pink = new Cell(9, 1),
            White = new Cell(1, 2), Salmon = new Cell(3, 2), Brown = new Cell(5, 2), Tan = new Cell(7, 2), Cream = new Cell(9, 2), Green = new Cell(11, 2),
            Yellow = new Cell(13, 2), Orange = new Cell(15, 2), Slate = new Cell(1, 3), Wood = new Cell(3, 3), Crimson = new Cell(5, 3), Pumpkin = new Cell(7, 3),
            Dark = new Cell(9, 3), Grey = new Cell(11, 3), DarkGrey = new Cell(13, 3), Lavender = new Cell(15, 3);
    }

    /// <summary>Flat-shaded triangles with palette colours, in Kenney's style.</summary>
    public sealed class MeshBuf
    {
        public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<Color32> c = new List<Color32>();
        public readonly List<int> t = new List<int>();
        static readonly Color32 One = new Color32(255, 255, 255, 255);

        public int Triangles => t.Count / 3;

        public void Tri(Vector3 a, Vector3 b, Vector3 d, Vector2 ua, Vector2 ub, Vector2 ud, Color32? color = null)
        {
            Vector3 k = Vector3.Cross(b - a, d - a);
            if (k.sqrMagnitude < 1e-16f) return;
            k.Normalize();
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(d);
            n.Add(k); n.Add(k); n.Add(k);
            uv.Add(ua); uv.Add(ub); uv.Add(ud);
            Color32 q = color ?? One;
            c.Add(q); c.Add(q); c.Add(q);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        /// <summary>A flat polygon, turned so that it faces away from <paramref name="inside"/>.</summary>
        public void Poly(IList<Vector3> p, Vector3 inside, Func<Vector3, Vector2> map, Color32? color = null)
        {
            Vector3 m = Vector3.zero, k = Vector3.zero;
            foreach (var q in p) m += q / p.Count;
            for (int i = 1; i + 1 < p.Count; i++) k += Vector3.Cross(p[i] - p[0], p[i + 1] - p[0]);
            bool flip = Vector3.Dot(k, m - inside) < 0f;
            for (int i = 1; i + 1 < p.Count; i++)
            {
                Vector3 a = p[0], b = p[flip ? i + 1 : i], d = p[flip ? i : i + 1];
                Tri(a, b, d, map(a), map(b), map(d), color);
            }
        }

        static Func<Vector3, Vector2> Grad(Cell cell, float y0, float y1, float from = 0.88f, float to = 0.10f) =>
            p => cell.At(Mathf.Lerp(from, to, Mathf.InverseLerp(y0, y1, p.y)));

        /// <summary>Box with cut edges.</summary>
        public MeshBuf Box(Vector3 at, Vector3 size, float bevel, Cell cell, Quaternion? rot = null, Color32? color = null, float light = 0.10f, float dark = 0.88f)
        {
            Vector3 h = size * 0.5f;
            float b = Mathf.Min(bevel, Mathf.Min(h.x, Mathf.Min(h.y, h.z)) * 0.95f);
            var q = rot ?? Quaternion.identity;
            var map = Grad(cell, -h.y, h.y, dark, light);
            Vector3 X(int x, int y, int z) => new Vector3(x * h.x, y * (h.y - b), z * (h.z - b));
            Vector3 Y(int x, int y, int z) => new Vector3(x * (h.x - b), y * h.y, z * (h.z - b));
            Vector3 Z(int x, int y, int z) => new Vector3(x * (h.x - b), y * (h.y - b), z * h.z);
            var local = new MeshBuf();
            for (int s = -1; s <= 1; s += 2)
            {
                local.Poly(new[] { X(s, -1, -1), X(s, 1, -1), X(s, 1, 1), X(s, -1, 1) }, Vector3.zero, map, color);
                local.Poly(new[] { Y(-1, s, -1), Y(1, s, -1), Y(1, s, 1), Y(-1, s, 1) }, Vector3.zero, map, color);
                local.Poly(new[] { Z(-1, -1, s), Z(1, -1, s), Z(1, 1, s), Z(-1, 1, s) }, Vector3.zero, map, color);
                for (int u = -1; u <= 1; u += 2)
                {
                    local.Poly(new[] { X(s, u, -1), X(s, u, 1), Y(s, u, 1), Y(s, u, -1) }, Vector3.zero, map, color);
                    local.Poly(new[] { X(s, -1, u), X(s, 1, u), Z(s, 1, u), Z(s, -1, u) }, Vector3.zero, map, color);
                    local.Poly(new[] { Y(-1, s, u), Y(1, s, u), Z(1, s, u), Z(-1, s, u) }, Vector3.zero, map, color);
                    for (int w = -1; w <= 1; w += 2) local.Poly(new[] { X(s, u, w), Y(s, u, w), Z(s, u, w) }, Vector3.zero, map, color);
                }
            }
            Add(local, Matrix4x4.TRS(at, q, Vector3.one));
            return this;
        }

        /// <summary>Turned body along +Y through (radius, height) rings, closed at both ends.</summary>
        public MeshBuf Lathe(Vector3 at, IList<Vector2> rings, int sides, Cell cell, Quaternion? rot = null, Color32? color = null, Vector3? scale = null)
        {
            var local = new MeshBuf();
            float y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var r in rings) { y0 = Mathf.Min(y0, r.y); y1 = Mathf.Max(y1, r.y); }
            var map = Grad(cell, y0, y1);
            Vector3 P(int ring, int i) { float a = 2f * Mathf.PI * i / sides; return new Vector3(Mathf.Sin(a) * rings[ring].x, rings[ring].y, Mathf.Cos(a) * rings[ring].x); }
            for (int k = 0; k + 1 < rings.Count; k++)
                for (int i = 0; i < sides; i++)
                {
                    Vector3 axis = new Vector3(0f, (rings[k].y + rings[k + 1].y) * 0.5f, 0f);
                    var p = new List<Vector3>();
                    if (rings[k].x > 1e-5f) { p.Add(P(k, i)); p.Add(P(k, i + 1)); } else p.Add(P(k, i));
                    if (rings[k + 1].x > 1e-5f) { p.Add(P(k + 1, i + 1)); p.Add(P(k + 1, i)); } else p.Add(P(k + 1, i));
                    if (p.Count > 2) local.Poly(p, axis - Vector3.up * Mathf.Sign(rings[k + 1].y - rings[k].y) * 0f, map, color);
                }
            for (int e = 0; e < 2; e++)
            {
                int k = e == 0 ? 0 : rings.Count - 1;
                if (rings[k].x <= 1e-5f) continue;
                var p = new List<Vector3>();
                for (int i = 0; i < sides; i++) p.Add(P(k, i));
                int other = e == 0 ? 1 : rings.Count - 2;
                local.Poly(p, new Vector3(0f, rings[other].y == rings[k].y ? rings[k].y - (e == 0 ? -1f : 1f) : rings[other].y, 0f), map, color);
            }
            Add(local, Matrix4x4.TRS(at, rot ?? Quaternion.identity, scale ?? Vector3.one));
            return this;
        }

        public MeshBuf Cylinder(Vector3 at, float r0, float r1, float height, int sides, Cell cell, Quaternion? rot = null, Color32? color = null) =>
            Lathe(at, new[] { new Vector2(r0, 0f), new Vector2(r1, height) }, sides, cell, rot, color);

        /// <summary>Capsule from a to b.</summary>
        public MeshBuf Capsule(Vector3 a, Vector3 b, float r, int sides, Cell cell, Color32? color = null)
        {
            float len = (b - a).magnitude;
            var rings = new List<Vector2> { new Vector2(0f, -r), new Vector2(r * 0.71f, -r * 0.71f), new Vector2(r, 0f), new Vector2(r, len), new Vector2(r * 0.71f, len + r * 0.71f), new Vector2(0f, len + r) };
            return Lathe(a, rings, sides, cell, len > 1e-6f ? Quaternion.FromToRotation(Vector3.up, b - a) : Quaternion.identity, color);
        }

        /// <summary>Ball of triangles (icosahedron, split <paramref name="level"/> times), a little irregular if wanted.</summary>
        public MeshBuf Ball(Vector3 at, Vector3 radius, int level, Cell cell, float rough = 0f, int seed = 0, Color32? color = null, Quaternion? rot = null)
        {
            float g = (1f + Mathf.Sqrt(5f)) / 2f;
            var p = new List<Vector3> { new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0), new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g), new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1) };
            var f = new List<int> { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            for (int i = 0; i < p.Count; i++) p[i] = p[i].normalized;
            for (int l = 0; l < level; l++)
            {
                var mid = new Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (mid.TryGetValue(key, out int m)) return m;
                    p.Add(((p[a] + p[b]) * 0.5f).normalized);
                    return mid[key] = p.Count - 1;
                }
                var next = new List<int>();
                for (int i = 0; i < f.Count; i += 3)
                {
                    int a = f[i], b = f[i + 1], d = f[i + 2], ab = Mid(a, b), bd = Mid(b, d), da = Mid(d, a);
                    next.AddRange(new[] { a, ab, da, b, bd, ab, d, da, bd, ab, bd, da });
                }
                f = next;
            }
            var rng = new System.Random(seed);
            if (rough > 0f) for (int i = 0; i < p.Count; i++) p[i] *= 1f + rough * ((float)rng.NextDouble() * 2f - 1f);
            var local = new MeshBuf();
            var map = Grad(cell, -radius.y, radius.y);
            for (int i = 0; i < f.Count; i += 3)
                local.Poly(new[] { Vector3.Scale(p[f[i]], radius), Vector3.Scale(p[f[i + 1]], radius), Vector3.Scale(p[f[i + 2]], radius) }, Vector3.zero, map, color);
            Add(local, Matrix4x4.TRS(at, rot ?? Quaternion.identity, Vector3.one));
            return this;
        }

        /// <summary>A flat outline (in the XY plane) with thickness along Z.</summary>
        public MeshBuf Prism(IList<Vector2> outline, float depth, Cell cell, Vector3 at = default, Quaternion? rot = null, float puff = 0f)
        {
            Vector2 mid = Vector2.zero; float y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var q in outline) { mid += q / outline.Count; y0 = Mathf.Min(y0, q.y); y1 = Mathf.Max(y1, q.y); }
            var map = Grad(cell, y0, y1);
            var local = new MeshBuf();
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 m = new Vector3(mid.x, mid.y, s * (depth * 0.5f + puff));
                for (int i = 0; i < outline.Count; i++)
                {
                    Vector2 a = outline[i], b = outline[(i + 1) % outline.Count];
                    local.Poly(new[] { m, new Vector3(a.x, a.y, s * depth * 0.5f), new Vector3(b.x, b.y, s * depth * 0.5f) }, new Vector3(mid.x, mid.y, 0f), map);
                }
            }
            for (int i = 0; i < outline.Count; i++)
            {
                Vector2 a = outline[i], b = outline[(i + 1) % outline.Count], e = b - a;
                // the outside of the edge: the outline goes round once, its signed area tells the side
                Vector3 outN = Area(outline) > 0f ? new Vector3(e.y, -e.x, 0f) : new Vector3(-e.y, e.x, 0f);
                Vector3 c0 = new Vector3((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f, 0f);
                local.Poly(new[] { new Vector3(a.x, a.y, -depth * 0.5f), new Vector3(b.x, b.y, -depth * 0.5f), new Vector3(b.x, b.y, depth * 0.5f), new Vector3(a.x, a.y, depth * 0.5f) }, c0 - outN, map);
            }
            Add(local, Matrix4x4.TRS(at, rot ?? Quaternion.identity, Vector3.one));
            return this;
        }

        static float Area(IList<Vector2> p) { float a = 0f; for (int i = 0; i < p.Count; i++) { Vector2 q = p[i], r = p[(i + 1) % p.Count]; a += q.x * r.y - r.x * q.y; } return a; }

        public MeshBuf Add(MeshBuf o, Matrix4x4 m)
        {
            int k = v.Count;
            var nm = m.inverse.transpose;
            for (int i = 0; i < o.v.Count; i++) { v.Add(m.MultiplyPoint3x4(o.v[i])); n.Add(nm.MultiplyVector(o.n[i]).normalized); uv.Add(o.uv[i]); c.Add(o.c[i]); }
            bool flip = m.determinant < 0f;
            for (int i = 0; i < o.t.Count; i += 3) { t.Add(k + o.t[i]); t.Add(k + o.t[flip ? i + 2 : i + 1]); t.Add(k + o.t[flip ? i + 1 : i + 2]); }
            return this;
        }

        /// <summary>Part of a model: the triangles that <paramref name="keep"/> accepts, with new colours.</summary>
        public MeshBuf Add(Mesh m, Matrix4x4 x, Func<int, bool> keep = null, Func<Vector3, Cell, Cell> recolour = null, Color32? color = null)
        {
            var mv = m.vertices; var mn = m.normals; var mu = m.uv; var mt = m.triangles;
            var o = new MeshBuf();
            var map = new Dictionary<int, int>();
            for (int i = 0; i < mt.Length; i += 3)
            {
                if (keep != null && !keep(i / 3)) continue;
                Vector2 mid = (mu[mt[i]] + mu[mt[i + 1]] + mu[mt[i + 2]]) / 3f;
                Cell from = Cell.Of(mid);
                Cell to = recolour != null ? recolour((mv[mt[i]] + mv[mt[i + 1]] + mv[mt[i + 2]]) / 3f, from) : from;
                bool same = to.col == from.col && to.row == from.row;
                for (int k = 0; k < 3; k++)
                {
                    int s = mt[i + k];
                    if (!same || !map.TryGetValue(s, out int d))
                    {
                        d = o.v.Count;
                        o.v.Add(mv[s]); o.n.Add(mn[s]); o.uv.Add(same ? mu[s] : from.Shift(mu[s], to)); o.c.Add(color ?? One);
                        if (same) map[s] = d;
                    }
                    o.t.Add(d);
                }
            }
            return Add(o, x);
        }

        public Bounds Bounds { get { var b = new Bounds(v.Count > 0 ? v[0] : Vector3.zero, Vector3.zero); foreach (var p in v) b.Encapsulate(p); return b; } }

        public Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name };
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }
    }

    public static class ZMeshKit
    {
        /// <summary>Number of the connected part each triangle belongs to (parts share corner positions).</summary>
        public static int[] Islands(Mesh m, out List<Bounds> bounds)
        {
            var v = m.vertices; var t = m.triangles;
            var ids = new Dictionary<Vector3Int, int>();
            var id = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * 5000f), Mathf.RoundToInt(v[i].y * 5000f), Mathf.RoundToInt(v[i].z * 5000f));
                if (!ids.TryGetValue(k, out id[i])) { id[i] = ids.Count; ids[k] = id[i]; }
            }
            var up = new int[ids.Count];
            for (int i = 0; i < up.Length; i++) up[i] = i;
            int Find(int a) { while (up[a] != a) a = up[a] = up[up[a]]; return a; }
            for (int i = 0; i < t.Length; i += 3) { up[Find(id[t[i]])] = Find(id[t[i + 1]]); up[Find(id[t[i + 1]])] = Find(id[t[i + 2]]); }
            var number = new Dictionary<int, int>();
            var r = new int[t.Length / 3];
            bounds = new List<Bounds>();
            for (int i = 0; i < r.Length; i++)
            {
                int root = Find(id[t[i * 3]]);
                if (!number.TryGetValue(root, out r[i])) { r[i] = number[root] = bounds.Count; bounds.Add(new Bounds(v[t[i * 3]], Vector3.zero)); }
                var b = bounds[r[i]];
                for (int k = 0; k < 3; k++) b.Encapsulate(v[t[i * 3 + k]]);
                bounds[r[i]] = b;
            }
            return r;
        }

        public static List<Vector2> Star(float outer, float inner, int points = 5)
        {
            var p = new List<Vector2>();
            for (int i = 0; i < points * 2; i++) { float a = Mathf.PI * i / points, r = i % 2 == 0 ? outer : inner; p.Add(new Vector2(Mathf.Sin(a) * r, Mathf.Cos(a) * r)); }
            return p;
        }

        public static List<Vector2> Heart(float s, int n = 14)
        {
            var p = new List<Vector2>();
            for (int i = 0; i < n; i++)
            {
                float a = 2f * Mathf.PI * i / n, x = 16f * Mathf.Pow(Mathf.Sin(a), 3f), y = 13f * Mathf.Cos(a) - 5f * Mathf.Cos(2f * a) - 2f * Mathf.Cos(3f * a) - Mathf.Cos(4f * a);
                p.Add(new Vector2(x, y + 2f) * (s / 34f));
            }
            return p;
        }
    }
}
