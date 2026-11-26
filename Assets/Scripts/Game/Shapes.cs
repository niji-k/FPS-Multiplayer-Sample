using System.Collections.Generic;
using UnityEngine;

namespace Fps.Game
{
    /// <summary>
    /// Character and bullet visuals from Unity primitives (A17): 1 capsule, 2 cube, 3 cone on a short
    /// cylinder base. Unity has no cone primitive, so the cone mesh is generated in code (no asset).
    /// Every shape is 1.8 m tall with its feet at the root, matching the collision capsule (A14).
    /// </summary>
    public static class Shapes
    {
        public const float Height = GameConstants.PlayerHeight;

        private static Mesh coneMesh;
        private static readonly Dictionary<Color, Material> Cache = new Dictionary<Color, Material>();

        /// <summary>
        /// Path under Resources of the one plain material every runtime shape is tinted from (A21).
        /// A project asset makes player builds carry its shader (Standard); a primitive's default
        /// material is not referenced by any built scene, so builds strip its shader (pink, C8b).
        /// </summary>
        public const string BaseMaterialPath = "Materials/Plain";

        private static Material baseMaterial;

        private static Material Base
        {
            get
            {
                if (baseMaterial == null)
                {
                    baseMaterial = Resources.Load<Material>(BaseMaterialPath);
                    if (baseMaterial == null)
                    {
                        Debug.LogError($"Shapes: Resources/{BaseMaterialPath}.mat is missing; shapes will render pink.");
                        baseMaterial = new Material(Shader.Find("Standard"));
                    }
                }
                return baseMaterial;
            }
        }

        /// <summary>A new copy of the plain material in this colour.</summary>
        public static Material Tinted(Color color) => new Material(Base) { color = color };

        /// <summary>One shared copy per colour (characters, visor, bullets).</summary>
        private static Material Shared(Color color)
        {
            if (!Cache.TryGetValue(color, out Material mat) || mat == null)
            {
                mat = Tinted(color);
                Cache[color] = mat;
            }
            return mat;
        }

        public static Color ColorOf(uint characterId)
        {
            switch (characterId)
            {
                case 1: return new Color(0.20f, 0.55f, 0.95f); // Capsule: blue
                case 2: return new Color(0.95f, 0.55f, 0.15f); // Cube: orange
                case 3: return new Color(0.30f, 0.80f, 0.35f); // Cone: green
                default: return Color.magenta;
            }
        }

        /// <summary>
        /// Builds the body for <paramref name="characterId"/> under <paramref name="root"/> (feet at the
        /// root, facing +Z). A dark visor at eye height shows where the character looks.
        /// </summary>
        public static GameObject BuildCharacter(Transform root, uint characterId)
        {
            var body = new GameObject("Body " + characterId);
            body.transform.SetParent(root, false);
            Color color = ColorOf(characterId);

            switch (characterId)
            {
                case 2:
                    Part(body.transform, PrimitiveType.Cube, color, new Vector3(0f, Height / 2f, 0f), new Vector3(0.8f, Height, 0.8f));
                    break;
                case 3:
                {
                    const float baseHeight = 0.3f;
                    Part(body.transform, PrimitiveType.Cylinder, color * 0.8f, new Vector3(0f, baseHeight / 2f, 0f),
                        new Vector3(0.8f, baseHeight / 2f, 0.8f)); // Cylinder primitive is 2 m tall.
                    var cone = new GameObject("Cone");
                    cone.transform.SetParent(body.transform, false);
                    cone.transform.localPosition = new Vector3(0f, baseHeight, 0f);
                    cone.transform.localScale = new Vector3(0.4f, Height - baseHeight, 0.4f);
                    cone.AddComponent<MeshFilter>().sharedMesh = ConeMesh();
                    cone.AddComponent<MeshRenderer>().sharedMaterial = Shared(color);
                    break;
                }
                default:
                    // Capsule primitive: 2 m tall, radius 0.5.
                    Part(body.transform, PrimitiveType.Capsule, color, new Vector3(0f, Height / 2f, 0f),
                        new Vector3(0.8f, Height / 2f, 0.8f));
                    break;
            }

            // Visor: in front at eye height.
            float front = characterId == 3 ? 0.17f : 0.4f;
            Part(body.transform, PrimitiveType.Cube, new Color(0.08f, 0.08f, 0.1f),
                new Vector3(0f, GameConstants.EyeHeight, front), new Vector3(0.36f, 0.12f, 0.12f));
            return body;
        }

        public static GameObject BuildBullet(Transform parent, float radius)
        {
            GameObject go = Part(parent, PrimitiveType.Sphere, new Color(1f, 0.92f, 0.3f), Vector3.zero, Vector3.one * Mathf.Max(0.05f, radius) * 2f);
            go.name = "Bullet";
            return go;
        }

        private static GameObject Part(Transform parent, PrimitiveType type, Color color, Vector3 localPos, Vector3 scale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Object.Destroy(go.GetComponent<Collider>()); // Visual only; the server owns hits.
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var renderer = go.GetComponent<Renderer>();
            renderer.sharedMaterial = Shared(color);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return go;
        }

        /// <summary>Unit cone: base radius 1 at y = 0, apex at y = 1, with a base cap.</summary>
        private static Mesh ConeMesh()
        {
            if (coneMesh != null) return coneMesh;
            const int n = 24;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            float slope = 1f / Mathf.Sqrt(2f); // Normal tilt for radius 1, height 1.

            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n, am = (a0 + a1) / 2f;
                var p0 = new Vector3(Mathf.Sin(a0), 0f, Mathf.Cos(a0));
                var p1 = new Vector3(Mathf.Sin(a1), 0f, Mathf.Cos(a1));
                int s = vertices.Count;
                vertices.Add(p0); normals.Add(new Vector3(p0.x * slope, slope, p0.z * slope));
                vertices.Add(Vector3.up); normals.Add(new Vector3(Mathf.Sin(am) * slope, slope, Mathf.Cos(am) * slope));
                vertices.Add(p1); normals.Add(new Vector3(p1.x * slope, slope, p1.z * slope));
                triangles.Add(s); triangles.Add(s + 2); triangles.Add(s + 1); // Clockwise seen from outside.

                int c = vertices.Count;
                vertices.Add(Vector3.zero); normals.Add(Vector3.down);
                vertices.Add(p0); normals.Add(Vector3.down);
                vertices.Add(p1); normals.Add(Vector3.down);
                triangles.Add(c); triangles.Add(c + 2); triangles.Add(c + 1);
            }

            coneMesh = new Mesh { name = "Cone" };
            coneMesh.SetVertices(vertices);
            coneMesh.SetNormals(normals);
            coneMesh.SetTriangles(triangles, 0);
            coneMesh.RecalculateBounds();
            return coneMesh;
        }
    }
}
