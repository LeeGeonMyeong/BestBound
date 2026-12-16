using Beastbound.Combat;
using Beastbound.Creatures;
using UnityEngine;
using UnityEngine.UI;

namespace Beastbound.UI
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class BattleSkillEffect : Graphic
    {
        public Vector2 Source, Target;
        public CombatFeedback Feedback;
        private Texture2D atlas;
        private bool checkedAtlas;

        public override Texture mainTexture => atlas != null ? atlas : base.mainTexture;

        private void LoadSheet()
        {
            if (checkedAtlas || Feedback.Actor == null) return;
            checkedAtlas = true;
            string key = Feedback.Actor.Species?.Id;
            if (string.IsNullOrEmpty(key) || (Feedback.Skill ? key == "emberfang" : Feedback.Kind != FeedbackKind.Damage)) return;
            atlas = Resources.Load<Texture2D>((Feedback.Skill ? "SkillFX/" : "AttackFX/") + key);
            if (atlas != null) SetMaterialDirty();
        }

        private void DrawSheet(VertexHelper mesh)
        {
            int frame = Mathf.Clamp(Mathf.RoundToInt(progress * 35f), 0, 35);
            float u = (frame % 6) / 6f, v = 1f - (frame / 6 + 1) / 6f;
            float pad = .5f / atlas.width;
            float l = u + pad, r = u + 1f / 6f - pad;
            float b = v + pad, t = v + 1f / 6f - pad;
            if (Target.x < Source.x) (l, r) = (r, l);
            float size = Feedback.Skill ? 160f : 126f;
            mesh.AddVert(Target + new Vector2(-size,-size), Color.white, new Vector2(l,b));
            mesh.AddVert(Target + new Vector2(-size, size), Color.white, new Vector2(l,t));
            mesh.AddVert(Target + new Vector2( size, size), Color.white, new Vector2(r,t));
            mesh.AddVert(Target + new Vector2( size,-size), Color.white, new Vector2(r,b));
            mesh.AddTriangle(0,1,2);
            mesh.AddTriangle(2,3,0);
        }
        private float progress;

        public void SetProgress(float value) { LoadSheet(); progress = value; SetVerticesDirty(); }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (atlas != null) { DrawSheet(mesh); return; }
            var species = Feedback.Actor?.Species;
            bool skill = Feedback.Skill && species != null;
            float hit = skill ? .43f : .24f;
            float impact = Mathf.InverseLerp(hit, 1f, progress);
            float fade = 1f - impact;
            float direction = Target.x < Source.x ? -1f : 1f;
            Color accent = species?.Element switch {
                Element.Fire => new Color(1f, .42f, .12f),
                Element.Nature => new Color(.57f, 1f, .3f),
                _ => new Color(.36f, .85f, 1f)
            };
            string id = species?.Id;
            if (id == "ashreaver") accent = new Color(.86f, .32f, 1f);
            if (id == "solvyr") accent = new Color(1f, .76f, .21f);

            if (skill && id == "emberfang" && Feedback.Kind == FeedbackKind.Damage)
            {
                DrawEmberFangs(mesh, progress * 1.47f);
                return;
            }

            if (skill && (Feedback.Kind == FeedbackKind.Heal || Feedback.Kind == FeedbackKind.Shield))
            {
                float power = Mathf.Sin(progress * Mathf.PI);
                if (Feedback.Kind == FeedbackKind.Shield)
                {
                    int sides = id == "cinderback" ? 6 : id == "pearlwarden" ? 12 : id == "verdrax" ? 8 : 5;
                    Ring(mesh, Target, 44 + 55 * progress, .93f, sides, 6, accent, power);
                    Ring(mesh, Target, 39 + 40 * progress, .93f, sides, 2, Color.white, power);
                }
                else
                {
                    Ring(mesh, Target + Vector2.down * 54, 26 + 83 * progress, .32f, 28, 4, accent, power);
                    for (int i = 0; i < 5; i++)
                    {
                        Vector2 point = Target + new Vector2((i - 2) * 32, Mathf.Repeat(progress + i * .17f, 1) * 108 - 52);
                        Line(mesh, point - Vector2.right * 7, point + Vector2.right * 7, 3, accent, power);
                        Line(mesh, point - Vector2.up * 7, point + Vector2.up * 7, 3, Color.white, power);
                    }
                }
                return;
            }

            if (skill && progress < hit)
            {
                float flight = Mathf.InverseLerp(.1f, hit, progress);
                Ring(mesh, Source, 10 + progress * 95, .8f, 20, 3, accent, 1 - flight);
                for (int i = 0; i < 7; i++)
                {
                    float travel = Mathf.Clamp01(flight - i * .048f);
                    Vector2 point = Vector2.Lerp(Source, Target, travel) + Vector2.up * (Mathf.Sin(travel * Mathf.PI) * 72);
                    Line(mesh, point - Vector2.right * (25 * direction), point, 12 - i, accent, Mathf.Clamp01(progress * 10) * (1 - i * .11f));
                }
                return;
            }

            if (progress < hit) return;
            int streaks = id == "thaloryx" && skill ? 5 : 3;
            for (int i = 0; i < streaks; i++)
            {
                float offset = (i - (streaks - 1) * .5f) * 18;
                Vector2 center = Target + new Vector2(direction * (impact - .25f) * 64, offset);
                Vector2 diagonal = new Vector2(direction * 69, skill && id == "solvyr" ? 78 : 42);
                Line(mesh, center - diagonal, center + diagonal, 13 * fade, accent, fade);
                Line(mesh, center - diagonal * .78f, center + diagonal * .78f, 4 * fade, Color.white, fade);
            }
            Ring(mesh, Target, 15 + 108 * Mathf.Sqrt(impact), skill && species.SkillEffect == SkillEffect.Slow ? .38f : .75f, 24, 4 * fade, accent, fade);
            for (int i = 0; i < 16; i++)
            {
                float angle = i * 2.39996f;
                Vector2 ray = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Vector2 point = Target + ray * (impact * (83 + i * 4));
                Line(mesh, point, point + ray * (18 * fade), 3 * fade, i % 3 == 0 ? Color.white : accent, fade);
            }
        }

        private void DrawEmberFangs(VertexHelper mesh, float time)
        {
            const float hit = .61f;
            float afterHit = time - hit;
            Color orange = new Color(1f, .24f, .015f);
            Color gold = new Color(1f, .76f, .04f);
            Color hot = new Color(1f, 1f, .82f);
            float direction = Target.x < Source.x ? -1f : 1f;
            if (time >= .27f && time < hit)
            {
                float flight = Mathf.InverseLerp(.27f, hit, time);
                for (int i = 0; i < 15; i++)
                {
                    float p = Mathf.Clamp01(flight - i * .019f);
                    Vector2 head = Vector2.Lerp(Source, Target, p);
                    head.y += Mathf.Sin(p * Mathf.PI) * 72f + Mathf.Sin(i * 2.4f) * i;
                    Vector2 tail = head - new Vector2(direction * (78f - 3f * i), 15f);
                    Line(mesh, tail, head, 16f - i * .8f, orange, .94f - i * .047f);
                    Line(mesh, Vector2.Lerp(tail, head, .25f), head, 6f - i * .3f, gold, .9f - i * .05f);
                }
            }
            if (afterHit >= -.17f && afterHit < .34f)
            {
                float alpha = Mathf.Clamp01((afterHit + .17f) * 13f) * Mathf.Clamp01(1f - afterHit / .34f);
                float gap = Mathf.Pow(Mathf.Clamp01(-afterHit / .17f), 2f) * 79f + Mathf.Clamp01(afterHit / .34f) * 18f;
                for (int side = -1; side <= 1; side += 2)
                {
                    float jaw = 67f + gap;
                    Vector2 previous = Target + new Vector2(-114f, side * jaw);
                    for (int i = 1; i <= 20; i++)
                    {
                        float x = -114f + i * 11.4f;
                        Vector2 point = Target + new Vector2(x, side * (jaw + Mathf.Sin(i * Mathf.PI / 20f) * 16f));
                        Line(mesh, previous, point, 8f, orange, alpha);
                        Line(mesh, previous, point, 3f, gold, alpha);
                        previous = point;
                    }
                    for (int i = -2; i <= 2; i++)
                    {
                        float length = Mathf.Abs(i) == 2 ? 89f : i == 0 ? 39f : 53f;
                        Vector2 basePoint = Target + new Vector2(i * 42f, side * (jaw + (2 - Mathf.Abs(i)) * 8f));
                        DrawFang(mesh, basePoint, side, i < 0 ? 1f : -1f, 25f, length, orange, alpha);
                        DrawFang(mesh, basePoint, side, i < 0 ? 1f : -1f, 19f, length - 5f, gold, alpha);
                        DrawFang(mesh, basePoint, side, i < 0 ? 1f : -1f, 12f, length - 11f, hot, alpha);
                    }
                }
            }
            if (afterHit < 0f) return;
            float pHit = Mathf.Clamp01(afterHit / .54f);
            float flash = (1f - pHit) * (1f - pHit);
            if (flash <= 0f) return;
            Ring(mesh, Target, 20f + 132f * Mathf.Sqrt(pHit), .82f, 38, 7f * flash, gold, flash);
            for (int i = 0; i < 32; i++)
            {
                float angle = i * 2.39996f;
                Vector2 ray = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float distance = 48f + (i % 7) * 11f + pHit * 50f;
                Line(mesh, Target + ray * (pHit * 46f), Target + ray * distance, 8f * flash, orange, flash);
                Line(mesh, Target, Target + ray * (distance * .64f), 4f * flash, i % 3 == 0 ? gold : Color.white, flash);
            }
        }

        private static void DrawFang(VertexHelper mesh, Vector2 origin, int side, float bend, float width, float height, Color color, float alpha)
        {
            color.a *= alpha;
            int first = mesh.currentVertCount;
            for (int i = 0; i <= 10; i++)
            {
                float t = i / 10f;
                float x = bend * (t * t * 17f - Mathf.Sin(t * Mathf.PI) * 6f);
                float y = -side * height * t;
                float halfWidth = width * Mathf.Pow(1f - t, .7f);
                mesh.AddVert(origin + new Vector2(x - halfWidth, y), color, Vector2.zero);
                mesh.AddVert(origin + new Vector2(x + halfWidth, y), color, Vector2.zero);
                if (i == 0) continue;
                int at = first + i * 2;
                mesh.AddTriangle(at - 2, at - 1, at + 1);
                mesh.AddTriangle(at - 2, at + 1, at);
            }
        }

        private static void Ring(VertexHelper mesh, Vector2 center, float radius, float aspect, int sides, float width, Color color, float alpha)
        {
            Vector2 last = center + Vector2.right * radius;
            for (int i = 1; i <= sides; i++)
            {
                float angle = i * Mathf.PI * 2 / sides;
                Vector2 point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * aspect) * radius;
                Line(mesh, last, point, width, color, alpha);
                last = point;
            }
        }

        private static void Line(VertexHelper mesh, Vector2 start, Vector2 end, float width, Color color, float alpha)
        {
            if (width <= 0 || alpha <= 0) return;
            Vector2 delta = (end - start).normalized;
            Vector2 normal = new Vector2(-delta.y, delta.x) * (width * .5f);
            color.a *= alpha;
            int index = mesh.currentVertCount;
            mesh.AddVert(start + normal, color, Vector2.zero);
            mesh.AddVert(start - normal, color, Vector2.zero);
            mesh.AddVert(end - normal, color, Vector2.zero);
            mesh.AddVert(end + normal, color, Vector2.zero);
            mesh.AddTriangle(index, index + 1, index + 2);
            mesh.AddTriangle(index, index + 2, index + 3);
        }
    }
}

