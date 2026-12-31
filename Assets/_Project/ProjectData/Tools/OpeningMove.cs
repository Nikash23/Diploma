// Куда можно передвинуть окно или дверь на той же стене. Без Unity, поэтому проверяется тестами.
// Луч даёт желаемое место, а здесь оно привязывается к сетке и поправляется: проём не выходит за край стены
// и не наезжает на соседний. Дверь ездит только вдоль стены, окно ещё и по высоте.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public static class OpeningMove
    {
        private const float Eps = 0.0005f;

        /// <summary>Ближайшее допустимое место. false - стены нет или проём на ней не помещается (offset и sill - прежние).</summary>
        public static bool Fit(Project project, string openingId, float wantedOffset, float wantedSill, float step,
            out float offset, out float sill)
        {
            offset = 0f;
            sill = 0f;
            Opening o = project == null ? null : project.Openings.Find(x => x.Id == openingId);
            if (o == null) return false;
            offset = o.Offset;
            sill = o.SillHeight;
            Wall wall = project.Walls.Find(w => w.Id == o.WallId);
            if (wall == null || float.IsNaN(wantedOffset) || float.IsNaN(wantedSill)) return false;

            float best;
            if (!NearestFree(WallRules.Length(wall), WallRules.OpeningsOf(project, wall.Id, o.Id), o.Width, Snap(wantedOffset, step), out best)) return false;
            offset = best;

            if (o.Type == OpeningType.Window)
            {
                float highest = Math.Max(0f, wall.Height - o.Height);
                sill = Math.Max(0f, Math.Min(highest, Snap(wantedSill, step)));
            }
            return true;
        }

        private static float Snap(float value, float step)
        {
            return step < 0.001f ? value : (float)Math.Round(value / step) * step;
        }

        // Свободные промежутки между соседями; в каждом берём место, ближайшее к желаемому.
        private static bool NearestFree(float length, List<Opening> others, float width, float wanted, out float offset)
        {
            offset = 0f;
            others.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            bool found = false;
            float from = 0f, bestGap = float.MaxValue;
            for (int i = 0; i <= others.Count; i++)
            {
                float to = i < others.Count ? others[i].Offset : length;
                if (to - from >= width - Eps)
                {
                    float place = Math.Max(from, Math.Min(Math.Max(from, to - width), wanted));
                    float gap = Math.Abs(place - wanted);
                    if (gap < bestGap) { bestGap = gap; offset = place; found = true; }
                }
                if (i < others.Count) from = Math.Max(from, others[i].Offset + others[i].Width);
            }
            return found;
        }
    }
}
