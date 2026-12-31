// Где стоят окна меню и как их переносят (вторая часть XrMenuPanel).
//
// Опора - точка у глаз пользователя, повёрнутая туда, куда он смотрел. Окна стоят вокруг неё дугой.
//  - _stage: экран проектов, страницы и раскрытая раскладка. Встаёт перед пользователем, когда окно открывают, и дальше
//    стоит на месте: в нём выбирают, оно не должно двигаться.
//  - _bar: полоска. Ниже взгляда и наклонена, как пульт. «Ездить за мной» (по умолчанию): пока смотришь по сторонам, она
//    стоит; отвернулся или отошёл - плавно догоняет. «Стоять на месте»: зовёт её левая ≡ (M на клавиатуре).
//    «Закрепить на руке»: всё меню уменьшается и крепится над левым контроллером.
// Под каждым окном ручка: луч, зажатый триггер - и окно едет за лучом, поворачиваясь к пользователю. Руку вперёд - дальше,
// на себя - ближе. За ручку верхней строки едет вся раскрытая раскладка. Место полоски запоминается.
// Кнопка ≡ (M): меню не перед глазами - ставит его перед пользователем, иначе прячет.

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.EditorXR
{
    public partial class XrMenuPanel
    {
        private const string PlaceKey = "ui.bar.place", BarAngleKey = "ui.bar.angle", BarHeightKey = "ui.bar.height", BarRadiusKey = "ui.bar.radius";
        private const float BarAngleLimit = 25f;   // дальше вбок нельзя: посмотришь на полоску, а она уедет следом за взглядом
        private const float StageLost = 4f;        // ушёл от окна дальше - оно встаёт перед пользователем заново

        private Transform _stage, _bar;
        private PanelPlace _place;
        private bool _onWrist { get { return _place == PanelPlace.Wrist; } }
        private Vector3 _flat = Vector3.forward;   // куда смотрит пользователь, без наклона головы

        private string _scene = "";      // что открыто на _stage
        private bool _stageShown, _stagePlaced, _stageMoved;
        private float _stageTime, _stageFit = 1f;

        private bool _barPlaced, _following;
        private float _barAngle, _barHeight, _barRadius, _barFit = 1f;   // место полоски относительно глаз

        private bool _roomAway;          // экран проектов: комната спрятана
        private GameObject _dome;

        private void LoadPlace()
        {
            _place = (PanelPlace)Mathf.Clamp(PlayerPrefs.GetInt(PlaceKey, (int)firstPlace), 0, 2);
            _barAngle = PlayerPrefs.GetFloat(BarAngleKey, 0f);
            _barHeight = PlayerPrefs.GetFloat(BarHeightKey, -barBelowEyes);
            _barRadius = PlayerPrefs.GetFloat(BarRadiusKey, barDistance);
        }

        private void SaveBar()
        {
            PlayerPrefs.SetFloat(BarAngleKey, _barAngle);
            PlayerPrefs.SetFloat(BarHeightKey, _barHeight);
            PlayerPrefs.SetFloat(BarRadiusKey, _barRadius);
        }

        // ---------- место каждого окна на опоре ----------

        private void Place(Island island, float angle, float top, float size = 1f, float nearer = 0f)
        {
            island.Angle = angle;
            island.Top = top;
            island.Rect.localScale = Vector3.one * pixelsToMeters * size;
            if (island.Handle != null) island.Handle.gameObject.SetActive(!_onWrist);
            float turn = angle * Mathf.Deg2Rad;
            if (_onWrist)   // на руке всё в одной плоскости
            {
                island.Rect.localPosition = new Vector3(turn * distance, -top * pixelsToMeters, -nearer);
                island.Rect.localRotation = Quaternion.identity;
                return;
            }
            if (island.Moved)
            {
                island.Rect.localPosition = island.MovedPosition;
                island.Rect.localRotation = island.MovedRotation;
                return;
            }
            // Дуга: до любого окна одно расстояние, и каждое смотрит на пользователя.
            float radius = distance - nearer;
            island.Rect.localPosition = new Vector3(Mathf.Sin(turn) * radius, topAboveEyes - top * pixelsToMeters, Mathf.Cos(turn) * radius);
            island.Rect.localRotation = Quaternion.Euler(0f, angle, 0f);
        }

        private void PlaceStrip()
        {
            _strip.Rect.localScale = Vector3.one * barPixelsToMeters;
            _strip.Handle.gameObject.SetActive(!_onWrist);
            if (_onWrist)
            {
                _strip.Rect.localPosition = new Vector3(0f, -StageHeight * pixelsToMeters, -0.03f);
                _strip.Rect.localRotation = Quaternion.identity;
                return;
            }
            _strip.Rect.localPosition = new Vector3(0f, _barHeight, _barRadius);
            _strip.Rect.localRotation = Quaternion.Euler(BarPitch(), 0f, 0f);
        }

        // Наклон к глазам, как у пульта.
        private float BarPitch() { return Mathf.Atan2(-_barHeight, _barRadius) * Mathf.Rad2Deg * 0.9f; }

        // ---------- каждый кадр ----------

        private void LateUpdate()
        {
            if (!_built) return;
            Camera cam = GetHead();
            if (cam == null) return;
            foreach (Island i in _islands) if (i.Canvas.worldCamera != cam) i.Canvas.worldCamera = cam;

            Transform eyes = cam.transform;
            if (_dome != null && _dome.activeSelf) _dome.transform.position = eyes.position;
            LookFlat(eyes);
            if (_hidden) return;

            if (_onWrist)
            {
                FollowWrist(eyes);
                return;
            }
            if (_drag != null)
            {
                DragWindow(eyes.position);
                return;
            }
            KeepStage(eyes.position);
            KeepBar(eyes.position);
        }

        private void LookFlat(Transform eyes)
        {
            Vector3 flat = eyes.forward;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.0001f) _flat = flat.normalized;   // если смотрят строго вверх или вниз, берём прежнее направление
        }

        private static float YawOf(Vector3 direction) { return Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg; }

        // Окно открыли или сменили. Уже открытое и стоящее на виду не трогаем.
        private void StageOpened(bool wasShown)
        {
            Camera cam = GetHead();
            if (wasShown && _stagePlaced && cam != null && StageInView(cam.transform)) return;
            _stagePlaced = false;
            _stageTime = Time.unscaledTime;
        }

        private bool StageInView(Transform eyes)
        {
            return InView(eyes, _main.Shown ? _main.Rect.position : _stage.position + _stage.forward * distance * _stageFit, distance + 1f, 47f);
        }

        private bool InView(Transform eyes, Vector3 point, float reach, float angle)
        {
            Vector3 to = point - eyes.position;
            to.y = 0f;
            LookFlat(eyes);
            return to.magnitude < reach && Vector3.Angle(_flat, to) < angle;
        }

        private void KeepStage(Vector3 eyes)
        {
            if (!_stageShown && !_dockOpen) return;
            float step = (eyes - _stage.position).magnitude;
            // Первые секунды после появления: очки ещё могли определять рост и место пользователя.
            bool settling = !_stageMoved && step > 0.3f && Time.unscaledTime - _stageTime < 3f;
            if (!_stagePlaced || settling || step > StageLost) PlaceStage(eyes);
        }

        private void PlaceStage(Vector3 eyes)
        {
            _stageFit = _roomAway ? 1f : FitAt(eyes, _flat, distance, 30f);
            _stage.localScale = Vector3.one * _stageFit;
            _stage.position = eyes;
            _stage.rotation = Quaternion.Euler(0f, YawOf(_flat), 0f);
            _stagePlaced = true;
            _stageMoved = false;
        }

        // Полоска не дёргается от каждого движения головы: едет, только если отвернуться или отойти.
        private void KeepBar(Vector3 eyes)
        {
            float step = (eyes - _bar.position).magnitude;
            if (!_barPlaced || step > StageLost) { PlaceBar(eyes); return; }
            if (_place != PanelPlace.Follow || IsPressing()) return;   // во время нажатия кнопка не должна уезжать из-под луча

            float yaw = _bar.eulerAngles.y, target = YawOf(_flat) + _barAngle, turn = Mathf.Abs(Mathf.DeltaAngle(yaw, target));
            float fit = FitAt(eyes, Quaternion.Euler(0f, target, 0f) * Vector3.forward, _barRadius, 20f);
            if (!_following && (turn > followAngle || step > followStep || Mathf.Abs(fit - _barFit) > 0.08f)) _following = true;
            if (!_following) return;

            float t = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
            _barFit = Mathf.Lerp(_barFit, fit, t);
            PutBar(Vector3.Lerp(_bar.position, eyes, t), Mathf.LerpAngle(yaw, target, t));
            if (turn < 1.5f && step < 0.02f) _following = false;
        }

        private void PlaceBar(Vector3 eyes)
        {
            float yaw = YawOf(_flat) + _barAngle;
            _barFit = FitAt(eyes, Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, _barRadius, 20f);
            PutBar(eyes, yaw);
            _barPlaced = true;
            _following = false;
        }

        private void PutBar(Vector3 eyes, float yaw)
        {
            _bar.localScale = Vector3.one * _barFit;
            _bar.position = eyes;
            _bar.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        // Во сколько раз приблизить и уменьшить окна, чтобы ни середина, ни края не ушли за стену. Выглядят они так же.
        private float FitAt(Vector3 eyes, Vector3 ahead, float radius, float spread)
        {
            float free = radius + 0.1f;
            for (int side = -1; side <= 1; side++)
                free = Mathf.Min(free, preview.FreeDistance(eyes, Quaternion.Euler(0f, side * spread, 0f) * ahead, radius + 0.1f));
            return Mathf.Clamp((free - 0.1f) / radius, 0.4f, 1f);
        }

        // ---------- перенос окна лучом ----------

        private sealed class Drag
        {
            public XrPanelHandle Handle;
            public Island Island;
            public Transform Ray;                // контроллер; null - мышь
            public Vector3 Origin, Direction;    // луч относительно контроллера
            public Vector3 Grip;                 // за какую точку окна взялись
            public float Distance, Reach;
        }

        private Drag _drag;

        private void AddHandle(Island island)
        {
            RectTransform rect = NewRect("Ручка", island.Rect);
            rect.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 1f);
            float width = Mathf.Min(300f, island.Rect.sizeDelta.x);
            rect.sizeDelta = new Vector2(width, 44f);
            rect.anchoredPosition = new Vector2(0f, -2f);
            Image area = rect.gameObject.AddComponent<Image>();
            area.color = new Color(0f, 0f, 0f, 0.01f);   // ловит луч, но не видна

            RectTransform pill = NewRect("Чёрточка", rect);
            pill.anchorMin = pill.anchorMax = pill.pivot = new Vector2(0.5f, 0.5f);
            pill.sizeDelta = new Vector2(width * 0.5f, 12f);
            Image line = pill.gameObject.AddComponent<Image>();
            Skin(line, new Color(1f, 1f, 1f, 0.45f), 6);
            line.raycastTarget = false;

            island.Handle = rect.gameObject.AddComponent<XrPanelHandle>();
            island.Handle.Owner = this;
            island.Handle.Pill = line;
        }

        internal void GrabWithRay(XrPanelHandle handle, PointerEventData data)
        {
            var ray = data as TrackedDeviceEventData;
            var hand = ray != null ? ray.interactor as Component : null;
            if (hand == null || ray.rayPoints == null || ray.rayPoints.Count == 0) return;
            Vector3 origin = ray.rayPoints[0], hit = ray.pointerCurrentRaycast.worldPosition;
            StartDrag(handle, hand.transform, origin, hit);
        }

        private bool GrabWithMouse(Vector2 screen, Camera cam)
        {
            foreach (Island i in _islands)
            {
                if (i.Handle == null || !i.Shown || !i.Handle.isActiveAndEnabled) continue;
                var rect = (RectTransform)i.Handle.transform;
                if (!RectTransformUtility.RectangleContainsScreenPoint(rect, screen, cam)) continue;
                Vector3 hit;
                if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(rect, screen, cam, out hit)) continue;
                StartDrag(i.Handle, null, cam.ScreenPointToRay(screen).origin, hit);
                return true;
            }
            return false;
        }

        private void StartDrag(XrPanelHandle handle, Transform hand, Vector3 origin, Vector3 hit)
        {
            Camera cam = GetHead();
            Island island = _islands.Find(i => i.Handle == handle);
            Vector3 direction = hit - origin;
            if (_drag != null || island == null || cam == null || _onWrist || direction.magnitude < 0.05f) return;
            _drag = new Drag
            {
                Handle = handle,
                Island = island,
                Ray = hand,
                Origin = hand != null ? hand.InverseTransformPoint(origin) : Vector3.zero,
                Direction = hand != null ? hand.InverseTransformDirection(direction.normalized) : Vector3.zero,
                Grip = island.Rect.InverseTransformPoint(hit),
                Distance = direction.magnitude,
                Reach = (origin - cam.transform.position).magnitude
            };
            handle.SetHeld(true);
        }

        // Где сейчас луч, которым держат окно. false - отпустили.
        private bool DragRay(out Vector3 origin, out Vector3 direction)
        {
            origin = direction = Vector3.zero;
            if (_drag.Ray != null)
            {
                origin = _drag.Ray.TransformPoint(_drag.Origin);
                direction = _drag.Ray.TransformDirection(_drag.Direction);
                return _drag.Ray.gameObject.activeInHierarchy;
            }
            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.isPressed) return false;
            Ray ray = GetHead().ScreenPointToRay(mouse.position.ReadValue());
            origin = ray.origin;
            direction = ray.direction;
            return true;
        }

        private void DragWindow(Vector3 eyes)
        {
            Vector3 origin, direction;
            if (!DragRay(out origin, out direction)) { ReleaseWindow(_drag.Handle); return; }
            // Руку вытянули - окно дальше, притянули - ближе (втрое быстрее руки, иначе далеко не отодвинуть).
            float away = _drag.Distance + ((origin - eyes).magnitude - _drag.Reach) * 2f;
            MoveWindow(_drag.Island, _drag.Grip, origin + direction * Mathf.Clamp(away, 0.35f, 4f), eyes, 1f - Mathf.Exp(-14f * Time.deltaTime));
        }

        // Ставит окно так, чтобы точка grip (в координатах окна) оказалась в point, лицом к глазам.
        private void MoveWindow(Island island, Vector3 grip, Vector3 point, Vector3 eyes, float turnShare)
        {
            RectTransform rect = island.Rect;
            float scale = rect.lossyScale.x;
            Vector3 look = point + Vector3.up * (rect.rect.height * 0.5f * scale) - eyes, flat = look;
            flat.y = 0f;
            if (flat.magnitude < 0.25f) return;   // прямо над головой или под ногами: некуда повернуть
            bool whole = island == _header;
            Quaternion turn = Quaternion.Slerp(rect.rotation, Quaternion.LookRotation(whole ? flat : look, Vector3.up), turnShare);

            if (island == _strip)
            {
                Vector3 place = point - turn * (grip * scale) - eyes;
                flat = place;
                flat.y = 0f;
                _barRadius = Mathf.Clamp(flat.magnitude / _barFit, 0.45f, 2.5f);
                _barHeight = Mathf.Clamp(place.y / _barFit, -1.1f, 0.6f);
                PutBar(eyes, YawOf(flat));
                PlaceStrip();
                return;
            }
            Vector3 position = point - turn * (grip * scale);
            if (whole)
            {
                // Строка сверху держит всю раскладку: двигаем опору так, чтобы строка попала на место.
                _stage.rotation = turn;
                _stage.position = position - turn * (rect.localPosition * _stageFit);
                _stageMoved = true;
                return;
            }
            rect.rotation = turn;
            rect.position = position;
            island.Moved = true;
            island.MovedPosition = rect.localPosition;
            island.MovedRotation = rect.localRotation;
            _stageMoved = true;
        }

        internal void ReleaseWindow(XrPanelHandle handle)
        {
            if (_drag == null || _drag.Handle != handle) return;
            Island island = _drag.Island;
            _drag = null;
            handle.SetHeld(false);
            if (island != _strip) return;
            float side = Mathf.DeltaAngle(YawOf(_flat), _bar.eulerAngles.y);
            _barAngle = Mathf.Abs(side) < 8f ? 0f : Mathf.Clamp(side, -BarAngleLimit, BarAngleLimit);
            _following = false;
            SaveBar();
        }

        private void ResetPlaces()
        {
            foreach (Island i in _islands) i.Moved = false;
            _barAngle = 0f;
            _barHeight = -barBelowEyes;
            _barRadius = barDistance;
            SaveBar();
            _builtVersion = -1;
            BringToUser();
        }

        // ---------- позвать, спрятать, выбрать место ----------

        // Окна и полоска встают перед пользователем. Как они стоят друг относительно друга, не меняется.
        private void BringToUser()
        {
            _stagePlaced = false;
            _barPlaced = false;
            _stageTime = Time.unscaledTime;
        }

        private void Summon()
        {
            Camera cam = GetHead();
            if (_hidden)
            {
                SetHidden(false);
                BringToUser();
                return;
            }
            if (cam != null && !_onWrist)
            {
                bool seen = _stageShown ? StageInView(cam.transform) : InView(cam.transform, _strip.Rect.position, _barRadius + 1f, 45f);
                if (!seen) { BringToUser(); return; }
            }
            SetHidden(true);
        }

        private void SetHidden(bool hidden)
        {
            _hidden = hidden;
            if (hidden && _drag != null) ReleaseWindow(_drag.Handle);
            foreach (Island i in _islands)
            {
                i.Canvas.enabled = !hidden;
                i.Raycaster.enabled = !hidden;
            }
            ApplyRoom();
        }

        private void SetPlace(PanelPlace place)
        {
            if (place == PanelPlace.Wrist && FindLeftHand() == null)
            {
                preview.Status = "Левый контроллер не найден, полоска осталась на месте.";
                return;
            }
            _place = place;
            PlayerPrefs.SetInt(PlaceKey, (int)place);
            _builtVersion = -1;   // на руке окна стоят плоско, в воздухе - дугой
            BringToUser();
        }

        // Всё меню над левым контроллером, повёрнуто к глазам.
        private void FollowWrist(Transform eyes)
        {
            Transform hand = FindLeftHand();
            if (hand == null || !hand.gameObject.activeInHierarchy) { _place = PanelPlace.Follow; BringToUser(); _builtVersion = -1; return; }   // контроллер выключен
            float height = StageHeight * pixelsToMeters * wristScale;
            Vector3 position = hand.position + Vector3.up * (wristLift + height);   // верхний край раскладки
            Vector3 look = position - eyes.position;
            look.y = 0f;
            if (look.sqrMagnitude < 0.0001f) look = _flat;
            Quaternion turn = Quaternion.LookRotation(look.normalized, Vector3.up);
            foreach (Transform rig in new[] { _stage, _bar })
            {
                rig.localScale = Vector3.one * wristScale;
                rig.position = position;
                rig.rotation = turn;
            }
        }

        // ---------- комната за экраном проектов ----------

        private void ApplyRoom()
        {
            bool away = _roomAway && !_hidden;
            preview.RoomHidden = away;
            bool dark = away && !preview.mixedReality;   // в MR вокруг настоящая комната, её не закрываем
            if (dark && _dome == null) _dome = MakeDome();
            if (_dome != null) _dome.SetActive(dark);
        }

        // Тёмный купол вокруг пользователя: закрывает небо и всё, что дальше 10 метров.
        private GameObject MakeDome()
        {
            GameObject dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dome.name = "Фон экрана проектов";
            dome.transform.SetParent(transform, false);
            dome.transform.localScale = Vector3.one * 20f;
            DestroyImmediate(dome.GetComponent<Collider>());
            MeshFilter filter = dome.GetComponent<MeshFilter>();
            Mesh inside = Instantiate(filter.sharedMesh);   // тот же шар, но видимый изнутри
            int[] triangles = inside.triangles;
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int first = triangles[i];
                triangles[i] = triangles[i + 1];
                triangles[i + 1] = first;
            }
            inside.triangles = triangles;
            filter.sharedMesh = inside;
            Material paint = ProjectPreview.MakeShellMaterial("Фон экрана проектов");
            paint.SetColor("_Color", new Color(0.055f, 0.07f, 0.10f, 1f));
            paint.renderQueue = 2501;   // первым среди прозрачных: после неба, но до окон меню
            Renderer renderer = dome.GetComponent<Renderer>();
            renderer.sharedMaterial = paint;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return dome;
        }
    }
}
