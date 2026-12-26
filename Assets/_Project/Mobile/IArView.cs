// Режим «Вокруг меня»: что приложению нужно от AR. Сама реализация лежит в проекте Phone (там подключён ARCore),
// поэтому проект для очков ничего про ARCore не знает и собирается как раньше.

using System;
using UnityEngine;

namespace XrInterior.Mobile
{
    public interface IArView
    {
        Camera Camera { get; }
        /// <summary>Подсказка человеку. Пустая строка - всё в порядке.</summary>
        string Status { get; }
        /// <summary>Пол найден, комнату можно ставить.</summary>
        bool CanPlace { get; }
        bool IsPlaced { get; }

        /// <summary>Включает камеру телефона. stage - всё содержимое проекта, до установки оно спрятано.</summary>
        void Begin(Transform stage);
        /// <summary>Выключает камеру и возвращает stage в начало координат.</summary>
        void End();
        /// <summary>Ставит комнату на настоящий пол так, чтобы человек стоял в точке stand (координаты проекта).</summary>
        void Place(Vector3 stand);
        /// <summary>Сдвигает комнату так, чтобы человек оказался в точке point (координаты проекта).</summary>
        void StepTo(Vector3 point);
        /// <summary>Подгонка: поворот вокруг человека и сдвиг, доли высоты экрана.</summary>
        void Nudge(Vector2 rotate, Vector2 pan);

        /// <summary>Высота телефона над полом, м. По ней легко проверить, правильно ли найден пол.</summary>
        float PhoneHeight { get; }
        /// <summary>Точка настоящего пола, на которую смотрит середина экрана.</summary>
        bool TryAim(out Vector3 point);
        /// <summary>Ставит комнату в точное место: position - где окажется начало координат проекта на уровне пола.</summary>
        void PlaceAt(Vector3 position, float yaw, float elevation);
        /// <summary>Убирает комнату, чтобы поставить заново. Камера и найденный пол остаются.</summary>
        void Lift();
        /// <summary>Ручная поправка высоты пола, м.</summary>
        void MoveFloor(float up);
        /// <summary>Умеет ли телефон понимать, что настоящий предмет ближе виртуального.</summary>
        bool CanOcclude { get; }
        /// <summary>Настоящие предметы и стены закрывают виртуальные, которые стоят за ними.</summary>
        bool Occlude { set; }
    }

    public static class ArProvider
    {
        /// <summary>Создаёт AR-режим. null - в этой сборке его нет.</summary>
        public static Func<IArView> Create;
    }
}
