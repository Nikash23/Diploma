using System;
using System.Collections.Generic;
using UnityEngine;

namespace XRInterior.Data
{
    public enum ProjectSource { Template, Scan, Bim }
    public enum LengthUnits { Meters, Centimeters }

    [Serializable]
    public class ProjectInfo
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name;
        public string Building;
        public LengthUnits Units = LengthUnits.Meters;
        public ProjectSource Source;
        public DateTime Modified = DateTime.Now;
        [NonSerialized] public Sprite Thumbnail; // если null — UI нарисует заглушку
    }

    /// <summary>
    /// Минимальный срез IProjectService из ТЗ (раздел 11), нужный меню.
    /// Разработчик B подменяет реализацию: ProjectServiceLocator.Current = new RealProjectService();
    /// </summary>
    public interface IProjectService
    {
        IReadOnlyList<ProjectInfo> GetAll();
        ProjectInfo Create(string name, string building, LengthUnits units, ProjectSource source);
        void Rename(string id, string newName);
        void Delete(string id);
        void Save();
        event Action Changed;
    }

    public static class ProjectServiceLocator
    {
        public static IProjectService Current = new MockProjectService();
    }

    /// <summary>Заглушка в памяти с теми же 6 проектами, что в макете Figma.</summary>
    public class MockProjectService : IProjectService
    {
        readonly List<ProjectInfo> items = new List<ProjectInfo>();
        public event Action Changed;

        public MockProjectService()
        {
            Add("Аудитория 201", "Учебный корпус A", ProjectSource.Template, new DateTime(2026, 11, 21));
            Add("Гостиная", "Учебный корпус A", ProjectSource.Scan, new DateTime(2026, 11, 20));
            Add("Лаборатория", "Лабораторный корпус", ProjectSource.Bim, new DateTime(2026, 11, 19));
            Add("Офис, этаж 2", "Административное здание", ProjectSource.Bim, new DateTime(2026, 11, 18));
            Add("Переговорная", "Учебный корпус A", ProjectSource.Template, new DateTime(2026, 11, 17));
            Add("Коридор", "Учебный корпус B", ProjectSource.Scan, new DateTime(2026, 11, 16));
        }

        void Add(string n, string b, ProjectSource s, DateTime d) =>
            items.Add(new ProjectInfo { Name = n, Building = b, Source = s, Modified = d });

        public IReadOnlyList<ProjectInfo> GetAll() => items;

        public ProjectInfo Create(string name, string building, LengthUnits units, ProjectSource source)
        {
            var p = new ProjectInfo { Name = name, Building = building, Units = units, Source = source, Modified = DateTime.Now };
            items.Insert(0, p);
            Changed?.Invoke();
            return p;
        }

        public void Rename(string id, string newName)
        {
            var p = items.Find(x => x.Id == id);
            if (p == null) return;
            p.Name = newName; p.Modified = DateTime.Now;
            Changed?.Invoke();
        }

        public void Delete(string id) { items.RemoveAll(x => x.Id == id); Changed?.Invoke(); }
        public void Save() { }
    }
}
