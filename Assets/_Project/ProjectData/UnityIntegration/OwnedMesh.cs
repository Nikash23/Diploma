// Сетка, созданная кодом для одного объекта: удаляется вместе с ним, иначе после каждой перерисовки копились бы старые.

using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    [DisallowMultipleComponent]
    public sealed class OwnedMesh : MonoBehaviour
    {
        public Mesh Mesh;

        private void OnDestroy()
        {
            if (Mesh != null) Destroy(Mesh);
        }
    }
}
