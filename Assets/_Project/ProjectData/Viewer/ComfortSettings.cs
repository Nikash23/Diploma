// Все числа режима «Удобно» в одном месте (A-14). Метры.

namespace XrInterior.ProjectData
{
    public sealed class ComfortSettings
    {
        /// <summary>Проход не уже этого.</summary>
        public float Passage = 0.8f;
        /// <summary>Свободное место перед дверью: вдоль стены и вглубь комнаты.</summary>
        public float DoorWidth = 0.9f, DoorDepth = 0.9f;
        /// <summary>Место за креслом, чтобы его отодвинуть.</summary>
        public float ChairPull = 0.7f;
        /// <summary>Сиденье шире этого - диван или мягкое кресло, его не отодвигают.</summary>
        public float WidestChair = 0.75f;
        /// <summary>Свободное место перед шкафом, чтобы открыть дверцы и подойти.</summary>
        public float CabinetFront = 0.6f;
        /// <summary>Предмет выше этого загораживает окно. Стол с монитором (1,14 м) у окна ставить можно.</summary>
        public float BlocksWindow = 1.3f;
        /// <summary>Насколько далеко от окна не ставим высокое.</summary>
        public float WindowDepth = 0.6f;
        /// <summary>Уже этого отметка окна считается случайной.</summary>
        public float NarrowestWindow = 0.3f;
        /// <summary>Порядок: столы ближе этого считаются составленными вместе, а стол у стены - приставленным к ней.</summary>
        public float Join = 0.08f;
        /// <summary>Составленные столы совпадают сторонами хотя бы на эту долю, уступом не ставим.</summary>
        public float JoinShare = 0.9f;
        /// <summary>Сколько рабочих мест «стоит» каждая отдельная группа столов при выборе лучшего варианта.</summary>
        public float GroupCost = 0.5f;
        /// <summary>Зазор между мебелью и стеной.</summary>
        public float WallGap = 0.05f;
        /// <summary>Шаг сетки, по которой ищется путь. Ширина прохода из-за неё может получиться меньше настоящей на один шаг, но не больше.</summary>
        public float Grid = 0.05f;
        /// <summary>Сколько вариантов расстановки предлагать.</summary>
        public int Variants = 4;
        /// <summary>Сколько лучших мест проверять на проходы, прежде чем отказаться от предмета.</summary>
        public int PlacesToTry = 16;
    }
}
