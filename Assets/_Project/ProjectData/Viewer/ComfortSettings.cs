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
