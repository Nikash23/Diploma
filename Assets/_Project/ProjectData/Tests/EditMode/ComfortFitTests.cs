// Режим «Удобно» (A-14): проверяем правила отдельным, самым простым способом, не тем кодом, которым считали.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class ComfortFitTests
    {
        private static readonly ComfortSettings S = new ComfortSettings();

        private static List<PlanPoint> P(params float[] xz)
        {
            var r = new List<PlanPoint>();
            for (int i = 0; i < xz.Length; i += 2) r.Add(new PlanPoint(xz[i], xz[i + 1]));
            return r;
        }

        // Настоящая расстановка Google Lab.
        private static List<FloorItem> Lab(out float yaw)
        {
            string root = Path.Combine(Application.dataPath, "_Project/ProjectData/Resources");
            CatalogService catalog = CatalogService.FromJson(File.ReadAllText(Path.Combine(root, "catalog.json")));
            var lab = BimProjectBuilder.Build(BimModel.FromJson(File.ReadAllText(Path.Combine(root, "bim/google_lab.json"))), catalog);
            var items = new List<FloorItem>();
            foreach (PlacedObject o in lab.Objects)
            {
                CatalogItem c = catalog.GetItem(o.CatalogId);
                if (c.Placement != PlacementRule.Floor || StructureRules.IsStructure(o)) continue;
                items.Add(new FloorItem
                {
                    Id = "i" + items.Count, Kind = c.Id, X = o.Position.X, Z = o.Position.Z, Yaw = o.Rotation.Y,
                    Width = c.Size.X * o.Scale.X, Depth = c.Size.Z * o.Scale.Z, AgainstWall = c.AlignToWall && c.CategoryId != "tables",
                    Opens = c.CategoryId == "storage", Height = c.Size.Y * o.Scale.Y
                });
            }
            RoomFit.PairSeats(items, i => catalog.GetItem(i.Kind).CategoryId == "seating", i => catalog.GetItem(i.Kind).CategoryId == "tables");
            yaw = RoomFit.StraightYaw(lab.Room.Boundary);
            return items;
        }

        private static readonly Dictionary<string, List<PlanPoint>> Rooms = new Dictionary<string, List<PlanPoint>>
        {
            { "маленькая", P(0, 0, 2, 0, 2, 2, 0, 2) },
            { "3 x 3", P(0, 0, 3, 0, 3, 3, 0, 3) },
            { "прямоугольная", P(0, 0, 6, 0, 6, 5, 0, 5) },
            { "большая", P(0, 0, 8, 0, 8, 6, 0, 6) },
            { "Г-образная", P(0, 0, 5, 0, 5, 2.5f, 2.5f, 2.5f, 2.5f, 5, 0, 5) },
            { "с нишей", P(0, 0, 4, 0, 4, 1, 5.5f, 1, 5.5f, 3, 4, 3, 4, 4, 0, 4) },
            { "с выступом", P(0, 0, 6, 0, 6, 5, 3.5f, 5, 3.5f, 4, 2.5f, 4, 2.5f, 5, 0, 5) },
            { "скошенная", P(0, 0, 6, 0, 6, 3, 4, 5, 0, 5) }
        };

        // ---------- независимая проверка: всё по точкам ----------

        private static bool In(FloorItem o, float x, float z, float grow)
        {
            PlanPoint q = RoomAlignment.Rotate(new PlanPoint(x - o.X, z - o.Z), -o.Yaw);
            return Math.Abs(q.X) < o.Width / 2f + grow && Math.Abs(q.Z) < o.Depth / 2f + grow;
        }

        private static List<PlanPoint> Dots(FloorItem o)
        {
            var r = new List<PlanPoint>();
            for (int i = 0; i <= 20; i++)
                for (int k = 0; k <= 20; k++)
                {
                    PlanPoint q = RoomAlignment.Rotate(new PlanPoint((i / 20f - 0.5f) * (o.Width - 0.02f), (k / 20f - 0.5f) * (o.Depth - 0.02f)), o.Yaw);
                    r.Add(new PlanPoint(o.X + q.X, o.Z + q.Z));
                }
            return r;
        }

        // Место за креслом как отдельный «предмет»: со стороны, противоположной столу.
        private static FloorItem Pull(FloorItem chair, FloorItem table)
        {
            FloorItem best = chair;
            float far = 0f;
            foreach (float side in new[] { -1f, 1f })
                foreach (bool alongZ in new[] { true, false })
                {
                    float d = (alongZ ? chair.Depth : chair.Width) / 2f + 0.35f;
                    PlanPoint q = RoomAlignment.Rotate(alongZ ? new PlanPoint(0, side * d) : new PlanPoint(side * d, 0), chair.Yaw);
                    var z = chair;
                    z.X += q.X; z.Z += q.Z;
                    if (alongZ) z.Depth = 0.7f; else z.Width = 0.7f;
                    float distance = PlanGeometry.Dist(z.X, z.Z, table.X, table.Z);
                    if (distance > far) { far = distance; best = z; }
                }
            return best;
        }

        private static FloorItem Front(FloorItem o)
        {
            PlanPoint q = RoomAlignment.Rotate(new PlanPoint(0f, o.Depth / 2f + 0.3f), o.Yaw);
            o.X += q.X; o.Z += q.Z; o.Depth = 0.6f;
            return o;
        }

        private static void AssertRules(string name, List<PlanPoint> room, DoorSpot door, List<FloorItem> placed, List<WindowSpot> windows)
        {
            foreach (FloorItem o in placed)
            {
                foreach (PlanPoint d in Dots(o))
                {
                    Assert.IsTrue(PlanGeometry.Contains(room, d.X, d.Z), name + ": " + o.Id + " за стеной");
                    Assert.IsFalse(PlanGeometry.Contains(door.Clear, d.X, d.Z), name + ": " + o.Id + " перед дверью");
                    foreach (FloorItem q in placed) if (q.Id != o.Id) Assert.IsFalse(In(q, d.X, d.Z, -0.01f), name + ": " + o.Id + " в " + q.Id);
                }
                if (o.Opens)
                {
                    FloorItem front = Front(o);
                    foreach (PlanPoint d in Dots(front))
                    {
                        Assert.IsTrue(PlanGeometry.Contains(room, d.X, d.Z), name + ": перед шкафом стена");
                        foreach (FloorItem q in placed) if (q.Id != o.Id) Assert.IsFalse(In(q, d.X, d.Z, -0.01f), name + ": перед шкафом " + q.Id);
                    }
                }
                if (o.Height > 1.3f)
                    foreach (WindowSpot w in windows)
                        foreach (PlanPoint d in Dots(o)) Assert.IsFalse(PlanGeometry.Contains(w.Clear, d.X, d.Z), name + ": " + o.Id + " перед окном");
                if (o.Group == null) continue;
                Assert.AreEqual(2, placed.Count(q => q.Group == o.Group), name + ": стол и кресло вместе");
                if (!o.Seat) continue;
                FloorItem pull = Pull(o, placed.First(q => q.Id == o.Group));
                foreach (PlanPoint d in Dots(pull))
                {
                    Assert.IsTrue(PlanGeometry.Contains(room, d.X, d.Z), name + ": за креслом стена");
                    foreach (FloorItem q in placed) if (q.Id != o.Id) Assert.IsFalse(In(q, d.X, d.Z, -0.01f), name + ": за креслом " + q.Id);
                }
            }

            // Круг диаметром 0.8 м катится от двери. Сетка другая, чем в расчёте, поэтому круг на 5 см меньше.
            const float step = 0.025f, r = 0.375f;
            float minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(room, out minX, out maxX, out minZ, out maxZ);
            int nx = (int)((maxX - minX) / step) + 1, nz = (int)((maxZ - minZ) / step) + 1;
            FootRect[] solid = placed.Select(FootRect.Of).ToArray();
            Func<int, int, bool> free = (i, k) =>
            {
                float x = minX + 0.013f + i * step, z = minZ + 0.013f + k * step;
                if (!PlanGeometry.Contains(room, x, z)) return false;
                if (PlanGeometry.Contains(door.Clear, x, z)) return true;
                for (int w = 0; w < room.Count; w++)
                {
                    float along;
                    if (PlanGeometry.DistanceToSegment(new PlanPoint(x, z), room[w], room[(w + 1) % room.Count], out along) < r) return false;
                }
                return !solid.Any(o => o.Distance(x, z) < r);
            };
            var seen = new HashSet<int>();
            var queue = new Queue<int>();
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                    if (PlanGeometry.Contains(door.Clear, minX + 0.013f + i * step, minZ + 0.013f + k * step) && seen.Add(k * nx + i)) queue.Enqueue(k * nx + i);
            while (queue.Count > 0)
            {
                int c = queue.Dequeue(), i = c % nx, k = c / nx;
                foreach (int[] m in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } })
                {
                    int a = i + m[0], b = k + m[1];
                    if (a >= 0 && b >= 0 && a < nx && b < nz && !seen.Contains(b * nx + a) && free(a, b)) { seen.Add(b * nx + a); queue.Enqueue(b * nx + a); }
                }
            }
            foreach (FloorItem chair in placed.Where(o => o.Seat || o.Opens))
            {
                FloorItem pull = chair.Opens ? Front(chair) : Pull(chair, placed.First(q => q.Id == chair.Group));
                Assert.IsTrue(seen.Any(c => FootRect.Of(pull).Distance(minX + 0.013f + c % nx * step, minZ + 0.013f + c / nx * step) <= 0.45f),
                    name + ": к " + chair.Id + " не пройти");
            }
        }

        // ---------- тесты ----------

        // Восемь комнат, дверь посреди стены и в углу, комната стоит прямо и под углом: ни одно правило не нарушено.
        [Test]
        public void Comfort_AllRooms_NoRuleIsBroken()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            foreach (KeyValuePair<string, List<PlanPoint>> room in Rooms)
                foreach (PlanPoint at in new[] { new PlanPoint(1.4f, 0f), new PlanPoint(0.05f, 0.05f) })
                    foreach (float angle in new[] { 0f, 34f })
                    {
                        string name = room.Key + ", дверь " + at.X + ", угол " + angle;
                        List<PlanPoint> real = room.Value.Select(p => RoomAlignment.Rotate(p, angle)).ToList();
                        DoorSpot door = DoorSpot.Find(real, RoomAlignment.Rotate(at, angle), S);
                        Assert.IsNotNull(door, name);
                        // Окно на стене слева, метр шириной.
                        var windows = new List<WindowSpot>
                        {
                            WindowSpot.Find(real, RoomAlignment.Rotate(new PlanPoint(0.02f, 1.7f), angle), RoomAlignment.Rotate(new PlanPoint(-0.03f, 0.7f), angle), S)
                        };
                        Assert.IsNotNull(windows[0], name);
                        List<ComfortResult> all = ComfortFit.Find(items, yaw, real, door, S, windows);
                        if (room.Key != "маленькая") Assert.Greater(all.Count, 0, name);
                        foreach (ComfortResult f in all)
                        {
                            List<FloorItem> placed = ComfortCheck.InRoom(items, f.Fit);
                            Assert.AreEqual(f.Fit.Items.Count, placed.Count);
                            AssertRules(name, real, door, placed, windows);
                            Assert.AreEqual(0, f.Report.Problems.Count);
                            if (f.Report.Workplaces > 0) Assert.GreaterOrEqual(f.Report.NarrowestPassage, S.Passage - 0.001f, name);
                            foreach (FloorItem o in placed)
                            {
                                FloorItem source = items.First(i => i.Id == o.Id);
                                Assert.AreEqual(source.Width, o.Width);   // размер мебели не меняется
                                Assert.AreEqual(source.Depth, o.Depth);
                            }
                        }
                    }
        }

        [Test]
        public void Comfort_OrdinaryRooms_AreNotEmpty()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            Func<string, int> places = name =>
                ComfortFit.Find(items, yaw, Rooms[name], DoorSpot.Find(Rooms[name], new PlanPoint(1.4f, 0f), S), S)[0].Report.Workplaces;
            Assert.GreaterOrEqual(places("3 x 3"), 1);
            Assert.GreaterOrEqual(places("прямоугольная"), 5);
            Assert.GreaterOrEqual(places("большая"), 9);
            Assert.GreaterOrEqual(places("Г-образная"), 3);
            Assert.GreaterOrEqual(places("с нишей"), 3);
        }

        [Test]
        public void Comfort_TinyRoom_HasNoWorkplaceAndNoCrash()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            List<PlanPoint> room = Rooms["маленькая"];
            foreach (ComfortResult f in ComfortFit.Find(items, yaw, room, DoorSpot.Find(room, new PlanPoint(1, 0), S), S))
                Assert.AreEqual(0, f.Report.Workplaces);
            Assert.AreEqual(0, ComfortFit.Find(items, yaw, room, null, S).Count, "без двери не считаем");
        }

        [Test]
        public void Settings_AreRespected()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            var wide = new ComfortSettings { Passage = 1.2f, ChairPull = 0.9f, DoorDepth = 1.2f };
            List<PlanPoint> room = Rooms["большая"];
            DoorSpot door = DoorSpot.Find(room, new PlanPoint(4, 0), wide);
            Assert.AreEqual(0.9f * 1.2f, Math.Abs(RoomDimensions.SignedArea(door.Clear)), 0.01f);
            ComfortResult f = ComfortFit.Find(items, yaw, room, door, wide)[0];
            Assert.GreaterOrEqual(f.Report.NarrowestPassage, 1.199f);
            Assert.LessOrEqual(f.Report.Workplaces, ComfortFit.Find(items, yaw, room, DoorSpot.Find(room, new PlanPoint(4, 0), S), S)[0].Report.Workplaces);
        }

        [Test]
        public void Door_SticksToWall_AndMovesOutOfCorner()
        {
            List<PlanPoint> room = Rooms["Г-образная"];
            DoorSpot corner = DoorSpot.Find(room, new PlanPoint(0.02f, 0.01f), S);
            foreach (PlanPoint p in corner.Clear)
            {
                Assert.GreaterOrEqual(p.X, -0.001f);
                Assert.GreaterOrEqual(p.Z, -0.001f);
            }
            Assert.AreEqual(0.81f, Math.Abs(RoomDimensions.SignedArea(corner.Clear)), 0.001f);
            // Отметили посреди комнаты: прилипла к ближайшей стене, место - внутри комнаты.
            DoorSpot far = DoorSpot.Find(room, new PlanPoint(4.5f, 1.2f), S);
            Assert.AreEqual(5f, far.Center.X, 0.001f);
            Assert.Less(far.Clear.Min(p => p.X), 4.2f);
            // Обход углов в другую сторону ничего не меняет.
            var back = new List<PlanPoint>(room);
            back.Reverse();
            Assert.AreEqual(far.Center.X, DoorSpot.Find(back, new PlanPoint(4.5f, 1.2f), S).Center.X, 0.001f);
            Assert.IsNull(DoorSpot.Find(P(0, 0, 0.8f, 0, 0.8f, 0.8f, 0, 0.8f), new PlanPoint(0, 0), S));
        }

        [Test]
        public void Check_FindsEveryBrokenRule()
        {
            List<PlanPoint> room = Rooms["прямоугольная"];
            DoorSpot door = DoorSpot.Find(room, new PlanPoint(3, 0), S);
            Func<FloorItem[], string> check = items => string.Join(";", ComfortCheck.Check(room, door, items, S).Problems);
            var desk = new FloorItem { Id = "стол", Group = "стол", X = 3, Z = 3, Width = 1.3f, Depth = 0.8f };
            var chair = new FloorItem { Id = "кресло", Group = "стол", Seat = true, X = 3, Z = 2.3f, Width = 0.6f, Depth = 0.6f };
            Assert.AreEqual("", check(new[] { desk, chair }));
            Func<string, float, float, float, float, FloorItem> box = (id, x, z, w, d) => new FloorItem { Id = id, X = x, Z = z, Width = w, Depth = d };
            StringAssert.Contains("перед дверью", check(new[] { box("шкаф", 3, 0.5f, 0.6f, 0.4f) }));
            StringAssert.Contains("на стену", check(new[] { box("шкаф", 0, 2, 0.6f, 0.4f) }));
            StringAssert.Contains("пересекаются", check(new[] { box("а", 1, 2, 0.6f, 0.6f), box("б", 1.3f, 2, 0.6f, 0.6f) }));
            StringAssert.Contains("За креслом мешает мебель", check(new[] { desk, chair, box("шкаф", 3, 1.6f, 0.6f, 0.4f) }));
            StringAssert.Contains("нет прохода", check(new[] { desk, chair, box("а", 1.35f, 1.2f, 2.6f, 0.3f), box("б", 4.65f, 1.2f, 2.6f, 0.3f) }));   // между ними 0.7 м

            // Проход известной ширины: между шкафами ровно метр, рабочее место далеко за ними.
            desk.Z = 4.4f;
            chair.Z = 3.7f;
            float gap = ComfortCheck.Check(room, door, new[] { desk, chair, box("а", 1.25f, 1.7f, 2.5f, 0.3f), box("б", 4.75f, 1.7f, 2.5f, 0.3f) }, S).NarrowestPassage;
            Assert.LessOrEqual(gap, 1.005f);
            Assert.GreaterOrEqual(gap, 0.94f);
        }

        // Диван с журнальным столиком - не рабочее место, отодвигать его не нужно, но он держится вместе со столиком.
        [Test]
        public void Sofa_NeedsNoPullSpace_AndRugIsWalkable()
        {
            var items = new List<FloorItem>
            {
                new FloorItem { Id = "диван", Kind = "диван", X = 0, Z = 0, Width = 2.4f, Depth = 1f },
                new FloorItem { Id = "столик", Kind = "столик", X = 0, Z = 1f, Width = 1f, Depth = 0.6f },
                new FloorItem { Id = "ковёр", Kind = "ковёр", X = 0, Z = 1f, Width = 2f, Depth = 1.4f, Flat = true }
            };
            RoomFit.PairSeats(items, i => i.Id == "диван", i => i.Id == "столик");
            List<PlanPoint> room = Rooms["3 x 3"];
            ComfortResult f = ComfortFit.Find(items, 0f, room, DoorSpot.Find(room, new PlanPoint(0.5f, 0), S), S)[0];
            Assert.IsTrue(f.Fit.Items.Contains("диван") && f.Fit.Items.Contains("столик") && f.Fit.Items.Contains("ковёр"));
            Assert.AreEqual(0, f.Report.Workplaces);
        }

        [Test]
        public void Window_SticksToWall_AnyOrderOfEdges()
        {
            List<PlanPoint> room = Rooms["Г-образная"];
            foreach (bool swap in new[] { false, true })
            {
                PlanPoint a = new PlanPoint(1f, 0.1f), b = new PlanPoint(2.5f, -0.05f);
                WindowSpot w = WindowSpot.Find(room, swap ? b : a, swap ? a : b, S);
                Assert.AreEqual(1.5f, PlanGeometry.Dist(w.A.X, w.A.Z, w.B.X, w.B.Z), 0.001f);
                Assert.AreEqual(0f, w.A.Z, 0.001f);
                Assert.AreEqual(0.6f, w.Clear.Max(p => p.Z), 0.001f);
            }
            Assert.IsNull(WindowSpot.Find(room, new PlanPoint(1, 0), new PlanPoint(1.1f, 0), S), "два раза в одном месте");
            // Край отметили за углом: окно заканчивается на углу.
            WindowSpot edge = WindowSpot.Find(room, new PlanPoint(3.5f, 0), new PlanPoint(5.2f, 0), S);
            Assert.AreEqual(5f, Math.Max(edge.A.X, edge.B.X), 0.001f);
        }

        [Test]
        public void Check_CabinetFrontAndWindows()
        {
            List<PlanPoint> room = Rooms["прямоугольная"];
            DoorSpot door = DoorSpot.Find(room, new PlanPoint(3, 0), S);
            var windows = new List<WindowSpot> { WindowSpot.Find(room, new PlanPoint(0, 2), new PlanPoint(0, 3.5f), S) };
            Func<FloorItem[], string> check = items => string.Join(";", ComfortCheck.Check(room, door, items, S, windows).Problems);
            // Спинкой к левой стене, открывается вправо.
            var cabinet = new FloorItem { Id = "шкаф", X = 0.25f, Z = 1f, Width = 1f, Depth = 0.4f, Yaw = 90f, Opens = true, Height = 2f };
            Assert.AreEqual("", check(new[] { cabinet }));
            StringAssert.Contains("Перед шкафом мешает мебель", check(new[] { cabinet, new FloorItem { Id = "тумба", X = 0.9f, Z = 1f, Width = 0.4f, Depth = 0.4f } }));
            cabinet.Z = 2.5f;
            StringAssert.Contains("Загораживает окно", check(new[] { cabinet }));
            cabinet.Height = 0.8f;
            Assert.AreEqual("", check(new[] { cabinet }), "низкая тумба под окном не мешает");
            cabinet.Yaw = -90f;
            StringAssert.Contains("Перед шкафом стена", check(new[] { cabinet }));
        }

        // Окна на трёх стенах: шкафам и телевизорам места почти нет, но столы у окон стоять могут.
        [Test]
        public void Windows_MoveTallThingsAway_DesksStay()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            List<PlanPoint> room = Rooms["прямоугольная"];
            DoorSpot door = DoorSpot.Find(room, new PlanPoint(3, 0), S);
            var windows = new List<WindowSpot>
            {
                WindowSpot.Find(room, new PlanPoint(0, 0), new PlanPoint(0, 5), S), WindowSpot.Find(room, new PlanPoint(6, 0), new PlanPoint(6, 5), S),
                WindowSpot.Find(room, new PlanPoint(0, 5), new PlanPoint(6, 5), S)
            };
            ComfortResult without = ComfortFit.Find(items, yaw, room, door, S)[0], with = ComfortFit.Find(items, yaw, room, door, S, windows)[0];
            Assert.GreaterOrEqual(with.Report.Workplaces, without.Report.Workplaces);
            foreach (FloorItem o in ComfortCheck.InRoom(items, with.Fit).Where(o => o.Height > 1.3f))
                foreach (WindowSpot w in windows) Assert.IsFalse(PlanGeometry.Contains(w.Clear, o.X, o.Z));
        }

        // За столом, который стоит сам по себе, - стена. Боком к стене или задом в комнату он не стоит.
        [Test]
        public void Comfort_DeskBackIsNeverOpen()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            foreach (KeyValuePair<string, List<PlanPoint>> room in Rooms)
            {
                PlanPoint a = room.Value[0], b = room.Value[1];
                DoorSpot door = DoorSpot.Find(room.Value, new PlanPoint((a.X + b.X) / 2f, (a.Z + b.Z) / 2f), S);
                foreach (ComfortResult r in ComfortFit.Find(items, yaw, room.Value, door, S))
                {
                    List<FloorItem> all = ComfortCheck.InRoom(items, r.Fit);
                    foreach (FloorItem seat in all.Where(o => o.Seat && o.Group != null))
                    {
                        FloorItem desk = all.Find(o => o.Id == seat.Group);
                        if (desk.Id == null || Math.Max(seat.Width, seat.Depth) > 1f) continue;
                        float dx = desk.X - seat.X, dz = desk.Z - seat.Z, l = (float)Math.Sqrt(dx * dx + dz * dz);
                        // Точка в 45 см за задним краем стола - уже не свободный пол.
                        float deep = Math.Min(desk.Width, desk.Depth) / 2f + 0.45f;
                        var behind = new PlanPoint(desk.X + dx / l * deep, desk.Z + dz / l * deep);
                        bool closed = !PlanGeometry.Contains(room.Value, behind.X, behind.Z) || all.Exists(o => !o.Seat && !o.Flat && o.Id != desk.Id && PlanGeometry.Dist(o.X, o.Z, behind.X, behind.Z) < 1f);
                        Assert.IsTrue(closed, room.Key + ": стол " + desk.Id + " стоит задом в комнату");
                    }
                }
            }
        }

        // Снимок «Максимума», сделанный до появления «Удобно»: площадь, поворот, сдвиг, сколько вошло, сколько переставлено.
        [Test]
        public void Maximum_GivesSameResultAsBefore()
        {
            string[] before =
            {
                "1.47 0 -2.69 -0.79 2 0;1.47 270 -1.06 -2.94 2 0;1.03 180 4.46 4.52 1 0;0.95 270 2.74 -4.79 2 0",
                "5.89 0 4.95 0.39 8 0;4.37 270 2.86 -3.11 7 0;3.97 0 4.95 -0.97 5 0;3.90 90 2.04 6.09 6 0;3.42 180 -2.55 2.59 5 0;3.42 270 0.64 -3.11 5 0",
                "17.66 0 3.13 3.26 24 0;14.28 180 3.37 4.09 19 0;14.23 90 3.58 -0.78 20 0;13.25 180 3.37 3.42 18 0;13.20 180 7.84 2.86 19 0;13.20 270 3.86 6.78 19 0",
                "27.04 180 5.29 4.91 37 0;24.98 180 5.29 4.36 35 0;24.50 180 5.29 4.24 34 0;21.15 0 6.94 4.08 29 0;20.12 0 4.45 4.08 28 0;19.72 270 6.42 4.14 26 0",
                "6.84 270 2.74 -1.37 10 0;6.84 180 -1.28 2.74 10 0;6.36 270 2.59 -1.37 9 0;6.36 180 -1.28 3.04 9 0",
                "19.09 90 3.62 4.86 27 7;19.09 0 4.62 3.62 27 7;18.69 0 4.62 3.58 25 4;18.69 90 3.58 4.86 25 4",
                "7.36 90 2.24 5.19 10 2;6.84 270 2.49 -2.11 10 0;6.40 270 3.84 -2.11 9 0;6.36 0 -1.20 2.33 9 0"
            };
            List<PlanPoint>[] rooms =
            {
                P(0, 0, 2.5f, 0, 2.5f, 2, 0, 2), P(0, 0, 4, 0, 4, 3, 0, 3), P(0, 0, 8, 0, 8, 6, 0, 6), P(0, 0, 12, 0, 12, 9, 0, 9),
                P(0, 0, 5, 0, 5, 2.5f, 2.5f, 2.5f, 2.5f, 5, 0, 5), P(0, 0, 8, 0, 8, 4, 4, 4, 4, 8, 0, 8),
                P(0, 0, 4, 0, 4, 1, 5.5f, 1, 5.5f, 3, 4, 3, 4, 4, 0, 4)
            };
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            for (int i = 0; i < rooms.Length; i++)
            {
                List<RoomFitResult> now = RoomFit.Find(items, yaw, rooms[i]);
                string[] was = before[i].Split(';');
                Assert.AreEqual(was.Length, now.Count, "комната " + i);
                for (int k = 0; k < was.Length; k++)
                {
                    float[] n = was[k].Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    RoomFitResult f = now[k];
                    string name = "комната " + i + ", вариант " + k;
                    Assert.AreEqual(n[0], f.Score, 0.02f, name);
                    Assert.AreEqual(0f, Mod(f.Yaw - n[1]), 0.6f, name);
                    Assert.AreEqual(n[2], f.Shift.X, 0.02f, name);
                    Assert.AreEqual(n[3], f.Shift.Z, 0.02f, name);
                    Assert.AreEqual((int)n[4], f.Items.Count, name);
                    Assert.AreEqual((int)n[5], f.Moved.Count, name);
                }
            }
        }

        // Шкаф закрыл дверь (видно на телефоне 29 декабря). Место перед отмеченной дверью свободно и в «Максимуме».
        [Test]
        public void Maximum_NeverBlocksMarkedDoor()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            int blockedBefore = 0;
            foreach (KeyValuePair<string, List<PlanPoint>> r in Rooms)
                for (int i = 0; i < r.Value.Count; i++)
                    foreach (float turn in new[] { 0f, 27f })   // телефон видит комнату под любым углом
                    {
                        List<PlanPoint> room = r.Value.Select(p => RoomAlignment.Rotate(p, turn)).ToList();
                        PlanPoint a = room[i], b = room[(i + 1) % room.Count];
                        DoorSpot door = DoorSpot.Find(room, new PlanPoint((a.X + b.X) / 2f, (a.Z + b.Z) / 2f), S);
                        if (door == null) continue;
                        FootRect zone = FootRect.FromCorners(door.Clear);
                        Func<RoomFitResult, bool> blocks = f => ComfortCheck.InRoom(items, f).Any(o => FootRect.Of(o).Overlaps(zone, 0.01f));
                        blockedBefore += RoomFit.Find(items, yaw, room).Count(blocks);
                        List<RoomFitResult> now = RoomFit.Find(items, yaw, room, new[] { door.Clear });
                        Assert.AreEqual(0, now.Count(blocks), r.Key + ", стена " + i);
                        if (RoomFit.Find(items, yaw, room).Count > 0 && Math.Abs(RoomDimensions.SignedArea(room)) > 10f) Assert.Greater(now.Count, 0, r.Key);
                    }
            Assert.Greater(blockedBefore, 0, "без этого правила дверь загораживалась");
        }

        // Шкаф закрыл окно в шлеме (1 января). Высокое не встаёт перед окнами и в «Максимуме», столы у окон остаются.
        [Test]
        public void Maximum_KeepsTallThingsAwayFromWindows()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            int blockedBefore = 0;
            foreach (KeyValuePair<string, List<PlanPoint>> r in Rooms)
                foreach (float turn in new[] { 0f, 27f })
                {
                    List<PlanPoint> room = r.Value.Select(p => RoomAlignment.Rotate(p, turn)).ToList();
                    var windows = new List<WindowSpot>();
                    for (int i = 0; i < room.Count; i++)
                    {
                        WindowSpot w = WindowSpot.Find(room, room[i], room[(i + 1) % room.Count], S);
                        if (i % 2 == 0 && w != null) windows.Add(w);
                    }
                    Func<RoomFitResult, bool> blocks = f => ComfortCheck.InRoom(items, f).Any(o => ComfortCheck.BlocksWindow(o, S)
                        && windows.Any(w => FootRect.Of(o).Overlaps(FootRect.FromCorners(w.Clear), 0.01f)));
                    blockedBefore += RoomFit.Find(items, yaw, room).Count(blocks);
                    List<RoomFitResult> now = RoomFit.Find(items, yaw, room, null, windows, S.BlocksWindow);
                    Assert.AreEqual(0, now.Count(blocks), r.Key);
                    if (r.Key != "маленькая") Assert.Greater(now.Count, 0, r.Key);
                }
            Assert.Greater(blockedBefore, 0, "без этого правила окна загораживались");
        }

        // «Оно так странно стоит»: столы вдоль одного направления, и ни один не стоит сам по себе посреди комнаты.
        [Test]
        public void Comfort_DesksStandInOrder()
        {
            float yaw;
            List<FloorItem> items = Lab(out yaw);
            foreach (KeyValuePair<string, List<PlanPoint>> r in Rooms)
            {
                DoorSpot door = DoorSpot.Find(r.Value, new PlanPoint(1.4f, 0f), S);
                List<PlanPoint> shape = r.Value;
                foreach (ComfortResult f in ComfortFit.Find(items, yaw, shape, door, S))
                {
                    List<FloorItem> desks = ComfortCheck.InRoom(items, f.Fit).Where(o => o.Group == o.Id && o.Group != null).ToList();
                    if (r.Key != "скошенная")   // там расчёт может повернуть стены
                        Assert.LessOrEqual(desks.Select(d => Math.Abs(Math.Cos(d.Yaw * Math.PI / 180.0)) > 0.7).Distinct().Count(), 1, r.Key);
                    Assert.LessOrEqual(f.Groups, desks.Count, r.Key);
                    foreach (FloorItem d in desks)
                    {
                        FloorItem grown = d;
                        float gap = 2f * (S.Join + S.WallGap) + 0.01f;   // у стены ещё и обычный зазор
                        grown.Width += gap;
                        grown.Depth += gap;
                        FootRect around = FootRect.Of(grown);
                        bool joined = desks.Any(o => o.Id != d.Id && around.Overlaps(FootRect.Of(o), 0f)), wall = !around.Inside(shape);
                        Assert.IsTrue(joined || wall, r.Key + ": стол " + d.Id + " стоит сам по себе");
                    }
                }
            }
        }

        private static float Mod(float a) { a %= 360f; return a > 180f ? a - 360f : a < -180f ? a + 360f : a; }
    }
}
