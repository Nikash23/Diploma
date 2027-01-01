// Освещение проекта (B-15, FR-114): время суток и светильники. Без Unity.
//
// Время суток и сторона солнца лежат в Project.Lighting, «выключен» - в самом предмете (PlacedObject.LightOff),
// поэтому состояние лампы переезжает вместе с ней при копировании, удалении и смене варианта.
// Цвета и яркости подобраны на глаз: это картинка для понимания, а не светотехнический расчёт.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    /// <summary>Цвет без Unity, 0..1.</summary>
    public struct LightColor
    {
        public float R, G, B;
        public LightColor(float r, float g, float b) { R = r; G = g; B = b; }

        public static LightColor Mix(LightColor a, LightColor b, float t)
        {
            return new LightColor(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        }
    }

    /// <summary>Каким видно небо и солнце в этот час.</summary>
    public struct DayLight
    {
        /// <summary>Высота солнца над горизонтом, градусы. Ночью меньше нуля.</summary>
        public float SunHeight;
        /// <summary>На сколько градусов солнце ушло от своего полуденного места: утром меньше нуля, вечером больше.</summary>
        public float SunTurn;
        public float Sun;                          // яркость солнца
        public LightColor SunColor, Sky, Side, Ground;   // солнце и рассеянный свет: сверху, сбоку, снизу
        public float SkyExposure, Reflections;

        private struct Key
        {
            public float Hour, Sun, Exposure, Reflections;
            public LightColor SunColor, Sky, Side, Ground;
        }

        private static Key K(float hour, float sun, LightColor sunColor, LightColor sky, LightColor side, LightColor ground, float exposure, float reflections)
        {
            return new Key { Hour = hour, Sun = sun, SunColor = sunColor, Sky = sky, Side = side, Ground = ground, Exposure = exposure, Reflections = reflections };
        }

        private static LightColor C(float r, float g, float b) { return new LightColor(r, g, b); }

        private static readonly Key[] Keys =
        {
            K(0f, 0f, C(1f, 0.6f, 0.4f), C(0.07f, 0.08f, 0.13f), C(0.05f, 0.055f, 0.09f), C(0.03f, 0.03f, 0.04f), 0.12f, 0.08f),
            K(5f, 0f, C(1f, 0.6f, 0.4f), C(0.08f, 0.09f, 0.14f), C(0.06f, 0.06f, 0.09f), C(0.03f, 0.03f, 0.04f), 0.15f, 0.1f),
            K(6.5f, 0.5f, C(1f, 0.72f, 0.48f), C(0.30f, 0.30f, 0.36f), C(0.30f, 0.26f, 0.24f), C(0.16f, 0.14f, 0.13f), 0.7f, 0.4f),
            K(8f, 1f, C(1f, 0.90f, 0.74f), C(0.50f, 0.52f, 0.58f), C(0.46f, 0.45f, 0.45f), C(0.30f, 0.29f, 0.28f), 1.1f, 0.8f),
            K(13f, 1.2f, C(1f, 0.97f, 0.90f), C(0.62f, 0.65f, 0.70f), C(0.56f, 0.56f, 0.57f), C(0.38f, 0.37f, 0.36f), 1.3f, 1f),
            K(17f, 1f, C(1f, 0.84f, 0.62f), C(0.50f, 0.48f, 0.49f), C(0.46f, 0.42f, 0.39f), C(0.30f, 0.27f, 0.25f), 1f, 0.8f),
            K(19f, 0.6f, C(1f, 0.60f, 0.35f), C(0.27f, 0.24f, 0.28f), C(0.25f, 0.20f, 0.20f), C(0.14f, 0.12f, 0.12f), 0.55f, 0.4f),
            K(20.5f, 0f, C(1f, 0.5f, 0.3f), C(0.11f, 0.12f, 0.19f), C(0.09f, 0.08f, 0.12f), C(0.05f, 0.04f, 0.06f), 0.2f, 0.15f),
            K(22f, 0f, C(1f, 0.6f, 0.4f), C(0.07f, 0.08f, 0.13f), C(0.05f, 0.055f, 0.09f), C(0.03f, 0.03f, 0.04f), 0.12f, 0.08f),
            K(24f, 0f, C(1f, 0.6f, 0.4f), C(0.07f, 0.08f, 0.13f), C(0.05f, 0.055f, 0.09f), C(0.03f, 0.03f, 0.04f), 0.12f, 0.08f)
        };

        private const float Sunrise = 6f, Sunset = 20f;

        public static DayLight At(float hour)
        {
            hour = LightingRules.Wrap(hour);
            int i = 0;
            while (i < Keys.Length - 2 && hour >= Keys[i + 1].Hour) i++;
            Key a = Keys[i], b = Keys[i + 1];
            float t = (hour - a.Hour) / (b.Hour - a.Hour);
            bool day = hour >= Sunrise && hour <= Sunset;
            float height = day ? 58f * (float)Math.Sin(Math.PI * (hour - Sunrise) / (Sunset - Sunrise)) : 0f;
            float risen = Math.Min(1f, Math.Max(0f, height / 6f));   // у самого горизонта солнце разгорается и гаснет постепенно
            float night = hour > Sunset ? hour - Sunset : hour + 24f - Sunset;
            return new DayLight
            {
                SunHeight = day ? height
                    : -40f * (float)Math.Sin(Math.PI * night / (24f - Sunset + Sunrise)),
                SunTurn = day ? (hour - 13f) * 9f : 0f,
                Sun = (a.Sun + (b.Sun - a.Sun) * t) * risen,
                SunColor = LightColor.Mix(a.SunColor, b.SunColor, t),
                Sky = LightColor.Mix(a.Sky, b.Sky, t),
                Side = LightColor.Mix(a.Side, b.Side, t),
                Ground = LightColor.Mix(a.Ground, b.Ground, t),
                SkyExposure = a.Exposure + (b.Exposure - a.Exposure) * t,
                Reflections = a.Reflections + (b.Reflections - a.Reflections) * t
            };
        }
    }

    /// <summary>Светильник проекта: предмет каталога или старый ProjectLight.</summary>
    public sealed class Lamp
    {
        public string Id, Name;
        public bool On;
        /// <summary>Откуда идёт свет, координаты проекта.</summary>
        public Vec3 From;
        /// <summary>true - светит вниз (люстры и потолочные), false - во все стороны.</summary>
        public bool Down;
        public float Power, Range;
    }

    public static class LightingRules
    {
        public const string Category = "lighting";
        public const string CeilingLampId = "lamp_ceiling_01";
        public const float DefaultHour = 13f;
        private const float LampSpacing = 3f;   // одна потолочная лампа примерно на такой квадрат
        public const int MaxCeilingLamps = 8;     // больше Unity на один пол не посчитает
        private const float FromWall = 0.5f;      // свет торшера и бра чуть отодвинут к середине комнаты, иначе на стене белое пятно

        public static float HourOf(Project p) { return p != null && p.Lighting != null ? Wrap(p.Lighting.Hour) : DefaultHour; }

        public static float Wrap(float hour)
        {
            if (float.IsNaN(hour) || float.IsInfinity(hour)) return DefaultHour;
            hour %= 24f;
            return hour < 0f ? hour + 24f : hour;
        }

        public static string PartOfDay(float hour)
        {
            hour = Wrap(hour);
            return hour < 5f || hour >= 21f ? "ночь" : hour < 11f ? "утро" : hour < 17f ? "день" : "вечер";
        }

        public static string Clock(float hour)
        {
            int minutes = (int)Math.Round(Wrap(hour) * 60f) % (24 * 60);
            return (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00");
        }

        // ---------- солнце ----------

        /// <summary>Где солнце в 13:00, градусы от оси Z проекта. Если человек не выбирал - там, куда выходят окна.</summary>
        public static float SunYawOf(Project p)
        {
            if (p != null && p.Lighting != null && p.Lighting.SunYaw.HasValue) return p.Lighting.SunYaw.Value;
            return WindowSide(p);
        }

        // Куда смотрит стена, на которой больше всего окон.
        private static float WindowSide(Project p)
        {
            if (p == null || p.Rooms.Count == 0) return 0f;
            float best = 0f, yaw = 0f;
            foreach (Wall w in p.Walls)
            {
                float area = 0f;
                foreach (Opening o in p.Openings) if (o.WallId == w.Id && o.Type == OpeningType.Window) area += o.Width * o.Height;
                if (area <= best) continue;
                Room room = p.Rooms.Find(r => r.Id == w.RoomId) ?? p.Rooms[0];
                float dx = w.B.X - w.A.X, dz = w.B.Z - w.A.Z, length = (float)Math.Sqrt(dx * dx + dz * dz);
                if (length < 0.01f) continue;
                float nx = -dz / length, nz = dx / length;
                if (PlanGeometry.Contains(room.Boundary, (w.A.X + w.B.X) / 2f + nx * 0.3f, (w.A.Z + w.B.Z) / 2f + nz * 0.3f)) { nx = -nx; nz = -nz; }
                best = area;
                yaw = (float)(Math.Atan2(nx, nz) * 180.0 / Math.PI);
            }
            return yaw;
        }

        // ---------- светильники ----------

        public static bool IsLamp(PlacedObject o, ICatalogService catalog)
        {
            CatalogItem item = o != null && catalog != null ? catalog.GetItem(o.CatalogId) : null;
            return item != null && item.CategoryId == Category;
        }

        /// <summary>Светильники открытого варианта. Одинаковые получают номера: «Торшер 1», «Торшер 2».</summary>
        public static List<Lamp> Lamps(Project p, ICatalogService catalog)
        {
            var result = new List<Lamp>();
            if (p == null) return result;
            foreach (PlacedObject o in p.Objects) if (IsLamp(o, catalog)) result.Add(LampOf(p, o, catalog.GetItem(o.CatalogId)));
            foreach (ProjectLight l in p.Lights)
                result.Add(new Lamp { Id = l.Id, Name = "Светильник", On = l.Enabled, From = l.Position, Down = l.Kind == LightKind.Spot, Power = 2f * l.Intensity, Range = 7f });
            foreach (Lamp lamp in result.ToArray())
            {
                string name = lamp.Name;
                List<Lamp> same = result.FindAll(x => x.Name == name);
                if (same.Count > 1) for (int i = 0; i < same.Count; i++) same[i].Name = name + " " + (i + 1);
            }
            return result;
        }

        public static Lamp LampOf(Project p, PlacedObject o, CatalogItem item)
        {
            float height = Math.Abs(item.Size.Y * o.Scale.Y);
            var lamp = new Lamp { Id = o.Id, Name = item.Name, On = !o.LightOff, From = o.Position };
            if (item.Placement == PlacementRule.Ceiling)
            {
                lamp.Down = true;
                lamp.From.Y -= height;
                lamp.Power = 3.2f;
                lamp.Range = 8f;
                return lamp;
            }
            lamp.Power = item.Placement == PlacementRule.Wall ? 0.8f : 1.1f;
            lamp.Range = 5f;
            if (item.Placement == PlacementRule.Floor) lamp.From.Y += height * 0.9f;
            Room room = p != null ? p.Rooms.Find(r => PlanGeometry.Contains(r.Boundary, o.Position.X, o.Position.Z)) ?? (p.Rooms.Count > 0 ? p.Rooms[0] : null) : null;
            if (room == null || room.Boundary.Count < 3) return lamp;
            PlanPoint middle = PlanGeometry.InteriorPoint(room.Boundary);
            float dx = middle.X - o.Position.X, dz = middle.Z - o.Position.Z, far = (float)Math.Sqrt(dx * dx + dz * dz);
            if (far < 0.01f) return lamp;
            float step = Math.Min(FromWall, far);
            lamp.From.X += dx / far * step;
            lamp.From.Z += dz / far * step;
            return lamp;
        }

        /// <summary>Потолочные лампы ровной сеткой по первой комнате. Пусто - не нашлось места.</summary>
        public static List<PlacedObject> CeilingLamps(Project p, ICatalogService catalog)
        {
            var result = new List<PlacedObject>();
            CatalogItem item = catalog != null ? catalog.GetItem(CeilingLampId) : null;
            if (p == null || p.Rooms.Count == 0 || item == null) return result;
            Room room = p.Rooms[0];
            float x0, x1, z0, z1;
            PlanGeometry.Bounds(room.Boundary, out x0, out x1, out z0, out z1);
            int nx = Count(x1 - x0), nz = Count(z1 - z0);
            while (nx * nz > MaxCeilingLamps) { if (nx >= nz) nx--; else nz--; }
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                    Hang(p, item, room, new PlanPoint(x0 + (x1 - x0) * (i + 0.5f) / nx, z0 + (z1 - z0) * (k + 0.5f) / nz), result);
            if (result.Count == 0) Hang(p, item, room, PlanGeometry.InteriorPoint(room.Boundary), result);
            return result;
        }

        private static int Count(float size) { return Math.Max(1, (int)Math.Round(size / LampSpacing)); }

        private static void Hang(Project p, CatalogItem item, Room room, PlanPoint at, List<PlacedObject> result)
        {
            if (!PlanGeometry.Contains(room.Boundary, at.X, at.Z)) return;
            PlacementResult place = PlacementService.Place(p, item, at, 0f, room.Floor);
            if (!place.IsValid) return;
            PlacedObject lamp = PlacementService.CreateObject(item, place);
            lamp.Layer = LayerIds.Lighting;
            result.Add(lamp);
        }
    }

    /// <summary>Меняет время суток и сторону солнца.</summary>
    public sealed class SetDayLightCommand : ICommand
    {
        private readonly float _hour;
        private readonly float? _sunYaw;
        private ProjectLighting _old;

        /// <summary>sunYaw: null - солнце со стороны окон.</summary>
        public SetDayLightCommand(float hour, float? sunYaw)
        {
            _hour = LightingRules.Wrap(hour);
            _sunYaw = sunYaw.HasValue ? (sunYaw.Value % 360f + 360f) % 360f : (float?)null;
        }

        public string Name { get { return "Время суток: " + LightingRules.Clock(_hour); } }

        public void Execute(Project project)
        {
            _old = project.Lighting;
            project.Lighting = new ProjectLighting { Hour = _hour, SunYaw = _sunYaw, UnknownFields = _old != null ? _old.UnknownFields : null };
        }

        public void Undo(Project project) { project.Lighting = _old; }
    }

    /// <summary>Включает или выключает светильники.</summary>
    public sealed class SwitchLampsCommand : ICommand
    {
        private readonly HashSet<string> _ids;
        private readonly bool _on;
        private readonly Dictionary<string, bool> _was = new Dictionary<string, bool>();

        public SwitchLampsCommand(IEnumerable<string> ids, bool on)
        {
            _ids = new HashSet<string>(ids);
            if (_ids.Count == 0) throw new ArgumentException("Не указан ни один светильник.");
            _on = on;
        }

        public string Name { get { return _on ? "Включить свет" : "Выключить свет"; } }

        public void Execute(Project project)
        {
            _was.Clear();
            foreach (PlacedObject o in project.Objects) if (_ids.Contains(o.Id)) { _was[o.Id] = !o.LightOff; o.LightOff = !_on; }
            foreach (ProjectLight l in project.Lights) if (_ids.Contains(l.Id)) { _was[l.Id] = l.Enabled; l.Enabled = _on; }
            if (_was.Count == 0) throw new InvalidOperationException("Светильник не найден.");
        }

        public void Undo(Project project)
        {
            bool on;
            foreach (PlacedObject o in project.Objects) if (_was.TryGetValue(o.Id, out on)) o.LightOff = !on;
            foreach (ProjectLight l in project.Lights) if (_was.TryGetValue(l.Id, out on)) l.Enabled = on;
        }
    }
}
