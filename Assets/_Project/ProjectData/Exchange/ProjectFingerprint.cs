// Отпечаток проекта и сравнение двух копий (B-05, проверка FR-005: «открыть один файл на двух устройствах
// и сравнить объекты»). Не зависит от Unity.
//
// Отпечаток - 8 шестнадцатеричных знаков вида «3F2A-91C0», посчитанные по содержимому проекта: помещениям, стенам,
// проёмам, предметам открытого варианта, светильникам, материалам, вариантам, слоям и группам.
// Время сохранения, привязка к пространству и снимки в отпечаток не входят: они разные на разных устройствах
// и не меняют сам проект. Координаты округляются до миллиметра, углы - до десятой градуса.
// Порядок элементов в файле не важен. Хэш одинаков на любой платформе (FNV-1a, без string.GetHashCode).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace XrInterior.ProjectData
{
    public static class ProjectFingerprint
    {
        /// <summary>Отпечаток содержимого проекта: «3F2A-91C0».</summary>
        public static string Compute(Project project)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            ulong h = Fnv(Canonical(project));
            uint folded = (uint)(h ^ (h >> 32));
            string hex = folded.ToString("X8");
            return hex.Substring(0, 4) + "-" + hex.Substring(4);
        }

        /// <summary>Короткая сводка: «предметов 12, стен 6, проёмов 2, вариантов 3».</summary>
        public static string Summary(Project project)
        {
            if (project == null) return "нет проекта";
            return "предметов " + project.Objects.Count + ", стен " + project.Walls.Count + ", проёмов " + project.Openings.Count
                + ", вариантов " + Math.Max(1, project.Variants.Count);
        }

        /// <summary>
        /// Различия двух копий проекта понятными словами. Пустой список - копии совпадают.
        /// Сравниваются предметы открытого варианта (наличие, положение, поворот, слой, группа), стены, проёмы,
        /// материалы, варианты и слои.
        /// </summary>
        public static List<string> Compare(Project a, Project b)
        {
            var diff = new List<string>();
            if (a == null || b == null) { diff.Add("Нет одного из проектов."); return diff; }

            var aObjects = new Dictionary<string, PlacedObject>();
            foreach (PlacedObject o in a.Objects) aObjects[o.Id] = o;
            var bObjects = new Dictionary<string, PlacedObject>();
            foreach (PlacedObject o in b.Objects) bObjects[o.Id] = o;

            foreach (PlacedObject o in a.Objects)
            {
                PlacedObject other;
                if (!bObjects.TryGetValue(o.Id, out other)) { diff.Add("Предмет " + Name(o) + " есть только в первой копии."); continue; }
                float d = Distance(o.Position, other.Position);
                if (d > 0.001f) diff.Add("Предмет " + Name(o) + " сдвинут на " + Measurement.Format(d) + ".");
                float yaw = AngleDiff(o.Rotation.Y, other.Rotation.Y);
                if (yaw > 0.05f) diff.Add("Предмет " + Name(o) + " повёрнут на " + yaw.ToString("0.#", CultureInfo.InvariantCulture) + "°.");
                if ((o.Layer ?? "") != (other.Layer ?? "")) diff.Add("Предмет " + Name(o) + " в другом слое.");
                if ((o.GroupId ?? "") != (other.GroupId ?? "")) diff.Add("Предмет " + Name(o) + " в другой группе.");
                if (o.CatalogId != other.CatalogId) diff.Add("Предмет " + Name(o) + " - другая модель из каталога.");
            }
            foreach (PlacedObject o in b.Objects)
                if (!aObjects.ContainsKey(o.Id)) diff.Add("Предмет " + Name(o) + " есть только во второй копии.");

            CompareIds(diff, "Стена", Ids(a.Walls, w => w.Id), Ids(b.Walls, w => w.Id));
            foreach (Wall w in a.Walls)
            {
                Wall other = b.Walls.Find(x => x.Id == w.Id);
                if (other == null) continue;
                if (Distance(w.A, other.A) > 0.001f || Distance(w.B, other.B) > 0.001f)
                    diff.Add("Стена " + w.Id + " в другом месте.");
            }
            CompareIds(diff, "Проём", Ids(a.Openings, o => o.Id), Ids(b.Openings, o => o.Id));

            string aMat = Join(MaterialLines(a)), bMat = Join(MaterialLines(b));
            if (aMat != bMat) diff.Add("Материалы различаются.");
            if (a.Variants.Count != b.Variants.Count) diff.Add("Разное число вариантов: " + a.Variants.Count + " и " + b.Variants.Count + ".");
            if ((a.ActiveVariantId ?? "") != (b.ActiveVariantId ?? "")) diff.Add("Открыты разные варианты планировки.");
            if (Join(LayerLines(a)) != Join(LayerLines(b))) diff.Add("Слои скрыты или заблокированы по-разному.");
            return diff;
        }

        // ---------- каноническая запись ----------

        /// <summary>Текст, по которому считается отпечаток (для отладки и тестов).</summary>
        public static string Canonical(Project p)
        {
            var lines = new List<string>();
            lines.Add("v" + p.Version);

            var rooms = new List<string>();
            foreach (Room r in p.Rooms)
            {
                var sb = new StringBuilder("room|" + r.Id + "|" + r.Floor + "|" + F(r.Elevation) + "|" + F(r.Height) + "|" + r.State);
                foreach (PlanPoint pt in r.Boundary) sb.Append("|" + F(pt.X) + "," + F(pt.Z));
                rooms.Add(sb.ToString());
            }
            AddSorted(lines, rooms);

            var walls = new List<string>();
            foreach (Wall w in p.Walls)
                walls.Add("wall|" + w.Id + "|" + F(w.A.X) + "," + F(w.A.Z) + "|" + F(w.B.X) + "," + F(w.B.Z)
                    + "|" + F(w.Height) + "|" + F(w.Thickness) + "|" + w.State);
            AddSorted(lines, walls);

            var openings = new List<string>();
            foreach (Opening o in p.Openings)
                openings.Add("opening|" + o.Id + "|" + o.WallId + "|" + o.Type + "|" + F(o.Offset) + "|" + F(o.Width)
                    + "|" + F(o.Height) + "|" + F(o.SillHeight) + "|" + o.MaterialId + "|" + o.State);
            AddSorted(lines, openings);

            var objects = new List<string>();
            foreach (PlacedObject o in p.Objects)
                objects.Add("object|" + o.Id + "|" + o.CatalogId + "|" + V(o.Position) + "|" + A(o.Rotation.Y) + "|" + V(o.Scale)
                    + "|" + o.Layer + "|" + o.GroupId + "|" + o.State + (o.Locked ? "|locked" : "") + (o.LightOff ? "|off" : ""));
            AddSorted(lines, objects);

            var lights = new List<string>();
            foreach (ProjectLight l in p.Lights)
                lights.Add("light|" + l.Id + "|" + l.Kind + "|" + V(l.Position) + "|" + F(l.Intensity) + "|" + l.Enabled + "|" + l.Layer);
            AddSorted(lines, lights);
            if (p.Lighting != null) lines.Add("daylight|" + F(p.Lighting.Hour) + "|" + (p.Lighting.SunYaw.HasValue ? F(p.Lighting.SunYaw.Value) : ""));

            AddSorted(lines, MaterialLines(p));

            var variants = new List<string>();
            foreach (Variant v in p.Variants) variants.Add("variant|" + v.Id + "|" + v.Name);
            AddSorted(lines, variants);
            lines.Add("active|" + p.ActiveVariantId);

            AddSorted(lines, LayerLines(p));
            return Join(lines);
        }

        private static List<string> MaterialLines(Project p)
        {
            var list = new List<string>();
            foreach (MaterialOverride m in p.MaterialOverrides) list.Add("material|" + m.TargetId + "|" + m.Slot + "|" + m.MaterialId);
            list.Sort(string.CompareOrdinal);
            return list;
        }

        private static List<string> LayerLines(Project p)
        {
            var list = new List<string>();
            if (p.Layers != null)
                foreach (LayerState l in p.Layers) list.Add("layer|" + l.Id + "|" + l.Visible + "|" + l.Locked);
            list.Sort(string.CompareOrdinal);
            return list;
        }

        // ---------- вспомогательное ----------

        private static void AddSorted(List<string> lines, List<string> part)
        {
            part.Sort(string.CompareOrdinal);
            lines.AddRange(part);
        }

        private static string Join(List<string> lines) { return string.Join("\n", lines); }

        private static string F(float v)
        {
            double r = Math.Round(v, 3);
            if (r == 0) r = 0;   // без «-0»
            return r.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static string A(float degrees)
        {
            double d = degrees % 360.0;
            if (d < 0) d += 360.0;
            double r = Math.Round(d, 1);
            if (r >= 360.0) r = 0;
            return r.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string V(Vec3 v) { return F(v.X) + "," + F(v.Y) + "," + F(v.Z); }

        private static ulong Fnv(string text)
        {
            ulong hash = 14695981039346656037UL;
            foreach (byte b in Encoding.UTF8.GetBytes(text))
            {
                hash ^= b;
                hash *= 1099511628211UL;
            }
            return hash;
        }

        private static float Distance(Vec3 a, Vec3 b)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static float Distance(PlanPoint a, PlanPoint b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        private static float AngleDiff(float a, float b)
        {
            double d = Math.Abs((a - b) % 360.0);
            return (float)Math.Min(d, 360.0 - d);
        }

        private static string Name(PlacedObject o) { return "«" + (o.CatalogId ?? "?") + "» (" + o.Id + ")"; }

        private static List<string> Ids<T>(List<T> list, Func<T, string> id)
        {
            var ids = new List<string>();
            foreach (T x in list) ids.Add(id(x));
            return ids;
        }

        private static void CompareIds(List<string> diff, string what, List<string> a, List<string> b)
        {
            foreach (string id in a) if (!b.Contains(id)) diff.Add(what + " " + id + " есть только в первой копии.");
            foreach (string id in b) if (!a.Contains(id)) diff.Add(what + " " + id + " есть только во второй копии.");
        }
    }
}
