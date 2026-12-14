using System.Collections.Generic;
using UnityEngine;

namespace XRInterior.Alignment
{
    /// <summary>
    /// Контур проекта для автосовмещения (A-08). Владелец: разработчик A.
    /// Координаты проекта: x = X (вдоль S1, от угла 2 к углу 1), y = Z (вдоль S2, от угла 2 к углу 3), метры.
    /// Сейчас контур взят из замеров тестовой комнаты (с колонной К1 в углу 2).
    /// Потом сюда подставится контур проекта B (через SetCorners), остальной код не меняется.
    /// </summary>
    public class ProjectOutline : MonoBehaviour
    {
        [Tooltip("Углы контура по порядку обхода. x = X проекта, y = Z проекта, м")]
        [SerializeField]
        private List<Vector2> corners = new List<Vector2>
        {
            new Vector2(0.45f, 0.00f),   // конец колонны К1 на стене S1
            new Vector2(5.83f, 0.00f),   // угол 1
            new Vector2(5.83f, 10.04f),  // угол 6
            new Vector2(3.00f, 10.04f),  // угол 5
            new Vector2(3.00f, 6.47f),   // угол 4
            new Vector2(0.00f, 6.47f),   // угол 3
            new Vector2(0.00f, 0.27f),   // конец колонны К1 на стене S2
            new Vector2(0.45f, 0.27f)    // выступ колонны К1
        };

        public IReadOnlyList<Vector2> Corners => corners;

        /// <summary>Номер версии контура: растёт при каждом SetCorners (для перерисовки).</summary>
        public int Version { get; private set; }

        /// <summary>Заменить контур (например, контуром проекта B).</summary>
        public void SetCorners(IEnumerable<Vector2> points)
        {
            corners = new List<Vector2>(points);
            Version++;
        }
    }
}