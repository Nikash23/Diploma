using UnityEngine;

namespace XRInterior.Alignment
{
    /// <summary>
    /// Рисует контур проекта (ProjectOutline) на полу линией. Владелец: разработчик A (A-08).
    /// Объект с этим компонентом должен быть ДОЧЕРНИМ к ProjectRoot: линия в локальных
    /// координатах проекта, поэтому двигается вместе с проектом (автосовмещение, стики, калибровка).
    /// Оси начала проекта (красная X, синяя Z) нужны для отладки калибровки по углу 2 тестовой комнаты;
    /// по умолчанию выключены (Show Axes): в проекте по скану (B-03) начало проекта = начало координат шлема,
    /// и оси оказываются посреди комнаты.
    /// Floor Height: высота пола в координатах проекта. У шаблонов пол на 0, у помещения по скану (B-03)
    /// пол на высоте реального пола (снимок в координатах мира), её задаёт ScanRoomBootstrap через SetFloorHeight.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class ProjectOutlineView : MonoBehaviour
    {
        [SerializeField] private ProjectOutline outline;
        [SerializeField] private Material lineMaterial;
        [SerializeField] private Color color = Color.yellow;
        [SerializeField] private float width = 0.02f;
        [Tooltip("Высота линии над полом проекта, м")]
        [SerializeField] private float height = 0.02f;
        [Tooltip("Высота пола в координатах проекта, м (0 у шаблонов; у помещения по скану задаётся из кода)")]
        [SerializeField] private float floorHeight = 0f;
        [Tooltip("Показывать оси начала проекта (отладка калибровки)")]
        [SerializeField] private bool showAxes = false;
        [Tooltip("Длина осей в начале проекта, м")]
        [SerializeField] private float axisLength = 0.5f;

        private LineRenderer _line;
        private LineRenderer _axisX, _axisZ;
        private int _lastCount = -1;
        private int _lastVersion = -1;

        /// <summary>Высота пола в координатах проекта, м. Линия и оси рисуются над ней.</summary>
        public float FloorHeight => floorHeight;

        /// <summary>Поднять контур на высоту пола проекта (помещение по скану B-03).</summary>
        public void SetFloorHeight(float y)
        {
            floorHeight = y;
            Rebuild();
            UpdateAxes();
        }

        /// <summary>Показать или спрятать оси начала проекта.</summary>
        public void SetAxesVisible(bool visible)
        {
            showAxes = visible;
            UpdateAxes();
        }

        private void OnEnable()
        {
            _line = GetComponent<LineRenderer>();
            _line.useWorldSpace = false;
            _line.loop = true;
            _line.widthMultiplier = width;
            _line.startColor = color;
            _line.endColor = color;
            if (lineMaterial != null) _line.sharedMaterial = lineMaterial;

            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;

            _axisX = CreateAxis("AxisX_S1", Color.red);
            _axisZ = CreateAxis("AxisZ_S2", Color.blue);
            UpdateAxes();
            Rebuild();
        }

        private void Update()
        {
            if (outline != null && (outline.Corners.Count != _lastCount || outline.Version != _lastVersion)) Rebuild();
        }

        private void Rebuild()
        {
            if (outline == null || _line == null) return;
            var corners = outline.Corners;
            _lastCount = corners.Count;
            _lastVersion = outline.Version;
            _line.positionCount = corners.Count;
            float y = floorHeight + height;
            for (int i = 0; i < corners.Count; i++)
                _line.SetPosition(i, new Vector3(corners[i].x, y, corners[i].y));
        }

        private LineRenderer CreateAxis(string name, Color c)
        {
            Transform existing = transform.Find(name);
            if (existing != null) return existing.GetComponent<LineRenderer>();
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.widthMultiplier = width * 1.5f;
            lr.startColor = c;
            lr.endColor = c;
            if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
            return lr;
        }

        private void UpdateAxes()
        {
            float y = floorHeight + height + 0.005f;
            SetAxis(_axisX, Vector3.right, y);
            SetAxis(_axisZ, Vector3.forward, y);
        }

        private void SetAxis(LineRenderer lr, Vector3 dir, float y)
        {
            if (lr == null) return;
            lr.gameObject.SetActive(showAxes);
            lr.SetPosition(0, new Vector3(0f, y, 0f));
            lr.SetPosition(1, dir * axisLength + new Vector3(0f, y, 0f));
        }
    }
}