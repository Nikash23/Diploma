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

        /// <summary>Привязка проекта к настоящей комнате (A, через мост). null - без шлема.</summary>
        public IRoomBinding RoomBinding { get; set; }

        private void AddScanSection(List<MenuBlock> m)
        {
            Project p = _projects.Current;
            SpaceSnapshot snapshot = LatestSnapshot(p);

            if (RoomBinding != null)
            {
                m.Add(MenuBlock.Status("Привязка к комнате: " + RoomBinding.Status));
                m.Add(MenuBlock.Button("Привязать к стенам заново", () => { RoomBinding.Rebind(); _status = "Привязка: " + RoomBinding.Status; }));
            }

            if (_scanning) { m.Add(MenuBlock.Status("Сканирую комнату… Если шлем открыл настройку пространства, пройдите её до конца.")); return; }

            if (snapshot == null)
            {
                if (CanScanForReal)
                {
                    m.Add(MenuBlock.Label("В проекте нет снимка пространства. Отсканируйте комнату, в которой вы стоите."));
                    AddScanButtons(m, s => AddSnapshot(s, "Скан комнаты"));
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
                else m.Add(MenuBlock.Label("Сканирование доступно в шлеме Quest (нужен сервис реальности A в сцене)."));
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

            if (preview.Room != null)
            {
                if (p.Rooms.Count == 0)
                    m.Add(MenuBlock.Button("Построить помещение по скану", () => BuildFromScan(false)));
                else if (!_scanConfirm)
                    m.Add(MenuBlock.Button("Заменить помещение сканом…", () => _scanConfirm = true));
                else
                {
                    m.Add(MenuBlock.Status("Заменить помещение, стены, окна, двери и мебель из скана на построенные по этому снимку? "
                        + "Ваша мебель останется на местах. Отменить можно кнопкой «Отменить»."));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("Да, заменить", () => BuildFromScan(true)),
                        MenuBlock.Button("Нет", () => _scanConfirm = false)));
                }
            }

            // Пересканировать можно всегда, даже если снимок уже есть (например, проект создан сканом при запуске).
            if (CanScanForReal)
            {
                m.Add(MenuBlock.Space());
                m.Add(MenuBlock.Label("Пересканировать: новый снимок заменит помещение (после подтверждения)."));
                AddScanButtons(m, s =>
                {
                    AddSnapshot(s, "Новый скан комнаты");
                    _scanConfirm = _projects.Current != null && _projects.Current.Rooms.Count > 0;
                    if (!_scanConfirm) BuildFromScan(false);
                });
            }
        }

        // Две кнопки скана: заново (системная настройка пространства Quest) и готовый скан из шлема.
        private void AddScanButtons(List<MenuBlock> m, Action<SpaceSnapshot> done)
        {
            m.Add(MenuBlock.Button("Сканировать комнату заново (настройка пространства Quest)", () => CaptureScan(true, done)));
            m.Add(MenuBlock.Button("Взять готовый скан из шлема", () => CaptureScan(false, done)));
        }

        // Мебель из скана ставится предметами каталога (существующими).
        private ScanBuildOptions ScanOptions()
        {
            return new ScanBuildOptions { Catalog = _catalog };
        }

        private ScanBuildResult ScanPreview(SpaceSnapshot snapshot)
        {
            if (_scanPreview == null || _scanPreviewId != snapshot.Id)
            {
                _scanPreview = ScanRoomBuilder.Build(snapshot, ScanOptions());
                _scanPreviewId = snapshot.Id;
            }
            return _scanPreview;
        }

        /// <summary>Просит у A настоящий скан. done вызывается со снимком; при ошибке - сообщение в статусе.</summary>
        private void CaptureScan(bool newScan, Action<SpaceSnapshot> done)
        {
            if (!CanScanForReal) { _status = "Сканер недоступен."; return; }
            if (_scanning) return;
            _scanning = true;
            _status = newScan
                ? "Открываю настройку пространства Quest: обойдите комнату, отметьте стены и мебель, затем нажмите «Готово»."
                : "Загружаю скан комнаты из шлема…";
            ScanSource.Capture(newScan,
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

            ScanBuildResult result = ScanRoomBuilder.Build(snapshot, ScanOptions());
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
