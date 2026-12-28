# Общая библиотека проекта (B-05)

Одна и та же сборка `XrInterior.ProjectData` работает на Quest и на телефоне (Android). Она не зависит от Unity
(`noEngineReferences: true`, все платформы), поэтому схема проекта, чтение, запись и обмен одинаковы на обоих
устройствах. Отдельного пакета или копии кода для мобильной сборки нет: Android-сборка берёт эту же папку.

## Что в библиотеке

| Что | Где | Зачем |
|---|---|---|
| Схема проекта (B-01) | `Model/` | Project, Room, Wall, Opening, PlacedObject, Variant, SpaceSnapshot и т. д. |
| JSON (B-01) | `Serialization/ProjectSerializer` | `ToJson`, `FromJson`, версия схемы и миграции |
| Хранилище (B-02) | `Storage/ProjectService`, `ProjectStorage` | создать, открыть, сохранить, атомарная запись, `.bak` |
| Обмен (B-05) | `Exchange/ProjectExchange` | экспорт в папку обмена, список файлов, импорт с режимом |
| Сверка (B-05) | `Exchange/ProjectFingerprint` | отпечаток проекта и список различий двух копий |
| Слои и варианты | `Layers/LayerRules`, `Commands/VariantCommands` | что показывать на телефоне (FR-305) |
| Команды (B-06) | `Commands/` | если на телефоне двигают мебель (FR-308) |

## Как открыть проект на телефоне (для A-14)

```csharp
ProjectServiceHost host = ProjectServiceHost.Instance;      // тот же компонент, что и на Quest
List<ExchangeFileInfo> files = host.ListExchange();         // файлы в папке обмена, новые сверху
ImportResult r = host.Import(files[0].Path);                // по умолчанию: заменить, только если файл новее
Project p = r.Project;                                      // открытый проект
string check = ProjectFingerprint.Compute(p);               // «3F2A-91C0»: сравнить с Quest
```

- Если файл пришёл текстом (через «Поделиться»), то `host.Service.ImportJson(json, ImportMode.UpdateIfNewer)`.
- Что показывать: предметы из `p.Objects` (это открытый вариант), слой предмета `LayerRules.IsVisible(p, o.Layer)`.
- Модель предмета, размеры и pivot берутся из каталога по `o.CatalogId` (`CatalogService.FromJson`).
  На телефоне каталог нужно загрузить из `Resources` или `StreamingAssets`: путь `Application.dataPath`
  есть только в редакторе.

## Папка обмена

`Application.persistentDataPath/Exchange`:

- на Quest и телефоне: `Android/data/(имя пакета)/files/Exchange`. Её видно с компьютера по USB, файл копируется
  из папки одного устройства в папку другого;
- в редакторе на Windows: `C:/Users/(пользователь)/AppData/LocalLow/(компания)/(продукт)/Exchange`.

Имя файла: `название_id.json`, например `Квартира_5_project_3fa2c1d0e9b7.json`.

## Режимы импорта

| Режим | Если такого проекта на устройстве нет | Если есть |
|---|---|---|
| `UpdateIfNewer` (по умолчанию) | добавить | заменить, только если файл новее, иначе ничего не менять |
| `Replace` | добавить | заменить (старая версия остаётся в `.bak`) |
| `KeepBoth` | добавить | сохранить копией с новым id и «(копия)» в названии |

При замене id и время изменения берутся из файла, поэтому на обоих устройствах одна и та же версия.
Файл более новой версии схемы не открывается (`UnsupportedProjectVersionException`), на устройстве ничего не меняется.

## Проверка FR-005

Открыть один файл на Quest и на телефоне и сравнить отпечатки: совпали, значит совпадают помещения, стены, проёмы,
предметы (положение до 1 мм, поворот до 0,1°), материалы, варианты, слои и группы. Если не совпали,
`ProjectFingerprint.Compare(a, b)` перечисляет различия словами.

## Android (IL2CPP)

`link.xml` рядом с этим файлом запрещает Unity при сборке выбрасывать код модели (Newtonsoft читает свойства
через отражение). Без него при включённом Managed Stripping проект на устройстве может открыться пустым.

## Расстановка под чужую комнату

Не зависит от Unity, подходит и телефону, и Quest. Папка `Viewer`.

1. Углы комнаты - список `PlanPoint` подряд. `RoomShape.Problem(углы)` вернёт текст ошибки или `null`.
2. Мебель - список `FloorItem`; `RoomFit.PairSeats` соединяет столы с креслами.
3. «Максимум»: `RoomFit.Find(мебель, поворот, углы)`.
4. «Удобно»: `DoorSpot.Find(углы, точка двери, настройки)`, затем `ComfortFit.Find(мебель, поворот, углы, дверь, настройки)`.
5. `ComfortCheck.InRoom` даёт предметы на своих местах в комнате, `ComfortCheck.Check` проверяет любую расстановку и измеряет самый узкий проход.

Поворот - `RoomFit.StraightYaw(контур помещения проекта)`. Все размеры правил - в `ComfortSettings`. Считать лучше в отдельном потоке.
