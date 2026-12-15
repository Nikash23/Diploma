// Источник настоящего скана помещения (B-03, FR-211). Реализует A: в шлеме это MRUK + SpaceSnapshotBuilder
// (подключается в Assets/_Project/Integration/RealityBridge.cs). Редактор B только просит снимок и строит по нему
// помещение. Без шлема источника нет, и редактор об этом честно пишет.

using System;

namespace XrInterior.ProjectData
{
    public interface IScanSource
    {
        /// <summary>Сканирование сейчас возможно (есть MRUK, сервис реальности и т. д.).</summary>
        bool Available { get; }

        /// <summary>
        /// Получить снимок текущей комнаты. Ровно один из колбэков вызывается в главном потоке Unity:
        /// done - со снимком, failed - с понятной человеку причиной.
        /// newScan = true: шлем заново сканирует комнату (системная настройка пространства Quest, Space Setup),
        /// false: берётся скан, который уже сохранён в шлеме (если его нет, шлем сам предложит отсканировать).
        /// </summary>
        void Capture(bool newScan, Action<SpaceSnapshot> done, Action<string> failed);
    }
}
