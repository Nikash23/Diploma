// Помещение по скану (B-03, FR-211): раздел «Помещение по скану» на вкладке «Ещё» и сканирование для мастера
// «Новый проект». Логика построения - в ScanRoomBuilder (сборка ProjectData, без Unity).
//
// Откуда берётся снимок:
//  - в шлеме - настоящий скан комнаты через сервис A (ScanSource: MRUK + SpaceSnapshotBuilder,
//    подключает Assets/_Project/Integration/RealityBridge.cs);
//  - в редакторе Unity без шлема - пример: настоящий скан тестовой комнаты от A (Resources/scan_test_room.json).
// В сборке без сканера пример не предлагается: заглушки в шлеме не показываем.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const string ScanSampleResource = "scan_test_room";
        private bool _scanConfirm;
        private bool _scanning;

        // Предпросмотр «что будет построено» считается один раз на снимок, а не 10 раз в секунду.
        private ScanBuildResult _scanPreview;
        private string _scanPreviewId;

        /// <summary>Источник настоящего скана (A). null или недоступен - сканировать нельзя.</summary>
        public IScanSource ScanSource { get; set; }

        private bool CanScanForReal { get { return ScanSource != null && ScanSource.Available; } }

        /// <summary>Пример скана можно брать только в редакторе Unity (для проверки без шлема).</summary>
        private static bool SampleAllowed { get { return Application.isEditor; } }

        private void AddScanSection(List<MenuBlock> m)
        {
            Project p = _projects.Current;
            SpaceSnapshot snapshot = LatestSnapshot(p);
            if (snapshot == null)
            {
                if (_scanning) { m.Add(MenuBlock.Status("Сканирую комнату…")); return; }
                if (CanScanForReal)
                {
                    m.Add(MenuBlock.Label("В проекте нет снимка пространства. Отсканируйте комнату, вокруг которой вы стоите."));
                    m.Add(MenuBlock.Button("Сканировать комнату", () => CaptureScan(s => AddSnapshot(s, "Скан комнаты"))));
                }
                else if (SampleAllowed)
                {
                    m.Add(MenuBlock.Label("Сканера здесь нет (редактор Unity). Для проверки можно взять настоящий скан тестовой комнаты от A."));
                    m.Add(MenuBlock.Button("Загрузить пример скана", () =>
                    {
                        SpaceSnapshot sample = LoadSampleSnapshot();
                        if (sample != null) AddSnapshot(sample, "Загрузить пример скана");
                    }));
                }
                else m.Add(MenuBlock.Label("Сканирование доступно в режиме MR после настройки пространства в шлеме (Space Setup)."));
                return;
            }

            int walls = 0, doors = 0, windows = 0;
            foreach (SnapshotPlane plane in snapshot.Planes)
            {
                if (plane.Kind == SnapshotPlaneKind.Wall) walls++;
                else if (plane.Kind == SnapshotPlaneKind.Door) doors++;
                else if (plane.Kind == SnapshotPlaneKind.Window) windows++;
            }
            m.Add(MenuBlock.Label("Снимок от " + snapshot.CapturedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
                + ". В скане: стен " + walls + ", дверей " + doors + ", окон " + windows + ", предметов " + snapshot.Volumes.Count + "."));

            ScanBuildResult preview = ScanPreview(snapshot);
            m.Add(MenuBlock.Status("Будет построено: " + preview.Summary()));
            int shown = 0;
            foreach (string w in preview.Warnings)
            {
                if (shown++ >= 4) { m.Add(MenuBlock.Label("…и ещё замечаний: " + (preview.Warnings.Count - 4) + ".")); break; }
                m.Add(MenuBlock.Label("• " + w));
            }
            if (preview.Room == null) return;

            if (p.Rooms.Count == 0)
            {
                m.Add(MenuBlock.Button("Построить помещение по скану", () => BuildFromScan(false)));
                return;
            }
            if (!_scanConfirm)
            {
                m.Add(MenuBlock.Button("Заменить помещение сканом…", () => _scanConfirm = true));
                return;
            }
            m.Add(MenuBlock.Status("Заменить помещение, стены, окна и двери на построенные по скану? Мебель останется на местах. Отменить можно кнопкой «Отменить»."));
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Да, заменить", () => BuildFromScan(true)),
                MenuBlock.Button("Нет", () => _scanConfirm = false)));
        }

        private ScanBuildResult ScanPreview(SpaceSnapshot snapshot)
        {
            if (_scanPreview == null || _scanPreviewId != snapshot.Id)
            {
                _scanPreview = ScanRoomBuilder.Build(snapshot);
                _scanPreviewId = snapshot.Id;
            }
            return _scanPreview;
        }

        /// <summary>Просит у A настоящий скан. done вызывается со снимком; при ошибке - сообщение в статусе.</summary>
        private void CaptureScan(Action<SpaceSnapshot> done)
        {
            if (!CanScanForReal) { _status = "Сканер недоступен."; return; }
            if (_scanning) return;
            _scanning = true;
            _status = "Сканирую комнату… Если шлем попросит, пройдите настройку пространства.";
            ScanSource.Capture(
                snapshot => MenuInvoke(() =>
                {
                    _scanning = false;
                    if (snapshot == null) { _status = "Скан пустой."; return; }
                    done(snapshot);
                }),
                error => MenuInvoke(() =>
                {
                    _scanning = false;
                    _status = "Скан не получился: " + error;
                }));
        }

        private void AddSnapshot(SpaceSnapshot snapshot, string commandName)
        {
            if (!ToolsReady()) return;
            _commands.Execute(new SetSpaceSnapshotCommand(snapshot, commandName));
            _status = "Снимок помещения сохранён в проекте. Ниже видно, что по нему будет построено.";
        }

        private static SpaceSnapshot LatestSnapshot(Project p)
        {
            if (p == null || p.SpaceSnapshots == null || p.SpaceSnapshots.Count == 0) return null;
            SpaceSnapshot latest = p.SpaceSnapshots[0];
            foreach (SpaceSnapshot s in p.SpaceSnapshots)
                if (s.CapturedAt > latest.CapturedAt) latest = s;
            return latest;
        }

        // Пример скана из Resources (в сборку попадает, но предлагается только в редакторе).
        private SpaceSnapshot LoadSampleSnapshot()
        {
            TextAsset asset = Resources.Load<TextAsset>(ScanSampleResource);
            if (asset == null) { _status = "Пример скана не найден в Resources."; return null; }
            try
            {
                SpaceSnapshot snapshot = LatestSnapshot(ProjectSerializer.FromJson(asset.text));
                if (snapshot == null) _status = "В примере нет снимка.";
                return snapshot;
            }
            catch (ProjectFormatException ex)
            {
                _status = "Пример скана не читается: " + ex.Message;
                return null;
            }
        }

        private void BuildFromScan(bool replace)
        {
            _scanConfirm = false;
            if (!ToolsReady()) return;
            SpaceSnapshot snapshot = LatestSnapshot(_projects.Current);
            if (snapshot == null) { _status = "В проекте нет снимка."; return; }

            ScanBuildResult result = ScanRoomBuilder.Build(snapshot);
            if (result.Room == null) { _status = "По снимку не построить помещение: " + string.Join(" ", result.Warnings); return; }

            var command = new BuildRoomFromScanCommand(result, replace);
            try
            {
                _commands.Execute(command);
            }
            catch (InvalidOperationException ex)
            {
                _status = "Не удалось: " + ex.Message;
                return;
            }
            _framed = false;   // поставить игрока в новое помещение, как после создания комнаты
            _status = result.Summary() + (replace ? " " + command.ReplacedSummary() : "");
        }
    }
}
