using UnityEngine;
using XrInterior.ProjectData.UnityIntegration;

namespace XRInterior.Reality
{
    /// <summary>
    /// Подключение проверки реальности A-07 к редактору B (FR-207, FR-105). Владелец: разработчик A.
    /// Передаёт RealityCollisionChecker в ProjectPreview.ExternalReality: после этого редактор B
    /// не даёт поставить, передвинуть, повернуть или дублировать предмет внутрь реальной стены,
    /// реального крупного предмета (стол и т.п.) и за контур комнаты.
    /// Координаты B считаются от корня предпросмотра, а RealityCollisionChecker переводит их в мир
    /// через ProjectRoot. Поэтому ProjectPreview должен быть ДОЧЕРНИМ к ProjectRoot без сдвига и поворота.
    /// Компонент ставится на объект, который активен с запуска (не внутри ProjectRoot).
    /// </summary>
    public class RealityEditorHookup : MonoBehaviour
    {
        [Tooltip("Редактор B (объект внутри ProjectRoot). Если пусто, ищется в сцене.")]
        [SerializeField] private ProjectPreview preview;
        [Tooltip("Проверка реальности A-07. Если пусто, ищется в сцене.")]
        [SerializeField] private RealityCollisionChecker checker;
        [Tooltip("ProjectRoot: проверяется, что редактор лежит внутри него.")]
        [SerializeField] private Transform projectRoot;
        [Tooltip("true: запрет (нельзя поставить). false: только красная подсветка.")]
        [SerializeField] private bool blockOnReality = true;
        [Tooltip("Перекрытие A-07. Если пусто, ищется в сцене. После каждой перерисовки редактора B материалы подменяются сразу.")]
        [SerializeField] private OcclusionApplier occlusion;

        private void OnDestroy()
        {
            if (preview != null && occlusion != null) preview.ViewRebuilt -= occlusion.ApplyNow;
        }

        private void Awake()
        {
            if (preview == null) preview = FindFirstObjectByType<ProjectPreview>(FindObjectsInactive.Include);
            if (checker == null) checker = FindFirstObjectByType<RealityCollisionChecker>(FindObjectsInactive.Include);
            if (occlusion == null) occlusion = FindFirstObjectByType<OcclusionApplier>(FindObjectsInactive.Include);

            if (preview == null || checker == null)
            {
                Debug.LogWarning($"[Zone] editor hookup: not found (ProjectPreview {(preview != null)}, RealityCollisionChecker {(checker != null)})");
                enabled = false;
                return;
            }

            Transform t = preview.transform;
            if (projectRoot != null && t.parent != projectRoot)
            {
                Debug.LogWarning("[Zone] editor hookup: ProjectPreview is NOT a child of ProjectRoot, project and reality will not match");
            }
            else if (t.localPosition != Vector3.zero || t.localRotation != Quaternion.identity || t.localScale != Vector3.one)
            {
                t.localPosition = Vector3.zero;
                t.localRotation = Quaternion.identity;
                t.localScale = Vector3.one;
                Debug.Log("[Zone] editor hookup: ProjectPreview local transform reset to zero");
            }

            if (occlusion != null) preview.ViewRebuilt += occlusion.ApplyNow;

            preview.blockOnReality = blockOnReality;
            preview.ExternalReality = checker;
            Debug.Log($"[Zone] editor hookup: ProjectPreview.ExternalReality = RealityCollisionChecker, block {blockOnReality}");
        }
    }
}