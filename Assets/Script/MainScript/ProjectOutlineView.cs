using UnityEngine;

namespace XRInterior.Alignment
{
    /// <summary>
    /// Рисует контур проекта (ProjectOutline) на полу линией. Владелец: разработчик A (A-08).
    /// Объект с этим компонентом должен быть ДОЧЕРНИМ к ProjectRoot: линия в локальных
    /// координатах проекта, поэтому двигается вместе с проектом (автосовмещение, стики, калибровка).
    /// Отдельно отмечает угол 2 (начало проекта) короткими линиями осей: красная X (вдоль S1), синяя Z (вдоль S2).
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
        [Tooltip("Длина осей в углу 2, м")]
        [SerializeField] private float axisLength = 0.5f;

        private LineRenderer _line;
        private int _lastCount = -1;
        private int _lastVersion = -1;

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

            CreateAxis("AxisX_S1", Vector3.right, Color.red);
            CreateAxis("AxisZ_S2", Vector3.forward, Color.blue);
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
            for (int i = 0; i < corners.Count; i++)
                _line.SetPosition(i, new Vector3(corners[i].x, height, corners[i].y));
        }

        private void CreateAxis(string name, Vector3 dir, Color c)
        {
            if (transform.Find(name) != null) return;
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.SetPosition(0, new Vector3(0f, height + 0.005f, 0f));
            lr.SetPosition(1, dir * axisLength + new Vector3(0f, height + 0.005f, 0f));
            lr.widthMultiplier = width * 1.5f;
            lr.startColor = c;
            lr.endColor = c;
            if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
        }
    }
}