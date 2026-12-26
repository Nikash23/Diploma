// Проект из BIM-модели (B-03, FR-007): раздел «BIM-модель» мастера «Новый проект».
// Описания моделей лежат в Resources/bim/*.json (попадают в сборку для Quest). Логика построения - BimProjectBuilder.

using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const string BimFolder = "bim";

        private List<BimModel> _bimModels;
        private int _bimIndex;
        private readonly Dictionary<string, string> _bimSummary = new Dictionary<string, string>();

        // Читается один раз: меню перерисовывается 10 раз в секунду.
        private List<BimModel> BimModels()
        {
            if (_bimModels != null) return _bimModels;
            _bimModels = new List<BimModel>();
            foreach (TextAsset asset in Resources.LoadAll<TextAsset>(BimFolder))
            {
                try { _bimModels.Add(BimModel.FromJson(asset.text)); }
                catch (ProjectFormatException ex) { Debug.LogError("[B] BIM-модель " + asset.name + " не читается: " + ex.Message); }
            }
            return _bimModels;
        }

        private BimModel SelectedBim()
        {
            List<BimModel> models = BimModels();
            return models.Count == 0 ? null : models[Mathf.Clamp(_bimIndex, 0, models.Count - 1)];
        }

        // Возвращает true, если проект можно создать.
        private bool AddBimControls(List<MenuBlock> m)
        {
            BimModel selected = SelectedBim();
            if (selected == null)
            {
                m.Add(MenuBlock.Label("Готовых BIM-моделей в приложении нет (папка Resources/bim)."));
                return false;
            }

            List<BimModel> models = BimModels();
            for (int i = 0; i < models.Count; i++)
            {
                int index = i;
                m.Add(MenuBlock.Button(models[i].Name, () => _bimIndex = index, true, models[i] == selected));
            }

            string summary;
            if (!_bimSummary.TryGetValue(selected.Id, out summary))
            {
                summary = BimProjectBuilder.Build(selected, _catalog).Summary();
                _bimSummary[selected.Id] = summary;
            }
            m.Add(MenuBlock.Label(summary));
            m.Add(MenuBlock.Label("Мебель можно двигать, удалять и добавлять, как в любом проекте."));
            return true;
        }
    }
}
