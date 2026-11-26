using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Fps.Game
{
    /// <summary>
    /// The shared map file (A15). The server repo owns <c>config/arena.map</c>; <c>Tools/SyncMap.ps1</c>
    /// copies it to <c>Assets/Resources/Maps/arena.map.txt</c>. Text, meters, Y up, '#' comments:
    /// <code>
    /// bounds minx miny minz  maxx maxy maxz        (miny is the kill height)
    /// box    cx cy cz  sx sy sz  yaw_deg pitch_deg (yaw about Y, then pitch about the box's local X)
    /// spawn  x y z  yaw_deg                        (feet position)
    /// </code>
    /// </summary>
    public sealed class ArenaMap
    {
        public const string ResourcePath = "Maps/arena.map";

        public struct Box
        {
            public Vector3 Center;
            public Vector3 Size;
            public float Yaw;
            public float Pitch;
            public Quaternion Rotation => Quaternion.Euler(Pitch, Yaw, 0f); // Unity applies Y, then local X.
        }

        public struct Spawn
        {
            public Vector3 Position;
            public float Yaw;
        }

        public Bounds Bounds;
        public readonly List<Box> Boxes = new List<Box>();
        public readonly List<Spawn> Spawns = new List<Spawn>();
        public readonly List<string> Warnings = new List<string>();

        /// <summary>Loads the synced map from Resources. Null (and an error log) if it is missing.</summary>
        public static ArenaMap LoadFromResources()
        {
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null)
            {
                Debug.LogError($"[Map] Resources/{ResourcePath}.txt not found. Run Tools/SyncMap.ps1.");
                return null;
            }
            ArenaMap map = Parse(asset.text);
            foreach (string w in map.Warnings) Debug.LogWarning("[Map] " + w);
            return map;
        }

        /// <summary>Parses the A15 format. Bad lines are skipped with a warning.</summary>
        public static ArenaMap Parse(string text)
        {
            var map = new ArenaMap();
            bool hasBounds = false;
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int hash = line.IndexOf('#');
                if (hash >= 0) line = line.Substring(0, hash);
                string[] t = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length == 0) continue;

                string kind = t[0].ToLowerInvariant();
                int expected = kind == "bounds" ? 6 : kind == "box" ? 8 : kind == "spawn" ? 4 : -1;
                if (expected < 0) { map.Warnings.Add($"line {i + 1}: unknown keyword '{t[0]}'"); continue; }
                if (t.Length - 1 != expected || !TryFloats(t, out float[] f))
                {
                    map.Warnings.Add($"line {i + 1}: '{kind}' needs {expected} numbers");
                    continue;
                }

                switch (kind)
                {
                    case "bounds":
                        var min = new Vector3(f[0], f[1], f[2]);
                        var max = new Vector3(f[3], f[4], f[5]);
                        map.Bounds.SetMinMax(Vector3.Min(min, max), Vector3.Max(min, max));
                        hasBounds = true;
                        break;
                    case "box":
                        map.Boxes.Add(new Box
                        {
                            Center = new Vector3(f[0], f[1], f[2]),
                            Size = new Vector3(Mathf.Abs(f[3]), Mathf.Abs(f[4]), Mathf.Abs(f[5])),
                            Yaw = f[6],
                            Pitch = f[7],
                        });
                        break;
                    case "spawn":
                        map.Spawns.Add(new Spawn { Position = new Vector3(f[0], f[1], f[2]), Yaw = f[3] });
                        break;
                }
            }
            if (!hasBounds)
            {
                map.Warnings.Add("no 'bounds' line; using the boxes' extent");
                var b = new Bounds(Vector3.zero, Vector3.zero);
                foreach (Box box in map.Boxes) b.Encapsulate(new Bounds(box.Center, box.Size));
                b.Expand(new Vector3(0f, 20f, 0f));
                map.Bounds = b;
            }
            return map;
        }

        private static bool TryFloats(string[] tokens, out float[] values)
        {
            values = new float[tokens.Length - 1];
            for (int i = 1; i < tokens.Length; i++)
                if (!float.TryParse(tokens[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i - 1])
                    || float.IsNaN(values[i - 1]) || float.IsInfinity(values[i - 1]))
                    return false;
            return true;
        }

        // ---------- Building ----------

        public enum Kind { Floor, Wall, Platform, Ramp }

        /// <summary>The file has no types, so the colour comes from the shape (A15: client colours by type).</summary>
        public Kind Classify(Box box)
        {
            if (Mathf.Abs(box.Pitch) > 0.01f) return Kind.Ramp;
            float top = box.Center.y + box.Size.y * 0.5f;
            float horizontal = Mathf.Min(box.Size.x, box.Size.z);
            if (top <= 0.05f) return Kind.Floor; // Ground level is y = 0.
            if (box.Size.y >= 1.5f && horizontal <= 1.5f) return Kind.Wall;
            return Kind.Platform;
        }

        /// <summary>
        /// Builds the boxes under <paramref name="parent"/> as Unity cubes with BoxColliders,
        /// so the CharacterController walks on them. No textures, no props (U3).
        /// </summary>
        public void Build(Transform parent)
        {
            var materials = new Dictionary<Kind, Material>();
            for (int i = 0; i < Boxes.Count; i++)
            {
                Box box = Boxes[i];
                Kind kind = Classify(box);
                GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = $"{kind} {i}";
                go.transform.SetParent(parent, false);
                go.transform.localPosition = box.Center;
                go.transform.localRotation = box.Rotation;
                go.transform.localScale = box.Size;
                var renderer = go.GetComponent<MeshRenderer>();
                if (!materials.TryGetValue(kind, out Material mat))
                {
                    mat = Shapes.Tinted(ColorOf(kind));
                    mat.name = "Map " + kind;
                    materials[kind] = mat;
                }
                renderer.sharedMaterial = mat;
            }
        }

        public static Color ColorOf(Kind kind)
        {
            switch (kind)
            {
                case Kind.Floor: return new Color(0.42f, 0.44f, 0.46f);
                case Kind.Wall: return new Color(0.78f, 0.78f, 0.76f);
                case Kind.Platform: return new Color(0.50f, 0.60f, 0.72f);
                default: return new Color(0.72f, 0.62f, 0.48f);
            }
        }
    }
}
