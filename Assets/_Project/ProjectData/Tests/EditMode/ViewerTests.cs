// Тесты геометрии и камеры приложения для телефона.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace XrInterior.ProjectData.Tests
{
    public class ViewerTests
    {
        private static Wall W(float length = 5f)
        {
            return new Wall { Id = "w", A = new PlanPoint(0, 0), B = new PlanPoint(length, 0), Height = 3f, Thickness = 0.2f };
        }

        private static Opening O(float offset, float width, float height, float sill)
        {
            return new Opening { Id = "o" + offset, WallId = "w", Offset = offset, Width = width, Height = height, SillHeight = sill };
        }

        private static float Area(IEnumerable<WallPiece> pieces) { return pieces.Sum(p => p.Width * p.Height); }

        // Обе комнаты отмечены на телефоне 29 декабря. Четвёртый угол закрыт мебелью, контур уезжал с верных углов на 13-27 см.
        // ARCore видит один и тот же пол кусками на разной высоте: берётся середина, а не самый низкий кусок.
        [Test]
        public void Floor_IsAverageOfItsPieces()
        {
            float y;
            var planes = new System.Collections.Generic.List<FoundPlane> { new FoundPlane(-1.36f, 3f), new FoundPlane(-1.42f, 3f), new FoundPlane(-0.9f, 4f) };
            Assert.IsTrue(FloorPick.TryChoose(planes, 0f, out y));
            Assert.AreEqual(-1.39f, y, 0.001f);
        }

        // Комната 3.2 x 3.4, потолок 2.7. Один угол виден у пола, остальные отмечены по потолку.
        [Test]
        public void Ceiling_GivesSameCornersAsFloor()
        {
            float x = 1.5f, y = 1.35f, z = 1.7f, height;
            var seen = new PlanPoint(0f, 0f);
            // Рука дрожит: луч уходит на 2 градуса вбок от нужного угла.
            PlanPoint aside = RoomAlignment.Rotate(new PlanPoint(-x, -z), 2f);
            Assert.IsTrue(CeilingAim.TryHeight(x, y, z, aside.X, 2.7f - y, aside.Z, seen, out height));
            Assert.AreEqual(2.7f, height, 0.01f);
            foreach (PlanPoint corner in new[] { new PlanPoint(3.2f, 0f), new PlanPoint(3.2f, 3.4f), new PlanPoint(0f, 3.4f) })
            {
                PlanPoint p;
                Assert.IsTrue(CeilingAim.TryPoint(x, y, z, (corner.X - x) * 0.3f, (2.7f - y) * 0.3f, (corner.Z - z) * 0.3f, height, out p));
                Assert.Less(PlanGeometry.Dist(p.X, p.Z, corner.X, corner.Z), 0.02f);
            }
        }

        [Test]
        public void Ceiling_WrongAimIsRefused()
        {
            float height;
            PlanPoint p;
            var corner = new PlanPoint(0f, 0f);
            Assert.IsFalse(CeilingAim.TryHeight(2f, 1.3f, 0f, 1f, 0.7f, 0f, corner, out height), "смотрит в другую сторону");
            Assert.IsFalse(CeilingAim.TryHeight(2f, 1.3f, 0f, -1f, 0.1f, 0f, corner, out height), "это не потолок, а середина стены");
            Assert.IsFalse(CeilingAim.TryHeight(0.3f, 1.3f, 0f, -1f, 4f, 0f, corner, out height), "слишком близко к углу");
            Assert.IsFalse(CeilingAim.TryPoint(0f, 1.3f, 0f, 1f, -0.5f, 0f, 2.7f, out p), "смотрит в пол");
        }

        [Test]
        public void RealRoom_OutlineGoesThroughMarkedCorners_HiddenCornerIsIgnored()
        {
            var rooms = new[]
            {
                new[] { new PlanPoint(-1.593f, 1.671f), new PlanPoint(1.474f, 2.701f), new PlanPoint(2.424f, -0.499f), new PlanPoint(-0.725f, -1.820f) },
                new[] { new PlanPoint(-2.423f, -0.557f), new PlanPoint(-1.329f, 2.442f), new PlanPoint(1.808f, 1.278f), new PlanPoint(1.134f, -2.130f) }
            };
            foreach (PlanPoint[] marked in rooms)
            {
                int wrong;
                float miss;
                System.Collections.Generic.List<PlanPoint> shape = RoomShape.Tidy(marked, out wrong, out miss);
                Assert.AreEqual(3, wrong);
                Assert.Greater(miss, 0.2f);
                for (int i = 0; i < 3; i++) Assert.Less(PlanGeometry.Dist(marked[i].X, marked[i].Z, shape[i].X, shape[i].Z), 0.05f, "угол " + i);
                float ax = shape[1].X - shape[0].X, az = shape[1].Z - shape[0].Z, bx = shape[3].X - shape[0].X, bz = shape[3].Z - shape[0].Z;
                Assert.AreEqual(0f, ax * bx + az * bz, 0.01f, "прямой угол");
            }
        }

        // Все углы отмечены с обычной ошибкой в несколько сантиметров: верим всем.
        [Test]
        public void SmallErrors_NoCornerIsBlamed()
        {
            int wrong;
            float miss;
            RoomShape.Tidy(new[] { new PlanPoint(0.03f, -0.02f), new PlanPoint(4f, 0.04f), new PlanPoint(3.96f, 3f), new PlanPoint(-0.02f, 3.03f) }, out wrong, out miss);
            Assert.AreEqual(-1, wrong);
        }

        [Test]
        public void SolidWall_IsOnePiece_WithClosedCorners()
        {
            List<WallPiece> r = WallPieces.Build(W(), null);
            Assert.AreEqual(1, r.Count);
            Assert.AreEqual(5.2f, r[0].Width, 0.001f);
        }

        [Test]
        public void DoorAndWindow_AreRealHoles()
        {
            var openings = new[] { O(3f, 1f, 1.2f, 0.9f), O(1f, 0.9f, 2.1f, 0f), new Opening { WallId = "other", Width = 1, Height = 1 } };
            List<WallPiece> r = WallPieces.Build(W(), openings);
            Assert.AreEqual(5.2f * 3f - 0.9f * 2.1f - 1f * 1.2f, Area(r), 0.001f);
            Assert.IsFalse(r.Exists(p => p.From < 1.5f && p.To > 1.5f && p.Bottom < 1f && p.Top > 1f), "в двери пусто");
            Assert.IsFalse(r.Exists(p => p.From < 3.5f && p.To > 3.5f && p.Bottom < 1.5f && p.Top > 1.5f), "в окне пусто");
            Assert.IsTrue(r.Exists(p => p.From < 3.5f && p.To > 3.5f && p.Top < 1f), "под окном стена");
        }

        [Test]
        public void FullHeightGlass_LeavesNoPieceInside()
        {
            List<WallPiece> r = WallPieces.Build(W(), new[] { O(0.5f, 4f, 3f, 0f) });
            Assert.AreEqual(2, r.Count);
        }

        [Test]
        public void Triangles_CoverLShape_BothDirections()
        {
            var l = new List<PlanPoint>
            {
                new PlanPoint(0, 0), new PlanPoint(6, 0), new PlanPoint(6, 2), new PlanPoint(3, 2), new PlanPoint(3, 5), new PlanPoint(0, 5)
            };
            foreach (bool reverse in new[] { false, true })
            {
                if (reverse) l.Reverse();
                int[] t = FloorShape.Triangulate(l);
                float area = 0f;
                for (int i = 0; i < t.Length; i += 3)
                {
                    float a = RoomDimensions.SignedArea(new List<PlanPoint> { l[t[i]], l[t[i + 1]], l[t[i + 2]] });
                    Assert.Greater(a, 0f, "все треугольники в одну сторону");
                    area += a;
                }
                Assert.AreEqual(21f, area, 0.001f);
            }
        }

        [Test]
        public void Cutaway_HidesOnlyWallBetweenCameraAndRoom()
        {
            var room = new Room { Id = "r" };
            room.Boundary.AddRange(new[] { new PlanPoint(0, 0), new PlanPoint(5, 0), new PlanPoint(5, 4), new PlanPoint(0, 4) });
            for (int i = 0; i < 4; i++)
            {
                Wall w = W();
                w.A = room.Boundary[i];
                w.B = room.Boundary[(i + 1) % 4];
                float nx, nz;
                Assert.IsTrue(WallCutaway.TryOutward(w, room, out nx, out nz));
                Assert.AreEqual(i == 0, WallCutaway.Hides(w, nx, nz, 2.5f, -10f), "стена " + i);
                Assert.IsFalse(WallCutaway.Hides(w, nx, nz, 2.5f, 2f), "изнутри видны все стены");
            }
            Wall partition = W();
            partition.A = new PlanPoint(1, 2);
            partition.B = new PlanPoint(3, 2);
            float x, z;
            Assert.IsFalse(WallCutaway.TryOutward(partition, room, out x, out z), "перегородка не прячется");
        }

        [Test]
        public void Orbit_FitsRoom_AndStaysInLimits()
        {
            var v = new OrbitView();
            v.Fit(0f, 12f, 0f, 8f, 0.5f, 3f, 50f, 9f / 16f);
            float wide = v.Distance;
            v.Fit(0f, 12f, 0f, 8f, 0.5f, 3f, 50f, 16f / 9f);
            Assert.Greater(wide, v.Distance, "на вертикальном экране камера дальше");
            Assert.AreEqual(6f, v.Target.X, 0.001f);

            Vec3 p = v.Position;
            double d = Math.Sqrt(Math.Pow(p.X - v.Target.X, 2) + Math.Pow(p.Y - v.Target.Y, 2) + Math.Pow(p.Z - v.Target.Z, 2));
            Assert.AreEqual(v.Distance, (float)d, 0.01f);

            v.Rotate(0f, -500f);
            Assert.AreEqual(OrbitView.MinPitch, v.Pitch, 0.001f);
            Assert.Greater(v.Position.Y, 0.5f, "под пол камера не уходит");
            v.Pan(100f, 100f, 50f);
            Assert.GreaterOrEqual(v.Target.X, 0f);
            Assert.LessOrEqual(v.Target.Z, 8f);
            float before = v.Distance;
            v.Zoom(1.5f);
            Assert.Less(v.Distance, before);
            for (int i = 0; i < 50; i++) v.Zoom(2f);
            Assert.GreaterOrEqual(v.Distance, 1f);
        }

        private static List<PlanPoint> Rectangle()
        {
            return new List<PlanPoint> { new PlanPoint(0, 0), new PlanPoint(6.2f, 0), new PlanPoint(6.2f, 4.2f), new PlanPoint(0, 4.2f) };
        }

        private static void Near(float x, float z, PlanPoint p)
        {
            Assert.AreEqual(x, p.X, 0.01f);
            Assert.AreEqual(z, p.Z, 0.01f);
        }

        [Test]
        public void Inset_GivesInnerSideOfWalls_BothDirections()
        {
            foreach (bool reverse in new[] { false, true })
            {
                List<PlanPoint> r = Rectangle();
                if (reverse) r.Reverse();
                List<PlanPoint> inner = RoomAlignment.Inset(r, 0.1f);
                Assert.AreEqual(0.1f, inner.Min(p => p.X), 0.001f);
                Assert.AreEqual(6.1f, inner.Max(p => p.X), 0.001f);
                Assert.AreEqual(0.1f, inner.Min(p => p.Z), 0.001f);
                Assert.AreEqual(4.1f, inner.Max(p => p.Z), 0.001f);
            }
        }

        // Настоящая комната повёрнута и сдвинута, как угодно. По двум углам каждая стена должна лечь на своё место.
        [Test]
        public void Align_ByTwoCorners_FindsWallAndPose()
        {
            var shift = new PlanPoint(3f, -2f);
            const float yaw = 37f;
            Func<float, float, PlanPoint> real = (x, z) =>
            {
                PlanPoint p = RoomAlignment.Rotate(new PlanPoint(x, z), yaw);
                return new PlanPoint(p.X + shift.X, p.Z + shift.Z);
            };
            // Дальняя стена (z = 4.1): стоим лицом к +Z, левый угол слева.
            List<WallFit> far = RoomAlignment.Fit(Rectangle(), 0.2f, real(0.1f, 4.1f), real(6.1f, 4.1f));
            Assert.AreEqual(4, far.Count);
            Assert.AreEqual(6f, far[0].Length, 0.01f);
            // Длинных стен две, комната должна совпасть с одной из них, вторая - следующая в списке.
            Assert.IsTrue(far.Take(2).Any(f => Math.Abs(f.Yaw - yaw) < 0.1f && Math.Abs(f.Shift.X - 3f) < 0.01f && Math.Abs(f.Shift.Z + 2f) < 0.01f));

            // Боковая стена (x = 6.1): стоим лицом к +X, слева большие Z.
            List<WallFit> side = RoomAlignment.Fit(Rectangle(), 0.2f, real(6.1f, 4.1f), real(6.1f, 0.1f));
            Assert.AreEqual(4f, side[0].Length, 0.01f);
            Assert.IsTrue(side.Take(2).Any(f => Math.Abs((f.Yaw - yaw) % 360f) < 0.1f && Math.Abs(f.Shift.X - 3f) < 0.01f));
        }

        [Test]
        public void Align_KeepsRoomOnViewerSide_AndLeftCornerWhenLengthsDiffer()
        {
            // Комната человека маленькая: отмечена стена 3 м вдоль X, человек стоит со стороны меньших Z.
            foreach (WallFit f in RoomAlignment.Fit(Rectangle(), 0.2f, new PlanPoint(0, 0), new PlanPoint(3, 0)))
            {
                PlanPoint c = RoomAlignment.Rotate(new PlanPoint(3.1f, 2.1f), f.Yaw);
                Assert.Less(c.Z + f.Shift.Z, -1f, "середина комнаты перед стеной, а не за ней");
                Assert.IsTrue(RoomAlignment.Inset(Rectangle(), 0.1f).Any(p =>
                {
                    PlanPoint q = RoomAlignment.Rotate(p, f.Yaw);
                    return Math.Abs(q.X + f.Shift.X) < 0.01f && Math.Abs(q.Z + f.Shift.Z) < 0.01f;
                }), "левый угол совпал");
            }
            Assert.AreEqual(0, RoomAlignment.Fit(Rectangle(), 0.2f, new PlanPoint(1, 1), new PlanPoint(1, 1)).Count);
        }

        [Test]
        public void Floor_IsLowestOfBigPlanes()
        {
            float y;
            var planes = new List<FoundPlane>
            {
                new FoundPlane(-0.5f, 6f),     // стол у самого телефона
                new FoundPlane(-0.9f, 3f),     // кровать, видна лучше всего
                new FoundPlane(-1.4f, 2f),     // пол
                new FoundPlane(-2.2f, 0.5f)    // отражение в полу
            };
            Assert.IsTrue(FloorPick.TryChoose(planes, 0f, out y));
            Assert.AreEqual(-1.4f, y, 0.001f);
            Assert.IsFalse(FloorPick.TryChoose(new List<FoundPlane> { planes[0] }, 0f, out y));

            // Случай с кухни: ложный пол в 2.48 м под телефоном был больше настоящего.
            planes.Add(new FoundPlane(-2.48f, 5f));
            Assert.IsTrue(FloorPick.TryChoose(planes, 0f, out y));
            Assert.AreEqual(-1.4f, y, 0.001f);
        }

        private static List<FloorItem> Desks()
        {
            var r = new List<FloorItem>();   // два ряда по четыре стола, между рядами проход 3 м
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 4; i++)
                    r.Add(new FloorItem { Id = row + "_" + i, X = row * 4f, Z = i * 1.4f, Width = 1.3f, Depth = 0.8f, Yaw = 90f });
            return r;
        }

        // Комната стоит под произвольным углом. Все поместившиеся предметы должны быть внутри неё целиком.
        [Test]
        public void Fit_AnyRoom_ItemsStayInsideMarkedWalls()
        {
            foreach (float angle in new[] { 0f, 33f, 200f })
                foreach (var size in new[] { new PlanPoint(3f, 2.5f), new PlanPoint(4f, 6f), new PlanPoint(10f, 8f) })
                {
                    PlanPoint left = new PlanPoint(2f, 1f), along = RoomAlignment.Rotate(new PlanPoint(size.X, 0f), angle);
                    var right = new PlanPoint(left.X + along.X, left.Z + along.Z);
                    List<RoomFitResult> all = RoomFit.Find(Desks(), 0f, left, right, size.Z);
                    Assert.Greater(all.Count, 0);
                    foreach (RoomFitResult f in all)
                        foreach (FloorItem o in Desks().Where(d => f.Items.Contains(d.Id)))
                            foreach (float sx in new[] { -0.5f, 0.5f })
                                foreach (float sz in new[] { -0.5f, 0.5f })
                                {
                                    PlanPoint c = RoomAlignment.Rotate(new PlanPoint(sx * o.Width, sz * o.Depth), o.Yaw);
                                    PlanPoint w = RoomAlignment.Rotate(new PlanPoint(o.X + c.X, o.Z + c.Z), f.Yaw);
                                    PlanPoint local = RoomAlignment.Rotate(new PlanPoint(w.X + f.Shift.X - left.X, w.Z + f.Shift.Z - left.Z), -angle);
                                    Assert.IsTrue(local.X > 0f && local.X < size.X && local.Z < 0f && local.Z > -size.Z, angle + " " + local.X + " " + local.Z);
                                }
                    if (size.X > 9f) Assert.AreEqual(8, all[0].Items.Count, "в большую комнату помещается всё");
                    if (size.X < 3.5f) Assert.Less(all[0].Items.Count, 8);
                }
            Assert.AreEqual(0, RoomFit.Find(Desks(), 0f, new PlanPoint(0, 0), new PlanPoint(0.7f, 0), 0.7f).Count, "в кладовку ничего");
        }

        [Test]
        public void Fit_Depth_IsMeasuredTowardsViewer()
        {
            PlanPoint left = new PlanPoint(0, 0), right = new PlanPoint(4, 0);
            Assert.AreEqual(3f, RoomFit.Depth(left, right, new PlanPoint(1, -3)), 0.001f);
            Assert.Less(RoomFit.Depth(left, right, new PlanPoint(1, 3)), 0f);
        }

        [Test]
        public void Fit_StraightYaw_TurnsLongWallAlongX()
        {
            List<PlanPoint> turned = Rectangle().Select(p => RoomAlignment.Rotate(p, 25f)).ToList();
            float yaw = RoomFit.StraightYaw(turned);
            PlanPoint a = RoomAlignment.Rotate(turned[0], yaw), b = RoomAlignment.Rotate(turned[1], yaw);
            Assert.AreEqual(a.Z, b.Z, 0.01f);
        }

        [Test]
        public void Fit_DeskIsShownOnlyWithItsChair_AndVariantsDiffer()
        {
            List<FloorItem> items = Desks();
            foreach (FloorItem d in Desks())
                items.Add(new FloorItem { Id = "chair" + d.Id, Kind = "chair", X = d.X + 0.8f, Z = d.Z, Width = 0.6f, Depth = 0.6f });
            for (int i = 0; i < 8; i++) { FloorItem d = items[i]; d.Kind = "desk"; items[i] = d; }
            RoomFit.PairSeats(items, i => i.Kind == "chair", i => i.Kind == "desk");
            List<RoomFitResult> all = RoomFit.Find(items, 0f, new PlanPoint(0, 0), new PlanPoint(3, 0), 3f);
            Assert.Greater(all.Count, 0);
            foreach (RoomFitResult f in all)
                foreach (string id in f.Items.Where(x => !x.StartsWith("chair"))) Assert.IsTrue(f.Items.Contains("chair" + id));
            // Тесно даже для пары: показываем хотя бы один предмет.
            Assert.Greater(RoomFit.Find(items, 0f, new PlanPoint(0, 0), new PlanPoint(1.5f, 0), 1f).Count, 0);
        }

        // Человек остаётся внутри при любом порядке углов, для любой стены проекта и даже если стоит сбоку от отмеченного куска.
        [Test]
        public void Align_ViewerAlwaysStaysInside()
        {
            foreach (float angle in new[] { 0f, 70f, 215f })
                foreach (float side in new[] { -3f, 0.2f, 1.5f, 9f })
                    foreach (bool swapped in new[] { false, true })
                    {
                        PlanPoint a = RoomAlignment.Rotate(new PlanPoint(0, 0), angle), b = RoomAlignment.Rotate(new PlanPoint(3, 0), angle);
                        PlanPoint viewer = RoomAlignment.Rotate(new PlanPoint(side, -2f), angle);
                        List<WallFit> all = RoomAlignment.Fit(Rectangle(), 0.2f, swapped ? b : a, swapped ? a : b, viewer);
                        Assert.AreEqual(4, all.Count);
                        foreach (WallFit f in all)
                            Assert.IsTrue(RoomAlignment.Contains(Rectangle(), f, viewer), angle + " " + side + " " + swapped);
                    }
            // А без этой поправки перепутанные углы уносили человека за стену.
            var me = new PlanPoint(1.5f, -2f);
            foreach (WallFit f in RoomAlignment.Fit(Rectangle(), 0.2f, new PlanPoint(3, 0), new PlanPoint(0, 0)))
                Assert.IsFalse(RoomAlignment.Contains(Rectangle(), f, me));
        }

        private static List<PlanPoint> Points(params float[] xz)
        {
            var r = new List<PlanPoint>();
            for (int i = 0; i < xz.Length; i += 2) r.Add(new PlanPoint(xz[i], xz[i + 1]));
            return r;
        }

        private static List<FloorItem> DesksWithChairs()
        {
            List<FloorItem> items = Desks();
            for (int i = 0; i < 8; i++) { FloorItem d = items[i]; d.Kind = "desk"; items[i] = d; }
            foreach (FloorItem d in Desks())
                items.Add(new FloorItem { Id = "chair" + d.Id, Kind = "chair", X = d.X + 0.8f, Z = d.Z, Width = 0.6f, Depth = 0.6f });
            RoomFit.PairSeats(items, i => i.Kind == "chair", i => i.Kind == "desk");
            return items;
        }

        // Углы предметов в координатах настоящей комнаты.
        private static List<PlanPoint> Corners(FloorItem o, RoomFitResult f)
        {
            ItemPlace m;
            if (f.Moved.TryGetValue(o.Id, out m)) { o.X = m.X; o.Z = m.Z; o.Yaw = m.Yaw; }
            var r = new List<PlanPoint>();
            foreach (PlanPoint k in Points(-0.5f, -0.5f, 0.5f, -0.5f, 0.5f, 0.5f, -0.5f, 0.5f))
            {
                PlanPoint c = RoomAlignment.Rotate(new PlanPoint(k.X * o.Width, k.Z * o.Depth), o.Yaw);
                PlanPoint w = RoomAlignment.Rotate(new PlanPoint(o.X + c.X, o.Z + c.Z), f.Yaw);
                r.Add(new PlanPoint(w.X + f.Shift.X, w.Z + f.Shift.Z));
            }
            return r;
        }

        private static readonly List<PlanPoint> LRoom = Points(0, 0, 7, 0, 7, 3, 3, 3, 3, 7, 0, 7);
        private static readonly List<PlanPoint> NicheRoom = Points(0, 0, 5, 0, 5, 1, 6.5f, 1, 6.5f, 3, 5, 3, 5, 4, 0, 4);
        private static readonly List<PlanPoint> PillarRoom = Points(0, 0, 6, 0, 6, 5, 3.5f, 5, 3.5f, 4, 2.5f, 4, 2.5f, 5, 0, 5);
        private static readonly List<PlanPoint> SlantedRoom = Points(0, 0, 6, 0, 6, 3, 4, 5, 0, 5);

        [Test]
        public void Fit_LShapeNichePillarSlanted_NothingCrossesWallsOrEachOther()
        {
            foreach (List<PlanPoint> shape in new[] { LRoom, NicheRoom, PillarRoom, SlantedRoom })
                foreach (float angle in new[] { 0f, 41f, 160f })
                    foreach (bool reverse in new[] { false, true })
                    {
                        List<PlanPoint> room = shape.Select(p => RoomAlignment.Rotate(p, angle)).ToList();
                        if (reverse) room.Reverse();
                        List<RoomFitResult> all = RoomFit.Find(DesksWithChairs(), 0f, room);
                        Assert.Greater(all.Count, 0);
                        foreach (RoomFitResult f in all)
                        {
                            var placed = DesksWithChairs().Where(d => f.Items.Contains(d.Id)).ToList();
                            foreach (FloorItem o in placed)
                            {
                                List<PlanPoint> c = Corners(o, f);
                                // Стена может пройти и между углами предмета, поэтому проверяем точки по всему контуру.
                                for (int i = 0; i < 4; i++)
                                    for (float k = 0f; k < 1f; k += 0.1f)
                                    {
                                        PlanPoint a = c[i], b = c[(i + 1) % 4];
                                        Assert.IsTrue(PlanGeometry.Contains(room, a.X + (b.X - a.X) * k, a.Z + (b.Z - a.Z) * k), o.Id);
                                    }
                                foreach (PlanPoint corner in room) Assert.IsFalse(PlanGeometry.Contains(c, corner.X, corner.Z), "выступ внутри предмета");
                                foreach (FloorItem other in placed)
                                    if (other.Id != o.Id)
                                        foreach (PlanPoint q in Corners(other, f)) Assert.IsFalse(PlanGeometry.Contains(c, q.X, q.Z), o.Id + " в " + other.Id);
                            }
                        }
                    }
        }

        [Test]
        public void Fit_LShape_UsesBothArms()
        {
            RoomFitResult f = RoomFit.Find(DesksWithChairs(), 0f, LRoom)[0];
            var centers = DesksWithChairs().Where(d => f.Items.Contains(d.Id)).Select(d => Corners(d, f))
                .Select(c => new PlanPoint(c.Average(p => p.X), c.Average(p => p.Z))).ToList();
            Assert.IsTrue(centers.Any(c => c.X > 3f), "правая часть не пустая");
            Assert.IsTrue(centers.Any(c => c.Z > 3f), "верхняя часть не пустая");
        }

        [Test]
        public void Shape_CrookedCorners_BecomeStraight()
        {
            float yaw;
            List<PlanPoint> r = RoomShape.Straighten(
                Points(0.03f, -0.04f, 3.5f, 0.05f, 7.02f, 0.03f, 6.96f, 3.05f, 3.04f, 2.95f, 2.97f, 7.04f, -0.05f, 6.97f), out yaw);
            Assert.AreEqual(6, r.Count, "лишний угол посреди стены убран");
            for (int i = 0; i < r.Count; i++)
            {
                PlanPoint a = r[i], b = r[(i + 1) % r.Count];
                Assert.IsTrue(Math.Abs(a.X - b.X) < 0.001f || Math.Abs(a.Z - b.Z) < 0.001f, "стена " + i);
            }
            Assert.AreEqual(33f, Math.Abs(RoomDimensions.SignedArea(r)), 0.6f);
        }

        [Test]
        public void Shape_WrongOrder_IsExplained()
        {
            Assert.IsNull(RoomShape.Problem(LRoom));
            StringAssert.Contains("подряд", RoomShape.Problem(Points(0, 0, 4, 3, 4, 0, 0, 3)));
            Assert.IsNotNull(RoomShape.Problem(Points(0, 0, 1, 0)));
            Assert.AreEqual(0, RoomFit.Find(Desks(), 0f, Points(0, 0, 4, 3, 4, 0, 0, 3)).Count);
        }

        [Test]
        public void Shape_Tidy_StaysInPlace()
        {
            List<PlanPoint> crooked = Points(0.03f, -0.04f, 7.02f, 0.03f, 6.96f, 3.05f, 3.04f, 2.95f, 2.97f, 7.04f, -0.05f, 6.97f)
                .Select(p => RoomAlignment.Rotate(p, 40f)).ToList();
            List<PlanPoint> tidy = RoomShape.Tidy(crooked);
            Assert.AreEqual(6, tidy.Count);
            for (int i = 0; i < 6; i++) Assert.Less(PlanGeometry.Dist(tidy[i].X, tidy[i].Z, crooked[i].X, crooked[i].Z), 0.1f);
            List<PlanPoint> again = RoomShape.Tidy(tidy);
            for (int i = 0; i < 6; i++) Near(tidy[i].X, tidy[i].Z, again[i]);
        }
    }
}
