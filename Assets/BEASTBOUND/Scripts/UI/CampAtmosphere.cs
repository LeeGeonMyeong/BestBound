using UnityEngine;
using UnityEngine.UI;

namespace Beastbound.UI
{
    public sealed class CampAtmosphere : Graphic
    {
        private static readonly Vector2[] GrassBeds = {
            new Vector2(43,391), new Vector2(125,421), new Vector2(260,428),
            new Vector2(419,445), new Vector2(518,468), new Vector2(622,489),
            new Vector2(759,516), new Vector2(907,508), new Vector2(387,539), new Vector2(103,538)
        };
        private float animationTime = .7f;
        private float elapsed;
        public bool Playing { get; set; } = true;
        public RectTransform Scenery { get; set; }

        private void Update()
        {
            if (!Playing) return;
            elapsed += Time.unscaledDeltaTime;
            if (elapsed < 1f / 30f) return;
            animationTime += Mathf.Min(elapsed, .08f);
            elapsed = 0;
            if (Scenery != null)
            {
                float zoom = 1.07f + .025f * Mathf.Sin(animationTime * .9f);
                Scenery.localScale = new Vector3(zoom, zoom, 1f);
                Scenery.anchoredPosition = new Vector2(
                    640f + 23f * Mathf.Sin(animationTime * .75f),
                    -360f + 12f * Mathf.Sin(animationTime * .65f));
            }
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float time = animationTime;
            var random = new System.Random(2026);
            foreach (Vector2 bed in GrassBeds)
            {
                for (int i = 0; i < 42; i++)
                {
                    float x = bed.x + ((float)random.NextDouble() - .5f) * 87f;
                    float y = bed.y + (float)random.NextDouble() * 12f;
                    float height = 7f + (float)random.NextDouble() * (y > 480f ? 30f : 15f);
                    float sway = height * (.42f * Mathf.Sin(time * 2f - x * .028f) + .18f * Mathf.Sin(time * 4f - x * .056f));
                    var color = y > 480f ? new Color32(27, 39, 26, 155) : new Color32(102, 100, 44, 122);
                    Triangle(mesh, new Vector2(x - 1.2f, y), new Vector2(x + sway, y - height), new Vector2(x + 1.2f, y), color);
                }
            }

            float lanternPulse = (1f + Mathf.Sin(time * 3f)) * .5f;
            Glow(mesh, new Vector2(170, 139), 39f + 8f * lanternPulse, new Color32(255, 163, 67, (byte)(55f + 55f * lanternPulse)));
            Glow(mesh, new Vector2(595, 363), 62f + 12f * Mathf.Sin(time * 9f), new Color32(255, 103, 13, 112));
            for (int i = 0; i < 6; i++)
            {
                float phase = time * (4.2f + i * .36f) + i * 1.9f;
                float x = 592f + i * 3f;
                float height = 34f + 14f * Mathf.Sin(phase);
                Triangle(mesh, new Vector2(x - 6f, 376f),
                    new Vector2(x + Mathf.Sin(phase * .8f) * 10f, 376f - height),
                    new Vector2(x + 6f, 376f), new Color32(255, 148, 32, 92));
            }
            for (int i = 0; i < 41; i++)
            {
                float phase = Mathf.Repeat(time / (1f + (float)random.NextDouble() * 1.8f) + (float)random.NextDouble(), 1f);
                float x = 574f + (float)random.NextDouble() * 42f + phase * (15f + 16f * Mathf.Sin(time * 2f + i));
                float y = 373f - phase * (63f + (float)random.NextDouble() * 95f);
                byte alpha = (byte)(Mathf.Sin(Mathf.PI * phase) * 220f);
                var point = new Vector2(x, y);
                Glow(mesh, point, 8f, new Color32(255, 111, 24, (byte)(alpha / 2)));
                Triangle(mesh, point + Vector2.left * 1.8f, point + Vector2.up * 4f, point + Vector2.right * 1.8f, new Color32(255, 205, 87, alpha));
            }
        }

        private static void Glow(VertexHelper mesh, Vector2 center, float size, Color32 color)
        {
            int first = mesh.currentVertCount;
            AddVertex(mesh, center, color);
            color.a = 0;
            const int sides = 16;
            for (int i = 0; i < sides; i++)
            {
                float angle = 2f * Mathf.PI * i / sides;
                AddVertex(mesh, center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * size, color);
            }
            for (int i = 0; i < sides; i++) mesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % sides);
        }

        private static void Triangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color32 color)
        {
            int first = mesh.currentVertCount;
            AddVertex(mesh, a, color);
            AddVertex(mesh, b, color);
            AddVertex(mesh, c, color);
            mesh.AddTriangle(first, first + 1, first + 2);
        }

        private static void AddVertex(VertexHelper mesh, Vector2 point, Color32 color)
        {
            const float scale = 4f / 3f;
            mesh.AddVert(new Vector3(point.x * scale, -point.y * scale, 0f), color, Vector2.zero);
        }
    }
}
