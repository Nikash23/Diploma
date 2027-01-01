// Готовые наборы: переговорная, спальня, детская, кухня, ванная. Общие проверки - в RoomKits.cs.
//
//  - переговорная: экран на стене, стол торцом к нему, стулья по длинным сторонам;
//  - спальня: кровать изголовьем к стене, подход с двух сторон (в тесной - с одной), тумбочки, шкаф;
//  - детская: кровать в углу, стол у стены, середина свободна;
//  - кухня: холодильник, мойка и плита в одном ряду, между ними рабочие тумбы, над ними шкафы;
//  - ванная: перед унитазом, умывальником, ванной и стиральной машиной свободно 0,6 м.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public static partial class RoomKits
    {
        // К этим предметам подходят спереди, хотя дверец у них нет.
        private static readonly HashSet<string> Fixtures = new HashSet<string>
        {
            "toilet_01", "washbasin_01", "bathtub_01", "shower_01", "washer_01"
        };

        // Полоса перед предметом, стоящим у стены.
        private static FootRect Front(FloorItem f, Side side, float deep)
        {
            float off = f.Depth / 2f + deep / 2f;
            return FootRect.Of(new FloorItem { X = f.X + side.Nx * off, Z = f.Z + side.Nz * off, Yaw = side.Yaw, Width = f.Width, Depth = deep });
        }

        // Вешает вещь на стену над последним поставленным предметом.
        private static void Above(Site site, Plan plan, string kind, float y)
        {
            FloorItem f = plan.Items[plan.Items.Count - 1];
            Hang(site, plan, kind, f.X, f.Z, f.Yaw, y);
        }

        private static void Hang(Site site, Plan plan, string kind, float x, float z, float yaw, float y)
        {
            CatalogItem item = site.Task.Catalog.GetItem(kind);
            if (item == null) return;
            foreach (Side s in site.Sides)
            {
                if (Math.Abs(Math.Cos((s.Yaw - yaw) * Math.PI / 180.0) - 1.0) > 0.01) continue;
                float along = (x - s.A.X) * s.Tx + (z - s.A.Z) * s.Tz, off = (x - s.A.X) * s.Nx + (z - s.A.Z) * s.Nz;
                if (off < 0f || off > 1.3f || along < item.Size.X / 2f || along > s.Length - item.Size.X / 2f) continue;
                if (!WallIsFree(site, s, along, item.Size.X)) return;
                PlanPoint at = s.At(along, 0.005f);
                foreach (WallThing w in plan.OnWall)
                {
                    float half = (site.Task.Catalog.GetItem(w.Kind).Size.X + item.Size.X) / 2f;
                    if (PlanGeometry.Dist(w.At.X, w.At.Z, at.X, at.Z) < half - 0.01f) return;
                }
                plan.OnWall.Add(new WallThing { Kind = kind, At = at, Y = y, Yaw = s.Yaw });
                return;
            }
        }

        // =====================================================================
        // Переговорная
        // =====================================================================

        private static void Meetings(Site site, List<Plan> found)
        {
            CatalogItem chair = site.Task.Catalog.GetItem("chair_office_01");
            const float screen = 1.45f;
            foreach (Side wall in site.Sides)
            {
                if (wall.Length < screen + 0.2f) continue;
                float lo, hi, deep;
                Extent(site, wall, out lo, out hi, out deep);
                for (int tables = 2; tables >= 0; tables--)   // 0 - тесная комната: небольшой стол
                {
                    string kind = tables > 0 ? "table_meeting_01" : "table_dining_01";
                    CatalogItem table = site.Task.Catalog.GetItem(kind);
                    float total = Math.Max(1, tables) * table.Size.X;
                    for (float near = site.Comfort ? 1.3f : 0.9f; near <= 2.2f; near += 0.3f)
                        for (float shift = 0f; shift <= wall.Length / 2f - screen / 2f; shift += 0.3f)
                            foreach (float sign in new[] { 1f, -1f })
                            {
                                float along = wall.Length / 2f + sign * shift;
                                if (near + total > deep || !WallIsFree(site, wall, along, screen)) continue;
                                var parts = new List<Part>();
                                for (int i = 0; i < Math.Max(1, tables); i++)
                                    parts.Add(new Part { Item = site.Item(kind, wall.At(along, near + table.Size.X * (i + 0.5f)), wall.Yaw + 90f) });
                                int rows = Math.Max(1, tables * 3);
                                float side = table.Size.Z / 2f + chair.Size.Z / 2f - 0.15f;
                                for (int i = 0; i < rows; i++)
                                    foreach (float s in new[] { 1f, -1f })
                                    {
                                        // У офисного кресла перёд модели - сторона -Z.
                                        FloorItem seat = site.Item("chair_office_01", wall.At(along + s * side, near + total * (i + 0.5f) / rows), TurnTo(s * wall.Tx, s * wall.Tz));
                                        seat.Seat = true;
                                        parts.Add(new Part { Item = seat, Clear = ComfortCheck.ChairZone(seat, parts[i * tables / rows].Item, site.S), MustReach = true });
                                    }
                                if (tables == 0)   // третий сидит лицом к экрану
                                {
                                    FloorItem seat = site.Item("chair_office_01", wall.At(along, near + total + chair.Size.Z / 2f - 0.15f), wall.Yaw);
                                    seat.Seat = true;
                                    parts.Add(new Part { Item = seat, Clear = ComfortCheck.ChairZone(seat, parts[0].Item, site.S), MustReach = true });
                                }
                                var plan = new Plan(site);
                                if (!plan.Add(true, parts.ToArray())) continue;
                                plan.OnWall.Add(new WallThing { Kind = "tv_wall_01", At = wall.At(along, 0.005f), Y = 1.5f, Yaw = wall.Yaw });
                                plan.Score = rows * 2f - shift * 0.6f - Math.Abs(near - 1.6f) * 0.5f;
                                found.Add(plan);
                            }
                }
            }
            KeepBest(found, 6);
            foreach (Plan plan in found)
                foreach (string kind in site.Comfort ? new[] { "cabinet_low_01", "plant_floor_01", "bookcase_01" } : new[] { "cabinet_low_01", "plant_floor_01", "bookcase_01", "bookcase_01", "cabinet_low_01" })
                    if (plan.AlongWalls(kind, 1)) plan.Score += 0.2f;
        }

        // Оставляет лучшие заметно разные заготовки: дальше каждую долго обставлять.
        private static void KeepBest(List<Plan> plans, int count)
        {
            plans.Sort((a, b) => b.Score.CompareTo(a.Score));
            var best = new List<Plan>();
            foreach (Plan p in plans)
            {
                FloorItem f = p.Items[0];
                if (best.Count == count) break;
                if (best.Exists(b => b.Items.Count == p.Items.Count && Math.Abs(Math.Cos((b.Items[0].Yaw - f.Yaw) * Math.PI / 180.0) - 1.0) < 0.1
                    && PlanGeometry.Dist(b.Items[0].X, b.Items[0].Z, f.X, f.Z) < 0.9f)) continue;
                best.Add(p);
            }
            plans.Clear();
            plans.AddRange(best);
        }

        // =====================================================================
        // Спальня и детская
        // =====================================================================

        // Кровать изголовьем к стене. left, right - с какой стороны к ней подходят; у этой стороны встаёт тумбочка.
        private static Plan Bed(Site site, Side wall, float along, string kind, bool left, bool right, bool stands)
        {
            CatalogItem stand = site.Task.Catalog.GetItem("nightstand_01");
            FloorItem bed = site.Item(kind, new PlanPoint(0f, 0f), wall.Yaw);
            PlanPoint at = wall.At(along, bed.Depth / 2f + site.S.WallGap);
            bed.X = at.X; bed.Z = at.Z;
            float way = site.Comfort ? 0.6f : 0.45f, from = stand.Size.Z + site.S.WallGap + 0.02f, length = bed.Depth + site.S.WallGap - from;
            var around = new List<FootRect>();
            foreach (float s in new[] { left ? -1f : 0f, right ? 1f : 0f })
            {
                if (s == 0f) continue;
                PlanPoint c = wall.At(along + s * (bed.Width / 2f + way / 2f), from + length / 2f);
                around.Add(FootRect.Of(new FloorItem { X = c.X, Z = c.Z, Yaw = wall.Yaw, Width = way, Depth = length }));
            }
            var plan = new Plan(site);
            if (!plan.Add(true, new Part { Item = bed, Around = around.ToArray() })) return null;
            if (!stands) return plan;
            foreach (float s in new[] { left ? -1f : 0f, right ? 1f : 0f })
            {
                if (s == 0f) continue;
                FloorItem f = site.Item("nightstand_01", wall.At(along + s * (bed.Width / 2f + stand.Size.X / 2f + 0.03f), stand.Size.Z / 2f + site.S.WallGap), wall.Yaw), wide = f;
                wide.Width += 0.1f;   // не впритирку к соседней стене
                if (FootRect.Of(wide).Inside(site.Shape)) plan.Add(true, new Part { Item = f });
            }
            return plan;
        }

        private static float DoorFar(Site site, FloorItem f)
        {
            return site.Doors.Count == 0 ? 0f : PlanGeometry.Dist(site.Doors[0].X, site.Doors[0].Z, f.X, f.Z);
        }

        private static void Bedrooms(Site site, List<Plan> found)
        {
            CatalogItem wide = site.Task.Catalog.GetItem("bed_double_01"), narrow = site.Task.Catalog.GetItem("bed_single_01");
            foreach (Side wall in site.Sides)
                foreach (CatalogItem bed in new[] { wide, narrow })
                {
                    float half = bed.Size.X / 2f + site.S.WallGap;
                    for (float a = half; a <= wall.Length - half + 0.001f; a += 0.15f)
                        for (int way = 0; way < 3; way++)   // с двух сторон, только справа, только слева
                        {
                            if (way == 1 && a > half + 0.01f) continue;                       // другой бок - вплотную к стене
                            float x = way == 2 ? wall.Length - half : a;
                            if (way == 2 && a > half + 0.01f) continue;
                            Plan plan = Bed(site, wall, x, bed.Id, way != 1, way != 2, true);
                            if (plan == null) continue;
                            bool window = !WallIsFree(site, wall, x, bed.Size.X);
                            plan.Score = (bed == wide ? 10f : 4f) + (way == 0 ? 4f : 0f) + plan.Count("nightstand_01") + (window ? -1.5f : 0f)
                                - Math.Abs(x - wall.Length / 2f) * (way == 0 ? 0.6f : 0f) + DoorFar(site, plan.Items[0]) * 0.35f;
                            found.Add(plan);
                        }
                }
            KeepBest(found, 6);
            foreach (Plan plan in found)
            {
                FloorItem bed = plan.Items[0];
                double yaw = bed.Yaw * Math.PI / 180.0;
                // Ковёр выглядывает из-под кровати в ногах.
                plan.Add(false, new Part { Item = site.Item("rug_01", new PlanPoint(bed.X + (float)Math.Sin(yaw) * bed.Depth * 0.36f, bed.Z + (float)Math.Cos(yaw) * bed.Depth * 0.36f), bed.Yaw) });
                if (plan.AlongWalls("wardrobe_01", 1)) plan.Score += 2f;
                if (site.Area > 11f && plan.AlongWalls("wardrobe_01", 1)) plan.Score += 0.5f;
                if (plan.AlongWalls("dresser_01", 2)) { plan.Score += 1f; Above(site, plan, "mirror_wall_01", 1.5f); }
                if (site.Area > 14f) { plan.AlongWalls("armchair_01", 0); plan.AlongWalls("plant_floor_01", 0, 2f); plan.AlongWalls("lamp_floor_01", 0); }
                if (!site.Comfort) foreach (string kind in new[] { "bookcase_01", "cabinet_low_01", "plant_floor_01", "armchair_01", "wardrobe_01" }) if (plan.AlongWalls(kind, 2)) plan.Score += 0.3f;
            }
        }

        // Стол спинкой к стене и стул перед ним.
        private static bool DeskAtWall(Site site, Plan plan, string table, string chair, float tuck)
        {
            CatalogItem t = site.Task.Catalog.GetItem(table), c = site.Task.Catalog.GetItem(chair);
            bool office = chair == "chair_office_01";
            var spots = new List<KeyValuePair<float, Part[]>>();
            foreach (Side wall in site.Sides)
                for (float a = t.Size.X / 2f + 0.05f; a <= wall.Length - t.Size.X / 2f - 0.05f; a += 0.15f)
                {
                    // Задняя сторона стола (+Z) к стене, человек сидит лицом к ней.
                    FloorItem top = site.Item(table, wall.At(a, t.Size.Z / 2f + 0.05f), wall.Yaw + 180f);
                    FloorItem seat = site.Item(chair, wall.At(a, t.Size.Z + 0.05f + c.Size.Z / 2f - tuck), wall.Yaw + (office ? 0f : 180f));
                    seat.Seat = true;
                    bool window = !WallIsFree(site, wall, a, 0.6f);
                    float corner = Math.Min(a, wall.Length - a);
                    spots.Add(new KeyValuePair<float, Part[]>(corner - (window ? 2f : 0f), new[]
                    {
                        new Part { Item = top }, new Part { Item = seat, Clear = ComfortCheck.ChairZone(seat, top, site.S), MustReach = true }
                    }));
                }
            spots.Sort((a, b) => a.Key.CompareTo(b.Key));   // у окна светлее, потом углы
            foreach (KeyValuePair<float, Part[]> s in spots) if (plan.Add(true, s.Value)) return true;
            return false;
        }

        private static void Kids(Site site, List<Plan> found)
        {
            CatalogItem bed = site.Task.Catalog.GetItem("bed_single_01");
            float half = bed.Size.X / 2f + site.S.WallGap;
            foreach (Side wall in site.Sides)
                foreach (bool first in new[] { true, false })
                {
                    if (wall.Length < bed.Size.X + 0.2f) continue;
                    Plan plan = Bed(site, wall, first ? half : wall.Length - half, bed.Id, !first, first, true);
                    if (plan == null) continue;
                    plan.Score = 5f + DoorFar(site, plan.Items[0]) * 0.3f + (WallIsFree(site, wall, first ? half : wall.Length - half, bed.Size.X) ? 0f : -1f);
                    found.Add(plan);
                }
            KeepBest(found, 6);
            foreach (Plan plan in found)
            {
                if (site.Area > 16f && plan.AlongWalls("bed_single_01", 2)) plan.Score += 1f;
                if (DeskAtWall(site, plan, "table_lecture_01", "chair_wood_01", Tuck)) plan.Score += 3f;
                foreach (string kind in new[] { "wardrobe_01", "toy_box_01", "bookcase_01" }) if (plan.AlongWalls(kind, 1)) plan.Score += 1f;
                if (!site.Comfort) foreach (string kind in new[] { "dresser_01", "bookcase_01", "toy_box_01", "plant_floor_01", "armchair_01" }) if (plan.AlongWalls(kind, 2)) plan.Score += 0.3f;
                float x0, x1, z0, z1;
                PlanGeometry.Bounds(site.Shape, out x0, out x1, out z0, out z1);
                plan.Add(false, new Part { Item = site.Item("rug_01", new PlanPoint((x0 + x1) / 2f, (z0 + z1) / 2f), x1 - x0 > z1 - z0 ? 0f : 90f) });
            }
        }

        // =====================================================================
        // Кухня
        // =====================================================================

        private static readonly string[][] KitchenRows =
        {
            new[] { "fridge_01", "kitchen_base_01", "kitchen_sink_01", "kitchen_base_01", "kitchen_stove_01", "kitchen_base_01", "kitchen_base_01" },
            new[] { "fridge_01", "kitchen_base_01", "kitchen_sink_01", "kitchen_base_01", "kitchen_stove_01", "kitchen_base_01" },
            new[] { "fridge_01", "kitchen_sink_01", "kitchen_base_01", "kitchen_stove_01", "kitchen_base_01" },
            new[] { "fridge_01", "kitchen_sink_01", "kitchen_base_01", "kitchen_stove_01" },
            new[] { "fridge_01", "kitchen_sink_01", "kitchen_stove_01" }
        };

        private static void Kitchens(Site site, List<Plan> found)
        {
            const float step = 0.602f;
            float free = site.Comfort ? 0.9f : 0.7f;
            foreach (Side wall in site.Sides)
                foreach (string[] row in KitchenRows)
                {
                    float length = row.Length * step;
                    for (float a = 0.05f; a + length <= wall.Length - 0.02f; a += 0.1f)
                        foreach (bool turned in new[] { false, true })
                        {
                            var parts = new List<Part>();
                            bool sinkAtWindow = false;
                            for (int i = 0; i < row.Length; i++)
                            {
                                string kind = row[turned ? row.Length - 1 - i : i];
                                float along = a + step * (i + 0.5f);
                                FloorItem f = site.Item(kind, new PlanPoint(0f, 0f), wall.Yaw);
                                PlanPoint at = wall.At(along, f.Depth / 2f + 0.03f);
                                f.X = at.X; f.Z = at.Z;
                                if (kind == "kitchen_sink_01" && !WallIsFree(site, wall, along, 0.3f)) sinkAtWindow = true;
                                parts.Add(new Part { Item = f, Clear = Front(f, wall, free), MustReach = true });
                            }
                            var plan = new Plan(site);
                            if (!plan.Add(true, parts.ToArray())) continue;
                            plan.Score = row.Length * 2f + (sinkAtWindow ? 1f : 0f) - Math.Min(a, wall.Length - a - length) * 1.5f;
                            foreach (Part p in parts)
                                if (p.Item.Kind != "fridge_01") Hang(site, plan, "kitchen_wall_01", p.Item.X, p.Item.Z, p.Item.Yaw, 1.8f);
                            plan.Score += plan.OnWall.Count * 0.3f;
                            found.Add(plan);
                        }
                }
            KeepBest(found, 6);
            foreach (Plan plan in found)
            {
                int before = plan.Items.Count;
                FloorItem middle = plan.Items[before / 2];
                Dining(site, plan, new PlanPoint(middle.X, middle.Z), 2.4f);
                if (plan.Items.Count > before) plan.Score += 4f;   // кухня, где можно поесть, лучше кухни с лишней тумбой
                // Большой стол не влез: маленький у стены.
                if (plan.Items.Count == before && DeskAtWall(site, plan, "table_lecture_01", "chair_wood_01", Tuck)) plan.Score += 1f;
                if (site.Area > 10f) plan.AlongWalls("plant_floor_01", 1, 2f);
                if (!site.Comfort) foreach (string kind in new[] { "cabinet_low_01", "bookcase_01", "cabinet_low_01" }) if (plan.AlongWalls(kind, 2)) plan.Score += 0.3f;
            }
        }

        // =====================================================================
        // Ванная
        // =====================================================================

        private static void Bathrooms(Site site, List<Plan> found)
        {
            foreach (string wash in new[] { "bathtub_01", "shower_01" })
                for (int from = 0; from < site.Sides.Count; from++)
                    for (int next = 0; next < site.Sides.Count; next++)
                    {
                        var plan = new Plan(site);
                        if (plan.AlongWalls(wash, from)) plan.Score += wash == "bathtub_01" ? 2.5f : 2f;
                        if (plan.AlongWalls("toilet_01", from + next)) plan.Score += 4f;
                        if (plan.AlongWalls("washbasin_01", from + next)) { plan.Score += 3f; Above(site, plan, "mirror_wall_01", 1.5f); }
                        if (plan.AlongWalls("washer_01", from + next)) plan.Score += 1f;
                        if (site.Area > 7f && plan.AlongWalls("cabinet_low_01", from + next)) plan.Score += 0.3f;
                        if (!site.Comfort && plan.AlongWalls(wash == "bathtub_01" ? "shower_01" : "cabinet_low_01", from)) plan.Score += 1f;
                        // Унитаз не напротив двери.
                        FloorItem toilet = plan.Items.Find(i => i.Kind == "toilet_01");
                        if (toilet.Kind != null) plan.Score += Math.Min(3f, DoorFar(site, toilet)) * 0.1f;
                        found.Add(plan);
                    }
        }
    }
}
