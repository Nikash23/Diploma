using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.UI;
using TMPro;
using XRInterior.Data;

namespace XRInterior.UI
{
    /// <summary>
    /// Строит World Space меню для Quest 3 (VR и MR), ставит его перед пользователем
    /// на 0,8–1,5 м, управляет экранами. Положи на пустой GameObject (или XR Interior → Add Project Menu to Scene).
    /// </summary>
    [DisallowMultipleComponent]
    public class XRMenuManager : MonoBehaviour
    {
        [Header("Размещение в 3D")]
        [Range(0.8f, 1.5f)] public float distance = 1.2f;        // ТЗ: 0,8–1,5 м
        public float heightOffset = -0.05f;                      // относительно уровня глаз
        public bool followHead = true;                           // меню мягко догоняет взгляд
        public float followAngle = 40f;
        public float followSpeed = 3f;

        [Header("Размер панели")]
        public Vector2 canvasSize = new Vector2(1000, 640);      // пикселей
        public float pixelsPerMeter = 1000f;                     // 1000 px = 1 м → панель 1,0 × 0,64 м

        [Header("Поведение")]
        public bool showOnStart = true;
        public bool hideOnOpen = true;                           // скрывать меню после «Открыть»
        public TMP_FontAsset font;                               // шрифт с кириллицей (по умолчанию — LiberationSans SDF)

        public static XRMenuManager Instance { get; private set; }
        public event Action<ProjectInfo> ProjectOpened;
        public event Action MainMenuRequested;
        public event Action SaveRequested;

        public IProjectService Service => ProjectServiceLocator.Current;
        public Canvas Canvas { get; private set; }
        public RectTransform Content { get; private set; }
        public bool IsVisible { get; private set; }

        ProjectListScreen list;
        NewProjectScreen wizard;
        Camera cam;
        bool moving, wasMenuPressed;

        void Awake()
        {
            Instance = this;
            UIF.Font = font;
            EnsureEventSystem();
            BuildCanvas();
            list = new ProjectListScreen(this, Content);
            wizard = new NewProjectScreen(this, Content);
            ShowList();
            Canvas.gameObject.SetActive(false);
        }

        void Start() { if (showOnStart) StartCoroutine(ShowDelayed()); }

        IEnumerator ShowDelayed()
        {
            yield return new WaitForSeconds(0.5f); // дать XR-ригу получить позу головы
            Show();
        }

        void OnDestroy() { if (Canvas != null) Destroy(Canvas.gameObject); }

        // ---------- построение ----------
        void EnsureEventSystem()
        {
            var es = FindFirstObjectByType<EventSystem>();
            if (es == null) es = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
            bool hasXr = es.GetComponent<XRUIInputModule>() != null;
            foreach (var mod in es.GetComponents<BaseInputModule>())
                if (!(mod is XRUIInputModule)) Destroy(mod);
            if (!hasXr) es.gameObject.AddComponent<XRUIInputModule>();
        }

        void BuildCanvas()
        {
            var go = new GameObject("XR Menu Canvas", typeof(RectTransform));
            Canvas = go.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.WorldSpace;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 2f;       // чёткий текст в шлеме
            go.AddComponent<GraphicRaycaster>();     // мышь в редакторе
            go.AddComponent<TrackedDeviceGraphicRaycaster>(); // луч контроллера XRI

            var rt = (RectTransform)go.transform;
            rt.sizeDelta = canvasSize;
            rt.localScale = Vector3.one / pixelsPerMeter;

            var bg = UIF.Box(rt, "Background", Theme.Panel, 28);
            UIF.Stretch(bg.rectTransform);
            Content = UIF.Rect("Content", rt);
            UIF.Stretch(Content, 24, 24, 24, 24);
        }

        // ---------- показ / позиционирование ----------
        bool EnsureCamera()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) cam = FindFirstObjectByType<Camera>();
            if (cam != null) Canvas.worldCamera = cam;
            return cam != null;
        }

        public void Show()
        {
            if (!EnsureCamera()) return;
            Canvas.gameObject.SetActive(true);
            Recenter();
            IsVisible = true;
            moving = false;
        }

        public void Hide() { Canvas.gameObject.SetActive(false); IsVisible = false; }
        public void Toggle() { if (IsVisible) Hide(); else Show(); }

        Vector3 FlatForward()
        {
            var f = cam.transform.forward; f.y = 0;
            if (f.sqrMagnitude < 0.01f) { f = cam.transform.up; f.y = 0; }
            return f.normalized;
        }

        void Recenter()
        {
            var f = FlatForward();
            var p = cam.transform.position + f * distance;
            p.y = cam.transform.position.y + heightOffset;
            // Канвас виден со стороны -Z, поэтому forward смотрит ОТ пользователя
            Canvas.transform.SetPositionAndRotation(p, Quaternion.LookRotation(f, Vector3.up));
        }

        void Update()
        {
            // кнопка Menu на левом контроллере — показать/скрыть меню перед собой
            var dev = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (dev.isValid && dev.TryGetFeatureValue(CommonUsages.menuButton, out bool pressed))
            {
                if (pressed && !wasMenuPressed) Toggle();
                wasMenuPressed = pressed;
            }
        }

        void LateUpdate()
        {
            if (!IsVisible || !followHead || cam == null) return;
            var t = Canvas.transform;
            var f = FlatForward();
            var toPanel = t.position - cam.transform.position; toPanel.y = 0;
            float angle = Vector3.Angle(f, toPanel);
            if (angle > followAngle) moving = true;
            if (!moving) return;
            var targetPos = cam.transform.position + f * distance;
            targetPos.y = cam.transform.position.y + heightOffset;
            float k = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
            t.position = Vector3.Lerp(t.position, targetPos, k);
            t.rotation = Quaternion.Slerp(t.rotation, Quaternion.LookRotation(f, Vector3.up), k);
            if (angle < 3f) moving = false;
        }

        // ---------- навигация между экранами ----------
        public void ShowList() { wizard.Hide(); list.Show(); }
        public void ShowWizard() { list.Hide(); wizard.Open(); }

        public void OpenProject(ProjectInfo p)
        {
            if (p == null) return;
            ProjectOpened?.Invoke(p);
            if (hideOnOpen) Hide();
        }

        public void RequestMainMenu() { MainMenuRequested?.Invoke(); }
        public void RequestSave() { Service.Save(); SaveRequested?.Invoke(); }

        /// <summary>Шапка: заголовок + «Главное меню» + «Сохранить».</summary>
        public RectTransform BuildHeader(Transform parent, string title)
        {
            var h = UIF.HGroup(parent, "Header", 12);
            UIF.Size(h, -1, 56);
            var t = UIF.Text(h.transform, title, 34, Theme.Text, FontStyles.Bold);
            UIF.Size(t, 0, -1, 1);
            UIF.Btn(h.transform, "Главное меню", BtnStyle.Secondary, RequestMainMenu, 190, 52, 20);
            UIF.Btn(h.transform, "Сохранить", BtnStyle.Secondary, RequestSave, 150, 52, 20);
            return (RectTransform)h.transform;
        }
    }
}
