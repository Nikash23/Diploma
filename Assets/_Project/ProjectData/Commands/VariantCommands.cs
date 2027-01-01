// Варианты планировки (задача B-04, FR-004): создание, переключение, переименование и удаление.
//
// Как устроено:
//  - Project.Objects - предметы ОТКРЫТОГО варианта с их текущим положением. Весь остальной код работает только с ними.
//  - Project.InactiveObjects - предметы, которых в открытом варианте нет, но они есть в других вариантах.
//  - Variant.ObjectStates - для каждого предмета: есть ли он в варианте и где стоит.
//    У закрытых вариантов эти данные точные. У открытого варианта они обновляются в момент ухода из него
//    (при переключении): пока вариант открыт, правда - в Project.Objects.
//  - Стены, проёмы и комната общие для всех вариантов; варианты различаются расстановкой предметов и материалами.
//  - Project.MaterialOverrides - материалы открытого варианта, Variant.Materials - закрытых.
//  - Новый предмет появляется только в том варианте, где его добавили.
//
// Все изменения - команды (undo/redo). Отмена возвращает проект ровно в прежнее состояние: перед изменением
// команда делает снимок (VariantSnapshot) и при отмене восстанавливает его.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    /// <summary>Правила вариантов без команд: поиск, запоминание и применение расстановки.</summary>
    public static class VariantRules
    {
        public const string DefaultNamePrefix = "Вариант ";

        public static Variant Find(Project project, string variantId)
        {
            if (project == null || variantId == null) return null;
            return project.Variants.Find(v => v.Id == variantId);
        }

        public static Variant Active(Project project)
        {
            return Find(project, project != null ? project.ActiveVariantId : null);
        }

        /// <summary>Сколько предметов в варианте. Для открытого варианта - сколько их в сцене сейчас.</summary>
        public static int CountObjects(Project project, Variant variant)
        {
            if (project == null || variant == null) return 0;
            if (variant.Id == project.ActiveVariantId) return project.Objects.Count;
            int count = 0;
            foreach (ObjectState s in variant.ObjectStates)
                if (s.Present) count++;
            return count;
        }

        /// <summary>Есть ли предмет в каком-нибудь варианте, кроме открытого.</summary>
        public static bool IsPresentInOtherVariant(Project project, string objectId)
        {
            if (project == null) return false;
            foreach (Variant v in project.Variants)
            {
                if (v.Id == project.ActiveVariantId) continue;
                ObjectState s = v.ObjectStates.Find(x => x.ObjectId == objectId);
                if (s != null && s.Present) return true;
            }
            return false;
        }

        /// <summary>Название вида «Вариант N», где N на единицу больше самого большого номера среди имеющихся.</summary>
        public static string NextName(Project project)
        {
            int max = 0;
            if (project != null)
                foreach (Variant v in project.Variants)
                {
                    if (v.Name == null || !v.Name.StartsWith(DefaultNamePrefix)) continue;
                    int n;
                    if (int.TryParse(v.Name.Substring(DefaultNamePrefix.Length), out n) && n > max) max = n;
                }
            return DefaultNamePrefix + (max + 1);
        }

        /// <summary>
        /// Текущая расстановка в виде нового списка состояний: предметы из Objects - «есть», из InactiveObjects - «нет»
        /// (их последнее положение берётся из старых состояний варианта, если оно там было).
        /// </summary>
        public static List<ObjectState> CaptureStates(Project project, Variant oldStates)
        {
            var states = new List<ObjectState>();
            foreach (PlacedObject o in project.Objects)
                states.Add(new ObjectState { ObjectId = o.Id, Present = true, Position = o.Position, Rotation = o.Rotation, Scale = o.Scale });

            foreach (PlacedObject o in project.InactiveObjects)
            {
                ObjectState old = oldStates != null ? oldStates.ObjectStates.Find(x => x.ObjectId == o.Id) : null;
                states.Add(old != null
                    ? new ObjectState { ObjectId = o.Id, Present = false, Position = old.Position, Rotation = old.Rotation, Scale = old.Scale }
                    : new ObjectState { ObjectId = o.Id, Present = false, Position = o.Position, Rotation = o.Rotation, Scale = o.Scale });
            }
            return states;
        }

        /// <summary>Запоминает текущую расстановку в открытом варианте (если он есть). Создаёт новый список.</summary>
        public static void CaptureActive(Project project)
        {
            Variant active = Active(project);
            if (active == null) return;
            active.ObjectStates = CaptureStates(project, active);
            SplitMaterials(project);
            active.Materials = MaterialsFor(project, active);
        }

        /// <summary>
        /// Старый файл, где материалы были общими: у каждого варианта появляется своя копия нынешних. Вызывается до того, как
        /// материалы меняются. Возвращает варианты, которым она понадобилась (для отмены).
        /// </summary>
        public static List<Variant> SplitMaterials(Project project)
        {
            var split = new List<Variant>();
            foreach (Variant v in project.Variants)
            {
                if (v.Materials != null || v.Id == project.ActiveVariantId) continue;
                v.Materials = MaterialsFor(project, v);
                split.Add(v);
            }
            return split;
        }

        /// <summary>Копия нынешних материалов: стены и комната целиком, мебель - только та, что есть в варианте.</summary>
        public static List<MaterialOverride> MaterialsFor(Project project, Variant variant)
        {
            var furniture = new HashSet<string>();
            foreach (PlacedObject o in project.Objects) furniture.Add(o.Id);
            foreach (PlacedObject o in project.InactiveObjects) furniture.Add(o.Id);
            foreach (ObjectState s in variant.ObjectStates) if (s.Present) furniture.Remove(s.ObjectId);
            var copy = new List<MaterialOverride>();   // в furniture остались предметы других вариантов
            foreach (MaterialOverride m in project.MaterialOverrides) if (m.TargetId == null || !furniture.Contains(m.TargetId)) copy.Add(Copy(m));
            return copy;
        }

        private static MaterialOverride Copy(MaterialOverride m)
        {
            return new MaterialOverride { TargetId = m.TargetId, Slot = m.Slot, MaterialId = m.MaterialId, UnknownFields = m.UnknownFields };
        }

        // Стену могли удалить, пока вариант был закрыт: её материал пропускаем.
        private static void ApplyMaterials(Project project, Variant variant)
        {
            if (variant.Materials == null) return;
            var known = new HashSet<string>();
            foreach (Room r in project.Rooms) known.Add(r.Id);
            foreach (Wall w in project.Walls) known.Add(w.Id);
            foreach (Opening o in project.Openings) known.Add(o.Id);
            foreach (PlacedObject o in project.Objects) known.Add(o.Id);
            project.MaterialOverrides.Clear();
            foreach (MaterialOverride m in variant.Materials) if (m.TargetId != null && known.Contains(m.TargetId)) project.MaterialOverrides.Add(Copy(m));
        }

        /// <summary>
        /// Расставляет предметы по состояниям варианта: «есть» - в Objects на свои места, остальные - в InactiveObjects.
        /// Предмет, о котором вариант ничего не знает, считается отсутствующим.
        /// </summary>
        public static void ApplyStates(Project project, Variant variant)
        {
            var pool = new List<PlacedObject>(project.Objects);
            pool.AddRange(project.InactiveObjects);

            var present = new List<PlacedObject>();
            var absent = new List<PlacedObject>();
            foreach (PlacedObject o in pool)
            {
                // Колонна - часть здания: она есть во всех вариантах и стоит там, где стоит сейчас.
                if (StructureRules.IsStructure(o)) { present.Add(o); continue; }
                ObjectState s = variant.ObjectStates.Find(x => x.ObjectId == o.Id);
                if (s != null && s.Present)
                {
                    o.Position = s.Position;
                    o.Rotation = s.Rotation;
                    o.Scale = s.Scale;
                    present.Add(o);
                }
                else absent.Add(o);
            }

            // Меняем содержимое списков, а не сами списки: вдруг кто-то держит на них ссылку.
            project.Objects.Clear();
            project.Objects.AddRange(present);
            project.InactiveObjects.Clear();
            project.InactiveObjects.AddRange(absent);
            ApplyMaterials(project, variant);
        }
    }

    /// <summary>
    /// Снимок всего, что меняют команды вариантов: списки предметов, положения, варианты (их списки состояний и
    /// названия), открытый вариант и замены материалов. Restore возвращает всё как было.
    /// Команды вариантов никогда не меняют списки состояний на месте, а заменяют их новыми, поэтому
    /// достаточно запомнить ссылки на старые списки.
    /// </summary>
    internal sealed class VariantSnapshot
    {
        private struct Pose
        {
            public Vec3 Position;
            public Vec3 Rotation;
            public Vec3 Scale;
        }

        private List<PlacedObject> _objects;
        private List<PlacedObject> _inactive;
        private Dictionary<PlacedObject, Pose> _poses;
        private List<Variant> _variants;
        private Dictionary<Variant, List<ObjectState>> _states;
        private Dictionary<Variant, string> _names;
        private Dictionary<Variant, List<MaterialOverride>> _materials;
        private string _activeId;
        private List<MaterialOverride> _overrides;

        public static VariantSnapshot Take(Project p)
        {
            var s = new VariantSnapshot
            {
                _objects = new List<PlacedObject>(p.Objects),
                _inactive = new List<PlacedObject>(p.InactiveObjects),
                _poses = new Dictionary<PlacedObject, Pose>(),
                _variants = new List<Variant>(p.Variants),
                _states = new Dictionary<Variant, List<ObjectState>>(),
                _names = new Dictionary<Variant, string>(),
                _materials = new Dictionary<Variant, List<MaterialOverride>>(),
                _activeId = p.ActiveVariantId,
                _overrides = new List<MaterialOverride>(p.MaterialOverrides)
            };
            foreach (PlacedObject o in s._objects) s._poses[o] = new Pose { Position = o.Position, Rotation = o.Rotation, Scale = o.Scale };
            foreach (PlacedObject o in s._inactive) s._poses[o] = new Pose { Position = o.Position, Rotation = o.Rotation, Scale = o.Scale };
            foreach (Variant v in s._variants)
            {
                s._states[v] = v.ObjectStates;
                s._names[v] = v.Name;
                s._materials[v] = v.Materials;
            }
            return s;
        }

        public void Restore(Project p)
        {
            p.Objects.Clear();
            p.Objects.AddRange(_objects);
            p.InactiveObjects.Clear();
            p.InactiveObjects.AddRange(_inactive);
            foreach (KeyValuePair<PlacedObject, Pose> pair in _poses)
            {
                pair.Key.Position = pair.Value.Position;
                pair.Key.Rotation = pair.Value.Rotation;
                pair.Key.Scale = pair.Value.Scale;
            }
            p.Variants.Clear();
            p.Variants.AddRange(_variants);
            foreach (Variant v in _variants)
            {
                v.ObjectStates = _states[v];
                v.Name = _names[v];
                v.Materials = _materials[v];
            }
            p.ActiveVariantId = _activeId;
            p.MaterialOverrides.Clear();
            p.MaterialOverrides.AddRange(_overrides);
        }
    }

    /// <summary>Открывает другой вариант: текущая расстановка запоминается, расстановка выбранного варианта ставится в сцену.</summary>
    public sealed class SwitchVariantCommand : ICommand
    {
        private readonly string _variantId;
        private VariantSnapshot _before;

        public SwitchVariantCommand(string variantId, string name = "Открыть вариант")
        {
            if (string.IsNullOrWhiteSpace(variantId)) throw new ArgumentException("Не указан id варианта.");
            _variantId = variantId;
            Name = name;
        }

        public string Name { get; }

        public void Execute(Project project)
        {
            Variant target = VariantRules.Find(project, _variantId);
            if (target == null) throw new InvalidOperationException("Вариант '" + _variantId + "' не найден.");
            if (project.ActiveVariantId == _variantId) throw new InvalidOperationException("Этот вариант уже открыт.");

            _before = VariantSnapshot.Take(project);
            VariantRules.CaptureActive(project);
            VariantRules.ApplyStates(project, target);
            project.ActiveVariantId = _variantId;
        }

        public void Undo(Project project)
        {
            if (_before != null) _before.Restore(project);
        }
    }

    /// <summary>
    /// Создаёт новый вариант и сразу открывает его. copyCurrent = true - копия текущей расстановки,
    /// false - пустой вариант (без предметов; стены и комната общие). Если в проекте ещё нет ни одного варианта
    /// (старый файл), текущая расстановка сначала сохраняется как «Вариант 1».
    /// </summary>
    public sealed class CreateVariantCommand : ICommand
    {
        private readonly bool _copyCurrent;
        private readonly string _requestedName;
        private readonly string _variantId;
        private readonly string _baseId;
        // Объекты вариантов создаются один раз: при повторе (redo) возвращается тот же самый вариант,
        // на который могут ссылаться следующие команды истории.
        private Variant _variant;
        private Variant _base;
        private VariantSnapshot _before;

        public CreateVariantCommand(bool copyCurrent, string variantName = null, string variantId = null)
        {
            _copyCurrent = copyCurrent;
            _requestedName = variantName;
            _variantId = string.IsNullOrWhiteSpace(variantId) ? IdGenerator.New("variant") : variantId;
            _baseId = IdGenerator.New("variant");
            Name = copyCurrent ? "Новый вариант (копия)" : "Новый пустой вариант";
        }

        public string Name { get; }

        /// <summary>Id созданного варианта.</summary>
        public string VariantId { get { return _variantId; } }

        public void Execute(Project project)
        {
            if (VariantRules.Find(project, _variantId) != null)
                throw new InvalidOperationException("Вариант с id '" + _variantId + "' уже есть.");

            _before = VariantSnapshot.Take(project);

            if (project.Variants.Count == 0 || VariantRules.Active(project) == null)
            {
                if (project.Variants.Count == 0)
                {
                    if (_base == null) _base = new Variant { Id = _baseId };
                    _base.Name = VariantRules.DefaultNamePrefix + "1";
                    _base.ObjectStates = new List<ObjectState>();
                    project.Variants.Add(_base);
                    project.ActiveVariantId = _base.Id;
                }
                else project.ActiveVariantId = project.Variants[0].Id;
            }

            VariantRules.CaptureActive(project);

            if (_variant == null) _variant = new Variant { Id = _variantId };
            _variant.Name = string.IsNullOrWhiteSpace(_requestedName) ? VariantRules.NextName(project) : _requestedName;
            _variant.ObjectStates = _copyCurrent ? VariantRules.CaptureStates(project, null) : new List<ObjectState>();
            _variant.Materials = VariantRules.MaterialsFor(project, _variant);   // стены и пол - как в варианте, из которого сделан
            project.Variants.Add(_variant);

            VariantRules.ApplyStates(project, _variant);
            project.ActiveVariantId = _variant.Id;
        }

        public void Undo(Project project)
        {
            if (_before != null) _before.Restore(project);
        }
    }

    /// <summary>Переименовывает вариант.</summary>
    public sealed class RenameVariantCommand : ICommand
    {
        private readonly string _variantId;
        private readonly string _newName;
        private string _oldName;

        public RenameVariantCommand(string variantId, string newName)
        {
            if (string.IsNullOrWhiteSpace(variantId)) throw new ArgumentException("Не указан id варианта.");
            if (string.IsNullOrWhiteSpace(newName)) throw new ArgumentException("Название варианта не может быть пустым.");
            _variantId = variantId;
            _newName = newName.Trim();
        }

        public string Name { get { return "Переименовать вариант"; } }

        public void Execute(Project project)
        {
            Variant v = VariantRules.Find(project, _variantId);
            if (v == null) throw new InvalidOperationException("Вариант '" + _variantId + "' не найден.");
            _oldName = v.Name;
            v.Name = _newName;
        }

        public void Undo(Project project)
        {
            Variant v = VariantRules.Find(project, _variantId);
            if (v != null) v.Name = _oldName;
        }
    }

    /// <summary>
    /// Удаляет вариант. Последний вариант удалить нельзя. Если удаляется открытый вариант, сначала открывается
    /// соседний. Предметы, которые после удаления не остались ни в одном варианте, удаляются вместе с их
    /// заменами материала и упоминаниями в вариантах.
    /// </summary>
    public sealed class DeleteVariantCommand : ICommand
    {
        private readonly string _variantId;
        private VariantSnapshot _before;

        public DeleteVariantCommand(string variantId)
        {
            if (string.IsNullOrWhiteSpace(variantId)) throw new ArgumentException("Не указан id варианта.");
            _variantId = variantId;
        }

        public string Name { get { return "Удалить вариант"; } }

        public void Execute(Project project)
        {
            int index = project.Variants.FindIndex(v => v.Id == _variantId);
            if (index < 0) throw new InvalidOperationException("Вариант '" + _variantId + "' не найден.");
            if (project.Variants.Count <= 1) throw new InvalidOperationException("Последний вариант удалить нельзя.");

            _before = VariantSnapshot.Take(project);

            if (project.ActiveVariantId == _variantId)
            {
                Variant next = project.Variants[index + 1 < project.Variants.Count ? index + 1 : index - 1];
                VariantRules.CaptureActive(project);
                VariantRules.ApplyStates(project, next);
                project.ActiveVariantId = next.Id;
            }

            project.Variants.RemoveAt(index);

            // Предметы, которых нет ни в одном оставшемся варианте (в открытом их и так нет - они в InactiveObjects).
            var orphans = new HashSet<string>();
            foreach (PlacedObject o in project.InactiveObjects)
                if (!VariantRules.IsPresentInOtherVariant(project, o.Id)) orphans.Add(o.Id);
            if (orphans.Count == 0) return;

            project.InactiveObjects.RemoveAll(o => orphans.Contains(o.Id));
            project.MaterialOverrides.RemoveAll(m => m.TargetId != null && orphans.Contains(m.TargetId));
            foreach (Variant v in project.Variants)
            {
                v.ObjectStates = v.ObjectStates.FindAll(s => !orphans.Contains(s.ObjectId));   // новый список
                if (v.Materials != null) v.Materials = v.Materials.FindAll(m => m.TargetId == null || !orphans.Contains(m.TargetId));
            }
        }

        public void Undo(Project project)
        {
            if (_before != null) _before.Restore(project);
        }
    }

    /// <summary>
    /// Убирает предмет только из открытого варианта (в других вариантах он остаётся). Так работает «Удалить»
    /// для предмета, который есть ещё где-то; предмет из одного варианта удаляет RemoveObjectCommand.
    /// </summary>
    public sealed class HideObjectInVariantCommand : ICommand
    {
        private readonly string _objectId;
        private int _index;
        private PlacedObject _object;

        public HideObjectInVariantCommand(string objectId, string name = "Убрать из варианта")
        {
            if (string.IsNullOrWhiteSpace(objectId)) throw new ArgumentException("Не указан id объекта.");
            _objectId = objectId;
            Name = name;
        }

        public string Name { get; }

        public void Execute(Project project)
        {
            int index = project.Objects.FindIndex(o => o.Id == _objectId);
            if (index < 0) throw new InvalidOperationException("Объект '" + _objectId + "' не найден в открытом варианте.");
            _index = index;
            _object = project.Objects[index];
            project.Objects.RemoveAt(index);
            project.InactiveObjects.Add(_object);
        }

        public void Undo(Project project)
        {
            if (_object == null) return;
            project.InactiveObjects.Remove(_object);
            project.Objects.Insert(Math.Min(_index, project.Objects.Count), _object);
        }
    }
}
