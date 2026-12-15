// Помещение по скану в предпросмотре (B-03, FR-211): раздел «Помещение по скану» на вкладке «Проект».
// Логика - в ScanRoomBuilder (сборка ProjectData, без Unity); здесь кнопки и подтверждение.
//
// Без шлема снимка нет, поэтому есть кнопка «Загрузить пример скана»: настоящий скан тестовой комнаты от A
// (Samples/scan_test_room_2026-12-09.json). В MR снимок кладёт сервис A, а CreateFromScan строит помещение сам.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const string ScanSampleFile = "_Project/ProjectData/Samples/scan_test_room_2026-12-09.json";
        private bool _scanConfirm;

        private void AddScanSection(List<MenuBlock> m)
        {
            Project p = _projects.Current;
            SpaceSnapshot snapshot = LatestSnapshot(p);
            if (snapshot == null)
            {
                m.Add(MenuBlock.Label("В проекте нет снимка пространства. В MR он появляется после сканирования комнаты (сервис A). Без шлема можно взять настоящий скан тестовой комнаты."));
                m.Add(MenuBlock.Button("Загрузить пример скана тестовой комнаты", LoadScanSample));
                return;
            }

            int walls = 0, doors = 0, windows = 0;
            foreach (SnapshotPlane plane in snapshot.Planes)
            {
                if (plane.Kind == SnapshotPlaneKind.Wall) walls++;
                else if (plane.Kind == SnapshotPlaneKind.Door) doors++;
                else if (plane.Kind == SnapshotPlaneKind.Window) windows++;
            }
            m.Add(MenuBlock.Label("Снимок от " + snapshot.CapturedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm") + ", качество " + snapshot.Quality
                + ". В скане: стен " + walls + ", дверей " + doors + ", окон " + windows + ", предметов " + snapshot.Volumes.Count + "."));

            ScanBuildResult preview = ScanRoomBuilder.Build(snapshot);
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

        private static SpaceSnapshot LatestSnapshot(Project p)
        {
            if (p == null || p.SpaceSnapshots == null || p.SpaceSnapshots.Count == 0) return null;
            SpaceSnapshot latest = p.SpaceSnapshots[0];
            foreach (SpaceSnapshot s in p.SpaceSnapshots)
                if (s.CapturedAt > latest.CapturedAt) latest = s;
            return latest;
        }

        private void LoadScanSample()
        {
            if (!ToolsReady()) return;
            string path = Path.Combine(Application.dataPath, ScanSampleFile);
            try
            {
                Project sample = ProjectSerializer.FromJson(File.ReadAllText(path));
                SpaceSnapshot snapshot = LatestSnapshot(sample);
                if (snapshot == null) { _status = "В файле примера нет снимка."; return; }
                _commands.Execute(new SetSpaceSnapshotCommand(snapshot, "Загрузить пример скана"));
                _status = "Пример скана загружен. Ниже видно, что по нему будет построено.";
            }
            catch (Exception ex) when (ex is IOException || ex is ProjectFormatException || ex is UnauthorizedAccessException)
            {
                _status = "Пример скана не загружен: " + ex.Message;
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
