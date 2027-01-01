// Проверка готовой расстановки по правилам режима «Удобно» (A-14). Не знает, как расстановка получилась, поэтому
// одинаково проверяет «Удобно», «Максимум» и расстановку, сделанную вручную. Без Unity.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public sealed class ComfortReport
    {
        /// <summary>Нарушения словами. Пусто - всё удобно.</summary>
        public List<string> Problems = new List<string>();
        /// <summary>Предметы, из-за которых правило нарушено.</summary>
        public HashSet<string> Bad = new HashSet<string>();
        /// <summary>Рабочих мест (стол хотя бы с одним креслом) всего и тех, до которых от двери не дойти.</summary>
        public int Workplaces, Unreachable;
        /// <summary>Самое узкое место на путях от двери к рабочим местам, до которых можно дойти, м.
        /// 0 - таких мест нет. Шире двух метров не измеряем: IsWide.</summary>
        public float NarrowestPassage;
        public bool IsWide;
    }

    public static class ComfortCheck
    {
        private const float Touch = 0.01f, WidestShown = 2f;

        /// <summary>Предметы, которые поместились, на своих местах в настоящей комнате.</summary>
        public static List<FloorItem> InRoom(IList<FloorItem> items, RoomFitResult fit)
        {
            var result = new List<FloorItem>();
            foreach (FloorItem item in items)
            {
                if (!fit.Items.Contains(item.Id)) continue;
                FloorItem o = item;
                ItemPlace m;
                if (fit.Moved.TryGetValue(o.Id, out m)) { o.X = m.X; o.Z = m.Z; o.Yaw = m.Yaw; }
                PlanPoint p = RoomAlignment.Rotate(new PlanPoint(o.X, o.Z), fit.Yaw);
                o.X = p.X + fit.Shift.X;
                o.Z = p.Z + fit.Shift.Z;
                o.Yaw += fit.Yaw;
                result.Add(o);
            }
            return result;
        }

        /// <summary>Место, куда отодвигается кресло: за ним, со стороны, противоположной столу.</summary>
        public static FootRect ChairZone(FloorItem chair, FloorItem table, ComfortSettings s)
        {
            FootRect c = FootRect.Of(chair);
            // Считаем от ближайшей к креслу точки стола: у длинного стола крайние кресла далеко от середины.
            FootRect t = FootRect.Of(table);
            float fromX = chair.X - table.X, fromZ = chair.Z - table.Z;
            float a = fromX * t.Cos - fromZ * t.Sin, b = fromX * t.Sin + fromZ * t.Cos;
            a -= Math.Max(-t.HalfX, Math.Min(t.HalfX, a));
            b -= Math.Max(-t.HalfZ, Math.Min(t.HalfZ, b));
            bool inside = Math.Abs(a) + Math.Abs(b) < 0.001f;
            float dx = inside ? fromX : a * t.Cos + b * t.Sin, dz = inside ? fromZ : -a * t.Sin + b * t.Cos;
            float x = dx * c.Cos - dz * c.Sin, z = dx * c.Sin + dz * c.Cos;   // направление от стола в осях кресла
            FootRect r = c;
            float shiftX = 0f, shiftZ = 0f;
            if (Math.Abs(x) > Math.Abs(z)) { shiftX = Math.Sign(x) * (c.HalfX + s.ChairPull / 2f); r.HalfX = s.ChairPull / 2f; }
            else { shiftZ = (z < 0f ? -1f : 1f) * (c.HalfZ + s.ChairPull / 2f); r.HalfZ = s.ChairPull / 2f; }
            r.X += shiftX * c.Cos + shiftZ * c.Sin;
            r.Z += -shiftX * c.Sin + shiftZ * c.Cos;
            return r;
        }

        /// <summary>Место перед шкафом, чтобы открыть дверцы.</summary>
        public static FootRect FrontZone(FloorItem o, ComfortSettings s)
        {
            FootRect r = FootRect.Of(o);
            float d = r.HalfZ + s.CabinetFront / 2f;
            r.X += d * r.Sin;
            r.Z += d * r.Cos;
            r.HalfZ = s.CabinetFront / 2f;
            return r;
        }

        public static bool BlocksWindow(FloorItem o, ComfortSettings s) { return o.Height > s.BlocksWindow; }

        public static bool NeedsPull(FloorItem o, ComfortSettings s) { return o.Seat && Math.Max(o.Width, o.Depth) <= s.WidestChair; }

        /// <summary>room, door и items - в одних координатах (см. InRoom).</summary>
        public static ComfortReport Check(IList<PlanPoint> room, DoorSpot door, IList<FloorItem> items, ComfortSettings s,
            IList<WindowSpot> windows = null, RoomLimits limits = null)
        {
            var report = new ComfortReport();
            float yaw;
            List<PlanPoint> shape = RoomShape.Straighten(room, out yaw);
            var furniture = new List<FootRect>();
            var solid = new List<FloorItem>();
            var zones = new List<KeyValuePair<string, FootRect>>();   // id стола - место за креслом
            var tables = new Dictionary<string, FloorItem>();
            var all = new List<FloorItem>();
            foreach (FloorItem item in items)
            {
                FloorItem o = item;
                PlanPoint p = RoomAlignment.Rotate(new PlanPoint(o.X, o.Z), yaw);
                o.X = p.X; o.Z = p.Z; o.Yaw += yaw;
                all.Add(o);
                if (o.Group == o.Id) tables[o.Id] = o;
                if (!FootRect.Of(o).Inside(shape)) report.Fail(o.Id, "Предмет заходит на стену: ");
                if (o.Flat) continue;
                solid.Add(o);
                furniture.Add(FootRect.Of(o));
            }
            var spot = new DoorSpot { Clear = door.Clear.ConvertAll(p => RoomAlignment.Rotate(p, yaw)) };
            FootRect entrance = FootRect.FromCorners(spot.Clear);
            var taken = new List<FootRect>();       // настоящая мебель и колонны
            var entrances = new List<FootRect> { entrance };
            if (limits != null)
            {
                foreach (FloorItem item in limits.Obstacles)
                {
                    FloorItem o = item;
                    PlanPoint p = RoomAlignment.Rotate(new PlanPoint(o.X, o.Z), yaw);
                    o.X = p.X; o.Z = p.Z; o.Yaw += yaw;
                    taken.Add(FootRect.Of(o));
                }
                foreach (List<PlanPoint> zone in limits.KeepClear) entrances.Add(FootRect.FromCorners(zone.ConvertAll(p => RoomAlignment.Rotate(p, yaw))));
            }

            for (int i = 0; i < solid.Count; i++)
            {
                if (entrances.Exists(e => furniture[i].Overlaps(e, Touch))) report.Fail(solid[i].Id, "Занято место перед дверью: ");
                if (taken.Exists(t => furniture[i].Overlaps(t, Touch))) report.Fail(solid[i].Id, "Место уже занято: ");
                for (int k = i + 1; k < solid.Count; k++)
                    if (furniture[i].Overlaps(furniture[k], Touch) && !SameGroup(solid[i], solid[k])) report.Fail(solid[i].Id, "Предметы пересекаются: ");
            }
            foreach (FloorItem o in all)
            {
                if (!NeedsPull(o, s)) continue;
                FloorItem table;
                if (o.Group == null || !tables.TryGetValue(o.Group, out table)) { report.Fail(o.Id, "Кресло без своего стола: "); continue; }
                // Составной стол: кресло относится к ближайшей его части.
                foreach (FloorItem t in all)
                    if (t.Group == o.Group && !t.Seat && !t.Flat && PlanGeometry.Dist(t.X, t.Z, o.X, o.Z) < PlanGeometry.Dist(table.X, table.Z, o.X, o.Z)) table = t;
                FootRect zone = ChairZone(o, table, s);
                if (!zone.Inside(shape)) report.Fail(o.Id, "За креслом мешает стена: ");
                if (entrances.Exists(e => zone.Overlaps(e, Touch))) report.Fail(o.Id, "Кресло отодвигается к двери: ");
                if (taken.Exists(t => zone.Overlaps(t, Touch))) report.Fail(o.Id, "За креслом место занято: ");
                for (int i = 0; i < solid.Count; i++)
                    if (solid[i].Id != o.Id && zone.Overlaps(furniture[i], Touch)) report.Fail(o.Id, "За креслом мешает мебель: ");
                foreach (KeyValuePair<string, FootRect> other in zones)
                    if (other.Key != o.Group && zone.Overlaps(other.Value, Touch)) report.Fail(o.Id, "Кресла мешают друг другу: ");
                zones.Add(new KeyValuePair<string, FootRect>(o.Group, zone));
            }

            var fronts = new List<KeyValuePair<string, FootRect>>();   // id шкафа - место перед ним
            var glass = new List<FootRect>();
            if (windows != null) foreach (WindowSpot w in windows) glass.Add(FootRect.FromCorners(w.Clear.ConvertAll(p => RoomAlignment.Rotate(p, yaw))));
            for (int i = 0; i < solid.Count; i++)
            {
                FloorItem o = solid[i];
                if (BlocksWindow(o, s) && glass.Exists(g => g.Overlaps(furniture[i], Touch))) report.Fail(o.Id, "Загораживает окно: ");
                if (!o.Opens) continue;
                FootRect front = FrontZone(o, s);
                if (!front.Inside(shape)) report.Fail(o.Id, "Перед шкафом стена: ");
                if (taken.Exists(t => front.Overlaps(t, Touch))) report.Fail(o.Id, "Перед шкафом место занято: ");
                for (int k = 0; k < solid.Count; k++)
                    if (k != i && front.Overlaps(furniture[k], Touch)) report.Fail(o.Id, "Перед шкафом мешает мебель: ");
                fronts.Add(new KeyValuePair<string, FootRect>(o.Id, front));
            }

            // Проходы. Сначала - до каких мест можно дойти, потом - насколько широкий человек дойдёт до всех этих мест.
            var walk = new WalkMap(shape, spot, s.Grid);
            furniture.AddRange(taken);
            walk.Walk(furniture, s.Passage);
            var places = new HashSet<string>();
            var lost = new HashSet<string>();
            foreach (KeyValuePair<string, FootRect> z in zones)
            {
                places.Add(z.Key);
                if (!walk.Reached(z.Value, s.Passage / 2f)) lost.Add(z.Key);
            }
            foreach (KeyValuePair<string, FootRect> f in fronts)
                if (!walk.Reached(f.Value, s.Passage / 2f)) report.Fail(f.Key, "К шкафу нет прохода: ");
            foreach (string id in lost) report.Fail(id, "К рабочему месту нет прохода: ");
            report.Workplaces = places.Count;
            report.Unreachable = lost.Count;
            zones.RemoveAll(z => lost.Contains(z.Key));
            if (zones.Count == 0) return report;
            float from = s.Passage, to = WidestShown;
            while (to - from > 0.01f)
            {
                float width = (from + to) / 2f;
                walk.Walk(furniture, width);
                if (zones.TrueForAll(z => walk.Reached(z.Value, s.Passage / 2f))) from = width; else to = width;
            }
            report.NarrowestPassage = from;
            report.IsWide = from > WidestShown - 0.02f;
            return report;
        }

        private static bool SameGroup(FloorItem a, FloorItem b) { return a.Group != null && a.Group == b.Group; }

        private static void Fail(this ComfortReport report, string id, string text)
        {
            report.Bad.Add(id);
            report.Problems.Add(text + id);
        }
    }
}
