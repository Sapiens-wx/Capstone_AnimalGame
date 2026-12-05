using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    [UxmlElement]
    public partial class StartMenuGlobeElement : VisualElement
    {
        private const int LatitudeSegments = 48;
        private const int LongitudeSegments = 32;
        private const int RowWidth = LongitudeSegments + 1;
        private const float AxisTilt = 30f * Mathf.Deg2Rad;
        private const float EquatorSpeed = 24f;
        private static readonly Vertex[] UnitSurface = CreateSurface();
        private static readonly ushort[] SurfaceTriangles = CreateTriangles();
        private readonly Vertex[] drawVertices = new Vertex[UnitSurface.Length];
        private double elapsed;

        [UxmlAttribute]
        public Texture2D contourTexture { get; set; }

        public StartMenuGlobeElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        internal void SetElapsed(double seconds)
        {
            elapsed = seconds;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            Rect bounds = contentRect;
            float radius = Mathf.Min(bounds.width, bounds.height) * .5f;
            if (contourTexture == null || !(radius > 0f)) return;

            Vector2 center = bounds.center;
            // One repeat covers 180 degrees of longitude. Positive phase rotates toward screen left-down.
            float phase = (float)(elapsed * EquatorSpeed / (Math.PI * radius) % 1d);
            for (int i = 0; i < UnitSurface.Length; i++)
            {
                Vertex vertex = UnitSurface[i];
                vertex.position = new Vector3(center.x + vertex.position.x * radius,
                    center.y + vertex.position.y * radius, Vertex.nearZ);
                vertex.uv.x += phase;
                drawVertices[i] = vertex;
            }

            MeshWriteData mesh = context.Allocate(drawVertices.Length, SurfaceTriangles.Length, contourTexture);
            mesh.SetAllVertices(drawVertices);
            mesh.SetAllIndices(SurfaceTriangles);
        }

        private static Vertex[] CreateSurface()
        {
            var surface = new Vertex[(LatitudeSegments + 1) * RowWidth];
            float sinTilt = Mathf.Sin(AxisTilt);
            float cosTilt = Mathf.Cos(AxisTilt);
            Vector2 north = new Vector2(-sinTilt, -cosTilt);
            Vector2 east = new Vector2(cosTilt, -sinTilt);

            // Project only the front hemisphere, so the texture compresses naturally at the limb.
            for (int row = 0; row <= LatitudeSegments; row++)
            {
                float v = 1f - (float)row / LatitudeSegments;
                float latitude = (v - .5f) * Mathf.PI;
                float parallelRadius = Mathf.Max(0f, Mathf.Cos(latitude));
                Vector2 parallelCenter = north * Mathf.Sin(latitude);
                for (int column = 0; column <= LongitudeSegments; column++)
                {
                    float u = (float)column / LongitudeSegments;
                    float longitude = (u - .5f) * Mathf.PI;
                    Vector2 point = parallelCenter + east * (parallelRadius * Mathf.Sin(longitude));
                    surface[row * RowWidth + column] = new Vertex
                    {
                        position = new Vector3(point.x, point.y, Vertex.nearZ),
                        uv = new Vector2(u, v),
                        tint = Color.white
                    };
                }
            }
            return surface;
        }

        private static ushort[] CreateTriangles()
        {
            var triangles = new ushort[LatitudeSegments * LongitudeSegments * 6];
            int index = 0;
            for (int row = 0; row < LatitudeSegments; row++)
            for (int column = 0; column < LongitudeSegments; column++)
            {
                int topLeft = row * RowWidth + column;
                int bottomLeft = topLeft + RowWidth;
                triangles[index++] = (ushort)topLeft;
                triangles[index++] = (ushort)(topLeft + 1);
                triangles[index++] = (ushort)bottomLeft;
                triangles[index++] = (ushort)(topLeft + 1);
                triangles[index++] = (ushort)(bottomLeft + 1);
                triangles[index++] = (ushort)bottomLeft;
            }
            return triangles;
        }
    }
}
