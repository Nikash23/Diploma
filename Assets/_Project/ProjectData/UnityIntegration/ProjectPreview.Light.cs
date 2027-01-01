// Освещение в сцене и страница «Освещение» (B-15, FR-114): время суток, сторона солнца, светильники.
//
// Солнце - направленный свет сцены, небо и рассеянный свет - RenderSettings. Какими они были, запоминаем: в MR комнату
// освещает настоящий свет, поэтому там всё возвращается как было, работают только светильники проекта.
// Сами правила (цвета по часам, где лампа и как светит) - в Lighting/LightingRules.cs.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const float HoursPerSecond = 9f;      // время меняется плавно, но не дольше полутора секунд
        private static readonly Color LampColor = new Color(1f, 0.86f, 0.68f);

        // Чем была освещена сцена до нас.
        private sealed class SceneLight
        {
            public AmbientMode Mode;
            public Color Sky, Side, Ground;
            public SphericalHarmonicsL2 Probe;
            public float Reflections;
            public Material Skybox;

            public static SceneLight Take()
            {
                return new SceneLight
                {
                    Mode = RenderSettings.ambientMode, Sky = RenderSettings.ambientSkyColor, Side = RenderSettings.ambientEquatorColor,
                    Ground = RenderSettings.ambientGroundColor, Probe = RenderSettings.ambientProbe,
                    Reflections = RenderSettings.reflectionIntensity, Skybox = RenderSettings.skybox
                };
            }

            public void Put()
            {
                RenderSettings.ambientMode = Mode;
                RenderSettings.ambientSkyColor = Sky;
                RenderSettings.ambientEquatorColor = Side;
                RenderSettings.ambientGroundColor = Ground;
                RenderSettings.ambientProbe = Probe;
                RenderSettings.reflectionIntensity = Reflections;
                RenderSettings.skybox = Skybox;
            }
        }

        private SceneLight _sceneLight;
        private Light _sun;
        private bool _ownSun;
        private Quaternion _sunTurn;
        private Color _sunColor;
        private float _sunPower;
        private LightShadows _sunShadows;
        private Material _sky;

        private float _shownHour = -1f;    // какой час сейчас на экране; -1 - ещё никакой
        private string _shownProject;
        private bool _lightInMr;
        private int _lampsOn;

        // ---------- солнце и небо ----------

        private void ApplyLight()
        {
            Project p = _projects != null ? _projects.Current : null;
            if (p == null) return;
            if (_sceneLight == null) RememberLight();
            if (mixedReality)
            {
                if (!_lightInMr) PutSceneLight();
                _lightInMr = true;
                return;
            }
            _lightInMr = false;
            _lampsOn = _viewRoot != null ? _viewRoot.GetComponentsInChildren<Light>().Length : 0;   // спрятанный слой «Освещение» не светит
            if (_shownHour < 0f || _shownProject != p.Id) _shownHour = LightingRules.HourOf(p);   // другой проект - сразу его время
            _shownProject = p.Id;
            ShowHour(p);
        }

        private void TickLight()
        {
            Project p = _projects != null ? _projects.Current : null;
            if (p == null || mixedReality || _shownHour < 0f || _shownProject != p.Id) return;
            float left = Mathf.DeltaAngle(_shownHour * 15f, LightingRules.HourOf(p) * 15f) / 15f;   // по часам короткой дорогой
            if (Mathf.Abs(left) < 0.001f) return;
            float step = Mathf.Max(Mathf.Abs(left) * 3f, 1f) * Time.unscaledDeltaTime;
            step = Mathf.Min(step, HoursPerSecond * Time.unscaledDeltaTime);
            _shownHour = Mathf.Abs(left) <= step ? LightingRules.HourOf(p) : LightingRules.Wrap(_shownHour + Mathf.Sign(left) * step);
            ShowHour(p);
        }

#if UNITY_EDITOR
        private bool _asyncShaders;
#endif

        private void RememberLight()
        {
#if UNITY_EDITOR
            // Только в редакторе Unity: новый вид освещения первый раз готовится на ходу, и до конца подготовки всё бирюзовое.
            // Просим подождать: вместо вспышки будет короткая пауза. В сборке для шлема всё готово заранее.
            _asyncShaders = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
#endif
            _sceneLight = SceneLight.Take();
            _sun = RenderSettings.sun;
            if (_sun == null)
                foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional && l.isActiveAndEnabled) { _sun = l; break; }
            if (_sun == null)
            {
                _sun = new GameObject("Солнце").AddComponent<Light>();
                _sun.type = LightType.Directional;
                _ownSun = true;
            }
            _sunTurn = _sun.transform.rotation;
            _sunColor = _sun.color;
            _sunPower = _sun.intensity;
            _sunShadows = _sun.shadows;
            if (_sceneLight.Skybox != null) _sky = new Material(_sceneLight.Skybox) { name = "Небо проекта" };
        }

        private void PutSceneLight()
        {
            if (_sceneLight == null) return;
            _sceneLight.Put();
            if (_sun == null) return;
            _sun.transform.rotation = _sunTurn;
            _sun.color = _sunColor;
            _sun.intensity = _sunPower;
            _sun.shadows = LightShadows.None;   // стен проекта в MR нет, тени от них не нужны
        }

        private void RestoreLight()
        {
#if UNITY_EDITOR
            if (_sceneLight != null) UnityEditor.ShaderUtil.allowAsyncCompilation = _asyncShaders;
#endif
            PutSceneLight();
            if (_sun != null && !_ownSun) _sun.shadows = _sunShadows;
            if (_ownSun && _sun != null) Destroy(_sun.gameObject);
            if (_sky != null) Destroy(_sky);
        }

        private void ShowHour(Project p)
        {
            DayLight day = DayLight.At(_shownHour);
            // Лампы светят только прямо. Отражённый от стен и потолка свет заменяет небольшая тёплая добавка ко всей комнате.
            Color bounce = LampColor * (Mathf.Min(_lampsOn, 5) * 0.035f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Tint(day.Sky) + bounce;
            RenderSettings.ambientEquatorColor = Tint(day.Side) + bounce;
            RenderSettings.ambientGroundColor = Tint(day.Ground) + bounce;
            RenderSettings.reflectionIntensity = day.Reflections;
            if (_sky != null)
            {
                RenderSettings.skybox = _sky;
                if (_sky.HasProperty("_Exposure")) _sky.SetFloat("_Exposure", day.SkyExposure);
            }
            if (_sun == null) return;
            Quaternion project = _viewRoot != null ? _viewRoot.transform.rotation : Quaternion.identity;
            _sun.transform.rotation = project * Quaternion.Euler(day.SunHeight, LightingRules.SunYawOf(p) + day.SunTurn + 180f, 0f);
            _sun.color = Tint(day.SunColor);
            _sun.intensity = day.Sun;
            _sun.shadows = day.Sun > 0.01f ? LightShadows.Soft : LightShadows.None;
        }

        private static Color Tint(LightColor c) { return new Color(c.R, c.G, c.B); }

        /// <summary>На время съёмки картинок каталога - обычный дневной свет: using (new PlainLight()) { ... }</summary>
        internal sealed class PlainLight : System.IDisposable
        {
            private readonly SceneLight _before = SceneLight.Take();

            public PlainLight()
            {
                DayLight day = DayLight.At(LightingRules.DefaultHour);
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = Tint(day.Sky);
                RenderSettings.ambientEquatorColor = Tint(day.Side);
                RenderSettings.ambientGroundColor = Tint(day.Ground);
                RenderSettings.reflectionIntensity = day.Reflections;
            }

            public void Dispose() { _before.Put(); }
        }

        // ---------- светильники ----------

        private static Material _glow;

        // Простой светильник из цилиндров, пока нет модели. box - его размер, center - середина (от точки привязки).
        private void DrawLamp(Transform root, Lamp lamp, PlacementRule place, Vector3 center, Vector3 box, bool noModel)
        {
            if (noModel)
            {
                Color metal = new Color(0.30f, 0.30f, 0.32f);
                float top = center.y + box.y / 2f, low = center.y - box.y / 2f, wide = Mathf.Min(box.x, box.z);
                switch (place)
                {
                    case PlacementRule.Ceiling:
                        if (box.y < 0.3f)   // плоский: корпус и светящийся круг снизу
                        {
                            Piece(root, new Vector3(0f, top - box.y * 0.3f, 0f), new Vector3(box.x, box.y * 0.6f, box.z), metal, false);
                            Piece(root, new Vector3(0f, top - box.y * 0.7f, 0f), new Vector3(box.x * 0.9f, box.y * 0.5f, box.z * 0.9f), metal, true, lamp.On);
                            break;
                        }
                        Piece(root, new Vector3(0f, top - 0.015f, 0f), new Vector3(0.12f, 0.03f, 0.12f), metal, false);
                        Piece(root, new Vector3(0f, (top + low + 0.25f) / 2f, 0f), new Vector3(0.015f, top - low - 0.25f, 0.015f), metal, false);
                        Piece(root, new Vector3(0f, low + 0.125f, 0f), new Vector3(wide, 0.25f, wide), metal, true, lamp.On);
                        break;
                    case PlacementRule.Wall:
                        Piece(root, new Vector3(0f, center.y, 0.02f), new Vector3(0.1f, box.y * 0.8f, 0.04f), metal, false);
                        Piece(root, new Vector3(0f, center.y, box.z * 0.6f), new Vector3(box.x * 0.7f, box.y, box.z * 0.7f), metal, true, lamp.On);
                        break;
                    default:
                        Piece(root, new Vector3(0f, low + 0.015f, 0f), new Vector3(wide * 0.8f, 0.03f, wide * 0.8f), metal, false);
                        Piece(root, new Vector3(0f, low + box.y * 0.42f, 0f), new Vector3(0.025f, box.y * 0.8f, 0.025f), metal, false);
                        Piece(root, new Vector3(0f, top - 0.15f, 0f), new Vector3(wide, 0.3f, wide), metal, true, lamp.On);
                        break;
                }
            }
            if (lamp.On) AddBulb(lamp, root);
        }

        // shade - абажур: включённый светится, выключенный белый.
        private static void Piece(Transform root, Vector3 at, Vector3 size, Color color, bool shade, bool on = false)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = shade ? "Абажур" : "Корпус";
            DestroyImmediate(go.GetComponent<Collider>());   // луч ловит общий блок предмета
            go.transform.SetParent(root, false);
            go.transform.localPosition = at;
            go.transform.localScale = new Vector3(size.x, size.y / 2f, size.z);   // цилиндр Unity высотой 2
            Renderer look = go.GetComponent<Renderer>();
            look.shadowCastingMode = ShadowCastingMode.Off;
            if (shade && on && Glow() != null) look.sharedMaterial = Glow();
            else ContentLibrary.Paint(look, shade ? new Color(0.92f, 0.91f, 0.88f) : color);
        }

        // Свой шейдер из Resources: он точно есть в сборке и не зависит от освещения.
        private static Material Glow()
        {
            if (_glow != null) return _glow;
            Shader shader = Resources.Load<Shader>("LampGlow");
            if (shader == null) { Debug.LogWarning("[B] нет шейдера Resources/LampGlow, включённые лампы не светятся."); return null; }
            _glow = new Material(shader) { name = "Включённая лампа" };
            return _glow;
        }

        private void AddBulb(Lamp lamp, Transform holder = null)
        {
            var bulb = new GameObject("Свет лампы").AddComponent<Light>();
            bulb.transform.SetParent(_viewRoot.transform, false);
            bulb.transform.localPosition = new Vector3(lamp.From.X, lamp.From.Y, lamp.From.Z);
            if (holder != null) bulb.transform.SetParent(holder, true);   // лампу несут в руке - свет едет с ней
            bulb.type = lamp.Down ? LightType.Spot : LightType.Point;
            if (lamp.Down)
            {
                bulb.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                bulb.spotAngle = 160f;
                bulb.innerSpotAngle = 90f;
            }
            bulb.color = LampColor;
            bulb.intensity = lamp.Power;
            bulb.range = lamp.Range;
            bulb.shadows = LightShadows.None;   // тени от каждой лампы шлем не потянет
        }

        // ---------- страница ----------

        private void AddLightPage(MenuModel menu)
        {
            List<MenuBlock> m = menu.Body;
            Project p = _projects.Current;
            float hour = LightingRules.HourOf(p);
            m.Add(MenuBlock.Info("Время суток", LightingRules.Clock(hour) + " · " + LightingRules.PartOfDay(hour)));
            m.Add(MenuBlock.Row(HourButton("Утро", 8f, hour), HourButton("День", 13f, hour), HourButton("Вечер", 19f, hour), HourButton("Ночь", 23f, hour)));
            m.Add(Stepper("Точнее", LightingRules.Clock(hour), v => SetDayLight(hour + v, SunYaw(p))));
            m.Add(Stepper("Сторона солнца", SunYaw(p).HasValue ? Mathf.RoundToInt(SunYaw(p).Value) + "°" : "где окна",
                v => SetDayLight(hour, LightingRules.SunYawOf(p) + v * 45f)));
            if (SunYaw(p).HasValue) m.Add(MenuBlock.Button("Солнце со стороны окон", () => SetDayLight(hour, null)).WithIcon("window"));
            if (mixedReality)
                m.Add(MenuBlock.Label("В MR комнату освещает настоящий свет, поэтому время суток видно только в VR. Светильники проекта освещают виртуальную мебель."));

            m.Add(MenuBlock.Space());
            List<Lamp> lamps = LightingRules.Lamps(p, _catalog);
            int on = lamps.FindAll(l => l.On).Count;
            m.Add(Title("Светильники"));
            if (lamps.Count == 0) m.Add(MenuBlock.Label("В этом варианте светильников нет. Повесьте их на потолок одной кнопкой или выберите в каталоге."));
            else
            {
                m.Add(MenuBlock.Info("Включено", on + " из " + lamps.Count));
                var ids = lamps.ConvertAll(l => l.Id);
                m.Add(MenuBlock.Row(
                    MenuBlock.Button("Включить все", () => SwitchLamps(ids, true), on < lamps.Count).WithIcon("light"),
                    MenuBlock.Button("Выключить все", () => SwitchLamps(ids, false), on > 0)));
                foreach (Lamp lamp in lamps)
                {
                    string id = lamp.Id;
                    bool lit = lamp.On;
                    m.Add(MenuBlock.Check(lamp.Name, lit, () => SwitchLamps(new[] { id }, !lit)));
                }
            }
            bool hung = p.Objects.Exists(o => o.CatalogId == LightingRules.CeilingLampId);
            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Повесить на потолок", HangLamps, !hung && p.Rooms.Count > 0).As(lamps.Count == 0 ? MenuTone.Primary : MenuTone.Normal, "plus"),
                MenuBlock.Button("Из каталога", () => { _catalogCategory = LightingRules.Category; _itemSearch = ""; OpenTab(TabAdd); }).WithIcon("catalog")));
        }

        private static float? SunYaw(Project p) { return p.Lighting != null ? p.Lighting.SunYaw : null; }

        private MenuBlock HourButton(string text, float at, float now)
        {
            return MenuBlock.Button(text, () => SetDayLight(at, SunYaw(_projects.Current)), true, Mathf.Abs(at - now) < 0.01f);
        }

        private void SetDayLight(float hour, float? sunYaw) { _commands.Execute(new SetDayLightCommand(hour, sunYaw)); }

        private void SwitchLamps(IEnumerable<string> ids, bool on) { _commands.Execute(new SwitchLampsCommand(ids, on)); }

        private void HangLamps()
        {
            List<PlacedObject> lamps = LightingRules.CeilingLamps(_projects.Current, _catalog);
            if (lamps.Count == 0) { _status = "На потолке не нашлось места для ламп."; return; }
            _commands.Execute(new CompositeCommand("Повесить лампы", lamps.ConvertAll(o => (ICommand)new AddObjectCommand(o))));
            _status = "Повешено ламп: " + lamps.Count + ".";
        }
    }
}
