// Расстановка «Максимум» или «Удобно» новым вариантом планировки (FR-004, FR-105). Прежние варианты не меняются.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public sealed class ArrangeRoomCommand : ICommand
    {
        private readonly List<PlacedObject> _objects;
        private readonly bool _keepReal;
        private readonly List<MaterialOverride> _colors;   // материалы новой мебели
        private readonly ICollection<string> _keep;   // предметы открытого варианта, которые остаются: лампы, картины
        private readonly string _title, _baseId;
        private readonly Variant _variant;   // один и тот же при повторе (redo): на него могут ссылаться следующие команды
        private Variant _base;
        private VariantSnapshot _before;

        /// <param name="keepReal">Мебель из скана остаётся в варианте. false - комната считается пустой.</param>
        public ArrangeRoomCommand(List<PlacedObject> objects, bool keepReal, string title, ICollection<string> keep = null, List<MaterialOverride> colors = null)
        {
            if (objects == null || objects.Count == 0) throw new ArgumentException("Нет предметов для расстановки.");
            _objects = objects;
            _keepReal = keepReal;
            _keep = keep;
            _colors = colors;
            _title = title;
            _variant = new Variant { Id = IdGenerator.New("variant") };
            _baseId = IdGenerator.New("variant");
            Name = "Расставить мебель: " + title;
        }

        public string Name { get; }
        public string VariantId { get { return _variant.Id; } }

        public void Execute(Project project)
        {
            _before = VariantSnapshot.Take(project);
            // Старый файл без вариантов: нынешняя расстановка сначала становится «Вариантом 1».
            if (project.Variants.Count == 0)
            {
                if (_base == null) _base = new Variant { Id = _baseId };
                _base.Name = VariantRules.DefaultNamePrefix + "1";
                _base.ObjectStates = new List<ObjectState>();
                project.Variants.Add(_base);
                project.ActiveVariantId = _base.Id;
            }
            else if (VariantRules.Active(project) == null) project.ActiveVariantId = project.Variants[0].Id;
            VariantRules.CaptureActive(project);

            var states = new List<ObjectState>();
            if (_keep != null) foreach (PlacedObject o in project.Objects) if (_keep.Contains(o.Id) && !ScanRoomBuilder.IsFromScan(o)) states.Add(State(o));
            if (_keepReal)
            {
                foreach (PlacedObject o in project.Objects) if (ScanRoomBuilder.IsFromScan(o)) states.Add(State(o));
                foreach (PlacedObject o in project.InactiveObjects) if (ScanRoomBuilder.IsFromScan(o)) states.Add(State(o));
            }
            foreach (PlacedObject o in _objects)
            {
                project.InactiveObjects.Add(o);   // ApplyStates перенесёт их в открытый вариант
                states.Add(State(o));
            }
            _variant.Name = FreeName(project);
            _variant.ObjectStates = states;
            _variant.Materials = VariantRules.MaterialsFor(project, _variant);
            if (_colors != null) _variant.Materials.AddRange(_colors);
            project.Variants.Add(_variant);
            VariantRules.ApplyStates(project, _variant);
            project.ActiveVariantId = _variant.Id;
        }

        public void Undo(Project project)
        {
            if (_before != null) _before.Restore(project);
        }

        private static ObjectState State(PlacedObject o)
        {
            return new ObjectState { ObjectId = o.Id, Present = true, Position = o.Position, Rotation = o.Rotation, Scale = o.Scale };
        }

        private string FreeName(Project project)
        {
            string name = _title;
            for (int i = 2; project.Variants.Exists(v => v.Name == name); i++) name = _title + " " + i;
            return name;
        }
    }
}
