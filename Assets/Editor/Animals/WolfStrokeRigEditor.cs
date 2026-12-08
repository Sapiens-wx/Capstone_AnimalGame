using System;
using System.Collections.Generic;
using System.IO;
using AnimalGame.Animals;
using UnityEditor;
using UnityEngine;

namespace AnimalGame.EditorTools
{
    [CustomEditor(typeof(WolfStrokeRig))]
    internal sealed class WolfStrokeRigEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var rig = (WolfStrokeRig)target;
            EditorGUILayout.HelpBox(
                "Assign one seed per bright stroke, then bake the weights.",
                MessageType.Info);
            using (new EditorGUI.DisabledScope(rig.Source == null))
                if (GUILayout.Button("Bake Stroke Weights"))
                    Bake(rig);
        }

        internal static void Bake(WolfStrokeRig rig)
        {
            if (rig.Strokes.Count == 0 || rig.Strokes.Count >= WolfStrokeRig.InfluenceCount)
                throw new InvalidOperationException("A stroke rig requires one to seven stroke entries.");
            if (rig.BakeWolfPounce && rig.Strokes.Count != WolfStrokeRig.InfluenceCount - 1)
                throw new InvalidOperationException("The wolf's layered stride requires its original seven strokes.");
            if (rig.NeutralEndPixels <= rig.NeutralStartPixels)
                throw new InvalidOperationException("The end of the neutral fade must exceed its start.");
            if (rig.Source == null || !AssetDatabase.Contains(rig))
                throw new InvalidOperationException("Save the rig asset and assign its source sprite before baking.");

            bool[] bright = ReadBrightPixels(rig.Source, out int width, out int height, out bool[] dark);
            var components = FindStrokes(rig, bright, width, height);
            BakeGrid(rig, components, width, height, out Color32[] first, out Color32[] second);

            var data = new SerializedObject(rig);
            data.FindProperty("weights0").objectReferenceValue = WriteTexture(rig, rig.Weights0, "Weights 0–3", first);
            data.FindProperty("weights1").objectReferenceValue = WriteTexture(rig, rig.Weights1, "Weights 4–7", second);
            data.FindProperty("pounceLayers").objectReferenceValue = rig.BakeWolfPounce
                ? BakePounceLayers(rig.Source, components, dark, width, height) : null;
            SerializedProperty ribbonMass = data.FindProperty("ribbonMass");
            if (rig.BakeWolfPounce)
                BakeRibbonMass(ribbonMass, components, height);
            else
                ribbonMass.ClearArray();
            data.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rig);
            AssetDatabase.SaveAssetIfDirty(rig);
        }

        private static void BakeRibbonMass(SerializedProperty target, List<Vector2>[] strokes, int height)
        {
            const int sections = WolfStrokeRig.RibbonSections;
            target.arraySize = strokes.Length * (sections + 1);
            for (int ink = 0; ink < strokes.Length; ink++)
            {
                var rows = new Vector3[sections + 1];
                RectInt crop = WolfStrokeRig.InkCrop(ink + 1);
                foreach (Vector2 pixel in strokes[ink])
                {
                    float u = Mathf.Clamp01((pixel.x - crop.x) / crop.width);
                    float v = Mathf.Clamp01((height - pixel.y - crop.y) / crop.height) * sections;
                    int row = Mathf.Min((int)v, sections - 1);
                    v -= row;
                    float diagonal = Mathf.Max(0f, u + v - 1f);
                    rows[row] += new Vector3(1f - u - v + diagonal, u - diagonal, u * (1f - v));
                    rows[row + 1] += new Vector3(v - diagonal, diagonal, u * v);
                }
                for (int row = 0; row <= sections; row++)
                {
                    Vector3 mass = rows[row];
                    float total = mass.x + mass.y;
                    mass.z = total > 0f ? mass.z / total : .5f;
                    mass.x /= strokes[ink].Count;
                    mass.y /= strokes[ink].Count;
                    target.GetArrayElementAtIndex(ink * (sections + 1) + row).vector3Value = mass;
                }
            }
        }

        private static bool[] ReadBrightPixels(Sprite sprite, out int width, out int height, out bool[] dark)
        {
            // Decode the source file in the Editor so the game texture can stay compressed and non-readable.
            string path = AssetDatabase.GetAssetPath(sprite);
            byte[] encoded = File.ReadAllBytes(path);
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(decoded, encoded)
                    || decoded.width != sprite.texture.width || decoded.height != sprite.texture.height)
                    throw new InvalidOperationException("The source must be a PNG or JPEG imported at its original dimensions.");

                Rect rect = sprite.rect;
                int left = Mathf.RoundToInt(rect.xMin);
                int bottom = Mathf.RoundToInt(rect.yMin);
                width = Mathf.RoundToInt(rect.width);
                height = Mathf.RoundToInt(rect.height);
                var bright = new bool[width * height];
                dark = new bool[bright.Length];
                Color32[] pixels = decoded.GetPixels32();
                for (int y = 0; y < height; y++)
                {
                    int row = (bottom + y) * decoded.width + left;
                    for (int x = 0; x < width; x++)
                    {
                        Color32 pixel = pixels[row + x];
                        bright[y * width + x] = pixel.a >= 128
                            && 54 * pixel.r + 183 * pixel.g + 19 * pixel.b >= 128 * 256;
                        dark[y * width + x] = pixel.a >= 128 && !bright[y * width + x];
                    }
                }
                return bright;
            }
            finally
            {
                DestroyImmediate(decoded);
            }
        }

        private static Texture2D BakePounceLayers(Sprite source, List<Vector2>[] strokes, bool[] dark, int width, int height)
        {
            int stride = width * (strokes.Length + 1);
            var pixels = new Color32[stride * height];
            for (int y = 0; y < height; y++)
            {
                int first = width, last = -1;
                for (int x = 0; x < width; x++)
                {
                    if (!dark[y * width + x]) continue;
                    first = Mathf.Min(first, x);
                    last = x;
                }
                // Reconstruct the black torso underneath the independently moving white marks.
                for (int x = first; x <= last; x++)
                    pixels[y * stride + x] = new Color32(0, 0, 0, 255);
                for (int x = width; x < stride; x++)
                    pixels[y * stride + x] = new Color32(255, 255, 255, 0);
            }
            for (int i = 0; i < strokes.Length; i++)
                foreach (Vector2 p in strokes[i])
                    pixels[(int)p.y * stride + (i + 1) * width + (int)p.x] = new Color32(255, 255, 255, 255);

            string dir = Path.GetDirectoryName(AssetDatabase.GetAssetPath(source));
            string path = Path.Combine(dir, source.name + "_PounceLayers.png").Replace('\\', '/');
            var image = new Texture2D(stride, height, TextureFormat.RGBA32, false);
            try
            {
                image.SetPixels32(pixels);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally { DestroyImmediate(image); }
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static List<Vector2>[] FindStrokes(WolfStrokeRig rig, bool[] bright, int width, int height)
        {
            var visited = new bool[bright.Length];
            var components = new List<Vector2>[rig.Strokes.Count];
            for (int i = 0; i < components.Length; i++)
            {
                var stroke = rig.Strokes[i];
                Vector2 seed = Vector2.Scale(stroke.Seed, new Vector2(width, height));
                int start = FindSeed(bright, width, seed);
                if (start < 0 || visited[start])
                    throw new InvalidOperationException(
                        $"Set an exclusive seed on the bright component for {stroke.Name}.");

                var queue = new Queue<int>();
                var component = new List<Vector2>();
                queue.Enqueue(start);
                visited[start] = true;
                while (queue.Count != 0)
                {
                    int pixel = queue.Dequeue();
                    int x = pixel % width;
                    int y = pixel / width;
                    component.Add(new Vector2(x + .5f, y + .5f));
                    for (int ny = Mathf.Max(0, y - 1); ny <= Mathf.Min(height - 1, y + 1); ny++)
                    {
                        for (int nx = Mathf.Max(0, x - 1); nx <= Mathf.Min(width - 1, x + 1); nx++)
                        {
                            int neighbor = ny * width + nx;
                            if (!bright[neighbor] || visited[neighbor]) continue;
                            visited[neighbor] = true;
                            queue.Enqueue(neighbor);
                        }
                    }
                }
                components[i] = component;
            }
            return components;
        }

        private static int FindSeed(bool[] bright, int width, Vector2 seed)
        {
            float nearest = float.PositiveInfinity;
            int found = -1;
            for (int i = 0; i < bright.Length; i++)
            {
                if (!bright[i]) continue;
                float distance = (new Vector2(i % width + .5f, i / width + .5f) - seed).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                found = i;
            }
            return found;
        }

        private static void BakeGrid(WolfStrokeRig rig, List<Vector2>[] components, int width, int height,
            out Color32[] first, out Color32[] second)
        {
            int columns = WolfStrokeRig.GridColumns;
            int rows = WolfStrokeRig.GridRows;
            int channels = WolfStrokeRig.InfluenceCount;
            var weights = new float[(columns + 1) * (rows + 1) * channels];

            for (int y = 0; y <= rows; y++)
            {
                for (int x = 0; x <= columns; x++)
                {
                    int index = (y * (columns + 1) + x) * channels;
                    Vector2 position = new Vector2(x * (float)width / columns, y * (float)height / rows);
                    float nearest = float.PositiveInfinity;
                    float strokeTotal = 0f;
                    for (int i = 0; i < components.Length; i++)
                    {
                        float distance = float.PositiveInfinity;
                        foreach (Vector2 pixel in components[i])
                            distance = Mathf.Min(distance, (position - pixel).sqrMagnitude);
                        nearest = Mathf.Min(nearest, distance);
                        float influence = 1f / (.5f + distance);
                        weights[index + i + 1] = influence * influence;
                        strokeTotal += weights[index + i + 1];
                    }

                    float fade = Mathf.InverseLerp(rig.NeutralStartPixels, rig.NeutralEndPixels, Mathf.Sqrt(nearest));
                    weights[index] = Mathf.SmoothStep(0f, 1f, fade);
                    float strokeFactor = (1f - weights[index]) / strokeTotal;
                    for (int i = 0; i < components.Length; i++)
                        weights[index + i + 1] *= strokeFactor;
                }
            }

            SoftenWeightTransitions(weights, columns + 1, rows + 1);
            PackWeights(weights, out first, out second);
        }

        private static void SoftenWeightTransitions(float[] weights, int width, int height)
        {
            const int passes = 4;
            const int channels = WolfStrokeRig.InfluenceCount;
            const float normalization = 1f / 16f;
            var scratch = new float[weights.Length];

            // Smooth spatial changes in the blend before quantizing to keep the mesh from folding.
            for (int pass = 0; pass < passes; pass++)
            {
                Array.Clear(scratch, 0, scratch.Length);
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int destination = (y * width + x) * channels;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int sampleX = Mathf.Clamp(x + dx, 0, width - 1);
                                int sampleY = Mathf.Clamp(y + dy, 0, height - 1);
                                int sample = (sampleY * width + sampleX) * channels;
                                float factor = (2 - Mathf.Abs(dx)) * (2 - Mathf.Abs(dy)) * normalization;
                                for (int i = 0; i < channels; i++)
                                    scratch[destination + i] += weights[sample + i] * factor;
                            }
                        }
                    }
                }
                Array.Copy(scratch, weights, weights.Length);
            }
        }

        private static void PackWeights(float[] weights, out Color32[] first, out Color32[] second)
        {
            const int channels = WolfStrokeRig.InfluenceCount;
            first = new Color32[weights.Length / channels];
            second = new Color32[first.Length];
            var packed = new byte[channels];
            for (int vertex = 0; vertex < first.Length; vertex++)
            {
                int index = vertex * channels;
                int largest = 0;
                int sum = 0;
                // Give rounding's remainder to the strongest influence so CPU and shader agree exactly.
                for (int i = 0; i < channels; i++)
                {
                    if (weights[index + i] > weights[index + largest]) largest = i;
                    packed[i] = (byte)Mathf.FloorToInt(weights[index + i] * 255f);
                    sum += packed[i];
                }
                packed[largest] += (byte)(255 - sum);
                first[vertex] = new Color32(packed[0], packed[1], packed[2], packed[3]);
                second[vertex] = new Color32(packed[4], packed[5], packed[6], packed[7]);
            }
        }

        private static Texture2D WriteTexture(WolfStrokeRig owner, Texture2D texture, string name, Color32[] data)
        {
            if (texture == null)
            {
                texture = new Texture2D(WolfStrokeRig.GridColumns + 1, WolfStrokeRig.GridRows + 1,
                    TextureFormat.RGBA32, false, true)
                {
                    name = name,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Point
                };
                AssetDatabase.AddObjectToAsset(texture, owner);
            }
            texture.SetPixels32(data);
            texture.Apply(false, false);
            EditorUtility.SetDirty(texture);
            return texture;
        }
    }
}
