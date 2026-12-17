using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A group of hand-built objects kept when a development World replaces its layout.
    [DisallowMultipleComponent]
    public sealed class WorldBuilderGroup : MonoBehaviour
    {
        [SerializeField, HideInInspector] private string category;

        public string Category => string.IsNullOrEmpty(category) ? name : category;
    }
}
